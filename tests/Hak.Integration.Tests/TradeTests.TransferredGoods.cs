using Hak.Application.Trade;
using Hak.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>GV-B (chị chốt 25/12/2026): chênh giá hóa đơn mua đi theo hàng sang kho nhận, chỉ phần đã xuất hẳn vào giá vốn. Mọi số là số minh họa.</summary>
public partial class TradeTests
{
    private static async Task<decimal> StockValueAsync(Fx fx, Guid warehouse, DateOnly? to = null)
        => (await fx.S.Stock.SummaryAsync(fx.H.Auditor, D(1, 1), to ?? D(12, 31), warehouse)).Sum(r => r.ClosingValue);

    private static async Task<(Domain.Trade.CommercialInvoice Invoice, PriceDifferenceWarning Warning)> InvoiceAsync(Fx fx, string no, Guid receipt, decimal price, DateOnly? date = null)
    {
        var input = Purchase(fx, no, new InvoiceLineInput(price, receipt, 1));
        if (date is { } d) input = input with { InvoiceDate = d, PostingDate = d };
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, input);
        var warn = Assert.Single(await fx.Inv.PriceDifferencesAsync(fx.H.Approver, inv.Id));
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, acknowledgePriceDifferences: true);
        return (inv, warn);
    }

    /// <summary>Nhập 10, chuyển 6, bán 2 ở kho nhận, chênh 100: tồn 80 (kho nhập 40, kho nhận 40), giá vốn 20. Đảo hóa đơn sau khi bán hết ở kho nhận thì chỉ gỡ phần còn ở kho nhập.</summary>
    [Fact]
    public async Task GvB_PriceDifference_FollowsTheGoodsIntoTheReceivingWarehouse()
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-NHAP", CostingMethod.Fifo);
        var to = await Warehouse137Async(fx, "K-NHAN", CostingMethod.Fifo);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Transfer, k, 6, null, D(3, 2), to: to);
        await Move137Async(fx, StockDocumentType.Issue, to, 2, null, D(3, 3), "COGS");
        var (inv, warn) = await InvoiceAsync(fx, "GVB1", r.Id, 110);
        Assert.Equal((8m, 80m, 20m), (warn.QuantityInStock, warn.InventoryPart, warn.CogsPart));
        Assert.Equal([("K-NHAN", 4m, 40m), ("K-NHAP", 4m, 40m)], warn.Warehouses!.Select(w => (w.WarehouseCode, w.Quantity, w.Amount)).OrderBy(w => w.WarehouseCode));
        Assert.Equal(("COGS", 2m), (Assert.Single(warn.Destinations!).AccountCode, warn.Destinations![0].Quantity));
        Assert.Equal((440m, 440m, 220m), (await StockValueAsync(fx, k), await StockValueAsync(fx, to), await fx.Bal("COGS")));

        await Move137Async(fx, StockDocumentType.Issue, to, 4, null, D(3, 12), "COGS");
        await fx.Inv.ReverseAsync(fx.H.Approver, inv.Id, D(3, 25), "Sai giá");
        Assert.Equal((400m, 0m, 600m), (await StockValueAsync(fx, k), await StockValueAsync(fx, to), await fx.Bal("COGS")));
        await Reconciled137Async(fx);
    }

    /// <summary>Hóa đơn ghi sổ trước rồi hàng mới chuyển kho: đảo hóa đơn phải gỡ phần chênh giá ở cả kho nhận.</summary>
    [Fact]
    public async Task GvB_ReversingTheInvoice_AfterTheGoodsMoved_TakesTheDifferenceOffBothWarehouses()
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-NHAP", CostingMethod.Fifo);
        var to = await Warehouse137Async(fx, "K-NHAN", CostingMethod.MovingAverage);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        var (inv, warn) = await InvoiceAsync(fx, "GVB2", r.Id, 110);
        Assert.Equal((100m, 0m), (warn.InventoryPart, warn.CogsPart));
        await Move137Async(fx, StockDocumentType.Transfer, k, 6, null, D(3, 12), to: to);
        await Move137Async(fx, StockDocumentType.Issue, to, 2, null, D(3, 13), "COGS");
        Assert.Equal((440m, 440m, 220m), (await StockValueAsync(fx, k), await StockValueAsync(fx, to), await fx.Bal("COGS")));
        await fx.Inv.ReverseAsync(fx.H.Approver, inv.Id, D(3, 25), "Sai giá");
        Assert.Equal((400m, 400m, 200m), (await StockValueAsync(fx, k), await StockValueAsync(fx, to), await fx.Bal("COGS")));
        await Reconciled137Async(fx);
    }

    /// <summary>Hóa đơn đến sau, hàng đã đi vòng qua hai kho và trộn với lô khác, phải ra đúng giá trị từng kho như thể hóa đơn đúng giá từ đầu. Đảo hóa đơn thì trở về đúng sổ không có chênh giá.</summary>
    [Theory]
    [InlineData(CostingMethod.Fifo, CostingMethod.Fifo), InlineData(CostingMethod.MovingAverage, CostingMethod.MovingAverage)]
    [InlineData(CostingMethod.Fifo, CostingMethod.MovingAverage), InlineData(CostingMethod.MovingAverage, CostingMethod.Fifo)]
    public async Task GvB_LateInvoice_GivesTheSameStockAsTheRightPriceFromTheStart(CostingMethod first, CostingMethod second)
    {
        async Task<(decimal A, decimal B, decimal Cogs)> RunAsync(decimal price, bool invoice, bool reverse)
        {
            using var fx = await SetupAsync();
            var a = await Warehouse137Async(fx, "K-A", first);
            var b = await Warehouse137Async(fx, "K-B", second);
            await Move137Async(fx, StockDocumentType.Receipt, a, 20, 1_000_000, D(3, 1));
            await Move137Async(fx, StockDocumentType.Receipt, b, 10, 900_000, D(3, 1));
            var r = await Move137Async(fx, StockDocumentType.Receipt, a, 40, 40 * price, D(3, 1));
            await Move137Async(fx, StockDocumentType.Issue, a, 15, null, D(3, 2), "COGS");
            await Move137Async(fx, StockDocumentType.Transfer, a, 25, null, D(3, 2), to: b);
            await Move137Async(fx, StockDocumentType.Issue, b, 12, null, D(3, 2), "COGS");
            await Move137Async(fx, StockDocumentType.Transfer, b, 9, null, D(3, 3), to: a);
            await Move137Async(fx, StockDocumentType.Issue, a, 22, null, D(3, 3), "COGS");
            if (invoice)
            {
                var (inv, _) = await InvoiceAsync(fx, "GVBX", r.Id, 70_000);
                await Move137Async(fx, StockDocumentType.Transfer, a, 3, null, D(3, 20), to: b);
                await Move137Async(fx, StockDocumentType.Issue, b, 5, null, D(3, 21), "COGS");
                if (reverse) await fx.Inv.ReverseAsync(fx.H.Approver, inv.Id, D(3, 25), "Sai giá");
            }
            else
            {
                await Move137Async(fx, StockDocumentType.Transfer, a, 3, null, D(3, 20), to: b);
                await Move137Async(fx, StockDocumentType.Issue, b, 5, null, D(3, 21), "COGS");
            }
            await Reconciled137Async(fx);
            return (await StockValueAsync(fx, a), await StockValueAsync(fx, b), await fx.Bal("COGS"));
        }
        static void Near((decimal A, decimal B, decimal Cogs) x, (decimal A, decimal B, decimal Cogs) y)
        {
            foreach (var d in new[] { x.A - y.A, x.B - y.B, x.Cogs - y.Cogs }) Assert.InRange(d, -30m, 30m);   // làm tròn đồng và 4 số lẻ của số lượng
        }
        Near(await RunAsync(70_000, false, false), await RunAsync(50_000, true, false));
        Near(await RunAsync(50_000, false, false), await RunAsync(50_000, true, true));
    }

    /// <summary>Hóa đơn ghi 31/3, hàng sang kho bình quân cuối tháng ngày 2/4: phần chênh thuộc kỳ hàng về kho đó, không được chia cho phiếu xuất tháng 3 của kho nhận.</summary>
    [Fact]
    public async Task GvB_MonthlyAverageReceiver_TakesTheDifferenceInTheMonthTheGoodsArrived()
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-NHAP", CostingMethod.Fifo);
        var to = await Warehouse137Async(fx, "K-THANG", CostingMethod.MonthlyAverage);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, to, 10, 500, D(3, 1));
        await Move137Async(fx, StockDocumentType.Issue, to, 4, null, D(3, 5), "COGS");
        await Move137Async(fx, StockDocumentType.Transfer, k, 6, null, D(4, 2), to: to);
        await Move137Async(fx, StockDocumentType.Issue, to, 6, null, D(4, 3), "COGS");
        var (_, warn) = await InvoiceAsync(fx, "GVB3", r.Id, 110, D(3, 31));
        Assert.Equal((100m, 0m), (warn.InventoryPart, warn.CogsPart));   // phiếu xuất tháng 4 còn chờ giá, sẽ chia một lần khi tính giá
        foreach (var month in new[] { 3, 4 })
            await fx.S.Stock.RunMonthlyCostingAsync(fx.H.Approver, to, (await fx.S.Db.AccountingPeriods.SingleAsync(p => p.StartDate == D(month, 1))).Id);
        // Tháng 3: 4 × 50 = 200. Tháng 4: (300 + 660) ÷ 12 × 6 = 480.
        Assert.Equal((680m, 480m, 440m), (await fx.Bal("COGS"), await StockValueAsync(fx, to), await StockValueAsync(fx, k)));
        await Reconciled137Async(fx);
    }

    /// <summary>Cước phân bổ sau khi hàng đã chuyển kho: phần ở kho nhận vào giá trị kho nhận, phần kho nhận đã xuất đi theo tài khoản nhận hàng.</summary>
    [Fact]
    public async Task GvB_LandedCost_AlsoFollowsTransferredGoods()
    {
        using var fx = await SetupAsync();
        fx.H.Acc["USE"] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "USE", "Chi phí sử dụng (thử)")).Id;
        var k = await Warehouse137Async(fx, "K-NHAP", CostingMethod.Fifo);
        var to = await Warehouse137Async(fx, "K-NHAN", CostingMethod.Fifo);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Transfer, k, 6, null, D(3, 2), to: to);
        await Move137Async(fx, StockDocumentType.Issue, to, 2, null, D(3, 3), "USE");
        var (cost, _) = await FreightAsync(fx, 100, D(3, 3));
        var done = await LandAsync(fx, new(D(3, 4), Domain.Inventory.LandedCostBasis.Value, "Cước", [new(cost, 100)], [new(r.Id, 1)]));
        Assert.Equal((440m, 440m, 220m, 0m), (await StockValueAsync(fx, k), await StockValueAsync(fx, to), await fx.Bal("USE"), await fx.Bal("COGS")));
        await Landed(fx).ReverseAsync(fx.H.Approver, done.Id, D(3, 20), "Nhầm", done.RowVersion);
        Assert.Equal((400m, 400m, 200m), (await StockValueAsync(fx, k), await StockValueAsync(fx, to), await fx.Bal("USE")));
        await Reconciled137Async(fx);
    }
}
