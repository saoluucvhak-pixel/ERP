using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hak.Integration.Tests;

/// <summary>
/// Đợt 2 tìm kiếm, bộ lọc (28/12/2026). Lỗi 4, 5: "Tải thêm" theo vị trí dòng cuối (`after` = `next` của trang trước), dòng mới chen vào hay dòng rời bộ lọc
/// giữa hai lần tải không làm sót, lặp dòng. Lỗi 7: tìm theo số tiền (&gt;500tr) ở đơn hàng, chứng từ, phiếu kho. Chạy trên SQLite và PostgreSQL (HAK_TEST_PG).
/// </summary>
public class ListPagingEndpointTests
{
    private const string Pw = "Api-Password-123";

    private static async Task<JsonNode> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    [Fact]
    public async Task LoadMore_ContinuesAfterTheLastRow_AndAmountSearch_ReachesOrdersVouchersStockDocuments()
    {
        var dbPath = Path.Combine(TestHost.Root, $"paging-{Guid.NewGuid():N}.db");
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
        var company = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/companies", new { code = "PAG01", name = "Công ty PAG01", functionalCurrency = "VND", regimeVersionId = regime })))["id"]!;
        foreach (var role in new[] { "CHIEF_ACCOUNTANT", "ADMIN" })
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/admin/grants", new { userId = uid, companyId = company, roleCode = role })).StatusCode);
        var c = await As("ktt", company);
        async Task<JsonNode> Post(string url, object body) => await Json(await c.PostAsJsonAsync(url, body));
        async Task<string> Id(string url, object body) => (string)(await Post(url, body))["id"]!;
        static string Q(string text) => Uri.EscapeDataString(text);

        await Id("/api/fiscal-years", new { code = "2026", startDate = "2026-01-01", endDate = "2026-12-31" });
        await Id("/api/accounts", new { code = "INV", name = "Hàng tồn kho" });
        var bank = await Id("/api/accounts", new { code = "BANK", name = "Ngân hàng", isPostable = true, balanceDisplay = "Net", openItemNature = "None", cashKind = "Bank", negativeBalancePolicy = "None" });
        var rev = await Id("/api/accounts", new { code = "REV", name = "Doanh thu" });
        await Id("/api/accounts", new { code = "VATOUT", name = "Thuế đầu ra" });
        await Id("/api/accounts", new { code = "AR", name = "Phải thu", requiresPartner = true, openItemNature = "Receivable" });
        foreach (var (role, code) in new[] { ("AR_TRADE", "AR"), ("SALES_REVENUE", "REV"), ("VAT_OUTPUT", "VATOUT") }) await c.PostAsJsonAsync("/api/role-mappings", new { roleCode = role, accountCode = code });
        var kh = await Id("/api/partners", new { code = "KHA", name = "Gỗ Đại Phát", roles = "Customer, Supplier", taxCode = (string?)null });
        var dam = await Id("/api/items", new { code = "DAM", name = "Dăm gỗ keo", unit = "MT", inventoryAccountCode = "INV" });
        var k1 = await Id("/api/warehouses", new { code = "K1", name = "Kho chính" });

        // Mỗi danh sách: lập 5 dòng (cùng ngày, để thứ tự phải dựa vào số và khóa), tải trang 2 dòng; giữa hai lần tải, dòng thứ hai của trang đầu rời bộ lọc
        // và một dòng mới vào đầu danh sách. Các trang sau phải nối tiếp đúng sau dòng cuối đã tải: đủ 5 dòng ban đầu, đúng thứ tự, không lặp.
        async Task Walk(string label, string first, Func<int, Task<string>> create, Func<string, Task> leave)
        {
            var made = new List<string>();
            for (var i = 1; i <= 5; i++) made.Add(await create(i));
            var page = await Json(await c.GetAsync(first));
            var seen = page["items"]!.AsArray().Select(x => (string)x!["id"]!).ToList();
            Assert.Equal(2, seen.Count);
            await leave(seen[1]);
            await create(6);
            for (var guard = 0; page["next"] is JsonValue next && guard < 10; guard++)
            {
                page = await Json(await c.GetAsync($"{first}&after={Q((string)next!)}"));
                seen.AddRange(page["items"]!.AsArray().Select(x => (string)x!["id"]!));
            }
            Assert.True(seen.Count == seen.Distinct().Count(), $"{label}: lặp dòng");
            Assert.Equal(Enumerable.Reverse(made).ToList(), seen);   // mới nhất trước
            Assert.Equal(5, (int)page["total"]!);                    // tổng lúc này: bỏ một, thêm một
            await Assert.ThrowsAnyAsync<Exception>(async () => await Json(await c.GetAsync($"{first}&after=khong-hop-le")));   // vị trí sai thì báo, không lặng lẽ trả từ đầu
        }

        // ---- Đơn hàng: hủy đơn làm nó rời bộ lọc "Nháp"; có cả ô tìm (đường đi qua danh sách khớp).
        Func<int, Task<string>> Order(string text) => async i => await Id("/api/orders", new { kind = "Sales", partnerId = kh, orderDate = "2026-03-10", description = $"{text} {i}", lines = new[] { new { itemId = dam, quantity = "10", unitPrice = "100000", basis = "Quantity" } } });
        async Task CancelOrder(string id)
        {
            var o = await Json(await c.GetAsync($"/api/orders/{id}"));
            Assert.True((await c.PostAsJsonAsync($"/api/orders/{id}/cancel?rowVersion={(long)o["rowVersion"]!}", new { reason = "Thử" })).IsSuccessStatusCode);
        }
        await Walk("đơn hàng", "/api/orders?kind=Sales&status=Draft&page=1&pageSize=2", Order("Lô"), CancelOrder);
        await Walk("đơn hàng (ô tìm)", $"/api/orders?kind=Sales&status=Draft&search={Q("dot")}&page=1&pageSize=2", Order("Đợt"), CancelOrder);

        // ---- Hóa đơn nháp: hủy làm rời bộ lọc.
        async Task<string> Invoice(int i) => await Id("/api/invoices", new { kind = "Sales", partnerId = kh, invoiceSeries = "1C26TAA", invoiceNo = $"{i:0000000}{Guid.NewGuid().ToString()[..4]}", invoiceDate = "2026-03-10", postingDate = "2026-03-10",
            description = $"Hóa đơn {i}", lines = new[] { new { unitPrice = "1000000", quantity = "1", basis = "Quantity", vatRate = "10", description = "Phí", accountId = rev } } });
        async Task CancelInvoice(string id)
        {
            var inv = await Json(await c.GetAsync($"/api/invoices/{id}"));
            Assert.True((await c.PostAsJsonAsync($"/api/invoices/{id}/cancel?rowVersion={(long)inv["rowVersion"]!}", new { reason = "Thử" })).IsSuccessStatusCode);
        }
        await Walk("hóa đơn", "/api/invoices?kind=Sales&status=Draft&page=1&pageSize=2", Invoice, CancelInvoice);

        // ---- Phiếu kho: sửa diễn giải làm phiếu rời ô tìm.
        object Doc(string text) => new { type = "Receipt", warehouseId = k1, documentDate = "2026-03-10", postingDate = "2026-03-10", description = text, partnerId = kh,
            lines = new[] { new { itemId = dam, quantity = "5", amount = "600000000", counterAccountId = rev } } };
        async Task<string> Stock(int i) => await Id("/api/stock-documents", Doc($"Phiếu lô {i}"));
        async Task Rename(string id)
        {
            var d = await Json(await c.GetAsync($"/api/stock-documents/{id}"));
            Assert.True((await c.PutAsJsonAsync($"/api/stock-documents/{id}?rowVersion={(long)d["rowVersion"]!}", Doc("Đã đổi tên"))).IsSuccessStatusCode);
        }
        await Walk("phiếu kho", $"/api/stock-documents/page?text={Q("phieu lo")}&skip=0&take=2", Stock, Rename);

        // ---- Lệnh thanh toán: hủy làm rời bộ lọc "Đã lập".
        async Task<string> Pay(int i) => await Id("/api/payment-orders", new { bankAccountId = bank, partnerId = kh, amount = "1000000", requestedDate = "2026-03-10", description = $"Trả {i}", beneficiaryAccountNo = "0011002200", beneficiaryBank = "VCB" });
        async Task CancelPay(string id)
        {
            var p = Assert.Single((await Json(await c.GetAsync($"/api/payment-orders/page?ids={id}&skip=0&take=1")))["items"]!.AsArray())!;
            Assert.True((await c.PostAsJsonAsync($"/api/payment-orders/{id}/cancel?rowVersion={(long)p["rowVersion"]!}", new { reason = "Thử" })).IsSuccessStatusCode);
        }
        await Walk("lệnh thanh toán", "/api/payment-orders/page?status=Created&skip=0&take=2", Pay, CancelPay);

        // ---- Chứng từ (danh sách mới nhất trước của các màn nhập liệu): hủy làm rời bộ lọc "Nháp".
        async Task<string> Voucher(int i) => await Id("/api/vouchers", new { voucherType = "GJ", voucherDate = "2026-03-10", postingDate = "2026-03-10", description = $"Chứng từ {i}",
            lines = new object[] { new { accountId = bank, side = "D", amount = "700000000" }, new { accountId = rev, side = "C", amount = "700000000" } } });
        async Task CancelVoucher(string id)
        {
            var v = await Json(await c.GetAsync($"/api/vouchers/{id}"));
            Assert.True((await c.PostAsJsonAsync($"/api/vouchers/{id}/cancel?rowVersion={(long)v["rowVersion"]!}", new { reason = "Thử" })).IsSuccessStatusCode);
        }
        await Walk("chứng từ", "/api/vouchers?newest=true&status=Draft&take=2", Voucher, CancelVoucher);

        // ---- Lỗi 7: >500tr trước đây không ra dòng nào ở đơn hàng, chứng từ, phiếu kho.
        await Id("/api/orders", new { kind = "Sales", partnerId = kh, orderDate = "2026-03-11", description = "Đơn lớn",
            lines = new[] { new { itemId = dam, quantity = "1000", unitPrice = "550000", basis = "Quantity", vatRate = "10", discountPercent = "10" } } });   // 495 triệu, gồm thuế 544,5 triệu
        async Task<string[]> Texts(string url) => (await Json(await c.GetAsync(url)))["items"]!.AsArray().Select(x => (string)x!["description"]!).ToArray();
        Assert.Equal(["Đơn lớn"], await Texts($"/api/orders?kind=Sales&page=1&pageSize=50&search={Q(">500tr")}"));       // gồm thuế
        Assert.Equal(["Đơn lớn"], await Texts($"/api/orders?kind=Sales&page=1&pageSize=50&search={Q("=495tr")}"));       // sau chiết khấu, chưa thuế
        Assert.Empty(await Texts($"/api/orders?kind=Sales&page=1&pageSize=50&search={Q(">545tr")}"));
        Assert.Equal(6, (await Texts($"/api/vouchers?newest=true&take=50&text={Q(">500tr")}")).Length);                  // tổng bên Nợ 700 triệu
        Assert.Empty(await Texts($"/api/vouchers?newest=true&take=50&text={Q("<500tr")}"));
        Assert.Equal(6, (await Texts($"/api/stock-documents/page?skip=0&take=50&text={Q(">500tr")}")).Length);           // phiếu nhập nháp: số tiền nhập trên dòng
    }
}
