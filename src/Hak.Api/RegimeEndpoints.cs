using Hak.Application.Regime;
using Hak.Application.Reports;
using Hak.Application.Setup;
using Hak.Domain.Security;

namespace Hak.Api;

public sealed record RegimeProposeRequest(Guid ToVersionId, Guid FiscalYearId, List<AccountImportRow>? Chart = null);
public sealed record RegimeSaveRequest(RegimeChangeInput Input, Guid? Id = null, long? RowVersion = null);
public sealed record RegimeApplyRequest([property: System.Text.Json.Serialization.JsonRequired] long RowVersion, string? Fingerprint = null);
public sealed record RegimeCancelRequest([property: System.Text.Json.Serialization.JsonRequired] long RowVersion, string Reason);
public sealed record LibraryRequest(DateOnly Date, List<string> Codes);
public sealed record LibraryUpdateRequest(string? Fingerprint);

/// <summary>Chế độ kế toán theo năm tài chính: hồ sơ lựa chọn / chuyển chế độ và thư viện mẫu báo cáo đi kèm.</summary>
public static class RegimeEndpoints
{
    public static void MapRegimeEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/regime-changes");
        api.MapGet("", async (HttpContext http, RegimeChangeService s) => Results.Ok(await s.ListAsync(await http.SessionAsync())));
        api.MapGet("/options", async (HttpContext http, RegimeChangeService s) => Results.Ok(await s.OptionsAsync(await http.SessionAsync())));
        api.MapGet("/chart", async (HttpContext http, string regime) => { (await http.SessionAsync()).Require(Permissions.ReportView); return Results.Ok(RegimeChangeService.BundledChart(regime)); });
        api.MapGet("/{id:guid}", async (HttpContext http, Guid id, RegimeChangeService s) =>
        {
            var (input, result, hashValid) = await s.GetAsync(await http.SessionAsync(), id);
            return Results.Ok(new { input, result, hashValid });
        });
        api.MapPost("/propose", async (HttpContext http, RegimeProposeRequest r, RegimeChangeService s) => Results.Ok(await s.ProposeAsync(await http.SessionAsync(), r.ToVersionId, r.FiscalYearId, r.Chart)));
        api.MapPost("/simulate", async (HttpContext http, RegimeChangeInput r, RegimeChangeService s) => Results.Ok(await s.SimulateAsync(await http.SessionAsync(), r)));
        api.MapPost("", async (HttpContext http, RegimeSaveRequest r, RegimeChangeService s) =>
        {
            var c = await s.SaveAsync(await http.SessionAsync(), r.Input, r.Id, r.RowVersion);
            return Results.Ok(new { c.Id, c.RowVersion });
        });
        api.MapPost("/{id:guid}/apply", async (HttpContext http, Guid id, RegimeApplyRequest r, RegimeChangeService s) =>
        {
            var c = await s.ApplyAsync(await http.SessionAsync(), id, r.RowVersion, r.Fingerprint);
            return Results.Ok(new { c.Id, c.RowVersion, c.VoucherId });
        });
        api.MapPost("/{id:guid}/cancel", async (HttpContext http, Guid id, RegimeCancelRequest r, RegimeChangeService s) => { await s.CancelAsync(await http.SessionAsync(), id, r.RowVersion, r.Reason); return Results.NoContent(); });

        var lib = app.MapGroup("/api/report-library");
        lib.MapGet("", async (HttpContext http, DateOnly date, ReportLibraryService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), date)));
        lib.MapPost("/load", async (HttpContext http, LibraryRequest r, ReportLibraryService s) => Results.Ok(await s.LoadAsync(await http.SessionAsync(), r.Date, r.Codes)));
        // Nhãn báo cáo mà công thức của mẫu có xét ở từng tài khoản chi tiết, để rà tài khoản chưa gắn.
        lib.MapGet("/account-tags", async (HttpContext http, ReportTagReviewService s) => Results.Ok(await s.ReviewAsync(await http.SessionAsync())));
        // Mẫu đã nạp khác bản đi kèm hiện nay: danh sách, so sánh từng chỗ, lấy bản mới về làm nháp.
        lib.MapGet("/updates", async (HttpContext http, ReportLibraryService s) => Results.Ok(await s.UpdatesAsync(await http.SessionAsync())));
        lib.MapGet("/updates/{code}", async (HttpContext http, string code, ReportLibraryService s) => Results.Ok(await s.CompareAsync(await http.SessionAsync(), code)));
        lib.MapPost("/updates/{code}", async (HttpContext http, string code, LibraryUpdateRequest r, ReportLibraryService s) =>
        {
            var d = await s.UpdateAsync(await http.SessionAsync(), code, Seen.Require(r.Fingerprint));
            return Results.Ok(new { d.Id, d.Code, d.Version });
        });
        lib.MapPost("/package-check", async (HttpContext http, LibraryRequest r, ReportLibraryService s) => Results.Ok(await s.CheckAsync(await http.SessionAsync(), r.Date, r.Codes)));
    }
}
