using Hak.Api;
using Hak.Application.Attachments;
using Hak.Application.Backup;
using Hak.Application.Security;
using Hak.Domain.Attachments;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hak.Integration.Tests;

/// <summary>Sao lưu tự động bật từ màn Quản trị, chạy bù, chép lại và dọn bản cũ — cùng một bộ test cho SQLite và PostgreSQL.</summary>
public sealed class AutoBackupTests : IDisposable
{
    private const string Pass = "Mat-khau-tu-dong-2026";
    private readonly string root = Path.Combine(TestHost.Root, $"autobk-{Guid.NewGuid():N}");
    private readonly MasterKey key = new(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
    private string Dir => Path.Combine(root, "backups");
    private string Copy => Path.Combine(root, "copy");
    private string SettingsFile => Path.Combine(root, "auto-backup.json");
    private BackupOptions Options => new() { Directory = Dir, Iterations = 1_000 };

    public void Dispose() { try { Directory.Delete(root, true); } catch (DirectoryNotFoundException) { } }

    private static async Task<DomainException> Fails(Func<Task> act) => await Assert.ThrowsAsync<DomainException>(act);

    private AutoBackupWorker Worker(TestHost h, Scope s, AutoBackupStatus st, MasterKey? master = null, BackupOptions? options = null, Dictionary<string, string?>? config = null)
    {
        options ??= Options;
        var services = new ServiceCollection();
        services.AddScoped(_ => new BackupService(s.Db, s.Audit, h.Clock, options));
        return new AutoBackupWorker(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder().AddInMemoryCollection(config ?? []).Build(), options, st, h.Clock, NullLogger<AutoBackupWorker>.Instance,
            new AutoBackupStore(SettingsFile, master ?? key));
    }

    [Fact]
    public async Task EnabledOnScreen_SurvivesRestart_AndNeverStoresThePassphraseInClear()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var st = new AutoBackupStatus(); var w = Worker(h, s, st); w.Configure();
        Assert.False(st.Enabled);
        Assert.Equal(ErrorCodes.Forbidden, (await Fails(() => w.SaveSettingsAsync(h.ApproverId, new(true, "21:30", 45, Copy, Pass)))).Code);
        Assert.False(File.Exists(SettingsFile));

        await w.SaveSettingsAsync(h.AdminId, new(true, "21:30", 45, Copy, Pass));
        Assert.True(st.Enabled);
        Assert.DoesNotContain(Pass, await File.ReadAllTextAsync(SettingsFile));
        Assert.DoesNotContain(Pass, string.Join("|", await s.Db.AuditLogs.Select(a => a.DataJson ?? "").ToListAsync()));
        Assert.Contains("backup.auto_config", await s.Db.AuditLogs.Select(a => a.Action).ToListAsync());

        await w.RunOnceAsync();
        Assert.Null(st.LastError);

        var st2 = new AutoBackupStatus(); Worker(h, s, st2).Configure();   // mở lại phần mềm
        Assert.True(st2.Enabled);
        Assert.Equal(("21:30", 45, Copy), (st2.Time, st2.KeepDays, st2.CopyPath));
        Assert.Equal((st.LastFile, st.LastSuccessUtc, (bool?)true), (st2.LastFile, st2.LastSuccessUtc, st2.LastCopyOk));

        // Để trống mật khẩu khi sửa: giữ mật khẩu đang dùng.
        await w.SaveSettingsAsync(h.AdminId, new(true, "20:00", 45, null, null));
        h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(1);
        await w.RunOnceAsync();
        Assert.Null(st.LastError);
        Assert.True((await new BackupService(s.Db, s.Audit, h.Clock, Options).VerifyAsync(h.AdminId, st.LastFile!, Pass)).IsValid);

        await w.SaveSettingsAsync(h.AdminId, new(false, "20:00", 45, null, null));
        Assert.False(st.Enabled);
        Assert.Null(st.NextRunLocal);
    }

    [Fact]
    public async Task InvalidSettings_AreRejected_AndLeaveTheOldOnes()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var st = new AutoBackupStatus(); var w = Worker(h, s, st);
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 30, null, Pass));
        var blocker = Path.Combine(root, "la-tep"); await File.WriteAllTextAsync(blocker, "x");
        foreach (var bad in new AutoBackupInput[]
                 {
                     new(true, "25:00", 30, null, null), new(true, "22:00", 0, null, null), new(true, "22:00", 30, "tuong-doi", null),
                     new(true, "22:00", 30, Dir, null), new(true, "22:00", 30, Path.Combine(blocker, "con"), null), new(true, "22:00", 30, null, "ngan"),
                 })
            Assert.Equal(ErrorCodes.ValidationFailed, (await Fails(() => w.SaveSettingsAsync(h.AdminId, bad))).Code);
        Assert.Equal(("22:00", 30, (string?)null), (st.Time, st.KeepDays, st.CopyPath));
        Assert.True(st.Enabled);
        // Không có khóa chủ thì không lưu mật khẩu (không ghi dạng rõ).
        File.Delete(SettingsFile);
        await Fails(() => Worker(h, s, new(), MasterKey.None).SaveSettingsAsync(h.AdminId, new(true, "22:00", 30, null, Pass)));
        Assert.False(File.Exists(SettingsFile));
    }

    [Fact]
    public void FirstRun_CatchesUpWhenTheMachineWasOffAtTheScheduledTime()
    {
        var at = new TimeOnly(22, 0);
        var morning = new DateTime(2026, 12, 23, 8, 0, 0);
        Assert.Equal(morning.AddMinutes(2), AutoBackupWorker.FirstRun(morning, at, null));
        Assert.Equal(morning.AddMinutes(2), AutoBackupWorker.FirstRun(morning, at, new DateTime(2026, 12, 21, 22, 1, 0)));   // tối 22 máy tắt
        Assert.Equal(new DateTime(2026, 12, 23, 22, 0, 0), AutoBackupWorker.FirstRun(morning, at, new DateTime(2026, 12, 22, 22, 1, 0)));
        Assert.Equal(new DateTime(2026, 12, 23, 22, 0, 0), AutoBackupWorker.FirstRun(morning, at, new DateTime(2026, 12, 23, 7, 0, 0)));   // đã chạy bù sáng nay
    }

    [Fact]
    public async Task CopyFailure_RetriesOnlyTheCopy_NotAWholeNewBackup()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var st = new AutoBackupStatus(); var w = Worker(h, s, st);
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 30, Copy, Pass));
        Directory.Delete(Copy, true); await File.WriteAllTextAsync(Copy, "USB chưa cắm");
        await w.RunOnceAsync();
        Assert.False(st.LastCopyOk); Assert.NotNull(st.LastError); Assert.NotNull(st.LastSuccessUtc);
        Assert.True(st.NextRunLocal < DateTime.Now.AddMinutes(31));

        File.Delete(Copy); Directory.CreateDirectory(Copy);   // cắm lại ổ: thư mục chép có mặt trở lại
        h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(30);
        await w.RunOnceAsync();
        Assert.Null(st.LastError); Assert.True(st.LastCopyOk);
        var only = Assert.Single(Directory.GetFiles(Dir, "*.hakbk"));
        Assert.Equal(await File.ReadAllBytesAsync(only), await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(Copy, "*.hakbk"))));
    }

    [Fact]
    public async Task Pruning_NeverDeletesBackupsMadeByHand()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var manual = await new BackupService(s.Db, s.Audit, h.Clock, Options).CreateAsync(h.AdminId, Pass, "Trước khi khóa sổ năm");
        var st = new AutoBackupStatus(); var w = Worker(h, s, st);
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 1, null, Pass));
        for (var i = 0; i < 9; i++)
        {
            h.Clock.UtcNow = h.Clock.UtcNow.AddDays(1);
            await w.RunOnceAsync(force: true);
            Assert.Null(st.LastError);
            foreach (var f in Directory.GetFiles(Dir, "*.hakbk")) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-40));
        }
        await w.RunOnceAsync(force: true);   // cùng giây với lần trước: tên mang mã riêng nên vẫn tạo được (ERP 24)
        Assert.Null(st.LastError);
        var left = Directory.GetFiles(Dir, "*.hakbk").Select(Path.GetFileName).ToList();
        Assert.Contains(manual.FileName, left);
        Assert.Equal(8, left.Count);   // 7 bản tự động mới nhất + bản làm tay
    }

    [Fact]
    public async Task UnverifiableBackup_IsReported_AndDoesNotPileUp()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var st = new AutoBackupStatus(); var w = Worker(h, s, st);
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 30, Copy, Pass));
        await s.Db.Database.ExecuteSqlRawAsync(h.DisableAuditUpdateTriggerSql);
        await s.Db.Database.ExecuteSqlRawAsync($"UPDATE audit_logs SET {Column(s, "Action")} = 'bi.sua' WHERE {Column(s, "Seq")} = 2");
        for (var i = 0; i < 3; i++) { h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(30); await w.RunOnceAsync(); }
        Assert.Contains("nhật ký", st.LastError);
        Assert.Null(st.LastSuccessUtc);
        Assert.Single(Directory.GetFiles(Dir, "*.hakbk"));     // giữ bản mới nhất để còn dữ liệu, không dồn đống
        Assert.Empty(Directory.GetFiles(Copy, "*.hakbk"));
    }

    [Fact]
    public async Task CopyRetry_AfterTheSourceWasCutShort_IsNotReportedAsCopied()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var st = new AutoBackupStatus(); var w = Worker(h, s, st);
        await w.SaveSettingsAsync(h.AdminId, new(true, "22:00", 30, Copy, Pass));
        Directory.Delete(Copy, true); await File.WriteAllTextAsync(Copy, "USB chưa cắm");
        await w.RunOnceAsync();
        Assert.False(st.LastCopyOk);
        var first = st.LastFile!;
        await File.WriteAllBytesAsync(Path.Combine(Dir, first), [1, 2, 3]);   // nguồn bị cắt còn 3 byte trước lần chép lại
        File.Delete(Copy); Directory.CreateDirectory(Copy);
        h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(30);
        var st2 = new AutoBackupStatus(); var w2 = Worker(h, s, st2); w2.Configure();   // khởi động lại giữa hai lần chép
        await w2.RunOnceAsync();
        // Không có bản 3 byte nào được công bố ở nơi chép; nếu báo chép xong thì đó phải là một bản đã kiểm tra được.
        Assert.DoesNotContain(Directory.GetFiles(Copy, "*.hakbk"), f => new FileInfo(f).Length == 3);
        if (st2.LastCopyOk == true)
        {
            Assert.NotEqual(first, st2.LastFile);
            Assert.True((await new BackupService(s.Db, s.Audit, h.Clock, Options).VerifyAsync(h.AdminId, st2.LastFile!, Pass)).IsValid);
            Assert.True(File.Exists(Path.Combine(Copy, st2.LastFile!)));
        }
    }

    private static string Column(Scope s, string property)
    {
        var e = s.Db.Model.FindEntityType(typeof(Hak.Domain.Security.AuditLog))!;
        return $"\"{e.FindProperty(property)!.GetColumnName()}\"";
    }

    [Fact]
    public async Task AttachmentsKeptOnAnotherMachine_AreReportedAsMissing()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var store = new AttachmentStore(Path.Combine(root, "att"));
        await store.WriteAsync("2026/10/a.jpg", [1, 2, 3]);
        foreach (var p in new[] { "2026/10/a.jpg", "2026/10/may-khac.jpg" })
            s.Db.Add(new FileAttachment { Id = Ids.New(), CompanyId = h.CompanyId, EntityType = "asset_repair", EntityId = Ids.New(), FileName = "x.jpg", ContentType = "image/jpeg", SizeBytes = 3,
                Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[] { 1, 2, 3 })), StoragePath = p, UploadedAt = h.Clock.UtcNow, UploadedBy = h.AdminId });   // mã băm thật (ERP 24)
        await s.Db.SaveChangesAsync();
        var svc = new BackupService(s.Db, s.Audit, h.Clock, Options, store);
        var v = await svc.VerifyAsync(h.AdminId, (await svc.CreateAsync(h.AdminId, Pass)).FileName, Pass);
        Assert.True(v.IsValid);
        Assert.Equal(1, v.MissingAttachments);
        // ERP 24: cứu được CSDL nhưng hồ sơ chưa đủ, không phải bản đầy đủ.
        Assert.True(v.DatabaseValid);
        Assert.Equal(AttachmentStatuses.Incomplete, v.AttachmentStatus);
        Assert.False(v.RecoveryReady);
        Assert.Contains(v.Issues, i => i.Kind == BackupIssueKinds.Missing && i.Path == "2026/10/may-khac.jpg");
    }

    [Fact]
    public async Task Postgres_MissingToolsOrRights_SaysWhatToDo_AndLeavesNothingBehind()
    {
        using var h = await TestHost.CreateAsync();
        if (!h.IsPostgres) return;
        using var s = h.NewScope();
        var noTools = Options; noTools.PostgresToolsDirectory = root;
        Directory.CreateDirectory(root);
        var ex = await Fails(() => Worker(h, s, new(), options: noTools).SaveSettingsAsync(h.AdminId, new(true, "22:00", 30, null, Pass)));
        Assert.Contains("pg_dump", ex.Message);

        // Tài khoản thường không có quyền CREATEDB: không kiểm tra được bản sao lưu nên báo ngay, không tạo bản chưa kiểm.
        var role = $"hak_test_{Guid.NewGuid():N}";
        await s.Db.Database.ExecuteSqlRawAsync($"CREATE ROLE {role} LOGIN PASSWORD 'p'; GRANT pg_read_all_data, pg_write_all_data TO {role}");
        try
        {
            var cs = new Npgsql.NpgsqlConnectionStringBuilder(h.ConnectionString) { Username = role, Password = "p" }.ConnectionString;
            await using var db = new Hak.Data.HakDbContext(Hak.Data.HakDb.PostgresOptions(cs));
            var svc = new BackupService(db, s.Audit, h.Clock, Options);
            Assert.Contains("CREATEDB", (await Fails(() => svc.CreateAsync(h.AdminId, Pass))).Message);
            Assert.False(Directory.Exists(Dir) && Directory.GetFiles(Dir).Length > 0);
        }
        finally { await s.Db.Database.ExecuteSqlRawAsync($"DROP OWNED BY {role}; DROP ROLE {role}"); }
        var svcOk = new BackupService(s.Db, s.Audit, h.Clock, Options);
        await svcOk.VerifyAsync(h.AdminId, (await svcOk.CreateAsync(h.AdminId, Pass)).FileName, Pass);
        await using var conn = new Npgsql.NpgsqlConnection(h.ConnectionString); await conn.OpenAsync();
        var live = s.Db.Database.GetDbConnection().Database;
        await using var q = new Npgsql.NpgsqlCommand("select count(*) from pg_database where starts_with(datname, @p) and datname <> @live", conn);
        q.Parameters.AddWithValue("p", live[..35]); q.Parameters.AddWithValue("live", live);
        Assert.Equal(0L, await q.ExecuteScalarAsync());
        Assert.DoesNotContain(Directory.GetFiles(Dir, ".*").Select(Path.GetFileName), n => n != ".hak-create.lock");   // không còn tệp tạm chưa mã hóa (tệp khóa không chứa dữ liệu)
    }
}
