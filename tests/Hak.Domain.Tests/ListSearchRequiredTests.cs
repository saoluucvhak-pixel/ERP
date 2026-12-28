using Hak.Domain.Common;

namespace Hak.Domain.Tests;

/// <summary>Đợt 7 (28/12/2026): trường bắt buộc dùng để lọc bớt ở CSDL; điều kiện trong OR, NOT không được coi là bắt buộc, nếu không sẽ làm mất dòng khớp.</summary>
public class ListSearchRequiredTests
{
    private static readonly string[] Fields = [ListSearch.Account, ListSearch.Partner, ListSearch.Number];

    [Theory]
    [InlineData("tk:131 kh:KH01", "131", "kh01")]
    [InlineData("ban hang tk:131 >5tr", "131", "")]
    [InlineData("(tk:131 kh:a) ban", "131", "a")]
    [InlineData("tk:131 OR tk:331", "", "")]
    [InlineData("-tk:131 kh:b", "", "b")]
    [InlineData("ban hang", "", "")]
    public void Required_TakesOnlyTopLevelAndConditions(string query, string account, string partner)
    {
        var q = ListSearch.Parse(query, Fields);
        Assert.Equal(account, string.Join(",", q.Required(ListSearch.Account)));
        Assert.Equal(partner, string.Join(",", q.Required(ListSearch.Partner)));
    }

    /// <summary>Tăng tốc tìm theo số tiền (28/12/2026): chỉ điều kiện số tiền ở tầng AND ngoài cùng được lọc ở CSDL.</summary>
    [Theory]
    [InlineData(">5tr", ">5000000")]
    [InlineData("ban >5tr <=1ty", ">5000000 <=1000000000")]
    [InlineData("10tr..50tr", ">=10000000 <=50000000")]
    [InlineData("!=300 tk:131", "!=300")]
    [InlineData(">5tr OR <1tr", "")]
    [InlineData("-(>5tr)", "")]
    [InlineData("(>5tr OR keo) ban", "")]
    [InlineData("ban hang", "")]
    [InlineData(">5xx", "")]
    public void RequiredAmounts_TakesOnlyTopLevelAndConditions(string query, string expected)
    {
        var q = ListSearch.Parse(query, Fields);
        Assert.Equal(expected, string.Join(" ", q.RequiredAmounts().Select(a => $"{a.Op}{a.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}")));
    }

    [Fact]
    public void FieldMatches_UsesTheSameRuleAsTheSearch()
    {
        Assert.True(ListSearch.FieldMatches(ListSearch.Account, "131", "1311 Phải thu khách hàng"));
        Assert.False(ListSearch.FieldMatches(ListSearch.Account, "131", "3131 Khác"));            // số: khớp từ đầu mã tài khoản
        Assert.True(ListSearch.FieldMatches(ListSearch.Account, "phai thu", "1311 Phải thu khách hàng"));
        Assert.True(ListSearch.FieldMatches(ListSearch.Partner, "dai phat", "KHA | Gỗ Đại Phát | 0101"));
        Assert.False(ListSearch.FieldMatches(ListSearch.Partner, "x", null));
    }
}
