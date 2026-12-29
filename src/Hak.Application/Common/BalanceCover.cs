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

    /// <summary>Chứng từ đã ghi sổ gần nhất của các nguồn này ở sau ngày <paramref name="after"/>.</summary>
    public static async Task<(string Number, DateOnly Date)?> LatestPostedAsync(HakDbContext db, Guid companyId, IReadOnlyCollection<string> sources, DateOnly after)
        => await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.SourceSystem != null && sources.Contains(v.SourceSystem) && v.PostingDate > after && v.Status == VoucherStatus.Posted)
            .OrderByDescending(v => v.PostingDate).Select(v => new { v.Number, v.PostingDate }).FirstOrDefaultAsync() is { } v ? (v.Number, v.PostingDate) : null;
}
