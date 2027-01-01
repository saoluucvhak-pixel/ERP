using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

public sealed partial class AssetService
{
    /// <summary>
    /// Mã các thẻ còn phải ghi khấu hao, phân bổ trong kỳ vào một trong các tài khoản đã cho mà kỳ đó chưa chạy. Dùng đúng bảng xem trước của lần chạy khấu hao,
    /// nên thẻ hết giá trị, đang ngừng trích, hoặc ghi theo quý, năm mà chưa đến kỳ ghi không bị nêu. Trống khi kỳ đã chạy.
    /// </summary>
    internal async Task<IReadOnlyList<string>> PendingExpenseAsync(Guid companyId, AccountingPeriod period, IReadOnlySet<Guid> accounts)
    {
        if (accounts.Count == 0) return [];
        // Các kỳ chạy liền nhau: đã có lần chạy ở kỳ này hoặc kỳ sau thì kỳ này không còn gì để chạy.
        if (await LastActiveRunAsync(companyId) is { } last && last.PeriodStart >= period.StartDate) return [];
        if (!await db.LongTermAssets.AsNoTracking().AnyAsync(a => a.CompanyId == companyId && a.Status == AssetStatus.Active && a.ScheduleStartDate <= period.EndDate)) return [];
        var (plan, _) = await PlanRunAsync(companyId, period);
        var expense = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == companyId && a.Status == AssetStatus.Active).ToDictionaryAsync(a => a.Id, a => a.ExpenseAccountId);
        var splits = (await db.AssetExpenseSplits.AsNoTracking().Where(s => s.CompanyId == companyId && s.EffectiveFrom <= period.StartDate).ToListAsync()).GroupBy(s => s.AssetId)
            .ToDictionary(g => g.Key, g => g.GroupBy(s => s.EffectiveFrom).OrderByDescending(x => x.Key).First().Select(s => s.ExpenseAccountId).ToHashSet());
        return plan.Rows.Where(r => r.Amount != 0 ? r.Parts.Any(p => accounts.Contains(p.AccountId))
                : r.AwaitingUnits && (splits.TryGetValue(r.AssetId, out var own) ? own.Overlaps(accounts) : accounts.Contains(expense[r.AssetId])))
            .Select(r => r.Code).ToList();
    }

    /// <summary>
    /// Khấu hao TSCĐ đã ghi thẳng vào một tài khoản (không qua 627) trong khoảng ngày ghi sổ: các lần chạy còn hiệu lực và số trích khi ghi giảm.
    /// Giá trị còn lại khi thanh lý không nằm trong dòng khấu hao nên không được tính.
    /// </summary>
    internal static async Task<decimal> DepreciationIntoAsync(HakDbContext db, Guid companyId, Guid accountId, DateOnly start, DateOnly end)
    {
        var entries = await (from e in db.DepreciationEntries join a in db.LongTermAssets on e.AssetId equals a.Id
                             let postedOn = e.IsDisposal && a.DisposalDate != null ? a.DisposalDate.Value : e.PeriodEnd
                             where e.CompanyId == companyId && e.VoidedAt == null && a.Class == AssetClass.FixedAsset && postedOn >= start && postedOn <= end
                             select new { e.Id, e.Amount, a.ExpenseAccountId }).AsNoTracking().ToListAsync();
        if (entries.Count == 0) return 0;
        var ids = entries.Select(e => e.Id).ToList();
        var splits = (await db.DepreciationEntrySplits.AsNoTracking().Where(s => ids.Contains(s.EntryId)).ToListAsync()).ToLookup(s => s.EntryId);
        return entries.Sum(e => splits[e.Id].Any() ? splits[e.Id].Where(s => s.ExpenseAccountId == accountId).Sum(s => s.Amount) : e.ExpenseAccountId == accountId ? e.Amount : 0);
    }
}
