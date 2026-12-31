using Hak.Application.Common;
using Hak.Application.Management;
using Hak.Application.Security;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

public sealed record CashThresholdInput(DateOnly EffectiveFrom, decimal Amount, string LegalBasis);
public sealed record CashThresholdView(Guid Id, DateOnly EffectiveFrom, decimal Amount, string LegalBasis);

/// <summary>Một khoản gợi ý đưa vào bảng điều chỉnh, mặc định chỉ tiêu B4; <c>Indicator</c> khác khi gợi ý thuộc chỉ tiêu khác (chuyển lãi vay vượt trần vào B11). <c>Evidence</c> là câu nhận dạng, ghi vào chứng cứ khi người dùng nhận gợi ý để lần quét sau biết đã đưa.</summary>
public sealed record CitSuggestion(string Source, Guid VoucherId, string VoucherNumber, DateOnly Date, string Description, decimal Amount, string Basis, string Evidence, bool AlreadyAdded, string Indicator = "B4");
public sealed record CitSuggestions(int Year, string Indicator, IReadOnlyList<CitSuggestion> Items, IReadOnlyList<string> Notes);
public sealed record NoInvoiceRow(Guid JournalLineId, Guid? MarkId, string VoucherNumber, Guid VoucherId, DateOnly PostingDate, string AccountCode, string AccountName, string? Partner, string? Description, decimal Amount, string? Note);

/// <summary>Trợ lý quét khoản chi có thể không được trừ. Chỉ gợi ý: không ghi vào bảng điều chỉnh, kế toán chọn từng khoản và tự nhập căn cứ.</summary>
public sealed partial class CitService
{
    public const string PenaltyRole = "TAX_PENALTY_EXPENSE";
    private const string SuggestedIndicator = "B4";

    public async Task<IReadOnlyList<CashThresholdView>> ThresholdsAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.ConfigManage);
        return await db.CashPaymentThresholds.AsNoTracking().Where(t => t.CompanyId == ctx.CompanyId && t.VoidedAt == null).OrderByDescending(t => t.EffectiveFrom).Select(t => new CashThresholdView(t.Id, t.EffectiveFrom, t.Amount, t.LegalBasis)).ToListAsync();
    }

    public async Task<Guid> AddThresholdAsync(SessionContext ctx, CashThresholdInput input)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        TaxText.Money(input.Amount, "Ngưỡng thanh toán");
        var t = new CashPaymentThreshold { Id = Ids.New(), CompanyId = ctx.CompanyId, EffectiveFrom = input.EffectiveFrom, Amount = input.Amount, LegalBasis = TaxText.Required(input.LegalBasis, "căn cứ pháp lý của ngưỡng", 500), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        return await db.InTransactionAsync(async () =>
        {
            if (await db.CashPaymentThresholds.AnyAsync(x => x.CompanyId == ctx.CompanyId && x.EffectiveFrom == t.EffectiveFrom && x.VoidedAt == null)) throw new DomainException(ErrorCodes.DuplicateSource, $"Đã có ngưỡng áp dụng từ {t.EffectiveFrom.Vn()}; hủy ngưỡng đó trước khi khai lại.");
            db.CashPaymentThresholds.Add(t);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.threshold", "cash_payment_threshold", t.Id.ToString(), new { t.EffectiveFrom, t.Amount, t.LegalBasis });
            await db.SaveChangesAsync();
            return t.Id;
        });
    }

    public async Task VoidThresholdAsync(SessionContext ctx, Guid id, string reason)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        reason = TaxText.Required(reason, "lý do hủy", 500);
        await db.InTransactionAsync(async () =>
        {
            var t = await db.CashPaymentThresholds.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw new DomainException(ErrorCodes.NotFound, "Ngưỡng này không tồn tại hoặc đã hủy.");
            (t.VoidedAt, t.VoidedBy, t.VoidReason) = (clock.UtcNow, ctx.UserId, reason);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.threshold_void", "cash_payment_threshold", t.Id.ToString(), new { t.EffectiveFrom, reason });
            await db.SaveChangesAsync();
        });
    }

    /// <summary>
    /// Quét ba nhóm: hóa đơn mua từ ngưỡng trở lên có phần tất toán bằng tiền mặt; chi phí trên tài khoản mang vai trò tiền phạt, chậm nộp; khoản chi đã đánh dấu không có hóa đơn.
    /// </summary>
    public async Task<CitSuggestions> SuggestAdjustmentsAsync(SessionContext ctx, int year)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare);
        TaxText.Year(year);
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var taken = await db.CitAdjustments.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.Year == year && a.VoidedAt == null && a.VoucherId != null).Select(a => new { a.VoucherId, a.Evidence }).ToListAsync();
        // Khoản nhập tay có cùng chứng từ cũng coi là đã đưa; khoản nhận từ gợi ý khác của cùng chứng từ thì không.
        bool Added(Guid voucher, string evidence) => taken.Any(a => a.VoucherId == voucher && (a.Evidence is null || !a.Evidence.StartsWith(EvidenceMark, StringComparison.Ordinal) || a.Evidence == evidence));
        var notes = new List<string>();
        var items = new List<CitSuggestion>();
        void AddTo(string indicator, string source, Guid voucher, string number, DateOnly date, string description, decimal amount, string basis, string what)
        {
            var evidence = $"{EvidenceMark}{what}, chứng từ {number}";
            items.Add(new(source, voucher, number, date, description, amount, basis, evidence, Added(voucher, evidence), indicator));
        }
        void Add(string source, Guid voucher, string number, DateOnly date, string description, decimal amount, string basis, string what) => AddTo(SuggestedIndicator, source, voucher, number, date, description, amount, basis, what);
        await CashPaidInvoicesAsync(ctx, from, to, Add, notes);

        var penalty = (await TaxAccrual.AccountsAsync(db, ctx.CompanyId, PenaltyRole)).ToHashSet();
        if (penalty.Count == 0) notes.Add($"Chưa khai tài khoản cho vai trò {PenaltyRole} nên chưa quét được tiền phạt, tiền chậm nộp (Thiết lập → Vai trò tài khoản).");
        else
        {
            var fines = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                               where l.CompanyId == ctx.CompanyId && penalty.Contains(l.AccountId) && l.PostingDate >= @from && l.PostingDate <= to && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null && v.VoucherType != VoucherTypes.Closing
                                     && v.VoucherType != VoucherTypes.OpeningBalance && v.VoucherType != VoucherTypes.RegimeConversion && (v.SourceSystem == null || !v.SourceSystem.StartsWith("HAK.CLOSING"))
                               select new { v.Id, v.Number, v.PostingDate, v.Description, l.Side, l.Amount }).ToListAsync();
            foreach (var g in fines.GroupBy(f => f.Id).OrderBy(g => g.First().PostingDate).ThenBy(g => g.First().Number, StringComparer.Ordinal))
                if (g.Sum(f => (int)f.Side * f.Amount) is > 0 and var amount) Add("Penalty", g.Key, g.First().Number, g.First().PostingDate, g.First().Description, amount, "Ghi trên tài khoản tiền phạt vi phạm hành chính, tiền chậm nộp", "tiền phạt, chậm nộp");
        }

        var marked = await (from m in db.TaxLineMarks.AsNoTracking() join l in db.JournalLines on m.JournalLineId equals l.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                            where m.CompanyId == ctx.CompanyId && m.Kind == TaxLineMarkKind.NoInvoice && m.VoidedAt == null && l.PostingDate >= @from && l.PostingDate <= to && v.Status == VoucherStatus.Posted
                            select new { v.Id, v.Number, v.PostingDate, v.Description, l.AccountId, l.Amount, m.Note }).ToListAsync();
        // Dòng đã nằm ở nhóm tiền phạt thì không gợi ý hai lần.
        foreach (var g in marked.Where(m => !penalty.Contains(m.AccountId)).GroupBy(m => m.Id).OrderBy(g => g.First().PostingDate).ThenBy(g => g.First().Number, StringComparer.Ordinal))
            Add("NoInvoice", g.Key, g.First().Number, g.First().PostingDate, g.First().Description, g.Sum(m => m.Amount), g.Select(m => m.Note).FirstOrDefault(n => n is not null) ?? "Khoản chi đã đánh dấu không có hóa đơn hợp lệ", "chi không có hóa đơn");
        await InterestCapSuggestionsAsync(ctx, year, AddTo, notes);
        return new(year, SuggestedIndicator, items, notes);
    }

    /// <summary>Đầu câu chứng cứ của khoản nhận từ gợi ý.</summary>
    private const string EvidenceMark = "Theo gợi ý: ";

    private async Task CashPaidInvoicesAsync(SessionContext ctx, DateOnly from, DateOnly to, Action<string, Guid, string, DateOnly, string, decimal, string, string> add, List<string> notes)
    {
        var thresholds = await db.CashPaymentThresholds.AsNoTracking().Where(t => t.CompanyId == ctx.CompanyId && t.VoidedAt == null).OrderByDescending(t => t.EffectiveFrom).ToListAsync();
        if (thresholds.Count == 0) { notes.Add("Chưa khai ngưỡng thanh toán không dùng tiền mặt nên chưa quét được hóa đơn trả tiền mặt."); return; }
        var invoices = await (from i in db.CommercialInvoices.AsNoTracking().Include(i => i.Lines) join p in db.BusinessPartners on i.PartnerId equals p.Id where i.CompanyId == ctx.CompanyId && i.Kind == InvoiceKind.Purchase && i.Status == InvoiceStatus.Posted && i.PostingDate >= @from && i.PostingDate <= to
                              select new { I = i, Partner = p.Name }).ToListAsync();
        var early = invoices.Where(x => x.I.Purpose == InvoicePurpose.Normal && thresholds.All(t => t.EffectiveFrom > x.I.InvoiceDate)).ToList();
        if (early.Count > 0) notes.Add($"{early.Count} hóa đơn có ngày trước ngưỡng đầu tiên ({thresholds[^1].EffectiveFrom.Vn()}) nên không quét; khai thêm ngưỡng của thời kỳ đó nếu cần.");
        var big = invoices.Where(x => x.I.Purpose == InvoicePurpose.Normal).Select(x => (x.I, x.Partner, Total: x.I.Lines.Sum(l => l.FunctionalAmount + l.VatAmount), Threshold: thresholds.FirstOrDefault(t => t.EffectiveFrom <= x.I.InvoiceDate)))
            .Where(x => x.Threshold is not null && x.Total >= x.Threshold.Amount).ToList();
        if (big.Count == 0) return;
        var vouchers = big.Select(x => x.I.VoucherId).ToList();
        // Khoản nợ của hóa đơn được tất toán bởi dòng Nợ nào, và chứng từ của dòng đó chi từ quỹ tiền mặt bao nhiêu phần.
        var paid = await (from s in db.SettlementAllocations.AsNoTracking() join c in db.JournalLines on s.CreditLineId equals c.Id join ce in db.JournalEntries on c.JournalEntryId equals ce.Id join d in db.JournalLines on s.DebitLineId equals d.Id
                          where s.CompanyId == ctx.CompanyId && s.VoidedAt == null && vouchers.Contains(ce.VoucherId) select new { Invoice = ce.VoucherId, Payment = d.JournalEntryId, s.Amount }).ToListAsync();
        var entries = paid.Select(p => p.Payment).Distinct().ToList();
        var credits = (await (from l in db.JournalLines.AsNoTracking() join a in db.Accounts on l.AccountId equals a.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id where entries.Contains(l.JournalEntryId) && l.Side == Side.Credit
                              select new { l.JournalEntryId, e.VoucherNumber, a.CashKind, l.Amount }).ToListAsync()).ToLookup(c => c.JournalEntryId);
        var decimals = await ManagementLedger.DecimalsAsync(db, ctx.CompanyId);
        var adjustments = invoices.Where(x => x.I.AdjustsInvoiceId is not null).ToLookup(x => x.I.AdjustsInvoiceId!.Value, x => x.I);
        foreach (var (i, partner, total, threshold) in big.OrderBy(x => x.I.PostingDate).ThenBy(x => x.I.Number, StringComparer.Ordinal))
        {
            var cash = 0m;
            var numbers = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var p in paid.Where(p => p.Invoice == i.VoucherId))
            {
                var (all, fund) = (credits[p.Payment].Sum(c => c.Amount), credits[p.Payment].Where(c => c.CashKind == CashKind.Cash).Sum(c => c.Amount));
                if (fund == 0) continue;
                cash += p.Amount * fund / all;
                numbers.Add(credits[p.Payment].First().VoucherNumber);
            }
            if (cash <= 0) continue;
            var before = i.Lines.Sum(l => l.FunctionalAmount) + adjustments[i.Id].Sum(a => (a.Purpose is InvoicePurpose.Return or InvoicePurpose.Discount ? -1 : 1) * a.Lines.Sum(l => l.FunctionalAmount));
            var amount = MoneyMath.Round(before * Math.Min(1, cash / total), decimals);
            if (amount <= 0) continue;
            add("CashPayment", i.VoucherId!.Value, i.Number, i.PostingDate, $"{partner}, hóa đơn {i.InvoiceSeries}/{i.InvoiceNo} ngày {i.InvoiceDate.Vn()}", amount,
                $"Tổng thanh toán {total.Vn()} từ ngưỡng {threshold!.Amount.Vn()} (áp dụng từ {threshold.EffectiveFrom.Vn()}) nhưng trả tiền mặt {MoneyMath.Round(cash, decimals).Vn()} ở {string.Join(", ", numbers)}; số gợi ý là phần tiền hàng chưa thuế tương ứng", "hóa đơn trả tiền mặt");
        }
    }

    // ------------------------------------------------------------------ khoản chi không có hóa đơn

    /// <summary>Dòng Nợ của chứng từ đã ghi sổ để người dùng đánh dấu khoản chi không có hóa đơn: bỏ tài khoản tiền, công nợ và thuế đầu vào.</summary>
    public async Task<IReadOnlyList<NoInvoiceRow>> NoInvoiceLinesAsync(SessionContext ctx, DateOnly from, DateOnly to, Guid? accountId = null, bool markedOnly = false)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.VoucherCreate);
        var vat = await TaxAccrual.AccountsAsync(db, ctx.CompanyId, VatOffsetService.InputRole);
        var root = accountId is { } id ? VatOffsetService.Subtree(await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToListAsync(), id).Select(a => a.Id).ToList() : null;
        var rows = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id join a in db.Accounts on l.AccountId equals a.Id
                          join p in db.BusinessPartners on l.PartnerId equals (Guid?)p.Id into ps from p in ps.DefaultIfEmpty() join m in db.TaxLineMarks.Where(m => m.Kind == TaxLineMarkKind.NoInvoice && m.VoidedAt == null) on l.Id equals m.JournalLineId into ms from m in ms.DefaultIfEmpty()
                          where l.CompanyId == ctx.CompanyId && l.Side == Side.Debit && l.PostingDate >= @from && l.PostingDate <= to && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null && a.CashKind == CashKind.None && a.OpenItemNature == OpenItemNature.None && !vat.Contains(l.AccountId)
                                && v.VoucherType != VoucherTypes.Closing && v.VoucherType != VoucherTypes.OpeningBalance && v.VoucherType != VoucherTypes.RegimeConversion && (root == null || root.Contains(l.AccountId)) && (!markedOnly || m != null)
                          orderby l.PostingDate, e.VoucherNumber, l.LineNo
                          select new NoInvoiceRow(l.Id, m == null ? null : m.Id, e.VoucherNumber, v.Id, l.PostingDate, a.Code, a.Name, p == null ? null : p.Code + " " + p.Name, l.Description ?? v.Description, l.Amount, m == null ? null : m.Note)).Take(NoInvoiceLimit + 1).ToListAsync();
        return rows.Count > NoInvoiceLimit ? throw new DomainException(ErrorCodes.ValidationFailed, $"Khoảng này có hơn {NoInvoiceLimit} dòng; thu hẹp ngày hoặc chọn tài khoản.") : rows;
    }

    public const int NoInvoiceLimit = 2000;

    public async Task MarkNoInvoiceAsync(SessionContext ctx, Guid journalLineId, bool marked, string? note)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.VoucherCreate, Permissions.ConfigManage);
        note = TaxText.Optional(note, 500);
        await db.InTransactionAsync(async () =>
        {
            var line = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id where l.Id == journalLineId && l.CompanyId == ctx.CompanyId
                              select new { l.Side, v.Number, v.Status, v.ReversesVoucherId }).FirstOrDefaultAsync() ?? throw new DomainException(ErrorCodes.NotFound, "Dòng sổ cái không tồn tại.");
            var old = await db.TaxLineMarks.FirstOrDefaultAsync(m => m.JournalLineId == journalLineId && m.Kind == TaxLineMarkKind.NoInvoice && m.VoidedAt == null);
            if (marked == old is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, marked ? "Dòng này đã được đánh dấu." : "Dòng này chưa được đánh dấu.");
            if (marked)
            {
                if (line.Side != Side.Debit || line.Status != VoucherStatus.Posted || line.ReversesVoucherId is not null) throw new DomainException(ErrorCodes.ValidationFailed, $"Chỉ đánh dấu được dòng ghi Nợ của chứng từ còn hiệu lực (chứng từ {line.Number}).");
                db.TaxLineMarks.Add(new TaxLineMark { Id = Ids.New(), CompanyId = ctx.CompanyId, JournalLineId = journalLineId, Kind = TaxLineMarkKind.NoInvoice, Note = note, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
            }
            else (old!.VoidedAt, old.VoidedBy, old.VoidReason) = (clock.UtcNow, ctx.UserId, note ?? "Gỡ đánh dấu");
            await audit.AppendAsync(ctx.CompanyId, ctx, marked ? "tax.cit.no_invoice" : "tax.cit.no_invoice_off", "journal_line", journalLineId.ToString(), new { line.Number, note });
            await db.SaveChangesAsync();
        });
    }
}
