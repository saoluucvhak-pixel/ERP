using Hak.Application.Assets;
using Hak.Application.Books;
using Hak.Domain.Books;

namespace Hak.Api;

public sealed record ConstructionClassifyRequest(List<ConstructionPart> Parts);
public sealed record VatReliefVoidRequest(string Reason);

/// <summary>Sổ chi tiết theo mẫu S35, S36, S37, S51, S52, S61, S62, S63.</summary>
public static class BookEndpoints
{
    public static void MapBookEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/books");
        api.MapGet("/sales", async (HttpContext http, Guid itemId, DateOnly from, DateOnly to, DetailBookService s) => Results.Ok(await s.SalesAsync(await http.SessionAsync(), itemId, from, to)));
        api.MapGet("/cost", async (HttpContext http, Guid accountId, DateOnly from, DateOnly to, CostSplit? split, string? columns, DetailBookService s) =>
            Results.Ok(await s.CostAsync(await http.SessionAsync(), accountId, from, to, split ?? CostSplit.Auto, VatEndpoints.ParseIds(columns) ?? [])));
        api.MapGet("/cost-card/{runId:guid}", async (HttpContext http, Guid runId, WipSplit? split, DetailBookService s) => Results.Ok(await s.CostCardAsync(await http.SessionAsync(), runId, split ?? WipSplit.None)));
        api.MapGet("/capital", async (HttpContext http, DateOnly from, DateOnly to, DetailBookService s) => Results.Ok(await s.CapitalAsync(await http.SessionAsync(), from, to)));
        api.MapGet("/vat-payable", async (HttpContext http, DateOnly from, DateOnly to, Guid? accountId, DetailBookService s) => Results.Ok(await s.VatPayableAsync(await http.SessionAsync(), accountId, from, to)));

        var c = api.MapGroup("/construction");
        c.MapGet("/projects", async (HttpContext http, ConstructionService s) => Results.Ok(await s.ProjectsAsync(await http.SessionAsync())));
        c.MapPost("/projects", async (HttpContext http, ConstructionProjectInput r, ConstructionService s) => Results.Ok(new { id = await s.SaveProjectAsync(await http.SessionAsync(), null, r) }));
        c.MapPut("/projects/{id:guid}", async (HttpContext http, Guid id, ConstructionProjectInput r, ConstructionService s) => Results.Ok(new { id = await s.SaveProjectAsync(await http.SessionAsync(), id, r) }));
        c.MapDelete("/projects/{id:guid}", async (HttpContext http, Guid id, long rowVersion, ConstructionService s) => { await s.DeleteProjectAsync(await http.SessionAsync(), id, rowVersion); return Results.NoContent(); });
        c.MapGet("/projects/{id:guid}/book", async (HttpContext http, Guid id, DateOnly from, DateOnly to, ConstructionService s) => Results.Ok(await s.BookAsync(await http.SessionAsync(), id, from, to)));
        c.MapGet("/handovers", async (HttpContext http, Guid? projectId, ConstructionHandoverService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), projectId)));
        c.MapPost("/projects/{id:guid}/handover-preview", async (HttpContext http, Guid id, HandoverInput r, ConstructionHandoverService s) => Results.Ok(await s.PreviewAsync(await http.SessionAsync(), id, r)));
        c.MapPost("/projects/{id:guid}/handovers", async (HttpContext http, Guid id, HandoverInput r, ConstructionHandoverService s) =>
        { var h = await s.GenerateAsync(await http.SessionAsync(), id, r); return Results.Ok(new { id = h.Id, number = h.Number, voucherId = h.VoucherId }); });
        c.MapPost("/handovers/{id:guid}/undo", async (HttpContext http, Guid id, ReasonRequest r, ConstructionHandoverService s) => { await s.UndoAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
        c.MapPost("/handovers/{id:guid}/assets/{assetNo:int}/card", async (HttpContext http, Guid id, int assetNo, AssetInput r, ConstructionHandoverService s) =>
        { var a = await s.CreateCardAsync(await http.SessionAsync(), id, assetNo, r); return Results.Ok(new { id = a.Id, code = a.Code }); });
        c.MapGet("/lines", async (HttpContext http, DateOnly from, DateOnly to, bool? onlyOpen, ConstructionService s) => Results.Ok(await s.CostLinesAsync(await http.SessionAsync(), from, to, onlyOpen ?? false)));
        c.MapPut("/lines/{id:guid}", async (HttpContext http, Guid id, ConstructionClassifyRequest r, ConstructionService s) => { await s.ClassifyAsync(await http.SessionAsync(), id, r.Parts ?? []); return Results.NoContent(); });

        var v = api.MapGroup("/vat-relief");
        v.MapGet("", async (HttpContext http, VatReliefKind kind, DateOnly from, DateOnly to, VatReliefService s) => Results.Ok(await s.BookAsync(await http.SessionAsync(), kind, from, to)));
        v.MapPost("", async (HttpContext http, VatReliefInput r, VatReliefService s) => Results.Ok(new { id = await s.AddAsync(await http.SessionAsync(), r) }));
        v.MapPost("/{id:guid}/void", async (HttpContext http, Guid id, VatReliefVoidRequest r, VatReliefService s) => { await s.VoidAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
    }
}
