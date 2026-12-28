using Hak.Application.Assets;
using Hak.Application.Management;
using Hak.Domain.Assets;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP-10 đợt E: dòng chia chi phí khấu hao, phân bổ mang trung tâm chi phí xuống bút toán (kỳ chạy và ghi giảm).</summary>
public partial class AssetTests
{
    [Fact]
    public async Task Erp10_ExpenseSplit_CarriesTheCostCenter_ToRunAndDisposalLines()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var centers = new CostCenterService(s.Db, s.Audit, h.Clock);
        var x1 = (await centers.SaveAsync(h.Admin, null, new("X1", "Xưởng 1"))).Id;
        var x2 = (await centers.SaveAsync(h.Admin, null, new("X2", "Xưởng 2"))).Id;
        foreach (var code in new[] { "EXP_A", "EXP_B" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, $"Chi phí bộ phận {code} (mã thử)")).Id;
        var line = await BuyAsync(h, s, "PREPAID", 12_000_000, new(2026, 1, 2));
        var asset = await ActiveAsync(h, s, new AssetInput("TN010", "Tiền thuê kho", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.Daily, 0, 12,
            new(2026, 1, 1), [new AssetCostSourceInput(line, 12_000_000)]));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, asset.Id, [new(h.Acc["EXP_A"], "Xưởng 1", 50, x1), new(h.Acc["EXP_B"], "Xưởng 2", 50, x2)]);
        Assert.Equal(["X1", "X2"], (await s.Assets.ExpenseSplitsAsync(h.Auditor, asset.Id)).OrderBy(v => v.CostCenterCode).Select(v => v.CostCenterCode));

        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));
        await s.Assets.DisposeAsync(h.Approver, asset.Id, new(2026, 2, 11), h.Acc["LOSS"], "Chấm dứt thuê");
        var debit = await s.Db.JournalLines.AsNoTracking().Where(l => (l.AccountId == h.Acc["EXP_A"] || l.AccountId == h.Acc["EXP_B"]) && l.Side == Side.Debit).ToListAsync();
        Assert.Equal(4, debit.Count);                                                    // tháng 1 và tháng ghi giảm, mỗi lần hai dòng
        Assert.All(debit, l => Assert.Equal(l.AccountId == h.Acc["EXP_A"] ? x1 : x2, l.CostCenterId));

        // Bộ phận ngừng dùng thì không chọn được cho dòng chia mới.
        var other = await ActiveAsync(h, s, new AssetInput("TN011", "Tiền thuê bãi", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.Daily, 0, 12,
            new(2026, 3, 1), [new AssetCostSourceInput(await BuyAsync(h, s, "PREPAID", 1_200_000, new(2026, 3, 1)), 1_200_000)]));
        var version = await s.Db.CostCenters.Where(c => c.Id == x2).Select(c => c.RowVersion).SingleAsync();
        await centers.SaveAsync(h.Admin, x2, new("X2", "Xưởng 2", null, false), version);
        await Assert.ThrowsAsync<Hak.Domain.Common.DomainException>(() => s.Assets.SetExpenseSplitsAsync(h.Preparer, other.Id, [new(h.Acc["EXP_B"], "Xưởng 2", 100, x2)]));
    }
}
