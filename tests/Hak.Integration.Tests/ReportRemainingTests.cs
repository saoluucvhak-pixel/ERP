using Hak.Application.Accounting;
using Hak.Application.Reports;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>BC01 (420a, 420b giữa niên độ) và BC05 (nhãn báo cáo theo thời gian).</summary>
public class ReportRemainingTests
{
    private static decimal? V(ReportRun r, string code) => r.Lines.Single(l => l.Code == code).Value;

    [Fact]
    public async Task AccountTags_ApplyFromADate_AndOldPeriodsKeepTheirOwnTags()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, new(2026, 1, 5), new(2026, 1, 5), "Vay", [new(h.Acc["CASH"], Side.Debit, 900), new(h.Acc["EQUITY"], Side.Credit, 900)]));
        var def = await s.Reports.SaveDraftAsync(h.Preparer, new("T-NHAN", "Mẫu thử", "Kiểm thử", null, [new("1", "Dài hạn", "BAL_C(EQUITY[DH])"), new("2", "Ngắn hạn", "BAL_C(EQUITY[!DH])")], []));
        async Task<(decimal?, decimal?)> At(int month) { var r = await s.Reports.RunAsync(h.Auditor, def.Id, new(2026, 1, 1), new(2026, month, 28)); return (V(r, "1"), V(r, "2")); }
        Task Set(string? tags, DateOnly? from = null) => s.Setup.SetAccountTagsAsync(h.Admin, h.Acc["EQUITY"], tags, from);

        await Set("DH");                                  // không ghi ngày: đúng cho mọi kỳ, như trước
        Assert.Equal((900m, 0m), await At(1));
        await Set(null, new(2026, 7, 1));                 // từ tháng 7 chuyển sang ngắn hạn
        Assert.Equal((900m, 0m), await At(6));
        Assert.Equal((0m, 900m), await At(7));

        // Cột so sánh dùng nhãn của chính kỳ so sánh.
        var run = await s.Reports.RunAsync(h.Auditor, def.Id, new(2026, 7, 1), new(2026, 12, 31), new(2026, 1, 1), new(2026, 6, 30));
        Assert.Equal((0m, 900m), (run.Lines[0].Value, run.Lines[0].CompareValue));

        // Ghi nhầm ngày: đặt lại với ngày sớm hơn thì mốc cũ được thay, không để hai mốc chồng nhau.
        await Set(null, new(2026, 4, 1));
        Assert.Equal((900m, 0m), await At(3));
        Assert.Equal((0m, 900m), await At(4));
        Assert.Equal([(new DateOnly(2026, 3, 31), "DH")], (await s.Setup.AccountTagHistoryAsync(h.Admin, h.Acc["EQUITY"])).Select(x => (x.ValidTo, x.Tags)));

        // Đặt lại đúng nhãn cũ từ cùng ngày thì không còn mốc nào.
        await Set("DH", new(2026, 4, 1));
        Assert.Equal((900m, 0m), await At(7));
        Assert.Empty(await s.Setup.AccountTagHistoryAsync(h.Admin, h.Acc["EQUITY"]));
    }

    [Fact]
    public async Task InterimBalanceSheet_SplitsUndistributedProfit_BetweenEarlierPeriodsAndThisQuarter()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var x = new RegimeSample(h, s, RegimeSample.LegalDir("TT99-2025"), RegimeSample.Tt99);
        await x.ImportChartAsync();
        // Đầu năm: 4212 còn 100 lãi năm trước, chuyển sang 4211 trong tháng 1.
        await x.PostAsync(new(2026, 1, 1), VoucherTypes.OpeningBalance, x.D("bank", 1_150), x.C("capital", 1_000), x.C("profitPrior", 50), x.C("profit", 100));
        await x.PostAsync(new(2026, 1, 15), VoucherTypes.General, x.D("profit", 100), x.C("profitPrior", 100));
        foreach (var (month, amount) in new[] { (3, 30m), (5, 70m), (9, 25m) })
        {
            await x.PostAsync(new(2026, month, 10), VoucherTypes.General, x.D("bank", amount), x.C("revenue", amount));
            await x.PostAsync(new(2026, month, 28), VoucherTypes.Closing, x.D("revenue", amount), x.C("result", amount));
            await x.PostAsync(new(2026, month, 28), VoucherTypes.Closing, x.D("result", amount), x.C("profit", amount));
        }
        async Task<(decimal?, decimal?, decimal?)> At(DateOnly from, DateOnly to)
        {
            var r = await x.RunAsync("mau-B01a-DN.json", from, to);
            Assert.True(r.ChecksPassed);
            Assert.All(r.Lines, l => Assert.Null(l.Error));
            return (V(r, "420A"), V(r, "420B"), V(r, "420"));
        }
        Assert.Equal((150m, 30m, 180m), await At(new(2026, 1, 1), new(2026, 3, 31)));      // quý I
        Assert.Equal((180m, 70m, 250m), await At(new(2026, 4, 1), new(2026, 6, 30)));      // quý II: 4211 cộng lãi quý I
        Assert.Equal((250m, 25m, 275m), await At(new(2026, 7, 1), new(2026, 9, 30)));
        Assert.Equal((150m, 100m, 250m), await At(new(2026, 1, 1), new(2026, 6, 30)));     // 6 tháng
    }
}
