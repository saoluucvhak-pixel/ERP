using Hak.Data;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Common;

/// <summary>
/// Khóa nguồn (source_id) của chứng từ do phân hệ sinh ra. Mỗi nghiệp vụ chỉ có một chứng từ còn hiệu lực; chứng từ đã ĐẢO vẫn giữ khóa của nó (chỉ mục duy nhất
/// chỉ bỏ qua chứng từ Hủy), nên chứng từ lập lại sau khi đảo mang hậu tố <c>#n</c>. Mọi phân hệ cho phép lập lại sau khi đảo phải lấy khóa ở đây.
/// </summary>
internal static class SourceKeys
{
    /// <summary>Khóa cho chứng từ sắp lập và chứng từ còn hiệu lực (nếu có) của cùng nghiệp vụ; người gọi quyết định báo lỗi thế nào khi còn chứng từ hiệu lực.</summary>
    public static async Task<(string Next, Voucher? Live)> ResolveAsync(HakDbContext db, Guid companyId, string sourceSystem, string key)
    {
        var history = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.SourceSystem == sourceSystem && v.Status != VoucherStatus.Cancelled
                                                                  && (v.SourceId == key || v.SourceId!.StartsWith(key + "#"))).ToListAsync();
        return (history.Count == 0 ? key : $"{key}#{history.Count + 1}", history.FirstOrDefault(v => v.Status != VoucherStatus.Reversed));
    }

    /// <summary>Khóa cho chứng từ sắp lập khi còn chứng từ hiệu lực thì trả lại khóa của chính chứng từ đó, để AccountingEngine từ chối trùng nguồn như thường.</summary>
    public static async Task<string> NextAsync(HakDbContext db, Guid companyId, string sourceSystem, string key)
    {
        var (next, live) = await ResolveAsync(db, companyId, sourceSystem, key);
        return live?.SourceId ?? next;
    }

    /// <summary>Khóa gốc của nghiệp vụ, bỏ hậu tố <c>#n</c>.</summary>
    public static string? Base(string? sourceId) => sourceId?.Split('#')[0];
}
