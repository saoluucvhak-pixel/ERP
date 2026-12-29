using Hak.Data;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Common;

/// <summary>
/// Chứng từ cuối kỳ tính theo số dư lũy kế (kết chuyển, khấu trừ thuế GTGT) chỉ đúng khi số chuyển đi vẫn còn nằm trên tài khoản. Kỳ sau đã chuyển cả phần của kỳ này thì chuyển lần nữa là tính hai lần.
/// </summary>
internal static class BalanceCover
{
    /// <summary>Số dư (Nợ dương, Có âm) sắp chuyển đi khỏi một tài khoản, theo từng đối tượng nếu có.</summary>
    public readonly record struct Taken(Guid AccountId, Guid? PartnerId, decimal Balance);

    /// <summary>Mã tài khoản đầu tiên không còn đủ số dư cùng chiều tại ngày <paramref name="asOf"/>; null là đủ. <paramref name="byPartner"/> false thì xét số dư cả tài khoản.</summary>
    public static async Task<string?> UncoveredAsync(HakDbContext db, Guid companyId, IEnumerable<Taken> taken, DateOnly asOf, bool byPartner)
    {
        var wanted = taken.GroupBy(t => (t.AccountId, Partner: byPartner ? t.PartnerId : null)).Select(g => (g.Key.AccountId, g.Key.Partner, Balance: g.Sum(t => t.Balance))).Where(t => t.Balance != 0).ToList();
        if (wanted.Count == 0) return null;
        var balances = await BalancesAsync(db, companyId, wanted.Select(t => t.AccountId).ToHashSet(), asOf);
        foreach (var (account, partner, amount) in wanted)
        {
            var now = balances.Where(b => b.AccountId == account && (!byPartner || b.PartnerId == partner)).Sum(b => b.Balance);
            if (Math.Sign(now) != Math.Sign(amount) || Math.Abs(now) < Math.Abs(amount)) return await db.Accounts.Where(a => a.Id == account).Select(a => a.Code).FirstAsync();
        }
        return null;
    }

    /// <summary>Số dư của các tài khoản đến hết một ngày, theo từng đối tượng.</summary>
    public static async Task<List<Taken>> BalancesAsync(HakDbContext db, Guid companyId, IReadOnlyCollection<Guid> accounts, DateOnly asOf)
        => (await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == companyId && accounts.Contains(l.AccountId) && l.PostingDate <= asOf)
                .GroupBy(l => new { l.AccountId, l.PartnerId, l.Side }).Select(g => new { g.Key.AccountId, g.Key.PartnerId, g.Key.Side, Total = g.Sum(x => x.Amount) }).ToListAsync())
            .GroupBy(x => (x.AccountId, x.PartnerId)).Select(g => new Taken(g.Key.AccountId, g.Key.PartnerId, g.Sum(x => (int)x.Side * x.Total))).ToList();

    /// <summary>
    /// Số dư đến hết ngày <paramref name="periodEnd"/> có còn nguyên, chưa nằm trong chứng từ kỳ sau đã ghi sổ: chứng từ kỳ sau tính trên số dư lũy kế nên mọi dòng đến hết
    /// <paramref name="periodEnd"/> đã ghi sổ trước lúc ghi chứng từ đó coi như đã được chuyển. Chỉ phần ghi sổ sau đó (ví dụ đảo chứng từ kỳ này rồi lập lại) mới còn chuyển được.
    /// Khác <see cref="UncoveredAsync"/>: không bị đánh lừa khi tài khoản lại có số dư nhờ phát sinh ghi sau chứng từ kỳ sau (cùng ngày hoặc kỳ sau nữa).
    /// Với mỗi tài khoản, xét chứng từ kỳ sau ghi sổ muộn nhất có dòng trên tài khoản đó. Trả về mã tài khoản và chứng từ kỳ sau; null là còn đủ.
    /// </summary>
    public static async Task<(string Code, string Number, DateOnly Date)?> ConsumedAsync(HakDbContext db, Guid companyId, IEnumerable<Taken> taken, IReadOnlyCollection<string> sources, DateOnly periodEnd, bool byPartner)
    {
        var wanted = taken.GroupBy(t => (t.AccountId, Partner: byPartner ? t.PartnerId : null)).Select(g => (g.Key.AccountId, g.Key.Partner, Balance: g.Sum(t => t.Balance))).Where(t => t.Balance != 0).ToList();
        if (wanted.Count == 0) return null;
        var accounts = wanted.Select(t => t.AccountId).ToHashSet();
        var later = await (from l in db.JournalLines.AsNoTracking()
                           join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                           join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.Id
                           where l.CompanyId == companyId && accounts.Contains(l.AccountId) && l.PostingDate > periodEnd && v.Status == VoucherStatus.Posted && v.SourceSystem != null && sources.Contains(v.SourceSystem)
                           select new { l.AccountId, e.PostedAt, v.Number, v.PostingDate }).ToListAsync();
        var last = later.GroupBy(x => x.AccountId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.PostedAt).ThenByDescending(x => x.PostingDate).First());
        foreach (var (account, partner, amount) in wanted)
        {
            if (!last.TryGetValue(account, out var v)) continue;
            // Phần còn chuyển được: các dòng ghi sổ từ lúc ghi chứng từ kỳ sau trở đi. Cùng thời điểm thì không coi là trước, để không chặn nhầm khi không phân biệt được thứ tự.
            var free = (await (from l in db.JournalLines.AsNoTracking()
                               join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                               where l.CompanyId == companyId && l.AccountId == account && (!byPartner || l.PartnerId == partner) && l.PostingDate <= periodEnd && e.PostedAt >= v.PostedAt
                               group l by l.Side into g select new { g.Key, Total = g.Sum(x => x.Amount) }).ToListAsync()).Sum(g => (int)g.Key * g.Total);
            if (Math.Sign(free) != Math.Sign(amount) || Math.Abs(free) < Math.Abs(amount))
                return (await db.Accounts.Where(a => a.Id == account).Select(a => a.Code).FirstAsync(), v.Number, v.PostingDate);
        }
        return null;
    }

    /// <summary>Chứng từ đã ghi sổ gần nhất của các nguồn này ở sau ngày <paramref name="after"/>.</summary>
    public static async Task<(string Number, DateOnly Date)?> LatestPostedAsync(HakDbContext db, Guid companyId, IReadOnlyCollection<string> sources, DateOnly after)
        => await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.SourceSystem != null && sources.Contains(v.SourceSystem) && v.PostingDate > after && v.Status == VoucherStatus.Posted)
            .OrderByDescending(v => v.PostingDate).Select(v => new { v.Number, v.PostingDate }).FirstOrDefaultAsync() is { } v ? (v.Number, v.PostingDate) : null;
}
