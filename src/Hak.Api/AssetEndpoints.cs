using Hak.Domain.Assets;
using Hak.Application.Assets;

namespace Hak.Api;

public sealed record DisposeAssetRequest(DateOnly Date, Guid ResidualAccountId, string Description);

public sealed record AssetDecisionRequest(bool Approve, string? Note);
public sealed record AssetLinkRequest(Guid AssetId);
public sealed record MaintenanceRequestInput(Guid AssetId, Hak.Domain.Assets.MaintenancePriority Priority, string Description);
public sealed record RepairIssueRequest(Guid WarehouseId, Guid CounterAccountId, DateOnly Date, Guid? CostCenterId = null, IReadOnlyList<RepairMaterialLotsInput>? Lots = null);
public sealed record RepairTestRequest(decimal ActualLaborCost, string? Note);
public sealed record RepairAcceptRequest(bool Passed, string? Note);
public sealed record PreventiveScheduleRequest(Guid? Id, Guid AssetId, string TaskName, int FrequencyDays, DateOnly NextDueDate, bool IsActive = true);
public sealed record AssetUsageRequest(Guid PeriodId, decimal Quantity);
public sealed record AssetFrequencyRequest(Hak.Domain.Assets.AllocationFrequency Frequency);
public sealed record AssetAssignRequest(string Department, string? Custodian, string? Location, DateOnly Date, string? Note, string? DocumentNo = null);
public sealed record RepairCloseRequest(Hak.Domain.Assets.RepairNature Nature = Hak.Domain.Assets.RepairNature.Expense);
public sealed record AssetResumeRequest(DateOnly Date);
public sealed record AssetImprovementRequest(ImprovementInput Input, string? Fingerprint = null);
public sealed record TaxDepreciationRequest(Guid FiscalYearId, string LegalBasis, string? Fingerprint = null);
public sealed record AssetCountCreateRequest(DateOnly Date, string? Note);

public static class AssetEndpoints
{
    public static void MapAssetEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/assets");
        api.MapGet("", async (HttpContext http, DateOnly asOf, AssetService s) =>
        {
            var ctx = await http.SessionAsync();
            var rows = await s.RegisterAsync(ctx, asOf);
            // Người bảo trì không xem báo cáo: chỉ nhận diện tài sản, không có nguyên giá và giá trị còn lại.
            return ctx.Permissions.Contains(Hak.Domain.Security.Permissions.ReportView) ? Results.Ok(rows) : Results.Ok(rows.Select(r => new { r.Id, r.Code, r.Name, r.Class, r.Kind, r.Status }));
        });
        api.MapGet("/book", async (HttpContext http, DateOnly asOf, AssetService s) => Results.Ok(await s.BookAsync(await http.SessionAsync(), asOf)));
        // Sổ theo mẫu Phụ lục III Thông tư 99: S21, S22, S23.
        api.MapGet("/book/fixed", async (HttpContext http, DateOnly asOf, AssetBookService s) => Results.Ok(await s.FixedAssetsAsync(await http.SessionAsync(), asOf)));
        api.MapGet("/book/locations", async (HttpContext http, DateOnly asOf, AssetBookService s) => Results.Ok(await s.LocationsAsync(await http.SessionAsync(), asOf)));
        api.MapGet("/{id:guid}/card", async (HttpContext http, Guid id, DateOnly asOf, AssetBookService s) => Results.Ok(await s.CardAsync(await http.SessionAsync(), id, asOf)));
        api.MapPut("/{id:guid}/profile", async (HttpContext http, Guid id, AssetProfile r, AssetService s) => { await s.SetProfileAsync(await http.SessionAsync(), id, r); return Results.NoContent(); });
        api.MapPost("", async (HttpContext http, AssetInput input, AssetService s) => Results.Ok(await s.CreateAsync(await http.SessionAsync(), input)));
        api.MapGet("/{id:guid}", async (HttpContext http, Guid id, AssetService s) => Results.Ok(await s.DetailAsync(await http.SessionAsync(), id)));
        api.MapPost("/{id:guid}/activate", async (HttpContext http, Guid id, AssetService s) => Results.Ok(await s.ActivateAsync(await http.SessionAsync(), id)));
        api.MapPost("/{id:guid}/cancel", async (HttpContext http, Guid id, ReasonRequest r, AssetService s) =>
        { await s.CancelDraftAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
        api.MapPost("/{id:guid}/dispose", async (HttpContext http, Guid id, DisposeAssetRequest r, AssetService s) =>
            Results.Ok(await s.DisposeAsync(await http.SessionAsync(), id, r.Date, r.ResidualAccountId, r.Description)));
        api.MapPost("/{id:guid}/dispose/reverse", async (HttpContext http, Guid id, ReasonRequest r, AssetService s) =>
            Results.Ok(await s.ReverseDisposalAsync(await http.SessionAsync(), id, r.Reason)));
        api.MapGet("/cost-candidates", async (HttpContext http, Guid accountId, AssetService s) =>
            Results.Ok(await s.CostCandidatesAsync(await http.SessionAsync(), accountId)));
        api.MapGet("/{id:guid}/expense-splits", async (HttpContext http, Guid id, AssetService s) => Results.Ok(await s.ExpenseSplitsAsync(await http.SessionAsync(), id)));
        api.MapPut("/{id:guid}/expense-splits", async (HttpContext http, Guid id, DateOnly? from, bool? replaceLater, IReadOnlyList<ExpenseSplitInput> r, AssetService s) => Results.Ok(await s.SetExpenseSplitsAsync(await http.SessionAsync(), id, r, from, replaceLater ?? false)));
        api.MapGet("/{id:guid}/expense-splits/plan", async (HttpContext http, Guid id, DateOnly? from, bool? replaceLater, AssetService s) => Results.Ok(await s.ExpenseSplitPlanAsync(await http.SessionAsync(), id, from, replaceLater ?? false)));
        api.MapPut("/{id:guid}/allocation-info", async (HttpContext http, Guid id, AllocationInfoRequest r, AssetService s) => { await s.SetAllocationInfoAsync(await http.SessionAsync(), id, r.Info(), r.Change()); return Results.NoContent(); });
        api.MapGet("/{id:guid}/allocation-history", async (HttpContext http, Guid id, AssetService s) => Results.Ok(await s.AllocationHistoryAsync(await http.SessionAsync(), id)));
        api.MapGet("/info-review", async (HttpContext http, AssetService s) => Results.Ok(await s.InfoReviewAsync(await http.SessionAsync())));
        api.MapGet("/{id:guid}/usage", async (HttpContext http, Guid id, AssetService s) => Results.Ok(await s.UsageAsync(await http.SessionAsync(), id)));
        api.MapPut("/{id:guid}/usage", async (HttpContext http, Guid id, AssetUsageRequest r, AssetService s) => Results.Ok(await s.RecordUsageAsync(await http.SessionAsync(), id, r.PeriodId, r.Quantity)));
        api.MapPut("/{id:guid}/frequency", async (HttpContext http, Guid id, AssetFrequencyRequest r, AssetService s) => { await s.SetFrequencyAsync(await http.SessionAsync(), id, r.Frequency); return Results.NoContent(); });
        api.MapGet("/expense-allocation", async (HttpContext http, DateOnly from, DateOnly to, AssetService s) => Results.Ok(await s.ExpenseAllocationAsync(await http.SessionAsync(), from, to)));
        api.MapGet("/reconciliation", async (HttpContext http, DateOnly asOf, AssetService s) =>
            Results.Ok(await s.ReconcileAsync(await http.SessionAsync(), asOf)));
        api.MapGet("/reconciliation/accounts/{accountId:guid}", async (HttpContext http, Guid accountId, DateOnly asOf, AssetService s) => Results.Ok(await s.ReconcileDetailAsync(await http.SessionAsync(), accountId, asOf)));
        api.MapGet("/roll-forward", async (HttpContext http, DateOnly from, DateOnly to, AssetService s) => Results.Ok(await s.RollForwardAsync(await http.SessionAsync(), from, to)));
        api.MapGet("/expense-allocation/detail", async (HttpContext http, DateOnly from, DateOnly to, AssetService s) => Results.Ok(await s.ExpenseDetailAsync(await http.SessionAsync(), from, to)));

        // Chu trình quản lý tài sản: đề nghị mua sắm → bàn giao → kiểm kê.
        api.MapGet("/requests", async (HttpContext http, AssetCycleService s) => Results.Ok(await s.RequestsAsync(await http.SessionAsync())));
        api.MapPost("/requests", async (HttpContext http, AssetRequestInput i, AssetCycleService s) => Results.Ok(await s.RequestAsync(await http.SessionAsync(), i)));
        api.MapPost("/requests/{id:guid}/decide", async (HttpContext http, Guid id, AssetDecisionRequest r, AssetCycleService s) =>
            Results.Ok(await s.DecideAsync(await http.SessionAsync(), id, r.Approve, r.Note)));
        api.MapPost("/requests/{id:guid}/cancel", async (HttpContext http, Guid id, ReasonRequest r, AssetCycleService s) =>
            Results.Ok(await s.CancelRequestAsync(await http.SessionAsync(), id, r.Reason)));
        api.MapPost("/requests/{id:guid}/link", async (HttpContext http, Guid id, AssetLinkRequest r, AssetCycleService s) =>
            Results.Ok(await s.LinkAssetAsync(await http.SessionAsync(), id, r.AssetId)));
        api.MapPost("/requests/{id:guid}/asset", async (HttpContext http, Guid id, AssetInput input, AssetCycleService s, AssetService assets) =>
            Results.Ok(await s.CreateAssetAsync(await http.SessionAsync(), id, input, assets)));
        api.MapGet("/assignments", async (HttpContext http, AssetCycleService s) => Results.Ok(await s.CurrentAsync(await http.SessionAsync())));
        api.MapGet("/{id:guid}/assignments", async (HttpContext http, Guid id, AssetCycleService s) => Results.Ok(await s.AssignmentHistoryAsync(await http.SessionAsync(), id)));
        api.MapPost("/{id:guid}/assign", async (HttpContext http, Guid id, AssetAssignRequest r, AssetCycleService s) =>
            Results.Ok(await s.AssignAsync(await http.SessionAsync(), id, r.Department, r.Custodian, r.Location, r.Date, r.Note, r.DocumentNo)));
        api.MapGet("/counts", async (HttpContext http, AssetCycleService s) => Results.Ok(await s.CountsAsync(await http.SessionAsync())));
        api.MapPost("/counts", async (HttpContext http, AssetCountCreateRequest r, AssetCycleService s) => Results.Ok(await s.CreateCountAsync(await http.SessionAsync(), r.Date, r.Note)));
        api.MapPut("/counts/{id:guid}/lines", async (HttpContext http, Guid id, IReadOnlyList<AssetCountLineInput> lines, AssetCycleService s) =>
            Results.Ok(await s.RecordAsync(await http.SessionAsync(), id, lines)));
        api.MapPost("/counts/{id:guid}/complete", async (HttpContext http, Guid id, AssetCycleService s) => Results.Ok(await s.CompleteAsync(await http.SessionAsync(), id)));
        api.MapPost("/counts/{id:guid}/cancel", async (HttpContext http, Guid id, ReasonRequest r, AssetCycleService s) =>
        { await s.CancelCountAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });

        // Bảo trì, sửa chữa (CMMS) và Nhật ký tài sản.
        api.MapGet("/maintenance/requests", async (HttpContext http, Guid? assetId, AssetRepairService s) => Results.Ok(await s.RequestsAsync(await http.SessionAsync(), assetId)));
        api.MapPost("/maintenance/requests", async (HttpContext http, MaintenanceRequestInput i, AssetRepairService s) => Results.Ok(await s.RequestAsync(await http.SessionAsync(), i.AssetId, i.Priority, i.Description)));
        api.MapPost("/maintenance/requests/{id:guid}/reject", async (HttpContext http, Guid id, ReasonRequest r, AssetRepairService s) => Results.Ok(await s.RejectRequestAsync(await http.SessionAsync(), id, r.Reason)));
        api.MapGet("/repairs", async (HttpContext http, Guid? assetId, AssetRepairService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), assetId)));
        api.MapPost("/repairs", async (HttpContext http, AssetRepairInput i, AssetRepairService s) => Results.Ok(await s.CreateAsync(await http.SessionAsync(), i)));
        api.MapPut("/repairs/{id:guid}/plan", async (HttpContext http, Guid id, AssetRepairInput i, AssetRepairService s) => Results.Ok(await s.UpdatePlanAsync(await http.SessionAsync(), id, i)));
        api.MapPost("/repairs/{id:guid}/submit", async (HttpContext http, Guid id, long rowVersion, AssetRepairService s) => Results.Ok(await s.SubmitAsync(await http.SessionAsync(), id, rowVersion)));
        api.MapPost("/repairs/{id:guid}/decide", async (HttpContext http, Guid id, long rowVersion, AssetDecisionRequest r, AssetRepairService s) => Results.Ok(await s.DecideAsync(await http.SessionAsync(), id, r.Approve, r.Note, rowVersion)));
        api.MapPost("/repairs/{id:guid}/start", async (HttpContext http, Guid id, AssetRepairService s) => Results.Ok(await s.StartAsync(await http.SessionAsync(), id)));
        api.MapPost("/repairs/{id:guid}/issue", async (HttpContext http, Guid id, RepairIssueRequest r, AssetRepairService s) => Results.Ok(await s.IssueMaterialsAsync(await http.SessionAsync(), id, r.WarehouseId, r.CounterAccountId, r.Date, r.CostCenterId, r.Lots)));
        api.MapPost("/repairs/{id:guid}/test", async (HttpContext http, Guid id, RepairTestRequest r, AssetRepairService s) => Results.Ok(await s.RequestAcceptanceAsync(await http.SessionAsync(), id, r.ActualLaborCost, r.Note)));
        api.MapPost("/repairs/{id:guid}/accept", async (HttpContext http, Guid id, RepairAcceptRequest r, AssetRepairService s) => Results.Ok(await s.AcceptAsync(await http.SessionAsync(), id, r.Passed, r.Note)));
        api.MapPost("/repairs/{id:guid}/close", async (HttpContext http, Guid id, [Microsoft.AspNetCore.Mvc.FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] RepairCloseRequest? r, AssetRepairService s) =>
            Results.Ok(await s.CloseAsync(await http.SessionAsync(), id, r?.Nature ?? Hak.Domain.Assets.RepairNature.Expense)));
        api.MapGet("/repairs/{id:guid}/cost-candidates", async (HttpContext http, Guid id, DateOnly from, DateOnly to, AssetRepairService s) => Results.Ok(await s.CostCandidatesAsync(await http.SessionAsync(), id, from, to)));
        api.MapPut("/repairs/{id:guid}/cost-sources", async (HttpContext http, Guid id, long rowVersion, IReadOnlyList<AssetCostSourceInput> r, AssetRepairService s) => { await s.SetCostSourcesAsync(await http.SessionAsync(), id, r, rowVersion); return Results.NoContent(); });
        api.MapGet("/{id:guid}/repair-warnings", async (HttpContext http, Guid id, DateOnly date, AssetRepairService s) => Results.Ok(await s.WarningsAsync(await http.SessionAsync(), id, date)));

        // Nâng cấp tăng nguyên giá, tạm dừng.
        api.MapGet("/improvements", async (HttpContext http, Guid? assetId, AssetImprovementService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), assetId)));
        api.MapPost("/{id:guid}/improvements/preview", async (HttpContext http, Guid id, AssetImprovementRequest r, AssetImprovementService s) => Results.Ok(await s.PreviewAsync(await http.SessionAsync(), id, r.Input)));
        api.MapPost("/{id:guid}/improvements", async (HttpContext http, Guid id, AssetImprovementRequest r, AssetImprovementService s) => { var x = await s.CreateAsync(await http.SessionAsync(), id, r.Input, Seen.Require(r.Fingerprint)); return Results.Ok(new { x.Id }); });
        api.MapPost("/improvements/{id:guid}/void", async (HttpContext http, Guid id, ReasonRequest r, AssetImprovementService s) => { await s.VoidAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
        api.MapPost("/{id:guid}/suspensions", async (HttpContext http, Guid id, SuspensionInput r, AssetService s) => { var x = await s.SuspendAsync(await http.SessionAsync(), id, r); return Results.Ok(new { x.Id }); });
        api.MapPost("/suspensions/{id:guid}/resume", async (HttpContext http, Guid id, AssetResumeRequest r, AssetService s) => { await s.ResumeAsync(await http.SessionAsync(), id, r.Date); return Results.NoContent(); });
        api.MapPost("/suspensions/{id:guid}/cancel", async (HttpContext http, Guid id, ReasonRequest r, AssetService s) => { await s.CancelSuspensionAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });

        // Bảo hiểm, bồi thường, kiểm định và hồ sơ chăm sóc tài sản.
        api.MapGet("/care", async (HttpContext http, Guid? assetId, int? days, AssetComplianceService s) => Results.Ok(await s.CareAsync(await http.SessionAsync(), assetId, days ?? AssetComplianceService.DefaultAlertDays)));
        api.MapGet("/due", async (HttpContext http, int? days, AssetComplianceService s) => Results.Ok(await s.AlertsAsync(await http.SessionAsync(), days ?? AssetComplianceService.DefaultAlertDays)));
        api.MapGet("/insurance", async (HttpContext http, Guid? assetId, int? days, AssetComplianceService s) => Results.Ok(await s.PoliciesAsync(await http.SessionAsync(), assetId, days ?? AssetComplianceService.DefaultAlertDays)));
        api.MapPost("/insurance", async (HttpContext http, InsurancePolicyInput r, AssetComplianceService s) => { var x = await s.SavePolicyAsync(await http.SessionAsync(), null, r); return Results.Ok(new { x.Id }); });
        api.MapPut("/insurance/{id:guid}", async (HttpContext http, Guid id, long rowVersion, InsurancePolicyInput r, AssetComplianceService s) => { await s.SavePolicyAsync(await http.SessionAsync(), id, r, rowVersion); return Results.NoContent(); });
        api.MapPost("/insurance/{id:guid}/cancel", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, AssetComplianceService s) => { await s.CancelPolicyAsync(await http.SessionAsync(), id, r.Reason, rowVersion); return Results.NoContent(); });
        api.MapGet("/claims", async (HttpContext http, Guid? repairId, AssetComplianceService s) => Results.Ok(await s.ClaimsAsync(await http.SessionAsync(), repairId)));
        api.MapGet("/repairs/{id:guid}/claim-receipts", async (HttpContext http, Guid id, AssetComplianceService s) => Results.Ok(await s.ReceiptOptionsAsync(await http.SessionAsync(), id)));
        api.MapPost("/repairs/{id:guid}/claims", async (HttpContext http, Guid id, InsuranceClaimInput r, AssetComplianceService s) => { var x = await s.SaveClaimAsync(await http.SessionAsync(), id, null, r); return Results.Ok(new { x.Id }); });
        api.MapPut("/repairs/{id:guid}/claims/{claimId:guid}", async (HttpContext http, Guid id, Guid claimId, long rowVersion, InsuranceClaimInput r, AssetComplianceService s) => { await s.SaveClaimAsync(await http.SessionAsync(), id, claimId, r, rowVersion); return Results.NoContent(); });
        api.MapGet("/inspections", async (HttpContext http, Guid? assetId, int? days, AssetComplianceService s) => Results.Ok(await s.InspectionsAsync(await http.SessionAsync(), assetId, days ?? AssetComplianceService.DefaultAlertDays)));
        api.MapPost("/inspections", async (HttpContext http, InspectionInput r, AssetComplianceService s) => { var x = await s.SaveInspectionAsync(await http.SessionAsync(), null, r); return Results.Ok(new { x.Id }); });
        api.MapPut("/inspections/{id:guid}", async (HttpContext http, Guid id, long rowVersion, InspectionInput r, AssetComplianceService s) => { await s.SaveInspectionAsync(await http.SessionAsync(), id, r, rowVersion); return Results.NoContent(); });
        api.MapPost("/inspections/{id:guid}/cancel", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, AssetComplianceService s) => { await s.CancelInspectionAsync(await http.SessionAsync(), id, r.Reason, rowVersion); return Results.NoContent(); });

        // Khấu hao theo mức được trừ khi tính thuế TNDN.
        api.MapGet("/tax-depreciation", async (HttpContext http, DateOnly from, DateOnly to, AssetTaxService s) => Results.Ok(await s.ReportAsync(await http.SessionAsync(), from, to)));
        api.MapPost("/tax-depreciation/adjustment", async (HttpContext http, TaxDepreciationRequest r, AssetTaxService s) => Results.Ok(new { id = await s.SendToFinalizationAsync(await http.SessionAsync(), r.FiscalYearId, r.LegalBasis, Seen.Require(r.Fingerprint)) }));
        api.MapPost("/repairs/{id:guid}/cancel", async (HttpContext http, Guid id, ReasonRequest r, AssetRepairService s) => Results.Ok(await s.CancelAsync(await http.SessionAsync(), id, r.Reason)));
        api.MapGet("/maintenance/schedules", async (HttpContext http, DateOnly today, AssetRepairService s) => Results.Ok(await s.SchedulesAsync(await http.SessionAsync(), today)));
        api.MapPost("/maintenance/schedules", async (HttpContext http, PreventiveScheduleRequest r, AssetRepairService s) => Results.Ok(await s.SaveScheduleAsync(await http.SessionAsync(), r.Id, r.AssetId, r.TaskName, r.FrequencyDays, r.NextDueDate, r.IsActive)));
        api.MapPost("/maintenance/schedules/{id:guid}/work-order", async (HttpContext http, Guid id, DateOnly date, AssetRepairService s) => Results.Ok(await s.CreateFromScheduleAsync(await http.SessionAsync(), id, date)));
        api.MapGet("/maintenance/kpi", async (HttpContext http, DateOnly from, DateOnly to, AssetRepairService s) => Results.Ok(await s.KpiAsync(await http.SessionAsync(), from, to)));
        api.MapGet("/{id:guid}/journal", async (HttpContext http, Guid id, AssetJournalService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), id)));

        api.MapGet("/depreciation-runs", async (HttpContext http, AssetService s) => Results.Ok(await s.RunsAsync(await http.SessionAsync())));
        api.MapPost("/depreciation-runs", async (HttpContext http, Guid periodId, string? fingerprint, AssetService s) => Results.Ok(await s.RunAsync(await http.SessionAsync(), periodId, Seen.Require(fingerprint))));
        api.MapGet("/depreciation-preview", async (HttpContext http, Guid periodId, AssetService s) => Results.Ok(await s.PreviewRunAsync(await http.SessionAsync(), periodId)));
        api.MapPost("/depreciation-runs/{id:guid}/reverse", async (HttpContext http, Guid id, ReasonRequest r, AssetService s) =>
        { await s.ReverseRunAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
    }
}

/// <summary>Thông tin mới của thẻ CCDC / trả trước. Thẻ đã ghi tăng bắt buộc có lý do, phiên bản thẻ đang xem và hoặc ngày hiệu lực hoặc đánh dấu sửa nhầm.</summary>
public sealed record AllocationInfoRequest(AllocationKind Kind, decimal? Quantity = null, string? QuantityUnit = null, string? ContractRef = null, Guid? SupplierId = null, Guid? ParentAssetId = null, Guid? SourceRepairId = null,
    DateOnly? EffectiveFrom = null, bool Correction = false, string? Reason = null, long? RowVersion = null)
{
    public AllocationInfo Info() => new(Kind, Quantity, QuantityUnit, ContractRef, SupplierId, ParentAssetId, SourceRepairId);
    public AllocationChange Change() => new(EffectiveFrom, Correction, Reason, RowVersion);
}
