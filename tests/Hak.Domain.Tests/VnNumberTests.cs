using Hak.Domain.Common;

namespace Hak.Domain.Tests;

public class VnNumberTests
{
    [Theory]
    [InlineData("540000000", 0, "540.000.000")]
    [InlineData("1234567.5", 4, "1.234.567,5")]
    [InlineData("1000.0000", 4, "1.000")]
    [InlineData("5.5555", 2, "5,56")]
    [InlineData("-2500.25", 2, "-2.500,25")]
    [InlineData("0", 0, "0")]
    public void Vn_GroupsWithDotsAndUsesCommaDecimals(string value, int decimals, string expected)
        => Assert.Equal(expected, decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture).Vn(decimals));

    [Fact]
    public void Vn_NullIsEmpty() => Assert.Equal("", ((decimal?)null).Vn());
}

public class VnDateTests
{
    [Fact]
    public void Vn_DateOnly_IsDayMonthYear() => Assert.Equal("19/10/2026", new DateOnly(2026, 10, 19).Vn());

    [Fact]
    public void Vn_NullableDateOnly_IsEmptyWhenNull() => Assert.Equal("", ((DateOnly?)null).Vn());
}

public class ExpenseSplitterTests
{
    [Fact]
    public void Split_RemainderGoesToLargestPercent_TotalIsExact()
    {
        var parts = Hak.Domain.Assets.ExpenseSplitter.Split(1_000_000m, [33.3333m, 33.3333m, 33.3334m], 0);
        Assert.Equal([333_333m, 333_333m, 333_334m], parts.Select(p => p.Amount));
        Assert.Equal(1_000_000m, parts.Sum(p => p.Amount));
    }

    [Fact]
    public void Split_TiesGoToFirstLine()
    {
        var parts = Hak.Domain.Assets.ExpenseSplitter.Split(100m, [50m, 25m, 25m], 0);
        Assert.Equal([50m, 25m, 25m], parts.Select(p => p.Amount));
        var odd = Hak.Domain.Assets.ExpenseSplitter.Split(101m, [50m, 50m], 0);   // 50,5 → 51 và 51 làm tròn, chênh −1 dồn vào dòng đầu
        Assert.Equal(101m, odd.Sum(p => p.Amount));
    }

    /// <summary>PB01: 2 đồng chia 25% × 4 trước đây ra −1, 1, 1, 1. Đơn vị nhỏ nhất được chia theo phần dư, hòa thì theo thứ tự dòng.</summary>
    [Fact]
    public void Split_SmallAmounts_NeverNegative()
    {
        Assert.Equal([1m, 1m, 0m, 0m], Hak.Domain.Assets.ExpenseSplitter.Split(2m, [25m, 25m, 25m, 25m], 0).Select(p => p.Amount));
        Assert.Equal([0m, 0m, 0m, 0m], Hak.Domain.Assets.ExpenseSplitter.Split(0m, [25m, 25m, 25m, 25m], 0).Select(p => p.Amount));
        Assert.Equal([0.01m, 0.01m, 0m], Hak.Domain.Assets.ExpenseSplitter.Split(0.02m, [33.3333m, 33.3333m, 33.3334m], 2).Select(p => p.Amount).OrderByDescending(x => x));
        foreach (var amount in new[] { 1m, 2m, 3m, 7m, 101m, 999_999_999_999m })
            for (var n = 3; n <= 20; n++)
            {
                var each = Math.Round(100m / n, 4, MidpointRounding.ToZero);
                var percents = Enumerable.Repeat(each, n).ToArray();
                percents[^1] += 100m - each * n;
                var parts = Hak.Domain.Assets.ExpenseSplitter.Split(amount, percents, 0);
                Assert.Equal(amount, parts.Sum(p => p.Amount));
                Assert.All(parts, p => Assert.True(p.Amount >= 0 && p.Amount == decimal.Truncate(p.Amount)));
                Assert.Equal(parts, Hak.Domain.Assets.ExpenseSplitter.Split(amount, percents, 0));   // tái lập được
            }
    }

    [Fact]
    public void Split_RequiresTotalOf100() => Assert.Throws<Hak.Domain.Common.DomainException>(() => Hak.Domain.Assets.ExpenseSplitter.Split(100m, [60m, 30m], 0));
}
