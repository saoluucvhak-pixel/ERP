using Microsoft.Extensions.Configuration;
using Hak.Application.Attachments;
using Hak.Application.Backup;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Encrypted backup / verify / restore (SQLite mode). Low PBKDF2 iteration count is test-only.</summary>
public class BackupTests
{
    private const string Pass = "Mat-khau-sao-luu-2026";
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    [Fact]
    public void Container_RoundTrips_AndRejectsWrongPassphrase_Tampering_Truncation()
    {
        var data = new byte[3 * 1000 + 17];
        Random.Shared.NextBytes(data);
        using var enc = new MemoryStream();
        var header = BackupFile.Encrypt(new MemoryStream(data), enc, Pass, "SQLite", "test", DateTime.UtcNow, iterations: 1_000, chunkSize: 1_000);
        Assert.Equal(data.Length, header.PlaintextLength);
        var bytes = enc.ToArray();

        using var dec = new MemoryStream();
        BackupFile.Decrypt(new MemoryStream(bytes), dec, Pass);
        Assert.Equal(data, dec.ToArray());

        Assert.Equal(ErrorCodes.BackupInvalid, Assert.Throws<DomainException>(() => BackupFile.Decrypt(new MemoryStream(bytes), Stream.Null, "sai-mat-khau-123")).Code);
        var tampered = (byte[])bytes.Clone();
        tampered[^40] ^= 0x01;
        Assert.Equal(ErrorCodes.BackupInvalid, Assert.Throws<DomainException>(() => BackupFile.Decrypt(new MemoryStream(tampered), Stream.Null, Pass)).Code);
        var truncated = bytes[..(bytes.Length - 1_100)];   // drops the last chunk
        Assert.Equal(ErrorCodes.BackupInvalid, Assert.Throws<DomainException>(() => BackupFile.Decrypt(new MemoryStream(truncated), Stream.Null, Pass)).Code);
        var otherHeader = (byte[])bytes.Clone();
        var noteAt = System.Text.Encoding.UTF8.GetString(otherHeader).IndexOf("\"test\"", StringComparison.Ordinal);
        otherHeader[noteAt + 1] = (byte)'T';                // header edits break every chunk's associated data
        Assert.Equal(ErrorCodes.BackupInvalid, Assert.Throws<DomainException>(() => BackupFile.Decrypt(new MemoryStream(otherHeader), Stream.Null, Pass)).Code);
    }

    [Fact]
    public async Task AutoBackup_RunsOnSchedule_VerifiesCopiesOffTheMachine_AndKeepsTheNewest()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var dir = Path.Combine(TestHost.Root, $"auto-{Guid.NewGuid():N}");
        var copy = Path.Combine(TestHost.Root, $"copy-{Guid.NewGuid():N}");
        var options = new BackupOptions { Directory = dir, Iterations = 1_000 };
        await h.PostedAsync(s, h.Sale(500_000));
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddScoped(services, _ => new BackupService(s.Db, s.Audit, h.Clock, options));
        var provider = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(
            Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services));
        Microsoft.Extensions.Configuration.IConfiguration Config(bool enabled) => new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Hak:AutoBackup:Enabled"] = enabled.ToString(), ["Hak:AutoBackup:Time"] = "22:00", ["Hak:AutoBackup:CopyPath"] = copy, ["Hak:AutoBackup:KeepDays"] = "1" }).Build();
        Hak.Api.AutoBackupWorker Worker(Hak.Api.AutoBackupStatus st, bool enabled = true) => new(provider, Config(enabled), options, st, h.Clock, Microsoft.Extensions.Logging.Abstractions.NullLogger<Hak.Api.AutoBackupWorker>.Instance);

        // Chưa có mật khẩu sao lưu trong môi trường: không bật, nói rõ lý do.
        Environment.SetEnvironmentVariable(Hak.Api.AutoBackupWorker.PassphraseVariable, null);
        var off = new Hak.Api.AutoBackupStatus(); Worker(off).Configure();
        Assert.False(off.Enabled); Assert.Contains("HAK_BACKUP_PASSPHRASE", off.Reason);
        var disabled = new Hak.Api.AutoBackupStatus(); Worker(disabled, enabled: false).Configure();
        Assert.False(disabled.Enabled);

        Environment.SetEnvironmentVariable(Hak.Api.AutoBackupWorker.PassphraseVariable, Pass);
        try
        {
            var st = new Hak.Api.AutoBackupStatus(); var w = Worker(st); w.Configure();
            Assert.True(st.Enabled);
            Assert.True(st.NextRunLocal > DateTime.Now);
            await w.RunOnceAsync();
            Assert.Null(st.LastError);
            Assert.True(st.LastCopyOk);
            Assert.NotNull(st.LastSuccessUtc);
            var file = Assert.Single(Directory.GetFiles(dir, "*.hakbk"));
            Assert.Equal(new FileInfo(file).Length, new FileInfo(Path.Combine(copy, st.LastFile!)).Length);   // bản chép ngoài máy giống hệt
            Assert.True((await new BackupService(s.Db, s.Audit, h.Clock, options).VerifyAsync(h.AdminId, st.LastFile!, Pass)).IsValid);

            // Dọn bản cũ: quá KeepDays vẫn giữ 7 bản mới nhất. ERP 24: tuổi theo giờ tạo trong phần đầu tệp, nguồn lịch do hệ thống ghi (không theo tên, giờ ghi tệp).
            var now = h.Clock.UtcNow;
            var svcOld = new BackupService(s.Db, s.Audit, h.Clock, options);
            for (var i = 0; i < 9; i++)
            {
                h.Clock.UtcNow = now.AddDays(-40 + i);
                await svcOld.CreateScheduledAsync(h.AdminId, Pass);
            }
            h.Clock.UtcNow = now.AddDays(1);                        // ngày hôm sau
            await w.RunOnceAsync();
            Assert.Null(st.LastError);
            var kept = Directory.GetFiles(dir, "*.hakbk");
            Assert.Equal(7, kept.Length);
            Assert.Contains(kept, f => Path.GetFileName(f) == st.LastFile);                                    // bản mới nhất còn
        }
        finally { Environment.SetEnvironmentVariable(Hak.Api.AutoBackupWorker.PassphraseVariable, null); }

        // Lịch: đã qua giờ thì hẹn ngày mai; chưa tới giờ thì hẹn hôm nay.
        Assert.Equal(new DateTime(2026, 10, 26, 22, 0, 0), Hak.Api.AutoBackupWorker.NextOccurrence(new DateTime(2026, 10, 25, 23, 0, 0), new TimeOnly(22, 0)));
        Assert.Equal(new DateTime(2026, 10, 25, 22, 0, 0), Hak.Api.AutoBackupWorker.NextOccurrence(new DateTime(2026, 10, 25, 9, 0, 0), new TimeOnly(22, 0)));
    }

    [Fact]
    public async Task Backup_Verify_Restore_OnlySystemAdmin_NeverTouchesLiveDatabase()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var dir = Path.Combine(TestHost.Root, $"backups-{Guid.NewGuid():N}");
        var svc = new BackupService(s.Db, s.Audit, h.Clock, new BackupOptions { Directory = dir, Iterations = 1_000 });
        await h.PostedAsync(s, h.Sale(1_250_000));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => svc.CreateAsync(h.ApproverId, Pass)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateAsync(h.AdminId, "ngan")));

        static async Task<SortedDictionary<string, decimal>> BalancesAsync(HakDbContext db)
        {
            var lines = await db.JournalLines.AsNoTracking().Select(l => new { l.AccountId, l.PartnerId, l.Side, l.Amount }).ToListAsync();
            return new SortedDictionary<string, decimal>(lines.GroupBy(l => $"{l.AccountId}|{l.PartnerId}").ToDictionary(g => g.Key, g => g.Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount)));
        }
        var atBackup = await BalancesAsync(s.Db);                       // số dư theo (tài khoản, đối tượng) tại thời điểm sao lưu
        var allocationsAtBackup = await s.Db.SettlementAllocations.CountAsync();
        var backup = await svc.CreateAsync(h.AdminId, Pass, "Trước khi khóa sổ quý 1");
        Assert.Equal(backup.FileName, Assert.Single(await svc.ListAsync(h.AdminId)).FileName);

        var check = await svc.VerifyAsync(h.AdminId, backup.FileName, Pass);
        Assert.True(check.IsValid);
        Assert.Equal((1, 1), (check.Companies.Single().Vouchers, check.Companies.Single().JournalEntries));
        Assert.Null(check.RestoredPath);
        Assert.Equal(ErrorCodes.BackupInvalid, await CodeOf(() => svc.VerifyAsync(h.AdminId, backup.FileName, "mat-khau-sai-123")));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.VerifyAsync(h.AdminId, "..\\hak.db", Pass)));

        // Work continues after the backup; restoring gives the state at backup time in a separate file.
        await h.PostedAsync(s, h.Sale(2_000_000));
        var restored = await svc.VerifyAsync(h.AdminId, backup.FileName, Pass, restore: true);
        using var restoredDb = h.OpenRestored(restored);
        var copy = restoredDb.Db;
        {
            Assert.Equal(1, await copy.JournalEntries.CountAsync());
            // Diễn tập khôi phục: số dư theo tài khoản / đối tượng và phân bổ công nợ của bản khôi phục khớp đúng trạng thái lúc sao lưu.
            Assert.Equal(atBackup, await BalancesAsync(copy));
            Assert.Equal(allocationsAtBackup, await copy.SettlementAllocations.CountAsync());
        }
        SqliteConnection.ClearAllPools();
        Assert.Equal(2, await s.Db.JournalEntries.CountAsync());
        Assert.Contains(await s.Db.AuditLogs.Where(a => a.CompanyId == Guid.Empty).Select(a => a.Action).ToListAsync(), a => a == "backup.restore");
        Assert.Null(await s.Audit.VerifyChainAsync(Guid.Empty));
        Assert.DoesNotContain(Pass, string.Join("|", await s.Db.AuditLogs.Select(a => a.DataJson ?? "").ToListAsync()));
    }

    [Fact]
    public async Task Backup_IncludesAttachments_RestoresThem_AndDetectsTampering_AndReadsLegacyBackups()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var dir = Path.Combine(TestHost.Root, $"backups-{Guid.NewGuid():N}");
        var store = new AttachmentStore(Path.Combine(TestHost.Root, $"att-{Guid.NewGuid():N}"));
        var photo = new byte[] { 0xFF, 0xD8, 0xFF, 1, 2, 3, 4, 5 };
        await store.WriteAsync("2026/10/a.jpg", photo);
        await store.WriteAsync("2026/10/b.jpg", [0xFF, 0xD8, 0xFF, 9]);
        // ERP 24: gói chỉ mang tệp có dòng trong bản chụp CSDL, và dòng mang mã băm thật của tệp.
        foreach (var (p, d) in new[] { ("2026/10/a.jpg", photo), ("2026/10/b.jpg", new byte[] { 0xFF, 0xD8, 0xFF, 9 }) })
            s.Db.Add(new Hak.Domain.Attachments.FileAttachment { Id = Ids.New(), CompanyId = h.CompanyId, EntityType = "asset_repair", EntityId = Ids.New(), FileName = "x.jpg", ContentType = "image/jpeg",
                SizeBytes = d.Length, Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(d)), StoragePath = p, UploadedAt = h.Clock.UtcNow, UploadedBy = h.AdminId });
        await s.Db.SaveChangesAsync();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, new BackupOptions { Directory = dir, Iterations = 1_000 }, store);

        var backup = await svc.CreateAsync(h.AdminId, Pass);
        var restored = await svc.VerifyAsync(h.AdminId, backup.FileName, Pass, restore: true);
        using var restoredDb = h.OpenRestored(restored);
        Assert.True(restored.IsValid);
        Assert.True(restored.RecoveryReady);
        Assert.Equal(2, restored.AttachmentCount);
        Assert.NotNull(restored.RestoredAttachmentsPath);
        Assert.Equal(photo, await File.ReadAllBytesAsync(Path.Combine(restored.RestoredAttachmentsPath!, "2026", "10", "a.jpg")));
        SqliteConnection.ClearAllPools();

        // V13 10.4: gói giải ra quá giới hạn thì dừng trước khi ghi, chỉ dọn tệp tạm của lần đó; bản sao lưu và dữ liệu đang chạy còn nguyên.
        var before = Directory.EnumerateFileSystemEntries(dir).Order().ToList();
        var small = new BackupService(s.Db, s.Audit, h.Clock, new BackupOptions { Directory = dir, Iterations = 1_000, MaxUnpackedBytes = 1_000 }, store);
        Assert.Equal(ErrorCodes.BackupInvalid, await CodeOf(() => small.VerifyAsync(h.AdminId, backup.FileName, Pass, restore: true)));
        Assert.Equal(before, Directory.EnumerateFileSystemEntries(dir).Order().ToList());
        Assert.True((await svc.VerifyAsync(h.AdminId, backup.FileName, Pass)).IsValid);

        if (h.IsPostgres) return;   // định dạng cũ chỉ có ở SQLite
        // Legacy backup (plain SQLite file inside the envelope) is still verifiable.
        var legacyDb = Path.Combine(dir, "legacy.db");
        await using (var src = new SqliteConnection(s.Db.Database.GetConnectionString()))
        await using (var dst = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = legacyDb, Pooling = false }.ToString()))
        {
            await src.OpenAsync(); await dst.OpenAsync(); src.BackupDatabase(dst);
        }
        SqliteConnection.ClearAllPools();
        await using (var input = File.OpenRead(legacyDb))
        await using (var output = File.Create(Path.Combine(dir, "hak-backup-legacy.hakbk")))
            BackupFile.Encrypt(input, output, Pass, "SQLite", "", h.Clock.UtcNow, 1_000);
        var legacy = await svc.VerifyAsync(h.AdminId, "hak-backup-legacy.hakbk", Pass);
        Assert.True(legacy.IsValid);
        Assert.Equal(0, legacy.AttachmentCount);
        // Gói chỉ có CSDL mà sổ có tệp: cứu được CSDL, hồ sơ chưa đủ (ERP 24).
        Assert.True(legacy.DatabaseValid);
        Assert.Equal(AttachmentStatuses.Incomplete, legacy.AttachmentStatus);
        Assert.Contains(legacy.Issues, i => i.Kind == BackupIssueKinds.OldFormat);
    }

    [Fact]
    public async Task BackupMadeByAnOlderVersion_IsUpgradedInTheCopy_AndCanBeRestored()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var dir = Path.Combine(TestHost.Root, $"backups-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        // Cơ sở dữ liệu ở lược đồ cũ, trước khi có bảng neo nhật ký (audit_chain_anchors).
        var dbFile = Path.Combine(dir, "old.bin");
        using (var pg = h.IsPostgres ? ScratchPostgresDatabase.Create() : null)
        {
            await using (var old = new HakDbContext(pg is null ? HakDb.SqliteOptions(dbFile) : HakDb.PostgresOptions(pg.ConnectionString)))
            {
                var names = old.Database.GetMigrations().ToList();
                var before = names[names.FindIndex(n => n.EndsWith("Phase16SecurityHardening", StringComparison.Ordinal)) - 1];
                await Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(old).MigrateAsync(before);
                await new Hak.Application.Audit.AuditService(old, h.Clock).AppendAsync(Guid.Empty, null, "ban.cu", "test", "1", userIdOverride: h.AdminId);
                await old.SaveChangesAsync();
            }
            SqliteConnection.ClearAllPools();
            if (pg is not null) await new PostgresBackupTools(pg.ConnectionString, null).DumpAsync(dbFile);
        }
        using var package = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(package, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            var bytes = await File.ReadAllBytesAsync(dbFile);
            await using (var e = zip.CreateEntry(h.IsPostgres ? "hak.dump" : "hak.db").Open()) await e.WriteAsync(bytes);
            await using (var e = zip.CreateEntry("manifest.json").Open())
                await System.Text.Json.JsonSerializer.SerializeAsync(e, new BackupManifest(1, h.Clock.UtcNow, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), []));
        }
        package.Position = 0;
        await using (var output = File.Create(Path.Combine(dir, "hak-backup-cu.hakbk")))
            BackupFile.Encrypt(package, output, Pass, "cu", "", h.Clock.UtcNow, 1_000);

        // Bản chạy thật luôn có khóa chủ: chuỗi nhật ký cũ chưa có mốc neo phải được neo trên bản chép, không bị coi là đã bị sửa.
        var keyed = new Hak.Application.Audit.AuditService(s.Db, h.Clock, new Hak.Application.Security.MasterKey(new byte[32]));
        var svc = new BackupService(s.Db, keyed, h.Clock, new BackupOptions { Directory = dir, Iterations = 1_000 });
        var restored = await svc.VerifyAsync(h.AdminId, "hak-backup-cu.hakbk", Pass, restore: true);
        using var copy = h.OpenRestored(restored);
        Assert.True(restored.IsValid);
        Assert.Empty(await copy.Db.Database.GetPendingMigrationsAsync());
    }
}
