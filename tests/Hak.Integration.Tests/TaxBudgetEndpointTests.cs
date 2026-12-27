using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hak.Integration.Tests;

/// <summary>API của đợt thuế, phân bổ, ngân sách gọi qua HTTP: enum dạng chữ, nút ghi bắt buộc gửi dấu lần xem, bản ghi sửa được bắt buộc phiên bản, không lộ dữ liệu công ty khác.</summary>
public class TaxBudgetEndpointTests
{
    private const string Pw = "Api-Password-123";

    private static async Task<JsonNode?> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {body}");
        return string.IsNullOrEmpty(body) ? null : JsonNode.Parse(body);
    }

    [Fact]
    public async Task TaxBudgetApis_OverHttp_SpeakText_RequireSeenState_AndStayInTheirCompany()
    {
        var dbPath = Path.Combine(TestHost.Root, $"taxbudget-{Guid.NewGuid():N}.db");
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
        async Task<HttpClient> As(string user, string? company = null)
        {
            var c = f.CreateClient();
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)(await Json(await anon.PostAsJsonAsync("/api/auth/login", new { userName = user, password = Pw })))!["token"]!);
            if (company is not null) c.DefaultRequestHeaders.Add("X-Company-Id", company);
            return c;
        }
        var admin = await As("admin");
        var regime = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/regime-versions", new
        {
            regimeCode = "TEST-REGIME", regimeName = "Kiểm thử", versionCode = "TEST-1", effectiveFrom = "2020-01-01", effectiveTo = (string?)null,
            sources = new[] { new { ruleGroup = "TEST", documentNo = "TEST-FIXTURE" } },
        })))!["id"]!;
        var uid = await FirstLogin.CreateUserAsync(admin, anon, "ktt", "KTT", Pw);
        async Task<string> Company(string code)
        {
            var id = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/companies", new { code, name = $"Công ty {code}", functionalCurrency = "VND", regimeVersionId = regime })))!["id"]!;
            foreach (var role in new[] { "CHIEF_ACCOUNTANT", "ADMIN" })
                Assert.True((await admin.PostAsJsonAsync("/api/admin/grants", new { userId = uid, companyId = id, roleCode = role })).IsSuccessStatusCode);
            return id;
        }
        var (one, two) = (await Company("TBA01"), await Company("TBA02"));
        var c = await As("ktt", one);
        var other = await As("ktt", two);
        async Task<string> Id(string url, object body) => (string)(await Json(await c.PostAsJsonAsync(url, body)))!["id"]!;

        await Id("/api/fiscal-years", new { code = "2026", startDate = "2026-01-01", endDate = "2026-12-31" });
        var expense = await Id("/api/accounts", new { code = "CPDV", name = "Chi phí dịch vụ" });
        var year = (string)(await Json(await c.GetAsync("/api/periods")))!.AsArray()[0]!["fiscalYearId"]!;

        // Bộ phận: thêm, sửa phải gửi phiên bản đang thấy; công ty khác không thấy.
        var center = await Id("/api/cost-centers", new { code = "NM1", name = "Nhà máy 1" });
        var listed = (await Json(await c.GetAsync("/api/cost-centers")))!.AsArray().Single()!;
        Assert.Equal(0, (int)listed["level"]!);
        Assert.False((await c.PutAsJsonAsync($"/api/cost-centers/{center}", new { code = "NM1", name = "Đổi tên", rowVersion = (long)listed["rowVersion"]! + 5 })).IsSuccessStatusCode);
        await Json(await c.PutAsJsonAsync($"/api/cost-centers/{center}", new { code = "NM1", name = "Nhà máy nước số 1", rowVersion = (long)listed["rowVersion"]! }));
        Assert.Empty((await Json(await other.GetAsync("/api/cost-centers")))!.AsArray());

        // Ngân sách: trạng thái và chế độ kiểm soát trả dạng chữ; chưa duyệt thì không so sánh (null, không phải bảng số 0).
        var budget = await Id("/api/budgets", new { fiscalYearId = year, name = "Ngân sách 2026", lines = new[] { new { accountId = expense, amount = "1000000", costCenterId = center } } });
        var b = (await Json(await c.GetAsync("/api/budgets")))!.AsArray().Single()!;
        Assert.Equal("Draft", (string)b["status"]!);
        Assert.Equal("Warn", (string)(await Json(await c.GetAsync("/api/budgets/control")))!["control"]!);
        Assert.Null((await Json(await c.GetAsync($"/api/budgets/actual?fiscalYearId={year}")))!["comparison"]);
        Assert.False((await c.PostAsJsonAsync($"/api/budgets/{budget}/submit", new { rowVersion = (long)b["rowVersion"]! + 1 })).IsSuccessStatusCode, "phiên bản cũ thì từ chối");
        await Json(await c.PostAsJsonAsync($"/api/budgets/{budget}/submit", new { rowVersion = (long)b["rowVersion"]! }));
        Assert.False((await other.GetAsync($"/api/budgets/actual?fiscalYearId={year}")).IsSuccessStatusCode, "năm tài chính của công ty khác");
        var excess = (await Json(await c.PostAsJsonAsync("/api/budgets/check", new { date = "2026-03-10", lines = new[] { new { accountId = expense, amount = "2000000", costCenterId = center } } })))!.AsArray();
        Assert.Empty(excess);   // chưa duyệt thì chưa có hạn mức

        // Nút ghi thiếu dấu của lần xem trước thì bị từ chối, kể cả khi số liệu không đổi.
        var period = (string)(await Json(await c.GetAsync("/api/periods")))!.AsArray()[0]!["id"]!;
        var preview = (await Json(await c.GetAsync($"/api/deferred/preview?periodId={period}")))!;
        Assert.False(string.IsNullOrEmpty((string)preview["fingerprint"]!));
        Assert.False((await c.PostAsJsonAsync("/api/deferred/runs", new { periodId = period })).IsSuccessStatusCode);
        Assert.False((await c.PostAsJsonAsync("/api/vat/offset", new { periodId = period })).IsSuccessStatusCode);
        Assert.False((await c.PostAsJsonAsync("/api/resource-tax/voucher", new { periodId = period })).IsSuccessStatusCode);

        // Ngưỡng tiền mặt và gợi ý B4: ngưỡng do người dùng khai; gợi ý trả lời kèm ghi chú khi chưa đủ thiết lập.
        await Id("/api/tax/cit-suggestions/thresholds", new { effectiveFrom = "2025-07-01", amount = "5000000", legalBasis = "Ngưỡng theo quy định đang áp dụng" });
        Assert.Single((await Json(await c.GetAsync("/api/tax/cit-suggestions/thresholds")))!.AsArray());
        Assert.Empty((await Json(await other.GetAsync("/api/tax/cit-suggestions/thresholds")))!.AsArray());
        var suggestions = (await Json(await c.GetAsync("/api/tax/cit-suggestions?year=2026")))!;
        Assert.Equal("B4", (string)suggestions["indicator"]!);
        Assert.Contains(suggestions["notes"]!.AsArray(), n => ((string)n!).Contains("TAX_PENALTY_EXPENSE"));

        // Danh mục thuế ngành rỗng thì trả mảng rỗng, không lỗi; thuế nhà thầu từ chối tỷ lệ ngoài 0..100.
        Assert.Empty((await Json(await c.GetAsync("/api/resource-tax/sources")))!.AsArray());
        Assert.Empty((await Json(await c.GetAsync("/api/withholding-tax/terms")))!.AsArray());
        var supplier = await Id("/api/partners", new { code = "NT01", name = "Nhà thầu nước ngoài", roles = "Supplier", taxCode = (string?)null });
        Assert.False((await c.PostAsJsonAsync("/api/withholding-tax/terms", new { partnerId = supplier, contractNo = "HĐ1", description = "Bản quyền", method = "Net", vatPercent = "120", citPercent = "10", expenseAccountId = expense, legalBasis = "Hợp đồng" })).IsSuccessStatusCode);
        var term = await Id("/api/withholding-tax/terms", new { partnerId = supplier, contractNo = "HĐ1", description = "Bản quyền", method = "Net", vatPercent = "5", citPercent = "10", expenseAccountId = expense, legalBasis = "Hợp đồng" });
        Assert.Equal("Net", (string)(await Json(await c.GetAsync("/api/withholding-tax/terms")))!.AsArray().Single()!["method"]!);
        Assert.NotEmpty(term);
    }
}
