using Hak.Application.Inventory;
using Hak.Domain.Inventory;

namespace Hak.Api;

public sealed record LandedCostPostRequest(string? Fingerprint);

public static class LandedCostEndpoints
{
    private static object Dto(LandedCost c) => new
    {
        c.Id, c.Number, status = c.Status.ToString(), c.PostingDate, basis = c.Basis.ToString(), c.Description, c.VoucherId, c.CreatedBy, c.RowVersion, total = c.Sources.Sum(s => s.Amount), inventoryPart = c.Targets.Sum(t => t.InventoryPart ?? 0),
        sources = c.Sources.OrderBy(s => s.LineNo).Select(s => new { s.JournalLineId, s.Amount }),
        targets = c.Targets.OrderBy(t => t.LineNo).Select(t => new { t.StockDocumentId, t.StockLineNo, t.Amount, t.InventoryPart }),
    };

    public static void MapLandedCostEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/landed-costs");
        api.MapGet("/", async (HttpContext http, LandedCostService s) => Results.Ok((await s.ListAsync(await http.SessionAsync())).Select(Dto)));
        api.MapGet("/page", async (HttpContext http, DateOnly? from, DateOnly? to, LandedCostStatus? status, string? text, int? skip, int? take, LandedCostService s) =>
        {
            var (items, total) = await s.PageAsync(await http.SessionAsync(), from, to, status, text, skip ?? 0, take ?? 100);
            return Results.Ok(new { items = items.Select(Dto), total });
        });
        api.MapGet("/sources", async (HttpContext http, Guid accountId, DateOnly from, DateOnly to, DateOnly? asOf, int? skip, LandedCostService s) => Results.Ok(await s.SourceOptionsAsync(await http.SessionAsync(), accountId, from, to, skip ?? 0, asOf)));
        api.MapGet("/receipts", async (HttpContext http, DateOnly from, DateOnly to, DateOnly? asOf, int? skip, LandedCostService s) => Results.Ok(await s.ReceiptOptionsAsync(await http.SessionAsync(), from, to, asOf, skip ?? 0)));
        api.MapPost("/", async (HttpContext http, LandedCostInput r, LandedCostService s) => Results.Ok(Dto(await s.SaveDraftAsync(await http.SessionAsync(), r))));
        api.MapPut("/{id:guid}", async (HttpContext http, Guid id, long rowVersion, LandedCostInput r, LandedCostService s) => Results.Ok(Dto(await s.SaveDraftAsync(await http.SessionAsync(), r, id, rowVersion))));
        api.MapGet("/{id:guid}/preview", async (HttpContext http, Guid id, LandedCostService s) => Results.Ok(await s.PreviewAsync(await http.SessionAsync(), id)));
        api.MapPost("/{id:guid}/post", async (HttpContext http, Guid id, long rowVersion, LandedCostPostRequest r, LandedCostService s) => Results.Ok(Dto(await s.PostAsync(await http.SessionAsync(), id, Seen.Require(r.Fingerprint), rowVersion))));
        api.MapPost("/{id:guid}/cancel", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, LandedCostService s) => Results.Ok(Dto(await s.CancelAsync(await http.SessionAsync(), id, r.Reason, rowVersion))));
        api.MapPost("/{id:guid}/reverse", async (HttpContext http, Guid id, long rowVersion, ReverseRequest r, LandedCostService s) => Results.Ok(Dto(await s.ReverseAsync(await http.SessionAsync(), id, r.ReversalDate, r.Reason, rowVersion))));
    }
}
