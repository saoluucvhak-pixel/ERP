using Hak.Application.Production;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Production;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// L8 (chị chốt 31/12/2026, "cách 1"; `docs/audit/2026-12-31-l8-dao-theo-noi-nhan.md`): đảo hóa đơn mua, chứng từ chiết khấu mua sau khi phần chênh giá đã vào giá trị hàng
/// còn trong kho rồi hàng mới xuất. Phần đã theo vật tư xuất cho lệnh đang chạy ghi vào dở dang của lệnh (thẻ giá thành theo), lệnh đã hoàn thành thì chặn, hàng đã bán về giá vốn như cũ.
/// </summary>
public partial class TradeTests
{
    /// <summary>100 kg phụ gia nhập tạm 1.000.000, hóa đơn 11.000/kg ghi sổ khi cả 100 kg còn trong kho (+100.000 vào tồn kho).</summary>
    private static async Task<CommercialInvoice> L8InvoicedInStockAsync(Fx fx, string no)
    {
        var receipt = await PostedReceiptAsync(fx, 100, 1_000_000, D(3, 1), fx.Add);
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, no, new InvoiceLineInput(11_000, receipt.Id, 1)));
        var warn = Assert.Single(await fx.Inv.PriceDifferencesAsync(fx.H.Approver, inv.Id));
        Assert.Equal((100_000m, 0m), (warn.InventoryPart, warn.CogsPart));
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, acknowledgePriceDifferences: true);
        Assert.Equal(1_100_000m, await fx.Bal("INV"));
        return inv;
    }

    /// <summary>Lệnh trộn keo 100 kg đang chạy nhận cả 100 kg phụ gia (1.100.000) sau khi hóa đơn đã ghi sổ.</summary>
    private static async Task<(ProductionOrderService Orders, ProductionOrder Order)> L8RunningOrderAsync(Fx fx)
    {
        var (h, s) = (fx.H, fx.S);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Chi phí SX dở dang (thử)")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "SP", "Keo trộn", "kg", "INV")).Id;
        var obj = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-KEO", "Trộn keo", product, h.Acc["WIP"], 12_000));
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(fx.Add, 1)], null);
        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj.Id, fx.Wh, 100, D(3, 4)));
        await orders.ReleaseAsync(h.Approver, order.Id);
        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 4));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        return (orders, order);
    }

    /// <summary>
    /// (a) Lệnh còn chạy: đảo hóa đơn ghi Có dở dang của lệnh 100.000 (trước đây Có giá vốn), 632 không đổi; dòng điều chỉnh sau xuất −100.000 vào đúng phiếu xuất nên thẻ giá thành về 1.000.000.
    /// </summary>
    [Fact]
    public async Task L8_ReversingAPurchaseInvoice_OfGoodsLaterIssuedToARunningOrder_CreditsTheOrdersWip()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var inv = await L8InvoicedInStockAsync(fx, "950");
        var (orders, order) = await L8RunningOrderAsync(fx);
        Assert.Equal((1_100_000m, 0m, 0m), (await fx.Bal("WIP"), await fx.Bal("INV"), await fx.Bal("COGS")));
        Assert.Equal(1_100_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);

        await fx.Inv.ReverseAsync(h.Approver, inv.Id, D(3, 5), "Sai giá");

        Assert.Equal((1_000_000m, 0m, 0m), (await fx.Bal("WIP"), await fx.Bal("INV"), await fx.Bal("COGS")));
        var row = Assert.Single(await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == inv.Id).ToListAsync());
        Assert.Equal((-100_000m, h.Acc["WIP"]), (row.Amount, row.AccountId!.Value));
        Assert.Equal(1_000_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        Assert.Equal(1_000_000m, Assert.Single(await orders.ReturnableAsync(h.Auditor, order.Id)).Value);
        Assert.Equal(0m, Assert.Single(await s.Stock.ReconcileAsync(h.Auditor, D(12, 31))).Difference);
        var done = await orders.CompleteAsync(h.Approver, order.Id, 100, D(3, 10));
        Assert.Equal(1_000_000m, done.TotalCost);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>(b) Lệnh nhận vật tư đã hoàn thành: đảo hóa đơn bị chặn, nêu số lệnh; sổ cái không đổi.</summary>
    [Fact]
    public async Task L8_ReversingAPurchaseInvoice_AfterTheReceivingOrderCompleted_IsBlocked()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var inv = await L8InvoicedInStockAsync(fx, "951");
        var (orders, order) = await L8RunningOrderAsync(fx);
        var done = await orders.CompleteAsync(h.Approver, order.Id, 100, D(3, 10));
        Assert.Equal(1_100_000m, done.TotalCost);
        var (wip, cogs) = (await fx.Bal("WIP"), await fx.Bal("COGS"));

        var blocked = await Assert.ThrowsAsync<DomainException>(() => fx.Inv.ReverseAsync(h.Approver, inv.Id, D(3, 12), "Sai giá"));
        Assert.Equal(ErrorCodes.InvalidStateTransition, blocked.Code);
        Assert.Contains(order.Number, blocked.Message);
        s.Db.ChangeTracker.Clear();
        Assert.Equal(InvoiceStatus.Posted, (await s.Db.CommercialInvoices.AsNoTracking().SingleAsync(i => i.Id == inv.Id)).Status);
        Assert.Equal((wip, cogs), (await fx.Bal("WIP"), await fx.Bal("COGS")));
        Assert.Empty(await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == inv.Id).ToListAsync());
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>(c) Hàng đã bán: đảo hóa đơn chuyển 100.000 từ tồn kho sang giá vốn như quy tắc 21/10/2026, không ghi dòng điều chỉnh sau xuất.</summary>
    [Fact]
    public async Task L8_ReversingAPurchaseInvoice_OfGoodsLaterSold_StillGoesToCogs()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var inv = await L8InvoicedInStockAsync(fx, "952");
        await PostedIssueAsync(fx, 100, D(3, 4), fx.Add);
        Assert.Equal(1_100_000m, await fx.Bal("COGS"));

        await fx.Inv.ReverseAsync(h.Approver, inv.Id, D(3, 5), "Sai giá");

        Assert.Equal((1_000_000m, 0m), (await fx.Bal("COGS"), await fx.Bal("INV")));
        Assert.Empty(await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == inv.Id).ToListAsync());
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// Chiết khấu thương mại mua 2% (−100.000) ghi khi cả 100 kg phụ gia còn trong kho; sau đó 40 kg xuất cho lệnh đang chạy (1.960.000). Đảo chứng từ chiết khấu:
    /// phần −40.000 đã theo vật tư vào lệnh ghi Nợ lại dở dang của lệnh (thẻ giá thành 2.000.000), không qua tài khoản chiết khấu.
    /// </summary>
    [Fact]
    public async Task L8_ReversingAPurchaseRebate_OfGoodsLaterIssuedToARunningOrder_RestoresTheOrdersWip()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Chi phí SX dở dang (thử)")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "SP", "Keo trộn", "kg", "INV")).Id;
        var obj = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-KEO", "Trộn keo", product, h.Acc["WIP"], 60_000));
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(fx.Add, 1)], null);
        await PostedPurchaseOfAdditiveAsync(fx);                                   // 100 kg × 50.000
        var service = await RebateService27Async(fx, true);
        var a = await service.CreateAsync(h.Approver, new AgreementInput(InvoiceKind.Purchase, h.Partner["NCC01"], "CK-L8", "CKTM mua", D(3, 1), D(3, 31), [new(0, 2)]));
        var run = await service.SettleByVoucherAsync(h.Preparer, a.Id, a.RowVersion, D(4, 1));
        await PostVoucherAsync(fx, run.VoucherId!.Value);
        Assert.Equal((4_900_000m, 0m), (await fx.Bal("INV"), await fx.Bal("PURDISC")));

        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj.Id, fx.Wh, 40, D(4, 2)));
        await orders.ReleaseAsync(h.Approver, order.Id);
        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(4, 2));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        Assert.Equal(1_960_000m, await fx.Bal("WIP"));

        await s.Engine.ReverseAsync(h.Approver, run.VoucherId!.Value, D(4, 3), "Nhà cung cấp hủy chiết khấu");

        Assert.Equal((3_000_000m, 2_000_000m, 0m), (await fx.Bal("INV"), await fx.Bal("WIP"), await fx.Bal("PURDISC")));
        var row = Assert.Single(await s.Db.IssueCostAdjustments.AsNoTracking().Where(x => x.SourceId == run.Id).ToListAsync());
        Assert.Equal((40_000m, h.Acc["WIP"]), (row.Amount, row.AccountId!.Value));
        Assert.Equal(2_000_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        Assert.Equal(0m, Assert.Single(await s.Stock.ReconcileAsync(h.Auditor, D(12, 31))).Difference);
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
