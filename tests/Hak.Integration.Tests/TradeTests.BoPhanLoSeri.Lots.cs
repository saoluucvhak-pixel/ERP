using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Rà soát 30/12/2026, nhóm bộ phận, lô, sê-ri: T11 (phiếu kho tự lập mang lô, sê-ri của chứng từ gốc), T12 (xuất, chuyển vật tư theo sê-ri phải ghi số sê-ri),
/// L5 (danh sách số sê-ri lọc, phân trang ở CSDL), L6 (biên bản kiểm kê đếm theo lô ngay khi lưu). Mọi số là số minh họa.
/// </summary>
public partial class TradeTests
{
    private static async Task<Guid> TrackedItemAsync(Fx fx, string code, bool serial = false)
    {
        var id = (await fx.S.Stock.CreateItemAsync(fx.H.Admin, code, code + " (thử)", serial ? "cái" : "hộp", "INV")).Id;
        await fx.S.Stock.SetItemTrackingAsync(fx.H.Admin, id, !serial, serial, false);
        return id;
    }

    private static async Task<StockDocument> PostedLotsAsync(Fx fx, StockDocumentType type, Guid item, decimal qty, decimal? value, DateOnly d, LotPick[]? lots, Guid? to = null)
    {
        var doc = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(type, fx.Wh, d, d, type.ToString(),
            [new StockLineInput(item, qty, value, type == StockDocumentType.Receipt ? fx.A("GRNI") : type == StockDocumentType.Issue ? fx.A("COGS") : null, Lots: lots)],
            ToWarehouseId: to, PartnerId: type == StockDocumentType.Receipt ? fx.H.Partner["NCC01"] : null));
        return await fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id);
    }

    private static async Task<List<(string, decimal)>> LotsOnHandAsync(Fx fx, Guid item, Guid? warehouse = null)
        => (await fx.S.Stock.LotStockAsync(fx.H.Auditor, D(12, 31), warehouse ?? fx.Wh, item)).OrderBy(r => r.LotCode, StringComparer.Ordinal).Select(r => (r.LotCode, r.Quantity)).ToList();

    /// <summary>T11: hàng bán trả lại nhận đúng lô của phiếu xuất gốc; hai lô mà không chọn thì báo rõ để chọn, còn đúng một cách hiểu thì tự lấy. Trước đây phiếu trả bị chặn "phải ghi lô".</summary>
    [Fact]
    public async Task T11_SalesReturn_TakesTheLotsOfTheOriginalIssue()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var item = await TrackedItemAsync(fx, "THUOC");
        await PostedLotsAsync(fx, StockDocumentType.Receipt, item, 10, 1_000_000, D(3, 1), [new LotPick("A", 6), new LotPick("B", 4)]);
        var issue = await PostedLotsAsync(fx, StockDocumentType.Issue, item, 5, null, D(3, 5), [new LotPick("A", 3), new LotPick("B", 2)]);
        var sale = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26TLO", "0000801", D(3, 6), D(3, 6), "Bán thuốc",
            [new InvoiceLineInput(150_000, issue.Id, 1, StockQuantity: 5)], DueDate: D(4, 6)));
        await fx.Inv.PostAsync(h.Approver, sale.Id);

        var ex = await Assert.ThrowsAsync<DomainException>(() => fx.Inv.CreateReturnReceiptAsync(h.Preparer, sale.Id, 1, 2, D(3, 7)));
        Assert.Contains("Chọn lô", ex.Message);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Inv.CreateReturnReceiptAsync(h.Preparer, sale.Id, 1, 2, D(3, 7), lots: [new LotPick("C", 2)])));   // lô không thuộc phiếu xuất
        var first = await fx.Inv.CreateReturnReceiptAsync(h.Preparer, sale.Id, 1, 2, D(3, 7), lots: [new LotPick("b", 2)]);
        Assert.Equal([("B", 2m)], StockService.LotsOf(Assert.Single(first.Lines).LotsJson).Select(l => (l.Code, l.Quantity)));
        var second = await fx.Inv.CreateReturnReceiptAsync(h.Preparer, sale.Id, 1, 3, D(3, 8));                                    // còn đúng lô A 3
        Assert.Equal([("A", 3m)], StockService.LotsOf(Assert.Single(second.Lines).LotsJson).Select(l => (l.Code, l.Quantity)));
        foreach (var d in new[] { first, second }) await s.Stock.PostDocumentAsync(h.Approver, d.Id);
        Assert.Equal([("A", 6m), ("B", 4m)], await LotsOnHandAsync(fx, item));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>T11: trả nhà cung cấp lấy lô của phiếu nhập gốc, không lấy lô C (phiếu khác) dù C có hạn dùng gần hơn. Trước đây tự chọn theo hạn gần nhất.</summary>
    [Fact]
    public async Task T11_PurchaseReturn_TakesTheLotsOfTheOriginalReceipt_NotTheNearestExpiry()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var item = await TrackedItemAsync(fx, "THUOC");
        var receipt = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), "Nhập thuốc chờ hóa đơn",
            [new StockLineInput(item, 10, 0, fx.A("GRNI"), Lots: [new LotPick("A", 6, null, new(2027, 1, 1)), new LotPick("B", 4, null, new(2027, 6, 1))])], PartnerId: h.Partner["NCC01"]));
        var invoice = await fx.Inv.CreateAsync(h.Preparer, Purchase(fx, "0000811", new InvoiceLineInput(100_000, receipt.Id, 1)));
        await fx.Inv.PostAsync(h.Approver, invoice.Id);
        await PostedLotsAsync(fx, StockDocumentType.Receipt, item, 5, 500_000, D(3, 3), [new LotPick("C", 5, null, D(4, 1))]);

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Inv.CreatePurchaseReturnIssueAsync(h.Preparer, invoice.Id, 1, 3, D(3, 10))));   // hai lô gốc: phải chọn
        var part = await fx.Inv.CreatePurchaseReturnIssueAsync(h.Preparer, invoice.Id, 1, 4, D(3, 10), lots: [new LotPick("B", 4)]);
        var rest = await fx.Inv.CreatePurchaseReturnIssueAsync(h.Preparer, invoice.Id, 1, 6, D(3, 10));
        Assert.Equal([("A", 6m)], StockService.LotsOf(Assert.Single(rest.Lines).LotsJson).Select(l => (l.Code, l.Quantity)));
        foreach (var d in new[] { part, rest }) await s.Stock.PostDocumentAsync(h.Approver, d.Id);
        Assert.Equal([("C", 5m)], await LotsOnHandAsync(fx, item));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// T11: lệnh sản xuất với thành phẩm và nguyên vật liệu theo lô. Nhập thành phẩm, hoàn thành lệnh thiếu lô thì báo ngay ở bước của lệnh; nhập kèm lô thì phiếu có lô.
    /// Trả nguyên vật liệu thừa lấy lô đã xuất cho lệnh; phế liệu theo lô phải ghi lô.
    /// </summary>
    [Fact]
    public async Task T11_ProductionOrder_CarriesLotsForOutputReturnAndScrap()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Chi phí SX dở dang (thử)")).Id;
        var product = await TrackedItemAsync(fx, "SP");
        var raw = await TrackedItemAsync(fx, "NVL");
        var obj = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-SP", "Sản xuất SP", product, h.Acc["WIP"], 12_000));
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(raw, 1)], null);
        await PostedLotsAsync(fx, StockDocumentType.Receipt, raw, 100, 1_000_000, D(3, 1), [new LotPick("L1", 50, null, new(2027, 6, 1)), new LotPick("L2", 50, null, new(2027, 1, 1))]);
        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj.Id, fx.Wh, 30, D(3, 2)));
        await orders.ReleaseAsync(h.Approver, order.Id);
        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 2));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);                                        // vật tư theo lô: tự chọn lô L2 (hạn gần hơn)

        var noLot = await Assert.ThrowsAsync<DomainException>(() => orders.CreateOutputAsync(h.Preparer, order.Id, 10, D(3, 3)));
        Assert.Contains("Thành phẩm SP", noLot.Message);
        var output = await orders.CreateOutputAsync(h.Preparer, order.Id, 10, D(3, 3), [new LotPick("SX1", 10, D(3, 3), D(9, 3))]);
        Assert.Equal([("SX1", 10m)], StockService.LotsOf(Assert.Single(output.Lines).LotsJson).Select(l => (l.Code, l.Quantity)));
        await s.Stock.PostDocumentAsync(h.Approver, output.Id);
        Assert.Contains("Thành phẩm SP", (await Assert.ThrowsAsync<DomainException>(() => orders.CompleteAsync(h.Approver, order.Id, 30, D(3, 4)))).Message);

        var back = await orders.CreateReturnAsync(h.Preparer, order.Id, [new MaterialReturnLine(raw, 10)], D(3, 4));
        Assert.Equal([("L2", 10m)], StockService.LotsOf(Assert.Single(back.Lines).LotsJson).Select(l => (l.Code, l.Quantity)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.CreateReturnAsync(h.Preparer, order.Id, [new MaterialReturnLine(raw, 5, [new LotPick("L1", 5)])], D(3, 4))));   // L1 chưa xuất cho lệnh
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.CreateScrapRecoveryAsync(h.Preparer, order.Id, [new ScrapLineInput(raw, 1, 1_000)], D(3, 4))));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>T11: nhập tồn đầu kỳ từ Excel có cột lô, số sê-ri: vật tư theo dõi lô thiếu lô thì báo ở dòng; mỗi lô một dòng, cùng vật tư nhiều lô không bị coi là trùng.</summary>
    [Fact]
    public async Task T11_OpeningStockImport_ReadsLotColumns()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Acc["OPEN"] = (await s.Setup.CreateAccountAsync(h.Admin, "OPEN", "Trung gian số dư đầu kỳ (thử)")).Id;
        var item = await TrackedItemAsync(fx, "THUOC");
        var bad = await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, D(1, 1), "OPEN", null,
            [new(2, "BAI", "THUOC", "5", "500000"), new(3, "BAI", "PHU", "5", "500000", Lot: "X"), new(4, "BAI", "THUOC", "1", "1", Lot: "A", ExpiryDate: "31/02/2026")], commit: false);
        Assert.Equal([2, 3, 4], bad.Issues.Select(i => i.Line).Order());
        var ok = await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, D(1, 1), "OPEN", null,
            [new(2, "BAI", "THUOC", "6", "600000", Lot: "A", ManufacturedDate: "01/12/2025", ExpiryDate: "2027-01-01"), new(3, "BAI", "THUOC", "4", "400000", Lot: "B"), new(4, "BAI", "PHU", "10", "100000")], commit: true);
        Assert.True(ok.Committed);
        var doc = await s.Db.StockDocuments.AsNoTracking().SingleAsync(d => d.Number == ok.Documents![0]);
        await s.Stock.PostDocumentAsync(h.Approver, doc.Id);
        Assert.Equal([("A", 6m), ("B", 4m)], await LotsOnHandAsync(fx, item));
        Assert.Equal(new DateOnly(2027, 1, 1), (await s.Db.StockLots.AsNoTracking().SingleAsync(l => l.ItemId == item && l.Code == "A")).ExpiryDate);
    }

    /// <summary>T12: vật tư theo số sê-ri: phiếu xuất, chuyển kho để trống số sê-ri thì không ghi sổ được (trước đây tự gán số), ghi đúng số thì được. L5: danh sách sê-ri phân trang, tìm không phân biệt hoa thường.</summary>
    [Fact]
    public async Task T12_SerialIssueAndTransfer_RequireTheRealSerial_AndL5_SerialListPages()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var item = await TrackedItemAsync(fx, "MAY", serial: true);
        var other = (await s.Stock.CreateWarehouseAsync(h.Admin, "BAI2", "Bãi 2")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, other, CostingMethod.MovingAverage, D(1, 1), "QĐ test");
        await PostedLotsAsync(fx, StockDocumentType.Receipt, item, 3, 3_000_000, D(3, 1), [new LotPick("S1", 1), new LotPick("S2", 1), new LotPick("S3", 1)]);

        var issue = await Assert.ThrowsAsync<DomainException>(() => PostedLotsAsync(fx, StockDocumentType.Issue, item, 1, null, D(3, 2), null));
        Assert.Contains("số sê-ri", issue.Message);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PostedLotsAsync(fx, StockDocumentType.Transfer, item, 1, null, D(3, 2), null, other)));
        await PostedLotsAsync(fx, StockDocumentType.Issue, item, 1, null, D(3, 2), [new LotPick("S2", 1)]);
        Assert.Equal([("S1", 1m), ("S3", 1m)], await LotsOnHandAsync(fx, item));

        Assert.Equal(["S1", "S2"], (await s.Stock.SerialsAsync(h.Auditor, item, null, 0, 2)).Select(r => r.SerialNumber));
        Assert.Equal(["S3"], (await s.Stock.SerialsAsync(h.Auditor, item, null, 2, 2)).Select(r => r.SerialNumber));
        Assert.Equal(SerialStatus.Issued, Assert.Single(await s.Stock.SerialsAsync(h.Auditor, item, "s2")).Status);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Stock.SerialsAsync(h.Auditor, item, null, 0, StockService.MaxSerialPage + 1)));

        // L5: tìm lô theo mã không phân biệt hoa thường vẫn đúng khi CSDL chỉ lọc theo độ dài mã.
        var lot = await TrackedItemAsync(fx, "THUOC");
        await PostedLotsAsync(fx, StockDocumentType.Receipt, lot, 2, 200_000, D(3, 3), [new LotPick("Lô-A", 2)]);
        using (var fresh = h.NewScope())                                                                // phiên mới: lô chưa nạp sẵn trong bộ nhớ
        {
            var again = await fresh.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 4), D(3, 4), "Nhập thêm",
                [new StockLineInput(lot, 1, 100_000, fx.A("GRNI"), Lots: [new LotPick("Lô-a", 1)])], PartnerId: h.Partner["NCC01"]));
            await fresh.Stock.PostDocumentAsync(h.Approver, again.Id);
        }
        Assert.Equal([("Lô-A", 3m)], await LotsOnHandAsync(fx, lot));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>L6: vật tư theo lô đếm mà không ghi lô thì không lưu được biên bản; đếm 0 không ghi lô thì mọi lô trên sổ là thiếu, phiếu xuất hàng thiếu mang lô.</summary>
    [Fact]
    public async Task L6_InventoryCount_RequiresLotsWhenSaving()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        foreach (var (code, role) in new[] { ("THUA", InventoryCountService.SurplusRole), ("THIEU", InventoryCountService.ShortageRole) })
        {
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code + " (mã thử)")).Id;
            await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        }
        var item = await TrackedItemAsync(fx, "THUOC");
        await PostedLotsAsync(fx, StockDocumentType.Receipt, item, 50, 5_000, D(3, 1), [new LotPick("A", 30), new LotPick("B", 20)]);
        var counts = new InventoryCountService(s.Db, s.Stock, s.Audit, h.Clock);
        var ex = await Assert.ThrowsAsync<DomainException>(() => counts.CreateAsync(h.Preparer, new InventoryCountInput(fx.Wh, D(3, 31), [new(item, 50)], [new("Thủ kho", null, null)])));
        Assert.Contains("theo từng lô", ex.Message);

        var count = await counts.CreateAsync(h.Preparer, new InventoryCountInput(fx.Wh, D(3, 31), [new(item, 0)], [new("Thủ kho", null, null)]));
        count = await counts.ConfirmAsync(h.Approver, count.Id, count.RowVersion);
        var doc = Assert.Single(await counts.AdjustAsync(h.Preparer, count.Id, count.RowVersion, new InventoryCountAdjustInput()));
        Assert.Equal([("A", 30m), ("B", 20m)], StockService.LotsOf(Assert.Single(doc.Lines).LotsJson).OrderBy(l => l.Code).Select(l => (l.Code, l.Quantity)));
        await s.Stock.PostDocumentAsync(h.Approver, doc.Id);
        Assert.Empty(await LotsOnHandAsync(fx, item));
    }
}
