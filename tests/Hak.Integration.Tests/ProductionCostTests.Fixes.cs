using Hak.Application.Production;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Rà soát sản xuất 27/12/2026: định mức chụp lúc ban hành lệnh, cảnh báo dở dang cuối kỳ lệch với lệnh đang làm.</summary>
public partial class ProductionCostTests
{
    [Fact]
    public async Task EditingTheBom_DoesNotChangeAReleasedOrder_ButADraftOrderFollowsIt()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var (svc, order, _) = await RunningOrderAsync(fx, s);   // định mức 1 tấn + 10% hao hụt, 100 MT, đã xuất 110 tấn
        var draft = await svc.CreateAsync(h.Preparer, new ProductionOrderInput(fx.Chip, fx.Object, fx.Wh, 10, D(3, 5)));

        await svc.SaveBomAsync(h.Preparer, fx.Chip, [new(fx.Log, 1.2m, 0)], "Định mức mới từ 05/03");

        var need = Assert.Single(await svc.RequirementsAsync(h.Auditor, order.Id));
        Assert.Equal((110m, 110m, 0m), (need.Required, need.Issued, need.Remaining));
        var usage = Assert.Single((await svc.CostSheetAsync(h.Auditor, order.Id)).Materials);
        Assert.Equal((110m, 0m), (usage.StandardQuantity, usage.Variance));
        Assert.Equal(12m, Assert.Single(await svc.RequirementsAsync(h.Auditor, draft.Id)).Required);   // lệnh chưa ban hành theo định mức hiện hành

        // Ban hành thì chụp định mức lúc đó; sửa tiếp không đổi lệnh này nữa.
        await svc.ReleaseAsync(h.Approver, draft.Id);
        await svc.SaveBomAsync(h.Preparer, fx.Chip, [new(fx.Log, 2, 0)], null);
        Assert.Equal(12m, Assert.Single(await svc.RequirementsAsync(h.Auditor, draft.Id)).Required);
        Assert.Equal(2, await s.Db.ProductionOrderBomLines.CountAsync());
    }

    [Fact]
    public async Task ClosingWip_DifferentFromTheOpenOrders_IsFlagged()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        await RunningOrderAsync(fx, s);   // 66 triệu vật tư đã xuất, lệnh chưa hoàn thành
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);

        var flagged = await costing.PreviewAsync(h.Auditor, fx.Object, fx.March, 0);
        Assert.Contains(flagged.Warnings, w => w.Contains("1 lệnh đang làm dở") && w.Contains("66.000.000"));
        var matching = await costing.PreviewAsync(h.Auditor, fx.Object, fx.March, 66_000_000);
        Assert.DoesNotContain(matching.Warnings, w => w.Contains("lệnh đang làm dở"));
    }
}
