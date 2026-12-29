using Hak.Domain.Common;
using Hak.Domain.Inventory;

namespace Hak.Domain.Tests;

public class DrynessTests
{
    private static readonly DrynessMethod Method = new() { Code = "DO-KHO", DrynessDecimals = 2, BdmtDecimals = 3 };

    [Theory]
    [InlineData("10", "52.35", "5.235")]          // 10 MT × 52.35% = 5.235 BDMT
    [InlineData("33.333", "50", "16.667")]         // 16.6665 → 16.667 (half away from zero)
    [InlineData("1000", "100", "1000")]
    [InlineData("12.5", "48.4", "6.05")]
    public void Bdmt_IsMtTimesDryness(string mt, string dryness, string expected)
        => Assert.Equal(decimal.Parse(expected), DrynessCalculator.Bdmt(decimal.Parse(mt), decimal.Parse(dryness), Method));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("100.01")]
    [InlineData("50.123")] // more decimals than the method allows
    public void InvalidDryness_IsRejected(string dryness)
        => Assert.Equal(ErrorCodes.ValidationFailed, Assert.Throws<DomainException>(() => DrynessCalculator.Bdmt(10, decimal.Parse(dryness), Method)).Code);

    [Fact]
    public void NonPositiveMt_IsRejected()
        => Assert.Throws<DomainException>(() => DrynessCalculator.Bdmt(0, 50, Method));

    /// <summary>Đợt rà mã 29/12/2026: trả nhiều lần theo lũy kế, tổng các lần bằng BDMT gốc (từng lần theo tỷ lệ riêng thì 7 lần 1 MT cộng ra 3,143 thay vì 3,141).</summary>
    [Fact]
    public void ProRataPart_SplitsCumulatively_AndTheLastPartTakesTheRemainder()
    {
        decimal mt = 0, bdmt = 0;
        var parts = new List<decimal>();
        for (var i = 0; i < 7; i++) { var p = DrynessCalculator.ProRataPart(3.141m, 7, mt, bdmt, 1); parts.Add(p); mt += 1; bdmt += p; }
        Assert.Equal(3.141m, parts.Sum());
        Assert.Equal(DrynessCalculator.ProRata(3.141m, 7, 2), DrynessCalculator.ProRataPart(3.141m, 7, 0, 0, 2));   // lần đầu như cách cũ
        Assert.Equal(1.346m, DrynessCalculator.ProRataPart(3.141m, 7, 4, 1.795m, 3));                              // trả hết: phần còn lại
    }
}
