using Hak.Domain.Common;

namespace Hak.Application.Forms;

/// <summary>Tính các ô có công thức. Bản tương ứng trên màn hình là web/src/formcalc.ts; hai bản chạy chung bộ ca thử ở tests/form-cases.json.</summary>
public static class FormCalculator
{
    /// <param name="decimals">Số chữ số lẻ của đồng tiền hạch toán.</param>
    public static void Run(FormDefinition form, Dictionary<string, string?> header, IReadOnlyList<Dictionary<string, string?>> lines, int decimals)
    {
        var fields = form.Header.ToDictionary(f => "@" + f.Key).Concat(form.Lines.ToDictionary(f => f.Key)).ToDictionary(f => f.Key, f => f.Value);
        int Scale(FormField f) => f.Type == "money" ? decimals : MoneyMath.StorageScale;

        void Apply(FormFormula f, Dictionary<string, string?>? line, Dictionary<string, string?>? above)
        {
            if (f.When is { } w && Blank(header, w) || f.Unless is { } u && !Blank(header, u)) return;
            var field = fields[f.Set];
            var (row, key) = f.Set[0] == '@' ? (header, f.Set[1..]) : (line!, f.Set);
            if (f.Keep && !Blank(row, key)) return;
            decimal? Read(string term)
            {
                var name = term.TrimEnd('%', '!');
                var value = name[0] switch
                {
                    '@' => Number(header, name[1..]),
                    '#' => Total(lines, name[1..]),
                    _ => Number(line!, name),
                };
                return term.EndsWith('%') ? value / 100m : value;
            }
            decimal? result;
            if (f.Carry is { } from)
            {
                if (above is null) return;   // dòng đầu do người lập nhập
                result = Number(above, from);
            }
            else if (f.Product is { } factors)
            {
                var values = factors.Select(Read).ToList();
                var divisor = f.Divide is { } d ? Read(d) : 1m;
                if (values.Any(v => v is null) || divisor is null or 0) { if (field.Computed) row[key] = null; return; }
                result = values.Aggregate(1m, (a, v) => a * v!.Value) / divisor;
            }
            else
            {
                var terms = f.Sum!.Select(t => (Minus: t[0] == '-', Needed: t.EndsWith('!'), Value: Read(t.TrimStart('-')))).ToList();
                result = terms.Any(t => t.Needed && t.Value is null) || terms.All(t => t.Value is null) ? null : terms.Sum(t => t.Minus ? -(t.Value ?? 0) : t.Value ?? 0);
            }
            row[key] = result is { } r ? Text(Math.Round(r, Scale(field), MidpointRounding.AwayFromZero)) : null;
        }

        for (var i = 0; i < lines.Count; i++)
            foreach (var f in form.Formulas.Where(f => f.Set[0] != '@')) Apply(f, lines[i], i == 0 ? null : lines[i - 1]);
        foreach (var f in form.Formulas.Where(f => f.Set[0] == '@')) Apply(f, null, null);
    }

    public static decimal? Total(IReadOnlyList<Dictionary<string, string?>> lines, string key)
    {
        var have = lines.Select(l => Number(l, key)).Where(v => v is not null).ToList();
        return have.Count == 0 ? null : have.Sum();
    }

    public static decimal? Number(Dictionary<string, string?> row, string key) => Blank(row, key) ? null : decimal.Parse(row[key]!, System.Globalization.NumberStyles.AllowDecimalPoint | System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture);
    public static string Text(decimal value) => value == 0 ? "0" : value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
    public static bool Blank(Dictionary<string, string?> row, string key) => !row.TryGetValue(key, out var v) || string.IsNullOrEmpty(v);
}
