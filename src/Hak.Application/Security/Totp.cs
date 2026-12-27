using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Hak.Application.Security;

/// <summary>Mã xác thực 6 số đổi mỗi 30 giây theo RFC 6238 (HMAC-SHA1): dạng mà Google Authenticator, Microsoft Authenticator và các ứng dụng cùng loại đều đọc được.</summary>
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string NewSecret() => ToBase32(RandomNumberGenerator.GetBytes(20));

    public static long StepAt(DateTime utc) => (long)(DateTime.SpecifyKind(utc, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalSeconds / 30;

    public static string Code(string secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var mac = HMACSHA1.HashData(FromBase32(secret), counter);
        var at = mac[^1] & 0xf;
        return ((BinaryPrimitives.ReadUInt32BigEndian(mac.AsSpan(at, 4)) & 0x7fffffff) % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Bước thời gian khớp với mã, cho lệch một bước mỗi phía (đồng hồ điện thoại chậm, nhanh); null = sai.</summary>
    public static long? Match(string secret, string code, DateTime utc)
    {
        var now = StepAt(utc);
        long? hit = null;
        foreach (var step in new[] { now, now - 1, now + 1 })
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, step)), Encoding.UTF8.GetBytes(code))) hit ??= step;
        return hit;
    }

    public static string ToBase32(byte[] data)
    {
        var sb = new StringBuilder();
        int bits = 0, value = 0;
        foreach (var b in data)
        {
            value = (value << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(value >> (bits - 5)) & 31]); bits -= 5; }
            value &= (1 << bits) - 1;
        }
        if (bits > 0) sb.Append(Alphabet[(value << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] FromBase32(string text)
    {
        var bytes = new List<byte>();
        int bits = 0, value = 0;
        foreach (var c in text)
        {
            var v = Alphabet.IndexOf(char.ToUpperInvariant(c));
            if (v < 0) throw new FormatException("Khóa xác thực không hợp lệ.");
            value = (value << 5) | v; bits += 5;
            if (bits >= 8) { bytes.Add((byte)(value >> (bits - 8))); bits -= 8; value &= (1 << bits) - 1; }
        }
        return [.. bytes];
    }
}
