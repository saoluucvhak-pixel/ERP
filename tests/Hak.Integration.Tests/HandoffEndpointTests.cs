using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hak.Integration.Tests;

/// <summary>Prompt 22/12/2026, P1-01 / P1-02 và mục 4: lưu nhiều bước là một lệnh nguyên tử; danh sách mở từ màn khác lọc được đúng tập hồ sơ; chạy lại tự khớp trên đúng sao kê đã nhập.</summary>
public class HandoffEndpointTests
{
    private const string Pw = "Api-Password-123";

    private static async Task<JsonNode> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    [Fact]
    public async Task MultiStepWrites_AreAtomic_AndListsAreFilterable()
    {
        var dbPath = Path.Combine(TestHost.Root, $"handoff-{Guid.NewGuid():N}.db");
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
        var admin = As((string)(await Json(await anon.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = Pw })))["token"]!);
        var regime = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/regime-versions", new
        {
            regimeCode = "TEST-REGIME", regimeName = "Kiểm thử", versionCode = "TEST-1", effectiveFrom = "2020-01-01", effectiveTo = (string?)null,
            sources = new[] { new { ruleGroup = "TEST", documentNo = "TEST-FIXTURE" } },
        })))["id"]!;
        var company = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/companies", new { code = "HND01", name = "Công ty chuyển nguồn", functionalCurrency = "VND", regimeVersionId = regime })))["id"]!;
        var uid = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/users", new { userName = "ktt", fullName = "KTT", password = Pw })))["id"]!;
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = uid, companyId = company, roleCode = "CHIEF_ACCOUNTANT" })).StatusCode);
        var ktt = As((string)(await Json(await anon.PostAsJsonAsync("/api/auth/login", new { userName = "ktt", password = Pw })))["token"]!, company);

        async Task<string> Account(string code, bool postable = true, string? parent = null, string cash = "None") => (string)(await Json(await ktt.PostAsJsonAsync("/api/accounts",
            new { code, name = $"TK {code}", parentCode = parent, isPostable = postable, requiresPartner = false, balanceDisplay = "Net", openItemNature = "None", cashKind = cash, negativeBalancePolicy = "None" })))["id"]!;
        await Account("GRP", postable: false);
        var acc = await Account("INV9");
        async Task<JsonNode> Get(string id) => (await Json(await ktt.GetAsync("/api/accounts"))).AsArray().Single(a => (string)a!["id"]! == id)!;
        object Edit(long? version, string name, string? parent, string? tags = null, string cash = "None") => new
        {
            rowVersion = version, name, isActive = true, reportTags = tags, parentCode = parent,
            attributes = new { requiresPartner = false, openItemNature = "None", cashKind = cash, negativeBalancePolicy = "None" },
        };

        // ---- P1-02: sửa tài khoản là một lệnh. Phần cuối hỏng thì phần tên không được đổi.
        var v0 = (long)(await Get(acc))["rowVersion"]!;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ktt.PutAsJsonAsync($"/api/accounts/{acc}/full", Edit(v0, "Tên mới", "KHONG-CO", "DH"))).StatusCode);
        var a = await Get(acc);
        Assert.Equal(("TK INV9", (string?)null, v0), ((string)a["name"]!, (string?)a["reportTags"], (long)a["rowVersion"]!));
        Assert.Equal(HttpStatusCode.NoContent, (await ktt.PutAsJsonAsync($"/api/accounts/{acc}/full", Edit(v0, "Tên mới", "GRP", "dh"))).StatusCode);
        a = await Get(acc);
        Assert.Equal(("Tên mới", "DH", true), ((string)a["name"]!, (string)a["reportTags"]!, (string?)a["parentId"] is not null));
        Assert.Equal(HttpStatusCode.Conflict, (await ktt.PutAsJsonAsync($"/api/accounts/{acc}/full", Edit(v0, "Máy khác", null))).StatusCode);   // màn mở từ trước, máy khác đã sửa
        Assert.Equal(HttpStatusCode.BadRequest, (await ktt.PutAsJsonAsync($"/api/accounts/{acc}/full", Edit(null, "Thiếu phiên bản", null))).StatusCode);

        // ---- P1-02: thêm vật tư kèm theo dõi độ khô trong cùng một lệnh.
        var item = (string)(await Json(await ktt.PostAsJsonAsync("/api/items", new { code = "DAM", name = "Dăm gỗ", unit = "MT", inventoryAccountCode = "INV9", tracksDryness = true })))["id"]!;
        Assert.True((bool)(await Json(await ktt.GetAsync("/api/items"))).AsArray().Single(i => (string)i!["id"]! == item)!["tracksDryness"]!);

        // ---- P1-01: danh sách theo nhiều trạng thái và theo đúng tập ID.
        Assert.Equal(0, (int)(await Json(await ktt.GetAsync("/api/vouchers?status=Submitted,Approved&take=1")))["total"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await ktt.GetAsync("/api/vouchers?status=Submitted,KhongCo")).StatusCode);
        Assert.Equal(0, (int)(await Json(await ktt.GetAsync($"/api/payment-orders/page?ids={Guid.NewGuid()},{Guid.NewGuid()}&status=Created")))["total"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await ktt.GetAsync("/api/payment-orders/page?ids=khong-phai-id")).StatusCode);

        // ---- mục 4: sao kê đã nhập giữ ID; chạy lại tự khớp không nhập lại; sao kê không tồn tại thì báo rõ, không trả "khớp 0".
        var bank = await Account("BANK9", cash: "Bank");
        var st = (string)(await Json(await ktt.PostAsJsonAsync("/api/bank-statements", new
        {
            bankAccountId = bank, fromDate = "2026-03-01", toDate = "2026-03-31", openingBalance = "0", closingBalance = "200", sourceName = "t3.csv", sourceContent = "t3",
            lines = new[] { new { transactionDate = "2026-03-02", amount = "100", bankReference = "", description = "Trùng ngày, trùng tiền" }, new { transactionDate = "2026-03-02", amount = "100", bankReference = "", description = "Trùng ngày, trùng tiền" } },
        })))["id"]!;
        for (var i = 0; i < 2; i++)
            Assert.Equal(2, (int)(await Json(await ktt.PostAsync($"/api/bank-statements/{st}/auto-match", null)))["unmatched"]!);
        var row = Assert.Single((await Json(await ktt.GetAsync($"/api/bank-statements?bankAccountId={bank}"))).AsArray())!;
        Assert.Equal((st, 2, 2), ((string)row["id"]!, (int)row["lines"]!, (int)row["openLines"]!));
        Assert.Equal(HttpStatusCode.NotFound, (await ktt.PostAsync($"/api/bank-statements/{Guid.NewGuid()}/auto-match", null)).StatusCode);
    }
}
