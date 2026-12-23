using Hak.Data;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

/// <summary>
/// Dọn bản ghi chống gửi trùng đã hết hạn theo từng lô nhỏ, ngoài giao dịch ghi sổ của người dùng (trước đây mỗi lần ghi đều kèm một lệnh xóa).
/// Hiệu lực của khóa KHÔNG phụ thuộc lúc tác vụ này chạy: <see cref="IdempotencyMiddleware"/> tự xét tuổi bản ghi khi đọc.
/// Chu kỳ: Hak:Idempotency:CleanupMinutes (mặc định 60; 0 = tắt).
/// </summary>
public sealed class IdempotencyCleanupWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<IdempotencyCleanupWorker> log) : BackgroundService
{
    internal const int BatchSize = 500, MaxBatches = 40;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var minutes = config.GetValue("Hak:Idempotency:CleanupMinutes", 60);
        if (minutes <= 0) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));   // một vòng xong mới đợi vòng sau: không chạy chồng
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
                try { await RunOnceAsync(stop); }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Chưa dọn được bản ghi chống gửi trùng hết hạn; thử lại ở chu kỳ sau."); }
        }
        catch (OperationCanceledException) { /* tắt máy chủ */ }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HakDbContext>();
        var before = scope.ServiceProvider.GetRequiredService<IClock>().UtcNow - IdempotencyMiddleware.Retention;
        var total = 0;
        for (var i = 0; i < MaxBatches; i++)
        {
            var ids = await db.IdempotencyRecords.AsNoTracking().Where(r => r.CreatedAt < before).OrderBy(r => r.CreatedAt).Select(r => r.Id).Take(BatchSize).ToListAsync(ct);
            if (ids.Count == 0) break;
            total += await db.IdempotencyRecords.Where(r => ids.Contains(r.Id)).ExecuteDeleteAsync(ct);
            if (ids.Count < BatchSize) break;
        }
        if (total > 0) log.LogInformation("Đã dọn {Count} bản ghi chống gửi trùng hết hạn.", total);
        return total;
    }
}
