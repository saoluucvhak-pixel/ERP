using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

/// <summary>Kỳ đối chiếu của phân tích: kỳ liền trước cùng độ dài, cùng kỳ năm trước, hoặc đầu niên độ (chỉ có số thời điểm, không có số phát sinh).</summary>
public enum AnalysisCompare { PreviousPeriod, SamePeriodLastYear, FiscalYearStart }

public sealed record FinancialAnalysis(DateOnly From, DateOnly To, DateOnly PreviousFrom, DateOnly PreviousTo, bool TemplatesVerified, IReadOnlyList<RatioRow> Ratios,
    string PositionForm = "B01-DN", string IncomeForm = "B02-DN", IReadOnlyList<string>? Notes = null,
    AnalysisCompare Compare = AnalysisCompare.PreviousPeriod);

/// <summary>
/// Phân tích tài chính: chạy mẫu B01, B02 theo chế độ kế toán của năm (DN hoặc DNN) cho kỳ này và kỳ đối chiếu đã chọn (<see cref="AnalysisCompare"/>) rồi tính các chỉ số theo mã số chỉ tiêu
/// (<see cref="FinancialRatios"/>). Chỉ đọc sổ đã ghi, không lưu. Không có mẫu thì báo rõ để nhập mẫu trước.
/// </summary>
public sealed class FinancialAnalysisService(ReportService reports)
{
    public async Task<FinancialAnalysis> AnalyseAsync(SessionContext ctx, DateOnly from, DateOnly to, AnalysisCompare compare = AnalysisCompare.PreviousPeriod)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Đến ngày phải sau từ ngày.");
        var length = to.DayNumber - from.DayNumber + 1;
        // Kỳ trước liền kề: kỳ tròn tháng (tháng, quý, năm) thì lùi đúng số tháng, không lùi theo số ngày (tháng 2, năm nhuận, quý 90–92 ngày); kỳ lẻ mới lùi theo số ngày.
        var prevTo = from.AddDays(-1);
        var wholeMonths = from.Day == 1 && to.AddDays(1).Day == 1;
        var prevFrom = wholeMonths ? from.AddMonths(-(to.Year * 12 + to.Month - from.Year * 12 - from.Month + 1)) : prevTo.AddDays(-(length - 1));
        if (compare == AnalysisCompare.SamePeriodLastYear) (prevFrom, prevTo) = LastYear(from, to);
        else if (compare == AnalysisCompare.FiscalYearStart)
        {
            var start = await reports.FiscalYearStartAsync(ctx, to) ?? throw new DomainException(ErrorCodes.NotFound, $"Chưa mở niên độ kế toán chứa ngày {to.Vn()} nên không có số đầu niên độ để so.");
            prevFrom = prevTo = start.AddDays(-1);
        }
        var prevLength = prevTo.DayNumber - prevFrom.DayNumber + 1;

        async Task<ReportRun> RunAsync(StatementKind kind)
        {
            var (set, form, def, regime) = await reports.StatementAsync(ctx, kind, to);
            if (set is null) throw new DomainException(ErrorCodes.NotFound, $"Phần mềm chưa có bộ mẫu báo cáo của chế độ {regime}.");
            if (def is null) throw new DomainException(ErrorCodes.NotFound, $"Chưa nhập mẫu {form} (ở Tổng hợp → Báo cáo theo mẫu); cần mẫu để tính chỉ số.");
            return await reports.RunAsync(ctx, def.Id, from, to, prevFrom, prevTo);
        }
        var b01 = await RunAsync(StatementKind.Position);
        var b02 = await RunAsync(StatementKind.Income);

        static Func<string, decimal?> Pick(ReportRun r, bool previous)
        {
            var map = r.Lines.Where(l => l.Error is null).GroupBy(l => l.Code).ToDictionary(g => g.Key, g => previous ? g.First().CompareValue : g.First().Value);
            return code => map.GetValueOrDefault(code);
        }
        return new FinancialAnalysis(from, to, prevFrom, prevTo, b01.Verified && b02.Verified,
            FinancialRatios.Compute(Pick(b01, true), Pick(b01, false), compare == AnalysisCompare.FiscalYearStart ? _ => null : Pick(b02, true), Pick(b02, false), prevLength, length, b01.Code, b02.Code), b01.Code, b02.Code, b01.RegimeNotes, compare);
    }

    /// <summary>Cùng kỳ năm trước; ngày cuối tháng vẫn là ngày cuối tháng (28/02 của năm sau năm nhuận so với 29/02).</summary>
    public static (DateOnly From, DateOnly To) LastYear(DateOnly from, DateOnly to)
        => (from.AddYears(-1), to.AddDays(1).Day == 1 ? to.AddDays(1).AddYears(-1).AddDays(-1) : to.AddYears(-1));
}
