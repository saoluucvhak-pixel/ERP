using System.Collections;
using System.Data.Common;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Hak.Application.Audit;
using Hak.Data;
using Hak.Domain.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Hak.Application.Backup;

/// <summary>Số dòng và dấu nội dung của một bảng. Dấu không phụ thuộc thứ tự đọc nên so được giữa hai loại cơ sở dữ liệu.</summary>
public sealed record TableFingerprint(string Table, long Rows, string Hash);

public sealed record DatabaseMoveResult(long Rows, IReadOnlyList<TableFingerprint> Tables);

/// <summary>
/// Chuyển toàn bộ dữ liệu giữa SQLite và PostgreSQL (cả hai chiều) theo mô hình dữ liệu chung, không theo SQL riêng của từng loại.
/// Từ lúc <see cref="StartAsync"/> đến khi hủy đối tượng, dữ liệu cũ bị khóa ghi: không chứng từ nào lọt vào bản cũ sau khi đã chép.
/// Dữ liệu cũ chỉ được đọc. Bên nhận phải trống; chép, đọc lại so từng bảng, kiểm khóa ngoại và chuỗi nhật ký đều nằm trong một giao dịch, sai chỗ nào thì hoàn tác hết.
/// </summary>
public sealed class DatabaseMove : IAsyncDisposable
{
    private readonly HakDbContext source;
    private readonly AuditService audit;
    private readonly Guid userId;
    private readonly IDbContextTransaction hold;

    private DatabaseMove(HakDbContext source, AuditService audit, Guid userId, IDbContextTransaction hold) => (this.source, this.audit, this.userId, this.hold) = (source, audit, userId, hold);

    public static async Task<DatabaseMove> StartAsync(HakDbContext source, AuditService audit, Guid userId)
    {
        if (!await source.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.IsSystemAdmin))
            throw new DomainException(ErrorCodes.Forbidden, "Chỉ quản trị hệ thống được chuyển cơ sở dữ liệu.");
        source.ChangeTracker.Clear();
        var tx = await source.Database.BeginTransactionAsync();   // SQLite: BEGIN IMMEDIATE, giữ quyền ghi
        try
        {
            if (source.Database.IsNpgsql()) await ExecuteAsync(source, $"LOCK TABLE {string.Join(", ", Tables(source).Select(t => Quote(t.Name)))} IN SHARE MODE");
            return new DatabaseMove(source, audit, userId, tx);
        }
        catch { await tx.DisposeAsync(); throw; }
    }

    public ValueTask DisposeAsync() => hold.DisposeAsync();

    public async Task<DatabaseMoveResult> CopyToAsync(HakDbContext target, Action<string>? onTable = null, CancellationToken stop = default)
    {
        await RequireOwnOrEmptySchemaAsync(target);
        HakDb.Migrate(target);
        var tables = Tables(target);
        foreach (var t in tables)
            if (await AnyRowAsync(target, t)) throw new DomainException(ErrorCodes.ValidationFailed, $"Cơ sở dữ liệu nhận đã có dữ liệu (bảng {t.Name}). Chọn một cơ sở dữ liệu trống để không ghi đè số liệu.");

        var sqlite = target.Database.IsSqlite();
        await target.Database.OpenConnectionAsync(stop);
        try
        {
            if (sqlite) await ExecuteAsync(target, "PRAGMA foreign_keys = OFF");   // phải đặt trước giao dịch
            await using var tx = await target.Database.BeginTransactionAsync(stop);
            var restore = await SuspendGuardsAsync(target, tables);
            var from = Tables(source).ToDictionary(t => t.Name);
            var problems = new List<string>();
            var copied = new List<TableFingerprint>();
            foreach (var t in tables)
            {
                onTable?.Invoke(t.Name);
                stop.ThrowIfCancellationRequested();
                try { copied.Add(await CopyTableAsync(from[t.Name], target, t, problems, stop)); }
                catch (Exception ex) when (ex is DbException && ex.InnerException is not OperationCanceledException)
                { throw new DomainException(ErrorCodes.ValidationFailed, $"Không chép được bảng {t.Name}: {Describe(problems) ?? ex.Message}"); }
            }
            if (Describe(problems) is { } p) throw new DomainException(ErrorCodes.ValidationFailed, $"Có dữ liệu không vừa với cơ sở dữ liệu nhận, chưa chuyển gì: {p}");

            foreach (var sql in restore) await ExecuteAsync(target, sql);   // dựng lại khóa ngoại là kiểm lại mọi liên kết
            if (sqlite && await ScalarAsync(target, "SELECT \"table\" FROM pragma_foreign_key_check LIMIT 1") is string orphan)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Bảng {orphan} có dòng trỏ tới dữ liệu không tồn tại; chưa chuyển gì.");

            foreach (var (mine, written) in copied.Zip(tables))
                if (await FingerprintAsync(target, written, stop) != mine) throw new DomainException(ErrorCodes.ValidationFailed, $"Bảng {mine.Table} đọc lại không khớp bản gốc; chưa chuyển gì.");
            var moved = audit.ForDatabase(target);
            foreach (var company in (await source.Companies.AsNoTracking().Select(c => c.Id).ToListAsync(stop)).Append(Guid.Empty))
                if (await moved.VerifyChainAsync(company) != await audit.ForDatabase(source).VerifyChainAsync(company))
                    throw new DomainException(ErrorCodes.ValidationFailed, "Chuỗi nhật ký kiểm toán không nguyên vẹn sau khi chép; chưa chuyển gì.");

            var result = new DatabaseMoveResult(copied.Sum(t => t.Rows), copied);
            target.ChangeTracker.Clear();
            await moved.AppendAsync(Guid.Empty, null, "database.move", "database", null, new { From = Kind(source), To = Kind(target), result.Rows, Tables = copied.Count }, userIdOverride: userId);
            await target.SaveChangesAsync(stop);
            await tx.CommitAsync(stop);
            return result;
        }
        finally
        {
            target.ChangeTracker.Clear();
            if (sqlite) await ExecuteAsync(target, "PRAGMA foreign_keys = ON");
            await target.Database.CloseConnectionAsync();
        }
    }

    public static string Kind(HakDbContext db) => db.Database.IsSqlite() ? "SQLite" : "PostgreSQL";

    public static async Task<IReadOnlyList<TableFingerprint>> FingerprintAsync(HakDbContext db)
    {
        var all = new List<TableFingerprint>();
        foreach (var t in Tables(db)) all.Add(await FingerprintAsync(db, t, default));
        return all;
    }

    // ------------------------------------------------------------------ mô hình

    private sealed record Column(string Name, IProperty Property, RelationalTypeMapping Mapping);
    private sealed record Table(string Name, Type Entity, IReadOnlyList<Column> Columns);

    private static IReadOnlyList<Table> Tables(HakDbContext db) => db.Model.GetEntityTypes()
        .Select(e => new Table(e.GetTableName() ?? throw new InvalidOperationException($"{e.Name} không gắn với bảng."), e.ClrType,
            e.GetProperties().Select(p => new Column(p.GetColumnName(), p, p.GetRelationalTypeMapping())).OrderBy(c => c.Name, StringComparer.Ordinal).ToList()))
        .OrderBy(t => t.Name, StringComparer.Ordinal).ToList();

    private static readonly MethodInfo Reader = typeof(DatabaseMove).GetMethod(nameof(EntitiesAsync), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static IAsyncEnumerable<object> RowsAsync(HakDbContext db, Table t, CancellationToken stop) => (IAsyncEnumerable<object>)Reader.MakeGenericMethod(t.Entity).Invoke(null, [db, stop])!;
    private static async IAsyncEnumerable<object> EntitiesAsync<T>(HakDbContext db, [EnumeratorCancellation] CancellationToken stop) where T : class
    {
        await foreach (var e in db.Set<T>().IgnoreQueryFilters().AsNoTracking().AsAsyncEnumerable().WithCancellation(stop)) yield return e;
    }

    private static async Task<bool> AnyRowAsync(HakDbContext db, Table t) => await ScalarAsync(db, $"SELECT 1 FROM {Quote(t.Name)} LIMIT 1") is not null;

    // ------------------------------------------------------------------ chép

    private async Task<TableFingerprint> CopyTableAsync(Table from, HakDbContext target, Table to, List<string> problems, CancellationToken stop)
    {
        var mark = new Mark(from);
        await using var writer = target.Database.IsSqlite() ? (IRowWriter)new SqliteWriter(target, to) : await PostgresWriter.OpenAsync(target, to, stop);
        await foreach (var row in RowsAsync(source, from, stop))
        {
            var values = from.Columns.Select(c => c.Property.GetGetter().GetClrValue(row)).ToArray();
            mark.Add(values);
            for (var i = 0; i < values.Length && problems.Count < 10; i++)
                if (Misfit(values[i], to.Columns[i], target.Database.IsNpgsql()) is { } why) problems.Add($"{to.Name}.{to.Columns[i].Name}: {why}");
            if (problems.Count == 0) await writer.WriteAsync(values, stop);
        }
        if (problems.Count == 0) await writer.CompleteAsync(stop);
        return mark.Result();
    }

    /// <summary>
    /// SQLite không chặn độ dài chữ, ký tự rỗng; PostgreSQL chặn. Số lẻ thì cả hai chiều cùng một giới hạn (HakDbContext.DecimalLimits, cũng áp lúc ghi), nên chỉ dữ liệu ghi từ bản cũ mới vướng.
    /// Báo đúng chỗ thay vì để số liệu bị đổi.
    /// </summary>
    private static string? Misfit(object? value, Column c, bool postgres) => value switch
    {
        decimal d => HakDbContext.DecimalProblem(c.Property, d),
        _ when !postgres => null,
        string s when c.Property.GetMaxLength() is { } max && s.Length > max => $"\"{s[..Math.Min(40, s.Length)]}…\" dài {s.Length} ký tự, tối đa {max}",
        string s when s.Contains('\0') => "có ký tự rỗng",
        _ => null,
    };

    private static string? Describe(List<string> problems) => problems.Count == 0 ? null : string.Join("; ", problems);

    private interface IRowWriter : IAsyncDisposable { Task WriteAsync(object?[] values, CancellationToken stop); Task CompleteAsync(CancellationToken stop); }

    private sealed class PostgresWriter(NpgsqlBinaryImporter copy, Table t) : IRowWriter
    {
        public static async Task<PostgresWriter> OpenAsync(HakDbContext db, Table t, CancellationToken stop)
        {
            var copy = await ((NpgsqlConnection)db.Database.GetDbConnection()).BeginBinaryImportAsync($"COPY {Quote(t.Name)} ({string.Join(", ", t.Columns.Select(c => Quote(c.Name)))}) FROM STDIN (FORMAT BINARY)", stop);
            copy.Timeout = TimeSpan.FromMinutes(30);
            return new PostgresWriter(copy, t);
        }

        public async Task WriteAsync(object?[] values, CancellationToken stop)
        {
            await copy.StartRowAsync(stop);
            for (var i = 0; i < values.Length; i++)
            {
                var m = t.Columns[i].Mapping;
                var v = ToStore(values[i], m);
                if (v is null) await copy.WriteNullAsync(stop);
                else await copy.WriteAsync(v is DateTime d && m.StoreType == "timestamp with time zone" ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : v, m.StoreTypeNameBase, stop);
            }
        }

        public async Task CompleteAsync(CancellationToken stop) => await copy.CompleteAsync(stop);
        public ValueTask DisposeAsync() => copy.DisposeAsync();
    }

    private sealed class SqliteWriter : IRowWriter
    {
        private readonly DbCommand insert;
        private readonly Table t;

        public SqliteWriter(HakDbContext db, Table t)
        {
            this.t = t;
            insert = db.Database.GetDbConnection().CreateCommand();
            insert.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            insert.CommandText = $"INSERT INTO {Quote(t.Name)} ({string.Join(", ", t.Columns.Select(c => Quote(c.Name)))}) VALUES ({string.Join(", ", t.Columns.Select((_, i) => $"@p{i}"))})";
        }

        public async Task WriteAsync(object?[] values, CancellationToken stop)
        {
            insert.Parameters.Clear();
            for (var i = 0; i < values.Length; i++) insert.Parameters.Add(t.Columns[i].Mapping.CreateParameter(insert, $"@p{i}", values[i], nullable: true));
            await insert.ExecuteNonQueryAsync(stop);
        }

        public Task CompleteAsync(CancellationToken stop) => Task.CompletedTask;
        public ValueTask DisposeAsync() => insert.DisposeAsync();
    }

    private static object? ToStore(object? v, RelationalTypeMapping m)
    {
        if (v is null) return null;
        if (m.Converter is { } c) return c.ConvertToProvider(v);
        return v is Enum ? Convert.ChangeType(v, Enum.GetUnderlyingType(v.GetType()), CultureInfo.InvariantCulture) : v;
    }

    // ------------------------------------------------------------------ dấu nội dung

    private sealed class Mark(Table t)
    {
        private BigInteger sum;
        private long rows;

        public void Add(object?[] values)
        {
            var text = new StringBuilder();
            for (var i = 0; i < values.Length; i++)
            {
                var s = Text(values[i]);
                text.Append(t.Columns[i].Name).Append(s is null ? "~" : $"={s.Length}:").Append(s);
            }
            sum += new BigInteger(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())), isUnsigned: true);
            rows++;
        }

        public TableFingerprint Result() => new(t.Name, rows, sum.ToString("x", CultureInfo.InvariantCulture));

        private static string? Text(object? v) => v switch
        {
            null => null,
            string s => s,
            decimal d => (d / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture),   // 1,50 và 1,5 là một số
            DateTime d => (d.Ticks / 10).ToString(CultureInfo.InvariantCulture),   // PostgreSQL giữ đến phần triệu giây
            DateTimeOffset d => (d.UtcTicks / 10).ToString(CultureInfo.InvariantCulture),
            byte[] b => Convert.ToHexString(b),
            Enum e => e.ToString("D"),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            IEnumerable list => string.Join('\u001f', list.Cast<object?>().Select(Text)),
            _ => v.ToString(),
        };
    }

    private static async Task<TableFingerprint> FingerprintAsync(HakDbContext db, Table t, CancellationToken stop)
    {
        var mark = new Mark(t);
        await foreach (var row in RowsAsync(db, t, stop)) mark.Add(t.Columns.Select(c => c.Property.GetGetter().GetClrValue(row)).ToArray());
        return mark.Result();
    }

    // ------------------------------------------------------------------ khóa ngoại, trigger

    /// <summary>Tạm gỡ khóa ngoại và trigger của bên nhận trong giao dịch để chép mọi bảng theo thứ tự bất kỳ; trả các lệnh dựng lại y như cũ.</summary>
    private static async Task<IReadOnlyList<string>> SuspendGuardsAsync(HakDbContext db, IReadOnlyList<Table> tables)
    {
        var restore = new List<string>();
        if (db.Database.IsSqlite())
        {
            foreach (var r in await QueryAsync(db, "SELECT name, sql FROM sqlite_master WHERE type = 'trigger'"))
            {
                await ExecuteAsync(db, $"DROP TRIGGER {Quote(r[0])}");
                restore.Add(r[1]);
            }
            return restore;
        }
        foreach (var r in await QueryAsync(db, "SELECT r.relname, c.conname, pg_get_constraintdef(c.oid) FROM pg_constraint c JOIN pg_class r ON r.oid = c.conrelid WHERE c.contype = 'f' AND r.relnamespace = current_schema()::regnamespace"))
        {
            await ExecuteAsync(db, $"ALTER TABLE {Quote(r[0])} DROP CONSTRAINT {Quote(r[1])}");
            restore.Add($"ALTER TABLE {Quote(r[0])} ADD CONSTRAINT {Quote(r[1])} {r[2]}");
        }
        foreach (var t in tables)
        {
            await ExecuteAsync(db, $"ALTER TABLE {Quote(t.Name)} DISABLE TRIGGER USER");
            restore.Add($"ALTER TABLE {Quote(t.Name)} ENABLE TRIGGER USER");
        }
        return restore;
    }

    /// <summary>Không tạo bảng vào cơ sở dữ liệu đang chứa phần mềm khác. Cơ sở dữ liệu chưa có thì bước nâng cấp lược đồ tự tạo.</summary>
    private static async Task RequireOwnOrEmptySchemaAsync(HakDbContext target)
    {
        if (!await target.Database.CanConnectAsync() || (await target.Database.GetAppliedMigrationsAsync()).Any()) return;
        var any = target.Database.IsSqlite() ? "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE '\\_\\_EF%' ESCAPE '\\' LIMIT 1"
            : "SELECT tablename FROM pg_tables WHERE schemaname = current_schema() AND tablename NOT LIKE '\\_\\_EF%' LIMIT 1";
        if (await ScalarAsync(target, any) is string other)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Cơ sở dữ liệu nhận đang chứa dữ liệu của phần mềm khác (bảng {other}). Chọn một cơ sở dữ liệu trống.");
    }

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    private static async Task<T> WithCommandAsync<T>(HakDbContext db, string sql, Func<DbCommand, Task<T>> run)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = 1800;
            cmd.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            return await run(cmd);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    private static Task ExecuteAsync(HakDbContext db, string sql) => WithCommandAsync(db, sql, c => c.ExecuteNonQueryAsync());
    private static Task<object?> ScalarAsync(HakDbContext db, string sql) => WithCommandAsync(db, sql, c => c.ExecuteScalarAsync());
    private static Task<List<string[]>> QueryAsync(HakDbContext db, string sql) => WithCommandAsync(db, sql, async c =>
    {
        var rows = new List<string[]>();
        await using var r = await c.ExecuteReaderAsync();
        while (await r.ReadAsync()) rows.Add(Enumerable.Range(0, r.FieldCount).Select(r.GetString).ToArray());
        return rows;
    });
}
