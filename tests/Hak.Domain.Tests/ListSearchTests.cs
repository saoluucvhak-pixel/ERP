using Hak.Domain.Common;

namespace Hak.Domain.Tests;

/// <summary>Ô tìm của danh sách ở máy chủ hiểu giống ô tìm trên giao diện (web/src/filter.test.ts).</summary>
public class ListSearchTests
{
    private static bool Hit(string q, params decimal[] amounts) => ListSearch.Parse(q).Matches("BH-2026-0012", ["1C26THH/0000123", "Bán gỗ dăm tháng 2", "KH01", "Công ty Đại Hiệp"], amounts);

    [Theory]
    [InlineData("", true)]
    [InlineData("dai hiep", true)]
    [InlineData("ĐẠI HIỆP dăm", true)]
    [InlineData("\"go dam\"", true)]
    [InlineData("\"dam go\"", false)]
    [InlineData("dam xang", false)]
    [InlineData("0000123", true)]
    [InlineData("1C26THH/0000123", true)]
    [InlineData("BH-2026-0012", true)]
    [InlineData("26", true)]          // có trong ký hiệu hóa đơn
    [InlineData("20", false)]         // chỉ có trong năm của số nội bộ
    public void Words(string q, bool expected) => Assert.Equal(expected, Hit(q, 0));

    [Theory]
    [InlineData(">500tr", 600_000_000, true)]
    [InlineData(">500tr", 500_000_000, false)]
    [InlineData("<=2tỷ", 2_000_000_000, true)]
    [InlineData("=1.500.000", 1_500_000, true)]
    [InlineData("=1.500", 1_500, true)]
    [InlineData("=1,5tr", 1_500_000, true)]
    [InlineData("=1.125tr", 1_125_000, true)]
    [InlineData("=100k", 100_000, true)]
    [InlineData(">100tr <200tr", 150_000_000, true)]
    [InlineData(">100tr <200tr", 250_000_000, false)]
    [InlineData("hiep >1tr", 2_000_000, true)]
    public void Amounts(string q, decimal amount, bool expected) => Assert.Equal(expected, Hit(q, amount));

    [Fact]
    public void AnyAmountOfTheRow_MayMatch_ButOneAmountMustMeetEveryCondition()
    {
        Assert.True(Hit("=1.100.000", 1_000_000, 1_100_000));
        Assert.False(Hit(">1.050.000 <1.060.000", 1_000_000, 1_100_000));
        Assert.False(ListSearch.Parse(">1").Matches("PN1", ["x"]));   // danh sách không có số tiền
    }
}
