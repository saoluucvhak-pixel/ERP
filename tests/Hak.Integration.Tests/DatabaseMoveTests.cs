using Hak.Application.Backup;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Chuyển dữ liệu giữa SQLite và PostgreSQL. Bộ chạy SQLite kiểm chiều SQLite sang tệp SQLite mới; có HAK_TEST_PG thì kiểm cả hai chiều với PostgreSQL thật.</summary>
public sealed class DatabaseMoveTests : IDisposable
{
    private readonly string file = Path.Combine(TestHost.Root, $"move-{Guid.NewGuid():N}.db");
    private readonly List<IDisposable> scratch = [];

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var d in scratch) d.Dispose();
        foreach (var f in new[] { file, file + "-wal", file + "-shm" }) if (File.Exists(f)) File.Delete(f);
    }

    private HakDbContext OtherKind(TestHost h) => new(h.IsPostgres ? HakDb.SqliteOptions(file) : SecondTarget());
    private DbContextOptions<HakDbContext> SecondTarget()
    {
        if (TestHost.PostgresServer is null) return HakDb.SqliteOptions(file);
        var pg = ScratchPostgresDatabase.Create(); scratch.Add(pg); return HakDb.PostgresOptions(pg.ConnectionString);
    }

    private static async Task<TestHost> WithDataAsync()
    {
        var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, h.Sale(1_234_567m));
        var v = await h.PostedAsync(s, h.Sale(2_000_000m, partner: "KH02"));
        await s.Engine.ReverseAsync(h.Approver, v.Id, new DateOnly(2026, 3, 12), "Đảo thử");
        await s.Engine.CreateDraftAsync(h.Preparer, h.Sale(5m));
        await h.UseNewCompanyAsync("TEST02");
        await h.PostedAsync(s, h.Sale(77m));
        return h;
    }

    [Fact]
    public async Task Move_CopiesEveryTable_KeepsLedgerAuditChainAndGuards_AndTheSourceUntouched()
    {
        using var h = await WithDataAsync();
        using var s = h.NewScope();
        var before = await DatabaseMove.FingerprintAsync(s.Db);
        await using var target = OtherKind(h);
        await using (var move = await DatabaseMove.StartAsync(s.Db, s.Audit, h.AdminId))
        {
            var r = await move.CopyToAsync(target);
            Assert.Equal(before.Sum(t => t.Rows), r.Rows);
            Assert.Contains(r.Tables, t => t.Table == "journal_lines" && t.Rows > 0);
        }
        var after = await DatabaseMove.FingerprintAsync(target);
        Assert.Equal(before.Where(t => t.Table != "audit_logs"), after.Where(t => t.Table != "audit_logs"));   // bản mới chỉ thêm một dòng nhật ký ghi việc chuyển
        Assert.Equal(before, await DatabaseMove.FingerprintAsync(s.Db));

        var audit = s.Audit.ForDatabase(target);
        foreach (var c in await target.Companies.Select(c => c.Id).ToListAsync()) Assert.Null(await audit.VerifyChainAsync(c));
        Assert.Null(await audit.VerifyChainAsync(Guid.Empty));
        Assert.Contains("database.move", await target.AuditLogs.Where(a => a.CompanyId == Guid.Empty).Select(a => a.Action).ToListAsync());

        // Khóa chống sửa sổ và khóa ngoại vẫn còn ở bản mới.
        await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => target.Database.ExecuteSqlRawAsync("DELETE FROM journal_lines"));
        await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => target.Database.ExecuteSqlRawAsync("UPDATE vouchers SET company_id = " + h.SqlGuidLiteral(Guid.NewGuid()).Replace("::uuid", "")));
        var company = await target.Companies.FirstAsync(); company.Name = "Đổi tên ở bản mới"; await target.SaveChangesAsync();
    }

    [Fact]
    public async Task Move_ThereAndBack_GivesTheSameData()
    {
        using var h = await WithDataAsync();
        using var s = h.NewScope();
        await using var first = OtherKind(h);
        await using (var move = await DatabaseMove.StartAsync(s.Db, s.Audit, h.AdminId)) await move.CopyToAsync(first);
        var middle = await DatabaseMove.FingerprintAsync(first);
        using var pg = TestHost.PostgresServer is null ? null : ScratchPostgresDatabase.Create();
        var last = file + ".back.db";
        try
        {
            await using var second = new HakDbContext(pg is null ? HakDb.SqliteOptions(last) : HakDb.PostgresOptions(pg.ConnectionString));   // có HAK_TEST_PG: đây là chiều SQLite sang PostgreSQL
            await using (var move = await DatabaseMove.StartAsync(first, s.Audit.ForDatabase(first), h.AdminId)) await move.CopyToAsync(second);
            Assert.Equal(middle.Where(t => t.Table != "audit_logs"), (await DatabaseMove.FingerprintAsync(second)).Where(t => t.Table != "audit_logs"));
            Assert.Null(await s.Audit.ForDatabase(second).VerifyChainAsync(Guid.Empty));
            await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => second.Database.ExecuteSqlRawAsync("DELETE FROM journal_lines"));
        }
        finally { SqliteConnection.ClearAllPools(); foreach (var f in new[] { last, last + "-wal", last + "-shm" }) if (File.Exists(f)) File.Delete(f); }
    }

    [Fact]
    public async Task Move_RefusesATargetWithData_ANonAdmin_AndRollsBackOnFailure()
    {
        using var h = await WithDataAsync();
        using var s = h.NewScope();
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => DatabaseMove.StartAsync(s.Db, s.Audit, h.ApproverId))).Code);

        await using var target = OtherKind(h);
        HakDb.Migrate(target);
        await using var move = await DatabaseMove.StartAsync(s.Db, s.Audit, h.AdminId);
        using (var stop = new CancellationTokenSource())
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => move.CopyToAsync(target, table => { if (table == "vouchers") stop.Cancel(); }, stop.Token));
            Assert.All(await DatabaseMove.FingerprintAsync(target), t => Assert.Equal(0, t.Rows));   // dừng giữa chừng: bản mới trống, làm lại được
        }
        await move.CopyToAsync(target);
        var again = await Assert.ThrowsAsync<DomainException>(() => move.CopyToAsync(target));
        Assert.Contains("đã có dữ liệu", again.Message);
    }

    [Fact]
    public async Task WhileMoving_NobodyCanWriteToTheOldDatabase()
    {
        using var h = await WithDataAsync();
        using var s = h.NewScope();
        await using var move = await DatabaseMove.StartAsync(s.Db, s.Audit, h.AdminId);
        await using var other = new HakDbContext(h.IsPostgres
            ? HakDb.PostgresOptions(new Npgsql.NpgsqlConnectionStringBuilder(h.ConnectionString) { CommandTimeout = 2 }.ConnectionString)
            : HakDb.SqliteOptions(h.DbPath));
        other.Database.SetCommandTimeout(2);
        await Assert.ThrowsAnyAsync<Exception>(() => other.InTransactionAsync(async () => { (await other.Companies.FirstAsync()).Name = "Ghi lúc đang chuyển"; await other.SaveChangesAsync(); }));
        Assert.False(await s.Db.Companies.AsNoTracking().AnyAsync(c => c.Name == "Ghi lúc đang chuyển"));
    }
}
