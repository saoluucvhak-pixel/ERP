using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Hak.Application.Security;

/// <summary>
/// Kênh cục bộ của chế độ "Mở trực tiếp". Khóa nằm trong tệp chỉ tài khoản Windows đang dùng đọc được; tệp "Chay HAK.cmd" gọi HAK.exe --direct-ticket để ký một vé
/// dùng MỘT lần, sống ngắn, rồi mở trình duyệt với vé đó. Ai không đọc được tệp khóa (người dùng Windows khác, máy khác trong mạng) thì không tạo được vé.
/// </summary>
public sealed class DirectAccess(string? keyFile, Func<string?>? unavailableReason = null)
{
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<string, long> used = new(StringComparer.Ordinal);

    /// <summary>Lý do máy chủ này không được mở trực tiếp (LAN, PostgreSQL); null = được.</summary>
    public string? UnavailableReason => keyFile is null ? "Máy chủ này chưa cấu hình chế độ mở trực tiếp." : unavailableReason?.Invoke();

    public static string CreateTicket(byte[] key, DateTime utcNow)
    {
        var body = $"{new DateTimeOffset(utcNow.Add(TicketLifetime)).ToUnixTimeSeconds()}.{Url(RandomNumberGenerator.GetBytes(18))}";
        return $"{body}.{Url(Mac(key, body))}";
    }

    /// <summary>Khóa hiện có trên máy; <paramref name="create"/> = tạo nếu chưa có.</summary>
    public byte[]? Key(bool create = false) => keyFile is not null && (create || File.Exists(keyFile)) ? SecretProtector.LoadOrCreateKey(null, keyFile) : null;

    public static string HashOf(byte[] key) => Convert.ToHexStringLower(SHA256.HashData(key));

    /// <summary>Đúng chữ ký của khóa trên máy này, chưa hết hạn, chưa dùng. Vé hợp lệ bị đánh dấu đã dùng ngay.</summary>
    public bool Consume(string? ticket, DateTime utcNow)
    {
        if (ticket is null || ticket.Length > 200 || Key() is not { } key) return false;
        var cut = ticket.LastIndexOf('.');
        if (cut <= 0) return false;
        var body = ticket[..cut];
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Url(Mac(key, body))), Encoding.ASCII.GetBytes(ticket[(cut + 1)..]))) return false;
        var now = new DateTimeOffset(utcNow).ToUnixTimeSeconds();
        if (!long.TryParse(body.Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var expires) || expires < now) return false;
        foreach (var (old, at) in used) if (at < now) used.TryRemove(old, out _);
        return used.TryAdd(body, expires);
    }

    /// <summary>Bật đăng nhập: bỏ khóa cũ, vé đã ký không còn giá trị. Không xóa được tệp thì vẫn an toàn vì CSDL đã xóa mã băm.</summary>
    public void Forget()
    {
        try { if (keyFile is not null) File.Delete(keyFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static byte[] Mac(byte[] key, string body) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes("hak-direct-v1|" + body));
    private static string Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
