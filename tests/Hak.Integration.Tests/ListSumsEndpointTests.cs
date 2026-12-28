using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hak.Integration.Tests;

/// <summary>
/// Đợt 6 (28/12/2026): danh sách phân trang ở máy chủ trả tổng của TOÀN BỘ kết quả lọc (`sums`), không chỉ trang đang xem, để chân danh sách,
/// Excel, bản in ra cùng một số. Nguyên tệ khác loại tiền không cộng chung. Chạy trên SQLite và PostgreSQL (HAK_TEST_PG).
/// </summary>
public class ListSumsEndpointTests
{
    private const string Pw = "Api-Password-123";

    private static async Task<JsonNode> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    private static Dictionary<string, decimal> Sums(JsonNode page) => page["sums"]!.AsArray()
        .ToDictionary(x => (string)x!["key"]! + ((string?)x["currency"] is { } cur ? "/" + cur : ""), x => decimal.Parse((string)x!["amount"]!, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public async Task PagedLists_ReturnTotalsOfTheWholeFilteredResult_PerCurrency()
    {
        var dbPath = Path.Combine(TestHost.Root, $"sums-{Guid.NewGuid():N}.db");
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
        var company = (string)(await Json(await admin.PostAsJsonAsync("/api/admin/companies", new { code = "SUM01", name = "Công ty SUM01", functionalCurrency = "VND", regimeVersionId = regime })))["id"]!;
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

        // ---- Hóa đơn: 3 hóa đơn VND, 2 hóa đơn USD; trang 1 dòng nhưng tổng là của cả 5 (hoặc của các dòng khớp ô tìm).
        async Task Invoice(int i, string? currency, string price, string text) => await Id("/api/invoices", new { kind = "Sales", partnerId = kh, invoiceSeries = "1C26TSS", invoiceNo = $"{i:0000000}",
            invoiceDate = "2026-03-10", postingDate = "2026-03-10", description = text, currency, exchangeRate = currency is null ? null : "25000",
            lines = new[] { new { unitPrice = price, quantity = "1", basis = "Quantity", vatRate = "10", description = "Phí", accountId = rev } } });
        await Invoice(1, null, "1000000", "Bán lô A"); await Invoice(2, null, "2000000", "Bán lô B"); await Invoice(3, null, "3000000", "Bán lô C");
        await Invoice(4, "USD", "100", "Xuất khẩu lô D"); await Invoice(5, "USD", "50", "Xuất khẩu lô E");
        var inv = await Json(await c.GetAsync("/api/invoices?kind=Sales&page=1&pageSize=1"));
        Assert.Equal(5, (int)inv["total"]!);
        Assert.Single(inv["items"]!.AsArray());
        var s = Sums(inv);
        Assert.Equal(6_000_000m + 150m * 25000, s["goods"]);              // tiền hàng theo tiền ghi sổ, như cột trên màn
        Assert.Equal(600_000m + 15m * 25000, s["vat"]);
        Assert.Equal(150m, s["foreign/USD"]);                             // nguyên tệ riêng từng loại tiền
        Assert.DoesNotContain(s.Keys, k => k == "foreign/" || k == "foreign");
        var found = Sums(await Json(await c.GetAsync($"/api/invoices?kind=Sales&page=1&pageSize=1&search={Q("\"lo B\" OR \"lo D\"")}")));
        Assert.Equal(2_000_000m + 100m * 25000, found["goods"]);          // tổng theo ô tìm, không phải theo trang
        Assert.Equal(100m, found["foreign/USD"]);

        // ---- Chứng từ: tổng Nợ của mọi chứng từ khớp, kể cả trang sau.
        foreach (var (n, amount) in new[] { (1, "700000"), (2, "300000"), (3, "50000") })
            await Id("/api/vouchers", new { voucherType = "GJ", voucherDate = "2026-03-10", postingDate = "2026-03-10", description = $"Chứng từ tổng {n}",
                lines = new object[] { new { accountId = bank, side = "D", amount }, new { accountId = rev, side = "C", amount } } });
        var vouchers = await Json(await c.GetAsync($"/api/vouchers?take=1&skip=1&text={Q("chung tu tong")}"));
        Assert.Equal((3, 1_050_000m), ((int)vouchers["total"]!, Sums(vouchers)["debit"]));

        // ---- Lệnh thanh toán: mỗi loại tiền một dòng.
        foreach (var amount in new[] { "1000000", "2500000" })
            await Id("/api/payment-orders", new { bankAccountId = bank, partnerId = kh, amount, requestedDate = "2026-03-10", description = "Trả tiền", beneficiaryAccountNo = "0011002200", beneficiaryBank = "VCB" });
        var pay = await Json(await c.GetAsync("/api/payment-orders/page?skip=0&take=1"));
        Assert.Equal(3_500_000m, Sums(pay)["amount"]);
        Assert.Null((await Json(await c.GetAsync($"/api/payment-orders/page?skip=0&take=1&after={Uri.EscapeDataString((string)pay["next"]!)}")))["sums"]);   // tải tiếp: giữ tổng lần đầu
    }
}
