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
    private static readonly string[] SslModes = ["Prefer", "Require", "VerifyFull"];

    public static void MapDatabaseEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/admin/database");
        MapConnect(app);
        MapAttachments(api);

        api.MapGet("", async (HttpContext http, HakDbContext db, DatabaseLocation at, MasterKey key, AccessModeService mode) =>
        {
            await RequireAdminAsync(http, db);
            return Results.Ok(new { kind = at.Kind, where = at.Where, attachments = at.Attachments, attachmentsByConfiguration = at.AttachmentsByConfiguration, byConfiguration = at.ByConfiguration, blocker = await BlockerAsync(at, key, mode) });
        });

        // Thử kết nối, chưa chép gì: máy chủ, quyền và cơ sở dữ liệu nhận có trống không.
        api.MapPost("/check", async (HttpContext http, HakDbContext db, PostgresInput r) =>
        {
            await RequireAdminAsync(http, db);
            var s = Settings(r);
            return Results.Ok(await CheckAsync(s, r.Password));
        });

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
            StopAfterResponse(http, life);
            return Results.Ok(new { kind = r.Target, where, rows = moved.Rows, tables = moved.Tables.Count, old = at.Where });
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
        await CheckAsync(settings, r.Postgres!.Password);
        await using var target = new HakDbContext(HakDb.PostgresOptions(DatabaseStore.ConnectionString(settings, r.Postgres.Password)));
        if (!await target.Database.CanConnectAsync() || !(await target.Database.GetAppliedMigrationsAsync()).Any())
            throw new DomainException(ErrorCodes.ValidationFailed, $"Cơ sở dữ liệu {settings.Database} chưa có dữ liệu của phần mềm. Chuyển dữ liệu từ máy đang dùng sang trước, ở Quản trị → Nơi lưu dữ liệu.");
        if ((await target.Database.GetPendingMigrationsAsync()).Any() || (await target.Database.GetAppliedMigrationsAsync()).Except(target.Database.GetMigrations()).Any())
            throw new DomainException(ErrorCodes.ValidationFailed, "Phiên bản phần mềm trên máy này khác máy đang dùng. Cài cùng phiên bản rồi nối lại.");
        if (!await target.Users.AnyAsync()) throw new DomainException(ErrorCodes.ValidationFailed, $"Cơ sở dữ liệu {settings.Database} chưa có người dùng nào.");
        if (await new AuditService(target, clock, shared).VerifyChainAsync(Guid.Empty) is not null)
            throw new DomainException(ErrorCodes.ValidationFailed, "Khóa không khớp với dữ liệu này. Lấy đúng tệp secret.key của máy đang dùng dữ liệu đó.");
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
        StopAfterResponse(http, life);
        return Results.Ok(new { where = $"{settings.Host}:{settings.Port}/{settings.Database}", missingAttachments = folder is null && sample is not null });
    }).RequireRateLimiting("login");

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
        StopAfterResponse(http, life);
        return Results.Ok(new { files = copied, where = to, old = from });
    });

    private static async Task<string> HashAsync(string path) { await using var f = File.OpenRead(path); return Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(f)); }

    private static string SharedFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path.Trim())) throw new DomainException(ErrorCodes.ValidationFailed, @"Nhập đường dẫn đầy đủ của thư mục, ví dụ \\MAYCHU\HAK\dinh-kem.");
        var folder = Path.GetFullPath(path.Trim());
        if (!Directory.Exists(folder)) throw new DomainException(ErrorCodes.ValidationFailed, $"Không thấy thư mục {folder}. Tạo và chia sẻ thư mục trước.");
        try { using var probe = new FileStream(Path.Combine(folder, $".thu-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new DomainException(ErrorCodes.ValidationFailed, $"Không ghi được vào {folder}. Cấp quyền ghi cho tài khoản đang chạy phần mềm."); }
        return folder;
    }

    private static void StopAfterResponse(HttpContext http, IHostApplicationLifetime life)
        => http.Response.OnCompleted(() => { _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromSeconds(2)); life.StopApplication(); }); return Task.CompletedTask; });

    private static async Task<Guid> RequireAdminAsync(HttpContext http, HakDbContext db)
    {
        var id = (await http.AuthAsync()).User.Id;
        if (!await db.Users.AnyAsync(u => u.Id == id && u.IsActive && u.IsSystemAdmin)) throw new DomainException(ErrorCodes.Forbidden, "Chỉ quản trị hệ thống được xem và chuyển cơ sở dữ liệu.");
        return id;
    }

    private static async Task<string?> BlockerAsync(DatabaseLocation at, MasterKey key, AccessModeService mode)
        => at.ByConfiguration ? "Loại cơ sở dữ liệu đang được khai bằng cấu hình của máy chủ (Hak:Provider hoặc Hak:DatabasePath). Bỏ khai báo đó thì mới đổi được ở đây."
            : !key.IsConfigured ? "Máy chủ chưa có khóa chủ để giữ kín mật khẩu PostgreSQL."
            : at.Kind == "SQLite" && await mode.IsDirectAsync() ? "Đang mở trực tiếp không cần mật khẩu. PostgreSQL phục vụ nhiều máy nên phải bật đăng nhập trước, ở phần Tài khoản & đăng nhập." : null;

    private static DatabaseSettings Settings(PostgresInput? r)
    {
        string Need(string? v, string name) => string.IsNullOrWhiteSpace(v) ? throw new DomainException(ErrorCodes.ValidationFailed, $"Nhập {name}.") : v.Trim();
        var s = new DatabaseSettings("PostgreSQL", Host: Need(r?.Host, "địa chỉ máy chủ PostgreSQL"), Port: r!.Port ?? 5432, Database: Need(r.Database, "tên cơ sở dữ liệu"), UserName: Need(r.UserName, "tài khoản PostgreSQL"), SslMode: r.SslMode ?? "Prefer");
        if (s.Port is < 1 or > 65535) throw new DomainException(ErrorCodes.ValidationFailed, "Cổng phải từ 1 đến 65535.");
        if (s.Database!.Length > 63) throw new DomainException(ErrorCodes.ValidationFailed, "Tên cơ sở dữ liệu tối đa 63 ký tự.");
        if (!SslModes.Contains(s.SslMode)) throw new DomainException(ErrorCodes.ValidationFailed, "Cách mã hóa đường truyền không hợp lệ.");
        return s;
    }

    private static async Task<object> CheckAsync(DatabaseSettings s, string? password)
    {
        try
        {
            await using var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(DatabaseStore.ConnectionString(s, password)) { Pooling = false }.ConnectionString);
            await c.OpenAsync();
            await using var used = new NpgsqlCommand("SELECT count(*) FROM pg_tables WHERE schemaname = current_schema() AND tablename NOT LIKE '\\_\\_EF%'", c);
            return new { exists = true, empty = await used.ExecuteScalarAsync() is 0L, version = c.PostgreSqlVersion.ToString() };
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName) { return await CanCreateAsync(s, password); }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.InvalidPassword or PostgresErrorCodes.InvalidAuthorizationSpecification)
        { throw new DomainException(ErrorCodes.ValidationFailed, "Máy chủ PostgreSQL từ chối: sai tài khoản hoặc mật khẩu, hoặc máy chủ chưa cho máy này kết nối (pg_hba.conf)."); }
        catch (NpgsqlException ex) { throw new DomainException(ErrorCodes.ValidationFailed, $"Không kết nối được PostgreSQL ở {s.Host}:{s.Port}. Kiểm tra địa chỉ, cổng, tường lửa. ({ex.Message})"); }
    }

    private static async Task<object> CanCreateAsync(DatabaseSettings s, string? password)
    {
        await using var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(DatabaseStore.ConnectionString(s, password)) { Database = "postgres", Pooling = false }.ConnectionString);
        try { await c.OpenAsync(); }
        catch (NpgsqlException) { throw new DomainException(ErrorCodes.ValidationFailed, $"Chưa có cơ sở dữ liệu {s.Database} trên máy chủ. Tạo một cơ sở dữ liệu trống tên đó rồi thử lại."); }
        await using var can = new NpgsqlCommand("SELECT rolcreatedb OR rolsuper FROM pg_roles WHERE rolname = current_user", c);
        if (await can.ExecuteScalarAsync() is not true) throw new DomainException(ErrorCodes.ValidationFailed, $"Chưa có cơ sở dữ liệu {s.Database} và tài khoản {s.UserName} không có quyền tạo. Tạo sẵn một cơ sở dữ liệu trống rồi thử lại.");
        return new { exists = false, empty = true, version = c.PostgreSqlVersion.ToString() };
    }
}
