using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Application.Tax;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

/// <summary>Khấu hao của một thẻ trong khoảng ngày: số kế toán đã trích, số được trừ khi tính thuế TNDN, phần không được trừ và lý do.</summary>
public sealed record TaxDepreciationRow(Guid AssetId, string Code, string Name, decimal OriginalCost, decimal? TaxOriginalCostCap, int? TaxUsefulLifeMonths, decimal Booked, decimal Deductible, decimal NonDeductible, string? Reason);
/// <param name="FiscalYearId">Năm tài chính trùng đúng khoảng ngày; trống khi xem một kỳ, vì chỉ tiêu [B4] là số của cả năm.</param>
/// <param name="Year">Năm quyết toán nhận số ở chỉ tiêu [B4].</param>
/// <param name="AdjustmentId">Khoản điều chỉnh đã đưa vào [B4] từ bảng này, còn hiệu lực.</param>
public sealed record TaxDepreciationReport(DateOnly From, DateOnly To, IReadOnlyList<TaxDepreciationRow> Rows, decimal Booked, decimal Deductible, decimal NonDeductible,
    Guid? FiscalYearId, int? Year, Guid? AdjustmentId, decimal? AdjustmentAmount, IReadOnlyList<string> Notes, string Fingerprint);

/// <summary>
/// Khấu hao TSCĐ theo mức được trừ khi tính thuế TNDN, tính từ chính các lần khấu hao đã ghi sổ. Mức nguyên giá tối đa và số tháng tối thiểu do người dùng khai trên từng thẻ, phần mềm không tự đặt.
/// Không tạo bút toán và không đổi khấu hao kế toán: phần không được trừ chỉ là số điều chỉnh trên tờ khai quyết toán.
/// </summary>
public sealed class AssetTaxService(HakDbContext db, CitService cit)
{
    public const string Indicator = "B4";

    public async Task<TaxDepreciationReport> ReportAsync(SessionContext ctx, DateOnly start, DateOnly end)
    {
        ctx.Require(Permissions.ReportView);
        if (start > end) throw new DomainException(ErrorCodes.ValidationFailed, "Từ ngày phải trước hoặc bằng đến ngày.");
        var assets = (await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.Class == AssetClass.FixedAsset && a.Status != AssetStatus.Cancelled && a.Status != AssetStatus.Draft).OrderBy(a => a.Code).ToListAsync());
        var ids = assets.Select(a => a.Id).ToList();
        var entries = (await db.DepreciationEntries.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId && ids.Contains(e.AssetId) && e.VoidedAt == null && e.PeriodEnd <= end).ToListAsync()).ToLookup(e => e.AssetId);
        var history = await AssetService.HistoryAsync(db, ctx.CompanyId);
        var dp = await (from c in db.Companies join y in db.Currencies on c.FunctionalCurrency equals y.Code where c.Id == ctx.CompanyId select y.DecimalPlaces).FirstAsync();
        var rows = new List<TaxDepreciationRow>();
        foreach (var a in assets)
        {
            decimal booked = 0, allowed = 0, exact = 0;
            bool capped = false, faster = false;
            var before = a.ScheduleStartDate.AddDays(-1);
            foreach (var e in entries[a.Id].OrderBy(e => e.PeriodEnd).ThenBy(e => e.IsDisposal))
            {
                var now = AssetService.Stage(a, history[a.Id], e.PeriodEnd);
                var share = a.TaxOriginalCostCap is { } cap && cap < now.OriginalCost && now.OriginalCost > 0 ? cap / now.OriginalCost : 1m;
                var amount = e.Amount * share;
                capped |= share < 1 && e.PeriodEnd >= start;
                // Thời gian theo thuế dài hơn: mức mỗi tháng không vượt nguyên giá được tính chia số tháng đó.
                if (a.TaxUsefulLifeMonths is { } months && DepreciationCalculator.MonthsBetween(now, before, e.PeriodEnd) is var used && now.OriginalCost * share * used / months is var limit && limit < amount)
                {
                    amount = limit;
                    faster |= e.PeriodEnd >= start;
                }
                before = e.PeriodEnd;
                // Làm tròn trên số lũy kế để cộng nhiều kỳ không lệch.
                var rounded = MoneyMath.Round(exact + amount, dp) - MoneyMath.Round(exact, dp);
                exact += amount;
                if (e.PeriodEnd < start) continue;
                booked += e.Amount;
                allowed += Math.Min(rounded, e.Amount);
            }
            if (booked == 0) continue;
            var reason = string.Join("; ", new[] { capped ? $"nguyên giá vượt mức được tính {a.TaxOriginalCostCap!.Value.Vn()}" : null, faster ? $"trích nhanh hơn {a.TaxUsefulLifeMonths} tháng theo quy định thuế" : null }.Where(x => x is not null));
            rows.Add(new(a.Id, a.Code, a.Name, history[a.Id].CostTo(end) + a.OriginalCost, a.TaxOriginalCostCap, a.TaxUsefulLifeMonths, booked, allowed, booked - allowed, booked == allowed || reason.Length == 0 ? null : char.ToUpperInvariant(reason[0]) + reason[1..]));
        }
        var year = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate == start && f.EndDate == end);
        var saved = year is null ? null : await SavedAsync(ctx.CompanyId, year.Id);
        var notes = new List<string>();
        if (rows.Count > 0 && rows.All(r => r.TaxOriginalCostCap is null && r.TaxUsefulLifeMonths is null)) notes.Add("Chưa thẻ nào khai mức nguyên giá tối đa hoặc số tháng khấu hao theo thuế nên toàn bộ khấu hao đang coi là được trừ.");
        if (rows.Any(r => history[r.AssetId].Revaluations.Any(x => x.CostChange > 0))) notes.Add("Có thẻ đã đánh giá lại tăng giá trị: phần khấu hao tăng thêm do đánh giá lại chưa xét ở bảng này, cần tự xem xét khi quyết toán.");
        if (year is not null)
        {
            var periods = await db.AccountingPeriods.AsNoTracking().CountAsync(p => p.CompanyId == ctx.CompanyId && p.StartDate >= start && p.EndDate <= end);
            var ran = await db.DepreciationRuns.AsNoTracking().CountAsync(r => r.CompanyId == ctx.CompanyId && r.Status == DepreciationRunStatus.Active && r.PeriodStart >= start && r.PeriodEnd <= end);
            if (rows.Count > 0 && ran < periods) notes.Add($"Năm này mới chạy khấu hao {ran} trên {periods} kỳ; số của năm còn thay đổi.");
        }
        if (saved is not null && saved.Amount != rows.Sum(r => r.NonDeductible)) notes.Add($"Khoản đã đưa vào [{Indicator}] là {saved.Amount.Vn()}, khác số đang tính. Hủy khoản đó ở Thuế, bảng tính thuế TNDN rồi đưa lại.");
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows.Select(r => new { r.AssetId, r.Booked, r.Deductible }))))[..32];
        return new(start, end, rows, rows.Sum(r => r.Booked), rows.Sum(r => r.Deductible), rows.Sum(r => r.NonDeductible), year?.Id, year?.EndDate.Year, saved?.Id, saved?.Amount, notes, fingerprint);
    }

    /// <summary>Đưa phần khấu hao không được trừ của cả năm tài chính vào chỉ tiêu [B4] của bảng tính thuế TNDN. Mỗi năm một khoản còn hiệu lực.</summary>
    public async Task<Guid> SendToFinalizationAsync(SessionContext ctx, Guid fiscalYearId, string legalBasis, string fingerprint)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        return await db.InTransactionAsync(async () =>
        {
            var year = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fiscalYearId && f.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, "Năm tài chính không tồn tại.");
            var report = await ReportAsync(ctx, year.StartDate, year.EndDate);
            if (report.Fingerprint != fingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số khấu hao đã đổi sau khi xem; tải lại bảng rồi đưa sang.");
            if (report.AdjustmentId is not null) throw new DomainException(ErrorCodes.DuplicateSource, $"Năm {report.Year} đã có khoản khấu hao vượt mức trong [{Indicator}]. Hủy khoản cũ ở bảng tính thuế TNDN trước khi đưa lại.");
            if (report.NonDeductible <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Không có phần khấu hao nào vượt mức được trừ.");
            return await cit.AddAdjustmentAsync(ctx, new CitAdjustmentInput(report.Year!.Value, Indicator, report.NonDeductible,
                $"Khấu hao TSCĐ vượt mức được trừ năm {report.Year}: {string.Join(", ", report.Rows.Where(r => r.NonDeductible > 0).Select(r => r.Code).Take(10))}", legalBasis, Key(year.Id)));
        });
    }

    private static string Key(Guid fiscalYearId) => $"Bảng khấu hao theo thuế TNDN, năm tài chính {fiscalYearId}";

    private Task<CitAdjustment?> SavedAsync(Guid companyId, Guid fiscalYearId)
    {
        var key = Key(fiscalYearId);
        return db.CitAdjustments.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.VoidedAt == null && x.Indicator == Indicator && x.Evidence == key);
    }
}
