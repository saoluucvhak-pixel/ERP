using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Ledger;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Accounting;

public sealed record SpecialFormAccount(Guid AccountId, string Code, string Name);
/// <summary>Bút toán có nhiều tài khoản không có cột riêng thì mỗi tài khoản một dòng; dòng thứ hai trở đi chỉ có phần tài khoản khác (Main là null, Continued là true).</summary>
public sealed record SpecialFormRow(DateOnly PostingDate, DateOnly DocumentDate, string VoucherNumber, Guid VoucherId, string Description, bool Continued, decimal? Main, IReadOnlyList<decimal?> Amounts, decimal? Other, string? OtherAccount);
public sealed record SpecialFormSum(decimal Main, IReadOnlyList<decimal> Amounts, decimal Other);

/// <summary>
/// Sổ nhật ký đặc biệt theo mẫu. Main là cột chính của mẫu (thu: Nợ tài khoản tiền; chi: Có tài khoản tiền; mua: Có phải trả người bán; bán: phải thu theo doanh thu).
/// Cột chính luôn bằng tổng các cột đối ứng. Thu, chi: chỉ ghi phần đối ứng với tiền; NotMoney là phần phí, chiết khấu… của các bút toán đó, không ghi ở sổ này. Mua, bán: dòng ghi ngược chiều của cột là số âm.
/// Carried là số cộng từ đầu năm tài chính. LeftOut là bút toán cũng thuộc sổ này nhưng đã ghi ở sổ nhật ký khác. Choices là các tài khoản có thể mở cột riêng.
/// </summary>
public sealed record SpecialJournalForm(SpecialJournal Journal, DateOnly From, DateOnly To, DateOnly YearStart, SpecialFormAccount? Account, IReadOnlyList<SpecialFormAccount> Columns, bool HasOther, SpecialFormSum Carried, IReadOnlyList<SpecialFormRow> Rows,
    SpecialFormSum Total, int LeftOutCount, decimal LeftOutAmount, decimal NotMoney, IReadOnlyList<SpecialFormAccount> Choices);

public sealed partial class SpecialJournalService
{
    private sealed record FormEntry(EntryData Entry, decimal Main, Dictionary<Guid, decimal> Others, decimal NotMoney = 0);

    public async Task<SpecialJournalForm> FormAsync(SessionContext ctx, SpecialJournal journal, DateOnly from, DateOnly to, Guid? accountId, IReadOnlyList<Guid> columns)
    {
        ctx.Require(Permissions.ReportView);
        if (journal is not (SpecialJournal.CashReceipts or SpecialJournal.CashPayments or SpecialJournal.Purchases or SpecialJournal.Sales)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn sổ thu tiền, chi tiền, mua hàng hoặc bán hàng.");
        var year = await LedgerQueryService.BookYearAsync(db, ctx, from, to);
        var (entries, context, labels) = await LoadAsync(ctx, year.StartDate, to);
        var isMoneyBook = journal is SpecialJournal.CashReceipts or SpecialJournal.CashPayments;
        if (accountId is { } picked && !(isMoneyBook && context.IsMoney(picked))) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ mở sổ riêng cho tài khoản tiền mặt, tiền gửi ở sổ thu tiền, chi tiền.");

        var revenue = journal == SpecialJournal.Sales ? await RevenueAccountsAsync(ctx.CompanyId) : [];
        var payable = await RoleAsync(ctx.CompanyId, "AP_TRADE", "GRNI");
        FormEntry Split(EntryData e)
        {
            // Chiều của các cột đối ứng: thu tiền và bán hàng ghi Có, chi tiền và mua hàng ghi Nợ.
            var counter = journal is SpecialJournal.CashReceipts or SpecialJournal.Sales ? Side.Credit : Side.Debit;
            decimal Signed(LineData l) => l.Side == counter ? l.Amount : -l.Amount;
            bool IsMain(LineData l) => journal switch
            {
                SpecialJournal.Purchases => payable.Contains(l.AccountId),
                SpecialJournal.Sales => false,
                _ => l.Side != counter && (accountId is { } a ? l.AccountId == a : context.IsMoney(l.AccountId)),
            };
            var others = e.Lines.Where(l => !IsMain(l) && (journal != SpecialJournal.Sales || revenue.Contains(l.AccountId))).GroupBy(l => l.AccountId)
                .Select(g => (g.Key, Sum: g.Sum(Signed))).Where(x => x.Sum != 0).ToDictionary(x => x.Key, x => x.Sum);
            if (journal == SpecialJournal.Sales) return new FormEntry(e, others.Values.Sum(), others);
            var main = -e.Lines.Where(IsMain).Sum(Signed);
            return isMoneyBook ? new FormEntry(e, main, SpecialJournals.AgainstMoney(main, others), -others.Where(o => o.Value < 0 && !context.IsMoney(o.Key)).Sum(o => o.Value)) : new FormEntry(e, main, others);
        }
        bool OfAccount(EntryData e) => accountId is not { } a || e.Lines.Any(l => l.AccountId == a && l.Side == (journal == SpecialJournal.CashReceipts ? Side.Debit : Side.Credit));
        var touching = entries.Where(e => e.Homes.Contains(journal) && OfAccount(e)).ToList();
        var mine = touching.Where(e => e.Main == journal).Select(Split).Where(f => f.Main != 0 || f.Others.Count > 0).ToList();
        var leftOut = touching.Where(e => e.Main != journal && e.PostingDate >= from).Select(Split).ToList();

        SpecialFormAccount Account(Guid id) => new(id, labels[id].Code, labels[id].Name);
        var used = mine.SelectMany(f => f.Others.Keys).GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        var candidates = used.Keys.Where(id => journal != SpecialJournal.Purchases || context.Inventory.Contains(id)).ToList();
        // Mẫu bán hàng có ba cột doanh thu và không có cột tài khoản khác: từ bốn tài khoản trở lên thì cột thứ ba gộp phần còn lại.
        var hasOther = journal != SpecialJournal.Sales || used.Count > 3;
        var slots = journal switch { SpecialJournal.Purchases => 2, SpecialJournal.Sales => hasOther ? 2 : 3, _ => 4 };
        var chosen = columns.Where(labels.ContainsKey).Distinct().Take(slots).ToList();
        if (chosen.Count == 0 || !hasOther) chosen = candidates.OrderByDescending(id => used[id]).ThenBy(id => labels[id].Code, StringComparer.Ordinal).Take(slots).OrderBy(id => labels[id].Code, StringComparer.Ordinal).ToList();

        var rows = new List<SpecialFormRow>();
        foreach (var f in mine.Where(f => f.Entry.PostingDate >= from))
        {
            var rest = f.Others.Where(o => !chosen.Contains(o.Key)).Select(o => (labels[o.Key].Code, Amount: o.Value)).OrderBy(o => o.Amount < 0).ThenBy(o => o.Code, StringComparer.Ordinal).ToList();
            if (journal == SpecialJournal.Sales && rest.Count > 1) rest = [(string.Join(", ", rest.Select(r => r.Code)), rest.Sum(r => r.Amount))];
            for (var i = 0; i < Math.Max(1, rest.Count); i++)
                rows.Add(new SpecialFormRow(f.Entry.PostingDate, f.Entry.DocumentDate, f.Entry.VoucherNumber, f.Entry.VoucherId, f.Entry.Description, i > 0, i == 0 ? f.Main : null,
                    chosen.Select(id => i == 0 && f.Others.TryGetValue(id, out var v) ? v : (decimal?)null).ToList(), i < rest.Count ? rest[i].Amount : null, i < rest.Count ? rest[i].Code : null));
        }
        SpecialFormSum Sum(IEnumerable<FormEntry> list)
        {
            var all = list.ToList();
            return new SpecialFormSum(all.Sum(f => f.Main), chosen.Select(id => all.Sum(f => f.Others.GetValueOrDefault(id))).ToList(), all.Sum(f => f.Others.Where(o => !chosen.Contains(o.Key)).Sum(o => o.Value)));
        }
        return new SpecialJournalForm(journal, from, to, year.StartDate, accountId is { } acc ? Account(acc) : null, chosen.Select(Account).ToList(), hasOther, Sum(mine.Where(f => f.Entry.PostingDate < from)), rows,
            Sum(mine.Where(f => f.Entry.PostingDate >= from)), leftOut.Count, leftOut.Sum(f => f.Main), mine.Where(f => f.Entry.PostingDate >= from).Sum(f => f.NotMoney), used.Keys.Select(Account).OrderBy(a => a.Code, StringComparer.Ordinal).ToList());
    }

    /// <summary>Tài khoản doanh thu và giảm trừ doanh thu: theo vai trò tài khoản và theo dòng hóa đơn bán (hóa đơn được chọn tài khoản doanh thu riêng).</summary>
    private async Task<HashSet<Guid>> RevenueAccountsAsync(Guid companyId)
    {
        var set = await RoleAsync(companyId, "SALES_REVENUE", "SALES_RETURNS", "SALES_DISCOUNT", "SALES_TRADE_DISCOUNT");
        set.UnionWith(await (from l in db.CommercialInvoiceLines.AsNoTracking()
                             join i in db.CommercialInvoices.AsNoTracking() on l.InvoiceId equals i.Id
                             where i.CompanyId == companyId && i.Kind == InvoiceKind.Sales && l.AccountId != null && !l.IsPassThroughFee
                             select l.AccountId!.Value).Distinct().ToListAsync());
        return set;
    }
}
