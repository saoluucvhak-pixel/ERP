using Hak.Application.Reports;

namespace Hak.Api;

public sealed record ReportRunRequest(Guid DefinitionId, DateOnly FromDate, DateOnly ToDate, DateOnly? CompareFrom, DateOnly? CompareTo, string? Note = null, string? ExpectedHash = null);
public sealed record ReportPackageRequest(List<Guid> DefinitionIds, DateOnly FromDate, DateOnly ToDate, DateOnly? CompareFrom, DateOnly? CompareTo, string? Note = null);
/// <summary>Kết quả chạy kèm mã băm; khi chốt, máy khách gửi lại mã này để máy chủ so với số liệu tính lại tại thời điểm chốt.</summary>
public sealed record ReportRunResponse : ReportRun
{
    public ReportRunResponse(ReportRun run) : base(run) => ResultHash = ReportService.ResultHash(run);
    public string ResultHash { get; }
}
public sealed record NoteRequest(string Note);

/// <summary>Report engine (docs/05): templates, runs with drill-down, finalised snapshots.</summary>
public static class ReportEngineEndpoints
{
    public static void MapReportEngineEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/report-definitions");
        api.MapGet("", async (HttpContext http, ReportService s) => Results.Ok(await s.ListAsync(await http.SessionAsync())));
        api.MapGet("/{id:guid}", async (HttpContext http, Guid id, ReportService s) => Results.Ok(await s.ExportAsync(await http.SessionAsync(), id)));
        api.MapPost("", async (HttpContext http, ReportDefinitionInput r, ReportService s) =>
        {
            var d = await s.SaveDraftAsync(await http.SessionAsync(), r);
            return Results.Ok(new { d.Id, d.Version });
        });
        api.MapPost("/{id:guid}/verify", async (HttpContext http, Guid id, NoteRequest r, ReportService s) =>
        { await s.VerifyAsync(await http.SessionAsync(), id, r.Note); return Results.NoContent(); });
        api.MapPost("/{id:guid}/discard", async (HttpContext http, Guid id, ReportService s) =>
        { await s.DiscardDraftAsync(await http.SessionAsync(), id); return Results.NoContent(); });

        app.MapGet("/api/dashboard/overview", async (HttpContext http, DateOnly asOf, DashboardOverviewService s) => Results.Ok(await s.OverviewAsync(await http.SessionAsync(), asOf)));
        app.MapGet("/api/analysis/ratios", async (HttpContext http, DateOnly from, DateOnly to, FinancialAnalysisService s) => Results.Ok(await s.AnalyseAsync(await http.SessionAsync(), from, to)));

        var reports = app.MapGroup("/api/report-runs");
        reports.MapPost("", async (HttpContext http, ReportRunRequest r, ReportService s) =>
        {
            var run = await s.RunAsync(await http.SessionAsync(), r.DefinitionId, r.FromDate, r.ToDate, r.CompareFrom, r.CompareTo);
            return Results.Ok(new ReportRunResponse(run));
        });
        reports.MapPost("/snapshots", async (HttpContext http, ReportRunRequest r, ReportService s) =>
        {
            if (string.IsNullOrWhiteSpace(r.ExpectedHash))
                throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.ValidationFailed, "Chạy và xem báo cáo trước khi chốt (thiếu mã kết quả đang xem).");
            var snap = await s.SnapshotAsync(await http.SessionAsync(), r.DefinitionId, r.FromDate, r.ToDate, r.CompareFrom, r.CompareTo, r.Note ?? "", r.ExpectedHash);
            return Results.Ok(new { snap.Id, snap.Sha256 });
        });
        reports.MapPost("/snapshots/package", async (HttpContext http, ReportPackageRequest r, ReportService s) =>
            Results.Ok((await s.SnapshotPackageAsync(await http.SessionAsync(), r.DefinitionIds, r.FromDate, r.ToDate, r.CompareFrom, r.CompareTo, r.Note ?? "")).Select(x => new { x.Id, code = x.DefinitionCode, x.Sha256, x.PackageId, x.PeriodsLocked })));
        reports.MapGet("/snapshots", async (HttpContext http, Guid? definitionId, ReportService s) =>
            Results.Ok(await s.SnapshotsAsync(await http.SessionAsync(), definitionId)));
        reports.MapGet("/snapshots/{id:guid}", async (HttpContext http, Guid id, ReportService s) =>
        {
            var (run, valid, info) = await s.SnapshotAsync(await http.SessionAsync(), id);
            return Results.Ok(new { run, hashValid = valid, info });
        });
    }
}
