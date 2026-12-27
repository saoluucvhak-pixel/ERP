using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hak.Integration.Tests;

/// <summary>Danh sách mã trên đường dẫn: mã sai phải trả 400 kèm lời giải thích, không phải lỗi hệ thống 500.</summary>
public class QueryListTests
{
    private const string Pw = "Api-Password-123";

    [Fact]
    public async Task AMalformedAccountIdInTheAddress_IsABadRequest()
    {
        Directory.CreateDirectory(TestHost.Root);
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Hak:Environment", "Test");
            b.UseSetting("Hak:LoginRateLimitPerMinute", "0");
            b.UseSetting("Hak:DatabasePath", Path.Combine(TestHost.Root, $"api-{Guid.NewGuid():N}.db"));
        });
        var anon = f.CreateClient();
        static async Task<JsonNode> Json(HttpResponseMessage r) { Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}"); return JsonNode.Parse(await r.Content.ReadAsStringAsync())!; }
        await Json(await anon.PostAsJsonAsync("/api/setup/bootstrap", new { userName = "admin", fullName = "Admin", password = Pw }));
        var admin = f.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)(await Json(await anon.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = Pw })))["token"]!);
        var regime = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/regime-versions", new
        {
            regimeCode = "TEST-REGIME", regimeName = "Kiểm thử", versionCode = "TEST-1", effectiveFrom = "2020-01-01", effectiveTo = (string?)null,
            sources = new[] { new { ruleGroup = "TEST", documentNo = "TEST-FIXTURE" } },
        })))["id"]!;
        var company = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/companies", new { code = "QL01", name = "Công ty", functionalCurrency = "VND", regimeVersionId = regime })))["id"]!;
        var me = (string)(await Json(await admin.GetAsync("/api/me")))["id"]!;
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = me, companyId = company, roleCode = "CHIEF_ACCOUNTANT" })).StatusCode);
        admin.DefaultRequestHeaders.Add("X-Company-Id", company);

        foreach (var url in new[]
        {
            $"/api/vat/offset?periodId={Guid.NewGuid()}&inputAccounts=khong-phai-ma",
            $"/api/vat/offset?periodId={Guid.NewGuid()}&outputAccounts={Guid.NewGuid()},x",
            "/api/reports/special-journal-form?journal=CashReceipts&from=2026-01-01&to=2026-01-31&columns=abc",
        })
        {
            var r = await admin.GetAsync(url);
            var body = await r.Content.ReadAsStringAsync();
            Assert.True(r.StatusCode == HttpStatusCode.BadRequest, $"{url} → {(int)r.StatusCode}: {body}");
            Assert.Contains("không hợp lệ", (string)JsonNode.Parse(body)!["message"]!);
        }
    }
}
