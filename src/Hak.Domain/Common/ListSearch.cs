using System.Globalization;
using System.Text.RegularExpressions;

namespace Hak.Domain.Common;

/// <summary>
/// Ô tìm thông minh của các danh sách, chạy ở máy chủ trên toàn bộ dữ liệu (không chỉ trang đã tải). Cùng cách hiểu với `web/src/filter.ts`:
/// nhiều từ (đủ mọi từ mới khớp), không phân biệt hoa thường và dấu, cụm trong ngoặc kép, so sánh số tiền (&gt;500tr, &lt;=2ty, =100.000).
/// </summary>
public sealed partial class ListSearch
{
    private readonly List<string> _words = [];
    private readonly List<(string Op, decimal Value)> _amounts = [];

    public bool IsEmpty => _words.Count == 0 && _amounts.Count == 0;
    public bool HasAmount => _amounts.Count > 0;

    public static ListSearch Parse(string? text)
    {
        var s = new ListSearch();
        foreach (Match m in Tokens().Matches(text ?? ""))
        {
            var phrase = m.Groups[1].Success;
            var raw = phrase ? m.Groups[1].Value : m.Groups[2].Value;
            if (!phrase && Amount(raw) is { } a) { s._amounts.Add(a); continue; }
            var word = VnText.Plain(raw);
            if (word.Length > 0) s._words.Add(word);
        }
        return s;
    }

    /// <summary>
    /// <paramref name="number"/> là số chứng từ nội bộ: từ một, hai ký tự không so với số này vì số nào cũng có năm (gõ "2" sẽ khớp tất cả).
    /// <paramref name="amounts"/> là các cách nêu số tiền của dòng (tiền hàng, tổng thanh toán); một số thỏa mọi điều kiện là khớp.
    /// </summary>
    public bool Matches(string number, IEnumerable<string?> texts, params decimal[] amounts)
    {
        if (_words.Count > 0)
        {
            var no = VnText.Plain(number);
            var text = VnText.Plain(string.Join(" | ", texts.Where(t => !string.IsNullOrWhiteSpace(t))));
            if (!_words.All(w => text.Contains(w, StringComparison.Ordinal) || (w.Length > 2 && no.Contains(w, StringComparison.Ordinal)))) return false;
        }
        return _amounts.Count == 0 || amounts.Any(v => _amounts.All(c => Holds(c.Op, v, c.Value)));
    }

    private static bool Holds(string op, decimal v, decimal limit) => op switch { ">" => v > limit, "<" => v < limit, ">=" => v >= limit, "<=" => v <= limit, _ => v == limit };

    private static (string, decimal)? Amount(string token)
    {
        var m = AmountToken().Match(token);
        if (!m.Success) return null;
        decimal? unit = VnText.Plain(m.Groups[3].Value) switch { "" => 1m, "k" or "nghin" => 1_000m, "tr" or "m" or "trieu" => 1_000_000m, "ty" or "b" => 1_000_000_000m, _ => null };
        if (unit is null) return null;
        var digits = m.Groups[2].Value;
        // Có đơn vị (tr, tỷ) thì "1.125tr" là số lẻ; không có đơn vị thì dấu chấm nhóm ba là ngăn nghìn như ô tiền.
        if (Grouped().IsMatch(digits) && !(unit > 1 && SingleDot().IsMatch(digits))) digits = digits.Replace(".", "").Replace(',', '.');
        else if (digits.Contains(',')) digits = digits.Replace(',', '.');
        return decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && v < 1_000_000_000_000m ? (m.Groups[1].Value, v * unit.Value) : null;
    }

    [GeneratedRegex("\"([^\"]+)\"|(\\S+)")] private static partial Regex Tokens();
    [GeneratedRegex(@"^(>=|<=|>|<|=)(\d[\d.,]*)(\p{L}*)$")] private static partial Regex AmountToken();
    [GeneratedRegex(@"^\d{1,3}(\.\d{3})+(,\d+)?$")] private static partial Regex Grouped();
    [GeneratedRegex(@"^\d+\.\d+$")] private static partial Regex SingleDot();
}
