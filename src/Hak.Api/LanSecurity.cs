using System.Net;

namespace Hak.Api;

/// <summary>
/// SEC2-03: chạy trong mạng LAN bằng HTTP thuần thì mật khẩu và token đi dạng rõ. Hàm này nhận ra địa chỉ nghe HTTP không phải loopback;
/// Program ghi cảnh báo khi khởi động và, nếu bật <c>Hak:RequireTlsForLan=true</c> ở Production, từ chối khởi động. Chưa thay thế được TLS thật (chứng chỉ + Kestrel HTTPS — việc triển khai).
/// </summary>
public static class LanSecurity
{
    public static IReadOnlyList<string> InsecureLanUrls(IEnumerable<string> urls)
        => urls.Select(u => u.Trim()).Where(u => u.Length > 0).Where(IsInsecureLan).ToList();

    /// <summary>
    /// Khóa gom yêu cầu của một nơi gửi để giới hạn số lần đăng nhập. Địa chỉ IPv6 trên internet gom theo dải /64: nhà mạng cấp cả dải cho một thuê bao, gom theo từng địa chỉ thì
    /// người dò mật khẩu chỉ việc đổi địa chỉ. IPv6 trong mạng nội bộ giữ nguyên, vì ở đó cả công ty chung một dải /64.
    /// </summary>
    public static string ClientKey(IPAddress? ip)
    {
        if (ip is null) return "local";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6 || IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6SiteLocal) return ip.ToString();
        var b = ip.GetAddressBytes();
        b.AsSpan(8).Clear();
        return new IPAddress(b) + "/64";
    }

    private static bool IsInsecureLan(string url) => IsLan(url, httpOnly: true);

    /// <summary>Địa chỉ nghe mà máy khác trong mạng tới được (không phải loopback).</summary>
    public static bool IsLan(string url) => IsLan(url, httpOnly: false);

    private static bool IsLan(string url, bool httpOnly)
    {
        // Mẫu Kestrel "http://*:5080", "http://+:5080" nghe mọi giao diện.
        var normalized = url.Replace("://*", "://0.0.0.0", StringComparison.Ordinal).Replace("://+", "://0.0.0.0", StringComparison.Ordinal);
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) || httpOnly && !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)) return false;
        var host = uri.Host.Trim('[', ']');
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return false;
        return !(IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
    }
}
