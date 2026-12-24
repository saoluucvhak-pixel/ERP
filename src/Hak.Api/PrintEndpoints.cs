using Hak.Application.Printing;
using Hak.Domain.Printing;

namespace Hak.Api;

public sealed record PrintTemplateRequest(string? Kind, string Name, PrintLayout Layout);
public sealed record PrintTemplateDateRequest(DateOnly? Date);

public static class PrintEndpoints
{
    public static void MapPrintEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/print-data/{type}/{id:guid}", async (HttpContext http, string type, Guid id, PrintDataService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), type, id)));
        // Bảng số liệu không gắn với một chứng từ: lấy pháp nhân hiện nay và mẫu đang áp dụng.
        api.MapGet("/print-data/table", async (HttpContext http, PrintDataService s) => Results.Ok(await s.TableAsync(await http.SessionAsync())));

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
    }

    private static object Dto(PrintTemplate t) => new { t.Id, t.Version, status = t.Status.ToString(), t.RowVersion };
}
