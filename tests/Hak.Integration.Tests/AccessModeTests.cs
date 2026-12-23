using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Hak.Application.Security;
using Hak.Application.Setup;
using Hak.Data;
using Hak.Domain.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hak.Integration.Tests;

/// <summary>Prompt V13 mục 9: mở trực tiếp và đăng nhập bằng tài khoản, chuyển qua lại không mất dữ liệu và không mở quyền ngoài ý muốn.</summary>
public class AccessModeTests
{
    private sealed class LoopbackFilter(string ip) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((http, go) => { http.Connection.RemoteIpAddress = IPAddress.Parse(http.Request.Headers["X-Test-Ip"].FirstOrDefault() ?? ip); return go(); });
            next(app);
        };
    }

    private static WebApplicationFactory<Program> Host(string dir) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseSetting("Hak:Environment", "Test");
        b.UseSetting("Hak:LoginRateLimitPerMinute", "0");
        b.UseSetting("Hak:DatabasePath", Path.Combine(dir, "hak.db"));
        b.UseSetting("Hak:DirectKeyFile", Path.Combine(dir, "direct.key"));
        b.ConfigureServices(s => s.AddSingleton<IStartupFilter>(new LoopbackFilter("127.0.0.1")));
    });

    private static string NewDir() => Directory.CreateDirectory(Path.Combine(TestHost.Root, $"mode-{Guid.NewGuid():N}")).FullName;
    private static string Ticket(string dir) => DirectAccess.CreateTicket(new DirectAccess(Path.Combine(dir, "direct.key")).Key(create: true)!, DateTime.UtcNow);
    private static HttpClient As(WebApplicationFactory<Program> f, string token) { var c = f.CreateClient(); c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token); return c; }
    private static async Task<JsonNode> Ok(Task<HttpResponseMessage> call) { var r = await call; var text = await r.Content.ReadAsStringAsync(); Assert.True(r.IsSuccessStatusCode, $"{r.StatusCode}: {text}"); return text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!; }
    private static async Task<HttpStatusCode> Status(Task<HttpResponseMessage> call) => (await call).StatusCode;
    private const string Pw = "MatKhau-chu-so-huu-1";

    [Fact]
    public async Task DirectMode_FullCycle_KeepsTheSameUser_AndNeverOpensWithoutALocalTicket()
    {
        if (TestHost.PostgresServer is not null) return;   // mở trực tiếp chỉ có ở bản SQLite một máy
        var dir = NewDir();
        await using var f = Host(dir);
        var anon = f.CreateClient();
        Assert.Equal((true, false, true), await Setup(anon));

        // Cài mới: không vé, vé giả, vé hết hạn hoặc không phải từ máy này đều không tạo được chủ sở hữu.
        var key = new DirectAccess(Path.Combine(dir, "direct.key")).Key(create: true)!;
        foreach (var bad in new[] { null, "1.2.3", DirectAccess.CreateTicket(new byte[32], DateTime.UtcNow), DirectAccess.CreateTicket(key, DateTime.UtcNow.AddHours(-1)) })
            Assert.Equal(HttpStatusCode.Unauthorized, await Status(anon.PostAsJsonAsync("/api/setup/direct", new { ticket = bad, fullName = "Chủ" })));
        var lan = f.CreateClient(); lan.DefaultRequestHeaders.Add("X-Test-Ip", "192.168.1.9");
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(lan.PostAsJsonAsync("/api/setup/direct", new { ticket = Ticket(dir), fullName = "Chủ" })));
        var proxied = f.CreateClient(); proxied.DefaultRequestHeaders.Add("X-Forwarded-For", "10.0.0.5");
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(proxied.PostAsJsonAsync("/api/setup/direct", new { ticket = Ticket(dir), fullName = "Chủ" })));

        var once = Ticket(dir);
        var first = await Ok(anon.PostAsJsonAsync("/api/setup/direct", new { ticket = once, fullName = "Chủ sở hữu thử" }));
        var ownerId = (string)first["userId"]!;
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(anon.PostAsJsonAsync("/api/auth/direct", new { ticket = once })));       // vé chỉ dùng một lần
        Assert.NotEqual(HttpStatusCode.OK, await Status(anon.PostAsJsonAsync("/api/setup/direct", new { ticket = Ticket(dir), fullName = "Người thứ hai" })));
        Assert.Equal((false, true, true), await Setup(anon));

        var direct = As(f, (string)(await Ok(anon.PostAsJsonAsync("/api/auth/direct", new { ticket = Ticket(dir) })))["token"]!);
        Assert.Equal(ownerId, (string)(await Ok(direct.GetAsync("/api/me")))["id"]!);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(direct.PostAsJsonAsync("/api/admin/users", new { userName = "b", fullName = "B", password = Pw })));

        // Bật đăng nhập: cùng mã người dùng, phiên trực tiếp bị đóng, vé cũ và vé mới đều vô hiệu.
        var stale = Ticket(dir);
        await Ok(direct.PostAsJsonAsync("/api/admin/access-mode/login", new { userName = "chu", password = Pw }));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(direct.GetAsync("/api/me")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(anon.PostAsJsonAsync("/api/auth/direct", new { ticket = stale })));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(anon.PostAsJsonAsync("/api/auth/direct", new { ticket = Ticket(dir) })));
        var login = await Ok(anon.PostAsJsonAsync("/api/auth/login", new { userName = "chu", password = Pw }));
        Assert.Equal(ownerId, (string)login["userId"]!);
        var admin = As(f, (string)login["token"]!);

        // Tắt đăng nhập: sai mật khẩu hoặc còn người dùng khác thì từ chối và giữ nguyên chế độ.
        var b = (string)(await Ok(admin.PostAsJsonAsync("/api/admin/users", new { userName = "b", fullName = "B", password = Pw })))["id"]!;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(admin.PostAsJsonAsync("/api/admin/access-mode/direct", new { userName = "chu", password = "sai-mat-khau-123" })));
        var blocked = await admin.PostAsJsonAsync("/api/admin/access-mode/direct", new { userName = "chu", password = Pw });
        Assert.Contains("người dùng khác", JsonNode.Parse(await blocked.Content.ReadAsStringAsync())!["message"]!.ToString());
        Assert.Equal((false, false, true), await Setup(anon));
        await Ok(admin.PostAsJsonAsync($"/api/admin/users/{b}/active", new { active = false, reason = "Nghỉ" }));
        await Ok(admin.PostAsJsonAsync("/api/admin/access-mode/direct", new { userName = "chu", password = Pw }));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(admin.GetAsync("/api/me")));
        var again = As(f, (string)(await Ok(anon.PostAsJsonAsync("/api/auth/direct", new { ticket = Ticket(dir) })))["token"]!);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Status(again.PostAsJsonAsync($"/api/admin/users/{b}/active", new { active = true, reason = "Mở" })));
        // Bật lại: dùng mật khẩu đã có, không cho đặt lại qua đường này.
        await Ok(again.PostAsJsonAsync("/api/admin/access-mode/login", new { userName = "khac", password = "Mat-khau-khac-123" }));
        await Ok(anon.PostAsJsonAsync("/api/auth/login", new { userName = "chu", password = Pw }));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(anon.PostAsJsonAsync("/api/auth/login", new { userName = "khac", password = "Mat-khau-khac-123" })));

        // Sổ nhật ký ghi đủ các lần đổi, không chứa mật khẩu.
        using var scope = f.Services.CreateScope();
        var logs = await scope.ServiceProvider.GetRequiredService<HakDbContext>().AuditLogs.AsNoTracking().Where(a => a.Action.StartsWith("access_mode.")).ToListAsync();
        Assert.Equal(5, logs.Count);
        Assert.DoesNotContain(logs, a => (a.DataJson ?? "").Contains("khau", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RestoredDirectDatabase_OnAnotherMachine_AsksForLogin_AndExistingInstallsStayOnLogin()
    {
        if (TestHost.PostgresServer is not null) return;
        var dir = NewDir();
        await using (var f = Host(dir)) await Ok(f.CreateClient().PostAsJsonAsync("/api/setup/direct", new { ticket = Ticket(dir), fullName = "Chủ" }));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var other = NewDir();
        File.Copy(Path.Combine(dir, "hak.db"), Path.Combine(other, "hak.db"));
        await using (var f = Host(other))
            Assert.Equal(HttpStatusCode.Unauthorized, await Status(f.CreateClient().PostAsJsonAsync("/api/auth/direct", new { ticket = Ticket(other) })));

        // CSDL đang dùng tài khoản (không có dòng chế độ): vé hợp lệ của máy cũng không mở được.
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var key = Path.Combine(NewDir(), "direct.key");
        var access = new DirectAccess(key);
        var modes = new AccessModeService(s.Db, s.Audit, h.Clock, h.Options, s.Setup, access);
        var ticket = DirectAccess.CreateTicket(access.Key(create: true)!, h.Clock.UtcNow);
        Assert.Equal(ErrorCodes.Unauthenticated, (await Assert.ThrowsAsync<DomainException>(() => modes.OpenDirectAsync(ticket, null))).Code);
        // Máy chủ mạng không cho tắt đăng nhập dù đúng mật khẩu.
        var lan = new AccessModeService(s.Db, s.Audit, h.Clock, h.Options, s.Setup, new DirectAccess(key, () => "Đang phục vụ mạng"));
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => lan.DisableLoginAsync(h.AdminId, "admin", TestHost.Password, null))).Code);
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => modes.InfoAsync(h.PreparerId))).Code);
    }

    [Fact]
    public async Task SoloOwner_GetsEveryPermissionInTheNewCompanyOnly_AndIsRefusedOnceOthersWorkThere()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var modes = new AccessModeService(s.Db, s.Audit, h.Clock, h.Options, s.Setup, new DirectAccess(null));
        var company = await s.Setup.CreateCompanyAsync(h.AdminId, "MOI", "Công ty mới", null, "VND", h.RegimeVersionId);
        Assert.Equal(ErrorCodes.SodViolation, (await Assert.ThrowsAsync<DomainException>(() => modes.GrantSoloOwnerAsync(h.AdminId, company.Id, true))).Code);
        foreach (var u in await s.Db.Users.Where(u => u.Id != h.AdminId).ToListAsync()) u.IsActive = false;
        await s.Db.SaveChangesAsync();
        Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<DomainException>(() => modes.GrantSoloOwnerAsync(h.AdminId, h.CompanyId, true))).Code);   // công ty đã có người và chứng từ

        var before = (await s.Auth.ResolveContextAsync(h.AdminId, h.CompanyId)).Permissions.Count;
        await modes.GrantSoloOwnerAsync(h.AdminId, company.Id, allowSelfApproval: true);
        var ctx = await s.Auth.ResolveContextAsync(h.AdminId, company.Id);
        Assert.Equal(Hak.Domain.Security.PermissionCatalog.AllCodes.Order(), ctx.Permissions.Order());
        Assert.Equal(before, (await s.Auth.ResolveContextAsync(h.AdminId, h.CompanyId)).Permissions.Count);   // công ty khác không đổi
        Assert.False(await s.Setup.GetRequireDistinctApproverAsync(ctx));
    }

    private static async Task<(bool Bootstrap, bool Direct, bool Available)> Setup(HttpClient c)
    {
        var s = await Ok(c.GetAsync("/api/setup/status"));
        return ((bool)s["needsBootstrap"]!, (bool)s["direct"]!, (bool)s["directAvailable"]!);
    }
}
