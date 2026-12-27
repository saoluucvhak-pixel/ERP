using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Accounting;

/// <summary>Một dòng Nhật ký chung. RowNo là số thứ tự dòng đếm từ đầu năm tài chính; Sổ Cái dẫn về số này.</summary>
public sealed record JournalBookRow(int RowNo, DateOnly PostingDate, DateOnly DocumentDate, string VoucherType, string VoucherNumber, Guid VoucherId, int LineNo,
    string AccountCode, string? PartnerCode, decimal Debit, decimal Credit, string? Description);

/// <summary>Sổ Nhật ký chung (S03a). Carried: số cộng từ đầu năm đến trước ngày đầu của khoảng xem.</summary>
public sealed record JournalBook(DateOnly From, DateOnly To, DateOnly YearStart, decimal CarriedDebit, decimal CarriedCredit, IReadOnlyList<JournalBookRow> Rows, decimal TotalDebit, decimal TotalCredit);

public sealed record MainLedgerRow(int RowNo, DateOnly PostingDate, DateOnly DocumentDate, string VoucherNumber, Guid VoucherId, string? Description, string CounterAccounts, decimal Debit, decimal Credit);

/// <summary>Sổ Cái của một tài khoản, gồm cả tài khoản con (S03b). Số dư lấy từ bảng cân đối phát sinh cùng kỳ nên hai bên luôn khớp; Quarter là lũy kế từ đầu quý chứa ngày cuối.</summary>
public sealed record MainLedger(string AccountCode, string AccountName, DateOnly From, DateOnly To, DateOnly YearStart, decimal OpeningDebit, decimal OpeningCredit, IReadOnlyList<MainLedgerRow> Rows,
    decimal TotalDebit, decimal TotalCredit, decimal ClosingDebit, decimal ClosingCredit, DateOnly QuarterStart, decimal QuarterDebit, decimal QuarterCredit);

public sealed partial class LedgerQueryService
{
    private sealed record NumberedLine(int RowNo, Guid EntryId, Guid AccountId, Side Side, decimal Amount, DateOnly PostingDate, DateOnly DocumentDate, string VoucherType, string VoucherNumber, Guid VoucherId,
        int LineNo, string? PartnerCode, string? Description);

    public async Task<JournalBook> GeneralJournalAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var year = await BookYearAsync(db, ctx, from, to);
        var reversed = await OpeningEntries.ReversalIdsAsync(db, ctx.CompanyId);
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        var carried = await SumBySideAsync(Movements(ctx, year.StartDate, from.AddDays(-1), reversed));
        var rows = (await NumberedLinesAsync(ctx, year, from, to, reversed)).Select(l => new JournalBookRow(l.RowNo, l.PostingDate, l.DocumentDate, l.VoucherType, l.VoucherNumber, l.VoucherId, l.LineNo, labels[l.AccountId].Code, l.PartnerCode,
            l.Side == Side.Debit ? l.Amount : 0, l.Side == Side.Credit ? l.Amount : 0, l.Description)).ToList();
        return new JournalBook(from, to, year.StartDate, carried.Where(s => s.Side == Side.Debit).Sum(s => s.Total), carried.Where(s => s.Side == Side.Credit).Sum(s => s.Total),
            rows, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit));
    }

    public async Task<MainLedger> MainLedgerAsync(SessionContext ctx, Guid accountId, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var year = await BookYearAsync(db, ctx, from, to);
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        if (!labels.TryGetValue(accountId, out var account)) throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản không tồn tại.");
        bool Under(Guid id) { var p = (Guid?)id; while (p is { } x && labels.TryGetValue(x, out var a)) { if (x == accountId) return true; p = a.ParentId; } return false; }
        var family = labels.Keys.Where(Under).ToHashSet();
        var reversed = await OpeningEntries.ReversalIdsAsync(db, ctx.CompanyId);

        var all = await NumberedLinesAsync(ctx, year, from, to, reversed);
        var counters = all.GroupBy(l => (l.EntryId, l.Side)).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(l => labels[l.AccountId].Code).Distinct().OrderBy(c => c, StringComparer.Ordinal)));
        var rows = all.Where(l => family.Contains(l.AccountId)).Select(l => new MainLedgerRow(l.RowNo, l.PostingDate, l.DocumentDate, l.VoucherNumber, l.VoucherId, l.Description,
            counters.GetValueOrDefault((l.EntryId, l.Side == Side.Debit ? Side.Credit : Side.Debit), ""), l.Side == Side.Debit ? l.Amount : 0, l.Side == Side.Credit ? l.Amount : 0)).ToList();

        var tb = await TrialBalanceAsync(ctx, from, to, rollup: true);
        var balance = tb.Rows.Concat(tb.Groups).Where(r => r.AccountId == accountId).ToList();
        var quarter = year.StartDate;
        while (quarter.AddMonths(3) <= to) quarter = quarter.AddMonths(3);
        var sums = (await SumBySideAsync(Movements(ctx, quarter, to, reversed))).Where(s => family.Contains(s.AccountId)).ToList();
        return new MainLedger(account.Code, account.Name, from, to, year.StartDate, balance.Sum(r => r.OpeningDebit), balance.Sum(r => r.OpeningCredit), rows, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit),
            balance.Sum(r => r.ClosingDebit), balance.Sum(r => r.ClosingCredit), quarter, sums.Where(s => s.Side == Side.Debit).Sum(s => s.Total), sums.Where(s => s.Side == Side.Credit).Sum(s => s.Total));
    }

    /// <summary>Sổ mở theo từng năm tài chính, vì số thứ tự dòng và số cộng mang sang đếm từ đầu năm.</summary>
    internal static async Task<FiscalYear> BookYearAsync(Hak.Data.HakDbContext db, SessionContext ctx, DateOnly from, DateOnly to)
    {
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var year = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(y => y.CompanyId == ctx.CompanyId && y.StartDate <= from && y.EndDate >= to);
        return year ?? throw new DomainException(ErrorCodes.ValidationFailed, "Sổ này mở theo từng năm tài chính. Chọn khoảng ngày nằm trong một năm tài chính đã khai.");
    }

    /// <summary>Các dòng phát sinh: không gồm số dư đầu kỳ, bút toán đảo số dư đầu kỳ và bút toán tách số dư khi chuyển chế độ, giống cột phát sinh của bảng cân đối.</summary>
    private IQueryable<Domain.Ledger.JournalLine> Movements(SessionContext ctx, DateOnly from, DateOnly to, IReadOnlyCollection<Guid> reversed) => Movements(db, ctx, from, to, reversed);

    internal static IQueryable<Domain.Ledger.JournalLine> Movements(Hak.Data.HakDbContext db, SessionContext ctx, DateOnly from, DateOnly to, IReadOnlyCollection<Guid> reversed)
        => db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && l.PostingDate >= from && l.PostingDate <= to && !reversed.Contains(l.JournalEntryId)
            && !db.JournalEntries.Any(e => e.Id == l.JournalEntryId && (e.VoucherType == VoucherTypes.OpeningBalance || e.VoucherType == VoucherTypes.RegimeConversion)));

    private async Task<List<NumberedLine>> NumberedLinesAsync(SessionContext ctx, FiscalYear year, DateOnly from, DateOnly to, IReadOnlyCollection<Guid> reversed)
    {
        var before = from == year.StartDate ? 0 : await Movements(ctx, year.StartDate, from.AddDays(-1), reversed).CountAsync();
        var source = Movements(ctx, from, to, reversed);
        var lines = await (from l in source
                           join e in db.JournalEntries on l.JournalEntryId equals e.Id
                           join v in db.Vouchers on e.VoucherId equals v.Id
                           join p in db.BusinessPartners on l.PartnerId equals (Guid?)p.Id into pj
                           from p in pj.DefaultIfEmpty()
                           select new { l.JournalEntryId, l.AccountId, l.Side, l.Amount, l.PostingDate, v.VoucherDate, e.VoucherType, e.VoucherNumber, e.VoucherId, l.LineNo, PartnerCode = p == null ? null : p.Code, l.Description }).ToListAsync();
        // Xếp ở máy chủ ứng dụng để hai loại cơ sở dữ liệu cho cùng một số thứ tự; trong một chứng từ, tài khoản ghi Nợ đứng trước.
        return lines.OrderBy(l => l.PostingDate).ThenBy(l => l.VoucherNumber, StringComparer.Ordinal).ThenBy(l => l.JournalEntryId).ThenByDescending(l => (int)l.Side).ThenBy(l => l.LineNo)
            .Select((l, i) => new NumberedLine(before + i + 1, l.JournalEntryId, l.AccountId, l.Side, l.Amount, l.PostingDate, l.VoucherDate, l.VoucherType, l.VoucherNumber, l.VoucherId, l.LineNo, l.PartnerCode, l.Description)).ToList();
    }
}
