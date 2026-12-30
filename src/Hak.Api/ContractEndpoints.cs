using Hak.Application.Trade;
using Hak.Domain.Trade;

namespace Hak.Api;

public sealed record ContractDecisionRequest(bool Approve, string? Note);
public sealed record ContractCompleteRequest(string? Note);
public sealed record ContractAmendRequest(DateOnly Date, string Summary, decimal ValueChange, DateOnly? NewExpirationDate, IReadOnlyList<ContractLineChange>? LineChanges);
public sealed record ContractPaymentRequest(decimal Amount, DateOnly Date, string? Note = null);
public sealed record ContractPaymentCancelRequest(string? Reason);
public sealed record ContractVoucherPaymentRequest(string VoucherNumber, decimal? Amount = null);
public sealed record ContractDocumentRequest(string FileName, string FilePath, string? FileType);

public static class ContractEndpoints
{
    public static void MapContractEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/contracts");
        api.MapGet("", async (HttpContext http, InvoiceKind? kind, bool? usable, ContractService s) =>
            Results.Ok(usable == true ? await s.UsableAsync(await http.SessionAsync(), kind) : await s.ListAsync(await http.SessionAsync(), kind)));
        api.MapGet("/page", async (HttpContext http, InvoiceKind? kind, int? skip, int? take, ContractService s) => Results.Ok(await s.ListPageAsync(await http.SessionAsync(), kind, skip ?? 0, take ?? 100)));
        api.MapPost("", async (HttpContext http, ContractInput i, ContractService s) => Results.Ok(new { (await s.CreateAsync(await http.SessionAsync(), i)).Id }));
        api.MapGet("/{id:guid}", async (HttpContext http, Guid id, Guid? editingOrder, ContractService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), id, editingOrder)));
        api.MapPut("/{id:guid}", async (HttpContext http, Guid id, int? version, ContractInput i, ContractService s) => Results.Ok(new { (await s.UpdateAsync(await http.SessionAsync(), id, i, version)).Id }));   // version = phiên bản nội dung đang sửa
        api.MapPost("/{id:guid}/submit", async (HttpContext http, Guid id, int version, ContractService s) => Results.Ok(new { (await s.SubmitAsync(await http.SessionAsync(), id, version)).Id }));   // version = phiên bản nội dung đã xem, bắt buộc
        api.MapPost("/{id:guid}/decide", async (HttpContext http, Guid id, int version, ContractDecisionRequest r, ContractService s) => Results.Ok(new { (await s.DecideAsync(await http.SessionAsync(), id, r.Approve, r.Note, version)).Id }));
        api.MapGet("/{id:guid}/close-check", async (HttpContext http, Guid id, ContractService s) => Results.Ok(await s.CloseCheckAsync(await http.SessionAsync(), id)));
        api.MapPost("/{id:guid}/complete", async (HttpContext http, Guid id, int version, ContractCompleteRequest r, ContractService s) => Results.Ok(new { (await s.CompleteAsync(await http.SessionAsync(), id, r.Note, version)).Id }));
        api.MapPost("/{id:guid}/cancel", async (HttpContext http, Guid id, int version, ReasonRequest r, ContractService s) => Results.Ok(new { (await s.CancelAsync(await http.SessionAsync(), id, r.Reason, version)).Id }));
        api.MapPost("/{id:guid}/amend", async (HttpContext http, Guid id, ContractAmendRequest r, ContractService s) =>
            Results.Ok(new { (await s.AmendAsync(await http.SessionAsync(), id, r.Date, r.Summary, r.ValueChange, r.NewExpirationDate, r.LineChanges)).Code }));
        api.MapPost("/{id:guid}/milestones/{milestoneId:guid}/pay", async (HttpContext http, Guid id, Guid milestoneId, ContractPaymentRequest r, ContractService s) =>
            Results.Ok(new { (await s.RecordPaymentAsync(await http.SessionAsync(), id, milestoneId, r.Amount, r.Date, r.Note)).Id }));
        api.MapPost("/{id:guid}/milestones/{milestoneId:guid}/pay-from-voucher", async (HttpContext http, Guid id, Guid milestoneId, ContractVoucherPaymentRequest r, ContractService s) =>
            Results.Ok(new { (await s.RecordPaymentFromVoucherAsync(await http.SessionAsync(), id, milestoneId, r.VoucherNumber, r.Amount)).Id }));
        api.MapPost("/{id:guid}/milestone-payments/{paymentId:guid}/cancel", async (HttpContext http, Guid id, Guid paymentId, ContractPaymentCancelRequest r, ContractService s) =>
            Results.Ok(new { (await s.CancelPaymentAsync(await http.SessionAsync(), id, paymentId, r.Reason ?? "")).Id }));
        api.MapPost("/{id:guid}/documents", async (HttpContext http, Guid id, ContractDocumentRequest r, ContractService s) =>
            Results.Ok(new { (await s.AddDocumentAsync(await http.SessionAsync(), id, r.FileName, r.FilePath, r.FileType)).Id }));
        api.MapGet("/reports/fulfilment", async (HttpContext http, InvoiceKind? kind, ContractService s) => Results.Ok(await s.FulfilmentReportAsync(await http.SessionAsync(), kind)));
        api.MapGet("/reports/milestones", async (HttpContext http, InvoiceKind? kind, ContractService s) => Results.Ok(await s.MilestoneScheduleAsync(await http.SessionAsync(), kind)));
        api.MapGet("/reports/price-variance", async (HttpContext http, Guid? contractId, InvoiceKind? kind, ContractService s) => Results.Ok(await s.PriceVarianceAsync(await http.SessionAsync(), contractId, kind)));
        api.MapPost("/reports/profit", async (HttpContext http, Hak.Application.Cycles.ContractProfitInput i, Hak.Application.Cycles.ContractProfitService s) => Results.Ok(await s.RunAsync(await http.SessionAsync(), i)));
        api.MapGet("/alerts", async (HttpContext http, InvoiceKind? kind, ContractService s) => Results.Ok(await s.AlertsAsync(await http.SessionAsync(), kind)));
    }
}
