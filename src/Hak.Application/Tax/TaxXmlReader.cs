using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Hak.Domain.Common;
using Hak.Domain.Tax;

namespace Hak.Application.Tax;

public sealed record TaxXmlContent(string? FormId, string? Version, string? Period, string? TaxCode, string? SupplementNo, IReadOnlyDictionary<string, decimal> Values, IReadOnlyList<string> Repeated, IReadOnlyList<TaxXmlAppendix> Appendices);
/// <summary>Một phụ lục trong tệp: số theo mã (dòng tổng, mẫu dạng chỉ tiêu) và các dòng bảng kê (tên thẻ viết hoa bỏ "ct", giá trị nguyên văn).</summary>
public sealed record TaxXmlAppendix(string Name, IReadOnlyDictionary<string, decimal> Values, IReadOnlyList<IReadOnlyDictionary<string, string>> Rows);

/// <summary>
/// Đọc tệp XML tờ khai do phần mềm kê khai kết xuất để ĐỐI CHIẾU với dự thảo. Phụ lục (thẻ PLuc) đọc riêng: mã của phụ lục trùng mã của tờ khai chính. Phần mềm không tự tạo XML để nộp: chưa có lược đồ chính thức của cơ quan thuế cho tờ khai.
/// Chỉ tiêu được nhận theo tên thẻ dạng ct23, ct23a; tệp có cấu trúc khác thì báo không đọc được, không đoán.
/// </summary>
public static class TaxXmlReader
{
    public const int MaxChars = 5_000_000;

    public static TaxXmlContent Read(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml) || xml.Length > MaxChars) throw new DomainException(ErrorCodes.ValidationFailed, "Tệp XML rỗng hoặc quá lớn.");
        XDocument doc;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxChars });
            doc = XDocument.Load(reader);
        }
        catch (XmlException) { throw new DomainException(ErrorCodes.ValidationFailed, "Tệp không phải XML hợp lệ."); }
        // Thẻ PLuc chứa các phụ lục; mỗi con trực tiếp là một phụ lục.
        var attached = doc.Descendants().Where(e => e.Name.LocalName.Equals("PLuc", StringComparison.OrdinalIgnoreCase)).SelectMany(e => e.Elements()).Where(e => e.HasElements).ToList();
        var main = doc.Descendants().Where(e => !e.HasElements && !e.Ancestors().Any(attached.Contains)).ToList();
        string? Tag(params string[] names) => main.FirstOrDefault(e => names.Contains(e.Name.LocalName, StringComparer.OrdinalIgnoreCase))?.Value.Trim() is { Length: > 0 } v ? v : null;
        var (values, repeated) = Numbers(main);
        if (values.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Không tìm thấy chỉ tiêu nào (thẻ dạng ct23) trong tệp. Tệp này có thể không phải tờ khai hoặc có cấu trúc khác.");
        return new(Tag("maTKhai"), Tag("pbanTKhaiXML", "pbanDVu"), Tag("kyKKhai"), Tag("mst"), Tag("soLan"), values, repeated.Order(StringComparer.Ordinal).ToList(), attached.Select(Appendix).ToList());
    }

    private static bool IsCode(string name) => name.StartsWith("ct", StringComparison.OrdinalIgnoreCase) && name.Length is >= 3 and <= 30 && name.AsSpan(2).ToString().All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static (Dictionary<string, decimal> Values, HashSet<string> Repeated) Numbers(IEnumerable<XElement> leaves)
    {
        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var repeated = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in leaves)
        {
            var name = e.Name.LocalName;
            if (!IsCode(name) || name.Length > 6 || !name.Any(char.IsAsciiDigit)) continue;
            var code = TaxCodes.Normalize(name[2..]);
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
    /// Dòng bảng kê là phần tử có ô ct… và nằm trong một khung con của phụ lục, hoặc có phần tử anh em cùng tên. Chưa có tệp HTKK thật để đối chiếu tên thẻ của dòng,
    /// nên chỉ dựa vào cấu trúc lặp và mã ct; tệp đặt tên khác thì số dòng bằng 0 và nơi so sánh phải báo.
    /// </summary>
    private static TaxXmlAppendix Appendix(XElement root)
    {
        var rows = root.Descendants().Where(e => e.Elements().Count(c => !c.HasElements && IsCode(c.Name.LocalName)) > 1
            && (e.Parent != root || root.Elements(e.Name).Count() > 1)).ToList();
        var cells = rows.Select(r => (IReadOnlyDictionary<string, string>)r.Elements().Where(c => !c.HasElements && IsCode(c.Name.LocalName) && c.Value.Trim().Length > 0)
            .GroupBy(c => TaxCodes.Normalize(c.Name.LocalName[2..])).ToDictionary(g => g.Key, g => g.First().Value.Trim(), StringComparer.Ordinal)).ToList();
        var (values, _) = Numbers(root.Descendants().Where(e => !e.HasElements && !e.Ancestors().Any(rows.Contains)));
        return new(root.Name.LocalName, values, cells);
    }
}
