using Hak.Application.Trade;
using Hak.Application.Production;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Anh duyệt 30/12/2026 (thay quyết định 15/10/2026 cho phần đã xuất vào sản xuất, sửa chữa): chênh giá hóa đơn mua của vật tư đã xuất ghi theo nơi nhận hàng.
/// Lệnh còn chạy vào dở dang của lệnh, hàng đã bán vào giá vốn; lệnh đã hoàn thành thì không đảo hóa đơn được nữa.
/// </summary>
public partial class TradeTests
{
    /// <summary>
    /// 100 kg phụ gia nhập tạm 1.000.000; 40 kg xuất cho lệnh sản xuất đang chạy, 20 kg xuất bán. Hóa đơn 11.000/kg chênh 100.000:
    /// 40.000 vào tồn kho, 40.000 vào dở dang của lệnh (thẻ giá thành cộng đúng số đó), 20.000 vào giá vốn.
    /// </summary>
    [Fact]
    public async Task PriceDifference_OfMaterialIssuedToARunningOrder_GoesIntoTheOrder_AndBlocksReversalOnceTheOrderIsDone()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Chi phí SX dở dang (thử)")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "SP", "Keo trộn", "kg", "INV")).Id;
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var obj = await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-KEO", "Trộn keo", product, h.Acc["WIP"], 12_000));
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(fx.Add, 1)], null);

        var receipt = await PostedReceiptAsync(fx, 100, 1_000_000, D(3, 1), fx.Add);
        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj.Id, fx.Wh, 40, D(3, 2)));
        await orders.ReleaseAsync(h.Approver, order.Id);
        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 2));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        await PostedIssueAsync(fx, 20, D(3, 2), fx.Add);
        Assert.Equal(400_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);

        var inv = await fx.Inv.CreateAsync(h.Preparer, Purchase(fx, "930", new InvoiceLineInput(11_000, receipt.Id, 1)));
        var warn = Assert.Single(await fx.Inv.PriceDifferencesAsync(h.Approver, inv.Id));
        Assert.Equal((40_000m, 60_000m), (warn.InventoryPart, warn.CogsPart));
        Assert.Equal([("COGS", 20_000m), ("WIP", 40_000m)], warn.IssuedTo!.Select(x => (x.AccountCode, x.Amount)));
        await fx.Inv.PostAsync(h.Approver, inv.Id, acknowledgePriceDifferences: true);

        Assert.Equal((440_000m, 220_000m), (await fx.Bal("WIP"), await fx.Bal("COGS")));
        Assert.Equal(440_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        var rows = await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == inv.Id).ToListAsync();
        Assert.Equal(40_000m, rows.Where(a => a.AccountId == h.Acc["WIP"]).Sum(a => a.Amount));
        Assert.Equal(20_000m, rows.Where(a => a.AccountId == h.Acc["COGS"]).Sum(a => a.Amount));

        // Lệnh hoàn thành mang theo 440.000; đảo hóa đơn lúc này sẽ ghi Có dở dang của lệnh đã chốt nên bị chặn, nêu số lệnh.
        var done = await orders.CompleteAsync(h.Approver, order.Id, 40, D(3, 10));
        Assert.Equal(440_000m, done.TotalCost);
        var blocked = await Assert.ThrowsAsync<DomainException>(() => fx.Inv.ReverseAsync(h.Approver, inv.Id, D(3, 12), "Sai giá"));
        Assert.Equal(ErrorCodes.InvalidStateTransition, blocked.Code);
        Assert.Contains(order.Number, blocked.Message);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>Lệnh còn chạy thì đảo được: dở dang và thẻ giá thành về lại như trước hóa đơn.</summary>
    [Fact]
    public async Task ReversingThePriceDifference_WhileTheOrderRuns_TakesItBackOutOfTheOrder()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Chi phí SX dở dang (thử)")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "SP", "Keo trộn", "kg", "INV")).Id;
        var obj = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-KEO", "Trộn keo", product, h.Acc["WIP"], 12_000));
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(fx.Add, 1)], null);
        var receipt = await PostedReceiptAsync(fx, 100, 1_000_000, D(3, 1), fx.Add);
        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj.Id, fx.Wh, 100, D(3, 2)));
        await orders.ReleaseAsync(h.Approver, order.Id);
        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 2));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);

        var inv = await fx.Inv.CreateAsync(h.Preparer, Purchase(fx, "931", new InvoiceLineInput(11_000, receipt.Id, 1)));
        await fx.Inv.PostAsync(h.Approver, inv.Id, acknowledgePriceDifferences: true);
        Assert.Equal((1_100_000m, 0m), (await fx.Bal("WIP"), await fx.Bal("COGS")));
        await fx.Inv.ReverseAsync(h.Approver, inv.Id, D(3, 5), "Sai giá");
        Assert.Equal((1_000_000m, 0m), (await fx.Bal("WIP"), await fx.Bal("COGS")));
        Assert.Equal(1_000_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// Chiết khấu thương mại mua 2% ghi bằng chứng từ: 40 kg đã xuất cho lệnh sản xuất đang chạy nên phần 40.000 ghi giảm dở dang của lệnh, không vào tài khoản chiết khấu.
    /// Lệnh hoàn thành rồi thì không đảo chứng từ chiết khấu được.
    /// </summary>
    [Fact]
    public async Task PurchaseRebateVoucher_OfMaterialInARunningOrder_LowersTheOrderCost()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Chi phí SX dở dang (thử)")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "SP", "Keo trộn", "kg", "INV")).Id;
        var obj = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-KEO", "Trộn keo", product, h.Acc["WIP"], 60_000));
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(fx.Add, 1)], null);
        await PostedPurchaseOfAdditiveAsync(fx);                                   // 100 kg × 50.000
        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj.Id, fx.Wh, 40, D(3, 5)));
        await orders.ReleaseAsync(h.Approver, order.Id);
        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 5));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        var service = await RebateService27Async(fx, true);
        var a = await service.CreateAsync(h.Approver, new AgreementInput(InvoiceKind.Purchase, h.Partner["NCC01"], "CK-SX", "CKTM mua", D(3, 1), D(3, 31), [new(0, 2)]));

        var run = await service.SettleByVoucherAsync(h.Preparer, a.Id, a.RowVersion, D(4, 1));
        await PostVoucherAsync(fx, run.VoucherId!.Value);
        Assert.Equal((2_940_000m, 1_960_000m, 0m), (await fx.Bal("INV"), await fx.Bal("WIP"), await fx.Bal("PURDISC")));
        Assert.Equal(1_960_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        Assert.Equal(0m, Assert.Single(await s.Stock.ReconcileAsync(h.Auditor, D(12, 31))).Difference);

        await orders.CompleteAsync(h.Approver, order.Id, 40, D(4, 2));
        await Assert.ThrowsAsync<DomainException>(() => s.Engine.ReverseAsync(h.Approver, run.VoucherId!.Value, D(4, 3), "Nhà cung cấp hủy chiết khấu"));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
