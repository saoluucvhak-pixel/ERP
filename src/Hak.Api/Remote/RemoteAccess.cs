using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Hak.Application.Security;
using Hak.Domain.Common;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Hak.Api.Remote;

/// <summary>Ai mở được phần mềm đang chạy trên máy này. Mode: Machine (chỉ máy này) | Lan (mạng nội bộ) | Internet. Certificate: None (chỉ Lan) | File | LetsEncrypt (chỉ Internet).</summary>
public sealed record RemoteAccessSettings(string Mode, string? Address = null, int Port = 443, string Certificate = "None", string? Email = null)
{
    public static readonly RemoteAccessSettings Machine = new("Machine");
    public bool IsInternet => Mode == "Internet";
    public bool IsOpen => Mode is "Lan" or "Internet";
    public bool UsesHttps => Certificate != "None";
    public string? PublicUrl => Address is null ? null : $"{(UsesHttps ? "https" : "http")}://{(IPAddress.TryParse(Address, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{Address}]" : Address)}{(Port == (UsesHttps ? 443 : 80) ? "" : ":" + Port)}";
}

/// <summary>
/// Địa chỉ nghe ra ngoài và chứng chỉ HTTPS. Đọc tệp cạnh dữ liệu trước khi mở cổng; tệp hỏng, cổng bận hay thiếu điều kiện thì KHÔNG mở ra ngoài,
/// phần mềm vẫn chạy trên máy này và màn Quản trị nêu lý do. Mở ra internet thì chỉ HTTPS; cổng HTTP chỉ trả lời Let's Encrypt và chuyển sang HTTPS.
/// </summary>
public sealed class RemoteAccess : IDisposable
{
    private readonly string settingsFile, certificateFile;
    private readonly MasterKey key;
    private volatile Loaded? loaded;
    private sealed record Loaded(X509Certificate2 Leaf, SslStreamCertificateContext Context, X509Certificate2Collection All);
    /// <summary>Bắt tay HTTPS của Kestrel tối đa 10 giây: sau từng này thì không kết nối nào còn cần khóa của chứng chỉ cũ.</summary>
    private static readonly TimeSpan KeepReplaced = TimeSpan.FromMinutes(2);

    public RemoteAccess(string dataDir, MasterKey key, int httpPort)
    {
        (settingsFile, certificateFile, AccountFile, this.key, HttpPort) = (Path.Combine(dataDir, "remote-access.json"), Path.Combine(dataDir, "https-certificate.dat"), Path.Combine(dataDir, "acme-account.dat"), key, httpPort);
        try { Settings = Read(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { (Settings, Problem) = (RemoteAccessSettings.Machine, $"Không đọc được tệp {settingsFile} nên chỉ mở trên máy này. Chọn lại rồi lưu."); }
        LoadCertificate();
    }

    public string AccountFile { get; }
    /// <summary>Cổng HTTP cho Let's Encrypt kiểm tra; Let's Encrypt luôn gọi vào cổng 80 từ bên ngoài.</summary>
    public int HttpPort { get; }
    /// <summary>Lựa chọn lúc khởi động; đổi thì có hiệu lực ở lần mở phần mềm sau.</summary>
    public RemoteAccessSettings Settings { get; }
    public bool Listening { get; private set; }
    public bool HttpListening { get; private set; }
    public string? Problem { get; private set; }
    public X509Certificate2? Certificate => loaded?.Leaf;
    /// <summary>Câu trả lời cho Let's Encrypt khi kiểm tra quyền dùng địa chỉ: mã → nội dung.</summary>
    public ConcurrentDictionary<string, string> Challenges { get; } = new();

    private RemoteAccessSettings Read() => File.Exists(settingsFile) ? JsonSerializer.Deserialize<RemoteAccessSettings>(File.ReadAllText(settingsFile)) is { Mode: "Machine" or "Lan" or "Internet" } s ? s : throw new JsonException() : RemoteAccessSettings.Machine;

    public void Save(RemoteAccessSettings s) => Replace(settingsFile, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));

    internal static void Replace(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>Thêm địa chỉ nghe ra ngoài vào các địa chỉ đang khai cho máy này.</summary>
    public void Listen(WebApplicationBuilder builder, bool requireTls)
    {
        if (!Settings.IsOpen) return;
        if (!Settings.UsesHttps && (Settings.IsInternet || requireTls)) { Problem = "Chưa có HTTPS nên không mở ra ngoài."; return; }
        if (!PortFree(Settings.Port)) { Problem = $"Cổng {Settings.Port} đang bị chương trình khác dùng nên chưa mở ra ngoài được. Đóng chương trình đó hoặc chọn cổng khác, rồi mở lại phần mềm."; return; }
        var local = builder.Configuration["urls"] is { Length: > 0 } u ? u : "http://localhost:5000";
        var urls = new List<string> { local, $"{(Settings.UsesHttps ? "https" : "http")}://*:{Settings.Port}" };
        if (Settings.IsInternet)
        {
            HttpListening = HttpPort != Settings.Port && PortFree(HttpPort);
            if (HttpListening) urls.Add($"http://*:{HttpPort}");
            else if (Settings.Certificate == "LetsEncrypt") Problem = $"Cổng {HttpPort} đang bị chương trình khác dùng nên không xin được chứng chỉ Let's Encrypt.";
        }
        // Danh sách tên máy được nhận chỉ gồm máy này: thêm đúng địa chỉ người dùng sẽ gõ, không mở cho mọi tên.
        if (builder.Configuration["AllowedHosts"] is { Length: > 0 } hosts && hosts != "*")
            builder.Configuration["AllowedHosts"] = string.Join(';', new[] { hosts }.Concat(PublicHosts()));
        builder.WebHost.UseUrls([.. urls]);
        builder.WebHost.ConfigureKestrel(o => o.ConfigureHttpsDefaults(h =>
        {
            h.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
            h.ServerCertificateSelector = (_, _) => loaded?.Leaf;
            // Gửi kèm chứng chỉ trung gian: thiếu thì trình duyệt điện thoại báo không tin cậy.
            h.OnAuthenticate = (_, ssl) => { if (loaded is { } c) (ssl.ServerCertificateSelectionCallback, ssl.ServerCertificateContext) = (null, c.Context); };
        }));
        Listening = true;
    }

    private IEnumerable<string> PublicHosts()
    {
        if (Settings.Address is { } a) yield return IPAddress.TryParse(a, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{a}]" : a;
        if (Settings.IsInternet) yield break;
        yield return Environment.MachineName;
        foreach (var lan in LanAddresses()) yield return lan;
    }

    /// <summary>Các địa chỉ IPv4 của máy này trong mạng.</summary>
    public static string[] LanAddresses()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).Distinct()];
        }
        catch (NetworkInformationException) { return []; }
    }

    public static bool PortFree(int port)
    {
        try
        {
            using var any = new TcpListener(IPAddress.Any, port) { ExclusiveAddressUse = true };
            any.Start();
            return true;
        }
        catch (SocketException) { return false; }
    }

    /// <summary>Yêu cầu đi vào bằng cổng mở ra internet.</summary>
    public bool IsFromInternet(HttpContext http) => Listening && Settings.IsInternet && http.Connection.LocalPort == Settings.Port;

    /// <summary>true = đã trả lời xong, không đi tiếp vào phần mềm.</summary>
    public async Task<bool> HandleAsync(HttpContext http)
    {
        if (HttpListening && http.Connection.LocalPort == HttpPort)
        {
            const string prefix = "/.well-known/acme-challenge/";
            var path = http.Request.Path.Value ?? "";
            if (path.StartsWith(prefix, StringComparison.Ordinal) && Challenges.TryGetValue(path[prefix.Length..], out var answer))
            {
                http.Response.ContentType = "application/octet-stream";
                await http.Response.WriteAsync(answer);
            }
            // Địa chỉ đích lấy từ thiết lập, không lấy từ tiêu đề Host của người gửi.
            else if ((HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)) && !http.Request.Path.StartsWithSegments("/api")) http.Response.Redirect(Settings.PublicUrl + "/");
            else http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return true;
        }
        // Khởi tạo và nối dữ liệu chỉ làm trong công ty: người ngoài không được giành quyền quản trị của một cơ sở dữ liệu còn trống.
        if (IsFromInternet(http) && http.Request.Path.StartsWithSegments("/api/setup") && !http.Request.Path.StartsWithSegments("/api/setup/status"))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            await http.Response.WriteAsJsonAsync(new { code = ErrorCodes.Forbidden, message = "Chỉ thiết lập được từ máy chạy phần mềm." });
            return true;
        }
        // Trỏ phần mềm sang máy chủ dữ liệu khác, hoặc thử kết nối tới một địa chỉ trong mạng: chỉ làm trong công ty. Người lấy được phiên quản trị từ ngoài không dò được máy và cổng nội bộ.
        if (IsFromInternet(http) && http.Request.Path.StartsWithSegments("/api/admin/database") && !HttpMethods.IsGet(http.Request.Method))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            await http.Response.WriteAsJsonAsync(new { code = ErrorCodes.Forbidden, message = "Nơi lưu dữ liệu chỉ đổi được từ máy chủ hoặc mạng nội bộ, không đổi được khi vào từ internet." });
            return true;
        }
        // Đăng ký mã xác thực lần hai chỉ làm trong công ty: người có mật khẩu bị lộ của một tài khoản chưa bật mã không tự gắn mã vào điện thoại của mình từ ngoài được.
        if (IsFromInternet(http) && (http.Request.Path.StartsWithSegments("/api/me/totp/begin") || http.Request.Path.StartsWithSegments("/api/me/totp/confirm")))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            await http.Response.WriteAsJsonAsync(new { code = ErrorCodes.Forbidden, message = "Mã xác thực chỉ bật được từ máy chủ hoặc mạng nội bộ, không bật được khi vào từ internet. Vào mạng của công ty để bật mã rồi mới làm việc từ ngoài." });
            return true;
        }
        // Thư mục chép bản sao lưu tự động (có thể là đường dẫn mạng \\máy\thư mục) và lệnh chạy sao lưu chép ra đó: như nơi lưu dữ liệu, chỉ đổi, chạy từ máy chủ hoặc mạng nội bộ,
        // để người lấy được phiên quản trị từ ngoài không bắt máy chủ mở kết nối ra máy lạ hay dò máy, thư mục trong mạng.
        if (IsFromInternet(http) && (http.Request.Path.StartsWithSegments("/api/admin/backups/auto-config") || http.Request.Path.StartsWithSegments("/api/admin/backups/auto-run")) && !HttpMethods.IsGet(http.Request.Method))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            await http.Response.WriteAsJsonAsync(new { code = ErrorCodes.Forbidden, message = "Sao lưu tự động chỉ đổi thiết lập và chạy được từ máy chủ hoặc mạng nội bộ, không làm được khi vào từ internet." });
            return true;
        }
        return false;
    }

    // ── Chứng chỉ ─────────────────────────────────────────────────────────────────────────────

    private void LoadCertificate()
    {
        if (!File.Exists(certificateFile)) return;
        try { Use(Convert.FromBase64String(key.Reveal(File.ReadAllText(certificateFile)))); }
        catch (Exception ex) when (ex is CryptographicException or FormatException or IOException or UnauthorizedAccessException or InvalidOperationException or DomainException) { Problem ??= "Không đọc được chứng chỉ đã lưu (khóa chủ của máy đã đổi hoặc tệp hỏng). Nạp lại chứng chỉ."; }
    }

    private void Use(byte[] pfx)
    {
        var all = X509CertificateLoader.LoadPkcs12Collection(pfx, null, X509KeyStorageFlags.Exportable);
        var leaf = all.First(c => c.HasPrivateKey);
        var old = loaded;
        loaded = new(leaf, SslStreamCertificateContext.Create(leaf, [.. all.Where(c => c != leaf)], offline: true), all);
        if (old is not null) _ = Task.Delay(KeepReplaced).ContinueWith(_ => Release(old), TaskScheduler.Default);
    }

    /// <summary>
    /// Windows ghi khóa riêng của tệp .pfx vừa nạp ra một tệp tạm và chỉ xóa khi chứng chỉ được giải phóng; không giải phóng thì mỗi lần gia hạn, mỗi lần tắt phần mềm để lại một tệp khóa.
    /// Không dùng được EphemeralKeySet (khóa chỉ ở bộ nhớ): máy chủ HTTPS trên Windows không nhận loại khóa đó.
    /// </summary>
    private static void Release(Loaded old) { foreach (var c in old.All) c.Dispose(); }

    /// <summary>Gọi khi phần mềm đã ngừng nhận kết nối.</summary>
    public void Dispose() { if (Interlocked.Exchange(ref loaded, null) is { } last) Release(last); }

    /// <summary>Lưu chứng chỉ (mã hóa bằng khóa chủ) và dùng ngay cho kết nối mới, không phải mở lại phần mềm.</summary>
    public void StoreCertificate(X509Certificate2Collection chain)
    {
        if (!key.IsConfigured) throw new DomainException(ErrorCodes.NotSupported, "Máy chưa có khóa chủ nên không cất chứng chỉ được.");
        var pfx = chain.Export(X509ContentType.Pkcs12)!;
        Use(pfx);
        Replace(certificateFile, key.Protect(Convert.ToBase64String(pfx)));
    }

    /// <summary>Đọc tệp nhà cung cấp gửi: .pfx/.p12 kèm mật khẩu, hoặc .crt/.pem kèm khóa .key.</summary>
    public static X509Certificate2Collection Parse(byte[] certificate, string? privateKey, string? password)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(privateKey) && !certificate.AsSpan().StartsWith("-----"u8))
            {
                var pfx = X509CertificateLoader.LoadPkcs12Collection(certificate, password, X509KeyStorageFlags.Exportable);
                if (!pfx.Any(c => c.HasPrivateKey)) throw Invalid("Tệp không có khóa riêng. Xuất lại tệp .pfx kèm khóa riêng.");
                return Ordered(pfx, pfx.First(c => c.HasPrivateKey));
            }
            var pem = System.Text.Encoding.UTF8.GetString(certificate);
            var all = new X509Certificate2Collection();
            all.ImportFromPem(pem);
            var keyPem = string.IsNullOrWhiteSpace(privateKey) ? pem : privateKey;
            foreach (var c in all)
            {
                try { return Ordered(all, string.IsNullOrEmpty(password) ? X509Certificate2.CreateFromPem(c.ExportCertificatePem(), keyPem) : X509Certificate2.CreateFromEncryptedPem(c.ExportCertificatePem(), keyPem, password)); }
                catch (Exception ex) when (ex is CryptographicException or ArgumentException) { /* khóa không thuộc chứng chỉ này: thử chứng chỉ kế tiếp */ }
            }
            throw Invalid("Khóa riêng không khớp chứng chỉ, hoặc sai mật khẩu của khóa.");
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException) { throw Invalid("Không đọc được chứng chỉ. Kiểm tra đúng tệp và mật khẩu."); }

        static DomainException Invalid(string m) => new(ErrorCodes.ValidationFailed, m);
        static X509Certificate2Collection Ordered(X509Certificate2Collection all, X509Certificate2 leaf) => [leaf, .. all.Where(c => c.Thumbprint != leaf.Thumbprint)];
    }

    /// <summary>Vì sao chứng chỉ không dùng được cho địa chỉ này; null = dùng được.</summary>
    public static string? CertificateProblem(X509Certificate2? c, string? address, DateTime utcNow)
        => c is null ? "Chưa có chứng chỉ."
            : utcNow > c.NotAfter.ToUniversalTime() ? $"Chứng chỉ đã hết hạn ngày {c.NotAfter:dd/MM/yyyy}."
            : utcNow < c.NotBefore.ToUniversalTime() ? $"Chứng chỉ chỉ có hiệu lực từ {c.NotBefore:dd/MM/yyyy}."
            : address is null || !c.MatchesHostname(address) ? $"Chứng chỉ không cấp cho địa chỉ {address}." : null;

    /// <summary>Gia hạn khi còn dưới một phần ba thời hạn: đúng cho cả chứng chỉ 90 ngày lẫn chứng chỉ 6 ngày của địa chỉ IP.</summary>
    public static bool NeedsRenewal(X509Certificate2? c, string? address, DateTime utcNow)
        => CertificateProblem(c, address, utcNow) is not null || c!.NotAfter.ToUniversalTime() - utcNow < (c.NotAfter - c.NotBefore) / 3;
}
