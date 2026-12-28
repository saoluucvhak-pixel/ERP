using Hak.Application.Management;
using Hak.Domain.Management;
using Hak.Domain.Organization;

namespace Hak.Api;

public sealed record CostCenterRequest(string Code, string Name, Guid? ParentId = null, bool IsActive = true, long? RowVersion = null, DateOnly? ParentFrom = null);
public sealed record BudgetSaveRequest(Guid FiscalYearId, string Name, List<BudgetLineInput>? Lines, string? Note = null, long? RowVersion = null);
public sealed record BudgetStepRequest(long RowVersion, string? Reason = null);
public sealed record BudgetControlRequest(BudgetControl Control);
public sealed record BudgetCheckRequest(DateOnly Date, List<BudgetCheckLine>? Lines);
public sealed record DeferredCancelRequest(long RowVersion, string Reason);
public sealed record DeferredRunRequest(Guid PeriodId, string? Fingerprint = null);

/// <summary>Bộ phận, kết quả theo bộ phận, ngân sách và lịch phân bổ nhiều kỳ.</summary>
public static class ManagementEndpoints
{
    public static void MapManagementEndpoints(this WebApplication app)
    {
        var c = app.MapGroup("/api/cost-centers");
        c.MapGet("", async (HttpContext http, CostCenterService s) => Results.Ok(await s.ListAsync(await http.SessionAsync())));
        c.MapPost("", async (HttpContext http, CostCenterRequest r, CostCenterService s) => Results.Ok(new { (await s.SaveAsync(await http.SessionAsync(), null, new(r.Code, r.Name, r.ParentId, r.IsActive))).Id }));
        c.MapPut("/{id:guid}", async (HttpContext http, Guid id, CostCenterRequest r, CostCenterService s) => Results.Ok(new { (await s.SaveAsync(await http.SessionAsync(), id, new(r.Code, r.Name, r.ParentId, r.IsActive, r.ParentFrom), r.RowVersion ?? 0)).Id }));
        c.MapGet("/pnl", async (HttpContext http, DateOnly from, DateOnly to, Guid? costCenterId, string? basis, CostCenterService s) =>
            Results.Ok(await s.PnlAsync(await http.SessionAsync(), from, to, costCenterId, basis == "current" ? CostCenterBasis.Current : CostCenterBasis.History)));

        var b = app.MapGroup("/api/budgets");
        b.MapGet("", async (HttpContext http, BudgetService s) => Results.Ok(await s.ListAsync(await http.SessionAsync())));
        b.MapPost("", async (HttpContext http, BudgetSaveRequest r, BudgetService s) => Results.Ok(new { (await s.SaveAsync(await http.SessionAsync(), null, new(r.FiscalYearId, r.Name, r.Lines ?? [], r.Note))).Id }));
        b.MapPut("/{id:guid}", async (HttpContext http, Guid id, BudgetSaveRequest r, BudgetService s) => Results.Ok(new { (await s.SaveAsync(await http.SessionAsync(), id, new(r.FiscalYearId, r.Name, r.Lines ?? [], r.Note), r.RowVersion ?? 0)).Id }));
        b.MapPost("/{id:guid}/submit", async (HttpContext http, Guid id, BudgetStepRequest r, BudgetService s) => Results.Ok(new { (await s.SubmitAsync(await http.SessionAsync(), id, r.RowVersion)).Id }));
        b.MapPost("/{id:guid}/return", async (HttpContext http, Guid id, BudgetStepRequest r, BudgetService s) => Results.Ok(new { (await s.ReturnAsync(await http.SessionAsync(), id, r.Reason ?? "", r.RowVersion)).Id }));
        b.MapPost("/{id:guid}/approve", async (HttpContext http, Guid id, BudgetStepRequest r, BudgetService s) => Results.Ok(new { (await s.ApproveAsync(await http.SessionAsync(), id, r.RowVersion)).Id }));
        b.MapPost("/{id:guid}/cancel", async (HttpContext http, Guid id, BudgetStepRequest r, BudgetService s) => Results.Ok(new { (await s.CancelAsync(await http.SessionAsync(), id, r.Reason ?? "", r.RowVersion)).Id }));
        b.MapGet("/control", async (HttpContext http, BudgetService s) => Results.Ok(new { control = await s.ControlAsync(await http.SessionAsync()) }));
        b.MapPut("/control", async (HttpContext http, BudgetControlRequest r, BudgetService s) => { await s.SetControlAsync(await http.SessionAsync(), r.Control); return Results.NoContent(); });
        // Chưa có ngân sách đã duyệt thì trả null để màn hình nói rõ, không trả bảng toàn số 0.
        b.MapGet("/actual", async (HttpContext http, Guid fiscalYearId, int? throughPeriod, Guid? budgetId, Guid? costCenterId, BudgetService s) =>
            Results.Ok(new { comparison = await s.CompareAsync(await http.SessionAsync(), fiscalYearId, throughPeriod, budgetId, costCenterId) }));
        b.MapPost("/check", async (HttpContext http, BudgetCheckRequest r, BudgetService s) => Results.Ok(await s.CheckAsync(await http.SessionAsync(), r.Date, r.Lines ?? [])));

        var d = app.MapGroup("/api/deferred");
        d.MapGet("/schedules", async (HttpContext http, DeferredScheduleService s) => Results.Ok(await s.ListAsync(await http.SessionAsync())));
        d.MapGet("/sources", async (HttpContext http, DeferredDirection direction, Guid accountId, DeferredScheduleService s) => Results.Ok(await s.SourcesAsync(await http.SessionAsync(), direction, accountId)));
        d.MapPost("/schedules", async (HttpContext http, DeferredScheduleInput r, DeferredScheduleService s) => { var x = await s.CreateAsync(await http.SessionAsync(), r); return Results.Ok(new { x.Id, x.Number }); });
        d.MapPost("/schedules/{id:guid}/cancel", async (HttpContext http, Guid id, DeferredCancelRequest r, DeferredScheduleService s) => { await s.CancelAsync(await http.SessionAsync(), id, r.Reason, r.RowVersion); return Results.NoContent(); });
        d.MapGet("/preview", async (HttpContext http, Guid periodId, DeferredScheduleService s) => Results.Ok(await s.PreviewAsync(await http.SessionAsync(), periodId)));
        d.MapGet("/runs", async (HttpContext http, DeferredScheduleService s) => Results.Ok(await s.RunsAsync(await http.SessionAsync())));
        d.MapPost("/runs", async (HttpContext http, DeferredRunRequest r, DeferredScheduleService s) => { var run = await s.RunAsync(await http.SessionAsync(), r.PeriodId, Seen.Require(r.Fingerprint)); return Results.Ok(new { run.Id, run.VoucherId }); });
        d.MapPost("/runs/{id:guid}/reverse", async (HttpContext http, Guid id, ReasonRequest r, DeferredScheduleService s) => { await s.ReverseRunAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
    }
}
