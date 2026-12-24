using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hak.Integration.Tests;

/// <summary>V13 mục 12: thư viện mẫu đi kèm lấy theo chế độ của năm tài chính (không lấy mẫu của chế độ khác), chỉ tạo bản nháp; hồ sơ chuyển chế độ qua API.</summary>
public class RegimeEndpointTests
{
    private const string Pw = "Api-Password-123";

    private static async Task<JsonNode> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    [Fact]
    public async Task Library_FollowsTheYearsRegime_AndConversionRunsThroughTheApi()
    {
        var dbPath = Path.Combine(TestHost.Root, $"regime-{Guid.NewGuid():N}.db");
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
        HttpClient As(string token, string? company = null)
        {
            var c = f.CreateClient();
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (company is not null) c.DefaultRequestHeaders.Add("X-Company-Id", company);
            return c;
        }
        async Task<string> Login(string user) => (string)(await Json(await anon.PostAsJsonAsync("/api/auth/login", new { userName = user, password = Pw })))["token"]!;
        var admin = As(await Login("admin"));
        async Task<string> Version(string code, string name, string version, string from) => (string)(await Json(await admin.PostAsJsonAsync("/api/admin/regime-versions", new
        {
            regimeCode = code, regimeName = name, versionCode = version, effectiveFrom = from, effectiveTo = (string?)null, sources = new[] { new { ruleGroup = "BCTC", documentNo = code } },
        })))["id"]!;
        var tt133 = await Version("TT133", "Doanh nghiệp nhỏ và vừa", "2016", "2017-01-01");
        var tt99 = await Version("TT99", "Chế độ kế toán doanh nghiệp", "2025", "2026-01-01");
        var company = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/companies", new { code = "NHO", name = "Công ty nhỏ", functionalCurrency = "VND", regimeVersionId = tt133 })))["id"]!;
        foreach (var user in new[] { "lap", "duyet", "xem" })
        {
            var id = await FirstLogin.CreateUserAsync(admin, anon, user, user, Pw);
            foreach (var role in user switch { "lap" => new[] { "ADMIN", "CHIEF_ACCOUNTANT" }, "duyet" => ["ADMIN", "CHIEF_ACCOUNTANT"], _ => ["INTERNAL_AUDITOR"] })
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = id, companyId = company, roleCode = role })).StatusCode);
        }
        var lap = As(await Login("lap"), company); var duyet = As(await Login("duyet"), company); var xem = As(await Login("xem"), company);
        await Json(await lap.PostAsJsonAsync("/api/fiscal-years", new { code = "2025", startDate = "2025-01-01", endDate = "2025-12-31" }));

        // ---- Thư viện mẫu: năm TT133 chỉ có mẫu DNN, nạp thành bản nháp, nạp lại không tạo thêm phiên bản.
        var lib = await Json(await xem.GetAsync("/api/report-library?date=2025-06-30"));
        Assert.Equal("TT133", (string)lib["family"]!);
        var codes = lib["forms"]!.AsArray().Select(x => (string)x!["code"]!).ToList();
        Assert.Contains("B01B-DNN", codes); Assert.Contains("F01-DNN", codes);
        Assert.DoesNotContain(codes, c => c.EndsWith("-DN") || c.Contains("-DN-"));
        Assert.Equal("Encouraged", (string)lib["forms"]!.AsArray().Single(x => (string)x!["code"]! == "B03-DNN")!["duty"]!);
        Assert.Equal(HttpStatusCode.Forbidden, (await xem.PostAsJsonAsync("/api/report-library/load", new { date = "2025-06-30", codes = new[] { "B01B-DNN" } })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await lap.PostAsJsonAsync("/api/report-library/load", new { date = "2025-06-30", codes = new[] { "B02-DN" } })).StatusCode);
        var loaded = await Json(await lap.PostAsJsonAsync("/api/report-library/load", new { date = "2025-06-30", codes = new[] { "B01B-DNN", "B02-DNN" } }));
        Assert.Equal(2, loaded["created"]!.AsArray().Count);
        var again = await Json(await lap.PostAsJsonAsync("/api/report-library/load", new { date = "2025-06-30", codes = new[] { "B01B-DNN", "B02-DNN" } }));
        Assert.Equal((0, 2), (again["created"]!.AsArray().Count, again["skipped"]!.AsArray().Count));
        var defs = (await Json(await lap.GetAsync("/api/report-definitions"))).AsArray();
        Assert.Equal(2, defs.Count);
        Assert.All(defs, d => Assert.Equal("Draft", (string)d!["status"]!));   // không tự xác minh

        // ---- Bộ báo cáo: thiếu B09 thì nêu tên; B03 chỉ là khuyến khích, F01 chỉ khi gửi cơ quan thuế.
        var check = await Json(await xem.PostAsJsonAsync("/api/report-library/package-check", new { date = "2025-12-31", codes = new[] { "B01B-DNN", "B02-DNN" } }));
        Assert.Contains("B09-DNN", string.Join("|", check["missing"]!.AsArray().Select(x => (string)x!)));
        Assert.DoesNotContain("B03", string.Join("|", check["missing"]!.AsArray().Select(x => (string)x!)));
        Assert.Contains("B03-DNN", string.Join("|", check["hints"]!.AsArray().Select(x => (string)x!)));

        // ---- Danh mục tài khoản đề xuất theo chế độ, chỉ trả dữ liệu, không ghi vào sổ.
        var chart = (await Json(await xem.GetAsync("/api/regime-changes/chart?regime=TT133"))).AsArray();
        Assert.Contains(chart, r => (string)r!["code"]! == "1281");
        Assert.Empty((await Json(await lap.GetAsync("/api/accounts"))).AsArray());

        // ---- Chuyển chế độ: đề xuất → mô phỏng → lưu → người khác áp dụng.
        foreach (var p in (await Json(await duyet.GetAsync("/api/periods"))).AsArray())
        {
            var url = $"/api/periods/{(string)p!["id"]!}";
            var list = await Json(await duyet.GetAsync(url + "/close-checklist"));
            var confirm = list["items"]!.AsArray().Where(x => (string)x!["severity"]! == "Confirm").Select(x => new { code = (string)x!["code"]!, reason = "Công ty chưa phát sinh" });
            var r = await duyet.PostAsJsonAsync(url + "/lock", new { confirmations = confirm, fingerprint = (string?)list["fingerprint"] });
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync() + list.ToJsonString());
        }
        await Json(await lap.PostAsJsonAsync("/api/fiscal-years", new { code = "2026", startDate = "2026-01-01", endDate = "2026-12-31" }));
        var options = await Json(await xem.GetAsync("/api/regime-changes/options"));
        Assert.Equal(["TT133", "TT99"], options["versions"]!.AsArray().Select(v => (string)v!["code"]!).Order(StringComparer.Ordinal));
        var year = options["years"]!.AsArray().Single(y => (string)y!["code"]! == "2026")!;
        Assert.Equal("TT133", (string)year["regime"]!);
        var proposal = await Json(await lap.PostAsJsonAsync("/api/regime-changes/propose", new { toVersionId = tt99, fiscalYearId = (string)year["id"]! }));
        var input = new JsonObject
        {
            ["kind"] = "Conversion", ["toVersionId"] = tt99, ["fiscalYearId"] = (string)year["id"]!, ["basis"] = "Giám đốc quyết định", ["noticeNo"] = null, ["noticeDate"] = null, ["explanation"] = "Áp dụng TT99 từ 2026",
            ["chart"] = proposal["chart"]!.DeepClone(), ["map"] = new JsonArray(proposal["rows"]!.AsArray().Select(r => (JsonNode)new JsonObject { ["sourceCode"] = (string)r!["sourceCode"]!, ["targetCode"] = (string?)r["targetCode"] }).ToArray()),
        };
        var sim = await Json(await lap.PostAsJsonAsync("/api/regime-changes/simulate", input));
        Assert.True((bool)sim["canApply"]!, sim.ToJsonString());
        var saved = await Json(await lap.PostAsJsonAsync("/api/regime-changes", new { input, id = (string?)null, rowVersion = (long?)null }));
        var (id2, version) = ((string)saved["id"]!, (long)saved["rowVersion"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await duyet.PostAsJsonAsync($"/api/regime-changes/{id2}/apply", new { fingerprint = (string)sim["fingerprint"]! })).StatusCode);   // thiếu phiên bản
        Assert.False((await lap.PostAsJsonAsync($"/api/regime-changes/{id2}/apply", new { rowVersion = version, fingerprint = (string)sim["fingerprint"]! })).IsSuccessStatusCode);   // người lập tự áp dụng
        await Json(await duyet.PostAsJsonAsync($"/api/regime-changes/{id2}/apply", new { rowVersion = version, fingerprint = (string)sim["fingerprint"]! }));
        var row = (await Json(await xem.GetAsync("/api/regime-changes"))).AsArray().Single()!;
        Assert.Equal(("Applied", "duyet"), ((string)row["status"]!, (string)row["appliedBy"]!));
        Assert.True((bool)(await Json(await xem.GetAsync($"/api/regime-changes/{id2}")))["hashValid"]!);

        // Năm mới lấy mẫu DN, năm cũ vẫn lấy mẫu DNN.
        var lib99 = await Json(await xem.GetAsync("/api/report-library?date=2026-06-30"));
        Assert.Equal("TT99", (string)lib99["family"]!);
        var interim = lib99["forms"]!.AsArray().Single(f => (string)f!["code"]! == "B01A-DN")!;
        Assert.Equal(("Required", false), ((string)interim["duty"]!, (bool)interim["notGoingConcern"]!));
        Assert.Equal("TT133", (string)(await Json(await xem.GetAsync("/api/report-library?date=2025-06-30")))["family"]!);
    }
}
