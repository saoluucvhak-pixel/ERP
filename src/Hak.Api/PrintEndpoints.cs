using Hak.Application.Printing;
using Hak.Domain.Common;
using Hak.Domain.Printing;

namespace Hak.Api;

public sealed record PrintTemplateRequest(string? Kind, string Name, PrintLayout Layout);
public sealed record PrintLogoRequest(string? Name, string? Content);
public sealed record PrintTemplateDateRequest(DateOnly? Date);

public static class PrintEndpoints
{
    public static void MapPrintEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/print-data/{type}/{id:guid}", async (HttpContext http, string type, Guid id, PrintDataService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), type, id)));
        // Bảng số liệu không gắn với một chứng từ: lấy pháp nhân hiện nay và mẫu đang áp dụng.
        api.MapGet("/print-data/table", async (HttpContext http, PrintDataService s) => Results.Ok(await s.TableAsync(await http.SessionAsync())));

        // Mẫu chứng từ Phụ lục I: chế độ và cách trình bày theo ngày lập; các bảng phân bổ đọc số đã ghi ở phân hệ.
        api.MapGet("/print-data/form/{kind}", async (HttpContext http, string kind, DateOnly date, PrintDataService s) => Results.Ok(await s.FormAsync(await http.SessionAsync(), kind, date)));
        api.MapGet("/voucher-forms/materials", async (HttpContext http, DateOnly month, VoucherFormService s) => Results.Ok(await s.MaterialsAsync(await http.SessionAsync(), month)));
        api.MapGet("/voucher-forms/depreciation", async (HttpContext http, DateOnly month, VoucherFormService s) => Results.Ok(await s.DepreciationAsync(await http.SessionAsync(), month)));
        api.MapGet("/voucher-forms/payroll/{id:guid}", async (HttpContext http, Guid id, VoucherFormService s) => Results.Ok(await s.PayrollAsync(await http.SessionAsync(), id)));

        api.MapGet("/print-templates/catalog", async (HttpContext http) => { await http.SessionAsync(); return Results.Ok(PrintCatalog.All); });
        api.MapGet("/print-templates", async (HttpContext http, PrintTemplateService s) => Results.Ok(await s.ListAsync(await http.SessionAsync())));
        api.MapPost("/print-templates", async (HttpContext http, PrintTemplateRequest r, PrintTemplateService s) =>
            Results.Ok(Dto(await s.CreateAsync(await http.SessionAsync(), r.Kind ?? "", r.Name, r.Layout))));
        api.MapPut("/print-templates/{id:guid}", async (HttpContext http, Guid id, long rowVersion, PrintTemplateRequest r, PrintTemplateService s) =>
            Results.Ok(Dto(await s.UpdateAsync(await http.SessionAsync(), id, rowVersion, r.Name, r.Layout))));
        api.MapPost("/print-templates/{id:guid}/approve", async (HttpContext http, Guid id, long rowVersion, PrintTemplateDateRequest r, PrintTemplateService s) =>
            Results.Ok(Dto(await s.ApproveAsync(await http.SessionAsync(), id, rowVersion, r.Date ?? default))));
        api.MapPost("/print-templates/{id:guid}/retire", async (HttpContext http, Guid id, long rowVersion, PrintTemplateDateRequest r, PrintTemplateService s) =>
            Results.Ok(Dto(await s.RetireAsync(await http.SessionAsync(), id, rowVersion, r.Date))));
        api.MapPost("/print-templates/standard/{kind}", async (HttpContext http, string kind, PrintTemplateService s) => Results.Ok(new { retired = await s.UseStandardAsync(await http.SessionAsync(), kind) }));

        api.MapGet("/print-logos", async (HttpContext http, PrintTemplateService s) => Results.Ok(await s.LogosAsync(await http.SessionAsync())));
        api.MapGet("/print-logos/{id:guid}", async (HttpContext http, Guid id, PrintTemplateService s) => Results.Ok(new { data = await s.LogoAsync(await http.SessionAsync(), id) }));
        api.MapPost("/print-logos", async (HttpContext http, PrintLogoRequest r, PrintTemplateService s) =>
        {
            var ctx = await http.SessionAsync();
            var data = new byte[(r.Content?.Length ?? 0) * 3 / 4 + 3];
            if (!Convert.TryFromBase64String(r.Content ?? "", data, out var n)) throw new DomainException(ErrorCodes.ValidationFailed, "Nội dung tệp logo không đọc được.");
            return Results.Ok(await s.AddLogoAsync(ctx, r.Name ?? "", data[..n]));
        });

        // Tùy chọn của chính người đang đăng nhập; không nhận mã người dùng từ bên ngoài.
        api.MapGet("/print-preferences", async (HttpContext http, PrintTemplateService s) => Results.Ok(await s.PreferencesAsync(await http.SessionAsync())));
        api.MapPut("/print-preferences/{kind}", async (HttpContext http, string kind, PrintPersonal r, PrintTemplateService s) =>
        { await s.SetPreferenceAsync(await http.SessionAsync(), kind, r); return Results.NoContent(); });
    }

    private static object Dto(PrintTemplate t) => new { t.Id, t.Version, status = t.Status.ToString(), t.RowVersion };
}
