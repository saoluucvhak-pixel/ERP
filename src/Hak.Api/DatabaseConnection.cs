using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

public sealed record ConnectionRequest(PostgresInput? Postgres, bool AcceptOlder = false);

/// <summary>Kết quả thử một kết nối mới. <paramref name="Older"/>: cùng gốc với dữ liệu đang dùng nhưng thiếu thao tác gần đây (bản khôi phục, bản chép cũ).</summary>
public sealed record ConnectionCheck(string Version, bool Older, DateTime? LastAt);

/// <summary>
/// Đổi máy chủ, cổng, tài khoản, mật khẩu của PostgreSQL đang dùng. Khác với chuyển dữ liệu: không chép gì, chỉ nhận đúng dữ liệu của bản cài này.
/// Bằng chứng là chuỗi nhật ký ký bằng khóa chủ, và bản ghi đầu chuỗi phải trùng với dữ liệu đang mở.
/// </summary>
public static class DatabaseConnection
{
    /// <summary>
    /// Mật khẩu sẽ dùng. Để trống là giữ mật khẩu đang lưu, nhưng chỉ khi máy chủ, cổng, tài khoản không đổi và cách mã hóa đường truyền không yếu hơn bản đang lưu
    /// (Prefer &lt; Require &lt; VerifyFull): không gửi mật khẩu cũ tới một máy chủ khác, cũng không gửi nó qua đường truyền kém an toàn hơn mà không hỏi lại.
    /// </summary>
    public static string? PasswordFor(DatabaseSettings wanted, string? typed, DatabaseSettings saved, MasterKey key)
    {
        if (!string.IsNullOrEmpty(typed)) return typed;
        if (saved.ProtectedPassword is null) return null;
        if (!(string.Equals(wanted.Host, saved.Host, StringComparison.OrdinalIgnoreCase) && wanted.Port == saved.Port && wanted.UserName == saved.UserName))
            throw new DomainException(ErrorCodes.ValidationFailed, "Đổi máy chủ, cổng hoặc tài khoản thì phải nhập mật khẩu PostgreSQL.");
        if (SslStrength(wanted.SslMode) < SslStrength(saved.SslMode))
            throw new DomainException(ErrorCodes.ValidationFailed, "Hạ cách mã hóa đường truyền thì phải nhập lại mật khẩu PostgreSQL.");
        return key.Reveal(saved.ProtectedPassword);
    }

    /// <summary>Thứ tự độ an toàn của cách mã hóa đường truyền. Giá trị lạ (bản lưu cũ ghi tay) coi là mạnh nhất, để mọi thay đổi khỏi nó đều phải nhập lại mật khẩu.</summary>
    public static int SslStrength(string? mode) => mode switch
    {
        null or "" or "Prefer" => 0,
        "Require" => 1,
        "VerifyFull" => 2,
        _ => int.MaxValue,
    };

    public static HakDbContext Open(DatabaseSettings s, string? password) => new(HakDb.PostgresOptions(DatabaseStore.ConnectionString(s, password)));

    /// <summary>Kết nối được, đúng phiên bản, có người dùng, chuỗi nhật ký khớp khóa. Sai một điều thì từ chối; dùng chung với máy mới nối vào dữ liệu chung.</summary>
    public static async Task<string> RequireHakDataAsync(DatabaseSettings s, string? password, HakDbContext target, IClock clock, MasterKey key, string whenEmpty, string whenKeyDiffers)
    {
        var server = await DatabaseEndpoints.CheckAsync(s, password);
        if (!server.Exists || !(await target.Database.GetAppliedMigrationsAsync()).Any()) throw new DomainException(ErrorCodes.ValidationFailed, $"Cơ sở dữ liệu {s.Database} chưa có dữ liệu của phần mềm. {whenEmpty}");
        if ((await target.Database.GetPendingMigrationsAsync()).Any() || (await target.Database.GetAppliedMigrationsAsync()).Except(target.Database.GetMigrations()).Any())
            throw new DomainException(ErrorCodes.ValidationFailed, "Dữ liệu ở đó thuộc phiên bản phần mềm khác. Cài cùng phiên bản rồi làm lại.");
        if (!await target.Users.AnyAsync()) throw new DomainException(ErrorCodes.ValidationFailed, $"Cơ sở dữ liệu {s.Database} chưa có người dùng nào.");
        long? broken;
        try { broken = await new AuditService(target, clock, key).VerifyChainAsync(Guid.Empty); }
        catch (DomainException ex) when (ex.Code == ErrorCodes.IntegrityViolation) { broken = 0; }
        if (broken is not null) throw new DomainException(ErrorCodes.ValidationFailed, whenKeyDiffers);
        return server.Version;
    }

    public static async Task<ConnectionCheck> CheckAsync(DatabaseSettings wanted, string? password, HakDbContext? current, HakDbContext target, IClock clock, MasterKey key)
    {
        const string other = "Dữ liệu ở đó không phải của bản cài này. Chỉ đổi được thông tin kết nối tới đúng dữ liệu đang dùng.";
        var version = await RequireHakDataAsync(wanted, password, target, clock, key, "Ô này chỉ đổi cách kết nối tới dữ liệu đang dùng.", other);
        Task<string?> First(HakDbContext d) => d.AuditLogs.AsNoTracking().Where(a => a.CompanyId == Guid.Empty).OrderBy(a => a.Seq).Select(a => a.Hash).FirstOrDefaultAsync();
        var last = await target.AuditLogs.AsNoTracking().MaxAsync(a => (DateTime?)a.At);
        if (current is null) return new(version, Older: false, last);
        if (await First(target) is not { } first || first != await First(current)) throw new DomainException(ErrorCodes.ValidationFailed, other);

        // Thao tác mới nhất của từng công ty phải có ở nơi mới, nếu không đó là bản chép cũ và số liệu sẽ lùi lại.
        var older = false;
        foreach (var scope in await current.AuditLogs.AsNoTracking().Select(a => a.CompanyId).Distinct().ToListAsync())
        {
            var tip = await current.AuditLogs.AsNoTracking().Where(a => a.CompanyId == scope).OrderByDescending(a => a.Seq).Select(a => new { a.Seq, a.Hash }).FirstAsync();
            if (!await target.AuditLogs.AnyAsync(a => a.CompanyId == scope && a.Seq == tip.Seq && a.Hash == tip.Hash)) { older = true; break; }
        }
        return new(version, older, last);
    }

    /// <summary>Ghi nhật ký vào dữ liệu sẽ dùng rồi lưu tệp trong cùng giao dịch: ghi tệp hỏng thì nhật ký cũng không ghi. Không bao giờ ghi mật khẩu.</summary>
    public static async Task SaveAsync(DatabaseStore store, DatabaseSettings saved, DatabaseSettings wanted, string? password, bool older, HakDbContext? current, HakDbContext target, IClock clock, MasterKey key, Guid? user)
    {
        var samePassword = password == (saved.ProtectedPassword is null ? null : key.Reveal(saved.ProtectedPassword));
        var next = saved with { Host = wanted.Host, Port = wanted.Port, Database = wanted.Database, UserName = wanted.UserName, SslMode = wanted.SslMode, ProtectedPassword = string.IsNullOrEmpty(password) ? null : key.Protect(password) };
        if (samePassword && next with { ProtectedPassword = saved.ProtectedPassword } == saved) throw new DomainException(ErrorCodes.ValidationFailed, "Thông tin này trùng với kết nối đang dùng, không có gì để lưu.");
        static object View(DatabaseSettings s) => new { s.Host, s.Port, s.Database, s.UserName, s.SslMode };
        var data = new { from = View(saved), to = View(next), passwordChanged = !samePassword, older, machine = Environment.MachineName, osUser = user is null ? Environment.UserName : null };
        async Task<Guid> Record(HakDbContext db)
        {
            var log = await new AuditService(db, clock, key).AppendAsync(Guid.Empty, null, "database.connection", "database", "1", data, userIdOverride: user);
            await db.SaveChangesAsync();
            return log.Id;
        }
        await target.InTransactionAsync(async () => { await Record(target); store.Save(next); return true; });
        // Nơi mới là một bản khác (khôi phục từ sao lưu): dữ liệu vừa rời đi cũng phải ghi lại là đã chuyển.
        if (older && current is not null) await current.InTransactionAsync(async () => { await Record(current); return true; });
    }

    /// <summary>
    /// HAK.exe --database-connection: dùng tại máy khi mật khẩu PostgreSQL đã đổi mà phần mềm không mở được nữa, nên không đăng nhập vào màn Quản trị được.
    /// Ai chạy được lệnh này đã đọc được secret.key; chuỗi nhật ký ký bằng khóa đó là căn cứ nhận đúng dữ liệu.
    /// </summary>
    public static async Task<int> RunLocalAsync(DatabaseStore store, bool byConfiguration, MasterKey key, IClock clock)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (byConfiguration) { Console.Error.WriteLine("Loại cơ sở dữ liệu đang khai bằng biến môi trường (Hak:Provider hoặc Hak:DatabasePath). Sửa ở biến đó."); return 1; }
        if (store.Read() is not { IsPostgres: true } saved) { Console.Error.WriteLine("Máy này đang dùng SQLite, không có kết nối PostgreSQL để đổi."); return 1; }
        if (!key.IsConfigured) { Console.Error.WriteLine("Máy chưa có khóa chủ (secret.key)."); return 1; }
        static string Ask(string label, string? now) { Console.Write($"{label} [{now}]: "); return Console.ReadLine()?.Trim() is { Length: > 0 } v ? v : now ?? ""; }
        try
        {
            Console.WriteLine("Bấm Enter để giữ giá trị trong ngoặc vuông.");
            var host = Ask("Máy chủ PostgreSQL", saved.Host);
            var port = Ask("Cổng", saved.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var database = Ask("Cơ sở dữ liệu", saved.Database);
            var user = Ask("Tài khoản PostgreSQL", saved.UserName);
            var typed = Console.IsInputRedirected ? Console.ReadLine() : ConsoleSecret.Read("Mật khẩu PostgreSQL (trống = giữ mật khẩu đang lưu): ");
            var wanted = DatabaseEndpoints.Settings(new PostgresInput(host, int.TryParse(port, out var p) ? p : 0, database, user, null, saved.SslMode));
            var password = PasswordFor(wanted, typed, saved, key);
            await using var target = Open(wanted, password);
            var check = await CheckAsync(wanted, password, null, target, clock, key);
            var companies = await target.Companies.AsNoTracking().OrderBy(c => c.Code).Select(c => c.Name).Take(5).ToListAsync();
            Console.WriteLine($"Kết nối được PostgreSQL {check.Version}. Công ty: {(companies.Count == 0 ? "chưa có" : string.Join(", ", companies))}. Thao tác gần nhất: {check.LastAt?.ToLocalTime():dd/MM/yyyy HH:mm}.");
            Console.Write("Gõ C để dùng dữ liệu này, phím khác để thôi: ");
            if (!string.Equals(Console.ReadLine()?.Trim(), "C", StringComparison.OrdinalIgnoreCase)) { Console.WriteLine("Không đổi gì."); return 1; }
            await SaveAsync(store, saved, wanted, password, older: false, null, target, clock, key, null);
            Console.WriteLine("Đã lưu. Mở lại phần mềm để dùng kết nối mới.");
            return 0;
        }
        catch (DomainException ex) { Console.Error.WriteLine($"{ex.Message} Không đổi gì."); return 1; }
    }
}
