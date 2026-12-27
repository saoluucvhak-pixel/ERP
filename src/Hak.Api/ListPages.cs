using Hak.Data;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

/// <summary>Phần dùng chung của các danh sách có ô tìm ở máy chủ. CSDL không bỏ dấu tiếng Việt được nên so chữ ở đây, trên bản rút gọn của mọi dòng khớp các điều kiện khác, rồi mới đọc đủ trang cần xem.</summary>
public static class ListPages
{
    /// <summary>Đọc đúng các dòng của trang, giữ thứ tự của <paramref name="ids"/>.</summary>
    public static async Task<List<T>> RowsAsync<T>(IQueryable<T> source, IReadOnlyList<Guid> ids, Func<T, Guid> idOf) where T : class
    {
        var rows = (await source.Where(x => ids.Contains(EF.Property<Guid>(x, "Id"))).ToListAsync()).ToDictionary(idOf);
        return ids.Where(rows.ContainsKey).Select(i => rows[i]).ToList();
    }

    public static Task<Dictionary<Guid, string>> PartnersAsync(HakDbContext db, Guid companyId) =>
        db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == companyId).Select(p => new { p.Id, p.Code, p.Name, p.TaxCode }).ToDictionaryAsync(p => p.Id, p => $"{p.Code} | {p.Name} | {p.TaxCode}");

    public static Task<Dictionary<Guid, string>> ItemsAsync(HakDbContext db, Guid companyId) =>
        db.Items.AsNoTracking().Where(i => i.CompanyId == companyId).Select(i => new { i.Id, i.Code, i.Name }).ToDictionaryAsync(i => i.Id, i => $"{i.Code} | {i.Name}");

    public static string? Text(this Dictionary<Guid, string> names, Guid? id) => id is { } x && names.TryGetValue(x, out var t) ? t : null;
}
