using Hak.Application.Payroll;

namespace Hak.Api;

public sealed record ExchangeKeyRequest(string SourceSystem, string KeyId);
public sealed record RotateExchangeKeyRequest(string KeyId, string Reason);

public sealed record PayrollVersionRequest(long RowVersion, string? Reason = null);
public sealed record CompensationBatchRequest(List<CompensationInput> Rows);
public sealed record PayrollEndRequest(DateOnly? EffectiveTo, string? Reason);
public sealed record PayrollDeductionRequest(bool PerEmployee);

public static class PayrollEndpoints
{
    public static void MapPayrollEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/payroll");
        // The raw body is the signed package; it is verified as received (no re-serialisation before the signature check).
        api.MapPost("/import", async (HttpContext http, bool? commit, PayrollService s) =>
        {
            using var reader = new StreamReader(http.Request.Body);
            return Results.Ok(await s.ProcessAsync(await http.SessionAsync(), await reader.ReadToEndAsync(), commit ?? false));
        }).LargeBody();
        var keys = app.MapGroup("/api/exchange/keys");
        keys.MapGet("", async (HttpContext http, Hak.Application.Exchange.ExchangeKeyService s) => Results.Ok(await s.ListAsync(await http.SessionAsync())));
        keys.MapPost("", async (HttpContext http, ExchangeKeyRequest r, Hak.Application.Exchange.ExchangeKeyService s) =>
            Results.Ok(await s.IssueAsync(await http.SessionAsync(), r.SourceSystem, r.KeyId)));
        keys.MapPost("/{id:guid}/deactivate", async (HttpContext http, Guid id, ReasonRequest r, Hak.Application.Exchange.ExchangeKeyService s) =>
        { await s.DeactivateAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
        // Cấp lại: ngừng khóa cũ + cấp khóa mới trong một giao dịch; phản hồi mang bí mật mới nên đường dẫn nằm trong danh sách loại trừ idempotency.
        keys.MapPost("/{id:guid}/rotate", async (HttpContext http, Guid id, RotateExchangeKeyRequest r, Hak.Application.Exchange.ExchangeKeyService s) =>
            Results.Ok(await s.RotateAsync(await http.SessionAsync(), id, r.KeyId, r.Reason)));

        api.MapGet("/sheets", async (HttpContext http, DateOnly from, DateOnly to, PayrollService s) => Results.Ok(await s.SheetsAsync(await http.SessionAsync(), from, to)));
        api.MapGet("/sheets/{id:guid}", async (HttpContext http, Guid id, PayrollService s) => Results.Ok(await s.SheetAsync(await http.SessionAsync(), id)));
        api.MapGet("/summary", async (HttpContext http, DateOnly from, DateOnly to, PayrollService s) => Results.Ok(await s.SummaryAsync(await http.SessionAsync(), from, to)));

        // ---- lập và tính lương trên HAK ----
        api.MapGet("/policies", async (HttpContext http, NativePayrollService s) => Results.Ok(await s.PoliciesAsync(await http.SessionAsync())));
        api.MapPost("/policies", async (HttpContext http, PayrollPolicyInput r, NativePayrollService s) => Results.Ok(new { id = await s.AddPolicyAsync(await http.SessionAsync(), r) }));
        api.MapPost("/policies/{id:guid}/void", async (HttpContext http, Guid id, ReasonRequest r, NativePayrollService s) => { await s.VoidPolicyAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
        api.MapGet("/compensations", async (HttpContext http, bool? includeVoided, NativePayrollService s) => Results.Ok(await s.CompensationsAsync(await http.SessionAsync(), includeVoided ?? false)));
        api.MapPost("/compensations", async (HttpContext http, CompensationBatchRequest r, NativePayrollService s) => Results.Ok(new { count = await s.AddCompensationsAsync(await http.SessionAsync(), r.Rows ?? []) }));
        api.MapPost("/compensations/{id:guid}/end", async (HttpContext http, Guid id, PayrollEndRequest r, NativePayrollService s) => { await s.EndCompensationAsync(await http.SessionAsync(), id, r.EffectiveTo, r.Reason); return Results.NoContent(); });
        api.MapGet("/candidates", async (HttpContext http, DateOnly from, DateOnly to, NativePayrollService s) => Results.Ok(await s.CandidatesAsync(await http.SessionAsync(), from, to)));
        api.MapGet("/runs", async (HttpContext http, NativePayrollService s) => Results.Ok(await s.RunsAsync(await http.SessionAsync())));
        api.MapGet("/runs/{id:guid}", async (HttpContext http, Guid id, NativePayrollService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), id)));
        api.MapPost("/runs", async (HttpContext http, PayrollRunInput r, NativePayrollService s) => Results.Ok(new { id = await s.SaveAsync(await http.SessionAsync(), null, r) }));
        api.MapPut("/runs/{id:guid}", async (HttpContext http, Guid id, PayrollRunInput r, NativePayrollService s) => Results.Ok(new { id = await s.SaveAsync(await http.SessionAsync(), id, r) }));
        api.MapPost("/runs/{id:guid}/confirm", async (HttpContext http, Guid id, PayrollVersionRequest r, NativePayrollService s) =>
        { var v = await s.ConfirmAsync(await http.SessionAsync(), id, r.RowVersion); return Results.Ok(new { voucherId = v.Id, number = v.Number }); });
        api.MapPost("/runs/{id:guid}/reopen", async (HttpContext http, Guid id, PayrollVersionRequest r, NativePayrollService s) => { await s.ReopenAsync(await http.SessionAsync(), id, r.RowVersion); return Results.NoContent(); });
        api.MapPost("/runs/{id:guid}/cancel", async (HttpContext http, Guid id, PayrollVersionRequest r, NativePayrollService s) => { await s.CancelAsync(await http.SessionAsync(), id, r.RowVersion, r.Reason); return Results.NoContent(); });
        api.MapGet("/deduction-setting", async (HttpContext http, NativePayrollService s) => Results.Ok(new { perEmployee = await s.DeductionPerEmployeeAsync(await http.SessionAsync()) }));
        api.MapPut("/deduction-setting", async (HttpContext http, PayrollDeductionRequest r, NativePayrollService s) => { await s.SetDeductionPerEmployeeAsync(await http.SessionAsync(), r.PerEmployee); return Results.NoContent(); });
    }
}
