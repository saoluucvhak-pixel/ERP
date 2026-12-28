using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

/// <param name="Remaining">Số tháng (hoặc sản lượng) sử dụng còn lại kể từ kỳ áp dụng; trống thì giữ thời gian còn lại của thẻ.</param>
public sealed record ImprovementInput(DateOnly Date, IReadOnlyList<AssetCostSourceInput> Sources, string Description, string? DocumentNo = null, Guid? RepairId = null, decimal? Remaining = null);

public sealed record ImprovementPreview(Guid AssetId, string AssetCode, decimal Amount, decimal OldCost, decimal NewCost, decimal Accumulated, DateOnly? ScheduleStart, int? RemainingMonths, decimal? RemainingUnits, DateOnly? ScheduleEnd,
    IReadOnlyList<string> Problems, IReadOnlyList<string> Notes, string Fingerprint);

public sealed record ImprovementView(Guid Id, Guid AssetId, string AssetCode, DateOnly Date, string Description, string? DocumentNo, Guid? RepairId, string? RepairNumber, decimal Amount, decimal OldCost, decimal NewCost,
    DateOnly ScheduleStart, int? RemainingMonths, decimal? RemainingUnits, DateOnly? ScheduleEnd, IReadOnlyList<AssetSourceRow> Sources, DateTime? VoidedAt, string? VoidReason);

/// <summary>
/// Nâng cấp, cải tạo làm tăng nguyên giá TSCĐ đang dùng. Tiền đã ở sổ cái (Nợ tài khoản nguyên giá, kết chuyển từ xây dựng cơ bản dở dang hoặc mua thẳng); chức năng này đưa số đó vào thẻ,
/// không lập bút toán. Khác đánh giá lại (04-TSCĐ): không có phần chênh lệch vào 412, 711, 811. Lịch khấu hao đoạn sau dùng chung phép tính với đánh giá lại.
/// </summary>
public sealed class AssetImprovementService(HakDbContext db, AssetService assets, AuditService audit, IClock clock)
{
    public async Task<ImprovementPreview> PreviewAsync(SessionContext ctx, Guid assetId, ImprovementInput input)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        return (await BuildAsync(ctx, assetId, input)).View;
    }

    public async Task<AssetImprovement> CreateAsync(SessionContext ctx, Guid assetId, ImprovementInput input, string? expectedFingerprint)
    {
        ctx.Require(Permissions.AssetManage);
        return await db.InTransactionAsync(async () =>
        {
            var (view, row) = await BuildAsync(ctx, assetId, input);
            if (view.Problems.Count > 0 || row is null) throw new DomainException(ErrorCodes.AssetCostMismatch, view.Problems.Count > 0 ? view.Problems[0] : "Chưa có số tiền nâng cấp.");
            if (expectedFingerprint is not null && expectedFingerprint != view.Fingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số liệu đã khác bảng xem trước; xem trước lại rồi mới ghi.");
            (row.Description, row.DocumentNo, row.RepairId, row.CreatedAt, row.CreatedBy) = (input.Description.Trim(), string.IsNullOrWhiteSpace(input.DocumentNo) ? null : input.DocumentNo.Trim(), input.RepairId, clock.UtcNow, ctx.UserId);
            db.AssetImprovements.Add(row);
            foreach (var s in input.Sources) db.AssetImprovementSources.Add(new() { Id = Ids.New(), CompanyId = ctx.CompanyId, ImprovementId = row.Id, JournalLineId = s.JournalLineId, Amount = s.Amount });
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.improve", "asset", assetId.ToString(), new { view.AssetCode, row.Date, view.Amount, row.OldCost, row.NewCost, row.ScheduleStart, row.RemainingMonths, row.RemainingUnits });
            await db.SaveChangesAsync();
            return row;
        });
    }

    /// <summary>Hủy lần nâng cấp gần nhất khi chưa khấu hao theo giá trị mới. Bút toán nguồn giữ nguyên trong sổ cái và lại chờ gán vào thẻ.</summary>
    public async Task VoidAsync(SessionContext ctx, Guid improvementId, string? reason)
    {
        ctx.Require(Permissions.AssetManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi lý do hủy lần nâng cấp.");
        await db.InTransactionAsync(async () =>
        {
            var row = await db.AssetImprovements.FirstOrDefaultAsync(x => x.Id == improvementId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Lần nâng cấp không tồn tại.");
            if (row.VoidedAt is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, "Lần nâng cấp này đã hủy.");
            var a = await db.LongTermAssets.AsNoTracking().FirstAsync(x => x.Id == row.AssetId);
            if (a.Status != AssetStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Tài sản {a.Code} đã ghi giảm theo giá trị mới; hủy ghi giảm trước.");
            if (await db.DepreciationRuns.Where(r => r.CompanyId == ctx.CompanyId && r.Status == DepreciationRunStatus.Active && r.PeriodEnd >= row.ScheduleStart).OrderByDescending(r => r.PeriodEnd).Select(r => (DateOnly?)r.PeriodEnd).FirstOrDefaultAsync() is { } ran)
                throw new DomainException(ErrorCodes.PeriodDepreciated, $"Đã chạy khấu hao theo giá trị mới đến {ran.Vn()}; hủy các lần chạy từ kỳ {row.ScheduleStart:MM/yyyy} trước.");
            if ((await AssetService.HistoryAsync(db, ctx.CompanyId))[a.Id].Changes[^1].Id != row.Id) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Tài sản {a.Code} đã đánh giá lại hoặc nâng cấp lần sau; hủy lần sau trước.");
            if (await (from r in db.AssetRevaluations join v in db.Vouchers on r.VoucherId equals v.Id where r.AssetId == a.Id && (v.Status == VoucherStatus.Draft || v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved) select v.Number).FirstOrDefaultAsync() is { } waiting)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ đánh giá lại {waiting} đang tính trên nguyên giá sau nâng cấp; hủy chứng từ đó trước.");
            (row.VoidedAt, row.VoidedBy, row.VoidReason) = (clock.UtcNow, ctx.UserId, reason.Trim());
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.improve_void", "asset", a.Id.ToString(), new { a.Code, row.Date, amount = row.CostChange, reason });
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<ImprovementView>> ListAsync(SessionContext ctx, Guid? assetId = null)
    {
        ctx.Require(Permissions.ReportView);
        var rows = await db.AssetImprovements.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && (assetId == null || x.AssetId == assetId)).ToListAsync();
        if (rows.Count == 0) return [];
        var codes = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id, a => a.Code);
        var repairs = await db.AssetRepairs.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId).ToDictionaryAsync(r => r.Id, r => r.Number);
        var sources = (await (from s in db.AssetImprovementSources join l in db.JournalLines on s.JournalLineId equals l.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id join acc in db.Accounts on l.AccountId equals acc.Id
                              where s.CompanyId == ctx.CompanyId select new { s.ImprovementId, Row = new AssetSourceRow(l.Id, e.VoucherNumber, l.PostingDate, acc.Code, l.Amount, s.Amount) }).AsNoTracking().ToListAsync()).ToLookup(x => x.ImprovementId, x => x.Row);
        return rows.OrderByDescending(r => r.Date).ThenByDescending(r => r.CreatedAt).Select(r => new ImprovementView(r.Id, r.AssetId, codes[r.AssetId], r.Date, r.Description, r.DocumentNo, r.RepairId,
            r.RepairId is { } id ? repairs.GetValueOrDefault(id) : null, r.CostChange, r.OldCost, r.NewCost, r.ScheduleStart, r.RemainingMonths, r.RemainingUnits, r.ScheduleEnd, sources[r.Id].ToList(), r.VoidedAt, r.VoidReason)).ToList();
    }

    private async Task<(ImprovementPreview View, AssetImprovement? Row)> BuildAsync(SessionContext ctx, Guid assetId, ImprovementInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Description) || input.Description.Trim().Length > 400) throw new DomainException(ErrorCodes.ValidationFailed, "Ghi nội dung nâng cấp, tối đa 400 ký tự.");
        if (input.DocumentNo?.Trim().Length > 50) throw new DomainException(ErrorCodes.ValidationFailed, "Số biên bản tối đa 50 ký tự.");
        if (input.Sources is not { Count: > 0 }) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ít nhất một dòng bút toán ghi tăng nguyên giá.");
        if (input.Sources.Select(s => s.JournalLineId).Distinct().Count() != input.Sources.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi dòng bút toán chỉ chọn một lần.");
        if (input.Sources.Any(s => s.Amount <= 0 || !MoneyMath.HasAtMostDecimals(s.Amount, MoneyMath.StorageScale))) throw new DomainException(ErrorCodes.ValidationFailed, "Số tiền nâng cấp phải lớn hơn 0.");
        var a = await db.LongTermAssets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == assetId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Thẻ tài sản không tồn tại.");
        if (a.Class != AssetClass.FixedAsset) throw new DomainException(ErrorCodes.ValidationFailed, "Nâng cấp tăng nguyên giá chỉ áp dụng cho tài sản cố định.");
        if (input.RepairId is { } rid)
        {
            var repair = await db.AssetRepairs.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rid && r.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu sửa chữa không tồn tại.");
            if (repair.AssetId != a.Id || repair.Status is RepairStatus.Cancelled or RepairStatus.Rejected) throw new DomainException(ErrorCodes.ValidationFailed, $"Phiếu {repair.Number} đã hủy, bị từ chối hoặc thuộc tài sản khác.");
        }
        var ids = input.Sources.Select(s => s.JournalLineId).ToList();
        var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                           where ids.Contains(l.Id) && l.CompanyId == ctx.CompanyId
                           select new { l.Id, l.AccountId, l.Side, l.Amount, l.PostingDate, v.Number, v.Status, v.SourceSystem, v.ReversesVoucherId }).AsNoTracking().ToDictionaryAsync(l => l.Id);
        var used = await AssetService.CapitalizedAsync(db, ids);
        var landed = await LandedCostService.AllocatedAsync(db, ids);
        var problems = new List<string>();
        foreach (var s in input.Sources)
        {
            if (!lines.TryGetValue(s.JournalLineId, out var l)) throw new DomainException(ErrorCodes.NotFound, "Dòng bút toán nâng cấp không tồn tại.");
            if (l.Status != VoucherStatus.Posted || l.ReversesVoucherId is not null) problems.Add($"Chứng từ {l.Number} chưa ghi sổ, đã đảo hoặc là bút toán đảo.");
            else if (l.AccountId != a.AssetAccountId || l.Side != Side.Debit) problems.Add($"Dòng của chứng từ {l.Number} không phải phát sinh Nợ tài khoản nguyên giá của thẻ {a.Code}.");
            else if (l.SourceSystem == AssetRevaluationService.Source) problems.Add($"Chứng từ {l.Number} là đánh giá lại tài sản, không dùng làm nguồn nâng cấp.");
            else if (l.PostingDate > input.Date) problems.Add($"Ngày nâng cấp {input.Date.Vn()} trước ngày ghi sổ {l.PostingDate.Vn()} của chứng từ {l.Number}.");
            var taken = used.GetValueOrDefault(l.Id) + landed.GetValueOrDefault(l.Id);
            if (taken + s.Amount > l.Amount) problems.Add($"Dòng của chứng từ {l.Number}: {l.Amount.Vn()}, đã gán cho tài sản khác hoặc giá hàng {taken.Vn()}, không đủ để gán thêm {s.Amount.Vn()}.");
        }
        var amount = input.Sources.Sum(s => s.Amount);
        var plan = await assets.PlanRevaluationAsync(ctx.CompanyId, input.Date, [new RevaluationTarget(a.Id, 0, 0, amount, null, input.Remaining)], null, improvement: true);
        problems.AddRange(plan.Problems);
        var row = plan.Items.FirstOrDefault()?.Row as AssetImprovement;
        var print = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { a.Id, input.Date, input.RepairId, input.Sources, row?.OldCost, row?.OldWear, row?.NewCost, row?.ScheduleStart, row?.RemainingMonths, row?.RemainingUnits, row?.ScheduleEnd, row?.DecliningFactor })))[..32];
        return (new(a.Id, a.Code, amount, row?.OldCost ?? 0, row?.NewCost ?? 0, row?.OldWear ?? 0, row?.ScheduleStart, row?.RemainingMonths, row?.RemainingUnits, row?.ScheduleEnd, problems, plan.Notes, print), row);
    }
}
