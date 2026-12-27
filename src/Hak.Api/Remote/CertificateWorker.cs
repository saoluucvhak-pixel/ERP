using System.Security.Cryptography;
using Hak.Application.Common;
using Hak.Domain.Common;
using Hak.Application.Security;

namespace Hak.Api.Remote;

/// <summary>Xin và tự gia hạn chứng chỉ Let's Encrypt khi đang mở ra internet. Lỗi thì giãn dần lần thử để không bị nơi cấp khóa.</summary>
public sealed class CertificateWorker(RemoteAccess remote, MasterKey key, IClock clock, IConfiguration config, ILogger<CertificateWorker> log) : BackgroundService
{
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromMinutes(15), TimeSpan.FromHours(1), TimeSpan.FromHours(6)];
    private readonly SemaphoreSlim one = new(1, 1);
    private int failures;
    private DateTime nextTry = DateTime.MinValue;

    public string? LastError { get; private set; }
    public bool Working { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!remote.HttpListening || remote.Settings.Certificate != "LetsEncrypt") return;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(1), stop);   // cổng đã mở rồi mới nhờ nơi cấp gọi vào
            while (true)
            {
                if (clock.UtcNow >= nextTry && RemoteAccess.NeedsRenewal(remote.Certificate, remote.Settings.Address, clock.UtcNow)) await RequestAsync(stop);
                await Task.Delay(TimeSpan.FromMinutes(5), stop);
            }
        }
        catch (OperationCanceledException) { /* phần mềm đang tắt */ }
    }

    public async Task RequestAsync(CancellationToken stop)
    {
        if (!await one.WaitAsync(0, stop)) return;
        Working = true;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromMinutes(5));
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("erp-acme/1.0");
            using var account = Account();
            var url = new Uri(config["Hak:RemoteAccess:AcmeDirectory"] ?? "https://acme-v02.api.letsencrypt.org/directory");
            remote.StoreCertificate(await new AcmeClient(http, url, account, TimeSpan.FromSeconds(2)).OrderAsync(remote.Settings.Address!, remote.Settings.Email, remote.Challenges, limit.Token));
            (failures, nextTry, LastError) = (0, DateTime.MinValue, null);
            log.LogInformation("Đã có chứng chỉ HTTPS cho {Address}, dùng đến {Until:dd/MM/yyyy}.", remote.Settings.Address, remote.Certificate!.NotAfter);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            LastError = ex is AcmeException ? ex.Message : ex is OperationCanceledException ? "Nơi cấp chứng chỉ trả lời quá lâu." : ex is HttpRequestException ? "Máy này không kết nối được tới nơi cấp chứng chỉ. Kiểm tra mạng." : $"Không xin được chứng chỉ: {ex.Message}";
            nextTry = clock.UtcNow + Backoff[Math.Min(failures++, Backoff.Length - 1)];
            log.LogWarning(ex, "Chưa xin được chứng chỉ HTTPS cho {Address}; thử lại lúc {Next:HH:mm dd/MM}.", remote.Settings.Address, nextTry.ToLocalTime());
        }
        finally { Working = false; one.Release(); }
    }

    private ECDsa Account()
    {
        var account = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try { if (File.Exists(remote.AccountFile)) { account.ImportFromPem(key.Reveal(File.ReadAllText(remote.AccountFile))); return account; } }
        catch (Exception ex) when (ex is not IOException) { log.LogWarning("Khóa tài khoản xin chứng chỉ không đọc được, tạo khóa mới."); }
        RemoteAccess.Replace(remote.AccountFile, key.Protect(account.ExportPkcs8PrivateKeyPem()));
        return account;
    }
}
