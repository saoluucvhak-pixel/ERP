using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Hak.Api;

/// <summary>
/// Dấu của bản đang chạy, gửi kèm mọi trả lời của /api: "mã.tệp-giao-diện". Phần đầu đổi khi máy chủ được nâng cấp; phần sau là tên tệp mã chính trong index.html đang phục vụ
/// (trống khi giao diện chạy riêng). Trang đang mở so hai phần này để biết mình còn chạy giao diện của bản cũ.
/// </summary>
public static partial class AppBuild
{
    public const string Header = "X-App-Build";

    [GeneratedRegex("""src="/assets/([A-Za-z0-9_.-]+\.js)["]""")]
    private static partial Regex EntryScript();

    public static string Read(string webRoot)
    {
        var index = Path.Combine(webRoot, "index.html");
        var html = File.Exists(index) ? File.ReadAllText(index) : "";
        // Sửa riêng phần nghiệp vụ thì tệp Hak.Api có thể không đổi, nên lấy mã của cả bốn phần.
        var parts = new[] { typeof(AppBuild), typeof(Hak.Application.Audit.AuditService), typeof(Hak.Data.HakDbContext), typeof(Hak.Domain.Common.MoneyMath) }.Select(t => t.Module.ModuleVersionId);
        var id = SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(parts) + html));
        return $"{Convert.ToHexStringLower(id)[..12]}.{EntryScript().Match(html).Groups[1].Value}";
    }
}
