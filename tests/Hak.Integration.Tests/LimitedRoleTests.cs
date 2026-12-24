using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hak.Integration.Tests;

/// <summary>Prompt V13 mục 9.3: vai trò tự tạo chỉ có quyền kho hoặc bảo trì vào được đúng chức năng, không đọc được sổ, lương hay giá bán.</summary>
public class LimitedRoleTests
{
    [Fact]
    public async Task WarehouseOnly_And_MaintenanceOnly_ReachTheirWork_AndNothingElse()
    {
        using var h = await TestHost.CreateAsync();
        using (var scope = h.NewScope())
        {
            var s = scope.Setup;
            await s.CreateRoleAsync(h.AdminId, "KHO", "Thủ kho", ["stock.document"]);
            await s.CreateRoleAsync(h.AdminId, "BAOTRI", "Tổ bảo trì", ["asset.manage"]);
            foreach (var (user, role) in new[] { ("khoa", "KHO"), ("tribao", "BAOTRI") })
                await s.GrantRoleAsync(h.AdminId, (await s.CreateUserAsync(h.AdminId, user, user, "Tam-" + TestHost.Password)).Id, h.CompanyId, role);
            await s.CreateAccountAsync(h.Admin, "INV-Q", "Hàng tồn kho thử");
            await scope.Stock.CreateItemAsync(h.Admin, "VT-QUYEN", "Vật tư thử", "kg", "INV-Q");
        }
        await using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Hak:Environment", "Test");
            b.UseSetting("Hak:LoginRateLimitPerMinute", "0");
            if (h.IsPostgres) { b.UseSetting("Hak:Provider", "PostgreSQL"); b.UseSetting("ConnectionStrings:Hak", h.ConnectionString); }
            else b.UseSetting("Hak:DatabasePath", h.DbPath);
        });
        var companyId = h.CompanyId;
        async Task<HttpClient> As(string user)
        {
            var anon = f.CreateClient();
            await FirstLogin.ChangeTemporaryAsync(anon, user, "Tam-" + TestHost.Password, TestHost.Password);
            var r = await anon.PostAsJsonAsync("/api/auth/login", new { userName = user, password = TestHost.Password, device = "test" });
            r.EnsureSuccessStatusCode();
            var c = f.CreateClient();
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)(await r.Content.ReadFromJsonAsync<JsonNode>())!["token"]!);
            c.DefaultRequestHeaders.Add("X-Company-Id", companyId.ToString());
            return c;
        }
        static async Task<HttpStatusCode> Code(HttpClient c, string path) => (await c.GetAsync("/api" + path)).StatusCode;

        var forbidden = new[] { "/vouchers", "/periods", "/reports/trial-balance?from=2026-01-01&to=2026-01-31", "/reports/inventory-summary?from=2026-01-01&to=2026-01-31", "/orders?kind=Sales", "/invoices" };
        var kho = await As("khoa");
        foreach (var path in new[] { "/warehouses", "/items", "/accounts", "/partners", "/stock-documents/page", "/reservations", "/measurements", "/measurements/pending", "/reports/dryness-summary?from=2026-01-01&to=2026-01-31", "/dryness-rates", "/orders/deliverable?kind=Purchase", "/stock/quantities?asOf=2026-01-31" })
            Assert.True(await Code(kho, path) == HttpStatusCode.OK, path);
        foreach (var path in forbidden.Append("/assets?asOf=2026-01-31").Append("/costing-runs")) Assert.True(await Code(kho, path) == HttpStatusCode.Forbidden, path);
        // Danh mục phụ thuộc chỉ trả phần cần để chọn, không kèm hạn mức, điều khoản thanh toán hay giá bán.
        foreach (var (path, hidden) in new[] { ("/partners", new[] { "creditLimit", "phone", "email", "paymentDiscountPercent" }), ("/items", new[] { "salePrice", "defaultVatRate" }) })
        {
            var row = (await kho.GetFromJsonAsync<JsonArray>("/api" + path))!.First()!.AsObject();
            Assert.NotNull(row["code"]);
            foreach (var x in hidden) Assert.False(row.ContainsKey(x), $"{path} lộ {x}");
        }
        var queue = await kho.GetFromJsonAsync<JsonArray>("/api/cycles/home/work-queue");
        Assert.DoesNotContain(queue!, w => (string)w!["screen"]! != "stock");

        var tri = await As("tribao");
        foreach (var path in new[] { "/assets?asOf=2026-01-31", "/assets/assignments", "/assets/maintenance/requests", "/assets/repairs", "/assets/maintenance/schedules?today=2026-01-31" })
            Assert.True(await Code(tri, path) == HttpStatusCode.OK, path);
        foreach (var path in forbidden.Append("/stock-documents/page").Append("/partners").Append("/assets/reconciliation?asOf=2026-01-31")) Assert.True(await Code(tri, path) == HttpStatusCode.Forbidden, path);
    }
}
