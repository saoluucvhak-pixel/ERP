namespace Hak.Application.Backup;

/// <summary>Một dòng của danh sách dọn: tệp, xóa hay giữ, lý do.</summary>
public sealed record PruneDecision(string FileName, bool Delete, string Reason, DateTime? CreatedAt, string? Origin, bool Full);

/// <summary>
/// Chính sách giữ bản sao lưu (ERP 24). Nguồn (làm tay / lịch) lấy từ hồ sơ hệ thống hoặc phần đầu tệp đã xác thực, không suy từ ghi chú, tên hay giờ ghi tệp; tuổi tính theo giờ tạo trong phần đầu.
/// Không bao giờ xóa: bản làm tay, bản không rõ nguồn (bản cũ), bản đã ghim, bản của máy khác, bản đang chờ chép, 7 bản lịch mới nhất, 7 bản lịch ĐẦY ĐỦ mới nhất và bản đầy đủ gần nhất ở mỗi nơi.
/// Chỉ bản lịch của chính máy này, quá số ngày giữ, ngoài các nhóm trên mới bị xóa. Bản thiếu tệp vì thế không đẩy bản đủ ra ngoài.
/// </summary>
public static class BackupRetention
{
    public const int KeepAtLeast = 7;

    /// <param name="catalog">Hồ sơ của thư mục sao lưu chính (cả khi lập danh sách cho nơi chép: bản ở nơi chép là đủ khi hồ sơ ghi đã chép đúng dấu vết tới đó).</param>
    /// <param name="copyTarget">null: đang xét thư mục chính; khác null: đang xét nơi chép này.</param>
    public static IReadOnlyList<PruneDecision> Plan(string directory, BackupCatalog catalog, int keepDays, DateTime nowUtc, string? installationId,
        IReadOnlyCollection<string> waiting, string? copyTarget = null)
    {
        if (!Directory.Exists(directory)) return [];
        var rows = new List<(string Name, BackupHeader? Header, BackupRecord? Rec, bool Full, long Size)>();
        foreach (var path in Directory.GetFiles(directory, "*.hakbk"))
        {
            var name = Path.GetFileName(path);
            BackupHeader? header = null;
            long size = 0;
            try { using var s = File.OpenRead(path); size = s.Length; header = BackupFile.ReadHeader(s); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Hak.Domain.Common.DomainException) { }
            var rec = catalog.Get(name);
            bool full;
            if (rec?.LastVerify is not { RecoveryReady: true } lv || rec.ChangedAfterVerifyUtc is not null || lv.FileSize != size) full = false;
            // Giờ ghi tệp chỉ dùng để khỏi tính lại mã băm khi chưa đổi; giờ ghi khác thì tính lại SHA-256, không suy ra từ giờ ghi.
            else if (copyTarget is null) full = File.GetLastWriteTimeUtc(path) == lv.FileWriteUtc || SameHash(path, lv.FileSha256);
            else full = rec.Copies.Any(c => c.Sha256 == lv.FileSha256 && SamePath(c.Target, copyTarget));
            rows.Add((name, header, rec, full, size));
        }
        string? OriginOf((string Name, BackupHeader? Header, BackupRecord? Rec, bool Full, long Size) r) => r.Rec?.Origin ?? r.Header?.Origin;
        bool Ours((string Name, BackupHeader? Header, BackupRecord? Rec, bool Full, long Size) r)
            => (r.Rec?.InstallationId ?? r.Header?.InstallationId) is not { } inst || installationId is null || inst == installationId;
        var scheduled = rows.Where(r => r.Header is not null && OriginOf(r) == BackupService.OriginScheduled && Ours(r))
            .OrderByDescending(r => r.Header!.CreatedAt).ThenByDescending(r => r.Name, StringComparer.Ordinal).ToList();
        var newest = scheduled.Take(KeepAtLeast).Select(r => r.Name).ToHashSet();
        var newestFull = scheduled.Where(r => r.Full).Take(KeepAtLeast).Select(r => r.Name).ToHashSet();
        var lastFull = rows.Where(r => r.Full && r.Header is not null).OrderByDescending(r => r.Header!.CreatedAt).Select(r => r.Name).FirstOrDefault();
        var result = new List<PruneDecision>();
        foreach (var r in rows.OrderByDescending(r => r.Header?.CreatedAt ?? DateTime.MinValue).ThenByDescending(r => r.Name, StringComparer.Ordinal))
        {
            var origin = OriginOf(r);
            string reason;
            var delete = false;
            if (r.Header is null) reason = "Không đọc được phần đầu tệp: giữ để người vận hành xem.";
            else if (r.Rec?.Pinned == true) reason = $"Đã ghim{(string.IsNullOrWhiteSpace(r.Rec.PinReason) ? "" : $": {r.Rec.PinReason}")}.";
            else if (origin is null) reason = "Không rõ nguồn (bản do phiên bản cũ tạo): mặc định giữ, xóa tay nếu không cần.";
            else if (origin == BackupService.OriginManual) reason = "Bản làm tay: không tự xóa.";
            else if (!Ours(r)) reason = "Bản của máy khác: không xóa.";
            else if (waiting.Contains(r.Name)) reason = "Bản đang chờ chép ra ngoài: giữ.";
            else if (r.Name == lastFull) reason = "Bản đầy đủ gần nhất ở nơi này: giữ.";
            else if (newestFull.Contains(r.Name)) reason = $"Trong {KeepAtLeast} bản lịch đầy đủ mới nhất: giữ.";
            else if (newest.Contains(r.Name)) reason = $"Trong {KeepAtLeast} bản lịch mới nhất: giữ.";
            else if (nowUtc - r.Header.CreatedAt <= TimeSpan.FromDays(keepDays)) reason = $"Chưa quá {keepDays} ngày: giữ.";
            else { delete = true; reason = $"Bản lịch quá {keepDays} ngày, ngoài các bản phải giữ: xóa."; }
            result.Add(new PruneDecision(r.Name, delete, reason, r.Header?.CreatedAt, origin, r.Full));
        }
        return result;
    }

    private static bool SameHash(string path, string sha)
    {
        try { return BackupCatalog.HashFile(path).Sha256 == sha; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool SamePath(string a, string b)
        => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
