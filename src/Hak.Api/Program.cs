using Hak.Api;
using Hak.Api.Remote;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Banking;
using Hak.Application.Common;
using Hak.Application.Cycles;
using Hak.Application.Exchange;
using Hak.Application.Inventory;
using Hak.Application.Rules;
using Hak.Application.Settlement;
using Hak.Application.Security;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Common;

// Dịch vụ Windows chạy ở thư mục System32: phải chỉ rõ nơi có appsettings.json và wwwroot. Chạy tay thì giữ nguyên thư mục đang đứng.
var builder = WindowsServiceSetup.IsService ? WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory }) : WebApplication.CreateBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = WindowsServiceSetup.Name);   // chỉ có tác dụng khi Windows mở như dịch vụ
builder.Services.AddSingleton<StartupWork>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<StartupWork>());   // đứng trước mọi việc nền khác

// Không khai báo Hak:Environment = mặc định của HakRuntimeOptions (Production, an toàn khi quên cấu hình): chạy HAK.exe trực tiếp trên dữ liệu
// thật vẫn chặn ghi sổ khi chế độ kế toán chưa xác minh. Development / Test phải bật tường minh (--Hak:Environment=Development, launchSettings, test host).
var runtime = new HakRuntimeOptions();
if (builder.Configuration["Hak:Environment"] is { Length: > 0 } configuredEnvironment) runtime.Environment = configuredEnvironment;

// Storage (docs/02 ADR-04): Sqlite = one machine (default); PostgreSQL = LAN server mode. The PostgreSQL connection string comes
// from ConnectionStrings:Hak (environment variable ConnectionStrings__Hak or a protected settings file), never from the repository.
// Thư mục dữ liệu: Hak:DataRoot (chị tự chọn, ví dụ D:\HAK-DuLieu) thì dữ liệu nằm ở <DataRoot>\<môi trường>; không đặt thì %LOCALAPPDATA%\HAK\<môi trường>.
// CSDL, ảnh đính kèm, bản sao lưu và khóa chủ (secret.key) cùng nằm ở đây; từng đường dẫn vẫn ghi đè riêng được (DatabasePath, AttachmentsPath, BackupPath, SecretKeyFile).
// Gỡ chương trình KHÔNG xóa thư mục này.
var dataDir = !string.IsNullOrWhiteSpace(builder.Configuration["Hak:DataRoot"])
    ? Path.Combine(Path.GetFullPath(builder.Configuration["Hak:DataRoot"]!), runtime.Environment)
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HAK", runtime.Environment);
if (WindowsServiceSetup.Run(args, builder.Configuration, dataDir) is { } serviceExit) return serviceExit;
// Loại cơ sở dữ liệu: khai bằng Hak:Provider hoặc Hak:DatabasePath thì theo đó; không khai thì theo lựa chọn ở Quản trị → Cơ sở dữ liệu (database.json cạnh dữ liệu); chưa chọn thì SQLite.
var databaseStore = new DatabaseStore(builder.Configuration["Hak:DatabaseSettingsFile"] ?? Path.Combine(dataDir, "database.json"));
var databaseByConfiguration = builder.Configuration["Hak:Provider"] is { Length: > 0 } || builder.Configuration["Hak:DatabasePath"] is { Length: > 0 };
var saved = databaseStore.Read();
var chosen = databaseByConfiguration ? null : saved;
var provider = builder.Configuration["Hak:Provider"] is { Length: > 0 } declared ? declared : chosen?.Provider ?? "Sqlite";
var usePostgres = provider.Equals("PostgreSQL", StringComparison.OrdinalIgnoreCase) || provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase);
if (!usePostgres && !provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException($"Hak:Provider '{provider}' không hợp lệ (Sqlite | PostgreSQL).");
// Mở trực tiếp: tệp "Chay HAK.cmd" gọi HAK.exe --direct-ticket để lấy vé một lần. Chỉ đọc (hoặc tạo) tệp khóa của tài khoản Windows đang chạy, không mở CSDL.
var directKeyFile = builder.Configuration["Hak:DirectKeyFile"] ?? Path.Combine(dataDir, "direct-access.key");
if (args.Contains("--direct-ticket"))
{
    if (usePostgres) return 0;
    Console.WriteLine(DirectAccess.CreateTicket(new DirectAccess(directKeyFile).Key(create: true)!, DateTime.UtcNow));
    return 0;
}
// Khóa chủ mã hóa bí mật trong CSDL (khóa trao đổi): Hak:SecretKey (base64 32 byte, nên đặt bằng biến môi trường), hoặc tệp secret.key
// cạnh thư mục dữ liệu. Phải sao lưu RIÊNG khỏi CSDL; mất khóa chủ thì phải cấp lại khóa trao đổi.
var secretKeyFile = builder.Configuration["Hak:SecretKeyFile"] ?? Path.Combine(dataDir, "secret.key");
var masterKey = runtime.Environment != "Test" || builder.Configuration["Hak:SecretKey"] is not null
    ? new MasterKey(SecretProtector.LoadOrCreateKey(builder.Configuration["Hak:SecretKey"], secretKeyFile))
    : MasterKey.None;
builder.Services.AddSingleton(masterKey);
if (args.Contains("--database-connection")) return await DatabaseConnection.RunLocalAsync(databaseStore, databaseByConfiguration, masterKey, new SystemClock());
var recovering = args.Contains("--reset-admin-password");
if (!recovering && runtime.IsProduction && WindowsServiceSetup.WhyNotByHand(Path.GetDirectoryName(dataDir)!) is { } running) { Console.OutputEncoding = System.Text.Encoding.UTF8; Console.Error.WriteLine(running); return 4; }
// Mở cho mạng nội bộ hoặc internet: chọn ở Quản trị → Truy cập từ xa (remote-access.json cạnh dữ liệu). Mặc định chỉ máy này.
var localUrls = builder.Configuration["urls"] ?? "";
var remote = new RemoteAccess(builder.Configuration["Hak:RemoteAccess:Folder"] ?? dataDir, masterKey, builder.Configuration.GetValue("Hak:RemoteAccess:HttpPort", 80));
remote.Listen(builder, runtime.IsProduction && builder.Configuration.GetValue("Hak:RequireTlsForLan", false));
builder.Services.AddSingleton(remote);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = RequestLimits.Default);   // đường nhận tệp lớn khai riêng bằng LargeBody()
builder.Services.AddSingleton<CertificateWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<CertificateWorker>());
string storage;
if (usePostgres)
{
    var cs = chosen is null ? builder.Configuration.GetConnectionString("Hak") : DatabaseStore.ConnectionString(chosen, chosen.ProtectedPassword is null ? null : masterKey.Reveal(chosen.ProtectedPassword));
    if (string.IsNullOrWhiteSpace(cs))
        throw new InvalidOperationException("Hak:Provider=PostgreSQL cần chuỗi kết nối ConnectionStrings:Hak (biến môi trường ConnectionStrings__Hak).");
    var csb = new Npgsql.NpgsqlConnectionStringBuilder(cs);
    if (runtime.IsProduction && csb.SslMode is Npgsql.SslMode.Disable)
        throw new InvalidOperationException("Production trên mạng LAN không được tắt SSL tới PostgreSQL (SslMode=Disable).");
    storage = $"PostgreSQL {csb.Host}:{csb.Port}/{csb.Database}";   // never log the password
    builder.Services.AddScoped(_ => new HakDbContext(HakDb.PostgresOptions(cs)));
}
else
{
    var dbPath = builder.Configuration["Hak:DatabasePath"] ?? Path.Combine(dataDir, chosen?.SqliteFile ?? "hak.db");
    // Đã chuyển sang tệp này mà tệp không còn thì dừng: tự tạo tệp trống sẽ khiến người dùng tưởng mất hết số liệu.
    if (chosen?.SqliteFile is not null && !File.Exists(dbPath)) throw new InvalidOperationException($"Không thấy tệp dữ liệu {dbPath}. Khôi phục tệp này rồi mở lại phần mềm.");
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
    storage = $"SQLite {dbPath}";
    builder.Services.AddScoped(_ => new HakDbContext(HakDb.SqliteOptions(dbPath)));
}

builder.Services.AddSingleton(databaseStore);
builder.Services.AddSingleton<DatabaseMoveGate>();
var attachmentsRoot = builder.Configuration["Hak:AttachmentsPath"] ?? saved?.AttachmentsPath   // thư mục dùng chung chọn ở Quản trị
                      ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(builder.Configuration["Hak:DatabasePath"] ?? Path.Combine(dataDir, "hak.db"))) ?? AppContext.BaseDirectory, "attachments");
builder.Services.AddSingleton(new Hak.Application.Attachments.AttachmentStore(attachmentsRoot));
builder.Services.AddSingleton(new KeyLocation(secretKeyFile, builder.Configuration["Hak:SecretKey"] is { Length: > 0 }));
builder.Services.AddSingleton(new DatabaseLocation(usePostgres ? "PostgreSQL" : "SQLite", storage[(storage.IndexOf(' ') + 1)..], databaseByConfiguration, dataDir, attachmentsRoot, builder.Configuration["Hak:AttachmentsPath"] is { Length: > 0 }));
builder.Services.AddHakApplicationServices();   // ServiceRegistration.cs
builder.Services.AddSingleton(runtime);
// Hóa đơn điện tử (docs/12): mặc định KHÔNG có nhà cung cấp (không phát hành được). "Simulated" chỉ bật được ở Development / Test và giả lập toàn bộ (không ký số thật).
var einvoiceProvider = builder.Configuration["Hak:EInvoice:Provider"] ?? "None";
if (einvoiceProvider.Equals("Simulated", StringComparison.OrdinalIgnoreCase))
{
    if (runtime.IsProduction) throw new InvalidOperationException("Hak:EInvoice:Provider=Simulated chỉ dùng ở Development / Test, không dùng cho hóa đơn thật.");
    builder.Services.AddSingleton<Hak.Application.EInvoice.IEInvoiceProvider, Hak.Application.EInvoice.SimulatedEInvoiceProvider>();
}
else if (einvoiceProvider.Equals("None", StringComparison.OrdinalIgnoreCase)) builder.Services.AddSingleton<Hak.Application.EInvoice.IEInvoiceProvider, Hak.Application.EInvoice.NullEInvoiceProvider>();
else throw new InvalidOperationException($"Hak:EInvoice:Provider '{einvoiceProvider}' chưa có bộ chuyển đổi (None | Simulated).");
builder.Services.AddHostedService<EInvoiceWorker>();
builder.Services.AddSingleton<IdempotencyCleanupWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<IdempotencyCleanupWorker>());
builder.Services.AddSingleton<AttachmentCleanupWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AttachmentCleanupWorker>());
builder.Services.AddSingleton<AutoBackupStatus>();
builder.Services.AddSingleton(sp => new AutoBackupStore(builder.Configuration["Hak:AutoBackup:SettingsFile"] ?? Path.Combine(dataDir, "auto-backup.json"), sp.GetRequiredService<MasterKey>()));
builder.Services.AddSingleton<AutoBackupWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AutoBackupWorker>());
builder.Services.AddSingleton(new Hak.Application.EInvoice.EInvoiceOptions(builder.Configuration["Hak:EInvoice:TemplateCode"] ?? "1"));
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton(new Hak.Application.Backup.BackupOptions
{
    Directory = builder.Configuration["Hak:BackupPath"] ?? Path.Combine(dataDir, "backups"),
    PostgresToolsDirectory = builder.Configuration["Hak:PostgresToolsPath"],
    MaxUnpackedBytes = builder.Configuration.GetValue("Hak:Backup:MaxUnpackedGigabytes", 200L) * 1024 * 1024 * 1024,
});
// Giới hạn tần suất đăng nhập theo IP (chặn dò mật khẩu/tên đăng nhập hàng loạt; khóa theo tài khoản vẫn giữ nguyên). 0 = tắt.
var loginLimit = builder.Configuration.GetValue("Hak:LoginRateLimitPerMinute", 30);
if (loginLimit > 0)
    builder.Services.AddRateLimiter(o =>
    {
        o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        o.AddPolicy("login", http => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            LanSecurity.ClientKey(http.Connection.RemoteIpAddress),
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = loginLimit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    });
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new DecimalAsStringConverter()));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new DateInRangeConverter()));

// Chế độ mở trực tiếp không dùng cho máy chủ mạng: PostgreSQL, hoặc đang nghe trên địa chỉ ngoài máy này.
var reverseProxy = ReverseProxy.Options(builder.Configuration);
builder.Services.AddSingleton(sp => new DirectAccess(directKeyFile, () =>
    reverseProxy is not null ? "Máy chủ chạy sau proxy phục vụ nhiều máy nên phải đăng nhập bằng tài khoản."
    : remote.Settings.IsOpen ? "Phần mềm đang chọn cho máy khác vào (Quản trị → Truy cập từ xa) nên phải đăng nhập bằng tài khoản."
    : usePostgres ? "Máy chủ dùng PostgreSQL phục vụ nhiều máy nên phải đăng nhập bằng tài khoản."
    : (sp.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?.Addresses ?? []).Any(LanSecurity.IsLan)
        ? "Máy chủ đang cho máy khác trong mạng truy cập nên phải đăng nhập bằng tài khoản." : null));

var app = builder.Build();
// SEC2-03: cảnh báo (hoặc từ chối, nếu Hak:RequireTlsForLan=true ở Production) khi nghe HTTP thuần trên địa chỉ không phải loopback.
{
    var listening = (localUrls + (remote.Listening && !remote.Settings.UsesHttps ? $";http://*:{remote.Settings.Port}" : "")).Split(';', StringSplitOptions.RemoveEmptyEntries);
    var insecureLan = LanSecurity.InsecureLanUrls(listening);
    if (insecureLan.Count > 0)
    {
        if (runtime.IsProduction && string.Equals(builder.Configuration["Hak:RequireTlsForLan"], "true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Hak:RequireTlsForLan=true: không cho nghe HTTP thuần trên {string.Join(", ", insecureLan)}. Cấu hình HTTPS (chứng chỉ) hoặc chạy sau proxy có TLS.");
        app.Logger.LogWarning("Đang nghe HTTP thuần trên {Urls}: mật khẩu và token đi dạng rõ trong mạng. Nên dùng HTTPS (docs/08).", string.Join(", ", insecureLan));
    }
}

async Task PrepareAsync()
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<HakDbContext>();
    try { HakDb.Migrate(db); }
    catch (Exception ex) when (usePostgres && (ex as Npgsql.NpgsqlException ?? ex.GetBaseException() as Npgsql.NpgsqlException ?? ex.InnerException as Npgsql.NpgsqlException) is { } pg)
    {
        var why = pg is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.InvalidPassword or Npgsql.PostgresErrorCodes.InvalidAuthorizationSpecification }
            ? "máy chủ từ chối tài khoản hoặc mật khẩu. Nếu mật khẩu PostgreSQL vừa đổi, chạy 'Doi ket noi PostgreSQL.cmd' trên máy này" : "kiểm tra máy chủ PostgreSQL đang chạy, địa chỉ, cổng và tường lửa";
        throw new InvalidOperationException($"Không mở được {storage}: {why}.", ex);
    }
    await scope.ServiceProvider.GetRequiredService<SetupService>().EnsureReferenceDataAsync();
    var upgraded = await SecretProtector.UpgradeStoredKeysAsync(db, masterKey);
    if (upgraded > 0) app.Logger.LogInformation("Đã mã hóa {Count} khóa trao đổi đang lưu dạng thường.", upgraded);
    // SEC-01: xóa bí mật mà bản cũ đã lưu vào bảng chống gửi trùng; khóa trao đổi bị lộ được đánh dấu để cấp lại (docs/08).
    var purged = await IdempotencySecretPurge.RunAsync(db, scope.ServiceProvider.GetRequiredService<Hak.Application.Audit.AuditService>());
    if (purged.Deleted > 0)
        app.Logger.LogWarning("Đã xóa {Count} bản ghi chống gửi trùng chứa bí mật; {Keys} khóa trao đổi cần cấp lại (màn Lương → Khóa trao đổi dữ liệu).",
            purged.Deleted, purged.ExposedExchangeKeyIds.Count);
    // SEC-09: neo mọi chuỗi nhật ký tại điểm cuối hiện có (ký bằng khóa chủ); từ đây bản ghi mới đều có khóa.
    var anchors = await scope.ServiceProvider.GetRequiredService<Hak.Application.Audit.AuditService>().EnsureAnchorsAsync();
    if (anchors > 0) app.Logger.LogInformation("Đã neo {Count} chuỗi nhật ký kiểm toán vào khóa chủ.", anchors);
}

// Local administrator recovery (docs/08 §8): Hak.Api.exe --reset-admin-password <user>; the password is typed twice, never echoed.
if (recovering)
{
    await PrepareAsync();
    using var scope = app.Services.CreateScope();
    var at = Array.IndexOf(args, "--reset-admin-password");
    Console.OutputEncoding = System.Text.Encoding.UTF8;
    if (at + 1 >= args.Length || Console.IsInputRedirected) { Console.Error.WriteLine("Dùng: Hak.Api.exe --reset-admin-password <tên đăng nhập> (chạy trong cửa sổ dòng lệnh)."); return 2; }
    var first = ConsoleSecret.Read("Mật khẩu mới: ");
    if (first != ConsoleSecret.Read("Nhập lại: ")) { Console.Error.WriteLine("Hai lần nhập không khớp."); return 1; }
    try
    {
        await scope.ServiceProvider.GetRequiredService<SetupService>().RecoverAdminPasswordAsync(args[at + 1], first);
        Console.WriteLine("Đã đặt lại mật khẩu và mở khóa. Hành động đã ghi vào nhật ký kiểm toán.");
        return 0;
    }
    catch (DomainException ex) { Console.Error.WriteLine($"{ex.Code}: {ex.Message}"); return 1; }
}
app.Services.GetRequiredService<StartupWork>().Work = PrepareAsync;
app.Lifetime.ApplicationStopped.Register(remote.Dispose);

// Đứng trước mọi bước dùng địa chỉ máy khách hoặc giao thức (HSTS, giới hạn đăng nhập, nhật ký).
if (reverseProxy is not null) app.UseForwardedHeaders(reverseProxy);

app.Use(async (http, next) => { if (!await remote.HandleAsync(http)) await next(); });

var webRoot = builder.Configuration["Hak:WebRoot"] ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");
var appBuild = AppBuild.Read(webRoot);

// Header bảo mật cho mọi chế độ (API và giao diện đóng gói). HSTS chỉ gửi khi truy cập qua HTTPS (Production).
if (runtime.IsProduction) app.UseHsts();
app.Use(async (http, next) =>
{
    var h = http.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Content-Security-Policy"] = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'";
    if (http.Request.Path.StartsWithSegments("/api")) h[AppBuild.Header] = appBuild;
    if (http.Request.Path.StartsWithSegments("/api")) h["Cache-Control"] = "no-store";   // dữ liệu kế toán / lương không để trình duyệt hay proxy lưu; tệp đính kèm tự đặt Cache-Control riêng
    await next();
});
if (loginLimit > 0) app.UseRateLimiter();

// Packaged mode (docs/08): the API also serves the built web UI from wwwroot beside the executable (or Hak:WebRoot), same origin,
// so the browser needs no proxy. Development keeps using the Vite dev server.
if (File.Exists(Path.Combine(webRoot, "index.html")))
{
    var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.GetFullPath(webRoot));
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
    // Tệp trong assets mang mã băm trong tên nên giữ mãi được; các tệp còn lại (index.html, sw.js) phải hỏi lại máy chủ, nếu không trình duyệt chạy tiếp giao diện của bản cũ.
    app.UseStaticFiles(new StaticFileOptions { FileProvider = files, OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = c.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache" });
    app.MapFallback(async http =>
    {
        // Gói giao diện của bản cũ không còn sau khi nâng cấp: trả 404, không trả trang chủ dưới tên một tệp mã.
        if (http.Request.Path.StartsWithSegments("/api") || http.Request.Path.StartsWithSegments("/assets")) { http.Response.StatusCode = StatusCodes.Status404NotFound; return; }
        http.Response.Headers.CacheControl = "no-cache";
        http.Response.ContentType = "text/html; charset=utf-8";
        await http.Response.SendFileAsync(files.GetFileInfo("index.html"));
    });
}

app.Use((http, next) => RequestLimits.Guard(http, next));
app.UseMiddleware<DomainExceptionMiddleware>();
app.Use((http, next) => DateInRangeConverter.GuardQuery(http, next));
app.Use((http, next) => { http.RequestServices.GetRequiredService<DatabaseMoveGate>().Check(http.Request); return next(http); });
app.UseMiddleware<RequireSessionMiddleware>();   // mọi /api/* (trừ danh sách trắng) cần phiên hợp lệ, kiểm trước khi mở giao dịch
app.UseMiddleware<IdempotencyMiddleware>();   // trong DomainExceptionMiddleware: lỗi nghiệp vụ hoàn tác giao dịch rồi mới thành mã HTTP
app.MapHakEndpoints();
app.MapAdminEndpoints();
app.MapAccountEndpoints();
app.MapImportEndpoints();
app.MapPhase2Endpoints();
app.MapBankingEndpoints();
app.MapCycleEndpoints();
app.MapInventoryEndpoints();
app.MapLandedCostEndpoints();
app.MapDrynessEndpoints();
app.MapTradeEndpoints();
app.MapVatEndpoints();
app.MapTaxEndpoints();
app.MapBookEndpoints();
app.MapFormRecordEndpoints();
app.MapAssetEndpoints();
app.MapContractEndpoints();
app.MapAdvanceEndpoints();
app.MapNumberingEndpoints();
app.MapGroupEndpoints();
app.MapAttachmentEndpoints();
app.MapSalesApprovalEndpoints();
app.MapServiceAcceptanceEndpoints();
app.MapPaymentDiscountEndpoints();
app.MapDiscountEndpoints();
app.MapEInvoiceEndpoints();
app.MapEquityEndpoints();
app.MapFxEndpoints();
app.MapPrintEndpoints();
app.MapLoanEndpoints();
app.MapPayrollEndpoints();
app.MapProductionEndpoints();
app.MapBackupEndpoints();
app.MapDatabaseEndpoints();
app.MapRemoteAccessEndpoints();
app.MapIntegrationEndpoints();
app.MapReportEngineEndpoints();
app.MapRegimeEndpoints();
app.MapReconciliationEndpoints();
app.MapManagementEndpoints();
app.MapSectorTaxEndpoints();
app.MapQuickSearchEndpoints();
app.Logger.LogInformation("HAK API started. Environment={Env} Storage={Storage}", runtime.Environment, storage);
app.Run();
return 0;

public partial class Program;

internal static class ConsoleSecret
{
    /// <summary>Reads a line from the console without echoing it.</summary>
    public static string Read(string prompt)
    {
        Console.Write(prompt);
        var sb = new System.Text.StringBuilder();
        for (ConsoleKeyInfo k; (k = Console.ReadKey(intercept: true)).Key != ConsoleKey.Enter;)
        {
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; }
            else if (!char.IsControl(k.KeyChar)) sb.Append(k.KeyChar);
        }
        Console.WriteLine();
        return sb.ToString();
    }
}
