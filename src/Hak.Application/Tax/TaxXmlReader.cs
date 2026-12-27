using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Hak.Domain.Common;
using Hak.Domain.Tax;

namespace Hak.Application.Tax;

public sealed record TaxXmlContent(string? FormId, string? Version, string? Period, string? TaxCode, string? SupplementNo, IReadOnlyDictionary<string, decimal> Values, IReadOnlyList<string> Repeated, IReadOnlyList<TaxXmlAppendix> Appendices);
/// <summary>Một dòng bảng kê: mã cột (viết chuẩn) và giá trị nguyên văn; <see cref="Section"/> có khi bảng ánh xạ chỉ rõ dòng thuộc phần nào.</summary>
public sealed record TaxXmlRow(int? Section, IReadOnlyDictionary<string, string> Cells);
/// <summary>Một phụ lục trong tệp: số theo mã, các dòng bảng kê và tên thẻ chưa có trong bảng ánh xạ. <see cref="Code"/> có khi bảng ánh xạ ghi rõ tên thẻ này là phụ lục nào.</summary>
public sealed record TaxXmlAppendix(string Name, string? Code, IReadOnlyDictionary<string, decimal> Values, IReadOnlyList<TaxXmlRow> Rows, IReadOnlyList<string> Unmapped);

/// <summary>
/// Đọc tệp XML tờ khai do phần mềm kê khai kết xuất để ĐỐI CHIẾU với dự thảo. Phụ lục (thẻ PLuc) đọc riêng: mã của phụ lục trùng mã của tờ khai chính. Phần mềm không tự tạo XML để nộp: chưa có lược đồ chính thức của cơ quan thuế cho tờ khai.
/// Tên thẻ lấy từ <see cref="TaxXmlMap"/>; tệp có cấu trúc khác thì báo không đọc được, không đoán.
/// </summary>
public static class TaxXmlReader
{
    public const int MaxChars = 5_000_000;

    public static TaxXmlContent Read(string xml, TaxXmlMap? map = null)
    {
        if (string.IsNullOrWhiteSpace(xml) || xml.Length > MaxChars) throw new DomainException(ErrorCodes.ValidationFailed, "Tệp XML rỗng hoặc quá lớn.");
        XDocument doc;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxChars });
            doc = XDocument.Load(reader);
        }
        catch (XmlException) { throw new DomainException(ErrorCodes.ValidationFailed, "Tệp không phải XML hợp lệ."); }
        map ??= TaxXmlMap.For(doc);
        // Thẻ PLuc chứa các phụ lục; mỗi con trực tiếp là một phụ lục.
        var attached = doc.Descendants().Where(e => map.Attachments.Contains(e.Name.LocalName, StringComparer.OrdinalIgnoreCase)).SelectMany(e => e.Elements()).Where(e => e.HasElements).ToList();
        var main = doc.Descendants().Where(e => !e.HasElements && !e.Ancestors().Any(attached.Contains)).ToList();
        string? Tag(IReadOnlyList<string> names) => names.Select(n => main.FirstOrDefault(e => e.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase))?.Value.Trim()).FirstOrDefault(v => v is { Length: > 0 });   // tên đứng trước trong bảng ánh xạ được ưu tiên
        var (values, repeated) = Numbers(main, map);
        if (values.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Không tìm thấy chỉ tiêu nào (thẻ dạng ct23) trong tệp. Tệp này có thể không phải tờ khai hoặc có cấu trúc khác.");
        return new(Tag(map.Tags.Form), Tag(map.Tags.Version), Tag(map.Tags.Period), Tag(map.Tags.TaxCode), Tag(map.Tags.Supplement), values, repeated.Order(StringComparer.Ordinal).ToList(), attached.Select(a => Appendix(a, map)).ToList());
    }

    private static (Dictionary<string, decimal> Values, HashSet<string> Repeated) Numbers(IEnumerable<XElement> leaves, TaxXmlMap map, TaxXmlAppendixMap? appendix = null)
    {
        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var repeated = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in leaves)
        {
            if (map.CodeOf(e, appendix) is not { } code) continue;
            if (!map.IsNamed(e, appendix) && (code.Length > 4 || !code.Any(char.IsAsciiDigit))) continue;   // theo quy ước tiền tố thì mã phải ngắn và có số; ô chữ như ctTen không phải số liệu
            var text = e.Value.Trim();
            if (text.Length == 0) continue;
            if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
            {
                if (bool.TryParse(text, out var flag)) v = flag ? 1 : 0; else continue;   // ô chữ (tên, địa chỉ) không phải số liệu
            }
            if (!values.TryAdd(code, v)) repeated.Add(code);   // bảng kê nhiều dòng dùng lại tên thẻ: không cộng, không so
        }
        foreach (var r in repeated) values.Remove(r);
        return (values, repeated);
    }

    /// <summary>
    /// Dòng bảng kê theo đường dẫn ghi trong bảng ánh xạ. Bảng ánh xạ chưa có đường dẫn thì nhận theo cấu trúc: phần tử có từ hai ô mang mã và nằm trong một khung con của phụ lục, hoặc có phần tử anh em cùng tên.
    /// Tệp đặt tên khác thì số dòng bằng 0 và nơi so sánh phải báo.
    /// </summary>
    private static TaxXmlAppendix Appendix(XElement root, TaxXmlMap all)
    {
        var map = all.Appendix(root.Name.LocalName);
        string? Code(XElement e) => all.CodeOf(e, map);
        var rows = map?.Rows is { Count: > 0 } paths
            ? paths.SelectMany(p => p.Path.Split('/').Aggregate((IEnumerable<XElement>)[root], (at, name) => at.Elements().Where(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))).Select(e => (Element: e, Section: (int?)p.Section))).ToList()
            : root.Descendants().Where(e => e.Elements().Count(c => !c.HasElements && Code(c) is not null) > 1 && (e.Parent != root || root.Elements(e.Name).Count() > 1)).Select(e => (Element: e, Section: (int?)null)).ToList();
        var cells = rows.Select(r => new TaxXmlRow(r.Section, r.Element.Elements().Where(c => !c.HasElements && Code(c) is not null && c.Value.Trim().Length > 0)
            .GroupBy(c => Code(c)!).ToDictionary(g => g.Key, g => g.First().Value.Trim(), StringComparer.Ordinal))).ToList();
        var inside = rows.Select(r => r.Element).ToHashSet();
        var (values, _) = Numbers(root.Descendants().Where(e => !e.HasElements && !e.Ancestors().Any(inside.Contains)), all, map);
        var unknown = root.Descendants().Where(e => !e.HasElements && Code(e) is null).Select(e => e.Name.LocalName).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return new(root.Name.LocalName, map?.Code, values, cells, unknown);
    }
}
