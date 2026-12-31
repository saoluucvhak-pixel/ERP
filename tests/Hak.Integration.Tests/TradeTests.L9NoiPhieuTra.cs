using Hak.Application.Production;
using Hak.Application.Trade;
using Hak.Domain.Production;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// L9 (chị chốt 31/12/2026; `docs/audit/2026-12-31-l9-noi-phieu-tra.md`): chênh giá hóa đơn mua ghi sau khi lệnh sản xuất đã trả lại một phần vật tư. Phần đã về kho là hàng tồn
/// (vào giá trị lô phiếu trả), chỉ phần lệnh còn dùng vào dở dang của lệnh; cảnh báo trước khi ghi sổ chia đúng như lúc ghi.
/// </summary>
public partial class TradeTests
{
    /// <summary>100 kg phụ gia nhập tạm 1.000.000 ngày 1/3; lệnh nhận cả 100 kg ngày 2/3, trả 40 kg cùng ngày; hóa đơn 11.000/kg ngày 3/3: +40.000 tồn kho, +60.000 dở dang.</summary>
    [Fact]
    public async Task L9_PurchasePriceDifference_AfterAMaterialReturn_GoesPartlyToTheReturnedStock()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var receipt = await PostedReceiptAsync(fx, 100, 1_000_000, D(3, 1), fx.Add);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Chi phí SX dở dang (thử)")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "SP", "Keo trộn", "kg", "INV")).Id;
        var obj = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-KEO", "Trộn keo", product, h.Acc["WIP"], 12_000));
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(fx.Add, 1)], null);
        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj.Id, fx.Wh, 100, D(3, 2)));
        await orders.ReleaseAsync(h.Approver, order.Id);
        await s.Stock.PostDocumentAsync(h.Approver, (await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 2))).Id);
        var back = await orders.CreateReturnAsync(h.Preparer, order.Id, [new(fx.Add, 40)], D(3, 2));
        await s.Stock.PostDocumentAsync(h.Approver, back.Id);
        var ret = await s.Db.StockMovements.Where(m => m.DocumentId == back.Id).Select(m => m.Id).SingleAsync();

        var inv = await fx.Inv.CreateAsync(h.Preparer, Purchase(fx, "960", new InvoiceLineInput(11_000, receipt.Id, 1)));
        var warn = Assert.Single(await fx.Inv.PriceDifferencesAsync(h.Approver, inv.Id));
        Assert.Equal((40m, 40_000m, 60_000m), (warn.QuantityInStock, warn.InventoryPart, warn.CogsPart));
        Assert.Equal(60_000m, Assert.Single(warn.IssuedTo!).Amount);
        Assert.Equal(60m, Assert.Single(warn.Destinations!).Quantity);
        await fx.Inv.PostAsync(h.Approver, inv.Id, acknowledgePriceDifferences: true);

        Assert.Equal((440_000m, 660_000m, 0m), (await fx.Bal("INV"), await fx.Bal("WIP"), await fx.Bal("COGS")));
        Assert.Equal(ret, Assert.Single(await s.Db.StockValueAdjustments.AsNoTracking().Where(a => a.SourceInvoiceId == inv.Id).ToListAsync()).TargetMovementId);
        Assert.Equal(60_000m, Assert.Single(await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == inv.Id).ToListAsync()).Amount);
        Assert.Equal(660_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        Assert.Equal(0m, Assert.Single(await s.Stock.ReconcileAsync(h.Auditor, D(12, 31))).Difference);

        // Đảo hóa đơn: lệnh trừ 60.000 (dòng âm), lô phiếu trả trừ 40.000; về đúng số trước hóa đơn.
        await fx.Inv.ReverseAsync(h.Approver, inv.Id, D(3, 5), "Sai giá");
        Assert.Equal((400_000m, 600_000m, 0m), (await fx.Bal("INV"), await fx.Bal("WIP"), await fx.Bal("COGS")));
        Assert.Equal(600_000m, (await orders.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        Assert.Equal(0m, Assert.Single(await s.Stock.ReconcileAsync(h.Auditor, D(12, 31))).Difference);
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
