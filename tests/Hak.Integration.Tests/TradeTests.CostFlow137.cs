using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>V13.7 mục 21.3, 21.4: từng lớp giá vốn, chênh lệch giá không chia hai lần, giá thành từng phiếu và đảo giá thành. Mọi số là số minh họa.</summary>
public partial class TradeTests
{
    private static async Task<Guid> Warehouse137Async(Fx fx, string code, CostingMethod method)
    {
        var id = (await fx.S.Stock.CreateWarehouseAsync(fx.H.Admin, code, code)).Id;
        await fx.S.Stock.SetCostingPolicyAsync(fx.H.Admin, id, method, D(1, 1), "QĐ test");
        return id;
    }

    private static async Task<StockDocument> Move137Async(Fx fx, StockDocumentType type, Guid wh, decimal qty, decimal? value, DateOnly d, string counter = "GRNI", Guid? to = null, Guid? item = null)
        => await fx.S.Stock.PostDocumentAsync(fx.H.Approver, (await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(type, wh, d, d, type.ToString(),
            [new StockLineInput(item ?? fx.Add, qty, value, type == StockDocumentType.Transfer ? null : fx.A(counter))], PartnerId: counter == "GRNI" ? fx.H.Partner["NCC01"] : null, ToWarehouseId: to))).Id);

    private static async Task Reconciled137Async(Fx fx)
    {
        Assert.All(await fx.S.Stock.ReconcileAsync(fx.H.Auditor, D(12, 31)), r => Assert.Equal(0m, r.Difference));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>GV-A: đảo phiếu xuất trả hàng về đúng lớp cũ, đúng thứ tự; giá đích thứ hai không đổi thành giá của lô sau.</summary>
    [Fact]
    public async Task GvA_ReversingAFifoIssue_PutsTheLayersBackInTheirOldOrder()
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-FIFO", CostingMethod.Fifo);
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 2_000, D(3, 2));
        var wrong = await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 3), "COGS");
        await fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, wrong.Id, D(3, 3), "Xuất nhầm");
        // Một lần xuất ăn qua hai lớp rồi đảo: lớp B còn dở được gộp lại, A đứng trước B.
        var both = await Move137Async(fx, StockDocumentType.Issue, k, 13, null, D(3, 4), "COGS");
        Assert.Equal(1_600m, await IssueValue(fx, both));
        await fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, both.Id, D(3, 4), "Xuất nhầm");
        var issue = await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 5), "COGS");
        Assert.Equal(1_000m, await IssueValue(fx, issue));
        Assert.Equal(2_000m, await fx.Bal("INV"));
        Assert.Equal(10m, Assert.Single((await fx.S.Stock.ExplainIssueCostAsync(fx.H.Auditor, issue.Id, 1)).Layers).Quantity);
        await Reconciled137Async(fx);
    }

    /// <summary>GV-A: đảo phiếu nhập B khi lô A còn nguyên phải gỡ đúng lô B; chuyển kho rồi đảo cũng vậy ở cả hai kho.</summary>
    [Fact]
    public async Task GvA_ReversingAFifoReceiptOrTransfer_RemovesItsOwnLayer()
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-FIFO", CostingMethod.Fifo);
        var to = await Warehouse137Async(fx, "K-NHAN", CostingMethod.Fifo);
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        var b = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 2_000, D(3, 2));
        await fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, b.Id, D(3, 2), "Nhập nhầm");
        await Move137Async(fx, StockDocumentType.Receipt, to, 10, 3_000, D(3, 3));
        var moved = await Move137Async(fx, StockDocumentType.Transfer, k, 6, null, D(3, 4), to: to);
        await fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, moved.Id, D(3, 4), "Chuyển nhầm");
        Assert.Equal(1_000m, await IssueValue(fx, await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 5), "COGS")));
        Assert.Equal(3_000m, await IssueValue(fx, await Move137Async(fx, StockDocumentType.Issue, to, 10, null, D(3, 5), "COGS")));
        Assert.Equal(0m, await fx.Bal("INV"));
        await Reconciled137Async(fx);
    }

    /// <summary>GV-A: sổ cũ đã tính giá theo thứ tự xếp lại cuối hàng đợi thì giữ nguyên cách đọc lại, nếu không phiếu xuất sau lấy giá của lô không còn trong sổ.</summary>
    [Fact]
    public void GvA_ReversalsBookedBeforeTheFix_KeepTheirOldOrder()
    {
        CostedMovement[] old = [new(1, 10, 1_000), new(2, 10, 2_000), new(3, -10, -1_000), new(4, 10, 1_000), new(5, -10, -2_000)];
        Assert.Equal(1_000m, CostingCalculator.Fifo(old, 10, 0).Value);
        CostedMovement[] now = [new(1, 10, 1_000), new(2, 10, 2_000), new(3, -10, -1_000), new(4, 10, 1_000, ReversesSequence: 3), new(5, -10, -1_000)];
        Assert.Equal(2_000m, CostingCalculator.Fifo(now, 10, 0).Value);
    }

    /// <summary>GV-C: phiếu xuất còn chờ giá chưa phải hàng đã có giá vốn. Chênh lệch hóa đơn cùng tháng vào hết giá trị tháng rồi chia một lần khi tính giá: 660 và 440, không phải 684 và 416.</summary>
    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task GvC_MonthlyAverage_SharesAPriceDifferenceOnlyOnce(bool issueBeforeInvoice)
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-MON", CostingMethod.MonthlyAverage);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        if (issueBeforeInvoice) await Move137Async(fx, StockDocumentType.Issue, k, 6, null, D(3, 5), "COGS");
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "GVC", new InvoiceLineInput(110, r.Id, 1)));
        var warn = Assert.Single(await fx.Inv.PriceDifferencesAsync(fx.H.Approver, inv.Id));
        Assert.Equal((100m, 0m), (warn.InventoryPart, warn.CogsPart));
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, acknowledgePriceDifferences: true);
        if (!issueBeforeInvoice) await Move137Async(fx, StockDocumentType.Issue, k, 6, null, D(3, 12), "COGS");
        var march = await fx.S.Db.AccountingPeriods.SingleAsync(p => p.StartDate == D(3, 1));
        await fx.S.Stock.RunMonthlyCostingAsync(fx.H.Approver, k, march.Id);
        Assert.Equal((660m, 440m), (await fx.Bal("COGS"), await fx.Bal("INV")));

        // Đảo hóa đơn sau khi đã tính giá tháng: 40 thuộc hàng còn tồn, 60 trả lại giá vốn.
        await fx.Inv.ReverseAsync(fx.H.Approver, inv.Id, D(4, 2), "Sai giá");
        Assert.Equal((600m, 400m), (await fx.Bal("COGS"), await fx.Bal("INV")));
        await Reconciled137Async(fx);
    }

    /// <summary>GV-C: hóa đơn đến sau khi tháng xuất đã tính giá, hoặc tháng xuất chưa tính giá nhưng hóa đơn ghi tháng sau: phần đã xuất vào giá vốn một lần.</summary>
    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task GvC_MonthlyAverage_InvoiceInTheNextMonth(bool costedFirst)
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-MON", CostingMethod.MonthlyAverage);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Issue, k, 6, null, D(3, 5), "COGS");
        var march = await fx.S.Db.AccountingPeriods.SingleAsync(p => p.StartDate == D(3, 1));
        if (costedFirst) await fx.S.Stock.RunMonthlyCostingAsync(fx.H.Approver, k, march.Id);
        var input = Purchase(fx, "GVC2", new InvoiceLineInput(110, r.Id, 1)) with { InvoiceDate = D(4, 5), PostingDate = D(4, 5) };
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, input);
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, acknowledgePriceDifferences: true);
        if (!costedFirst) await fx.S.Stock.RunMonthlyCostingAsync(fx.H.Approver, k, march.Id);
        Assert.Equal((660m, 440m), (await fx.Bal("COGS"), await fx.Bal("INV")));
        await Reconciled137Async(fx);
    }

    /// <summary>GV-D (chị chốt 25/12/2026): kho bình quân nhập 10 giá 100 và 10 giá 200, xuất 10. Mỗi lần nhập coi như còn 5; hai hóa đơn chênh 100 và 200 ra đúng giá bình quân như thể hóa đơn đúng giá từ đầu.</summary>
    [Fact]
    public async Task GvD_MovingAverage_EachReceiptKeepsTheShareLeftInTheWarehouse()
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-BQ", CostingMethod.MovingAverage);
        var a = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        var b = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 2_000, D(3, 2));
        await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 3), "COGS");
        Assert.Equal((1_500m, 1_500m), (await fx.Bal("COGS"), await fx.Bal("INV")));
        async Task<Guid> InvoiceAsync(string no, Guid receipt, decimal price)
        {
            var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, no, new InvoiceLineInput(price, receipt, 1)));
            var warn = Assert.Single(await fx.Inv.PriceDifferencesAsync(fx.H.Approver, inv.Id));
            Assert.Equal((5m, warn.Difference / 2, warn.Difference / 2), (warn.QuantityInStock, warn.InventoryPart, warn.CogsPart));
            await fx.Inv.PostAsync(fx.H.Approver, inv.Id, acknowledgePriceDifferences: true);
            return inv.Id;
        }
        var first = await InvoiceAsync("GVD1", a.Id, 110);
        await InvoiceAsync("GVD2", b.Id, 220);
        Assert.Equal((1_650m, 1_650m), (await fx.Bal("COGS"), await fx.Bal("INV")));
        await Reconciled137Async(fx);

        // Xuất tiếp nửa số còn lại rồi đảo hóa đơn đầu: phần chênh 50 trong tồn chia đôi, còn 25 gỡ khỏi kho, 25 trả lại giá vốn.
        await Move137Async(fx, StockDocumentType.Issue, k, 5, null, D(3, 20), "COGS");
        await fx.Inv.ReverseAsync(fx.H.Approver, first, D(3, 25), "Sai giá");
        Assert.Equal((2_400m, 800m), (await fx.Bal("COGS"), await fx.Bal("INV")));
        await Reconciled137Async(fx);
    }

    // ------------------------------------------------------------------ giá thành

    private static async Task<(ProductionCostService Svc, Guid Object, Guid Wh, Guid March)> Costing137Async(Fx fx)
    {
        var (h, s) = (fx.H, fx.S);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Dở dang (thử)")).Id;
        var svc = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var obj = await svc.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", fx.Add, h.Acc["WIP"], 100));
        return (svc, obj.Id, await Warehouse137Async(fx, "K-TP", CostingMethod.Fifo), await s.Db.AccountingPeriods.Where(p => p.StartDate == D(3, 1)).Select(p => p.Id).SingleAsync());
    }

    private static Task Cost137Async(Fx fx, decimal amount, DateOnly d)
        => fx.H.PostedAsync(fx.S, new Hak.Application.Accounting.VoucherInput(Hak.Domain.Vouchers.VoucherTypes.General, d, d, "Chi phí sản xuất",
            [new(fx.A("WIP"), Hak.Domain.Vouchers.Side.Debit, amount), new(fx.A("EQUITY"), Hak.Domain.Vouchers.Side.Credit, amount)]));

    /// <summary>GT-A: phần lẻ dưới một đồng bị từ chối trước khi chia, và phép chia luôn dừng. Chạy có giới hạn thời gian.</summary>
    [Fact]
    public async Task GtA_FractionBelowTheSmallestUnit_IsRefused_AndSpreadAlwaysStops()
    {
        var odd = Task.Run(() => ProductionCostService.Spread(10.5m, [1m], 0));
        Assert.True(await Task.WhenAny(odd, Task.Delay(3_000)) == odd, "Phép chia không dừng");
        Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<DomainException>(() => odd)).Code);
        Assert.Equal([4m, 3m, 3m], ProductionCostService.Spread(10, [1, 1, 1], 0));
        Assert.Equal([-4m, -3m, -3m], ProductionCostService.Spread(-10, [1, 1, 1], 0));
        Assert.Equal([0m, 0m], ProductionCostService.Spread(0, [0, 0], 0));
        Assert.Empty(ProductionCostService.Spread(0, [], 0));
        Assert.Equal(ErrorCodes.ValidationFailed, Assert.Throws<DomainException>(() => ProductionCostService.Spread(5, [0, 0], 0)).Code);

        using var fx = await SetupAsync();
        var (svc, obj, wh, march) = await Costing137Async(fx);
        await Cost137Async(fx, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, wh, 1, 900, D(3, 10), "WIP");
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.PreviewAsync(fx.H.Auditor, obj, march, 89.5m)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.RunAsync(fx.H.Approver, obj, march, 89.5m, "x")));
        Assert.Equal(ErrorCodes.AmountNotPositive, await CodeOf(() => svc.PreviewAsync(fx.H.Auditor, obj, march, -1)));
    }

    /// <summary>GT-B: hai phiếu giá tạm 80 và 120, giá thành cả kỳ 200: mỗi phiếu phải về 100 dù chênh lệch tổng bằng 0, và phiếu đã bán trả 20 vào giá vốn.</summary>
    [Fact]
    public async Task GtB_ZeroTotalDifference_StillBringsEachReceiptToTheActualUnitCost()
    {
        using var fx = await SetupAsync();
        var (svc, obj, wh, march) = await Costing137Async(fx);
        await Cost137Async(fx, 200, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, wh, 1, 80, D(3, 10), "WIP");
        await Move137Async(fx, StockDocumentType.Receipt, wh, 1, 120, D(3, 11), "WIP");
        await Move137Async(fx, StockDocumentType.Issue, wh, 1, null, D(3, 12), "COGS");
        var run = await svc.RunAsync(fx.H.Approver, obj, march, 0, "Không còn dở dang");
        Assert.Equal((0m, 100m, 100m, 0m), (run.Difference, await fx.Bal("COGS"), await fx.Bal("INV"), await fx.Bal("WIP")));
        await Reconciled137Async(fx);
        await svc.ReverseAsync(fx.H.Approver, run.Id, "Tính lại");
        Assert.Equal((80m, 120m, 0m), (await fx.Bal("COGS"), await fx.Bal("INV"), await fx.Bal("WIP")));
        await Reconciled137Async(fx);
    }

    /// <summary>GT-D: nhập 10 giá 100, giá thành tăng 100, bán 6 giá 110 rồi hủy giá thành: tồn về 400, giá vốn về 600, dở dang nhận lại đúng 100. Bán hết cũng vậy.</summary>
    [Theory]
    [InlineData(6, 400, 600), InlineData(10, 0, 1_000)]
    public async Task GtD_ReversingTheCostRun_AfterTheGoodsWereIssued_RestoresStockAndCogsTogether(int sold, int stock, int cogs)
    {
        using var fx = await SetupAsync();
        var (svc, obj, wh, march) = await Costing137Async(fx);
        await Cost137Async(fx, 1_100, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, wh, 10, 1_000, D(3, 10), "WIP");
        var run = await svc.RunAsync(fx.H.Approver, obj, march, 0, "Không còn dở dang");
        await Move137Async(fx, StockDocumentType.Issue, wh, sold, null, D(3, 31), "COGS");
        Assert.Equal(110m * sold, await fx.Bal("COGS"));
        await svc.ReverseAsync(fx.H.Approver, run.Id, "Sai dở dang");
        Assert.Equal((stock, cogs, 100m), (await fx.Bal("INV"), await fx.Bal("COGS"), await fx.Bal("WIP")));
        await Reconciled137Async(fx);
        // Chạy lại cùng đầu vào cho đúng kết quả cũ, không cộng thêm.
        await svc.RunAsync(fx.H.Approver, obj, march, 0, "Không còn dở dang");
        Assert.Equal((110m * (10 - sold), 110m * sold, 0m), (await fx.Bal("INV"), await fx.Bal("COGS"), await fx.Bal("WIP")));
        await Reconciled137Async(fx);
    }

    /// <summary>GT-C, GT-E: bảng xem trước kèm từng nguồn chi phí, cộng đúng số dư dở dang. Nguồn đổi sau khi xem thì không ghi, kể cả khi tổng không đổi.</summary>
    [Fact]
    public async Task GtC_RunIsRefused_WhenTheCostsChangedAfterThePreview_EvenWithTheSameTotal()
    {
        using var fx = await SetupAsync();
        var (svc, obj, wh, march) = await Costing137Async(fx);
        await Cost137Async(fx, 100, D(2, 20));
        await Cost137Async(fx, 620, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, wh, 12, 600, D(3, 10), "WIP");
        var seen = await svc.PreviewAsync(fx.H.Auditor, obj, march, 0);
        Assert.Equal((720m, 60m, 120m), (seen.ActualCost, seen.UnitCost, seen.Difference));
        Assert.Equal([(CostSourceKind.Opening, 100m), (CostSourceKind.OtherCost, 620m), (CostSourceKind.Output, -600m)], seen.Sources.Select(x => (x.Kind, x.Amount)).ToArray());
        Assert.Equal(seen.WipBalanceBefore, seen.Sources.Sum(x => x.Amount));
        var line = Assert.Single(seen.Receipts);
        Assert.Equal((600m, 720m, 120m), (line.Value, line.Target, line.Adjustment));

        await Cost137Async(fx, 120, D(3, 15));
        var changed = await Assert.ThrowsAsync<DomainException>(() => svc.RunAsync(fx.H.Approver, obj, march, 0, "x", seen.Fingerprint));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, changed.Code);
        Assert.Contains("840", changed.Message);
        // Cùng tổng 840 nhưng cơ cấu khác: giảm một khoản 50, thêm một khoản 50.
        var second = await svc.PreviewAsync(fx.H.Auditor, obj, march, 0);
        await fx.H.PostedAsync(fx.S, new Hak.Application.Accounting.VoucherInput(Hak.Domain.Vouchers.VoucherTypes.General, D(3, 16), D(3, 16), "Thu hồi phế liệu",
            [new(fx.A("EQUITY"), Hak.Domain.Vouchers.Side.Debit, 50), new(fx.A("WIP"), Hak.Domain.Vouchers.Side.Credit, 50)]));
        await Cost137Async(fx, 50, D(3, 16));
        var third = await svc.PreviewAsync(fx.H.Auditor, obj, march, 0);
        Assert.Equal((second.ActualCost, 840m), (third.ActualCost, third.ActualCost));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => svc.RunAsync(fx.H.Approver, obj, march, 0, "x", second.Fingerprint)));
        fx.S.Db.ChangeTracker.Clear();
        var run = await svc.RunAsync(fx.H.Approver, obj, march, 0, "x", third.Fingerprint);
        Assert.Equal((840m, 70m), (run.ActualCost, run.UnitCost));
        var basis = System.Text.Json.JsonSerializer.Deserialize<ProductionCostBasis>(run.ResultJson!)!;
        Assert.Equal((-50m, 840m), (basis.Sources.Single(x => x.Kind == CostSourceKind.OtherCredit).Amount, basis.Receipts.Single().Target));
        await Reconciled137Async(fx);
    }
}
