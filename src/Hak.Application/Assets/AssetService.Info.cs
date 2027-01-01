using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

/// <summary>Cách sửa thông tin thẻ đã ghi tăng: thay đổi thực tế từ <see cref="EffectiveFrom"/>, hoặc sửa nhầm (<see cref="Correction"/>, bỏ trống ngày = từ đầu).</summary>
public sealed record AllocationChange(DateOnly? EffectiveFrom = null, bool Correction = false, string? Reason = null, long? RowVersion = null);

/// <summary>EffectiveFrom trống = từ đầu. Baseline: giá trị trên thẻ trước lần sửa đầu tiên được ghi phiên bản.</summary>
public sealed record AllocationHistoryRow(int Sequence, DateOnly? EffectiveFrom, AllocationKind? Kind, decimal? Quantity, string? QuantityUnit, string? ContractRef, Guid? SupplierId, Guid? ParentAssetId, Guid? SourceRepairId,
    bool IsBaseline, bool IsCorrection, string? Reason, DateTime CreatedAt, string? ApprovedBy);

/// <summary>Thẻ mà số liệu thông tin quản lý ở các ngày cũ chưa đủ bằng chứng, cần người phụ trách đối chiếu.</summary>
public sealed record AssetInfoReviewRow(Guid AssetId, string Code, string Name, AllocationKind? Kind, IReadOnlyList<string> Issues);

public sealed partial class AssetService
{
    internal sealed record CardInfo(AllocationKind? AllocationKind, decimal? Quantity, string? QuantityUnit, string? ContractRef, Guid? SupplierId, Guid? ParentAssetId, Guid? SourceRepairId)
    {
        public static CardInfo Of(LongTermAsset a) => new(a.AllocationKind, a.Quantity, a.QuantityUnit, a.ContractRef, a.SupplierId, a.ParentAssetId, a.SourceRepairId);
        public static CardInfo Of(AssetInfoVersion v) => new(v.AllocationKind, v.Quantity, v.QuantityUnit, v.ContractRef, v.SupplierId, v.ParentAssetId, v.SourceRepairId);
        public void CopyTo(LongTermAsset a) => (a.AllocationKind, a.Quantity, a.QuantityUnit, a.ContractRef, a.SupplierId, a.ParentAssetId, a.SourceRepairId) = (AllocationKind, Quantity, QuantityUnit, ContractRef, SupplierId, ParentAssetId, SourceRepairId);
    }

    /// <summary>Tra thông tin thẻ tại một ngày. Thẻ chưa từng sửa dùng giá trị trên thẻ.</summary>
    internal sealed class InfoBook(ILookup<Guid, AssetInfoVersion> versions)
    {
        public CardInfo At(LongTermAsset a, DateOnly date)
            => versions[a.Id].Where(v => v.EffectiveFrom <= date).OrderBy(v => v.EffectiveFrom).ThenBy(v => v.Sequence).LastOrDefault() is { } v ? CardInfo.Of(v) : CardInfo.Of(a);

        /// <summary>Gán vào bản đọc (không theo dõi) để dựng sổ tại ngày.</summary>
        public LongTermAsset Apply(LongTermAsset a, DateOnly date) { At(a, date).CopyTo(a); return a; }
    }

    internal static async Task<InfoBook> InfoAsync(HakDbContext db, Guid companyId)
        => new((await db.AssetInfoVersions.AsNoTracking().Where(v => v.CompanyId == companyId).ToListAsync()).ToLookup(v => v.AssetId));

    /// <summary>
    /// Phân loại và thông tin quản lý của thẻ CCDC / chi phí trả trước, không đổi số phân bổ. Thẻ nháp sửa trực tiếp. Thẻ đã ghi tăng hoặc ghi giảm: cần quyền duyệt,
    /// lý do, phiên bản đang xem và ngày hiệu lực (hoặc đánh dấu sửa nhầm); giá trị cũ giữ thành phiên bản nên sổ ở các ngày trước không đổi. Không sửa vào kỳ đã khóa.
    /// </summary>
    public async Task<LongTermAsset> SetAllocationInfoAsync(SessionContext ctx, Guid assetId, AllocationInfo info, AllocationChange? change = null)
    {
        ctx.Require(Permissions.AssetManage);
        return await db.InTransactionAsync(async () =>
        {
            var asset = await LoadAsync(ctx, assetId, tracking: true);
            if (asset.Status == AssetStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Thẻ {asset.Code} đã hủy.");
            var old = CardInfo.Of(asset);
            if (asset.Status == AssetStatus.Draft)
            {
                RowVersionCheck.Require(change?.RowVersion, asset.RowVersion, $"Thẻ {asset.Code}");
                await ApplyAllocationInfoAsync(ctx, asset, info);
                await CheckKindLinksAsync(ctx, asset, old.AllocationKind);
                asset.RowVersion++;
                await audit.AppendAsync(ctx.CompanyId, ctx, "asset.allocation_info", "asset", asset.Id.ToString(), new { asset.Code, old, info }, asset.RowVersion);
                await db.SaveChangesAsync();
                return asset;
            }

            ctx.Require(Permissions.VoucherApprove);
            var reason = change?.Reason?.Trim();
            if (string.IsNullOrEmpty(reason)) throw new DomainException(ErrorCodes.ReasonRequired, $"Thẻ {asset.Code} đã ghi tăng: ghi lý do sửa thông tin thẻ.");
            if (reason.Length > 500) throw new DomainException(ErrorCodes.ValidationFailed, "Lý do tối đa 500 ký tự.");
            if (change!.RowVersion is not { } seen) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Thiếu phiên bản thẻ {asset.Code} đang xem; tải lại rồi sửa.");
            RowVersionCheck.Require(seen, asset.RowVersion, $"Thẻ {asset.Code}");
            var effective = change.EffectiveFrom ?? (change.Correction ? DateOnly.MinValue
                : throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ngày hiệu lực của thay đổi, hoặc đánh dấu sửa nhầm từ đầu."));
            if (effective != DateOnly.MinValue)
            {
                if (effective < asset.InServiceDate) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày hiệu lực không được trước ngày đưa vào sử dụng {asset.InServiceDate.Vn()}.");
                if (effective > clock.Today()) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày hiệu lực không được sau hôm nay.");
                if (asset.DisposalDate is { } gone && effective > gone) throw new DomainException(ErrorCodes.ValidationFailed, $"Thẻ đã ghi giảm ngày {gone.Vn()}; ngày hiệu lực không được sau ngày đó.");
            }
            var from = effective == DateOnly.MinValue ? asset.InServiceDate : effective;
            if (await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.Status == PeriodStatus.Locked && p.EndDate >= from).OrderByDescending(p => p.EndDate).FirstOrDefaultAsync() is { } locked)
                throw new DomainException(ErrorCodes.PeriodLocked, $"Kỳ {locked.StartDate:MM/yyyy} đã khóa sổ: sửa từ {from.Vn()} sẽ đổi số liệu của kỳ đã chốt. Chọn ngày hiệu lực sau kỳ khóa hoặc mở khóa kỳ theo quy trình.");

            var versions = await db.AssetInfoVersions.Where(v => v.AssetId == asset.Id).OrderBy(v => v.Sequence).ToListAsync();
            if (!change.Correction && versions.Any(v => v.EffectiveFrom > effective))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Đã có thay đổi hiệu lực từ {versions.Max(v => v.EffectiveFrom).Vn()}; thay đổi mới không được trước ngày đó (nếu là nhập nhầm, đánh dấu sửa nhầm).");
            var book = new InfoBook(versions.ToLookup(v => v.AssetId));
            var before = book.At(asset, effective == DateOnly.MinValue ? asset.InServiceDate : effective);

            await ApplyAllocationInfoAsync(ctx, asset, info);   // kiểm tra hợp lệ như khi lập thẻ
            var now = CardInfo.Of(asset);
            if (now == before) throw new DomainException(ErrorCodes.ValidationFailed, "Thông tin không thay đổi.");
            await CheckKindLinksAsync(ctx, asset, before.AllocationKind);

            var sequence = versions.Count == 0 ? 0 : versions[^1].Sequence;
            AssetInfoVersion Version(CardInfo i, DateOnly at, string? why, bool baseline, bool correction) => new()
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, AssetId = asset.Id, Sequence = ++sequence, EffectiveFrom = at,
                AllocationKind = i.AllocationKind, Quantity = i.Quantity, QuantityUnit = i.QuantityUnit, ContractRef = i.ContractRef, SupplierId = i.SupplierId, ParentAssetId = i.ParentAssetId, SourceRepairId = i.SourceRepairId,
                IsBaseline = baseline, IsCorrection = correction, Reason = why, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            var added = new List<AssetInfoVersion>();
            if (versions.Count == 0) added.Add(Version(old, DateOnly.MinValue, null, true, false));
            added.Add(Version(now, effective, reason, false, change.Correction));
            db.AssetInfoVersions.AddRange(added);

            // Trên thẻ luôn là giá trị đang hiện hành: sửa nhầm quá khứ không đè lên thay đổi hiệu lực sau đó.
            new InfoBook(versions.Concat(added).ToLookup(v => v.AssetId)).At(asset, DateOnly.MaxValue).CopyTo(asset);
            asset.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.allocation_info", "asset", asset.Id.ToString(),
                new { asset.Code, old = before, now, effectiveFrom = effective == DateOnly.MinValue ? (DateOnly?)null : effective, change.Correction, reason }, asset.RowVersion);
            await db.SaveChangesAsync();
            return asset;
        });
    }

    /// <summary>Đổi loại CCDC / trả trước không được làm nhóm danh mục hoặc đơn bảo hiểm đang gắn thẻ trở nên sai loại.</summary>
    private async Task CheckKindLinksAsync(SessionContext ctx, LongTermAsset asset, AllocationKind? previous)
    {
        if (asset.AllocationKind == previous) return;
        var groups = await (from m in db.CatalogGroupMembers join g in db.CatalogGroups on m.GroupId equals g.Id where g.CompanyId == ctx.CompanyId && g.Domain == GroupDomain.Asset && m.EntityId == asset.Id && g.AssetKind != null select new { g.Code, g.AssetKind }).AsNoTracking().ToListAsync();
        var wrong = groups.Where(g => !Setup.GroupService.Fits(g.AssetKind!.Value, asset.Class, asset.AllocationKind)).Select(g => g.Code).OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (wrong.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Thẻ {asset.Code} đang ở nhóm {string.Join(", ", wrong)} chỉ nhận loại cũ; bỏ thẻ khỏi nhóm trước khi đổi loại.");
        if (asset.AllocationKind != AllocationKind.Prepaid && await db.AssetInsurancePolicies.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.PrepaidAssetId == asset.Id && p.Status == InsurancePolicyStatus.Active).Select(p => p.PolicyNo).FirstOrDefaultAsync() is { } policy)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Thẻ {asset.Code} là thẻ phí của đơn bảo hiểm {policy}; gỡ liên kết trên đơn trước khi đổi loại.");
    }

    public async Task<IReadOnlyList<AllocationHistoryRow>> AllocationHistoryAsync(SessionContext ctx, Guid assetId)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        await LoadAsync(ctx, assetId, tracking: false);
        var rows = await db.AssetInfoVersions.AsNoTracking().Where(v => v.AssetId == assetId && v.CompanyId == ctx.CompanyId).OrderByDescending(v => v.Sequence).ToListAsync();
        var ids = rows.Select(v => v.CreatedBy).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.UserName);
        return rows.Select(v => new AllocationHistoryRow(v.Sequence, v.EffectiveFrom == DateOnly.MinValue ? null : v.EffectiveFrom, v.AllocationKind, v.Quantity, v.QuantityUnit, v.ContractRef, v.SupplierId, v.ParentAssetId, v.SourceRepairId,
            v.IsBaseline, v.IsCorrection, v.Reason, v.CreatedAt, v.IsBaseline ? null : users.GetValueOrDefault(v.CreatedBy))).ToList();
    }

    /// <summary>
    /// Danh sách cần xác minh: thẻ chưa phân loại, và thẻ đã sửa thông tin sau ghi tăng trước khi có phiên bản (sổ các ngày cũ đang lấy giá trị sau khi sửa).
    /// Phần mềm không tự suy giá trị cũ; người phụ trách đối chiếu bản sổ đã in rồi ghi "sửa nhầm" hoặc thay đổi có ngày hiệu lực.
    /// </summary>
    public async Task<IReadOnlyList<AssetInfoReviewRow>> InfoReviewAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        var cards = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.Class == AssetClass.Tool && (a.Status == AssetStatus.Active || a.Status == AssetStatus.Disposed)).ToListAsync();
        var events = await db.AuditLogs.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.EntityType == "asset" && (x.Action == "asset.activate" || x.Action == "asset.allocation_info"))
            .Select(x => new { x.EntityId, x.Action, x.Seq, x.At }).ToListAsync();
        var firstVersion = (await db.AssetInfoVersions.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId && !v.IsBaseline).Select(v => new { v.AssetId, v.CreatedAt }).ToListAsync())
            .GroupBy(v => v.AssetId).ToDictionary(g => g.Key, g => g.Min(v => v.CreatedAt));
        var byCard = events.ToLookup(e => e.EntityId);
        var rows = new List<AssetInfoReviewRow>();
        foreach (var a in cards.OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            var issues = new List<string>();
            if (a.AllocationKind is null) issues.Add("Chưa phân loại CCDC hay chi phí trả trước.");
            var activated = byCard[a.Id.ToString()].Where(e => e.Action == "asset.activate").Select(e => (long?)e.Seq).Min();
            var unversioned = byCard[a.Id.ToString()].Where(e => e.Action == "asset.allocation_info" && activated is { } s && e.Seq > s && (!firstVersion.TryGetValue(a.Id, out var at) || e.At < at)).ToList();
            if (unversioned.Count > 0) issues.Add($"Đã sửa thông tin {unversioned.Count} lần sau ghi tăng khi chưa lưu phiên bản (lần cuối {DateOnly.FromDateTime(unversioned.Max(e => e.At)).Vn()}); sổ các ngày cũ đang lấy giá trị sau khi sửa.");
            if (issues.Count > 0) rows.Add(new AssetInfoReviewRow(a.Id, a.Code, a.Name, a.AllocationKind, issues));
        }
        return rows;
    }

    internal static string GroupName(AssetClass cls, AllocationKind? kind) => cls == AssetClass.FixedAsset ? "TSCĐ"
        : kind switch { AllocationKind.Tool => "CCDC", AllocationKind.Prepaid => "Chi phí trả trước", _ => "Chưa phân loại" };

    private static string UnallocatedName(IReadOnlyList<AllocationKind?> kinds)
        => kinds.All(k => k == AllocationKind.Tool) ? "Giá trị CCDC còn lại" : kinds.All(k => k == AllocationKind.Prepaid) ? "Chi phí trả trước còn lại" : "Giá trị chưa phân bổ";
}
