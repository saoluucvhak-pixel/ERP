using System.Security.Cryptography;
using Hak.Data;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Security;

/// <summary>
/// Mã hóa bí mật lưu trong CSDL (khóa HMAC trao đổi) bằng AES-256-GCM với khóa chủ nằm NGOÀI CSDL
/// (<c>Hak:SecretKey</c> hoặc tệp secret.key riêng), nên chép/lộ tệp CSDL hay bản sao lưu thì không lộ khóa.
/// Dạng lưu: "enc1:" + base64(nonce 12 | tag 16 | ciphertext). Giá trị cũ chưa mã hóa vẫn đọc được và được nâng cấp lúc khởi động.
/// Chưa cấu hình khóa chủ (ví dụ trong test) → giữ nguyên, không mã hóa. Khóa đang dùng là <see cref="MasterKey"/> (singleton qua DI).
/// </summary>
public static class SecretProtector
{
    private const string Prefix = "enc1:";

    public static bool IsProtected(string stored) => stored.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Khóa chủ từ cấu hình (base64) hoặc tệp; chưa có thì tạo ngẫu nhiên và lưu vào tệp (chỉ chủ sở hữu đọc được).</summary>
    public static byte[] LoadOrCreateKey(string? configuredBase64, string keyFilePath)
    {
        if (!string.IsNullOrWhiteSpace(configuredBase64)) return Parse(configuredBase64, "Hak:SecretKey");
        if (File.Exists(keyFilePath)) return Parse(File.ReadAllText(keyFilePath), keyFilePath);
        var key = RandomNumberGenerator.GetBytes(32);
        WriteKey(keyFilePath, key);
        return key;
    }

    /// <summary>Đọc nội dung tệp secret.key người dùng đưa vào (máy thứ hai nối tới dữ liệu chung). null = không phải khóa.</summary>
    public static byte[]? TryParseKey(string? base64)
    {
        try { return Convert.FromBase64String((base64 ?? "").Trim()) is { Length: 32 } key ? key : null; }
        catch (FormatException) { return null; }
    }

    /// <summary>Thay khóa của máy này bằng khóa dùng chung; khóa cũ đổi tên và giữ lại, không xóa.</summary>
    public static void ReplaceKey(string keyFilePath, byte[] key)
    {
        if (File.Exists(keyFilePath))
        {
            if (TryParseKey(File.ReadAllText(keyFilePath)) is { } old && old.AsSpan().SequenceEqual(key)) return;
            var kept = $"{keyFilePath}.cu-{DateTime.Now:yyyyMMddHHmmss}";
            File.Move(keyFilePath, kept);
            WriteKey(keyFilePath, key, sameReadersAs: kept);
            return;
        }
        WriteKey(keyFilePath, key);
    }

    private static void WriteKey(string keyFilePath, byte[] key, string? sameReadersAs = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(keyFilePath))!);
        // Quyền "chỉ chủ sở hữu" đặt ngay lúc tạo tệp (không có khoảnh khắc tệp mang quyền thừa hưởng), kể cả khi Hak:SecretKeyFile trỏ vào thư mục dùng chung.
        using (var file = OperatingSystem.IsWindows() ? CreateOwnerOnlyWindows(keyFilePath, sameReadersAs)
                   : new FileStream(keyFilePath, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }))
        using (var writer = new StreamWriter(file))
            writer.Write(Convert.ToBase64String(key));
    }

    /// <summary>
    /// Windows: ACL được bảo vệ (không thừa hưởng từ thư mục), chỉ tài khoản đang chạy chương trình và tài khoản riêng của dịch vụ Windows đọc được. Thay khóa thì giữ những ai
    /// đang đọc được khóa cũ: dịch vụ thay khóa mà bỏ người dùng ra thì sau khi gỡ dịch vụ không ai mở được sổ.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static FileStream CreateOwnerOnlyWindows(string path, string? sameReadersAs)
    {
        var security = sameReadersAs is null ? new System.Security.AccessControl.FileSecurity() : new System.Security.AccessControl.FileSecurity(sameReadersAs, System.Security.AccessControl.AccessControlSections.Access);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var who in new[] { System.Security.Principal.WindowsIdentity.GetCurrent().User!, new System.Security.Principal.SecurityIdentifier(ServiceIdentity.Sid) })
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(who, System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
        return new FileInfo(path).Create(FileMode.CreateNew, System.Security.AccessControl.FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, security);
    }

    private static byte[] Parse(string text, string source)
    {
        try
        {
            var key = Convert.FromBase64String(text.Trim());
            if (key.Length == 32) return key;
        }
        catch (FormatException) { }
        throw new InvalidOperationException($"Khóa chủ ở {source} không hợp lệ: cần chuỗi base64 của đúng 32 byte.");
    }

    public static string Protect(string plain, byte[] masterKey)
    {
        if (IsProtected(plain)) return plain;
        var nonce = RandomNumberGenerator.GetBytes(12);
        var data = System.Text.Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[data.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(masterKey, 16)) aes.Encrypt(nonce, data, cipher, tag);
        return Prefix + Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
    }

    public static string Reveal(string stored, byte[] masterKey)
    {
        if (!IsProtected(stored)) return stored;
        var raw = Convert.FromBase64String(stored[Prefix.Length..]);
        if (raw.Length < 28) throw new CryptographicException("Bí mật mã hóa bị hỏng.");
        var plain = new byte[raw.Length - 28];
        try
        {
            using var aes = new AesGcm(masterKey, 16);
            aes.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(28), raw.AsSpan(12, 16), plain);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Không giải mã được bí mật: sai khóa chủ (mất tệp secret.key / Hak:SecretKey?).");
        }
        return System.Text.Encoding.UTF8.GetString(plain);
    }

    /// <summary>Mã hóa các khóa trao đổi còn lưu dạng thường. Trả số khóa đã nâng cấp.</summary>
    public static async Task<int> UpgradeStoredKeysAsync(HakDbContext db, MasterKey masterKey)
    {
        if (!masterKey.IsConfigured) return 0;
        var rows = await db.ExchangePartnerKeys.Where(k => !k.SecretBase64.StartsWith(Prefix)).ToListAsync();
        foreach (var k in rows) k.SecretBase64 = masterKey.Protect(k.SecretBase64);
        if (rows.Count > 0) await db.SaveChangesAsync();
        return rows.Count;
    }
}

/// <summary>
/// Khóa chủ của cài đặt này (singleton qua DI, không còn là trạng thái static toàn cục): mỗi host / test có khóa riêng, chạy song song không giẫm lên nhau.
/// <see cref="None"/> = chưa cấu hình (ví dụ trong test): lưu nguyên, không mã hóa.
/// </summary>
public sealed class MasterKey
{
    private readonly byte[]? key;

    public static readonly MasterKey None = new(null);

    public MasterKey(byte[]? key)
    {
        if (key is { Length: not 32 }) throw new ArgumentException("Khóa chủ phải dài đúng 32 byte (AES-256).", nameof(key));
        this.key = key;
    }

    public bool IsConfigured => key is not null;

    public string Protect(string plain) => key is null ? plain : SecretProtector.Protect(plain, key);

    /// <summary>Giá trị gốc; giá trị cũ chưa mã hóa trả nguyên.</summary>
    public string Reveal(string stored)
    {
        if (!SecretProtector.IsProtected(stored)) return stored;
        return SecretProtector.Reveal(stored, key ?? throw new InvalidOperationException("Dữ liệu đã mã hóa nhưng chưa cấu hình khóa chủ (Hak:SecretKey hoặc tệp secret.key)."));
    }

    /// <summary>
    /// Khóa con cho một mục đích riêng (HKDF-SHA256 với nhãn <paramref name="purpose"/>), để không dùng chung một khóa cho mã hóa và HMAC.
    /// null khi chưa cấu hình khóa chủ.
    /// </summary>
    public byte[]? DeriveKey(string purpose)
        => key is null ? null : System.Security.Cryptography.HKDF.DeriveKey(System.Security.Cryptography.HashAlgorithmName.SHA256, key, 32, info: System.Text.Encoding.UTF8.GetBytes(purpose));
}
