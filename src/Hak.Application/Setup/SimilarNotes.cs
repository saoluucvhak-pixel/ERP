using Hak.Domain.Catalog;

namespace Hak.Application.Setup;

/// <summary>Ghi chú tên gần trùng khi nhập danh mục từ tệp: so với danh mục đã có và với các dòng phía trên trong cùng tệp. Không chặn việc nhập.</summary>
internal sealed class SimilarNotes(bool ignoreLegalForms)
{
    private const int MaxNotes = 50;
    private readonly NameIndex<string> index = new(ignoreLegalForms);
    private readonly Dictionary<string, string> labels = new(StringComparer.Ordinal), byTax = new(StringComparer.Ordinal);
    private readonly List<string> found = [];

    public void Add(string code, string name, string? taxCode = null)
    {
        labels[code] = $"{code} – {name}";
        index.Add(code, name);
        if (SimilarNameService.TaxKey(taxCode) is { } tax) byTax.TryAdd(tax, code);
    }

    /// <summary>Xét một dòng của tệp rồi đưa chính dòng đó vào danh sách để các dòng sau so tiếp.</summary>
    public void Check(int line, string code, string name, string? taxCode = null)
    {
        if (index.Find(name) is [var hit, ..])
            found.Add($"Dòng {line}: tên '{name}' {(hit.Kind == NameMatchKind.Same ? "trùng" : "gần trùng")} với {labels[hit.Key]} — kiểm tra trước khi nhập.");
        else if (SimilarNameService.TaxKey(taxCode) is { } tax && byTax.TryGetValue(tax, out var same))
            found.Add($"Dòng {line}: mã số thuế {taxCode!.Trim()} đã có ở {labels[same]} — kiểm tra trước khi nhập.");
        Add(code, name, taxCode);
    }

    public void WriteTo(List<string> notes)
    {
        notes.AddRange(found.Take(MaxNotes));
        if (found.Count > MaxNotes) notes.Add($"Còn {found.Count - MaxNotes} dòng khác có tên hoặc mã số thuế trùng với mục khác.");
    }
}
