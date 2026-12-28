namespace Hak.Domain.Common;

/// <summary>
/// Tổng một cột tiền của TOÀN BỘ kết quả lọc (không chỉ trang đang tải), để chân danh sách, tệp Excel và bản in ra cùng một số (đợt 6, 28/12/2026).
/// <paramref name="Currency"/> null là đồng tiền ghi sổ; số nguyên tệ khác loại tiền không bao giờ cộng chung, mỗi loại một dòng.
/// </summary>
public sealed record ListSum(string Key, string? Currency, decimal Amount)
{
    /// <summary>
    /// Một phần cần cộng: khóa, loại tiền của dòng, số tiền (null = dòng này không có phần đó, như hóa đơn VND không có nguyên tệ).
    /// <paramref name="Currency"/> null: phần tiền ghi sổ, luôn ra đúng một dòng (danh sách rỗng ra 0).
    /// </summary>
    public sealed record Part<T>(string Key, Func<T, decimal?> Amount, Func<T, string?>? Currency = null);

    /// <summary>Cộng từng phần; phần có loại tiền thì mỗi loại một dòng, tiền ghi sổ (loại tiền null) trước, rồi theo mã loại tiền.</summary>
    public static List<ListSum> Of<T>(IReadOnlyCollection<T> rows, params Part<T>[] parts)
    {
        var result = new List<ListSum>();
        foreach (var p in parts)
        {
            if (p.Currency is null) { result.Add(new ListSum(p.Key, null, rows.Sum(r => p.Amount(r) ?? 0))); continue; }
            result.AddRange(rows.Select(r => (Currency: p.Currency(r), Amount: p.Amount(r))).Where(x => x.Amount is not null)
                .GroupBy(x => x.Currency).OrderBy(g => g.Key ?? "", StringComparer.Ordinal).Select(g => new ListSum(p.Key, g.Key, g.Sum(x => x.Amount!.Value))));
        }
        return result;
    }

    /// <summary>Chỉ giữ các dòng khớp ô tìm (<paramref name="hits"/> null: không tìm, giữ hết).</summary>
    public static IReadOnlyCollection<T> Matching<T>(IReadOnlyCollection<T> rows, IReadOnlyCollection<Guid>? hits, Func<T, Guid> id)
    {
        if (hits is null) return rows;
        var set = hits as HashSet<Guid> ?? [.. hits];
        return rows.Where(r => set.Contains(id(r))).ToList();
    }
}
