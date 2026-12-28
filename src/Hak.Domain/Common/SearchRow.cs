namespace Hak.Domain.Common;

/// <summary>
/// Một dòng của danh sách để so với ô tìm (<see cref="ListSearch.Matches(SearchRow)"/>). <see cref="Fields"/> là trường của cả chứng từ (đối tượng ở đầu đơn),
/// <see cref="Lines"/> là trường từng dòng chi tiết (tài khoản, đối tượng, vật tư của dòng); dòng thừa hưởng trường của cả chứng từ.
/// Giá trị của trường là chữ "mã tên" (ví dụ "131 Phải thu khách hàng").
/// </summary>
public sealed record SearchRow(string? Number, IEnumerable<string?> Texts, IReadOnlyList<decimal> Amounts,
    IReadOnlyDictionary<string, IReadOnlyList<string?>>? Fields = null, IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<string?>>>? Lines = null)
{
    internal static readonly IReadOnlyDictionary<string, IReadOnlyList<string?>> NoFields = new Dictionary<string, IReadOnlyList<string?>>();

    /// <summary>Gom trường: bỏ trường không có giá trị.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string?>> Of(params (string Field, string? Value)[] fields) =>
        fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)).GroupBy(f => f.Field).ToDictionary(g => g.Key, g => (IReadOnlyList<string?>)g.Select(f => f.Value).ToList());
}
