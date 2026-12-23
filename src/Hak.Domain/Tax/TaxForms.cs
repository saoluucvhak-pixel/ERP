using System.Globalization;
using Hak.Domain.Common;

namespace Hak.Domain.Tax;

/// <summary>
/// Một chỉ tiêu của mẫu hồ sơ khai thuế. Đúng một trong bốn cách có số: <see cref="Formula"/> (công thức cố định, không sửa tay),
/// <see cref="Default"/> (đề xuất theo công thức, sửa được kèm lý do), <see cref="Source"/> (lấy từ sổ hoặc bảng tính, sửa được kèm lý do), hoặc nhập tay.
/// </summary>
public sealed record TaxIndicator(string Code, string Label, string? Kind = null, string? Formula = null, string? Default = null, string? Source = null, bool Negative = false, string? Note = null)
{
    public bool CanEdit => Formula is null;
    public string KindOrAmount => Kind ?? "amount";
}

public sealed record TaxFormCheck(string Rule, string Message, bool Blocking = true);

/// <summary>Mẫu hồ sơ khai thuế: mã mẫu + thông tư, kỳ tính thuế áp dụng, chỉ tiêu, công thức và điều kiện kiểm tra.</summary>
public sealed record TaxFormDefinition(string Key, string Code, string Title, string TaxType, string Circular, IReadOnlyList<string> PeriodKinds, DateOnly TaxPeriodFrom, DateOnly? TaxPeriodTo,
    string Payable, string? CarryForward, IReadOnlyList<string> Sources, string? Note, IReadOnlyList<TaxIndicator> Indicators, IReadOnlyList<TaxFormCheck> Checks);

/// <summary>Giá trị một chỉ tiêu: số tính được, số dùng trên hồ sơ và lý do không tính được (thiếu nguồn không được coi là 0).</summary>
public sealed record TaxLineValue(string Code, decimal? Computed, decimal? Amount, string? Error);
public sealed record TaxCheckResult(string Rule, string Message, bool Blocking, bool Passed);

public static class TaxCodes
{
    /// <summary>Mã chỉ tiêu so trùng không phân biệt ngoặc vuông, khoảng trắng và chữ hoa/thường: "[23A]", " 23a " và "23a" là một.</summary>
    public static string Normalize(string? code) => string.Concat((code ?? "").Where(c => !char.IsWhiteSpace(c) && c is not '[' and not ']')).ToUpperInvariant();
}

/// <summary>Biểu thức của mẫu thuế: số, [mã chỉ tiêu], + - *, ngoặc và MAX0(…). Không dùng số thực dấu phẩy động.</summary>
public static class TaxExpression
{
    public static decimal Evaluate(string text, Func<string, decimal> indicator)
    {
        var p = new Parser(text, indicator);
        var v = p.Sum();
        p.End();
        return v;
    }

    /// <summary>Điều kiện "vế trái (&lt;=, &gt;= hoặc =) vế phải".</summary>
    public static bool Check(string rule, Func<string, decimal> indicator)
    {
        foreach (var op in new[] { "<=", ">=", "=" })
        {
            var i = rule.IndexOf(op, StringComparison.Ordinal);
            if (i < 0) continue;
            var (l, r) = (Evaluate(rule[..i], indicator), Evaluate(rule[(i + op.Length)..], indicator));
            return op switch { "<=" => l <= r, ">=" => l >= r, _ => l == r };
        }
        throw new DomainException(ErrorCodes.ValidationFailed, $"Điều kiện '{rule}' của mẫu không hợp lệ.");
    }

    private sealed class Parser(string s, Func<string, decimal> indicator)
    {
        private int i;
        private void Skip() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
        private bool Take(char c) { Skip(); if (i < s.Length && s[i] == c) { i++; return true; } return false; }
        private DomainException Bad() => new(ErrorCodes.ValidationFailed, $"Công thức '{s}' của mẫu không hợp lệ.");
        public void End() { Skip(); if (i != s.Length) throw Bad(); }

        public decimal Sum()
        {
            var v = Product();
            while (true)
                if (Take('+')) v += Product();
                else if (Take('-')) v -= Product();
                else return v;
        }
        private decimal Product() { var v = Factor(); while (Take('*')) v *= Factor(); return v; }
        private decimal Factor()
        {
            if (Take('-')) return -Factor();
            if (Take('(')) { var v = Sum(); if (!Take(')')) throw Bad(); return v; }
            if (Take('['))
            {
                var end = s.IndexOf(']', i);
                if (end < 0) throw Bad();
                var code = s[i..end]; i = end + 1;
                return indicator(TaxCodes.Normalize(code));
            }
            Skip();
            if (string.CompareOrdinal(s, i, "MAX0(", 0, 5) == 0) { i += 5; var v = Sum(); if (!Take(')')) throw Bad(); return Math.Max(0m, v); }
            var from = i;
            while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.')) i++;
            return from < i && decimal.TryParse(s[from..i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : throw Bad();
        }
    }
}

public static class TaxFormEvaluator
{
    /// <summary>
    /// Tính toàn bộ chỉ tiêu. <paramref name="sources"/>: số lấy từ sổ theo khóa nguồn, null = có nguồn nhưng chưa tính được. <paramref name="entered"/>: số người lập nhập
    /// (khóa là mã đã chuẩn hóa). Chỉ tiêu nhập tay để trống được tính là 0 trong công thức; nguồn thiếu mà chưa nhập thì báo lỗi, không tự lấy 0.
    /// </summary>
    public static (IReadOnlyList<TaxLineValue> Lines, IReadOnlyList<TaxCheckResult> Checks) Evaluate(TaxFormDefinition form, IReadOnlyDictionary<string, decimal?> sources, IReadOnlyDictionary<string, decimal> entered)
    {
        var defs = form.Indicators.ToDictionary(i => TaxCodes.Normalize(i.Code), StringComparer.Ordinal);
        var done = new Dictionary<string, TaxLineValue>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);

        TaxLineValue Get(string code)
        {
            if (done.TryGetValue(code, out var known)) return known;
            if (!defs.TryGetValue(code, out var d)) throw new DomainException(ErrorCodes.ValidationFailed, $"Mẫu {form.Key} nhắc tới chỉ tiêu [{code}] không có trong mẫu.");
            if (!visiting.Add(code)) throw new DomainException(ErrorCodes.ValidationFailed, $"Mẫu {form.Key}: công thức của [{d.Code}] tham chiếu vòng.");
            decimal? computed = null;
            string? error = null;
            if ((d.Formula ?? d.Default) is { } expression)
            {
                var broken = new List<string>();
                var v = TaxExpression.Evaluate(expression, c => { var x = Get(c); if (x.Error is not null) broken.Add(defs[c].Code); return x.Amount ?? 0m; });
                if (broken.Count > 0) error = $"Chưa tính được vì thiếu [{string.Join("], [", broken.Distinct())}].";
                else computed = Round(d, v);
            }
            else if (d.Source is not null)
            {
                computed = sources.GetValueOrDefault(d.Source) is { } s ? Round(d, s) : null;
                if (computed is null) error = "Chưa có dữ liệu nguồn; nhập số và ghi lý do.";
            }
            var amount = d.CanEdit && entered.TryGetValue(code, out var typed) ? typed : computed;
            if (d.CanEdit && entered.ContainsKey(code)) error = null;
            if (error is null && amount is < 0 && !d.Negative) error = $"[{d.Code}] không được âm.";
            if (error is null && amount is { } a && Problem(d, a) is { } p) error = p;
            visiting.Remove(code);
            return done[code] = new(d.Code, computed, amount, error);
        }

        var lines = form.Indicators.Select(i => Get(TaxCodes.Normalize(i.Code))).ToList();
        var checks = form.Checks.Select(c => new TaxCheckResult(c.Rule, c.Message, c.Blocking, TaxExpression.Check(c.Rule, x => Get(x).Amount ?? 0m))).ToList();
        return (lines, checks);
    }

    /// <summary>Tiền làm tròn đến đồng, số người là số nguyên, thuế suất giữ hai chữ số.</summary>
    public static decimal Round(TaxIndicator d, decimal v) => Math.Round(v, d.KindOrAmount == "percent" ? 2 : 0, MidpointRounding.AwayFromZero);

    /// <summary>Lỗi kiểu dữ liệu của số nhập tay, null nếu hợp lệ.</summary>
    public static string? Problem(TaxIndicator d, decimal v) => d.KindOrAmount switch
    {
        "flag" when v is not (0 or 1) => $"[{d.Code}] chỉ nhận 0 hoặc 1.",
        "percent" when v is < 0 or > 100 => $"[{d.Code}] là thuế suất, phải từ 0 đến 100.",
        _ when v != Round(d, v) => $"[{d.Code}] {(d.KindOrAmount == "count" ? "là số người, phải là số nguyên" : d.KindOrAmount == "percent" ? "chỉ nhận tối đa hai chữ số thập phân" : "tính bằng đồng, không có số lẻ")}.",
        _ when v < 0 && !d.Negative => $"[{d.Code}] không được âm.",
        _ => null,
    };

    /// <summary>Kiểm tra cấu trúc của mẫu trước khi cho dùng: mã trùng sau chuẩn hóa, công thức sai, tham chiếu thiếu hoặc vòng.</summary>
    public static void Validate(TaxFormDefinition form)
    {
        if (form.Indicators.GroupBy(i => TaxCodes.Normalize(i.Code)).FirstOrDefault(g => g.Key == "" || g.Count() > 1) is { } dup)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Mẫu {form.Key}: mã chỉ tiêu '{dup.First().Code}' trống hoặc bị trùng.");
        if (form.Indicators.FirstOrDefault(i => new[] { i.Formula, i.Default, i.Source }.Count(x => x is not null) > 1) is { } many)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Mẫu {form.Key}: chỉ tiêu [{many.Code}] có hơn một cách tính.");
        var sources = form.Indicators.Where(i => i.Source is not null).Select(i => i.Source!).Distinct().ToDictionary(s => s, _ => (decimal?)0m);
        Evaluate(form, sources, new Dictionary<string, decimal>());
        TaxExpression.Evaluate(form.Payable, c => form.Indicators.Any(i => TaxCodes.Normalize(i.Code) == c) ? 0m : throw new DomainException(ErrorCodes.ValidationFailed, $"Mẫu {form.Key}: [{c}] không có trong mẫu."));
    }
}

/// <summary>
/// Chọn mẫu theo KỲ TÍNH THUẾ, không theo ngày nộp. Điều 100 Thông tư 89/2026 (đọc qua nguồn thứ cấp): kỳ trước 01/07/2026 giữ mẫu cũ kể cả khi nộp sau ngày đó;
/// biểu mẫu điện tử đang dùng được dùng tiếp đến khi cơ quan thuế thông báo, nên vẫn chọn được mẫu cũ cho kỳ sau nếu ghi rõ lý do.
/// </summary>
public static class TaxFormChooser
{
    public enum Fit { Applies, NeedsReason, NotAllowed }

    public static (Fit Fit, string Message) Test(TaxFormDefinition form, DateOnly from, DateOnly to)
    {
        if (to < form.TaxPeriodFrom) return (Fit.NotAllowed, $"Mẫu {form.Code} của {form.Circular} chỉ dùng cho kỳ tính thuế từ {form.TaxPeriodFrom.Vn()}.");
        if (from < form.TaxPeriodFrom) return (Fit.NeedsReason, $"Kỳ tính thuế bắt đầu trước {form.TaxPeriodFrom.Vn()}: ghi căn cứ chọn mẫu của {form.Circular}.");
        if (form.TaxPeriodTo is { } last && to > last) return (Fit.NeedsReason, $"Mẫu của {form.Circular} áp dụng cho kỳ đến {last.Vn()}: ghi căn cứ dùng tiếp (ví dụ thông báo của cơ quan thuế về biểu mẫu điện tử).");
        return (Fit.Applies, $"Đúng kỳ tính thuế của {form.Circular}.");
    }

    /// <summary>Mẫu mặc định của kỳ; null khi không có mẫu nào trùm trọn kỳ (ví dụ quyết toán năm 2026), người lập phải tự chọn.</summary>
    public static TaxFormDefinition? Default(IEnumerable<TaxFormDefinition> forms, string code, DateOnly from, DateOnly to)
    {
        var fit = forms.Where(f => f.Code == code && Test(f, from, to).Fit == Fit.Applies).ToList();
        return fit.Count == 1 ? fit[0] : null;
    }

    /// <summary>Kỳ phải đúng trọn tháng, quý hoặc năm dương lịch; trả loại kỳ.</summary>
    public static string PeriodKind(DateOnly from, DateOnly to)
    {
        var kind = from.Day != 1 || to < from ? null
            : to == from.AddMonths(1).AddDays(-1) ? "Month"
            : from.Month % 3 == 1 && to == from.AddMonths(3).AddDays(-1) ? "Quarter"
            : from.Month == 1 && to == from.AddYears(1).AddDays(-1) ? "Year" : null;
        return kind ?? throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ khai thuế phải là trọn một tháng, một quý hoặc một năm dương lịch.");
    }
}
