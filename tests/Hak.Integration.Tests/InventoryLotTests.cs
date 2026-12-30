using Hak.Application.Accounting;
using Hak.Application.Inventory;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Đợt 4 (29/12/2026): theo dõi lô (mã lô, ngày sản xuất, hạn dùng, tồn lô không âm, gợi ý xuất theo hạn gần nhất, lô hết hạn chỉ cảnh báo), số sê-ri (duy nhất, tình trạng, lịch sử)
/// và giá thực tế đích danh. Vật tư không bật theo dõi giữ nguyên cách tính giá của kho.
/// </summary>
public class InventoryLotTests
{
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    private sealed record Fx(Guid Wh, Guid Wh2, Guid Item);

    private static async Task<Fx> SetupAsync(TestHost h, Scope s, CostingMethod warehouse, bool lot = true, bool serial = false, bool specific = false)
    {
        foreach (var (code, name) in new[] { ("GOODS", "Hàng hóa"), ("COGS", "Giá vốn"), ("SCRAP", "Hàng hủy") })
            if (!h.Acc.ContainsKey(code)) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, name + " (mã thử)")).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "COGS", "COGS");
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO1", "Kho chính")).Id;
        var wh2 = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO2", "Kho phụ")).Id;
        foreach (var w in new[] { wh, wh2 }) await s.Stock.SetCostingPolicyAsync(h.Admin, w, warehouse, D(1, 1), "QĐ test");
        var item = (await s.Stock.CreateItemAsync(h.Admin, "THUOC", "Thuốc thú y", "hộp", "GOODS")).Id;
        if (lot || serial) await s.Stock.SetItemTrackingAsync(h.Admin, item, lot, serial, specific);
        return new Fx(wh, wh2, item);
    }

    private static async Task<StockDocument> PostAsync(TestHost h, Scope s, StockDocumentType type, Guid wh, DateOnly d, StockLineInput line, Guid? to = null)
    {
        var doc = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(type, wh, d, d, type switch { StockDocumentType.Receipt => "Nhập", StockDocumentType.Issue => "Xuất", _ => "Chuyển" }, [line], to,
            type == StockDocumentType.Receipt ? h.Partner["NCC01"] : null));
        return await s.Stock.PostDocumentAsync(h.Approver, doc.Id);
    }

    private static StockLineInput In(Guid item, decimal qty, decimal amount, Guid ap, params LotPick[] lots) => new(item, qty, amount, ap, Lots: lots);
    private static StockLineInput Out(Guid item, decimal qty, Guid account, params LotPick[] lots) => new(item, qty, CounterAccountId: account, Lots: lots.Length == 0 ? null : lots);

    private static async Task<decimal> ValueAsync(Scope s, Guid documentId)
        => (await (from m in s.Db.StockMovements join v in s.Db.StockValuations on m.Id equals v.MovementId where m.DocumentId == documentId && v.VoidedAt == null select v.Value).ToListAsync()).Sum();

    [Fact]
    public async Task Lots_Receipt_FefoIssue_NoNegativeLot_ExpiredOnlyWarns_AndReverse()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(h, s, CostingMethod.Fifo);
        var ap = h.Acc["AP"];

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 100, 10_000_000, ap))));                       // nhập phải có lô
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 100, 10_000_000, ap, new LotPick("A", 60)))));   // tổng khác số lượng
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 10, 1, ap, new LotPick("A", 10, D(3, 1), D(2, 1))))));   // hạn trước ngày SX
        await PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 100, 10_000_000, ap, new LotPick("A", 60, D(1, 1), new(2027, 3, 1)), new LotPick("B", 40, D(1, 1), D(4, 30))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 2), In(fx.Item, 5, 500_000, ap, new LotPick("A", 5, D(1, 1), new(2027, 6, 1))))));   // cùng lô khác hạn

        // Gợi ý xuất: lô B hạn gần hơn đi trước. Xuất không ghi lô thì lúc ghi sổ tự chọn đúng như gợi ý; giá vẫn theo FIFO của kho.
        var suggestion = await s.Stock.SuggestLotsAsync(h.Auditor, fx.Wh, fx.Item, 50, D(3, 5));
        Assert.Equal([("B", 40m), ("A", 10m)], suggestion.Lots.Select(l => (l.Code, l.Quantity)));
        var issue = await PostAsync(h, s, StockDocumentType.Issue, fx.Wh, D(3, 5), Out(fx.Item, 50, h.Acc["COGS"]));
        Assert.Equal(-5_000_000m, await ValueAsync(s, issue.Id));
        var stock = await s.Stock.LotStockAsync(h.Auditor, D(3, 31), fx.Wh);
        Assert.Equal([("A", 50m)], stock.Select(r => (r.LotCode, r.Quantity)));
        Assert.Null(stock[0].Value);                                                                                              // không đích danh: tồn lô không mang giá trị riêng

        Assert.Equal(ErrorCodes.InsufficientStock, await CodeOf(() => PostAsync(h, s, StockDocumentType.Issue, fx.Wh, D(3, 6), Out(fx.Item, 1, h.Acc["COGS"], new LotPick("B", 1)))));   // tồn lô không âm
        Assert.Equal(ErrorCodes.InsufficientStock, await CodeOf(() => PostAsync(h, s, StockDocumentType.Issue, fx.Wh, D(3, 6), Out(fx.Item, 51, h.Acc["COGS"]))));

        // Đảo phiếu xuất: lô trở về như trước.
        await s.Stock.ReverseDocumentAsync(h.Approver, issue.Id, D(3, 6), "Xuất nhầm");
        Assert.Equal([("A", 60m), ("B", 40m)], (await s.Stock.LotStockAsync(h.Auditor, D(3, 31), fx.Wh)).OrderBy(r => r.LotCode).Select(r => (r.LotCode, r.Quantity)));

        // Lô B hết hạn 30/04: xuất ngày 05/05 chỉ cảnh báo, vẫn ghi sổ được. Báo cáo sắp hết hạn theo số ngày người xem chọn.
        var input = new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(5, 5), D(5, 5), "Xuất hủy hàng hết hạn", [Out(fx.Item, 40, h.Acc["SCRAP"], new LotPick("B", 40))]);
        var warning = Assert.Single(await s.Stock.LotWarningsAsync(h.Auditor, input));
        Assert.Equal(("B", D(4, 30)), (warning.LotCode, warning.ExpiryDate));
        Assert.Contains("hết hạn", warning.Message);
        Assert.Equal(["B"], (await s.Stock.LotStockAsync(h.Auditor, D(4, 15), fx.Wh, nearDays: 30, onlyNearExpiry: true)).Select(r => r.LotCode));
        Assert.True((await s.Stock.LotStockAsync(h.Auditor, D(5, 1), fx.Wh, onlyNearExpiry: true)).Single(r => r.LotCode == "B").Expired);
        var draft = await s.Stock.CreateDocumentAsync(h.Preparer, input);
        await s.Stock.PostDocumentAsync(h.Approver, draft.Id);
        Assert.Equal([("A", 60m)], (await s.Stock.LotStockAsync(h.Auditor, D(5, 31), fx.Wh)).Select(r => (r.LotCode, r.Quantity)));

        // Đã có nghiệp vụ thì không đổi cách theo dõi; kho không chọn được giá đích danh.
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Stock.SetItemTrackingAsync(h.Admin, fx.Item, false, false, false)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Stock.SetCostingPolicyAsync(h.Admin, fx.Wh, CostingMethod.SpecificIdentification, new(2027, 1, 1), "x")));
        Assert.All(await s.Stock.ReconcileAsync(h.Auditor, D(12, 31)), r => Assert.Equal(0m, r.Difference));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>Mã lô có chữ tiếng Việt: xuất ghi "LÔ-Đ1" vẫn nhận ra lô "lô-đ1" đã nhập (upper() của SQLite không đổi chữ có dấu).</summary>
    [Fact]
    public async Task LotCode_WithVietnameseLetters_MatchesRegardlessOfCase()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(h, s, CostingMethod.Fifo);
        await PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 10, 1_000_000, h.Acc["AP"], new LotPick("lô-đ1", 10)));
        await PostAsync(h, s, StockDocumentType.Issue, fx.Wh, D(3, 2), Out(fx.Item, 4, h.Acc["COGS"], new LotPick("LÔ-Đ1", 4)));
        Assert.Single(await s.Db.StockLots.ToListAsync());
        Assert.Equal([("lô-đ1", 6m)], (await s.Stock.LotStockAsync(h.Auditor, D(3, 31), fx.Wh)).Select(r => (r.LotCode, r.Quantity)));
    }

    [Fact]
    public async Task UntrackedItems_RejectLots_AndKeepTheWarehouseMethod()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(h, s, CostingMethod.MovingAverage, lot: false);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 10, 1_000, h.Acc["AP"], new LotPick("A", 10)))));
        await PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 10, 1_000, h.Acc["AP"]));
        await PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 2), In(fx.Item, 10, 2_000, h.Acc["AP"]));
        var issue = await PostAsync(h, s, StockDocumentType.Issue, fx.Wh, D(3, 3), Out(fx.Item, 5, h.Acc["COGS"]));
        Assert.Equal(-750m, await ValueAsync(s, issue.Id));                                                                       // bình quân tức thời như cũ
        Assert.Empty(await s.Db.StockLotEntries.ToListAsync());
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Stock.SetItemTrackingAsync(h.Admin, fx.Item, false, false, true)));   // đích danh cần lô hoặc sê-ri
    }

    [Fact]
    public async Task SpecificIdentification_IssuesAtTheLotsOwnCost_ThroughTransfers_AndLandedCost()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(h, s, CostingMethod.MovingAverage, specific: true);
        var receipt = await PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 20, 3_000, h.Acc["AP"], new LotPick("A", 10), new LotPick("B", 10)));
        Assert.Equal([1_500m, 1_500m], await s.Db.StockLotEntries.OrderBy(e => e.Id).Select(e => e.Value!.Value).ToListAsync());
        await PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 2), In(fx.Item, 10, 4_000, h.Acc["AP"], new LotPick("C", 10)));

        // Bình quân kho sẽ là 7.000 / 30; đích danh lấy đúng giá lô C: 5 × 400 = 2.000.
        var issue = await PostAsync(h, s, StockDocumentType.Issue, fx.Wh, D(3, 3), Out(fx.Item, 5, h.Acc["COGS"], new LotPick("C", 5)));
        Assert.Equal(-2_000m, await ValueAsync(s, issue.Id));
        var explain = await s.Stock.ExplainIssueCostAsync(h.Auditor, issue.Id, 1);
        Assert.Equal((CostingMethod.SpecificIdentification, "Lô C", 400m), (explain.Method, explain.Layers.Single().ReceiptNumber, explain.UnitCost));

        // Chuyển 4 của lô A sang kho 2 mang giá 600; xuất ở kho 2 đúng giá đó.
        var transfer = await PostAsync(h, s, StockDocumentType.Transfer, fx.Wh, D(3, 4), new StockLineInput(fx.Item, 4, Lots: [new LotPick("A", 4)]), fx.Wh2);
        var lots = await s.Stock.LotStockAsync(h.Auditor, D(3, 31));
        Assert.Equal(600m, lots.Single(r => r.LotCode == "A" && r.WarehouseCode == "KHO2").Value);
        var issue2 = await PostAsync(h, s, StockDocumentType.Issue, fx.Wh2, D(3, 5), Out(fx.Item, 4, h.Acc["COGS"], new LotPick("A", 4)));
        Assert.Equal(-600m, await ValueAsync(s, issue2.Id));

        // Cước phân bổ 2.000 vào phiếu nhập đầu: hàng còn tồn của phiếu là lô A 6 và lô B 10 trên 20, phần đã xuất (lô A 4) vào giá vốn.
        h.Acc["FREIGHT"] = (await s.Setup.CreateAccountAsync(h.Admin, "FREIGHT", "Chi phí mua hàng (thử)")).Id;
        var v = await s.Engine.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, D(3, 10), D(3, 10), "Cước", [new(h.Acc["FREIGHT"], Side.Debit, 2_000), new(h.Acc["EQUITY"], Side.Credit, 2_000)]));
        await s.Engine.SubmitAsync(h.Preparer, v.Id); await s.Engine.ApproveAsync(h.Approver, v.Id); await s.Engine.PostAsync(h.Approver, v.Id);
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == v.Id && l.AccountId == h.Acc["FREIGHT"] select l.Id).SingleAsync();
        var svc = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var draft = await svc.SaveDraftAsync(h.Preparer, new LandedCostInput(D(3, 10), LandedCostBasis.Value, "Cước", [new(line, 2_000)], [new(receipt.Id, 1)]));
        await svc.PostAsync(h.Approver, draft.Id, (await svc.PreviewAsync(h.Approver, draft.Id)).Fingerprint, draft.RowVersion);
        lots = await s.Stock.LotStockAsync(h.Auditor, D(3, 31), fx.Wh);
        Assert.Equal((900m + 600m, 1_500m + 1_000m), (lots.Single(r => r.LotCode == "A").Value!.Value, lots.Single(r => r.LotCode == "B").Value!.Value));
        var later = await PostAsync(h, s, StockDocumentType.Issue, fx.Wh, D(3, 11), Out(fx.Item, 10, h.Acc["COGS"], new LotPick("B", 10)));
        Assert.Equal(-2_500m, await ValueAsync(s, later.Id));                                                                     // lô B mang theo phần cước của nó
        Assert.All(await s.Stock.ReconcileAsync(h.Auditor, D(12, 31)), r => Assert.Equal(0m, r.Difference));
        await LedgerInvariants.AssertAsync(s.Db);
        _ = transfer;
    }

    [Fact]
    public async Task Serials_AreUnique_HaveStatus_AndFullHistory()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(h, s, CostingMethod.Fifo, lot: false, serial: true, specific: true);
        var ap = h.Acc["AP"];
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 2, 2_000, ap, new LotPick("S1", 2)))));        // mỗi số một đơn vị
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 1.5m, 2_000, ap, new LotPick("S1", 1.5m)))));
        await PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 3, 3_000, ap, new LotPick("S1", 1), new LotPick("S2", 1), new LotPick("S3", 1)));
        Assert.Equal(ErrorCodes.DuplicateCode, await CodeOf(() => PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 2), In(fx.Item, 1, 1_500, ap, new LotPick("S1", 1)))));            // đang trong kho
        await PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 2), In(fx.Item, 1, 1_600, ap, new LotPick("S4", 1)));

        var sale = await PostAsync(h, s, StockDocumentType.Issue, fx.Wh, D(3, 3), Out(fx.Item, 1, h.Acc["COGS"], new LotPick("S4", 1)));
        Assert.Equal(-1_600m, await ValueAsync(s, sale.Id));                                                                       // đích danh, không theo FIFO (S1 trước)
        await PostAsync(h, s, StockDocumentType.Transfer, fx.Wh, D(3, 4), new StockLineInput(fx.Item, 1, Lots: [new LotPick("S2", 1)]), fx.Wh2);
        var back = await PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 6), In(fx.Item, 1, 1_600, ap, new LotPick("S4", 1)));   // khách trả lại

        var serials = await s.Stock.SerialsAsync(h.Auditor, fx.Item);
        Assert.Equal([("S1", SerialStatus.InStock, "KHO1"), ("S2", SerialStatus.InStock, "KHO2"), ("S3", SerialStatus.InStock, "KHO1"), ("S4", SerialStatus.Returned, "KHO1")],
            serials.Select(r => (r.SerialNumber, r.Status, r.WarehouseCode)));
        var history = await s.Stock.SerialHistoryAsync(h.Auditor, serials.Single(r => r.SerialNumber == "S4").LotId);
        Assert.Equal([(StockDocumentType.Receipt, 1m), (StockDocumentType.Issue, -1m), (StockDocumentType.Receipt, 1m)], history.Select(r => (r.Type, r.Quantity)));
        Assert.Equal([("KHO1", 1m), ("KHO1", -1m), ("KHO2", 1m)], (await s.Stock.SerialHistoryAsync(h.Auditor, serials.Single(r => r.SerialNumber == "S2").LotId)).Select(r => (r.WarehouseCode, r.Quantity)));

        await s.Stock.ReverseDocumentAsync(h.Approver, back.Id, D(3, 7), "Nhập nhầm");
        Assert.Equal(SerialStatus.Issued, (await s.Stock.SerialsAsync(h.Auditor, fx.Item, "S4")).Single().Status);
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("UPDATE stock_lot_entries SET quantity = 2"))).ToString());
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task InventoryCount_ByLot_AdjustsEachLot_EvenWhenTheItemTotalMatches()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(h, s, CostingMethod.MovingAverage);
        foreach (var (code, role) in new[] { ("THUA", InventoryCountService.SurplusRole), ("THIEU", InventoryCountService.ShortageRole) })
        {
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code + " (mã thử)")).Id;
            await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        }
        await PostAsync(h, s, StockDocumentType.Receipt, fx.Wh, D(3, 1), In(fx.Item, 50, 5_000, h.Acc["AP"], new LotPick("A", 30), new LotPick("B", 20)));
        var counts = new InventoryCountService(s.Db, s.Stock, s.Audit, h.Clock);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => counts.CreateAsync(h.Preparer, new InventoryCountInput(fx.Wh, D(3, 31), [new(fx.Item, 50, Lots: [new LotPick("A", 40)])], [new("Thủ kho", null, null)]))));
        // Tổng đếm vẫn 50 nhưng lô A còn 25, lô B 22, thêm lô C 3 chưa có trên sổ.
        var count = await counts.CreateAsync(h.Preparer, new InventoryCountInput(fx.Wh, D(3, 31), [new(fx.Item, 50, Lots: [new LotPick("A", 25), new LotPick("B", 22), new LotPick("C", 3, D(1, 1), new(2027, 1, 1))])], [new("Thủ kho", null, null)]));
        count = await counts.ConfirmAsync(h.Approver, count.Id, count.RowVersion);
        var docs = await counts.AdjustAsync(h.Preparer, count.Id, count.RowVersion, new InventoryCountAdjustInput());
        Assert.Equal(2, docs.Count);
        foreach (var d in docs) await s.Stock.PostDocumentAsync(h.Approver, d.Id);
        Assert.Equal([("A", 25m), ("B", 22m), ("C", 3m)], (await s.Stock.LotStockAsync(h.Auditor, D(3, 31), fx.Wh)).OrderBy(r => r.LotCode).Select(r => (r.LotCode, r.Quantity)));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
