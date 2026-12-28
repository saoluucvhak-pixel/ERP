using Hak.Application.Fx;
using Hak.Domain.Fx;

namespace Hak.Api;

public sealed record FxRevalueRequest(DateOnly Date, List<FxRate> Rates, string RateSource, List<FxExclusion>? Exclusions = null, string? Fingerprint = null, List<FxRefundable>? Refundable = null);
public sealed record FxPreviewRequest(DateOnly Date, List<FxRate>? Rates, List<FxExclusion>? Exclusions = null, List<FxRefundable>? Refundable = null);

public sealed record FxBankRequest(string? Bank);
public sealed record CurrencyRequest(string Code, string Name, int DecimalPlaces);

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
        // Thêm loại tiền vào danh mục chung (mọi công ty dùng): chỉ quản trị hệ thống. Mã ISO 3 chữ, không sửa, không xóa mã đã có.
        app.MapPost("/api/currencies", async (HttpContext http, Hak.Data.HakDbContext db, Hak.Application.Audit.AuditService audit, CurrencyRequest r) =>
        {
            var admin = await DatabaseEndpoints.RequireAdminAsync(http, db);
            var code = (r.Code ?? "").Trim().ToUpperInvariant();
            if (code.Length != 3 || !code.All(char.IsAsciiLetterUpper)) throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.ValidationFailed, "Mã loại tiền là 3 chữ cái theo ISO 4217, ví dụ THB.");
            if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 100) throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.ValidationFailed, "Tên loại tiền bắt buộc, tối đa 100 ký tự.");
            if (r.DecimalPlaces is < 0 or > 4) throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.ValidationFailed, "Số chữ số lẻ từ 0 đến 4.");
            await Hak.Application.Common.DbExtensions.InTransactionAsync(db, async () =>
            {
                if (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Currencies, c => c.Code == code))
                    throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.DuplicateCode, $"Loại tiền {code} đã có.");
                db.Currencies.Add(new Hak.Domain.Organization.Currency { Code = code, Name = r.Name.Trim(), DecimalPlaces = r.DecimalPlaces });
                await audit.AppendAsync(Guid.Empty, null, "currency.create", "currency", code, new { code, name = r.Name.Trim(), r.DecimalPlaces }, userIdOverride: admin);
                await db.SaveChangesAsync();
                return 0;
            });
            return Results.Ok(new { code });
        });
        // Bảng tỷ giá theo ngày, nguồn, loại: chỉ để gợi ý trên chứng từ, không đổi chứng từ đã lập.
        app.MapGet("/api/fx-quotes", async (HttpContext http, string? currency, DateOnly? from, DateOnly? to, FxQuoteService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), currency, from, to)));
        app.MapPost("/api/fx-quotes", async (HttpContext http, FxQuoteInput r, FxQuoteService s) => Results.Ok(new { (await s.SaveAsync(await http.SessionAsync(), r)).Id }));
        app.MapDelete("/api/fx-quotes/{id:guid}", async (HttpContext http, Guid id, long rowVersion, FxQuoteService s) => { await s.DeleteAsync(await http.SessionAsync(), id, rowVersion); return Results.NoContent(); });
        app.MapGet("/api/fx-quotes/suggest", async (HttpContext http, string currency, DateOnly date, Hak.Domain.Trade.InvoiceKind side, FxQuoteService s) =>
            Results.Ok(await s.SuggestAsync(await http.SessionAsync(), currency, date, side)));
        // Ngân hàng mặc định để lấy tỷ giá khi đánh giá lại, dự báo; gợi ý tỷ giá cho lần đánh giá lại.
        app.MapGet("/api/fx-quotes/bank", async (HttpContext http, FxQuoteService s) => Results.Ok(await s.BankAsync(await http.SessionAsync())));
        app.MapPut("/api/fx-quotes/bank", async (HttpContext http, FxBankRequest r, FxQuoteService s) => { await s.SetBankAsync(await http.SessionAsync(), r.Bank); return Results.NoContent(); });
        app.MapGet("/api/fx-quotes/revaluation", async (HttpContext http, DateOnly date, FxQuoteService s) => Results.Ok(await s.RevaluationRatesAsync(await http.SessionAsync(), date)));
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
