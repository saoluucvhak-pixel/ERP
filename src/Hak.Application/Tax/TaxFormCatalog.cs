using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hak.Domain.Common;
using Hak.Domain.Tax;

namespace Hak.Application.Tax;

/// <summary>Loại hồ sơ thuế phần mềm chưa lập được: nêu rõ khi nào cần và còn thiếu dữ liệu gì.</summary>
public sealed record UnsupportedTaxForm(string TaxType, string Name, string When, string Missing);

/// <summary>
/// Danh mục mẫu hồ sơ khai thuế, đọc từ các tệp JSON nhúng (Tax/Forms). Mã và công thức đã so với văn bản gốc (ghi trong từng tệp), nhưng mọi mẫu vẫn ở trạng thái chờ xác minh
/// cho tới khi kế toán trưởng của từng công ty đối chiếu văn bản gốc và xác nhận (TaxFormVerification).
/// </summary>
public static class TaxFormCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<(IReadOnlyList<TaxFormDefinition> Forms, IReadOnlyList<PitParameters> Pit, IReadOnlyList<UnsupportedTaxForm> Unsupported, IReadOnlyDictionary<string, string> Hashes)> Data = new(Load);

    public static IReadOnlyList<TaxFormDefinition> Forms => Data.Value.Forms;
    public static IReadOnlyList<PitParameters> PitParameters => Data.Value.Pit;
    public static IReadOnlyList<UnsupportedTaxForm> Unsupported => Data.Value.Unsupported;

    public static TaxFormDefinition Get(string key) => Forms.FirstOrDefault(f => f.Key == key) ?? throw new DomainException(ErrorCodes.NotFound, $"Không có mẫu '{key}' trong danh mục.");
    /// <summary>Băm định nghĩa của mẫu hoặc của bảng tham số; null nếu khóa không có trong danh mục.</summary>
    public static string? HashOf(string key) => Data.Value.Hashes.GetValueOrDefault(key) ?? TaxAppendixCatalog.HashOf(key);
    public static PitParameters? PitFor(int year) => PitParameters.FirstOrDefault(p => p.FromYear <= year && (p.ToYear is null || year <= p.ToYear));

    public static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static (IReadOnlyList<TaxFormDefinition>, IReadOnlyList<PitParameters>, IReadOnlyList<UnsupportedTaxForm>, IReadOnlyDictionary<string, string>) Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        const string prefix = "Hak.TaxForms.";
        string Read(string name) { using var r = new StreamReader(asm.GetManifestResourceStream(name)!); return r.ReadToEnd(); }
        var forms = new List<TaxFormDefinition>();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n is not (prefix + "pit-parameters.json" or prefix + "unsupported.json")).Order(StringComparer.Ordinal))
        {
            var f = JsonSerializer.Deserialize<TaxFormDefinition>(Read(name), Json) ?? throw new InvalidOperationException(name);
            TaxFormEvaluator.Validate(f);
            forms.Add(f);
        }
        var pit = JsonSerializer.Deserialize<List<PitParameters>>(Read(prefix + "pit-parameters.json"), Json)!;
        var unsupported = JsonSerializer.Deserialize<List<UnsupportedTaxForm>>(Read(prefix + "unsupported.json"), Json)!;
        // Băm nội dung đã đọc (không băm byte của tệp): đổi cách xuống dòng trên Windows không làm mất hiệu lực xác nhận.
        var hashes = forms.ToDictionary(f => f.Key, f => Sha(JsonSerializer.Serialize(f, Json)), StringComparer.Ordinal);
        foreach (var p in pit) hashes[p.Key] = Sha(JsonSerializer.Serialize(p, Json));
        return (forms, pit, unsupported, hashes);
    }
}
