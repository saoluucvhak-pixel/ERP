using System.Security.Cryptography;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Security;

public sealed record TwoFactorInfo(bool Enabled, bool Required, int RecoveryLeft);
public sealed record TwoFactorSetup(string Secret, string Uri);

/// <summary>
/// Mã xác thực lần hai khi đăng nhập. Khóa của từng người mã hóa bằng khóa chủ; mã dự phòng chỉ lưu mã băm và mỗi mã dùng một lần.
/// Mỗi mã 6 số cũng chỉ dùng một lần: người nhìn trộm được mã vừa gõ không dùng lại được.
/// </summary>
public sealed class TwoFactorService(HakDbContext db, AuditService audit, IClock clock, HakRuntimeOptions options, MasterKey? key = null)
{
    public const string Issuer = "ERP";
    private const int RecoveryCodes = 10;
    private readonly MasterKey key = key ?? MasterKey.None;

    public async Task<TwoFactorInfo> InfoAsync(Guid userId)
    {
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == userId);
        return new(u.TotpEnabledAt is not null, await RequiredAsync(db), Hashes(u).Length);
    }

    /// <summary>Quản trị bắt mọi người dùng mã xác thực lần hai (bắt buộc khi mở ra internet).</summary>
    public static Task<bool> RequiredAsync(HakDbContext db) => db.AccessModes.AsNoTracking().AnyAsync(m => m.RequireTotp && !m.Direct);

    /// <summary>Tạo khóa mới, chưa có hiệu lực cho đến khi người dùng nhập đúng một mã.</summary>
    public async Task<TwoFactorSetup> BeginAsync(Guid userId, string password, string? source)
    {
        await RequirePasswordAsync(userId, password, source);
        var secret = Totp.NewSecret();
        var name = await db.InTransactionAsync(async () =>
        {
            var u = await db.Users.FirstAsync(x => x.Id == userId);
            if (u.TotpEnabledAt is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, "Tài khoản đã bật mã xác thực. Muốn đổi điện thoại thì tắt rồi bật lại.");
            u.TotpSecret = key.Protect(secret);
            u.RowVersion++;
            await db.SaveChangesAsync();
            return u.UserName;
        });
        return new(secret, $"otpauth://totp/{Issuer}:{Uri.EscapeDataString(name)}?secret={secret}&issuer={Issuer}");
    }

    /// <summary>Bật sau khi nhập đúng mã; trả mã dự phòng đúng một lần. Các phiên khác đóng vì chúng chưa qua lớp thứ hai.</summary>
    public async Task<IReadOnlyList<string>> ConfirmAsync(Guid userId, Guid sessionId, string code)
    {
        var recovery = Enumerable.Range(0, RecoveryCodes).Select(_ => Totp.ToBase32(RandomNumberGenerator.GetBytes(10))[..12]).ToList();
        await db.InTransactionAsync(async () =>
        {
            var u = await db.Users.FirstAsync(x => x.Id == userId);
            if (u.TotpSecret is null || u.TotpEnabledAt is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, "Bấm Bật mã xác thực lại từ đầu.");
            if (Totp.Match(key.Reveal(u.TotpSecret), Clean(code), clock.UtcNow) is not { } step)
                throw new DomainException(ErrorCodes.TotpInvalid, "Mã chưa đúng. Kiểm tra giờ trên điện thoại đặt tự động, rồi nhập mã đang hiện.");
            (u.TotpEnabledAt, u.TotpLastStep, u.TotpRecovery) = (clock.UtcNow, step, string.Join(' ', recovery.Select(PasswordHasher.Sha256Hex)));
            u.RowVersion++;
            var closed = await CloseSessionsAsync(userId, sessionId);
            await audit.AppendAsync(Guid.Empty, null, "user.totp_enable", "user", userId.ToString(), new { closedSessions = closed }, userIdOverride: userId);
            await db.SaveChangesAsync();
        });
        return [.. recovery.Select(c => $"{c[..4]}-{c[4..8]}-{c[8..]}")];
    }

    /// <summary>Tắt mã rồi đóng mọi phiên khác của tài khoản; chỉ phiên vừa nhập mật khẩu và mã được giữ.</summary>
    public async Task DisableAsync(Guid userId, Guid sessionId, string password, string code, string? source)
    {
        if (await RequiredAsync(db)) throw new DomainException(ErrorCodes.Forbidden, "Hệ thống đang bắt buộc mã xác thực nên không tắt được. Đổi điện thoại thì nhờ quản trị đặt lại mã xác thực.");
        var user = await RequirePasswordAsync(userId, password, source);
        if (user.TotpEnabledAt is null) return;
        if (!await AcceptAsync(user, code, source)) throw Wrong();
        await ClearAsync(userId, userId, "user.totp_disable", keep: sessionId);
    }

    /// <summary>Quản trị gỡ mã của người mất điện thoại và mất mã dự phòng; phiên đang mở đóng, đang bắt buộc thì lần sau phải bật lại.</summary>
    public async Task ResetAsync(Guid adminId, Guid userId)
    {
        SessionContext.MarkSystemAdmin();
        if (!await db.Users.AnyAsync(u => u.Id == adminId && u.IsActive && u.IsSystemAdmin)) throw new DomainException(ErrorCodes.Forbidden, "Chỉ quản trị hệ thống được đặt lại mã xác thực.");
        if (adminId == userId) throw new DomainException(ErrorCodes.ValidationFailed, "Mã của chính mình thì tắt ở phần Mã xác thực lần hai, có nhập mật khẩu và mã.");
        await ClearAsync(adminId, userId, "user.totp_reset", keep: null);
    }

    public async Task RequireForAllAsync(Guid adminId, bool required)
    {
        SessionContext.MarkSystemAdmin();
        var admin = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == adminId && u.IsActive && u.IsSystemAdmin) ?? throw new DomainException(ErrorCodes.Forbidden, "Chỉ quản trị hệ thống được đổi yêu cầu này.");
        if (required && admin.TotpEnabledAt is null) throw new DomainException(ErrorCodes.ValidationFailed, "Bật mã xác thực cho tài khoản của mình trước, để chắc chắn mình vẫn vào được.");
        await db.InTransactionAsync(async () =>
        {
            var state = await db.AccessModes.FirstOrDefaultAsync();
            if (state?.Direct == true) throw new DomainException(ErrorCodes.ValidationFailed, "Đang mở trực tiếp không cần mật khẩu. Bật đăng nhập trước.");
            if (state is null) db.AccessModes.Add(state = new AccessModeState());
            if (state.RequireTotp == required) return;
            (state.RequireTotp, state.UpdatedAt) = (required, clock.UtcNow);
            await audit.AppendAsync(Guid.Empty, null, "access_mode.require_totp", "access_mode", "1", new { required }, userIdOverride: adminId);
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Kiểm mã lúc đăng nhập (mã 6 số hoặc mã dự phòng). Sai thì tính như một lần nhập sai mật khẩu.</summary>
    public async Task<bool> AcceptAsync(User user, string code, string? source)
    {
        source = LoginThrottling.NormalizeSource(source);
        var given = Clean(code);
        return await db.InTransactionAsync(async () =>
        {
            var u = await db.Users.FirstAsync(x => x.Id == user.Id);
            await db.Entry(u).ReloadAsync();   // hai yêu cầu cùng mã: yêu cầu sau phải thấy mã đã dùng
            if (u.TotpEnabledAt is null) return true;
            var hash = PasswordHasher.Sha256Hex(given);
            if (Totp.Match(key.Reveal(u.TotpSecret!), given, clock.UtcNow) is { } step && step > u.TotpLastStep) u.TotpLastStep = step;
            else if (Hashes(u) is var left && left.Contains(hash))
            {
                u.TotpRecovery = string.Join(' ', left.Where(h => h != hash));
                await audit.AppendAsync(Guid.Empty, null, "user.totp_recovery_used", "user", u.Id.ToString(), new { source, left = left.Length - 1 }, userIdOverride: u.Id);
            }
            else
            {
                await LoginThrottling.RegisterFailureAsync(db, audit, options, clock.UtcNow, u.Id, source);
                await audit.AppendAsync(Guid.Empty, null, "auth.totp", "user", u.Id.ToString(), new { source }, result: "DENIED");
                await db.SaveChangesAsync();
                return false;
            }
            u.RowVersion++;
            await db.SaveChangesAsync();
            return true;
        });
    }

    public static DomainException Wrong() => new(ErrorCodes.TotpInvalid, "Mã xác thực không đúng hoặc đã dùng rồi. Đợi ứng dụng hiện mã mới rồi nhập lại; nhập sai nhiều lần sẽ tạm khóa.");

    /// <summary>Gỡ mã khỏi tài khoản đang được theo dõi; người gọi tự ghi nhật ký và lưu.</summary>
    internal static void Clear(User u) => (u.TotpSecret, u.TotpEnabledAt, u.TotpLastStep, u.TotpRecovery) = (null, null, 0, null);

    private async Task ClearAsync(Guid actor, Guid userId, string action, Guid? keep) => await db.InTransactionAsync(async () =>
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == userId) ?? throw new DomainException(ErrorCodes.NotFound, "Người dùng không tồn tại.");
        Clear(u);
        u.RowVersion++;
        var closed = await CloseSessionsAsync(userId, keep);
        await audit.AppendAsync(Guid.Empty, null, action, "user", userId.ToString(), new { closedSessions = closed }, userIdOverride: actor);
        await db.SaveChangesAsync();
    });

    private async Task<User> RequirePasswordAsync(Guid userId, string password, string? source)
    {
        source = LoginThrottling.NormalizeSource(source);
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId && x.IsActive) ?? throw new DomainException(ErrorCodes.Unauthenticated, "Tài khoản không hợp lệ.");
        if (await LoginThrottling.LockedUntilAsync(db, u, source, clock.UtcNow) is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Nhập sai nhiều lần nên đang tạm khóa. Thử lại sau.");
        if (password.Length <= AuthService.MaxPasswordLength && PasswordHasher.Verify(password, u.PasswordHash)) return u;
        await db.InTransactionAsync(async () =>
        {
            var hit = await LoginThrottling.RegisterFailureAsync(db, audit, options, clock.UtcNow, userId, source);
            if (hit) await CloseSessionsAsync(userId, null);
            await db.SaveChangesAsync();
        });
        throw new DomainException(ErrorCodes.ValidationFailed, "Mật khẩu không đúng.");
    }

    private Task<int> CloseSessionsAsync(Guid userId, Guid? except) => db.LoginSessions.Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != except)
        .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.UtcNow));

    private static string[] Hashes(User u) => (u.TotpRecovery ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
    private static string Clean(string? code) => new([.. LoginThrottling.Clip(code).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
}
