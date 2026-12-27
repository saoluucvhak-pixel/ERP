using Hak.Application.Forms;

namespace Hak.Api;

public sealed record FormRecordVersionRequest(long? RowVersion);
public sealed record FormRecordVoidRequest(string? Reason, long? RowVersion);

/// <summary>Chứng từ ghi nhận số liệu theo mẫu Phụ lục I: lương, vật tư, quỹ, tài sản, đại lý. Quyền kiểm ở FormRecordService theo từng mẫu.</summary>
public static class FormRecordEndpoints
{
    public static void MapFormRecordEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/form-records");
        api.MapGet("/catalog", async (HttpContext http, string area, FormRecordService s) => Results.Ok(await s.SetupAsync(await http.SessionAsync(), area)));
        api.MapGet("", async (HttpContext http, string area, DateOnly from, DateOnly to, FormRecordService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), area, from, to)));
        api.MapGet("/by-sheet/{sheetId:guid}", async (HttpContext http, Guid sheetId, FormRecordService s) => Results.Ok(new { record = await s.ForSheetAsync(await http.SessionAsync(), sheetId) }));
        api.MapPost("/source", async (HttpContext http, FormRecordInput r, FormRecordService s) => Results.Ok(await s.SourceAsync(await http.SessionAsync(), r)));
        api.MapGet("/{id:guid}", async (HttpContext http, Guid id, FormRecordService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), id)));
        api.MapPost("", async (HttpContext http, FormRecordInput r, FormRecordService s) => Results.Ok(await s.SaveAsync(await http.SessionAsync(), null, r))).LargeBody();   // tối đa 5.000 dòng
        api.MapPut("/{id:guid}", async (HttpContext http, Guid id, FormRecordInput r, FormRecordService s) => Results.Ok(await s.SaveAsync(await http.SessionAsync(), id, r))).LargeBody();
        api.MapPost("/{id:guid}/confirm", async (HttpContext http, Guid id, FormRecordVersionRequest r, FormRecordService s) => Results.Ok(await s.ConfirmAsync(await http.SessionAsync(), id, r.RowVersion)));
        api.MapPost("/{id:guid}/void", async (HttpContext http, Guid id, FormRecordVoidRequest r, FormRecordService s) => { await s.VoidAsync(await http.SessionAsync(), id, r.RowVersion, r.Reason); return Results.NoContent(); });
    }
}
