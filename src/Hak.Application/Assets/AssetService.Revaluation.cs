using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

/// <summary>Kết quả đánh giá lại một tài sản cần đưa vào sổ. Remaining: số tháng còn lại, hoặc sản lượng còn lại với thẻ theo sản lượng; trống là giữ thời gian còn lại của thẻ.</summary>
internal sealed record RevaluationTarget(Guid AssetId, decimal BookCost, decimal BookWear, decimal NewCost, decimal? NewWear, decimal? Remaining);
internal sealed record RevaluationItem(LongTermAsset Asset, AssetValueChange Row);
internal sealed record RevaluationPlan(List<RevaluationItem> Items, List<string> Problems, List<string> Notes);

/// <summary>Số tăng, giảm nguyên giá và hao mòn của thẻ theo ngày ghi sổ.</summary>
internal sealed record AssetCostEvent(DateOnly Date, decimal Cost, decimal Wear);

/// <summary>
/// Mọi điều làm thẻ đang dùng khác thẻ lúc ghi tăng: các lần đánh giá lại, nâng cấp đang có hiệu lực (cũ trước mới sau) và các khoảng ngừng trích.
/// Lần nâng cấp vào sổ theo ngày của từng dòng bút toán nguồn, nên nguyên giá của thẻ khớp sổ cái ở mọi ngày, kể cả ngày nằm giữa ngày ghi sổ và ngày nghiệm thu.
/// </summary>
internal sealed record AssetHistory(IReadOnlyList<AssetValueChange> Changes, IReadOnlyList<AssetCostEvent> Events, IReadOnlyList<DepreciationPause> Pauses)
{
    public static readonly AssetHistory None = new([], [], []);
    public decimal CostTo(DateOnly asOf) => Events.Where(e => e.Date <= asOf).Sum(e => e.Cost);
    public decimal WearTo(DateOnly asOf) => Events.Where(e => e.Date <= asOf).Sum(e => e.Wear);
    public IEnumerable<AssetRevaluation> Revaluations => Changes.OfType<AssetRevaluation>();
    public IEnumerable<AssetImprovement> Improvements => Changes.OfType<AssetImprovement>();
}

internal sealed class AssetHistories(Dictionary<Guid, AssetHistory> rows)
{
    public AssetHistory this[Guid assetId] => rows.GetValueOrDefault(assetId, AssetHistory.None);
    public IEnumerable<AssetValueChange> AllChanges => rows.Values.SelectMany(r => r.Changes);
}

/// <summary>Đánh giá lại, nâng cấp và tạm dừng TSCĐ trong phép tính của thẻ: đánh giá lại chỉ có hiệu lực khi chứng từ đang Đã ghi sổ; nâng cấp và tạm dừng khi chưa hủy.</summary>
public sealed partial class AssetService
{
    /// <summary>Lịch sử giá trị và tạm dừng của các thẻ trong công ty. Nơi nào đọc nguyên giá, hao mòn, lịch khấu hao phải đi qua đây và <see cref="Stage"/>.</summary>
    internal static async Task<AssetHistories> HistoryAsync(HakDbContext db, Guid companyId)
    {
        var revaluations = await (from r in db.AssetRevaluations join v in db.Vouchers on r.VoucherId equals v.Id
                                  where r.CompanyId == companyId && v.Status == VoucherStatus.Posted select r).AsNoTracking().ToListAsync();
        var improvements = await db.AssetImprovements.AsNoTracking().Where(x => x.CompanyId == companyId && x.VoidedAt == null).ToListAsync();
        var sources = (await (from x in db.AssetImprovementSources join i in db.AssetImprovements on x.ImprovementId equals i.Id join l in db.JournalLines on x.JournalLineId equals l.Id
                              where x.CompanyId == companyId && i.VoidedAt == null select new { i.AssetId, l.PostingDate, x.Amount }).AsNoTracking().ToListAsync()).ToLookup(x => x.AssetId);
        var pauses = (await db.AssetSuspensions.AsNoTracking().Where(x => x.CompanyId == companyId && x.PauseDepreciation && x.CancelledAt == null).ToListAsync()).ToLookup(x => x.AssetId);
        var changes = revaluations.Concat<AssetValueChange>(improvements).OrderBy(r => r.Date).ThenBy(r => r.CreatedAt).ToLookup(r => r.AssetId);
        return new(changes.Select(g => g.Key).Union(pauses.Select(g => g.Key)).ToDictionary(id => id, id => new AssetHistory(changes[id].ToList(),
            changes[id].OfType<AssetRevaluation>().Select(r => new AssetCostEvent(r.Date, r.CostChange, r.WearChange)).Concat(sources[id].Select(x => new AssetCostEvent(x.PostingDate, x.Amount, 0))).ToList(),
            pauses[id].OrderBy(x => x.FromDate).Select(x => new DepreciationPause(x.FromDate, x.ResumedDate)).ToList())));
    }

    /// <summary>Thẻ như đang tính khấu hao đến <paramref name="through"/>: thẻ gốc, hoặc theo lần đánh giá lại, nâng cấp gần nhất đã bắt đầu; kèm các khoảng ngừng trích.</summary>
    internal static LongTermAsset Stage(LongTermAsset a, AssetHistory history, DateOnly through)
    {
        var plan = history.Changes.LastOrDefault(r => r.ScheduleStart <= through) is { } r ? a.After(r) : a;
        return history.Pauses.Count == 0 ? plan : plan.With(history.Pauses);
    }

    /// <summary>Phần của từng dòng bút toán đã thành nguyên giá: thẻ đã ghi tăng (trừ <paramref name="except"/>) và các lần nâng cấp còn hiệu lực. Thẻ nháp không giữ chỗ.</summary>
    internal static async Task<Dictionary<Guid, decimal>> CapitalizedAsync(HakDbContext db, IReadOnlyCollection<Guid> lineIds, Guid? except = null)
    {
        var cards = await (from s in db.AssetCostSources join a in db.LongTermAssets on s.AssetId equals a.Id
                           where lineIds.Contains(s.JournalLineId) && a.Id != except && (a.Status == AssetStatus.Active || a.Status == AssetStatus.Disposed) select new { s.JournalLineId, s.Amount }).AsNoTracking().ToListAsync();
        var improved = await (from s in db.AssetImprovementSources join i in db.AssetImprovements on s.ImprovementId equals i.Id
                              where lineIds.Contains(s.JournalLineId) && i.VoidedAt == null select new { s.JournalLineId, s.Amount }).AsNoTracking().ToListAsync();
        return cards.Concat(improved).GroupBy(x => x.JournalLineId).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
    }

    /// <summary>Số chứng từ đánh giá lại còn chờ ghi sổ, ngày biên bản đến hết <paramref name="to"/>.</summary>
    private Task<string?> PendingRevaluationAsync(Guid companyId, Guid? assetId, DateOnly to)
        => (from r in db.AssetRevaluations join v in db.Vouchers on r.VoucherId equals v.Id
            where r.CompanyId == companyId && r.Date <= to && (assetId == null || r.AssetId == assetId)
                  && (v.Status == VoucherStatus.Draft || v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved)
            orderby r.Date select (string?)v.Number).FirstOrDefaultAsync();

    /// <summary>
    /// Tính lại từng thẻ cho một biên bản đánh giá lại và nêu mọi lý do chưa đưa vào sổ được. Dùng cho xem trước, lập nháp và mọi bước duyệt, ghi sổ của chứng từ.
    /// Nâng cấp (<paramref name="improvement"/>) dùng chung phép tính: nguyên giá mới = nguyên giá đang ghi sổ cộng số nâng cấp, hao mòn giữ nguyên, không có chứng từ nháp nên không so giá trị trên biên bản.
    /// Kỳ của ngày biên bản chưa chạy khấu hao thì cả kỳ đó tính theo giá trị mới; đã chạy thì biên bản phải lập đúng ngày cuối kỳ và giá trị mới áp từ kỳ sau.
    /// </summary>
    internal async Task<RevaluationPlan> PlanRevaluationAsync(Guid companyId, DateOnly date, IReadOnlyList<RevaluationTarget> targets, Guid? ownVoucherId, bool improvement = false)
    {
        var paper = improvement ? "lần nâng cấp" : "biên bản";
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
                ? $"Đã chạy khấu hao đến {last.PeriodEnd.Vn()}, sau ngày {paper}; hủy các lần chạy của kỳ sau trước khi hạch toán."
                : $"Kỳ {period.StartDate:MM/yyyy} đã chạy khấu hao; hủy lần chạy đó, hoặc ghi {paper} vào ngày cuối kỳ {period.EndDate.Vn()}.");
            return plan;
        }
        var start = ran ? period.EndDate.AddDays(1) : period.StartDate;
        if (!ran) notes.Add($"Kỳ {period.StartDate:MM/yyyy} chưa chạy khấu hao nên cả kỳ này tính theo giá trị mới. Muốn tính theo giá trị cũ thì chạy khấu hao trước, rồi ghi {paper} ngày cuối kỳ.");

        var ids = targets.Select(t => t.AssetId).ToList();
        var assets = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == companyId && ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var history = await HistoryAsync(db, companyId);
        var values = await ValuesAsync(companyId, date);
        var waiting = await (from r in db.AssetRevaluations join v in db.Vouchers on r.VoucherId equals v.Id
                             where r.CompanyId == companyId && ids.Contains(r.AssetId) && r.VoucherId != ownVoucherId
                                   && (v.Status == VoucherStatus.Draft || v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved)
                             select new { r.AssetId, v.Number }).AsNoTracking().ToListAsync();
        var stages = targets.Where(t => assets.ContainsKey(t.AssetId)).Select(t => Stage(assets[t.AssetId], history[t.AssetId], start.AddDays(-1))).ToDictionary(a => a.Id);
        var booked = await BookedAsync(companyId, stages.Values.ToList());
        var units = await UnitsThroughAsync(companyId, stages.Values.Where(a => a.Method == DepreciationMethod.UnitsOfProduction).ToList(), start.AddDays(-1));
        var dp = await DecimalsAsync(companyId);
        foreach (var t in targets)
        {
            if (!stages.TryGetValue(t.AssetId, out var a)) { problems.Add("Có tài sản không thuộc công ty này."); continue; }
            void Bad(string text) => problems.Add($"{a.Code}: {text}");
            if (a.Status != AssetStatus.Active) { Bad("thẻ chưa ghi tăng hoặc đã ghi giảm."); continue; }
            if (waiting.FirstOrDefault(w => w.AssetId == a.Id) is { } other) Bad($"còn chứng từ đánh giá lại {other.Number} chưa ghi sổ.");
            if (history[a.Id].Changes.LastOrDefault() is { } later && (later.Date > date || later.ScheduleStart > start)) Bad($"đã {(later is AssetImprovement ? "nâng cấp" : "đánh giá lại")} ngày {later.Date.Vn()}, sau {paper} này.");
            if (!values.TryGetValue(a.Id, out var book)) { Bad($"không có trên sổ ngày {date.Vn()}."); continue; }
            if (!improvement && (book.Cost != t.BookCost || book.Accumulated != t.BookWear))
            {
                Bad($"giá trị ghi sổ ngày {date.Vn()} nay là nguyên giá {book.Cost.Vn()}, hao mòn {book.Accumulated.Vn()}, khác biên bản; hủy biên bản rồi lập lại.");
                continue;
            }
            if (a.ScheduleStartDate < start && last?.PeriodEnd != start.AddDays(-1)) { Bad($"chưa chạy khấu hao đến hết ngày {start.AddDays(-1).Vn()}."); continue; }
            var due = DepreciationCalculator.Target(a, start.AddDays(-1), dp, units.GetValueOrDefault(a.Id)) - booked.GetValueOrDefault(a.Id);
            if (due != 0) { Bad($"thẻ ghi sổ {(a.AllocationFrequency == AllocationFrequency.Quarterly ? "theo quý" : "theo năm")}, còn {due.Vn()} khấu hao đến {start.AddDays(-1).Vn()} chưa ghi; ghi {paper} sau kỳ ghi sổ gần nhất."); continue; }

            AssetValueChange row = improvement ? new AssetImprovement() : new AssetRevaluation();
            (row.Id, row.CompanyId, row.AssetId, row.Date) = (Ids.New(), companyId, a.Id, date);
            (row.OldCost, row.OldWear, row.NewCost, row.NewWear) = (book.Cost, book.Accumulated, improvement ? book.Cost + t.NewCost : t.NewCost, t.NewWear ?? book.Accumulated);
            // Thẻ chưa tới ngày khấu hao thì giữ ngày bắt đầu của thẻ. Đã có lần khác cùng kỳ áp dụng thì nối tiếp thời gian còn lại của lần đó.
            var now = Stage(assets[a.Id], history[a.Id], start);
            row.ScheduleStart = now.ScheduleStartDate > start ? now.ScheduleStartDate : start;
            if (row.CostChange == 0 && row.WearChange == 0) { notes.Add($"{a.Code}: giá đánh giá lại bằng giá ghi sổ, không có bút toán."); continue; }
            if (row.WearChange != 0 && a.AccumulatedAccountId is null) { Bad("thẻ không có tài khoản hao mòn nên không điều chỉnh hao mòn được."); continue; }
            var left = row.NewCost - row.NewWear;
            if (left < 0) { Bad($"hao mòn {row.NewWear.Vn()} lớn hơn nguyên giá mới {row.NewCost.Vn()}."); continue; }
            if (left < a.ResidualValue) { Bad($"giá trị còn lại mới {left.Vn()} thấp hơn giá trị thu hồi ước tính {a.ResidualValue.Vn()} ghi trên thẻ."); continue; }

            var monthly = a.Method is DepreciationMethod.StraightLine or DepreciationMethod.DecliningBalance;
            if (t.Remaining is { } r && (r <= 0 || (a.Method != DepreciationMethod.UnitsOfProduction && (r != decimal.Truncate(r) || r > 1200))))
            { Bad(a.Method == DepreciationMethod.UnitsOfProduction ? "sản lượng còn lại phải lớn hơn 0." : "số tháng còn lại là số nguyên từ 1 đến 1.200."); continue; }
            var more = left > a.ResidualValue;   // còn phần phải khấu hao thì phải còn thời gian
            if (monthly)
            {
                var months = t.Remaining is { } m ? (int)m : DepreciationCalculator.MonthsLeft(now, row.ScheduleStart);
                if (months == 0 && more) { Bad($"thẻ đã hết thời gian khấu hao; nhập số tháng sử dụng còn lại sau {(improvement ? "nâng cấp" : "đánh giá lại")}."); items.Add(new(a, row)); continue; }
                row.RemainingMonths = Math.Max(1, months);
                if (a.Method == DepreciationMethod.DecliningBalance) row.DecliningFactor = DepreciationCalculator.FactorFor(now, row.RemainingMonths.Value);
            }
            else if (a.Method == DepreciationMethod.TimeBased)
            {
                row.ScheduleEnd = t.Remaining is { } m ? row.ScheduleStart.AddMonths((int)m).AddDays(-1) : now.ScheduleEndDate!.Value.AddDays((int)DepreciationPause.Days(now.Pauses, now.ScheduleStartDate, row.ScheduleStart.AddDays(-1)));
                if (row.ScheduleEnd < row.ScheduleStart)
                {
                    if (more) { Bad($"thẻ đã hết thời gian phân bổ; nhập số tháng sử dụng còn lại sau {(improvement ? "nâng cấp" : "đánh giá lại")}."); items.Add(new(a, row)); continue; }
                    row.ScheduleEnd = row.ScheduleStart;
                }
            }
            else
            {
                var units0 = t.Remaining ?? now.TotalUnits!.Value - (now.ScheduleStartDate < start ? units.GetValueOrDefault(a.Id) : 0);
                if (units0 <= 0 && more) { Bad($"thẻ đã hết sản lượng dự kiến; nhập sản lượng còn lại sau {(improvement ? "nâng cấp" : "đánh giá lại")}."); items.Add(new(a, row)); continue; }
                row.RemainingUnits = Math.Max(MoneyMath.Round(units0, MoneyMath.StorageScale), 0.0001m);
            }
            items.Add(new(a, row));
        }
        return plan;
    }
}
