using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Attachments;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Data;
using Hak.Domain.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Backup;

public sealed class BackupOptions
{
    /// <summary>Folder holding encrypted backups and restored copies.</summary>
    public string Directory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HAK", "backups");
    public int Iterations { get; set; } = BackupFile.DefaultIterations;
    public int MinPassphraseLength { get; set; } = 12;
    /// <summary>Thư mục chứa pg_dump / pg_restore (chế độ PostgreSQL). Để trống: tự tìm trong PATH và các nơi cài PostgreSQL thường gặp.</summary>
    public string? PostgresToolsDirectory { get; set; }
    /// <summary>Tổng dung lượng tối đa khi giải gói một bản sao lưu (Hak:Backup:MaxUnpackedGigabytes, mặc định 200 GB); chặn gói hỏng hoặc gói cố ý phình to làm đầy ổ đĩa.</summary>
    public long MaxUnpackedBytes { get; set; } = 200L * 1024 * 1024 * 1024;
}

public sealed record BackupInfo(string FileName, long Size, DateTime CreatedAt, long DatabaseBytes, string DatabaseSha256, string Note);

public sealed record CompanyChainCheck(Guid CompanyId, string CompanyCode, int Vouchers, int JournalEntries, long? BrokenAuditSeq);

/// <summary>
/// Result of decrypting and checking a backup. A restore sets RestoredPath (SQLite: a new file) or RestoredDatabase (PostgreSQL: a new database).
/// MissingAttachments: tệp có tên trong cơ sở dữ liệu nhưng không có trong gói (thường do ảnh nằm ở máy trạm khác) — cảnh báo, không làm bản sao lưu mất hiệu lực.
/// </summary>
public sealed record BackupVerification(string FileName, DateTime CreatedAt, string Integrity, bool SystemAuditChainOk, IReadOnlyList<CompanyChainCheck> Companies,
    string? RestoredPath, int AttachmentCount = 0, IReadOnlyList<string>? AttachmentProblems = null, string? RestoredAttachmentsPath = null,
    string? RestoredDatabase = null, int MissingAttachments = 0)
{
    public bool IsValid => Integrity == "ok" && SystemAuditChainOk && Companies.All(c => c.BrokenAuditSeq is null) && (AttachmentProblems is null || AttachmentProblems.Count == 0);
}

/// <summary>Danh sách tệp đính kèm trong gói sao lưu (đường dẫn tương đối, kích thước, SHA-256).</summary>
public sealed record BackupManifest(int Version, DateTime CreatedAt, string DatabaseSha256, IReadOnlyList<BackupManifestFile> Attachments);

public sealed record BackupManifestFile(string Path, long Size, string Sha256);

/// <summary>
/// Sao lưu / khôi phục cho cả hai chế độ. A backup is a consistent online snapshot of the whole database (all companies), so only a
/// system administrator may create, verify or restore one. SQLite: online backup API. PostgreSQL: pg_dump (custom format); it is
/// checked by actually restoring it into a temporary database. Restore never touches the live database: the checked copy is left as a
/// new file (SQLite) or a new database (PostgreSQL) for the operator to switch to.
/// </summary>
public sealed class BackupService(HakDbContext db, AuditService audit, IClock clock, BackupOptions options, AttachmentStore? attachments = null)
{
    /// <summary>Ghi chú của bản do lịch tự động tạo; chỉ những bản này được tự dọn.</summary>
    public const string AutoNote = "Tự động theo lịch";

    private const string DbEntry = "hak.db";
    private const string DumpEntry = "hak.dump";
    private const string ManifestEntry = "manifest.json";
    private const string AttachmentPrefix = "attachments/";

    public async Task<BackupInfo> CreateAsync(Guid userId, string passphrase, string? note = null)
    {
        await RequireSystemAdminAsync(userId);
        return await CreateCoreAsync(userId, passphrase, note);
    }

    /// <summary>Quản trị hệ thống đầu tiên còn hoạt động — người được ghi trong nhật ký cho sao lưu tự động theo lịch.</summary>
    public async Task<Guid> ScheduledActorAsync()
        => await db.Users.AsNoTracking().Where(u => u.IsActive && u.IsSystemAdmin).OrderBy(u => u.CreatedAt).Select(u => (Guid?)u.Id).FirstOrDefaultAsync()
           ?? throw new DomainException(ErrorCodes.NotFound, "Chưa có quản trị hệ thống để ghi nhận sao lưu tự động.");

    private async Task<BackupInfo> CreateCoreAsync(Guid userId, string passphrase, string? note)
    {
        if (string.IsNullOrEmpty(passphrase) || passphrase.Length < options.MinPassphraseLength)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Mật khẩu sao lưu phải có ít nhất {options.MinPassphraseLength} ký tự (lưu giữ riêng, mất mật khẩu là mất bản sao lưu).");
        await PreflightAsync();
        Directory.CreateDirectory(options.Directory);
        DeleteStaleTemporaryFiles();
        var stamp = clock.UtcNow.ToString("yyyyMMdd-HHmmss");
        var snapshot = Path.Combine(options.Directory, $".snapshot-{Guid.NewGuid():N}.db");
        var fileName = $"hak-backup-{stamp}.hakbk";
        var package = Path.Combine(options.Directory, $".package-{Guid.NewGuid():N}.zip");
        var target = Path.Combine(options.Directory, fileName);
        if (File.Exists(target)) throw new DomainException(ErrorCodes.DuplicateCode, "Đã có bản sao lưu cùng thời điểm; thử lại sau một giây.");
        try
        {
            if (Postgres() is { } pg) await pg.DumpAsync(snapshot);
            else
            {
                // Online backup API: a consistent snapshot while other users keep working.
                await using var source = new SqliteConnection(db.Database.GetConnectionString());
                await using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = snapshot, Pooling = false }.ToString());
                await source.OpenAsync();
                await dest.OpenAsync();
                source.BackupDatabase(dest);
            }
            // Gói sao lưu = cơ sở dữ liệu + ảnh/tệp đính kèm + manifest (bản cũ chỉ có cơ sở dữ liệu thô vẫn đọc được).
            // Dòng đã nằm trong bản chụp mà tệp còn ở chỗ chờ thì hoàn tất trước; tệp đang gửi dở và tệp cách ly không thuộc bản sao lưu.
            if (attachments is not null) await new AttachmentCleanup(db, attachments).CompleteAsync();
            BuildPackage(snapshot, package);
            BackupHeader header;
            await using (var input = File.OpenRead(package))
            await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
                header = BackupFile.Encrypt(input, output, passphrase, IsPostgres ? "PostgreSQL+files" : "SQLite+files", note?.Trim() ?? "", clock.UtcNow, options.Iterations);
            var info = new BackupInfo(fileName, new FileInfo(target).Length, header.CreatedAt, header.PlaintextLength, header.PlaintextSha256, header.Note);
            await LogAsync(userId, "backup.create", fileName, new { info.Size, info.DatabaseBytes, info.DatabaseSha256, note });
            return info;
        }
        catch
        {
            TryDelete(target);
            throw;
        }
        finally { TryDelete(snapshot); TryDelete(package); }
    }

    public async Task<IReadOnlyList<BackupInfo>> ListAsync(Guid userId)
    {
        await RequireSystemAdminAsync(userId);
        if (!Directory.Exists(options.Directory)) return [];
        var list = new List<BackupInfo>();
        foreach (var path in Directory.GetFiles(options.Directory, "*.hakbk").OrderByDescending(p => p, StringComparer.Ordinal))
        {
            try
            {
                await using var s = File.OpenRead(path);
                var h = BackupFile.ReadHeader(s);
                list.Add(new BackupInfo(Path.GetFileName(path), s.Length, h.CreatedAt, h.PlaintextLength, h.PlaintextSha256, h.Note));
            }
            catch (DomainException) { /* not a HAK backup: skipped */ }
        }
        return list;
    }

    /// <summary>Decrypts and checks a backup. With <paramref name="restore"/> the checked copy is kept as restored-&lt;stamp&gt;.db.</summary>
    public async Task<BackupVerification> VerifyAsync(Guid userId, string fileName, string passphrase, bool restore = false)
    {
        await RequireSystemAdminAsync(userId);
        var path = BackupPath(fileName);
        var raw = Path.Combine(options.Directory, $".verify-{Guid.NewGuid():N}.bin");
        var work = Path.Combine(options.Directory, $".verify-{Guid.NewGuid():N}.db");
        var stagedFiles = Path.Combine(options.Directory, $".verify-files-{Guid.NewGuid():N}");
        BackupVerification result;
        PostgresBackupTools? pg = null;
        string? scratch = null;
        try
        {
            BackupHeader header;
            await using (var input = File.OpenRead(path))
            await using (var output = new FileStream(raw, FileMode.CreateNew, FileAccess.Write))
                header = BackupFile.Decrypt(input, output, passphrase);
            var (isDump, attachmentCount, problems) = Unpack(raw, work, stagedFiles, options.MaxUnpackedBytes);

            var integrity = "ok";
            DbContextOptions<HakDbContext> copyOptions;
            if (isDump)
            {
                pg = Postgres() ?? throw new DomainException(ErrorCodes.NotSupported, "Đây là bản sao lưu của chế độ PostgreSQL: chỉ kiểm tra / khôi phục được khi HAK đang chạy ở chế độ PostgreSQL.");
                await pg.RequireReadyAsync();
                await pg.DropStaleScratchAsync();
                scratch = await pg.CreateDatabaseAsync("verify", DateTime.UtcNow);
                await pg.RestoreAsync(work, scratch);   // dựng lại toàn bộ dữ liệu, khóa ngoại, chỉ mục: hỏng chỗ nào là lỗi ngay
                copyOptions = HakDb.PostgresOptions(pg.ConnectionStringFor(scratch));
            }
            else
            {
                await using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = work, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString());
                await c.OpenAsync();
                await using var cmd = c.CreateCommand();
                cmd.CommandText = "PRAGMA integrity_check";
                integrity = (string)(await cmd.ExecuteScalarAsync())!;
                copyOptions = HakDb.SqliteOptions(work);
            }
            var companies = new List<CompanyChainCheck>();
            bool systemOk;
            int missing;
            await using (var copy = new HakDbContext(copyOptions))
            {
                // Bản sao lưu của phiên bản cũ: nâng cấp BẢN CHÉP lên lược đồ hiện tại rồi mới đọc (tệp .hakbk giữ nguyên).
                var beforeAnchors = (await copy.Database.GetPendingMigrationsAsync()).Any(m => m.EndsWith("_Phase16SecurityHardening", StringComparison.Ordinal));
                HakDb.Migrate(copy);
                var chain = audit.ForDatabase(copy);   // cùng khóa chủ: chuỗi có khóa (SEC-09) kiểm được trên bản sao
                if (beforeAnchors) await chain.EnsureAnchorsAsync();   // trước SEC-09 chưa có mốc neo: neo như lần khởi động đầu sau nâng cấp
                systemOk = await chain.VerifyChainAsync(Guid.Empty) is null;
                foreach (var co in await copy.Companies.AsNoTracking().OrderBy(x => x.Code).ToListAsync())
                    companies.Add(new CompanyChainCheck(co.Id, co.Code, await copy.Vouchers.CountAsync(v => v.CompanyId == co.Id),
                        await copy.JournalEntries.CountAsync(e => e.CompanyId == co.Id), await chain.VerifyChainAsync(co.Id)));
                missing = await MissingAttachmentsAsync(copy, stagedFiles);
            }
            SqliteConnection.ClearAllPools();
            string? restored = null;
            string? restoredFiles = null;
            string? restoredDatabase = null;
            var ok = integrity == "ok" && systemOk && companies.All(c => c.BrokenAuditSeq is null) && problems.Count == 0;
            if (restore)
            {
                if (!ok) throw new DomainException(ErrorCodes.BackupInvalid, "Bản sao lưu không vượt qua kiểm tra toàn vẹn; không khôi phục.");
                var basePath = Path.Combine(options.Directory, $"restored-{clock.UtcNow:yyyyMMdd-HHmmss}-{Path.GetFileNameWithoutExtension(fileName)}");
                if (isDump)
                {
                    restoredDatabase = await pg!.KeepAsync(scratch!, clock.UtcNow);
                    scratch = null;
                }
                else
                {
                    restored = basePath + ".db";
                    File.Move(work, restored);
                }
                if (attachmentCount > 0)
                {
                    restoredFiles = basePath + "-attachments";
                    Directory.Move(stagedFiles, restoredFiles);
                }
            }
            result = new BackupVerification(fileName, header.CreatedAt, integrity, systemOk, companies, restored, attachmentCount, problems, restoredFiles, restoredDatabase, missing);
        }
        finally
        {
            if (scratch is not null) await pg!.TryDropAsync(scratch);
            SqliteConnection.ClearAllPools();
            TryDelete(raw);
            TryDelete(work);
            try { if (Directory.Exists(stagedFiles)) Directory.Delete(stagedFiles, true); } catch (IOException) { /* best effort */ }
        }
        await LogAsync(userId, restore ? "backup.restore" : "backup.verify", fileName, new { result.IsValid, result.Integrity, result.RestoredPath, result.RestoredDatabase, result.AttachmentCount, result.MissingAttachments, result.RestoredAttachmentsPath });
        return result;
    }

    // ------------------------------------------------------------------ package

    private void BuildPackage(string snapshot, string package)
    {
        var files = new List<BackupManifestFile>();
        using (var fs = new FileStream(package, FileMode.CreateNew, FileAccess.ReadWrite))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            string dbHash;
            using (var src = File.OpenRead(snapshot))
            {
                dbHash = Convert.ToHexString(SHA256.HashData(src)).ToLowerInvariant();
                src.Position = 0;
                using var entry = zip.CreateEntry(IsPostgres ? DumpEntry : DbEntry, IsPostgres ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open();
                src.CopyTo(entry);
            }
            if (attachments is not null)
                foreach (var file in attachments.FinalFiles().OrderBy(f => f, StringComparer.Ordinal))
                {
                    var rel = file.Replace('\\', '/');
                    using var src = File.OpenRead(Path.Combine(attachments.Root, file));
                    var hash = Convert.ToHexString(SHA256.HashData(src)).ToLowerInvariant();
                    src.Position = 0;
                    // Ảnh đã nén sẵn: không nén lại.
                    using (var entry = zip.CreateEntry(AttachmentPrefix + rel, CompressionLevel.NoCompression).Open()) src.CopyTo(entry);
                    files.Add(new BackupManifestFile(rel, src.Length, hash));
                }
            var manifest = new BackupManifest(1, clock.UtcNow, dbHash, files);
            using var m = new StreamWriter(zip.CreateEntry(ManifestEntry).Open());
            m.Write(JsonSerializer.Serialize(manifest));
        }
    }

    private const long MaxManifestBytes = 256L * 1024 * 1024;

    private static DomainException TooLarge(long size, long limit)
        => new(ErrorCodes.BackupInvalid, $"Bản sao lưu giải ra quá lớn ({size / 1024 / 1024:N0} MB, giới hạn {limit / 1024 / 1024:N0} MB) nên đã dừng. Nếu dữ liệu thật sự lớn, tăng Hak:Backup:MaxUnpackedGigabytes.");

    /// <summary>Chép một mục ra tệp, đếm số byte thực đọc: quá <paramref name="limit"/> thì dừng ngay.</summary>
    private static void Extract(ZipArchiveEntry entry, string path, long limit)
    {
        using var from = entry.Open();
        using var to = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        var buffer = new byte[81920];
        long total = 0;
        for (int n; (n = from.Read(buffer)) > 0;)
        {
            if ((total += n) > limit) throw TooLarge(total, limit);
            to.Write(buffer, 0, n);
        }
    }

    /// <summary>Giải gói (hoặc nhận bản cũ là cơ sở dữ liệu thô) ra <paramref name="dbOut"/> và thư mục tệp; trả số tệp và các sai lệch so với manifest.</summary>
    private static (bool IsDump, int Count, List<string> Problems) Unpack(string raw, string dbOut, string filesDir, long maxBytes)
    {
        var problems = new List<string>();
        Span<byte> magic = stackalloc byte[4];
        using (var probe = File.OpenRead(raw)) if (probe.Read(magic) < 4) throw new DomainException(ErrorCodes.BackupInvalid, "Bản sao lưu rỗng hoặc hỏng.");
        if (!(magic[0] == 'P' && magic[1] == 'K'))
        {
            File.Move(raw, dbOut); // định dạng cũ: chỉ có cơ sở dữ liệu
            return (false, 0, problems);
        }
        using var zip = ZipFile.OpenRead(raw);
        var dump = zip.GetEntry(DumpEntry);
        var dbEntry = dump ?? zip.GetEntry(DbEntry) ?? throw new DomainException(ErrorCodes.BackupInvalid, "Gói sao lưu thiếu cơ sở dữ liệu.");
        var manifestEntry = zip.GetEntry(ManifestEntry) ?? throw new DomainException(ErrorCodes.BackupInvalid, "Gói sao lưu thiếu manifest.");
        // Kiểm tra trước khi ghi ra đĩa: tổng dung lượng khai trong gói so với giới hạn và chỗ trống. Trong lúc đọc vẫn đếm lại, vì số khai có thể sai.
        long declared = 0;
        foreach (var e in zip.Entries) declared = checked(declared + e.Length);
        if (declared > maxBytes) throw TooLarge(declared, maxBytes);
        if (manifestEntry.Length > MaxManifestBytes) throw TooLarge(manifestEntry.Length, MaxManifestBytes);
        var free = new DriveInfo(Path.GetFullPath(Path.GetDirectoryName(dbOut)!)).AvailableFreeSpace;
        if (declared > free) throw new DomainException(ErrorCodes.BackupInvalid, $"Ổ đĩa còn {free / 1024 / 1024:N0} MB, không đủ để giải bản sao lưu {declared / 1024 / 1024:N0} MB. Dọn chỗ trống rồi thử lại; dữ liệu đang chạy không bị ảnh hưởng.");
        Extract(dbEntry, dbOut, dbEntry.Length);
        BackupManifest manifest;
        using (var ms = manifestEntry.Open())
        using (var r = new StreamReader(ms))
            manifest = JsonSerializer.Deserialize<BackupManifest>(r.ReadToEnd()) ?? throw new DomainException(ErrorCodes.BackupInvalid, "Manifest sao lưu hỏng.");
        using (var o = File.OpenRead(dbOut))
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(o)), manifest.DatabaseSha256, StringComparison.OrdinalIgnoreCase))
                problems.Add("Cơ sở dữ liệu không khớp mã băm trong manifest.");
        var root = Path.GetFullPath(filesDir);
        foreach (var f in manifest.Attachments)
        {
            var entry = zip.GetEntry(AttachmentPrefix + f.Path);
            if (entry is null) { problems.Add($"Thiếu tệp đính kèm {f.Path}."); continue; }
            var dest = Path.GetFullPath(Path.Combine(root, f.Path));
            if (!dest.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) { problems.Add($"Đường dẫn tệp không hợp lệ: {f.Path}."); continue; }
            if (entry.Length != f.Size) { problems.Add($"Tệp đính kèm {f.Path} sai kích thước so với manifest."); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            Extract(entry, dest, f.Size);
            using var check = File.OpenRead(dest);
            if (check.Length != f.Size || !string.Equals(Convert.ToHexString(SHA256.HashData(check)), f.Sha256, StringComparison.OrdinalIgnoreCase))
                problems.Add($"Tệp đính kèm {f.Path} không khớp mã băm.");
        }
        return (dump is not null, manifest.Attachments.Count, problems);
    }

    // ------------------------------------------------------------------ helpers

    private string BackupPath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName) || !fileName.EndsWith(".hakbk", StringComparison.Ordinal))
            throw new DomainException(ErrorCodes.ValidationFailed, "Tên file sao lưu không hợp lệ.");
        var path = Path.Combine(options.Directory, fileName);
        return File.Exists(path) ? path : throw new DomainException(ErrorCodes.NotFound, $"Không có file sao lưu {fileName}.");
    }

    public string ProviderName => IsPostgres ? "PostgreSQL" : "SQLite";

    private bool IsPostgres => !db.Database.IsSqlite();

    private PostgresBackupTools? Postgres()
        => IsPostgres ? new PostgresBackupTools(db.Database.GetConnectionString()!, options.PostgresToolsDirectory) : null;

    /// <summary>Kiểm tra điều kiện sao lưu trước khi làm (PostgreSQL: có pg_dump / pg_restore đúng phiên bản và quyền CREATEDB); thiếu thì báo cách khắc phục.</summary>
    public async Task PreflightAsync() { if (Postgres() is { } pg) await pg.RequireReadyAsync(); }

    public Task RecordAutoConfigAsync(Guid userId, object data) => LogAsync(userId, "backup.auto_config", "auto-backup", data);

    private static async Task<int> MissingAttachmentsAsync(HakDbContext copy, string filesDir)
    {
        try
        {
            var paths = await copy.Set<Hak.Domain.Attachments.FileAttachment>().AsNoTracking().Select(f => f.StoragePath).ToListAsync();
            return paths.Count(p => !File.Exists(Path.Combine(filesDir, p)));
        }
        catch (System.Data.Common.DbException) { return 0; }   // bản sao lưu cũ, trước khi có bảng tệp đính kèm
    }

    /// <summary>Tệp tạm CHƯA mã hóa còn sót khi phần mềm bị tắt giữa chừng (quá 24 giờ, chỉ đúng các tên do lớp này đặt).</summary>
    private void DeleteStaleTemporaryFiles()
    {
        var limit = DateTime.UtcNow.AddHours(-24);
        foreach (var pattern in new[] { ".snapshot-*.db", ".package-*.zip", ".verify-*.bin", ".verify-*.db" })
            foreach (var f in Directory.GetFiles(options.Directory, pattern))
                if (File.GetLastWriteTimeUtc(f) < limit) TryDelete(f);
    }

    public async Task RequireSystemAdminAsync(Guid userId)
    {
        Hak.Application.Security.SessionContext.MarkSystemAdmin();
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.IsSystemAdmin))
            throw new DomainException(ErrorCodes.Forbidden, "Chỉ quản trị hệ thống được sao lưu / khôi phục (bản sao lưu chứa dữ liệu mọi công ty).");
    }

    private Task LogAsync(Guid userId, string action, string fileName, object data)
        => db.InTransactionAsync(async () =>
        {
            await audit.AppendAsync(Guid.Empty, null, action, "backup", fileName, data, userIdOverride: userId);
            await db.SaveChangesAsync();
        });

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { /* best effort; temp file left for the operator */ }
    }
}
