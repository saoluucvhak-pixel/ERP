using System.Globalization;
using System.Text.RegularExpressions;

namespace Hak.Domain.Common;

/// <summary>
/// Ô tìm thông minh của các danh sách, chạy ở máy chủ trên toàn bộ dữ liệu (không chỉ trang đã tải). Cùng cách hiểu với `web/src/filter.ts`,
/// hai bên chạy chung bộ ca tests/search-cases.json: nhiều từ (đủ mọi từ mới khớp), không phân biệt hoa thường, dấu và dấu câu, cụm trong ngoặc kép,
/// so sánh số tiền (&gt;500tr, &lt;=2ty, =100.000). Từ viết giống số tiền mà không đọc được thì báo lỗi (<see cref="Errors"/>), không coi là từ khóa.
/// </summary>
public sealed partial class ListSearch
{
    /// <summary>Số tiền trong điều kiện phải nhỏ hơn mức này (một triệu tỷ).</summary>
    public const decimal Limit = 1_000_000_000_000_000m;

    /// <summary>Số chữ số lẻ tối đa của số tiền trong điều kiện, như chỗ lưu.</summary>
    public const int MaxDecimals = MoneyMath.StorageScale;

    private readonly List<string> _words = [];
    private readonly List<(string Op, decimal Value)> _amounts = [];
    private readonly List<string> _errors = [];

    public bool IsEmpty => _words.Count == 0 && _amounts.Count == 0;
    public bool HasAmount => _amounts.Count > 0;
    public IReadOnlyList<(string Op, decimal Value)> Amounts => _amounts;
    public IReadOnlyList<string> Words => _words;

    /// <summary>Các điều kiện viết giống số tiền mà không đọc được (sai số, đơn vị lạ, quá lớn, quá 4 chữ số lẻ).</summary>
    public IReadOnlyList<string> Errors => _errors;

    public static ListSearch Parse(string? text)
    {
        var s = new ListSearch();
        foreach (Match m in Tokens().Matches(text ?? ""))
        {
            var phrase = m.Groups[1].Success;
            var raw = phrase ? m.Groups[1].Value : m.Groups[2].Value;
            if (!phrase)
            {
                var amount = Amount(raw, out var error);
                if (error is not null) { s._errors.Add(error); continue; }
                if (amount is { } a) { s._amounts.Add(a); continue; }
            }
            var word = VnText.Plain(raw);
            if (word.Length > 0) s._words.Add(word);
        }
        return s;
    }

    /// <summary>Báo lỗi cho người dùng thay vì lặng lẽ bỏ điều kiện (sẽ mở rộng kết quả) hoặc coi nó là từ khóa (sẽ không ra dòng nào).</summary>
    public ListSearch ThrowIfInvalid()
    {
        if (_errors.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, string.Join(" ", _errors));
        return this;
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

    /// <summary>null và không lỗi: từ này không phải điều kiện số. Có lỗi: viết giống điều kiện số mà không đọc được.</summary>
    private static (string, decimal)? Amount(string token, out string? error)
    {
        error = null;
        var m = AmountToken().Match(token);
        if (!m.Success) return null;
        var unitText = m.Groups[3].Value;
        int? exponent = VnText.Plain(unitText) switch
        {
            "" => 0, "k" or "nghin" or "ngan" => 3, "tr" or "m" or "trieu" => 6, "ty" or "b" => 9, _ => null,
        };
        if (exponent is not { } exp)
        {
            error = $"Điều kiện \"{token}\": đơn vị \"{unitText}\" không rõ, dùng k, nghìn, ngàn, tr, triệu hoặc tỷ.";
            return null;
        }
        var digits = m.Groups[2].Value;
        // Có đơn vị (tr, tỷ) thì "1.125tr" là số lẻ; không có đơn vị thì đọc như ô tiền: dấu chấm nhóm ba (không bắt đầu bằng 0) là ngăn nghìn.
        var number = exp > 0 && SingleDot().IsMatch(digits) ? digits : Canonical(digits);
        if (number is null || !decimal.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            error = $"Điều kiện \"{token}\": số không đúng định dạng (ví dụ =1.500.000 hoặc >1,5tr).";
            return null;
        }
        for (var i = 0; i < exp; i++) value *= 10m;
        if (!MoneyMath.HasAtMostDecimals(value, MaxDecimals))
        {
            error = $"Điều kiện \"{token}\": số tiền chỉ có tối đa {MaxDecimals} chữ số lẻ.";
            return null;
        }
        if (value >= Limit)
        {
            error = $"Điều kiện \"{token}\": số quá lớn, tối đa dưới một triệu tỷ.";
            return null;
        }
        return (m.Groups[1].Value, value);
    }

    /// <summary>"1.234.567,5" → "1234567.5", "0.500" → "0.500" (là 0,5), "1.500" → "1500"; dạng khác (1.2.3, 12.34,56) → null.</summary>
    private static string? Canonical(string t)
    {
        if (t.Contains(','))
        {
            var c = WithComma().Match(t);
            return c.Success ? c.Groups[1].Value.Replace(".", "") + "." + c.Groups[2].Value : null;
        }
        if (Grouped().IsMatch(t)) return t.Replace(".", "");
        return DigitsOnly().IsMatch(t) ? t : null;
    }

    [GeneratedRegex("\"([^\"]+)\"|(\\S+)")] private static partial Regex Tokens();
    [GeneratedRegex(@"^(>=|<=|>|<|=)([0-9][0-9.,]*)(\p{L}*)$")] private static partial Regex AmountToken();
    [GeneratedRegex(@"^([0-9]{1,3}(?:\.[0-9]{3})+|[0-9]+),([0-9]+)$")] private static partial Regex WithComma();
    [GeneratedRegex(@"^[1-9][0-9]{0,2}(\.[0-9]{3})+$")] private static partial Regex Grouped();
    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)?$")] private static partial Regex DigitsOnly();
    [GeneratedRegex(@"^[0-9]+\.[0-9]+$")] private static partial Regex SingleDot();
}
