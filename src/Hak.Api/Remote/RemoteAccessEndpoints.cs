using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api.Remote;

public sealed record RemoteAccessInput(string Mode, string? Address, int? Port, string? Certificate, string? Email, bool AgreeTerms = false, bool AcceptPlainHttp = false);
public sealed record CertificateInput(string Certificate, string? PrivateKey, string? Password);
/// <summary>Điều kiện an toàn; <paramref name="Fix"/> là phần màn Quản trị cần mở để làm.</summary>
public sealed record RemoteCheck(string Code, bool Ok, string Text, string? Fix = null);

public static partial class RemoteAccessEndpoints
{
    [GeneratedRegex(@"^(?=.{4,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]*[a-z0-9]$")]
    private static partial Regex DomainName();

    public static void MapRemoteAccessEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/admin/remote-access");

        api.MapGet("", async (HttpContext http, HakDbContext db, RemoteAccess remote, CertificateWorker worker, IClock clock) =>
        {
            await DatabaseEndpoints.RequireAdminAsync(http, db);
            var c = remote.Certificate;
            return Results.Ok(new
            {
                settings = remote.Settings, url = remote.Settings.PublicUrl, listening = remote.Listening, problem = remote.Problem, httpPort = remote.HttpPort, windows = OperatingSystem.IsWindows(), runMode = WindowsServiceSetup.IsService ? "WindowsService" : "UserSession",
                machine = Environment.MachineName, addresses = RemoteAccess.LanAddresses(),
                certificate = c is null ? null : new { names = Names(c), issuer = c.GetNameInfo(X509NameType.SimpleName, forIssuer: true), until = DateOnly.FromDateTime(c.NotAfter), problem = remote.Settings.UsesHttps ? RemoteAccess.CertificateProblem(c, remote.Settings.Address, clock.UtcNow) : null },
                certificateError = worker.LastError, requesting = worker.Working,
                checks = await ChecksAsync(db),
            });
        });

        // Trước khi lưu: tên miền đang trỏ đi đâu, cổng có trống không. Chưa đổi gì.
        api.MapPost("/check", async (HttpContext http, HakDbContext db, RemoteAccess remote, RemoteAccessInput r) =>
        {
            await DatabaseEndpoints.RequireAdminAsync(http, db);
            var wanted = Normalize(r, requireTls: false);
            string[] resolved = [];
            if (wanted.IsInternet && !IPAddress.TryParse(wanted.Address, out _))
                try { resolved = [.. (await Dns.GetHostAddressesAsync(wanted.Address!)).Select(a => a.ToString())]; } catch (SocketException) { /* chưa trỏ: trả danh sách rỗng */ }
            var ports = (wanted.IsInternet ? new[] { wanted.Port, remote.HttpPort } : [wanted.Port]).Distinct();
            return Results.Ok(new { resolved, busyPorts = ports.Where(p => !Own(remote, p) && !RemoteAccess.PortFree(p)) });
        }).RequireRateLimiting("login");

        api.MapPost("", async (HttpContext http, HakDbContext db, AuditService audit, RemoteAccess remote, IConfiguration config, IClock clock, IHostApplicationLifetime life, RemoteAccessInput r) =>
        {
            var admin = await DatabaseEndpoints.RequireAdminAsync(http, db);
            var wanted = Normalize(r, config.GetValue("Hak:RequireTlsForLan", false));
            if (wanted.IsOpen)
            {
                var missing = (await ChecksAsync(db)).Where(c => !c.Ok && (wanted.IsInternet || c.Code == "LOGIN")).Select(c => c.Text).ToList();
                if (missing.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, string.Join(" ", missing));
                if (wanted.Certificate == "File" && RemoteAccess.CertificateProblem(remote.Certificate, wanted.Address, clock.UtcNow) is { } bad) throw new DomainException(ErrorCodes.ValidationFailed, bad + " Nạp chứng chỉ đúng rồi lưu lại.");
                if (wanted.Certificate == "LetsEncrypt" && !r.AgreeTerms) throw new DomainException(ErrorCodes.ValidationFailed, "Cần đồng ý điều khoản sử dụng của Let's Encrypt.");
                if (wanted.Certificate == "None" && !r.AcceptPlainHttp) throw new DomainException(ErrorCodes.ValidationFailed, "Không có HTTPS thì mật khẩu và số liệu đi trong mạng ở dạng đọc được. Xác nhận nếu vẫn dùng.");
                foreach (var p in wanted.Certificate == "LetsEncrypt" ? new[] { wanted.Port, remote.HttpPort } : [wanted.Port])
                    if (!Own(remote, p) && !RemoteAccess.PortFree(p)) throw new DomainException(ErrorCodes.ValidationFailed, $"Cổng {p} đang bị chương trình khác dùng.");
            }
            await db.InTransactionAsync(async () =>
            {
                await audit.AppendAsync(Guid.Empty, null, "remote_access.change", "remote_access", "1", new { from = remote.Settings.Mode, to = wanted.Mode, wanted.Address, wanted.Port, wanted.Certificate }, userIdOverride: admin);
                await db.SaveChangesAsync();
                remote.Save(wanted);   // trong giao dịch: ghi tệp hỏng thì nhật ký cũng không ghi
            });
            return Results.Ok(new { url = wanted.PublicUrl, restarts = DatabaseEndpoints.StopAfterResponse(http, life) });
        });

        api.MapPost("/certificate", async (HttpContext http, HakDbContext db, AuditService audit, RemoteAccess remote, IClock clock, CertificateInput r) =>
        {
            var admin = await DatabaseEndpoints.RequireAdminAsync(http, db);
            byte[] bytes;
            try { bytes = Convert.FromBase64String(r.Certificate); } catch (FormatException) { throw new DomainException(ErrorCodes.ValidationFailed, "Tệp chứng chỉ gửi lên bị hỏng."); }
            var chain = RemoteAccess.Parse(bytes, r.PrivateKey, r.Password);
            if (RemoteAccess.CertificateProblem(chain[0], Names(chain[0]).FirstOrDefault()?.Replace("*.", "www."), clock.UtcNow) is { } bad) throw new DomainException(ErrorCodes.ValidationFailed, bad);
            // Đang mở ra ngoài thì chứng chỉ thay vào phải đúng địa chỉ, nếu không mọi người bị chặn ngay.
            if (remote.Settings.UsesHttps && RemoteAccess.CertificateProblem(chain[0], remote.Settings.Address, clock.UtcNow) is { } mismatch) throw new DomainException(ErrorCodes.ValidationFailed, mismatch);
            await db.InTransactionAsync(async () =>
            {
                await audit.AppendAsync(Guid.Empty, null, "remote_access.certificate", "remote_access", "1", new { names = Names(chain[0]), until = chain[0].NotAfter }, userIdOverride: admin);
                await db.SaveChangesAsync();
                remote.StoreCertificate(chain);
            });
            return Results.NoContent();
        });

        api.MapPost("/request-certificate", async (HttpContext http, HakDbContext db, RemoteAccess remote, CertificateWorker worker, IHostApplicationLifetime life) =>
        {
            await DatabaseEndpoints.RequireAdminAsync(http, db);
            if (!remote.HttpListening || remote.Settings.Certificate != "LetsEncrypt") throw new DomainException(ErrorCodes.InvalidStateTransition, "Chưa mở ra internet bằng chứng chỉ Let's Encrypt.");
            await worker.RequestAsync(life.ApplicationStopping);
            if (worker.LastError is { } e) throw new DomainException(ErrorCodes.ValidationFailed, e);
            return Results.NoContent();
        }).RequireRateLimiting("login");
    }

    private static bool Own(RemoteAccess r, int port) => r.Listening && r.Settings.Port == port || r.HttpListening && r.HttpPort == port;

    private static string[] Names(X509Certificate2 c)
    {
        var san = c.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        string[] names = san is null ? [] : [.. san.EnumerateDnsNames(), .. san.EnumerateIPAddresses().Select(a => a.ToString())];
        return names.Length > 0 ? names : [c.GetNameInfo(X509NameType.SimpleName, false)];
    }

    private static async Task<List<RemoteCheck>> ChecksAsync(HakDbContext db)
    {
        var direct = await db.AccessModes.AnyAsync(m => m.Direct);
        var required = await TwoFactorService.RequiredAsync(db);
        var without = await db.Users.Where(u => u.IsActive && u.TotpEnabledAt == null).OrderBy(u => u.UserName).Select(u => u.UserName).ToListAsync();
        return
        [
            new("LOGIN", !direct, direct ? "Đang mở trực tiếp không cần mật khẩu. Bật đăng nhập trước." : "Phần mềm đang yêu cầu đăng nhập.", "login"),
            new("TOTP", required, required ? $"Mọi người dùng phải có mã xác thực lần hai.{(without.Count > 0 ? $" Chưa bật: {string.Join(", ", without)}." : "")}" : "Chưa bắt buộc mã xác thực lần hai với mọi người dùng.", "totp"),
        ];
    }

    private static RemoteAccessSettings Normalize(RemoteAccessInput r, bool requireTls)
    {
        static DomainException Bad(string m) => new(ErrorCodes.ValidationFailed, m);
        if (r.Mode == "Machine") return RemoteAccessSettings.Machine;
        if (r.Mode is not ("Lan" or "Internet")) throw Bad("Chọn ai được mở phần mềm.");
        var internet = r.Mode == "Internet";
        var certificate = r.Certificate ?? "None";
        if (certificate is not ("None" or "File" or "LetsEncrypt") || !internet && certificate == "LetsEncrypt") throw Bad("Loại chứng chỉ không hợp lệ.");
        if (certificate == "None" && (internet || requireTls)) throw Bad(internet ? "Mở ra internet bắt buộc có chứng chỉ HTTPS." : "Cấu hình của máy bắt buộc HTTPS trong mạng nội bộ.");
        var address = r.Address?.Trim().ToLowerInvariant().TrimEnd('.', '/') is { Length: > 0 } a ? a : null;
        if (address?.StartsWith("https://", StringComparison.Ordinal) == true) address = address[8..];
        if (address is null && (internet || certificate != "None")) throw Bad("Nhập tên miền hoặc địa chỉ IP tĩnh.");
        if (address is not null)
        {
            var isIp = IPAddress.TryParse(address, out var ip) && (ip.AddressFamily == AddressFamily.InterNetworkV6 || address.Count(c => c == '.') == 3);
            if (!isIp && !DomainName().IsMatch(address)) throw Bad("Địa chỉ không đúng. Nhập tên miền dạng erp.congty.vn hoặc địa chỉ IP tĩnh, không kèm cổng.");
            if (internet && isIp && !IsPublic(ip!)) throw Bad($"{address} là địa chỉ trong mạng nội bộ. Nhập địa chỉ IP tĩnh nhà mạng cấp.");
        }
        var port = r.Port ?? (certificate == "None" ? 5090 : 443);
        if (port is < 1 or > 65535) throw Bad("Cổng từ 1 đến 65535.");
        var email = string.IsNullOrWhiteSpace(r.Email) ? null : r.Email.Trim();
        if (email is not null && !System.Net.Mail.MailAddress.TryCreate(email, out _)) throw Bad("Địa chỉ thư không đúng.");
        return new(r.Mode, address, port, certificate, certificate == "LetsEncrypt" ? email : null);
    }

    private static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return false;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return !(ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6SiteLocal);
        var b = ip.GetAddressBytes();
        // 100.64/10: IP dùng chung của nhà mạng (CGNAT), bên ngoài không vào được.
        return !(b[0] is 10 or 0 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] is >= 64 and <= 127 || b[0] >= 224);
    }
}
