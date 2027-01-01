using Hak.Application.Backup;
using Hak.Application.Common;
using Hak.Application.EInvoice;
using Hak.Data;
using Hak.Domain.Tax;
using Hak.Api.Remote;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

/// <summary>
/// Một dòng của trang Tình trạng tích hợp. <paramref name="State"/>: <c>Ok</c>, <c>Warn</c>, <c>Error</c>, <c>Off</c> (chưa dùng).
/// <paramref name="Mode"/>: <c>Real</c> (chạy thật), <c>Test</c> (thử nghiệm, giả lập), <c>None</c>. <paramref name="Section"/>: khối ở màn Quản trị để sửa, hoặc màn khác.
/// </summary>
public sealed record IntegrationRow(string Key, string Name, string State, string Mode, DateTime? At, string Detail, string? Problem, string Screen, string? Section);

/// <summary>Tình trạng các kết nối ra ngoài và việc chạy nền: chỉ đọc, chỉ hiện trạng thái, thời điểm, lỗi nghiệp vụ và nơi khắc phục. Không lộ mật khẩu, đường dẫn tệp khóa.</summary>
public static class IntegrationEndpoints
{
    public static void MapIntegrationEndpoints(this WebApplication app)
    {
        app.MapGet("/api/admin/integrations", async (HttpContext http, HakDbContext db, HakRuntimeOptions runtime, IEInvoiceProvider einvoice, BackupService backup, AutoBackupStatus auto, RemoteAccess remote) =>
        {
            await DatabaseEndpoints.RequireAdminAsync(http, db);
            var rows = new List<IntegrationRow>();
            var test = !runtime.IsProduction;

            // Môi trường dữ liệu: Development / Test là dữ liệu thử, không phải sổ thật.
            rows.Add(new("environment", "Môi trường dữ liệu", test ? "Warn" : "Ok", test ? "Test" : "Real", null,
                $"{(test ? "Thử nghiệm" : "Thật")} ({runtime.Environment}), lưu bằng {backup.ProviderName}.", test ? "Đây là dữ liệu thử nghiệm, không dùng làm sổ thật." : null, "admin", "database"));

            // Hóa đơn điện tử: nhà cung cấp và các hóa đơn đang cần xử lý.
            var attention = await db.EInvoiceDocuments.AsNoTracking()
                .Where(d => d.Status == EInvoiceDocStatus.Issuing || d.Status == EInvoiceDocStatus.Rejected || d.PostError != null)
                .Select(d => new { d.Status, d.PostError, d.RequestedAt }).ToListAsync();
            var lastDoc = await db.EInvoiceDocuments.AsNoTracking().OrderByDescending(d => d.RequestedAt).Select(d => (DateTime?)d.RequestedAt).FirstOrDefaultAsync();
            var eMode = einvoice.Name == "SIMULATED" ? "Test" : einvoice.Configured ? "Real" : "None";
            var eProblem = attention.Count == 0 ? null
                : $"{attention.Count(a => a.Status == EInvoiceDocStatus.Rejected)} bị từ chối, {attention.Count(a => a.Status == EInvoiceDocStatus.Issuing)} đang chờ kết quả, {attention.Count(a => a.PostError != null)} chưa ghi sổ được.";
            rows.Add(new("einvoice", "Hóa đơn điện tử", !einvoice.Configured ? "Off" : attention.Count > 0 ? "Warn" : "Ok", eMode, lastDoc,
                einvoice.Configured ? $"Nhà cung cấp {einvoice.Name}{(eMode == "Test" ? " (giả lập, không gửi cơ quan thuế)" : "")}." : "Chưa cấu hình nhà cung cấp: hóa đơn phát hành bên ngoài thì ghi nhận ở màn Hóa đơn.",
                eProblem, "einvoice", null));

            // Sao lưu: các mốc tách riêng; quá hạn tính theo bản đã kiểm tra đầy đủ, không theo bản mới nhất chỉ đọc phần đầu (ERP 24).
            var list = await backup.ListAsync((await http.AuthAsync()).User.Id);
            var health = BackupHealth.Compute(list, auto, DateTime.UtcNow);
            rows.Add(new("backup", "Sao lưu", health.State(auto), auto.Enabled ? "Real" : "None", health.LastFullCreatedUtc,
                (auto.Enabled ? $"Tự động lúc {auto.Time}, giữ {auto.KeepDays} ngày{(auto.CopyPath is null ? ", chưa chép ra ngoài" : ", có chép ra nơi khác")}." : $"Tự động chưa bật. {auto.Reason}".Trim())
                + $" Bản đủ gần nhất: {Stamp(health.LastFullCreatedUtc)}; chép ngoài đã kiểm: {Stamp(health.LastCopyVerifiedUtc)}; diễn tập phục hồi: {Stamp(health.LastDrillUtc)}.",
                health.Problem(auto), "admin", "backup"));

            // Truy cập từ xa và chứng chỉ.
            var s = remote.Settings;
            var cert = remote.Certificate;
            var days = cert is null ? (int?)null : (int)(cert.NotAfter.ToUniversalTime() - DateTime.UtcNow).TotalDays;
            var rProblem = remote.Problem ?? (s.UsesHttps && cert is null ? "Chưa có chứng chỉ HTTPS." : days is < 14 ? $"Chứng chỉ còn {Math.Max(days.Value, 0)} ngày." : null);
            rows.Add(new("remote", "Truy cập từ xa", !s.IsOpen ? "Off" : rProblem is not null ? (remote.Listening ? "Warn" : "Error") : "Ok", s.IsOpen ? "Real" : "None", null,
                !s.IsOpen ? "Chỉ dùng trên máy này." : $"Mở cho {(s.Mode == "Internet" ? "internet" : "mạng nội bộ")}{(s.PublicUrl is null ? "" : $" tại {s.PublicUrl}")}{(remote.Listening ? "" : ", chưa nghe được")}.",
                rProblem, "admin", "remote"));
            return Results.Ok(rows);
        });
    }

    private static string Stamp(DateTime? utc) => utc is { } t ? t.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "chưa có";
}
