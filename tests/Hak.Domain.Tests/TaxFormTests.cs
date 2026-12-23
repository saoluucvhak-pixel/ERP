using Hak.Domain.Common;
using Hak.Domain.Tax;

namespace Hak.Domain.Tests;

/// <summary>Máy tính chỉ tiêu tờ khai, chọn mẫu theo kỳ tính thuế (TH03), chuyển lỗ TNDN và thuế TNCN theo tiền thực trả. Số liệu là số thử.</summary>
public class TaxFormTests
{
    private static TaxFormDefinition Form(string key, DateOnly from, DateOnly? to, params TaxIndicator[] lines)
        => new(key, "01/GTGT", "Thử", "GTGT", key, ["Month", "Quarter"], from, to, "[3]", null, [], null, lines, [new("[2] <= [1]", "Khấu trừ vượt phát sinh")]);
    private static TaxFormDefinition Sample() => Form("X@1", new(2020, 1, 1), null, new("1", "Thuế phát sinh", Source: "S1"), new("2", "Thuế khấu trừ", Default: "[1]"), new("[3a]", "Nhập tay"), new("3", "Kết quả", Formula: "MAX0([1]-[2])*0.5+[3A]"));
    private static readonly Dictionary<string, decimal> None = [];

    [Fact]
    public void Expression_UsesDecimalArithmetic_AndRejectsGarbage()
    {
        decimal Eval(string s) => TaxExpression.Evaluate(s, c => c == "23A" ? 10m : 0m);
        Assert.Equal(1.1m, Eval("1+0.1"));
        Assert.Equal(-7m, Eval("-( [ 23a ] - 3 )"));
        Assert.Equal(0m, Eval("MAX0(3-[23A])"));
        Assert.True(TaxExpression.Check("[23a] >= 10", _ => 10m));
        Assert.False(TaxExpression.Check("[23a] = 11", _ => 10m));
        foreach (var bad in new[] { "1+", "(1", "[1", "2/1", "1 2", "" }) Assert.Throws<DomainException>(() => Eval(bad));
        Assert.Equal("23A", TaxCodes.Normalize(" [23 a] "));
    }

    [Fact]
    public void MissingSource_IsAnError_NotZero_AndSpreadsToFormulas()
    {
        var (lines, _) = TaxFormEvaluator.Evaluate(Sample(), new Dictionary<string, decimal?> { ["S1"] = null }, None);
        Assert.NotNull(lines[0].Error); Assert.Null(lines[0].Amount);
        Assert.Contains("[1]", lines[3].Error);
        (lines, _) = TaxFormEvaluator.Evaluate(Sample(), new Dictionary<string, decimal?> { ["S1"] = null }, new Dictionary<string, decimal> { ["1"] = 100, ["2"] = 40, ["3A"] = 5 });
        Assert.All(lines, l => Assert.Null(l.Error));
        Assert.Equal((null, 100m), (lines[0].Computed, lines[0].Amount!.Value));
        Assert.Equal(35m, lines[3].Amount);
    }

    [Fact]
    public void Checks_ReportUnbalancedAmounts_AndTypesAreEnforced()
    {
        var (_, checks) = TaxFormEvaluator.Evaluate(Sample(), new Dictionary<string, decimal?> { ["S1"] = 10 }, new Dictionary<string, decimal> { ["2"] = 11 });
        Assert.False(Assert.Single(checks).Passed);
        Assert.NotNull(TaxFormEvaluator.Problem(new("1", "x"), 1.5m));
        Assert.NotNull(TaxFormEvaluator.Problem(new("1", "x"), -1m));
        Assert.Null(TaxFormEvaluator.Problem(new("1", "x", Negative: true), -1m));
        Assert.NotNull(TaxFormEvaluator.Problem(new("1", "x", "flag"), 2m));
        Assert.NotNull(TaxFormEvaluator.Problem(new("1", "x", "percent"), 101m));
        Assert.Null(TaxFormEvaluator.Problem(new("1", "x", "percent"), 12.25m));
    }

    [Fact]
    public void Validate_FindsDuplicateCodesAfterNormalizing_UnknownCodes_AndLoops()
    {
        TaxFormEvaluator.Validate(Sample());
        void Bad(params TaxIndicator[] l) => Assert.Throws<DomainException>(() => TaxFormEvaluator.Validate(Form("X", new(2020, 1, 1), null, l)));
        Bad(new("1", "a"), new("2", "b"), new("3", "c"), new("[1 ]", "d"));
        Bad(new("1", "a"), new("2", "b"), new("3", "c", Formula: "[9]"));
        Bad(new("1", "a", Formula: "[3]"), new("2", "b"), new("3", "c", Formula: "[1]"));
        Bad(new("1", "a", Formula: "1", Source: "S"), new("2", "b"), new("3", "c"));
    }

    /// <summary>TH03: chọn theo kỳ tính thuế; ngày nộp không tham gia.</summary>
    [Fact]
    public void Chooser_FollowsTheTaxPeriod()
    {
        var old = Form("TT80", new(2022, 1, 1), new(2026, 6, 30)); var now = Form("TT89", new(2026, 7, 1), null);
        string? Pick(DateOnly a, DateOnly b) => TaxFormChooser.Default([old, now], "01/GTGT", a, b)?.Key;
        Assert.Equal("TT80", Pick(new(2026, 6, 1), new(2026, 6, 30)));
        Assert.Equal("TT80", Pick(new(2026, 4, 1), new(2026, 6, 30)));
        Assert.Equal("TT89", Pick(new(2026, 7, 1), new(2026, 7, 31)));
        Assert.Equal("TT89", Pick(new(2026, 7, 1), new(2026, 9, 30)));
        Assert.Null(Pick(new(2026, 1, 1), new(2026, 12, 31)));                                                    // năm vắt qua hai thông tư: không tự chọn
        Assert.Equal(TaxFormChooser.Fit.NeedsReason, TaxFormChooser.Test(old, new(2026, 1, 1), new(2026, 12, 31)).Fit);
        Assert.Equal(TaxFormChooser.Fit.NeedsReason, TaxFormChooser.Test(old, new(2026, 7, 1), new(2026, 7, 31)).Fit);
        Assert.Equal(TaxFormChooser.Fit.NotAllowed, TaxFormChooser.Test(now, new(2026, 6, 1), new(2026, 6, 30)).Fit);
        Assert.Equal("Quarter", TaxFormChooser.PeriodKind(new(2026, 7, 1), new(2026, 9, 30)));
        Assert.Throws<DomainException>(() => TaxFormChooser.PeriodKind(new(2026, 2, 1), new(2026, 4, 30)));
        Assert.Throws<DomainException>(() => TaxFormChooser.PeriodKind(new(2026, 7, 2), new(2026, 7, 31)));
    }

    [Fact]
    public void LossCarry_OldestFirst_ExpiresAfterFiveYears()
    {
        Assert.True(CitRules.CanUse(2021, 2026)); Assert.False(CitRules.CanUse(2020, 2026)); Assert.False(CitRules.CanUse(2026, 2026));
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Assert.Equal([(b, 100m), (c, 50m)], CitRules.SuggestUse([(c, 2023, 200m), (a, 2020, 500m), (b, 2021, 100m)], 2026, 150m));
        Assert.Empty(CitRules.SuggestUse([(b, 2021, 100m)], 2026, 0m));
        Assert.Equal(new DateOnly(2027, 3, 31), CitRules.FinalizationDue(2026));
        Assert.Equal(30m, CitRules.ProvisionalShortfall(100m, 50m)); Assert.Equal(0m, CitRules.ProvisionalShortfall(100m, 90m));
    }

    [Fact]
    public void PersonalTax_InstalmentsAddUpExactly_AndAnnualTaxIsProgressive()
    {
        const decimal net = 8_750_000m, tax = 200_000m;
        var parts = new[] { (0m, 3_000_000m), (3_000_000m, 3_000_001m), (3_000_001m, net) }.Select(p => PitCalculator.Portion(tax, net, p.Item1, p.Item2)).ToList();
        Assert.Equal(tax, parts.Sum());
        Assert.Equal(68_571m, parts[0]);
        Assert.Equal(0m, PitCalculator.Portion(tax, net, net, net));
        var p = new PitParameters("T", 2026, null, 1, 1, 0, [new(100, 5), new(300, 10), new(null, 20)], "thử", []);
        Assert.Equal(0m, PitCalculator.AnnualTax(p, 0));
        Assert.Equal(5m, PitCalculator.AnnualTax(p, 100));
        Assert.Equal(45m, PitCalculator.AnnualTax(p, 400));
        Assert.Equal(12, PitCalculator.MonthsInYear(2026, new(2024, 5, 1), null));
        Assert.Equal(3, PitCalculator.MonthsInYear(2026, new(2026, 2, 15), new(2026, 4, 1)));
        Assert.Equal(0, PitCalculator.MonthsInYear(2026, new(2027, 1, 1), null));
    }
}
