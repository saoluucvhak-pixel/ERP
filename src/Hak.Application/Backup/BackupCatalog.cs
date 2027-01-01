using System.Security.Cryptography;
using System.Text.Json;

namespace Hak.Application.Backup;

/// <summary>Loại nguyên nhân trong kết quả kiểm tra gói sao lưu (ERP 24).</summary>
public static class BackupIssueKinds
{
    /// <summary>Có dòng trong CSDL nhưng gói không có tệp.</summary>
    public const string Missing = "Missing";
    /// <summary>Tệp trong gói khác dòng CSDL (mã băm hoặc dung lượng): tệp đã hỏng hoặc bị thay trước lúc sao lưu.</summary>
    public const string Mismatch = "Mismatch";
    /// <summary>Nhiều dòng CSDL hoặc nhiều mục manifest cùng một đường dẫn.</summary>
    public const string Duplicate = "Duplicate";
    /// <summary>Tệp không thuộc bản chụp CSDL: lúc sao lưu thì không đưa vào gói, lúc kiểm tra thì không phục hồi.</summary>
    public const string Extra = "Extra";
    /// <summary>Không đọc được tệp nguồn lúc đóng gói.</summary>
    public const string Unreadable = "Unreadable";
    /// <summary>Byte trong gói không khớp manifest, hoặc manifest khai mà gói thiếu mục.</summary>
    public const string Corrupt = "Corrupt";
    /// <summary>Chưa xác minh được (ví dụ gói định dạng cũ không có manifest).</summary>
    public const string Unverified = "Unverified";
    /// <summary>Gói do phiên bản cũ tạo (manifest phiên bản 1 hoặc không có manifest): chỉ để biết.</summary>
    public const string OldFormat = "OldFormat";
    /// <summary>Cơ sở dữ liệu không đạt (toàn vẹn, chuỗi nhật ký, mã băm).</summary>
    public const string Database = "Database";

    /// <summary>Các loại làm hồ sơ đính kèm không đủ.</summary>
    public static bool MakesIncomplete(string kind) => kind is Missing or Mismatch or Duplicate or Unreadable or Corrupt or Unverified;
}

/// <summary>Tình trạng hồ sơ đính kèm của một gói.</summary>
public static class AttachmentStatuses
{
    public const string Complete = "Complete", Incomplete = "Incomplete", None = "None", Unknown = "Unknown";
}

/// <summary>Một nguyên nhân: loại, đường dẫn tương đối của tệp (nếu có), mã công ty (nếu biết) và lời giải thích. Không chứa nội dung chứng từ.</summary>
public sealed record BackupIssue(string Kind, string? Path, string? Company, string Message);

/// <summary>Kết quả lần kiểm tra ràng buộc với đúng phiên bản tệp .hakbk đã đọc (dung lượng, SHA-256 toàn tệp, giờ ghi).</summary>
public sealed record BackupVerifyRecord(DateTime AtUtc, long FileSize, string FileSha256, DateTime FileWriteUtc, string Source, Guid ActorId,
    bool DatabaseValid, string AttachmentStatus, bool RecoveryReady, int IssueCount);

/// <summary>Một lần chép ra nơi khác đã kiểm chứng: đích, thời điểm, SHA-256 của tệp ở đích.</summary>
public sealed record BackupCopyRecord(string Target, DateTime AtUtc, string Sha256);

/// <summary>
/// Một lần phục hồi ra vùng riêng và trạng thái từng phần (ERP 24, PR 3): CSDL đã ra chưa, thư mục ảnh đã chuyển tới đích chưa hay còn chờ ở <see cref="AttachmentsPending"/>.
/// State: complete | partial | rolledback.
/// </summary>
public sealed record BackupRestoreRecord(DateTime AtUtc, Guid ActorId, bool RescueOnly, string? DatabaseFile, string? DatabaseName, string? AttachmentsTarget, string? AttachmentsPending, string State, string? Problem);

/// <summary>Lần diễn tập phục hồi (phục hồi ra vùng riêng và đạt).</summary>
public sealed record BackupDrillRecord(DateTime AtUtc, Guid ActorId, bool RecoveryReady, string? RestoredTo);

/// <summary>
/// Hồ sơ do hệ thống quản lý cho từng bản sao lưu, lưu cạnh bản sao lưu ở thư mục <see cref="BackupCatalog.FolderName"/> (không nằm trong CSDL nên không cần migration,
/// và không đi theo gói). Bản chép ra ngoài không mang hồ sơ này: khi thiếu hồ sơ thì kiểm tra lại gói.
/// </summary>
public sealed record BackupRecord(string FileName, string? BackupId, DateTime CreatedAtUtc)
{
    /// <summary>manual | scheduled | null (bản cũ, không rõ nguồn).</summary>
    public string? Origin { get; init; }
    public string? InstallationId { get; init; }
    public bool Pinned { get; init; }
    public string? PinReason { get; init; }
    /// <summary>Tình trạng đính kèm lúc đóng gói (trước lần kiểm tra).</summary>
    public string? PackedAttachmentStatus { get; init; }
    public int PackedIssueCount { get; init; }
    public BackupVerifyRecord? LastVerify { get; init; }
    /// <summary>Nguyên nhân của lần kiểm tra gần nhất (tối đa <see cref="BackupCatalog.MaxIssues"/> dòng).</summary>
    public IReadOnlyList<BackupIssue> Issues { get; init; } = [];
    public IReadOnlyList<BackupCopyRecord> Copies { get; init; } = [];
    public BackupDrillRecord? LastDrill { get; init; }
    public BackupRestoreRecord? LastRestore { get; init; }
    /// <summary>Nơi lấy gói về (khi chọn gói từ bản ngoài).</summary>
    public string? ImportedFrom { get; init; }
    /// <summary>Tệp đã đổi sau lần kiểm tra (phát hiện khi chép lại): không dùng làm bản tốt.</summary>
    public DateTime? ChangedAfterVerifyUtc { get; init; }
}

/// <summary>Đọc / ghi hồ sơ bản sao lưu. Mỗi bản một tệp JSON nhỏ, ghi ra tên tạm riêng rồi đổi tên.</summary>
public sealed class BackupCatalog(string directory)
{
    public const string FolderName = ".hak-catalog";
    public const int MaxIssues = 5_000;

    private string Folder => Path.Combine(directory, FolderName);

    private string PathOf(string fileName)
    {
        if (fileName != Path.GetFileName(fileName) || !fileName.EndsWith(".hakbk", StringComparison.Ordinal)) throw new ArgumentException("Tên bản sao lưu không hợp lệ.", nameof(fileName));
        return Path.Combine(Folder, fileName + ".json");
    }

    public BackupRecord? Get(string fileName)
    {
        var p = PathOf(fileName);
        try { return File.Exists(p) ? JsonSerializer.Deserialize<BackupRecord>(File.ReadAllText(p)) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }   // hỏng hay bị khóa: coi như chưa có dấu vết, sẽ kiểm tra lại
    }

    public void Save(BackupRecord record)
    {
        Directory.CreateDirectory(Folder);
        var target = PathOf(record.FileName);
        var temp = Path.Combine(Folder, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(f, record with { Issues = record.Issues.Take(MaxIssues).ToList() });
                f.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite: true);
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } }
    }

    public BackupRecord Update(string fileName, Func<BackupRecord?, BackupRecord> change)
    {
        var next = change(Get(fileName));
        Save(next);
        return next;
    }

    public void Delete(string fileName)
    {
        try { File.Delete(PathOf(fileName)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static (long Size, string Sha256) HashFile(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        return (s.Length, Convert.ToHexStringLower(SHA256.HashData(s)));
    }
}

/// <summary>Luồng chỉ đọc tính SHA-256 đúng các byte đã đọc qua nó (để kết quả kiểm tra gắn với đúng nội dung tệp đã giải mã).</summary>
public sealed class HashingReadStream(Stream inner) : Stream
{
    private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    public long BytesRead { get; private set; }
    public string Finish()
    {
        var buffer = new byte[81920];
        while (Read(buffer, 0, buffer.Length) > 0) { }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer)
    {
        var n = inner.Read(buffer);
        if (n > 0) { hash.AppendData(buffer[..n]); BytesRead += n; }
        return n;
    }
    public override int ReadByte() { Span<byte> one = stackalloc byte[1]; return Read(one) == 1 ? one[0] : -1; }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => BytesRead; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) { hash.Dispose(); inner.Dispose(); } base.Dispose(disposing); }
}
