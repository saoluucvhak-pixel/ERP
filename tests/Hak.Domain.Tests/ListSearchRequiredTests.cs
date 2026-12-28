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
