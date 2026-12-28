using Hak.Domain.Management;
using Hak.Domain.Tax;

namespace Hak.Domain.Tests;

public class SectorTaxTests
{
    [Theory]
    // Giá chưa gồm thuế 95.000.000, TNDN 5%, GTGT 5%: 95tr ÷ 0,95 = 100tr; 100tr ÷ 0,95 = 105.263.158.
    [InlineData(WithholdingMethod.Net, 95_000_000, 5, 5, 105_263_158, 100_000_000, 5_263_158, 5_000_000)]
    // Giá đã gồm thuế 100.000.000: GTGT 5tr, doanh thu TNDN 95tr, TNDN 4,75tr.
    [InlineData(WithholdingMethod.Gross, 100_000_000, 5, 5, 100_000_000, 95_000_000, 5_000_000, 4_750_000)]
    // Bản quyền, phần mềm: không chịu GTGT, TNDN 10%.
    [InlineData(WithholdingMethod.Net, 90_000_000, 0, 10, 100_000_000, 100_000_000, 0, 10_000_000)]
    [InlineData(WithholdingMethod.Gross, 90_000_000, 0, 10, 90_000_000, 90_000_000, 0, 9_000_000)]
    public void ForeignContractorTax_FollowsTheGrossUpFormula(WithholdingMethod method, int amount, int vat, int cit, int vatRevenue, int citRevenue, int vatTax, int citTax)
        => Assert.Equal(new WithholdingAmounts(vatRevenue, citRevenue, vatTax, citTax), WithholdingCalculator.Compute(method, amount, vat, cit, 0));

    [Fact]
    public void NetMethod_TaxesPlusPrice_AlwaysEqualTheVatRevenue()
    {
        foreach (var amount in new[] { 1m, 7m, 12_345_679m, 999_999_999m })
        {
            var t = WithholdingCalculator.Compute(WithholdingMethod.Net, amount, 3, 7.5m, 0);
            Assert.Equal(t.VatRevenue, amount + t.VatTax + t.CitTax);
        }
    }

    private static DeferredSchedule Plan(DeferredMethod method, DateOnly start, DateOnly end, decimal total) => new() { Method = method, StartDate = start, EndDate = end, TotalAmount = total };

    [Fact]
    public void Deferred_WholeMonths_LastPeriodTakesTheRemainder()
    {
        var start = new DateOnly(2026, 1, 15);
        var end = DeferredCalculator.EndOf(start, 3, DeferredMethod.Monthly);
        Assert.Equal(new DateOnly(2026, 3, 31), end);
        var s = Plan(DeferredMethod.Monthly, start, end, 100);
        Assert.Equal([0m, 33m, 67m, 100m, 100m], new DateOnly[] { new(2025, 12, 31), new(2026, 1, 31), new(2026, 2, 28), new(2026, 3, 31), new(2027, 1, 31) }.Select(d => DeferredCalculator.Target(s, d, 0)));
    }

    [Fact]
    public void Deferred_ActualDays_CountsBothEnds()
    {
        var start = new DateOnly(2026, 1, 15);
        var end = DeferredCalculator.EndOf(start, 12, DeferredMethod.Daily);
        Assert.Equal(new DateOnly(2027, 1, 14), end);
        var s = Plan(DeferredMethod.Daily, start, end, 365_000);
        Assert.Equal(17_000m, DeferredCalculator.Target(s, new(2026, 1, 31), 0));
        Assert.Equal(45_000m, DeferredCalculator.Target(s, new(2026, 2, 28), 0));
        Assert.Equal(365_000m, DeferredCalculator.Target(s, end, 0));
    }
}
