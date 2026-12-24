using System.Net;
using System.Net.Http.Json;
using Hak.Application.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hak.Integration.Tests;

/// <summary>Chạy sau reverse proxy: chỉ tin X-Forwarded-* do đúng proxy đã khai gửi tới; mặc định không tin ai.</summary>
public class ReverseProxyTests
{
    /// <summary>TestServer không có địa chỉ máy gọi: đặt theo tiêu đề của test, trước mọi middleware của phần mềm.</summary>
    private sealed class PeerFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (http, n) => { http.Connection.RemoteIpAddress = IPAddress.Parse(http.Request.Headers["X-Test-Peer"].ToString()); await n(); });
            next(app);
        };
    }

    private static WebApplicationFactory<Program> Host(params (string Key, string Value)[] settings)
    {
        Directory.CreateDirectory(TestHost.Root);
        var root = Path.Combine(TestHost.Root, $"proxy-{Guid.NewGuid():N}");
        return new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Hak:Environment", "Test");
            b.UseSetting("Hak:DataRoot", root);
            b.UseSetting("Hak:LoginRateLimitPerMinute", "2");
            foreach (var (k, v) in settings) b.UseSetting(k, v);
            b.ConfigureServices(s => s.AddSingleton<IStartupFilter, PeerFilter>());
        });
    }

    private static async Task<HttpStatusCode> LoginFrom(HttpClient c, string peer, string? forwardedFor)
    {
        using var r = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { userName = "khong-co", password = "Sai-mat-khau-1" }) };
        r.Headers.Add("X-Test-Peer", peer);
        if (forwardedFor is not null) r.Headers.Add("X-Forwarded-For", forwardedFor);
        return (await c.SendAsync(r)).StatusCode;
    }

    [Fact]
    public async Task TrustedProxy_GivesEachClientItsOwnLoginLimit()
    {
        await using var f = Host(("Hak:ReverseProxy:KnownProxies", "192.168.1.5"));
        var c = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginFrom(c, "192.168.1.5", "192.168.1.20"));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginFrom(c, "192.168.1.5", "192.168.1.20"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await LoginFrom(c, "192.168.1.5", "192.168.1.20"));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginFrom(c, "192.168.1.5", "192.168.1.21"));
        // Máy khách tự ghi thêm địa chỉ giả phía trước: chỉ lấy địa chỉ do proxy nối vào cuối.
        Assert.Equal(HttpStatusCode.TooManyRequests, await LoginFrom(c, "192.168.1.5", "10.9.9.9, 192.168.1.20"));
    }

    [Theory]
    [InlineData(null)]                    // chưa khai proxy
    [InlineData("192.168.1.5")]           // có khai, nhưng yêu cầu đến từ máy khác
    public async Task UntrustedPeer_CannotChooseItsAddress(string? proxies)
    {
        await using var f = Host(proxies is null ? [] : [("Hak:ReverseProxy:KnownProxies", proxies)]);
        var c = f.CreateClient();
        await LoginFrom(c, "192.168.1.66", "10.0.0.1");
        await LoginFrom(c, "192.168.1.66", "10.0.0.2");
        Assert.Equal(HttpStatusCode.TooManyRequests, await LoginFrom(c, "192.168.1.66", "10.0.0.3"));
    }

    [Fact]
    public async Task Https_IsRecognisedOnlyThroughTheTrustedNetwork()
    {
        await using var f = Host(("Hak:ReverseProxy:KnownNetworks", "10.1.0.0/16"), ("Hak:Environment", "Production"), ("AllowedHosts", "erp.noibo"), ("Hak:SecretKey", Convert.ToBase64String(new byte[32].Select((_, i) => (byte)i).ToArray())));
        var c = f.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://erp.noibo") });
        async Task<bool> Hsts(string peer)
        {
            using var r = new HttpRequestMessage(HttpMethod.Get, "/api/setup/status");
            r.Headers.Add("X-Test-Peer", peer);
            r.Headers.Add("X-Forwarded-For", "192.168.1.20");
            r.Headers.Add("X-Forwarded-Proto", "https");
            var a = await c.SendAsync(r);
            Assert.True(a.IsSuccessStatusCode, a + await a.Content.ReadAsStringAsync());
            return a.Headers.Contains("Strict-Transport-Security");
        }
        Assert.True(await Hsts("10.1.2.3"));
        Assert.False(await Hsts("10.2.2.3"));
    }

    [Theory]
    [InlineData("Hak:ReverseProxy:KnownProxies", "proxy-noi-bo")]
    [InlineData("Hak:ReverseProxy:KnownNetworks", "192.168.1.0/99")]
    [InlineData("Hak:ReverseProxy:KnownNetworks", "0.0.0.0/0")]     // tin mọi máy = không còn chặn giả mạo
    public void WrongConfiguration_StopsTheServer(string key, string value)
    {
        using var f = Host((key, value));
        var ex = Assert.ThrowsAny<Exception>(() => f.CreateClient());
        Assert.Contains("Hak:ReverseProxy", ex.ToString());
    }

    [Fact]
    public async Task DirectOpen_IsRefusedBehindAProxy()
    {
        await using var f = Host(("Hak:ReverseProxy:KnownProxies", "127.0.0.1"));
        _ = f.CreateClient();
        Assert.Contains("proxy", f.Services.GetRequiredService<DirectAccess>().UnavailableReason!);
    }
}
