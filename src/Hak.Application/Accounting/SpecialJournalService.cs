using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Ledger;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Accounting;

public sealed record SpecialJournalLine(int LineNo, string AccountCode, string? PartnerCode, decimal Debit, decimal Credit, string? Description);
public sealed record SpecialJournalEntry(DateOnly PostingDate, string VoucherType, string VoucherNumber, Guid VoucherId, string Description, decimal Amount, bool Duplicate,
    SpecialJournal MainJournal, string MainJournalName, IReadOnlyList<SpecialJournal> AlsoIn, IReadOnlyList<SpecialJournalLine> Lines);
public sealed record SpecialJournalBook(SpecialJournal Journal, string Name, IReadOnlyList<SpecialJournalEntry> Entries, decimal Total, int Count, int DuplicateCount);
/// <summary>Đối chiếu: tổng Nhật ký (mọi bút toán đã ghi sổ) = tổng các sổ sau khi loại bút toán trùng.</summary>
public sealed record SpecialJournalReport(DateOnly FromDate, DateOnly ToDate, IReadOnlyList<SpecialJournalBook> Books, decimal JournalTotal, decimal BooksTotal, bool Balanced, int DuplicateEntries);

/// <summary>
/// Sổ nhật ký đặc biệt (bán hàng, mua hàng, thu tiền, chi tiền) và Nhật ký chung của các nghiệp vụ còn lại, lập từ cùng một Nhật ký. Xử lý bút toán trùng theo <see cref="SpecialJournals"/>:
/// mỗi bút toán chỉ tính vào tổng cộng của sổ chính; ở sổ khác hiện kèm dấu "trùng". Không ghi thêm dữ liệu.
/// </summary>
public sealed partial class SpecialJournalService(HakDbContext db)
{
    private sealed record LineData(int LineNo, Guid AccountId, string? PartnerCode, Side Side, decimal Amount, string? Description);
    private sealed record EntryData(Guid Id, DateOnly PostingDate, DateOnly DocumentDate, string VoucherType, string VoucherNumber, Guid VoucherId, string Description, IReadOnlyList<SpecialJournal> Homes, IReadOnlyList<LineData> Lines)
    {
        public SpecialJournal Main => Homes[0];
    }

    private async Task<(List<EntryData> Entries, SpecialJournalContext Context, Dictionary<Guid, Regime.AccountLabel> Labels)> LoadAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        var cid = ctx.CompanyId;
        var money = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == cid && a.CashKind != CashKind.None).Select(a => new { a.Id, a.CashKind }).ToListAsync();
        var inventory = (await db.Items.AsNoTracking().Where(i => i.CompanyId == cid && i.InventoryAccountId != null).Select(i => i.InventoryAccountId!.Value).Distinct().ToListAsync()).ToHashSet();
        var context = new SpecialJournalContext(money.Where(a => a.CashKind == CashKind.Cash).Select(a => a.Id).ToHashSet(), money.Where(a => a.CashKind == CashKind.Bank).Select(a => a.Id).ToHashSet(),
            inventory, await RoleAsync(cid, "SALES_REVENUE"), await RoleAsync(cid, "AP_TRADE", "ADVANCE", "GRNI"));
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == cid).ToDictionaryAsync(p => p.Id, p => p.Code);
        var raw = await (from l in db.JournalLines.AsNoTracking()
                         join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                         join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.Id
                         join o in db.Vouchers.AsNoTracking() on v.ReversesVoucherId equals (Guid?)o.Id into originals
                         from o in originals.DefaultIfEmpty()
                         where l.CompanyId == cid && l.PostingDate >= @from && l.PostingDate <= to
                         select new { e.Id, e.PostingDate, v.VoucherDate, e.VoucherType, ReversedType = o == null ? null : o.VoucherType, e.VoucherNumber, e.VoucherId, e.Description, l.LineNo, l.AccountId, l.PartnerId, l.Side, l.Amount, LineDescription = l.Description }).ToListAsync();
        var entries = raw.GroupBy(r => r.Id).Select(g =>
        {
            var first = g.First();
            var lines = g.OrderBy(r => r.LineNo).Select(r => new LineData(r.LineNo, r.AccountId, r.PartnerId is { } p ? partners.GetValueOrDefault(p) : null, r.Side, r.Amount, r.LineDescription)).ToList();
            var touched = SpecialJournals.Touched(first.VoucherType, lines.Select(l => (l.AccountId, l.Side)).ToList(), context, first.ReversedType);
            return new EntryData(first.Id, first.PostingDate, first.VoucherDate, first.VoucherType, first.VoucherNumber, first.VoucherId, first.Description, touched.Count == 0 ? [SpecialJournal.General] : touched, lines);
        }).OrderBy(e => e.PostingDate).ThenBy(e => e.VoucherNumber, StringComparer.Ordinal).ThenBy(e => e.Id).ToList();
        return (entries, context, await Regime.RegimeResolver.LabelsAsync(db, cid, to));
    }

    private async Task<HashSet<Guid>> RoleAsync(Guid companyId, params string[] codes)
        => (await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && codes.Contains(m.RoleCode)).Select(m => m.AccountId).ToListAsync()).ToHashSet();

    public async Task<SpecialJournalReport> ReportAsync(SessionContext ctx, DateOnly fromDate, DateOnly toDate)
    {
        ctx.Require(Permissions.ReportView);
        var (entries, _, labels) = await LoadAsync(ctx, fromDate, toDate);
        var perJournal = Enum.GetValues<SpecialJournal>().ToDictionary(j => j, _ => new List<SpecialJournalEntry>());
        foreach (var e in entries)
        {
            var lines = e.Lines.Select(l => new SpecialJournalLine(l.LineNo, labels[l.AccountId].Code, l.PartnerCode, l.Side == Side.Debit ? l.Amount : 0, l.Side == Side.Credit ? l.Amount : 0, l.Description)).ToList();
            foreach (var j in e.Homes)
                perJournal[j].Add(new SpecialJournalEntry(e.PostingDate, e.VoucherType, e.VoucherNumber, e.VoucherId, e.Description, lines.Sum(l => l.Debit), j != e.Main, e.Main, SpecialJournals.Name(e.Main), e.Homes.Where(x => x != j).ToList(), lines));
        }
        var books = new[] { SpecialJournal.CashReceipts, SpecialJournal.CashPayments, SpecialJournal.Sales, SpecialJournal.Purchases, SpecialJournal.General }
            .Select(j => new SpecialJournalBook(j, SpecialJournals.Name(j), perJournal[j], perJournal[j].Where(e => !e.Duplicate).Sum(e => e.Amount), perJournal[j].Count(e => !e.Duplicate), perJournal[j].Count(e => e.Duplicate))).ToList();
        var journalTotal = entries.SelectMany(e => e.Lines).Where(l => l.Side == Side.Debit).Sum(l => l.Amount);
        var booksTotal = books.Sum(b => b.Total);
        return new SpecialJournalReport(fromDate, toDate, books, journalTotal, booksTotal, journalTotal == booksTotal, books.Sum(b => b.DuplicateCount));
    }
}
