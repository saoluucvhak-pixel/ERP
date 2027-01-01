using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Hak.Domain.Common;
using Npgsql;

namespace Hak.Application.Backup;

/// <summary>
/// Gọi pg_dump / pg_restore cho chế độ PostgreSQL. Mật khẩu truyền qua biến môi trường của riêng tiến trình con (không nằm trên dòng lệnh, không ghi log).
/// Chỉ tạo và xóa cơ sở dữ liệu có tên do lớp này đặt ra: &lt;tên đang dùng&gt;_verify_&lt;giờ&gt;_&lt;ngẫu nhiên&gt; (tạm, để kiểm tra) và &lt;tên đang dùng&gt;_restored_&lt;giờ&gt; (giữ lại cho người vận hành).
/// </summary>
public sealed class PostgresBackupTools(string connectionString, string? toolsDirectory)
{
    private readonly NpgsqlConnectionStringBuilder target = new(connectionString);
    private string? tools;

    /// <summary>Phần đầu của tên tạm, cắt để tổng độ dài không quá 63 ký tự của PostgreSQL.</summary>
    private string Prefix => target.Database!.Length <= 35 ? target.Database : target.Database[..35];

    public string ConnectionStringFor(string database) => new NpgsqlConnectionStringBuilder(connectionString) { Database = database, Pooling = false }.ConnectionString;

    public async Task RequireReadyAsync()
    {
        if (tools is not null) return;
        await using var c = await OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT rolcreatedb OR rolsuper FROM pg_roles WHERE rolname = current_user", c);
        if (await cmd.ExecuteScalarAsync() is not true)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Tài khoản PostgreSQL '{target.Username}' chưa có quyền tạo cơ sở dữ liệu tạm để kiểm tra bản sao lưu. Trên máy chủ chạy: ALTER ROLE \"{target.Username}\" CREATEDB;");
        tools = await FindToolsAsync(c.PostgreSqlVersion.Major);
    }

    public async Task DumpAsync(string file)
        => await RunAsync("pg_dump", ["--format=custom", "--no-password", "--lock-wait-timeout=60000", "--file", file], target.Database!);

    /// <summary>
    /// Dump trong một bản chụp đã xuất (pg_export_snapshot) của giao dịch REPEATABLE READ chỉ đọc: <paramref name="readInSnapshot"/> đọc trên đúng bản chụp mà pg_dump dùng,
    /// nên danh sách tệp đính kèm khớp từng dòng với dữ liệu trong bản dump (ERP 24).
    /// </summary>
    public async Task<T> DumpAsync<T>(string file, Func<NpgsqlConnection, Task<T>> readInSnapshot)
    {
        await RequireReadyAsync();
        await using var c = await OpenAsync();
        await using var tx = await c.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        await using (var ro = new NpgsqlCommand("SET TRANSACTION READ ONLY", c, tx)) await ro.ExecuteNonQueryAsync();
        string snapshot;
        await using (var q = new NpgsqlCommand("SELECT pg_export_snapshot()", c, tx)) snapshot = (string)(await q.ExecuteScalarAsync())!;
        var result = await readInSnapshot(c);
        await RunAsync("pg_dump", ["--format=custom", "--no-password", "--lock-wait-timeout=60000", "--snapshot", snapshot, "--file", file], target.Database!);
        await tx.CommitAsync();
        return result;
    }

    public async Task RestoreAsync(string file, string database)
        => await RunAsync("pg_restore", ["--no-password", "--no-owner", "--no-privileges", "--exit-on-error", "--single-transaction", "--dbname", database, file], database);

    public async Task<string> CreateDatabaseAsync(string kind, DateTime at)
    {
        var name = $"{Prefix}_{kind}_{at:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..4]}";
        await using var c = await OpenAsync();
        // Giữ đúng cách sắp xếp chữ của cơ sở dữ liệu đang dùng (template0 không mang dữ liệu lạ).
        string? collate = null, ctype = null;
        await using (var q = new NpgsqlCommand("SELECT datcollate, datctype FROM pg_database WHERE datname = current_database() AND datlocprovider = 'c'", c))
        await using (var r = await q.ExecuteReaderAsync())
            if (await r.ReadAsync()) (collate, ctype) = (r.GetString(0), r.GetString(1));
        var locale = collate is null ? "" : $" LC_COLLATE {Literal(collate)} LC_CTYPE {Literal(ctype!)}";
        await ExecuteAsync(c, $"CREATE DATABASE {Quote(name)} TEMPLATE template0 ENCODING 'UTF8'{locale}");
        return name;
    }

    /// <summary>Giữ cơ sở dữ liệu đã kiểm tra: đổi sang tên _restored_ để người vận hành chuyển sang.</summary>
    public async Task<string> KeepAsync(string scratch, DateTime at)
    {
        RequireScratch(scratch);
        var name = $"{Prefix}_restored_{at:yyyyMMddHHmmss}";
        await using var c = await OpenAsync();
        await ExecuteAsync(c, $"ALTER DATABASE {Quote(scratch)} RENAME TO {Quote(name)}");
        return name;
    }

    /// <summary>Xóa một cơ sở dữ liệu _restored_ do lần phục hồi tạo (quay lui). Chỉ nhận đúng mẫu tên của lớp này, không bao giờ cơ sở dữ liệu đang dùng.</summary>
    public async Task DropRestoredAsync(string name)
    {
        if (name == target.Database || !Regex.IsMatch(name, $"^{Regex.Escape(Prefix)}_restored_[0-9]{{14}}$")) throw new InvalidOperationException($"'{name}' không phải cơ sở dữ liệu phục hồi của sao lưu.");
        await using var c = await OpenAsync();
        await ExecuteAsync(c, $"DROP DATABASE IF EXISTS {Quote(name)} WITH (FORCE)");
    }

    public async Task TryDropAsync(string scratch)
    {
        RequireScratch(scratch);
        try
        {
            await using var c = await OpenAsync();
            await ExecuteAsync(c, $"DROP DATABASE IF EXISTS {Quote(scratch)} WITH (FORCE)");
        }
        catch (NpgsqlException) { /* lần kiểm tra sau dọn (DropStaleScratchAsync) */ }
    }

    /// <summary>Xóa cơ sở dữ liệu tạm còn sót khi phần mềm bị tắt giữa lúc kiểm tra: đúng mẫu tên tạm của cơ sở dữ liệu này và đã quá 24 giờ.</summary>
    public async Task DropStaleScratchAsync()
    {
        var names = new List<string>();
        await using (var c = await OpenAsync())
        await using (var q = new NpgsqlCommand("SELECT datname FROM pg_database WHERE datdba = (SELECT oid FROM pg_roles WHERE rolname = current_user)", c))
        await using (var r = await q.ExecuteReaderAsync())
            while (await r.ReadAsync()) names.Add(r.GetString(0));
        foreach (var n in names)
            if (ScratchTime(n) is { } at && at < DateTime.UtcNow.AddHours(-24)) await TryDropAsync(n);
    }

    private DateTime? ScratchTime(string name)
    {
        var m = Regex.Match(name, $"^{Regex.Escape(Prefix)}_verify_([0-9]{{14}})_[0-9a-f]{{4}}$");
        return m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;
    }

    private void RequireScratch(string name)
    {
        if (ScratchTime(name) is null || name == target.Database) throw new InvalidOperationException($"'{name}' không phải cơ sở dữ liệu tạm của sao lưu.");
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var c = new NpgsqlConnection(ConnectionStringFor(target.Database!));
        try { await c.OpenAsync(); return c; }
        catch { await c.DisposeAsync(); throw; }
    }

    private static async Task ExecuteAsync(NpgsqlConnection c, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, c) { CommandTimeout = 300 };
        await cmd.ExecuteNonQueryAsync();
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
    private static string Literal(string value) => "'" + value.Replace("'", "''") + "'";

    // ------------------------------------------------------------------ công cụ

    private static string Exe(string tool) => OperatingSystem.IsWindows() ? tool + ".exe" : tool;

    /// <summary>pg_dump phải cùng hoặc mới hơn phiên bản máy chủ; có nhiều bản thì lấy bản gần máy chủ nhất.</summary>
    private async Task<string> FindToolsAsync(int serverMajor)
    {
        var found = new List<(string Directory, int Major)>();
        foreach (var dir in string.IsNullOrWhiteSpace(toolsDirectory) ? CommonDirectories().Distinct() : [toolsDirectory])
        {
            if (!File.Exists(Path.Combine(dir, Exe("pg_dump"))) || !File.Exists(Path.Combine(dir, Exe("pg_restore")))) continue;
            try
            {
                var (code, output, _) = await StartAsync(Path.Combine(dir, Exe("pg_dump")), ["--version"], null);
                var m = Regex.Match(output, @"\) (\d+)");
                if (code == 0 && m.Success) found.Add((dir, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)));
            }
            catch (System.ComponentModel.Win32Exception) { /* không chạy được: bỏ qua thư mục này */ }
        }
        var best = found.Where(f => f.Major >= serverMajor).OrderBy(f => f.Major).Select(f => f.Directory).FirstOrDefault();
        if (best is not null) return best;
        var why = found.Count == 0 ? "không tìm thấy" : $"chỉ có bản {string.Join(", ", found.Select(f => f.Major).Distinct())}, cũ hơn máy chủ";
        throw new DomainException(ErrorCodes.ValidationFailed, $"Sao lưu PostgreSQL cần pg_dump và pg_restore bản {serverMajor} trở lên trên máy chạy ERP ({why}). Cài PostgreSQL (chỉ cần Command Line Tools) hoặc đặt Hak:PostgresToolsPath tới thư mục bin.");
    }

    private static IEnumerable<string> CommonDirectories()
    {
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) yield return d.Trim('"');
        var parents = OperatingSystem.IsWindows()
            ? new[]
              {
                  (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PostgreSQL"), "bin"),
                  (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HAK"), Path.Combine("pgsql", "bin")),
              }
            : [("/usr/lib/postgresql", "bin")];
        foreach (var (parent, bin) in parents)
            if (Directory.Exists(parent))
                foreach (var d in Directory.GetDirectories(parent)) yield return Path.Combine(d, bin);
    }

    private async Task RunAsync(string tool, IEnumerable<string> args, string database)
    {
        await RequireReadyAsync();
        var (code, _, error) = await StartAsync(Path.Combine(tools!, Exe(tool)), args, database);
        if (code == 0) return;
        var text = error.Trim();
        throw new DomainException(tool == "pg_restore" ? ErrorCodes.BackupInvalid : ErrorCodes.ValidationFailed, $"{tool} báo lỗi (mã {code}): {(text.Length > 500 ? text[..500] + "…" : text)}");
    }

    private async Task<(int Code, string Output, string Error)> StartAsync(string exe, IEnumerable<string> args, string? database)
    {
        var info = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        if (database is not null)
        {
            void Set(string name, string? value) { if (string.IsNullOrEmpty(value)) info.Environment.Remove(name); else info.Environment[name] = value; }
            Set("PGHOST", target.Host); Set("PGPORT", target.Port.ToString(CultureInfo.InvariantCulture)); Set("PGUSER", target.Username); Set("PGDATABASE", database);
            Set("PGPASSWORD", target.Password); Set("PGPASSFILE", target.Passfile);
            Set("PGSSLMODE", target.SslMode switch { SslMode.VerifyCA => "verify-ca", SslMode.VerifyFull => "verify-full", var m => m.ToString().ToLowerInvariant() });
            Set("PGSSLROOTCERT", target.RootCertificate); Set("PGSSLCERT", target.SslCertificate); Set("PGSSLKEY", target.SslKey);
            Set("PGCONNECT_TIMEOUT", "30"); Set("LC_MESSAGES", "C");
        }
        using var p = Process.Start(info)!;
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        return (p.ExitCode, await output, await error);
    }
}
