using Hak.Application.Assets;
using Hak.Application.Forms;
using Hak.Application.Trade;

namespace Hak.Api;

public sealed record FormRecordVersionRequest(long? RowVersion);
public sealed record RevaluationRequest(Hak.Domain.Assets.RevaluationReason Reason, Dictionary<Guid, decimal>? Remaining, string? Fingerprint, long? RowVersion)
{
    public RevaluationInput Input => new(Reason, Remaining, Fingerprint);
}
public sealed record ConsignmentRequest(ConsignmentInput Input, long? RowVersion);
public sealed record ConsignmentUndoRequest(Hak.Domain.Trade.ConsignmentStep Step, string? Reason);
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
        // Hạch toán biên bản 04-TSCĐ: xem trước, lập chứng từ nháp, hủy hạch toán.
        api.MapPost("/{id:guid}/revaluation/preview", async (HttpContext http, Guid id, RevaluationRequest r, AssetRevaluationService s) => Results.Ok(await s.PreviewAsync(await http.SessionAsync(), id, r.Input)));
        api.MapPost("/{id:guid}/revaluation", async (HttpContext http, Guid id, RevaluationRequest r, AssetRevaluationService s) =>
        {
            Seen.Require(r.Fingerprint);
            var v = await s.GenerateAsync(await http.SessionAsync(), id, r.RowVersion, r.Input);
            return Results.Ok(new { v.Id, v.Number });
        });
        api.MapPost("/{id:guid}/revaluation/undo", async (HttpContext http, Guid id, FormRecordVoidRequest r, AssetRevaluationService s) => { await s.UndoAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
        api.MapGet("/consignment/goods", async (HttpContext http, DateOnly asOf, ConsignmentService s) => Results.Ok(await s.GoodsAsync(await http.SessionAsync(), asOf)));
        api.MapGet("/{id:guid}/consignment", async (HttpContext http, Guid id, ConsignmentService s) => Results.Ok(await s.StepsAsync(await http.SessionAsync(), id)));
        api.MapPost("/{id:guid}/consignment/preview", async (HttpContext http, Guid id, ConsignmentInput r, ConsignmentService s) => Results.Ok(await s.PreviewAsync(await http.SessionAsync(), id, r)));
        api.MapPost("/{id:guid}/consignment", async (HttpContext http, Guid id, ConsignmentRequest r, ConsignmentService s) => { Seen.Require(r.Input.Fingerprint); return Results.Ok(await s.GenerateAsync(await http.SessionAsync(), id, r.RowVersion, r.Input)); });
        api.MapPost("/{id:guid}/consignment/undo", async (HttpContext http, Guid id, ConsignmentUndoRequest r, ConsignmentService s) => { await s.UndoAsync(await http.SessionAsync(), id, r.Step, r.Reason); return Results.NoContent(); });
        api.MapPost("/{id:guid}/void", async (HttpContext http, Guid id, FormRecordVoidRequest r, FormRecordService s) => { await s.VoidAsync(await http.SessionAsync(), id, r.RowVersion, r.Reason); return Results.NoContent(); });
    }
}
