using Hak.Application.Tax;
using Hak.Domain.Tax;

namespace Hak.Api;

public sealed record TaxVerifyFormRequest(string Key, string Hash, string LegalReference);
public sealed record TaxSaveRequest(long RowVersion, List<TaxLineEntry>? Entries, string? Note = null);
public sealed record TaxStepRequest(long RowVersion, string? Reason = null);
public sealed record TaxResultRequest(long RowVersion, string Reference, DateTimeOffset At, string? Note = null);
public sealed record TaxDecisionRequest(long RowVersion, bool Accepted, DateTimeOffset At, string Note);
public sealed record TaxXmlRequest(string Xml);
public sealed record TaxToLedgerRequest(string Authority, string? Code = null, DateOnly? DueDate = null);
public sealed record TaxRecordRequest(TaxObligationEntryKind Kind, decimal Amount, DateOnly Date, string Reference, string? Note = null);
public sealed record TaxPayRequest(Guid JournalLineId, List<TaxPaymentItem> Items, string? Reference = null);
public sealed record TaxOffsetRequest(Guid FromId, Guid ToId, decimal Amount, DateOnly Date, string Reference);
public sealed record TaxReasonRequest(string Reason);
public sealed record PitEndRequest(DateOnly? EffectiveTo = null, string? Reason = null);

/// <summary>Hồ sơ khai thuế, bảng tính TNDN và TNCN, sổ nghĩa vụ thuế. Không có thao tác nào gửi dữ liệu ra ngoài.</summary>
public static class TaxEndpoints
{
    public static void MapTaxEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/tax");
        api.MapGet("/forms", async (HttpContext http, TaxDossierService s) => Results.Ok(new { forms = await s.FormsAsync(await http.SessionAsync()), unsupported = TaxFormCatalog.Unsupported }));
        api.MapGet("/forms/definition", async (HttpContext http, string key, TaxDossierService s) =>
        {
            (await http.SessionAsync()).Require(Hak.Domain.Security.Permissions.ReportView);
            return Results.Ok(new { form = TaxFormCatalog.Forms.FirstOrDefault(f => f.Key == key), appendix = TaxAppendixCatalog.All.FirstOrDefault(a => a.Key == key), pit = TaxFormCatalog.PitParameters.FirstOrDefault(p => p.Key == key) });
        });
        api.MapGet("/forms/choices", async (HttpContext http, string code, DateOnly from, DateOnly to, TaxDossierService s) => Results.Ok(await s.ChoicesAsync(await http.SessionAsync(), code, from, to)));
        api.MapPost("/forms/verify", async (HttpContext http, TaxVerifyFormRequest r, TaxDossierService s) => { await s.VerifyFormAsync(await http.SessionAsync(), r.Key, r.Hash, r.LegalReference); return Results.NoContent(); });

        var d = api.MapGroup("/dossiers");
        d.MapGet("", async (HttpContext http, int year, string? taxType, TaxDossierService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), year, taxType)));
        d.MapPost("", async (HttpContext http, TaxDossierCreate r, TaxDossierService s) => Results.Ok(await s.CreateAsync(await http.SessionAsync(), r)));
        d.MapGet("/{id:guid}", async (HttpContext http, Guid id, TaxDossierService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), id)));
        d.MapPut("/{id:guid}", async (HttpContext http, Guid id, TaxSaveRequest r, TaxDossierService s) => Results.Ok(await s.SaveAsync(await http.SessionAsync(), id, r.RowVersion, r.Entries ?? [], r.Note)));
        d.MapGet("/{id:guid}/compare", async (HttpContext http, Guid id, TaxDossierService s) => Results.Ok(await s.CompareAsync(await http.SessionAsync(), id)));
        d.MapGet("/{id:guid}/books", async (HttpContext http, Guid id, TaxDossierService s) => Results.Ok(await s.BooksChangedAsync(await http.SessionAsync(), id)));
        d.MapPost("/{id:guid}/compare-xml", async (HttpContext http, Guid id, TaxXmlRequest r, TaxAppendixService s) => Results.Ok(await s.CompareXmlAsync(await http.SessionAsync(), id, r.Xml))).LargeBody();
        d.MapGet("/{id:guid}/appendices", async (HttpContext http, Guid id, TaxAppendixService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), id)));
        d.MapGet("/{id:guid}/appendix", async (HttpContext http, Guid id, string key, TaxAppendixService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), id, key)));
        d.MapPost("/{id:guid}/export-appendix", async (HttpContext http, Guid id, string key, TaxAppendixService s) => Results.Ok(await s.ExportAsync(await http.SessionAsync(), id, key)));
        d.MapPost("/{id:guid}/export-xml", async (HttpContext http, Guid id, TaxAppendixService s) => Results.Ok(await s.ExportXmlAsync(await http.SessionAsync(), id)));
        d.MapPost("/{id:guid}/review", async (HttpContext http, Guid id, TaxStepRequest r, TaxDossierService s) => Results.Ok(await s.ReviewAsync(await http.SessionAsync(), id, r.RowVersion)));
        d.MapPost("/{id:guid}/approve", async (HttpContext http, Guid id, TaxStepRequest r, TaxDossierService s) => Results.Ok(await s.ApproveAsync(await http.SessionAsync(), id, r.RowVersion)));
        d.MapPost("/{id:guid}/return", async (HttpContext http, Guid id, TaxStepRequest r, TaxDossierService s) => Results.Ok(await s.ReturnAsync(await http.SessionAsync(), id, r.RowVersion, r.Reason ?? "")));
        d.MapPost("/{id:guid}/cancel", async (HttpContext http, Guid id, TaxStepRequest r, TaxDossierService s) => Results.Ok(await s.CancelAsync(await http.SessionAsync(), id, r.RowVersion, r.Reason ?? "")));
        d.MapPost("/{id:guid}/submitted", async (HttpContext http, Guid id, TaxResultRequest r, TaxDossierService s) => Results.Ok(await s.SubmitAsync(await http.SessionAsync(), id, r.RowVersion, r.Reference, r.At, r.Note)));
        d.MapPost("/{id:guid}/received", async (HttpContext http, Guid id, TaxResultRequest r, TaxDossierService s) => Results.Ok(await s.ReceiveAsync(await http.SessionAsync(), id, r.RowVersion, r.Reference, r.At, r.Note)));
        d.MapPost("/{id:guid}/decision", async (HttpContext http, Guid id, TaxDecisionRequest r, TaxDossierService s) => Results.Ok(await s.DecideAsync(await http.SessionAsync(), id, r.RowVersion, r.Accepted, r.At, r.Note)));
        d.MapPost("/{id:guid}/export", async (HttpContext http, Guid id, TaxDossierService s) => Results.Ok(await s.ExportAsync(await http.SessionAsync(), id)));
        d.MapPost("/{id:guid}/obligation", async (HttpContext http, Guid id, TaxToLedgerRequest r, TaxObligationService s) => Results.Ok(new { id = await s.FromDossierAsync(await http.SessionAsync(), id, r.Authority, r.Code, r.DueDate) }));

        var c = api.MapGroup("/cit");
        c.MapGet("/{year:int}", async (HttpContext http, int year, CitService s) => Results.Ok(await s.WorksheetAsync(await http.SessionAsync(), year)));
        c.MapPost("/adjustments", async (HttpContext http, CitAdjustmentInput r, CitService s) => Results.Ok(new { id = await s.AddAdjustmentAsync(await http.SessionAsync(), r) }));
        c.MapPost("/losses", async (HttpContext http, CitLossInput r, CitService s) => Results.Ok(new { id = await s.AddLossAsync(await http.SessionAsync(), r) }));
        c.MapGet("/{year:int}/extras", async (HttpContext http, int year, CitService s) => Results.Ok(await s.ExtrasAsync(await http.SessionAsync(), year)));
        c.MapPost("/incentives", async (HttpContext http, CitIncentiveInput r, CitService s) => Results.Ok(new { id = await s.AddIncentiveAsync(await http.SessionAsync(), r) }));
        c.MapPost("/units", async (HttpContext http, CitUnitInput r, CitService s) => Results.Ok(new { id = await s.AddUnitAsync(await http.SessionAsync(), r) }));
        c.MapPost("/loss-uses", async (HttpContext http, CitLossUseInput r, CitService s) => Results.Ok(new { id = await s.UseLossAsync(await http.SessionAsync(), r) }));
        c.MapPost("/{kind}/{id:guid}/void", async (HttpContext http, string kind, Guid id, TaxReasonRequest r, CitService s) => { await s.VoidAsync(await http.SessionAsync(), kind, id, r.Reason); return Results.NoContent(); });

        var p = api.MapGroup("/pit");
        p.MapGet("/period", async (HttpContext http, DateOnly from, DateOnly to, PitService s) => Results.Ok(await s.PeriodAsync(await http.SessionAsync(), from, to)));
        p.MapGet("/year/{year:int}", async (HttpContext http, int year, PitService s) => Results.Ok(await s.YearAsync(await http.SessionAsync(), year)));
        p.MapGet("/records", async (HttpContext http, bool? includeVoided, PitService s) => Results.Ok(await s.RecordsAsync(await http.SessionAsync(), includeVoided ?? false)));
        p.MapPost("/profiles", async (HttpContext http, PitProfileInput r, PitService s) => Results.Ok(new { id = await s.AddProfileAsync(await http.SessionAsync(), r) }));
        p.MapPost("/dependants", async (HttpContext http, PitDependantInput r, PitService s) => Results.Ok(new { id = await s.AddDependantAsync(await http.SessionAsync(), r) }));
        p.MapPost("/income", async (HttpContext http, PitIncomeInput r, PitService s) => Results.Ok(new { id = await s.AddIncomeAsync(await http.SessionAsync(), r) }));
        p.MapPost("/{kind}/{id:guid}/end", async (HttpContext http, string kind, Guid id, PitEndRequest r, PitService s) => { await s.EndAsync(await http.SessionAsync(), kind, id, r.EffectiveTo, r.Reason); return Results.NoContent(); });

        var o = api.MapGroup("/obligations");
        o.MapGet("", async (HttpContext http, DateOnly asOf, string? taxType, TaxObligationService s) => { var ctx = await http.SessionAsync(); return Results.Ok(new { rows = await s.ListAsync(ctx, asOf, taxType), ledger = await s.CompareLedgerAsync(ctx, asOf), taxTypes = TaxObligationService.TaxTypes }); });
        o.MapPost("", async (HttpContext http, TaxObligationInput r, TaxObligationService s) => Results.Ok(new { id = await s.CreateAsync(await http.SessionAsync(), r) }));
        o.MapPost("/{id:guid}/entries", async (HttpContext http, Guid id, TaxRecordRequest r, TaxObligationService s) => Results.Ok(new { id = await s.RecordAsync(await http.SessionAsync(), id, r.Kind, r.Amount, r.Date, r.Reference, r.Note) }));
        o.MapGet("/payments", async (HttpContext http, string taxType, Guid? accountId, DateOnly from, DateOnly to, TaxObligationService s) => Results.Ok(await s.CandidatesAsync(await http.SessionAsync(), taxType, accountId, from, to)));
        o.MapPost("/payments", async (HttpContext http, TaxPayRequest r, TaxObligationService s) => Results.Ok(new { count = await s.PayAsync(await http.SessionAsync(), r.JournalLineId, r.Items, r.Reference) }));
        o.MapPost("/offset", async (HttpContext http, TaxOffsetRequest r, TaxObligationService s) => { await s.OffsetAsync(await http.SessionAsync(), r.FromId, r.ToId, r.Amount, r.Date, r.Reference); return Results.NoContent(); });
        o.MapPost("/entries/{id:guid}/reverse", async (HttpContext http, Guid id, TaxReasonRequest r, TaxObligationService s) => { await s.ReverseAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
    }
}
