using Hak.Application.Reconciliation;

namespace Hak.Api;

/// <summary>Đối chiếu dữ liệu liên phân hệ. Chỉ có đường đọc.</summary>
public static class ReconciliationEndpoints
{
    public static void MapReconciliationEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/reconciliation");
        api.MapGet("", async (HttpContext http, Guid? periodId, DateOnly? from, DateOnly? to, int? overdueDays, DateOnly? asOf, ReconciliationCenterService s)
            => Results.Ok(await s.RunAsync(await http.SessionAsync(), periodId, from, to, overdueDays ?? ReconciliationCenterService.DefaultOverdueDays, asOf)));
        api.MapGet("/item", async (HttpContext http, string code, Guid? periodId, DateOnly? from, DateOnly? to, int? overdueDays, DateOnly? asOf, ReconciliationCenterService s)
            => Results.Ok(await s.ItemAsync(await http.SessionAsync(), code, periodId, from, to, overdueDays ?? ReconciliationCenterService.DefaultOverdueDays, asOf)));
        // Đối chiếu số dư ban đầu tại ngày cắt dữ liệu (trống: ngày của chứng từ số dư đầu kỳ năm gần nhất).
        api.MapGet("/opening", async (HttpContext http, DateOnly? cutoff, OpeningReconciliationService s) => Results.Ok(await s.RunAsync(await http.SessionAsync(), cutoff)));
    }
}
