using System.Security.Cryptography;
using Hak.Api;
using Hak.Application.Attachments;
using Hak.Application.Backup;
using Hak.Application.Security;
using Hak.Domain.Attachments;
using Hak.Domain.Common;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hak.Integration.Tests;

/// <summary>ERP 24, PR 2: vòng đời bản sao lưu (nguồn do hệ thống ghi, ghim, giữ bản đủ), nơi lưu và vùng tạm.</summary>
public sealed class BackupLifecycleTests : IDisposable
{
    private const string Pass = "Mat-khau-tu-dong-2026";
    private readonly string root = Path.Combine(TestHost.Root, $"bklife-{Guid.NewGuid():N}");
    private readonly MasterKey key = new(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
    private string Dir => Path.Combine(root, "backups");
    private string Copy => Path.Combine(root, "copy");
    private string SettingsFile => Path.Combine(root, "auto-backup.json");
    private BackupOptions Options => new() { Directory = Dir, Iterations = 1_000 };

    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(root, true); } catch (DirectoryNotFoundException) { } }

    private AutoBackupWorker Worker(TestHost h, Scope s, AutoBackupStatus st, AttachmentStore? store = null, string? settingsFile = null)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => new BackupService(s.Db, s.Audit, h.Clock, Options, store));
        return new AutoBackupWorker(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder().Build(), Options, st, h.Clock, NullLogger<AutoBackupWorker>.Instance, new AutoBackupStore(settingsFile ?? SettingsFile, key));
    }

    private static void AgeAll(string dir) { foreach (var f in Directory.GetFiles(dir, "*.hakbk")) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-40)); }

    [Fact]
    public async Task ManualBackup_NotedLikeTheSchedule_SurvivesNineRounds()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var manual = await new BackupService(s.Db, s.Audit, h.Clock, Options).CreateAsync(h.AdminId, Pass, BackupService.AutoNote);
        var st = new AutoBackupStatus(); var w = Worker(h, s, st);
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 1, null, Pass));
        for (var i = 0; i < 9; i++)
        {
            h.Clock.UtcNow = h.Clock.UtcNow.AddDays(1);
            await w.RunOnceAsync(force: true);
            Assert.Null(st.LastError);
            AgeAll(Dir);
        }
        var left = Directory.GetFiles(Dir, "*.hakbk").Select(Path.GetFileName).ToList();
        Assert.Contains(manual.FileName, left);
        Assert.Equal(8, left.Count);
    }

    [Fact]
    public async Task SevenIncompleteBackupsInARow_DoNotPushOutTheLastFullOne()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var store = new AttachmentStore(Path.Combine(root, "att"));
        byte[] photo = [0xFF, 0xD8, 0xFF, 1];
        await store.WriteAsync("2026/10/a.jpg", photo);
        s.Db.Add(new FileAttachment { Id = Ids.New(), CompanyId = h.CompanyId, EntityType = "asset_repair", EntityId = Ids.New(), FileName = "a.jpg", ContentType = "image/jpeg",
            SizeBytes = photo.Length, Sha256 = Convert.ToHexString(SHA256.HashData(photo)), StoragePath = "2026/10/a.jpg", UploadedAt = h.Clock.UtcNow, UploadedBy = h.AdminId });
        await s.Db.SaveChangesAsync();
        var st = new AutoBackupStatus(); var w = Worker(h, s, st, store);
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 1, null, Pass));
        await w.RunOnceAsync(force: true);
        Assert.Null(st.LastWarning);
        var full = st.LastFile!;
        File.Delete(Path.Combine(store.Root, "2026", "10", "a.jpg"));   // từ nay ảnh mất: mọi bản sau đều thiếu
        for (var i = 0; i < 9; i++)
        {
            h.Clock.UtcNow = h.Clock.UtcNow.AddDays(1);
            await w.RunOnceAsync(force: true);
            Assert.Null(st.LastError);
            Assert.NotNull(st.LastWarning);
            AgeAll(Dir);
        }
        Assert.Contains(full, Directory.GetFiles(Dir, "*.hakbk").Select(Path.GetFileName));
    }

    [Fact]
    public async Task PinnedAndUnknownOriginBackups_AreKept_AndThePreviewSaysWhy()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options);
        var st = new AutoBackupStatus(); var w = Worker(h, s, st);
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 1, null, Pass));
        await w.RunOnceAsync(force: true);
        var pinned = st.LastFile!;
        Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<DomainException>(() => svc.PinAsync(h.AdminId, pinned, true, " "))).Code);
        await svc.PinAsync(h.AdminId, pinned, true, "Trước khóa sổ năm 2026");
        // Bản do phiên bản cũ tạo: ghi chú lịch nhưng không có nguồn do hệ thống ghi.
        var legacy = Path.Combine(Dir, "hak-backup-20250101-000000.hakbk");
        await using (var input = new MemoryStream([1, 2, 3]))
        await using (var output = File.Create(legacy))
            BackupFile.Encrypt(input, output, Pass, "SQLite", BackupService.AutoNote, h.Clock.UtcNow.AddDays(-400), 1_000);
        for (var i = 0; i < 9; i++) { h.Clock.UtcNow = h.Clock.UtcNow.AddDays(1); await w.RunOnceAsync(force: true); Assert.Null(st.LastError); }
        var left = Directory.GetFiles(Dir, "*.hakbk").Select(Path.GetFileName).ToList();
        Assert.Contains(pinned, left);
        Assert.Contains(Path.GetFileName(legacy), left);
        Assert.Equal(9, left.Count);   // 7 bản lịch mới nhất + bản ghim + bản không rõ nguồn
        Assert.Contains("backup.prune", s.Db.AuditLogs.Select(a => a.Action).ToList());
        var plan = await svc.PrunePreviewAsync(h.AdminId, 1, null, []);
        Assert.Contains(plan, d => d.FileName == pinned && !d.Delete && d.Reason.Contains("ghim"));
        Assert.Contains(plan, d => d.FileName == Path.GetFileName(legacy) && !d.Delete && d.Origin is null);
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => svc.PrunePreviewAsync(h.ApproverId, 1, null, []))).Code);
    }

    [Fact]
    public async Task CopyFolder_SharedWithAnotherMachine_OnlyOurOwnOldBackupsArePruned()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var st = new AutoBackupStatus(); var w = Worker(h, s, st);
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 1, Copy, Pass));
        await w.RunOnceAsync(force: true);
        // Một máy khác chép bản lịch của nó vào cùng nơi chép.
        var otherDir = Path.Combine(root, "other");
        var other = new BackupService(s.Db, s.Audit, h.Clock, new BackupOptions { Directory = otherDir, Iterations = 1_000 });
        var theirs = await other.CreateScheduledAsync(h.AdminId, Pass, Guid.NewGuid().ToString("N"));
        File.Copy(Path.Combine(otherDir, theirs.FileName), Path.Combine(Copy, theirs.FileName));
        for (var i = 0; i < 9; i++) { h.Clock.UtcNow = h.Clock.UtcNow.AddDays(1); await w.RunOnceAsync(force: true); Assert.Null(st.LastError); Assert.True(st.LastCopyOk); }
        var inCopy = Directory.GetFiles(Copy, "*.hakbk").Select(Path.GetFileName).ToList();
        Assert.Contains(theirs.FileName, inCopy);
        Assert.Equal(8, inCopy.Count);
    }

    [Fact]
    public async Task CopyTarget_SwappedForAnotherDrive_IsRefused_UntilTheSettingsAreSavedAgain()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var st = new AutoBackupStatus(); var w = Worker(h, s, st);
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 30, Copy, Pass));
        await w.RunOnceAsync(force: true);
        Assert.True(st.LastCopyOk);
        var before = Directory.GetFiles(Copy, "*.hakbk").Select(Path.GetFileName).ToList();
        Directory.Delete(Copy, true); Directory.CreateDirectory(Copy);   // ổ khác gắn cùng chữ ổ, thư mục trống
        h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(1);
        await w.RunOnceAsync(force: true);
        Assert.False(st.LastCopyOk);
        Assert.Contains("tệp đánh dấu", st.LastError);
        Assert.Empty(Directory.GetFiles(Copy, "*.hakbk"));
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 30, Copy, null));   // quản trị xác nhận nơi chép mới
        h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(1);
        await w.RunOnceAsync();
        Assert.True(st.LastCopyOk);
        Assert.NotEmpty(before);
    }

    [Fact]
    public async Task MissingDrive_IsReported_AndNothingIsCreatedElsewhere()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var st = new AutoBackupStatus(); var w = Worker(h, s, st);
        var usb = Path.Combine(root, "usb");
        var target = Path.Combine(usb, "SaoLuuHAK");
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 30, target, Pass));
        Directory.Delete(usb, true);   // rút ổ
        await w.RunOnceAsync();
        Assert.False(st.LastCopyOk);
        Assert.Contains("ổ ngoài", st.LastError);
        Assert.False(Directory.Exists(usb));
        Assert.Single(Directory.GetFiles(Dir, "*.hakbk"));   // bản chờ chép vẫn giữ
    }

    [Fact]
    public async Task CopyFolder_InsideTheBackupFolder_IsRejected()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var w = Worker(h, s, new AutoBackupStatus());
        foreach (var bad in new[] { Path.Combine(Dir, "con"), root })
            Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<DomainException>(() => w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 30, bad, Pass)))).Code);
    }

    [Fact]
    public async Task AbandonedTemporaryFolders_AreCleaned_OnlyWhenTheirJobIsGone_AndRestoredCopiesAreLeftAlone()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options);
        Directory.CreateDirectory(Dir);
        string Folder(string name) { var p = Path.Combine(Dir, name); Directory.CreateDirectory(p); File.WriteAllBytes(Path.Combine(p, "x.jpg"), [1]); Directory.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddDays(-3)); return p; }
        var dead = Folder($".verify-files-{Guid.NewGuid():N}");
        using var alive = BackupService.JobLease.Acquire(Dir);
        var running = Folder($".verify-files-{alive.Id}");
        var restored = Folder("restored-20260101-000000-hak-backup-x-attachments");
        var note = Path.Combine(Dir, ".ghi-chu-cua-toi.txt"); File.WriteAllText(note, "x"); File.SetLastWriteTimeUtc(note, DateTime.UtcNow.AddDays(-3));
        var report = await svc.StorageAsync(h.AdminId);
        Assert.Equal((2, 1), (report.TemporaryItems, report.RestoredItems));
        await svc.CreateAsync(h.AdminId, Pass);
        Assert.False(Directory.Exists(dead));
        Assert.True(Directory.Exists(running));
        Assert.True(Directory.Exists(restored));
        Assert.True(File.Exists(note));
    }

    [Fact]
    public async Task TwoBackupsInTheSameSecond_GetTheirOwnNames_AndNeitherDeletesTheOther()
    {
        using var h = await TestHost.CreateAsync();
        using var s1 = h.NewScope();
        using var s2 = h.NewScope();
        var a = new BackupService(s1.Db, s1.Audit, h.Clock, Options);
        var b = new BackupService(s2.Db, s2.Audit, h.Clock, Options);
        var both = await Task.WhenAll(a.CreateAsync(h.AdminId, Pass), b.CreateAsync(h.AdminId, Pass));
        Assert.NotEqual(both[0].FileName, both[1].FileName);
        foreach (var x in both) Assert.True((await a.VerifyAsync(h.AdminId, x.FileName, Pass)).IsValid);
        Assert.Equal(2, Directory.GetFiles(Dir, "*.hakbk").Length);
        Assert.DoesNotContain(Directory.GetFiles(Dir, ".*").Select(Path.GetFileName), n => n != ".hak-create.lock");
    }
}
