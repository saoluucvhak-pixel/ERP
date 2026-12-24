using Hak.Domain.Common;

namespace Hak.Domain.Catalog;

/// <summary>Same: cùng tên, chỉ khác dấu, hoa thường, dấu câu, cách viết liền hoặc loại hình công ty. Close: khác đúng một lỗi gõ trong một từ.</summary>
public enum NameMatchKind { Same = 1, Close = 2 }

public sealed record NameMatch<TKey>(TKey Key, NameMatchKind Kind);

/// <summary>
/// Tìm tên gần trùng trong danh mục. Chỉ bắt hai trường hợp chắc chắn đáng xem lại (<see cref="NameMatchKind"/>) để cảnh báo không thành tiếng ồn:
/// từ có chữ số phải giống hệt ("Kho 1" khác "Kho 2"), từ dưới 5 chữ không xét lỗi gõ ("An" khác "Anh"). Tra theo khóa băm nên dùng được cho tệp nhập hàng chục nghìn dòng.
/// </summary>
/// <param name="ignoreLegalForms">Đối tượng: bỏ qua "Công ty", "TNHH", "Cổ phần"… khi so tên.</param>
public sealed class NameIndex<TKey>(bool ignoreLegalForms) where TKey : notnull
{
    private const int MinTypoLength = 5;
    private static readonly string[][] LegalForms = new[] { "trach nhiem huu han", "doanh nghiep tu nhan", "mot thanh vien", "1 thanh vien", "cong ty", "co phan", "cty", "tnhh", "mtv", "dntn", "cp" }
        .Select(p => p.Split(' ')).ToArray();

    private readonly Dictionary<string, List<TKey>> same = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(TKey Key, string Word)>> typo = new(StringComparer.Ordinal);

    public void Add(TKey key, string name)
    {
        var words = Words(name);
        if (words.Count == 0) return;
        Bucket(same, string.Concat(words)).Add(key);
        foreach (var (pattern, word) in Patterns(words)) Bucket(typo, pattern).Add((key, word));
    }

    public IReadOnlyList<NameMatch<TKey>> Find(string name)
    {
        var words = Words(name);
        if (words.Count == 0) return [];
        var hits = new List<NameMatch<TKey>>();
        var seen = new HashSet<TKey>();
        foreach (var k in same.GetValueOrDefault(string.Concat(words)) ?? []) if (seen.Add(k)) hits.Add(new(k, NameMatchKind.Same));
        foreach (var (pattern, word) in Patterns(words))
            foreach (var (k, other) in typo.GetValueOrDefault(pattern) ?? [])
                if (!seen.Contains(k) && OneMistake(word, other)) { seen.Add(k); hits.Add(new(k, NameMatchKind.Close)); }
        return hits;
    }

    private List<string> Words(string name)
    {
        var all = VnText.Plain(name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!ignoreLegalForms) return [.. all];
        var kept = new List<string>();
        for (var i = 0; i < all.Length;)
        {
            var form = LegalForms.FirstOrDefault(f => all.AsSpan(i).StartsWith(f));
            if (form is null) kept.Add(all[i++]); else i += form.Length;
        }
        return kept.Count > 0 ? kept : [.. all];
    }

    /// <summary>Tên với một từ đủ dài được để trống: hai tên cùng khóa thì chỉ khác nhau ở từ đó.</summary>
    private static IEnumerable<(string Pattern, string Word)> Patterns(List<string> words)
    {
        for (var i = 0; i < words.Count; i++)
            if (words[i].Length >= MinTypoLength && !words[i].Any(char.IsDigit))
                yield return (string.Join(' ', words.Select((w, j) => j == i ? "*" : w)), words[i]);
    }

    /// <summary>Thừa, thiếu, sai một chữ hoặc đảo hai chữ liền nhau.</summary>
    private static bool OneMistake(string a, string b)
    {
        if (a.Length > b.Length) (a, b) = (b, a);
        if (b.Length - a.Length > 1 || a == b) return false;
        var i = 0;
        while (i < a.Length && a[i] == b[i]) i++;
        if (a.Length < b.Length) return a[i..] == b[(i + 1)..];
        if (a[(i + 1)..] == b[(i + 1)..]) return true;
        return i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i] && a[(i + 2)..] == b[(i + 2)..];
    }

    private static List<T> Bucket<T>(Dictionary<string, List<T>> map, string key)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        return list;
    }
}
