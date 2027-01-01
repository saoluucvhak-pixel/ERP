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

public sealed record BackupInfo(string FileName, long Size, DateTime CreatedAt, long DatabaseBytes, string DatabaseSha256, string Note)
{
    /// <summary>Mã riêng của bản (ERP 24); bản cũ không có.</summary>
    public string? BackupId { get; init; }
    /// <summary>manual | scheduled | null (bản cũ, không rõ nguồn) — do hệ thống đặt, không suy từ ghi chú.</summary>
    public string? Origin { get; init; }
    /// <summary>Tình trạng đính kèm lúc đóng gói (Complete / Incomplete / None); null khi chỉ đọc phần đầu tệp.</summary>
    public string? AttachmentStatus { get; init; }
    public int IssueCount { get; init; }
    /// <summary>Lần kiểm tra đầy đủ gần nhất (giải mã + đối chiếu), từ hồ sơ bản sao lưu; null = chưa kiểm tra trên máy này.</summary>
    public BackupVerifyRecord? LastVerify { get; init; }
    public DateTime? LastCopyUtc { get; init; }
    public DateTime? LastDrillUtc { get; init; }
    public bool Pinned { get; init; }
}

public sealed record CompanyChainCheck(Guid CompanyId, string CompanyCode, int Vouchers, int JournalEntries, long? BrokenAuditSeq)
{
    /// <summary>Số tệp đính kèm của công ty theo CSDL trong gói, số khớp đủ ba phía, số có vấn đề (ERP 24).</summary>
    public int AttachmentsExpected { get; init; }
    public int AttachmentsOk { get; init; }
    public int AttachmentsWithProblems { get; init; }
}

/// <summary>
/// Result of decrypting and checking a backup. A restore sets RestoredPath (SQLite: a new file) or RestoredDatabase (PostgreSQL: a new database).
/// Trường cũ giữ nguyên nghĩa để tương thích: <see cref="IsValid"/> = CSDL đạt và không có tệp hỏng / sai so với CSDL; MissingAttachments = số tệp có dòng CSDL mà gói không có.
/// Trường mới (ERP 24) tách ba câu hỏi: <see cref="DatabaseValid"/> (CSDL đọc được, toàn vẹn, chuỗi nhật ký đúng), <see cref="AttachmentStatus"/> (hồ sơ đính kèm đủ và đúng
/// theo đối chiếu ba phía dòng CSDL, manifest, byte thật), <see cref="RecoveryReady"/> (cả hai đạt: được phục hồi như bản đầy đủ). <see cref="Issues"/> là trang đầu các nguyên nhân,
/// đủ danh sách đọc qua BackupService.IssuesAsync.
/// </summary>
public sealed record BackupVerification(string FileName, DateTime CreatedAt, string Integrity, bool SystemAuditChainOk, IReadOnlyList<CompanyChainCheck> Companies,
    string? RestoredPath, int AttachmentCount = 0, IReadOnlyList<string>? AttachmentProblems = null, string? RestoredAttachmentsPath = null,
    string? RestoredDatabase = null, int MissingAttachments = 0)
{
    public bool IsValid => Integrity == "ok" && SystemAuditChainOk && Companies.All(c => c.BrokenAuditSeq is null) && (AttachmentProblems is null || AttachmentProblems.Count == 0);
    public bool DatabaseValid { get; init; }
    public string AttachmentStatus { get; init; } = AttachmentStatuses.Unknown;
    public bool RecoveryReady => DatabaseValid && AttachmentStatus is AttachmentStatuses.Complete or AttachmentStatuses.None;
    public IReadOnlyList<BackupIssue> Issues { get; init; } = [];
    public int IssueCount { get; init; }
    public int ManifestVersion { get; init; }
    /// <summary>true: chỉ cứu riêng CSDL (và tệp đã khớp) ra vùng cách ly theo lý do quản trị nhập; không phải bản đủ để đưa vào sử dụng.</summary>
    public bool RescueOnly { get; init; }
    public string? BackupId { get; init; }
    /// <summary>Chỉ khi phục hồi: complete | partial (CSDL đã ra, ảnh còn chờ ở PendingAttachmentsPath).</summary>
    public string? RestoreState { get; init; }
    public string? RestoreProblem { get; init; }
    public string? PendingAttachmentsPath { get; init; }
}

/// <summary>
/// Danh sách tệp đính kèm trong gói sao lưu (đường dẫn tương đối, kích thước, SHA-256). Phiên bản 2 (ERP 24): chỉ gồm tệp của dòng CSDL trong bản chụp và đã khớp dòng đó;
/// tệp thiếu, sai, không đọc được, trùng, thừa ghi ở <see cref="Problems"/>. Bản cũ (phiên bản 1) vẫn đọc được: khi kiểm tra luôn đối chiếu lại với CSDL trong gói.
/// </summary>
public sealed record BackupManifest(int Version, DateTime CreatedAt, string DatabaseSha256, IReadOnlyList<BackupManifestFile> Attachments,
    IReadOnlyList<BackupManifestProblem>? Problems = null, string? BackupId = null, int ExtraFiles = 0);

public sealed record BackupManifestFile(string Path, long Size, string Sha256, Guid? Id = null, Guid? CompanyId = null);

/// <summary>Sai lệch phát hiện lúc đóng gói. Packaged: byte đã nằm trong gói (chỉ để cứu, không phục hồi như tệp tốt).</summary>
public sealed record BackupManifestProblem(string Kind, string? Path, Guid? Id, Guid? CompanyId, string Message, bool Packaged = false);

/// <summary>Một dòng tệp đính kèm đọc từ đúng bản chụp CSDL của lần sao lưu.</summary>
internal sealed record SnapshotFile(Guid Id, Guid CompanyId, string Path, long Size, string Sha256);

/// <summary>
/// Sao lưu / khôi phục cho cả hai chế độ. A backup is a consistent online snapshot of the whole database (all companies), so only a
/// system administrator may create, verify or restore one. SQLite: online backup API. PostgreSQL: pg_dump (custom format); it is
/// checked by actually restoring it into a temporary database. Restore never touches the live database: the checked copy is left as a
/// new file (SQLite) or a new database (PostgreSQL) for the operator to switch to.
/// ERP 24: danh sách tệp đính kèm chốt theo đúng bản chụp CSDL; mỗi tệp được đọc theo luồng và so dung lượng, SHA-256 với dòng CSDL khi đóng gói và một lần nữa khi kiểm tra;
/// kết quả kiểm tra gắn với đúng phiên bản tệp .hakbk đã đọc (hồ sơ ở <see cref="BackupCatalog"/>).
/// </summary>
public sealed class BackupService(HakDbContext db, AuditService audit, IClock clock, BackupOptions options, AttachmentStore? attachments = null)
{
    /// <summary>Ghi chú mặc định của bản do lịch tự động tạo. Chỉ để hiển thị: bản nào do lịch tạo là do hệ thống ghi ở phần đầu tệp và hồ sơ (Origin), không suy từ ghi chú.</summary>
    public const string AutoNote = "Tự động theo lịch";
    public const string OriginManual = "manual", OriginScheduled = "scheduled";
    /// <summary>Số nguyên nhân trả kèm kết quả kiểm tra; phần còn lại đọc theo trang.</summary>
    public const int IssuePage = 100;

    private const string DbEntry = "hak.db";
    private const string DumpEntry = "hak.dump";
    private const string ManifestEntry = "manifest.json";
    private const string AttachmentPrefix = "attachments/";

    public BackupCatalog Catalog { get; } = new(options.Directory);

    /// <summary>Chỉ dùng trong test: chạy ngay sau khi chụp CSDL, trước khi đọc tệp (mô phỏng thêm / xóa tệp trong lúc chụp).</summary>
    public Func<Task>? AfterSnapshotForTest { get; set; }
    /// <summary>Chỉ dùng trong test: chạy trước khi chuyển thư mục ảnh phục hồi tới đích (mô phỏng lỗi đích).</summary>
    public Action<string, string>? MoveForTest { get; set; }

    public async Task<BackupInfo> CreateAsync(Guid userId, string passphrase, string? note = null)
    {
        await RequireSystemAdminAsync(userId);
        return await CreateCoreAsync(userId, passphrase, note, OriginManual, null);
    }

    /// <summary>Bản do lịch tự động tạo: nguồn ghi là scheduled ở phần đầu tệp và hồ sơ.</summary>
    public async Task<BackupInfo> CreateScheduledAsync(Guid actorId, string passphrase, string? installationId = null)
    {
        await RequireSystemAdminAsync(actorId);
        return await CreateCoreAsync(actorId, passphrase, AutoNote, OriginScheduled, installationId);
    }

    /// <summary>Quản trị hệ thống đầu tiên còn hoạt động — người được ghi trong nhật ký cho sao lưu tự động theo lịch.</summary>
    public async Task<Guid> ScheduledActorAsync()
        => await db.Users.AsNoTracking().Where(u => u.IsActive && u.IsSystemAdmin).OrderBy(u => u.CreatedAt).Select(u => (Guid?)u.Id).FirstOrDefaultAsync()
           ?? throw new DomainException(ErrorCodes.NotFound, "Chưa có quản trị hệ thống để ghi nhận sao lưu tự động.");

    private async Task<BackupInfo> CreateCoreAsync(Guid userId, string passphrase, string? note, string origin, string? installationId)
    {
        if (string.IsNullOrEmpty(passphrase) || passphrase.Length < options.MinPassphraseLength)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Mật khẩu sao lưu phải có ít nhất {options.MinPassphraseLength} ký tự (lưu giữ riêng, mất mật khẩu là mất bản sao lưu).");
        await PreflightAsync();
        Directory.CreateDirectory(options.Directory);
        // Một lần tạo bản tại một thời điểm trên một thư mục, kể cả giữa hai tiến trình (chạy tay và lịch, hai máy chung thư mục).
        using var exclusive = CreateLock();
        using var job = JobLease.Acquire(options.Directory);
        DeleteStaleTemporaryFiles();
        var backupId = Guid.NewGuid().ToString("N");
        var stamp = clock.UtcNow.ToString("yyyyMMdd-HHmmss");
        var snapshot = Path.Combine(options.Directory, $".snapshot-{job.Id}.db");
        // Tên mang mã riêng của bản: hai tác vụ cùng giây không tranh một tên.
        var fileName = $"hak-backup-{stamp}-{backupId[..8]}.hakbk";
        var package = Path.Combine(options.Directory, $".package-{job.Id}.zip");
        var writing = Path.Combine(options.Directory, $".writing-{job.Id}.part");
        var target = Path.Combine(options.Directory, fileName);
        try
        {
            IReadOnlyList<SnapshotFile> rows;
            if (Postgres() is { } pg) rows = await pg.DumpAsync(snapshot, c => ReadFilesAsync(c));
            else
            {
                // Online backup API: a consistent snapshot while other users keep working.
                await using (var source = new SqliteConnection(db.Database.GetConnectionString()))
                await using (var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = snapshot, Pooling = false }.ToString()))
                {
                    await source.OpenAsync();
                    await dest.OpenAsync();
                    source.BackupDatabase(dest);
                }
                // Danh sách tệp đọc từ chính bản chụp, không từ CSDL đang chạy: dòng thêm sau lúc chụp không vào gói.
                await using var snap = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = snapshot, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString());
                await snap.OpenAsync();
                rows = await ReadFilesAsync(snap);
            }
            if (AfterSnapshotForTest is { } hook) await hook();
            // Chỗ trống: gói chưa mã hóa và bản mã hóa cùng nằm trên ổ của thư mục sao lưu lúc ghi.
            var need = 2 * (new FileInfo(snapshot).Length + rows.Sum(r => r.Size)) + 16L * 1024 * 1024;
            var free = FreeBytes(options.Directory);
            if (free is { } f && f < need)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Ổ chứa thư mục sao lưu còn {f / 1024 / 1024:N0} MB, cần khoảng {need / 1024 / 1024:N0} MB để tạo bản sao lưu. Dọn chỗ trống rồi thử lại; dữ liệu đang chạy không bị ảnh hưởng.");
            BackupManifest manifest;
            if (attachments is null) manifest = BuildPackage(snapshot, package, rows, backupId, packFiles: false);
            else
            {
                // Giữ lượt dọn tệp đính kèm chờ trong lúc đọc tệp: tệp của dòng đã chụp không bị chuyển sang cách ly giữa chừng.
                await attachments.Gate.WaitAsync();
                try { manifest = BuildPackage(snapshot, package, rows, backupId, packFiles: true); }
                finally { attachments.Gate.Release(); }
            }
            BackupHeader header;
            // Ghi ra tên tạm riêng của lần này, đẩy xuống đĩa rồi mới đổi sang tên thật, không ghi đè: máy tắt giữa chừng không để lại tệp trông như bản đủ.
            await using (var input = File.OpenRead(package))
            await using (var output = new FileStream(writing, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                header = BackupFile.Encrypt(input, output, passphrase, IsPostgres ? "PostgreSQL+files" : "SQLite+files", note?.Trim() ?? "", clock.UtcNow, options.Iterations,
                    backupId: backupId, origin: origin, installationId: installationId);
                output.Flush(flushToDisk: true);
            }
            File.Move(writing, target, overwrite: false);
            var problems = manifest.Problems ?? [];
            var status = problems.Any(p => BackupIssueKinds.MakesIncomplete(p.Kind)) ? AttachmentStatuses.Incomplete
                : manifest.Attachments.Count == 0 && rows.Count == 0 ? AttachmentStatuses.None : AttachmentStatuses.Complete;
            var info = new BackupInfo(fileName, new FileInfo(target).Length, header.CreatedAt, header.PlaintextLength, header.PlaintextSha256, header.Note)
                { BackupId = backupId, Origin = origin, AttachmentStatus = status, IssueCount = problems.Count };
            Catalog.Save(new BackupRecord(fileName, backupId, header.CreatedAt) { Origin = origin, InstallationId = installationId, PackedAttachmentStatus = status, PackedIssueCount = problems.Count });
            await LogAsync(userId, "backup.create", fileName, new { info.Size, info.DatabaseBytes, info.DatabaseSha256, note, backupId, origin, actor = origin == OriginScheduled ? "schedule" : "user",
                attachments = manifest.Attachments.Count, attachmentStatus = status, issues = problems.GroupBy(p => p.Kind).ToDictionary(g => g.Key, g => g.Count()), manifest.ExtraFiles });
            return info;
        }
        finally { SqliteConnection.ClearAllPools(); foreach (var f in new[] { snapshot, snapshot + "-wal", snapshot + "-shm", package, writing }) TryDelete(f); }
    }

    /// <summary>Đọc các dòng tệp đính kèm trên một kết nối đang đứng ở đúng bản chụp. Lỗi đọc là lỗi thật (bản chụp luôn có lược đồ hiện tại), không quy thành "không có tệp".</summary>
    private async Task<IReadOnlyList<SnapshotFile>> ReadFilesAsync(System.Data.Common.DbConnection c)
    {
        var e = db.Model.FindEntityType(typeof(Hak.Domain.Attachments.FileAttachment))!;
        string Col(string property) => "\"" + e.FindProperty(property)!.GetColumnName() + "\"";
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {Col("Id")}, {Col("CompanyId")}, {Col("StoragePath")}, {Col("SizeBytes")}, {Col("Sha256")} FROM \"{e.GetTableName()}\"";
        var list = new List<SnapshotFile>();
        try
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                list.Add(new SnapshotFile(r.GetGuid(0), r.GetGuid(1), r.GetString(2).Replace('\\', '/'), r.GetInt64(3), r.GetString(4)));
        }
        catch (System.Data.Common.DbException ex)
        {
            throw new DomainException(ErrorCodes.BackupInvalid, $"Không đọc được danh sách tệp đính kèm trong bản chụp CSDL ({ex.GetType().Name}); không tạo bản sao lưu. Kiểm tra CSDL rồi thử lại.");
        }
        return list;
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
                var name = Path.GetFileName(path);
                var rec = Catalog.Get(name);
                list.Add(new BackupInfo(name, s.Length, h.CreatedAt, h.PlaintextLength, h.PlaintextSha256, h.Note)
                {
                    BackupId = h.BackupId ?? rec?.BackupId, Origin = rec?.Origin ?? h.Origin, AttachmentStatus = rec?.LastVerify?.AttachmentStatus ?? rec?.PackedAttachmentStatus,
                    IssueCount = rec?.LastVerify?.IssueCount ?? rec?.PackedIssueCount ?? 0,
                    // Dấu vết kiểm tra chỉ còn giá trị khi tệp chưa đổi từ lần kiểm tra (cùng dung lượng, giờ ghi); đổi thì coi như chưa kiểm tra.
                    LastVerify = rec?.LastVerify is { } lv && rec.ChangedAfterVerifyUtc is null && lv.FileSize == s.Length && lv.FileWriteUtc == File.GetLastWriteTimeUtc(path) ? lv : null,
                    LastCopyUtc = rec?.Copies.Count > 0 ? rec.Copies.Max(c => c.AtUtc) : null, LastDrillUtc = rec?.LastDrill?.AtUtc, Pinned = rec?.Pinned ?? false,
                });
            }
            catch (DomainException) { /* not a HAK backup: skipped */ }
        }
        return list;
    }

    /// <summary>Nguyên nhân của lần kiểm tra gần nhất, theo trang (đọc từ hồ sơ bản sao lưu).</summary>
    public async Task<(int Total, IReadOnlyList<BackupIssue> Items)> IssuesAsync(Guid userId, string fileName, int skip, int take)
    {
        await RequireSystemAdminAsync(userId);
        BackupPath(fileName);
        var all = Catalog.Get(fileName)?.Issues ?? [];
        return (all.Count, all.Skip(Math.Max(skip, 0)).Take(Math.Clamp(take, 1, 500)).ToList());
    }

    /// <summary>Decrypts and checks a backup. With <paramref name="restore"/> the checked copy is kept as restored-&lt;stamp&gt;.db.</summary>
    /// <param name="rescueReason">Chỉ khi <paramref name="restore"/>: gói có CSDL đạt nhưng hồ sơ đính kèm chưa đủ thì cứu riêng CSDL (và tệp đã khớp) ra vùng cách ly rescue-*, ghi lý do vào nhật ký.
    /// Không bao giờ bỏ qua lỗi toàn vẹn CSDL.</param>
    public Task<BackupVerification> VerifyAsync(Guid userId, string fileName, string passphrase, bool restore = false, string? rescueReason = null)
        => VerifyCoreAsync(userId, fileName, passphrase, restore, rescueReason, scheduled: false);

    /// <summary>Kiểm tra do lịch tự động chạy (tác nhân ghi là lịch).</summary>
    public Task<BackupVerification> VerifyScheduledAsync(Guid actorId, string fileName, string passphrase)
        => VerifyCoreAsync(actorId, fileName, passphrase, false, null, scheduled: true);

    private async Task<BackupVerification> VerifyCoreAsync(Guid userId, string fileName, string passphrase, bool restore, string? rescueReason, bool scheduled)
    {
        await RequireSystemAdminAsync(userId);
        var path = BackupPath(fileName);
        using var job = JobLease.Acquire(options.Directory);
        DeleteStaleTemporaryFiles();
        var raw = Path.Combine(options.Directory, $".verify-{job.Id}.bin");
        var work = Path.Combine(options.Directory, $".verify-{job.Id}.db");
        var stagedFiles = Path.Combine(options.Directory, $".verify-files-{job.Id}");
        BackupVerification result;
        PostgresBackupTools? pg = null;
        string? scratch = null;
        var rescue = restore && !string.IsNullOrWhiteSpace(rescueReason);
        try
        {
            BackupHeader header;
            var writeUtc = File.GetLastWriteTimeUtc(path);
            long fileSize;
            string fileSha;
            await using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
            await using (var input = new HashingReadStream(file))
            await using (var output = new FileStream(raw, FileMode.CreateNew, FileAccess.Write))
            {
                fileSize = file.Length;
                header = BackupFile.Decrypt(input, output, passphrase);
                fileSha = input.Finish();   // đúng các byte vừa giải mã: dấu vết gắn với phiên bản tệp này
            }
            var unpacked = Unpack(raw, work, stagedFiles, options.MaxUnpackedBytes);

            var integrity = "ok";
            DbContextOptions<HakDbContext> copyOptions;
            if (unpacked.IsDump)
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
            FileCheck files;
            await using (var copy = new HakDbContext(copyOptions))
            {
                // Bản sao lưu của phiên bản cũ: nâng cấp BẢN CHÉP lên lược đồ hiện tại rồi mới đọc (tệp .hakbk giữ nguyên).
                var beforeAnchors = (await copy.Database.GetPendingMigrationsAsync()).Any(m => m.EndsWith("_Phase16SecurityHardening", StringComparison.Ordinal));
                HakDb.Migrate(copy);
                var chain = audit.ForDatabase(copy);   // cùng khóa chủ: chuỗi có khóa (SEC-09) kiểm được trên bản sao
                if (beforeAnchors) await chain.EnsureAnchorsAsync();   // trước SEC-09 chưa có mốc neo: neo như lần khởi động đầu sau nâng cấp
                systemOk = await chain.VerifyChainAsync(Guid.Empty) is null;
                var codes = await copy.Companies.AsNoTracking().OrderBy(x => x.Code).Select(x => new { x.Id, x.Code }).ToListAsync();
                // Sau khi nâng cấp bản chép, bảng tệp đính kèm luôn có: đọc lỗi là lỗi thật, không quy thành 0.
                var rows = (await copy.FileAttachments.AsNoTracking().Select(f => new { f.Id, f.CompanyId, f.StoragePath, f.SizeBytes, f.Sha256 }).ToListAsync())
                    .Select(f => new SnapshotFile(f.Id, f.CompanyId, f.StoragePath.Replace('\\', '/'), f.SizeBytes, f.Sha256)).ToList();
                files = CheckFiles(rows, unpacked, stagedFiles, codes.ToDictionary(c => c.Id, c => c.Code));
                foreach (var co in codes)
                {
                    files.PerCompany.TryGetValue(co.Id, out var n);
                    companies.Add(new CompanyChainCheck(co.Id, co.Code, await copy.Vouchers.CountAsync(v => v.CompanyId == co.Id),
                        await copy.JournalEntries.CountAsync(e => e.CompanyId == co.Id), await chain.VerifyChainAsync(co.Id))
                        { AttachmentsExpected = n.Expected, AttachmentsOk = n.Ok, AttachmentsWithProblems = n.Expected - n.Ok });
                }
            }
            SqliteConnection.ClearAllPools();
            var issues = new List<BackupIssue>();
            var databaseValid = integrity == "ok" && systemOk && companies.All(c => c.BrokenAuditSeq is null) && unpacked.DatabaseHashOk;
            if (integrity != "ok") issues.Add(new(BackupIssueKinds.Database, null, null, "Cơ sở dữ liệu trong gói không qua kiểm tra toàn vẹn."));
            if (!unpacked.DatabaseHashOk) issues.Add(new(BackupIssueKinds.Database, null, null, "Cơ sở dữ liệu không khớp mã băm trong manifest."));
            if (!systemOk) issues.Add(new(BackupIssueKinds.Database, null, null, "Chuỗi nhật ký hệ thống bị sửa."));
            foreach (var c in companies.Where(c => c.BrokenAuditSeq is not null)) issues.Add(new(BackupIssueKinds.Database, null, c.CompanyCode, $"Chuỗi nhật ký của {c.CompanyCode} bị sửa từ dòng {c.BrokenAuditSeq}."));
            if (unpacked.ManifestVersion < 2) issues.Add(new(BackupIssueKinds.OldFormat, null, null, unpacked.ManifestVersion == 0
                ? "Gói định dạng cũ chỉ có cơ sở dữ liệu, không kèm tệp đính kèm." : "Gói do phiên bản cũ tạo: đã đối chiếu lại từng tệp với cơ sở dữ liệu trong gói."));
            issues.AddRange(files.Issues);
            var attachmentStatus = files.Expected == 0 && files.Packaged == 0 ? AttachmentStatuses.None
                : files.Issues.Any(i => BackupIssueKinds.MakesIncomplete(i.Kind)) ? AttachmentStatuses.Incomplete : AttachmentStatuses.Complete;
            var recoveryReady = databaseValid && attachmentStatus is AttachmentStatuses.Complete or AttachmentStatuses.None;
            // Trường cũ AttachmentProblems giữ nghĩa "sai lệch làm bản không hợp lệ": mã băm CSDL, tệp hỏng, tệp khác CSDL, trùng. Thiếu tệp đếm riêng ở MissingAttachments.
            var legacyProblems = (unpacked.DatabaseHashOk ? new List<string>() : ["Cơ sở dữ liệu không khớp mã băm trong manifest."])
                .Concat(issues.Where(i => i.Kind is BackupIssueKinds.Corrupt or BackupIssueKinds.Mismatch or BackupIssueKinds.Duplicate).Select(i => i.Message)).ToList();

            string? restored = null;
            string? restoredFiles = null;
            string? restoredDatabase = null;
            string? pendingFiles = null;
            string? restoreProblem = null;
            if (restore)
            {
                if (!databaseValid) throw new DomainException(ErrorCodes.BackupInvalid, "Bản sao lưu không vượt qua kiểm tra toàn vẹn; không khôi phục.");
                if (!recoveryReady && !rescue)
                    throw new DomainException(ErrorCodes.BackupInvalid, $"Hồ sơ đính kèm của bản sao lưu chưa đủ ({issues.Count(i => BackupIssueKinds.MakesIncomplete(i.Kind))} tệp thiếu hoặc sai) nên không phục hồi như bản đầy đủ. " +
                        "Cơ sở dữ liệu vẫn đạt: có thể cứu riêng cơ sở dữ liệu ra vùng cách ly khi nhập lý do.");
                var kind = recoveryReady ? "restored" : "rescue";
                var basePath = Path.Combine(options.Directory, $"{kind}-{clock.UtcNow:yyyyMMdd-HHmmss}-{Path.GetFileNameWithoutExtension(fileName)}");
                if (unpacked.IsDump)
                {
                    restoredDatabase = await pg!.KeepAsync(scratch!, clock.UtcNow);
                    scratch = null;
                }
                else
                {
                    restored = basePath + ".db";
                    File.Move(work, restored);
                }
                if (Directory.Exists(stagedFiles) && Directory.EnumerateFiles(stagedFiles, "*", SearchOption.AllDirectories).Any())
                {
                    var targetFiles = basePath + "-attachments";
                    try { MoveForTest?.Invoke(stagedFiles, targetFiles); Directory.Move(stagedFiles, targetFiles); restoredFiles = targetFiles; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // CSDL đã ra nhưng chưa chuyển được ảnh: giữ ảnh ở chỗ chờ mang tên riêng (không phải tên tạm nên không bị lượt dọn xóa), ghi trạng thái từng phần để tiếp tục hoặc quay lui.
                        pendingFiles = basePath + "-attachments.pending";
                        Directory.Move(stagedFiles, pendingFiles);
                        restoreProblem = $"Đã phục hồi cơ sở dữ liệu nhưng chưa chuyển được ảnh, tệp đính kèm tới {targetFiles} ({ex.GetType().Name}). Ảnh đang ở {pendingFiles}; khắc phục nơi đích rồi bấm Tiếp tục, hoặc Quay lui để bỏ lần phục hồi này.";
                    }
                }
            }
            result = new BackupVerification(fileName, header.CreatedAt, integrity, systemOk, companies, restored, files.Packaged, legacyProblems, restoredFiles, restoredDatabase, files.Missing)
            {
                DatabaseValid = databaseValid, AttachmentStatus = attachmentStatus, Issues = issues.Take(IssuePage).ToList(), IssueCount = issues.Count,
                ManifestVersion = unpacked.ManifestVersion, RescueOnly = restore && !recoveryReady, BackupId = header.BackupId ?? unpacked.BackupId,
                RestoreState = !restore ? null : pendingFiles is null ? "complete" : "partial", RestoreProblem = restoreProblem, PendingAttachmentsPath = pendingFiles,
            };
            var actor = scheduled ? "schedule" : "user";
            Catalog.Update(fileName, r => (r ?? new BackupRecord(fileName, result.BackupId, header.CreatedAt) { Origin = header.Origin }) with
            {
                LastVerify = new BackupVerifyRecord(clock.UtcNow, fileSize, fileSha, writeUtc, actor, userId, databaseValid, attachmentStatus, recoveryReady, issues.Count),
                Issues = issues, ChangedAfterVerifyUtc = null,
                LastDrill = restore && recoveryReady && pendingFiles is null ? new BackupDrillRecord(clock.UtcNow, userId, true, restored ?? restoredDatabase) : r?.LastDrill,
                LastRestore = restore ? new BackupRestoreRecord(clock.UtcNow, userId, result.RescueOnly, restored, restoredDatabase, restoredFiles ?? (pendingFiles is null ? null : basePathOf(pendingFiles)),
                    pendingFiles, pendingFiles is null ? "complete" : "partial", restoreProblem) : r?.LastRestore,
            });
            static string basePathOf(string pending) => pending[..^".pending".Length];
        }
        finally
        {
            if (scratch is not null) await pg!.TryDropAsync(scratch);
            SqliteConnection.ClearAllPools();
            foreach (var f in new[] { raw, work, work + "-wal", work + "-shm" }) TryDelete(f);
            try { if (Directory.Exists(stagedFiles)) Directory.Delete(stagedFiles, true); } catch (IOException) { /* best effort */ }
        }
        await LogAsync(userId, !restore ? "backup.verify" : result.RescueOnly ? "backup.rescue" : "backup.restore", fileName, new
        {
            result.IsValid, result.Integrity, result.DatabaseValid, result.AttachmentStatus, result.RecoveryReady, result.IssueCount, result.RestoredPath, result.RestoredDatabase,
            result.AttachmentCount, result.MissingAttachments, result.RestoredAttachmentsPath, actor = scheduled ? "schedule" : "user", reason = result.RescueOnly ? rescueReason!.Trim() : null,
        });
        return result;
    }

    /// <summary>
    /// Xác nhận tệp .hakbk vẫn là đúng phiên bản đã kiểm tra (dung lượng và SHA-256 toàn tệp). null = khớp; khác null = lý do. Không có dấu vết thì trả lý do "chưa kiểm tra".
    /// </summary>
    public string? ProblemSinceVerify(string fileName, out BackupVerifyRecord? verified)
    {
        var rec = Catalog.Get(fileName);
        verified = rec?.LastVerify;
        if (verified is null) return "chưa có dấu vết kiểm tra";
        var path = Path.Combine(options.Directory, fileName);
        if (!File.Exists(path)) return "tệp không còn";
        var (size, sha) = BackupCatalog.HashFile(path);
        if (size != verified.FileSize || sha != verified.FileSha256)
        {
            Catalog.Save(rec! with { ChangedAfterVerifyUtc = clock.UtcNow });
            return $"tệp đã đổi sau lần kiểm tra ({size:N0} byte, lúc kiểm tra {verified.FileSize:N0} byte)";
        }
        return null;
    }

    /// <summary>Ghi nhận một lần chép ra ngoài đã kiểm chứng.</summary>
    public void RecordCopy(string fileName, string target, string sha256)
        => Catalog.Update(fileName, r => (r ?? new BackupRecord(fileName, null, clock.UtcNow)) with { Copies = [.. (r?.Copies ?? []), new BackupCopyRecord(target, clock.UtcNow, sha256)] });

    // ------------------------------------------------------------------ package

    private static string Sha(Stream s) => Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();

    /// <summary>
    /// Gói = CSDL + đúng các tệp của dòng trong bản chụp + manifest. Mỗi tệp đọc theo luồng một lần, vừa chép vào gói vừa tính SHA-256; khác dòng CSDL thì ghi vào Problems,
    /// không đưa vào danh sách tệp tốt. Tệp nằm trong kho mà bản chụp không có dòng thì không đưa vào gói và không bị xóa.
    /// </summary>
    private BackupManifest BuildPackage(string snapshot, string package, IReadOnlyList<SnapshotFile> rows, string backupId, bool packFiles)
    {
        var files = new List<BackupManifestFile>();
        var problems = new List<BackupManifestProblem>();
        var extra = 0;
        using (var fs = new FileStream(package, FileMode.CreateNew, FileAccess.ReadWrite))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            string dbHash;
            using (var src = File.OpenRead(snapshot))
            {
                dbHash = Sha(src);
                src.Position = 0;
                using var entry = zip.CreateEntry(IsPostgres ? DumpEntry : DbEntry, IsPostgres ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open();
                src.CopyTo(entry);
            }
            if (packFiles && attachments is not null)
            {
                var byPath = rows.GroupBy(r => r.Path, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
                var buffer = new byte[81920];
                foreach (var group in byPath)
                {
                    var rel = group.Key;
                    if (group.Count() > 1)
                        foreach (var r in group) problems.Add(new(BackupIssueKinds.Duplicate, rel, r.Id, r.CompanyId, $"{group.Count()} dòng tệp đính kèm cùng đường dẫn {rel}."));
                    var row = group.First();
                    // Dòng đã nằm trong bản chụp mà tệp còn ở chỗ chờ hoặc chỗ cách ly thì đưa về vị trí chính thức trước.
                    try { attachments.Complete(new Hak.Domain.Attachments.FileAttachment { Id = row.Id, Sha256 = row.Sha256, StoragePath = row.Path }); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DomainException) { }
                    string full;
                    try { full = attachments.FullPath(rel); }
                    catch (DomainException) { problems.Add(new(BackupIssueKinds.Corrupt, rel, row.Id, row.CompanyId, $"Đường dẫn tệp không hợp lệ: {rel}.")); continue; }
                    FileStream src;
                    try { src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan); }
                    catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { problems.Add(new(BackupIssueKinds.Missing, rel, row.Id, row.CompanyId, $"Không có tệp {rel} trên máy này lúc sao lưu.")); continue; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problems.Add(new(BackupIssueKinds.Unreadable, rel, row.Id, row.CompanyId, $"Không đọc được tệp {rel} lúc sao lưu ({ex.GetType().Name}).")); continue; }
                    using (src)
                    {
                        if (src.Length != row.Size)
                        {
                            problems.Add(new(BackupIssueKinds.Mismatch, rel, row.Id, row.CompanyId, $"Tệp {rel} có {src.Length:N0} byte, khác {row.Size:N0} byte ghi trong sổ: tệp đã bị thay hoặc hỏng trước lúc sao lưu."));
                            continue;
                        }
                        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        long read = 0;
                        try
                        {
                            // Ảnh đã nén sẵn: không nén lại.
                            using var entry = zip.CreateEntry(AttachmentPrefix + rel, CompressionLevel.NoCompression).Open();
                            for (int n; (n = src.Read(buffer)) > 0;) { hash.AppendData(buffer, 0, n); entry.Write(buffer, 0, n); read += n; }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            problems.Add(new(BackupIssueKinds.Unreadable, rel, row.Id, row.CompanyId, $"Không đọc hết được tệp {rel} lúc sao lưu ({ex.GetType().Name}).", Packaged: true));
                            continue;
                        }
                        var actual = Convert.ToHexString(hash.GetHashAndReset());
                        if (read != row.Size || !string.Equals(actual, row.Sha256, StringComparison.OrdinalIgnoreCase))
                            problems.Add(new(BackupIssueKinds.Mismatch, rel, row.Id, row.CompanyId, $"Tệp {rel} không khớp mã băm ghi trong sổ: tệp đã bị thay hoặc hỏng trước lúc sao lưu.", Packaged: true));
                        else files.Add(new BackupManifestFile(rel, read, actual.ToLowerInvariant(), row.Id, row.CompanyId));
                    }
                }
                // Tệp ngoài bản chụp (dòng thêm sau lúc chụp, tệp lạ nằm lẫn): không đưa vào gói, không xóa; chỉ đếm và ghi một ít tên để người vận hành xem.
                var known = new HashSet<string>(rows.Select(r => r.Path), StringComparer.OrdinalIgnoreCase);
                foreach (var f in attachments.FinalFiles().Select(f => f.Replace('\\', '/')).Where(f => !known.Contains(f)).Order(StringComparer.Ordinal))
                    if (++extra <= 200) problems.Add(new(BackupIssueKinds.Extra, f, null, null, $"Tệp {f} nằm trong kho nhưng không thuộc bản chụp CSDL: không đưa vào gói."));
            }
            else if (rows.Count > 0)
                foreach (var r in rows) problems.Add(new(BackupIssueKinds.Missing, r.Path, r.Id, r.CompanyId, $"Máy này không có kho tệp đính kèm nên không có tệp {r.Path}."));
            var manifest = new BackupManifest(2, clock.UtcNow, dbHash, files, problems, backupId, extra);
            using (var m = new StreamWriter(zip.CreateEntry(ManifestEntry).Open()))
                m.Write(JsonSerializer.Serialize(manifest));
            return manifest;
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

    /// <summary>Kết quả giải gói: tệp đã giải và khớp manifest (Good), mục manifest hỏng (Corrupt), sai lệch ghi lúc đóng gói.</summary>
    private sealed record Unpacked(bool IsDump, int ManifestVersion, bool DatabaseHashOk, string? BackupId, IReadOnlyList<BackupManifestFile> Good,
        IReadOnlyList<(string Path, string Message)> Corrupt, IReadOnlyList<BackupManifestProblem> PackProblems, int Declared);

    /// <summary>Giải gói (hoặc nhận bản cũ là cơ sở dữ liệu thô) ra <paramref name="dbOut"/> và thư mục tệp; mỗi tệp giải ra được đọc lại so với manifest.</summary>
    private static Unpacked Unpack(string raw, string dbOut, string filesDir, long maxBytes)
    {
        Span<byte> magic = stackalloc byte[4];
        using (var probe = File.OpenRead(raw)) if (probe.Read(magic) < 4) throw new DomainException(ErrorCodes.BackupInvalid, "Bản sao lưu rỗng hoặc hỏng.");
        if (!(magic[0] == 'P' && magic[1] == 'K'))
        {
            File.Move(raw, dbOut); // định dạng cũ: chỉ có cơ sở dữ liệu
            return new Unpacked(false, 0, true, null, [], [], [], 0);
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
        bool dbOk;
        using (var o = File.OpenRead(dbOut)) dbOk = string.Equals(Convert.ToHexString(SHA256.HashData(o)), manifest.DatabaseSha256, StringComparison.OrdinalIgnoreCase);
        var root = Path.GetFullPath(filesDir);
        var good = new List<BackupManifestFile>();
        var corrupt = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in manifest.Attachments)
        {
            if (!seen.Add(f.Path)) { corrupt.Add((f.Path, $"Manifest có hai mục cùng đường dẫn {f.Path}.")); continue; }
            var entry = zip.GetEntry(AttachmentPrefix + f.Path);
            if (entry is null) { corrupt.Add((f.Path, $"Thiếu tệp đính kèm {f.Path}.")); continue; }
            var dest = Path.GetFullPath(Path.Combine(root, f.Path));
            if (!dest.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) { corrupt.Add((f.Path, $"Đường dẫn tệp không hợp lệ: {f.Path}.")); continue; }
            if (entry.Length != f.Size) { corrupt.Add((f.Path, $"Tệp đính kèm {f.Path} sai kích thước so với manifest.")); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            Extract(entry, dest, f.Size);
            bool same;
            using (var check = File.OpenRead(dest)) same = check.Length == f.Size && string.Equals(Convert.ToHexString(SHA256.HashData(check)), f.Sha256, StringComparison.OrdinalIgnoreCase);
            if (same) good.Add(f);
            else { File.Delete(dest); corrupt.Add((f.Path, $"Tệp đính kèm {f.Path} không khớp mã băm.")); }
        }
        return new Unpacked(dump is not null, manifest.Version, dbOk, manifest.BackupId, good, corrupt, manifest.Problems ?? [], manifest.Attachments.Count);
    }

    private sealed record FileCheck(int Expected, int Packaged, int Missing, IReadOnlyList<BackupIssue> Issues, IReadOnlyDictionary<Guid, (int Expected, int Ok)> PerCompany);

    /// <summary>
    /// Đối chiếu ba phía: dòng tệp đính kèm trong CSDL của gói, manifest, byte đã giải ra. Chỉ tệp khớp cả ba còn lại trong thư mục giải ra (sẽ thành thư mục phục hồi);
    /// tệp sai, thừa bị bỏ khỏi thư mục đó để không trộn với tệp tốt.
    /// </summary>
    private static FileCheck CheckFiles(IReadOnlyList<SnapshotFile> rows, Unpacked unpacked, string stagedFiles, IReadOnlyDictionary<Guid, string> companyCodes)
    {
        var issues = new List<BackupIssue>();
        string? Code(Guid? id) => id is { } c && companyCodes.TryGetValue(c, out var code) ? code : null;
        var good = unpacked.Good.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var corrupt = unpacked.Corrupt.GroupBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Message, StringComparer.OrdinalIgnoreCase);
        var packed = unpacked.PackProblems.Where(p => p.Path is not null).GroupBy(p => p.Path!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var perCompany = new Dictionary<Guid, (int Expected, int Ok)>();
        var missing = 0;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in rows.GroupBy(r => r.Path, StringComparer.OrdinalIgnoreCase))
        {
            var dup = group.Count() > 1;
            foreach (var row in group)
            {
                var (exp, ok) = perCompany.GetValueOrDefault(row.CompanyId);
                var fine = false;
                if (dup) issues.Add(new(BackupIssueKinds.Duplicate, row.Path, Code(row.CompanyId), $"{group.Count()} dòng tệp đính kèm cùng đường dẫn {row.Path}."));
                else if (good.TryGetValue(row.Path, out var f))
                {
                    if (f.Size == row.Size && string.Equals(f.Sha256, row.Sha256, StringComparison.OrdinalIgnoreCase) && (f.Id is null || f.Id == row.Id)) fine = true;
                    else issues.Add(new(BackupIssueKinds.Mismatch, row.Path, Code(row.CompanyId), $"Tệp {row.Path} trong gói khác mã băm hoặc dung lượng ghi trong sổ: không phục hồi tệp này như tệp tốt."));
                }
                else if (corrupt.TryGetValue(row.Path, out var why)) issues.Add(new(BackupIssueKinds.Corrupt, row.Path, Code(row.CompanyId), why));
                else if (packed.TryGetValue(row.Path, out var p)) { issues.Add(new(p.Kind, row.Path, Code(row.CompanyId), p.Message)); if (p.Kind == BackupIssueKinds.Missing) missing++; }
                else if (unpacked.ManifestVersion == 0) { issues.Add(new(BackupIssueKinds.Missing, row.Path, Code(row.CompanyId), $"Gói định dạng cũ không có tệp {row.Path}.")); missing++; }
                else { issues.Add(new(BackupIssueKinds.Missing, row.Path, Code(row.CompanyId), $"Gói không có tệp {row.Path} ghi trong sổ.")); missing++; }
                perCompany[row.CompanyId] = (exp + 1, ok + (fine ? 1 : 0));
                if (fine) used.Add(row.Path);
            }
        }
        foreach (var f in unpacked.Good.Where(f => !used.Contains(f.Path)))
        {
            if (!rows.Any(r => string.Equals(r.Path, f.Path, StringComparison.OrdinalIgnoreCase)))
                issues.Add(new(BackupIssueKinds.Extra, f.Path, Code(f.CompanyId), $"Tệp {f.Path} có trong gói nhưng sổ không có dòng nào: không phục hồi."));
            try { File.Delete(Path.Combine(stagedFiles, f.Path)); } catch (IOException) { }
        }
        foreach (var p in unpacked.PackProblems.Where(p => p.Kind == BackupIssueKinds.Extra))
            issues.Add(new(BackupIssueKinds.Extra, p.Path, null, p.Message));
        return new FileCheck(rows.Count, unpacked.Declared, missing, issues, perCompany);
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

    // ------------------------------------------------------------------ phục hồi từng bước (ERP 24, PR 3)

    /// <summary>Tiếp tục lần phục hồi dở: chuyển ảnh từ chỗ chờ tới đích đã ghi. Không đụng CSDL đang chạy.</summary>
    public async Task<BackupRestoreRecord> ResumeRestoreAsync(Guid userId, string fileName)
    {
        await RequireSystemAdminAsync(userId);
        BackupPath(fileName);
        var rec = Catalog.Get(fileName)?.LastRestore ?? throw new DomainException(ErrorCodes.NotFound, "Bản này chưa có lần phục hồi nào.");
        if (rec.State != "partial" || rec.AttachmentsPending is null || rec.AttachmentsTarget is null) throw new DomainException(ErrorCodes.ValidationFailed, "Lần phục hồi gần nhất không dở dang.");
        if (!Directory.Exists(rec.AttachmentsPending)) throw new DomainException(ErrorCodes.NotFound, $"Không còn thư mục ảnh chờ {rec.AttachmentsPending}.");
        try { Directory.Move(rec.AttachmentsPending, rec.AttachmentsTarget); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { throw new DomainException(ErrorCodes.ValidationFailed, $"Vẫn chưa chuyển được ảnh tới {rec.AttachmentsTarget} ({ex.GetType().Name}); kiểm tra nơi đích (đã có thư mục, tệp cùng tên, quyền ghi) rồi thử lại."); }
        var done = rec with { AttachmentsPending = null, State = "complete", Problem = null };
        Catalog.Update(fileName, r => r! with { LastRestore = done, LastDrill = done.RescueOnly ? r.LastDrill : new BackupDrillRecord(clock.UtcNow, userId, true, done.DatabaseFile ?? done.DatabaseName) });
        await LogAsync(userId, "backup.restore_resume", fileName, new { done.AttachmentsTarget });
        return done;
    }

    /// <summary>Quay lui lần phục hồi gần nhất: xóa đúng các tệp, thư mục, cơ sở dữ liệu do lần đó tạo (không đụng CSDL đang chạy, kho ảnh đang chạy, bản .hakbk).</summary>
    public async Task<BackupRestoreRecord> RollbackRestoreAsync(Guid userId, string fileName)
    {
        await RequireSystemAdminAsync(userId);
        BackupPath(fileName);
        var rec = Catalog.Get(fileName)?.LastRestore ?? throw new DomainException(ErrorCodes.NotFound, "Bản này chưa có lần phục hồi nào.");
        if (rec.State == "rolledback") return rec;
        var root = Path.GetFullPath(options.Directory) + Path.DirectorySeparatorChar;
        bool Ours(string? p) => p is not null && Path.GetFullPath(p).StartsWith(root, StringComparison.Ordinal) && Path.GetFileName(p) is var n && (n.StartsWith("restored-", StringComparison.Ordinal) || n.StartsWith("rescue-", StringComparison.Ordinal));
        SqliteConnection.ClearAllPools();
        if (Ours(rec.DatabaseFile)) foreach (var f in new[] { rec.DatabaseFile!, rec.DatabaseFile + "-wal", rec.DatabaseFile + "-shm" }) TryDelete(f);
        foreach (var d in new[] { rec.AttachmentsTarget, rec.AttachmentsPending })
            if (Ours(d) && Directory.Exists(d)) Directory.Delete(d!, true);
        if (rec.DatabaseName is { } name && Postgres() is { } pg) await pg.DropRestoredAsync(name);
        var back = rec with { State = "rolledback", AttachmentsPending = null, Problem = null };
        Catalog.Update(fileName, r => r! with { LastRestore = back });
        await LogAsync(userId, "backup.restore_rollback", fileName, new { rec.DatabaseFile, rec.DatabaseName, rec.AttachmentsTarget });
        return back;
    }

    public sealed record RestoreCheck(string FileName, string? PackageProvider, string CurrentProvider, bool ProviderOk, bool ToolsOk, string? ToolsProblem, bool MasterKeyConfigured,
        long? FreeBytes, long NeededBytes, bool SpaceOk, bool? LastVerifyRecoveryReady, DateTime? LastVerifyUtc, IReadOnlyList<string> Problems);

    /// <summary>
    /// Kiểm tra trước khi phục hồi (không giải mã, không ghi gì): gói cùng chế độ lưu (SQLite / PostgreSQL) với phần mềm đang chạy, công cụ PostgreSQL, khóa chủ (để đọc bí mật ứng dụng),
    /// chỗ trống cho dữ liệu giải ra và bản phục hồi, kết quả kiểm tra gần nhất.
    /// </summary>
    public async Task<RestoreCheck> RestoreCheckAsync(Guid userId, string fileName, bool masterKeyConfigured)
    {
        await RequireSystemAdminAsync(userId);
        var path = BackupPath(fileName);
        BackupHeader h;
        await using (var s = File.OpenRead(path)) h = BackupFile.ReadHeader(s);
        var problems = new List<string>();
        var packageProvider = h.SourceProvider.StartsWith("PostgreSQL", StringComparison.Ordinal) ? "PostgreSQL" : h.SourceProvider.StartsWith("SQLite", StringComparison.Ordinal) ? "SQLite" : null;
        var providerOk = packageProvider is null || packageProvider == ProviderName;
        if (!providerOk) problems.Add($"Gói là của chế độ {packageProvider}, phần mềm đang chạy {ProviderName}: cần mở phần mềm ở chế độ {packageProvider} để phục hồi.");
        if (packageProvider is null) problems.Add("Gói do phiên bản cũ tạo, không ghi chế độ lưu: kiểm tra sẽ cho biết.");
        string? toolsProblem = null;
        try { await PreflightAsync(); } catch (DomainException ex) { toolsProblem = ex.Message; problems.Add(ex.Message); }
        if (!masterKeyConfigured) problems.Add("Máy này chưa có khóa chủ (secret.key): phục hồi được sổ nhưng chuỗi nhật ký có khóa và các bí mật ứng dụng (mật khẩu kết nối, khóa tích hợp) cần đúng khóa chủ cũ hoặc phải cấp lại.");
        var need = 3 * h.PlaintextLength + 64L * 1024 * 1024;   // gói giải mã, dữ liệu giải ra, bản phục hồi
        var free = FreeBytes(options.Directory);
        var spaceOk = free is null || free >= need;
        if (!spaceOk) problems.Add($"Ổ chứa thư mục sao lưu còn {free!.Value / 1024 / 1024:N0} MB, cần khoảng {need / 1024 / 1024:N0} MB.");
        var lv = Catalog.Get(fileName)?.LastVerify;
        if (lv is null) problems.Add("Bản này chưa được kiểm tra đầy đủ trên máy này: bước phục hồi sẽ kiểm tra trước.");
        else if (!lv.RecoveryReady) problems.Add(lv.DatabaseValid ? "Lần kiểm tra gần nhất: CSDL đạt nhưng hồ sơ đính kèm chưa đủ (chỉ cứu riêng CSDL được)." : "Lần kiểm tra gần nhất không đạt: không phục hồi được.");
        return new RestoreCheck(fileName, packageProvider, ProviderName, providerOk, toolsProblem is null, toolsProblem, masterKeyConfigured, free, need, spaceOk, lv?.RecoveryReady, lv?.AtUtc, problems);
    }

    /// <summary>
    /// Lấy một gói từ nơi chép ngoài về thư mục sao lưu chính để kiểm tra, phục hồi (khi máy gốc đã mất, chỉ còn bản ngoài). Chỉ nhận tên tệp .hakbk nằm thẳng trong thư mục đó;
    /// chép ra tên tạm riêng rồi đổi tên, không ghi đè; đã có tệp cùng tên cùng nội dung thì thôi.
    /// </summary>
    public async Task<BackupInfo> ImportAsync(Guid userId, string sourceDirectory, string fileName)
    {
        await RequireSystemAdminAsync(userId);
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName) || !fileName.EndsWith(".hakbk", StringComparison.Ordinal))
            throw new DomainException(ErrorCodes.ValidationFailed, "Tên file sao lưu không hợp lệ.");
        var source = Path.Combine(sourceDirectory, fileName);
        if (!File.Exists(source)) throw new DomainException(ErrorCodes.NotFound, $"Không có {fileName} ở {sourceDirectory}.");
        await using (var s = File.OpenRead(source)) BackupFile.ReadHeader(s);   // không phải gói HAK thì dừng
        Directory.CreateDirectory(options.Directory);
        using var job = JobLease.Acquire(options.Directory);
        var target = Path.Combine(options.Directory, fileName);
        if (File.Exists(target))
        {
            if (BackupCatalog.HashFile(target).Sha256 != BackupCatalog.HashFile(source).Sha256)
                throw new DomainException(ErrorCodes.DuplicateCode, $"Thư mục sao lưu đã có {fileName} khác nội dung; không ghi đè.");
        }
        else
        {
            var temp = Path.Combine(options.Directory, $".writing-{job.Id}.part");
            try
            {
                await using (var from = File.OpenRead(source))
                await using (var to = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { await from.CopyToAsync(to); to.Flush(flushToDisk: true); }
                File.Move(temp, target, overwrite: false);
            }
            finally { TryDelete(temp); }
        }
        BackupHeader h;
        await using (var s = File.OpenRead(target)) h = BackupFile.ReadHeader(s);
        Catalog.Update(fileName, r => (r ?? new BackupRecord(fileName, h.BackupId, h.CreatedAt) { Origin = h.Origin, InstallationId = h.InstallationId }) with { ImportedFrom = sourceDirectory });
        await LogAsync(userId, "backup.import", fileName, new { from = sourceDirectory });
        return (await ListAsync(userId)).Single(b => b.FileName == fileName);
    }

    /// <summary>Tệp .hakbk ở một thư mục ngoài (để chọn gói từ bản ngoài): chỉ đọc phần đầu.</summary>
    public async Task<IReadOnlyList<BackupInfo>> ListExternalAsync(Guid userId, string directory)
    {
        await RequireSystemAdminAsync(userId);
        if (!Directory.Exists(directory)) throw new DomainException(ErrorCodes.NotFound, $"Không thấy thư mục {directory} (ổ ngoài chưa cắm?).");
        var list = new List<BackupInfo>();
        foreach (var path in Directory.GetFiles(directory, "*.hakbk").OrderByDescending(p => p, StringComparer.Ordinal))
            try
            {
                await using var s = File.OpenRead(path);
                var h = BackupFile.ReadHeader(s);
                list.Add(new BackupInfo(Path.GetFileName(path), s.Length, h.CreatedAt, h.PlaintextLength, h.PlaintextSha256, h.Note) { BackupId = h.BackupId, Origin = h.Origin });
            }
            catch (DomainException) { }
        return list;
    }

    // ------------------------------------------------------------------ vùng tạm, khóa, dung lượng (ERP 24, PR 2)

    private static readonly System.Text.RegularExpressions.Regex TempName =
        new(@"^\.(snapshot|package|writing|verify|verify-files)-(?<job>[0-9a-f]{32})(\.db(-wal|-shm)?|\.zip|\.part|\.bin)?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Mỗi tác vụ (tạo, kiểm tra) giữ một tệp khóa <c>.job-&lt;mã&gt;.lock</c> mở độc quyền trong suốt thời gian chạy; tệp tạm của tác vụ mang cùng mã. Lượt dọn chỉ xóa tệp tạm của tác vụ đã chết
    /// (không mở được khóa) và đã quá 24 giờ, kể cả thư mục .verify-files-* bỏ dở. Không bao giờ đụng restored-*, rescue-* hay tệp .hakbk.
    /// </summary>
    public sealed class JobLease : IDisposable
    {
        public string Id { get; }
        private readonly FileStream handle;
        private JobLease(string id, FileStream handle) { Id = id; this.handle = handle; }
        public static JobLease Acquire(string directory)
        {
            Directory.CreateDirectory(directory);
            var id = Guid.NewGuid().ToString("N");
            var fs = new FileStream(Path.Combine(directory, $".job-{id}.lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            fs.Write(System.Text.Encoding.UTF8.GetBytes($"{Environment.MachineName} {Environment.ProcessId} {DateTime.UtcNow:O}"));
            fs.Flush();
            return new JobLease(id, fs);
        }
        public void Dispose() => handle.Dispose();

        /// <summary>true: tác vụ còn chạy (khóa đang được giữ).</summary>
        public static bool IsAlive(string directory, string id)
        {
            var path = Path.Combine(directory, $".job-{id}.lock");
            if (!File.Exists(path)) return false;
            try { using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }
    }

    private IDisposable CreateLock()
    {
        var path = Path.Combine(options.Directory, ".hak-create.lock");
        for (var i = 0; ; i++)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (i < 20) { Thread.Sleep(250); }
            catch (IOException) { throw new DomainException(ErrorCodes.ValidationFailed, "Đang có một lần sao lưu khác chạy trên thư mục sao lưu này (chạy tay, theo lịch hoặc từ máy khác); thử lại sau ít phút."); }
        }
    }

    /// <summary>Chỗ trống của ổ chứa thư mục; null nếu hệ điều hành không cho biết (ổ mạng).</summary>
    public static long? FreeBytes(string directory)
    {
        try { return new DriveInfo(Path.GetFullPath(directory)).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Tệp tạm CHƯA mã hóa còn sót khi phần mềm bị tắt giữa chừng: chỉ tên do lớp này đặt, tác vụ đã chết, quá 24 giờ.</summary>
    private void DeleteStaleTemporaryFiles()
    {
        foreach (var t in Temporaries().Where(t => !t.Alive && t.WrittenUtc < DateTime.UtcNow.AddHours(-24)))
            try { if (t.IsDirectory) Directory.Delete(t.Path, true); else File.Delete(t.Path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* lần sau */ }
        foreach (var l in Directory.GetFiles(options.Directory, ".job-*.lock"))
            if (Path.GetFileName(l)[5..^5] is var id && !JobLease.IsAlive(options.Directory, id) && File.GetLastWriteTimeUtc(l) < DateTime.UtcNow.AddHours(-24)) TryDelete(l);
    }

    public sealed record TemporaryItem(string Path, bool IsDirectory, long Bytes, DateTime WrittenUtc, bool Alive);

    private IEnumerable<TemporaryItem> Temporaries()
    {
        if (!Directory.Exists(options.Directory)) yield break;
        foreach (var entry in Directory.EnumerateFileSystemEntries(options.Directory, ".*"))
        {
            var m = TempName.Match(Path.GetFileName(entry));
            if (!m.Success) continue;
            var isDir = Directory.Exists(entry);
            long bytes = 0;
            try { bytes = isDir ? Directory.EnumerateFiles(entry, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : new FileInfo(entry).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            yield return new TemporaryItem(entry, isDir, bytes, isDir ? Directory.GetLastWriteTimeUtc(entry) : File.GetLastWriteTimeUtc(entry), JobLease.IsAlive(options.Directory, m.Groups["job"].Value));
        }
    }

    public sealed record StorageReport(string Directory, long? FreeBytes, int Backups, long BackupBytes, int TemporaryItems, long TemporaryBytes, int StaleTemporaryItems,
        int RestoredItems, long RestoredBytes, string? Warning);

    /// <summary>Kiểm kê thư mục sao lưu: số bản, vùng tạm (còn sống / bỏ dở), bản phục hồi đã bàn giao (không tự dọn), chỗ trống và cảnh báo.</summary>
    public async Task<StorageReport> StorageAsync(Guid userId)
    {
        await RequireSystemAdminAsync(userId);
        var dir = options.Directory;
        if (!Directory.Exists(dir)) return new StorageReport(dir, null, 0, 0, 0, 0, 0, 0, 0, "Chưa có thư mục sao lưu.");
        var backups = Directory.GetFiles(dir, "*.hakbk").Select(f => new FileInfo(f).Length).ToList();
        var temps = Temporaries().ToList();
        long Size(string p) => Directory.Exists(p) ? Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : new FileInfo(p).Length;
        var restored = Directory.EnumerateFileSystemEntries(dir).Where(p => Path.GetFileName(p) is var n && (n.StartsWith("restored-", StringComparison.Ordinal) || n.StartsWith("rescue-", StringComparison.Ordinal))).ToList();
        var free = FreeBytes(dir);
        var largest = backups.Count == 0 ? 0 : backups.Max();
        var warning = free is { } f && largest > 0 && f < 3 * largest ? $"Ổ chứa thư mục sao lưu chỉ còn {f / 1024 / 1024:N0} MB, dưới 3 lần bản lớn nhất ({largest / 1024 / 1024:N0} MB): lần sao lưu tới có thể không đủ chỗ."
            : temps.Any(t => !t.Alive && t.WrittenUtc < DateTime.UtcNow.AddHours(-24)) ? "Có vùng tạm của tác vụ bỏ dở quá 24 giờ; lần sao lưu tới sẽ dọn." : null;
        return new StorageReport(dir, free, backups.Count, backups.Sum(), temps.Count, temps.Sum(t => t.Bytes), temps.Count(t => !t.Alive), restored.Count, restored.Sum(Size), warning);
    }

    /// <summary>Ghim / bỏ ghim một bản (không bao giờ tự dọn bản đã ghim): dùng trước khóa sổ, nâng cấp.</summary>
    public async Task PinAsync(Guid userId, string fileName, bool pinned, string? reason)
    {
        await RequireSystemAdminAsync(userId);
        var path = BackupPath(fileName);
        if (pinned && string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ValidationFailed, "Nhập lý do ghim, ví dụ: trước khóa sổ năm 2026.");
        BackupHeader h;
        await using (var s = File.OpenRead(path)) h = BackupFile.ReadHeader(s);
        Catalog.Update(fileName, r => (r ?? new BackupRecord(fileName, h.BackupId, h.CreatedAt) { Origin = h.Origin, InstallationId = h.InstallationId }) with
            { Pinned = pinned, PinReason = pinned ? reason!.Trim() : null });
        await LogAsync(userId, pinned ? "backup.pin" : "backup.unpin", fileName, new { reason = pinned ? reason!.Trim() : null });
    }

    /// <summary>Xem trước danh sách dọn của thư mục chính (hoặc nơi chép) với số ngày giữ cho trước; không xóa gì.</summary>
    public async Task<IReadOnlyList<PruneDecision>> PrunePreviewAsync(Guid userId, int keepDays, string? installationId, IReadOnlyCollection<string> waiting, string? copyTarget = null)
    {
        await RequireSystemAdminAsync(userId);
        return BackupRetention.Plan(copyTarget ?? options.Directory, Catalog, keepDays, clock.UtcNow, installationId, waiting, copyTarget);
    }

    /// <summary>Dọn theo kế hoạch: xóa đúng các tệp có quyết định xóa, ghi nhật ký tên và lý do.</summary>
    public async Task<IReadOnlyList<PruneDecision>> PruneAsync(Guid actorId, int keepDays, string? installationId, IReadOnlyCollection<string> waiting, string? copyTarget = null)
    {
        var dir = copyTarget ?? options.Directory;
        var plan = BackupRetention.Plan(dir, Catalog, keepDays, clock.UtcNow, installationId, waiting, copyTarget);
        var deleted = new List<PruneDecision>();
        foreach (var d in plan.Where(d => d.Delete))
        {
            try { File.Delete(Path.Combine(dir, d.FileName)); deleted.Add(d); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* bị khóa: lần sau */ }
            if (copyTarget is null) Catalog.Delete(d.FileName);
        }
        if (deleted.Count > 0)
            await LogAsync(actorId, "backup.prune", copyTarget is null ? "backups" : "copy", new { location = copyTarget is null ? "primary" : "copy", keepDays, files = deleted.Select(d => new { d.FileName, d.Reason }) });
        return deleted;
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
