using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Các ca khấu hao và chia chi phí của V13.7 (KH-A đến KH-F). Số minh họa, mã tài khoản thử.</summary>
public partial class AssetTests
{
    private static async Task ExpenseAccountsAsync(TestHost h, Scope s, params string[] codes)
    {
        foreach (var code in codes) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, $"Chi phí {code} (mã thử)")).Id;
    }

    private static async Task RunMonthsAsync(TestHost h, Scope s, int from, int to)
    {
        for (var m = from; m <= to; m++) await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, m));
    }

    /// <summary>KH-A: 120 triệu, 24 tháng, hệ số 3 là 150% một năm: khấu hao hết trước lịch nên không cho lập thẻ; hệ số vừa dưới mức đó thì được.</summary>
    [Fact]
    public async Task KhA_DecliningFactor_ThatWouldFinishBeforeTheSchedule_IsRejected()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var line = await BuyAsync(h, s, "FA", 120_000_000, new(2026, 1, 2));
        AssetInput Card(string code, int months, decimal? factor) => FixedAsset(h, code, line, 120_000_000, new(2026, 1, 1), months) with { Method = DepreciationMethod.DecliningBalance, DecliningFactor = factor };
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.CreateAsync(h.Preparer, Card("GD1", 24, 3m))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.CreateAsync(h.Preparer, Card("GD2", 24, 2m))));       // 100%: hết ngay năm đầu
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.CreateAsync(h.Preparer, Card("GD3", 18, null))));     // hệ số mặc định 1,5 cho 18 tháng cũng là 100%
        Assert.Equal(AssetStatus.Draft, (await s.Assets.CreateAsync(h.Preparer, Card("GD4", 24, 1.5m))).Status);
    }

    /// <summary>KH-A: thẻ lập từ trước với hệ số sai, ghi theo năm: không bao giờ ghi vượt cơ sở.</summary>
    [Fact]
    public async Task KhA_ExistingCardWithBadFactor_NeverBooksMoreThanTheBase()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var line = await BuyAsync(h, s, "FA", 120_000_000, new(2026, 1, 2));
        var a = await s.Assets.CreateAsync(h.Preparer, FixedAsset(h, "GD9", line, 120_000_000, new(2026, 1, 1), 24) with { Method = DepreciationMethod.DecliningBalance, DecliningFactor = 1.5m, Frequency = AllocationFrequency.Yearly });
        s.Db.ChangeTracker.Clear();
        var card = await s.Db.LongTermAssets.SingleAsync(x => x.Id == a.Id);
        (card.DecliningFactor, card.Status, card.ActivatedAt, card.ActivatedBy) = (2.6m, AssetStatus.Active, h.Clock.UtcNow, h.Approver.UserId);      // như bản trước, khi chưa kiểm hệ số
        await s.Db.SaveChangesAsync();
        await RunMonthsAsync(h, s, 1, 12);
        Assert.Equal(-120_000_000m, await BalanceAsync(s, h.Acc["FA_ACC"]));
        Assert.Equal(0m, (await s.Assets.RegisterAsync(h.Auditor, new(2026, 12, 31))).Single().NetBookValue);
    }

    /// <summary>KH-C: đã đặt lịch từ tháng 7, sửa từ tháng 4 chỉ thay khoảng tháng 4 đến tháng 6; lịch tháng 7 còn nguyên.</summary>
    [Fact]
    public async Task KhC_ChangingTheSplitFromApril_KeepsTheJulySchedule()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var line = await BuyAsync(h, s, "PREPAID", 12_000_000, new(2026, 1, 2));
        var t = await ActiveAsync(h, s, new AssetInput("CC01", "Bảo hiểm", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 12, new(2026, 1, 1), [new(line, 12_000_000)]));
        ExpenseSplitInput[] Ratio(decimal x, decimal y) => [new(h.Acc["DEP_EXP"], "Xưởng", x), new(h.Acc["DEP_EXP"], "Văn phòng", y)];
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, t.Id, Ratio(60, 40));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, t.Id, Ratio(20, 80), new DateOnly(2026, 7, 1));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, t.Id, Ratio(50, 50), new DateOnly(2026, 4, 1));
        await RunMonthsAsync(h, s, 1, 7);
        async Task<decimal> Of(int month) => (await s.Assets.ExpenseAllocationAsync(h.Auditor, new(2026, month, 1), new(2026, month, DateTime.DaysInMonth(2026, month)))).Single(r => r.Label == "Xưởng").Amount;
        Assert.Equal((600_000m, 500_000m, 500_000m, 200_000m), (await Of(3), await Of(4), await Of(6), await Of(7)));
    }

    /// <summary>KH-C: hai bộ phận cùng tỷ lệ, phần lẻ 1 đồng luôn về cùng một bộ phận dù lưu lại bao nhiêu lần và nhập theo thứ tự nào.</summary>
    [Fact]
    public async Task KhC_EqualRatios_RoundingGoesToTheSameDepartment_AfterSavingAgain()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        await ExpenseAccountsAsync(h, s, "EXP_A", "EXP_B");
        var line = await BuyAsync(h, s, "PREPAID", 1_001, new(2026, 1, 2));
        var t = await ActiveAsync(h, s, new AssetInput("CC01", "Bảo hiểm", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 1, new(2026, 1, 1), [new(line, 1_001)]));
        ExpenseSplitInput a = new(h.Acc["EXP_A"], "Xưởng", 50), b = new(h.Acc["EXP_B"], "Văn phòng", 50);
        var jan = await PeriodAsync(h, s, 1);
        foreach (var order in new[] { new[] { a, b }, new[] { b, a }, new[] { a, b }, new[] { b, a } })
        {
            await s.Assets.SetExpenseSplitsAsync(h.Preparer, t.Id, order);
            var parts = (await s.Assets.PreviewRunAsync(h.Auditor, jan)).Rows.Single().Parts.ToDictionary(p => p.AccountId, p => p.Amount);
            Assert.Equal((500m, 501m), (parts[h.Acc["EXP_A"]], parts[h.Acc["EXP_B"]]));
        }
    }

    /// <summary>KH-D: báo cáo theo ngày ghi sổ. Khoản 10 triệu ghi 31/03 chỉ nằm ở nửa sau tháng.</summary>
    [Fact]
    public async Task KhD_HalfMonthReports_NeverCountTheSameAmountTwice()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var line = await BuyAsync(h, s, "PREPAID", 120_000_000, new(2026, 3, 1));
        await ActiveAsync(h, s, new AssetInput("CC01", "Bảo hiểm", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 12, new(2026, 3, 1), [new(line, 120_000_000)]));
        await RunMonthsAsync(h, s, 3, 3);
        async Task<decimal> Of(int from, int to) => (await s.Assets.ExpenseAllocationAsync(h.Auditor, new(2026, 3, from), new(2026, 3, to))).Sum(r => r.Amount);
        Assert.Equal((0m, 10_000_000m, 10_000_000m), (await Of(1, 15), await Of(16, 31), await Of(1, 31)));
    }

    /// <summary>KH-B (chị chốt 25/12/2026): thẻ ghi theo quý chia chi phí theo tỷ lệ của từng tháng. Đều 1 triệu một tháng: tháng 1, 2 ở A, tháng 3 ở B thì A 2 triệu, B 1 triệu.
    /// Phân bổ theo ngày thì theo số ngày từng tháng (100 nghìn một ngày). Ghi giảm giữa quý cũng chia như vậy.</summary>
    [Fact]
    public async Task KhB_QuarterlyCard_SharesEachMonthByTheRatesOfThatMonth()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        await ExpenseAccountsAsync(h, s, "EXP_A", "EXP_B", "EXP_U", "EXP_V");
        var l1 = await BuyAsync(h, s, "PREPAID", 12_000_000, new(2026, 1, 2));
        var l2 = await BuyAsync(h, s, "FA", 36_500_000, new(2026, 1, 2));
        var t = await ActiveAsync(h, s, new AssetInput("Q004", "Ghi theo quý", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["EXP_A"], ProrationPolicy.FullMonth, 0, 12, new(2026, 1, 1), [new(l1, 12_000_000)], Frequency: AllocationFrequency.Quarterly));
        var u = await ActiveAsync(h, s, FixedAsset(h, "TG004", l2, 36_500_000, new(2026, 1, 1), 12) with { ExpenseAccountId = h.Acc["EXP_U"], Method = DepreciationMethod.TimeBased, ScheduleEndDate = new(2026, 12, 31), Frequency = AllocationFrequency.Quarterly });
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, t.Id, [new(h.Acc["EXP_B"], null, 100)], new(2026, 3, 1));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, u.Id, [new(h.Acc["EXP_V"], null, 100)], new(2026, 3, 1));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, t.Id, [new(h.Acc["EXP_A"], null, 50), new(h.Acc["EXP_B"], null, 50)], new(2026, 5, 1));
        await RunMonthsAsync(h, s, 1, 3);
        async Task<Dictionary<string, decimal>> Of(DateOnly from, DateOnly to) => (await s.Assets.ExpenseAllocationAsync(h.Auditor, from, to)).ToDictionary(r => r.AccountCode, r => r.Amount);
        Assert.Equal(new Dictionary<string, decimal> { ["EXP_A"] = 2_000_000, ["EXP_B"] = 1_000_000, ["EXP_U"] = 5_900_000, ["EXP_V"] = 3_100_000 }, await Of(new(2026, 1, 1), new(2026, 3, 31)));

        await RunMonthsAsync(h, s, 4, 5);
        await s.Assets.DisposeAsync(h.Approver, t.Id, new(2026, 6, 20), h.Acc["LOSS"], "Chấm dứt");   // tháng 4: B 1 triệu; tháng 5: A, B mỗi bên nửa triệu
        Assert.Equal(new Dictionary<string, decimal> { ["EXP_A"] = 500_000, ["EXP_B"] = 1_500_000 }, await Of(new(2026, 4, 1), new(2026, 6, 30)));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>KH-D, KH-E: khấu hao ghi nốt lúc ghi giảm mang ngày ghi giảm, dù phần đó tính đến cuối tháng trước.</summary>
    [Fact]
    public async Task KhD_FinalDepreciationOnDisposal_BelongsToTheDisposalDate()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var line = await BuyAsync(h, s, "PREPAID", 12_000_000, new(2026, 1, 2));
        var t = await ActiveAsync(h, s, new AssetInput("Q003", "Ghi theo quý", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 12, new(2026, 1, 1), [new(line, 12_000_000)], Frequency: AllocationFrequency.Quarterly));
        await RunMonthsAsync(h, s, 1, 4);
        await s.Assets.DisposeAsync(h.Approver, t.Id, new(2026, 5, 20), h.Acc["LOSS"], "Chấm dứt");
        async Task<decimal> Expense(DateOnly from, DateOnly to) => (await s.Assets.ExpenseAllocationAsync(h.Auditor, from, to)).Sum(r => r.Amount);
        Assert.Equal((0m, 1_000_000m), (await Expense(new(2026, 4, 1), new(2026, 5, 19)), await Expense(new(2026, 5, 20), new(2026, 5, 20))));
        Assert.Equal((3_000_000m, 4_000_000m), ((await s.Assets.RegisterAsync(h.Auditor, new(2026, 4, 30))).Single().Accumulated, (await s.Assets.RegisterAsync(h.Auditor, new(2026, 5, 31))).Single().Accumulated));
    }

    /// <summary>KH-C: xem trước nêu bộ bị thay và bộ được giữ; chọn ghi đè thì xóa các bộ sau và nhật ký còn bản cũ.</summary>
    [Fact]
    public async Task KhC_PlanListsWhatIsReplaced_AndOverwritingTheFutureIsExplicitAndLogged()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var line = await BuyAsync(h, s, "PREPAID", 12_000_000, new(2026, 1, 2));
        var t = await ActiveAsync(h, s, new AssetInput("CC01", "Bảo hiểm", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 12, new(2026, 1, 1), [new(line, 12_000_000)]));
        ExpenseSplitInput[] One(string label) => [new(h.Acc["DEP_EXP"], label, 100)];
        var (apr, jul) = (new DateOnly(2026, 4, 1), new DateOnly(2026, 7, 1));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, t.Id, One("Xưởng"));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, t.Id, One("Kho"), jul);

        var keep = await s.Assets.ExpenseSplitPlanAsync(h.Preparer, t.Id, apr);
        Assert.Equal((apr, new DateOnly(2026, 6, 30), 0, "Kho"), (keep.From, keep.Until!.Value, keep.Replaced.Count, keep.Kept.Single().Label));
        var over = await s.Assets.ExpenseSplitPlanAsync(h.Preparer, t.Id, apr, replaceLater: true);
        Assert.Equal((null, "Kho", 0), (over.Until, over.Replaced.Single().Label, over.Kept.Count));

        var after = await s.Assets.SetExpenseSplitsAsync(h.Preparer, t.Id, One("Văn phòng"), apr, replaceLater: true);
        Assert.Equal(["Văn phòng", "Xưởng"], after.Select(x => x.Label!));
        var log = await s.Db.AuditLogs.Where(a => a.Action == "asset.expense_split").OrderByDescending(a => a.Seq).Select(a => a.DataJson!).FirstAsync();
        Assert.Contains("\"replaced\":[{\"EffectiveFrom\":\"2026-07-01\"", log);
    }

    /// <summary>KH-E: sổ tại 31/03 không có tài sản ghi tăng tháng 4, vẫn có tài sản ghi giảm tháng 5, và khớp sổ cái ở mọi ngày.</summary>
    [Fact]
    public async Task KhE_BookAtADate_ShowsWhatWasOnTheBooksThatDay()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var l1 = await BuyAsync(h, s, "FA", 60_000_000, new(2026, 1, 2));
        var sold = await ActiveAsync(h, s, FixedAsset(h, "TS1", l1, 60_000_000, new(2026, 1, 1)));
        await RunMonthsAsync(h, s, 1, 3);
        var l2 = await BuyAsync(h, s, "FA", 24_000_000, new(2026, 4, 5));
        await ActiveAsync(h, s, FixedAsset(h, "TS2", l2, 24_000_000, new(2026, 4, 5), 24));
        await RunMonthsAsync(h, s, 4, 4);
        await s.Assets.DisposeAsync(h.Approver, sold.Id, new(2026, 5, 10), h.Acc["LOSS"], "Bán");

        var march = Assert.Single(await s.Assets.BookAsync(h.Auditor, new(2026, 3, 31)));
        Assert.Equal(("TS1", AssetStatus.Active, 60_000_000m, 3_000_000m, 57_000_000m), (march.Code, march.Status, march.OriginalCost, march.Accumulated, march.NetBookValue));
        Assert.Null(march.DisposalDate);
        Assert.Equal(["TS1", "TS2"], (await s.Assets.BookAsync(h.Auditor, new(2026, 5, 9))).Select(r => r.Code));
        Assert.Equal(["TS2"], (await s.Assets.BookAsync(h.Auditor, new(2026, 5, 10))).Select(r => r.Code));
        Assert.Equal(2, (await s.Assets.RegisterAsync(h.Auditor, new(2026, 3, 31))).Count);      // danh mục thẻ hiện hành vẫn đủ
        foreach (var day in new[] { new DateOnly(2026, 1, 1), new(2026, 3, 31), new(2026, 4, 30), new(2026, 5, 9), new(2026, 5, 31) })
        {
            var book = await s.Assets.BookAsync(h.Auditor, day);
            Assert.Equal((await BalanceAsync(s, h.Acc["FA"], day), -await BalanceAsync(s, h.Acc["FA_ACC"], day)), (book.Sum(r => r.OriginalCost), book.Sum(r => r.Accumulated)));
            Assert.All(await s.Assets.ReconcileAsync(h.Auditor, day), r => Assert.Equal(0m, r.Difference));
        }
    }

    /// <summary>KH-F: 10 triệu mỗi tháng chia 60/30/10; sản lượng 120 rồi 80 trên 1.000; trả trước 1.000 đồng ba kỳ theo lũy kế làm tròn; tài sản ghi giảm đúng ngày đầu tháng.</summary>
    [Fact]
    public async Task KhF_CrossChecks()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        await ExpenseAccountsAsync(h, s, "EXP_A", "EXP_B", "EXP_C", "EXP_U", "EXP_T");
        var l1 = await BuyAsync(h, s, "FA", 120_000_000, new(2026, 1, 2));
        var straight = await ActiveAsync(h, s, FixedAsset(h, "TS1", l1, 120_000_000, new(2026, 1, 1), 12));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, straight.Id, [new(h.Acc["EXP_A"], "Sản xuất", 60), new(h.Acc["EXP_B"], "Bán hàng", 30), new(h.Acc["EXP_C"], "Quản lý", 10)]);
        var l2 = await BuyAsync(h, s, "FA", 100_000_000, new(2026, 1, 2));
        var units = await ActiveAsync(h, s, FixedAsset(h, "TS2", l2, 100_000_000, new(2026, 1, 1), 60) with { ExpenseAccountId = h.Acc["EXP_U"], Method = DepreciationMethod.UnitsOfProduction, TotalUnits = 1_000 });
        var l3 = await BuyAsync(h, s, "PREPAID", 1_000, new(2026, 1, 2));
        await ActiveAsync(h, s, new AssetInput("TT1", "Trả trước", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["EXP_T"], ProrationPolicy.FullMonth, 0, 3, new(2026, 1, 1), [new(l3, 1_000)]));

        decimal[] tools = [333, 334, 333], output = [120, 80, 0], unitCost = [12_000_000, 8_000_000, 0];
        for (var m = 1; m <= 3; m++)
        {
            await s.Assets.RecordUsageAsync(h.Preparer, units.Id, await PeriodAsync(h, s, m), output[m - 1]);
            await RunMonthsAsync(h, s, m, m);
            Assert.Equal((6_000_000m * m, 3_000_000m * m, 1_000_000m * m), (await BalanceAsync(s, h.Acc["EXP_A"]), await BalanceAsync(s, h.Acc["EXP_B"]), await BalanceAsync(s, h.Acc["EXP_C"])));
            Assert.Equal((tools.Take(m).Sum(), unitCost.Take(m).Sum()), (await BalanceAsync(s, h.Acc["EXP_T"]), await BalanceAsync(s, h.Acc["EXP_U"])));
            Assert.Equal(-10_000_000m * m - unitCost.Take(m).Sum(), await BalanceAsync(s, h.Acc["FA_ACC"]));
        }
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["PREPAID"]));

        await s.Assets.DisposeAsync(h.Approver, straight.Id, new(2026, 4, 1), h.Acc["LOSS"], "Ghi giảm đúng ngày đầu tháng");
        Assert.Equal((18_000_000m, 90_000_000m), (await BalanceAsync(s, h.Acc["EXP_A"]), await BalanceAsync(s, h.Acc["LOSS"])));      // tháng 4 không tính thêm
        Assert.All(await s.Assets.ReconcileAsync(h.Auditor, new(2026, 4, 30)), r => Assert.Equal(0m, r.Difference));
    }
}
