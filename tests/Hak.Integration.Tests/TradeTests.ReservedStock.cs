using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Hàng đang giữ cho đơn bán không được xuất, chuyển đi bằng phiếu khác.</summary>
public partial class TradeTests
{
    private static async Task<TradeOrder> ConfirmedSaleAsync(Fx fx, decimal qty, string partner = "KH02")
    {
        var orders = Orders(fx);
        return await orders.ConfirmAsync(fx.H.Approver, (await orders.CreateAsync(fx.H.Preparer, new OrderInput(InvoiceKind.Sales, fx.H.Partner[partner], D(3, 5), "Bán phụ gia", [new OrderLineInput(fx.Add, qty, 100_000)]))).Id);
    }

    private static async Task<StockDocument> DraftIssueAsync(Fx fx, StockDocumentType type, decimal[] quantities, Guid? to = null, TradeOrder? order = null)
        => await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(type, fx.Wh, D(3, 6), D(3, 6), "Xuất thử",
            quantities.Select(q => new StockLineInput(fx.Add, q, CounterAccountId: type == StockDocumentType.Issue ? fx.A("COGS") : null, OrderId: order?.Id, OrderLineNo: order is null ? null : 1)).ToList(),
            PartnerId: order is null ? null : fx.H.Partner["KH02"], ToWarehouseId: to));

    [Fact]
    public async Task ReservedStock_IssueWithoutOrderAndTransfer_AreBlocked_WithTheOrderAndTheWayOut()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await PostedReceiptAsync(fx, 100, 5_000_000, D(3, 2), fx.Add);
        var to = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO2", "Kho hai")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, to, CostingMethod.MovingAverage, D(1, 1), "QĐ thử");
        var order = await ConfirmedSaleAsync(fx, 70);

        // Hai dòng cùng mặt hàng cộng lại mới vượt phần khả dụng.
        var issue = await DraftIssueAsync(fx, StockDocumentType.Issue, [20, 11]);
        var error = await Assert.ThrowsAsync<DomainException>(() => s.Stock.PostDocumentAsync(h.Approver, issue.Id));
        Assert.Equal(ErrorCodes.StockReserved, error.Code);
        foreach (var part in new[] { "PHU", "100", "70", "30", order.Number, "nhả giữ" }) Assert.Contains(part, error.Message);
        var transfer = await DraftIssueAsync(fx, StockDocumentType.Transfer, [31], to);
        Assert.Equal(ErrorCodes.StockReserved, await CodeOf(() => s.Stock.PostDocumentAsync(h.Approver, transfer.Id)));
        Assert.Equal(StockDocumentStatus.Draft, (await s.Db.StockDocuments.AsNoTracking().SingleAsync(d => d.Id == transfer.Id)).Status);

        await s.Stock.PostDocumentAsync(h.Approver, (await DraftIssueAsync(fx, StockDocumentType.Transfer, [30], to)).Id);       // đúng phần khả dụng
        await s.Reservations.ReleaseAsync(h.Preparer, (await s.Reservations.ListAsync(h.Approver, order.Id)).Single().Id, "Khách hoãn nhận");
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);                                                                      // nhả giữ rồi thì xuất được
        Assert.Equal(39m, (await s.Reservations.AvailabilityAsync(h.Approver, fx.Add, fx.Wh)).OnHand);
    }

    /// <summary>Phiếu theo đơn dùng phần giữ của chính nó, nhưng không lấy phần giữ của đơn khác.</summary>
    [Fact]
    public async Task ReservedStock_DeliveryUsesItsOwnReservation_ButNotAnotherOrders()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await PostedReceiptAsync(fx, 100, 5_000_000, D(3, 2), fx.Add);
        var first = await ConfirmedSaleAsync(fx, 70);
        var second = await ConfirmedSaleAsync(fx, 70);                                                                             // giữ được 30, chờ 40
        var tooMuch = await DraftIssueAsync(fx, StockDocumentType.Issue, [31], order: second);
        var error = await Assert.ThrowsAsync<DomainException>(() => s.Stock.PostDocumentAsync(h.Approver, tooMuch.Id));
        Assert.Equal(ErrorCodes.StockReserved, error.Code);
        Assert.Contains(first.Number, error.Message); Assert.DoesNotContain(second.Number, error.Message);
        await s.Stock.CancelDocumentAsync(h.Preparer, tooMuch.Id, "Lập lại");
        await s.Stock.PostDocumentAsync(h.Approver, (await DraftIssueAsync(fx, StockDocumentType.Issue, [30], order: second)).Id);
        await s.Stock.PostDocumentAsync(h.Approver, (await DraftIssueAsync(fx, StockDocumentType.Issue, [70], order: first)).Id);
        Assert.Equal((0m, 0m), ((await s.Reservations.AvailabilityAsync(h.Approver, fx.Add)).OnHand, (await s.Reservations.AvailabilityAsync(h.Approver, fx.Add)).Reserved));
    }

    [Fact]
    public async Task Reservation_SkipsWarehousesNoLongerInUse()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 100, 5_000_000, D(3, 2), fx.Add);
        (await fx.S.Db.Warehouses.SingleAsync(w => w.Id == fx.Wh)).IsActive = false;
        await fx.S.Db.SaveChangesAsync();
        var order = await ConfirmedSaleAsync(fx, 70);
        Assert.Empty(await fx.S.Reservations.ListAsync(fx.H.Approver, order.Id));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => fx.S.Reservations.ReserveAsync(fx.H.Preparer, order.Id, fx.Wh)));
    }
}
