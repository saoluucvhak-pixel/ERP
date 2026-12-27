using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hak.Domain.Common;

namespace Hak.Application.Forms;

/// <summary>
/// Một ô nhập. Type: text, note (nhiều dòng), date, choice, money, price, quantity, rate, employee, item, asset, cashAccount, currency, person (tách thành ba ô: họ tên, chức vụ, đại diện).
/// Computed: chỉ do công thức tính. Server: máy chủ lấy từ sổ, bỏ qua số gửi lên. NotNegative: kết quả âm là nhập sai.
/// </summary>
public sealed record FormField(string Key, string Label, string Type, bool Required = false, bool Computed = false, bool Server = false, bool NotNegative = false, bool Signed = false, bool Unique = false, bool Source = false,
    string? Hint = null, string? Initial = null, string[]? Aliases = null, Dictionary<string, string>? Options = null)
{
    [JsonIgnore] public bool IsNumber => Type is "money" or "price" or "quantity" or "rate";
}

/// <summary>
/// Công thức của một ô. Tên không có dấu là ô của dòng, "@" là ô đầu bảng, "#" là tổng các dòng. Đuôi "%" chia 100; đuôi "!" ở tổng là số bắt buộc phải có; "-" là trừ.
/// Tích chỉ tính khi đủ thừa số, khi đó số gõ tay bị thay; Keep: có số gõ tay thì giữ. Carry: lấy ô đó của dòng ngay trên.
/// </summary>
public sealed record FormFormula(string Set, string[]? Sum = null, string[]? Product = null, string? Divide = null, string? Carry = null, string? When = null, string? Unless = null, bool Keep = false);

public sealed record FormDefinition(string No, string Key, string Name, string Area, string Read, string Write, List<FormField> Header, List<FormField> Lines, List<FormFormula> Formulas, bool Sensitive = false, bool Sheet = false,
    string? Period = null, bool Department = false, string? DepartmentLabel = null, bool DepartmentRequired = false, bool Voucher = false, string? VoucherLabel = null, string? Partner = null, bool PartnerRequired = false,
    bool Source = false, string? From = null, string? Note = null, string? Total = null);

/// <summary>Ô nhập và công thức của các mẫu, khai một lần ở forms.json; màn nhập, tệp Excel và máy chủ cùng dùng bản này.</summary>
public static class FormCatalog
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public static readonly IReadOnlyList<FormDefinition> All = Load();

    public static FormDefinition Get(string? no) => All.FirstOrDefault(f => f.No == no) ?? throw new DomainException(ErrorCodes.NotFound, "Không có mẫu này.");

    private static List<FormDefinition> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Hak.Forms.json") ?? throw new InvalidOperationException("Thiếu tệp khai báo mẫu chứng từ.");
        return JsonSerializer.Deserialize<List<FormDefinition>>(stream, Json)!.Select(f => f with { Header = f.Header.SelectMany(Expand).ToList() }).ToList();
    }

    /// <summary>Người tham gia có ba ô: họ tên, chức vụ, đại diện.</summary>
    private static IEnumerable<FormField> Expand(FormField f) => f.Type != "person" ? [f]
        : [f with { Key = f.Key + "Name", Label = f.Label + ": họ tên", Type = "text" }, new(f.Key + "Title", f.Label + ": chức vụ", "text"), new(f.Key + "Of", f.Label + ": đại diện", "text")];
}
