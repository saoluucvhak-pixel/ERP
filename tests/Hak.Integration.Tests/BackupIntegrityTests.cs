using System.IO.Compression;
using System.Security.Cryptography;
using Hak.Application.Attachments;
using Hak.Application.Backup;
using Hak.Data;
using Hak.Domain.Attachments;
using Hak.Domain.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP 24, PR 1: gói sao lưu chỉ mang tệp thuộc bản chụp CSDL và đối chiếu ba phía (dòng CSDL, manifest, byte thật) khi đóng gói và khi kiểm tra.</summary>
public sealed class BackupIntegrityTests : IDisposable
{
    private const string Pass = "Mat-khau-sao-luu-2026";
    private readonly string root = Path.Combine(TestHost.Root, $"bkint-{Guid.NewGuid():N}");
    private string Dir => Path.Combine(root, "backups");
    private BackupOptions Options => new() { Directory = Dir, Iterations = 1_000 };
    private static readonly byte[] Original = [0xFF, 0xD8, 0xFF, 1, 2, 3];

    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(root, true); } catch (DirectoryNotFoundException) { } }

    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    private static FileAttachment Row(TestHost h, string path, byte[] data, Guid? company = null) => new()
    {
        Id = Ids.New(), CompanyId = company ?? h.CompanyId, EntityType = "asset_repair", EntityId = Ids.New(), FileName = "x.jpg", ContentType = "image/jpeg",
        SizeBytes = data.Length, Sha256 = Sha(data), StoragePath = path, UploadedAt = h.Clock.UtcNow, UploadedBy = h.AdminId,
    };

    [Theory]
    [InlineData("good")]
    [InlineData("changed")]
    [InlineData("missing")]
    [InlineData("short")]
    public async Task FileOnDisk_IsCheckedAgainstTheDatabaseRow_WhenPackingAndWhenVerifying(string mode)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var store = new AttachmentStore(Path.Combine(root, "att"));
        const string path = "2026/10/a.jpg";
        // "changed": đổi một byte, cùng độ dài, trước khi sao lưu. "short": sai dung lượng.
        var onDisk = mode switch { "good" => Original, "changed" => [0xFF, 0xD8, 0xFF, 1, 2, 4], "short" => Original[..4], _ => null };
        if (onDisk is not null) await store.WriteAsync(path, onDisk);
        s.Db.Add(Row(h, path, Original));
        await s.Db.SaveChangesAsync();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options, store);

        var created = await svc.CreateAsync(h.AdminId, Pass);
        var v = await svc.VerifyAsync(h.AdminId, created.FileName, Pass);
        Assert.True(v.DatabaseValid);
        if (mode == "good")
        {
            Assert.Equal(AttachmentStatuses.Complete, created.AttachmentStatus);
            Assert.True(v.IsValid);
            Assert.True(v.RecoveryReady);
            Assert.Equal(0, v.IssueCount);
            Assert.Equal((1, 1, 0), (v.Companies.Single().AttachmentsExpected, v.Companies.Single().AttachmentsOk, v.Companies.Single().AttachmentsWithProblems));
            var restored = await svc.VerifyAsync(h.AdminId, created.FileName, Pass, restore: true);
            using var copy = h.OpenRestored(restored);
            Assert.False(restored.RescueOnly);
            Assert.Equal(Original, await File.ReadAllBytesAsync(Path.Combine(restored.RestoredAttachmentsPath!, path)));
            // Kiểm tra qua nghiệp vụ trên bản phục hồi: tệp đọc lại đúng mã băm trong sổ phục hồi.
            var row = await copy.Db.FileAttachments.AsNoTracking().SingleAsync();
            Assert.Equal(row.Sha256, Sha(await File.ReadAllBytesAsync(Path.Combine(restored.RestoredAttachmentsPath!, row.StoragePath))), ignoreCase: true);
            Assert.NotNull(svc.Catalog.Get(created.FileName)!.LastDrill);
            return;
        }
        Assert.Equal(AttachmentStatuses.Incomplete, created.AttachmentStatus);
        Assert.Equal(AttachmentStatuses.Incomplete, v.AttachmentStatus);
        Assert.False(v.RecoveryReady);
        var kind = mode == "missing" ? BackupIssueKinds.Missing : BackupIssueKinds.Mismatch;
        Assert.Contains(v.Issues, i => i.Kind == kind && i.Path == path && i.Company == v.Companies.Single().CompanyCode);
        Assert.Equal((1, 0, 1), (v.Companies.Single().AttachmentsExpected, v.Companies.Single().AttachmentsOk, v.Companies.Single().AttachmentsWithProblems));
        if (mode != "missing") Assert.False(v.IsValid);
        // Không phục hồi như bản đủ; cứu riêng CSDL cần lý do, vào vùng cách ly, và tệp sai không đi theo.
        Assert.Equal(ErrorCodes.BackupInvalid, (await Assert.ThrowsAsync<DomainException>(() => svc.VerifyAsync(h.AdminId, created.FileName, Pass, restore: true))).Code);
        var rescued = await svc.VerifyAsync(h.AdminId, created.FileName, Pass, restore: true, rescueReason: "Cần số liệu sổ để đối chiếu thuế");
        using (var r = h.OpenRestored(rescued))
        {
            Assert.True(rescued.RescueOnly);
            if (!h.IsPostgres) Assert.StartsWith("rescue-", Path.GetFileName(rescued.RestoredPath!));
            Assert.Null(rescued.RestoredAttachmentsPath);
            Assert.Equal(1, await r.Db.FileAttachments.CountAsync());
        }
        Assert.Contains("backup.rescue", await s.Db.AuditLogs.Select(a => a.Action).ToListAsync());
        // Tệp nguồn không bị xóa hay sửa.
        if (onDisk is not null) Assert.Equal(onDisk, await File.ReadAllBytesAsync(Path.Combine(store.Root, path)));
    }

    [Fact]
    public async Task FileWithoutARowInTheSnapshot_IsLeftOutOfThePackage_AndLeftOnDisk()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var store = new AttachmentStore(Path.Combine(root, "att"));
        await store.WriteAsync("2026/10/a.jpg", Original);
        await store.WriteAsync("2026/10/la.jpg", [0xFF, 0xD8, 0xFF, 7]);   // nằm lẫn trong kho, không thuộc sổ
        s.Db.Add(Row(h, "2026/10/a.jpg", Original));
        await s.Db.SaveChangesAsync();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options, store);
        var v = await svc.VerifyAsync(h.AdminId, (await svc.CreateAsync(h.AdminId, Pass)).FileName, Pass);
        Assert.Equal(1, v.AttachmentCount);
        Assert.True(v.RecoveryReady);   // tệp thừa chỉ để biết, không làm hồ sơ thiếu
        Assert.Contains(v.Issues, i => i.Kind == BackupIssueKinds.Extra && i.Path == "2026/10/la.jpg");
        Assert.True(File.Exists(Path.Combine(store.Root, "2026", "10", "la.jpg")));
    }

    [Fact]
    public async Task FilesAddedAfterTheSnapshot_AreNotPacked_AndStagedFilesOfSnapshotRows_AreFinished()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var store = new AttachmentStore(Path.Combine(root, "att"));
        var staged = Row(h, "2026/10/cho.jpg", Original);
        await store.WriteAsync(AttachmentStore.StagedName(staged.Id, staged.Sha256, staged.StoragePath), Original);   // dòng đã commit, tệp còn ở chỗ chờ
        s.Db.Add(staged);
        await s.Db.SaveChangesAsync();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options, store);
        var late = Row(h, "2026/10/sau.jpg", [0xFF, 0xD8, 0xFF, 5]);
        svc.AfterSnapshotForTest = async () =>
        {
            await store.WriteAsync(late.StoragePath, [0xFF, 0xD8, 0xFF, 5]);
            using var other = h.NewScope();
            other.Db.Add(late);
            await other.Db.SaveChangesAsync();
        };
        var created = await svc.CreateAsync(h.AdminId, Pass);
        var v = await svc.VerifyAsync(h.AdminId, created.FileName, Pass);
        Assert.True(v.RecoveryReady);
        Assert.Equal(1, v.AttachmentCount);
        Assert.True(File.Exists(Path.Combine(store.Root, "2026", "10", "cho.jpg")));
        Assert.Contains(v.Issues, i => i.Kind == BackupIssueKinds.Extra && i.Path == "2026/10/sau.jpg");
        Assert.True(File.Exists(Path.Combine(store.Root, "2026", "10", "sau.jpg")));
    }

    [Fact]
    public async Task DuplicatePaths_AndManyCompanies_AreReportedPerCompany()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var second = (await s.Setup.CreateCompanyAsync(h.AdminId, "CT2", "Công ty thứ hai", null, "VND", h.RegimeVersionId)).Id;
        var store = new AttachmentStore(Path.Combine(root, "att"));
        await store.WriteAsync("a/1.jpg", Original);
        await store.WriteAsync("b/2.jpg", Original);
        s.Db.AddRange(Row(h, "a/1.jpg", Original), Row(h, "b/2.jpg", Original, second), Row(h, "b/2.jpg", Original, second), Row(h, "b/3.jpg", Original, second));
        await s.Db.SaveChangesAsync();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options, store);
        var v = await svc.VerifyAsync(h.AdminId, (await svc.CreateAsync(h.AdminId, Pass)).FileName, Pass);
        Assert.Equal(AttachmentStatuses.Incomplete, v.AttachmentStatus);
        var first = v.Companies.Single(c => c.CompanyId == h.CompanyId);
        var two = v.Companies.Single(c => c.CompanyId == second);
        Assert.Equal((1, 1, 0), (first.AttachmentsExpected, first.AttachmentsOk, first.AttachmentsWithProblems));
        Assert.Equal((3, 0, 3), (two.AttachmentsExpected, two.AttachmentsOk, two.AttachmentsWithProblems));
        Assert.Equal(2, v.Issues.Count(i => i.Kind == BackupIssueKinds.Duplicate && i.Company == "CT2"));
        Assert.Contains(v.Issues, i => i.Kind == BackupIssueKinds.Missing && i.Path == "b/3.jpg");
        var (total, page) = await svc.IssuesAsync(h.AdminId, v.FileName, 1, 2);
        Assert.Equal(v.IssueCount, total);
        Assert.Equal(v.Issues.Skip(1).Take(2), page);
    }

    [Fact]
    public async Task OldPackage_WithAFileAlteredBeforeBackup_IsCaughtAgainstTheDatabase()
    {
        // Gói do phiên bản trước ERP 24 tạo: manifest tính theo tệp đã hỏng nên manifest và byte khớp nhau, chỉ dòng CSDL mới phát hiện được.
        using var h = await TestHost.CreateAsync();
        if (h.IsPostgres) return;   // dựng gói cũ thủ công từ tệp SQLite
        using var s = h.NewScope();
        s.Db.Add(Row(h, "2026/10/a.jpg", Original));
        await s.Db.SaveChangesAsync();
        Directory.CreateDirectory(Dir);
        var dbFile = Path.Combine(root, "old.db");
        await using (var src = new SqliteConnection(s.Db.Database.GetConnectionString()))
        await using (var dst = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbFile, Pooling = false }.ToString()))
        { await src.OpenAsync(); await dst.OpenAsync(); src.BackupDatabase(dst); }
        SqliteConnection.ClearAllPools();
        byte[] altered = [0xFF, 0xD8, 0xFF, 1, 2, 4];
        using var package = new MemoryStream();
        using (var zip = new ZipArchive(package, ZipArchiveMode.Create, leaveOpen: true))
        {
            var bytes = await File.ReadAllBytesAsync(dbFile);
            await using (var e = zip.CreateEntry("hak.db").Open()) await e.WriteAsync(bytes);
            await using (var e = zip.CreateEntry("attachments/2026/10/a.jpg").Open()) await e.WriteAsync(altered);
            await using (var e = zip.CreateEntry("manifest.json").Open())
                await System.Text.Json.JsonSerializer.SerializeAsync(e, new BackupManifest(1, h.Clock.UtcNow, Convert.ToHexStringLower(SHA256.HashData(bytes)),
                    [new BackupManifestFile("2026/10/a.jpg", altered.Length, Convert.ToHexStringLower(SHA256.HashData(altered)))]));
        }
        package.Position = 0;
        await using (var output = File.Create(Path.Combine(Dir, "hak-backup-cu.hakbk")))
            BackupFile.Encrypt(package, output, Pass, "SQLite+files", "", h.Clock.UtcNow, 1_000);
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options);
        var v = await svc.VerifyAsync(h.AdminId, "hak-backup-cu.hakbk", Pass);
        Assert.False(v.IsValid);
        Assert.True(v.DatabaseValid);
        Assert.False(v.RecoveryReady);
        Assert.Equal(1, v.ManifestVersion);
        Assert.Contains(v.Issues, i => i.Kind == BackupIssueKinds.Mismatch);
        Assert.Contains(v.Issues, i => i.Kind == BackupIssueKinds.OldFormat);
    }

    [Fact]
    public async Task ReadErrorOnTheAttachmentList_StopsTheBackup_InsteadOfCountingZero()
    {
        using var h = await TestHost.CreateAsync();
        if (h.IsPostgres) return;
        using var s = h.NewScope();
        await s.Db.Database.ExecuteSqlRawAsync("DROP TABLE file_attachments");
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options, new AttachmentStore(Path.Combine(root, "att")));
        var ex = await Assert.ThrowsAsync<DomainException>(() => svc.CreateAsync(h.AdminId, Pass));
        Assert.Equal(ErrorCodes.BackupInvalid, ex.Code);
        Assert.Empty(Directory.GetFiles(Dir, "*.hakbk"));
        Assert.DoesNotContain(Directory.GetFiles(Dir, ".*").Select(Path.GetFileName), n => n != ".hak-create.lock");
    }

    [Fact]
    public async Task VerifyRecord_IsBoundToTheExactFile_AndAChangeIsSeen()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options);
        var b = await svc.CreateAsync(h.AdminId, Pass);
        Assert.Equal("chưa có dấu vết kiểm tra", svc.ProblemSinceVerify(b.FileName, out _));
        await svc.VerifyAsync(h.AdminId, b.FileName, Pass);
        Assert.Null(svc.ProblemSinceVerify(b.FileName, out var rec));
        var path = Path.Combine(Dir, b.FileName);
        Assert.Equal(BackupCatalog.HashFile(path), (rec!.FileSize, rec.FileSha256));
        Assert.Equal("user", rec.Source);
        await File.WriteAllBytesAsync(path, (await File.ReadAllBytesAsync(path))[..^1]);
        Assert.NotNull(svc.ProblemSinceVerify(b.FileName, out _));
        Assert.Null(Assert.Single(await svc.ListAsync(h.AdminId)).LastVerify);   // không hiện là đã kiểm khi tệp đã đổi
    }
}
