using Hak.Application.Backup;

namespace Hak.Api;

/// <summary>
/// Các mốc sao lưu tách riêng (ERP 24, PR 3): lần tạo gần nhất (chỉ đọc phần đầu tệp), lần kiểm tra đầy đủ gần nhất (giải mã, đối chiếu, CSDL và hồ sơ đạt), lần chép ra ngoài đã kiểm,
/// lần diễn tập phục hồi. Cảnh báo quá 48 giờ tính theo giờ tạo của bản ĐÃ KIỂM TRA ĐẦY ĐỦ mới nhất, không theo bản mới nhất chỉ đọc được phần đầu.
/// </summary>
public sealed record BackupHealth(DateTime? LatestCreatedUtc, string? LatestFile, DateTime? LastFullCreatedUtc, DateTime? LastFullVerifiedUtc, string? LastFullFile,
    DateTime? LastCopyVerifiedUtc, DateTime? LastDrillUtc, bool Stale, string? StaleReason, bool CopyStale, int Count)
{
    public const double StaleHours = 48;

    public static BackupHealth Compute(IReadOnlyList<BackupInfo> list, AutoBackupStatus auto, DateTime nowUtc)
    {
        var latest = list.OrderByDescending(b => b.CreatedAt).FirstOrDefault();
        var full = list.Where(b => b.LastVerify is { RecoveryReady: true }).OrderByDescending(b => b.CreatedAt).FirstOrDefault();
        var copied = new[] { auto.LastCopyVerifiedUtc, list.Where(b => b.LastCopyUtc is not null).Select(b => b.LastCopyUtc).DefaultIfEmpty().Max() }.Where(t => t is not null).DefaultIfEmpty().Max();
        var drill = list.Where(b => b.LastDrillUtc is not null).Select(b => b.LastDrillUtc).DefaultIfEmpty().Max();
        var stale = full is null || (nowUtc - full.CreatedAt).TotalHours > StaleHours;
        string? why = null;
        if (stale)
            why = full is null
                ? latest is null ? "Chưa có bản sao lưu nào." : $"Chưa có bản sao lưu nào đã kiểm tra đầy đủ (CSDL và hồ sơ đính kèm); bản mới nhất {latest.FileName} chưa kiểm tra hoặc chưa đạt."
                : $"Quá {StaleHours:0} giờ chưa có bản sao lưu đã kiểm tra đầy đủ (bản đủ gần nhất tạo lúc {full.CreatedAt:yyyy-MM-dd HH:mm} UTC).";
        var copyStale = auto.CopyPath is not null && (copied is null || (nowUtc - copied.Value).TotalHours > StaleHours);
        return new BackupHealth(latest?.CreatedAt, latest?.FileName, full?.CreatedAt, full?.LastVerify?.AtUtc, full?.FileName, copied, drill, stale, why, copyStale, list.Count);
    }

    /// <summary>Tình trạng của dòng Sao lưu ở trang Tình trạng tích hợp: lỗi, quá hạn, cảnh báo vẫn hiện cả khi sao lưu tự động đang tắt.</summary>
    public string State(AutoBackupStatus auto) => auto.LastError is not null ? "Error" : Stale || CopyStale || auto.LastWarning is not null || auto.CopyWarning is not null ? "Warn" : !auto.Enabled ? "Off" : "Ok";

    public string? Problem(AutoBackupStatus auto) => auto.LastError ?? StaleReason ?? (CopyStale ? $"Quá {StaleHours:0} giờ chưa chép được bản đã kiểm ra {auto.CopyPath}." : null) ?? auto.LastWarning ?? auto.CopyWarning;
}
