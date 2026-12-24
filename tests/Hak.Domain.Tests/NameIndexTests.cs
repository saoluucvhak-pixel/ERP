using Hak.Domain.Catalog;
using Xunit;

namespace Hak.Domain.Tests;

public class NameIndexTests
{
    private static NameMatchKind? Match(string a, string b, bool partner = true)
    {
        var i = new NameIndex<int>(partner);
        i.Add(1, a);
        return i.Find(b) is [var hit, ..] ? hit.Kind : null;
    }

    [Theory]
    [InlineData("Công ty TNHH Đại Hiệp", "CTY TNHH DAI HIEP")]                         // dấu, hoa thường, viết tắt
    [InlineData("Công ty Cổ phần Gỗ Minh Long", "Công ty CP Gỗ Minh Long")]
    [InlineData("Công ty TNHH Một thành viên An Phát", "An Phát")]
    [InlineData("Đại Hiệp", "ĐạiHiệp")]                                                // dính chữ
    [InlineData("Gỗ Keo-Tràm", "gỗ keo  tràm")]
    [InlineData("Hoàng Anh Khôi", "Hoa\u0300ng Anh Kho\u0302i")]                       // dấu tổ hợp (tệp từ máy Mac)
    public void SameNameWrittenDifferently(string a, string b) => Assert.Equal(NameMatchKind.Same, Match(a, b));

    [Theory]
    [InlineData("Công ty Casumina Đà Nẵng", "Công ty Casumna Đà Nẵng")]                // thiếu một chữ
    [InlineData("Trường Thịnh", "Trương Thinhh")]                                      // thừa một chữ
    [InlineData("Phân bón Komix", "Phân bón Kolix")]                                   // sai một chữ
    [InlineData("Phân bón Komix", "Phân bón Koimx")]                                   // đảo hai chữ
    public void OneTypingMistake(string a, string b) => Assert.Equal(NameMatchKind.Close, Match(a, b));

    [Theory]
    [InlineData("Kho 1", "Kho 2")]
    [InlineData("Thép D10000", "Thép D12000")]                                         // khác chữ số là hàng khác
    [InlineData("Quảng Nam", "Quảng Ngãi")]
    [InlineData("Nguyễn Văn An", "Nguyễn Văn Anh")]                                    // từ ngắn khác nhau là người khác
    [InlineData("Công ty TNHH Đại Hiệp", "Công ty TNHH Đại Lộc")]
    [InlineData("Công ty TNHH", "Công ty Cổ phần")]
    public void DifferentNames_AreNotReported(string a, string b) => Assert.Null(Match(a, b));

    [Fact]
    public void LegalFormsAreIgnoredForPartnersOnly()
    {
        Assert.Equal(NameMatchKind.Same, Match("Công ty CP Sơn Hà", "Sơn Hà"));
        Assert.Null(Match("Ván CP", "Ván", partner: false));
    }

    [Fact]
    public void SameMatchesComeFirst_AndEachEntryOnce()
    {
        var i = new NameIndex<string>(true);
        i.Add("close", "Casumna Miền Nam"); i.Add("same", "CASUMINA MIEN NAM"); i.Add("other", "Khác hẳn"); i.Add("blank", "  ");
        Assert.Equal([("same", NameMatchKind.Same), ("close", NameMatchKind.Close)], i.Find("Casumina Miền Nam").Select(h => (h.Key, h.Kind)));
        Assert.Empty(i.Find(" . "));
    }
}
