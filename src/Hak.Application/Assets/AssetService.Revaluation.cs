using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

/// <summary>Kết quả đánh giá lại một tài sản cần đưa vào sổ. Remaining: số tháng còn lại, hoặc sản lượng còn lại với thẻ theo sản lượng; trống là giữ thời gian còn lại của thẻ.</summary>
internal sealed record RevaluationTarget(Guid AssetId, decimal BookCost, decimal BookWear, decimal NewCost, decimal? NewWear, decimal? Remaining);
internal sealed record RevaluationItem(LongTermAsset Asset, AssetRevaluation Row);
internal sealed record RevaluationPlan(List<RevaluationItem> Items, List<string> Problems, List<string> Notes);

/// <summary>Đánh giá lại TSCĐ trong phép tính của thẻ: chỉ các lần có chứng từ đang Đã ghi sổ mới có hiệu lực.</summary>
public sealed partial class AssetService
{
    /// <summary>Các lần đánh giá lại đang có hiệu lực của công ty, theo thẻ, cũ trước mới sau.</summary>
    internal static async Task<ILookup<Guid, AssetRevaluation>> RevaluationsAsync(HakDbContext db, Guid companyId)
        => (await (from r in db.AssetRevaluations join v in db.Vouchers on r.VoucherId equals v.Id
                   where r.CompanyId == companyId && v.Status == VoucherStatus.Posted select r).AsNoTracking().ToListAsync())
            .OrderBy(r => r.Date).ThenBy(r => r.CreatedAt).ToLookup(r => r.AssetId);

    /// <summary>Thẻ như đang tính khấu hao đến <paramref name="through"/>: thẻ gốc, hoặc theo lần đánh giá lại gần nhất đã bắt đầu.</summary>
    internal static LongTermAsset Stage(LongTermAsset a, IEnumerable<AssetRevaluation> revaluations, DateOnly through)
        => revaluations.LastOrDefault(r => r.ScheduleStart <= through) is { } r ? a.After(r) : a;

    /// <summary>Số chứng từ đánh giá lại còn chờ ghi sổ, ngày biên bản đến hết <paramref name="to"/>.</summary>
    private Task<string?> PendingRevaluationAsync(Guid companyId, Guid? assetId, DateOnly to)
        => (from r in db.AssetRevaluations join v in db.Vouchers on r.VoucherId equals v.Id
            where r.CompanyId == companyId && r.Date <= to && (assetId == null || r.AssetId == assetId)
                  && (v.Status == VoucherStatus.Draft || v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved)
            orderby r.Date select (string?)v.Number).FirstOrDefaultAsync();

    /// <summary>
    /// Tính lại từng thẻ cho một biên bản đánh giá lại và nêu mọi lý do chưa đưa vào sổ được. Dùng cho xem trước, lập nháp và mọi bước duyệt, ghi sổ của chứng từ.
    /// Kỳ của ngày biên bản chưa chạy khấu hao thì cả kỳ đó tính theo giá trị mới; đã chạy thì biên bản phải lập đúng ngày cuối kỳ và giá trị mới áp từ kỳ sau.
    /// </summary>
    internal async Task<RevaluationPlan> PlanRevaluationAsync(Guid companyId, DateOnly date, IReadOnlyList<RevaluationTarget> targets, Guid? ownVoucherId)
    {
        var (problems, notes, items) = (new List<string>(), new List<string>(), new List<RevaluationItem>());
        var plan = new RevaluationPlan(items, problems, notes);
        var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == companyId && p.StartDate <= date && p.EndDate >= date);
        if (period is null) { problems.Add($"Không có kỳ kế toán chứa ngày {date.Vn()}."); return plan; }
        if (period.Status == PeriodStatus.Locked) problems.Add($"Kỳ {period.StartDate:MM/yyyy} đã khóa sổ.");
        var last = await LastActiveRunAsync(companyId);
        var ran = last is not null && last.PeriodEnd >= period.EndDate;
        if (ran && (last!.PeriodEnd > period.EndDate || date != period.EndDate))
        {
            problems.Add(last.PeriodEnd > period.EndDate
                ? $"Đã chạy khấu hao đến {last.PeriodEnd.Vn()}, sau ngày biên bản; hủy các lần chạy của kỳ sau trước khi hạch toán."
                : $"Kỳ {period.StartDate:MM/yyyy} đã chạy khấu hao; hủy lần chạy đó, hoặc lập biên bản vào ngày cuối kỳ {period.EndDate.Vn()}.");
            return plan;
        }
        var start = ran ? period.EndDate.AddDays(1) : period.StartDate;
        if (!ran) notes.Add($"Kỳ {period.StartDate:MM/yyyy} chưa chạy khấu hao nên cả kỳ này tính theo giá trị mới. Muốn tính theo giá trị cũ thì chạy khấu hao trước, rồi lập biên bản ngày cuối kỳ.");

        var ids = targets.Select(t => t.AssetId).ToList();
        var assets = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == companyId && ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var revalued = await RevaluationsAsync(db, companyId);
        var values = await ValuesAsync(companyId, date);
        var waiting = await (from r in db.AssetRevaluations join v in db.Vouchers on r.VoucherId equals v.Id
                             where r.CompanyId == companyId && ids.Contains(r.AssetId) && r.VoucherId != ownVoucherId
                                   && (v.Status == VoucherStatus.Draft || v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved)
                             select new { r.AssetId, v.Number }).AsNoTracking().ToListAsync();
        var stages = targets.Where(t => assets.ContainsKey(t.AssetId)).Select(t => Stage(assets[t.AssetId], revalued[t.AssetId], start.AddDays(-1))).ToDictionary(a => a.Id);
        var booked = await BookedAsync(companyId, stages.Values.ToList());
        var units = await UnitsThroughAsync(companyId, stages.Values.Where(a => a.Method == DepreciationMethod.UnitsOfProduction).ToList(), start.AddDays(-1));
        var dp = await DecimalsAsync(companyId);
        foreach (var t in targets)
        {
            if (!stages.TryGetValue(t.AssetId, out var a)) { problems.Add("Có tài sản không thuộc công ty này."); continue; }
            void Bad(string text) => problems.Add($"{a.Code}: {text}");
            if (a.Status != AssetStatus.Active) { Bad("thẻ chưa ghi tăng hoặc đã ghi giảm."); continue; }
            if (waiting.FirstOrDefault(w => w.AssetId == a.Id) is { } other) Bad($"còn chứng từ đánh giá lại {other.Number} chưa ghi sổ.");
            if (revalued[a.Id].LastOrDefault() is { } later && (later.Date > date || later.ScheduleStart > start)) Bad($"đã đánh giá lại ngày {later.Date.Vn()}, sau biên bản này.");
            if (!values.TryGetValue(a.Id, out var book)) { Bad($"không có trên sổ ngày {date.Vn()}."); continue; }
            if (book.Cost != t.BookCost || book.Accumulated != t.BookWear)
            {
                Bad($"giá trị ghi sổ ngày {date.Vn()} nay là nguyên giá {book.Cost.Vn()}, hao mòn {book.Accumulated.Vn()}, khác biên bản; hủy biên bản rồi lập lại.");
                continue;
            }
            if (a.ScheduleStartDate < start && last?.PeriodEnd != start.AddDays(-1)) { Bad($"chưa chạy khấu hao đến hết ngày {start.AddDays(-1).Vn()}."); continue; }
            var due = DepreciationCalculator.Target(a, start.AddDays(-1), dp, units.GetValueOrDefault(a.Id)) - booked.GetValueOrDefault(a.Id);
            if (due != 0) { Bad($"thẻ ghi sổ {(a.AllocationFrequency == AllocationFrequency.Quarterly ? "theo quý" : "theo năm")}, còn {due.Vn()} khấu hao đến {start.AddDays(-1).Vn()} chưa ghi; lập biên bản sau kỳ ghi sổ gần nhất."); continue; }

            var row = new AssetRevaluation
            {
                Id = Ids.New(), CompanyId = companyId, AssetId = a.Id, Date = date, OldCost = book.Cost, OldWear = book.Accumulated, NewCost = t.NewCost, NewWear = t.NewWear ?? book.Accumulated,
                ScheduleStart = a.ScheduleStartDate > start ? a.ScheduleStartDate : start,
            };
            if (row.CostChange == 0 && row.WearChange == 0) { notes.Add($"{a.Code}: giá đánh giá lại bằng giá ghi sổ, không có bút toán."); continue; }
            if (row.WearChange != 0 && a.AccumulatedAccountId is null) { Bad("thẻ không có tài khoản hao mòn nên không điều chỉnh hao mòn được."); continue; }
            var left = row.NewCost - row.NewWear;
            if (left < 0) { Bad($"hao mòn {row.NewWear.Vn()} lớn hơn nguyên giá đánh giá lại {row.NewCost.Vn()}."); continue; }
            if (left < a.ResidualValue) { Bad($"giá trị còn lại mới {left.Vn()} thấp hơn giá trị thu hồi ước tính {a.ResidualValue.Vn()} ghi trên thẻ."); continue; }

            var monthly = a.Method is DepreciationMethod.StraightLine or DepreciationMethod.DecliningBalance;
            if (t.Remaining is { } r && (r <= 0 || (a.Method != DepreciationMethod.UnitsOfProduction && (r != decimal.Truncate(r) || r > 1200))))
            { Bad(a.Method == DepreciationMethod.UnitsOfProduction ? "sản lượng còn lại phải lớn hơn 0." : "số tháng còn lại là số nguyên từ 1 đến 1.200."); continue; }
            var more = left > a.ResidualValue;   // còn phần phải khấu hao thì phải còn thời gian
            if (monthly)
            {
                var months = t.Remaining is { } m ? (int)m : DepreciationCalculator.MonthsLeft(a, row.ScheduleStart);
                if (months == 0 && more) { Bad("thẻ đã hết thời gian khấu hao; nhập số tháng sử dụng còn lại sau đánh giá lại."); items.Add(new(a, row)); continue; }
                row.RemainingMonths = Math.Max(1, months);
                if (a.Method == DepreciationMethod.DecliningBalance) row.DecliningFactor = DepreciationCalculator.FactorFor(a, row.RemainingMonths.Value);
            }
            else if (a.Method == DepreciationMethod.TimeBased)
            {
                row.ScheduleEnd = t.Remaining is { } m ? row.ScheduleStart.AddMonths((int)m).AddDays(-1) : a.ScheduleEndDate;
                if (row.ScheduleEnd < row.ScheduleStart)
                {
                    if (more) { Bad("thẻ đã hết thời gian phân bổ; nhập số tháng sử dụng còn lại sau đánh giá lại."); items.Add(new(a, row)); continue; }
                    row.ScheduleEnd = row.ScheduleStart;
                }
            }
            else
            {
                var units0 = t.Remaining ?? a.TotalUnits!.Value - units.GetValueOrDefault(a.Id);
                if (units0 <= 0 && more) { Bad("thẻ đã hết sản lượng dự kiến; nhập sản lượng còn lại sau đánh giá lại."); items.Add(new(a, row)); continue; }
                row.RemainingUnits = Math.Max(MoneyMath.Round(units0, MoneyMath.StorageScale), 0.0001m);
            }
            items.Add(new(a, row));
        }
        return plan;
    }
}
