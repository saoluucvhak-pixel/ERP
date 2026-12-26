using Hak.Application.Reports;

namespace Hak.Api;

public sealed record ReportRunRequest(Guid DefinitionId, DateOnly FromDate, DateOnly ToDate, DateOnly? CompareFrom, DateOnly? CompareTo, string? Note = null, string? ExpectedHash = null);
public sealed record ReportTryRequest(ReportDefinitionInput Definition, DateOnly? FromDate = null, DateOnly? ToDate = null);
public sealed record ReportPackageRequest(List<PackageItem>? Items, DateOnly FromDate, DateOnly ToDate, DateOnly? CompareFrom, DateOnly? CompareTo, string? Note = null,
    Hak.Domain.Reports.StatementPackageType? Type = null, bool ToTaxOffice = false, string? ExpectedNarrativesHash = null);
public sealed record ReportPackagePlanRequest(List<Guid>? DefinitionIds, DateOnly FromDate, DateOnly ToDate, Hak.Domain.Reports.StatementPackageType? Type = null, bool ToTaxOffice = false);
/// <summary>Kết quả chạy kèm mã băm; khi chốt, máy khách gửi lại mã này để máy chủ so với số liệu tính lại tại thời điểm chốt.</summary>
public sealed record ReportRunResponse : ReportRun
{
    public ReportRunResponse(ReportRun run) : base(run) => ResultHash = ReportService.ResultHash(run);
    public string ResultHash { get; }
}
public sealed record ReportIssueRequest(string? Fingerprint, string? Reason = null, string? Explanation = null);
public sealed record NarrativeSaveRequest(NarrativeInput Input, long? RowVersion);
public sealed record NarrativeOutlineRequest(DateOnly FromDate, DateOnly ToDate, List<NarrativeOutlineItem> Items);
public sealed record NarrativeCarryRequest(DateOnly SourceFrom, DateOnly SourceTo, DateOnly FromDate, DateOnly ToDate);
public sealed record NarrativeApproveRequest(long RowVersion);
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
        // Kiểm tra, chạy thử mẫu đang soạn; không lưu gì.
        api.MapPost("/try", async (HttpContext http, ReportTryRequest r, ReportService s) => Results.Ok(await s.TryAsync(await http.SessionAsync(), r.Definition, r.FromDate, r.ToDate)));
        api.MapPost("/{id:guid}/verify", async (HttpContext http, Guid id, NoteRequest r, ReportService s) =>
        { await s.VerifyAsync(await http.SessionAsync(), id, r.Note); return Results.NoContent(); });
        api.MapPost("/{id:guid}/discard", async (HttpContext http, Guid id, ReportService s) =>
        { await s.DiscardDraftAsync(await http.SessionAsync(), id); return Results.NoContent(); });

        app.MapGet("/api/dashboard/overview", async (HttpContext http, DateOnly asOf, OverviewBasis? basis, DashboardOverviewService s) => Results.Ok(await s.OverviewAsync(await http.SessionAsync(), asOf, basis ?? OverviewBasis.Fiscal)));
        app.MapGet("/api/analysis/ratios", async (HttpContext http, DateOnly from, DateOnly to, AnalysisCompare? compare, FinancialAnalysisService s) => Results.Ok(await s.AnalyseAsync(await http.SessionAsync(), from, to, compare ?? AnalysisCompare.PreviousPeriod)));

        var reports = app.MapGroup("/api/report-runs");
        reports.MapPost("", async (HttpContext http, ReportRunRequest r, ReportService s) =>
        {
            var run = await s.RunAsync(await http.SessionAsync(), r.DefinitionId, r.FromDate, r.ToDate, r.CompareFrom, r.CompareTo);
            return Results.Ok(new ReportRunResponse(run));
        });
        reports.MapPost("/classification-review", async (HttpContext http, ReportRunRequest r, ClassificationReviewService s) =>
            Results.Ok(await s.ReviewAsync(await http.SessionAsync(), r.DefinitionId, r.FromDate, r.ToDate)));

        var notes = app.MapGroup("/api/report-narratives");
        notes.MapGet("", async (HttpContext http, DateOnly from, DateOnly to, bool? includeOld, ReportNarrativeService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), from, to, includeOld ?? false)));
        notes.MapPost("", async (HttpContext http, NarrativeSaveRequest r, ReportNarrativeService s) => Results.Ok(await s.SaveAsync(await http.SessionAsync(), r.Input, r.RowVersion)));
        notes.MapPost("/outline", async (HttpContext http, NarrativeOutlineRequest r, ReportNarrativeService s) => Results.Ok(new { count = await s.AddOutlineAsync(await http.SessionAsync(), r.FromDate, r.ToDate, r.Items) }));
        notes.MapPost("/carry-over", async (HttpContext http, NarrativeCarryRequest r, ReportNarrativeService s) => Results.Ok(new { count = await s.CarryOverAsync(await http.SessionAsync(), r.SourceFrom, r.SourceTo, r.FromDate, r.ToDate) }));
        notes.MapPost("/{id:guid}/approve", async (HttpContext http, Guid id, NarrativeApproveRequest r, ReportNarrativeService s) => { await s.ApproveAsync(await http.SessionAsync(), id, r.RowVersion); return Results.NoContent(); });

        reports.MapPost("/snapshots", async (HttpContext http, ReportRunRequest r, ReportService s) =>
        {
            if (string.IsNullOrWhiteSpace(r.ExpectedHash))
                throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.ValidationFailed, "Chạy và xem báo cáo trước khi chốt (thiếu mã kết quả đang xem).");
            var snap = await s.SnapshotAsync(await http.SessionAsync(), r.DefinitionId, r.FromDate, r.ToDate, r.CompareFrom, r.CompareTo, r.Note ?? "", r.ExpectedHash);
            return Results.Ok(new { snap.Id, snap.Sha256 });
        });
        reports.MapPost("/package-plan", async (HttpContext http, ReportPackagePlanRequest r, ReportService s) =>
            Results.Ok(await s.PlanPackageAsync(await http.SessionAsync(), r.DefinitionIds ?? [], r.FromDate, r.ToDate, r.Type, r.ToTaxOffice)));
        reports.MapGet("/accounts", async (HttpContext http, DateOnly asOf, ReportService s) => Results.Ok(await s.AccountsAsync(await http.SessionAsync(), asOf)));
        reports.MapGet("/packages", async (HttpContext http, ReportService s) => Results.Ok(await s.PackagesAsync(await http.SessionAsync())));
        reports.MapGet("/packages/{id:guid}/issue-review", async (HttpContext http, Guid id, ReportService s) => Results.Ok(await s.ReviewIssueAsync(await http.SessionAsync(), id)));
        reports.MapPost("/packages/{id:guid}/issue", async (HttpContext http, Guid id, ReportIssueRequest r, ReportService s) =>
        {
            var i = await s.IssuePackageAsync(await http.SessionAsync(), id, Seen.Require(r.Fingerprint), r.Reason, r.Explanation);
            return Results.Ok(new { i.Id, i.IssueNo, i.ContentSha256 });
        });
        reports.MapPost("/snapshots/package", async (HttpContext http, ReportPackageRequest r, ReportService s) =>
        {
            if (string.IsNullOrWhiteSpace(r.ExpectedNarrativesHash))
                throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.ValidationFailed, "Xem trọn bộ trước khi chốt (thiếu mã phần lời thuyết minh đang xem).");
            var saved = await s.SnapshotPackageAsync(await http.SessionAsync(), r.Items ?? [], r.FromDate, r.ToDate, r.CompareFrom, r.CompareTo, r.Note ?? "", new PackageOptions(r.Type, r.ToTaxOffice, r.ExpectedNarrativesHash));
            return Results.Ok(saved.Select(x => new { x.Id, code = x.DefinitionCode, x.Sha256, x.PackageId, x.PeriodsLocked }));
        });
        reports.MapGet("/snapshots", async (HttpContext http, Guid? definitionId, ReportService s) =>
            Results.Ok(await s.SnapshotsAsync(await http.SessionAsync(), definitionId)));
        reports.MapGet("/snapshots/{id:guid}", async (HttpContext http, Guid id, ReportService s) =>
        {
            var (run, valid, info) = await s.SnapshotAsync(await http.SessionAsync(), id);
            return Results.Ok(new { run, hashValid = valid, info });
        });
    }
}
