using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

public sealed record AssetCostSourceInput(Guid JournalLineId, decimal Amount);

public sealed record AssetInput(string Code, string Name, AssetClass Class, Guid AssetAccountId, Guid? AccumulatedAccountId, Guid ExpenseAccountId,
    ProrationPolicy Proration, decimal ResidualValue, int UsefulLifeMonths, DateOnly InServiceDate, IReadOnlyList<AssetCostSourceInput> CostSources,
    decimal OpeningAccumulated = 0, int? RemainingLifeMonths = null, DateOnly? ScheduleStartDate = null, string? Note = null,
    AllocationFrequency Frequency = AllocationFrequency.Monthly,
    DepreciationMethod Method = DepreciationMethod.StraightLine, DateOnly? ScheduleEndDate = null, decimal? DecliningFactor = null, decimal? TotalUnits = null, string? UnitName = null,
    AllocationInfo? Allocation = null);

/// <summary>Thông tin quản lý của thẻ CCDC / chi phí trả trước. CCDC: số lượng và đơn vị. Chi phí trả trước: hợp đồng, nhà cung cấp, TSCĐ mà khoản này phục vụ và phiếu sửa chữa đã tập hợp chi phí.</summary>
public sealed record AllocationInfo(AllocationKind Kind, decimal? Quantity = null, string? QuantityUnit = null, string? ContractRef = null, Guid? SupplierId = null, Guid? ParentAssetId = null, Guid? SourceRepairId = null);

/// <summary>Dụng cụ, phụ tùng kèm theo tài sản.</summary>
public sealed record AssetPart(string Name, string? Unit, decimal? Quantity, decimal? Value);

/// <summary>Thông tin nhận dạng ghi trên sổ và thẻ TSCĐ (S21, S22, S23).</summary>
public sealed record AssetProfile(string? Specs = null, string? Origin = null, int? MadeYear = null, string? Capacity = null, string? HandoverNo = null, DateOnly? HandoverDate = null,
    DateOnly? SuspendedOn = null, string? SuspendReason = null, IReadOnlyList<AssetPart>? Accessories = null,
    DateOnly? WarrantyUntil = null, string? WarrantyProvider = null, string? WarrantyNote = null, decimal? TaxOriginalCostCap = null, int? TaxUsefulLifeMonths = null)
{
    public static AssetProfile Of(LongTermAsset a) => new(a.Specs, a.Origin, a.MadeYear, a.Capacity, a.HandoverNo, a.HandoverDate, a.SuspendedOn, a.SuspendReason,
        a.AccessoriesJson is null ? [] : System.Text.Json.JsonSerializer.Deserialize<List<AssetPart>>(a.AccessoriesJson) ?? [],
        a.WarrantyUntil, a.WarrantyProvider, a.WarrantyNote, a.TaxOriginalCostCap, a.TaxUsefulLifeMonths);
}

/// <summary>Một thẻ trong bảng xem trước khấu hao / phân bổ của kỳ. Amount = 0 thì Reason nói rõ vì sao không ghi.</summary>
public sealed record DepreciationPreviewRow(Guid AssetId, string Code, string Name, AssetClass Class, AllocationKind? Kind, DepreciationMethod Method, AllocationFrequency Frequency,
    decimal OriginalCost, decimal ResidualValue, decimal OpeningAccumulated, decimal ScheduleBase, decimal? UnitsThisPeriod, decimal Target, decimal Booked, decimal Amount, decimal RemainingAfter,
    string? Reason, IReadOnlyList<ExpensePart> Parts, bool AwaitingUnits = false);
public sealed record ExpensePart(Guid AccountId, string? Label, decimal Amount, Guid? CostCenterId = null);
/// <summary>Blocking: lý do chưa chạy được (thiếu sản lượng, chưa chạy kỳ trước…). Fingerprint gửi kèm khi chạy để từ chối nếu số đã đổi.</summary>
public sealed record DepreciationPreview(Guid PeriodId, DateOnly PeriodStart, DateOnly PeriodEnd, IReadOnlyList<DepreciationPreviewRow> Rows, decimal Total, IReadOnlyList<string> Blocking, string Fingerprint);

public sealed record AssetRegisterRow(Guid Id, string Code, string Name, AssetClass Class, AssetStatus Status, string AssetAccountCode,
    DateOnly InServiceDate, DateOnly ScheduleStartDate, int UsefulLifeMonths, decimal OriginalCost, decimal Accumulated, decimal NetBookValue, DateOnly? DisposalDate,
    DepreciationMethod Method = DepreciationMethod.StraightLine, AllocationFrequency Frequency = AllocationFrequency.Monthly, decimal? TotalUnits = null, string? UnitName = null, DateOnly? ScheduleEndDate = null,
    AllocationKind? Kind = null, decimal? Quantity = null, string? QuantityUnit = null, string? ContractRef = null, Guid? SupplierId = null, Guid? ParentAssetId = null, Guid? SourceRepairId = null);

public sealed record AssetScheduleRow(DateOnly PeriodEnd, decimal Planned, decimal Cumulative, decimal? Booked);

public sealed record AssetSourceRow(Guid JournalLineId, string VoucherNumber, DateOnly PostingDate, string AccountCode, decimal LineAmount, decimal Amount);

public sealed record AssetDetail(LongTermAsset Asset, IReadOnlyList<AssetSourceRow> Sources, IReadOnlyList<DepreciationEntry> Entries, IReadOnlyList<AssetScheduleRow> Schedule, IReadOnlyList<AssetRevaluationRow> Revaluations,
    IReadOnlyList<AssetSuspension> Suspensions, IReadOnlyList<AssetChildRow> Children);

/// <summary>Thẻ chi phí trả trước gắn với tài sản này: đại tu phân bổ nhiều kỳ, phí bảo hiểm.</summary>
public sealed record AssetChildRow(Guid Id, string Code, string Name, AssetStatus Status, decimal Cost, decimal Allocated, Guid? SourceRepairId);

/// <summary>Một lần đánh giá lại đã ghi sổ của thẻ.</summary>
public sealed record AssetRevaluationRow(DateOnly Date, string VoucherNumber, decimal OldCost, decimal OldWear, decimal NewCost, decimal NewWear, DateOnly ScheduleStart, int? RemainingMonths);

public sealed record AssetUsageRow(Guid PeriodId, DateOnly PeriodStart, DateOnly PeriodEnd, decimal Quantity, decimal Cumulative, decimal? Remaining, bool Locked);

public sealed record ExpenseSplitInput(Guid ExpenseAccountId, string? Label, decimal Percent, Guid? CostCenterId = null);

public sealed record ExpenseSplitView(Guid ExpenseAccountId, string AccountCode, string AccountName, string? Label, decimal Percent, DateOnly EffectiveFrom = default, Guid? CostCenterId = null, string? CostCenterCode = null);

/// <summary>Việc đặt tỷ lệ chia sẽ làm gì. Replaced: bộ bị thay hoặc xóa; Kept: các bộ đặt trước cho ngày sau, giữ nguyên (tỷ lệ mới chỉ áp dụng đến trước ngày đầu tiên trong số đó).</summary>
public sealed record ExpenseSplitPlan(DateOnly From, DateOnly? Until, IReadOnlyList<ExpenseSplitView> Replaced, IReadOnlyList<ExpenseSplitView> Kept);

public sealed record ExpenseAllocationRow(Guid ExpenseAccountId, string AccountCode, string AccountName, string? Label, decimal Amount);

/// <param name="NoCards">Tài khoản không có thẻ nào trên sổ ở ngày xem: tài khoản mặc định khi lập thẻ, hoặc tài khoản thẻ cũ đã từng dùng. Có số dư thì là nguồn chưa gắn thẻ (Cảnh báo), không kết luận sai.</param>
public sealed record AssetReconcileRow(Guid AccountId, string AccountCode, string Kind, decimal RegisterBalance, decimal LedgerBalance, decimal Difference, bool NoCards = false);

/// <summary>Posted journal line on an asset account that is not yet (fully) assigned to an asset card.</summary>
public sealed record AssetCostCandidate(Guid JournalLineId, string VoucherNumber, DateOnly PostingDate, string AccountCode, string? Description, decimal LineAmount, decimal Assigned);

/// <summary>
/// Fixed assets and tools (master prompt: FA, TOOL). The register never books cost itself: an asset's cost is assigned from
/// posted debit lines on its asset account, so the register reconciles to the ledger by construction. Depreciation is a
/// company-wide run per accounting period, in period order; each run books (cumulative target) − (already booked) per asset.
/// Disposal books the last partial depreciation and removes cost and accumulated depreciation; the net book value goes to
/// the account the user chooses (proceeds are invoiced separately). Every run and disposal can be reversed, latest first.
/// Căn cứ pháp lý của các phương pháp và cách tính tháng đầu / cuối: legal/KHAU-HAO/CAN-CU-KHAU-HAO.md.
/// </summary>
public sealed partial class AssetService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string AssetSource = "HAK.ASSET";

    // ------------------------------------------------------------------ asset cards

    public async Task<LongTermAsset> CreateAsync(SessionContext ctx, AssetInput input)
    {
        ctx.Require(Permissions.AssetManage);
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Name))
            throw new DomainException(ErrorCodes.ValidationFailed, "Mã và tên tài sản bắt buộc.");
        if (!Enum.IsDefined(input.Method)) throw new DomainException(ErrorCodes.ValidationFailed, "Phương pháp khấu hao / phân bổ không hợp lệ.");
        if (input.Method != DepreciationMethod.TimeBased && input.UsefulLifeMonths <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Thời gian sử dụng phải lớn hơn 0 tháng.");
        if (input.Method != DepreciationMethod.TimeBased && input.ScheduleEndDate is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày kết thúc phân bổ chỉ dùng cho phương pháp theo thời gian.");
        if (input.Method == DepreciationMethod.DecliningBalance)
        {
            if (input.Class != AssetClass.FixedAsset) throw new DomainException(ErrorCodes.ValidationFailed, "Số dư giảm dần chỉ áp dụng cho TSCĐ, không áp dụng cho CCDC / chi phí trả trước.");
            if (input.RemainingLifeMonths is not null || input.OpeningAccumulated > 0) throw new DomainException(ErrorCodes.ValidationFailed, "Số dư giảm dần chưa hỗ trợ tài sản chuyển từ hệ thống cũ (cần lịch năm đã qua); dùng đường thẳng cho số còn lại.");
            if (input.DecliningFactor is { } fac && (fac <= 0 || fac > 5)) throw new DomainException(ErrorCodes.ValidationFailed, "Hệ số số dư giảm dần phải lớn hơn 0 và không quá 5.");
            CheckDecliningFactor(input.UsefulLifeMonths, input.DecliningFactor);
        }
        else if (input.DecliningFactor is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Hệ số chỉ dùng cho phương pháp số dư giảm dần.");
        if (input.Method == DepreciationMethod.UnitsOfProduction)
        {
            if (input.TotalUnits is not > 0) throw new DomainException(ErrorCodes.ValidationFailed, "Phương pháp theo sản lượng cần tổng sản lượng dự kiến lớn hơn 0.");
            if (input.RemainingLifeMonths is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Phương pháp theo sản lượng dùng tổng sản lượng, không dùng số tháng còn lại.");
            if (input.Frequency != AllocationFrequency.Monthly) throw new DomainException(ErrorCodes.ValidationFailed, "Phương pháp theo sản lượng ghi sổ hàng tháng, theo sản lượng từng kỳ.");
        }
        else if (input.TotalUnits is not null || !string.IsNullOrWhiteSpace(input.UnitName)) throw new DomainException(ErrorCodes.ValidationFailed, "Tổng sản lượng và đơn vị chỉ dùng cho phương pháp theo sản lượng.");
        if (input.Method == DepreciationMethod.TimeBased && input.RemainingLifeMonths is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Phương pháp theo thời gian dùng ngày kết thúc, không dùng số tháng còn lại.");
        if (!Enum.IsDefined(input.Frequency)) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ ghi sổ khấu hao / phân bổ không hợp lệ.");
        if (input.ResidualValue < 0 || input.OpeningAccumulated < 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Giá trị thu hồi và hao mòn lũy kế đầu kỳ không được âm.");
        if (input.CostSources.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Phải chọn bút toán đã ghi sổ hình thành nguyên giá.");
        if (input.CostSources.Select(s => s.JournalLineId).Distinct().Count() != input.CostSources.Count)
            throw new DomainException(ErrorCodes.ValidationFailed, "Một dòng bút toán chỉ chọn một lần cho mỗi tài sản.");
        var takenOver = input.OpeningAccumulated > 0 || input.RemainingLifeMonths is not null;
        if (takenOver && ((input.Method == DepreciationMethod.StraightLine && input.RemainingLifeMonths is not > 0) || input.ScheduleStartDate is null))
            throw new DomainException(ErrorCodes.ValidationFailed, "Tài sản chuyển từ hệ thống cũ phải có số tháng còn lại và ngày bắt đầu khấu hao trên hệ thống mới.");
        var scheduleStart = input.ScheduleStartDate ?? input.InServiceDate;
        if (scheduleStart < input.InServiceDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày bắt đầu khấu hao không được trước ngày đưa vào sử dụng.");
        var usefulMonths = input.UsefulLifeMonths;
        if (input.Method == DepreciationMethod.TimeBased)
        {
            if (input.ScheduleEndDate is not { } end || end < scheduleStart) throw new DomainException(ErrorCodes.ValidationFailed, "Phương pháp theo thời gian cần ngày kết thúc phân bổ, không trước ngày bắt đầu.");
            if (end > scheduleStart.AddYears(50)) throw new DomainException(ErrorCodes.ValidationFailed, "Thời gian phân bổ không quá 50 năm.");
            usefulMonths = (end.Year * 12 + end.Month) - (scheduleStart.Year * 12 + scheduleStart.Month) + 1;
        }
        if (input.Class == AssetClass.FixedAsset && (input.AccumulatedAccountId is null || input.AccumulatedAccountId == input.AssetAccountId))
            throw new DomainException(ErrorCodes.ValidationFailed, "TSCĐ phải có tài khoản hao mòn riêng.");
        if (input.Class == AssetClass.Tool && input.AccumulatedAccountId is not null)
            throw new DomainException(ErrorCodes.ValidationFailed, "CCDC / chi phí trả trước phân bổ thẳng vào tài khoản của nó, không dùng tài khoản hao mòn.");

        return await db.InTransactionAsync(async () =>
        {
            var code = input.Code.Trim();
            if (await db.LongTermAssets.AnyAsync(a => a.CompanyId == ctx.CompanyId && a.Code == code))
                throw new DomainException(ErrorCodes.DuplicateCode, $"Mã tài sản {code} đã tồn tại.");
            var dp = await DecimalsAsync(ctx.CompanyId);
            if (input.CostSources.Any(s => s.Amount <= 0 || !MoneyMath.HasAtMostDecimals(s.Amount, dp))
                || !MoneyMath.HasAtMostDecimals(input.ResidualValue, dp) || !MoneyMath.HasAtMostDecimals(input.OpeningAccumulated, dp))
                throw new DomainException(ErrorCodes.AmountPrecision, $"Số tiền phải dương và tối đa {dp} chữ số thập phân.");
            var assetAcc = await PostableAccountAsync(ctx, input.AssetAccountId);
            if (assetAcc.CashKind != CashKind.None || assetAcc.OpenItemNature != OpenItemNature.None || assetAcc.RequiresPartner)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Tài khoản {assetAcc.Code} không dùng làm tài khoản tài sản (không phải tiền/công nợ).");
            if (input.AccumulatedAccountId is { } accId) await PostableAccountAsync(ctx, accId);
            await PostableAccountAsync(ctx, input.ExpenseAccountId);

            var asset = new LongTermAsset
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, Name = input.Name.Trim(), Class = input.Class,
                AssetAccountId = input.AssetAccountId, AccumulatedAccountId = input.AccumulatedAccountId, ExpenseAccountId = input.ExpenseAccountId,
                Proration = input.Proration, AllocationFrequency = input.Frequency, Method = input.Method, ScheduleEndDate = input.ScheduleEndDate, DecliningFactor = input.DecliningFactor,
                TotalUnits = input.TotalUnits, UnitName = string.IsNullOrWhiteSpace(input.UnitName) ? null : input.UnitName.Trim(), ResidualValue = input.ResidualValue, UsefulLifeMonths = Math.Max(0, usefulMonths),
                InServiceDate = input.InServiceDate, OpeningAccumulated = input.OpeningAccumulated, RemainingLifeMonths = input.RemainingLifeMonths,
                ScheduleStartDate = scheduleStart, Note = input.Note, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1,
            };
            asset.CostSources = input.CostSources.Select(s => new AssetCostSource
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, AssetId = asset.Id, JournalLineId = s.JournalLineId, Amount = s.Amount,
            }).ToList();
            asset.OriginalCost = asset.CostSources.Sum(s => s.Amount);
            await ApplyAllocationInfoAsync(ctx, asset, input.Allocation);
            await CheckSourcesAsync(ctx, asset);
            db.LongTermAssets.Add(asset);
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.create", "asset", asset.Id.ToString(), input, asset.RowVersion);
            await db.SaveChangesAsync();
            return asset;
        });
    }

    /// <summary>Ghi tăng: freezes the card and starts depreciation. Activator must differ from the creator when the company requires it.</summary>
    public async Task<LongTermAsset> ActivateAsync(SessionContext ctx, Guid assetId)
    {
        ctx.Require(Permissions.AssetManage);
        return await db.InTransactionAsync(async () =>
        {
            var asset = await LoadAsync(ctx, assetId, tracking: true);
            if (asset.Status != AssetStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Tài sản đang ở trạng thái {asset.Status}.");
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            if (company.RequireDistinctApprover && asset.CreatedBy == ctx.UserId)
                throw new DomainException(ErrorCodes.SodViolation, "Người ghi tăng tài sản phải khác người lập thẻ.");
            await CheckSourcesAsync(ctx, asset);
            if (asset.Method == DepreciationMethod.DecliningBalance) CheckDecliningFactor(asset.ScheduleMonths, asset.DecliningFactor);
            if (asset.ScheduleBase < 0)
                throw new DomainException(ErrorCodes.AssetCostMismatch, "Giá trị thu hồi + hao mòn lũy kế đầu kỳ vượt nguyên giá.");
            var last = await LastActiveRunAsync(ctx.CompanyId);
            if (last is not null && asset.ScheduleStartDate <= last.PeriodEnd)
                throw new DomainException(ErrorCodes.PeriodDepreciated,
                    $"Đã chạy khấu hao đến {last.PeriodEnd:dd/MM/yyyy}; ngày bắt đầu khấu hao phải sau ngày đó, hoặc hủy các lần chạy khấu hao từ kỳ của tài sản.");
            asset.Status = AssetStatus.Active;
            asset.ActivatedAt = clock.UtcNow;
            asset.ActivatedBy = ctx.UserId;
            asset.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.activate", "asset", asset.Id.ToString(), new { asset.OriginalCost, asset.ScheduleStartDate }, asset.RowVersion);
            await db.SaveChangesAsync();
            return asset;
        });
    }

    private static void CheckDecliningFactor(int months, decimal? factor)
    {
        var f = factor ?? DepreciationCalculator.DefaultDecliningFactor(months);
        if (!DepreciationCalculator.DecliningFactorFits(months, f))
            throw new DomainException(ErrorCodes.ValidationFailed, $"Hệ số {f.Vn()} với {months} tháng cho tỷ lệ {MoneyMath.Round(f * 1200m / months, 2).Vn()}% một năm, tài sản hết giá trị trước lịch. Chọn hệ số nhỏ hơn {MoneyMath.Round(months / 12m, 4).Vn()} hoặc dùng đường thẳng.");
    }

    public async Task CancelDraftAsync(SessionContext ctx, Guid assetId, string reason)
    {
        ctx.Require(Permissions.AssetManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy thẻ tài sản.");
        await db.InTransactionAsync(async () =>
        {
            var asset = await LoadAsync(ctx, assetId, tracking: true);
            if (asset.Status != AssetStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ hủy được thẻ tài sản chưa ghi tăng.");
            asset.Status = AssetStatus.Cancelled;
            asset.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.cancel", "asset", asset.Id.ToString(), new { reason }, asset.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    /// <summary>
    /// Each source must be a posted (not reversed) debit on the asset account, and the amounts assigned to all registered
    /// assets may not exceed the line. Drafts do not reserve a line.
    /// </summary>
    private async Task CheckSourcesAsync(SessionContext ctx, LongTermAsset asset)
    {
        var ids = asset.CostSources.Select(s => s.JournalLineId).ToList();
        var lines = await (from l in db.JournalLines
                           join e in db.JournalEntries on l.JournalEntryId equals e.Id
                           join v in db.Vouchers on e.VoucherId equals v.Id
                           where ids.Contains(l.Id) && l.CompanyId == ctx.CompanyId
                           select new { l.Id, l.AccountId, l.Side, l.Amount, v.Status, v.Number, v.SourceSystem, v.ReversesVoucherId }).AsNoTracking().ToListAsync();
        var used = await CapitalizedAsync(db, ids, asset.Id);
        var landed = await Hak.Application.Inventory.LandedCostService.AllocatedAsync(db, ids);   // phần đã phân bổ vào giá hàng không còn để làm nguyên giá
        foreach (var s in asset.CostSources)
        {
            var l = lines.FirstOrDefault(x => x.Id == s.JournalLineId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Dòng bút toán nguồn nguyên giá không tồn tại.");
            if (l.Status != VoucherStatus.Posted)
                throw new DomainException(ErrorCodes.AssetCostMismatch, $"Chứng từ {l.Number} không còn hiệu lực (đã đảo); không dùng làm nguồn nguyên giá.");
            if (l.ReversesVoucherId is not null)
                throw new DomainException(ErrorCodes.AssetCostMismatch, $"Chứng từ {l.Number} là chứng từ đảo của chứng từ khác; không dùng làm nguồn nguyên giá.");
            if (l.SourceSystem == AssetRevaluationService.Source)
                throw new DomainException(ErrorCodes.AssetCostMismatch, $"Chứng từ {l.Number} là phần tăng nguyên giá do đánh giá lại thẻ khác; không dùng làm nguồn nguyên giá.");
            if (l.AccountId != asset.AssetAccountId || l.Side != Side.Debit)
                throw new DomainException(ErrorCodes.AssetCostMismatch, $"Dòng của chứng từ {l.Number} không phải phát sinh Nợ tài khoản tài sản đã chọn.");
            var taken = used.GetValueOrDefault(l.Id) + landed.GetValueOrDefault(l.Id);
            if (taken + s.Amount > l.Amount)
                throw new DomainException(ErrorCodes.AssetCostMismatch,
                    $"Dòng của chứng từ {l.Number}: {l.Amount.Vn(0)}, đã gán cho tài sản khác hoặc phân bổ vào giá hàng {taken.Vn(0)}, không đủ để gán thêm {s.Amount.Vn(0)}.");
        }
    }

    // ------------------------------------------------------------------ depreciation runs

    /// <summary>
    /// Bảng xem trước của một kỳ: từng thẻ đang dùng, cơ sở, lũy kế mục tiêu, đã ghi, số kỳ này, phần chia bộ phận, và lý do khi số bằng 0. Dùng chung phép tính với <see cref="RunAsync"/>.
    /// </summary>
    public async Task<DepreciationPreview> PreviewRunAsync(SessionContext ctx, Guid periodId)
    {
        ctx.Require(Permissions.ReportView);
        var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
        return (await PlanRunAsync(ctx.CompanyId, period)).Preview;
    }

    private async Task<(DepreciationPreview Preview, List<DomainException> Errors)> PlanRunAsync(Guid companyId, AccountingPeriod period)
    {
        var errors = new List<DomainException>();
        if (period.Status == PeriodStatus.Locked) errors.Add(new(ErrorCodes.PeriodLocked, $"Kỳ {period.StartDate:MM/yyyy} đã khóa sổ."));
        var last = await LastActiveRunAsync(companyId);
        if (last is not null && last.PeriodStart >= period.StartDate)
            errors.Add(new(ErrorCodes.PeriodDepreciated, $"Đã chạy khấu hao đến {last.PeriodEnd:dd/MM/yyyy}; hủy từ kỳ gần nhất nếu cần chạy lại."));
        else if (last is not null && last.PeriodEnd.AddDays(1) != period.StartDate)
            errors.Add(new(ErrorCodes.DepreciationPending, $"Chưa chạy khấu hao kỳ trước (đã chạy đến {last.PeriodEnd:dd/MM/yyyy}); chạy theo thứ tự kỳ."));

        var assets = await db.LongTermAssets.AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Status == AssetStatus.Active).OrderBy(a => a.Code).ToListAsync();
        if (await PendingRevaluationAsync(companyId, null, period.EndDate) is { } waiting)
            errors.Add(new(ErrorCodes.DepreciationPending, $"Chứng từ đánh giá lại {waiting} chưa ghi sổ, số khấu hao kỳ này phụ thuộc vào nó; ghi sổ hoặc hủy chứng từ đó trước."));
        // Thẻ đã đánh giá lại thì tính theo giá trị và thời gian còn lại mới; số đã ghi trước đó nằm trong hao mòn mới.
        var history = await HistoryAsync(db, companyId);
        assets = assets.Select(a => Stage(a, history[a.Id], period.EndDate)).ToList();
        if (last is null && assets.FirstOrDefault(a => a.ScheduleStartDate < period.StartDate) is { } early)
            errors.Add(new(ErrorCodes.DepreciationPending,
                $"Tài sản {early.Code} bắt đầu khấu hao từ {early.ScheduleStartDate:dd/MM/yyyy}; lần chạy đầu tiên phải từ kỳ chứa ngày đó."));

        var booked = await BookedAsync(companyId, assets);
        var dp = await DecimalsAsync(companyId);
        var shares = await ExpenseSharesAsync(companyId, assets, period, dp);
        var byUnits = assets.Where(a => a.Method == DepreciationMethod.UnitsOfProduction).Select(a => a.Id).ToList();
        var units = await UnitsThroughAsync(companyId, assets.Where(a => a.Method == DepreciationMethod.UnitsOfProduction).ToList(), period.EndDate);
        var declared = await db.AssetUsages.AsNoTracking().Where(u => byUnits.Contains(u.AssetId) && u.PeriodId == period.Id).ToDictionaryAsync(u => u.AssetId, u => u.Quantity);
        var fy = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == companyId && f.StartDate <= period.StartDate && f.EndDate >= period.StartDate)
                 ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa kỳ {period.StartDate.Vn()}.");
        var rows = new List<DepreciationPreviewRow>();
        foreach (var a in assets)
        {
            var done = booked.GetValueOrDefault(a.Id);
            decimal? unitsNow = a.Method == DepreciationMethod.UnitsOfProduction && declared.TryGetValue(a.Id, out var q) ? q : null;
            DepreciationPreviewRow Row(decimal target, decimal amount, string? reason) => new(a.Id, a.Code, a.Name, a.Class, a.AllocationKind, a.Method, a.AllocationFrequency, a.OriginalCost, a.ResidualValue,
                a.OpeningAccumulated, a.ScheduleBase, unitsNow, target, done, amount, a.OriginalCost - a.OpeningAccumulated - done - amount, reason,
                amount > 0 ? shares(a, amount, done) : []);
            if (a.ScheduleStartDate > period.EndDate) { rows.Add(Row(0, 0, $"Bắt đầu từ {a.ScheduleStartDate.Vn()}, sau kỳ này")); continue; }
            if (done >= a.ScheduleBase) { rows.Add(Row(a.ScheduleBase, 0, "Đã phân bổ hết, tài sản vẫn dùng")); continue; }   // hết giá trị thì không hỏi sản lượng nữa
            // Ngừng trích trọn phần còn phải tính của kỳ: không hỏi sản lượng, số kỳ này bằng 0; sản lượng đã khai trước khi dừng vẫn tính bình thường.
            var from = a.ScheduleStartDate > period.StartDate ? a.ScheduleStartDate : period.StartDate;
            var pause = a.Pauses.FirstOrDefault(x => x.From <= period.EndDate && (x.Resumed is null || x.Resumed > from));
            var stopped = pause is not null && (a.Method is DepreciationMethod.StraightLine or DepreciationMethod.DecliningBalance && a.Proration == ProrationPolicy.FullMonth
                ? DepreciationPause.WholeMonths(a.Pauses, from, period.EndDate) > 0 : DepreciationPause.Days(a.Pauses, from, period.EndDate) == period.EndDate.DayNumber - from.DayNumber + 1);
            string Paused() => $"Đang tạm dừng ngừng trích khấu hao từ {pause!.From.Vn()}{(pause.Resumed is { } back ? $" đến {back.AddDays(-1).Vn()}" : "")}";
            if (a.Method == DepreciationMethod.UnitsOfProduction && unitsNow is null && stopped) { rows.Add(Row(done, 0, Paused())); continue; }
            // Theo sản lượng: chưa khai khác với đã xác nhận bằng 0.
            if (a.Method == DepreciationMethod.UnitsOfProduction && unitsNow is null)
            {
                var text = $"Thẻ {a.Code} phân bổ theo sản lượng: chưa nhập sản lượng kỳ {period.StartDate.Vn()} (nhập 0 nếu không phát sinh).";
                errors.Add(new(ErrorCodes.ValidationFailed, text)); rows.Add(Row(done, 0, "Chưa khai sản lượng kỳ này") with { AwaitingUnits = true }); continue;
            }
            var target = DepreciationCalculator.Target(a, period.EndDate, dp, units.GetValueOrDefault(a.Id));
            if (!DepreciationCalculator.IsBookingPeriod(a.AllocationFrequency, fy.StartDate, fy.EndDate, period.EndDate, target >= a.ScheduleBase))
            { rows.Add(Row(target, 0, $"Ghi {(a.AllocationFrequency == AllocationFrequency.Quarterly ? "theo quý" : "theo năm")}, chưa đến kỳ ghi (dồn {(target - done).Vn()})")); continue; }
            var amount = target - done;
            if (amount < 0) { errors.Add(new(ErrorCodes.AssetCostMismatch, $"Số khấu hao đã ghi của {a.Code} vượt kế hoạch; kiểm tra dữ liệu.")); rows.Add(Row(target, 0, "Đã ghi vượt kế hoạch")); continue; }
            rows.Add(Row(target, amount, amount == 0 ? stopped ? Paused() : unitsNow == 0 ? "Sản lượng kỳ này bằng 0" : "Không phát sinh trong kỳ" : pause is not null && a.Method != DepreciationMethod.UnitsOfProduction && !stopped && (a.Method == DepreciationMethod.TimeBased || a.Proration == ProrationPolicy.Daily) ? $"{Paused()}; các ngày còn lại của kỳ vẫn trích" : null));
        }
        var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            rows.Where(r => r.Amount != 0).Select(r => new { r.AssetId, r.Amount, r.Parts }))))[..32];
        return (new DepreciationPreview(period.Id, period.StartDate, period.EndDate, rows, rows.Sum(r => r.Amount), errors.Select(e => e.Message).ToList(), fingerprint), errors);
    }

    /// <param name="expectedFingerprint">Dấu của bảng đã xem trước; số khác thì từ chối để xem lại.</param>
    public async Task<DepreciationRun> RunAsync(SessionContext ctx, Guid periodId, string? expectedFingerprint = null)
    {
        ctx.Require(Permissions.VoucherPost);
        return await db.InTransactionAsync(async () =>
        {
            var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
                         ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
            var (plan, errors) = await PlanRunAsync(ctx.CompanyId, period);
            if (errors.Count > 0) throw errors[0];
            if (expectedFingerprint is not null && expectedFingerprint != plan.Fingerprint)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số khấu hao, phân bổ đã khác bảng xem trước (thẻ, sản lượng hoặc tỷ lệ chia vừa đổi); xem trước lại rồi mới ghi.");
            var run = new DepreciationRun
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, PeriodId = period.Id, PeriodStart = period.StartDate, PeriodEnd = period.EndDate,
                CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            db.DepreciationRuns.Add(run);
            var gl = new List<VoucherLineInput>();
            var result = new List<object>();
            foreach (var r in plan.Rows.Where(r => r.Amount != 0))
            {
                var a = await db.LongTermAssets.AsNoTracking().FirstAsync(x => x.Id == r.AssetId);
                var entryId = Ids.New();
                db.DepreciationEntries.Add(new DepreciationEntry
                {
                    Id = entryId, CompanyId = ctx.CompanyId, AssetId = a.Id, RunId = run.Id, PeriodStart = period.StartDate, PeriodEnd = period.EndDate,
                    Amount = r.Amount, CreatedAt = clock.UtcNow,
                });
                var label = $"{(a.Class == AssetClass.FixedAsset ? "Khấu hao" : "Phân bổ")} {a.Code} {period.StartDate:MM/yyyy}";
                foreach (var part in r.Parts)
                {
                    gl.Add(new VoucherLineInput(part.AccountId, Side.Debit, part.Amount, Description: part.Label is null ? label : $"{label} – {part.Label}", CostCenterId: part.CostCenterId));
                    db.DepreciationEntrySplits.Add(new DepreciationEntrySplit { Id = Ids.New(), CompanyId = ctx.CompanyId, EntryId = entryId, ExpenseAccountId = part.AccountId, Label = part.Label, Amount = part.Amount });
                }
                gl.Add(new VoucherLineInput(a.AccumulatedAccountId ?? a.AssetAccountId, Side.Credit, r.Amount, Description: label));
                result.Add(new { asset = a.Code, amount = r.Amount, r.Target, r.Booked, method = a.Method.ToString(), units = r.UnitsThisPeriod });
            }
            if (gl.Count > 0)
            {
                var v = await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.Depreciation, period.EndDate, period.EndDate,
                    $"Khấu hao TSCĐ / phân bổ CCDC kỳ {period.StartDate:MM/yyyy}", gl, SourceSystem: AssetSource, SourceId: run.Id.ToString()));
                run.VoucherId = v.Id;
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "depreciation.run", "depreciation_run", run.Id.ToString(), new { period = period.StartDate, result });
            await db.SaveChangesAsync();
            return run;
        });
    }

    public async Task ReverseRunAsync(SessionContext ctx, Guid runId, string reason)
    {
        ctx.Require(Permissions.VoucherReverse);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy lần chạy khấu hao.");
        await db.InTransactionAsync(async () =>
        {
            var run = await db.DepreciationRuns.FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Lần chạy khấu hao không tồn tại.");
            if (run.Status != DepreciationRunStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, "Lần chạy khấu hao đã bị hủy.");
            if (await db.DepreciationRuns.AnyAsync(r => r.CompanyId == ctx.CompanyId && r.Status == DepreciationRunStatus.Active && r.PeriodStart > run.PeriodStart))
                throw new DomainException(ErrorCodes.PeriodDepreciated, "Các kỳ sau đã chạy khấu hao; hủy từ kỳ gần nhất trở về trước.");
            if (await db.LongTermAssets.AnyAsync(a => a.CompanyId == ctx.CompanyId && a.Status == AssetStatus.Disposed && a.DisposalDate > run.PeriodEnd))
                throw new DomainException(ErrorCodes.InvalidStateTransition, "Có tài sản ghi giảm sau kỳ này (số khấu hao cuối dựa trên kỳ này); hủy ghi giảm trước.");
            var after = (await HistoryAsync(db, ctx.CompanyId)).AllChanges.FirstOrDefault(r => r.ScheduleStart > run.PeriodStart);
            if (after is not null)
                throw new DomainException(ErrorCodes.InvalidStateTransition, after is AssetImprovement ? $"Lần nâng cấp ngày {after.Date.Vn()} đã tính trên số khấu hao kỳ này; hủy lần nâng cấp đó trước."
                    : $"Biên bản đánh giá lại ngày {after.Date.Vn()} đã tính trên số khấu hao kỳ này; hủy hạch toán biên bản đó trước.");
            await RequireOpenPeriodAsync(ctx.CompanyId, run.PeriodEnd);
            foreach (var e in await db.DepreciationEntries.Where(e => e.RunId == run.Id && e.VoidedAt == null).ToListAsync())
                e.VoidedAt = clock.UtcNow;
            if (run.VoucherId is { } vid) await engine.ReverseCoreAsync(ctx, vid, run.PeriodEnd, $"Hủy khấu hao: {reason}", allowModuleOwned: true);
            run.Status = DepreciationRunStatus.Reversed;
            run.ReversedAt = clock.UtcNow;
            run.ReversedBy = ctx.UserId;
            await audit.AppendAsync(ctx.CompanyId, ctx, "depreciation.reverse", "depreciation_run", run.Id.ToString(), new { reason });
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<DepreciationRun>> RunsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        return await db.DepreciationRuns.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId)
            .OrderByDescending(r => r.PeriodStart).ThenByDescending(r => r.CreatedAt).ToListAsync();
    }

    // ------------------------------------------------------------------ disposal

    /// <summary>
    /// Ghi giảm (thanh lý, nhượng bán, hư hỏng…) on <paramref name="date"/>: books the depreciation of the disposal month that the
    /// proration policy allows, then removes cost and accumulated depreciation; the remaining value goes to <paramref name="residualAccountId"/>.
    /// </summary>
    public async Task<LongTermAsset> DisposeAsync(SessionContext ctx, Guid assetId, DateOnly date, Guid residualAccountId, string description)
    {
        ctx.Require(Permissions.AssetManage);
        ctx.Require(Permissions.VoucherPost);
        if (string.IsNullOrWhiteSpace(description)) throw new DomainException(ErrorCodes.ValidationFailed, "Diễn giải / căn cứ ghi giảm bắt buộc.");
        return await db.InTransactionAsync(async () =>
        {
            var asset = await LoadAsync(ctx, assetId, tracking: true);
            if (asset.Status != AssetStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Tài sản đang ở trạng thái {asset.Status}.");
            if (date < asset.ScheduleStartDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày ghi giảm không được trước ngày bắt đầu khấu hao.");
            var period = await RequireOpenPeriodAsync(ctx.CompanyId, date);
            var last = await LastActiveRunAsync(ctx.CompanyId);
            if (last is not null && last.PeriodEnd >= period.StartDate)
                throw new DomainException(ErrorCodes.PeriodDepreciated, $"Kỳ {period.StartDate:MM/yyyy} đã chạy khấu hao; hủy lần chạy kỳ đó trước khi ghi giảm.");
            if (asset.ScheduleStartDate < period.StartDate && last?.PeriodEnd != period.StartDate.AddDays(-1))
                throw new DomainException(ErrorCodes.DepreciationPending, "Chưa chạy khấu hao đến hết kỳ trước kỳ ghi giảm.");
            await PostableAccountAsync(ctx, residualAccountId);
            if (await PendingRevaluationAsync(ctx.CompanyId, asset.Id, DateOnly.MaxValue) is { } waiting)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Tài sản {asset.Code} có chứng từ đánh giá lại {waiting} chưa ghi sổ; ghi sổ hoặc hủy chứng từ đó trước.");
            var history = (await HistoryAsync(db, ctx.CompanyId))[asset.Id];
            if (history.Changes.LastOrDefault(r => r.Date > date) is { } later)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày ghi giảm không được trước lần {(later is AssetImprovement ? "nâng cấp" : "đánh giá lại")} ngày {later.Date.Vn()}.");

            var dp = await DecimalsAsync(ctx.CompanyId);
            var plan = Stage(asset, history, date);   // giá trị đang ghi sổ, sau các lần đánh giá lại, nâng cấp
            var booked = (await BookedAsync(ctx.CompanyId, [plan])).GetValueOrDefault(asset.Id);
            var through = DepreciationCalculator.LastDay(asset, date);
            // Theo sản lượng: sản lượng từ đầu tháng đến ngày ghi giảm là số thực tế đã khai cho kỳ này. Chưa khai thì không đoán (không bỏ sót, không tính cả tháng); đã phân bổ hết thì không cần.
            if (asset.Method == DepreciationMethod.UnitsOfProduction && booked < plan.ScheduleBase)
            {
                if (!await db.AssetUsages.AnyAsync(u => u.AssetId == asset.Id && u.PeriodId == period.Id))
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Thẻ {asset.Code} phân bổ theo sản lượng: khai sản lượng từ {period.StartDate.Vn()} đến ngày ghi giảm trước (nhập 0 nếu không phát sinh).");
                through = period.EndDate;
            }
            var final = DepreciationCalculator.Target(plan, through, dp, (await UnitsThroughAsync(ctx.CompanyId, [plan], through)).GetValueOrDefault(asset.Id)) - booked;
            if (final < 0) throw new DomainException(ErrorCodes.AssetCostMismatch, $"Số khấu hao đã ghi của {asset.Code} vượt kế hoạch; kiểm tra dữ liệu.");
            var accumulated = plan.OpeningAccumulated + booked + final;
            var remaining = plan.OriginalCost - accumulated;

            var disposalId = Ids.New();
            var shares = await ExpenseSharesAsync(ctx.CompanyId, [plan], period, dp);
            if (final > 0)
                db.DepreciationEntries.Add(new DepreciationEntry
                {
                    Id = disposalId, CompanyId = ctx.CompanyId, AssetId = asset.Id, IsDisposal = true, PeriodStart = period.StartDate, PeriodEnd = through > date ? date : through,
                    Amount = final, CreatedAt = clock.UtcNow,
                });
            var gl = new List<VoucherLineInput>();
            var credit = asset.AccumulatedAccountId ?? asset.AssetAccountId;
            if (final > 0)
            {
                foreach (var part in shares(plan, final, booked))
                {
                    gl.Add(new VoucherLineInput(part.AccountId, Side.Debit, part.Amount, Description: part.Label is null ? $"Khấu hao tháng ghi giảm {asset.Code}" : $"Khấu hao tháng ghi giảm {asset.Code} – {part.Label}", CostCenterId: part.CostCenterId));
                    db.DepreciationEntrySplits.Add(new DepreciationEntrySplit { Id = Ids.New(), CompanyId = ctx.CompanyId, EntryId = disposalId, ExpenseAccountId = part.AccountId, Label = part.Label, Amount = part.Amount });
                }
                gl.Add(new VoucherLineInput(credit, Side.Credit, final, Description: $"Khấu hao tháng ghi giảm {asset.Code}"));
            }
            if (asset.Class == AssetClass.FixedAsset)
            {
                if (accumulated > 0) gl.Add(new VoucherLineInput(credit, Side.Debit, accumulated, Description: $"Xóa hao mòn lũy kế {asset.Code}"));
                if (remaining > 0) gl.Add(new VoucherLineInput(residualAccountId, Side.Debit, remaining, Description: $"Giá trị còn lại {asset.Code}"));
                if (plan.OriginalCost > 0) gl.Add(new VoucherLineInput(asset.AssetAccountId, Side.Credit, plan.OriginalCost, Description: $"Ghi giảm nguyên giá {asset.Code}"));
            }
            else if (remaining > 0)
            {
                gl.Add(new VoucherLineInput(residualAccountId, Side.Debit, remaining, Description: $"Giá trị chưa phân bổ {asset.Code}"));
                gl.Add(new VoucherLineInput(asset.AssetAccountId, Side.Credit, remaining, Description: $"Giá trị chưa phân bổ {asset.Code}"));
            }
            if (gl.Count > 0)
            {
                var v = await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.AssetDisposal, date, date,
                    $"Ghi giảm {asset.Code} – {description.Trim()}", gl, SourceSystem: AssetSource, SourceId: disposalId.ToString()));
                asset.DisposalVoucherId = v.Id;
            }
            asset.Status = AssetStatus.Disposed;
            asset.DisposalDate = date;
            asset.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.dispose", "asset", asset.Id.ToString(),
                new { date, description, finalDepreciation = final, accumulated, remaining, residualAccountId }, asset.RowVersion);
            await db.SaveChangesAsync();
            return asset;
        });
    }

    public async Task<LongTermAsset> ReverseDisposalAsync(SessionContext ctx, Guid assetId, string reason)
    {
        ctx.Require(Permissions.AssetManage);
        ctx.Require(Permissions.VoucherReverse);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy ghi giảm.");
        return await db.InTransactionAsync(async () =>
        {
            var asset = await LoadAsync(ctx, assetId, tracking: true);
            if (asset.Status != AssetStatus.Disposed || asset.DisposalDate is not { } date)
                throw new DomainException(ErrorCodes.InvalidStateTransition, "Tài sản chưa ghi giảm.");
            var period = await RequireOpenPeriodAsync(ctx.CompanyId, date);
            if (await db.DepreciationRuns.AnyAsync(r => r.CompanyId == ctx.CompanyId && r.Status == DepreciationRunStatus.Active && r.PeriodEnd >= period.StartDate))
                throw new DomainException(ErrorCodes.PeriodDepreciated, "Đã chạy khấu hao từ kỳ ghi giảm trở đi; hủy các lần chạy đó trước.");
            foreach (var e in await db.DepreciationEntries.Where(e => e.AssetId == asset.Id && e.IsDisposal && e.VoidedAt == null).ToListAsync())
                e.VoidedAt = clock.UtcNow;
            if (asset.DisposalVoucherId is { } vid) await engine.ReverseCoreAsync(ctx, vid, date, $"Hủy ghi giảm {asset.Code}: {reason}", allowModuleOwned: true);
            asset.Status = AssetStatus.Active;
            asset.DisposalDate = null;
            asset.DisposalVoucherId = null;
            asset.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.dispose_reverse", "asset", asset.Id.ToString(), new { reason, date }, asset.RowVersion);
            await db.SaveChangesAsync();
            return asset;
        });
    }

    // ------------------------------------------------------------------ queries

    public async Task<IReadOnlyList<AssetRegisterRow>> RegisterAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        var assets = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.Status != AssetStatus.Cancelled)
            .OrderBy(a => a.Code).ToListAsync();
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id, a => a.Code);
        var entries = (await ActiveEntriesAsync(ctx.CompanyId)).ToLookup(e => e.AssetId);
        var history = await HistoryAsync(db, ctx.CompanyId);
        return assets.Select(a => RegisterRow(a, accounts[a.AssetAccountId], a.OriginalCost + history[a.Id].CostTo(asOf),
            a.Status == AssetStatus.Draft ? 0 : a.OpeningAccumulated + history[a.Id].WearTo(asOf) + entries[a.Id].Where(e => PostedOn(e, a) <= asOf).Sum(e => e.Amount))).ToList();
    }

    private static AssetRegisterRow RegisterRow(LongTermAsset a, string accountCode, decimal cost, decimal accumulated)
        => new(a.Id, a.Code, a.Name, a.Class, a.Status, accountCode, a.InServiceDate, a.ScheduleStartDate, a.UsefulLifeMonths,
            cost, accumulated, cost - accumulated, a.DisposalDate, a.Method, a.AllocationFrequency, a.TotalUnits, a.UnitName, a.ScheduleEndDate,
            a.AllocationKind, a.Quantity, a.QuantityUnit, a.ContractRef, a.SupplierId, a.ParentAssetId, a.SourceRepairId);

    /// <summary>Ngày ghi sổ của một dòng khấu hao: cuối kỳ của lần chạy; dòng ghi nốt khi ghi giảm mang ngày ghi giảm (có thể sau ngày cuối còn tính khấu hao).</summary>
    internal static DateOnly PostedOn(DepreciationEntry e, LongTermAsset a) => e.IsDisposal && a.DisposalDate is { } d ? d : e.PeriodEnd;

    /// <summary>
    /// Sổ tài sản tại ngày <paramref name="asOf"/>: chỉ các thẻ còn trên sổ ngày đó, theo nguyên giá và hao mòn đã ghi sổ đến ngày đó. Thẻ ghi tăng sau ngày này không có, thẻ ghi giảm sau ngày này vẫn còn.
    /// Khác <see cref="RegisterAsync"/> (danh mục thẻ hiện hành, theo trạng thái hôm nay). Tổng của sổ này là vế "sổ tài sản" của <see cref="ReconcileAsync"/>.
    /// </summary>
    public async Task<IReadOnlyList<AssetRegisterRow>> BookAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id, a => a.Code);
        return (await OnBooksAsync(ctx.CompanyId, asOf)).Where(x => x.OnBooks).OrderBy(x => x.Asset.Code, StringComparer.Ordinal)
            .Select(x => RegisterRow(x.Asset, accounts[x.Asset.AssetAccountId], x.Cost, x.Accumulated)
                // Trạng thái tại ngày đó: việc ghi giảm sau ngày xem chưa xảy ra.
                with { Status = AssetStatus.Active, DisposalDate = null }).ToList();
    }

    /// <summary>Nguyên giá, hao mòn đang ghi sổ tại một ngày theo ID thẻ; chỉ gồm thẻ có trên sổ ngày đó. Người gọi tự kiểm quyền.</summary>
    internal async Task<Dictionary<Guid, (decimal Cost, decimal Accumulated)>> ValuesAsync(Guid companyId, DateOnly asOf)
        => (await OnBooksAsync(companyId, asOf)).Where(x => x.OnBooks).ToDictionary(x => x.Asset.Id, x => (x.Cost, x.Accumulated));

    /// <summary>Nguyên giá và hao mòn của từng thẻ đã ghi tăng, tại một ngày. Thẻ không còn (hoặc chưa có) trên sổ ngày đó trả OnBooks = false.</summary>
    private async Task<List<(LongTermAsset Asset, bool OnBooks, decimal Cost, decimal Accumulated)>> OnBooksAsync(Guid companyId, DateOnly asOf)
    {
        var assets = await db.LongTermAssets.AsNoTracking().Include(a => a.CostSources)
            .Where(a => a.CompanyId == companyId && (a.Status == AssetStatus.Active || a.Status == AssetStatus.Disposed)).ToListAsync();
        var sourceIds = assets.SelectMany(a => a.CostSources.Select(s => s.JournalLineId)).ToList();
        var sourceDates = await db.JournalLines.AsNoTracking().Where(l => sourceIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.PostingDate);
        var entries = (await ActiveEntriesAsync(companyId)).ToLookup(e => e.AssetId);
        var history = await HistoryAsync(db, companyId);
        return assets.Select(a =>
        {
            if (a.DisposalDate is { } d && d <= asOf) return (a, false, 0m, 0m);
            var cost = a.CostSources.Where(s => sourceDates[s.JournalLineId] <= asOf).Sum(s => s.Amount) + history[a.Id].CostTo(asOf);
            var accumulated = history[a.Id].WearTo(asOf) + (a.ScheduleStartDate <= asOf.AddDays(1) ? a.OpeningAccumulated : 0) + entries[a.Id].Where(e => PostedOn(e, a) <= asOf).Sum(e => e.Amount);
            return (a, cost != 0 || accumulated != 0, cost, accumulated);
        }).ToList();
    }

    public async Task<AssetDetail> DetailAsync(SessionContext ctx, Guid assetId)
    {
        ctx.Require(Permissions.ReportView);
        var asset = await LoadAsync(ctx, assetId, tracking: false);
        var ids = asset.CostSources.Select(s => s.JournalLineId).ToList();
        var lines = await (from l in db.JournalLines
                           join e in db.JournalEntries on l.JournalEntryId equals e.Id
                           join acc in db.Accounts on l.AccountId equals acc.Id
                           where ids.Contains(l.Id)
                           select new { l.Id, e.VoucherNumber, l.PostingDate, acc.Code, l.Amount }).AsNoTracking().ToListAsync();
        var sources = asset.CostSources.Select(s =>
        {
            var l = lines.First(x => x.Id == s.JournalLineId);
            return new AssetSourceRow(s.JournalLineId, l.VoucherNumber, l.PostingDate, l.Code, l.Amount, s.Amount);
        }).ToList();
        var entries = await db.DepreciationEntries.AsNoTracking().Where(e => e.AssetId == asset.Id).OrderBy(e => e.PeriodEnd).ThenBy(e => e.CreatedAt).ToListAsync();
        var usage = asset.Method == DepreciationMethod.UnitsOfProduction ? await UsageAsync(ctx, asset.Id) : [];
        var active = entries.Where(e => e.VoidedAt == null).ToList();
        var dp = await DecimalsAsync(ctx.CompanyId);
        var history = (await HistoryAsync(db, ctx.CompanyId))[asset.Id];
        // Mỗi lần đánh giá lại, nâng cấp mở một đoạn lịch mới; đoạn cũ dừng trước ngày bắt đầu của đoạn sau.
        var schedule = new List<AssetScheduleRow>();
        for (var i = 0; i <= history.Changes.Count; i++)
        {
            var next = i < history.Changes.Count ? history.Changes[i].ScheduleStart : (DateOnly?)null;
            schedule.AddRange(Schedule((i == 0 ? asset : asset.After(history.Changes[i - 1])).With(history.Pauses), active, dp, usage, next));
        }
        var revalued = history.Revaluations.ToList();
        var numbers = await db.Vouchers.AsNoTracking().Where(v => revalued.Select(r => r.VoucherId).Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Number);
        var suspensions = await db.AssetSuspensions.AsNoTracking().Where(x => x.AssetId == asset.Id).OrderBy(x => x.FromDate).ThenBy(x => x.CreatedAt).ToListAsync();
        var children = await db.LongTermAssets.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.ParentAssetId == asset.Id && x.Status != AssetStatus.Cancelled).OrderBy(x => x.Code).Select(x => new { x.Id, x.Code, x.Name, x.Status, x.OriginalCost, x.OpeningAccumulated, x.SourceRepairId }).ToListAsync();
        var childIds = children.Select(c => c.Id).ToList();
        var spread = (await db.DepreciationEntries.AsNoTracking().Where(e => childIds.Contains(e.AssetId) && e.VoidedAt == null).Select(e => new { e.AssetId, e.Amount }).ToListAsync()).GroupBy(e => e.AssetId).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
        return new AssetDetail(asset, sources, entries, schedule, revalued.Select(r => new AssetRevaluationRow(r.Date, numbers[r.VoucherId], r.OldCost, r.OldWear, r.NewCost, r.NewWear, r.ScheduleStart, r.RemainingMonths)).ToList(),
            suspensions, children.Select(c => new AssetChildRow(c.Id, c.Code, c.Name, c.Status, c.OriginalCost, c.OpeningAccumulated + spread.GetValueOrDefault(c.Id), c.SourceRepairId)).ToList());
    }

    /// <summary>Monthly plan from the schedule start to the end of life, next to what has actually been booked.</summary>
    private static List<AssetScheduleRow> Schedule(LongTermAsset a, List<DepreciationEntry> active, int dp, IReadOnlyList<AssetUsageRow> usage, DateOnly? until)
    {
        var rows = new List<AssetScheduleRow>();
        if (a.ScheduleBase <= 0) return rows;
        if (a.Method == DepreciationMethod.UnitsOfProduction)
        {
            decimal prev = 0, made = 0;
            foreach (var u in usage.Where(u => u.PeriodEnd >= a.ScheduleStartDate && (until is null || u.PeriodEnd < until)))
            {
                var cum = DepreciationCalculator.Target(a, u.PeriodEnd, dp, made += u.Quantity);
                var booked = active.Where(e => e.PeriodEnd >= u.PeriodStart && e.PeriodEnd <= u.PeriodEnd).ToList();
                rows.Add(new AssetScheduleRow(u.PeriodEnd, cum - prev, cum, booked.Count == 0 ? null : booked.Sum(e => e.Amount)));
                prev = cum;
            }
            return rows;
        }
        var monthStart = new DateOnly(a.ScheduleStartDate.Year, a.ScheduleStartDate.Month, 1);
        decimal previous = 0;
        // Các tháng đã dừng kéo dài lịch; đang dừng chưa biết ngày dùng lại thì lịch dừng ở tháng bắt đầu dừng.
        var open = a.Pauses.FirstOrDefault(p => p.Resumed is null);
        var span = a.ScheduleSpanMonths + DepreciationPause.WholeMonths(a.Pauses.Where(p => p.Resumed is not null).ToList(), a.ScheduleStartDate, a.ScheduleStartDate.AddYears(200)) + a.Pauses.Count;
        for (var i = 0; i <= span && (open is null || monthStart.AddMonths(i) <= open.From) && previous < a.ScheduleBase && (until is null || monthStart.AddMonths(i) < until); i++)
        {
            var start = monthStart.AddMonths(i);
            var end = start.AddMonths(1).AddDays(-1);
            var cumulative = DepreciationCalculator.Target(a, end, dp);
            var booked = active.Where(e => e.PeriodEnd >= start && e.PeriodEnd <= end).ToList();
            rows.Add(new AssetScheduleRow(end, cumulative - previous, cumulative, booked.Count == 0 ? null : booked.Sum(e => e.Amount)));
            previous = cumulative;
        }
        return rows;
    }

    /// <summary>Posted debit lines on asset accounts still (partly) free to assign to an asset card.</summary>
    public async Task<IReadOnlyList<AssetCostCandidate>> CostCandidatesAsync(SessionContext ctx, Guid assetAccountId)
    {
        ctx.Require(Permissions.ReportView);
        var lines = await (from l in db.JournalLines
                           join e in db.JournalEntries on l.JournalEntryId equals e.Id
                           join v in db.Vouchers on e.VoucherId equals v.Id
                           join acc in db.Accounts on l.AccountId equals acc.Id
                           // N2 (anh duyệt 30/12/2026): chứng từ đã bị đảo (trạng thái Đã đảo) và chính chứng từ đảo không làm nguồn nguyên giá, vì cặp đó triệt tiêu nhau.
                           // Ví dụ đảo một phát sinh Có tài khoản tài sản sinh ra dòng Nợ trông như một khoản mua mới.
                           where l.CompanyId == ctx.CompanyId && l.AccountId == assetAccountId && l.Side == Side.Debit && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null
                                 && v.SourceSystem != AssetRevaluationService.Source
                           orderby l.PostingDate, e.VoucherNumber, l.LineNo, l.Id
                           select new { l.Id, e.VoucherNumber, l.PostingDate, acc.Code, l.Description, l.Amount }).AsNoTracking().ToListAsync();
        var ids = lines.Select(l => l.Id).ToList();
        var used = await CapitalizedAsync(db, ids);
        var landed = await Hak.Application.Inventory.LandedCostService.AllocatedAsync(db, ids);
        return lines.Select(l => new AssetCostCandidate(l.Id, l.VoucherNumber, l.PostingDate, l.Code, l.Description, l.Amount,
                used.GetValueOrDefault(l.Id) + landed.GetValueOrDefault(l.Id)))
            .Where(c => c.Assigned < c.LineAmount).ToList();
    }

    /// <summary>
    /// Register ↔ ledger at <paramref name="asOf"/>, per account (signed, debit positive): cost and remaining tool value on asset
    /// accounts, accumulated depreciation (negative) on accumulated accounts. A difference means postings on those accounts that
    /// no asset card explains (or the opening-balance voucher does not match the cards' opening accumulated depreciation).
    /// </summary>
    public async Task<IReadOnlyList<AssetReconcileRow>> ReconcileAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var books = await OnBooksAsync(ctx.CompanyId, asOf);
        var assets = books.Select(b => b.Asset).ToList();

        var register = new Dictionary<Guid, decimal>();
        void Add(Guid account, decimal amount) => register[account] = register.GetValueOrDefault(account) + amount;
        foreach (var (a, _, cost, accumulated) in books)
        {
            Add(a.AssetAccountId, a.AccumulatedAccountId is null ? cost - accumulated : cost);
            if (a.AccumulatedAccountId is { } acc) Add(acc, -accumulated);
        }

        // Tài khoản nhận bàn giao công trình cũng phải đối chiếu khi chưa lập thẻ nào trên đó, nếu không phần đã bàn giao mà quên lập thẻ sẽ không ai thấy.
        foreach (var account in await (from l in db.ConstructionHandoverLines join h in db.ConstructionHandovers on l.HandoverId equals h.Id join v in db.Vouchers on h.VoucherId equals v.Id
                                       where h.CompanyId == ctx.CompanyId && h.Date <= asOf && v.Status == VoucherStatus.Posted select l.AssetAccountId).Distinct().ToListAsync()) Add(account, 0);

        // Tài khoản mặc định khi lập thẻ và tài khoản thẻ từng dùng (kể cả thẻ đã thanh lý, chưa ghi tăng): có số dư mà không có thẻ nào thì là nguồn chưa gắn thẻ (quyết định 13).
        var carded = register.Keys.ToHashSet();
        var roles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && (m.RoleCode == "ASSET_COST_DEFAULT" || m.RoleCode == "ASSET_ACCUMULATED_DEFAULT" || m.RoleCode == "TOOL_COST_DEFAULT"))
            .Select(m => m.AccountId).ToListAsync();
        var used = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).Select(a => new { a.AssetAccountId, a.AccumulatedAccountId }).ToListAsync();
        var extra = roles.Concat(used.Select(u => u.AssetAccountId)).Concat(used.Where(u => u.AccumulatedAccountId != null).Select(u => u.AccumulatedAccountId!.Value)).Where(a => !carded.Contains(a)).Distinct().ToList();
        foreach (var account in extra) Add(account, 0);
        var accumulatedRoles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "ASSET_ACCUMULATED_DEFAULT").Select(m => m.AccountId).ToListAsync();

        var accountIds = register.Keys.ToList();
        var sums = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && accountIds.Contains(l.AccountId) && l.PostingDate <= asOf)
            .GroupBy(l => new { l.AccountId, l.Side }).Select(g => new { g.Key.AccountId, g.Key.Side, Total = g.Sum(x => x.Amount) }).ToListAsync();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code);
        var accumulatedAccounts = assets.Where(a => a.AccumulatedAccountId is not null).Select(a => a.AccumulatedAccountId!.Value)
            .Concat(used.Where(u => u.AccumulatedAccountId != null).Select(u => u.AccumulatedAccountId!.Value)).Concat(accumulatedRoles).ToHashSet();
        return register.Select(r =>
        {
            var ledger = sums.Where(s => s.AccountId == r.Key).Sum(s => s.Side == Side.Debit ? s.Total : -s.Total);
            var kind = accumulatedAccounts.Contains(r.Key) ? "Hao mòn lũy kế"
                : assets.Where(a => a.AssetAccountId == r.Key).ToList() is { Count: > 0 } on && on.All(a => a.Class == AssetClass.Tool) ? "Giá trị CCDC còn lại" : "Nguyên giá";
            return new AssetReconcileRow(r.Key, accounts[r.Key], kind, r.Value, ledger, ledger - r.Value, extra.Contains(r.Key));
        }).Where(r => !r.NoCards || r.LedgerBalance != 0).OrderBy(r => r.AccountCode, StringComparer.Ordinal).ToList();
    }

    // ------------------------------------------------------------------ helpers

    // ------------------------------------------------------------------ sản lượng thực tế, đổi kỳ ghi sổ

    /// <summary>Nhập sản lượng thực tế của thẻ (phương pháp theo sản lượng) cho một kỳ kế toán. Sửa được đến khi kỳ đó chạy khấu hao; tổng lũy kế không vượt tổng sản lượng dự kiến.</summary>
    public async Task<IReadOnlyList<AssetUsageRow>> RecordUsageAsync(SessionContext ctx, Guid assetId, Guid periodId, decimal quantity)
    {
        ctx.Require(Permissions.AssetManage);
        if (quantity < 0 || !MoneyMath.HasAtMostDecimals(quantity, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Sản lượng không được âm và tối đa 4 chữ số thập phân.");
        return await db.InTransactionAsync(async () =>
        {
            var asset = await LoadAsync(ctx, assetId, tracking: false);
            if (asset.Method != DepreciationMethod.UnitsOfProduction) throw new DomainException(ErrorCodes.ValidationFailed, $"Thẻ {asset.Code} không phân bổ theo sản lượng.");
            if (asset.Status != AssetStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Thẻ {asset.Code} chưa ghi tăng hoặc đã ghi giảm.");
            var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
            if (period.EndDate < asset.ScheduleStartDate) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ này trước ngày bắt đầu phân bổ của thẻ.");
            if (await db.DepreciationRuns.AnyAsync(r => r.CompanyId == ctx.CompanyId && r.PeriodId == periodId && r.Status == DepreciationRunStatus.Active))
                throw new DomainException(ErrorCodes.PeriodDepreciated, $"Kỳ {period.StartDate.Vn()} đã chạy khấu hao; hủy lần chạy đó mới sửa được sản lượng.");
            asset = Stage(asset, (await HistoryAsync(db, ctx.CompanyId))[assetId], period.EndDate);
            if (quantity > 0 && DepreciationPause.Days(asset.Pauses, period.StartDate, period.EndDate) == period.EndDate.DayNumber - period.StartDate.DayNumber + 1)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Thẻ {asset.Code} ngừng trích cả kỳ này; ghi ngày dùng lại trước khi nhập sản lượng.");
            var from = asset.ScheduleStartDate;
            var others = await db.AssetUsages.Where(u => u.AssetId == assetId && u.PeriodId != periodId).Join(db.AccountingPeriods, u => u.PeriodId, p => p.Id, (u, p) => new { u.Quantity, p.EndDate }).Where(o => o.EndDate >= from).ToListAsync();
            var cumulative = others.Where(o => o.EndDate <= period.EndDate).Sum(o => o.Quantity) + quantity;
            if (cumulative > asset.TotalUnits) throw new DomainException(ErrorCodes.ValidationFailed, $"Sản lượng lũy kế {cumulative.Vn()} vượt tổng sản lượng dự kiến {asset.TotalUnits.Vn()}.");
            if (others.Any(o => o.EndDate > period.EndDate) && others.Where(o => o.EndDate > period.EndDate).Sum(o => o.Quantity) + cumulative > asset.TotalUnits)
                throw new DomainException(ErrorCodes.ValidationFailed, "Tổng sản lượng các kỳ sau cộng thêm vượt tổng sản lượng dự kiến.");
            var u = await db.AssetUsages.FirstOrDefaultAsync(x => x.AssetId == assetId && x.PeriodId == periodId);
            if (u is null) db.AssetUsages.Add(u = new AssetUsage { Id = Ids.New(), CompanyId = ctx.CompanyId, AssetId = assetId, PeriodId = periodId });
            u.Quantity = quantity; u.RecordedAt = clock.UtcNow; u.RecordedBy = ctx.UserId;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.usage", "asset", assetId.ToString(), new { asset.Code, period = period.StartDate, quantity });
            await db.SaveChangesAsync();
            return await UsageAsync(ctx, assetId);
        });
    }

    public async Task<IReadOnlyList<AssetUsageRow>> UsageAsync(SessionContext ctx, Guid assetId)
    {
        ctx.Require(Permissions.ReportView);
        var asset = await LoadAsync(ctx, assetId, tracking: false);
        var rows = await (from u in db.AssetUsages join p in db.AccountingPeriods on u.PeriodId equals p.Id where u.AssetId == assetId orderby p.StartDate
                          select new { u.PeriodId, p.StartDate, p.EndDate, u.Quantity }).AsNoTracking().ToListAsync();
        var runs = (await db.DepreciationRuns.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && r.Status == DepreciationRunStatus.Active).Select(r => r.PeriodId).ToListAsync()).ToHashSet();
        var history = (await HistoryAsync(db, ctx.CompanyId))[assetId];
        decimal cum = 0;
        return rows.Select(r =>
        {
            cum += r.Quantity;
            var plan = Stage(asset, history, r.EndDate);
            var made = rows.Where(x => x.EndDate >= plan.ScheduleStartDate && x.EndDate <= r.EndDate).Sum(x => x.Quantity);
            return new AssetUsageRow(r.PeriodId, r.StartDate, r.EndDate, r.Quantity, cum, plan.TotalUnits is { } t ? t - made : null, runs.Contains(r.PeriodId));
        }).ToList();
    }

    /// <summary>Đổi kỳ ghi sổ (tháng / quý / năm) của thẻ đang dùng. Áp dụng từ lần chạy sau: số phải ghi luôn là lũy kế kế hoạch trừ số đã ghi nên không mất, không trùng.</summary>
    public async Task<LongTermAsset> SetFrequencyAsync(SessionContext ctx, Guid assetId, AllocationFrequency frequency)
    {
        ctx.Require(Permissions.AssetManage);
        if (!Enum.IsDefined(frequency)) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ ghi sổ không hợp lệ.");
        return await db.InTransactionAsync(async () =>
        {
            var asset = await LoadAsync(ctx, assetId, tracking: true);
            if (asset.Status is not (AssetStatus.Draft or AssetStatus.Active)) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Thẻ {asset.Code} đã ghi giảm hoặc hủy.");
            if (frequency != AllocationFrequency.Monthly && asset.Method == DepreciationMethod.UnitsOfProduction)
                throw new DomainException(ErrorCodes.ValidationFailed, "Phương pháp theo sản lượng ghi sổ hàng tháng.");
            if (asset.AllocationFrequency == frequency) return asset;
            var old = asset.AllocationFrequency;
            asset.AllocationFrequency = frequency; asset.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.set_frequency", "asset", asset.Id.ToString(), new { asset.Code, old = old.ToString(), frequency = frequency.ToString() }, asset.RowVersion);
            await db.SaveChangesAsync();
            return asset;
        });
    }

    /// <summary>Sản lượng lũy kế của các thẻ theo sản lượng đến hết ngày <paramref name="through"/> (theo ngày cuối kỳ).</summary>
    private async Task<Dictionary<Guid, decimal>> UnitsThroughAsync(Guid companyId, IReadOnlyList<LongTermAsset> plans, DateOnly through)
    {
        if (plans.Count == 0) return [];
        var starts = plans.ToDictionary(a => a.Id, a => a.ScheduleStartDate);
        var assetIds = starts.Keys.ToList();
        var rows = await (from u in db.AssetUsages join p in db.AccountingPeriods on u.PeriodId equals p.Id
                          where u.CompanyId == companyId && assetIds.Contains(u.AssetId) && p.EndDate <= through select new { u.AssetId, p.EndDate, u.Quantity }).AsNoTracking().ToListAsync();
        return rows.Where(r => r.EndDate >= starts[r.AssetId]).GroupBy(r => r.AssetId).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity));
    }

    // ------------------------------------------------------------------ chia chi phí cho nhiều bộ phận

    /// <summary>Đặt cách chia chi phí khấu hao / phân bổ cho nhiều tài khoản chi phí (bộ phận). Danh sách rỗng = dùng tài khoản chi phí của thẻ. Mỗi lần đặt là một bộ tỷ lệ
    /// có ngày hiệu lực; bỏ trống ngày = từ kỳ chưa chạy đầu tiên. Bộ cũ giữ lại để chạy lại kỳ cũ vẫn đúng tỷ lệ của kỳ đó; không đổi được tỷ lệ của kỳ đã chạy.
    /// Các bộ đã đặt cho ngày sau vẫn giữ, trừ khi <paramref name="replaceLater"/>. Bộ bị thay được chép vào nhật ký.</summary>
    public async Task<IReadOnlyList<ExpenseSplitView>> SetExpenseSplitsAsync(SessionContext ctx, Guid assetId, IReadOnlyList<ExpenseSplitInput> input, DateOnly? effectiveFrom = null, bool replaceLater = false)
    {
        ctx.Require(Permissions.AssetManage);
        if (input.Count > 0)
        {
            if (input.Any(x => x.Percent <= 0 || x.Percent > 100 || !MoneyMath.HasAtMostDecimals(x.Percent, 4))) throw new DomainException(ErrorCodes.ValidationFailed, "Tỷ lệ chia phải lớn hơn 0, không quá 100 và tối đa 4 chữ số thập phân.");
            if (input.Sum(x => x.Percent) != 100m) throw new DomainException(ErrorCodes.ValidationFailed, $"Tổng tỷ lệ chia phải đúng 100% (hiện {input.Sum(x => x.Percent).Vn()}%).");
            if (input.GroupBy(x => (x.ExpenseAccountId, Label: string.IsNullOrWhiteSpace(x.Label) ? null : x.Label.Trim().ToLowerInvariant())).Any(g => g.Count() > 1))
                throw new DomainException(ErrorCodes.ValidationFailed, "Trùng tài khoản chi phí và bộ phận trong danh sách chia.");
        }
        return await db.InTransactionAsync(async () =>
        {
            var asset = await LoadAsync(ctx, assetId, tracking: false);
            if (asset.Status is not (AssetStatus.Draft or AssetStatus.Active)) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Tài sản {asset.Code} đã ghi giảm hoặc hủy; không đổi cách chia chi phí.");
            foreach (var x in input)
            {
                var acc = await PostableAccountAsync(ctx, x.ExpenseAccountId);
                if (acc.CashKind != CashKind.None || acc.OpenItemNature != OpenItemNature.None || acc.RequiresPartner)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Tài khoản {acc.Code} là tài khoản tiền / công nợ, không dùng làm tài khoản chi phí chia.");
                if (x.CostCenterId is { } cc && !await db.CostCenters.AnyAsync(c => c.Id == cc && c.CompanyId == ctx.CompanyId && c.IsActive))
                    throw new DomainException(ErrorCodes.ValidationFailed, "Bộ phận nhận chi phí không tồn tại hoặc đã ngừng dùng.");
            }
            var from = await SplitStartAsync(ctx.CompanyId, asset, effectiveFrom);
            var existing = await db.AssetExpenseSplits.Where(x => x.AssetId == assetId).ToListAsync();
            var replaced = existing.Where(x => x.EffectiveFrom == from || (replaceLater && x.EffectiveFrom > from)).ToList();
            db.AssetExpenseSplits.RemoveRange(replaced);
            // Bỏ chia từ một ngày trong khi trước đó có chia: ghi rõ 100% vào tài khoản của thẻ từ ngày ấy, không xóa lịch sử.
            if (input.Count == 0 && existing.Any(x => x.EffectiveFrom < from)) input = [new ExpenseSplitInput(asset.ExpenseAccountId, null, 100m)];
            await db.SaveChangesAsync();
            foreach (var x in input)
                db.AssetExpenseSplits.Add(new AssetExpenseSplit { Id = Ids.New(), CompanyId = ctx.CompanyId, AssetId = assetId, ExpenseAccountId = x.ExpenseAccountId, Label = string.IsNullOrWhiteSpace(x.Label) ? null : x.Label.Trim(), Percent = x.Percent, CostCenterId = x.CostCenterId, EffectiveFrom = from });
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.expense_split", "asset", assetId.ToString(), new
            {
                asset.Code, from, replaceLater, splits = input.Select(x => new { x.ExpenseAccountId, x.Label, x.Percent, x.CostCenterId }),
                replaced = replaced.OrderBy(x => x.EffectiveFrom).Select(x => new { x.EffectiveFrom, x.ExpenseAccountId, x.Label, x.Percent }),
            });
            await db.SaveChangesAsync();
            return await ExpenseSplitsAsync(ctx, assetId);
        });
    }

    /// <summary>Ngày hiệu lực của bộ tỷ lệ mới: ngày được chọn (đầu một kỳ chưa chạy) hoặc kỳ chưa chạy đầu tiên.</summary>
    private async Task<DateOnly> SplitStartAsync(Guid companyId, LongTermAsset asset, DateOnly? effectiveFrom)
    {
        var last = await LastActiveRunAsync(companyId);
        var nextOpen = last is null || last.PeriodEnd < asset.ScheduleStartDate ? DateOnly.MinValue : last.PeriodEnd.AddDays(1);
        var from = effectiveFrom ?? nextOpen;
        if (from < nextOpen) throw new DomainException(ErrorCodes.PeriodDepreciated, $"Đã chạy khấu hao đến {last!.PeriodEnd.Vn()}; tỷ lệ mới chỉ áp dụng từ {nextOpen.Vn()}, hoặc hủy các lần chạy đó trước.");
        // Tỷ lệ áp cho cả kỳ: ngày hiệu lực giữa tháng sẽ không khớp kỳ nào, nên phải là ngày đầu kỳ.
        if (effectiveFrom is not null && from != DateOnly.MinValue && !await db.AccountingPeriods.AnyAsync(p => p.CompanyId == companyId && p.StartDate == from))
            throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày hiệu lực {from.Vn()} phải là ngày đầu một kỳ kế toán.");
        return from;
    }

    /// <summary>Xem trước việc đặt tỷ lệ từ một ngày: bộ nào bị thay, bộ nào còn giữ. Không ghi gì.</summary>
    public async Task<ExpenseSplitPlan> ExpenseSplitPlanAsync(SessionContext ctx, Guid assetId, DateOnly? effectiveFrom = null, bool replaceLater = false)
    {
        ctx.Require(Permissions.AssetManage);
        var from = await SplitStartAsync(ctx.CompanyId, await LoadAsync(ctx, assetId, tracking: false), effectiveFrom);
        var all = await SplitViewsAsync(ctx.CompanyId, assetId);
        var kept = replaceLater ? [] : all.Where(x => x.EffectiveFrom > from).ToList();
        return new ExpenseSplitPlan(from, kept.Count == 0 ? null : kept.Min(x => x.EffectiveFrom).AddDays(-1), all.Where(x => x.EffectiveFrom >= from).Except(kept).ToList(), kept);
    }

    public async Task<IReadOnlyList<ExpenseSplitView>> ExpenseSplitsAsync(SessionContext ctx, Guid assetId)
    {
        ctx.Require(Permissions.ReportView);
        return await SplitViewsAsync(ctx.CompanyId, assetId);
    }

    private async Task<List<ExpenseSplitView>> SplitViewsAsync(Guid companyId, Guid assetId)
        => await (from x in db.AssetExpenseSplits join a in db.Accounts on x.ExpenseAccountId equals a.Id
                      join c in db.CostCenters on x.CostCenterId equals c.Id into cs from c in cs.DefaultIfEmpty()
                      where x.AssetId == assetId && x.CompanyId == companyId orderby x.EffectiveFrom descending, a.Code, x.Label
                      select new ExpenseSplitView(x.ExpenseAccountId, a.Code, a.Name, x.Label, x.Percent, x.EffectiveFrom, x.CostCenterId, c == null ? null : c.Code)).AsNoTracking().ToListAsync();

    /// <summary>Chi phí khấu hao / phân bổ đã ghi sổ theo tài khoản chi phí và bộ phận trong khoảng ngày, tính theo ngày ghi sổ (cuối kỳ của lần chạy, hoặc ngày ghi giảm) nên hai khoảng nối nhau không cộng trùng; không tính các dòng đã hủy.</summary>
    public async Task<IReadOnlyList<ExpenseAllocationRow>> ExpenseAllocationAsync(SessionContext ctx, DateOnly fromDate, DateOnly toDate)
    {
        ctx.Require(Permissions.ReportView);
        var rows = await (from sp in db.DepreciationEntrySplits join e in db.DepreciationEntries on sp.EntryId equals e.Id join a in db.Accounts on sp.ExpenseAccountId equals a.Id
                          join t in db.LongTermAssets on e.AssetId equals t.Id
                          let postedOn = e.IsDisposal && t.DisposalDate != null ? t.DisposalDate.Value : e.PeriodEnd
                          where sp.CompanyId == ctx.CompanyId && e.VoidedAt == null && postedOn >= fromDate && postedOn <= toDate
                          select new { sp.ExpenseAccountId, a.Code, a.Name, sp.Label, sp.Amount }).AsNoTracking().ToListAsync();
        return rows.GroupBy(r => (r.ExpenseAccountId, r.Code, r.Name, r.Label)).OrderBy(g => g.Key.Code, StringComparer.Ordinal).ThenBy(g => g.Key.Label, StringComparer.Ordinal)
            .Select(g => new ExpenseAllocationRow(g.Key.ExpenseAccountId, g.Key.Code, g.Key.Name, g.Key.Label, g.Sum(r => r.Amount))).ToList();
    }

    /// <summary>
    /// Cách chia số khấu hao, phân bổ ghi ở <paramref name="period"/> cho các bộ phận. Thẻ ghi theo quý, năm dồn nhiều tháng thì mỗi tháng chia theo tỷ lệ có hiệu lực ở tháng đó
    /// (KH-B, chị chốt 25/12/2026); số của từng tháng là hiệu hai mốc lũy kế của kế hoạch, tháng cuối nhận phần còn lại nên tổng không đổi. Các tháng cùng bộ tỷ lệ gộp lại rồi mới chia để không sinh thêm số lẻ.
    /// </summary>
    private async Task<Func<LongTermAsset, decimal, decimal, List<ExpensePart>>> ExpenseSharesAsync(Guid companyId, IReadOnlyList<LongTermAsset> assets, AccountingPeriod period, int dp)
    {
        var ids = assets.Select(a => a.Id).ToList();
        // Thứ tự theo mã tài khoản rồi tên bộ phận, không theo khóa: khi tỷ lệ bằng nhau, phần lẻ luôn về cùng một dòng dù lưu lại bao nhiêu lần.
        var sets = (await (from x in db.AssetExpenseSplits join a in db.Accounts on x.ExpenseAccountId equals a.Id
                           where ids.Contains(x.AssetId) && x.EffectiveFrom <= period.StartDate select new { Split = x, a.Code }).AsNoTracking().ToListAsync())
            .OrderBy(x => x.Code, StringComparer.Ordinal).ThenBy(x => x.Split.Label, StringComparer.Ordinal).Select(x => x.Split).ToLookup(x => x.AssetId);
        // Thẻ theo sản lượng luôn ghi hàng tháng nên không có tháng dồn.
        var changing = assets.Where(a => a.Method != DepreciationMethod.UnitsOfProduction && sets[a.Id].Any(x => x.EffectiveFrom > DateOnly.MinValue)).Select(a => a.Id).ToHashSet();
        var before = changing.Count == 0 ? [] : await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == companyId && p.EndDate < period.StartDate).OrderBy(p => p.StartDate).ToListAsync();
        var bookedTo = (await db.DepreciationEntries.AsNoTracking().Where(e => changing.Contains(e.AssetId) && e.VoidedAt == null).Select(e => new { e.AssetId, e.PeriodEnd }).ToListAsync())
            .GroupBy(e => e.AssetId).ToDictionary(g => g.Key, g => g.Max(e => e.PeriodEnd));

        return (a, amount, booked) =>
        {
            DateOnly SetOn(DateOnly start) => sets[a.Id].Where(x => x.EffectiveFrom <= start).Select(x => (DateOnly?)x.EffectiveFrom).Max() ?? DateOnly.MinValue;
            var months = new List<(DateOnly Set, decimal Amount)>();
            var reached = booked;
            foreach (var p in before.Where(p => changing.Contains(a.Id) && p.EndDate >= a.ScheduleStartDate && p.EndDate > bookedTo.GetValueOrDefault(a.Id, DateOnly.MinValue)))
            {
                var target = Math.Min(DepreciationCalculator.Target(a, p.EndDate, dp), booked + amount);
                if (target <= reached) continue;
                months.Add((SetOn(p.StartDate), target - reached));
                reached = target;
            }
            months.Add((SetOn(period.StartDate), booked + amount - reached));
            return months.GroupBy(m => m.Set).SelectMany(g => ExpensePartsFor(a, g.Sum(m => m.Amount), sets[a.Id].Where(x => x.EffectiveFrom == g.Key).ToList(), dp))
                .GroupBy(p => (p.AccountId, p.Label, p.CostCenterId)).Select(g => new ExpensePart(g.Key.AccountId, g.Key.Label, g.Sum(p => p.Amount), g.Key.CostCenterId)).Where(p => p.Amount != 0).ToList();
        };
    }

    /// <summary>Phân loại và thông tin quản lý của thẻ CCDC / chi phí trả trước. Không ảnh hưởng số phân bổ, nên bổ sung được cho thẻ đang dùng (thẻ cũ chưa phân loại).</summary>
    public async Task<LongTermAsset> SetAllocationInfoAsync(SessionContext ctx, Guid assetId, AllocationInfo info)
    {
        ctx.Require(Permissions.AssetManage);
        return await db.InTransactionAsync(async () =>
        {
            var asset = await LoadAsync(ctx, assetId, tracking: true);
            if (asset.Status == AssetStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Thẻ {asset.Code} đã hủy.");
            var old = new { asset.AllocationKind, asset.Quantity, asset.QuantityUnit, asset.ContractRef, asset.SupplierId, asset.ParentAssetId, asset.SourceRepairId };
            await ApplyAllocationInfoAsync(ctx, asset, info);
            asset.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.allocation_info", "asset", asset.Id.ToString(), new { asset.Code, old, info }, asset.RowVersion);
            await db.SaveChangesAsync();
            return asset;
        });
    }

    /// <summary>Ghi thông tin nhận dạng của thẻ. Không đổi nguyên giá, tài khoản hay số khấu hao nên làm được cả khi thẻ đang dùng hoặc đã ghi giảm.</summary>
    public async Task<LongTermAsset> SetProfileAsync(SessionContext ctx, Guid assetId, AssetProfile p)
    {
        ctx.Require(Permissions.AssetManage);
        string? Text(string? v, int max, string label)
        {
            var x = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            return x?.Length > max ? throw new DomainException(ErrorCodes.ValidationFailed, $"{label} tối đa {max} ký tự.") : x;
        }
        if (p.MadeYear is < 1900 or > 2100) throw new DomainException(ErrorCodes.ValidationFailed, "Năm sản xuất phải ghi đủ 4 chữ số.");
        if (p.SuspendedOn is null && !string.IsNullOrWhiteSpace(p.SuspendReason)) throw new DomainException(ErrorCodes.ValidationFailed, "Có lý do đình chỉ sử dụng thì phải có ngày đình chỉ.");
        var parts = (p.Accessories ?? []).Select(x => new AssetPart(Text(x.Name, 250, "Tên phụ tùng") ?? throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi dòng phụ tùng phải có tên."), Text(x.Unit, 30, "Đơn vị tính"), x.Quantity, x.Value)).ToList();
        if (parts.Any(x => x.Quantity <= 0 || x.Value < 0 || x.Quantity is { } q && !MoneyMath.HasAtMostDecimals(q, MoneyMath.StorageScale) || x.Value is { } v && !MoneyMath.HasAtMostDecimals(v, MoneyMath.StorageScale)))
            throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng phụ tùng phải lớn hơn 0, giá trị không được âm, tối đa 4 chữ số thập phân.");
        if (p.WarrantyUntil is null && !(string.IsNullOrWhiteSpace(p.WarrantyProvider) && string.IsNullOrWhiteSpace(p.WarrantyNote))) throw new DomainException(ErrorCodes.ValidationFailed, "Khai bảo hành thì phải có ngày hết hạn bảo hành.");
        if (p.TaxOriginalCostCap is { } cap && (cap <= 0 || !MoneyMath.HasAtMostDecimals(cap, MoneyMath.StorageScale))) throw new DomainException(ErrorCodes.ValidationFailed, "Nguyên giá tối đa tính thuế phải lớn hơn 0.");
        if (p.TaxUsefulLifeMonths is <= 0 or > 1200) throw new DomainException(ErrorCodes.ValidationFailed, "Số tháng khấu hao tính thuế là số nguyên từ 1 đến 1.200.");
        return await db.InTransactionAsync(async () =>
        {
            var a = await LoadAsync(ctx, assetId, tracking: true);
            if (a.Status == AssetStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Thẻ {a.Code} đã hủy.");
            if (a.Class != AssetClass.FixedAsset && (p.TaxOriginalCostCap is not null || p.TaxUsefulLifeMonths is not null)) throw new DomainException(ErrorCodes.ValidationFailed, "Mức khấu hao tính thuế chỉ khai cho tài sản cố định.");
            var old = AssetProfile.Of(a);
            (a.WarrantyUntil, a.WarrantyProvider, a.WarrantyNote) = (p.WarrantyUntil, Text(p.WarrantyProvider, 250, "Đơn vị bảo hành"), Text(p.WarrantyNote, 500, "Điều kiện bảo hành"));
            (a.TaxOriginalCostCap, a.TaxUsefulLifeMonths) = (p.TaxOriginalCostCap, p.TaxUsefulLifeMonths);
            a.Specs = Text(p.Specs, 250, "Quy cách"); a.Origin = Text(p.Origin, 100, "Nước sản xuất"); a.MadeYear = p.MadeYear; a.Capacity = Text(p.Capacity, 100, "Công suất");
            a.HandoverNo = Text(p.HandoverNo, 50, "Số biên bản giao nhận"); a.HandoverDate = p.HandoverDate; await SyncSuspensionAsync(ctx, a, p.SuspendedOn, Text(p.SuspendReason, 250, "Lý do đình chỉ"));
            a.AccessoriesJson = parts.Count == 0 ? null : System.Text.Json.JsonSerializer.Serialize(parts);
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.profile", "asset", a.Id.ToString(), new { a.Code, old, now = AssetProfile.Of(a) }, a.RowVersion);
            await db.SaveChangesAsync();
            return a;
        });
    }

    private async Task ApplyAllocationInfoAsync(SessionContext ctx, LongTermAsset asset, AllocationInfo? info)
    {
        if (info is null) return;
        if (asset.Class != AssetClass.Tool) throw new DomainException(ErrorCodes.ValidationFailed, "Phân loại CCDC / chi phí trả trước không dùng cho tài sản cố định.");
        if (!Enum.IsDefined(info.Kind)) throw new DomainException(ErrorCodes.ValidationFailed, "Loại thẻ phân bổ không hợp lệ.");
        if (info.Kind == AllocationKind.Tool)
        {
            if (info.Quantity is { } q && (q <= 0 || !MoneyMath.HasAtMostDecimals(q, MoneyMath.StorageScale))) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng CCDC phải lớn hơn 0 và tối đa 4 chữ số thập phân.");
            if (info.ContractRef is not null || info.SupplierId is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Hợp đồng và nhà cung cấp dịch vụ chỉ khai cho chi phí trả trước.");
            if (info.ParentAssetId is not null || info.SourceRepairId is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Tài sản gốc và phiếu sửa chữa chỉ khai cho chi phí trả trước.");
        }
        else
        {
            if (info.Quantity is not null || info.QuantityUnit is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng và đơn vị chỉ khai cho công cụ dụng cụ.");
            if (info.SupplierId is { } sid && !await db.BusinessPartners.AnyAsync(p => p.Id == sid && p.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Nhà cung cấp không tồn tại.");
            if (info.SourceRepairId is { } rid)
            {
                var repair = await db.AssetRepairs.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rid && r.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu sửa chữa không tồn tại.");
                if (repair.Status is RepairStatus.Cancelled or RepairStatus.Rejected) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {repair.Number} đã hủy hoặc bị từ chối.");
                if (info.ParentAssetId is null) info = info with { ParentAssetId = repair.AssetId };
                else if (info.ParentAssetId != repair.AssetId) throw new DomainException(ErrorCodes.ValidationFailed, $"Phiếu {repair.Number} sửa chữa tài sản khác với tài sản gốc đã chọn.");
            }
            if (info.ParentAssetId is { } pid)
            {
                var parent = await db.LongTermAssets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Tài sản gốc không tồn tại.");
                if (parent.Class != AssetClass.FixedAsset || parent.Status == AssetStatus.Cancelled) throw new DomainException(ErrorCodes.ValidationFailed, $"Tài sản gốc {parent.Code} phải là tài sản cố định chưa hủy.");
            }
        }
        asset.AllocationKind = info.Kind; asset.Quantity = info.Quantity; asset.SupplierId = info.SupplierId; asset.ParentAssetId = info.ParentAssetId; asset.SourceRepairId = info.SourceRepairId;
        asset.QuantityUnit = string.IsNullOrWhiteSpace(info.QuantityUnit) ? null : info.QuantityUnit.Trim();
        asset.ContractRef = string.IsNullOrWhiteSpace(info.ContractRef) ? null : info.ContractRef.Trim();
    }

    private static List<ExpensePart> ExpensePartsFor(LongTermAsset a, decimal amount, List<AssetExpenseSplit> set, int dp)
        => set.Count == 0 ? [new(a.ExpenseAccountId, null, amount)]
            : ExpenseSplitter.Split(amount, set.Select(x => x.Percent).ToList(), dp).Select(p => new ExpensePart(set[p.Index].ExpenseAccountId, set[p.Index].Label, p.Amount, set[p.Index].CostCenterId)).ToList();

    private async Task<LongTermAsset> LoadAsync(SessionContext ctx, Guid id, bool tracking)
    {
        var q = db.LongTermAssets.Include(a => a.CostSources).Where(a => a.Id == id && a.CompanyId == ctx.CompanyId);
        if (!tracking) q = q.AsNoTracking();
        return await q.FirstOrDefaultAsync() ?? throw new DomainException(ErrorCodes.NotFound, "Tài sản không tồn tại.");
    }

    private async Task<Account> PostableAccountAsync(SessionContext ctx, Guid id)
    {
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id)
                  ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản không tồn tại.");
        if (acc.CompanyId != ctx.CompanyId) throw new DomainException(ErrorCodes.AccountWrongCompany, $"Tài khoản {acc.Code} không thuộc công ty.");
        if (!acc.IsPostable) throw new DomainException(ErrorCodes.AccountNotPostable, $"Tài khoản {acc.Code} không phải tài khoản chi tiết.");
        if (!acc.IsActive) throw new DomainException(ErrorCodes.AccountInactive, $"Tài khoản {acc.Code} đã ngừng sử dụng.");
        return acc;
    }

    private Task<DepreciationRun?> LastActiveRunAsync(Guid companyId)
        => db.DepreciationRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == DepreciationRunStatus.Active)
            .OrderByDescending(r => r.PeriodStart).FirstOrDefaultAsync();

    /// <summary>Số đã ghi của đoạn lịch đang chạy: từ ngày bắt đầu khấu hao của thẻ hoặc của lần đánh giá lại gần nhất.</summary>
    private async Task<Dictionary<Guid, decimal>> BookedAsync(Guid companyId, IReadOnlyList<LongTermAsset> plans)
    {
        var starts = plans.ToDictionary(a => a.Id, a => a.ScheduleStartDate);
        var assetIds = starts.Keys.ToList();
        return (await db.DepreciationEntries.AsNoTracking().Where(e => e.CompanyId == companyId && assetIds.Contains(e.AssetId) && e.VoidedAt == null)
                .Select(e => new { e.AssetId, e.PeriodEnd, e.Amount }).ToListAsync())
            .Where(e => e.PeriodEnd >= starts[e.AssetId]).GroupBy(e => e.AssetId).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
    }

    private Task<List<DepreciationEntry>> ActiveEntriesAsync(Guid companyId)
        => db.DepreciationEntries.AsNoTracking().Where(e => e.CompanyId == companyId && e.VoidedAt == null).ToListAsync();

    private async Task<int> DecimalsAsync(Guid companyId)
    {
        var currency = await db.Companies.Where(c => c.Id == companyId).Select(c => c.FunctionalCurrency).FirstAsync();
        return await db.Currencies.Where(c => c.Code == currency).Select(c => c.DecimalPlaces).FirstAsync();
    }

    private async Task<AccountingPeriod> RequireOpenPeriodAsync(Guid companyId, DateOnly date)
    {
        var p = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.StartDate <= date && x.EndDate >= date)
                ?? throw new DomainException(ErrorCodes.PeriodNotFound, $"Không có kỳ kế toán chứa ngày {date.Vn()}.");
        if (p.Status == PeriodStatus.Locked) throw new DomainException(ErrorCodes.PeriodLocked, $"Kỳ {p.StartDate:MM/yyyy} đã khóa sổ.");
        return p;
    }
}
