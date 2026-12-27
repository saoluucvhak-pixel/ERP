using Hak.Domain.Payroll;
using Hak.Domain.Tax;

namespace Hak.Domain.Tests;

/// <summary>Tính một dòng lương. Tỷ lệ, mức trần dưới đây là số thử; phần mềm không có số mặc định.</summary>
public class NativePayrollTests
{
    /// <summary>Biểu 2026: Luật 109/2025/QH15 Điều 9, Điều 10.</summary>
    private static readonly PitParameters Year2026 = new("PIT", 2026, null, 15_500_000, 6_200_000, 50_000, [new(120_000_000, 5), new(360_000_000, 10), new(720_000_000, 20), new(1_200_000_000, 30), new(null, 35)], "thử", [], PensionMonthlyCap: 3_000_000);

    private static PayrollInsurancePolicy Policy(OvertimeExemption exemption = OvertimeExemption.Whole) => new()
    {
        EmployeeSocialPercent = 8, EmployeeHealthPercent = 1.5m, EmployeeUnemploymentPercent = 1, EmployerSocialPercent = 17.5m, EmployerHealthPercent = 3, EmployerUnemploymentPercent = 1, EmployerUnionPercent = 2,
        SocialHealthCap = 46_800_000, UnemploymentCap = 99_200_000, FlatTaxPercent = 10, FlatTaxThreshold = 5_000_000, NonResidentTaxPercent = 20, HoursPerDay = 8,
        OvertimeWeekdayPercent = 150, OvertimeWeekendPercent = 200, OvertimeHolidayPercent = 300, NightExtraPercent = 30, OvertimeMonthlyLimit = 40, OvertimeYearlyLimit = 200, OvertimeExemption = exemption,
    };

    private static EmployeeCompensation Pay(decimal salary, decimal? insurance = null) => new() { AgreedSalary = salary, InsuranceSalary = insurance ?? salary, JoinsSocialHealth = true, JoinsUnemployment = true };
    private static PayrollTaxFacts Contract(int dependants = 0, decimal relief = 0) => new(true, true, dependants, relief, Year2026);

    [Fact]
    public void InsuranceStopsAtEachCap_AndProgressiveTaxFollowsThe2026Brackets()
    {
        var l = new InternalPayrollLine { ActualDays = 26 };
        Assert.Empty(PayrollCalculator.Run(l, Pay(60_000_000), Policy(), Contract(1), 26, 0, 0));
        Assert.Equal((3_744_000m, 702_000m, 600_000m), (l.SocialInsurance, l.HealthInsurance, l.UnemploymentInsurance));      // 46,8 triệu cho BHXH, BHYT; 60 triệu còn dưới trần BHTN
        Assert.Equal((8_190_000m, 1_404_000m, 600_000m, 936_000m), (l.EmployerSocialInsurance, l.EmployerHealthInsurance, l.EmployerUnemploymentInsurance, l.EmployerUnionFee));
        // 60.000.000 − 5.046.000 − 15.500.000 − 6.200.000 = 33.254.000 → 500.000 + 2.000.000 + 3.254.000 × 20%
        Assert.Equal((PayrollTaxMethod.Progressive, 33_254_000m, 3_150_800m, 51_803_200m), (l.TaxMethod, l.TaxableIncome, l.PersonalIncomeTax, l.Net));

        PayrollCalculator.Run(l, Pay(60_000_000), Policy(), Contract(1, relief: 3_254_000), 26, 0, 0);
        Assert.Equal((30_000_000m, 2_500_000m), (l.TaxableIncome, l.PersonalIncomeTax));
        PayrollCalculator.Run(l, Pay(120_000_000), Policy(), Contract(), 26, 0, 0);
        Assert.Equal((3_744_000m, 992_000m), (l.SocialInsurance, l.UnemploymentInsurance));
    }

    [Theory]
    [InlineData(OvertimeExemption.PremiumOnly, 10, 0, 1_500_000, 500_000, 0)]
    [InlineData(OvertimeExemption.Whole, 10, 0, 1_500_000, 1_500_000, 0)]
    [InlineData(OvertimeExemption.PremiumOnly, 50, 0, 7_500_000, 2_000_000, 1)]       // 40 trong 50 giờ
    [InlineData(OvertimeExemption.Whole, 50, 0, 7_500_000, 6_000_000, 1)]
    [InlineData(OvertimeExemption.Whole, 10, 195, 1_500_000, 750_000, 1)]            // cả năm còn 5 giờ
    [InlineData(OvertimeExemption.Whole, 10, 230, 1_500_000, 0, 1)]
    public void OvertimeExemption_FollowsTheChosenRule_AndTheHourLimits(OvertimeExemption rule, int hours, int used, int paid, int exempt, int notices)
    {
        var l = new InternalPayrollLine { ActualDays = 26, OvertimeWeekdayHours = hours };
        var problems = PayrollCalculator.Run(l, Pay(20_800_000), Policy(rule), Contract(), 26, used, 0);                   // 100.000 đồng một giờ
        Assert.Equal((paid, exempt), (l.OvertimePay, l.OvertimeExempt));
        Assert.Equal(notices, problems.Count);
        Assert.All(problems, p => Assert.False(p.Blocking));                                                              // vượt giờ chỉ làm phần vượt chịu thuế
    }

    [Fact]
    public void NightHours_AreExemptWithTheirBasePay_OnlyUnderTheWholeRule()
    {
        var l = new InternalPayrollLine { ActualDays = 26, NightHours = 10 };
        PayrollCalculator.Run(l, Pay(20_800_000), Policy(OvertimeExemption.PremiumOnly), Contract(), 26, 0, 0);
        Assert.Equal((300_000m, 300_000m), (l.OvertimePay, l.OvertimeExempt));
        PayrollCalculator.Run(l, Pay(20_800_000), Policy(), Contract(), 26, 0, 0);
        Assert.Equal((300_000m, 1_300_000m), (l.OvertimePay, l.OvertimeExempt));
    }

    [Theory]
    [InlineData(true, false, 10_000_000, PayrollTaxMethod.Flat, 1_000_000)]
    [InlineData(true, false, 4_999_999, PayrollTaxMethod.BelowThreshold, 0)]
    [InlineData(false, true, 10_000_000, PayrollTaxMethod.NonResident, 2_000_000)]
    [InlineData(null, true, 10_000_000, PayrollTaxMethod.Unknown, 0)]
    public void TaxMethod_ComesFromTheTaxProfile(bool? resident, bool contract, int salary, PayrollTaxMethod method, int tax)
    {
        var l = new InternalPayrollLine { ActualDays = 26 };
        var c = Pay(salary); (c.JoinsSocialHealth, c.JoinsUnemployment) = (false, false);
        var problems = PayrollCalculator.Run(l, c, Policy(), new(resident, contract, 0, 0, Year2026), 26, 0, 0);
        Assert.Equal((method, (decimal)tax), (l.TaxMethod, l.PersonalIncomeTax));
        Assert.Equal(resident is null, problems.Any(p => p.Blocking));
        l.TaxOverride = 123_000;                                                                                          // kế toán tự nhập thuế thì không còn chặn
        Assert.DoesNotContain(PayrollCalculator.Run(l, c, Policy(), new(resident, contract, 0, 0, Year2026), 26, 0, 0), p => p.Blocking);
        Assert.Equal(123_000m, l.PersonalIncomeTax);
    }

    [Fact]
    public void WorkedDays_ProrateSalary_AndTooLargeDeductionIsBlocked()
    {
        var l = new InternalPayrollLine { ActualDays = 13, Deduction = 1_000_000 };
        var c = Pay(20_000_000, 5_000_000); c.TaxableAllowance = 1_000_000; c.ExemptAllowance = 700_000;
        Assert.Empty(PayrollCalculator.Run(l, c, Policy(), Contract(), 26, 0, 0));
        Assert.Equal((10_000_000m, 1_000_000m, 700_000m, 11_700_000m), (l.Salary, l.Allowance, l.ExemptAllowance, l.Gross));
        c.AllowanceByDays = true; l.Deduction = 50_000_000;
        Assert.Contains(PayrollCalculator.Run(l, c, Policy(), Contract(), 26, 0, 0), p => p.Blocking && p.Message.Contains("lớn hơn thu nhập"));
        Assert.Equal((500_000m, 350_000m), (l.Allowance, l.ExemptAllowance));
    }

    [Fact]
    public void PensionRelief_IsCappedEachMonth_NotOnTheYearTotal()
    {
        DateOnly D(int m) => new(2026, m, 10);
        Assert.Equal(5_000_000m, PitCalculator.PensionRelief(Year2026, [(D(1), 5_000_000), (D(2), 1_500_000), (D(2), 500_000)]));
        Assert.Equal(0m, PitCalculator.PensionRelief(Year2026 with { PensionMonthlyCap = 0 }, [(D(1), 5_000_000)]));
    }
}
