using System.Runtime.CompilerServices;
using System.Text.Json;
using Hak.Application.Common;
using Hak.Application.Forms;
using Hak.Domain.Security;

namespace Hak.Integration.Tests;

/// <summary>Công thức của các mẫu ghi nhận số liệu. Bộ ca form-cases.json dùng chung với web/src/formcalc.test.ts để hai bên không lệch.</summary>
public class FormCalculatorTests
{
    private sealed record Case(string Name, string Form, int Decimals, Dictionary<string, string?> Header, List<Dictionary<string, string?>> Lines, Dictionary<string, string?> ExpectHeader, List<Dictionary<string, string?>> ExpectLines);
    private static string Folder([CallerFilePath] string path = "") => Path.GetDirectoryName(Path.GetDirectoryName(path))!;

    [Fact]
    public void SharedCases()
    {
        var cases = JsonSerializer.Deserialize<List<Case>>(File.ReadAllText(Path.Combine(Folder(), "form-cases.json")), JsonSerializerOptions.Web)!;
        foreach (var c in cases)
        {
            FormCalculator.Run(FormCatalog.Get(c.Form), c.Header, c.Lines, c.Decimals);
            foreach (var (key, want) in c.ExpectHeader) Assert.True(want == c.Header.GetValueOrDefault(key), $"{c.Name}: {key} = {c.Header.GetValueOrDefault(key)}, cần {want}");
            for (var i = 0; i < c.ExpectLines.Count; i++)
                foreach (var (key, want) in c.ExpectLines[i]) Assert.True(want == c.Lines[i].GetValueOrDefault(key), $"{c.Name}, dòng {i + 1}: {key} = {c.Lines[i].GetValueOrDefault(key)}, cần {want}");
        }
    }

    [Fact]
    public void Catalog_IsConsistent()
    {
        var permissions = PermissionCatalog.AllCodes;
        Assert.Equal(13, FormCatalog.All.Count);
        foreach (var f in FormCatalog.All)
        {
            Assert.Equal(f.Key, DocumentKinds.All.Single(k => k.Key == f.Key).Key);
            Assert.All(f.Read.Split('|').Append(f.Write), p => Assert.Contains(p, permissions));
            if (f.Sensitive) Assert.Equal("sensitive.view", f.Read);
            Assert.Equal(f.Header.Count, f.Header.Select(x => x.Key).Distinct().Count());
            Assert.Equal(f.Lines.Count, f.Lines.Select(x => x.Key).Distinct().Count());
            Assert.All(f.Header.Concat(f.Lines), x => Assert.Contains(x.Type, new[] { "text", "note", "date", "choice", "money", "price", "quantity", "rate", "employee", "item", "asset", "cashAccount", "currency" }));
            bool Known(string term)
            {
                var name = term.TrimStart('-').TrimEnd('%', '!');
                return name[0] switch { '@' => f.Header.Any(x => x.Key == name[1..]), '#' => f.Lines.Any(x => x.Key == name[1..]), _ => f.Lines.Any(x => x.Key == name) };
            }
            foreach (var rule in f.Formulas) Assert.All((rule.Sum ?? []).Concat(rule.Product ?? []).Append(rule.Set).Concat(new[] { rule.Divide, rule.Carry }.OfType<string>()), t => Assert.True(Known(t), $"{f.No}: {t}"));
            if (f.Total is { } total) Assert.True(Known(total));
        }
    }
}
