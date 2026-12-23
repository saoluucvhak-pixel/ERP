using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Reports;
using Hak.Application.Setup;
using Hak.Domain.Vouchers;
using static Hak.Integration.Tests.RegimeSample;

namespace Hak.Integration.Tests;

/// <summary>Hệ thống tài khoản và mẫu BCTC Thông tư 133/2016 (legal/TT133-2016), chạy trên bộ số liệu mẫu mục 16.1 của prompt V13 cùng với TT99.</summary>
public class Tt133StatementsTests
{
    private static readonly DateOnly From = new(2026, 1, 1), To = new(2026, 12, 31);
    private static string Dir133 => LegalDir("TT133-2016");

    [Fact]
    public void Chart_FollowsAppendix1_NotTheTt99Chart()
    {
        var chart = ChartRows(Dir133).ToDictionary(r => r.Code!);
        Assert.Equal(49, chart.Values.Count(r => string.IsNullOrEmpty(r.ParentCode)));
        // Cùng số hiệu, khác nội dung so với TT99: không được dùng lẫn.
        Assert.Equal("Chi phí bán hàng", chart["6421"].Name);
        Assert.Equal("Chi phí quản lý doanh nghiệp", chart["6422"].Name);
        Assert.Equal("Bảo hiểm thất nghiệp", chart["3385"].Name);
        Assert.Equal("Nhận ký quỹ, ký cược", chart["3386"].Name);
        Assert.Equal("TSCĐ thuê tài chính", chart["2112"].Name);
        Assert.Equal("Đầu tư vào công ty liên doanh, liên kết", chart["2281"].Name);
        Assert.Equal("3331", chart["33311"].ParentCode);
        // Không có ở TT133.
        Assert.DoesNotContain(chart.Keys, c => c is "641" or "521" or "212" or "213" or "222" or "244" or "332" or "344" or "621" or "622" or "627" or "8211" or "113");
    }

    [Theory]
    [InlineData("mau-B01a-DNN.json", "B01A-DNN")]
    [InlineData("mau-B01b-DNN.json", "B01B-DNN")]
    [InlineData("mau-B01-DNNKLT.json", "B01-DNNKLT")]
    [InlineData("mau-B02-DNN.json", "B02-DNN")]
    [InlineData("mau-B03-DNN.json", "B03-DNN")]
    [InlineData("mau-B03-DNN-gian-tiep.json", "B03-DNN-GT")]
    [InlineData("mau-F01-DNN.json", "F01-DNN")]
    public void Templates_NameTheirFormAndSource(string file, string code)
    {
        var t = JsonSerializer.Deserialize<ReportDefinitionInput>(File.ReadAllText(Path.Combine(Dir133, file)), ReportService.Json)!;
        Assert.Equal(code, t.Code.ToUpperInvariant());
        Assert.Contains("133/2016/TT-BTC", t.LegalReference);
        Assert.DoesNotContain(t.Lines, l => System.Text.RegularExpressions.Regex.IsMatch(l.Formula ?? "", @"(?<!\d)(641|521|212|213|8211|622|627)\*"));   // không phải mẫu DN đổi đuôi
    }

    [Fact]
    public async Task SampleYear_Tt133_AllStatementsAgree()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var x = new RegimeSample(h, s, Dir133, Tt133);
        await x.ImportChartAsync();
        await x.PostYearAsync(From);

        var a = await x.RunAsync("mau-B01a-DNN.json", From, To);
        Assert.Equal((1_310m, 1_310m, 76m, 76m, 1_234m, 1_000m, 234m, 1_310m),
            (V(a, "110"), V(a, "200"), V(a, "300"), V(a, "313"), V(a, "400"), V(a, "411"), V(a, "417"), V(a, "500")));
        Assert.True(a.ChecksPassed);
        var b = await x.RunAsync("mau-B01b-DNN.json", From, To);
        Assert.Equal((1_310m, 1_310m, 0m, 1_310m, 76m, 76m, 1_234m, 1_310m),
            (V(b, "110"), V(b, "100"), V(b, "200"), V(b, "300"), V(b, "413"), V(b, "400"), V(b, "500"), V(b, "600")));
        Assert.True(b.ChecksPassed);

        var b02 = await x.RunAsync("mau-B02-DNN.json", From, To);
        Assert.Equal((1_200m, 0m, 1_200m, 700m, 500m, 200m, 300m, 300m, 66m, 234m),
            (V(b02, "01"), V(b02, "02"), V(b02, "10"), V(b02, "11"), V(b02, "20"), V(b02, "24"), V(b02, "30"), V(b02, "50"), V(b02, "51"), V(b02, "60")));

        var direct = await x.RunAsync("mau-B03-DNN.json", From, To);
        Assert.Equal((310m, 310m, 1_000m, 1_310m), (V(direct, "20"), V(direct, "50"), V(direct, "60"), V(direct, "70")));
        Assert.True(direct.ChecksPassed);
        var indirect = await x.RunAsync("mau-B03-DNN-gian-tiep.json", From, To);
        Assert.Equal((300m, 50m, -40m, 310m, 310m, 1_310m), (V(indirect, "01"), V(indirect, "12"), V(indirect, "16"), V(indirect, "20"), V(indirect, "50"), V(indirect, "70")));
        Assert.True(indirect.ChecksPassed);

        // F01-DNN: 6 cột Nợ/Có; dòng tổng chỉ cộng tài khoản cấp 1 nên không cộng trùng tài khoản chi tiết.
        var f01 = await x.RunAsync("mau-F01-DNN.json", From, To);
        decimal?[] Row(string code) => [.. f01.Lines.Single(l => l.Code == code).Values!];
        Assert.Equal([1_000m, 0m, 1_320m, 1_010m, 1_310m, 0m], Row("112"));
        Assert.Equal(Row("112"), Row("1121"));
        Assert.Equal([0m, 0m, 110m, 186m, 0m, 76m], Row("333"));
        Assert.Equal([1_000m, 1_000m, 5_566m, 5_566m, 1_310m, 1_310m], Row("TONG"));
        Assert.True(f01.ChecksPassed);
        Assert.Equal(4, f01.Checks.Count);   // quy tắc không nhắc tới LINE() giống nhau ở mọi cột: chỉ báo một lần

        // Năm sau: tiền, nợ, vốn chuyển sang đầu kỳ; doanh thu và chi phí bắt đầu từ 0.
        var next = await x.RunAsync("mau-F01-DNN.json", new(2027, 1, 1), new(2027, 12, 31));
        Assert.Equal([1_310m, 1_310m, 0m, 0m, 1_310m, 1_310m], [.. next.Lines.Single(l => l.Code == "TONG").Values!]);
        Assert.Equal(0m, V(await x.RunAsync("mau-B02-DNN.json", new(2027, 1, 1), new(2027, 12, 31)), "50"));
    }

    [Fact]
    public async Task SampleYear_Tt99_GivesTheSameTotals()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var x = new RegimeSample(h, s, LegalDir("TT99-2025"), Tt99);
        await x.ImportChartAsync();
        await x.PostYearAsync(From);

        var b01 = await x.RunAsync("mau-B01-DN.json", From, To);
        Assert.Equal((1_310m, 1_310m, 76m, 1_234m, 1_310m), (V(b01, "110"), V(b01, "280"), V(b01, "300"), V(b01, "400"), V(b01, "440")));
        var b02 = await x.RunAsync("mau-B02-DN.json", From, To);
        Assert.Equal((1_200m, 500m, 80m, 120m, 300m, 66m, 234m), (V(b02, "01"), V(b02, "20"), V(b02, "25"), V(b02, "26"), V(b02, "50"), V(b02, "51"), V(b02, "60")));
        var direct = await x.RunAsync("mau-B03-DN.json", From, To);
        Assert.Equal((310m, 1_000m, 1_310m), (V(direct, "20"), V(direct, "60"), V(direct, "70")));
        var indirect = await x.RunAsync("mau-B03-DN-gian-tiep.json", From, To);
        Assert.Equal((300m, 310m, 1_310m), (V(indirect, "01"), V(indirect, "20"), V(indirect, "70")));
        Assert.True(indirect.ChecksPassed);
    }

    [Fact]
    public async Task B02_SeparatesDeductionsFromIndirectTax_AndNetsAssetDisposal()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var x = new RegimeSample(h, s, Dir133, Tt133);
        await x.ImportChartAsync();
        foreach (var (code, name, tags) in new[] { ("7111", "Thu thanh lý TSCĐ (thử)", "TLTS"), ("8111", "Giá trị còn lại TSCĐ thanh lý (thử)", "TLTS"), ("6351", "Lãi vay (thử)", "LV") })
        {
            var a = await s.Setup.CreateAccountAsync(h.Admin, code, name);
            await s.Setup.SetAccountTagsAsync(h.Admin, a.Id, tags);
            x.Accounts[code] = a.Id;
        }
        VoucherLineInput Customer(VoucherLineInput l) => l with { PartnerId = h.Partner["KH01"] };
        var day = new DateOnly(2026, 2, 10);
        await x.PostAsync(day, VoucherTypes.General, Customer(x.D("131", 1_100)), x.C("5111", 1_100));             // doanh thu gồm thuế xuất khẩu
        await x.PostAsync(day, VoucherTypes.General, x.D("5111", 100), x.C("3333", 100));                         // tách thuế gián thu: không phải khoản giảm trừ
        await x.PostAsync(day, VoucherTypes.General, x.D("5111", 50), x.D("33311", 5), Customer(x.C("131", 55)));  // giảm giá hàng bán: Nợ 511 / Có 131
        await x.PostAsync(day, VoucherTypes.General, x.D("6351", 30), x.C("1121", 30));
        await x.PostAsync(day, VoucherTypes.General, x.D("1121", 80), x.C("7111", 80));
        await x.PostAsync(day, VoucherTypes.General, x.D("8111", 60), x.C("2111", 60));
        await x.PostAsync(new(2026, 12, 31), VoucherTypes.Closing, x.D("5111", 950), x.C("911", 950));

        var b02 = await x.RunAsync("mau-B02-DNN.json", From, To);
        Assert.Equal((1_000m, 50m, 950m, 30m, 30m, 20m, 0m, 20m),
            (V(b02, "01"), V(b02, "02"), V(b02, "10"), V(b02, "22"), V(b02, "23"), V(b02, "31"), V(b02, "32"), V(b02, "40")));
    }

    [Fact]
    public async Task NotGoingConcern_FlagsProvisionBalances_AndAccountsOutsideTheChart()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var x = new RegimeSample(h, s, Dir133, Tt133);
        await x.ImportChartAsync();
        await x.PostAsync(new(2026, 1, 5), VoucherTypes.General, x.D("1121", 900), x.C("4111", 900));
        var klt = await x.RunAsync("mau-B01-DNNKLT.json", From, To);
        Assert.Equal((900m, 900m), (V(klt, "200"), V(klt, "500")));
        Assert.True(klt.ChecksPassed);

        // Mẫu B01-DNNKLT không có chỉ tiêu dự phòng: còn số dư 229 phải báo, không được tự bỏ qua.
        await x.PostAsync(new(2026, 1, 6), VoucherTypes.General, x.D("4212", 40), x.C("2294", 40));
        Assert.False((await x.RunAsync("mau-B01-DNNKLT.json", From, To)).ChecksPassed);

        // F01-DNN: tài khoản cấp 1 ngoài danh mục Phụ lục 1 làm bảng thiếu số nên quy tắc kiểm tra phải báo.
        Assert.True((await x.RunAsync("mau-F01-DNN.json", From, To)).ChecksPassed);
        var odd = await s.Setup.CreateAccountAsync(h.Admin, "641", "Chi phí bán hàng (mã TT99)");
        x.Accounts["641"] = odd.Id;
        await x.PostAsync(new(2026, 1, 7), VoucherTypes.General, x.D("641", 10), x.C("1121", 10));
        Assert.False((await x.RunAsync("mau-F01-DNN.json", From, To)).ChecksPassed);
    }

    [Fact]
    public async Task Notes_ValidateAndTieToTheStatements()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var x = new RegimeSample(h, s, Dir133, Tt133);
        await x.ImportChartAsync();
        await x.PostYearAsync(From);
        var files = Directory.GetFiles(Dir133, "mau-B09-DNN*.json").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToList();
        Assert.Contains(files, f => f.Contains("DNNKLT"));
        var runs = new Dictionary<string, ReportRun>();
        foreach (var f in files) { runs[f] = await x.RunAsync(f, From, To); Assert.True(runs[f].ChecksPassed, f); }
        Assert.Equal([1_310m, 1_000m], runs["mau-B09-DNN-V-so-du.json"].Lines.Single(l => l.Code == "V1.9").Values!);
        Assert.Equal([0m, 26m + 40m, 40m, 26m], runs["mau-B09-DNN-V10-thue.json"].Lines.Single(l => l.Code == "V10.3334").Values!);
        Assert.Equal((120m, 80m, 200m), (V(runs["mau-B09-DNN-VI.json"], "VI6.A"), V(runs["mau-B09-DNN-VI.json"], "VI6.B"), V(runs["mau-B09-DNN-VI.json"], "VI6.9")));
    }
}
