using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

/// <summary>Kiểm tra dùng chung của các dịch vụ thuế.</summary>
internal static class TaxText
{
    public static string Required(string? text, string what, int max)
    {
        var t = (text ?? "").Trim();
        return t.Length is 0 || t.Length > max ? throw new DomainException(ErrorCodes.ValidationFailed, $"Nhập {what} (tối đa {max} ký tự).") : t;
    }

    public static string? Optional(string? text, int max)
    {
        var t = (text ?? "").Trim();
        return t.Length > max ? throw new DomainException(ErrorCodes.ValidationFailed, $"Nội dung quá {max} ký tự.") : t.Length == 0 ? null : t;
    }

    /// <summary>Tiền thuế tính bằng đồng, dương, không có số lẻ.</summary>
    public static void Money(decimal amount, string what, bool allowZero = false)
    {
        if (amount < 0 || (amount == 0 && !allowZero) || amount != Math.Truncate(amount) || amount > 900_000_000_000_000m)
            throw new DomainException(ErrorCodes.ValidationFailed, $"{what} phải là số tiền {(allowZero ? "từ 0 trở lên" : "lớn hơn 0")}, tính bằng đồng, không có số lẻ.");
    }

    public static void Version(long actual, long seen)
    {
        if (actual != seen) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Dữ liệu vừa được người khác thay đổi. Tải lại rồi xem số mới trước khi làm tiếp.");
    }

    public static void Year(int year) { if (year is < 2015 or > 2100) throw new DomainException(ErrorCodes.ValidationFailed, "Năm không hợp lệ."); }

    public static async Task<bool> DistinctAsync(HakDbContext db, SessionContext ctx) =>
        await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.RequireDistinctApprover).FirstAsync();
}
