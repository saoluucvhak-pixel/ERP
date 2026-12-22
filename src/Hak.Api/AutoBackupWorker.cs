using System.Globalization;
using System.Security.Cryptography;
using Hak.Application.Backup;
using Hak.Domain.Common;

namespace Hak.Api;

/// <summary>Tình trạng sao lưu tự động (đọc ở Quản trị → Sao lưu).</summary>
public sealed class AutoBackupStatus
{
    public bool Enabled { get; set; }
    public string Reason { get; set; } = "";
    public string Time { get; set; } = "";
    public string? CopyPath { get; set; }
    public int KeepDays { get; set; }
    public bool HasPassphrase { get; set; }
    public DateTime? NextRunLocal { get; set; }
    public DateTime? LastSuccessUtc { get; set; }
    public string? LastFile { get; set; }
    public bool? LastCopyOk { get; set; }
    public string? LastError { get; set; }
    public string? LastWarning { get; set; }
}

/// <summary>Cấu hình nhập trên màn Quản trị. Passphrase trống = giữ mật khẩu đang dùng.</summary>
public sealed record AutoBackupInput(bool Enabled, string Time, int KeepDays, string? CopyPath, string? Passphrase);

/// <summary>
/// Sao lưu TỰ ĐỘNG hằng ngày, cả SQLite và PostgreSQL. Bật ở Quản trị → Sao lưu (lưu trong tệp của máy này, <see cref="AutoBackupStore"/>); chưa lưu ở đó thì đọc cấu hình
/// Hak:AutoBackup:Enabled, Time (HH:mm giờ máy, mặc định 22:00), KeepDays (mặc định 30, luôn giữ ít nhất 7 bản mới nhất), CopyPath (thư mục thứ hai NGOÀI máy này) và mật khẩu ở biến môi trường HAK_BACKUP_PASSPHRASE.
/// Mỗi lần: tạo bản mã hóa → giải mã kiểm tra toàn vẹn (cơ sở dữ liệu + chuỗi nhật ký kiểm toán) → chép sang CopyPath → xóa bản TỰ ĐỘNG quá hạn (không xóa bản làm tay).
/// Máy tắt lúc đến giờ thì chạy bù 2 phút sau khi mở phần mềm. Lỗi thì thử lại sau 30 phút; chỉ lỗi chép thì chỉ chép lại.
/// </summary>
public sealed class AutoBackupWorker(IServiceScopeFactory scopes, IConfiguration config, BackupOptions options, AutoBackupStatus status, IClock clock, ILogger<AutoBackupWorker> log, AutoBackupStore? store = null) : BackgroundService
{
    public const string PassphraseVariable = "HAK_BACKUP_PASSPHRASE";
    private const int KeepAtLeast = 7;
    private readonly SemaphoreSlim gate = new(1, 1);
    private AutoBackupState state = new();
    private string passphrase = "";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try { Configure(); }
        catch (Exception ex) { status.Enabled = false; status.Reason = $"Không đọc được cấu hình sao lưu tự động: {ex.Message}"; log.LogError(ex, "Không đọc được cấu hình sao lưu tự động."); }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false))
        {
            try
            {
                if (status.Enabled && status.NextRunLocal is { } due && DateTime.Now >= due) await RunOnceAsync();
            }
            catch (Exception ex) { log.LogError(ex, "Sao lưu tự động gặp lỗi."); }
        }
    }

    private static bool TryTime(string? text, out TimeOnly time)
        => TimeOnly.TryParseExact(text?.Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public void Configure()
    {
        var saved = store?.Settings;
        state = store?.State ?? new();
        status.Time = saved?.Time ?? config["Hak:AutoBackup:Time"] ?? "22:00";
        var copy = saved is null ? config["Hak:AutoBackup:CopyPath"] : saved.CopyPath;
        status.CopyPath = string.IsNullOrWhiteSpace(copy) ? null : copy;
        status.KeepDays = saved?.KeepDays ?? (int.TryParse(config["Hak:AutoBackup:KeepDays"], out var k) && k >= 1 ? k : 30);
        passphrase = (saved is null ? null : store!.Reveal(saved)) ?? Environment.GetEnvironmentVariable(PassphraseVariable) ?? "";
        status.HasPassphrase = passphrase.Length >= options.MinPassphraseLength;
        (status.LastSuccessUtc, status.LastFile, status.LastCopyOk, status.LastError, status.LastWarning) = (state.LastSuccessUtc, state.LastFile, state.LastCopyOk, state.LastError, state.LastWarning);
        status.NextRunLocal = null;

        status.Reason = !(saved?.Enabled ?? config.GetValue("Hak:AutoBackup:Enabled", false)) ? "Chưa bật."
            : !TryTime(status.Time, out _) ? $"Giờ sao lưu '{status.Time}' không hợp lệ (HH:mm)."
            : !status.HasPassphrase ? $"Chưa có mật khẩu sao lưu từ {options.MinPassphraseLength} ký tự (đặt ở Quản trị → Sao lưu hoặc biến môi trường {PassphraseVariable})."
            : "";
        status.Enabled = status.Reason == "";
        if (status.Enabled && TryTime(status.Time, out var time)) status.NextRunLocal = FirstRun(DateTime.Now, time, state.LastSuccessUtc?.ToLocalTime());
    }

    public static DateTime NextOccurrence(DateTime now, TimeOnly time)
    {
        var today = now.Date + time.ToTimeSpan();
        return today > now ? today : today.AddDays(1);
    }

    /// <summary>Lần chạy đầu sau khi mở phần mềm: đã lỡ giờ gần nhất (máy tắt) hoặc chưa từng chạy thì chạy bù sau 2 phút.</summary>
    public static DateTime FirstRun(DateTime now, TimeOnly time, DateTime? lastSuccess)
    {
        var next = NextOccurrence(now, time);
        return lastSuccess is { } last && last >= next.AddDays(-1) ? next : now.AddMinutes(2);
    }

    /// <summary>Lưu cấu hình từ màn Quản trị (chỉ quản trị hệ thống). Kiểm mọi điều kiện trước khi lưu: sai thì giữ cấu hình cũ.</summary>
    public async Task SaveSettingsAsync(Guid userId, AutoBackupInput input)
    {
        if (store is null) throw new InvalidOperationException("Chưa có nơi lưu cấu hình sao lưu tự động.");
        await gate.WaitAsync();
        try
        {
            using var scope = scopes.CreateScope();
            var svc = scope.ServiceProvider.GetRequiredService<BackupService>();
            await svc.RequireSystemAdminAsync(userId);
            if (!TryTime(input.Time, out var time)) throw Invalid("Giờ sao lưu phải có dạng HH:mm, ví dụ 22:00.");
            if (input.KeepDays is < 1 or > 3650) throw Invalid("Số ngày giữ bản sao lưu phải từ 1 đến 3650.");
            var copy = string.IsNullOrWhiteSpace(input.CopyPath) ? null : input.CopyPath.Trim();
            var pass = string.IsNullOrEmpty(input.Passphrase) ? null : input.Passphrase;
            if (pass is not null && pass.Length < options.MinPassphraseLength) throw Invalid($"Mật khẩu sao lưu phải có ít nhất {options.MinPassphraseLength} ký tự.");
            if (pass is not null && !store.CanStorePassphrase) throw Invalid($"Môi trường này không có khóa chủ nên không lưu được mật khẩu an toàn; đặt mật khẩu bằng biến môi trường {PassphraseVariable}.");
            var old = store.Settings;
            var secret = pass is not null ? store.Protect(pass) : old?.ProtectedPassphrase;
            if (input.Enabled)
            {
                var current = secret is not null ? (pass ?? store.Reveal(old!)) : Environment.GetEnvironmentVariable(PassphraseVariable);
                if ((current?.Length ?? 0) < options.MinPassphraseLength) throw Invalid($"Cần nhập mật khẩu sao lưu (từ {options.MinPassphraseLength} ký tự) để bật.");
                if (copy is not null) RequireWritable(copy);
                await svc.PreflightAsync();
            }
            store.Save(new AutoBackupSettings(input.Enabled, time.ToString("HH:mm", CultureInfo.InvariantCulture), input.KeepDays, copy, secret));
            Configure();
            await svc.RecordAutoConfigAsync(userId, new { input.Enabled, status.Time, status.KeepDays, status.CopyPath, passphraseChanged = pass is not null });
        }
        finally { gate.Release(); }
    }

    private static DomainException Invalid(string message) => new(ErrorCodes.ValidationFailed, message);

    private void RequireWritable(string copy)
    {
        if (!Path.IsPathFullyQualified(copy)) throw Invalid(@"Thư mục chép thêm phải là đường dẫn đầy đủ, ví dụ E:\SaoLuuHAK hoặc \\may-chu\sao-luu.");
        if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(copy)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Directory)), StringComparison.OrdinalIgnoreCase))
            throw Invalid("Thư mục chép thêm trùng với thư mục sao lưu chính; chọn một nơi khác, tốt nhất là ngoài máy này.");
        try
        {
            Directory.CreateDirectory(copy);
            var probe = Path.Combine(copy, $".hak-thu-ghi-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw Invalid($"Không ghi được vào {copy}: {ex.Message}"); }
    }

    /// <summary>Một lần sao lưu: tạo, kiểm tra, chép, dọn. Lần trước chỉ lỗi khâu chép thì chỉ chép lại, trừ khi <paramref name="force"/> (bấm "Chạy ngay") hoặc đã sang kỳ mới.</summary>
    public async Task RunOnceAsync(bool force = false)
    {
        await gate.WaitAsync();
        try
        {
            if (!status.Enabled) throw Invalid($"Sao lưu tự động chưa chạy được: {status.Reason}");
            TryTime(status.Time, out var time);
            try
            {
                var copyOnly = !force && state is { LastCopyOk: false, LastFile: not null, LastSuccessUtc: { } at }
                               && at.ToLocalTime() >= NextOccurrence(clock.UtcNow.ToLocalTime(), time).AddDays(-1) && File.Exists(Path.Combine(options.Directory, state.LastFile));
                if (!copyOnly) await CreateVerifiedAsync();
                var error = status.CopyPath is { } copy ? CopyOut(copy, state.LastFile!) : null;
                state = state with { LastCopyOk = status.CopyPath is null ? null : error is null, LastError = error };
                Prune(options.Directory);
                if (status.CopyPath is { } c && error is null) Prune(c);
                if (error is not null) log.LogWarning("Sao lưu tự động: {Error}", error);
            }
            catch (Exception ex)
            {
                state = state with { LastError = ex.Message };
                log.LogError(ex, "Sao lưu tự động thất bại; thử lại sau 30 phút.");
            }
            (status.LastSuccessUtc, status.LastFile, status.LastCopyOk, status.LastError, status.LastWarning) = (state.LastSuccessUtc, state.LastFile, state.LastCopyOk, state.LastError, state.LastWarning);
            status.NextRunLocal = state.LastError is null ? NextOccurrence(DateTime.Now, time) : DateTime.Now.AddMinutes(30);
            store?.Save(state);
        }
        finally { gate.Release(); }
    }

    private async Task CreateVerifiedAsync()
    {
        using var scope = scopes.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<BackupService>();
        var actor = await svc.ScheduledActorAsync();
        var info = await svc.CreateAsync(actor, passphrase, BackupService.AutoNote);
        // Chưa qua kiểm tra thì chỉ giữ một bản mới nhất: vẫn còn dữ liệu để cứu, nhưng thử lại mỗi 30 phút không làm đầy ổ đĩa.
        var previous = state.LastUnverifiedFile;
        state = state with { LastUnverifiedFile = info.FileName };
        if (previous is not null) TryDelete(Path.Combine(options.Directory, previous));
        var check = await svc.VerifyAsync(actor, info.FileName, passphrase);
        if (!check.IsValid)
        {
            var broken = check.Companies.Where(c => c.BrokenAuditSeq is not null).Select(c => c.CompanyCode).ToList();
            var why = new List<string>();
            if (check.Integrity != "ok") why.Add("cơ sở dữ liệu hỏng");
            if (!check.SystemAuditChainOk) why.Add("chuỗi nhật ký hệ thống bị sửa");
            if (broken.Count > 0) why.Add($"chuỗi nhật ký của {string.Join(", ", broken)} bị sửa");
            if (check.AttachmentProblems is { Count: > 0 } p) why.Add($"{p.Count} tệp đính kèm sai");
            throw new DomainException(ErrorCodes.BackupInvalid, $"Bản sao lưu {info.FileName} không qua kiểm tra: {string.Join("; ", why)}.");
        }
        state = state with
        {
            LastSuccessUtc = clock.UtcNow, LastFile = info.FileName, LastUnverifiedFile = null,
            LastWarning = check.MissingAttachments == 0 ? null : $"{check.MissingAttachments} ảnh / tệp đính kèm có trong sổ nhưng không nằm trên máy này nên không có trong bản sao lưu.",
        };
    }

    /// <summary>Chép ra tên tạm, đọc lại so mã băm rồi mới đổi tên: ngắt giữa chừng không để lại bản trông như đủ. Trả lỗi, null = xong.</summary>
    private string? CopyOut(string copy, string fileName)
    {
        var temp = Path.Combine(copy, fileName + ".dang-chep");
        try
        {
            Directory.CreateDirectory(copy);
            var source = Path.Combine(options.Directory, fileName);
            File.Copy(source, temp, overwrite: true);
            if (!Hash(source).AsSpan().SequenceEqual(Hash(temp))) { TryDelete(temp); return $"Bản chép sang {copy} không giống bản gốc."; }
            File.Move(temp, Path.Combine(copy, fileName), overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { TryDelete(temp); return $"Không chép được sang {copy}: {ex.Message}"; }
    }

    private static byte[] Hash(string path) { using var s = File.OpenRead(path); return SHA256.HashData(s); }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* bị khóa: lần sau */ }
    }

    /// <summary>Xóa bản TỰ ĐỘNG quá KeepDays ngày nhưng luôn giữ ít nhất 7 bản tự động mới nhất. Bản làm tay không bao giờ tự xóa.</summary>
    private void Prune(string directory)
    {
        if (!Directory.Exists(directory)) return;
        var limit = DateTime.UtcNow.AddDays(-status.KeepDays);   // so với giờ ghi tệp của hệ thống tệp, không phải đồng hồ nghiệp vụ
        foreach (var f in Directory.GetFiles(directory, "hak-backup-*.hakbk").Where(IsAutomatic).OrderByDescending(f => f, StringComparer.Ordinal).Skip(KeepAtLeast))
            if (File.GetLastWriteTimeUtc(f) < limit) TryDelete(f);
    }

    private static bool IsAutomatic(string path)
    {
        try { using var s = File.OpenRead(path); return BackupFile.ReadHeader(s).Note == BackupService.AutoNote; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DomainException) { return false; }
    }
}
