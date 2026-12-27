using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;

namespace Hak.Application.Tax;

/// <summary>Tên thẻ của phần nhận diện tờ khai.</summary>
public sealed record TaxXmlTags(IReadOnlyList<string> Form, IReadOnlyList<string> Version, IReadOnlyList<string> Period, IReadOnlyList<string> TaxCode, IReadOnlyList<string> Supplement);
/// <summary>Đường dẫn (tên thẻ cách nhau bằng "/") tới các dòng của một phần bảng kê; <see cref="Section"/> là thứ tự phần trong mẫu phụ lục, tính từ 0.</summary>
public sealed record TaxXmlRowMap(string Path, int Section);
/// <summary>Một phụ lục: tên thẻ trong tệp, mã phụ lục của phần mềm, nơi có dòng và tên thẻ riêng của ô (tên thẻ, hoặc "thẻ cha/tên thẻ" khi hai phần dùng cùng tên → mã cột hoặc mã ô tổng).</summary>
public sealed record TaxXmlAppendixMap(string Code, IReadOnlyList<string> Names, IReadOnlyList<TaxXmlRowMap>? Rows = null, IReadOnlyDictionary<string, string>? Cells = null);

/// <summary>
/// Bảng ánh xạ tên thẻ của tệp XML sang mã chỉ tiêu, tách khỏi phần đọc tệp. Mỗi tệp JSON trong Tax/XmlMaps là một bảng; <see cref="FormIds"/> là các mã tờ khai (maTKhai) dùng bảng đó, không có bảng riêng thì dùng "default".
/// Bảng "default" đã đối chiếu với tệp HTKK thật (docs/audit/2026-12-27-htkk-xml.md). Tờ khai có tên thẻ khác: chép default.json thành tệp mới, ghi formIds và tên thẻ thật; không phải sửa mã.
/// </summary>
public sealed record TaxXmlMap(string Key, string Source, IReadOnlyList<string> FormIds, TaxXmlTags Tags, IReadOnlyList<string> Attachments, string CodePrefix, IReadOnlyDictionary<string, string> Cells, IReadOnlyList<TaxXmlAppendixMap> Appendices)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<IReadOnlyList<TaxXmlMap>> Data = new(Load);

    public static TaxXmlMap Default => Data.Value.Single(m => m.Key == "default");
    public static TaxXmlMap Parse(string json) => JsonSerializer.Deserialize<TaxXmlMap>(json, Json) ?? throw new InvalidOperationException("Bảng ánh xạ XML rỗng.");

    public static TaxXmlMap For(XDocument doc)
    {
        var ids = doc.Descendants().Where(e => !e.HasElements && Default.Tags.Form.Contains(e.Name.LocalName, StringComparer.OrdinalIgnoreCase)).Select(e => e.Value.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Data.Value.FirstOrDefault(m => m.FormIds.Any(ids.Contains)) ?? Default;
    }

    public TaxXmlAppendixMap? Appendix(string name) => Appendices.FirstOrDefault(a => a.Names.Contains(name, StringComparer.OrdinalIgnoreCase));

    /// <summary>Mã của một ô theo tên thẻ: tên ghi riêng trong bảng trước, rồi tới quy ước tiền tố; null = thẻ chưa biết.</summary>
    public string? CodeOf(XElement cell, TaxXmlAppendixMap? appendix = null)
    {
        if (Named(cell, appendix) is { } own) return Hak.Domain.Tax.TaxCodes.Normalize(own);
        var tag = cell.Name.LocalName;
        return tag.StartsWith(CodePrefix, StringComparison.OrdinalIgnoreCase) && tag.Length > CodePrefix.Length && tag.Length <= 30 && tag[CodePrefix.Length..].All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? Hak.Domain.Tax.TaxCodes.Normalize(tag[CodePrefix.Length..]) : null;
    }

    /// <summary>Tên thẻ được ghi riêng trong bảng ánh xạ, không phải suy từ tiền tố.</summary>
    public bool IsNamed(XElement cell, TaxXmlAppendixMap? appendix = null) => Named(cell, appendix) is not null;

    private string? Named(XElement cell, TaxXmlAppendixMap? appendix)
    {
        if ((appendix is null ? Cells : appendix.Cells) is not { Count: > 0 } cells) return null;
        string? By(string name) => cells.FirstOrDefault(c => c.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
        return By($"{cell.Parent?.Name.LocalName}/{cell.Name.LocalName}") ?? By(cell.Name.LocalName);
    }

    private static IReadOnlyList<TaxXmlMap> Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        return asm.GetManifestResourceNames().Where(n => n.StartsWith("Hak.TaxXmlMaps.", StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(n => { using var r = new StreamReader(asm.GetManifestResourceStream(n)!); return Parse(r.ReadToEnd()); }).ToList();
    }
}
