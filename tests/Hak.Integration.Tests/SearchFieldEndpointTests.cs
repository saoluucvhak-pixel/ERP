using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hak.Integration.Tests;

/// <summary>
/// Đợt 3 tìm kiếm, bộ lọc (28/12/2026): ô tìm ở máy chủ hiểu OR, NOT (-từ), ngoặc, trường kh:, tk:, vt:, so:. Tài khoản và đối tượng trên chứng từ phải đúng
/// trên cùng một dòng; danh sách không nhận trường nào thì báo lỗi rõ. Đợt 4: tìm nhanh dữ liệu theo quyền. Chạy trên SQLite và PostgreSQL (HAK_TEST_PG).
/// </summary>
public class SearchFieldEndpointTests
{
    private const string Pw = "Api-Password-123";

    private static async Task<JsonNode> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    [Fact]
    public async Task OrNotAndFields_FilterServerLists_AccountAndPartnerOnTheSameVoucherLine()
    {
        var dbPath = Path.Combine(TestHost.Root, $"search3-{Guid.NewGuid():N}.db");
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
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)(await Json(await anon.PostAsJsonAsync("/api/auth/login", new { userName = user, password = Pw })))["token"]!);
            if (company is not null) c.DefaultRequestHeaders.Add("X-Company-Id", company);
            return c;
        }
        var admin = await As("admin");
        var regime = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/regime-versions", new
        {
            regimeCode = "TEST-REGIME", regimeName = "Kiểm thử", versionCode = "TEST-1", effectiveFrom = "2020-01-01", effectiveTo = (string?)null,
            sources = new[] { new { ruleGroup = "TEST", documentNo = "TEST-FIXTURE" } },
        })))["id"]!;
        var uid = await FirstLogin.CreateUserAsync(admin, anon, "ktt", "KTT", Pw);
        var company = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/companies", new { code = "SRC03", name = "Công ty SRC03", functionalCurrency = "VND", regimeVersionId = regime })))["id"]!;
        foreach (var role in new[] { "CHIEF_ACCOUNTANT", "ADMIN" })
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = uid, companyId = company, roleCode = role })).StatusCode);
        var c = await As("ktt", company);
        async Task<JsonNode> Post(string url, object body) => await Json(await c.PostAsJsonAsync(url, body));
        async Task<string> Id(string url, object body) => (string)(await Post(url, body))["id"]!;
        static string Q(string text) => Uri.EscapeDataString(text);

        await Id("/api/fiscal-years", new { code = "2026", startDate = "2026-01-01", endDate = "2026-12-31" });
        await Id("/api/accounts", new { code = "156", name = "Hàng hóa" });
        var bank = await Id("/api/accounts", new { code = "1121", name = "Tiền gửi ngân hàng", isPostable = true, balanceDisplay = "Net", openItemNature = "None", cashKind = "Bank", negativeBalancePolicy = "None" });
        var ar = await Id("/api/accounts", new { code = "1311", name = "Phải thu khách hàng", requiresPartner = true, openItemNature = "Receivable" });
        var rev = await Id("/api/accounts", new { code = "5111", name = "Doanh thu bán hàng" });
        var kha = await Id("/api/partners", new { code = "KHA", name = "Gỗ Đại Phát", roles = "Customer, Supplier", taxCode = (string?)null });
        var khb = await Id("/api/partners", new { code = "KHB", name = "Hoàng Anh", roles = "Customer, Supplier", taxCode = (string?)null });
        var keo = await Id("/api/items", new { code = "KEO", name = "Dăm gỗ keo", unit = "MT", inventoryAccountCode = "156" });
        var bach = await Id("/api/items", new { code = "BD", name = "Dăm bạch đàn", unit = "MT", inventoryAccountCode = "156" });

        // Chứng từ 1: dòng 1311 của KHA. Chứng từ 2: dòng 1311 của KHB, dòng ngân hàng ghi KHA (KHA và 1311 có trên chứng từ nhưng không cùng dòng).
        await Id("/api/vouchers", new { voucherType = "GJ", voucherDate = "2026-03-10", postingDate = "2026-03-10", description = "Bán dăm keo",
            lines = new object[] { new { accountId = ar, partnerId = kha, side = "D", amount = "100000000" }, new { accountId = rev, side = "C", amount = "100000000" } } });
        await Id("/api/vouchers", new { voucherType = "GJ", voucherDate = "2026-03-11", postingDate = "2026-03-11", description = "Bán dăm bạch đàn",
            lines = new object[] { new { accountId = ar, partnerId = khb, side = "D", amount = "700000000" }, new { accountId = bank, partnerId = kha, side = "C", amount = "700000000" } } });
        async Task<string[]> Texts(string url) => (await Json(await c.GetAsync(url)))["items"]!.AsArray().Select(x => (string)x!["description"]!).Order().ToArray();
        string V(string q) => $"/api/vouchers?newest=true&take=50&text={Q(q)}";
        Assert.Equal(["Bán dăm keo"], await Texts(V("tk:131 kh:KHA")));
        Assert.Equal(["Bán dăm bạch đàn"], await Texts(V("tk:131 kh:\"hoang anh\"")));
        Assert.Equal(["Bán dăm bạch đàn", "Bán dăm keo"], await Texts(V("tk:131 kh:KHA OR kh:KHB")));
        Assert.Empty(await Texts(V("-kh:KHA")));                                       // cả hai chứng từ đều có một dòng của KHA
        Assert.Equal(["Bán dăm keo"], await Texts(V("tk:5111")));
        Assert.Equal(["Bán dăm bạch đàn"], await Texts(V("tk:\"ngan hang\" >500tr")));
        Assert.Equal(["Bán dăm keo"], await Texts(V("keo OR xang -bach")));
        Assert.Equal(["Bán dăm bạch đàn", "Bán dăm keo"], await Texts(V("(keo OR bach) dam")));

        // Đơn hàng: đối tượng ở đầu đơn, vật tư từng dòng.
        object Order(string partner, string text, params string[] items) => new { kind = "Sales", partnerId = partner, orderDate = "2026-03-12", description = text,
            lines = items.Select(i => new { itemId = i, quantity = "10", unitPrice = "100000", basis = "Quantity" }).ToArray() };
        await Id("/api/orders", Order(kha, "Đơn một", keo));
        await Id("/api/orders", Order(khb, "Đơn hai", keo, bach));
        string O(string q) => $"/api/orders?kind=Sales&page=1&pageSize=50&search={Q(q)}";
        Assert.Equal(["Đơn hai", "Đơn một"], await Texts(O("vt:keo")));
        Assert.Equal(["Đơn hai"], await Texts(O("vt:keo -kh:KHA")));
        Assert.Equal(["Đơn một"], await Texts(O("kh:dai vt:keo")));
        Assert.Empty(await Texts(O("vt:keo vt:bach")));                                 // hai vật tư khác nhau không thể cùng một dòng
        Assert.Equal(["Đơn hai"], await Texts(O("vt:keo vt:bach OR so:zzz")));         // vt:keo và (vt:bach hoặc số chứng từ có "zzz"): nhánh có so: xét trên cả đơn
        Assert.Equal(["Đơn hai"], await Texts(O("vt:bach")));

        // Lệnh thanh toán chỉ có đối tượng; tài khoản thì báo lỗi rõ, không lặng lẽ ra rỗng.
        await Id("/api/payment-orders", new { bankAccountId = bank, partnerId = khb, amount = "1000000", requestedDate = "2026-03-10", description = "Trả Hoàng Anh", beneficiaryAccountNo = "0011002200", beneficiaryBank = "VCB" });
        Assert.Equal(["Trả Hoàng Anh"], await Texts($"/api/payment-orders/page?skip=0&take=50&text={Q("kh:KHB")}"));
        foreach (var url in new[] { $"/api/payment-orders/page?skip=0&take=50&text={Q("tk:131")}", O("tk:131"), V("vt:keo"), V("(keo"), V("keo OR") })
        {
            var r = await c.GetAsync(url);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);   // lỗi dữ liệu nhập như các điều kiện số tiền sai
        }
        Assert.Contains("không lọc theo tài khoản", await (await c.GetAsync(O("tk:131"))).Content.ReadAsStringAsync());

        // ---- Đợt 4: tìm nhanh Ctrl+K tìm cả dữ liệu, theo quyền xem của từng danh sách.
        await Id("/api/partners", new { code = "NV01", name = "Nhân viên Đại Phát", roles = "Employee", taxCode = (string?)null });
        async Task<JsonNode> Quick(HttpClient who, string q) => await Json(await who.GetAsync($"/api/quick-search?q={Q(q)}"));
        static string[] Codes(JsonNode r, string kind) => r[kind] is JsonObject g ? g["items"]!.AsArray().Select(x => (string)x!["code"]!).ToArray() : [];
        var all = await Quick(c, "dai phat");
        Assert.Equal(["KHA", "NV01"], Codes(all, "partners"));
        Assert.Equal(new[] { "BD", "KEO" }, Codes(await Quick(c, "dam"), "items").Order().ToArray());
        Assert.Equal(["1311"], Codes(await Quick(c, "131"), "accounts"));                    // số hiệu chỉ khớp từ đầu
        Assert.Empty(Codes(await Quick(c, "311"), "accounts"));
        Assert.Equal(2, Codes(await Quick(c, "ban dam"), "vouchers").Length);
        var byWord = await Quick(c, "keo");
        Assert.Single(Codes(byWord, "vouchers"));
        Assert.Equal("Bán dăm keo", (string)byWord["vouchers"]!["items"]![0]!["name"]!);
        Assert.Null(all["error"]);
        Assert.NotNull((await Quick(c, "(keo"))["error"]);                                     // truy vấn sai: báo, không lỗi 4xx
        Assert.Null((await Quick(c, "k"))["partners"]);                                        // một chữ: không tìm

        // Đề nghị mua hàng (29/12/2026): tìm theo số, lý do, bộ phận và vật tư trên dòng.
        var dn = await Post("/api/cycles/procurement/requests", new { requestDate = "2026-03-12", neededDate = "2026-03-20", reason = "Bổ sung dăm cho lò sấy", department = "Phân xưởng",
            lines = new[] { new { itemId = keo, quantity = "5", estimatedPrice = "1000000" } } });
        var dnNo = (string)(await Json(await c.GetAsync($"/api/cycles/procurement/requests/{(string)dn["id"]!}")))["number"]!;
        Assert.Equal([dnNo], Codes(await Quick(c, "lo say"), "requests"));
        Assert.Equal([dnNo], Codes(await Quick(c, "phan xuong"), "requests"));
        Assert.Equal([dnNo], Codes(await Quick(c, "keo"), "requests"));                         // vật tư trên dòng
        Assert.Equal([dnNo], Codes(await Quick(c, dnNo), "requests"));
        Assert.Empty(Codes(await Quick(c, "bach dan"), "requests"));
        // Bộ phận chọn theo trung tâm chi phí (chữ bộ phận để trống): tìm được theo mã, tên trung tâm chi phí.
        var center = await Id("/api/cost-centers", new { code = "TBD9", name = "Tổ bảo dưỡng" });
        var dn2 = await Post("/api/cycles/procurement/requests", new { requestDate = "2026-03-13", neededDate = "2026-03-21", reason = "Thay quạt hút", costCenterId = center,
            lines = new[] { new { itemId = keo, quantity = "1", estimatedPrice = "500000" } } });
        var dn2No = (string)(await Json(await c.GetAsync($"/api/cycles/procurement/requests/{(string)dn2["id"]!}")))["number"]!;
        Assert.Equal([dn2No], Codes(await Quick(c, "bao duong"), "requests"));
        Assert.Equal([dn2No], Codes(await Quick(c, "TBD9"), "requests"));
        Assert.Empty(Codes(await Quick(c, "phan xuong quat"), "requests"));

        // Thủ kho (chỉ quyền phiếu kho): thấy khách hàng, nhà cung cấp, vật tư; không thấy nhân viên, chứng từ, hóa đơn, tài khoản.
        Assert.True((await admin.PostAsJsonAsync("/api/admin/roles", new { code = "KHO", name = "Thủ kho", permissions = new[] { "stock.document" } })).IsSuccessStatusCode);
        var kuid = await FirstLogin.CreateUserAsync(admin, anon, "kho", "Thủ kho", Pw);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = kuid, companyId = company, roleCode = "KHO" })).StatusCode);
        var kho = await Quick(await As("kho", company), "dai phat");
        Assert.Equal(["KHA"], Codes(kho, "partners"));
        foreach (var kind in new[] { "vouchers", "invoices", "accounts", "requests" }) Assert.Null(kho[kind]);
        Assert.Equal(2, Codes(await Quick(await As("kho", company), "dam"), "items").Length);
    }
}
