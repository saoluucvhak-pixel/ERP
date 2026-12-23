using System.Diagnostics;
using Hak.Application.Cycles;
using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

public partial class TradeTests
{
    /// <summary>V13 mục 10.4: hàng chờ theo đơn nạp theo lô — số truy vấn theo số lô (100 đơn), không theo số đơn; kết quả từng đơn trùng hồ sơ đơn mở riêng.</summary>
    [Fact]
    public async Task OrderWorklist_LoadsInBatches_AndMatchesEachOrderFile()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await Phase2Fixture.ConfigureAsync(h, s);
        await PostedReceiptAsync(fx, 100, 5_000_000, D(3, 1), fx.Add);
        var orders = Orders(fx);

        async Task<TradeOrder> NewOrder(int day, bool confirm)
        {
            var o = await orders.CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], D(3, day), "Bán phụ gia",
                [new OrderLineInput(fx.Add, 6, 100_000), new OrderLineInput(fx.Add, 4, 100_000)], ExpectedDate: D(3, 20)));
            if (confirm) await orders.ConfirmAsync(h.Approver, o.Id);
            return o;
        }
        async Task<StockDocument> Deliver(TradeOrder o, int day, params (int Line, decimal Qty)[] lines)
        {
            var d = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, day), D(3, day), "Giao hàng",
                [.. lines.Select(l => new StockLineInput(fx.Add, l.Qty, CounterAccountId: fx.A("COGS"), OrderId: o.Id, OrderLineNo: l.Line))], PartnerId: h.Partner["KH01"]));
            return await s.Stock.PostDocumentAsync(h.Approver, d.Id);
        }
        async Task<CommercialInvoice> Invoice(string no, StockDocument d, int lines, DateOnly due)
        {
            var inv = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26T", no, D(3, 8), D(3, 8), "Bán phụ gia",
                [.. Enumerable.Range(1, lines).Select(i => new InvoiceLineInput(100_000, d.Id, i))], DueDate: due));
            await fx.Inv.PostAsync(h.Approver, inv.Id);
            return inv;
        }

        // Mỗi đơn dừng ở một khâu khác nhau: nháp, giao một phần, giao đủ chưa hóa đơn, còn nợ (thu một phần), đã thu đủ.
        await NewOrder(2, confirm: false);
        var part = await NewOrder(3, true); await Deliver(part, 6, (1, 2));
        var delivered = await NewOrder(4, true); await Deliver(delivered, 6, (1, 6), (2, 4));
        var owing = await NewOrder(5, true); var i1 = await Invoice("801", await Deliver(owing, 7, (1, 6), (2, 4)), 2, D(4, 8));
        await Phase2Fixture.PostDocAsync(h, s, Phase2Fixture.Receipt(h, 300_000, D(3, 12), Phase2Fixture.LineOf(s, i1.VoucherId!.Value, fx.A("AR"))));
        var paid = await NewOrder(5, true); var i2 = await Invoice("802", await Deliver(paid, 7, (1, 6), (2, 4)), 2, D(4, 9));
        await Phase2Fixture.PostDocAsync(h, s, Phase2Fixture.Receipt(h, 1_000_000, D(3, 12), Phase2Fixture.LineOf(s, i2.VoucherId!.Value, fx.A("AR"))));

        async Task<(int Queries, long Ms, WorklistPage Page)> Measure()
        {
            var counter = new QueryCounter();
            using var m = h.NewScope(counter);
            var service = new OrderFlowService(m.Db, new OrderService(m.Db, m.Audit, h.Clock), h.Clock);
            await service.WorklistAsync(h.Auditor, InvoiceKind.Sales, take: 1);   // làm nóng mô hình và bộ dịch truy vấn
            counter.Count = 0;
            var sw = Stopwatch.StartNew();
            var page = await service.WorklistAsync(h.Auditor, InvoiceKind.Sales, take: 200);
            return (counter.Count, sw.ElapsedMilliseconds, page);
        }

        var small = await Measure();
        Assert.Equal(5, small.Page.Total);
        using (var check = h.NewScope())
        {
            var flow = new OrderFlowService(check.Db, new OrderService(check.Db, check.Audit, h.Clock), h.Clock);
            foreach (var row in small.Page.Items)
            {
                var f = await flow.FlowAsync(h.Auditor, row.OrderId);
                Assert.Equal((f.Number, f.PartnerName, f.Next!.Code, f.Next.Screen, f.Next.OwnerId, f.Next.OwnerName, f.Next.Due), (row.Number, row.PartnerName, row.ActionCode, row.Screen, row.OwnerId, row.OwnerName, row.Due));
            }
        }
        Assert.Equal(["CLOSE", "COLLECT", "CONFIRM", "DELIVER", "INVOICE"], small.Page.Items.Select(r => r.ActionCode).Order());
        Assert.Equal(D(4, 8), small.Page.Items.Single(r => r.OrderId == owing.Id).Due);

        // Thêm đơn thẳng vào CSDL thử (nhân bản đơn nháp) để đo ở 100 và 1.001 đơn.
        async Task Fill(int upTo)
        {
            using var f = h.NewScope();
            var have = f.Db.TradeOrders.Count(o => o.Kind == InvoiceKind.Sales);
            for (var n = have; n < upTo; n++)
            {
                var o = new TradeOrder
                {
                    Id = Guid.NewGuid(), CompanyId = h.Auditor.CompanyId, Kind = InvoiceKind.Sales, Number = $"THU-{n:00000}", PartnerId = h.Partner["KH01"], OrderDate = D(3, 1 + n % 28),
                    Description = "Đơn đo tải", Status = OrderStatus.Confirmed, CreatedBy = h.PreparerId, CreatedAt = h.Clock.UtcNow, ConfirmedBy = h.ApproverId, ConfirmedAt = h.Clock.UtcNow,
                };
                f.Db.Add(o);
                f.Db.Add(new TradeOrderLine { Id = Guid.NewGuid(), CompanyId = o.CompanyId, OrderId = o.Id, LineNo = 1, ItemId = fx.Add, Quantity = 5, UnitPrice = 100_000 });
            }
            await f.Db.SaveChangesAsync();
        }
        await Fill(100);
        var hundred = await Measure();
        await Fill(1_001);
        var thousand = await Measure();
        output.WriteLine($"Số câu truy vấn hàng chờ (5 / 100 / 1.001 đơn): {small.Queries} / {hundred.Queries} / {thousand.Queries}; ms {small.Ms} / {hundred.Ms} / {thousand.Ms}");
        Assert.Equal((100, 1_001), (hundred.Page.Total, thousand.Page.Total));
        Assert.Equal((200, true), (thousand.Page.Items.Count, thousand.Page.HasMore));
        Assert.True(hundred.Queries <= small.Queries + 1, $"{small.Queries} → {hundred.Queries}");   // cùng một lô (lô thứ hai rỗng thì thêm một câu)
        Assert.True(thousand.Queries <= 11 * small.Queries, $"{small.Queries} → {thousand.Queries}");  // 1.001 đơn = 11 lô
    }
}
