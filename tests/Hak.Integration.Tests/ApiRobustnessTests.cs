using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Hak.Integration.Tests;

/// <summary>Gọi mọi đường dẫn API với tham số thiếu, sai hoặc ở biên: được từ chối kèm lý do, không được là lỗi hệ thống 500.</summary>
public class ApiRobustnessTests
{
    private const string Pw = "Api-Password-123";

    private static async Task<JsonNode> Json(HttpResponseMessage r) { var s = await r.Content.ReadAsStringAsync(); Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {s}"); return JsonNode.Parse(s)!; }

    private static async Task<(WebApplicationFactory<Program> App, HttpClient Client)> StartAsync()
    {
        Directory.CreateDirectory(TestHost.Root);
        var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Hak:Environment", "Test");
            b.UseSetting("Hak:LoginRateLimitPerMinute", "0");
            b.UseSetting("Hak:DatabasePath", Path.Combine(TestHost.Root, $"api-{Guid.NewGuid():N}.db"));
        });
        var anon = f.CreateClient();
        await Json(await anon.PostAsJsonAsync("/api/setup/bootstrap", new { userName = "admin", fullName = "Admin", password = Pw }));
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)(await Json(await anon.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = Pw })))["token"]!);
        var regime = (string)(await Json(await c.PostAsJsonAsync("/api/admin/regime-versions", new
        {
            regimeCode = "TEST-REGIME", regimeName = "Kiểm thử", versionCode = "TEST-1", effectiveFrom = "2020-01-01", effectiveTo = (string?)null,
            sources = new[] { new { ruleGroup = "TEST", documentNo = "TEST-FIXTURE" } },
        })))["id"]!;
        var company = (string)(await Json(await c.PostAsJsonAsync("/api/admin/companies", new { code = "RB01", name = "Công ty", functionalCurrency = "VND", regimeVersionId = regime })))["id"]!;
        var me = (string)(await Json(await c.GetAsync("/api/me")))["id"]!;
        // Đủ mọi quyền để không dừng ở 403: phải đi vào tới phần xử lý.
        var all = typeof(Hak.Domain.Security.Permissions).GetFields(BindingFlags.Public | BindingFlags.Static).Where(x => x.IsLiteral).Select(x => (string)x.GetRawConstantValue()!).ToArray();
        Assert.True((await c.PostAsJsonAsync("/api/admin/roles", new { code = "EVERYTHING", name = "Mọi quyền", permissions = all })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/api/admin/grants", new { userId = me, companyId = company, roleCode = "EVERYTHING" })).StatusCode);
        c.DefaultRequestHeaders.Add("X-Company-Id", company);
        return (f, c);
    }

    private static IEnumerable<(string Method, string Path, ParameterInfo[] Query, RouteEndpoint Endpoint)> Routes(WebApplicationFactory<Program> f)
    {
        foreach (var e in f.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var method = e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.FirstOrDefault();
            if (method is null || !e.RoutePattern.RawText!.TrimStart('/').StartsWith("api/", StringComparison.Ordinal)) continue;
            var route = e.RoutePattern.Parameters.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var query = (e.Metadata.GetMetadata<MethodInfo>()?.GetParameters() ?? []).Where(p => !route.Contains(p.Name!) && Simple(p.ParameterType)).ToArray();
            var path = "/" + string.Join('/', e.RoutePattern.PathSegments.Select(s => string.Concat(s.Parts.Select(p => p switch
            {
                RoutePatternLiteralPart l => l.Content,
                RoutePatternParameterPart a => a.ParameterPolicies.Any(x => x.Content == "guid") ? Guid.NewGuid().ToString() : a.ParameterPolicies.Any(x => x.Content == "int") ? "1" : ParameterValue(e, a.Name),
                _ => "",
            }))));
            yield return (method, path, query, e);
        }
    }

    private static string ParameterValue(RouteEndpoint e, string name)
    {
        var t = e.Metadata.GetMetadata<MethodInfo>()?.GetParameters().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))?.ParameterType;
        return t is null ? "x" : Value(Nullable.GetUnderlyingType(t) ?? t, 0);
    }

    private static bool Simple(Type t) { t = Nullable.GetUnderlyingType(t) ?? t; return t.IsEnum || t.IsPrimitive || t == typeof(string) || t == typeof(Guid) || t == typeof(DateOnly) || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(decimal); }

    /// <summary>Bộ giá trị: 0 thường, 1 nhỏ nhất, 2 lớn nhất.</summary>
    private static string Value(Type t, int set)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t.IsEnum) return Enum.GetNames(t)[set == 2 ? ^1 : 0];
        if (t == typeof(string)) return set switch { 0 => "x", 1 => "", _ => "%'_\"\\đ,;:()[" };
        if (t == typeof(Guid)) return set == 1 ? Guid.Empty.ToString() : Guid.NewGuid().ToString();
        if (t == typeof(DateOnly)) return set switch { 0 => "2026-06-30", 1 => "0001-01-01", _ => "9999-12-31" };
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return set switch { 0 => "2026-06-30T00:00:00Z", 1 => "0001-01-01T00:00:00Z", _ => "9999-12-31T00:00:00Z" };
        if (t == typeof(bool)) return set == 1 ? "false" : "true";
        if (t == typeof(int)) return set switch { 0 => "1", 1 => "-1", _ => "2147483647" };
        if (t == typeof(long)) return set switch { 0 => "1", 1 => "-1", _ => "9223372036854775807" };
        return set switch { 0 => "1", 1 => "-1", _ => "999999999999999" };
    }

    [Fact]
    public async Task EveryGet_WithOddParameters_IsNeverASystemError()
    {
        var (f, c) = await StartAsync(); await using var _ = f;
        var bad = new List<string>(); var calls = 0;
        foreach (var (method, path, query, _) in Routes(f).Where(r => r.Method == "GET"))
        {
            var urls = new List<string> { path };
            if (query.Length > 0) for (var set = 0; set < 3; set++) urls.Add(path + "?" + string.Join('&', query.Select(q => $"{q.Name}={Uri.EscapeDataString(Value(q.ParameterType, set))}")));
            foreach (var url in urls)
            {
                calls++;
                var r = await c.GetAsync(url);
                if ((int)r.StatusCode >= 500) bad.Add($"{(int)r.StatusCode} {method} {url}");
            }
        }
        Assert.True(calls > 500, $"chỉ gọi {calls} lần");
        Assert.True(bad.Count == 0, $"{bad.Count} lời gọi trả lỗi hệ thống:\n" + string.Join('\n', bad));
    }

    [Fact]
    public async Task EveryWrite_WithAMalformedBody_IsNeverASystemError()
    {
        var (f, c) = await StartAsync(); await using var _ = f;
        var bad = new List<string>(); var calls = 0; var last = "";
        foreach (var (method, path, query, e) in Routes(f).Where(r => r.Method != "GET"))
        {
            if (path is "/api/auth/logout") continue;   // sẽ mất phiên đang dùng
            foreach (var body in new[] { "[]", "null", "", "{" })
            {
                calls++;
                var url = query.Length == 0 ? path : path + "?" + string.Join('&', query.Select(q => $"{q.Name}={Uri.EscapeDataString(Value(q.ParameterType, 0))}"));
                using var m = new HttpRequestMessage(new HttpMethod(method), url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                var r = await c.SendAsync(m);
                if (!path.StartsWith("/api/setup/", StringComparison.Ordinal) && !path.EndsWith("/direct", StringComparison.Ordinal) && !path.StartsWith("/api/auth/", StringComparison.Ordinal)) Assert.True(r.StatusCode != HttpStatusCode.Unauthorized, $"mất phiên trước {url} {body}; lời gọi liền trước: {last}"); last = $"{method} {url} {body}";
                if ((int)r.StatusCode >= 500) bad.Add($"{(int)r.StatusCode} {method} {e.RoutePattern.RawText} {body}");
            }
        }
        Assert.True(calls > 1000, $"chỉ gọi {calls} lần");
        Assert.True(bad.Count == 0, $"{bad.Count} lời gọi trả lỗi hệ thống:\n" + string.Join('\n', bad));
    }

    [Fact]
    public async Task EveryWrite_WithMissingFields_IsRefusedAsTheCallersMistake()
    {
        var (f, c) = await StartAsync(); await using var _ = f;
        // Các thao tác đụng tới phiên đang dùng, tệp thiết lập của máy hoặc nơi lưu dữ liệu có test riêng.
        string[] skip = ["/api/auth/", "/api/setup/", "/api/me/", "/api/admin/database", "/api/admin/remote", "/api/admin/backup", "/api/backup"];
        var bad = new List<string>(); var calls = 0;
        foreach (var (method, path, query, e) in Routes(f).Where(r => r.Method is "POST" or "PUT" && !skip.Any(s => r.Path.StartsWith(s, StringComparison.Ordinal))))
            foreach (var body in new[] { "{}", """{"lines":[{}]}""", """{"lines":[null]}""" })
            {
                calls++;
                var url = query.Length == 0 ? path : path + "?" + string.Join('&', query.Select(q => $"{q.Name}={Uri.EscapeDataString(Value(q.ParameterType, 0))}"));
                using var m = new HttpRequestMessage(new HttpMethod(method), url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                var r = await c.SendAsync(m);
                if ((int)r.StatusCode >= 500) bad.Add($"{(int)r.StatusCode} {method} {e.RoutePattern.RawText} {body}");
            }
        Assert.True(calls > 1000, $"chỉ gọi {calls} lần");
        Assert.True(bad.Count == 0, $"{bad.Count} lời gọi trả lỗi hệ thống:\n" + string.Join('\n', bad));

        var refused = await c.PostAsync("/api/vouchers", new StringContent("""{"voucherType":"GJ","voucherDate":"2026-06-01","postingDate":"2026-06-01"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("description, lines", (string)JsonNode.Parse(await refused.Content.ReadAsStringAsync())!["message"]!);
    }

    /// <summary>Chỉ lỗi null mới được đổi thành 400 "thiếu trường"; lỗi hệ thống khác vẫn là 500 dù nội dung gửi lên có thiếu trường.</summary>
    [Fact]
    public void OnlyNullErrors_AreExplainedAsMissingFields()
    {
        Assert.True(Hak.Api.MissingFields.CanExplain(new NullReferenceException()));
        Assert.True(Hak.Api.MissingFields.CanExplain(new ArgumentNullException("x")));
        Assert.False(Hak.Api.MissingFields.CanExplain(new InvalidOperationException("Sequence contains no elements")));
        Assert.False(Hak.Api.MissingFields.CanExplain(new TimeoutException()));
        Assert.False(Hak.Api.MissingFields.CanExplain(new ArgumentException("x")));
        // Cơ sở dữ liệu từ chối cột bắt buộc để trống: do thiếu trường. Lỗi ràng buộc khác (trùng khóa) hay lỗi lưu không có nguyên nhân: lỗi hệ thống.
        Assert.True(Hak.Api.MissingFields.CanExplain(new Microsoft.EntityFrameworkCore.DbUpdateException("x", new Microsoft.Data.Sqlite.SqliteException("SQLite Error 19: 'NOT NULL constraint failed: warehouses.code'.", 19))));
        Assert.False(Hak.Api.MissingFields.CanExplain(new Microsoft.EntityFrameworkCore.DbUpdateException("x", new Microsoft.Data.Sqlite.SqliteException("SQLite Error 19: 'UNIQUE constraint failed: warehouses.code'.", 19))));
        Assert.False(Hak.Api.MissingFields.CanExplain(new Microsoft.EntityFrameworkCore.DbUpdateException("x")));
    }

    [Fact]
    public async Task ADateWithAMistypedYear_IsRefusedWithTheReason()
    {
        var (f, c) = await StartAsync(); await using var _ = f;
        var r = await c.PostAsJsonAsync("/api/fiscal-years", new { year = 2026, startDate = "0026-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("01/01/0026", (string)JsonNode.Parse(await r.Content.ReadAsStringAsync())!["message"]!);
    }

    [Fact]
    public async Task ANewCompanyWithoutAccounts_StillShowsItsWorkAndCashPlan()
    {
        var (f, c) = await StartAsync(); await using var _ = f;
        await Json(await c.PostAsJsonAsync("/api/fiscal-years", new { code = "2026", startDate = "2026-01-01", endDate = "2026-12-31" }));
        var partner = await Json(await c.PostAsJsonAsync("/api/partners", new { code = "KH1", name = "Khách hàng", roles = "Customer" }));
        var item = await Json(await c.PostAsJsonAsync("/api/items/service", new { code = "DV1", name = "Dịch vụ", unit = "lần" }));
        await Json(await c.PostAsJsonAsync("/api/orders", new { kind = "Sales", partnerId = (string)partner["id"]!, orderDate = "2026-06-01", description = "Đơn nháp", lines = new[] { new { itemId = (string)item["id"]!, quantity = "1", unitPrice = "1000", vatRate = "0" } } }));
        var queue = await Json(await c.GetAsync("/api/cycles/home/work-queue"));
        Assert.Contains("orders", queue.ToJsonString());
        var plan = await Json(await c.GetAsync("/api/cycles/finance/cash-plan?asOf=2026-06-30&weeks=8"));
        Assert.Contains(plan["notes"]!.AsArray(), n => ((string)n!).Contains("phải thu của khách hàng"));
        Assert.Contains(plan["notes"]!.AsArray(), n => ((string)n!).Contains("phải trả nhà cung cấp"));
    }
}
