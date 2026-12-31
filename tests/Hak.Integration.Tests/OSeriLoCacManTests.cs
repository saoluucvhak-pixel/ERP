using Hak.Application.Assets;
using Hak.Application.Cycles;
using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Trade;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Ô lô, số sê-ri ở các màn lập phiếu kho thay người dùng (`docs/audit/2026-12-31-o-seri-lo-cac-man.md`): xuất nguyên vật liệu cho lệnh sản xuất, giao hàng theo lệnh bán,
/// trả hàng bán, trả nhà cung cấp, trả nguyên vật liệu (gợi ý lô còn trả được). Mọi số là số minh họa.
/// </summary>
public partial class TradeTests
{
    private static List<(string, decimal)> Picks(IReadOnlyList<LotPick>? lots) => (lots ?? []).Select(l => (l.Code, l.Quantity)).ToList();

    /// <summary>
    /// Lệnh sản xuất xuất nguyên vật liệu theo số sê-ri: ghi số sê-ri khi lập phiếu thì phiếu nháp mang số và ghi sổ được (trước đây phiếu nháp không có ô sê-ri nên bị chặn khi ghi sổ).
    /// Lô của vật tư không có trên phiếu, số sê-ri thiếu so với số lượng thì báo; sau khi ghi sổ, phần còn trả được theo từng số sê-ri có trong danh sách trả nguyên vật liệu.
    /// </summary>
    [Fact]
    public async Task ProductionIssue_WithSerialsOnTheOrderStep_Posts_AndReturnableListsTheSerials()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Chi phí SX dở dang (thử)")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm (thử)", "cái", "INV")).Id;
        var motor = await TrackedItemAsync(fx, "DONGCO", serial: true);
        var obj = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-TP", "Sản xuất TP", product, h.Acc["WIP"], 2_000_000));
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(motor, 1)], null);
        await PostedLotsAsync(fx, StockDocumentType.Receipt, motor, 3, 3_000_000, D(3, 1), [new LotPick("DC1", 1), new LotPick("DC2", 1), new LotPick("DC3", 1)]);
        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj.Id, fx.Wh, 2, D(3, 2)));
        await orders.ReleaseAsync(h.Approver, order.Id);

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 2), [new ItemLotsInput(fx.Add, [new LotPick("X", 2)])])));   // vật tư không có trên phiếu
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 2), [new ItemLotsInput(motor, [new LotPick("DC1", 1)])])));   // thiếu một số
        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 2), [new ItemLotsInput(motor, [new LotPick("DC1", 1), new LotPick("DC3", 1)])]);
        Assert.Equal([("DC1", 1m), ("DC3", 1m)], Picks(StockService.LotsOf(Assert.Single(issue.Lines).LotsJson)));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        Assert.Equal([("DC2", 1m)], await LotsOnHandAsync(fx, motor));

        var back = Assert.Single(await orders.ReturnableAsync(h.Auditor, order.Id));
        Assert.Equal([("DC1", 1m), ("DC3", 1m)], Picks(back.Lots));
        var ret = await orders.CreateReturnAsync(h.Preparer, order.Id, [new MaterialReturnLine(motor, 1, [new LotPick("dc3", 1)])], D(3, 3));
        Assert.Equal([("DC3", 1m)], Picks(StockService.LotsOf(Assert.Single(ret.Lines).LotsJson)));
        Assert.Equal([("DC1", 1m)], Picks(Assert.Single(await orders.ReturnableAsync(h.Auditor, order.Id)).Lots));   // phiếu trả nháp đã giữ DC3
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>Giao hàng theo lệnh bán: hàng theo số sê-ri ghi số ở phiếu giao thì phiếu xuất nháp mang số và ghi sổ được; giao không ghi số thì phiếu xuất bị chặn khi ghi sổ như T12.</summary>
    [Fact]
    public async Task Delivery_WithSerials_Posts_AndWithoutSerialsIsBlockedAtPosting()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var machine = await TrackedItemAsync(fx, "MAY", serial: true);
        await PostedLotsAsync(fx, StockDocumentType.Receipt, machine, 3, 30_000_000, D(3, 1), [new LotPick("M1", 1), new LotPick("M2", 1), new LotPick("M3", 1)]);
        var order = await ConfirmedOrderAsync(fx, InvoiceKind.Sales, (machine, 3, 15_000_000));
        var dispatches = new SalesDispatchService(s.Db, s.Stock, fx.Inv, s.Audit, h.Clock);
        var lbh = await dispatches.CreateDispatchAsync(h.Preparer, new DispatchInput(order.Id, fx.Wh, D(3, 5), null, null, [new DispatchLineInput(1, 3)]));
        await dispatches.IssueAsync(h.Preparer, lbh.Id);

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => dispatches.CreateDeliveryAsync(h.Preparer,
            new DeliveryInput(lbh.Id, D(3, 6), null, null, null, null, null, [new DeliveryLineInput(1, 2, [new LotPick("M1", 1)])]))));   // hai cái mà một số
        var first = await dispatches.CreateDeliveryAsync(h.Preparer, new DeliveryInput(lbh.Id, D(3, 6), null, null, null, null, null, [new DeliveryLineInput(1, 2, [new LotPick("M3", 1), new LotPick("M1", 1)])]));
        var doc = await s.Db.StockDocuments.AsNoTracking().Include(d => d.Lines).SingleAsync(d => d.Id == first.StockDocumentId);
        Assert.Equal([("M3", 1m), ("M1", 1m)], Picks(StockService.LotsOf(Assert.Single(doc.Lines).LotsJson)));
        await s.Stock.PostDocumentAsync(h.Approver, doc.Id);
        Assert.Equal([("M2", 1m)], await LotsOnHandAsync(fx, machine));

        var second = await dispatches.CreateDeliveryAsync(h.Preparer, new DeliveryInput(lbh.Id, D(3, 7), null, null, null, null, null, [new DeliveryLineInput(1, 1)]));
        Assert.Contains("số sê-ri", (await Assert.ThrowsAsync<DomainException>(() => s.Stock.PostDocumentAsync(h.Approver, second.StockDocumentId))).Message);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// Trả hàng bán, trả nhà cung cấp: danh sách dòng hóa đơn gốc kèm phần còn trả được của từng lô (để màn hình gợi ý), chọn lô thì phiếu trả mang đúng lô,
    /// lô đã trả (kể cả phiếu nháp) không còn trong danh sách. Hàng thường không có danh sách lô.
    /// </summary>
    [Fact]
    public async Task ReturnOptions_ListTheLotsStillReturnable_AndAChosenLotGoesOnTheReturn()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var item = await TrackedItemAsync(fx, "THUOC");
        var receipt = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 1), D(3, 1), "Nhập thuốc chờ hóa đơn",
            [new StockLineInput(item, 10, 0, fx.A("GRNI"), Lots: [new LotPick("A", 6), new LotPick("B", 4)])], PartnerId: h.Partner["NCC01"]));
        var purchase = await fx.Inv.CreateAsync(h.Preparer, Purchase(fx, "0000901", new InvoiceLineInput(100_000, receipt.Id, 1)));
        await fx.Inv.PostAsync(h.Approver, purchase.Id);
        var issue = await PostedLotsAsync(fx, StockDocumentType.Issue, item, 5, null, D(3, 5), [new LotPick("A", 3), new LotPick("B", 2)]);
        var sale = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26TLO", "0000902", D(3, 6), D(3, 6), "Bán thuốc",
            [new InvoiceLineInput(150_000, issue.Id, 1, StockQuantity: 5)], DueDate: D(4, 6)));
        await fx.Inv.PostAsync(h.Approver, sale.Id);

        var sold = Assert.Single(await fx.Inv.ReturnOptionsAsync(h.Auditor, sale.Id));
        Assert.True(sold.TracksLot);
        Assert.Equal([("A", 3m), ("B", 2m)], Picks(sold.Lots));
        var back = await fx.Inv.CreateReturnReceiptAsync(h.Preparer, sale.Id, 1, 2, D(3, 7), lots: [new LotPick("B", 2)]);
        Assert.Equal([("B", 2m)], Picks(StockService.LotsOf(Assert.Single(back.Lines).LotsJson)));
        Assert.Equal([("A", 3m)], Picks(Assert.Single(await fx.Inv.ReturnOptionsAsync(h.Auditor, sale.Id)).Lots));

        // Trả nhà cung cấp: không quá tồn của lô ở kho (lô A đã xuất bán 3 nên còn 3, lô B còn 2).
        Assert.Equal([("A", 3m), ("B", 2m)], Picks(Assert.Single(await fx.Inv.ReturnOptionsAsync(h.Auditor, purchase.Id)).Lots));
        var toSupplier = await fx.Inv.CreatePurchaseReturnIssueAsync(h.Preparer, purchase.Id, 1, 1, D(3, 8), lots: [new LotPick("A", 1)]);
        Assert.Equal([("A", 1m)], Picks(StockService.LotsOf(Assert.Single(toSupplier.Lines).LotsJson)));
        await s.Stock.PostDocumentAsync(h.Approver, toSupplier.Id);
        Assert.Equal([("A", 2m), ("B", 2m)], Picks(Assert.Single(await fx.Inv.ReturnOptionsAsync(h.Auditor, purchase.Id)).Lots));

        var plain = await PostedPurchaseOfAdditiveAsync(fx, "0000903");
        var line = Assert.Single(await fx.Inv.ReturnOptionsAsync(h.Auditor, plain.Id));
        Assert.False(line.TracksLot || line.TracksSerial);
        Assert.Null(line.Lots);
        await LedgerInvariants.AssertAsync(s.Db);
    }
}

public partial class AssetLifecycleTests
{
    /// <summary>
    /// Phiếu sửa chữa xuất vật tư theo số sê-ri: không ghi số thì phiếu xuất nháp bị chặn khi ghi sổ (T12); hủy phiếu đó rồi xuất lại kèm số sê-ri của từng dòng vật tư thì ghi sổ được.
    /// Số sê-ri của dòng vật tư không còn chờ xuất thì báo.
    /// </summary>
    [Fact]
    public async Task RepairIssue_WithSerialsPerMaterial_Posts()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var repairs = new AssetRepairService(s.Db, s.Stock, s.Audit, h.Clock);
        var asset = await CardAsync(h, s, "TS01", 120 * M, D(1, 10));
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "PT", "Kho phụ tùng")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.Fifo, D(1, 1), "QĐ thử");
        var pump = (await s.Stock.CreateItemAsync(h.Admin, "BOM01", "Bơm thủy lực", "cái", "INV")).Id;
        await s.Stock.SetItemTrackingAsync(h.Admin, pump, false, true, false);
        var receipt = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh, D(1, 5), D(1, 5), "Nhập",
            [new StockLineInput(pump, 2, 8 * M, h.Acc["AP"], Lots: [new LotPick("B-01", 1), new LotPick("B-02", 1)])], PartnerId: h.Partner["NCC01"]));
        await s.Stock.PostDocumentAsync(h.Approver, receipt.Id);
        var wo = await repairs.CreateAsync(h.Preparer, new(asset.Id, RepairType.Emergency, D(2, 3), "Hỏng bơm", null, null, "Cơ khí A", null, "Mòn bơm", "Thay bơm", 1 * M, [new(pump, 1, 4 * M)]));
        await repairs.SubmitAsync(h.Preparer, wo.Id); await repairs.DecideAsync(h.Approver, wo.Id, true, null);
        h.Clock.UtcNow = new DateTime(2026, 2, 3, 8, 0, 0, DateTimeKind.Utc); await repairs.StartAsync(h.Preparer, wo.Id);
        var material = await s.Db.AssetRepairMaterials.AsNoTracking().SingleAsync(m => m.RepairId == wo.Id);

        var blank = await repairs.IssueMaterialsAsync(Boss(h), wo.Id, wh, h.Acc["REPAIR"], D(2, 4));
        Assert.Contains("số sê-ri", (await Assert.ThrowsAsync<DomainException>(() => s.Stock.PostDocumentAsync(h.Approver, blank.Id))).Message);
        await s.Stock.CancelDocumentAsync(Boss(h), blank.Id, "Thiếu số sê-ri");
        s.Db.ChangeTracker.Clear();

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => repairs.IssueMaterialsAsync(Boss(h), wo.Id, wh, h.Acc["REPAIR"], D(2, 4), lots: [new RepairMaterialLotsInput(Guid.NewGuid(), [new LotPick("B-02", 1)])])));
        var issue = await repairs.IssueMaterialsAsync(Boss(h), wo.Id, wh, h.Acc["REPAIR"], D(2, 4), lots: [new RepairMaterialLotsInput(material.Id, [new LotPick("B-02", 1)])]);
        Assert.Equal("B-02", Assert.Single(StockService.LotsOf(Assert.Single(issue.Lines).LotsJson)).Code);
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        Assert.Equal(["B-01"], (await s.Stock.LotStockAsync(h.Auditor, D(12, 31), wh, pump)).Select(r => r.LotCode));
    }
}
