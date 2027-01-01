using Hak.Application.Backup;

namespace Hak.Api;

public sealed record BackupRequest(string Passphrase, string? Note);
public sealed record BackupPinRequest(string FileName, bool Pinned, string? Reason);
public sealed record BackupFileRequest(string FileName);
/// <summary>RescueReason (ERP 24, chỉ cho /restore): gói có CSDL đạt nhưng hồ sơ đính kèm chưa đủ thì cứu riêng CSDL ra vùng cách ly, bắt buộc ghi lý do.</summary>
public sealed record BackupCheckRequest(string FileName, string Passphrase, string? RescueReason = null);

/// <summary>System-administrator endpoints (no company context): backups contain every company's data.</summary>
public static class BackupEndpoints
{
    public static void MapBackupEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/admin/backups");
        api.MapGet("", async (HttpContext http, BackupService s) => Results.Ok(await s.ListAsync((await http.AuthAsync()).User.Id)));
        api.MapPost("", async (HttpContext http, BackupRequest r, BackupService s) => Results.Ok(await s.CreateAsync((await http.AuthAsync()).User.Id, r.Passphrase, r.Note)));
        // Tình trạng sao lưu tự động và các mốc tách riêng (ERP 24): tạo, kiểm tra đầy đủ, chép ngoài đã kiểm, diễn tập. Trường cũ latestBackupUtc, latestFile, stale giữ tên;
        // stale nay tính theo bản đã kiểm tra đầy đủ. Đường dẫn CSDL, kho ảnh hiện đúng nơi đang dùng (đã che phần tên người dùng trong đường dẫn).
        api.MapGet("/auto-status", async (HttpContext http, BackupService s, AutoBackupStatus st, BackupOptions o, DatabaseLocation where) =>
        {
            var list = await s.ListAsync((await http.AuthAsync()).User.Id);
            var hl = BackupHealth.Compute(list, st, DateTime.UtcNow);
            return Results.Ok(new
            {
                provider = s.ProviderName, directory = Mask(o.Directory), st.HasPassphrase, st.LastWarning, st.Enabled, st.Reason, st.Time, st.CopyPath, st.KeepDays, st.NextRunLocal, st.LastSuccessUtc, st.LastFile,
                st.LastCopyOk, st.LastError, latestBackupUtc = hl.LatestCreatedUtc, latestFile = hl.LatestFile, stale = hl.Stale, staleReason = hl.StaleReason, count = hl.Count,
                lastFullCreatedUtc = hl.LastFullCreatedUtc, lastFullVerifiedUtc = hl.LastFullVerifiedUtc, lastFullFile = hl.LastFullFile, lastCopyVerifiedUtc = hl.LastCopyVerifiedUtc,
                lastDrillUtc = hl.LastDrillUtc, copyStale = hl.CopyStale, st.CopyWarning, scheduledFullUtc = st.LastFullUtc,
                databaseKind = where.Kind, databaseWhere = Mask(where.Where), attachmentsPath = Mask(where.Attachments), attachmentsByConfiguration = where.AttachmentsByConfiguration,
            });
        });
        api.MapPut("/auto-config", async (HttpContext http, AutoBackupInput r, AutoBackupWorker w) =>
        {
            await w.SaveSettingsAsync((await http.AuthAsync()).User.Id, r);
            return Results.NoContent();
        });
        // Chạy ngay một lượt đúng như lịch (tạo, kiểm tra, chép ra ngoài) để biết cấu hình chạy được; kết quả đọc ở auto-status.
        api.MapPost("/auto-run", async (HttpContext http, BackupService s, AutoBackupWorker w) =>
        {
            await s.RequireSystemAdminAsync((await http.AuthAsync()).User.Id);
            await w.RunOnceAsync(force: true);
            return Results.NoContent();
        });
        api.MapPost("/verify", async (HttpContext http, BackupCheckRequest r, BackupService s) =>
            Results.Ok(await s.VerifyAsync((await http.AuthAsync()).User.Id, r.FileName, r.Passphrase)));
        api.MapPost("/restore", async (HttpContext http, BackupCheckRequest r, BackupService s) =>
            Results.Ok(await s.VerifyAsync((await http.AuthAsync()).User.Id, r.FileName, r.Passphrase, restore: true, rescueReason: r.RescueReason)));
        // Ghim bản trước khóa sổ, nâng cấp: không bao giờ tự dọn (ERP 24).
        api.MapPost("/pin", async (HttpContext http, BackupPinRequest r, BackupService s) =>
        {
            await s.PinAsync((await http.AuthAsync()).User.Id, r.FileName, r.Pinned, r.Reason);
            return Results.NoContent();
        });
        // Xem trước danh sách dọn và lý do, không xóa gì.
        api.MapGet("/prune-preview", async (HttpContext http, AutoBackupWorker w, BackupService s) =>
        {
            var user = (await http.AuthAsync()).User.Id;
            await s.RequireSystemAdminAsync(user);
            return Results.Ok(await w.PrunePreviewAsync(user));
        });
        // Phục hồi từng bước (ERP 24, PR 3): kiểm tra trước, lấy gói từ nơi chép ngoài, tiếp tục hoặc quay lui lần phục hồi dở.
        api.MapGet("/restore-check", async (HttpContext http, string file, BackupService s, Hak.Application.Security.MasterKey key) =>
            Results.Ok(await s.RestoreCheckAsync((await http.AuthAsync()).User.Id, file, key.IsConfigured)));
        api.MapGet("/external", async (HttpContext http, BackupService s, AutoBackupStatus st) =>
        {
            var user = (await http.AuthAsync()).User.Id;
            await s.RequireSystemAdminAsync(user);
            return Results.Ok(st.CopyPath is null ? [] : await s.ListExternalAsync(user, st.CopyPath));
        });
        api.MapPost("/import", async (HttpContext http, BackupFileRequest r, BackupService s, AutoBackupStatus st) =>
        {
            var user = (await http.AuthAsync()).User.Id;
            await s.RequireSystemAdminAsync(user);
            if (st.CopyPath is null) throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.ValidationFailed, "Chưa khai thư mục chép thêm nên không có bản ngoài để lấy về.");
            return Results.Ok(await s.ImportAsync(user, st.CopyPath, r.FileName));
        });
        api.MapPost("/restore-resume", async (HttpContext http, BackupFileRequest r, BackupService s) => Results.Ok(await s.ResumeRestoreAsync((await http.AuthAsync()).User.Id, r.FileName)));
        api.MapPost("/restore-rollback", async (HttpContext http, BackupFileRequest r, BackupService s) => Results.Ok(await s.RollbackRestoreAsync((await http.AuthAsync()).User.Id, r.FileName)));
        // Kiểm kê thư mục sao lưu: số bản, vùng tạm, bản phục hồi đã bàn giao, chỗ trống.
        api.MapGet("/storage", async (HttpContext http, BackupService s) => Results.Ok(await s.StorageAsync((await http.AuthAsync()).User.Id)));
        // Nguyên nhân của lần kiểm tra gần nhất, theo trang (ERP 24).
        api.MapGet("/issues", async (HttpContext http, string file, int? skip, int? take, BackupService s) =>
        {
            var (total, items) = await s.IssuesAsync((await http.AuthAsync()).User.Id, file, skip ?? 0, take ?? BackupService.IssuePage);
            return Results.Ok(new { total, items });
        });
    }

    /// <summary>Che phần tên người dùng trong đường dẫn thư mục hồ sơ (C:\Users\&lt;tên&gt;, /home/&lt;tên&gt;); đường dẫn vẫn đủ để người vận hành tìm đúng nơi.</summary>
    public static string Mask(string path) => System.Text.RegularExpressions.Regex.Replace(path, @"(?i)([\\/](Users|home)[\\/])[^\\/]+", "$1…");
}
