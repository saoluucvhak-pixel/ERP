using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Số liệu cho sổ tài sản cố định (S21), sổ theo dõi tại nơi sử dụng (S22), thẻ tài sản cố định (S23) theo Phụ lục III Thông tư 99/2025.</summary>
public partial class AssetTests
{
    private static AssetInput Tool(TestHost h, string code, Guid line, decimal amount, DateOnly start, AllocationInfo? info)
        => new(code, $"Dụng cụ {code}", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 12, start, [new AssetCostSourceInput(line, amount)], Allocation: info);

    [Fact]
    public async Task FixedAssetBook_ListsTheYear_WithYearlyRate_AndTheDisposal()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var books = new AssetBookService(s.Db);
        var a = await ActiveAsync(h, s, FixedAsset(h, "TS01", await BuyAsync(h, s, "FA", 120_000_000, new(2026, 1, 10)), 120_000_000, new(2026, 1, 15)));
        var b = await ActiveAsync(h, s, FixedAsset(h, "TS02", await BuyAsync(h, s, "FA", 60_000_000, new(2026, 1, 12)), 60_000_000, new(2026, 1, 15), 36));
        await s.Assets.SetProfileAsync(h.Preparer, a.Id, new AssetProfile("Công suất 5 tấn/giờ", "Nhật Bản", 2025));
        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));
        await s.Assets.DisposeAsync(h.Approver, b.Id, new(2026, 2, 20), h.Acc["LOSS"], "Nhượng bán");

        var before = await books.FixedAssetsAsync(h.Auditor, new(2026, 1, 31));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), new DateOnly(2026, 12, 31)), (before.From, before.To, before.YearEnd));
        Assert.All(before.Rows, r => Assert.Null(r.DisposalDate));   // việc ghi giảm sau ngày xem chưa xảy ra

        var rows = (await books.FixedAssetsAsync(h.Auditor, new(2026, 2, 28))).Rows;
        Assert.Equal(["TS01", "TS02"], rows.Select(r => r.Code));
        Assert.Equal(("FA", "Công suất 5 tấn/giờ", "Nhật Bản", new DateOnly(2026, 1, 10), 120_000_000m), (rows[0].AccountCode, rows[0].Specs, rows[0].Origin, rows[0].DocumentDate, rows[0].Cost));
        Assert.False(string.IsNullOrEmpty(rows[0].DocumentNumber));
        Assert.Equal((20m, 24_000_000m, (decimal?)null), (rows[0].YearlyRate, rows[0].YearlyAmount, rows[0].AccumulatedAtDisposal));
        Assert.Equal((33.33m, 20_000_000m), (rows[1].YearlyRate, rows[1].YearlyAmount));
        Assert.Equal((new DateOnly(2026, 2, 20), "Nhượng bán", (decimal?)1_666_667m), (rows[1].DisposalDate, rows[1].DisposalReason, rows[1].AccumulatedAtDisposal));
        Assert.False(string.IsNullOrEmpty(rows[1].DisposalNumber));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => books.FixedAssetsAsync(h.Preparer with { Permissions = new HashSet<string>() }, new(2026, 2, 28))));
    }

    [Fact]
    public async Task FixedAssetBook_NextYear_LeavesOutWhatWasDisposedBefore_AndUsesBookedChargeWhenTheRateVaries()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        await s.Setup.CreateFiscalYearAsync(h.Admin, "2027", new(2027, 1, 1), new(2027, 12, 31));
        var books = new AssetBookService(s.Db);
        var gone = await ActiveAsync(h, s, FixedAsset(h, "TS01", await BuyAsync(h, s, "FA", 60_000_000, new(2026, 1, 10)), 60_000_000, new(2026, 1, 15)));
        await ActiveAsync(h, s, FixedAsset(h, "TS02", await BuyAsync(h, s, "FA", 48_000_000, new(2026, 1, 12)), 48_000_000, new(2026, 1, 15), 48) with { Method = DepreciationMethod.DecliningBalance });
        await s.Assets.DisposeAsync(h.Approver, gone.Id, new(2026, 1, 20), h.Acc["LOSS"], "Thanh lý");
        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));
        var now = (await books.FixedAssetsAsync(h.Auditor, new(2026, 12, 31))).Rows.Single(r => r.Code == "TS02");
        Assert.Equal(((decimal?)null, (decimal?)1_500_000m), (now.YearlyRate, now.YearlyAmount));   // 48 triệu × 37,5% ÷ 12: số đã ghi trong năm
        Assert.Equal(["TS02"], (await books.FixedAssetsAsync(h.Auditor, new(2027, 1, 31))).Rows.Select(r => r.Code));
    }

    [Fact]
    public async Task LocationBook_FollowsHandovers_AndNamesTheReason()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var books = new AssetBookService(s.Db);
        var cycle = new AssetCycleService(s.Db, s.Audit, h.Clock);
        var fa = await ActiveAsync(h, s, FixedAsset(h, "TS01", await BuyAsync(h, s, "FA", 120_000_000, new(2026, 1, 10)), 120_000_000, new(2026, 1, 15)));
        var tool = await ActiveAsync(h, s, Tool(h, "CC01", await BuyAsync(h, s, "PREPAID", 6_000_000, new(2026, 1, 10)), 6_000_000, new(2026, 1, 15), new AllocationInfo(AllocationKind.Tool, 4, "bộ")));
        var idle = await ActiveAsync(h, s, Tool(h, "CC02", await BuyAsync(h, s, "PREPAID", 1_000_000, new(2026, 1, 10)), 1_000_000, new(2026, 1, 15), null));
        await ActiveAsync(h, s, Tool(h, "TT01", await BuyAsync(h, s, "PREPAID", 9_000_000, new(2026, 1, 10)), 9_000_000, new(2026, 1, 15), new AllocationInfo(AllocationKind.Prepaid)));   // chi phí trả trước không phải dụng cụ
        await cycle.AssignAsync(h.Preparer, fa.Id, "Xưởng 1", "A", null, new(2026, 1, 16), null, "BG01");
        await cycle.AssignAsync(h.Preparer, fa.Id, "Xưởng 1", "B", null, new(2026, 1, 20), null);          // đổi người giữ, vẫn ở xưởng 1
        await cycle.AssignAsync(h.Preparer, fa.Id, "Xưởng 2", null, null, new(2026, 3, 1), null, "BG02");
        await cycle.AssignAsync(h.Preparer, tool.Id, "Xưởng 1", null, null, new(2026, 1, 16), "Kèm máy nghiền");
        await s.Assets.DisposeAsync(h.Approver, tool.Id, new(2026, 1, 25), h.Acc["LOSS"], "Hỏng, báo hủy");

        var book = await books.LocationsAsync(h.Auditor, new(2026, 3, 31));
        Assert.Equal(1, book.Unassigned);   // CC02
        var one = book.Rows.Where(r => r.Department == "Xưởng 1").ToList();
        Assert.Equal(["TS01", "CC01"], one.OrderBy(r => r.Kind).Select(r => r.Code));
        var moved = one.Single(r => r.Code == "TS01");
        Assert.Equal(("BG01", new DateOnly(2026, 1, 16), (decimal?)1m, (decimal?)120_000_000m, 120_000_000m), (moved.InNumber, moved.InDate, moved.Quantity, moved.UnitPrice, moved.Amount));
        Assert.Equal(("BG02", (DateOnly?)new DateOnly(2026, 3, 1), "Điều chuyển sang Xưởng 2"), (moved.OutNumber, moved.OutDate, moved.OutReason));
        var broken = one.Single(r => r.Code == "CC01");
        Assert.Equal(((string?)null, "bộ", (decimal?)4m, (decimal?)1_500_000m, "Kèm máy nghiền"), (broken.InNumber, broken.Unit, broken.Quantity, broken.UnitPrice, broken.Note));
        Assert.Equal(((DateOnly?)new DateOnly(2026, 1, 25), "Hỏng, báo hủy"), (broken.OutDate, broken.OutReason));
        Assert.False(string.IsNullOrEmpty(broken.OutNumber));
        Assert.Null(book.Rows.Single(r => r.Department == "Xưởng 2").OutDate);
        // Cuối tháng 2 chưa điều chuyển: xưởng 2 chưa có gì, xưởng 1 chưa ghi giảm.
        var feb = await books.LocationsAsync(h.Auditor, new(2026, 2, 28));
        Assert.DoesNotContain(feb.Rows, r => r.Department == "Xưởng 2");
        Assert.Null(feb.Rows.Single(r => r.Code == "TS01").OutDate);
        Assert.NotNull(idle);
    }

    [Fact]
    public async Task AssetCard_HasCostHistory_YearlyWear_Accessories_AndDisposal()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var books = new AssetBookService(s.Db);
        var cycle = new AssetCycleService(s.Db, s.Audit, h.Clock);
        var first = await BuyAsync(h, s, "FA", 50_000_000, new(2026, 1, 10));
        var second = await BuyAsync(h, s, "FA", 10_000_000, new(2026, 1, 12));
        var a = await ActiveAsync(h, s, FixedAsset(h, "TS01", first, 50_000_000, new(2026, 1, 15)) with { CostSources = [new(second, 10_000_000), new(first, 50_000_000)] });
        await s.Assets.SetProfileAsync(h.Preparer, a.Id, new AssetProfile("Kiểu MX-5", "Đức", 2024, "5 tấn/giờ", "BB-07", new(2026, 1, 14), Accessories: [new("Mô tơ dự phòng", "cái", 2, 3_000_000)]));
        await cycle.AssignAsync(h.Preparer, a.Id, "Xưởng 1", null, null, new(2026, 1, 16), null);
        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));
        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 2));

        var card = await books.CardAsync(h.Auditor, a.Id, new(2026, 2, 28));
        Assert.Equal(("TS01", "Xưởng 1", "BB-07", "Đức", (int?)2024), (card.Code, card.Department, card.Profile.HandoverNo, card.Profile.Origin, card.Profile.MadeYear));
        Assert.Equal([(new DateOnly(2026, 1, 10), 50_000_000m), (new DateOnly(2026, 1, 12), 10_000_000m)], card.Costs.Select(c => (c.Date, c.Amount)));
        Assert.Equal([("2026", 2_000_000m, 2_000_000m)], card.Wear.Select(w => (w.Year, w.Amount, w.Cumulative)));
        Assert.Equal(("Mô tơ dự phòng", (decimal?)2m), (card.Profile.Accessories![0].Name, card.Profile.Accessories[0].Quantity));
        Assert.Null(card.DisposalDate);
        await s.Assets.DisposeAsync(h.Approver, a.Id, new(2026, 3, 5), h.Acc["LOSS"], "Thanh lý");
        Assert.Equal("Thanh lý", (await books.CardAsync(h.Auditor, a.Id, new(2026, 3, 31))).DisposalReason);
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => books.CardAsync(h.Auditor, Guid.NewGuid(), new(2026, 3, 31))));
    }

    [Fact]
    public async Task AssetCard_TakenOver_ShowsWearFromTheOldSystemOnItsOwnRow()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var line = await BuyAsync(h, s, "FA", 60_000_000, new(2026, 1, 1));
        var a = await ActiveAsync(h, s, FixedAsset(h, "TS01", line, 60_000_000, new(2024, 1, 1)) with { OpeningAccumulated = 24_000_000, RemainingLifeMonths = 36, ScheduleStartDate = new(2026, 1, 1) });
        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));
        var card = await new AssetBookService(s.Db).CardAsync(h.Auditor, a.Id, new(2026, 1, 31));
        Assert.Equal([("Đến 31/12/2025", 24_000_000m, 24_000_000m), ("2026", 1_000_000m, 25_000_000m)], card.Wear.Select(w => (w.Year, w.Amount, w.Cumulative)));
    }

    [Fact]
    public async Task AssetProfile_IsChecked_AndCanChangeWhileInUse()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var a = await ActiveAsync(h, s, FixedAsset(h, "TS01", await BuyAsync(h, s, "FA", 60_000_000, new(2026, 1, 10)), 60_000_000, new(2026, 1, 15)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.SetProfileAsync(h.Preparer, a.Id, new AssetProfile(MadeYear: 26))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.SetProfileAsync(h.Preparer, a.Id, new AssetProfile(SuspendReason: "Hỏng"))));        // có lý do mà không có ngày
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.SetProfileAsync(h.Preparer, a.Id, new AssetProfile(Accessories: [new(" ", null, 1, null)]))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.SetProfileAsync(h.Preparer, a.Id, new AssetProfile(Accessories: [new("Dao", null, -1, null)]))));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Assets.SetProfileAsync(h.Auditor, a.Id, new AssetProfile())));
        await s.Assets.SetProfileAsync(h.Preparer, a.Id, new AssetProfile(Origin: "  Ý "));
        Assert.Equal("Ý", (await new AssetBookService(s.Db).CardAsync(h.Auditor, a.Id, new(2026, 1, 31))).Profile.Origin);
    }
}
