using Hak.Application.Audit;
using Hak.Application.Backup;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Hak.Api;

public sealed record PostgresInput(string? Host, int? Port, string? Database, string? UserName, string? Password, string? SslMode);
public sealed record ServerCheck(bool Exists, bool Empty, string Version);
public sealed record ConnectRequest(PostgresInput? Postgres, string? SecretKey, string? AttachmentsPath);
public sealed record AttachmentsRequest(string? Path);
public sealed record DatabaseMoveRequest(string Target, PostgresInput? Postgres);

/// <summary>Trạng thái chuyển cơ sở dữ liệu của tiến trình này. Chuyển xong thì giữ khóa ghi của dữ liệu cũ cho đến khi phần mềm tắt.</summary>
public sealed class DatabaseMoveGate
{
    private readonly SemaphoreSlim one = new(1, 1);
    public bool Running { get; private set; }
    public bool Moved { get; private set; }

    /// <summary>Yêu cầu của người khác trong lúc chuyển: xem thì được, ghi thì từ chối ngay thay vì chờ khóa; chuyển xong thì từ chối hết để không ai làm tiếp trên dữ liệu cũ.</summary>
    public void Check(HttpRequest r)
    {
        if (!r.Path.StartsWithSegments("/api") || r.Path.StartsWithSegments("/api/health")) return;
        if (Moved) throw new DomainException(ErrorCodes.NotSupported, "Dữ liệu đã chuyển sang nơi mới. Đóng và mở lại phần mềm để làm tiếp.");
        if (Running && !HttpMethods.IsGet(r.Method) && !r.Path.StartsWithSegments("/api/admin/database")) throw new DomainException(ErrorCodes.NotSupported, "Quản trị đang chuyển cơ sở dữ liệu. Chưa ghi gì; làm lại sau khi mở lại phần mềm.");
    }

    public async Task<T> RunAsync<T>(Func<Task<T>> move)
    {
        if (!await one.WaitAsync(0)) throw new DomainException(ErrorCodes.NotSupported, "Đang có một lần chuyển cơ sở dữ liệu khác.");
        try
        {
            if (Moved) throw new DomainException(ErrorCodes.NotSupported, "Dữ liệu đã chuyển. Đóng và mở lại phần mềm.");
            Running = true;
            var result = await move();
            Moved = true;
            return result;
        }
        finally { Running = false; one.Release(); }
    }
}

public static class DatabaseEndpoints
{
    private const string ByConfigurationText = "Loại cơ sở dữ liệu đang được khai bằng cấu hình của máy chủ (Hak:Provider hoặc Hak:DatabasePath). Bỏ khai báo đó thì mới đổi được ở đây.";
    private static readonly string[] SslModes = ["Prefer", "Require", "VerifyFull"];

    public static void MapDatabaseEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/admin/database");
        MapConnect(app);
        MapAttachments(api);
        MapConnection(api);

        api.MapGet("", async (HttpContext http, HakDbContext db, DatabaseLocation at, DatabaseStore store, MasterKey key, AccessModeService mode, Remote.RemoteAccess remote) =>
        {
            await RequireAdminAsync(http, db);
            var s = at is { Kind: "PostgreSQL", ByConfiguration: false } ? store.Read() : null;
            var folder = at.AttachmentsByConfiguration || store.Read()?.AttachmentsPath is not null ? at.Attachments : null;   // thư mục mặc định chỉ tạo khi có tệp đầu tiên
            return Results.Ok(new { connection = s is null ? null : new { s.Host, s.Port, s.Database, s.UserName, s.SslMode, hasPassword = s.ProtectedPassword is not null },
                attachmentsProblem = folder is not null && !Directory.Exists(folder) ? $"Phần mềm không mở được thư mục tệp đính kèm. Kiểm tra máy chia sẻ đang bật và cấp quyền cho {WindowsServiceSetup.Account(folder)}." : null,
                kind = at.Kind, where = at.Where, attachments = at.Attachments, attachmentsByConfiguration = at.AttachmentsByConfiguration, byConfiguration = at.ByConfiguration, blocker = remote.IsFromInternet(http) ? "Đang vào từ internet. Nơi lưu dữ liệu chỉ đổi được từ máy chủ hoặc mạng nội bộ." : await BlockerAsync(at, key, mode) });
        });

        // Thử kết nối, chưa chép gì: máy chủ, quyền và cơ sở dữ liệu nhận có trống không.
        api.MapPost("/check", async (HttpContext http, HakDbContext db, PostgresInput r) =>
        {
            await RequireAdminAsync(http, db);
            var s = Settings(r);
            return Results.Ok(await CheckAsync(s, r.Password));
        }).RequireRateLimiting("login");

        api.MapPost("/move", async (HttpContext http, HakDbContext own, DatabaseMoveRequest r, DatabaseLocation at, DatabaseStore store, MasterKey key, AccessModeService mode, DatabaseMoveGate gate,
            IServiceScopeFactory scopes, IHostApplicationLifetime life, ILogger<DatabaseMoveGate> log) =>
        {
            var user = await RequireAdminAsync(http, own);
            if (await BlockerAsync(at, key, mode) is { } why) throw new DomainException(ErrorCodes.NotSupported, why);
            if (r.Target is not ("PostgreSQL" or "SQLite") || r.Target == at.Kind) throw new DomainException(ErrorCodes.ValidationFailed, $"Dữ liệu đang ở {at.Kind}; chọn loại còn lại.");
            DatabaseSettings settings;
            DbContextOptions<HakDbContext> options;
            string where;
            if (r.Target == "PostgreSQL")
            {
                settings = Settings(r.Postgres);
                await CheckAsync(settings, r.Postgres!.Password);
                settings = settings with { ProtectedPassword = string.IsNullOrEmpty(r.Postgres.Password) ? null : key.Protect(r.Postgres.Password) };
                options = HakDb.PostgresOptions(DatabaseStore.ConnectionString(settings, r.Postgres.Password));
                where = $"{settings.Host}:{settings.Port}/{settings.Database}";
            }
            else
            {
                where = Path.Combine(at.DataDirectory, $"hak-{DateTime.Now:yyyyMMdd-HHmmss}.db");   // không bao giờ ghi vào tệp SQLite có sẵn
                if (File.Exists(where)) throw new DomainException(ErrorCodes.ValidationFailed, "Vừa có một lần chuyển khác; bấm lại sau vài giây.");
                settings = new DatabaseSettings("SQLite", SqliteFile: Path.GetFileName(where));
                options = HakDb.SqliteOptions(where);
            }

            var moved = await gate.RunAsync(async () =>
            {
                var scope = scopes.CreateAsyncScope();   // sống đến khi tắt phần mềm nếu chuyển thành công: giữ khóa ghi của dữ liệu cũ
                DatabaseMove? move = null;
                try
                {
                    move = await DatabaseMove.StartAsync(scope.ServiceProvider.GetRequiredService<HakDbContext>(), scope.ServiceProvider.GetRequiredService<AuditService>(), user);
                    await using var target = new HakDbContext(options);
                    var result = await move.CopyToAsync(target);
                    store.Save(settings with { AttachmentsPath = store.Read()?.AttachmentsPath });
                    return result;
                }
                catch
                {
                    if (move is not null) await move.DisposeAsync();
                    await scope.DisposeAsync();
                    throw;
                }
            });
            log.LogWarning("Đã chuyển {Rows} dòng từ {From} sang {To} {Where}. Phần mềm sẽ tắt để mở lại trên dữ liệu mới.", moved.Rows, at.Kind, r.Target, where);
            return Results.Ok(new { restarts = StopAfterResponse(http, life), kind = r.Target, where, rows = moved.Rows, tables = moved.Tables.Count, old = at.Where });
        });
    }

    /// <summary>Máy mới cài, chưa có người dùng: nối thẳng tới dữ liệu chung đã có. Chỉ nhận từ chính máy đó; mật khẩu PostgreSQL và khóa chủ là chứng cứ được phép dùng dữ liệu.</summary>
    private static void MapConnect(WebApplication app) => app.MapPost("/api/setup/connect", async (HttpContext http, HakDbContext own, ConnectRequest r, DatabaseLocation at, KeyLocation keyAt, DatabaseStore store, MasterKey current,
        IClock clock, DatabaseMoveGate gate, IHostApplicationLifetime life) =>
    {
        if (!http.IsLocalRequest()) throw new DomainException(ErrorCodes.Unauthenticated, "Chỉ nối được từ chính máy đang cài phần mềm.");
        if (await own.Users.AnyAsync()) throw new DomainException(ErrorCodes.Forbidden, "Máy này đã có dữ liệu riêng. Muốn dùng PostgreSQL thì chuyển ở Quản trị → Nơi lưu dữ liệu.");
        if (at.ByConfiguration || at.Kind != "SQLite" || !current.IsConfigured) throw new DomainException(ErrorCodes.NotSupported, "Nơi lưu dữ liệu của máy này khai bằng cấu hình, không đổi được ở đây.");
        var settings = Settings(r.Postgres);
        var key = SecretProtector.TryParseKey(r.SecretKey) ?? throw new DomainException(ErrorCodes.ValidationFailed, "Tệp khóa không đúng. Lấy tệp secret.key trong thư mục dữ liệu của máy đang dùng.");
        var shared = new MasterKey(key);
        if (keyAt.ByConfiguration && !shared.DeriveKey("so-khoa")!.AsSpan().SequenceEqual(current.DeriveKey("so-khoa"))) throw new DomainException(ErrorCodes.ValidationFailed, "Khóa khai bằng Hak:SecretKey của máy này khác tệp khóa vừa chọn.");
        await using var target = DatabaseConnection.Open(settings, r.Postgres!.Password);
        await DatabaseConnection.RequireHakDataAsync(settings, r.Postgres.Password, target, clock, shared, "Chuyển dữ liệu từ máy đang dùng sang trước, ở Quản trị → Nơi lưu dữ liệu.", "Khóa không khớp với dữ liệu này. Lấy đúng tệp secret.key của máy đang dùng dữ liệu đó.");
        var folder = string.IsNullOrWhiteSpace(r.AttachmentsPath) ? null : SharedFolder(r.AttachmentsPath);
        var sample = await target.FileAttachments.AsNoTracking().OrderByDescending(f => f.UploadedAt).Select(f => f.StoragePath).FirstOrDefaultAsync();
        if (folder is not null && sample is not null && !File.Exists(Path.Combine(folder, sample)))
            throw new DomainException(ErrorCodes.ValidationFailed, "Thư mục tệp đính kèm này không chứa tệp của dữ liệu vừa chọn. Kiểm tra lại đường dẫn dùng chung.");

        await gate.RunAsync(() =>
        {
            if (!keyAt.ByConfiguration) SecretProtector.ReplaceKey(keyAt.File, key);
            store.Save(settings with { ProtectedPassword = string.IsNullOrEmpty(r.Postgres.Password) ? null : shared.Protect(r.Postgres.Password), AttachmentsPath = folder });
            return Task.FromResult(true);
        });
        return Results.Ok(new { restarts = StopAfterResponse(http, life), where = $"{settings.Host}:{settings.Port}/{settings.Database}", missingAttachments = folder is null && sample is not null });
    }).RequireRateLimiting("login");

    /// <summary>Đổi cách kết nối tới chính dữ liệu PostgreSQL đang dùng (thường là đổi mật khẩu). Có hiệu lực ở lần mở phần mềm sau.</summary>
    private static void MapConnection(RouteGroupBuilder api)
    {
        static (DatabaseSettings Saved, DatabaseSettings Wanted, string? Password) Read(PostgresInput? r, DatabaseLocation at, DatabaseStore store, MasterKey key)
        {
            if (at.ByConfiguration) throw new DomainException(ErrorCodes.NotSupported, ByConfigurationText);
            if (at.Kind != "PostgreSQL" || store.Read() is not { IsPostgres: true } saved) throw new DomainException(ErrorCodes.NotSupported, "Phần mềm đang dùng SQLite, không có kết nối PostgreSQL để đổi.");
            if (!key.IsConfigured) throw new DomainException(ErrorCodes.NotSupported, "Máy chủ chưa có khóa chủ để giữ kín mật khẩu PostgreSQL.");
            var wanted = Settings(r);
            return (saved, wanted, DatabaseConnection.PasswordFor(wanted, r!.Password, saved, key));
        }

        api.MapPost("/connection/check", async (HttpContext http, HakDbContext db, ConnectionRequest r, DatabaseLocation at, DatabaseStore store, MasterKey key, IClock clock) =>
        {
            await RequireAdminAsync(http, db);
            var (_, wanted, password) = Read(r.Postgres, at, store, key);
            await using var target = DatabaseConnection.Open(wanted, password);
            return Results.Ok(await DatabaseConnection.CheckAsync(wanted, password, db, target, clock, key));
        }).RequireRateLimiting("login");

        api.MapPost("/connection", async (HttpContext http, HakDbContext db, ConnectionRequest r, DatabaseLocation at, DatabaseStore store, MasterKey key, IClock clock, DatabaseMoveGate gate, IHostApplicationLifetime life) =>
        {
            var user = await RequireAdminAsync(http, db);
            var (saved, wanted, password) = Read(r.Postgres, at, store, key);
            await using var target = DatabaseConnection.Open(wanted, password);
            await gate.RunAsync(async () =>
            {
                var check = await DatabaseConnection.CheckAsync(wanted, password, db, target, clock, key);   // kiểm lại lúc lưu, không tin kết quả thử trước đó
                if (check.Older && !r.AcceptOlder) throw new DomainException(ErrorCodes.ValidationFailed, $"Cơ sở dữ liệu {wanted.Database} là bản cũ hơn dữ liệu đang dùng (thao tác gần nhất {check.LastAt?.ToLocalTime():dd/MM/yyyy HH:mm}). Xác nhận nếu đúng là muốn dùng bản đó.");
                await DatabaseConnection.SaveAsync(store, saved, wanted, password, check.Older, db, target, clock, key, user);
                return true;
            });
            return Results.Ok(new { where = $"{wanted.Host}:{wanted.Port}/{wanted.Database}", restarts = StopAfterResponse(http, life) });
        });
    }

    /// <summary>Chuyển tệp đính kèm sang thư mục mạng để mọi máy cùng mở được. Chép và so mã băm từng tệp; thư mục cũ giữ nguyên.</summary>
    private static void MapAttachments(RouteGroupBuilder api) => api.MapPost("/attachments", async (HttpContext http, HakDbContext db, AttachmentsRequest r, DatabaseLocation at, DatabaseStore store, AuditService audit, DatabaseMoveGate gate, IHostApplicationLifetime life) =>
    {
        var user = await RequireAdminAsync(http, db);
        if (at.AttachmentsByConfiguration) throw new DomainException(ErrorCodes.NotSupported, "Thư mục tệp đính kèm đang khai bằng cấu hình Hak:AttachmentsPath, không đổi được ở đây.");
        var (from, to) = (Path.GetFullPath(at.Attachments), SharedFolder(r.Path));
        static string Dir(string p) => p.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (Dir(to).StartsWith(Dir(from), StringComparison.OrdinalIgnoreCase) || Dir(from).StartsWith(Dir(to), StringComparison.OrdinalIgnoreCase)) throw new DomainException(ErrorCodes.ValidationFailed, "Thư mục mới và thư mục cũ nằm trong nhau. Chọn thư mục riêng.");
        if (Directory.EnumerateFileSystemEntries(to).Any()) throw new DomainException(ErrorCodes.ValidationFailed, "Thư mục mới phải trống.");
        var copied = await gate.RunAsync(async () =>
        {
            var n = 0;
            foreach (var file in Directory.Exists(from) ? Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories) : [])
            {
                var next = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(next)!);
                File.Copy(file, next);
                if (await HashAsync(file) != await HashAsync(next)) throw new DomainException(ErrorCodes.ValidationFailed, $"Chép sai tệp {Path.GetFileName(file)}. Vẫn dùng thư mục cũ.");
                n++;
            }
            await db.InTransactionAsync(async () => { await audit.AppendAsync(Guid.Empty, null, "attachments.move", "attachments", null, new { files = n }, userIdOverride: user); return true; });
            store.Save((store.Read() ?? new DatabaseSettings("SQLite")) with { AttachmentsPath = to });
            return n;
        });
        return Results.Ok(new { restarts = StopAfterResponse(http, life), files = copied, where = to, old = from });
    });

    private static async Task<string> HashAsync(string path) { await using var f = File.OpenRead(path); return Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(f)); }

    private static string SharedFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path.Trim())) throw new DomainException(ErrorCodes.ValidationFailed, @"Nhập đường dẫn đầy đủ của thư mục, ví dụ \\MAYCHU\HAK\dinh-kem.");
        var folder = Path.GetFullPath(path.Trim());
        if (!Directory.Exists(folder)) throw new DomainException(ErrorCodes.ValidationFailed, $"Không thấy thư mục {folder}. Tạo và chia sẻ thư mục trước.");
        try { using var probe = new FileStream(Path.Combine(folder, $".thu-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new DomainException(ErrorCodes.ValidationFailed, $"Không ghi được vào {folder}. Cấp quyền ghi cho {WindowsServiceSetup.Account(folder)}."); }
        return folder;
    }

    /// <summary>Tắt sau khi đã trả lời. true: đang chạy như dịch vụ Windows, Windows tự mở lại; false: người dùng mở lại bằng biểu tượng.</summary>
    internal static bool StopAfterResponse(HttpContext http, IHostApplicationLifetime life)
    {
        var lifetime = http.RequestServices.GetRequiredService<IHostLifetime>();
        http.Response.OnCompleted(() => { _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromSeconds(2)); WindowsServiceSetup.AskForRestart(lifetime); life.StopApplication(); }); return Task.CompletedTask; });
        return WindowsServiceSetup.IsService;
    }

    internal static async Task<Guid> RequireAdminAsync(HttpContext http, HakDbContext db)
    {
        SessionContext.MarkSystemAdmin();
        var id = (await http.AuthAsync()).User.Id;
        if (!await db.Users.AnyAsync(u => u.Id == id && u.IsActive && u.IsSystemAdmin)) throw new DomainException(ErrorCodes.Forbidden, "Chỉ quản trị hệ thống được làm việc này.");
        return id;
    }

    private static async Task<string?> BlockerAsync(DatabaseLocation at, MasterKey key, AccessModeService mode)
        => at.ByConfiguration ? ByConfigurationText
            : !key.IsConfigured ? "Máy chủ chưa có khóa chủ để giữ kín mật khẩu PostgreSQL."
            : at.Kind == "SQLite" && await mode.IsDirectAsync() ? "Đang mở trực tiếp không cần mật khẩu. PostgreSQL phục vụ nhiều máy nên phải bật đăng nhập trước, ở phần Tài khoản & đăng nhập." : null;

    internal static DatabaseSettings Settings(PostgresInput? r)
    {
        string Need(string? v, string name) => string.IsNullOrWhiteSpace(v) ? throw new DomainException(ErrorCodes.ValidationFailed, $"Nhập {name}.") : v.Trim();
        var s = new DatabaseSettings("PostgreSQL", Host: Need(r?.Host, "địa chỉ máy chủ PostgreSQL"), Port: r!.Port ?? 5432, Database: Need(r.Database, "tên cơ sở dữ liệu"), UserName: Need(r.UserName, "tài khoản PostgreSQL"), SslMode: r.SslMode ?? "Prefer");
        if (s.Port is < 1 or > 65535) throw new DomainException(ErrorCodes.ValidationFailed, "Cổng phải từ 1 đến 65535.");
        if (s.Database!.Length > 63) throw new DomainException(ErrorCodes.ValidationFailed, "Tên cơ sở dữ liệu tối đa 63 ký tự.");
        if (!SslModes.Contains(s.SslMode)) throw new DomainException(ErrorCodes.ValidationFailed, "Cách mã hóa đường truyền không hợp lệ.");
        return s;
    }

    internal static async Task<ServerCheck> CheckAsync(DatabaseSettings s, string? password)
    {
        try
        {
            await using var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(DatabaseStore.ConnectionString(s, password)) { Pooling = false }.ConnectionString);
            await c.OpenAsync();
            await using var used = new NpgsqlCommand("SELECT count(*) FROM pg_tables WHERE schemaname = current_schema() AND tablename NOT LIKE '\\_\\_EF%'", c);
            return new(true, await used.ExecuteScalarAsync() is 0L, c.PostgreSqlVersion.ToString());
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName) { return await CanCreateAsync(s, password); }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.InvalidPassword or PostgresErrorCodes.InvalidAuthorizationSpecification)
        { throw new DomainException(ErrorCodes.ValidationFailed, "Máy chủ PostgreSQL từ chối: sai tài khoản hoặc mật khẩu, hoặc máy chủ chưa cho máy này kết nối (pg_hba.conf)."); }
        catch (NpgsqlException ex) { throw new DomainException(ErrorCodes.ValidationFailed, $"Không kết nối được PostgreSQL ở {s.Host}:{s.Port}. {(ex.GetBaseException() is System.Security.Authentication.AuthenticationException || ex.Message.Contains("SSL", StringComparison.OrdinalIgnoreCase) ? "Kiểm tra cách mã hóa đường truyền và chứng chỉ của máy chủ PostgreSQL." : "Kiểm tra địa chỉ, cổng, tường lửa.")}"); }
    }

    private static async Task<ServerCheck> CanCreateAsync(DatabaseSettings s, string? password)
    {
        await using var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(DatabaseStore.ConnectionString(s, password)) { Database = "postgres", Pooling = false }.ConnectionString);
        try { await c.OpenAsync(); }
        catch (NpgsqlException) { throw new DomainException(ErrorCodes.ValidationFailed, $"Chưa có cơ sở dữ liệu {s.Database} trên máy chủ. Tạo một cơ sở dữ liệu trống tên đó rồi thử lại."); }
        await using var can = new NpgsqlCommand("SELECT rolcreatedb OR rolsuper FROM pg_roles WHERE rolname = current_user", c);
        if (await can.ExecuteScalarAsync() is not true) throw new DomainException(ErrorCodes.ValidationFailed, $"Chưa có cơ sở dữ liệu {s.Database} và tài khoản {s.UserName} không có quyền tạo. Tạo sẵn một cơ sở dữ liệu trống rồi thử lại.");
        return new(false, true, c.PostgreSqlVersion.ToString());
    }
}
