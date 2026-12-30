using System.Security.Cryptography;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Setup;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Security;

/// <param name="Blockers">Việc phải xử lý trước khi tắt đăng nhập; rỗng = tắt được.</param>
public sealed record AccessModeInfo(bool Direct, bool Solo, bool OwnerHasPassword, string? OwnerUserName, IReadOnlyList<string> Blockers);

/// <summary>
/// Hai cách dùng ERP: mở trực tiếp (một người, một máy) hoặc đăng nhập bằng tài khoản. Chế độ do máy chủ giữ, không phải lựa chọn của trình duyệt; API vẫn kiểm phiên và
/// quyền như nhau ở cả hai cách. Đổi chế độ là một giao dịch: đổi dòng trạng thái, đóng phiên cũ và ghi nhật ký cùng lúc; tài khoản, quyền và dữ liệu nghiệp vụ giữ nguyên.
/// </summary>
public sealed class AccessModeService(HakDbContext db, AuditService audit, IClock clock, HakRuntimeOptions options, SetupService setup, DirectAccess direct)
{
    public const string OwnerRoleCode = "OWNER";
    private const string DirectDenied = "Chưa mở trực tiếp được. Hãy mở ERP bằng biểu tượng trên đúng máy và đúng tài khoản Windows đã khởi tạo, hoặc đăng nhập.";

    public async Task<bool> IsDirectAsync() => await db.AccessModes.AsNoTracking().AnyAsync(m => m.Direct);

    /// <summary>Cài mới, chọn "Mở trực tiếp": tạo chủ sở hữu cục bộ (không có mật khẩu dùng được) và phiên đầu tiên. Từ chối khi đã có người dùng.</summary>
    public async Task<LoginResult> InitializeDirectAsync(string? ticket, string fullName, string? device)
    {
        RequireAvailable();
        if (string.IsNullOrWhiteSpace(fullName)) throw new DomainException(ErrorCodes.ValidationFailed, "Nhập tên người dùng để ghi vào nhật ký.");
        if (!direct.Consume(ticket, clock.UtcNow)) throw new DomainException(ErrorCodes.Unauthenticated, DirectDenied);
        var hash = DirectAccess.HashOf(direct.Key()!);
        return await db.InTransactionAsync(async () =>
        {
            var owner = await setup.BootstrapAdminAsync("chusohuu", fullName.Trim(), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            db.AccessModes.Add(new AccessModeState { Direct = true, Solo = true, OwnerUserId = owner.Id, DirectKeyHash = hash, UpdatedAt = clock.UtcNow });
            await audit.AppendAsync(Guid.Empty, null, "access_mode.direct", "access_mode", "1", new { first = true, machine = Environment.MachineName }, userIdOverride: owner.Id);
            return await OpenAsync(owner, device);
        });
    }

    /// <summary>Mở trực tiếp ở các lần sau: đổi vé một lần lấy phiên của chủ sở hữu.</summary>
    public async Task<LoginResult> OpenDirectAsync(string? ticket, string? device)
    {
        RequireAvailable();
        var state = await db.AccessModes.AsNoTracking().FirstOrDefaultAsync(m => m.Direct);
        var key = direct.Key();
        if (state?.OwnerUserId is null || key is null || state.DirectKeyHash != DirectAccess.HashOf(key) || !direct.Consume(ticket, clock.UtcNow))
            throw new DomainException(ErrorCodes.Unauthenticated, DirectDenied);
        return await db.InTransactionAsync(async () =>
        {
            // Đọc lại trong giao dịch: chế độ có thể vừa bị đổi.
            var owner = await db.Users.FirstOrDefaultAsync(u => u.Id == state.OwnerUserId && u.IsActive);
            if (owner is null || !await db.AccessModes.AnyAsync(m => m.Direct && m.OwnerUserId == owner.Id && m.DirectKeyHash == state.DirectKeyHash))
                throw new DomainException(ErrorCodes.Unauthenticated, DirectDenied);
            return await OpenAsync(owner, device);
        });
    }

    /// <summary>Đánh dấu cài đặt mới chỉ có một người dùng (đăng nhập bằng tài khoản). Không cấp quyền gì.</summary>
    public async Task MarkSoloAsync(Guid adminId)
    {
        await db.InTransactionAsync(async () =>
        {
            if (await db.AccessModes.AnyAsync()) return;
            db.AccessModes.Add(new AccessModeState { Solo = true, OwnerUserId = adminId, OwnerHasPassword = true, UpdatedAt = clock.UtcNow });
            await db.SaveChangesAsync();
        });
    }

    public async Task<AccessModeInfo> InfoAsync(Guid adminId)
    {
        await RequireAdminAsync(adminId);
        var state = await db.AccessModes.AsNoTracking().FirstOrDefaultAsync();
        var owner = state?.OwnerUserId is { } id ? await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.UserName).FirstOrDefaultAsync() : null;
        return new AccessModeInfo(state?.Direct == true, state?.Solo == true, state?.OwnerHasPassword == true, owner, state?.Direct == true ? [] : await BlockersAsync(adminId));
    }

    /// <summary>Bật đăng nhập. Chủ sở hữu giữ nguyên mã người dùng và lịch sử; chỉ đặt tên đăng nhập và mật khẩu khi trước đó chưa có.</summary>
    public async Task EnableLoginAsync(Guid userId, string? userName, string? password)
    {
        await RequireAdminAsync(userId);
        await db.InTransactionAsync(async () =>
        {
            var state = await db.AccessModes.FirstOrDefaultAsync(m => m.Direct) ?? throw new DomainException(ErrorCodes.InvalidStateTransition, "ERP đang dùng tài khoản đăng nhập.");
            if (state.OwnerUserId != userId) throw new DomainException(ErrorCodes.Forbidden, "Chỉ chủ sở hữu bản mở trực tiếp được bật đăng nhập.");
            var owner = await db.Users.FirstAsync(u => u.Id == userId);
            if (!state.OwnerHasPassword)
            {
                var name = userName?.Trim() ?? "";
                if (name.Length == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Tên đăng nhập bắt buộc.");
                if ((password?.Length ?? 0) < PasswordHasher.MinPasswordLength) throw new DomainException(ErrorCodes.ValidationFailed, $"Mật khẩu phải có ít nhất {PasswordHasher.MinPasswordLength} ký tự.");
                var norm = name.ToLowerInvariant();
                if (await db.Users.AnyAsync(u => u.NormalizedUserName == norm && u.Id != owner.Id)) throw new DomainException(ErrorCodes.DuplicateCode, $"Tên đăng nhập '{name}' đã tồn tại.");
                (owner.UserName, owner.NormalizedUserName, owner.PasswordHash) = (name, norm, PasswordHasher.Hash(password!, options.PasswordIterations));
                owner.MustChangePassword = false;
                owner.RowVersion++;
                state.OwnerHasPassword = true;
            }
            state.Direct = false;
            state.DirectKeyHash = null;
            state.UpdatedAt = clock.UtcNow;
            var closed = await CloseSessionsAsync();
            await audit.AppendAsync(Guid.Empty, null, "access_mode.login", "access_mode", "1", new { owner.UserName, closedSessions = closed }, userIdOverride: userId);
            await db.SaveChangesAsync();
        });
        direct.Forget();
    }

    /// <summary>Tắt đăng nhập: nhập lại tên và mật khẩu của chính quản trị viên đang làm; còn người dùng khác hoặc quy trình cần hai người thì từ chối, không tự khóa ai.</summary>
    public async Task DisableLoginAsync(Guid adminId, string userName, string password, string? source)
    {
        await RequireAdminAsync(adminId);
        RequireAvailable();
        var admin = await db.Users.AsNoTracking().FirstAsync(u => u.Id == adminId);
        source = LoginThrottling.NormalizeSource(source);
        if (await LoginThrottling.LockedUntilAsync(db, admin, source, clock.UtcNow) is not null)
            throw new DomainException(ErrorCodes.ValidationFailed, AuthService.LoginDeniedMessage);
        if (admin.NormalizedUserName != userName.Trim().ToLowerInvariant() || password.Length > AuthService.MaxPasswordLength || !PasswordHasher.Verify(password, admin.PasswordHash))
        {
            await db.InTransactionAsync(async () =>
            {
                await LoginThrottling.RegisterFailureAsync(db, audit, options, clock.UtcNow, adminId, source);
                await audit.AppendAsync(Guid.Empty, null, "access_mode.direct", "access_mode", "1", new { source }, result: "DENIED", userIdOverride: adminId);
                await db.SaveChangesAsync();
            });
            throw new DomainException(ErrorCodes.ValidationFailed, "Tên đăng nhập hoặc mật khẩu quản trị không đúng. Chế độ đăng nhập giữ nguyên.");
        }
        var hash = DirectAccess.HashOf(direct.Key(create: true)!);
        await db.InTransactionAsync(async () =>
        {
            if (await BlockersAsync(adminId) is { Count: > 0 } blockers) throw new DomainException(ErrorCodes.ValidationFailed, string.Join(" ", blockers));
            var state = await db.AccessModes.FirstOrDefaultAsync();
            if (state is null) db.AccessModes.Add(state = new AccessModeState());
            (state.Direct, state.OwnerUserId, state.OwnerHasPassword, state.DirectKeyHash, state.UpdatedAt) = (true, adminId, true, hash, clock.UtcNow);
            var closed = await CloseSessionsAsync();
            await audit.AppendAsync(Guid.Empty, null, "access_mode.direct", "access_mode", "1", new { machine = Environment.MachineName, closedSessions = closed }, userIdOverride: adminId);
            await db.SaveChangesAsync();
        });
    }

    /// <summary>
    /// Chủ sở hữu làm một mình xác nhận nhận đủ quyền nghiệp vụ tại MỘT công ty vừa tạo, qua vai trò "Chủ sở hữu (toàn quyền)", và chọn có được tự duyệt hay không.
    /// Từ chối khi còn người dùng khác, hoặc công ty đã có người được cấp quyền hay đã có chứng từ.
    /// </summary>
    public async Task GrantSoloOwnerAsync(Guid adminId, Guid companyId, bool allowSelfApproval)
    {
        await RequireAdminAsync(adminId);
        await db.InTransactionAsync(async () =>
        {
            var company = await db.Companies.FirstOrDefaultAsync(c => c.Id == companyId) ?? throw new DomainException(ErrorCodes.NotFound, "Công ty không tồn tại.");
            if (await db.Users.AnyAsync(u => u.IsActive && u.Id != adminId))
                throw new DomainException(ErrorCodes.SodViolation, "Hệ thống có nhiều người dùng đang hoạt động; cấp vai trò cho từng người ở phần Người dùng và phân quyền.");
            if (await db.UserCompanyRoles.AnyAsync(x => x.CompanyId == companyId) || await db.Vouchers.AnyAsync(v => v.CompanyId == companyId))
                throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ dùng cho công ty mới chưa có ai được cấp quyền và chưa có chứng từ.");
            var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Code == OwnerRoleCode);
            if (role is null)
            {
                role = new Role { Id = Ids.New(), Code = OwnerRoleCode, Name = "Chủ sở hữu (toàn quyền)" };
                role.Permissions = PermissionCatalog.AllCodes.Select(p => new RolePermission { RoleId = role.Id, Permission = p }).ToList();
                db.Roles.Add(role);
            }
            db.UserCompanyRoles.Add(new UserCompanyRole { UserId = adminId, CompanyId = companyId, RoleId = role.Id });
            company.RequireDistinctApprover = !allowSelfApproval;
            await audit.AppendAsync(companyId, null, "role.grant.self", "user", adminId.ToString(), new { roleCode = OwnerRoleCode, solo = true, allowSelfApproval }, userIdOverride: adminId);
            await db.SaveChangesAsync();
        });
    }

    private async Task<List<string>> BlockersAsync(Guid adminId)
    {
        var list = new List<string>();
        if (direct.UnavailableReason is { } reason) list.Add(reason);
        var others = await db.Users.AsNoTracking().Where(u => u.IsActive && u.Id != adminId).OrderBy(u => u.UserName).Select(u => u.UserName).ToListAsync();
        if (others.Count > 0) list.Add($"Còn {others.Count} người dùng khác đang hoạt động ({string.Join(", ", others.Take(5))}{(others.Count > 5 ? "…" : "")}). Mở trực tiếp chỉ dành cho một người; khóa các tài khoản đó trước nếu không còn dùng.");
        var companies = await db.Companies.AsNoTracking().Where(c => c.RequireDistinctApprover && db.UserCompanyRoles.Any(x => x.CompanyId == c.Id)).OrderBy(c => c.Code).Select(c => c.Code).ToListAsync();
        if (companies.Count > 0) list.Add($"Công ty {string.Join(", ", companies)} đang bắt buộc người lập khác người duyệt, một người sẽ không duyệt được chứng từ của mình. Đổi ở Thiết lập → Quy trình duyệt nếu đó là chủ ý.");
        return list;
    }

    private void RequireAvailable()
    {
        if (direct.UnavailableReason is { } reason) throw new DomainException(ErrorCodes.Forbidden, reason);
    }

    private async Task RequireAdminAsync(Guid userId)
    {
        SessionContext.MarkSystemAdmin();
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsActive && u.IsSystemAdmin)) throw new DomainException(ErrorCodes.Forbidden, "Chỉ quản trị hệ thống được đổi cách mở ERP.");
    }

    private async Task<int> CloseSessionsAsync()
    {
        var open = await db.LoginSessions.Where(s => s.RevokedAt == null).ToListAsync();
        foreach (var s in open) s.RevokedAt = clock.UtcNow;
        return open.Count;
    }

    private async Task<LoginResult> OpenAsync(User owner, string? device)
    {
        var (token, session) = AuthService.NewSession(owner.Id, "direct: " + LoginThrottling.Clip(device ?? ""), clock, options);
        db.LoginSessions.Add(session);
        await audit.AppendAsync(Guid.Empty, null, "auth.direct", "user", owner.Id.ToString(), new { device, session = session.Id }, userIdOverride: owner.Id);
        await db.SaveChangesAsync();
        return new LoginResult(token, session.Id, owner.Id, session.ExpiresAt);
    }
}
