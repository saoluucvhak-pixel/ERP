using Hak.Application.Trade;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>
/// Mục 40 của khảo sát: hợp đồng khung số lượng hai mặt hàng khác đơn vị (kg, cái) không cộng chung thành một tỷ lệ; mỗi dòng có phần giữ chỗ của đơn nháp, đã xác nhận,
/// đã nhận, đã lập hóa đơn; đơn hủy không tính; cảnh báo sắp hết hạn mức xét theo dòng. Số liệu giả.
/// </summary>
public partial class TradeTests
{
    [Fact]
    public async Task QuantityContract_MixedUnits_ShowsProgressPerLine_AndWarnsOnTheFullestLine()
    {
        using var fx = await SetupAsync();
        var orders = OrdersOf(fx);
        var bolt = (await fx.S.Stock.CreateItemAsync(fx.H.Admin, "BULONG", "Bu lông", "cái", "INV")).Id;
        var c = await ActivePurchaseContractAsync(fx, "HĐ phụ gia, bu lông", (fx.Add, 100, 100), (bolt, 50, 10));
        OrderInput Order(params (Guid Item, decimal Qty, decimal Price)[] l) => OrderOf(fx, InvoiceKind.Purchase, l) with { ContractId = c.Id };

        await orders.CreateAsync(fx.H.Preparer, Order((fx.Add, 10, 100)));                                   // nháp: giữ chỗ 10 kg
        var cancelled = await orders.CreateAsync(fx.H.Preparer, Order((bolt, 3, 10)));
        await orders.CancelAsync(fx.H.Preparer, cancelled.Id, "Đặt nhầm");                                   // hủy: không tính
        var o = await orders.CreateAsync(fx.H.Preparer, Order((fx.Add, 40, 100), (bolt, 46, 10)));
        o = await orders.ConfirmAsync(fx.H.Approver, o.Id);
        var r = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, ReceiptFor(fx, o, (1, 30)));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, r.Id);
        var bill = await fx.Inv.CreateAsync(fx.H.Preparer, new Hak.Application.Trade.InvoiceInput(InvoiceKind.Purchase, fx.H.Partner["NCC01"], "1C26TAA", "0000040", D(3, 3), D(3, 3), "Mua phụ gia",
            [new InvoiceLineInput(100, r.Id, 1, VatRate: 10, OrderId: o.Id, OrderLineNo: 1)]));
        await fx.Inv.PostAsync(fx.H.Approver, bill.Id);

        var contracts = new ContractService(fx.S.Db, fx.S.Audit, fx.H.Clock);
        var v = await contracts.GetAsync(fx.H.Auditor, c.Id);
        var add = v.Lines.Single(l => l.ItemId == fx.Add);
        Assert.Equal((50m, 10m, 40m, 30m, 30m, 50m), (add.OrderedQty, add.DraftQty, add.ConfirmedQty, add.DeliveredQty, add.InvoicedQty, add.PercentDone));
        var b = v.Lines.Single(l => l.ItemId == bolt);
        Assert.Equal((46m, 0m, 46m, 0m, 92m), (b.OrderedQty, b.DraftQty, b.ConfirmedQty, b.DeliveredQty, b.PercentDone));

        // Trước đây: (50 + 46) / (100 + 50) = 64% cộng kg với cái. Nay tỷ lệ chung để trống, dòng dùng nhiều nhất 92%.
        Assert.Null(v.Header.PercentDone);
        Assert.Equal(92m, v.Header.MaxLinePercent);
        var alert = Assert.Single(await contracts.AlertsAsync(fx.H.Auditor), a => a.Kind == "limit" && a.ContractId == c.Id);
        Assert.Contains("92", alert.Message);
    }

    [Fact]
    public async Task QuantityContract_SameUnit_KeepsTheOverallPercent()
    {
        using var fx = await SetupAsync();
        var add2 = (await fx.S.Stock.CreateItemAsync(fx.H.Admin, "PHU2", "Phụ gia loại 2", "kg", "INV")).Id;
        var c = await ActivePurchaseContractAsync(fx, "HĐ hai loại phụ gia", (fx.Add, 100, 100), (add2, 100, 100));
        await OrdersOf(fx).CreateAsync(fx.H.Preparer, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 95, 100)) with { ContractId = c.Id });
        var row = Assert.Single(await new ContractService(fx.S.Db, fx.S.Audit, fx.H.Clock).ListAsync(fx.H.Auditor, InvoiceKind.Purchase));
        Assert.Equal((47.5m, 95m), (row.PercentDone, row.MaxLinePercent));
        Assert.Contains(await new ContractService(fx.S.Db, fx.S.Audit, fx.H.Clock).AlertsAsync(fx.H.Auditor), a => a.Kind == "limit" && a.ContractId == c.Id);   // dòng phụ gia 95%
    }
}
