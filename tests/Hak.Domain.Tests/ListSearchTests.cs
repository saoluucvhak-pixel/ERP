using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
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

    private sealed record ParseCase(string Q, List<List<string>>? Amounts, string[]? Allow);
    private sealed record MatchCase(string Q, string Text, string? Amount, List<string>? Amounts, string? Number, string[]? Allow,
        Dictionary<string, List<string?>>? Fields, List<Dictionary<string, List<string?>>>? Lines, bool Expect);
    private sealed record Shared(List<ParseCase> Parse, List<MatchCase> Match);
    private static string Folder([CallerFilePath] string path = "") => Path.GetDirectoryName(Path.GetDirectoryName(path))!;
    private static Shared Cases() => JsonSerializer.Deserialize<Shared>(File.ReadAllText(Path.Combine(Folder(), "search-cases.json")), JsonSerializerOptions.Web)!;

    /// <summary>Bộ ca dùng chung với web/src/filter.test.ts: hai bên đọc một truy vấn ra cùng điều kiện số tiền, cùng báo lỗi.</summary>
    [Fact]
    public void SharedCases_Parse()
    {
        var cases = Cases().Parse;
        Assert.True(cases.Count >= 30);
        foreach (var c in cases)
        {
            var s = ListSearch.Parse(c.Q, c.Allow ?? []);
            if (c.Amounts is null) { Assert.True(s.Errors.Count > 0 && s.Amounts.Count == 0, $"{c.Q} phải báo lỗi"); continue; }
            Assert.True(s.Errors.Count == 0, $"{c.Q}: {string.Join(" ", s.Errors)}");
            Assert.Equal(c.Amounts.Count, s.Amounts.Count);
            for (var i = 0; i < c.Amounts.Count; i++)
            {
                Assert.Equal(c.Amounts[i][0], s.Amounts[i].Op);
                Assert.True(decimal.Parse(c.Amounts[i][1], CultureInfo.InvariantCulture) == s.Amounts[i].Value, $"{c.Q}: {s.Amounts[i].Value}, cần {c.Amounts[i][1]}");
            }
        }
    }

    [Fact]
    public void SharedCases_Match()
    {
        foreach (var c in Cases().Match)
        {
            var s = ListSearch.Parse(c.Q, c.Allow ?? []);
            var amounts = (c.Amounts ?? (c.Amount is null ? [] : [c.Amount])).Select(a => decimal.Parse(a, CultureInfo.InvariantCulture)).ToList();
            static IReadOnlyDictionary<string, IReadOnlyList<string?>> Of(Dictionary<string, List<string?>> f) => f.ToDictionary(x => x.Key, x => (IReadOnlyList<string?>)x.Value);
            var hit = s.Matches(new SearchRow(c.Number ?? "", [c.Text], amounts, c.Fields is null ? null : Of(c.Fields), c.Lines?.Select(Of).ToList()));
            Assert.True(c.Expect == hit, $"{c.Q} trên \"{c.Text}\": {hit}, cần {c.Expect}");
        }
    }

    [Fact]
    public void InvalidAmount_IsReported_NotTurnedIntoAWord()
    {
        var s = ListSearch.Parse("kh >5abc");
        Assert.Equal(new[] { "kh" }, s.Words);
        Assert.Contains("không rõ", Assert.Single(s.Errors));
        var ex = Assert.Throws<DomainException>(() => s.ThrowIfInvalid());
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Empty(ListSearch.Parse("=1000000000000").ThrowIfInvalid().Errors);   // 1.000 tỷ là số tiền hợp lệ
    }

    /// <summary>"Khác 0" phải đúng với mọi số của dòng: hóa đơn tiền hàng 0, thuế 10 không được lọt nhờ số còn lại.</summary>
    [Fact]
    public void NotEqual_MustHoldForEveryAmountOfTheRow()
    {
        Assert.False(Hit("!=0", 0, 10));
        Assert.True(Hit("!=0", 5, 10));
        Assert.True(Hit(">1 !=5", 6, 10));
        Assert.False(Hit(">1 !=5", 5, 10));
    }

    /// <summary>Đợt 3: trường danh sách không khai thì báo lỗi rõ, không coi "kh:abc" là chữ.</summary>
    [Fact]
    public void Fields_NotOfferedByTheList_AreReported()
    {
        Assert.Contains("không lọc theo tài khoản", Assert.Single(ListSearch.Parse("tk:131").Errors));
        var s = ListSearch.Parse("tk:131 kh:hiep so:12", ListSearch.Account, ListSearch.Partner, ListSearch.Number);
        Assert.Empty(s.Errors);
        Assert.True(s.UsesLines);
        Assert.False(ListSearch.Parse("so:12", ListSearch.Number).UsesLines);
        Assert.False(ListSearch.Parse("keo OR dam").UsesLines);
    }

    /// <summary>Tài khoản và đối tượng trên cùng một dòng của chứng từ: dòng Nợ 131 của KH02 và dòng Có 511 của KH01 không khớp "tk:131 kh:KH01".</summary>
    [Fact]
    public void AccountAndPartner_MustHoldOnTheSameVoucherLine()
    {
        var row = new SearchRow("PT-0001", ["Thu tiền"], [100m], null,
            [SearchRow.Of((ListSearch.Account, "131 Phải thu khách hàng"), (ListSearch.Partner, "KH02 Hoàng Anh")), SearchRow.Of((ListSearch.Account, "511 Doanh thu"), (ListSearch.Partner, "KH01 Đại Hiệp"))]);
        bool Hit(string q) => ListSearch.Parse(q, ListSearch.Account, ListSearch.Partner).ThrowIfInvalid().Matches(row);
        Assert.False(Hit("tk:131 kh:KH01"));
        Assert.True(Hit("tk:131 kh:KH02"));
        Assert.True(Hit("tk:131 OR kh:KH01"));
        Assert.True(Hit("tk:13 thu"));
        Assert.False(Hit("tk:131 -kh:\"hoang anh\""));
    }
}
