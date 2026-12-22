using Hak.Application.Backup;

namespace Hak.Api;

public sealed record BackupRequest(string Passphrase, string? Note);
public sealed record BackupCheckRequest(string FileName, string Passphrase);

/// <summary>System-administrator endpoints (no company context): backups contain every company's data.</summary>
public static class BackupEndpoints
{
    public static void MapBackupEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/admin/backups");
        api.MapGet("", async (HttpContext http, BackupService s) => Results.Ok(await s.ListAsync((await http.AuthAsync()).User.Id)));
        api.MapPost("", async (HttpContext http, BackupRequest r, BackupService s) => Results.Ok(await s.CreateAsync((await http.AuthAsync()).User.Id, r.Passphrase, r.Note)));
        // Tình trạng sao lưu tự động + bản sao lưu gần nhất (kể cả làm tay); cảnh báo khi quá 48 giờ chưa có bản nào.
        api.MapGet("/auto-status", async (HttpContext http, BackupService s, AutoBackupStatus st, BackupOptions o) =>
        {
            var list = await s.ListAsync((await http.AuthAsync()).User.Id);
            var latest = list.OrderByDescending(b => b.CreatedAt).FirstOrDefault();
            var stale = latest is null || (DateTime.UtcNow - latest.CreatedAt).TotalHours > 48;
            return Results.Ok(new { provider = s.ProviderName, directory = o.Directory, st.HasPassphrase, st.LastWarning, st.Enabled, st.Reason, st.Time, st.CopyPath, st.KeepDays, st.NextRunLocal, st.LastSuccessUtc, st.LastFile, st.LastCopyOk, st.LastError, latestBackupUtc = latest?.CreatedAt, latestFile = latest?.FileName, stale, count = list.Count });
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
            Results.Ok(await s.VerifyAsync((await http.AuthAsync()).User.Id, r.FileName, r.Passphrase, restore: true)));
    }
}
