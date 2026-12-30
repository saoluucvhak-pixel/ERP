using Hak.Application.Tax;

namespace Hak.Api;

public sealed record ResourceSourceRequest(ResourceSourceInput Source, long? RowVersion = null);
public sealed record ResourceVoucherRequest(Guid PeriodId, string? Fingerprint = null);
/// <summary>Đưa số của một kỳ vào sổ nghĩa vụ thuế. Thuế tài nguyên: gửi <paramref name="PeriodId"/> cho tháng hoặc <paramref name="Year"/> cho quyết toán năm; các bảng khác gửi khoảng ngày.</summary>
public sealed record TaxDeclareRequest(string Authority, DateOnly Date, string Reference, DateOnly? DueDate = null, Guid? PeriodId = null, int? Year = null, DateOnly? From = null, DateOnly? To = null);
public sealed record WithholdingCreateRequest(WithholdingInput Input, string? Fingerprint = null);
public sealed record NoInvoiceMarkRequest(Guid JournalLineId, bool Marked, string? Note = null);

/// <summary>Thuế tài nguyên, phí thu hộ, thuế nhà thầu, TNCN từ đầu tư vốn và phần gợi ý chi phí không được trừ. Không gửi dữ liệu ra ngoài.</summary>
public static class SectorTaxEndpoints
{
    public static void MapSectorTaxEndpoints(this WebApplication app)
    {
        var r = app.MapGroup("/api/resource-tax");
        r.MapGet("/sources", async (HttpContext http, ResourceTaxService s) => Results.Ok(await s.SourcesAsync(await http.SessionAsync())));
        r.MapPost("/sources", async (HttpContext http, ResourceSourceRequest q, ResourceTaxService s) => Results.Ok(new { (await s.SaveSourceAsync(await http.SessionAsync(), null, q.Source)).Id }));
        r.MapPut("/sources/{id:guid}", async (HttpContext http, Guid id, ResourceSourceRequest q, ResourceTaxService s) => Results.Ok(new { (await s.SaveSourceAsync(await http.SessionAsync(), id, q.Source, q.RowVersion ?? 0)).Id }));
        r.MapPost("/rates", async (HttpContext http, ResourceRateInput q, ResourceTaxService s) => Results.Ok(new { (await s.AddRateAsync(await http.SessionAsync(), q)).Id }));
        r.MapPost("/rates/{id:guid}/void", async (HttpContext http, Guid id, ReasonRequest q, ResourceTaxService s) => { await s.VoidRateAsync(await http.SessionAsync(), id, q.Reason); return Results.NoContent(); });
        r.MapPost("/entries", async (HttpContext http, ResourceEntryInput q, ResourceTaxService s) => Results.Ok(new { (await s.SaveEntryAsync(await http.SessionAsync(), q)).Id }));
        r.MapPost("/entries/{id:guid}/void", async (HttpContext http, Guid id, ReasonRequest q, ResourceTaxService s) => { await s.VoidEntryAsync(await http.SessionAsync(), id, q.Reason); return Results.NoContent(); });
        r.MapGet("/month", async (HttpContext http, Guid periodId, ResourceTaxService s) => Results.Ok(await s.MonthAsync(await http.SessionAsync(), periodId)));
        r.MapGet("/year", async (HttpContext http, int year, ResourceTaxService s) => Results.Ok(await s.YearAsync(await http.SessionAsync(), year)));
        r.MapPost("/voucher", async (HttpContext http, ResourceVoucherRequest q, ResourceTaxService s) => { var v = await s.CreateVoucherAsync(await http.SessionAsync(), q.PeriodId, Seen.Require(q.Fingerprint)); return Results.Ok(new { v.Id, v.Number }); });
        r.MapPost("/declare", async (HttpContext http, TaxDeclareRequest q, ResourceTaxService s) => Results.Ok(new { id = await s.DeclareAsync(await http.SessionAsync(), q.PeriodId, q.Year, q.Authority, q.DueDate, q.Date, q.Reference) }));
        r.MapGet("/fees", async (HttpContext http, DateOnly from, DateOnly to, ResourceTaxService s) => Results.Ok(await s.FeesAsync(await http.SessionAsync(), from, to)));
        r.MapPost("/fees/declare", async (HttpContext http, TaxDeclareRequest q, ResourceTaxService s) => { var (from, to) = Range(q); return Results.Ok(new { id = await s.DeclareFeesAsync(await http.SessionAsync(), from, to, q.Authority, q.DueDate, q.Date, q.Reference) }); });

        var w = app.MapGroup("/api/withholding-tax");
        w.MapGet("/terms", async (HttpContext http, WithholdingTaxService s) => Results.Ok(await s.TermsAsync(await http.SessionAsync())));
        w.MapPost("/terms", async (HttpContext http, WithholdingTermInput q, WithholdingTaxService s) => Results.Ok(new { (await s.AddTermAsync(await http.SessionAsync(), q)).Id }));
        w.MapPost("/terms/{id:guid}/void", async (HttpContext http, Guid id, ReasonRequest q, WithholdingTaxService s) => { await s.VoidTermAsync(await http.SessionAsync(), id, q.Reason); return Results.NoContent(); });
        w.MapPost("/preview", async (HttpContext http, WithholdingInput q, WithholdingTaxService s) => Results.Ok(await s.PreviewAsync(await http.SessionAsync(), q)));
        w.MapPost("/vouchers", async (HttpContext http, WithholdingCreateRequest q, WithholdingTaxService s) => { var v = await s.CreateAsync(await http.SessionAsync(), q.Input, Seen.Require(q.Fingerprint)); return Results.Ok(new { v.Id, v.Number }); });
        w.MapGet("/listing", async (HttpContext http, DateOnly from, DateOnly to, WithholdingTaxService s) => Results.Ok(await s.ListingAsync(await http.SessionAsync(), from, to)));
        w.MapPost("/declare", async (HttpContext http, TaxDeclareRequest q, WithholdingTaxService s) => { var (from, to) = Range(q); return Results.Ok(new { id = await s.DeclareAsync(await http.SessionAsync(), from, to, q.Authority, q.DueDate, q.Date, q.Reference) }); });
        w.MapGet("/investment-pit", async (HttpContext http, DateOnly from, DateOnly to, WithholdingTaxService s) => Results.Ok(await s.InvestmentPitAsync(await http.SessionAsync(), from, to)));
        w.MapPost("/investment-pit/declare", async (HttpContext http, TaxDeclareRequest q, WithholdingTaxService s) => { var (from, to) = Range(q); return Results.Ok(new { id = await s.DeclareInvestmentPitAsync(await http.SessionAsync(), from, to, q.Authority, q.DueDate, q.Date, q.Reference) }); });

        var c = app.MapGroup("/api/tax/cit-suggestions");
        c.MapGet("", async (HttpContext http, int year, CitService s) => Results.Ok(await s.SuggestAdjustmentsAsync(await http.SessionAsync(), year)));
        c.MapGet("/thresholds", async (HttpContext http, CitService s) => Results.Ok(await s.ThresholdsAsync(await http.SessionAsync())));
        c.MapPost("/thresholds", async (HttpContext http, CashThresholdInput q, CitService s) => Results.Ok(new { id = await s.AddThresholdAsync(await http.SessionAsync(), q) }));
        c.MapPost("/thresholds/{id:guid}/void", async (HttpContext http, Guid id, ReasonRequest q, CitService s) => { await s.VoidThresholdAsync(await http.SessionAsync(), id, q.Reason); return Results.NoContent(); });
        c.MapGet("/no-invoice", async (HttpContext http, DateOnly from, DateOnly to, Guid? accountId, bool? markedOnly, CitService s) => Results.Ok(await s.NoInvoiceLinesAsync(await http.SessionAsync(), from, to, accountId, markedOnly ?? false)));
        c.MapPost("/no-invoice", async (HttpContext http, NoInvoiceMarkRequest q, CitService s) => { await s.MarkNoInvoiceAsync(await http.SessionAsync(), q.JournalLineId, q.Marked, q.Note); return Results.NoContent(); });
        c.MapGet("/interest-cap", async (HttpContext http, int year, decimal? profit, CitService s) => Results.Ok(await s.InterestCapAsync(await http.SessionAsync(), year, profit)));
        c.MapGet("/interest-cap/rules", async (HttpContext http, CitService s) => Results.Ok(await s.InterestCapRulesAsync(await http.SessionAsync())));
        c.MapPost("/interest-cap/rules", async (HttpContext http, InterestCapRuleInput q, CitService s) => Results.Ok(new { id = await s.AddInterestCapRuleAsync(await http.SessionAsync(), q) }));
        c.MapPost("/interest-cap/rules/{id:guid}/void", async (HttpContext http, Guid id, ReasonRequest q, CitService s) => { await s.VoidInterestCapRuleAsync(await http.SessionAsync(), id, q.Reason); return Results.NoContent(); });
        c.MapGet("/interest-cap/related-party", async (HttpContext http, CitService s) => Results.Ok(await s.RelatedPartyYearsAsync(await http.SessionAsync())));
        c.MapPost("/interest-cap/related-party", async (HttpContext http, RelatedPartyYearInput q, CitService s) => Results.Ok(new { id = await s.AddRelatedPartyYearAsync(await http.SessionAsync(), q) }));
        c.MapPost("/interest-cap/related-party/{id:guid}/void", async (HttpContext http, Guid id, ReasonRequest q, CitService s) => { await s.VoidRelatedPartyYearAsync(await http.SessionAsync(), id, q.Reason); return Results.NoContent(); });
    }

    private static (DateOnly From, DateOnly To) Range(TaxDeclareRequest q) => q is { From: { } from, To: { } to } ? (from, to)
        : throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.ValidationFailed, "Phải chọn khoảng ngày của kỳ khai.");
}
