using System.Security.Cryptography;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Attachments;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Attachments;

/// <summary>
/// Nơi lưu nội dung tệp đính kèm trên máy chủ. Tệp mới nằm ở <see cref="StagingFolder"/> cho tới khi dòng trong CSDL đã commit, rồi mới chuyển sang vị trí chính thức
/// (cùng ổ đĩa nên là một lệnh đổi tên). Tên tệp chờ suy ra được từ dòng CSDL nên máy tắt giữa hai bước vẫn hoàn tất được sau đó.
/// </summary>
public sealed class AttachmentStore(string root)
{
    /// <summary>Tệp đã ghi xong nội dung nhưng dòng CSDL chưa chắc đã commit.</summary>
    public const string StagingFolder = "_staging";
    /// <summary>Tệp không có dòng CSDL nào: cách ly chứ không xóa, vì có thể CSDL đang mở là bản cũ.</summary>
    public const string OrphanFolder = "_orphans";

    public string Root { get; } = Path.GetFullPath(root);

    /// <summary>Sao lưu giữ cổng này trong lúc đọc tệp của bản chụp; lượt dọn chờ tới khi xong, nên không có tệp nào bị chuyển sang cách ly giữa lúc chụp (ERP 24).</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>Đường dẫn đầy đủ của một tệp tương đối trong kho (chặn ../).</summary>
    public string FullPath(string relative) => Resolve(relative);

    /// <summary>Ghi đủ nội dung xuống đĩa ở tên tạm rồi mới đổi sang tên cần: không bao giờ có tệp ghi dở mang tên thật.</summary>
    public async Task WriteAsync(string relative, byte[] data)
    {
        var path = Resolve(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = Resolve(Path.Combine(StagingFolder, $"{Guid.NewGuid():N}.tmp"));
        Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
        try
        {
            await using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { await f.WriteAsync(data); f.Flush(flushToDisk: true); }
            File.Move(temp, path, overwrite: true);
        }
        catch { Delete(Path.Combine(StagingFolder, Path.GetFileName(temp))); throw; }
    }

    public static string StagedName(Guid id, string sha256, string storagePath) => Path.Combine(StagingFolder, $"{id:N}-{sha256}{Path.GetExtension(storagePath)}");

    /// <summary>Đưa tệp của một dòng ĐÃ COMMIT về vị trí chính thức, từ chỗ chờ hoặc chỗ cách ly. true = vừa chuyển.</summary>
    public bool Complete(FileAttachment a)
    {
        var final = Resolve(a.StoragePath);
        var staged = Resolve(StagedName(a.Id, a.Sha256, a.StoragePath));
        if (File.Exists(final)) { if (File.Exists(staged)) Delete(StagedName(a.Id, a.Sha256, a.StoragePath)); return false; }
        foreach (var source in new[] { staged, Resolve(Path.Combine(OrphanFolder, a.StoragePath)) })
        {
            if (!File.Exists(source)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(final)!);
            try { File.Move(source, final); return true; }
            catch (IOException) when (File.Exists(final) || !File.Exists(source)) { return false; }   // yêu cầu khác vừa chuyển xong
        }
        return false;
    }

    /// <summary>Tệp trong thư mục, theo đường dẫn tương đối; chưa có thư mục thì rỗng.</summary>
    public IEnumerable<string> Files(string folder = "")
    {
        var dir = folder == "" ? Root : Resolve(folder);
        return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f)) : [];
    }

    /// <summary>Tệp ở vị trí chính thức (không gồm tệp chờ và tệp cách ly).</summary>
    public IEnumerable<string> FinalFiles() => Files().Where(f => f.Split(Path.DirectorySeparatorChar)[0] is not (StagingFolder or OrphanFolder));

    public DateTime WrittenAt(string relative) => File.GetLastWriteTimeUtc(Resolve(relative));

    public void Quarantine(string relative)
    {
        var target = Resolve(Path.Combine(OrphanFolder, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(Resolve(relative), target, overwrite: true);
    }

    public Task<byte[]> ReadAsync(string relative) => File.ReadAllBytesAsync(Resolve(relative));

    public void Delete(string relative)
    {
        try { File.Delete(Resolve(relative)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* dọn dẹp sau lỗi: lượt dọn định kỳ làm lại */ }
    }

    /// <summary>Chỉ nhận đường dẫn tương đối nằm trong thư mục gốc (chặn ../).</summary>
    private string Resolve(string relative)
    {
        var full = Path.GetFullPath(Path.Combine(Root, relative));
        if (!full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new DomainException(ErrorCodes.ValidationFailed, "Đường dẫn tệp không hợp lệ.");
        return full;
    }
}

public sealed record AttachmentView(Guid Id, string EntityType, Guid EntityId, string FileName, string ContentType, long SizeBytes, string? Caption, DateTime UploadedAt, Guid UploadedBy);

/// <summary>
/// Ảnh / tệp đính kèm cho phiếu yêu cầu sửa chữa (báo sự cố) và phiếu thi công. Chỉ nhận ảnh JPEG, PNG, WebP kiểm tra theo chữ ký đầu tệp (không tin Content-Type
/// hay đuôi tệp), tối đa 8 MB và 12 ảnh mỗi phiếu. Có nhật ký kiểm toán; không xóa.
/// </summary>
public sealed class AttachmentService(HakDbContext db, AttachmentStore store, AuditService audit, IClock clock)
{
    public const long MaxBytes = 8 * 1024 * 1024;
    public const int MaxPerEntity = 12;
    private static readonly string[] EntityTypes = ["maintenance_request", "asset_repair", TaxDossier, Advance, AdvanceRound];
    /// <summary>Ảnh, bản chụp chứng từ gốc của đề nghị tạm ứng (giấy đi đường, kế hoạch công tác) và của đợt quyết toán (hóa đơn, vé, biên lai): nhận thêm PDF, quyền theo phân hệ tiền.</summary>
    public const string Advance = "advance", AdvanceRound = "advance_settlement";
    private static bool Papers(string entityType) => entityType is TaxDossier or Advance or AdvanceRound;
    /// <summary>Giấy tờ của hồ sơ thuế (thông báo tiếp nhận, chấp nhận, giấy nộp tiền): nhận thêm PDF, quyền theo phân hệ thuế.</summary>
    public const string TaxDossier = "tax_dossier";

    /// <summary>Loại ảnh theo chữ ký đầu tệp; null nếu không phải JPEG / PNG / WebP.</summary>
    public static (string ContentType, string Ext)? Sniff(ReadOnlySpan<byte> d)
    {
        if (d.Length >= 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return ("image/jpeg", ".jpg");
        if (d.Length >= 8 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47 && d[4] == 0x0D && d[5] == 0x0A && d[6] == 0x1A && d[7] == 0x0A) return ("image/png", ".png");
        if (d.Length >= 12 && d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F' && d[8] == 'W' && d[9] == 'E' && d[10] == 'B' && d[11] == 'P') return ("image/webp", ".webp");
        return null;
    }

    private static string CleanName(string? name)
    {
        var n = Path.GetFileName((name ?? "").Replace('\\', '/'));
        n = new string(n.Where(c => !char.IsControl(c) && c is not ('<' or '>' or ':' or '"' or '|' or '?' or '*')).ToArray()).Trim();
        return string.IsNullOrEmpty(n) ? "anh" : n.Length > 120 ? n[^120..] : n;
    }

    public async Task<FileAttachment> AddAsync(SessionContext ctx, string entityType, Guid entityId, string? fileName, byte[] data, string? caption, Guid? uploadId = null)
    {
        if (entityType == TaxDossier) ctx.RequireAny(Permissions.TaxResult, Permissions.TaxPrepare, Permissions.ConfigManage);
        else if (entityType is Advance or AdvanceRound) ctx.RequireAny(Permissions.CashDocument, Permissions.VoucherApprove);
        else ctx.Require(Permissions.AssetManage);
        if (!EntityTypes.Contains(entityType)) throw new DomainException(ErrorCodes.ValidationFailed, "Loại đối tượng đính kèm không hợp lệ.");
        if (data.Length == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Tệp rỗng.");
        if (data.Length > MaxBytes) throw new DomainException(ErrorCodes.ValidationFailed, $"Ảnh lớn hơn {MaxBytes / 1024 / 1024} MB; chụp lại ở độ phân giải thấp hơn.");
        var kind = Sniff(data) ?? (Papers(entityType) && data.AsSpan().StartsWith("%PDF-"u8) ? ("application/pdf", ".pdf")
            : throw new DomainException(ErrorCodes.ValidationFailed, Papers(entityType) ? "Chỉ nhận tệp PDF hoặc ảnh JPEG, PNG, WebP." : "Chỉ nhận ảnh JPEG, PNG hoặc WebP."));
        // Nội dung ghi xong trước khi mở giao dịch (không giữ khóa ghi trong lúc chờ đĩa); vị trí chính thức chỉ có tệp sau khi dòng CSDL đã commit.
        var (id, sha) = (uploadId ?? Ids.New(), Convert.ToHexString(SHA256.HashData(data)));
        var staged = AttachmentStore.StagedName(id, sha, "x" + kind.Ext);
        await store.WriteAsync(staged, data);
        var nested = db.Database.CurrentTransaction is not null;
        FileAttachment saved;
        try
        {
            saved = await db.InTransactionAsync(async () =>
            {
                var exists = entityType == TaxDossier ? await db.TaxDossiers.AnyAsync(r => r.Id == entityId && r.CompanyId == ctx.CompanyId)
                    : entityType == Advance ? await db.AdvanceRequests.AnyAsync(r => r.Id == entityId && r.CompanyId == ctx.CompanyId)
                    : entityType == AdvanceRound ? await db.AdvanceSettlements.AnyAsync(r => r.Id == entityId && r.CompanyId == ctx.CompanyId)
                    : entityType == "maintenance_request"
                    ? await db.MaintenanceRequests.AnyAsync(r => r.Id == entityId && r.CompanyId == ctx.CompanyId)
                    : await db.AssetRepairs.AnyAsync(r => r.Id == entityId && r.CompanyId == ctx.CompanyId);
                if (!exists) throw new DomainException(ErrorCodes.NotFound, "Phiếu không tồn tại.");
                // Mã gửi do máy khách đặt cho từng tệp: gửi lại sau khi mất phản hồi thì trả đúng ảnh đã nhận, không tạo ảnh thứ hai.
                if (uploadId is { } key && await db.FileAttachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == key) is { } old)
                    return old.CompanyId == ctx.CompanyId && old.EntityType == entityType && old.EntityId == entityId && old.Sha256 == sha
                        ? old : throw new DomainException(ErrorCodes.DuplicateSource, "Mã gửi ảnh đã dùng cho tệp khác; chọn lại ảnh rồi gửi.");
                if (await db.FileAttachments.CountAsync(a => a.CompanyId == ctx.CompanyId && a.EntityType == entityType && a.EntityId == entityId) >= MaxPerEntity)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Mỗi phiếu tối đa {MaxPerEntity} ảnh.");
                var now = clock.UtcNow;
                var relative = Path.Combine(ctx.CompanyId.ToString("N"), now.ToString("yyyy"), now.ToString("MM"), id.ToString("N") + kind.Ext);
                var a = new FileAttachment { Id = id, CompanyId = ctx.CompanyId, EntityType = entityType, EntityId = entityId, FileName = CleanName(fileName), ContentType = kind.ContentType,
                    SizeBytes = data.Length, Sha256 = sha, StoragePath = relative, Caption = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim(), UploadedAt = now, UploadedBy = ctx.UserId };
                db.FileAttachments.Add(a);
                await audit.AppendAsync(ctx.CompanyId, ctx, "attachment.add", entityType, entityId.ToString(), new { a.Id, a.FileName, a.SizeBytes, a.Sha256 });
                await db.SaveChangesAsync();
                return a;
            });
        }
        // Bị từ chối trước khi commit thì bỏ tệp chờ. Lỗi khác (mất kết nối đúng lúc commit) không biết chắc dòng đã ghi hay chưa: để lại cho lượt dọn xét theo CSDL.
        catch (DomainException) { store.Delete(staged); throw; }
        // Đang nằm trong giao dịch của người gọi: chưa commit nên chưa chuyển; lần đọc đầu tiên hoặc lượt dọn sẽ chuyển.
        if (!nested) Complete(saved);
        return saved;
    }

    /// <summary>Dòng đã commit nên không báo lỗi cho người dùng khi chưa chuyển được tệp: lần đọc và lượt dọn làm lại.</summary>
    private void Complete(FileAttachment a) { try { store.Complete(a); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    private static void RequireRead(SessionContext ctx, string entityType)
    {
        if (entityType is TaxDossier or Advance or AdvanceRound) ctx.Require(Permissions.ReportView); else ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
    }

    public async Task<IReadOnlyList<AttachmentView>> ListAsync(SessionContext ctx, string entityType, Guid entityId)
    {
        RequireRead(ctx, entityType);
        var rows = await db.FileAttachments.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.EntityType == entityType && a.EntityId == entityId).OrderBy(a => a.UploadedAt).ToListAsync();
        return rows.Select(a => new AttachmentView(a.Id, a.EntityType, a.EntityId, a.FileName, a.ContentType, a.SizeBytes, a.Caption, a.UploadedAt, a.UploadedBy)).ToList();
    }

    /// <summary>Nội dung tệp; kiểm tra lại SHA-256 để phát hiện tệp bị sửa ngoài phần mềm.</summary>
    public async Task<(FileAttachment Meta, byte[] Data)> ReadAsync(SessionContext ctx, Guid id)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        var a = await db.FileAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Tệp không tồn tại.");
        RequireRead(ctx, a.EntityType);
        byte[] data;
        Complete(a);
        try { data = await store.ReadAsync(a.StoragePath); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { throw new DomainException(ErrorCodes.NotFound, "Tệp đính kèm không còn trên máy chủ."); }
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(data)), a.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new DomainException(ErrorCodes.IntegrityViolation, "Tệp đính kèm đã bị thay đổi ngoài phần mềm (sai mã băm).");
        return (a, data);
    }

    /// <summary>Số ảnh của từng phiếu, để hiện biểu tượng trong danh sách.</summary>
    public async Task<IReadOnlyDictionary<Guid, int>> CountsAsync(SessionContext ctx, string entityType)
    {
        RequireRead(ctx, entityType);
        var rows = await db.FileAttachments.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.EntityType == entityType).GroupBy(a => a.EntityId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        return rows.ToDictionary(r => r.Key, r => r.N);
    }
}
