using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using Hak.Api.Remote;
using Hak.Application.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Hak.Integration.Tests;

/// <summary>Mở ra internet: chạy phần mềm thật ở tiến trình riêng, vào bằng HTTPS thật, xin chứng chỉ từ một nơi cấp ACME dựng trong test (kiểm chữ ký, nonce và câu trả lời).</summary>
public sealed class RemoteAccessTests
{
    private const string Domain = "erp.congty.example", Pw = "Mat-khau-quan-tri-1";
    private static readonly MasterKey Key = new([.. Enumerable.Range(1, 32).Select(i => (byte)i)]);

    private static int FreePort() { using var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); return ((IPEndPoint)l.LocalEndpoint).Port; }

    /// <summary>Gốc → trung gian → chứng chỉ máy chủ, như nơi cấp thật.</summary>
    private sealed class Authority
    {
        public X509Certificate2 Root { get; }
        public X509Certificate2 Middle { get; }
        public Authority()
        {
            Root = Make("CN=Goc thu", null, ca: true); Middle = Make("CN=Trung gian thu", Root, ca: true);
        }
        private static X509Certificate2 Make(string name, X509Certificate2? issuer, bool ca)
        {
            var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var r = new CertificateRequest(name, key, HashAlgorithmName.SHA256);
            r.CertificateExtensions.Add(new X509BasicConstraintsExtension(ca, false, 0, true));
            var (from, to) = (DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(ca && issuer is null ? 400 : 300));
            return issuer is null ? r.CreateSelfSigned(from, to) : r.Create(issuer, from, to, RandomNumberGenerator.GetBytes(8)).CopyWithPrivateKey(key);
        }
        public X509Certificate2 Sign(PublicKey key, string name, int days = 90)
        {
            var r = new CertificateRequest(new X500DistinguishedName(""), key, HashAlgorithmName.SHA256);
            var san = new SubjectAlternativeNameBuilder(); san.AddDnsName(name); r.CertificateExtensions.Add(san.Build());
            return r.Create(Middle.SubjectName, X509SignatureGenerator.CreateForECDsa(Middle.GetECDsaPrivateKey()!), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(days), RandomNumberGenerator.GetBytes(8));
        }
        public (string Certificate, string Key) Issue(string name, int days = 90)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var c = Sign(new PublicKey(key), name, days);
            return (c.ExportCertificatePem() + "\n" + Middle.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem());
        }
    }

    private sealed class App : IAsyncDisposable
    {
        private readonly string dir; private readonly string[] extra;
        private Process process = null!;
        public readonly int Local = FreePort(), Http = FreePort();
        public HttpClient Client { get; } = new();
        public App(string dir, params string[] extra) { (this.dir, this.extra) = (dir, extra); Client.BaseAddress = new Uri($"http://127.0.0.1:{Local}"); }
        public async Task<App> StartAsync()
        {
            var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AppContext.BaseDirectory };
            foreach (var a in new[] { Path.Combine(AppContext.BaseDirectory, "Hak.Api.dll"), "--urls", $"http://127.0.0.1:{Local}", "--Hak:Environment=Test", "--Hak:LoginRateLimitPerMinute=0", $"--Hak:DataRoot={dir}", $"--Hak:RemoteAccess:Folder={dir}",
                $"--Hak:RemoteAccess:HttpPort={Http}", "--Hak:SecretKey=" + Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()) }.Concat(extra)) start.ArgumentList.Add(a);
            process = Process.Start(start)!;
            _ = process.StandardOutput.ReadToEndAsync(); _ = process.StandardError.ReadToEndAsync();
            for (var i = 0; i < 300; i++)
            {
                try { if ((await Client.GetAsync("/api/setup/status")).IsSuccessStatusCode) return this; } catch (HttpRequestException) { /* chưa lên */ }
                Assert.False(process.HasExited, "phần mềm tắt khi khởi động");
                await Task.Delay(200);
            }
            throw new TimeoutException("phần mềm không khởi động");
        }
        public async Task ExitedAsync() { using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40)); await process.WaitForExitAsync(limit.Token); }
        public async ValueTask DisposeAsync() { Client.Dispose(); if (!process.HasExited) { process.Kill(); await process.WaitForExitAsync(); } }
    }

    /// <summary>Trình duyệt ở ngoài: tên miền trỏ về máy này, chỉ tin chứng chỉ gốc đã cho; <paramref name="middleSent"/> báo máy chủ có gửi chứng chỉ trung gian không.</summary>
    private static HttpClient Outside(Authority ca, int port, Action<bool>? middleSent = null) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseProxy = false,
        ConnectCallback = async (_, ct) => { var s = new Socket(SocketType.Stream, ProtocolType.Tcp); await s.ConnectAsync(IPAddress.Loopback, port, ct); return new NetworkStream(s, true); },
        SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (_, c, chain, errors) =>
            {
                if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch)) return false;
                middleSent?.Invoke(chain!.ChainPolicy.ExtraStore.Any(x => x.Thumbprint == ca.Middle.Thumbprint));
                using var own = new X509Chain();
                (own.ChainPolicy.TrustMode, own.ChainPolicy.RevocationMode) = (X509ChainTrustMode.CustomRootTrust, X509RevocationMode.NoCheck);
                own.ChainPolicy.CustomTrustStore.Add(ca.Root); own.ChainPolicy.ExtraStore.AddRange(chain!.ChainPolicy.ExtraStore);
                return own.Build(new X509Certificate2(c!));
            },
        },
    });

    private static async Task<JsonNode> Ok(Task<HttpResponseMessage> call) { var r = await call; var t = await r.Content.ReadAsStringAsync(); Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {t}"); return t.Length == 0 ? new JsonObject() : JsonNode.Parse(t)!; }
    private static async Task<string> Refused(Task<HttpResponseMessage> call) { var r = await call; Assert.False(r.IsSuccessStatusCode); return (string)JsonNode.Parse(await r.Content.ReadAsStringAsync())!["message"]!; }
    private static string Folder() => Directory.CreateDirectory(Path.Combine(TestHost.Root, $"remote-{Guid.NewGuid():N}")).FullName;

    [Fact]
    public async Task OwnCertificate_OpensOnlyHttps_AndOnlyAfterTheSafetyConditions()
    {
        if (TestHost.PostgresServer is not null) return;   // không phụ thuộc loại cơ sở dữ liệu
        var (dir, ca, port) = (Folder(), new Authority(), FreePort());
        await using var app = await new App(dir).StartAsync();
        var http = app.Client;
        await Ok(http.PostAsJsonAsync("/api/setup/bootstrap", new { userName = "admin", fullName = "Quản trị", password = Pw }));
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)(await Ok(http.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = Pw })))["token"]!);
        var wanted = new { mode = "Internet", address = Domain, port, certificate = "File" };
        Assert.Contains("mã xác thực", await Refused(http.PostAsJsonAsync("/api/admin/remote-access", wanted)));

        var secret = (string)(await Ok(http.PostAsJsonAsync("/api/me/totp/begin", new { password = Pw })))["secret"]!;
        var recovery = (await Ok(http.PostAsJsonAsync("/api/me/totp/confirm", new { code = Totp.Code(secret, Totp.StepAt(DateTime.UtcNow)) })))["recovery"]!.AsArray().Select(x => (string)x!).ToList();
        await Ok(http.PostAsJsonAsync("/api/admin/access-mode/totp", new { required = true }));
        Assert.Contains("Chưa có chứng chỉ", await Refused(http.PostAsJsonAsync("/api/admin/remote-access", wanted)));

        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
        var (good, key) = ca.Issue(Domain);
        Assert.Contains("không khớp", await Refused(http.PostAsJsonAsync("/api/admin/remote-access/certificate", new { certificate = B64(good), privateKey = ca.Issue(Domain).Key })));
        var other = ca.Issue("khac.example");
        await Ok(http.PostAsJsonAsync("/api/admin/remote-access/certificate", new { certificate = B64(other.Certificate), privateKey = other.Key }));
        Assert.Contains("không cấp cho địa chỉ", await Refused(http.PostAsJsonAsync("/api/admin/remote-access", wanted)));
        await Ok(http.PostAsJsonAsync("/api/admin/remote-access/certificate", new { certificate = B64(good), privateKey = key }));
        Assert.DoesNotContain("PRIVATE KEY", File.ReadAllText(Path.Combine(dir, "https-certificate.dat")));
        foreach (var bad in new[] { "192.168.1.10", "100.70.1.1", "127.0.0.1", "congty", "erp congty.vn" })
            await Refused(http.PostAsJsonAsync("/api/admin/remote-access", new { mode = "Internet", address = bad, port, certificate = "File" }));
        await Refused(http.PostAsJsonAsync("/api/admin/remote-access", new { mode = "Internet", address = Domain, port, certificate = "None", acceptPlainHttp = true }));   // internet không bao giờ mở HTTP
        await Ok(http.PostAsJsonAsync("/api/admin/remote-access", wanted));
        await app.ExitedAsync();

        await app.StartAsync();
        bool? middle = null;
        using var outside = Outside(ca, port, m => middle = m);
        outside.BaseAddress = new Uri($"https://{Domain}:{port}");
        await Ok(outside.GetAsync("/api/setup/status"));
        Assert.True(middle, "phải gửi kèm chứng chỉ trung gian");
        Assert.Contains("máy chạy phần mềm", await Refused(outside.PostAsJsonAsync("/api/setup/bootstrap", new { userName = "x", fullName = "x", password = Pw })));
        var login = await outside.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = Pw });
        Assert.Contains("TOTP_REQUIRED", await login.Content.ReadAsStringAsync());
        outside.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (string)(await Ok(outside.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = Pw, code = recovery[0] })))["token"]!);
        var state = await Ok(outside.GetAsync("/api/admin/remote-access"));
        Assert.True((bool)state["listening"]!); Assert.Null((string?)state["problem"]);
        // Từ internet không trỏ được phần mềm sang máy chủ dữ liệu khác, không dò được máy và cổng trong mạng; tại máy chủ thì vẫn thử được.
        var probe = new { host = "127.0.0.1", port = 1, database = "erp", userName = "erp", password = "x" };
        foreach (var path in new[] { "/check", "/connection/check", "/connection", "/move", "/attachments" }) Assert.Contains("mạng nội bộ", await Refused(outside.PostAsJsonAsync("/api/admin/database" + path, probe)));
        Assert.Contains("internet", (string)(await Ok(outside.GetAsync("/api/admin/database")))["blocker"]!);
        // Đợt rà mã 29/12/2026: từ internet không bật mã xác thực (tài khoản chưa có mã không tự gắn mã bằng mật khẩu bị lộ được),
        // không đổi thư mục chép sao lưu tự động hay chạy sao lưu chép ra ngoài (đường dẫn mạng \\máy-lạ\x); xem trạng thái thì vẫn được.
        foreach (var path in new[] { "/api/me/totp/begin", "/api/me/totp/confirm" }) Assert.Contains("mạng nội bộ", await Refused(outside.PostAsJsonAsync(path, new { password = Pw, code = "000000" })));
        Assert.Contains("mạng nội bộ", await Refused(outside.PutAsJsonAsync("/api/admin/backups/auto-config", new { enabled = true, time = "02:00", copyPath = @"\\203.0.113.5\x", keepDays = 30 })));
        Assert.Contains("mạng nội bộ", await Refused(outside.PostAsync("/api/admin/backups/auto-run", null)));
        await Ok(outside.GetAsync("/api/admin/backups/auto-status"));
        var local = await Refused(http.PostAsJsonAsync("/api/admin/database/check", probe));
        Assert.Contains("Không kết nối được PostgreSQL", local); Assert.DoesNotContain("Failed to connect", local); Assert.DoesNotContain("(", local);
        Assert.Contains("giữ mã xác thực", await Refused(outside.PostAsJsonAsync("/api/admin/access-mode/totp", new { required = false })));
        // Đang mở ra ngoài: chứng chỉ thay vào phải đúng địa chỉ.
        Assert.Contains("không cấp cho địa chỉ", await Refused(outside.PostAsJsonAsync("/api/admin/remote-access/certificate", new { certificate = B64(other.Certificate), privateKey = other.Key })));

        // Cổng HTTP: chỉ dẫn sang HTTPS theo địa chỉ đã khai, không nhận mật khẩu.
        using var plain = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { BaseAddress = new Uri($"http://127.0.0.1:{app.Http}") };
        var to = await plain.GetAsync("/bat-ky");
        Assert.Equal($"https://{Domain}:{port}/", to.Headers.Location!.ToString());
        plain.DefaultRequestHeaders.Host = "ke-xau.example";
        Assert.Equal(HttpStatusCode.BadRequest, (await plain.GetAsync("/bat-ky")).StatusCode);
        plain.DefaultRequestHeaders.Host = Domain;
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.PostAsJsonAsync("/api/auth/login", new { userName = "admin", password = Pw })).StatusCode);

        await Ok(outside.PostAsJsonAsync("/api/admin/remote-access", new { mode = "Machine" }));
        await app.ExitedAsync();
        await app.StartAsync();
        await Assert.ThrowsAsync<HttpRequestException>(() => Outside(ca, port).GetAsync($"https://{Domain}:{port}/"));
    }

    [Fact]
    public async Task LetsEncrypt_IssuesAndInstallsWithoutRestart()
    {
        if (TestHost.PostgresServer is not null) return;
        var (dir, ca, port) = (Folder(), new Authority(), FreePort());
        new RemoteAccess(dir, Key, 80).Save(new RemoteAccessSettings("Internet", Domain, port, "LetsEncrypt"));
        await using var acme = await FakeAcme.StartAsync(ca);
        await using var app = new App(dir, $"--Hak:RemoteAccess:AcmeDirectory={acme.Url}/dir");
        acme.ChallengePort = app.Http;
        await app.StartAsync();
        using var outside = Outside(ca, port);
        for (var i = 0; ; i++)
        {
            try { await Ok(outside.GetAsync($"https://{Domain}:{port}/api/setup/status")); break; }
            catch (HttpRequestException) when (i < 100) { await Task.Delay(200); }
            Assert.True(i < 100, "chưa có chứng chỉ. " + acme.Error);
        }
        Assert.Null(acme.Error);
        Assert.Equal(1, acme.BadNonces);   // lần đầu bị trả "badNonce" và phải tự gửi lại
        Assert.DoesNotContain("PRIVATE KEY", File.ReadAllText(Path.Combine(dir, "acme-account.dat")));
    }

    [Fact]
    public async Task BusyPortOrBrokenSettings_KeepsWorkingOnThisMachineOnly()
    {
        if (TestHost.PostgresServer is not null) return;
        var dir = Folder();
        using var busy = new TcpListener(IPAddress.Any, 0); busy.Start();
        new RemoteAccess(dir, Key, 80).Save(new RemoteAccessSettings("Internet", Domain, ((IPEndPoint)busy.LocalEndpoint).Port, "File"));
        await using (var app = await new App(dir).StartAsync()) await Ok(app.Client.GetAsync("/api/health"));
        await File.WriteAllTextAsync(Path.Combine(dir, "remote-access.json"), "{ hỏng");
        var broken = new RemoteAccess(dir, Key, 80);
        Assert.False(broken.Settings.IsOpen); Assert.Contains("Chọn lại", broken.Problem);
    }

    [Fact]
    public void LeafFirst_FindsTheCertificateOfTheKey_InAnyOrder()
    {
        var ca = new Authority();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256); using var leaf = ca.Sign(new PublicKey(key), Domain);
        var (mine, middle, root) = (leaf.ExportCertificatePem(), ca.Middle.ExportCertificatePem(), ca.Root.ExportCertificatePem());
        foreach (var order in new[] { new[] { mine, middle, root }, [middle, mine, root], [root, middle, mine] })
        {
            var chain = AcmeClient.LeafFirst(string.Join('\n', order), key);
            Assert.Equal(leaf.Thumbprint, chain[0].Thumbprint); Assert.True(chain[0].HasPrivateKey);
            Assert.Equal(3, chain.Count); Assert.All(chain.Skip(1), c => Assert.False(c.HasPrivateKey));
        }
        Assert.Contains("không trả về chứng chỉ của khóa", Assert.ThrowsAny<Exception>(() => AcmeClient.LeafFirst(middle, key)).Message);
    }

    [Theory]
    [InlineData(90, 31, false)]
    [InlineData(90, 29, true)]
    [InlineData(6, 3, false)]
    [InlineData(6, 1, true)]
    public void Renewal_StartsAtOneThirdOfTheLifetime(int days, int left, bool expected)
    {
        var ca = new Authority();
        using var c = X509Certificate2.CreateFromPem(ca.Issue(Domain, days - 1).Certificate);   // Issue lùi ngày bắt đầu 1 ngày
        Assert.Equal(expected, RemoteAccess.NeedsRenewal(c, Domain, c.NotAfter.ToUniversalTime().AddDays(-left)));
        Assert.True(RemoteAccess.NeedsRenewal(c, "khac.example", DateTime.UtcNow));
    }

    /// <summary>Nơi cấp chứng chỉ tối giản theo RFC 8555, đủ để bắt lỗi ở chữ ký, nonce, câu trả lời HTTP-01 và yêu cầu ký.</summary>
    private sealed class FakeAcme : IAsyncDisposable
    {
        private WebApplication app = null!; private readonly HashSet<string> nonces = []; private JsonNode? jwk; private string token = "", status = "pending", certificate = "";
        public string Url = ""; public string? Error; public int ChallengePort, BadNonces;

        public static async Task<FakeAcme> StartAsync(Authority ca)
        {
            var f = new FakeAcme { Url = $"http://127.0.0.1:{FreePort()}" };
            var b = WebApplication.CreateBuilder(); b.WebHost.UseUrls(f.Url); b.Logging.ClearProviders();
            f.app = b.Build();
            f.app.Run(async http => { try { await f.HandleAsync(http, ca); } catch (Exception ex) { f.Error = ex.ToString(); http.Response.StatusCode = 400; } });
            await f.app.StartAsync();
            return f;
        }
        private static byte[] D(string s) => System.Buffers.Text.Base64Url.DecodeFromChars(s);
        private static string E(byte[] b) => System.Buffers.Text.Base64Url.EncodeToString(b);

        private async Task HandleAsync(HttpContext http, Authority ca)
        {
            var path = http.Request.Path.Value!;
            var nonce = Guid.NewGuid().ToString("N"); nonces.Add(nonce); http.Response.Headers["Replay-Nonce"] = nonce;
            if (path == "/dir") { await http.Response.WriteAsJsonAsync(new { newNonce = Url + "/nonce", newAccount = Url + "/account", newOrder = Url + "/order" }); return; }
            if (path == "/nonce") return;
            Assert.Equal("application/jose+json", http.Request.ContentType);
            var body = (await JsonNode.ParseAsync(http.Request.Body))!;
            var (p, d) = ((string)body["protected"]!, (string)body["payload"]!);
            var header = JsonNode.Parse(D(p))!;
            Assert.Equal(Url + path, (string)header["url"]!); Assert.True(nonces.Remove((string)header["nonce"]!), "nonce lạ hoặc dùng lại");
            if (path == "/account") jwk = header["jwk"]!.DeepClone(); else Assert.Equal(Url + "/account/1", (string)header["kid"]!);
            using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = D((string)jwk!["x"]!), Y = D((string)jwk["y"]!) } });
            Assert.True(key.VerifyData(Encoding.ASCII.GetBytes($"{p}.{d}"), D((string)body["signature"]!), HashAlgorithmName.SHA256), "sai chữ ký");
            if (BadNonces == 0) { BadNonces++; http.Response.StatusCode = 400; await http.Response.WriteAsJsonAsync(new { type = "urn:ietf:params:acme:error:badNonce" }, options: null, contentType: "application/problem+json"); return; }
            var payload = d.Length == 0 ? null : JsonNode.Parse(D(d));
            object Order() => new { status, authorizations = new[] { Url + "/authz" }, finalize = Url + "/finalize", certificate = status == "valid" ? Url + "/cert" : null };
            switch (path)
            {
                case "/account": Assert.True((bool)payload!["termsOfServiceAgreed"]!); http.Response.Headers.Location = Url + "/account/1"; http.Response.StatusCode = 201; await http.Response.WriteAsJsonAsync(new { status = "valid" }); return;
                case "/order" when payload is not null:
                    Assert.Equal(Domain, (string)payload["identifiers"]![0]!["value"]!); token = Guid.NewGuid().ToString("N");
                    http.Response.Headers.Location = Url + "/order"; http.Response.StatusCode = 201; await http.Response.WriteAsJsonAsync(Order()); return;
                case "/order": await http.Response.WriteAsJsonAsync(Order()); return;
                case "/authz": await http.Response.WriteAsJsonAsync(new { status = status == "pending" ? "pending" : "valid", challenges = new[] { new { type = "http-01", token, url = Url + "/challenge" } } }); return;
                case "/challenge":
                    using (var client = new HttpClient())
                        Assert.Equal(token + "." + E(SHA256.HashData(Encoding.UTF8.GetBytes($$"""{"crv":"P-256","kty":"EC","x":"{{jwk["x"]}}","y":"{{jwk["y"]}}"}"""))),
                            await client.GetStringAsync($"http://127.0.0.1:{ChallengePort}/.well-known/acme-challenge/{token}"));
                    status = "ready"; await http.Response.WriteAsJsonAsync(new { status = "processing" }); return;
                case "/finalize":
                    Assert.Equal("ready", status);
                    var csr = CertificateRequest.LoadSigningRequest(D((string)payload!["csr"]!), HashAlgorithmName.SHA256, CertificateRequestLoadOptions.UnsafeLoadCertificateExtensions);
                    Assert.Contains(Domain, csr.CertificateExtensions.Select(x => x.Format(false)).First(x => x.Contains(Domain)));
                    certificate = ca.Middle.ExportCertificatePem() + "\n" + ca.Sign(csr.PublicKey, Domain).ExportCertificatePem();   // chứng chỉ trung gian đứng trước: không được tin thứ tự nơi cấp trả về
                    status = "valid";
                    await http.Response.WriteAsJsonAsync(new { status = "processing" }); return;
                case "/cert": http.Response.ContentType = "application/pem-certificate-chain"; await http.Response.WriteAsync(certificate); return;
                default: throw new InvalidOperationException(path);
            }
        }
        public ValueTask DisposeAsync() => app.DisposeAsync();
    }
}
