using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

public sealed record FinancialAnalysis(DateOnly From, DateOnly To, DateOnly PreviousFrom, DateOnly PreviousTo, bool TemplatesVerified, IReadOnlyList<RatioRow> Ratios,
    string PositionForm = "B01-DN", string IncomeForm = "B02-DN", IReadOnlyList<string>? Notes = null);

/// <summary>
/// Phân tích tài chính: chạy mẫu B01, B02 theo chế độ kế toán của năm (DN hoặc DNN) cho kỳ này và kỳ trước (cùng độ dài, liền trước) rồi tính các chỉ số theo mã số chỉ tiêu
/// (<see cref="FinancialRatios"/>). Chỉ đọc sổ đã ghi, không lưu. Không có mẫu thì báo rõ để nhập mẫu trước.
/// </summary>
public sealed class FinancialAnalysisService(ReportService reports)
{
    public async Task<FinancialAnalysis> AnalyseAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Đến ngày phải sau từ ngày.");
        var length = to.DayNumber - from.DayNumber + 1;
        // Kỳ trước liền kề: kỳ tròn tháng (tháng, quý, năm) thì lùi đúng số tháng, không lùi theo số ngày (tháng 2, năm nhuận, quý 90–92 ngày); kỳ lẻ mới lùi theo số ngày.
        var prevTo = from.AddDays(-1);
        var wholeMonths = from.Day == 1 && to.AddDays(1).Day == 1;
        var prevFrom = wholeMonths ? from.AddMonths(-(to.Year * 12 + to.Month - from.Year * 12 - from.Month + 1)) : prevTo.AddDays(-(length - 1));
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

        static Func<string, decimal?> Pick(ReportRun r, bool compare)
        {
            var map = r.Lines.Where(l => l.Error is null).GroupBy(l => l.Code).ToDictionary(g => g.Key, g => compare ? g.First().CompareValue : g.First().Value);
            return code => map.GetValueOrDefault(code);
        }
        return new FinancialAnalysis(from, to, prevFrom, prevTo, b01.Verified && b02.Verified,
            FinancialRatios.Compute(Pick(b01, true), Pick(b01, false), Pick(b02, true), Pick(b02, false), prevLength, length, b01.Code, b02.Code), b01.Code, b02.Code, b01.RegimeNotes);
    }
}
