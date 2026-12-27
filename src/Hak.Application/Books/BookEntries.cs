using Hak.Application.Accounting;
using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Books;

internal sealed record BookLine(Guid Id, Guid EntryId, Guid AccountId, Side Side, decimal Amount, DateOnly PostingDate, DateOnly DocumentDate, string Number, Guid VoucherId, string VoucherType, Guid? ReversesVoucherId, int LineNo, string? Description)
{
    /// <summary>Số có dấu: bên Nợ dương.</summary>
    public decimal Signed => Side == Side.Debit ? Amount : -Amount;
}

/// <summary>Các bút toán có đụng tới một nhóm tài khoản, và cách chia một dòng theo tài khoản đối ứng.</summary>
internal static class BookEntries
{
    /// <summary>Tài khoản đã chọn và mọi tài khoản con.</summary>
    public static HashSet<Guid> Family(IReadOnlyDictionary<Guid, AccountLabel> labels, params Guid[] roots)
    {
        bool Under(Guid id) { for (Guid? p = id; p is { } x && labels.TryGetValue(x, out var a); p = a.ParentId) if (roots.Contains(x)) return true; return false; }
        return labels.Keys.Where(Under).ToHashSet();
    }

    public static async Task<HashSet<Guid>> RoleAsync(HakDbContext db, Guid companyId, params string[] codes)
        => (await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && codes.Contains(m.RoleCode)).Select(m => m.AccountId).ToListAsync()).ToHashSet();

    /// <summary>Toàn bộ dòng của các bút toán phát sinh có dòng thuộc nhóm tài khoản, xếp theo ngày, số chứng từ, dòng.</summary>
    public static async Task<List<IGrouping<Guid, BookLine>>> LoadAsync(HakDbContext db, SessionContext ctx, DateOnly from, DateOnly to, IReadOnlyCollection<Guid> family)
    {
        var reversed = await OpeningEntries.ReversalIdsAsync(db, ctx.CompanyId);
        var ids = family.ToList();
        var movements = LedgerQueryService.Movements(db, ctx, from, to, reversed);
        return await ReadAsync(db, movements.Where(l => db.JournalLines.Any(x => x.JournalEntryId == l.JournalEntryId && ids.Contains(x.AccountId))));
    }

    public static async Task<List<IGrouping<Guid, BookLine>>> ReadAsync(HakDbContext db, IQueryable<Domain.Ledger.JournalLine> source)
    {
        var lines = await (from l in source
                           join e in db.JournalEntries on l.JournalEntryId equals e.Id
                           join v in db.Vouchers on e.VoucherId equals v.Id
                           select new BookLine(l.Id, l.JournalEntryId, l.AccountId, l.Side, l.Amount, l.PostingDate, v.VoucherDate, e.VoucherNumber, e.VoucherId, e.VoucherType, v.ReversesVoucherId, l.LineNo, l.Description ?? e.Description)).AsNoTracking().ToListAsync();
        return lines.OrderBy(l => l.PostingDate).ThenBy(l => l.Number, StringComparer.Ordinal).ThenBy(l => l.EntryId).ThenBy(l => l.LineNo).GroupBy(l => l.EntryId).ToList();
    }

    /// <summary>Chia số tiền của một dòng cho các tài khoản ở bên kia của bút toán theo tỷ lệ; tổng các phần đúng bằng số tiền của dòng.</summary>
    public static List<(Guid AccountId, decimal Amount)> Counters(BookLine line, IEnumerable<BookLine> entry)
    {
        var other = entry.Where(l => l.Side != line.Side).GroupBy(l => l.AccountId).Select(g => (g.Key, Sum: g.Sum(l => l.Amount))).ToList();
        var total = other.Sum(o => o.Sum);
        if (total == 0) return [];
        var dp = 0;
        while (dp < MoneyMath.StorageScale && (!MoneyMath.HasAtMostDecimals(line.Amount, dp) || other.Any(o => !MoneyMath.HasAtMostDecimals(o.Sum, dp)))) dp++;
        var (left, result) = (line.Amount, new List<(Guid, decimal)>());
        for (var i = 0; i < other.Count; i++)
        {
            var share = i == other.Count - 1 ? left : MoneyMath.Round(line.Amount * other[i].Sum / total, dp);
            left -= share;
            if (share != 0) result.Add((other[i].Key, share));
        }
        return result;
    }

    public static string CounterText(BookLine line, IEnumerable<BookLine> entry, IReadOnlyDictionary<Guid, AccountLabel> labels)
        => string.Join(", ", entry.Where(l => l.Side != line.Side).Select(l => labels[l.AccountId].Code).Distinct().OrderBy(c => c, StringComparer.Ordinal));
}
