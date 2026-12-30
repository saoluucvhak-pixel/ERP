using Hak.Application.EInvoice;
using Hak.Application.Security;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

/// <summary>
/// Dịch vụ nền gửi lại các lệnh phát hành hóa đơn điện tử đang chờ (sau lỗi mạng), theo thời điểm gửi lại của hàng đợi. Chỉ chạy khi đã cấu hình nhà cung cấp.
/// An toàn khi chạy lặp hoặc chạy cùng nút "Gửi các lệnh đang chờ": mọi lần gửi dùng cùng khóa chống trùng, nhà cung cấp trả lại kết quả cũ nếu đã nhận.
/// Kết quả được ghi sổ bằng quyền hiện tại của NGƯỜI đã yêu cầu phát hành (mất quyền ⇒ hóa đơn ở trạng thái "đã phát hành, chưa ghi sổ" chờ xử lý; tài khoản đã khóa ⇒ không gửi, lệnh lùi giờ chờ người khác gửi lại).
/// Chu kỳ: Hak:EInvoice:WorkerSeconds (mặc định 60; 0 = tắt).
/// </summary>
public sealed class EInvoiceWorker(IServiceScopeFactory scopes, IEInvoiceProvider provider, IConfiguration config, ILogger<EInvoiceWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var seconds = int.TryParse(config["Hak:EInvoice:WorkerSeconds"], out var s) ? s : 60;
        if (seconds <= 0 || !provider.Configured) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false))
        {
            try { await RunOnceAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogError(ex, "Dịch vụ nền hóa đơn điện tử gặp lỗi; thử lại ở chu kỳ sau."); }
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<EInvoiceIssueService>();
        var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
        var db = scope.ServiceProvider.GetRequiredService<Hak.Data.HakDbContext>();
        var due = await svc.DueForWorkerAsync();
        var n = 0;
        foreach (var (companyId, documentId, requestedBy) in due)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // Người yêu cầu đã bị khóa (khóa chỉ đóng phiên, không gỡ vai trò): không phát hành, ghi sổ bằng quyền của họ. Lệnh lùi giờ và hiện ở hàng cần xử lý
                // để người khác có quyền bấm gửi lại bằng quyền của mình.
                if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == requestedBy && u.IsActive, ct))
                    throw new DomainException(ErrorCodes.Forbidden, "Người yêu cầu phát hành đã bị khóa tài khoản: lệnh chưa gửi nhà cung cấp. Người khác có quyền bấm gửi lại để phát hành bằng quyền của mình.");
                await svc.DispatchOneAsync(await auth.ResolveContextAsync(requestedBy, companyId), documentId); n++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                // Mọi lỗi của một lệnh: ghi nhận và lùi giờ gửi lại để lệnh này không chặn các lệnh sau, rồi làm tiếp lệnh kế tiếp.
                log.LogWarning(ex, "Hóa đơn điện tử {Document}: {Message}", documentId, ex.Message);
                try { await svc.DeferAsync(companyId, documentId, ex.Message); } catch (Exception e2) { log.LogError(e2, "Không ghi được lỗi hàng đợi hóa đơn điện tử {Document}", documentId); }
            }
        }
        return n;
    }
}
