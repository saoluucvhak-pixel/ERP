using Hak.Data;
using System.Globalization;
using System.Text;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

/// <summary>
/// Dòng cuối của trang vừa trả: ngày, số, khóa. Trang sau lấy các dòng đứng SAU dòng này theo thứ tự của danh sách, không theo số thứ tự,
/// nên chứng từ mới chen vào hoặc rời bộ lọc giữa hai lần tải không làm sót hay lặp dòng. Với bên gọi đây là chuỗi mờ, chỉ gửi trả lại nguyên vẹn (`after`).
/// </summary>
public sealed record ListCursor(DateOnly Date, string Number, Guid Id)
{
    public string Encode() => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}|{Id:D}|{Number}")).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static ListCursor? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var raw = text.Replace('-', '+').Replace('_', '/');
        var bytes = new byte[raw.Length];
        if (Convert.TryFromBase64String(raw.PadRight((raw.Length + 3) / 4 * 4, '='), bytes, out var n) && Encoding.UTF8.GetString(bytes, 0, n).Split('|', 3) is [var date, var id, var number]
            && DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && Guid.TryParse(id, out var g))
            return new ListCursor(d, number, g);
        throw new DomainException(ErrorCodes.ValidationFailed, "Vị trí tải tiếp không hợp lệ. Bấm Tải lại để xem lại từ đầu danh sách.");
    }
}

/// <summary>Phần dùng chung của các danh sách có ô tìm ở máy chủ. CSDL không bỏ dấu tiếng Việt được nên so chữ ở đây, trên bản rút gọn của mọi dòng khớp các điều kiện khác, rồi mới đọc đủ trang cần xem.</summary>
public static class ListPages
{
    /// <summary>
    /// Một trang của danh sách. <paramref name="hits"/> là khóa các dòng khớp ô tìm, đúng thứ tự (null: không tìm). <paramref name="rest"/> là <paramref name="ordered"/> chỉ còn
    /// các dòng sau <see cref="ListCursor"/>, điều kiện do CSDL so để cùng cách so chữ với ORDER BY; có nó thì bỏ qua <paramref name="skip"/>. `Next` null là hết danh sách.
    /// </summary>
    public static async Task<(List<T> Rows, int Total, string? Next)> PageAsync<T>(IQueryable<T> ordered, IQueryable<T>? rest, List<Guid>? hits, int skip, int take, Func<T, ListCursor> keyOf) where T : class
    {
        List<T> rows; int total;
        if (hits is null)
        {
            total = await ordered.CountAsync();
            rows = await (rest ?? ordered.Skip(skip)).Take(take + 1).ToListAsync();
        }
        else
        {
            total = hits.Count;
            var left = hits.Skip(skip);
            if (rest is not null) { var after = (await rest.Select(x => EF.Property<Guid>(x, "Id")).ToListAsync()).ToHashSet(); left = hits.Where(after.Contains); }
            rows = await RowsAsync(ordered, left.Take(take + 1).ToList(), x => keyOf(x).Id);
        }
        if (rows.Count <= take) return (rows, total, null);
        rows.RemoveAt(take);
        return (rows, total, keyOf(rows[^1]).Encode());
    }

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
