using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

public sealed record SuspensionInput(DateOnly FromDate, bool PauseDepreciation, string Reason, string? DocumentNo = null, DateOnly? ResumedDate = null);

/// <summary>Tạm dừng sử dụng TSCĐ. Mốc của lần dừng có ngừng trích không được lùi vào kỳ đã chạy khấu hao.</summary>
public sealed partial class AssetService
{
    public async Task<AssetSuspension> SuspendAsync(SessionContext ctx, Guid assetId, SuspensionInput input)
    {
        ctx.Require(Permissions.AssetManage);
        return await db.InTransactionAsync(async () =>
        {
            var a = await LoadAsync(ctx, assetId, tracking: true);
            if (a.Status != AssetStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chỉ tạm dừng tài sản đang sử dụng; {a.Code} chưa ghi tăng, đã ghi giảm hoặc đã hủy.");
            if (input.PauseDepreciation && a.Class != AssetClass.FixedAsset) throw new DomainException(ErrorCodes.ValidationFailed, "Ngừng trích chỉ áp dụng cho tài sản cố định.");
            var s = await AddSuspensionAsync(ctx, a, input);
            await MirrorAsync(a, s);
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.suspend", "asset", a.Id.ToString(), new { a.Code, s.FromDate, s.ResumedDate, s.PauseDepreciation, s.DocumentNo, s.Reason }, a.RowVersion);
            await db.SaveChangesAsync();
            return s;
        });
    }

    /// <summary>Ghi hoặc sửa ngày đưa lại vào sử dụng: ngày đầu tiên dùng lại, từ ngày đó khấu hao trích tiếp.</summary>
    public async Task<AssetSuspension> ResumeAsync(SessionContext ctx, Guid suspensionId, DateOnly date)
    {
        ctx.Require(Permissions.AssetManage);
        return await db.InTransactionAsync(async () =>
        {
            var (s, a) = await LoadSuspensionAsync(ctx, suspensionId);
            if (date <= s.FromDate) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày dùng lại phải sau ngày bắt đầu dừng {s.FromDate.Vn()}.");
            if (s.PauseDepreciation && await LastActiveRunAsync(ctx.CompanyId) is { } last && (date <= last.PeriodEnd || s.ResumedDate <= last.PeriodEnd))
                throw new DomainException(ErrorCodes.PeriodDepreciated, $"Đã chạy khấu hao đến {last.PeriodEnd.Vn()}; hủy các lần chạy đó trước khi ghi ngày dùng lại {date.Vn()}.");
            await RequireNoOverlapAsync(a, s.FromDate, date, s.Id);
            s.ResumedDate = date;
            await MirrorAsync(a, s);
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.resume", "asset", a.Id.ToString(), new { a.Code, s.FromDate, s.ResumedDate }, a.RowVersion);
            await db.SaveChangesAsync();
            return s;
        });
    }

    public async Task CancelSuspensionAsync(SessionContext ctx, Guid suspensionId, string? reason)
    {
        ctx.Require(Permissions.AssetManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi lý do hủy lần tạm dừng.");
        await db.InTransactionAsync(async () =>
        {
            var (s, a) = await LoadSuspensionAsync(ctx, suspensionId);
            if (s.PauseDepreciation && await LastActiveRunAsync(ctx.CompanyId) is { } last && s.FromDate <= last.PeriodEnd)
                throw new DomainException(ErrorCodes.PeriodDepreciated, $"Đã chạy khấu hao đến {last.PeriodEnd.Vn()} theo lần tạm dừng này; hủy các lần chạy đó trước.");
            (s.CancelledAt, s.CancelledBy, s.CancelReason) = (clock.UtcNow, ctx.UserId, reason.Trim());
            await MirrorAsync(a, s);
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.suspension_cancel", "asset", a.Id.ToString(), new { a.Code, s.FromDate, s.ResumedDate, s.PauseDepreciation, reason }, a.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    private async Task<AssetSuspension> AddSuspensionAsync(SessionContext ctx, LongTermAsset a, SuspensionInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi lý do tạm dừng.");
        if (input.Reason.Trim().Length > 250 || input.DocumentNo?.Trim().Length > 50) throw new DomainException(ErrorCodes.ValidationFailed, "Lý do tối đa 250 ký tự, số văn bản tối đa 50 ký tự.");
        if (input.ResumedDate <= input.FromDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày dùng lại phải sau ngày bắt đầu dừng.");
        if (input.FromDate < a.InServiceDate) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày dừng không được trước ngày đưa vào sử dụng {a.InServiceDate.Vn()}.");
        if (input.PauseDepreciation && await LastActiveRunAsync(a.CompanyId) is { } last && input.FromDate <= last.PeriodEnd)
            throw new DomainException(ErrorCodes.PeriodDepreciated, $"Đã chạy khấu hao đến {last.PeriodEnd.Vn()}; ngày ngừng trích phải sau ngày đó, hoặc hủy các lần chạy trước.");
        await RequireNoOverlapAsync(a, input.FromDate, input.ResumedDate, null);
        var s = new AssetSuspension
        {
            Id = Ids.New(), CompanyId = a.CompanyId, AssetId = a.Id, FromDate = input.FromDate, ResumedDate = input.ResumedDate, PauseDepreciation = input.PauseDepreciation,
            DocumentNo = string.IsNullOrWhiteSpace(input.DocumentNo) ? null : input.DocumentNo.Trim(), Reason = input.Reason.Trim(), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
        };
        db.AssetSuspensions.Add(s);
        return s;
    }

    private async Task RequireNoOverlapAsync(LongTermAsset a, DateOnly from, DateOnly? resumed, Guid? except)
    {
        // Đọc qua bộ theo dõi: lần vừa hủy trong cùng giao dịch chưa có trong cơ sở dữ liệu.
        var others = (await db.AssetSuspensions.Where(x => x.AssetId == a.Id).ToListAsync()).Where(x => x.CancelledAt is null && x.Id != except);
        if (others.FirstOrDefault(x => (resumed is null || x.FromDate < resumed) && (x.ResumedDate is null || from < x.ResumedDate)) is { } clash)
            throw new DomainException(ErrorCodes.ValidationFailed, $"{a.Code} đã có lần tạm dừng từ {clash.FromDate.Vn()}{(clash.ResumedDate is { } r ? $" đến trước {r.Vn()}" : ", chưa ghi ngày dùng lại")}; hai lần không được chồng nhau.");
    }

    private async Task<(AssetSuspension Row, LongTermAsset Asset)> LoadSuspensionAsync(SessionContext ctx, Guid id)
    {
        var s = await db.AssetSuspensions.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Lần tạm dừng không tồn tại.");
        if (s.CancelledAt is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, "Lần tạm dừng này đã hủy.");
        var a = await LoadAsync(ctx, s.AssetId, tracking: true);
        return a.Status == AssetStatus.Disposed ? throw new DomainException(ErrorCodes.InvalidStateTransition, $"Tài sản {a.Code} đã ghi giảm.") : (s, a);
    }

    /// <summary>Hai cột trên thẻ (dùng ở S23, bộ lọc) là bản sao của lần dừng chưa có ngày dùng lại.</summary>
    private async Task MirrorAsync(LongTermAsset a, AssetSuspension changed)
    {
        var open = (await db.AssetSuspensions.Where(x => x.AssetId == a.Id).ToListAsync()).Append(changed).FirstOrDefault(x => x.CancelledAt is null && x.ResumedDate is null);
        (a.SuspendedOn, a.SuspendReason) = (open?.FromDate, open?.Reason);
    }

    /// <summary>Ngày đình chỉ khai ở hồ sơ thẻ: ghi thành một lần tạm dừng vẫn trích khấu hao. Lần dừng có ngừng trích chỉ đổi ở chức năng tạm dừng.</summary>
    private async Task SyncSuspensionAsync(SessionContext ctx, LongTermAsset a, DateOnly? on, string? reason)
    {
        if (on == a.SuspendedOn && reason == a.SuspendReason) return;
        var open = await db.AssetSuspensions.FirstOrDefaultAsync(x => x.AssetId == a.Id && x.CancelledAt == null && x.ResumedDate == null);
        if (open is { PauseDepreciation: true }) throw new DomainException(ErrorCodes.InvalidStateTransition, $"{a.Code} đang tạm dừng và ngừng trích từ {open.FromDate.Vn()}; ghi ngày dùng lại hoặc hủy lần tạm dừng đó ở mục Tạm dừng, không sửa ở đây.");
        if (open is not null) (open.CancelledAt, open.CancelledBy, open.CancelReason) = (clock.UtcNow, ctx.UserId, "Sửa ở hồ sơ thẻ");
        if (on is { } from) await AddSuspensionAsync(ctx, a, new(from, false, reason ?? "Đình chỉ sử dụng"));
        (a.SuspendedOn, a.SuspendReason) = (on, reason);
    }
}
