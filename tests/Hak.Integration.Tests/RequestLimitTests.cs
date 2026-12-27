using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Hak.Api;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Hak.Integration.Tests;

/// <summary>Giới hạn kích thước nội dung gửi lên và dấu bản đang chạy, thử trên Kestrel thật (TestServer không áp giới hạn của Kestrel).</summary>
public sealed class RequestLimitTests
{
    private static int FreePort() { using var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); return ((IPEndPoint)l.LocalEndpoint).Port; }

    /// <summary>Gửi không khai độ dài (chunked): máy chủ chỉ biết quá lớn khi đang đọc.</summary>
    private sealed class Unsized(byte[] data) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream s, TransportContext? c) => s.WriteAsync(data, 0, data.Length);
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }
    private static HttpContent Typed(HttpContent c) { c.Headers.ContentType = new MediaTypeHeaderValue("application/json"); return c; }

    [Fact]
    public async Task OversizedBodies_GetAClear413_AndImportsStillAcceptLargeOnes()
    {
        if (TestHost.PostgresServer is not null) return;   // không phụ thuộc loại cơ sở dữ liệu
        var dir = Directory.CreateDirectory(Path.Combine(TestHost.Root, $"limit-{Guid.NewGuid():N}")).FullName;
        var web = Directory.CreateDirectory(Path.Combine(dir, "web")).FullName;
        Directory.CreateDirectory(Path.Combine(web, "assets"));
        await File.WriteAllTextAsync(Path.Combine(web, "index.html"), """<script type="module" crossorigin src="/assets/index-AbC_12-x.js"></script>""");
        await File.WriteAllTextAsync(Path.Combine(web, "assets", "index-AbC_12-x.js"), "1");
        await File.WriteAllTextAsync(Path.Combine(web, "sw.js"), "1");
        var port = FreePort();
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AppContext.BaseDirectory };
        foreach (var a in new[] { Path.Combine(AppContext.BaseDirectory, "Hak.Api.dll"), "--urls", $"http://127.0.0.1:{port}", "--Hak:Environment=Test", "--Hak:LoginRateLimitPerMinute=0", $"--Hak:DataRoot={dir}", $"--Hak:RemoteAccess:Folder={dir}", $"--Hak:WebRoot={web}" }) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        _ = process.StandardOutput.ReadToEndAsync(); _ = process.StandardError.ReadToEndAsync();
        try
        {
            using var c = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            HttpResponseMessage? up = null;
            for (var i = 0; up is not { IsSuccessStatusCode: true }; i++)
            {
                Assert.True(i < 300 && !process.HasExited, "phần mềm không khởi động");
                try { up = await c.GetAsync("/api/setup/status"); } catch (HttpRequestException) { await Task.Delay(200); }
            }
            Assert.EndsWith(".index-AbC_12-x.js", up.Headers.GetValues(AppBuild.Header).Single());
            // Trang và service worker luôn hỏi lại máy chủ; tệp mã của bản cũ không còn thì trả 404, không trả trang chủ thay vào.
            Assert.True((await c.GetAsync("/")).Headers.CacheControl!.NoCache); Assert.True((await c.GetAsync("/sw.js")).Headers.CacheControl!.NoCache);
            Assert.Equal(TimeSpan.FromDays(365), (await c.GetAsync("/assets/index-AbC_12-x.js")).Headers.CacheControl!.MaxAge);
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/assets/index-ban-cu.js")).StatusCode);

            const string pw = "Mat-khau-quan-tri-1";
            (await c.PostAsJsonAsync("/api/setup/bootstrap", new { userName = "admin", fullName = "Quản trị", password = pw })).EnsureSuccessStatusCode();
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)JsonNode.Parse(await (await c.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = pw })).Content.ReadAsStringAsync())!["token"]!);
            var big = Encoding.UTF8.GetBytes("{\"reason\":\"" + new string('a', 3 * 1024 * 1024) + "\"}");
            foreach (var path in Enumerable.Repeat(new[] { "/api/auth/login", "/api/vouchers", "/api/admin/companies" }, 10).SelectMany(x => x))
                foreach (var body in new HttpContent[] { new ByteArrayContent(big), new Unsized(big) })
                {
                    HttpResponseMessage r;
                    // Trình duyệt luôn khai độ dài và phải đọc được lý do. Không khai độ dài thì máy chủ dừng giữa chừng, máy gửi có thể chỉ thấy kết nối bị đóng.
                    try { r = await c.PostAsync(path, Typed(body)); } catch (HttpRequestException) when (body is Unsized) { continue; }
                    var text = await r.Content.ReadAsStringAsync();
                    Assert.True(r.StatusCode == HttpStatusCode.RequestEntityTooLarge, $"{path} {body.GetType().Name}: {(int)r.StatusCode} {text}");
                    Assert.Contains("quá lớn (tối đa 2 MB)", (string)JsonNode.Parse(text)!["message"]!);
                }
            foreach (var body in new HttpContent[] { new ByteArrayContent(big), new Unsized(big) })
            {
                var r = await c.PostAsync("/api/import/partners", Typed(body));
                Assert.NotEqual(HttpStatusCode.RequestEntityTooLarge, r.StatusCode); Assert.True((int)r.StatusCode < 500);
            }
        }
        finally { process.Kill(); await process.WaitForExitAsync(); }
    }

    /// <summary>Danh sách đường được nhận nội dung lớn; thêm đường mới thì sửa ở đây cho có chủ ý.</summary>
    [Fact]
    public void OnlyFileAndImportRoutes_AcceptLargeBodies()
    {
        using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b => { b.UseSetting("Hak:Environment", "Test"); b.UseSetting("Hak:DataRoot", Path.Combine(TestHost.Root, $"routes-{Guid.NewGuid():N}")); });
        var large = f.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().Where(e => e.Metadata.GetMetadata<IRequestSizeLimitMetadata>() is not null).Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/')).Order(StringComparer.Ordinal);
        Assert.Equal(["/api/attachments/{entityType}/{entityId:guid}", "/api/bank-statements", "/api/exchange/journal-vouchers", "/api/form-records/", "/api/form-records/{id:guid}", "/api/import/accounts", "/api/import/assets", "/api/import/group-members", "/api/import/groups",
            "/api/import/items", "/api/import/opening-balances", "/api/import/opening-stock", "/api/import/partners", "/api/import/vouchers", "/api/payroll/import", "/api/tax/dossiers/{id:guid}/compare-xml", "/api/vat/einvoices/import"], large);
    }
}
