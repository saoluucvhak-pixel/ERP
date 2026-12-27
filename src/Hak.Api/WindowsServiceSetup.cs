using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using Hak.Application.Security;
using Hak.Domain.Common;
using Microsoft.Extensions.Hosting.WindowsServices;

namespace Hak.Api;

/// <summary>
/// Chạy như dịch vụ Windows: tự mở khi bật máy, chưa ai đăng nhập cũng chạy. Dịch vụ chạy bằng tài khoản riêng, ít quyền (NT SERVICE\HakErp), nên thư mục dữ liệu được ghi thẳng
/// vào lệnh chạy của dịch vụ: %LOCALAPPDATA% của tài khoản đó khác của người cài, để mặc định thì phần mềm mở ra sổ trống.
/// Cài làm hai bước: quyền trên tệp do chính người đang dùng cấp (họ là chủ tệp), chỉ phần đăng ký dịch vụ mới hỏi quyền quản trị Windows.
/// </summary>
public static class WindowsServiceSetup
{
    public const string Name = ServiceIdentity.Name, DisplayName = "WATER ACCOUNTING OFFLINE ERP", Url = "http://127.0.0.1:5080";

    public static bool IsService { get; } = WindowsServiceHelpers.IsWindowsService();

    /// <summary>Tài khoản cần được cấp quyền trên thư mục này; dịch vụ ra mạng bằng tên của máy.</summary>
    public static string Account(string path) => !IsService ? $"tài khoản Windows đang chạy phần mềm ({Environment.UserName})"
        : path.StartsWith(@"\\", StringComparison.Ordinal) ? $@"tài khoản máy {Environment.UserDomainName}\{Environment.MachineName}$" : $@"tài khoản dịch vụ NT SERVICE\{Name}";

    /// <summary>Dịch vụ dừng với mã khác 0 thì Windows tự mở lại (xem failureflag lúc cài); chạy tay thì không làm gì.</summary>
    public static void AskForRestart(IHostLifetime lifetime) { if (OperatingSystem.IsWindows() && lifetime is ServiceBase service) service.ExitCode = 1; }

    /// <summary>Một tham số trên dòng lệnh Windows; dấu \ đứng trước dấu nháy phải viết đôi.</summary>
    public static string Quote(string arg)
    {
        var b = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { slashes++; continue; }
            b.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return b.Append('\\', slashes * 2).Append('"').ToString();
    }

    public static string CommandLine(string exe, string dataRoot, string? postgresTools)
        => string.Join(' ', new[] { exe, "--Hak:Environment=Production", $"--Hak:DataRoot={dataRoot}", $"--urls={Url}", postgresTools is null ? null : $"--Hak:PostgresToolsPath={postgresTools}" }.OfType<string>().Select(Quote));

    /// <summary>Thêm quyền xem trạng thái, mở, dừng dịch vụ cho người cài, để nâng cấp hay đổi thư mục không phải hỏi quyền quản trị mỗi lần.</summary>
    public static string AllowControl(string sddl, string sid)
    {
        var at = sddl.IndexOf("D:", StringComparison.Ordinal);
        var first = at < 0 ? -1 : sddl.IndexOf('(', at);
        if (first < 0) throw new FormatException("Không đọc được quyền của dịch vụ.");
        var ace = $"(A;;CCLCSWRPWPDTLOCRRC;;;{sid})";
        return sddl.Contains(ace, StringComparison.Ordinal) ? sddl : sddl.Insert(first, ace);
    }

    /// <summary>Biến môi trường riêng của người dùng mà dịch vụ không đọc được; bỏ qua thì dịch vụ mở nhầm dữ liệu. Chỉ trả tên, không trả giá trị.</summary>
    public static string[] UserOnlySettings(IEnumerable<string> names)
        => [.. names.Where(n => (n.StartsWith("Hak__", StringComparison.OrdinalIgnoreCase) || n.StartsWith("HAK_", StringComparison.OrdinalIgnoreCase) || n.Equals("ConnectionStrings__Hak", StringComparison.OrdinalIgnoreCase) || n.Equals("AllowedHosts", StringComparison.OrdinalIgnoreCase))
            && !n.Equals("Hak__DataRoot", StringComparison.OrdinalIgnoreCase) && !n.Equals("Hak__Environment", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>--service-install, --service-remove (người dùng gọi) và --service-apply, --service-delete (bản có quyền quản trị do hai lệnh trên mở). null = không phải các lệnh này.</summary>
    public static int? Run(string[] args, IConfiguration config, string dataDir)
    {
        var command = args.FirstOrDefault(a => a is "--service-install" or "--service-remove" or "--service-apply" or "--service-delete");
        if (command is null) return null;
        Console.OutputEncoding = Encoding.UTF8;
        var report = config["service-result"];
        try
        {
            if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Chỉ cài được dịch vụ trên Windows.");
            var text = command switch
            {
                "--service-install" => Install(config, dataDir),
                "--service-remove" => Remove(),
                "--service-apply" => Apply(config["service-command"] ?? "", config["service-user"] ?? ""),
                _ => Delete(),
            };
            Say(text, error: false);
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception or DomainException or System.ServiceProcess.TimeoutException or ArgumentException or FormatException)
        {
            Say(ex.Message, error: true);
            return 1;
        }

        void Say(string text, bool error)
        {
            (error ? Console.Error : Console.Out).WriteLine(text);
            if (report is not null) File.WriteAllText(report, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));   // bộ cài và bản không có quyền đọc lại từ tệp này
        }
    }

    [SupportedOSPlatform("windows")]
    private static ServiceController? Find() => ServiceController.GetServices().FirstOrDefault(s => s.ServiceName.Equals(Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Lý do không được chạy tay lúc này: dịch vụ đang mở cùng dữ liệu. null = chạy được.</summary>
    public static string? WhyNotByHand(string dataRoot)
    {
        if (IsService || !OperatingSystem.IsWindows()) return null;
        using var service = Find();
        if (service is null || service.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending) return null;
        var command = Microsoft.Win32.Registry.GetValue($@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\{Name}", "ImagePath", null) as string ?? "";
        return command.Contains(Quote($"--Hak:DataRoot={dataRoot}"), StringComparison.OrdinalIgnoreCase)
            ? $"Phần mềm đang chạy như dịch vụ Windows ({Name}) trên cùng dữ liệu. Mở trình duyệt vào {Url}, không chạy thêm bản thứ hai." : null;
    }

    [SupportedOSPlatform("windows")]
    private static string Install(IConfiguration config, string dataDir)
    {
        var root = Path.GetFullPath(Path.GetDirectoryName(dataDir)!);
        if (root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(root)!).DriveType == DriveType.Network)
            throw new InvalidOperationException($"Thư mục dữ liệu {root} nằm trên ổ mạng nên dịch vụ không mở được. Chuyển dữ liệu về ổ của máy này bằng 'Doi thu muc du lieu.cmd' trước.");
        if (UserOnlySettings(Environment.GetEnvironmentVariables(EnvironmentVariableTarget.User).Keys.Cast<string>()) is { Length: > 0 } hidden)
            throw new InvalidOperationException($"Máy này còn thiết lập đặt bằng biến môi trường của riêng tài khoản Windows ({string.Join(", ", hidden)}). Dịch vụ không đọc được các biến này. Đặt lại trong phần mềm ở Quản trị (nơi lưu dữ liệu, sao lưu tự động), xóa các biến đó rồi cài lại.");
        var exists = Find() is not null;
        if (!exists && !Remote.RemoteAccess.PortFree(new Uri(Url).Port)) throw new InvalidOperationException("Phần mềm đang chạy bằng cửa sổ, hoặc cổng 5080 đang bị chương trình khác dùng. Đóng cửa sổ ERP trên thanh tác vụ rồi cài lại.");

        // Khóa tạo sẵn bằng tài khoản người dùng, để gỡ dịch vụ rồi mở bằng biểu tượng vẫn đọc được.
        Directory.CreateDirectory(dataDir);
        SecretProtector.LoadOrCreateKey(null, Path.Combine(dataDir, "secret.key"));
        SecretProtector.LoadOrCreateKey(null, Path.Combine(dataDir, "direct-access.key"));
        var me = WindowsIdentity.GetCurrent().User!;
        Allow(dataDir, FileSystemRights.Modify, me);
        foreach (var file in new DirectoryInfo(dataDir).EnumerateFiles()) AllowProtected(file, me);
        Allow(AppContext.BaseDirectory, FileSystemRights.ReadAndExecute, me);
        var tools = config["Hak:PostgresToolsPath"] ?? OwnPostgresTools();
        if (tools is not null) Allow(tools.EndsWith("bin", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(tools)! : tools, FileSystemRights.ReadAndExecute, me);
        var notes = Outside(dataDir, me);

        var command = CommandLine(Environment.ProcessPath!, root, tools);
        var done = IsElevated() ? Apply(command, me.Value) : Elevated("--service-apply", $"--service-command={command}", $"--service-user={me.Value}");
        return string.Join(Environment.NewLine, notes.Prepend(done));
    }

    /// <summary>Thư mục người dùng chọn nằm ngoài thư mục dữ liệu: tệp đính kèm dùng chung, nơi chép bản sao lưu. Cấp được thì cấp, không thì nói rõ phải cấp cho ai.</summary>
    [SupportedOSPlatform("windows")]
    private static List<string> Outside(string dataDir, SecurityIdentifier me)
    {
        var notes = new List<string>();
        foreach (var (what, path) in new[] { ("tệp đính kèm", new DatabaseStore(Path.Combine(dataDir, "database.json")).Read()?.AttachmentsPath), ("chép bản sao lưu", new AutoBackupStore(Path.Combine(dataDir, "auto-backup.json"), MasterKey.None).Settings?.CopyPath) })
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) { notes.Add($@"Thư mục {what} {path} ở máy khác: cấp quyền đọc, ghi cho tài khoản máy {Environment.UserDomainName}\{Environment.MachineName}$ ở máy chia sẻ."); continue; }
            try
            {
                if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).DriveType == DriveType.Network) { notes.Add($@"Thư mục {what} {path} là ổ mạng gắn riêng cho bạn, dịch vụ không thấy. Khai lại bằng đường dẫn \\máy\thư mục."); continue; }
                Allow(path, FileSystemRights.Modify, me);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { notes.Add($@"Chưa cấp được quyền cho dịch vụ trên thư mục {what} {path}. Cấp quyền sửa cho NT SERVICE\{Name}."); }
        }
        return notes;
    }

    private static string? OwnPostgresTools()
    {
        var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HAK");
        return Directory.Exists(home) ? Directory.EnumerateDirectories(home).Select(d => Path.Combine(d, "pgsql", "bin")).Where(d => File.Exists(Path.Combine(d, "pg_dump.exe"))).Order(StringComparer.OrdinalIgnoreCase).LastOrDefault() : null;
    }

    [SupportedOSPlatform("windows")]
    private static void Allow(string folder, FileSystemRights rights, SecurityIdentifier me)
    {
        var dir = new DirectoryInfo(folder);
        var acl = dir.GetAccessControl(AccessControlSections.Access);
        const InheritanceFlags down = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(ServiceIdentity.Sid), rights, down, PropagationFlags.None, AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.FullControl, down, PropagationFlags.None, AccessControlType.Allow));   // tệp do dịch vụ tạo, người dùng vẫn mở được
        dir.SetAccessControl(acl);
    }

    /// <summary>Tệp khóa không thừa hưởng quyền của thư mục nên phải cấp riêng.</summary>
    [SupportedOSPlatform("windows")]
    private static void AllowProtected(FileInfo file, SecurityIdentifier me)
    {
        var acl = file.GetAccessControl(AccessControlSections.Access);
        if (!acl.AreAccessRulesProtected) return;
        foreach (var who in new[] { new SecurityIdentifier(ServiceIdentity.Sid), me }) acl.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl, AccessControlType.Allow));
        file.SetAccessControl(acl);
    }

    [SupportedOSPlatform("windows")]
    private static bool IsElevated() => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    [SupportedOSPlatform("windows")]
    private static string Elevated(string command, params string[] args)
    {
        // Lệnh không có giá trị phải đứng cuối: bộ đọc tham số lấy từ kế tiếp làm giá trị của nó.
        var report = Path.Combine(Path.GetTempPath(), $"erp-dich-vu-{Guid.NewGuid():N}.txt");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, Arguments = string.Join(' ', args.Append($"--service-result={report}").Append(command).Select(Quote)) };
        try
        {
            using var p = Process.Start(start)!;
            p.WaitForExit();
            var text = File.Exists(report) ? File.ReadAllText(report) : $"Không nhận được kết quả (mã {p.ExitCode}).";
            return p.ExitCode == 0 ? text : throw new InvalidOperationException(text);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { throw new InvalidOperationException("Bạn chưa đồng ý cấp quyền quản trị Windows nên chưa đổi gì."); }
        finally { File.Delete(report); }
    }

    [SupportedOSPlatform("windows")]
    private static string Apply(string command, string user)
    {
        // Chạy bằng quyền quản trị: chỉ nhận lệnh trỏ tới chính chương trình này.
        if (!command.StartsWith(Quote(Environment.ProcessPath!) + " ", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Lệnh cài dịch vụ không hợp lệ.");
        var sid = new SecurityIdentifier(user).Value;
        var exists = Find() is not null;
        if (exists) Stop();
        Sc([exists ? "config" : "create", Name, "binPath=", command, "start=", "auto", "obj=", $@"NT SERVICE\{Name}", "DisplayName=", DisplayName]);
        Sc(["description", Name, "Máy chủ kế toán. Tự chạy khi bật máy, kể cả khi chưa ai đăng nhập Windows."]);
        Sc(["failure", Name, "reset=", "86400", "actions=", "restart/5000/restart/15000/restart/60000"]);
        Sc(["failureflag", Name, "1"]);   // cả khi phần mềm tự dừng để áp dụng thiết lập mới
        Sc(["sdset", Name, AllowControl(Sc(["sdshow", Name]).Trim(), sid)]);
        if (!EventLog.SourceExists(Name)) EventLog.CreateEventSource(Name, "Application");   // tài khoản ít quyền không tự tạo được
        using var service = Find()!;
        service.Start();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
        for (var wait = Stopwatch.StartNew(); wait.Elapsed < TimeSpan.FromSeconds(120); Thread.Sleep(1000))
        {
            try { if (http.GetAsync($"{Url}/api/health").GetAwaiter().GetResult().IsSuccessStatusCode) return "Đã cài dịch vụ Windows. Phần mềm tự chạy khi bật máy."; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { /* chưa mở cổng */ }
        }
        throw new InvalidOperationException($"Đã cài dịch vụ {Name} nhưng phần mềm chưa trả lời. Xem lý do ở Event Viewer → Windows Logs → Application.");
    }

    [SupportedOSPlatform("windows")]
    private static string Remove() => Find() is null ? "Máy này chưa cài dịch vụ." : IsElevated() ? Delete() : Elevated("--service-delete");

    [SupportedOSPlatform("windows")]
    private static string Delete()
    {
        if (Find() is null) return "Máy này chưa cài dịch vụ.";
        Stop();
        Sc(["delete", Name]);
        return "Đã gỡ dịch vụ. Dữ liệu giữ nguyên; mở phần mềm bằng biểu tượng như trước.";
    }

    [SupportedOSPlatform("windows")]
    private static void Stop()
    {
        using var service = Find()!;
        if (service.Status == ServiceControllerStatus.Stopped) return;
        if (service.Status != ServiceControllerStatus.StopPending) service.Stop();
        service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(60));
    }

    private static string Sc(string[] args)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe")) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0 ? output : throw new InvalidOperationException($"Windows từ chối lệnh dịch vụ ({args[0]}, mã {p.ExitCode}): {output.Trim()}");
    }
}

/// <summary>Việc phải xong trước khi mở cổng (nâng cấp cơ sở dữ liệu…). Chạy sau khi đã báo với Windows là dịch vụ đang khởi động: làm trước đó mà quá 30 giây thì Windows coi là hỏng.</summary>
public sealed class StartupWork : IHostedService
{
    public Func<Task>? Work { get; set; }
    public Task StartAsync(CancellationToken stop) => Work?.Invoke() ?? Task.CompletedTask;
    public Task StopAsync(CancellationToken stop) => Task.CompletedTask;
}
