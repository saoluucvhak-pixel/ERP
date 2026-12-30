using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hak.Application.Security;
using Hak.Domain.Common;

namespace Hak.Api;

/// <summary>
/// Money crosses the API as decimal strings so JavaScript never turns it into a binary double
/// (master prompt §28). Reading accepts strings only.
/// </summary>
public sealed class DecimalAsStringConverter : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException("Số tiền phải truyền dạng chuỗi thập phân, ví dụ \"1250000\".");
        // Đầu vào sai (chữ, rỗng, tràn decimal, dấu phân cách lạ) là lỗi của người gọi: JsonException → 400, không để FormatException/OverflowException thành 500.
        return decimal.TryParse(reader.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new JsonException("Số tiền không hợp lệ: cần chuỗi thập phân dùng dấu chấm, ví dụ \"1250000.5\".");
    }

    /// <summary>
    /// Canonical form without trailing fraction zeros ("1250000", "0", "25133.333333"): PostgreSQL numeric(19,4) comes back as
    /// 0.0000, SQLite storage as 0; clients compare and display the same string either way.
    /// </summary>
    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
        => writer.WriteStringValue(Canonical(value));

    public static string Canonical(decimal value)
    {
        var s = value.ToString(CultureInfo.InvariantCulture);
        if (s.Contains('.')) s = s.TrimEnd('0').TrimEnd('.');
        return s == "-0" ? "0" : s;
    }
}

/// <summary>Maps domain errors to HTTP status + stable error code body.</summary>
public sealed class DomainExceptionMiddleware(RequestDelegate next, ILogger<DomainExceptionMiddleware> log)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        MissingFields.Keep(ctx.Request);
        try { await next(ctx); }
        catch (DomainException ex)
        {
            ctx.Response.StatusCode = ex.Code switch
            {
                ErrorCodes.Unauthenticated => StatusCodes.Status401Unauthorized,
                ErrorCodes.Forbidden or ErrorCodes.PasswordChangeRequired => StatusCodes.Status403Forbidden,
                ErrorCodes.NotFound => StatusCodes.Status404NotFound,
                ErrorCodes.ConcurrencyConflict or ErrorCodes.AlreadyPosted or ErrorCodes.DuplicateSource
                    or ErrorCodes.PackageReplayed or ErrorCodes.DuplicateCode or IdempotencyMiddleware.LegacyCode => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status422UnprocessableEntity,
            };
            await ctx.Response.WriteAsJsonAsync(new { code = ex.Code, message = ex.Code == ErrorCodes.RuleRoleUnmapped ? Hak.Application.Rules.AccountRoles.Explain(ex.Message) : ex.Message, errors = ex.Errors });
        }
        catch (BadHttpRequestException ex)
        {
            if (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { await RequestLimits.RefuseAsync(ctx); return; }
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            await ctx.Response.WriteAsJsonAsync(new { code = ErrorCodes.ValidationFailed, message = ex.InnerException?.Message ?? ex.Message });
        }
        catch (Exception ex)
        {
            // Chỉ lỗi null (do thiếu trường) mới có thể là lỗi của người gọi; lỗi hệ thống khác dù nội dung có thiếu trường vẫn là 500 để không che lỗi thật.
            if (MissingFields.CanExplain(ex) && await MissingFields.FindAsync(ctx) is { Count: > 0 } missing)
            {
                log.LogWarning(ex, "Yêu cầu {Method} {Path} thiếu trường bắt buộc: {Fields}", ctx.Request.Method, ctx.Request.Path.Value, string.Join(", ", missing));
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { code = ErrorCodes.ValidationFailed, message = $"Nội dung gửi lên thiếu: {string.Join(", ", missing)}." });
                return;
            }
            log.LogError(ex, "Unhandled error");
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await ctx.Response.WriteAsJsonAsync(new { code = "INTERNAL_ERROR", message = "Lỗi hệ thống; dữ liệu không bị thay đổi nếu thao tác chưa hoàn tất." });
        }
    }
}

public static class HttpContextExtensions
{
    /// <summary>Bearer token → user; X-Company-Id → company-scoped permissions. Resolved on every request.</summary>
    public static async Task<SessionContext> SessionAsync(this HttpContext http)
    {
        var (user, session) = await AuthAsync(http);
        if (!Guid.TryParse(http.Request.Headers["X-Company-Id"], out var companyId))
            throw new DomainException(ErrorCodes.Forbidden, "Thiếu header X-Company-Id.");
        return await http.RequestServices.GetRequiredService<AuthService>()
            .ResolveContextAsync(user.Id, companyId, session.Id, http.Request.Headers["X-Device"].FirstOrDefault());
    }

    public static async Task<(Hak.Domain.Security.User User, Hak.Domain.Security.LoginSession Session)> AuthAsync(this HttpContext http)
    {
        // Xác thực một lần mỗi request: RequireSessionMiddleware đã kiểm thì handler dùng lại kết quả, không truy vấn lần hai.
        if (http.Items[AuthItem] is ValueTuple<Hak.Domain.Security.User, Hak.Domain.Security.LoginSession> cached) return cached;
        var header = http.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal))
            throw new DomainException(ErrorCodes.Unauthenticated, "Chưa đăng nhập.");
        var result = await http.RequestServices.GetRequiredService<AuthService>().AuthenticateAsync(header["Bearer ".Length..]);
        http.Items[AuthItem] = result;
        return result;
    }

    private const string AuthItem = "hak.auth";

    /// <summary>
    /// Yêu cầu đến từ chính máy này, không qua proxy, với tên máy là địa chỉ nội bộ (chặn trang web ngoài trỏ tên miền về 127.0.0.1). Chỉ là lớp thứ hai: vẫn cần vé ký bằng khóa cục bộ.
    /// </summary>
    public static bool IsLocalRequest(this HttpContext http)
    {
        if (http.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip)) return false;
        if (http.Request.Headers.ContainsKey("X-Forwarded-For") || http.Request.Headers.ContainsKey("Forwarded")) return false;
        var host = http.Request.Host.Host.Trim('[', ']');
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || System.Net.IPAddress.TryParse(host, out var h) && System.Net.IPAddress.IsLoopback(h);
    }

    /// <summary>
    /// Where a login attempt comes from, as the server sees it: the machine running this API and the client address of the connection
    /// (never a value the client sends). Lockouts are per source, so failures from one machine do not lock the account elsewhere (SEC-07).
    /// </summary>
    public static string ClientSource(this HttpContext http) => $"{Environment.MachineName}|{http.Connection.RemoteIpAddress}";
}

/// <summary>
/// Mọi /api/* đều cần phiên đăng nhập hợp lệ, trừ danh sách trắng bên dưới, và được kiểm TRƯỚC khi gắn tham số và chạy handler.
/// Handler vẫn kiểm quyền theo công ty như cũ; middleware này chỉ bảo đảm endpoint mới không thể vô tình mở cho người chưa đăng nhập
/// (ApiTests.EveryApiEndpoint_RequiresASession duyệt mọi route để chứng minh).
/// </summary>
public sealed class RequireSessionMiddleware(RequestDelegate next)
{
    /// <summary>Endpoint không cần đăng nhập: kiểm tra sống, đăng nhập, khởi tạo quản trị lần đầu và trạng thái khởi tạo; hai endpoint mở trực tiếp tự kiểm vé một lần và địa chỉ tại máy.</summary>
    public static readonly IReadOnlySet<string> Anonymous = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "/api/health", "/api/auth/login", "/api/setup/bootstrap", "/api/setup/status", "/api/setup/direct", "/api/setup/connect", "/api/auth/direct" };

    /// <summary>Đang giữ mật khẩu do quản trị đặt hộ thì chỉ được xem mình là ai, đổi mật khẩu và đăng xuất.</summary>
    private static readonly HashSet<string> WithTemporaryPassword = new(StringComparer.OrdinalIgnoreCase) { "/api/me", "/api/me/password", "/api/auth/logout" };

    /// <summary>Hệ thống bắt buộc mã xác thực mà tài khoản chưa bật: chỉ được bật mã.</summary>
    private static readonly HashSet<string> WithoutTotp = new(WithTemporaryPassword, StringComparer.OrdinalIgnoreCase) { "/api/me/totp", "/api/me/totp/begin", "/api/me/totp/confirm" };

    public async Task InvokeAsync(HttpContext http)
    {
        var path = http.Request.Path;
        if (path.StartsWithSegments("/api") && !Anonymous.Contains(path.Value!.TrimEnd('/')))
        {
            var (user, _) = await http.AuthAsync();   // không hợp lệ → DomainException(UNAUTHENTICATED) → 401 qua DomainExceptionMiddleware
            if (user.MustChangePassword && !WithTemporaryPassword.Contains(path.Value!.TrimEnd('/')))
                throw new DomainException(ErrorCodes.PasswordChangeRequired, "Mật khẩu này do quản trị đặt. Hãy đổi sang mật khẩu của riêng bạn trước khi làm việc.");
            if (user.TotpEnabledAt is null && !WithoutTotp.Contains(path.Value!.TrimEnd('/')) && (http.RequestServices.GetRequiredService<Hak.Api.Remote.RemoteAccess>().IsFromInternet(http) || await Hak.Application.Security.TwoFactorService.RequiredAsync(http.RequestServices.GetRequiredService<Hak.Data.HakDbContext>())))
                throw new DomainException(ErrorCodes.TotpSetupRequired, "Hệ thống yêu cầu mã xác thực lần hai. Hãy bật mã cho tài khoản của bạn trước khi làm việc.");
        }
        await next(http);
    }
}
