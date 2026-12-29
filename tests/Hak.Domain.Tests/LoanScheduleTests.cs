using Hak.Domain.Common;
using Hak.Domain.Loans;

namespace Hak.Domain.Tests;

/// <summary>Lịch trả nợ: gốc đều, niên kim, ân hạn chỉ trả lãi, kỳ trả lãi khác kỳ trả gốc.</summary>
public class LoanScheduleTests
{
    private static readonly DateOnly Drawdown = new(2026, 1, 1), Feb1 = new(2026, 2, 1);

    private static IReadOnlyList<ScheduleDraftItem> Make(ScheduleOptions o, decimal principal = 12_000_000m, decimal rate = 12m)
        => LoanScheduleCalculator.Generate(principal, Drawdown, o, rate, DayCountBasis.Actual365, 0);

    [Fact]
    public void Annuity_PaysTheSameTotalEachPeriod_LastPeriodClearsPrincipal()
    {
        // 12 triệu, 12%/năm, 3 kỳ tháng: lãi suất kỳ 1%, số trả mỗi kỳ = 12tr × 0,01 × 1,01³ / (1,01³ − 1) = 4.080.265. Lãi theo ngày thực tế, gốc là phần còn lại.
        var rows = Make(new ScheduleOptions(RepaymentMethod.Annuity, 3, Feb1));
        Assert.Equal([(Feb1, 3_957_964m, 122_301m), (new DateOnly(2026, 3, 1), 4_006_234m, 74_031m), (new DateOnly(2026, 4, 1), 4_035_802m, 41_132m)],
            rows.Select(r => (r.DueDate, r.PrincipalDue, r.InterestDue)));
        Assert.Equal(12_000_000m, rows.Sum(r => r.PrincipalDue));
        Assert.All(rows.Take(2), r => Assert.Equal(4_080_265m, r.PrincipalDue + r.InterestDue));
    }

    [Fact]
    public void GracePeriods_PayInterestOnly_ThenEqualPrincipal()
    {
        var rows = Make(new ScheduleOptions(RepaymentMethod.EqualPrincipal, 2, Feb1, GracePeriods: 2));
        Assert.Equal([0m, 0m, 6_000_000m, 6_000_000m], rows.Select(r => r.PrincipalDue));
        Assert.All(rows, r => Assert.True(r.InterestDue > 0));
        Assert.Equal(new DateOnly(2026, 5, 1), rows[^1].DueDate);
        Assert.Equal(122_301m, rows[0].InterestDue);                    // 12 triệu × 12% × 31 ngày / 365
    }

    [Fact]
    public void InterestPeriod_CanBeLongerThanPrincipalPeriod()
    {
        // Gốc trả tháng, lãi trả quý: lãi tích lũy đến kỳ trả lãi, kỳ chỉ trả gốc không có lãi; kỳ cuối trả hết lãi còn lại.
        var rows = Make(new ScheduleOptions(RepaymentMethod.EqualPrincipal, 3, Feb1, InterestMonths: 3));
        Assert.Equal([(Feb1, 4_000_000m, 122_301m), (new DateOnly(2026, 3, 1), 4_000_000m, 0m), (new DateOnly(2026, 4, 1), 4_000_000m, 114_411m)],
            rows.Select(r => (r.DueDate, r.PrincipalDue, r.InterestDue)));
    }

    [Fact]
    public void ZeroRateAnnuity_IsEqualPrincipal()
        => Assert.Equal([4_000_000m, 4_000_000m, 4_000_000m], Make(new ScheduleOptions(RepaymentMethod.Annuity, 3, Feb1), rate: 0).Select(r => r.PrincipalDue));

    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(3, -1, 1)]
    [InlineData(3, 0, 13)]
    public void InvalidOptions_AreRejected(int installments, int grace, int months)
        => Assert.Equal(ErrorCodes.ValidationFailed, Assert.Throws<DomainException>(() => Make(new ScheduleOptions(RepaymentMethod.EqualPrincipal, installments, Feb1, GracePeriods: grace, PeriodMonths: months))).Code);

    [Fact]
    public void Annuity_MustPayInterestWithPrincipal()
        => Assert.Equal(ErrorCodes.ValidationFailed, Assert.Throws<DomainException>(() => Make(new ScheduleOptions(RepaymentMethod.Annuity, 3, Feb1, InterestMonths: 3))).Code);
}
