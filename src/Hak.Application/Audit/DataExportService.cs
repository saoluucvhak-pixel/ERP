using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;

namespace Hak.Application.Audit;

/// <summary>
/// Cho phép và ghi nhật ký một lần xuất Excel (SEC-02). Tệp được dựng ở trình duyệt từ số liệu người dùng đã xem, nên giao diện phải xin phép ở đây TRƯỚC khi tạo tệp:
/// thiếu data.export thì máy chủ từ chối, có quyền thì để lại dấu vết ai xuất gì. Không thay cho quyền xem: ai xem được số liệu thì vẫn chép tay được.
/// </summary>
public sealed class DataExportService(HakDbContext db, AuditService audit)
{
    public async Task AuthorizeAsync(SessionContext ctx, string fileName, string sheet, int rows)
    {
        ctx.Require(Permissions.DataExport);
        if (string.IsNullOrWhiteSpace(fileName) || rows <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Thiếu tên tệp hoặc không có dòng nào để xuất.");
        static string Cut(string? s) => s is null ? "" : s.Trim() is var t && t.Length > 200 ? t[..200] : t;
        await db.InTransactionAsync(async () =>
        {
            await audit.AppendAsync(ctx.CompanyId, ctx, "data.export", "export", Cut(fileName), new { sheet = Cut(sheet), rows });
            await db.SaveChangesAsync();
        });
    }
}
