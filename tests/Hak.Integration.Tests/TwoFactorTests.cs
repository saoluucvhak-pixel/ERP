using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Hak.Application.Security;
using Hak.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hak.Integration.Tests;

/// <summary>Mã xác thực lần hai (RFC 6238): bật, đăng nhập, mã dự phòng, bắt buộc cho mọi người, mất điện thoại.</summary>
public sealed class TwoFactorTests
{
    private const string Pw = "Mat-khau-quan-tri-1";

    [Theory]   // bộ số mẫu ở phụ lục B của RFC 6238, lấy 6 số cuối
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(2000000000, "279037")]
    public void Code_MatchesTheRfcVectors(long seconds, string expected)
    {
        var secret = Totp.ToBase32("12345678901234567890"u8.ToArray());
        Assert.Equal(expected, Totp.Code(secret, Totp.StepAt(DateTime.UnixEpoch.AddSeconds(seconds))));
        Assert.Equal("12345678901234567890"u8.ToArray(), Totp.FromBase32(secret));
    }

    private static WebApplicationFactory<Program> Host(string dir) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseSetting("Hak:Environment", "Test"); b.UseSetting("Hak:LoginRateLimitPerMinute", "0"); b.UseSetting("Hak:DatabasePath", Path.Combine(dir, "hak.db"));
        b.UseSetting("Hak:SecretKey", Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()));
    });
    private static async Task<(HttpStatusCode Status, JsonNode? Body)> Send(Task<HttpResponseMessage> call) { var r = await call; var t = await r.Content.ReadAsStringAsync(); return (r.StatusCode, t.Length == 0 ? null : JsonNode.Parse(t)); }
    private static async Task<JsonNode> Ok(Task<HttpResponseMessage> call) { var (s, b) = await Send(call); Assert.True((int)s < 300, b?.ToJsonString()); return b ?? new JsonObject(); }
    private static async Task Refused(Task<HttpResponseMessage> call, string code) { var (s, b) = await Send(call); Assert.True((int)s >= 400, "phải bị từ chối"); Assert.Equal(code, (string)b!["code"]!); }
    private static HttpClient As(WebApplicationFactory<Program> f, JsonNode login) { var c = f.CreateClient(); c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)login["token"]!); return c; }
    private static string Now(string secret, int ahead = 0) => Totp.Code(secret, Totp.StepAt(DateTime.UtcNow) + ahead);

    [Fact]
    public async Task EnableLoginRecoverRequireAndReset()
    {
        if (TestHost.PostgresServer is not null) return;   // API trên SQLite; bảng và trigger PostgreSQL có ca riêng
        var dir = Directory.CreateDirectory(Path.Combine(TestHost.Root, $"totp-{Guid.NewGuid():N}")).FullName;
        await using var f = Host(dir);
        var anon = f.CreateClient();
        Task<HttpResponseMessage> Login(string user, string password, string? code = null) => anon.PostAsJsonAsync("/api/auth/login", new { userName = user, password, code });
        await Ok(anon.PostAsJsonAsync("/api/setup/bootstrap", new { userName = "admin", fullName = "Quản trị", password = Pw }));
        var other = As(f, await Ok(Login("admin", Pw)));
        var admin = As(f, await Ok(Login("admin", Pw)));

        // Chưa tự bật thì không bắt người khác bật được: tránh tự khóa mình.
        await Refused(admin.PostAsJsonAsync("/api/admin/access-mode/totp", new { required = true }), "VALIDATION_FAILED");
        await Refused(admin.PostAsJsonAsync("/api/me/totp/begin", new { password = "sai-mat-khau-12" }), "VALIDATION_FAILED");
        var setup = await Ok(admin.PostAsJsonAsync("/api/me/totp/begin", new { password = Pw }));
        var secret = (string)setup["secret"]!;
        Assert.StartsWith("otpauth://totp/ERP:admin?secret=" + secret, (string)setup["uri"]!);
        await Ok(Login("admin", Pw));   // mới bắt đầu, chưa xác nhận: đăng nhập như cũ
        await Refused(admin.PostAsJsonAsync("/api/me/totp/confirm", new { code = "000000" }), "TOTP_INVALID");
        var used = Now(secret);
        var recovery = (await Ok(admin.PostAsJsonAsync("/api/me/totp/confirm", new { code = used })))["recovery"]!.AsArray().Select(x => (string)x!).ToList();
        Assert.Equal(10, recovery.Distinct().Count());
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync("/api/me")).StatusCode);   // phiên chưa qua lớp hai bị đóng
        await Ok(admin.GetAsync("/api/me"));

        // CSDL không giữ khóa hay mã dự phòng ở dạng đọc được.
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HakDbContext>();
            var u = await db.Users.AsNoTracking().SingleAsync();
            Assert.StartsWith("enc1:", u.TotpSecret); Assert.DoesNotContain(recovery[0].Replace("-", ""), u.TotpRecovery);
            Assert.DoesNotContain(await db.AuditLogs.AsNoTracking().Select(a => a.DataJson ?? "").ToListAsync(), d => d.Contains(secret));
        }

        await Refused(Login("admin", "sai-mat-khau-12"), "UNAUTHENTICATED");   // sai mật khẩu thì không lộ là tài khoản có mã
        await Refused(Login("admin", Pw), "TOTP_REQUIRED");
        await Refused(Login("admin", Pw, used), "TOTP_INVALID");               // mỗi mã một lần
        await Ok(Login("admin", Pw, Now(secret, 1)));
        await Ok(Login("admin", Pw, recovery[0].ToLowerInvariant()));
        await Refused(Login("admin", Pw, recovery[0]), "TOTP_INVALID");
        Assert.Equal(9, (int)(await Ok(admin.GetAsync("/api/me/totp")))["recoveryLeft"]!);

        // Bắt buộc cho mọi người: người chưa bật chỉ làm được việc bật mã.
        var id = await FirstLogin.CreateUserAsync(admin, anon, "kt", "Kế toán", "Mat-khau-rieng-12");
        await Ok(admin.PostAsJsonAsync("/api/admin/access-mode/totp", new { required = true }));
        var clerk = As(f, await Ok(Login("kt", "Mat-khau-rieng-12")));
        Assert.True((bool)(await Ok(clerk.GetAsync("/api/me")))["mustSetupTotp"]!);
        await Refused(clerk.GetAsync("/api/me/companies"), "TOTP_SETUP_REQUIRED");
        var mine = (string)(await Ok(clerk.PostAsJsonAsync("/api/me/totp/begin", new { password = "Mat-khau-rieng-12" })))["secret"]!;
        await Ok(clerk.PostAsJsonAsync("/api/me/totp/confirm", new { code = Now(mine) }));
        await Ok(clerk.GetAsync("/api/me/companies"));
        await Refused(clerk.PostAsJsonAsync("/api/me/totp/disable", new { password = "Mat-khau-rieng-12", code = Now(mine, 1) }), "FORBIDDEN");

        // Mất điện thoại: quản trị đặt lại, phiên đóng, lần sau phải bật lại. Người thường không làm được.
        await Refused(clerk.PostAsync($"/api/admin/users/{id}/totp-reset", null), "FORBIDDEN");
        await Ok(admin.PostAsync($"/api/admin/users/{id}/totp-reset", null));
        Assert.Equal(HttpStatusCode.Unauthorized, (await clerk.GetAsync("/api/me")).StatusCode);
        clerk = As(f, await Ok(Login("kt", "Mat-khau-rieng-12")));
        await Refused(clerk.GetAsync("/api/me/companies"), "TOTP_SETUP_REQUIRED");

        // Tắt mã: phiên vừa nhập mã được giữ, mọi phiên khác của tài khoản bị đóng.
        mine = (string)(await Ok(clerk.PostAsJsonAsync("/api/me/totp/begin", new { password = "Mat-khau-rieng-12" })))["secret"]!;
        var clerkRecovery = (string)(await Ok(clerk.PostAsJsonAsync("/api/me/totp/confirm", new { code = Now(mine) })))["recovery"]![0]!;
        await Ok(admin.PostAsJsonAsync("/api/admin/access-mode/totp", new { required = false }));
        var elsewhere = As(f, await Ok(Login("kt", "Mat-khau-rieng-12", Now(mine, 1))));
        await Refused(clerk.PostAsJsonAsync("/api/me/totp/disable", new { password = "Mat-khau-rieng-12", code = "000000" }), "TOTP_INVALID");
        await Ok(elsewhere.GetAsync("/api/me"));   // nhập sai mã thì không đóng phiên nào
        await Ok(clerk.PostAsJsonAsync("/api/me/totp/disable", new { password = "Mat-khau-rieng-12", code = clerkRecovery }));
        await Ok(clerk.GetAsync("/api/me/companies"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await elsewhere.GetAsync("/api/me")).StatusCode);
        await Ok(admin.GetAsync("/api/me"));
    }

    [Fact]
    public async Task GuessingCodes_LocksLikeWrongPasswords_AndLocalRecoveryClearsTheCode()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var two = new TwoFactorService(s.Db, s.Audit, h.Clock, h.Options);
        var auth = new AuthService(s.Db, s.Audit, h.Clock, h.Options, two);
        await s.Setup.RecoverAdminPasswordAsync(await s.Db.Users.Where(u => u.Id == h.AdminId).Select(u => u.UserName).SingleAsync(), Pw);
        s.Db.ChangeTracker.Clear();
        var name = await s.Db.Users.Where(u => u.Id == h.AdminId).Select(u => u.UserName).SingleAsync();
        var session = await auth.LoginAsync(name, Pw, null);
        var secret = (await two.BeginAsync(h.AdminId, Pw, null)).Secret;
        await two.ConfirmAsync(h.AdminId, session.SessionId, Totp.Code(secret, Totp.StepAt(h.Clock.UtcNow)));
        for (var i = 0; i < h.Options.MaxFailedLogins; i++) await Assert.ThrowsAsync<Hak.Domain.Common.DomainException>(() => auth.LoginAsync(name, Pw, null, null, "000000"));
        var locked = await Assert.ThrowsAsync<Hak.Domain.Common.DomainException>(() => auth.LoginAsync(name, Pw, null, null, Totp.Code(secret, Totp.StepAt(h.Clock.UtcNow) + 1)));
        Assert.Equal(AuthService.LoginDeniedMessage, locked.Message);
        s.Db.ChangeTracker.Clear();
        await s.Setup.RecoverAdminPasswordAsync(name, Pw + "x");   // tại máy chủ, khi mất cả điện thoại lẫn mã dự phòng
        s.Db.ChangeTracker.Clear();
        await auth.LoginAsync(name, Pw + "x", null);
    }
}
