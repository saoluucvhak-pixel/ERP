using Hak.Application.Accounting;
using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// L9 (chị chốt 31/12/2026; `docs/audit/2026-12-31-l9-noi-phieu-tra.md`): phiếu trả nguyên vật liệu của lệnh sản xuất nối vào dòng xuất gốc của cùng lệnh khi chia chi phí ghi sau
/// cho phiếu nhập. Phần lệnh đã trả lại kho không còn là "đã xuất cho lệnh": nằm trong kho thì nhận phần chênh vào giá trị tồn (lô của phiếu trả), đã xuất tiếp thì theo nơi nhận mới.
/// Ví dụ gốc: 1/3 nhập 100 tấn 1.000.000; 2/3 xuất 100 cho lệnh; 5/3 lệnh trả 40; 10/3 phân bổ cước 100.000 cho phiếu nhập 1/3 → 60.000 vào 154 của lệnh, 40.000 theo 40 tấn đã về kho.
/// </summary>
public partial class ProductionCostTests
{
    private sealed record L9Case(ProductionOrderService Orders, Guid Wh, ProductionOrder A, Guid Receipt, Guid Freight, Guid IssueA, Guid Return);

    /// <summary>Kho theo <paramref name="method"/> (bình quân tức thời là kho xưởng sẵn có). Bình quân cuối tháng: tính giá tháng 3 rồi mới trả được (phiếu trả cần giá xuất), nên trả ngày 5/4.</summary>
    private static async Task<L9Case> L9ReturnedAsync(Scope s, TestHost h, Fx fx, CostingMethod method, decimal returned = 40)
    {
        var wh = fx.Wh;
        if (method != CostingMethod.MovingAverage)
        {
            wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO-L9", "Kho nguyên liệu L9")).Id;
            await s.Stock.SetCostingPolicyAsync(h.Admin, wh, method, D(1, 1), "QĐ test");
        }
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, fx.Chip, [new(fx.Log, 1, 0)], null);
        var receipt = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh, D(3, 1), D(3, 1), "Nhập gỗ mua",
            [new StockLineInput(fx.Log, 100, 1_000_000, h.Acc["AP"])], PartnerId: h.Partner["NCC01"]));
        await s.Stock.PostDocumentAsync(h.Approver, receipt.Id);
        var freight = await L9FreightAsync(s, h);

        var a = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(fx.Chip, fx.Object, wh, 100, D(3, 2)));
        await orders.ReleaseAsync(h.Approver, a.Id);
        var issue = await orders.CreateIssueAsync(h.Preparer, a.Id, null, D(3, 2));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        if (method == CostingMethod.MonthlyAverage) await s.Stock.RunMonthlyCostingAsync(h.Approver, wh, fx.March);
        if (returned == 0) return new L9Case(orders, wh, a, receipt.Id, freight, await IssueMoveAsync(s, issue.Id), Guid.Empty);
        var back = await orders.CreateReturnAsync(h.Preparer, a.Id, [new(fx.Log, returned)], method == CostingMethod.MonthlyAverage ? D(4, 5) : D(3, 5));
        Assert.Equal(1_000_000m * returned / 100, Assert.Single(back.Lines).Amount);       // giá phiếu trả: bình quân phần lệnh đang giữ
        await s.Stock.PostDocumentAsync(h.Approver, back.Id);
        return new L9Case(orders, wh, a, receipt.Id, freight, await IssueMoveAsync(s, issue.Id), await s.Db.StockMovements.Where(m => m.DocumentId == back.Id).Select(m => m.Id).SingleAsync());
    }

    /// <summary>Chứng từ cước 100.000 ngày 1/3 (Nợ chi phí mua, Có vốn), trả về dòng Nợ để phân bổ.</summary>
    private static async Task<Guid> L9FreightAsync(Scope s, TestHost h)
    {
        h.Acc["FREIGHT"] = (await s.Setup.CreateAccountAsync(h.Admin, "FREIGHT", "Chi phí mua hàng (thử)")).Id;
        var v = await s.Engine.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Cước chở gỗ",
            [new(h.Acc["FREIGHT"], Side.Debit, 100_000), new(h.Acc["EQUITY"], Side.Credit, 100_000)]));
        await s.Engine.SubmitAsync(h.Preparer, v.Id);
        await s.Engine.ApproveAsync(h.Approver, v.Id);
        await s.Engine.PostAsync(h.Approver, v.Id);
        return await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == v.Id && l.AccountId == h.Acc["FREIGHT"] select l.Id).SingleAsync();
    }

    private static async Task<Guid> IssueMoveAsync(Scope s, Guid doc) => await s.Db.StockMovements.Where(m => m.DocumentId == doc && m.Quantity < 0).Select(m => m.Id).SingleAsync();

    private static async Task<LandedCost> L9LandAsync(Scope s, TestHost h, L9Case c, DateOnly d) => await LandAsync(s, h, d, c.Receipt, c.Freight, 100_000);

    /// <summary>Phần đã xuất của bảng phân bổ ghi vào từng dòng xuất (số tiền, số lượng).</summary>
    private static async Task<Dictionary<Guid, (decimal Amount, decimal Quantity)>> L9IssuedAsync(Scope s, Guid source)
        => (await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == source).ToListAsync()).GroupBy(a => a.IssueMovementId)
            .ToDictionary(g => g.Key, g => (g.Sum(a => a.Amount), g.Where(a => a.Amount > 0).Sum(a => a.Quantity)));

    private static async Task L9BalancedAsync(Scope s, TestHost h)
    {
        Assert.All(await s.Stock.ReconcileAsync(h.Auditor, D(12, 31)), r => Assert.Equal(0m, r.Difference));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// (a) Ví dụ gốc, bình quân tức thời: 60.000 vào 154 của lệnh (dòng xuất, 60 tấn), 40.000 vào tồn kho trên lô của phiếu trả. Thẻ giá thành, phần còn trả được 660.000;
    /// hoàn thành lệnh thì giá thành 660.000 và 154 về 0. Trước L9: cả 100.000 vào 154, lô phiếu trả không nhận gì.
    /// </summary>
    [Fact]
    public async Task L9_FreightAfterAMaterialReturn_SplitsBetweenTheOrderAndTheReturnedStock()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage);
        Assert.Equal((600_000m, 400_000m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"])));

        var landed = await L9LandAsync(s, h, c, D(3, 10));

        Assert.Equal(40_000m, Assert.Single(landed.Targets).InventoryPart);
        Assert.Equal((60_000m, 60m), Assert.Single(await L9IssuedAsync(s, landed.Id)).Value);
        Assert.Equal(c.IssueA, Assert.Single(await L9IssuedAsync(s, landed.Id)).Key);
        var held = Assert.Single(await s.Db.StockValueAdjustments.AsNoTracking().Where(a => a.SourceInvoiceId == landed.Id).ToListAsync());
        Assert.Equal((c.Return, 40_000m), (held.TargetMovementId, held.Value));
        Assert.Equal((660_000m, 440_000m, 0m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"]), await BalanceAsync(s, h.Acc["COGS"])));
        Assert.Equal(660_000m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);
        var left = Assert.Single(await c.Orders.ReturnableAsync(h.Auditor, c.A.Id));
        Assert.Equal((60m, 660_000m), (left.Quantity, left.Value));
        await L9BalancedAsync(s, h);

        var done = await c.Orders.CompleteAsync(h.Approver, c.A.Id, 100, D(3, 20));
        Assert.Equal(660_000m, done.TotalCost);
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["WIP"]));
        await L9BalancedAsync(s, h);
    }

    /// <summary>
    /// (b), (e) FIFO: hàng trả lại (lớp 5/3) xuất tiếp cho lệnh B đang chạy ngày 7/3, trước lớp nhập 6/3, rồi mới có cước: 60.000 vào lệnh A, 40.000 vào 154 của lệnh B, không còn gì trong kho.
    /// </summary>
    [Fact]
    public async Task L9_Fifo_ReturnedGoodsIssuedToAnotherRunningOrder_CarryTheirFreightThere()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.Fifo);
        await PostDocAsync(s, h, StockDocumentType.Receipt, c.Wh, fx.Log, 50, 600_000, h.Acc["EQUITY"], D(3, 6));
        var (b, issueB) = await L9SecondOrderAsync(s, h, fx, c, 40, D(3, 7));
        Assert.Equal(400_000m, (await c.Orders.CostSheetAsync(h.Auditor, b.Id)).MaterialCost);      // FIFO: lấy trọn lớp phiếu trả

        var landed = await L9LandAsync(s, h, c, D(3, 10));

        Assert.Equal(0m, Assert.Single(landed.Targets).InventoryPart);
        var issued = await L9IssuedAsync(s, landed.Id);
        Assert.Equal((60_000m, 60m), issued[c.IssueA]);
        Assert.Equal((40_000m, 40m), issued[issueB]);
        Assert.Equal(660_000m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);
        Assert.Equal(440_000m, (await c.Orders.CostSheetAsync(h.Auditor, b.Id)).MaterialCost);
        Assert.Equal(1_100_000m, await BalanceAsync(s, h.Acc["WIP"]));
        Assert.Equal(600_000m, await BalanceAsync(s, h.Acc["RAW"]));      // lớp 6/3 không nhận cước
        await L9BalancedAsync(s, h);
    }

    /// <summary>
    /// (e) Bình quân tức thời, cùng dữ liệu với ca FIFO: lệnh B lấy 40 trong 90 tấn đang có (40 tấn trả lại + 50 tấn nhập 6/3), nên chỉ 40/90 lô phiếu trả theo sang B:
    /// 60.000 lệnh A, 17.778 lệnh B, 22.222 ở lại trên lô phiếu trả.
    /// </summary>
    [Fact]
    public async Task L9_MovingAverage_ReturnedGoodsMixWithNewStock_SplitByAverageConsumption()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage);
        await PostDocAsync(s, h, StockDocumentType.Receipt, c.Wh, fx.Log, 50, 600_000, h.Acc["EQUITY"], D(3, 6));
        var (_, issueB) = await L9SecondOrderAsync(s, h, fx, c, 40, D(3, 7));

        var landed = await L9LandAsync(s, h, c, D(3, 10));

        Assert.Equal(22_222m, Assert.Single(landed.Targets).InventoryPart);
        var issued = await L9IssuedAsync(s, landed.Id);
        Assert.Equal(60_000m, issued[c.IssueA].Amount);
        Assert.Equal(17_778m, issued[issueB].Amount);
        Assert.Equal(c.Return, Assert.Single(await s.Db.StockValueAdjustments.AsNoTracking().Where(a => a.SourceInvoiceId == landed.Id).ToListAsync()).TargetMovementId);
        await L9BalancedAsync(s, h);
    }

    /// <summary>(e) Bình quân cuối tháng: xuất 2/3, tính giá tháng 3, trả 40 ngày 5/4, cước 10/4 → 60.000 vào 154, 40.000 vào lô phiếu trả (tháng 4 chưa tính giá).</summary>
    [Fact]
    public async Task L9_MonthlyAverage_FreightAfterAMaterialReturn_SplitsBetweenTheOrderAndTheReturnedStock()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MonthlyAverage);

        var landed = await L9LandAsync(s, h, c, D(4, 10));

        Assert.Equal(40_000m, Assert.Single(landed.Targets).InventoryPart);
        Assert.Equal((60_000m, 60m), (await L9IssuedAsync(s, landed.Id))[c.IssueA]);
        Assert.Equal(c.Return, Assert.Single(await s.Db.StockValueAdjustments.AsNoTracking().Where(a => a.SourceInvoiceId == landed.Id).ToListAsync()).TargetMovementId);
        Assert.Equal((660_000m, 440_000m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"])));
        Assert.Equal(660_000m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);
        await L9BalancedAsync(s, h);
    }

    /// <summary>(c) Hàng trả lại rồi bán (xuất vào giá vốn) trước khi có cước: 60.000 vào 154 của lệnh, 40.000 vào giá vốn.</summary>
    [Fact]
    public async Task L9_ReturnedGoodsSold_TakeTheirFreightToCogs()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage);
        await PostDocAsync(s, h, StockDocumentType.Issue, c.Wh, fx.Log, 40, null, h.Acc["COGS"], D(3, 7));

        var landed = await L9LandAsync(s, h, c, D(3, 10));

        Assert.Equal(0m, Assert.Single(landed.Targets).InventoryPart);
        Assert.Equal((660_000m, 440_000m, 0m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["COGS"]), await BalanceAsync(s, h.Acc["RAW"])));
        Assert.Equal(60_000m, (await L9IssuedAsync(s, landed.Id))[c.IssueA].Amount);
        Assert.Equal(660_000m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);
        await L9BalancedAsync(s, h);
    }

    /// <summary>
    /// (d) Đảo bảng phân bổ (L8) sau khi 30 trong 40 tấn đã về kho được xuất tiếp cho lệnh B (12/3, sau cước): lệnh A trừ 60.000 (dòng âm của phần đã ghi), lệnh B trừ 30.000
    /// (Có 154, dòng âm vào phiếu xuất của B), tồn kho trừ 10.000 trên lô phiếu trả. Thẻ giá thành A 600.000, B 300.000.
    /// </summary>
    [Fact]
    public async Task L9_ReversingTheFreight_TakesItBackFromTheOrderTheReturnedStockAndTheNextOrder()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        var (b, issueB) = await L9SecondOrderAsync(s, h, fx, c, 30, D(3, 12));
        Assert.Equal(330_000m, (await c.Orders.CostSheetAsync(h.Auditor, b.Id)).MaterialCost);      // 30 × 440.000/40

        await new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).ReverseAsync(h.Approver, landed.Id, D(3, 15), "Cước tính nhầm", landed.RowVersion);

        var issued = await L9IssuedAsync(s, landed.Id);
        Assert.Equal(0m, issued[c.IssueA].Amount);
        Assert.Equal(-30_000m, issued[issueB].Amount);
        Assert.Equal((600_000m, 300_000m), ((await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost, (await c.Orders.CostSheetAsync(h.Auditor, b.Id)).MaterialCost));
        Assert.Equal((900_000m, 100_000m, 0m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"]), await BalanceAsync(s, h.Acc["COGS"])));
        var back = (await s.Db.StockValueAdjustments.AsNoTracking().Where(a => a.SourceInvoiceId == landed.Id).ToListAsync()).Where(a => a.TargetMovementId == c.Return).Sum(a => a.Value);
        Assert.Equal(30_000m, back);      // +40.000 lúc ghi, −10.000 lúc đảo
        await L9BalancedAsync(s, h);
    }

    /// <summary>
    /// (f) Lệnh không có phiếu trả giữ nguyên kết quả: lệnh A nhận 50 tấn, không trả; lệnh B nhận 50 tấn, trả 20. Cước 100.000: A 50.000 như trước L9, B 30.000, 20.000 vào lô phiếu trả của B.
    /// Một lệnh xuất hết, không trả: cả 100.000 vào 154 như cũ.
    /// </summary>
    [Fact]
    public async Task L9_OrdersWithoutReturns_KeepTheirShare()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, fx.Chip, [new(fx.Log, 1, 0)], null);
        var receipt = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 1), D(3, 1), "Nhập gỗ mua",
            [new StockLineInput(fx.Log, 100, 1_000_000, h.Acc["AP"])], PartnerId: h.Partner["NCC01"]));
        await s.Stock.PostDocumentAsync(h.Approver, receipt.Id);
        var freight = await L9FreightAsync(s, h);
        async Task<(ProductionOrder, Guid)> Order(decimal qty)
        {
            var o = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(fx.Chip, fx.Object, fx.Wh, qty, D(3, 2)));
            await orders.ReleaseAsync(h.Approver, o.Id);
            var doc = await orders.CreateIssueAsync(h.Preparer, o.Id, [new(fx.Log, qty)], D(3, 2));
            await s.Stock.PostDocumentAsync(h.Approver, doc.Id);
            return (o, await IssueMoveAsync(s, doc.Id));
        }
        var (_, issueA) = await Order(50);
        var (b, issueB) = await Order(50);
        var back = await orders.CreateReturnAsync(h.Preparer, b.Id, [new(fx.Log, 20)], D(3, 5));
        await s.Stock.PostDocumentAsync(h.Approver, back.Id);
        var ret = await s.Db.StockMovements.Where(m => m.DocumentId == back.Id).Select(m => m.Id).SingleAsync();

        var landed = await LandAsync(s, h, D(3, 10), receipt.Id, freight, 100_000);

        Assert.Equal(20_000m, Assert.Single(landed.Targets).InventoryPart);
        var issued = await L9IssuedAsync(s, landed.Id);
        Assert.Equal((50_000m, 50m), issued[issueA]);
        Assert.Equal((30_000m, 30m), issued[issueB]);
        Assert.Equal(ret, Assert.Single(await s.Db.StockValueAdjustments.AsNoTracking().Where(a => a.SourceInvoiceId == landed.Id).ToListAsync()).TargetMovementId);
        await L9BalancedAsync(s, h);
    }

    /// <summary>(f) Lệnh xuất hết, không trả (kho FIFO): cả 100.000 vào 154 của lệnh, không có gì vào tồn kho, như trước L9.</summary>
    [Fact]
    public async Task L9_OrderWithoutReturn_TakesTheWholeFreightAsBefore()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.Fifo, returned: 0);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        Assert.Equal(0m, Assert.Single(landed.Targets).InventoryPart);
        Assert.Equal((100_000m, 100m), Assert.Single(await L9IssuedAsync(s, landed.Id)).Value);
        Assert.Equal(1_100_000m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);
        await L9BalancedAsync(s, h);
    }

    private static async Task<(ProductionOrder Order, Guid Issue)> L9SecondOrderAsync(Scope s, TestHost h, Fx fx, L9Case c, decimal qty, DateOnly d)
    {
        var b = await c.Orders.CreateAsync(h.Preparer, new ProductionOrderInput(fx.Chip, fx.Object, c.Wh, qty, d));
        await c.Orders.ReleaseAsync(h.Approver, b.Id);
        var doc = await c.Orders.CreateIssueAsync(h.Preparer, b.Id, [new(fx.Log, qty)], d);
        await s.Stock.PostDocumentAsync(h.Approver, doc.Id);
        return (b, await IssueMoveAsync(s, doc.Id));
    }
}
