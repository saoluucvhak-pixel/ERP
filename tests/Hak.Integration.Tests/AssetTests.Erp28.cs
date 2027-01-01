using System.Reflection;
using Hak.Application.Assets;
using Hak.Application.Management;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP-28: thông tin thẻ theo thời điểm, đối chiếu theo thẻ và trung tâm chi phí, khấu hao tháng ghi giảm trong giá thành, hiệu lực bảo hiểm.</summary>
public partial class AssetTests
{
    private static AssetInput Deferred(TestHost h, string code, Guid line, decimal amount, AllocationKind? kind = AllocationKind.Tool, ProrationPolicy proration = ProrationPolicy.FullMonth)
        => new(code, $"Thẻ {code}", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], proration, 0, 12, new(2026, 1, 1), [new AssetCostSourceInput(line, amount)],
            Allocation: kind is { } k ? new AllocationInfo(k, k == AllocationKind.Tool ? 4 : null, k == AllocationKind.Tool ? "bộ" : null) : null);

    [Fact]
    public async Task Erp28_CardInfo_IsVersioned_AndBooksUseTheValueOfTheirDate()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var books = new AssetBookService(s.Db);
        var card = await ActiveAsync(h, s, Deferred(h, "CC01", await BuyAsync(h, s, "PREPAID", 6_000_000, new(2026, 1, 2)), 6_000_000));
        await new AssetCycleService(s.Db, s.Audit, h.Clock).AssignAsync(h.Preparer, card.Id, "Xưởng 1", null, null, new(2026, 1, 5), null);
        var eight = new AllocationInfo(AllocationKind.Tool, 8, "bộ");
        long Version() => s.Db.LongTermAssets.AsNoTracking().Single(a => a.Id == card.Id).RowVersion;

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Assets.SetAllocationInfoAsync(h.Preparer, card.Id, eight, new(new(2026, 2, 1), Reason: "Mua thêm", RowVersion: Version()))));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, eight, new(new(2026, 2, 1), RowVersion: Version()))));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, eight, new(new(2026, 2, 1), Reason: "Mua thêm"))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, eight, new(Reason: "Mua thêm", RowVersion: Version()))));

        var seen = Version();
        await s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, eight, new(new(2026, 2, 1), Reason: "Mua thêm", RowVersion: seen));
        // Người thứ hai còn cầm phiên bản cũ.
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, eight with { Quantity = 9 }, new(new(2026, 2, 1), Reason: "Sửa", RowVersion: seen))));
        await s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, new(AllocationKind.Prepaid), new(new(2026, 3, 1), Reason: "Phân loại lại", RowVersion: Version()));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, eight with { Quantity = 7 }, new(new(2026, 2, 15), Reason: "Lùi", RowVersion: Version()))));

        async Task<(decimal?, decimal?, bool)> S22(DateOnly at)
        {
            var row = (await books.LocationsAsync(h.Auditor, at)).Rows.SingleOrDefault(r => r.Code == "CC01");
            return (row?.Quantity, row?.UnitPrice, row is not null);
        }
        Assert.Equal((4m, 1_500_000m, true), await S22(new(2026, 1, 31)));
        Assert.Equal((8m, 750_000m, true), await S22(new(2026, 2, 28)));
        Assert.Equal((null, null, false), await S22(new(2026, 3, 31)));
        async Task<AssetRegisterRow> Book(DateOnly at) => (await s.Assets.BookAsync(h.Auditor, at)).Single(r => r.Code == "CC01");
        Assert.Equal((AllocationKind.Tool, 4m), ((await Book(new(2026, 1, 31))).Kind!.Value, (await Book(new(2026, 1, 31))).Quantity!.Value));
        Assert.Equal(AllocationKind.Prepaid, (await Book(new(2026, 3, 31))).Kind);

        var history = await s.Assets.AllocationHistoryAsync(h.Auditor, card.Id);
        Assert.Equal([3, 2, 1], history.Select(x => x.Sequence));
        Assert.Equal((null, 4m, true), (history[^1].EffectiveFrom, history[^1].Quantity!.Value, history[^1].IsBaseline));
        Assert.Empty(await s.Assets.InfoReviewAsync(h.Auditor));
    }

    [Fact]
    public async Task Erp28_CardInfo_RespectsLockedPeriods_Disposal_AndInsuranceLinks()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var card = await ActiveAsync(h, s, Deferred(h, "TT01", await BuyAsync(h, s, "PREPAID", 12_000_000, new(2026, 1, 2)), 12_000_000, AllocationKind.Prepaid));
        var care = new AssetComplianceService(s.Db, s.Audit, h.Clock);
        var covered = await ActiveAsync(h, s, FixedAsset(h, "XE01", await BuyAsync(h, s, "FA", 60_000_000, new(2026, 1, 2)), 60_000_000, new(2026, 1, 1)));
        await care.SavePolicyAsync(h.Admin with { Permissions = new HashSet<string> { "asset.manage" } }, null,
            new("BH-1", InsuranceKind.VehicleHull, new(2026, 1, 1), new(2026, 12, 31), 60_000_000, 12_000_000, [new(covered.Id)], InsurerName: "Bảo hiểm A", PrepaidAssetId: card.Id));
        long Version() => s.Db.LongTermAssets.AsNoTracking().Single(a => a.Id == card.Id).RowVersion;
        var tool = new AllocationInfo(AllocationKind.Tool, 1, "bộ");
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, tool, new(new(2026, 2, 1), Reason: "Đổi loại", RowVersion: Version()))));

        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));
        await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.PeriodNo == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, PeriodStatus.Locked));
        var info = new AllocationInfo(AllocationKind.Prepaid, ContractRef: "HĐ-09");
        Assert.Equal(ErrorCodes.PeriodLocked, await CodeOf(() => s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, info, new(Correction: true, Reason: "Nhập thiếu", RowVersion: Version()))));
        Assert.Equal(ErrorCodes.PeriodLocked, await CodeOf(() => s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, info, new(new(2026, 1, 15), Reason: "Nhập thiếu", RowVersion: Version()))));
        await s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, info, new(new(2026, 2, 1), Reason: "Nhập thiếu", RowVersion: Version()));

        await s.Assets.DisposeAsync(h.Approver, card.Id, new(2026, 2, 20), h.Acc["LOSS"], "Chấm dứt");
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.SetAllocationInfoAsync(h.Approver, card.Id, info with { ContractRef = "HĐ-10" }, new(new(2026, 3, 1), Reason: "Sau giảm", RowVersion: Version()))));
    }

    [Fact]
    public async Task Erp28_ExpenseAndReconcile_SeparateCardsKindsAndCostCenters()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var centers = new CostCenterService(s.Db, s.Audit, h.Clock);
        var x1 = (await centers.SaveAsync(h.Admin, null, new("X1", "Xưởng 1"))).Id;
        var x2 = (await centers.SaveAsync(h.Admin, null, new("X2", "Xưởng 2"))).Id;
        var tool = await ActiveAsync(h, s, Deferred(h, "CC01", await BuyAsync(h, s, "PREPAID", 12_000_000, new(2026, 1, 2)), 12_000_000));
        var prepaid = await ActiveAsync(h, s, Deferred(h, "TT01", await BuyAsync(h, s, "PREPAID", 12_000_000, new(2026, 1, 2)), 12_000_000, AllocationKind.Prepaid));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, tool.Id, [new(h.Acc["DEP_EXP"], null, 100, x1)]);
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, prepaid.Id, [new(h.Acc["DEP_EXP"], null, 100, x2)]);
        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));

        var rows = await s.Assets.ExpenseAllocationAsync(h.Auditor, new(2026, 1, 1), new(2026, 1, 31));
        Assert.Equal([("X1", 1_000_000m), ("X2", 1_000_000m)], rows.Select(r => (r.CostCenterCode!, r.Amount)));
        var detail = await s.Assets.ExpenseDetailAsync(h.Auditor, new(2026, 1, 1), new(2026, 1, 31));
        Assert.Equal([("CC01", "CCDC", "X1"), ("TT01", "Chi phí trả trước", "X2")], detail.Select(r => (r.AssetCode, r.Group, r.CostCenterCode!)));
        Assert.All(detail, r => Assert.False(string.IsNullOrEmpty(r.VoucherNumber)));

        // Bút toán tay vào 242 không gắn thẻ.
        await BuyAsync(h, s, "PREPAID", 500_000, new(2026, 1, 20));
        var line = Assert.Single(await s.Assets.ReconcileAsync(h.Auditor, new(2026, 1, 31)));
        Assert.Equal(("Giá trị chưa phân bổ", 22_000_000m, 22_500_000m, 500_000m), (line.Kind, line.RegisterBalance, line.LedgerBalance, line.Difference));
        Assert.Equal([("CCDC", 11_000_000m), ("Chi phí trả trước", 11_000_000m)], line.Parts!.Select(p => (p.Group, p.RegisterBalance)));
        var drill = await s.Assets.ReconcileDetailAsync(h.Auditor, h.Acc["PREPAID"], new(2026, 1, 31));
        Assert.Equal(["CC01", "TT01"], drill.Cards.Select(c => c.Code));
        Assert.Equal(500_000m, Assert.Single(drill.Unlinked).Amount);

        var bridge = await s.Assets.RollForwardAsync(h.Auditor, new(2026, 1, 1), new(2026, 1, 31));
        Assert.Equal([("CCDC", 0m, 12_000_000m, 0m, 1_000_000m, 11_000_000m, 0m), ("Chi phí trả trước", 0m, 12_000_000m, 0m, 1_000_000m, 11_000_000m, 0m)],
            bridge.Select(r => (r.Group, r.Opening, r.Increase, r.Decrease, r.Allocation, r.Closing, r.Gap)));

        // Cùng tài khoản, nhãn trống, khác trung tâm trên một thẻ là hai dòng hợp lệ.
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, tool.Id, [new(h.Acc["DEP_EXP"], null, 50, x1), new(h.Acc["DEP_EXP"], null, 50, x2)]);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.SetExpenseSplitsAsync(h.Preparer, tool.Id, [new(h.Acc["DEP_EXP"], null, 50, x1), new(h.Acc["DEP_EXP"], " ", 50, x1)])));
    }

    [Fact]
    public async Task Erp28_RollForward_FixedAsset_WithDisposal_HasNoGap_AndDisposalMonthReachesCosting()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var machine = await ActiveAsync(h, s, FixedAsset(h, "MAY01", await BuyAsync(h, s, "FA", 84_000_000, new(2026, 1, 2)), 84_000_000, new(2026, 1, 1), 42, ProrationPolicy.Daily));
        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));
        await s.Assets.DisposeAsync(h.Approver, machine.Id, new(2026, 2, 20), h.Acc["LOSS"], "Thanh lý");

        var february = await s.Assets.ExpenseAllocationAsync(h.Auditor, new(2026, 2, 1), new(2026, 2, 28));
        var charged = Assert.Single(february).Amount;
        Assert.True(charged > 0 && charged < 2_000_000m);
        var into = typeof(AssetService).GetMethod("DepreciationIntoAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var amount = await (Task<decimal>)into.Invoke(null, [s.Db, h.CompanyId, h.Acc["DEP_EXP"], new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)])!;
        Assert.Equal(charged, amount);          // không cộng giá trị còn lại khi thanh lý

        var bridge = await s.Assets.RollForwardAsync(h.Auditor, new(2026, 2, 1), new(2026, 2, 28));
        var cost = bridge.Single(r => r.AccountCode == "FA"); var wear = bridge.Single(r => r.AccountCode == "FA_ACC");
        Assert.Equal((84_000_000m, 0m, 84_000_000m, 0m, 0m), (cost.Opening, cost.Increase, cost.Decrease, cost.Closing, cost.Gap));
        Assert.Equal((-2_000_000m, -(2_000_000m + charged), charged, 0m, 0m), (wear.Opening, wear.Decrease, wear.Allocation, wear.Closing, wear.Gap));
    }

    [Fact]
    public async Task Erp28_Costing_TakesOnlyTheShareOnTheProductionAccount_AndForgetsReversedRuns()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var centers = new CostCenterService(s.Db, s.Audit, h.Clock);
        var x1 = (await centers.SaveAsync(h.Admin, null, new("X1", "Xưởng 1"))).Id;
        var x2 = (await centers.SaveAsync(h.Admin, null, new("X2", "Xưởng 2"))).Id;
        var card = await ActiveAsync(h, s, FixedAsset(h, "MAY80", await BuyAsync(h, s, "FA", 24_000_000, new(2026, 1, 2)), 24_000_000, new(2026, 1, 1), 12));
        // 80% vào tài khoản sản xuất (chia trung tâm 3/1), 20% vào tài khoản quản lý.
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, card.Id, [new(h.Acc["DEP_EXP"], null, 60, x1), new(h.Acc["DEP_EXP"], null, 20, x2), new(h.Acc["LOSS"], null, 20)]);
        var run = await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));

        var rows = await s.Assets.ExpenseAllocationAsync(h.Auditor, new(2026, 1, 1), new(2026, 1, 31));
        Assert.Equal([("DEP_EXP", "X1", 1_200_000m), ("DEP_EXP", "X2", 400_000m), ("LOSS", null, 400_000m)],
            rows.Select(r => (r.AccountCode, r.CostCenterCode, r.Amount)).OrderBy(r => r.AccountCode, StringComparer.Ordinal).ThenBy(r => r.CostCenterCode, StringComparer.Ordinal));
        var into = typeof(AssetService).GetMethod("DepreciationIntoAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        Task<decimal> Into() => (Task<decimal>)into.Invoke(null, [s.Db, h.CompanyId, h.Acc["DEP_EXP"], new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)])!;
        Assert.Equal(1_600_000m, await Into());
        await s.Assets.ReverseRunAsync(h.Approver, run.Id, "Chạy lại");
        Assert.Equal(0m, await Into());
    }

    [Fact]
    public async Task Erp28_RowsWithoutStoredCenter_AreResolvedFromTheJournal_OrShownUnknown()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var centers = new CostCenterService(s.Db, s.Audit, h.Clock);
        var x1 = (await centers.SaveAsync(h.Admin, null, new("X1", "Xưởng 1"))).Id;
        var x2 = (await centers.SaveAsync(h.Admin, null, new("X2", "Xưởng 2"))).Id;
        var one = await ActiveAsync(h, s, Deferred(h, "CC01", await BuyAsync(h, s, "PREPAID", 12_000_000, new(2026, 1, 2)), 12_000_000));
        var two = await ActiveAsync(h, s, Deferred(h, "CC02", await BuyAsync(h, s, "PREPAID", 24_000_000, new(2026, 1, 2)), 24_000_000));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, one.Id, [new(h.Acc["DEP_EXP"], null, 100, x1)]);
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, two.Id, [new(h.Acc["DEP_EXP"], null, 50, x1), new(h.Acc["DEP_EXP"], null, 50, x2)]);
        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));

        // Giả dữ liệu trước nâng cấp: bỏ cờ đã lưu trung tâm. Bảng chỉ-thêm nên phải tắt trigger trong CSDL thử.
        if (s.Db.Database.IsSqlite())
            foreach (var trigger in await s.Db.Database.SqlQueryRaw<string>("SELECT name AS \"Value\" FROM sqlite_master WHERE type = 'trigger' AND tbl_name = 'depreciation_entry_splits'").ToListAsync())
#pragma warning disable EF1002
                await s.Db.Database.ExecuteSqlRawAsync($"DROP TRIGGER {trigger}");
#pragma warning restore EF1002
        else await s.Db.Database.ExecuteSqlRawAsync("ALTER TABLE depreciation_entry_splits DISABLE TRIGGER USER");
        await s.Db.Database.ExecuteSqlRawAsync("UPDATE depreciation_entry_splits SET center_recorded = FALSE, cost_center_id = NULL, allocation_kind = NULL");

        var rows = await s.Assets.ExpenseDetailAsync(h.Auditor, new(2026, 1, 1), new(2026, 1, 31));
        Assert.Equal(("X1", true, "CCDC"), rows.Where(r => r.AssetCode == "CC01").Select(r => (r.CostCenterCode!, r.CenterKnown, r.Group)).Single());
        // Hai dòng cùng tài khoản, diễn giải và số tiền nhưng khác trung tâm: không đoán.
        Assert.All(rows.Where(r => r.AssetCode == "CC02"), r => Assert.Equal((null, false), (r.CostCenterCode, r.CenterKnown)));
    }

    [Fact]
    public async Task Erp28_Insurance_UsesTheStartDate_AndChainsAdjacentPolicies()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var care = new AssetComplianceService(s.Db, s.Audit, h.Clock);   // hôm nay 15/03/2026
        var who = h.Admin with { Permissions = new HashSet<string> { "asset.manage", "report.view" } };
        async Task<Guid> Card(string code) => (await ActiveAsync(h, s, FixedAsset(h, code, await BuyAsync(h, s, "FA", 60_000_000, new(2026, 1, 2)), 60_000_000, new(2026, 1, 1)))).Id;
        var future = await Card("F1"); var chained = await Card("N1"); var gap = await Card("G1");
        async Task Policy(string no, Guid asset, DateOnly from, DateOnly to, InsuranceKind kind = InsuranceKind.Property)
            => await care.SavePolicyAsync(who, null, new(no, kind, from, to, 60_000_000, 1_000_000, [new(asset)], InsurerName: "Bảo hiểm A"));
        await Policy("F-1", future, new(2026, 4, 10), new(2027, 4, 9));
        await Policy("N-1", chained, new(2025, 3, 21), new(2026, 3, 20));
        await Policy("N-2", chained, new(2026, 3, 21), new(2027, 3, 20));
        await Policy("G-1", gap, new(2025, 3, 21), new(2026, 3, 20));
        await Policy("G-2", gap, new(2026, 5, 1), new(2027, 4, 30));

        var rows = (await care.CareAsync(who)).ToDictionary(r => r.AssetId);
        Assert.Equal((DueState.NotStarted, "chưa đến hiệu lực, từ 10/04/2026"), (rows[future].Insurance, rows[future].InsuranceNote));
        Assert.Equal((DueState.Valid, new DateOnly(2027, 3, 20), (string?)null), (rows[chained].Insurance, rows[chained].InsuredUntil!.Value, rows[chained].InsuranceNote));
        Assert.Equal((DueState.Expiring, new DateOnly(2026, 3, 20), "không có hiệu lực từ 21/03/2026 đến 30/04/2026"), (rows[gap].Insurance, rows[gap].InsuredUntil!.Value, rows[gap].InsuranceNote));
        Assert.Equal(DueState.NotStarted, (await care.PoliciesAsync(who)).Single(p => p.PolicyNo == "F-1").State);

        var alerts = await care.AlertsAsync(who);
        Assert.Equal(["F-1", "G-1"], alerts.Select(a => a.Reference).Order(StringComparer.Ordinal));

        // Loại thứ hai đã quá hạn thì thẻ nêu loại đáng lo nhất.
        await Policy("N-C", chained, new(2025, 1, 1), new(2025, 12, 31), InsuranceKind.FireCompulsory);
        Assert.Equal(DueState.Expired, (await care.CareAsync(who, chained)).Single().Insurance);
    }

    [Theory]
    [InlineData("2026-03-15", DueState.Valid, null)]
    [InlineData("2026-12-20", DueState.Expiring, null)]
    [InlineData("2027-01-05", DueState.Expired, null)]
    public void Erp28_Coverage_OverlappingAndExpired(string today, DueState state, string? note)
    {
        var cover = Coverage.Of([(new(2026, 1, 1), new(2026, 8, 31)), (new(2026, 6, 1), new(2026, 12, 31))], DateOnly.Parse(today), 30)!;
        Assert.Equal((state, new DateOnly(2026, 12, 31), note), (cover.State, cover.Until, cover.Note));
    }
}
