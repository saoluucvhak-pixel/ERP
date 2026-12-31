using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Reconciliation;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// L8 (chị chốt 31/12/2026, "cách 1"; `docs/audit/2026-12-31-l8-dao-theo-noi-nhan.md`): đảo bảng phân bổ chi phí mua sau khi hàng đã nhận cước còn trong kho
/// rồi mới xuất. Phần cước đã theo vật tư xuất ghi Có đúng nơi nhận: lệnh đang chạy thì Có dở dang của lệnh (thẻ giá thành trừ theo), lệnh đã hoàn thành hoặc kỳ giá thành
/// đã chốt thì chặn đảo, hàng đã bán thì về giá vốn như quy tắc 21/10/2026.
/// </summary>
public partial class ProductionCostTests
{
    /// <summary>150 tấn gỗ 90 triệu, cước 15 triệu phân bổ khi cả 150 tấn còn trong kho (bình quân 700.000/tấn); sau đó lệnh 100 tấn dăm nhận 110 tấn gỗ (77 triệu).</summary>
    private static async Task<(ProductionOrderService Orders, ProductionOrder Order, LandedCost Landed, Guid Issue)> L8LandedThenIssuedAsync(Scope s, TestHost h, Fx fx)
    {
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, fx.Chip, [new(fx.Log, 1, 10)], null);
        var (receipt, freight) = await SupplierReceiptAndFreightAsync(s, h, fx, 15_000_000, D(3, 2));
        var landed = await LandAsync(s, h, D(3, 2), receipt, freight, 15_000_000);
        Assert.Equal(15_000_000m, Assert.Single(landed.Targets).InventoryPart);
        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(fx.Chip, fx.Object, fx.Wh, 100, D(3, 2)));
        await orders.ReleaseAsync(h.Approver, order.Id);
        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 3));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        Assert.Equal(77_000_000m, await BalanceAsync(s, h.Acc["WIP"]));
        Assert.Equal(77_000_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        Assert.Empty(await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == landed.Id).ToListAsync());
        return (orders, order, landed, issue.Id);
    }

    /// <summary>
    /// (a) Lệnh còn chạy: đảo bảng phân bổ ghi Có tồn kho 4 triệu (40 tấn còn lại) và Có dở dang của lệnh 11 triệu, không chạm giá vốn; đảo phiếu xuất sau đó bị chặn. Dòng <c>IssueCostAdjustments</c> −11 triệu
    /// vào đúng phiếu xuất của lệnh nên thẻ giá thành, phần trả lại được, cảnh báo dở dang và màn Đối chiếu sản xuất cùng về 66 triệu; hoàn thành lệnh thì giá thành 66 triệu, 154 về 0.
    /// </summary>
    [Fact]
    public async Task L8_ReversingLandedCost_OfGoodsLaterIssuedToARunningOrder_CreditsTheOrdersWip()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var (orders, order, landed, issue) = await L8LandedThenIssuedAsync(s, h, fx);

        await new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).ReverseAsync(h.Approver, landed.Id, D(3, 6), "Cước tính nhầm", landed.RowVersion);

        Assert.Equal((66_000_000m, 0m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["COGS"])));
        Assert.Equal(24_000_000m, await BalanceAsync(s, h.Acc["RAW"]));          // 40 tấn × 600.000
        var row = Assert.Single(await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == landed.Id).ToListAsync());
        Assert.Equal((-11_000_000m, h.Acc["WIP"], 110m), (row.Amount, row.AccountId!.Value, row.Quantity));
        var sheet = await orders.CostSheetAsync(h.Auditor, order.Id);
        Assert.Equal((66_000_000m, 66_000_000m), (sheet.MaterialCost, Assert.Single(sheet.Materials).Cost));
        Assert.Equal(66_000_000m, Assert.Single(await orders.ReturnableAsync(h.Auditor, order.Id)).Value);
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        Assert.DoesNotContain((await costing.PreviewAsync(h.Auditor, fx.Object, fx.March, 66_000_000)).Warnings, w => w.Contains("lệnh đang làm dở"));
        async Task<ReconcileItem> March() => await s.Reconciliation.ItemAsync(h.Auditor, "PRODUCTION", fx.March, null, null);
        var open = Assert.Single((await March()).Lines);
        Assert.Equal((ReconcileStatus.CarryOver, 66_000_000m), (open.Status, open.Difference));
        // Đảo phiếu xuất lúc này sẽ trả 110 tấn về kho theo giá xuất 77 triệu (có cả cước đã đảo) mà dở dang của lệnh chỉ còn 66 triệu: chặn, nêu bảng phân bổ đã đảo.
        var issueBlocked = await Assert.ThrowsAsync<DomainException>(() => s.Stock.ReverseDocumentAsync(h.Approver, issue, D(3, 7), "Xuất nhầm"));
        Assert.Contains($"{landed.Number} (đã đảo)", issueBlocked.Message);
        s.Db.ChangeTracker.Clear();

        var done = await orders.CompleteAsync(h.Approver, order.Id, 100, D(3, 10));
        Assert.Equal(66_000_000m, done.TotalCost);
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["WIP"]));
        var clean = await March();
        Assert.True(clean.Status == ReconcileStatus.Matched, string.Join(" | ", clean.Lines.Select(l => l.Note)));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>(b) Lệnh nhận vật tư đã hoàn thành (giá thành chốt 77 triệu, 154 về 0): đảo bảng phân bổ bị chặn, nêu số lệnh, bảo lập chứng từ điều chỉnh; không ghi gì.</summary>
    [Fact]
    public async Task L8_ReversingLandedCost_AfterTheReceivingOrderCompleted_IsBlocked()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var (orders, order, landed, _) = await L8LandedThenIssuedAsync(s, h, fx);
        var done = await orders.CompleteAsync(h.Approver, order.Id, 100, D(3, 10));
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);
        var (wip, cogs, raw) = (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["COGS"]), await BalanceAsync(s, h.Acc["RAW"]));

        var svc = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var blocked = await Assert.ThrowsAsync<DomainException>(() => svc.ReverseAsync(h.Approver, landed.Id, D(3, 12), "Cước tính nhầm", landed.RowVersion));
        Assert.Equal(ErrorCodes.InvalidStateTransition, blocked.Code);
        Assert.Contains(order.Number, blocked.Message);
        Assert.Contains("Lập chứng từ điều chỉnh", blocked.Message);
        Assert.DoesNotContain("Mở lại", blocked.Message);

        s.Db.ChangeTracker.Clear();
        Assert.Equal(LandedCostStatus.Posted, (await s.Db.LandedCosts.AsNoTracking().SingleAsync(x => x.Id == landed.Id)).Status);
        Assert.Equal((wip, cogs, raw), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["COGS"]), await BalanceAsync(s, h.Acc["RAW"])));
        Assert.Empty(await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == landed.Id).ToListAsync());
        Assert.Equal(77_000_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>Lệnh còn chạy nhưng kỳ giá thành tháng 3 của đối tượng đã chốt (phủ ngày xuất): đảo bảng phân bổ ở tháng 4 bị chặn, bảo hủy lần tính giá thành hoặc lập chứng từ điều chỉnh.</summary>
    [Fact]
    public async Task L8_ReversingLandedCost_WhenTheIssueIsInACostedPeriod_IsBlocked()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var (_, _, landed, _) = await L8LandedThenIssuedAsync(s, h, fx);
        await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).RunAsync(h.Approver, fx.Object, fx.March, 77_000_000, "Cả lệnh còn dở dang");

        var svc = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var blocked = await Assert.ThrowsAsync<DomainException>(() => svc.ReverseAsync(h.Approver, landed.Id, D(4, 2), "Cước tính nhầm", landed.RowVersion));
        Assert.Equal(ErrorCodes.InvalidStateTransition, blocked.Code);
        Assert.Contains("kỳ giá thành đã chốt", blocked.Message);
        s.Db.ChangeTracker.Clear();
        Assert.Equal(LandedCostStatus.Posted, (await s.Db.LandedCosts.AsNoTracking().SingleAsync(x => x.Id == landed.Id)).Status);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>(c) Hàng đã bán (xuất thẳng vào giá vốn): đảo bảng phân bổ chuyển 11 triệu từ tồn kho sang giá vốn như trước, không ghi dòng điều chỉnh sau xuất nào.</summary>
    [Fact]
    public async Task L8_ReversingLandedCost_OfGoodsLaterSold_StillGoesToCogs()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var (receipt, freight) = await SupplierReceiptAndFreightAsync(s, h, fx, 15_000_000, D(3, 2));
        var landed = await LandAsync(s, h, D(3, 2), receipt, freight, 15_000_000);
        await PostDocAsync(s, h, StockDocumentType.Issue, fx.Wh, fx.Log, 110, null, h.Acc["COGS"], D(3, 3));
        Assert.Equal(77_000_000m, await BalanceAsync(s, h.Acc["COGS"]));

        await new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).ReverseAsync(h.Approver, landed.Id, D(3, 6), "Cước tính nhầm", landed.RowVersion);

        Assert.Equal((66_000_000m, 24_000_000m, 0m), (await BalanceAsync(s, h.Acc["COGS"]), await BalanceAsync(s, h.Acc["RAW"]), await BalanceAsync(s, h.Acc["WIP"])));
        Assert.Empty(await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == landed.Id).ToListAsync());
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
