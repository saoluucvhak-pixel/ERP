using System.Security.Cryptography;
using Hak.Api;
using Hak.Application.Attachments;
using Hak.Application.Backup;
using Hak.Domain.Attachments;
using Hak.Domain.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP 24, PR 3: cảnh báo quá hạn theo bản đã kiểm tra đầy đủ, phục hồi từng bước (kiểm trước, lấy gói ngoài, tiếp tục, quay lui).</summary>
public sealed class BackupRecoveryTests : IDisposable
{
    private const string Pass = "Mat-khau-sao-luu-2026";
    private readonly string root = Path.Combine(TestHost.Root, $"bkrec-{Guid.NewGuid():N}");
    private string Dir => Path.Combine(root, "backups");
    private BackupOptions Options => new() { Directory = Dir, Iterations = 1_000 };

    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(root, true); } catch (DirectoryNotFoundException) { } }

    [Fact]
    public async Task FullScheduledBackupOlderThan48Hours_PlusAFreshHeaderOnlyManualBackup_StillWarns()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options);
        var now = h.Clock.UtcNow;
        h.Clock.UtcNow = now.AddHours(-60);
        var scheduled = await svc.CreateScheduledAsync(h.AdminId, Pass);
        var check = await svc.VerifyScheduledAsync(h.AdminId, scheduled.FileName, Pass);
        Assert.True(check.RecoveryReady);
        h.Clock.UtcNow = now;
        var manual = await svc.CreateAsync(h.AdminId, Pass, "Bản tay vừa tạo, chưa kiểm tra");
        var auto = new AutoBackupStatus { Enabled = true, Time = "22:00", KeepDays = 30 };
        var list = await svc.ListAsync(h.AdminId);
        var health = BackupHealth.Compute(list, auto, now);
        Assert.Equal(manual.FileName, health.LatestFile);                 // bản tạo gần nhất
        Assert.Equal(scheduled.FileName, health.LastFullFile);           // bản kiểm tra đầy đủ gần nhất: khác mốc
        Assert.True(health.Stale);
        Assert.Contains("48 giờ", health.StaleReason);
        Assert.Equal("Warn", health.State(auto));
        Assert.Contains("48 giờ", health.Problem(auto));
        // Tắt sao lưu tự động cũng không giấu cảnh báo quá hạn.
        Assert.Equal("Warn", health.State(new AutoBackupStatus { Enabled = false }));
        // Kiểm tra bản tay đạt thì hết quá hạn; các mốc vẫn tách riêng.
        await svc.VerifyAsync(h.AdminId, manual.FileName, Pass);
        var after = BackupHealth.Compute(await svc.ListAsync(h.AdminId), auto, now);
        Assert.False(after.Stale);
        Assert.Equal(manual.FileName, after.LastFullFile);
        Assert.Null(after.LastDrillUtc);
    }

    [Fact]
    public async Task RestoreWhereTheImagesCannotBeMoved_IsRecordedAsPartial_ThenResumed_OrRolledBack()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var store = new AttachmentStore(Path.Combine(root, "att"));
        byte[] photo = [0xFF, 0xD8, 0xFF, 1];
        await store.WriteAsync("2026/10/a.jpg", photo);
        s.Db.Add(new FileAttachment { Id = Ids.New(), CompanyId = h.CompanyId, EntityType = "asset_repair", EntityId = Ids.New(), FileName = "a.jpg", ContentType = "image/jpeg",
            SizeBytes = photo.Length, Sha256 = Convert.ToHexString(SHA256.HashData(photo)), StoragePath = "2026/10/a.jpg", UploadedAt = h.Clock.UtcNow, UploadedBy = h.AdminId });
        await s.Db.SaveChangesAsync();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options, store);
        var b = await svc.CreateAsync(h.AdminId, Pass);
        string? blocker = null;
        svc.MoveForTest = (_, target) => { blocker = target; File.WriteAllText(target, "ổ đích lỗi"); };   // đích đã bị chiếm: không chuyển được
        var r = await svc.VerifyAsync(h.AdminId, b.FileName, Pass, restore: true);
        svc.MoveForTest = null;
        using (var copy = h.OpenRestored(r))
        {
            Assert.Equal("partial", r.RestoreState);
            Assert.Null(r.RestoredAttachmentsPath);
            Assert.NotNull(r.PendingAttachmentsPath);
            Assert.True(File.Exists(Path.Combine(r.PendingAttachmentsPath!, "2026", "10", "a.jpg")));
            Assert.Equal(1, await copy.Db.FileAttachments.CountAsync());
            Assert.Null(svc.Catalog.Get(b.FileName)!.LastDrill);   // dở dang: chưa tính là diễn tập thành công
            Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<DomainException>(() => svc.ResumeRestoreAsync(h.AdminId, b.FileName))).Code);   // đích vẫn lỗi
            File.Delete(blocker!);
            var done = await svc.ResumeRestoreAsync(h.AdminId, b.FileName);
            Assert.Equal("complete", done.State);
            Assert.Equal(photo, await File.ReadAllBytesAsync(Path.Combine(done.AttachmentsTarget!, "2026", "10", "a.jpg")));
            Assert.NotNull(svc.Catalog.Get(b.FileName)!.LastDrill);
            Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => svc.RollbackRestoreAsync(h.ApproverId, b.FileName))).Code);
        }
        if (h.IsPostgres) return;   // cơ sở dữ liệu phục hồi đã được bản thử dọn
        var back = await svc.RollbackRestoreAsync(h.AdminId, b.FileName);
        Assert.Equal("rolledback", back.State);
        Assert.False(File.Exists(r.RestoredPath));
        Assert.False(Directory.Exists(back.AttachmentsTarget));
        Assert.True(File.Exists(Path.Combine(Dir, b.FileName)));
        Assert.True(File.Exists(Path.Combine(store.Root, "2026", "10", "a.jpg")));   // kho ảnh đang chạy không bị đụng
        Assert.Contains("backup.restore_rollback", await s.Db.AuditLogs.Select(a => a.Action).ToListAsync());
    }

    [Fact]
    public async Task PackageFromTheOutsideCopy_IsCheckedBeforeRestore_AndBroughtInWithoutOverwriting()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var outside = Path.Combine(root, "usb");
        var origin = new BackupService(s.Db, s.Audit, h.Clock, new BackupOptions { Directory = outside, Iterations = 1_000 });
        var b = await origin.CreateAsync(h.AdminId, Pass, "Bản trên USB");
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options);
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => svc.ListExternalAsync(h.ApproverId, outside))).Code);
        Assert.Equal(b.FileName, Assert.Single(await svc.ListExternalAsync(h.AdminId, outside)).FileName);
        var imported = await svc.ImportAsync(h.AdminId, outside, b.FileName);
        Assert.Equal(b.BackupId, imported.BackupId);
        Assert.Equal(outside, svc.Catalog.Get(b.FileName)!.ImportedFrom);
        await svc.ImportAsync(h.AdminId, outside, b.FileName);   // lấy lại cùng tệp: không lỗi, không chép đè
        var pre = await svc.RestoreCheckAsync(h.AdminId, b.FileName, masterKeyConfigured: false);
        Assert.True(pre.ProviderOk);
        Assert.Equal(h.IsPostgres ? "PostgreSQL" : "SQLite", pre.PackageProvider);
        Assert.False(pre.MasterKeyConfigured);
        Assert.Contains(pre.Problems, p => p.Contains("khóa chủ"));
        Assert.Contains(pre.Problems, p => p.Contains("chưa được kiểm tra"));
        Assert.True(pre.NeededBytes > 0);
        Assert.True((await svc.VerifyAsync(h.AdminId, b.FileName, Pass)).RecoveryReady);
        Assert.True((await svc.RestoreCheckAsync(h.AdminId, b.FileName, true)).LastVerifyRecoveryReady);
        // Bản ngoài cùng tên nhưng khác nội dung: không ghi đè bản đang có.
        var other = Path.Combine(root, "usb2"); Directory.CreateDirectory(other);
        File.WriteAllBytes(Path.Combine(other, b.FileName), File.ReadAllBytes(Path.Combine(outside, b.FileName))[..^1]);
        Assert.Equal(ErrorCodes.DuplicateCode, (await Assert.ThrowsAsync<DomainException>(() => svc.ImportAsync(h.AdminId, other, b.FileName))).Code);
        Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<DomainException>(() => svc.ImportAsync(h.AdminId, outside, "../x.hakbk"))).Code);
    }

    [Fact]
    public void Paths_AreShownWithTheUserNameHidden()
    {
        Assert.Equal(@"C:\Users\…\AppData\Local\HAK\attachments", BackupEndpoints.Mask(@"C:\Users\nguyenvana\AppData\Local\HAK\attachments"));
        Assert.Equal("/home/…/hak/data", BackupEndpoints.Mask("/home/ketoan/hak/data"));
        Assert.Equal(@"D:\HAK\attachments", BackupEndpoints.Mask(@"D:\HAK\attachments"));
    }
}
