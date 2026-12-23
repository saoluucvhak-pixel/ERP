using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>Chuyển nguồn đơn hàng → phiếu kho (prompt 22/12/2026, mục 3): gợi ý của máy chủ phải khớp đúng giới hạn mà máy chủ áp khi lập phiếu.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task Deliverable_MatchesTheLimitTheServerEnforces_ThroughDraftPostCancelReverse()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 500, 25_000_000, D(3, 1), fx.Add);
        var orders = Orders(fx);
        var order = await orders.CreateAsync(fx.H.Preparer, new OrderInput(InvoiceKind.Sales, fx.H.Partner["KH01"], D(3, 2), "Đơn 80",
            [new OrderLineInput(fx.Add, 80, 100_000, DiscountPercent: 2)], OverDeliveryTolerancePercent: 5));
        async Task<IReadOnlyList<DeliverableLine>> List(string? partner = null) => await orders.DeliverableAsync(fx.H.Auditor, InvoiceKind.Sales, partner is null ? null : fx.H.Partner[partner], null);
        Assert.Empty(await List());                                                     // đơn nháp chưa giao được
        await orders.ConfirmAsync(fx.H.Approver, order.Id);
        StockDocumentInput Issue(decimal q) => new(StockDocumentType.Issue, fx.Wh, D(3, 10), D(3, 10), "Giao", [new StockLineInput(fx.Add, q, CounterAccountId: fx.A("COGS"), OrderId: order.Id, OrderLineNo: 1)],
            PartnerId: fx.H.Partner["KH01"]);

        var l = Assert.Single(await List("KH01"));
        Assert.Equal((order.Id, 1, fx.Add, 80m, 0m, 0m, 80m, 84m, 2m), (l.OrderId, l.OrderLineNo, l.ItemId, l.Ordered, l.Posted, l.Draft, l.Outstanding, l.Limit, l.DiscountPercent));
        Assert.Empty(await List("KH02"));
        Assert.Empty(await orders.DeliverableAsync(fx.H.Auditor, InvoiceKind.Purchase, null, null));

        var first = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, Issue(30));      // nháp cũng giữ chỗ
        l = Assert.Single(await List()); Assert.Equal((0m, 30m, 50m, 54m), (l.Posted, l.Draft, l.Outstanding, l.Limit));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, first.Id);
        l = Assert.Single(await List()); Assert.Equal((30m, 0m, 50m, 54m), (l.Posted, l.Draft, l.Outstanding, l.Limit));
        Assert.Equal(ErrorCodes.OverDelivered, await CodeOf(() => fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, Issue(l.Limit + 0.0001m))));
        var second = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, Issue(50));
        l = Assert.Single(await List()); Assert.Equal((0m, 4m), (l.Outstanding, l.Limit)); // đủ số đặt, chỉ còn phần dung sai
        await fx.S.Stock.CancelDocumentAsync(fx.H.Preparer, second.Id, "Khách lùi lịch");
        await fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, first.Id, D(3, 11), "Giao nhầm");
        l = Assert.Single(await List()); Assert.Equal((80m, 84m), (l.Outstanding, l.Limit));
        await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, Issue(l.Limit));             // đúng giới hạn thì lập được
        Assert.Empty(await List());
        await orders.CloseAsync(fx.H.Approver, order.Id, "Kết thúc");
        Assert.Empty(await List());
    }
}
