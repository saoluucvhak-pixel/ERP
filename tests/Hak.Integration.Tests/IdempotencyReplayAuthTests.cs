using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hak.Integration.Tests;

/// <summary>ERP-R02: phản hồi đã lưu theo Idempotency-Key chỉ được trả lại khi người gọi VẪN còn quyền; không bao giờ chạy lại thao tác ghi.</summary>
public class IdempotencyReplayAuthTests
{
    private const string Pw = "Api-Password-123";

    private static async Task<JsonNode> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    private static HttpClient As(WebApplicationFactory<Program> f, string token, string? company = null)
    {
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (company is not null) c.DefaultRequestHeaders.Add("X-Company-Id", company);
        return c;
    }

    private static async Task<string> Login(HttpClient c, string user)
        => (string)(await Json(await c.PostAsJsonAsync("/api/auth/login", new { userName = user, password = Pw })))["token"]!;

    [Fact]
    public async Task CachedReplay_RechecksCurrentPermissions_AndNeverWritesAgain()
    {
        var dbPath = Path.Combine(TestHost.Root, $"idem-auth-{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(TestHost.Root);
        using var pg = TestHost.PostgresServer is null ? null : ScratchPostgresDatabase.Create();
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Hak:Environment", "Test");
            b.UseSetting("Hak:LoginRateLimitPerMinute", "0");
            if (pg is null) b.UseSetting("Hak:DatabasePath", dbPath);
            else { b.UseSetting("Hak:Provider", "PostgreSQL"); b.UseSetting("ConnectionStrings:Hak", pg.ConnectionString); }
        });
        var anon = f.CreateClient();
        await Json(await anon.PostAsJsonAsync("/api/setup/bootstrap", new { userName = "admin", fullName = "Admin", password = Pw }));
        var admin = As(f, await Login(anon, "admin"));
        var regime = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/regime-versions", new
        {
            regimeCode = "TEST-REGIME", regimeName = "Kiểm thử", versionCode = "TEST-1", effectiveFrom = "2020-01-01", effectiveTo = (string?)null,
            sources = new[] { new { ruleGroup = "TEST", documentNo = "TEST-FIXTURE" } },
        })))["id"]!;
        var company = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/companies",
            new { code = "IDM01", name = "Công ty Idem", functionalCurrency = "VND", regimeVersionId = regime })))["id"]!;
        async Task<string> NewUser(string name, params string[] roles)
        {
            var id = await FirstLogin.CreateUserAsync(admin, anon, name, name, Pw);
            foreach (var role in roles)
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = id, companyId = company, roleCode = role })).StatusCode);
            return id;
        }
        var setupId = await NewUser("setup", "CHIEF_ACCOUNTANT", "ADMIN");
        var wId = await NewUser("writer", "GL_ACCOUNTANT");
        var setup = As(f, await Login(anon, "setup"), company);
        await Json(await setup.PostAsJsonAsync("/api/fiscal-years", new { code = "2026", startDate = "2026-01-01", endDate = "2026-12-31" }));
        var cash = (string)(await Json(await setup.PostAsJsonAsync("/api/accounts", new { code = "CASH", name = "Tiền mặt" })))["id"]!;
        var rev = (string)(await Json(await setup.PostAsJsonAsync("/api/accounts", new { code = "REV", name = "Doanh thu" })))["id"]!;

        var writerToken = await Login(anon, "writer");
        var writer = As(f, writerToken, company);
        object Voucher(string description) => new
        {
            voucherType = "GJ", voucherDate = "2026-04-02", postingDate = "2026-04-02", description,
            lines = new object[] { new { accountId = cash, side = "D", amount = "1000" }, new { accountId = rev, side = "C", amount = "1000" } },
        };
        async Task<HttpResponseMessage> Keyed(HttpClient c, string key, object payload)
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, "/api/vouchers") { Content = JsonContent.Create(payload) };
            msg.Headers.Add("Idempotency-Key", key);
            return await c.SendAsync(msg);
        }
        async Task<int> Total() => (int)(await Json(await setup.GetAsync("/api/vouchers")))["total"]!;

        var key = "replay-auth-0001";
        var first = await Keyed(writer, key, Voucher("Ghi một lần"));
        var firstBody = await first.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(1, await Total());

        // Còn đủ quyền: nhận lại đúng phản hồi cũ, không ghi thêm; cùng khóa khác nội dung → 422.
        var replayOk = await Keyed(writer, key, Voucher("Ghi một lần"));
        Assert.Equal(firstBody, await replayOk.Content.ReadAsStringAsync());
        Assert.True(replayOk.Headers.Contains("Idempotent-Replay"));
        Assert.Equal((HttpStatusCode)422, (await Keyed(writer, key, Voucher("Nội dung khác"))).StatusCode);
        Assert.Equal(1, await Total());

        // Thu hồi quyền ghi nhưng vẫn còn vai trò chỉ đọc tại công ty (INTERNAL_AUDITOR: xem + kiểm toán).
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = wId, companyId = company, roleCode = "INTERNAL_AUDITOR" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/users/{wId}/revoke", new { companyId = company, roleCode = "GL_ACCOUNTANT", reason = "kiểm thử R02" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await writer.GetAsync("/api/vouchers")).StatusCode);                  // vẫn xem được
        Assert.Equal(HttpStatusCode.Forbidden, (await Keyed(writer, "replay-auth-0002", Voucher("Ghi mới"))).StatusCode);
        var replayRevoked = await Keyed(writer, key, Voucher("Ghi một lần"));
        Assert.Equal(HttpStatusCode.Forbidden, replayRevoked.StatusCode);
        Assert.False(replayRevoked.Headers.Contains("Idempotent-Replay"));
        Assert.DoesNotContain("Ghi một lần", await replayRevoked.Content.ReadAsStringAsync());
        Assert.Equal((HttpStatusCode)403, (await Keyed(writer, key, Voucher("Nội dung khác"))).StatusCode);   // không lộ cả việc khóa đã dùng (422)
        Assert.Equal(1, await Total());

        // Cấp lại quyền → nhận lại phản hồi cũ, vẫn không ghi thêm.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = wId, companyId = company, roleCode = "GL_ACCOUNTANT" })).StatusCode);
        Assert.Equal(firstBody, await (await Keyed(writer, key, Voucher("Ghi một lần"))).Content.ReadAsStringAsync());
        Assert.Equal(1, await Total());

        // Mất mọi vai trò tại công ty → 403.
        foreach (var role in new[] { "GL_ACCOUNTANT", "INTERNAL_AUDITOR" })
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/users/{wId}/revoke", new { companyId = company, roleCode = role, reason = "kiểm thử R02" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Keyed(writer, key, Voucher("Ghi một lần"))).StatusCode);

        // Đăng xuất → phiên cũ gửi lại → 401 (giữ nguyên hành vi hiện có).
        Assert.Equal(HttpStatusCode.NoContent, (await writer.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Keyed(writer, key, Voucher("Ghi một lần"))).StatusCode);
        Assert.Equal(1, await Total());
        _ = setupId;
    }

    [Fact]
    public async Task LegacyRecordWithoutPermissionMetadata_NeverReplaysPayload_AndNeverWritesAgain()
    {
        var dbPath = Path.Combine(TestHost.Root, $"idem-legacy-{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(TestHost.Root);
        using var pg = TestHost.PostgresServer is null ? null : ScratchPostgresDatabase.Create();
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Hak:Environment", "Test");
            b.UseSetting("Hak:LoginRateLimitPerMinute", "0");
            if (pg is null) b.UseSetting("Hak:DatabasePath", dbPath);
            else { b.UseSetting("Hak:Provider", "PostgreSQL"); b.UseSetting("ConnectionStrings:Hak", pg.ConnectionString); }
        });
        var anon = f.CreateClient();
        await Json(await anon.PostAsJsonAsync("/api/setup/bootstrap", new { userName = "admin", fullName = "Admin", password = Pw }));
        var admin = As(f, await Login(anon, "admin"));
        var regime = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/regime-versions", new
        {
            regimeCode = "TEST-REGIME", regimeName = "Kiểm thử", versionCode = "TEST-1", effectiveFrom = "2020-01-01", effectiveTo = (string?)null,
            sources = new[] { new { ruleGroup = "TEST", documentNo = "TEST-FIXTURE" } },
        })))["id"]!;
        var company = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/companies",
            new { code = "IDL01", name = "Công ty Idem", functionalCurrency = "VND", regimeVersionId = regime })))["id"]!;
        async Task<string> NewUser(string name, params string[] roles)
        {
            var id = await FirstLogin.CreateUserAsync(admin, anon, name, name, Pw);
            foreach (var role in roles)
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = id, companyId = company, roleCode = role })).StatusCode);
            return id;
        }
        var setupId = await NewUser("setup", "CHIEF_ACCOUNTANT", "ADMIN");
        var wId = await NewUser("writer", "GL_ACCOUNTANT");
        var setup = As(f, await Login(anon, "setup"), company);
        await Json(await setup.PostAsJsonAsync("/api/fiscal-years", new { code = "2026", startDate = "2026-01-01", endDate = "2026-12-31" }));
        var cash = (string)(await Json(await setup.PostAsJsonAsync("/api/accounts", new { code = "CASH", name = "Tiền mặt" })))["id"]!;
        var rev = (string)(await Json(await setup.PostAsJsonAsync("/api/accounts", new { code = "REV", name = "Doanh thu" })))["id"]!;

        var writerToken = await Login(anon, "writer");
        var writer = As(f, writerToken, company);
        object Voucher(string description) => new
        {
            voucherType = "GJ", voucherDate = "2026-04-02", postingDate = "2026-04-02", description,
            lines = new object[] { new { accountId = cash, side = "D", amount = "1000" }, new { accountId = rev, side = "C", amount = "1000" } },
        };
        async Task<HttpResponseMessage> Keyed(HttpClient c, string key, object payload)
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, "/api/vouchers") { Content = JsonContent.Create(payload) };
            msg.Headers.Add("Idempotency-Key", key);
            return await c.SendAsync(msg);
        }
        async Task<int> Total() => (int)(await Json(await setup.GetAsync("/api/vouchers")))["total"]!;

        var key = "replay-auth-0001";
        var first = await Keyed(writer, key, Voucher("Ghi một lần"));
        var firstBody = await first.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(1, await Total());

        // Còn đủ quyền: nhận lại đúng phản hồi cũ, không ghi thêm; cùng khóa khác nội dung → 422.
        var replayOk = await Keyed(writer, key, Voucher("Ghi một lần"));
        Assert.Equal(firstBody, await replayOk.Content.ReadAsStringAsync());
        Assert.True(replayOk.Headers.Contains("Idempotent-Replay"));
        Assert.Equal((HttpStatusCode)422, (await Keyed(writer, key, Voucher("Nội dung khác"))).StatusCode);
        Assert.Equal(1, await Total());

        // Simulate a cache row preserved by upgrading from before Phase17: the new nullable permission column is NULL.
        using (var legacyScope = f.Services.CreateScope())
        {
            var legacyDb = legacyScope.ServiceProvider.GetRequiredService<Hak.Data.HakDbContext>();
            await legacyDb.IdempotencyRecords.Where(r => r.Key == key)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.RequiredPermissions, (string?)null));
        }
        // Thu hồi quyền ghi nhưng vẫn còn vai trò chỉ đọc tại công ty (INTERNAL_AUDITOR: xem + kiểm toán).
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = wId, companyId = company, roleCode = "INTERNAL_AUDITOR" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/admin/users/{wId}/revoke", new { companyId = company, roleCode = "GL_ACCOUNTANT", reason = "kiểm thử R02" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await writer.GetAsync("/api/vouchers")).StatusCode);                  // vẫn xem được
        Assert.Equal(HttpStatusCode.Forbidden, (await Keyed(writer, "replay-auth-0002", Voucher("Ghi mới"))).StatusCode);
        // Bản ghi cũ không có siêu dữ liệu quyền: không trả payload đã lưu, không chạy lại thao tác ghi; trả mã yêu cầu đối soát.
        foreach (var payload in new[] { Voucher("Ghi một lần"), Voucher("Nội dung khác") })
        {
            var legacy = await Keyed(writer, key, payload);
            var text = await legacy.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, legacy.StatusCode);
            Assert.False(legacy.Headers.Contains("Idempotent-Replay"));
            Assert.Contains("IDEMPOTENCY_LEGACY_RECORD", text);
            Assert.DoesNotContain("Ghi một lần", text);
            Assert.DoesNotContain(firstBody, text);
        }
        Assert.Equal(1, await Total());

        // Cấp lại quyền ghi: bản ghi cũ vẫn không được phát lại (không biết nó đã đòi quyền gì) và vẫn không ghi thêm.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = wId, companyId = company, roleCode = "GL_ACCOUNTANT" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Keyed(writer, key, Voucher("Ghi một lần"))).StatusCode);
        Assert.Equal(1, await Total());

        // Khóa mới sau nâng cấp hoạt động bình thường và có siêu dữ liệu quyền để phát lại an toàn.
        var fresh = await Keyed(writer, "replay-auth-0003", Voucher("Ghi sau nâng cấp"));
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        Assert.Equal(await fresh.Content.ReadAsStringAsync(), await (await Keyed(writer, "replay-auth-0003", Voucher("Ghi sau nâng cấp"))).Content.ReadAsStringAsync());
        Assert.Equal(2, await Total());

        // V13 10.4: hiệu lực khóa do tuổi bản ghi quyết định, không do tác vụ dọn dẹp chạy sớm hay muộn.
        var worker = f.Services.GetRequiredService<Hak.Api.IdempotencyCleanupWorker>();
        async Task Age(TimeSpan age)
        {
            using var scope = f.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<Hak.Data.HakDbContext>().IdempotencyRecords.Where(r => r.Key == "replay-auth-0003").ExecuteUpdateAsync(x => x.SetProperty(r => r.CreatedAt, DateTime.UtcNow - age));
        }
        await Age(Hak.Api.IdempotencyMiddleware.Retention - TimeSpan.FromMinutes(5));
        Assert.Equal(0, await worker.RunOnceAsync());                                                          // còn hạn: không dọn, vẫn phát lại
        Assert.True((await Keyed(writer, "replay-auth-0003", Voucher("Ghi sau nâng cấp"))).Headers.Contains("Idempotent-Replay"));
        await Age(Hak.Api.IdempotencyMiddleware.Retention + TimeSpan.FromMinutes(5));
        var expired = await Keyed(writer, "replay-auth-0003", Voucher("Ghi sau nâng cấp"));                   // quá hạn dù chưa dọn: coi như khóa mới
        Assert.Equal((HttpStatusCode.OK, false), (expired.StatusCode, expired.Headers.Contains("Idempotent-Replay")));
        Assert.Equal(3, await Total());
        await Age(Hak.Api.IdempotencyMiddleware.Retention + TimeSpan.FromMinutes(5));
        Assert.Equal(1, await worker.RunOnceAsync());
        _ = setupId;
    }
    /// <summary>
    /// Lệnh quản trị hệ thống không theo công ty (không gửi X-Company-Id): gửi lại cùng Idempotency-Key phải nhận lại đúng phản hồi cũ, không ghi lần hai.
    /// Trước bản sửa, lần phát lại đòi phiên theo công ty nên bị 403 dù thao tác đã ghi. Mất quyền quản trị hệ thống thì không phát lại.
    /// </summary>
    [Fact]
    public async Task SystemAdminCommands_ReplayWithoutCompanyHeader_AndRecheckAdminRight()
    {
        var dbPath = Path.Combine(TestHost.Root, $"idem-admin-{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(TestHost.Root);
        using var pg = TestHost.PostgresServer is null ? null : ScratchPostgresDatabase.Create();
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Hak:Environment", "Test");
            b.UseSetting("Hak:LoginRateLimitPerMinute", "0");
            if (pg is null) b.UseSetting("Hak:DatabasePath", dbPath);
            else { b.UseSetting("Hak:Provider", "PostgreSQL"); b.UseSetting("ConnectionStrings:Hak", pg.ConnectionString); }
        });
        var anon = f.CreateClient();
        var adminId = (string)(await Json(await anon.PostAsJsonAsync("/api/setup/bootstrap", new { userName = "admin", fullName = "Admin", password = Pw })))["id"]!;
        var admin = As(f, await Login(anon, "admin"));
        async Task<HttpResponseMessage> Keyed(string path, string key, object payload)
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(payload) };
            msg.Headers.Add("Idempotency-Key", key);
            return await admin.SendAsync(msg);
        }
        async Task<string> Twice(string path, string key, object payload, HttpStatusCode expected)
        {
            var first = await Keyed(path, key, payload);
            var body = await first.Content.ReadAsStringAsync();
            Assert.True(first.StatusCode == expected, $"{path}: {(int)first.StatusCode} {body}");
            Assert.False(first.Headers.Contains("Idempotent-Replay"));
            var again = await Keyed(path, key, payload);
            Assert.True(again.StatusCode == expected, $"{path} (gửi lại): {(int)again.StatusCode} {await again.Content.ReadAsStringAsync()}");
            Assert.True(again.Headers.Contains("Idempotent-Replay"), path);
            Assert.Equal(body, await again.Content.ReadAsStringAsync());
            return body;
        }
        int CompaniesCount(JsonNode list) => list.AsArray().Count;

        var regimeBody = await Twice("/api/admin/regime-versions", "adm-regime-0001", new
        {
            regimeCode = "TEST-REGIME", regimeName = "Kiểm thử", versionCode = "TEST-1", effectiveFrom = "2020-01-01", effectiveTo = (string?)null,
            sources = new[] { new { ruleGroup = "TEST", documentNo = "TEST-FIXTURE" } },
        }, HttpStatusCode.OK);
        var regime = (string)JsonNode.Parse(regimeBody)!["id"]!;
        var company = (string)JsonNode.Parse(await Twice("/api/admin/companies", "adm-company-0001",
            new { code = "IDA01", name = "Công ty Idem", functionalCurrency = "VND", regimeVersionId = regime }, HttpStatusCode.OK))!["id"]!;
        Assert.Equal(1, CompaniesCount(await Json(await admin.GetAsync("/api/admin/companies"))));
        await Twice($"/api/admin/companies/{company}/solo-owner", "adm-solo-0001", new { allowSelfApproval = true }, HttpStatusCode.NoContent);
        await Twice("/api/admin/roles", "adm-role-0001", new { code = "IDEM_VIEW", name = "Chỉ xem", permissions = new[] { "voucher.view" } }, HttpStatusCode.NoContent);
        await Twice("/api/currencies", "adm-currency-0001", new { code = "THB", name = "Baht Thái", decimalPlaces = 2 }, HttpStatusCode.OK);
        var userId = await FirstLogin.CreateUserAsync(admin, anon, "viewer", "viewer", Pw);
        await Twice("/api/admin/grants", "adm-grant-0001", new { userId, companyId = company, roleCode = "IDEM_VIEW" }, HttpStatusCode.NoContent);

        // Cùng khóa khác nội dung vẫn 422; mất quyền quản trị hệ thống thì không phát lại phản hồi cũ.
        Assert.Equal((HttpStatusCode)422, (await Keyed("/api/currencies", "adm-currency-0001", new { code = "LAK", name = "Kíp Lào", decimalPlaces = 0 })).StatusCode);
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Hak.Data.HakDbContext>();
            var id = Guid.Parse(adminId);
            Assert.Equal(1, await db.Currencies.CountAsync(c => c.Code == "THB"));
            Assert.Equal(1, await db.Roles.CountAsync(r => r.Code == "IDEM_VIEW"));
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsSystemAdmin, false));
        }
        var revoked = await Keyed("/api/currencies", "adm-currency-0001", new { code = "THB", name = "Baht Thái", decimalPlaces = 2 });
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        Assert.False(revoked.Headers.Contains("Idempotent-Replay"));
    }
}
