using System.Text.Json;
using Hak.Application.Security;

namespace Hak.Api;

/// <summary>Lần chạy gần nhất, giữ qua các lần mở lại phần mềm.</summary>
/// <remarks>LastSuccessUtc (giữ tên cũ): lần gần nhất CSDL của bản lịch qua kiểm tra. LastFullUtc: lần gần nhất bản lịch đạt đủ (CSDL và hồ sơ đính kèm).
/// LastCopyVerifiedUtc: lần gần nhất bản đã kiểm được chép ra ngoài và đọc lại đúng dấu vết kiểm tra (ERP 24).</remarks>
public sealed record AutoBackupState(DateTime? LastSuccessUtc = null, string? LastFile = null, bool? LastCopyOk = null, string? LastError = null, string? LastWarning = null, string? LastUnverifiedFile = null,
    DateTime? LastFullUtc = null, string? LastFullFile = null, DateTime? LastCopyVerifiedUtc = null, string? LastCopiedFile = null);

/// <summary>Cấu hình đặt trên màn Quản trị. Passphrase mã hóa bằng khóa chủ, không bao giờ ở dạng rõ.</summary>
public sealed record AutoBackupSettings(bool Enabled, string Time, int KeepDays, string? CopyPath, string? ProtectedPassphrase);

/// <summary>
/// Tệp cấu hình sao lưu tự động CỦA MÁY NÀY (cạnh dữ liệu, không nằm trong CSDL: ở mạng LAN mỗi máy chạy API tự quyết có sao lưu hay không, và mật khẩu sao lưu không đi theo bản sao lưu).
/// </summary>
public sealed class AutoBackupStore(string path, MasterKey masterKey)
{
    private sealed record Content(AutoBackupSettings? Settings, AutoBackupState? State);

    public bool CanStorePassphrase => masterKey.IsConfigured;

    private Content Read()
        => File.Exists(path) ? JsonSerializer.Deserialize<Content>(File.ReadAllText(path)) ?? new(null, null) : new(null, null);

    public AutoBackupSettings? Settings => Read().Settings;
    public AutoBackupState State => Read().State ?? new();
    public string Protect(string passphrase) => masterKey.Protect(passphrase);
    public string? Reveal(AutoBackupSettings s) => s.ProtectedPassphrase is null ? null : masterKey.Reveal(s.ProtectedPassphrase);

    public void Save(AutoBackupSettings settings) => Write(Read() with { Settings = settings });
    public void Save(AutoBackupState state) => Write(Read() with { State = state });

    private void Write(Content content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(content, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }
}
