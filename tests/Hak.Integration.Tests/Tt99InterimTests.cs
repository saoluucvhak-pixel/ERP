using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Reports;
using Hak.Application.Setup;
using Hak.Domain.Reports;
using Hak.Domain.Vouchers;
using static Hak.Integration.Tests.RegimeSample;

namespace Hak.Integration.Tests;

/// <summary>Mẫu giữa niên độ (B01a…B03b-DN, B09a-DN) và mẫu không đáp ứng giả định hoạt động liên tục (B01…B09-DNKLT) của TT99.</summary>
public class Tt99InterimTests
{
    private static readonly string Dir = LegalDir("TT99-2025");
    private static readonly DateOnly Q2 = new(2026, 4, 1), Q2End = new(2026, 6, 30);

    private static ReportDefinitionInput Read(string file) => JsonSerializer.Deserialize<ReportDefinitionInput>(File.ReadAllText(Path.Combine(Dir, file)), ReportService.Json)!;
    private static decimal?[] Row(ReportRun run, string code) => [.. run.Lines.Single(l => l.Code == code).Values!];

    /// <summary>Quý I: vốn 1.000 đầu năm, bán 300, giá vốn 100, chi 20. Quý II: bán 500, giá vốn 200, chi 30, lãi tiền gửi 5, thu khác 7.</summary>
    private static async Task PostTwoQuartersAsync(RegimeSample x)
    {
        await x.PostAsync(new(2026, 1, 1), VoucherTypes.OpeningBalance, x.D("bank", 1_000), x.D("goods", 400), x.C("capital", 1_400));
        foreach (var (day, sales, cost, admin, interest, other) in new[] { (new DateOnly(2026, 2, 10), 300m, 100m, 20m, 0m, 0m), (new DateOnly(2026, 5, 10), 500m, 200m, 30m, 5m, 7m) })
        {
            await x.PostAsync(day, VoucherTypes.General, x.D("bank", sales), x.C("revenue", sales));
            await x.PostAsync(day, VoucherTypes.General, x.D("cogs", cost), x.C("goods", cost));
            await x.PostAsync(day, VoucherTypes.General, x.D("admin", admin), x.C("bank", admin));
            if (interest > 0) await x.PostAsync(day, VoucherTypes.General, x.D("bank", interest), x.C("515", interest));
            if (other > 0) await x.PostAsync(day, VoucherTypes.General, x.D("bank", other), x.C("711", other));
            var end = new DateOnly(day.Year, day.Month + 1, 1).AddDays(-1);
            var profit = sales + interest + other - cost - admin;
            await x.PostAsync(end, VoucherTypes.Closing, [x.D("revenue", sales), .. interest > 0 ? new[] { x.D("515", interest) } : [], .. other > 0 ? new[] { x.D("711", other) } : [],
                x.C("cogs", cost), x.C("admin", admin), x.C("profit", profit)]);
        }
    }

    [Fact]
    public async Task InterimStatements_ShowTheQuarter_AndTheYearToDate()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var x = new RegimeSample(h, s, Dir, Tt99);
        await x.ImportChartAsync();
        await PostTwoQuartersAsync(x);

        var full = await x.RunAsync("mau-B02a-DN.json", Q2, Q2End);
        Assert.Equal(["Quý này", "Lũy kế từ đầu năm"], full.Columns!);
        Assert.Equal([500m, 800m], Row(full, "01"));
        Assert.Equal([300m, 500m], Row(full, "20"));
        Assert.Equal([5m, 5m], Row(full, "22"));
        Assert.Equal([30m, 50m], Row(full, "26"));
        Assert.Equal([282m, 462m], Row(full, "60"));
        var brief = await x.RunAsync("mau-B02b-DN.json", Q2, Q2End);
        Assert.Equal(["01", "31", "50", "60"], brief.Lines.Select(l => l.Code));
        Assert.Equal([12m, 12m], Row(brief, "31"));       // doanh thu tài chính 5 + thu nhập khác 7
        foreach (var code in new[] { "01", "50", "60" }) Assert.Equal(Row(full, code), Row(brief, code));

        // B03a chỉ có cột lũy kế: chạy cho quý II vẫn phải lấy từ đầu năm.
        var direct = await x.RunAsync("mau-B03a-DN.json", Q2, Q2End);
        Assert.Null(direct.Columns);
        Assert.Equal((800m, 762m, 1_000m, 1_762m), (V(direct, "01"), V(direct, "50"), V(direct, "60"), V(direct, "70")));
        Assert.True(direct.ChecksPassed);
        var indirect = await x.RunAsync("mau-B03a-DN-gian-tiep.json", Q2, Q2End);
        Assert.Equal((462m, 300m, 762m, 1_000m, 1_762m), (V(indirect, "01"), V(indirect, "10"), V(indirect, "50"), V(indirect, "60"), V(indirect, "70")));
        Assert.True(indirect.ChecksPassed);
        var flows = await x.RunAsync("mau-B03b-DN.json", Q2, Q2End);
        Assert.Equal([482m, 762m], Row(flows, "50"));
        Assert.Equal([1_280m, 1_000m], Row(flows, "60"));
        Assert.Equal([1_762m, 1_762m], Row(flows, "70"));
        Assert.True(flows.ChecksPassed);

        var a = await x.RunAsync("mau-B01a-DN.json", Q2, Q2End);
        var b = await x.RunAsync("mau-B01b-DN.json", Q2, Q2End);
        Assert.All(b.Lines.Where(l => l.Value is not null), l => Assert.Equal(V(a, l.Code), l.Value));
        Assert.Equal((1_762m, 100m, 1_862m, 1_862m), (V(b, "110"), V(b, "140"), V(b, "280"), V(b, "440")));
        Assert.True(b.ChecksPassed);

        var equity = await x.RunAsync("mau-B09a-DN-VI3-von-chu-so-huu.json", Q2, Q2End);
        Assert.Equal((1_400m, 462m, 1_862m), (Row(equity, "VI3.0")[^1], Row(equity, "VI3.2")[^1], Row(equity, "VI3.9")[^1]));
        Assert.True(equity.ChecksPassed);
    }

    /// <summary>Cột năm trước lũy kế từ đầu niên độ của năm trước; niên độ không trùng năm dương lịch.</summary>
    [Fact]
    public async Task YearToDate_FollowsTheFiscalYear_AlsoInTheComparison()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var x = new RegimeSample(h, s, Dir, Tt99);
        await x.ImportChartAsync();
        foreach (var (year, amount) in new[] { (2027, 1m), (2028, 10m) })
            await s.Setup.CreateFiscalYearAsync(h.Admin, $"{year}", year == 2027 ? new(2027, 1, 1) : new(2027, 4, 1), year == 2027 ? new(2027, 3, 31) : new(2028, 3, 31));
        foreach (var (day, amount) in new[] { (new DateOnly(2026, 11, 5), 100m), (new(2027, 2, 5), 20m), (new(2027, 5, 5), 7m), (new(2027, 8, 5), 3m) })
            await x.PostAsync(day, VoucherTypes.General, x.D("bank", amount), x.C("revenue", amount));
        var def = await s.Reports.SaveDraftAsync(h.Preparer, Read("mau-B02a-DN.json"));
        var run = await s.Reports.RunAsync(h.Auditor, def.Id, new(2027, 7, 1), new(2027, 9, 30), new(2026, 10, 1), new(2026, 12, 31));
        Assert.Equal([3m, 10m], Row(run, "01"));                                           // niên độ từ 01/04/2027
        Assert.Equal([100m, 100m], run.Lines.Single(l => l.Code == "01").CompareValues!);  // niên độ 2026 từ 01/01

        // Kỳ nằm ngoài mọi niên độ: cột quý có số, cột lũy kế báo lỗi chứ không ra 0.
        var outside = await s.Reports.RunAsync(h.Auditor, def.Id, new(2029, 1, 1), new(2029, 3, 31));
        Assert.Contains("năm tài chính", outside.Lines.Single(l => l.Code == "01").Error);
    }

    [Fact]
    public async Task NotGoingConcern_MergesShortAndLongTerm_AndFlagsAmountsThatMustBeWrittenOffFirst()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var x = new RegimeSample(h, s, Dir, Tt99);
        await x.ImportChartAsync();
        await x.PostYearAsync(new(2026, 1, 1));
        DateOnly from = new(2026, 1, 1), to = new(2026, 12, 31);
        await s.Setup.SetAccountTagsAsync(h.Admin, x.Accounts["2441"] = (await s.Setup.CreateAccountAsync(h.Admin, "2441", "Ký quỹ dài hạn (thử)")).Id, "DH");
        await x.PostAsync(new(2026, 6, 1), VoucherTypes.General, x.D("2441", 60), x.C("bank", 60));
        await x.PostAsync(new(2026, 6, 1), VoucherTypes.General, x.D("211", 200), x.C("bank", 200));

        var b01 = await x.RunAsync("mau-B01-DNKLT.json", from, to);
        Assert.Equal((1_050m, 60m, 200m, 200m, 1_310m, 76m, 1_234m, 234m, 1_310m),
            (V(b01, "110"), V(b01, "136"), V(b01, "150"), V(b01, "151"), V(b01, "100"), V(b01, "300"), V(b01, "400"), V(b01, "418"), V(b01, "440")));
        Assert.True(b01.ChecksPassed);
        Assert.Equal(300m, V(await x.RunAsync("mau-B02-DNKLT.json", from, to), "50"));
        Assert.True((await x.RunAsync("mau-B03-DNKLT.json", from, to)).ChecksPassed);
        Assert.Equal(1_050m, V(await x.RunAsync("mau-B03-DNKLT-gian-tiep.json", from, to), "70"));
        foreach (var file in Directory.GetFiles(Dir, "mau-B09-DNKLT-*.json").Select(f => Path.GetFileName(f)!))
        {
            var note = await x.RunAsync(file, from, to);
            Assert.True(note.ChecksPassed, file);
            if (file.EndsWith("V-so-du.json", StringComparison.Ordinal))
            {
                Assert.Equal([1_050m, 1_000m], Row(note, "V1.9"));
                Assert.Equal([60m, 0m], Row(note, "V4.2"));     // ngắn hạn và dài hạn gộp một dòng
            }
        }

        // Khấu hao, dự phòng, chênh lệch đánh giá lại phải xử lý xong trước khi lập: còn số dư thì quy tắc kiểm tra báo.
        await x.PostAsync(new(2026, 12, 1), VoucherTypes.General, x.D("admin", 30), x.C("2141", 30));
        var late = await x.RunAsync("mau-B01-DNKLT.json", from, to);
        Assert.Equal(170m, V(late, "151"));
        Assert.Contains(late.Checks, c => !c.Passed && c.Rule.Contains("214"));
    }

    [Fact]
    public async Task Library_OffersEveryFormOfEveryTt99Package()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var tt99 = (await s.Setup.CreateRegimeVersionAsync(h.AdminId, "TT99", "Chế độ kế toán doanh nghiệp", "2025", new(2026, 1, 1), null, [new LegalSourceInput("FINANCIAL_STATEMENTS", "99/2025/TT-BTC", null, null, null)])).Id;
        await h.UseBareCompanyAsync("LON", tt99, new(2026, 1, 1));
        var forms99 = new ReportLibraryService(s.Db, s.Reports);
        var library = await forms99.ListAsync(h.Auditor, new(2026, 6, 30));
        foreach (var form in new[] { StatementSet.Dn.GoingConcern, StatementSet.Dn.InterimFull, StatementSet.Dn.InterimCondensed, StatementSet.Dn.NotGoingConcern }.SelectMany(f => f))
            Assert.Contains(library.Forms, f => StatementSet.Belongs(f.Code, form) && f.Duty == nameof(StatementDuty.Required));
        Assert.All(library.Forms, f => Assert.Equal(f.Code.Contains("KLT"), f.NotGoingConcern));
        await forms99.LoadAsync(h.Admin, new(2026, 6, 30), library.Forms.Select(f => f.Code).ToList());   // mọi mẫu lưu được thành bản nháp
        // Khung lời thuyết minh đi kèm cho đủ ba bản thuyết minh.
        foreach (var file in new[] { "mau-B09-DN-thuyet-minh.md", "mau-B09a-DN-thuyet-minh.md", "mau-B09-DNKLT-thuyet-minh.md" }) Assert.True(File.Exists(Path.Combine(Dir, file)), file);
    }
}
