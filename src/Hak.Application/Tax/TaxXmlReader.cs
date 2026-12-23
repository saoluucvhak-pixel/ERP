using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Hak.Domain.Common;
using Hak.Domain.Tax;

namespace Hak.Application.Tax;

public sealed record TaxXmlContent(string? FormId, string? Version, string? Period, string? TaxCode, string? SupplementNo, IReadOnlyDictionary<string, decimal> Values, IReadOnlyList<string> Repeated);

/// <summary>
/// Đọc tệp XML tờ khai do phần mềm kê khai kết xuất để ĐỐI CHIẾU với dự thảo. Phần mềm không tự tạo XML để nộp: chưa có lược đồ chính thức của cơ quan thuế cho tờ khai.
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
        string? Tag(params string[] names) => doc.Descendants().FirstOrDefault(e => !e.HasElements && names.Contains(e.Name.LocalName, StringComparer.OrdinalIgnoreCase))?.Value.Trim() is { Length: > 0 } v ? v : null;
        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var repeated = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in doc.Descendants().Where(e => !e.HasElements))
        {
            var name = e.Name.LocalName;
            if (!name.StartsWith("ct", StringComparison.OrdinalIgnoreCase) || name.Length is < 3 or > 6 || !name.AsSpan(2).ToString().All(char.IsAsciiLetterOrDigit) || !name.Any(char.IsAsciiDigit)) continue;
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
        if (values.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Không tìm thấy chỉ tiêu nào (thẻ dạng ct23) trong tệp. Tệp này có thể không phải tờ khai hoặc có cấu trúc khác.");
        return new(Tag("maTKhai"), Tag("pbanTKhaiXML", "pbanDVu"), Tag("kyKKhai"), Tag("mst"), Tag("soLan"), values, repeated.Order(StringComparer.Ordinal).ToList());
    }
}
