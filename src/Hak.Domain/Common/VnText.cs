using System.Globalization;
using System.Text;

namespace Hak.Domain.Common;

/// <summary>So chữ tiếng Việt không phân biệt dấu, hoa thường và dấu câu.</summary>
public static class VnText
{
    /// <summary>Chữ thường không dấu, dấu câu thành một khoảng trắng: "Gỗ Keo-Tràm" → "go keo tram".</summary>
    public static string Plain(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;   // dấu tổ hợp (tệp từ máy Mac): bỏ dấu, không tách chữ
            var x = char.ToLowerInvariant(c);
            x = Fold.TryGetValue(x, out var b) ? b : x;
            sb.Append(char.IsLetterOrDigit(x) ? x : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    // The server runs with invariant globalization (no Unicode decomposition), so Vietnamese letters are folded by table.
    private static readonly Dictionary<char, char> Fold = new[]
    {
        ("àáạảãâầấậẩẫăằắặẳẵ", 'a'), ("èéẹẻẽêềếệểễ", 'e'), ("ìíịỉĩ", 'i'), ("òóọỏõôồốộổỗơờớợởỡ", 'o'),
        ("ùúụủũưừứựửữ", 'u'), ("ỳýỵỷỹ", 'y'), ("đ", 'd'),
    }.SelectMany(p => p.Item1.Select(c => (c, p.Item2))).ToDictionary(p => p.c, p => p.Item2);
}
