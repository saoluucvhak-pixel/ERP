using Hak.Application.Attachments;
using Hak.Application.Backup;
using Hak.Application.Common;
using Hak.Domain.Attachments;
using Hak.Domain.Common;
using Hak.Domain.Tax;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Hak.Integration.Tests;

/// <summary>Tệp đính kèm và dòng trong CSDL không lệch nhau khi phần mềm tắt hoặc lỗi giữa chừng; dọn tệp mồ côi không làm mất chứng cứ.</summary>
public class AttachmentStorageTests
{
    private static readonly byte[] Photo = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8];

    private sealed record Ctx(TestHost H, Scope S, string Root, Guid Dossier) : IDisposable
    {
        public AttachmentStore Store { get; } = new(Root);
        public AttachmentService Files => new(S.Db, Store, S.Audit, H.Clock);
        public Task<FileAttachment> AddAsync(Guid? id = null, byte[]? data = null) => Files.AddAsync(H.Admin, "tax_dossier", Dossier, "a.jpg", data ?? Photo, null, id);
        public string[] OnDisk() => Directory.Exists(Root) ? Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray() : [];
        public void Dispose() { S.Dispose(); H.Dispose(); if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }

    private static async Task<Ctx> SetupAsync()
    {
        var h = await TestHost.CreateAsync();
        var s = h.NewScope();
        var now = h.Clock.UtcNow;
        var dossier = new TaxDossier { Id = Ids.New(), CompanyId = h.CompanyId, TaxType = "GTGT", FormKey = "x", FormCode = "x", FormHash = "x", PeriodFrom = new(2026, 1, 1), PeriodTo = new(2026, 1, 31), UnitScope = "",
            Attempt = 1, CreatedAt = now, CreatedBy = h.PreparerId, PreparedAt = now, PreparedBy = h.PreparerId };
        s.Db.TaxDossiers.Add(dossier);
        await s.Db.SaveChangesAsync();
        return new Ctx(h, s, Path.Combine(TestHost.Root, "att-" + Guid.NewGuid().ToString("N")), dossier.Id);
    }

    private static void Age(string path) => File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-3));

    [Fact]
    public async Task SavedFile_IsAtItsFinalPlaceOnly()
    {
        using var k = await SetupAsync();
        var a = await k.AddAsync();
        Assert.Equal([a.StoragePath.Replace('\\', '/')], k.OnDisk());
        Assert.Equal(Photo, (await k.Files.ReadAsync(k.H.Auditor, a.Id)).Data);
    }

    [Fact]
    public async Task FailedTransaction_LeavesNothingAtAFinalPlace()
    {
        using var k = await SetupAsync();
        await Assert.ThrowsAsync<DomainException>(() => k.Files.AddAsync(k.H.Admin, "tax_dossier", Guid.NewGuid(), "a.jpg", Photo, null));
        Assert.Empty(k.OnDisk());
        // Giao dịch ngoài hủy sau khi dịch vụ đã trả kết quả: chưa có tệp nào được xác nhận.
        await Assert.ThrowsAsync<InvalidOperationException>(() => k.S.Db.InTransactionAsync(async () => { await k.AddAsync(); throw new InvalidOperationException("hủy"); }));
        Assert.All(k.OnDisk(), f => Assert.StartsWith(AttachmentStore.StagingFolder + "/", f));
    }

    [Fact]
    public async Task PowerLossAfterCommit_IsHealedOnReadAndByTheSweep()
    {
        using var k = await SetupAsync();
        FileAttachment a = null!, b = null!;
        // Giao dịch ngoài commit sau khi AddAsync trả về = tình huống máy tắt ngay sau commit, trước khi chuyển tệp.
        await k.S.Db.InTransactionAsync(async () => { a = await k.AddAsync(); b = await k.AddAsync(data: [.. Photo, 9]); });
        Assert.Equal(2, k.OnDisk().Count(f => f.StartsWith(AttachmentStore.StagingFolder)));
        Assert.Equal(Photo, (await k.Files.ReadAsync(k.H.Auditor, a.Id)).Data);
        Assert.Contains(a.StoragePath.Replace('\\', '/'), k.OnDisk());

        var r = await new AttachmentCleanup(k.S.Db, k.Store).RunAsync(TimeSpan.FromHours(24));
        Assert.Equal((1, 0, 0), (r.Completed, r.Deleted, r.Quarantined));
        Assert.Equal(new[] { a, b }.Select(x => x.StoragePath.Replace('\\', '/')).Order(StringComparer.Ordinal), k.OnDisk());
    }

    [Fact]
    public async Task Sweep_DeletesOldUncommittedFiles_QuarantinesUnknownOnes_AndTouchesNothingElse()
    {
        using var k = await SetupAsync();
        var a = await k.AddAsync();
        Age(Path.Combine(k.Root, a.StoragePath));
        var folder = Path.GetDirectoryName(a.StoragePath)!;
        string Put(string relative, bool old) { var p = Path.Combine(k.Root, relative); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllBytes(p, Photo); if (old) Age(p); return p; }
        var (oldStage, newStage) = (Put($"{AttachmentStore.StagingFolder}/{Guid.NewGuid():N}-AB.jpg", true), Put($"{AttachmentStore.StagingFolder}/{Guid.NewGuid():N}-CD.jpg", false));
        var orphan = Guid.NewGuid();
        var (oldOrphan, newOrphan) = (Put(Path.Combine(folder, $"{orphan:N}.jpg"), true), Put(Path.Combine(folder, $"{Guid.NewGuid():N}.jpg"), false));
        var note = Put("ghi-chu-cua-toi.txt", true);   // không phải tên do phần mềm đặt

        var r = await new AttachmentCleanup(k.S.Db, k.Store).RunAsync(TimeSpan.FromHours(24));
        Assert.Equal((0, 1, 1), (r.Completed, r.Deleted, r.Quarantined));
        Assert.False(File.Exists(oldStage));
        Assert.False(File.Exists(oldOrphan));
        Assert.True(File.Exists(Path.Combine(k.Root, AttachmentStore.OrphanFolder, folder, $"{orphan:N}.jpg")));
        Assert.All(new[] { newStage, newOrphan, note, Path.Combine(k.Root, a.StoragePath) }, p => Assert.True(File.Exists(p), p));
        Assert.Equal((0, 0, 0), await new AttachmentCleanup(k.S.Db, k.Store).RunAsync(TimeSpan.FromHours(24)) is var x ? (x.Completed, x.Deleted, x.Quarantined) : default);
    }

    [Fact]
    public async Task QuarantinedFile_ComesBackWhenItsRowIsPresentAgain()
    {
        // Mở nhầm CSDL cũ rồi dọn: tệp bị cách ly. Khi mở lại CSDL đúng, tệp vẫn đọc được.
        using var k = await SetupAsync();
        var a = await k.AddAsync();
        var moved = Path.Combine(k.Root, AttachmentStore.OrphanFolder, a.StoragePath);
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        File.Move(Path.Combine(k.Root, a.StoragePath), moved);
        Assert.Equal(Photo, (await k.Files.ReadAsync(k.H.Auditor, a.Id)).Data);
    }

    [Fact]
    public async Task Resend_AfterPowerLoss_FinishesTheSameFile()
    {
        using var k = await SetupAsync();
        var id = Guid.NewGuid();
        await k.S.Db.InTransactionAsync(() => k.AddAsync(id));
        var again = await k.AddAsync(id);
        Assert.Equal(id, again.Id);
        Assert.Equal([again.StoragePath.Replace('\\', '/')], k.OnDisk());
        Assert.Equal(1, await k.S.Db.FileAttachments.CountAsync());
    }

    [Fact]
    public async Task Backup_ContainsCommittedFilesOnly()
    {
        using var k = await SetupAsync();
        await k.S.Db.InTransactionAsync(() => k.AddAsync());
        await k.Store.WriteAsync($"{AttachmentStore.StagingFolder}/{Guid.NewGuid():N}-AB.jpg", Photo);
        var svc = new BackupService(k.S.Db, k.S.Audit, k.H.Clock, new BackupOptions { Directory = Path.Combine(TestHost.Root, $"backups-{Guid.NewGuid():N}"), Iterations = 1_000 }, k.Store);
        var file = await svc.CreateAsync(k.H.AdminId, "Mat-khau-sao-luu-1");
        var v = await svc.VerifyAsync(k.H.AdminId, file.FileName, "Mat-khau-sao-luu-1");
        Assert.True(v.IsValid);
        Assert.Equal(1, v.AttachmentCount);
    }
}
