using Hak.Application.Fx;
using Hak.Domain.Fx;

namespace Hak.Api;

public sealed record FxRevalueRequest(DateOnly Date, List<FxRate> Rates, string RateSource, List<FxExclusion>? Exclusions = null, string? Fingerprint = null, List<FxRefundable>? Refundable = null);
public sealed record FxPreviewRequest(DateOnly Date, List<FxRate>? Rates, List<FxExclusion>? Exclusions = null, List<FxRefundable>? Refundable = null);

public static class FxEndpoints
{
    public static void MapFxEndpoints(this WebApplication app)
    {
        // Danh mục loại tiền dùng chung cho mọi ô chọn loại tiền (hợp đồng, đơn hàng, hóa đơn): không viết cứng danh sách ở giao diện.
        app.MapGet("/api/currencies", async (HttpContext http, Hak.Data.HakDbContext db) =>
        {
            await http.SessionAsync();
            return Results.Ok(await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                db.Currencies.OrderBy(c => c.Code == "VND" ? 0 : 1).ThenBy(c => c.Code).Select(c => new { c.Code, c.Name, c.DecimalPlaces })));
        });
        var api = app.MapGroup("/api/fx");
        api.MapGet("/balances", async (HttpContext http, DateOnly asOf, FxService s) => Results.Ok(await s.BalancesAsync(await http.SessionAsync(), asOf)));
        api.MapGet("/revaluations", async (HttpContext http, FxService s) => Results.Ok(await s.RunsAsync(await http.SessionAsync())));
        api.MapPost("/revaluations", async (HttpContext http, FxRevalueRequest r, FxService s) =>
            Results.Ok(await s.RevalueAsync(await http.SessionAsync(), r.Date, r.Rates, r.RateSource, r.Exclusions, Seen.Require(r.Fingerprint), r.Refundable)));
        api.MapPost("/revaluations/preview", async (HttpContext http, FxPreviewRequest r, FxService s) =>
            Results.Ok(await s.PreviewAsync(await http.SessionAsync(), r.Date, r.Rates ?? [], r.Exclusions, r.Refundable)));
        // Chênh lệch tỷ giá của kỳ nằm ở chỉ tiêu nào của bộ báo cáo tài chính.
        api.MapGet("/statement-links", async (HttpContext http, DateOnly from, DateOnly to, FxStatementLinkService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), from, to)));
        api.MapGet("/explanation", async (HttpContext http, DateOnly from, DateOnly to, FxExplanationService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), from, to)));
        // Thu/chi ngoại tệ theo hóa đơn: preview the voucher (book values, realised difference), then create it as a Draft.
        api.MapPost("/payments/preview", async (HttpContext http, FxPaymentInput input, FxPaymentService s) =>
            Results.Ok(await s.PreviewAsync(await http.SessionAsync(), input)));
        api.MapPost("/payments", async (HttpContext http, FxPaymentInput input, FxPaymentService s) =>
        {
            var v = await s.CreateDraftAsync(await http.SessionAsync(), input);
            return Results.Ok(new { v.Id, v.Number, status = v.Status.ToString() });
        });
        api.MapPost("/revaluations/{id:guid}/reverse", async (HttpContext http, Guid id, ReasonRequest r, FxService s) =>
        { await s.ReverseAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
    }
}
