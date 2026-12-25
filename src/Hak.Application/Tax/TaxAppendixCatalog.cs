using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hak.Domain.Common;
using Hak.Domain.Tax;

namespace Hak.Application.Tax;

/// <summary>Cột của bảng kê. <see cref="Source"/> null = phần mềm chưa có số, để trống kèm <see cref="Note"/>; <see cref="Total"/> là mã ô tổng của cột.</summary>
public sealed record TaxAppendixColumn(string Code, string Label, string Kind = "money", string? Source = null, string? Total = null, string? Note = null);
/// <summary>Phần của phụ lục: hoặc danh sách chỉ tiêu, hoặc bảng nhiều dòng lấy từ <see cref="Source"/>. <see cref="Blank"/>: lý do phần này để trống.</summary>
public sealed record TaxAppendixPart(string Title, string? Source = null, string? Blank = null, IReadOnlyList<TaxAppendixColumn>? Columns = null, IReadOnlyList<TaxIndicator>? Indicators = null);
/// <summary>Số của phụ lục phải khớp chỉ tiêu nào của tờ khai chính ("C3a+D2b" = cộng hai chỉ tiêu).</summary>
public sealed record TaxAppendixLink(string Form, string Label, string Measure);
/// <summary><see cref="Needs"/>: chỉ lập khi đã khai dữ liệu tương ứng (INCENTIVE, ALLOCATION). Bỏ khỏi JSON khi trống để dấu vân tay của các mẫu cũ, và xác nhận đã có, không đổi.</summary>
public sealed record TaxAppendixDefinition(string Key, string Parent, string Code, string Title, string Circular, bool People, IReadOnlyList<string> Sources, string? Note, IReadOnlyList<TaxAppendixPart> Sections, IReadOnlyList<TaxAppendixLink> Reconcile,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Needs = null);

/// <summary>Phụ lục của các tờ khai, đọc từ JSON nhúng (Tax/Appendices). Xác nhận đối chiếu riêng từng phụ lục như tờ khai chính.</summary>
public static class TaxAppendixCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<(IReadOnlyList<TaxAppendixDefinition> All, IReadOnlyDictionary<string, string> Hashes)> Data = new(Load);

    public static IReadOnlyList<TaxAppendixDefinition> All => Data.Value.All;
    public static IReadOnlyList<TaxAppendixDefinition> Of(string formKey) => All.Where(a => a.Parent == formKey).ToList();
    public static string? HashOf(string key) => Data.Value.Hashes.GetValueOrDefault(key);

    /// <summary>Phần chỉ tiêu dưới dạng mẫu để dùng chung bộ tính của tờ khai.</summary>
    public static TaxFormDefinition AsForm(TaxAppendixDefinition a, TaxAppendixPart part) => new(a.Key, a.Code, a.Title, "", a.Circular, [], default, null, "0", null, a.Sources, a.Note, part.Indicators!, []);

    private static (IReadOnlyList<TaxAppendixDefinition>, IReadOnlyDictionary<string, string>) Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        var all = new List<TaxAppendixDefinition>();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("Hak.TaxAppendices.", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var r = new StreamReader(asm.GetManifestResourceStream(name)!);
            var a = JsonSerializer.Deserialize<TaxAppendixDefinition>(r.ReadToEnd(), Json) ?? throw new InvalidOperationException(name);
            Validate(a);
            all.Add(a);
        }
        return (all, all.ToDictionary(a => a.Key, a => TaxFormCatalog.Sha(JsonSerializer.Serialize(a, Json)), StringComparer.Ordinal));
    }

    private static void Validate(TaxAppendixDefinition a)
    {
        foreach (var part in a.Sections)
        {
            if ((part.Columns is null) == (part.Indicators is null)) throw new DomainException(ErrorCodes.ValidationFailed, $"Phụ lục {a.Key}: mỗi phần là bảng hoặc danh sách chỉ tiêu.");
            if (part.Indicators is not null) { TaxFormEvaluator.Validate(AsForm(a, part)); continue; }
            var codes = part.Columns!.Select(c => c.Code).Concat(part.Columns!.Where(c => c.Total is not null).Select(c => c.Total!)).ToList();
            if (codes.Distinct(StringComparer.Ordinal).Count() != codes.Count) throw new DomainException(ErrorCodes.ValidationFailed, $"Phụ lục {a.Key}: mã cột hoặc mã tổng bị trùng.");
        }
    }
}
