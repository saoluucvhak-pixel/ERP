using Hak.Application.Cycles;
using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Đề nghị mua vật tư, hàng hóa (chị chốt 29/12/2026, cách 1: không thêm quyền): lập, duyệt một cấp khác người lập, từ chối có lý do về nháp, lập đơn mua từng phần,
/// trần số đặt, đóng phần còn lại, và luồng xuyên suốt đề nghị → đơn → nhập kho → hóa đơn → chấp nhận thanh toán → lệnh chi → đã trả. Đề nghị không ghi Nhật ký. Số liệu giả.
/// </summary>
public partial class TradeTests
{
    private static PurchaseRequestService RequestsOf(Fx fx) => new(fx.S.Db, fx.S.Audit, fx.H.Clock, OrdersOf(fx));

    private static PurchaseRequestInput RequestOf(Fx fx, Guid vt, string reason = "Bổ sung phụ gia và vật tư bảo trì tháng 3")
        => new(D(3, 1), D(3, 20), reason, [new PurchaseRequestLineInput(fx.Add, 100, 50_000, fx.H.Partner["NCC01"], "Loại thường"), new PurchaseRequestLineInput(vt, 10, 200_000)],
            Department: "Phân xưởng dăm");

    [Fact]
    public async Task PurchaseRequest_ApproveRejectAndOrderCeiling_WithoutAnyJournal()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var requests = RequestsOf(fx); var orders = OrdersOf(fx);
        var vt = (await s.Stock.CreateItemAsync(h.Admin, "VTBT", "Vòng bi băng tải", "cái", "INV")).Id;
        var journals = await s.Db.JournalEntries.CountAsync();

        // Lập và kiểm tra đầu vào.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => requests.CreateAsync(h.Preparer, RequestOf(fx, vt) with { Reason = " " })));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => requests.CreateAsync(h.Preparer, RequestOf(fx, vt) with { NeededDate = D(2, 28) })));
        Assert.Equal(ErrorCodes.VoucherNoLines, await CodeOf(() => requests.CreateAsync(h.Preparer, RequestOf(fx, vt) with { Lines = [] })));
        var r = await requests.CreateAsync(h.Preparer, RequestOf(fx, vt));
        Assert.StartsWith("DNMH", r.Number);
        Assert.Equal((PurchaseRequestStatus.Draft, 7_000_000m, 2), (r.Status, r.EstimatedTotal, r.Lines.Count));

        // Chưa duyệt thì chưa đặt hàng được; người duyệt khác người lập; từ chối phải có lý do và trả về nháp.
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => requests.CreateOrderAsync(h.Preparer, r.Id, new(h.Partner["NCC01"], [new(1, 10, 50_000)]))));
        r = await requests.SubmitAsync(h.Preparer, r.Id, r.RowVersion);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => requests.SubmitAsync(h.Preparer, r.Id, r.RowVersion - 1)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => requests.DecideAsync(h.Preparer, r.Id, r.RowVersion, true, null)));   // kế toán tổng hợp không có quyền duyệt
        var own = await requests.CreateAsync(h.Approver, RequestOf(fx, vt, "Kế toán trưởng tự lập"));
        own = await requests.SubmitAsync(h.Approver, own.Id, own.RowVersion);
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => requests.DecideAsync(h.Approver, own.Id, own.RowVersion, true, null)));
        own = await requests.RecallAsync(h.Approver, own.Id, own.RowVersion);
        Assert.Equal(PurchaseRequestStatus.Draft, own.Status);
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => requests.DecideAsync(h.Approver, r.Id, r.RowVersion, false, " ")));
        r = await requests.DecideAsync(h.Approver, r.Id, r.RowVersion, false, "Giảm số vòng bi còn 6");
        Assert.Equal((PurchaseRequestStatus.Draft, "Giảm số vòng bi còn 6"), (r.Status, r.RejectNote));
        var fixedInput = RequestOf(fx, vt) with { Lines = [new PurchaseRequestLineInput(fx.Add, 100, 50_000, h.Partner["NCC01"]), new PurchaseRequestLineInput(vt, 6, 200_000)] };
        r = await requests.UpdateAsync(h.Preparer, r.Id, r.RowVersion, fixedInput);
        r = await requests.SubmitAsync(h.Preparer, r.Id, r.RowVersion);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => requests.UpdateAsync(h.Preparer, r.Id, r.RowVersion, fixedInput)));
        r = await requests.DecideAsync(h.Approver, r.Id, r.RowVersion, true, null);
        Assert.Equal((PurchaseRequestStatus.Approved, null, "None"), (r.Status, r.RejectNote, r.Progress));

        // Đặt từng phần, nhiều đơn; tổng đặt không vượt số đã duyệt, kể cả khi sửa đơn nháp.
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => requests.CreateOrderAsync(h.Preparer, r.Id, new(h.Partner["NCC01"], [new(1, 101, 50_000)]))));
        var o1 = await requests.CreateOrderAsync(h.Preparer, r.Id, new(h.Partner["NCC01"], [new(1, 60, 50_000, 10), new(2, 6, 190_000, 10)]));
        var o2 = await requests.CreateOrderAsync(h.Preparer, r.Id, new(h.Partner["NCC01"], [new(1, 40, 49_000, 10)]));
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => requests.CreateOrderAsync(h.Preparer, r.Id, new(h.Partner["NCC01"], [new(1, 1, 50_000)]))));
        r = await requests.GetAsync(h.Auditor, r.Id);
        Assert.Equal(("Full", 100m, 0m, 6m), (r.Progress, r.Lines[0].Ordered, r.Lines[0].Remaining, r.Lines[1].Ordered));
        Assert.Equal(2, r.Orders.Count);
        // Màn sửa đơn không gửi liên kết: vẫn giữ, và tăng số lượng vượt trần bị chặn.
        var o2Row = await s.Db.TradeOrders.AsNoTracking().SingleAsync(o => o.Id == o2.Id);
        var edit = new OrderInput(InvoiceKind.Purchase, h.Partner["NCC01"], o2Row.OrderDate, "Sửa đơn", [new OrderLineInput(fx.Add, 41, 49_000, VatRate: 10)]);
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => orders.UpdateDraftAsync(h.Preparer, o2.Id, o2Row.RowVersion, edit)));
        s.Db.ChangeTracker.Clear();
        await orders.UpdateDraftAsync(h.Preparer, o2.Id, o2Row.RowVersion, edit with { Lines = [new OrderLineInput(fx.Add, 30, 49_000, VatRate: 10)] });
        r = await requests.GetAsync(h.Auditor, r.Id);
        Assert.Equal(("Partial", 90m, 10m), (r.Progress, r.Lines[0].Ordered, r.Lines[0].Remaining));
        // Đơn bán không gắn được đề nghị mua.
        var line1 = r.Lines[0].LineId;
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], D(3, 15), "Bán",
            [new OrderLineInput(fx.Add, 1, 80_000, PurchaseRequestLineId: line1)]))));

        // Đã có đơn thì không hủy đề nghị; hủy đơn nháp thì phần đó trở lại chưa đặt; đóng đề nghị thì không đặt thêm.
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => requests.CancelAsync(h.Preparer, r.Id, r.RowVersion, "Không cần nữa")));
        await orders.CancelAsync(h.Preparer, o2.Id, "Nhà cung cấp hết hàng");
        r = await requests.GetAsync(h.Auditor, r.Id);
        Assert.Equal((60m, 40m), (r.Lines[0].Ordered, r.Lines[0].Remaining));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => requests.CloseAsync(h.Preparer, r.Id, r.RowVersion, "")));
        r = await requests.CloseAsync(h.Preparer, r.Id, r.RowVersion, "Phần còn lại mua ở đề nghị sau");
        Assert.Equal((PurchaseRequestStatus.Closed, 0m, "Partial"), (r.Status, r.Lines[0].Remaining, r.Progress));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => requests.CreateOrderAsync(h.Preparer, r.Id, new(h.Partner["NCC01"], [new(1, 1, 50_000)]))));
        // Đơn đã lập trước khi đóng vẫn xác nhận được.
        await orders.ConfirmAsync(h.Approver, o1.Id);

        // Đề nghị chưa có đơn thì hủy được.
        var r2 = await requests.CreateAsync(h.Preparer, RequestOf(fx, vt, "Đề nghị lập nhầm"));
        r2 = await requests.CancelAsync(h.Preparer, r2.Id, r2.RowVersion, "Lập nhầm");
        Assert.Equal(PurchaseRequestStatus.Cancelled, r2.Status);

        Assert.Equal(journals, await s.Db.JournalEntries.CountAsync());   // đề nghị, duyệt, đặt hàng: không ghi Nhật ký
        var actions = await s.Db.AuditLogs.Where(a => a.EntityType == "purchase_request").Select(a => a.Action).Distinct().ToListAsync();
        Assert.Subset(actions.ToHashSet(), new HashSet<string> { "purchase_request.create", "purchase_request.submit", "purchase_request.reject", "purchase_request.update",
            "purchase_request.approve", "purchase_request.order", "purchase_request.close", "purchase_request.cancel" });
    }

    [Fact]
    public async Task PurchaseRequest_EndToEnd_RequestOrderReceiveInvoicePay_AndClosedOrderReleasesTheRest()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        await Phase2Fixture.ConfigureAsync(h, s);
        var requests = RequestsOf(fx); var orders = OrdersOf(fx);
        var vt = (await s.Stock.CreateItemAsync(h.Admin, "VTBT", "Vòng bi băng tải", "cái", "INV")).Id;

        // 1. Đề nghị 100 kg phụ gia + 10 vòng bi, duyệt.
        var r = await requests.CreateAsync(h.Preparer, RequestOf(fx, vt));
        r = await requests.SubmitAsync(h.Preparer, r.Id, r.RowVersion);
        r = await requests.DecideAsync(h.Approver, r.Id, r.RowVersion, true, "Đồng ý");

        // 2. Đơn mua 1: 60 kg + 10 vòng bi; đơn mua 2: 40 kg. Xác nhận cả hai.
        var o1 = await requests.CreateOrderAsync(h.Preparer, r.Id, new(h.Partner["NCC01"], [new(1, 60, 50_000, 10), new(2, 10, 200_000, 10)]));
        var o2 = await requests.CreateOrderAsync(h.Preparer, r.Id, new(h.Partner["NCC01"], [new(1, 40, 50_000, 10)], ExpectedDate: D(3, 25)));
        await orders.ConfirmAsync(h.Approver, o1.Id); await orders.ConfirmAsync(h.Approver, o2.Id);
        var o1Lines = await s.Db.TradeOrderLines.AsNoTracking().Where(l => l.OrderId == o1.Id).OrderBy(l => l.LineNo).ToListAsync();
        Assert.Equal([r.Lines[0].LineId, r.Lines[1].LineId], o1Lines.Select(l => l.PurchaseRequestLineId!.Value));
        Assert.Equal(D(3, 20), (await s.Db.TradeOrders.AsNoTracking().SingleAsync(o => o.Id == o1.Id)).ExpectedDate);    // mặc định ngày cần hàng của đề nghị

        // 3. Nhập kho đủ đơn 1, lập hóa đơn mua, ghi sổ: phải trả 3.000.000 + 2.000.000 + 10% thuế.
        var receipt = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 16), D(3, 16), "Nhập theo đơn",
            [new StockLineInput(fx.Add, 60, 0, fx.A("GRNI"), OrderId: o1.Id, OrderLineNo: 1), new StockLineInput(vt, 10, 0, fx.A("GRNI"), OrderId: o1.Id, OrderLineNo: 2)], PartnerId: h.Partner["NCC01"]));
        var inv = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Purchase, h.Partner["NCC01"], "1C26TAA", "0000777", D(3, 16), D(3, 16), "Mua theo đề nghị",
            [new InvoiceLineInput(50_000, receipt.Id, 1, VatRate: 10), new InvoiceLineInput(200_000, receipt.Id, 2, VatRate: 10)], DueDate: D(4, 15)));
        inv = await fx.Inv.PostAsync(h.Approver, inv.Id);
        Assert.Equal(-5_500_000m, await fx.Bal("AP", h.Partner["NCC01"]));
        r = await requests.GetAsync(h.Auditor, r.Id);
        Assert.Equal((60m, 60m, 10m, 10m), (r.Lines[0].Received, r.Lines[0].Invoiced, r.Lines[1].Received, r.Lines[1].Invoiced));
        var bill = Assert.Single(r.Invoices);
        Assert.Equal((5_500_000m, 0m, 5_500_000m), (bill.Total, bill.Settled, bill.Open));

        // 4. Chấp nhận thanh toán → lệnh chi → ngân hàng chi → ghi sổ: hóa đơn đã trả hết, đề nghị thấy đã trả.
        var acc = await s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, "Đến hạn", acknowledgeMismatch: true);
        await PayAsync(fx, (await s.PaymentAcceptances.CreateOrderAsync(h.Preparer, acc.Id, h.Acc["BANK"])).Id, "FT-DNMH");
        Assert.Equal(0m, await fx.Bal("AP", h.Partner["NCC01"]));
        r = await requests.GetAsync(h.Auditor, r.Id);
        bill = Assert.Single(r.Invoices);
        Assert.Equal((5_500_000m, 0m), (bill.Settled, bill.Open));

        // 5. Đơn 2 chỉ nhận 15 kg rồi đóng: phần chưa nhận trở lại chưa đặt, đặt tiếp được 25 kg.
        var part = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 17), D(3, 17), "Nhận một phần",
            [new StockLineInput(fx.Add, 15, 750_000, fx.A("GRNI"), OrderId: o2.Id, OrderLineNo: 1)], PartnerId: h.Partner["NCC01"]));
        await s.Stock.PostDocumentAsync(h.Approver, part.Id);
        await orders.CloseAsync(h.Preparer, o2.Id, "Nhà cung cấp không giao tiếp");
        r = await requests.GetAsync(h.Auditor, r.Id);
        Assert.Equal((75m, 25m, 75m, "Partial"), (r.Lines[0].Ordered, r.Lines[0].Remaining, r.Lines[0].Received, r.Progress));
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => requests.CreateOrderAsync(h.Preparer, r.Id, new(h.Partner["NCC01"], [new(1, 26, 50_000)]))));
        await requests.CreateOrderAsync(h.Preparer, r.Id, new(h.Partner["NCC01"], [new(1, 25, 50_000)]));
        r = await requests.GetAsync(h.Auditor, r.Id);
        Assert.Equal("Full", r.Progress);
        // Mở lại đơn đã đóng thì phần chưa nhận lại tính là đặt: xác nhận lại bị chặn vì vượt trần.
        await orders.RecallAsync(h.Preparer, o2.Id, "Nhà cung cấp giao tiếp");
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => orders.ConfirmAsync(h.Approver, o2.Id)));

        // 6. Số việc chờ: đề nghị chờ duyệt hiện ở Mua hàng → Thanh toán.
        var waiting = await requests.CreateAsync(h.Preparer, RequestOf(fx, vt, "Đề nghị tháng 4"));
        await requests.SubmitAsync(h.Preparer, waiting.Id, waiting.RowVersion);
        Assert.Equal(1, await s.Db.PurchaseRequests.CountAsync(x => x.Status == PurchaseRequestStatus.Submitted));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
