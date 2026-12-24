using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Hak.Api;

/// <summary>
/// Chạy sau reverse proxy trong mạng LAN: đọc địa chỉ máy khách và giao thức gốc từ X-Forwarded-For / X-Forwarded-Proto, CHỈ khi yêu cầu đến từ proxy đã khai.
/// Mặc định không khai = không đọc tiêu đề nào, vì ai cũng tự ghi được các tiêu đề này để né giới hạn đăng nhập. Cấu hình: Hak:ReverseProxy:KnownProxies (địa chỉ IP),
/// Hak:ReverseProxy:KnownNetworks (dải, ví dụ 192.168.1.0/28), nhiều giá trị cách nhau bằng dấu chấm phẩy; Hak:ReverseProxy:ForwardLimit = số lớp proxy (mặc định 1).
/// Không đọc X-Forwarded-Host: proxy phải giữ nguyên tiêu đề Host.
/// </summary>
public static class ReverseProxy
{
    private const string Section = "Hak:ReverseProxy:";

    /// <summary>null khi không khai proxy nào. Khai sai thì dừng khởi động, không lặng lẽ bỏ qua.</summary>
    public static ForwardedHeadersOptions? Options(IConfiguration config)
    {
        var proxies = Split(config[Section + "KnownProxies"]).Select(v => IPAddress.TryParse(v, out var ip) && !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any) ? ip : throw Invalid("KnownProxies", v, "phải là địa chỉ IP của proxy")).ToList();
        var networks = Split(config[Section + "KnownNetworks"]).Select(v => System.Net.IPNetwork.TryParse(v, out var n) && n.PrefixLength > 0 ? n : throw Invalid("KnownNetworks", v, "phải là dải dạng 192.168.1.0/28 và không được là mọi địa chỉ")).ToList();
        if (proxies.Count == 0 && networks.Count == 0) return null;
        var limit = config.GetValue(Section + "ForwardLimit", 1);
        if (limit is < 1 or > 5) throw Invalid("ForwardLimit", limit.ToString(), "từ 1 đến 5");
        var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, ForwardLimit = limit };
        // Bỏ giá trị mặc định (loopback): chỉ tin đúng những gì được khai.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var p in proxies) options.KnownProxies.Add(p);
        foreach (var n in networks) options.KnownIPNetworks.Add(n);
        return options;
    }

    private static string[] Split(string? v) => (v ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    private static InvalidOperationException Invalid(string key, string value, string rule) => new($"{Section}{key} '{value}' không hợp lệ: {rule}.");
}
