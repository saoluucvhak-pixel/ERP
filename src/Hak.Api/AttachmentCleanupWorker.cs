using Hak.Application.Attachments;

namespace Hak.Api;

/// <summary>
/// Dọn tệp đính kèm còn sót (<see cref="AttachmentCleanup"/>): một lần sau khi khởi động vài phút, vì máy trạm thường tắt hằng ngày, rồi theo chu kỳ.
/// Chu kỳ: Hak:Attachments:CleanupHours (mặc định 24; 0 = tắt). Tệp chưa đủ 24 giờ luôn được để yên.
/// </summary>
public sealed class AttachmentCleanupWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<AttachmentCleanupWorker> log) : BackgroundService
{
    internal static readonly TimeSpan Grace = TimeSpan.FromHours(24), StartDelay = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var hours = config.GetValue("Hak:Attachments:CleanupHours", 24);
        if (hours <= 0) return;
        try
        {
            await Task.Delay(StartDelay, stop);
            using var timer = new PeriodicTimer(TimeSpan.FromHours(hours));
            do
                try { await RunOnceAsync(stop); }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Chưa dọn được tệp đính kèm còn sót; thử lại ở chu kỳ sau."); }
            while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { /* tắt máy chủ */ }
    }

    public async Task<AttachmentCleanupResult> RunOnceAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var r = await scope.ServiceProvider.GetRequiredService<AttachmentCleanup>().RunAsync(Grace, ct);
        if (r.Completed + r.Deleted > 0) log.LogInformation("Tệp đính kèm: hoàn tất {Completed} tệp đang chờ, xóa {Deleted} tệp gửi dở.", r.Completed, r.Deleted);
        if (r.Quarantined > 0) log.LogWarning("Đã chuyển {Count} tệp đính kèm không có trong cơ sở dữ liệu sang thư mục {Folder} (không xóa).", r.Quarantined, AttachmentStore.OrphanFolder);
        return r;
    }
}
