using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Rules;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

public sealed record RoleMappingRequest(string RoleCode, string AccountCode);
public sealed record RuleRequest(string Code, string DocumentType, string BusinessEvent, int Priority, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
    JsonElement Definition, JsonElement TestCases, string? Description);
public sealed record DocumentLineRequest(decimal Amount, Guid? CounterAccountId, Guid? SettleJournalLineId, string? Description, DateOnly? DueDate, Guid? CostCenterId = null);
public sealed record DocumentRequest(string DocumentType, string BusinessEvent, DateOnly VoucherDate, DateOnly PostingDate, string Description,
    Guid? PartnerId, Guid? MainAccountId, List<DocumentLineRequest> Lines, string? CounterpartyName = null, string? CounterpartyUnit = null, int? AttachedCount = null);
public sealed record AllocateRequest(Guid LineA, Guid LineB, decimal Amount, DateOnly? Date, decimal? ForeignAmount = null);
public sealed record AllocateManyItem(Guid LineId, decimal? Amount);
public sealed record AllocateManyRequest(Guid AnchorLineId, IReadOnlyList<AllocateManyItem> Targets, DateOnly? Date);
public sealed record AutoAllocateRequest(Guid AccountId, Guid PartnerId, DateOnly Date, IReadOnlyList<AutoAllocationExpected>? Expected = null);
public sealed record ResultGroupsRequest(List<string?> Groups);
public sealed record ClosingRuleSetRequest(string Code, DateOnly EffectiveFrom, DateOnly? EffectiveTo, List<ClosingStepInput> Steps, string? Description, string? Fingerprint = null);
public sealed record FingerprintRequest(string? Fingerprint);
public sealed record PeriodRequest(Guid PeriodId, bool Production = false);
public sealed record OverheadRequest(Guid PeriodId, OverheadAllocationInput Input, string? Fingerprint = null);
public sealed record YearResultRequest(Guid FiscalYearId, string? Fingerprint);

public static class Phase2Endpoints
{
    private static BusinessDocument ToDoc(DocumentRequest r) => new(r.DocumentType, r.BusinessEvent, r.VoucherDate, r.PostingDate, r.Description,
        r.PartnerId, r.MainAccountId, r.Lines.Select(l => new BusinessDocumentLine(l.Amount, l.CounterAccountId, l.SettleJournalLineId, l.Description, l.DueDate, l.CostCenterId)).ToList(),
        CounterpartyName: r.CounterpartyName, CounterpartyUnit: r.CounterpartyUnit, AttachedCount: r.AttachedCount);

    public static void MapPhase2Endpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---- posting rule engine ----
        api.MapGet("/rules/role-mappings", async (HttpContext http, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            return Results.Ok(await (from m in db.AccountRoleMappings
                                     join a in db.Accounts on m.AccountId equals a.Id
                                     where m.CompanyId == ctx.CompanyId
                                     orderby m.RoleCode
                                     select new { m.RoleCode, accountId = a.Id, accountCode = a.Code }).ToListAsync());
        });
        api.MapPost("/rules/role-mappings", async (HttpContext http, RoleMappingRequest r, PostingRuleService s) =>
        { await s.SetRoleMappingAsync(await http.SessionAsync(), r.RoleCode, r.AccountCode); return Results.NoContent(); });
        api.MapGet("/rules", async (HttpContext http, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            return Results.Ok(await db.PostingRules.Where(r => r.CompanyId == ctx.CompanyId).OrderBy(r => r.Code).ThenBy(r => r.Version)
                .Select(r => new { r.Id, r.Code, r.Version, r.DocumentType, r.BusinessEvent, r.Priority, r.EffectiveFrom, r.EffectiveTo,
                    status = r.Status.ToString(), r.DefinitionJson, r.TestCasesJson, r.LastTestRunJson, r.Description }).ToListAsync());
        });
        api.MapGet("/rules/cash-defaults", async (HttpContext http, PostingRuleService s) => Results.Ok(await s.CashDefaultsAsync(await http.SessionAsync())));
        api.MapPost("/rules/cash-defaults", async (HttpContext http, PostingRuleService s) => Results.Ok(await s.EnableCashDefaultsAsync(await http.SessionAsync())));
        api.MapPost("/rules", async (HttpContext http, RuleRequest r, PostingRuleService s) =>
        {
            if (r.Definition.ValueKind == JsonValueKind.Undefined) throw new DomainException(ErrorCodes.ValidationFailed, "Nội dung gửi lên thiếu: definition.");
            var rule = await s.CreateDraftAsync(await http.SessionAsync(), r.Code, r.DocumentType, r.BusinessEvent, r.Priority, r.EffectiveFrom, r.EffectiveTo,
                r.Definition.GetRawText(), r.TestCases.ValueKind == JsonValueKind.Undefined ? "[]" : r.TestCases.GetRawText(), r.Description);
            return Results.Ok(new { rule.Id, rule.Version });
        });
        api.MapPost("/rules/{id:guid}/test", async (HttpContext http, Guid id, PostingRuleService s) => Results.Ok(await s.RunTestsAsync(await http.SessionAsync(), id)));
        api.MapPost("/rules/{id:guid}/activate", async (HttpContext http, Guid id, PostingRuleService s) =>
        {
            var run = await s.ActivateAsync(await http.SessionAsync(), id);
            return run.Passed ? Results.Ok(run) : Results.UnprocessableEntity(new { code = ErrorCodes.RuleTestFailed, message = "Quy tắc chưa qua bộ test, không kích hoạt.", run });
        });
        api.MapPost("/rules/{id:guid}/retire", async (HttpContext http, Guid id, PostingRuleService s) => { await s.RetireAsync(await http.SessionAsync(), id); return Results.NoContent(); });

        // ---- cash & bank documents ----
        api.MapPost("/documents", async (HttpContext http, DocumentRequest r, BusinessDocumentService s) =>
            Results.Ok(VoucherDto.From(await s.CreateAsync(await http.SessionAsync(), ToDoc(r)))));
        api.MapPost("/documents/suspects", async (HttpContext http, DocumentRequest r, BusinessDocumentService s, Guid? excludeId) =>
            Results.Ok(await s.SuspectsAsync(await http.SessionAsync(), ToDoc(r), excludeId)));
        api.MapPut("/documents/{id:guid}", async (HttpContext http, Guid id, long rowVersion, DocumentRequest r, BusinessDocumentService s) =>
            Results.Ok(VoucherDto.From(await s.UpdateAsync(await http.SessionAsync(), id, rowVersion, ToDoc(r)))));

        api.MapGet("/documents/open-items", async (HttpContext http, string documentType, string businessEvent, Guid partnerId, DateOnly date, BusinessDocumentService s) =>
            Results.Ok(await s.OpenItemsAsync(await http.SessionAsync(), documentType, businessEvent, partnerId, date)));

        // ---- receivables / payables ----
        api.MapGet("/settlement/open-items", async (HttpContext http, Guid accountId, Guid? partnerId, DateOnly asOf, bool? includeSettled, SettlementService s) =>
            Results.Ok(await s.OpenItemsAsync(await http.SessionAsync(), accountId, partnerId, asOf, includeSettled ?? false)));
        api.MapGet("/settlement/allocations", async (HttpContext http, Guid accountId, Guid partnerId, SettlementService s) =>
            Results.Ok(await s.AllocationsAsync(await http.SessionAsync(), accountId, partnerId)));
        api.MapGet("/settlement/allocation-page", async (HttpContext http, Guid accountId, Guid partnerId, DateOnly? from, DateOnly? to, int? skip, int? take, SettlementService s) =>
            Results.Ok(await s.AllocationPageAsync(await http.SessionAsync(), accountId, partnerId, from, to, skip ?? 0, take ?? 50)));
        api.MapGet("/settlement/auto-preview", async (HttpContext http, Guid accountId, Guid partnerId, DateOnly date, SettlementService s) =>
            Results.Ok(await s.PreviewAutoAsync(await http.SessionAsync(), accountId, partnerId, date)));
        api.MapPost("/settlement/allocate", async (HttpContext http, AllocateRequest r, SettlementService s) =>
        {
            var a = await s.AllocateAsync(await http.SessionAsync(), r.LineA, r.LineB, r.Amount, r.Date, r.ForeignAmount);
            return Results.Ok(new { a.Id, a.Amount, a.ForeignAmount, a.AllocationDate });
        });
        api.MapPost("/settlement/allocate-many", async (HttpContext http, AllocateManyRequest r, SettlementService s) =>
        {
            var list = await s.AllocateManyAsync(await http.SessionAsync(), r.AnchorLineId, r.Targets.Select(t => (t.LineId, t.Amount)).ToList(), r.Date);
            return Results.Ok(list.Select(a => new { a.Id, a.DebitLineId, a.CreditLineId, a.Amount, a.AllocationDate }));
        });
        api.MapPost("/settlement/auto", async (HttpContext http, AutoAllocateRequest r, SettlementService s) =>
        {
            var list = await s.AutoAllocateAsync(await http.SessionAsync(), r.AccountId, r.PartnerId, r.Date, r.Expected);
            return Results.Ok(list.Select(a => new { a.Id, a.DebitLineId, a.CreditLineId, a.Amount }));
        });
        // Bù trừ phải thu – phải trả của cùng đối tác: chứng từ nháp, duyệt và ghi sổ ở màn Chứng từ.
        api.MapPost("/settlement/offset/preview", async (HttpContext http, DebtOffsetInput r, DebtOffsetService s) => Results.Ok(await s.PreviewAsync(await http.SessionAsync(), r)));
        api.MapPost("/settlement/offset", async (HttpContext http, DebtOffsetInput r, DebtOffsetService s) =>
        {
            var v = await s.CreateDraftAsync(await http.SessionAsync(), r);
            return Results.Ok(new { v.Id, v.Number, status = v.Status.ToString() });
        });
        api.MapPost("/settlement/{id:guid}/void", async (HttpContext http, Guid id, ReasonRequest r, SettlementService s) =>
        { await s.VoidAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
        api.MapGet("/reports/aging-all", async (HttpContext http, DateOnly asOf, SettlementService s) =>
            Results.Ok(await s.AgingAllAsync(await http.SessionAsync(), asOf)));
        api.MapGet("/reports/aging", async (HttpContext http, Guid accountId, DateOnly asOf, SettlementService s) =>
            Results.Ok(await s.AgingAsync(await http.SessionAsync(), accountId, asOf)));
        api.MapGet("/reports/subledger-reconciliation", async (HttpContext http, DateOnly asOf, SettlementService s) =>
        {
            var r = await s.ReconcileAsync(await http.SessionAsync(), asOf);
            return Results.Ok(new { r.AsOf, r.IsReconciled, r.Rows });
        });
        api.MapGet("/reports/account-ledger", async (HttpContext http, Guid accountId, DateOnly from, DateOnly to, Guid? partnerId, string? currency, Guid? costCenterId, LedgerQueryService q) =>
            Results.Ok(await q.AccountLedgerAsync(await http.SessionAsync(), accountId, from, to, partnerId, currency, costCenterId)));
        api.MapGet("/reports/partner-balances", async (HttpContext http, Guid accountId, DateOnly from, DateOnly to, LedgerQueryService q) =>
            Results.Ok(await q.PartnerBalancesAsync(await http.SessionAsync(), accountId, from, to)));
        api.MapGet("/reports/book-head", async (HttpContext http, DateOnly asOf, Guid? accountId, LedgerQueryService q) =>
            Results.Ok(await q.BookHeadAsync(await http.SessionAsync(), asOf, accountId)));

        // ---- period-end closing ----
        api.MapGet("/closing/rule-sets", async (HttpContext http, ClosingService s) => Results.Ok(await s.ListRuleSetsAsync(await http.SessionAsync())));
        api.MapPost("/closing/rule-sets", async (HttpContext http, ClosingRuleSetRequest r, ClosingService s) =>
        {
            var set = await s.CreateRuleSetAsync(await http.SessionAsync(), r.Code, r.EffectiveFrom, r.EffectiveTo, r.Steps, r.Description);
            return Results.Ok(new { set.Id, set.Version });
        });
        // Bản nháp sửa, xóa được; bộ đã kích hoạt thì không. Dấu của bản đang xem gửi kèm để không đè lên phần người khác vừa sửa.
        api.MapPut("/closing/rule-sets/{id:guid}", async (HttpContext http, Guid id, ClosingRuleSetRequest r, ClosingService s) =>
        {
            var set = await s.UpdateDraftAsync(await http.SessionAsync(), id, Seen.Require(r.Fingerprint), r.EffectiveFrom, r.EffectiveTo, r.Steps, r.Description);
            return Results.Ok(new { set.Id, set.Version });
        });
        api.MapPut("/closing/rule-sets/{id:guid}/result-groups", async (HttpContext http, Guid id, ResultGroupsRequest r, ClosingService s) =>
        { await s.SetResultGroupsAsync(await http.SessionAsync(), id, r.Groups); return Results.NoContent(); });
        api.MapPost("/closing/rule-sets/{id:guid}/discard", async (HttpContext http, Guid id, FingerprintRequest r, ClosingService s) =>
        { await s.DiscardDraftAsync(await http.SessionAsync(), id, Seen.Require(r.Fingerprint)); return Results.NoContent(); });
        api.MapPost("/closing/rule-sets/{id:guid}/activate", async (HttpContext http, Guid id, [Microsoft.AspNetCore.Mvc.FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] FingerprintRequest? r, ClosingService s) =>
        { await s.ActivateRuleSetAsync(await http.SessionAsync(), id, r?.Fingerprint); return Results.NoContent(); });
        api.MapGet("/closing/preview", async (HttpContext http, Guid periodId, bool? production, ClosingService s) =>
            Results.Ok(await s.PreviewInfoAsync(await http.SessionAsync(), periodId, production == true)));
        api.MapPost("/closing/generate", async (HttpContext http, PeriodRequest r, ClosingService s) =>
            Results.Ok(VoucherDto.From(await s.GenerateAsync(await http.SessionAsync(), r.PeriodId, r.Production))));
        // Chia chi phí sản xuất chung cho nhiều đối tượng tính giá thành trước khi tính giá thành.
        api.MapGet("/closing/overhead", async (HttpContext http, Guid periodId, ClosingService s) => Results.Ok(await s.OverheadOptionsAsync(await http.SessionAsync(), periodId)));
        api.MapPost("/closing/overhead/preview", async (HttpContext http, OverheadRequest r, ClosingService s) => Results.Ok(await s.PreviewOverheadAsync(await http.SessionAsync(), r.PeriodId, r.Input)));
        api.MapPost("/closing/overhead", async (HttpContext http, OverheadRequest r, ClosingService s) => Results.Ok(VoucherDto.From(await s.AllocateOverheadAsync(await http.SessionAsync(), r.PeriodId, r.Input, Seen.Require(r.Fingerprint)))));
        api.MapPost("/closing/overhead/clear", async (HttpContext http, PeriodRequest r, ClosingService s) => { await s.ClearOverheadAsync(await http.SessionAsync(), r.PeriodId); return Results.NoContent(); });
        // Đầu năm mới: chuyển lãi, lỗ năm trước (4212 sang 4211).
        api.MapGet("/closing/year-result", async (HttpContext http, YearResultTransferService s) => Results.Ok(await s.ListAsync(await http.SessionAsync())));
        api.MapPost("/closing/year-result", async (HttpContext http, YearResultRequest r, YearResultTransferService s) =>
            Results.Ok(VoucherDto.From(await s.GenerateAsync(await http.SessionAsync(), r.FiscalYearId, Seen.Require(r.Fingerprint)))));
    }
}
