using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hak.Integration.Tests;

/// <summary>Ô tìm và bộ lọc của đơn hàng, hóa đơn, phiếu kho, lệnh thanh toán chạy ở máy chủ trên toàn bộ dữ liệu; nhóm cha gồm nhóm con; không lấy dữ liệu công ty khác.</summary>
public class ListFilterEndpointTests
{
    private const string Pw = "Api-Password-123";

    private static async Task<JsonNode> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    [Fact]
    public async Task Lists_SearchAndFilter_TheWholeData_OnTheServer()
    {
        var dbPath = Path.Combine(TestHost.Root, $"filters-{Guid.NewGuid():N}.db");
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
        async Task<string> Company(string code)
        {
            var id = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/companies", new { code, name = $"Công ty {code}", functionalCurrency = "VND", regimeVersionId = regime })))["id"]!;
            foreach (var role in new[] { "CHIEF_ACCOUNTANT", "ADMIN" })
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = uid, companyId = id, roleCode = role })).StatusCode);
            return id;
        }
        var (one, two) = (await Company("LOC01"), await Company("LOC02"));
        var c = await As("ktt", one);
        var other = await As("ktt", two);

        async Task<string> Id(string url, object body, HttpClient? by = null) => (string)(await Json(await (by ?? c).PostAsJsonAsync(url, body)))["id"]!;
        async Task<string[]> Found(string url, HttpClient? by = null) => (await Json(await (by ?? c).GetAsync(url)))["items"]!.AsArray().Select(x => (string)x!["description"]!).Order(StringComparer.Ordinal).ToArray();
        static string Q(string text) => Uri.EscapeDataString(text);

        foreach (var y in new[] { 2025, 2026 }) await Id("/api/fiscal-years", new { code = $"{y}", startDate = $"{y}-01-01", endDate = $"{y}-12-31" });
        await Id("/api/accounts", new { code = "INV", name = "Hàng tồn kho" });
        var bank = await Id("/api/accounts", new { code = "BANK", name = "Ngân hàng", isPostable = true, balanceDisplay = "Net", openItemNature = "None", cashKind = "Bank", negativeBalancePolicy = "None" });
        // Cây nhóm: Miền Trung có nhóm con Đà Nẵng; khách A được xếp ngay lúc thêm.
        var mien = await Id("/api/groups", new { domain = "Partner", code = "MT", name = "Miền Trung" });
        var dn = await Id("/api/groups", new { domain = "Partner", code = "MT-DN", name = "Đà Nẵng", parentId = mien });
        var go = await Id("/api/groups", new { domain = "Item", code = "GO", name = "Gỗ" });
        var a = await Id("/api/partners", new { code = "KHA", name = "Gỗ Đại Phát", roles = "Customer, Supplier", taxCode = "0400111222", groupId = dn });
        var b = await Id("/api/partners", new { code = "KHB", name = "Bình Minh", roles = "Customer, Supplier", taxCode = (string?)null });
        var dam = await Id("/api/items", new { code = "DAM", name = "Dăm gỗ keo", unit = "MT", inventoryAccountCode = "INV", groupId = go });
        var dau = await Id("/api/items", new { code = "DAU", name = "Dầu máy", unit = "L", inventoryAccountCode = "INV" });
        Assert.Equal(dn, (string)Assert.Single((await Json(await c.GetAsync("/api/groups/Partner/links"))).AsArray(), l => (string)l!["entityId"]! == a)!["groupId"]!);
        // Nhóm không thuộc loại danh mục thì không thêm được, và không để lại đối tượng dở dang.
        Assert.False((await c.PostAsJsonAsync("/api/partners", new { code = "KHC", name = "Sai nhóm", roles = "Customer", taxCode = (string?)null, groupId = go })).IsSuccessStatusCode);
        Assert.DoesNotContain((await Json(await c.GetAsync("/api/partners"))).AsArray(), p => (string)p!["code"]! == "KHC");

        // ---- Đơn hàng
        object Order(string kind, string partner, string item, string date, string text, string? contract = null) => new { kind, partnerId = partner, orderDate = date, description = text, contractNo = contract, lines = new[] { new { itemId = item, quantity = "10", unitPrice = "100000", basis = "Quantity" } } };
        await Id("/api/orders", Order("Sales", a, dam, "2025-03-10", "Đơn năm trước", "HD-77"));
        await Id("/api/orders", Order("Sales", a, dau, "2026-03-10", "Đơn dầu"));
        await Id("/api/orders", Order("Sales", b, dam, "2026-03-11", "Đơn dăm Bình Minh"));
        await Id("/api/orders", Order("Purchase", a, dam, "2026-03-12", "Mua dăm"));
        const string so = "/api/orders?kind=Sales&page=1&pageSize=50";
        Assert.Equal(3, (await Found(so)).Length);
        Assert.Equal(["Đơn năm trước"], await Found($"{so}&from=2025-01-01&to=2025-12-31"));
        Assert.Equal(["Đơn dầu", "Đơn năm trước"], await Found($"{so}&search={Q("dai phat")}"));         // tên khách, không dấu
        Assert.Equal(["Đơn dầu", "Đơn năm trước"], await Found($"{so}&search=0400111222"));             // mã số thuế
        Assert.Equal(["Đơn dăm Bình Minh"], await Found($"{so}&search={Q("dăm minh")}"));               // đủ mọi từ
        Assert.Equal(["Đơn năm trước"], await Found($"{so}&search=hd-77"));
        Assert.Equal(["Đơn dầu", "Đơn năm trước"], await Found($"{so}&partnerGroupId={mien}"));          // nhóm cha gồm nhóm con
        Assert.Equal(["Đơn dăm Bình Minh", "Đơn năm trước"], await Found($"{so}&itemGroupId={go}"));
        Assert.Equal(["Đơn năm trước"], await Found($"{so}&itemGroupId={go}&partnerGroupId={dn}"));
        Assert.Equal(["Đơn năm trước"], await Found($"{so}&byContract=true"));
        Assert.Empty(await Found($"{so}&status=Confirmed"));
        var paged = await Json(await c.GetAsync($"/api/orders?kind=Sales&page=2&pageSize=1&search={Q("don")}"));
        Assert.Equal((3, "Đơn dầu"), ((int)paged["total"]!, (string)Assert.Single(paged["items"]!.AsArray())!["description"]!));   // trang hai của kết quả tìm, mới nhất trước

        // ---- Hóa đơn (nháp)
        var rev = await Id("/api/accounts", new { code = "REV", name = "Doanh thu" }); await Id("/api/accounts", new { code = "VATOUT", name = "Thuế đầu ra" });
        await Id("/api/accounts", new { code = "AR", name = "Phải thu", requiresPartner = true, openItemNature = "Receivable" });
        foreach (var (role, code) in new[] { ("AR_TRADE", "AR"), ("SALES_REVENUE", "REV"), ("VAT_OUTPUT", "VATOUT") }) await c.PostAsJsonAsync("/api/role-mappings", new { roleCode = role, accountCode = code });
        object Invoice(string partner, string no, string date, string text, string price) => new { kind = "Sales", partnerId = partner, invoiceSeries = "1C26TAA", invoiceNo = no, invoiceDate = date, postingDate = date, description = text,
            lines = new[] { new { unitPrice = price, quantity = "1", basis = "Quantity", vatRate = "10", description = "Phí bốc xếp", accountId = rev } } };
        await Id("/api/invoices", Invoice(a, "0000123", "2026-03-10", "Hóa đơn A", "500000000"));
        await Id("/api/invoices", Invoice(b, "0000456", "2026-04-10", "Hóa đơn B", "20000000"));
        const string si = "/api/invoices?kind=Sales&page=1&pageSize=50";
        Assert.Equal(["Hóa đơn A"], await Found($"{si}&search={Q("0000123")}"));
        Assert.Equal(["Hóa đơn A"], await Found($"{si}&search={Q(">500tr")}"));                         // tổng thanh toán 550 triệu
        Assert.Equal(["Hóa đơn B"], await Found($"{si}&search={Q("=22.000.000")}"));
        Assert.Equal(["Hóa đơn A", "Hóa đơn B"], await Found($"{si}&search={Q("\"bốc xếp\"")}"));
        Assert.Equal(["Hóa đơn A"], await Found($"{si}&partnerGroupId={mien}"));
        Assert.Equal(["Hóa đơn B"], await Found($"{si}&from=2026-04-01&to=2026-04-30&purpose=Normal"));
        Assert.Empty(await Found($"{si}&purpose=Return"));

        // ---- Phiếu kho
        var k1 = await Id("/api/warehouses", new { code = "K1", name = "Kho chính" }); var k2 = await Id("/api/warehouses", new { code = "K2", name = "Kho cảng" });
        object Doc(string type, string wh, string item, string text, string? partner = null, string? to = null) => new { type, warehouseId = wh, documentDate = "2026-03-10", postingDate = "2026-03-10", description = text, toWarehouseId = to, partnerId = partner,
            lines = new[] { new { itemId = item, quantity = "5", amount = type == "Transfer" ? null : "1000", counterAccountId = type == "Transfer" ? null : rev } } };
        await Id("/api/stock-documents", Doc("Receipt", k1, dam, "Nhập dăm", a));
        await Id("/api/stock-documents", Doc("Receipt", k1, dau, "Nhập dầu", b));
        await Id("/api/stock-documents", Doc("Transfer", k1, dam, "Chuyển ra cảng", null, k2));
        const string sd = "/api/stock-documents/page?skip=0&take=50";
        Assert.Equal(["Chuyển ra cảng"], await Found($"{sd}&warehouseId={k2}"));                          // kho nhận cũng tính
        Assert.Equal(["Nhập dăm"], await Found($"{sd}&text={Q("dai phat")}"));
        Assert.Equal(["Chuyển ra cảng", "Nhập dăm"], await Found($"{sd}&itemGroupId={go}"));
        Assert.Equal(["Nhập dăm"], await Found($"{sd}&partnerGroupId={mien}&type=Receipt"));
        Assert.Equal(["Nhập dầu"], await Found($"{sd}&text={Q("dầu máy")}"));

        // ---- Lệnh thanh toán
        object Pay(string partner, string amount, string date, string text) => new { bankAccountId = bank, partnerId = partner, amount, requestedDate = date, description = text, beneficiaryAccountNo = "0011002200", beneficiaryBank = "VCB" };
        await Id("/api/payment-orders", Pay(a, "900000000", "2026-03-10", "Trả A")); await Id("/api/payment-orders", Pay(b, "1000000", "2026-04-10", "Trả B"));
        const string po = "/api/payment-orders/page?skip=0&take=50";
        Assert.Equal(["Trả A"], await Found($"{po}&text={Q("đại phát")}"));
        Assert.Equal(["Trả A"], await Found($"{po}&text={Q(">=900tr")}"));
        Assert.Equal(["Trả B"], await Found($"{po}&from=2026-04-01&to=2026-04-30"));
        Assert.Equal(["Trả A"], await Found($"{po}&partnerGroupId={mien}"));
        Assert.Equal(2, (await Found($"{po}&bankAccountId={bank}")).Length);
        Assert.Empty(await Found($"{po}&bankAccountId={Guid.NewGuid()}"));

        // ---- Công ty khác không thấy gì, kể cả khi gửi mã nhóm của công ty này.
        foreach (var url in new[] { so, si, sd, po, $"{so}&search=don", $"{so}&partnerId={a}" }) Assert.Empty(await Found(url, other));
        foreach (var url in new[] { so, si, sd, po }) Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{url}&partnerGroupId={mien}")).StatusCode);
    }
}
