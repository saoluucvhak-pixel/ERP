using System.Globalization;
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
    /// <summary>Lần gần nhất bản lịch đạt đủ: CSDL và hồ sơ đính kèm (ERP 24).</summary>
    public DateTime? LastFullUtc { get; set; }
    public string? LastFullFile { get; set; }
    /// <summary>Lần gần nhất chép ra ngoài đã đọc lại khớp dấu vết kiểm tra.</summary>
    public DateTime? LastCopyVerifiedUtc { get; set; }
    /// <summary>Cảnh báo về nơi chép (cùng ổ với thư mục chính, không phải nơi độc lập).</summary>
    public string? CopyWarning { get; set; }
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

    private void Publish()
    {
        (status.LastSuccessUtc, status.LastFile, status.LastCopyOk, status.LastError, status.LastWarning) = (state.LastSuccessUtc, state.LastFile, state.LastCopyOk, state.LastError, state.LastWarning);
        (status.LastFullUtc, status.LastFullFile, status.LastCopyVerifiedUtc) = (state.LastFullUtc, state.LastFullFile, state.LastCopyVerifiedUtc);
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
        status.CopyWarning = status.CopyPath is { } cp ? SameVolumeWarning(cp) : null;
        Publish();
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
            // Lưu lại cấu hình = người quản trị xác nhận nơi chép hiện tại: nhận lại tệp đánh dấu ở đó (hoặc ghi mới ở lần chép tới).
            store.CopyTargetId = null;
            Configure();
            await svc.RecordAutoConfigAsync(userId, new { input.Enabled, status.Time, status.KeepDays, status.CopyPath, passphraseChanged = pass is not null });
        }
        finally { gate.Release(); }
    }

    private static DomainException Invalid(string message) => new(ErrorCodes.ValidationFailed, message);

    private static readonly StringComparison PathCase = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private static string Full(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
    private static bool Inside(string child, string parent) => Full(child).StartsWith(Full(parent) + Path.DirectorySeparatorChar, PathCase);

    private void RequireWritable(string copy)
    {
        if (!Path.IsPathFullyQualified(copy)) throw Invalid(@"Thư mục chép thêm phải là đường dẫn đầy đủ, ví dụ E:\SaoLuuHAK hoặc \\may-chu\sao-luu.");
        if (string.Equals(Full(copy), Full(options.Directory), PathCase))
            throw Invalid("Thư mục chép thêm trùng với thư mục sao lưu chính; chọn một nơi khác, tốt nhất là ngoài máy này.");
        if (Inside(copy, options.Directory) || Inside(options.Directory, copy))
            throw Invalid("Thư mục chép thêm không được nằm trong thư mục sao lưu chính hoặc chứa thư mục đó; chọn một nơi riêng, tốt nhất là ngoài máy này.");
        try
        {
            Directory.CreateDirectory(copy);
            var probe = Path.Combine(copy, $".hak-thu-ghi-{Guid.NewGuid():N}");
            using (var f = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) f.Flush(flushToDisk: true);
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw Invalid($"Không ghi được vào {copy}: {ex.Message}"); }
    }

    /// <summary>Hai đường dẫn khác nhau chưa chắc là hai ổ độc lập: cùng gốc ổ (cùng chữ ổ, không phải ổ mạng) thì cảnh báo.</summary>
    private string? SameVolumeWarning(string copy)
    {
        try
        {
            var a = Path.GetPathRoot(Full(copy)); var b = Path.GetPathRoot(Full(options.Directory));
            if (string.IsNullOrEmpty(a) || a.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            return string.Equals(a, b, PathCase) && OperatingSystem.IsWindows()
                ? $"Thư mục chép {copy} cùng ổ {a} với thư mục sao lưu chính: hỏng ổ là mất cả hai. Nên chép sang ổ USB, ổ mạng hoặc máy khác." : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException) { return null; }
    }

    private const string CopyMarker = ".hak-copy-target.json";

    /// <summary>
    /// Tệp đánh dấu nơi chép: lần đầu chép thì ghi mã nơi chép vào thư mục và vào cấu hình máy; các lần sau thư mục phải còn đúng tệp đánh dấu đó,
    /// nếu không thì có thể đang gắn nhầm ổ khác cùng chữ ổ hoặc ổ ngoài mới, nên dừng chép và báo (dữ liệu đã có ở nơi chép cũ không bị đụng).
    /// </summary>
    private CopyError? CheckCopyTarget(string copy)
    {
        if (store is null) return null;
        var marker = Path.Combine(copy, CopyMarker);
        string? found = null;
        try { if (File.Exists(marker)) found = System.Text.Json.JsonDocument.Parse(File.ReadAllText(marker)).RootElement.GetProperty("id").GetString(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException) { }
        var expected = store.CopyTargetId;
        if (expected is null)
        {
            var id = found ?? Guid.NewGuid().ToString("N");
            if (found is null)
                try { File.WriteAllText(marker, System.Text.Json.JsonSerializer.Serialize(new { id, createdUtc = clock.UtcNow, note = "Nơi chép bản sao lưu HAK. Không xóa tệp này." })); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new CopyError($"Không ghi được vào {copy}: {ex.Message}"); }
            store.CopyTargetId = id;
            return null;
        }
        return found == expected ? null
            : new CopyError($"Thư mục chép {copy} không phải nơi chép đã dùng trước đây (thiếu hoặc khác tệp đánh dấu {CopyMarker}): có thể đang gắn nhầm ổ. Kiểm tra ổ rồi lưu lại cấu hình sao lưu tự động để nhận nơi chép này.");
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
                string? note = null;
                if (!copyOnly) await CreateVerifiedAsync();
                var error = status.CopyPath is { } copy ? await CopyOutAsync(copy, state.LastFile!) : null;
                if (error is CopySourceChanged changed)
                {
                    // Bản chờ chép đã đổi sau lần kiểm tra: không chép, giữ nguyên các bản ngoài đang có, tạo và kiểm tra một bản mới rồi chép bản đó.
                    note = $"Bản {changed.FileName} đã đổi sau lần kiểm tra ({changed.Detail}) nên không chép; đã tạo bản mới.";
                    log.LogWarning("Sao lưu tự động: {Note}", note);
                    await CreateVerifiedAsync();
                    error = await CopyOutAsync(status.CopyPath!, state.LastFile!);
                }
                state = state with { LastCopyOk = status.CopyPath is null ? null : error is null, LastError = error?.Message };
                if (error is null && status.CopyPath is not null) state = state with { LastCopyVerifiedUtc = clock.UtcNow, LastCopiedFile = state.LastFile };
                if (note is not null) state = state with { LastWarning = state.LastWarning is null ? note : $"{note} {state.LastWarning}" };
                await PruneAsync(status.CopyPath is not null && error is not null);
                if (status.CopyPath is { } c && error is null) await PruneAsync(false, c);
                if (error is not null) log.LogWarning("Sao lưu tự động: {Error}", error.Message);
            }
            catch (Exception ex)
            {
                state = state with { LastError = ex.Message };
                log.LogError(ex, "Sao lưu tự động thất bại; thử lại sau 30 phút.");
            }
            Publish();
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
        var info = await svc.CreateScheduledAsync(actor, passphrase, store?.InstallationId);
        // Chưa qua kiểm tra thì chỉ giữ một bản mới nhất: vẫn còn dữ liệu để cứu, nhưng thử lại mỗi 30 phút không làm đầy ổ đĩa.
        var previous = state.LastUnverifiedFile;
        state = state with { LastUnverifiedFile = info.FileName };
        if (previous is not null) { TryDelete(Path.Combine(options.Directory, previous)); svc.Catalog.Delete(previous); }
        var check = await svc.VerifyScheduledAsync(actor, info.FileName, passphrase);
        if (!check.DatabaseValid)
        {
            var broken = check.Companies.Where(c => c.BrokenAuditSeq is not null).Select(c => c.CompanyCode).ToList();
            var why = new List<string>();
            if (check.Integrity != "ok") why.Add("cơ sở dữ liệu hỏng");
            if (!check.SystemAuditChainOk) why.Add("chuỗi nhật ký hệ thống bị sửa");
            if (broken.Count > 0) why.Add($"chuỗi nhật ký của {string.Join(", ", broken)} bị sửa");
            if (why.Count == 0) why.Add("cơ sở dữ liệu không khớp mã băm trong gói");
            throw new DomainException(ErrorCodes.BackupInvalid, $"Bản sao lưu {info.FileName} không qua kiểm tra: {string.Join("; ", why)}.");
        }
        // CSDL đạt: giữ bản để còn cứu được sổ. Hồ sơ đính kèm chưa đủ thì cảnh báo và KHÔNG ghi là lần đầy đủ gần nhất.
        var counts = check.IssueCount == 0 ? "" : string.Join(", ", check.Issues.Where(i => BackupIssueKinds.MakesIncomplete(i.Kind)).GroupBy(i => i.Kind).Select(g => $"{g.Count()} {KindName(g.Key)}"));
        state = state with
        {
            LastSuccessUtc = clock.UtcNow, LastFile = info.FileName, LastUnverifiedFile = null,
            LastFullUtc = check.RecoveryReady ? clock.UtcNow : state.LastFullUtc, LastFullFile = check.RecoveryReady ? info.FileName : state.LastFullFile,
            LastWarning = check.RecoveryReady ? null
                : $"Bản {info.FileName}: cơ sở dữ liệu đạt nhưng hồ sơ đính kèm chưa đủ ({counts}); chưa tính là bản đầy đủ. Xem danh sách nguyên nhân ở Quản trị → Sao lưu.",
        };
    }

    private static string KindName(string kind) => kind switch
    {
        BackupIssueKinds.Missing => "tệp thiếu", BackupIssueKinds.Mismatch => "tệp sai so với sổ", BackupIssueKinds.Duplicate => "tệp trùng đường dẫn",
        BackupIssueKinds.Unreadable => "tệp không đọc được", BackupIssueKinds.Corrupt => "tệp hỏng trong gói", BackupIssueKinds.Unverified => "tệp chưa xác minh", _ => kind,
    };

    /// <summary>Lỗi chép. <see cref="CopySourceChanged"/>: bản nguồn không còn là bản đã kiểm tra.</summary>
    private record CopyError(string Message);
    private sealed record CopySourceChanged(string FileName, string Detail) : CopyError($"Bản {FileName} đã đổi sau lần kiểm tra ({Detail}); không chép.");

    /// <summary>
    /// Chép đúng bản đã kiểm tra ra nơi khác (ERP 24): đối chiếu nguồn với dấu vết kiểm tra (dung lượng, SHA-256 toàn tệp) — thiếu dấu vết thì kiểm tra lại; chép ra tệp tạm riêng cùng thư mục đích
    /// (tạo mới độc quyền), đẩy xuống đĩa, đọc lại so đúng dấu vết rồi mới đổi tên, không ghi đè tệp đã có. null = xong.
    /// </summary>
    private async Task<CopyError?> CopyOutAsync(string copy, string fileName)
    {
        using var scope = scopes.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<BackupService>();
        var problem = svc.ProblemSinceVerify(fileName, out var verified);
        if (verified is null)
        {
            var actor = await svc.ScheduledActorAsync();
            try { await svc.VerifyScheduledAsync(actor, fileName, passphrase); }
            catch (DomainException ex) { return new CopySourceChanged(fileName, $"không kiểm tra lại được: {ex.Message}"); }
            problem = svc.ProblemSinceVerify(fileName, out verified);
        }
        if (problem is not null || verified is null) return new CopySourceChanged(fileName, problem ?? "chưa kiểm tra");
        if (!verified.DatabaseValid) return new CopySourceChanged(fileName, "lần kiểm tra gần nhất không đạt");
        var temp = Path.Combine(copy, $".hak-chep-{Guid.NewGuid():N}.part");
        try
        {
            // Thư mục chép chưa có mà nơi chứa nó có (lần đầu): tạo. Nơi chứa cũng không có (ổ ngoài chưa cắm, ổ mạng mất kết nối): báo lỗi, không tạo thư mục ở chỗ khác.
            if (!Directory.Exists(copy))
            {
                var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(copy)));
                if (parent is null || !Directory.Exists(parent)) return new CopyError($"Không thấy thư mục chép {copy} (ổ ngoài chưa cắm hoặc mất kết nối?).");
                Directory.CreateDirectory(copy);
            }
            if (CheckCopyTarget(copy) is { } wrong) return wrong;
            if (BackupService.FreeBytes(copy) is { } free && free < verified.FileSize + 16L * 1024 * 1024)
                return new CopyError($"Nơi chép {copy} còn {free / 1024 / 1024:N0} MB, không đủ cho bản {verified.FileSize / 1024 / 1024:N0} MB; giữ bản chờ chép, dọn chỗ rồi chạy lại.");
            var source = Path.Combine(options.Directory, fileName);
            string copiedSha;
            await using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
            await using (var hashing = new HashingReadStream(from))
            await using (var to = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await hashing.CopyToAsync(to);
                to.Flush(flushToDisk: true);
                copiedSha = hashing.Finish();
            }
            // Byte vừa đọc từ nguồn phải đúng bản đã kiểm tra; tệp ở đích đọc lại cũng phải đúng như vậy.
            if (copiedSha != verified.FileSha256) { TryDelete(temp); return new CopySourceChanged(fileName, "nội dung đọc lúc chép khác lúc kiểm tra"); }
            var (size, sha) = BackupCatalog.HashFile(temp);
            if (size != verified.FileSize || sha != verified.FileSha256) { TryDelete(temp); return new CopyError($"Bản chép sang {copy} đọc lại không giống bản đã kiểm tra."); }
            var final = Path.Combine(copy, fileName);
            if (File.Exists(final))
            {
                TryDelete(temp);
                if (BackupCatalog.HashFile(final).Sha256 != verified.FileSha256) return new CopyError($"Ở {copy} đã có tệp {fileName} khác nội dung; không ghi đè.");
            }
            else File.Move(temp, final, overwrite: false);
            svc.RecordCopy(fileName, copy, verified.FileSha256);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { TryDelete(temp); return new CopyError($"Không chép được sang {copy}: {ex.Message}"); }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* bị khóa: lần sau */ }
    }

    /// <summary>Dọn theo chính sách giữ (<see cref="BackupRetention"/>): chỉ bản lịch của máy này, quá số ngày giữ, ngoài các bản phải giữ; ghi nhật ký tên và lý do.</summary>
    private async Task PruneAsync(bool copyPending, string? copyTarget = null)
    {
        using var scope = scopes.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<BackupService>();
        var waiting = new List<string>();
        if (copyPending && state.LastFile is { } f) waiting.Add(f);   // nơi chép đang lỗi: giữ bản đang chờ chép
        if (state.LastCopiedFile is { } c) waiting.Add(c);
        await svc.PruneAsync(await svc.ScheduledActorAsync(), status.KeepDays, store?.InstallationId, waiting, copyTarget);
    }

    /// <summary>Danh sách dọn xem trước cho màn Quản trị (không xóa gì).</summary>
    public async Task<object> PrunePreviewAsync(Guid userId)
    {
        using var scope = scopes.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<BackupService>();
        var waiting = new[] { state.LastCopyOk == false ? state.LastFile : null, state.LastCopiedFile }.OfType<string>().ToList();
        var primary = await svc.PrunePreviewAsync(userId, status.KeepDays, store?.InstallationId, waiting);
        var copy = status.CopyPath is { } cp && Directory.Exists(cp) ? await svc.PrunePreviewAsync(userId, status.KeepDays, store?.InstallationId, waiting, cp) : [];
        return new { keepDays = status.KeepDays, primary, copy, copyPath = status.CopyPath };
    }
}
