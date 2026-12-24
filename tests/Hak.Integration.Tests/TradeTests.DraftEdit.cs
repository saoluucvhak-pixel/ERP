using Hak.Application.Cycles;
using Hak.Application.Inventory;
using Hak.Application.Settlement;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>V13.5 mục 17: sửa nháp đã lưu đúng ID và phiên bản, kiểm hạn mức theo chênh lệch, thu hồi xác nhận đơn để sửa phần chưa thực hiện.</summary>
public partial class TradeTests
{
    private static OrderService OrdersOf(Fx fx) => new(fx.S.Db, fx.S.Audit, fx.H.Clock);

    private static OrderInput OrderOf(Fx fx, InvoiceKind kind, params (Guid Item, decimal Qty, decimal Price)[] lines)
        => new(kind, fx.H.Partner[kind == InvoiceKind.Purchase ? "NCC01" : "KH01"], D(3, 1), "Đơn thử", lines.Select(l => new OrderLineInput(l.Item, l.Qty, l.Price, VatRate: 10)).ToList());

    private static async Task<TradeOrder> ConfirmedOrderAsync(Fx fx, InvoiceKind kind, params (Guid Item, decimal Qty, decimal Price)[] lines)
    {
        var o = await OrdersOf(fx).CreateAsync(fx.H.Preparer, OrderOf(fx, kind, lines));
        return await OrdersOf(fx).ConfirmAsync(fx.H.Approver, o.Id);
    }

    private static StockDocumentInput ReceiptFor(Fx fx, TradeOrder o, params (int Line, decimal Qty)[] lines)
        => new(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), "Nhập theo đơn",
            lines.Select(l => new StockLineInput(o.Lines.Single(x => x.LineNo == l.Line).ItemId, l.Qty, l.Qty * 100, fx.A("GRNI"), OrderId: o.Id, OrderLineNo: l.Line)).ToList(), PartnerId: o.PartnerId);

    /// <summary>Sửa đơn nháp giữ nguyên ID, số đơn; phiên bản cũ bị từ chối; người sửa thành người lập nên không tự xác nhận được.</summary>
    [Fact]
    public async Task Draft_Order_IsEditedInPlace_WithTheExpectedVersion()
    {
        using var fx = await SetupAsync();
        var orders = OrdersOf(fx);
        var o = await orders.CreateAsync(fx.H.Preparer, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 10, 100), (fx.Dam, 5, 200)));
        var (id, number) = (o.Id, o.Number);

        var e = await orders.UpdateDraftAsync(fx.H.Preparer, id, 1, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 12, 110)) with { Description = "Đã sửa", ExpectedDate = D(3, 20) });
        Assert.Equal((id, number, 2L, "Đã sửa"), (e.Id, e.Number, e.RowVersion, e.Description));
        fx.S.Db.ChangeTracker.Clear();
        var saved = await fx.S.Db.TradeOrders.AsNoTracking().Include(x => x.Lines).SingleAsync(x => x.CompanyId == fx.H.CompanyId);
        Assert.Equal((fx.Add, 12m, 110m), (Assert.Single(saved.Lines).ItemId, saved.Lines[0].Quantity, saved.Lines[0].UnitPrice));

        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => orders.UpdateDraftAsync(fx.H.Preparer, id, 1, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 1, 1)))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.UpdateDraftAsync(fx.H.Preparer, id, 2, OrderOf(fx, InvoiceKind.Sales, (fx.Add, 1, 1)))));   // không đổi chiều
        await orders.UpdateDraftAsync(fx.H.Approver, id, 2, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 12, 110)));
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => orders.ConfirmAsync(fx.H.Approver, id)));
        Assert.Equal(2, await fx.S.Db.AuditLogs.CountAsync(a => a.Action == "order.update"));
    }

    /// <summary>Thu hồi xác nhận: nhả giữ hàng, không giảm dưới phần đã nhận, không đổi vật tư hay bỏ dòng đã nhận; xác nhận lại thì phần còn lại theo số mới.</summary>
    [Fact]
    public async Task Recalled_Order_CannotDropBelowWhatWasReceived()
    {
        using var fx = await SetupAsync();
        var orders = OrdersOf(fx);
        var o = await ConfirmedOrderAsync(fx, InvoiceKind.Purchase, (fx.Add, 10, 100), (fx.Dam, 5, 200));
        var r = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, ReceiptFor(fx, o, (1, 6)));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, r.Id);

        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => orders.UpdateDraftAsync(fx.H.Preparer, o.Id, o.RowVersion, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 8, 100)))));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => orders.RecallAsync(fx.H.Preparer, o.Id, " ", o.RowVersion)));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => orders.RecallAsync(fx.H.Preparer, o.Id, "Sửa số lượng", 1)));
        var back = await orders.RecallAsync(fx.H.Preparer, o.Id, "Sửa số lượng", o.RowVersion);
        Assert.Equal((OrderStatus.Draft, null), (back.Status, back.ConfirmedBy));

        Task<TradeOrder> Edit(OrderInput i) => orders.UpdateDraftAsync(fx.H.Preparer, o.Id, back.RowVersion, i);
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => Edit(OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 5, 100)))));                      // đã nhận 6
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => Edit(OrderOf(fx, InvoiceKind.Purchase, (fx.Dam, 8, 100)))));                      // dòng 1 đã nhận phụ gia
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => Edit(OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 8, 100)) with { PartnerId = fx.H.Partner["KH01"] })));
        var e = await Edit(OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 8, 100)));                                                                     // bỏ dòng 2 chưa nhận
        await orders.ConfirmAsync(fx.H.Approver, e.Id);
        var left = Assert.Single(await orders.DeliverableAsync(fx.H.Auditor, InvoiceKind.Purchase, null, o.Id));
        Assert.Equal((8m, 6m, 2m), (left.Ordered, left.Posted, left.Outstanding));
    }

    /// <summary>Đơn đã đóng mở lại qua cùng một đường: về nháp, phải xác nhận lại. Đơn đã hủy thì không.</summary>
    [Fact]
    public async Task Closed_Order_ReopensAsDraft_AndCancelledStaysCancelled()
    {
        using var fx = await SetupAsync();
        var orders = OrdersOf(fx);
        var o = await ConfirmedOrderAsync(fx, InvoiceKind.Purchase, (fx.Add, 10, 100));
        await orders.CloseAsync(fx.H.Preparer, o.Id, "Đủ hàng");
        Assert.Equal(OrderStatus.Draft, (await orders.RecallAsync(fx.H.Preparer, o.Id, "Cần nhận thêm")).Status);
        await orders.CancelAsync(fx.H.Preparer, o.Id, "Thôi");
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => orders.RecallAsync(fx.H.Preparer, o.Id, "x")));
    }

    /// <summary>Đơn bán thu hồi rồi xác nhận lại: hàng giữ cũ được nhả đúng một lần, giữ lại theo số mới; phần đã lập hóa đơn không bị tính hai lần vào hạn mức.</summary>
    [Fact]
    public async Task Recalled_SalesOrder_ReleasesHolds_AndCreditIsNotCountedTwice()
    {
        using var fx = await SetupAsync();
        var orders = OrdersOf(fx);
        await PostedReceiptAsync(fx, 100, 100_000, D(3, 1), fx.Add);
        await fx.S.Setup.UpdatePartnerCommercialAsync(fx.H.Admin, fx.H.Partner["KH01"], null, null, null, 1_500_000, 30);
        var o = await ConfirmedOrderAsync(fx, InvoiceKind.Sales, (fx.Add, 10, 100_000));   // 1.100.000 gồm thuế
        async Task<decimal> Held() => (await fx.S.Db.StockReservations.AsNoTracking().Where(r => r.OrderId == o.Id && r.Status == ReservationStatus.Active).ToListAsync()).Sum(r => r.Remaining);
        Assert.Equal(10m, await Held());
        var px = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, 2), D(3, 2), "Giao",
            [new StockLineInput(fx.Add, 6, CounterAccountId: fx.A("COGS"), OrderId: o.Id, OrderLineNo: 1)], PartnerId: fx.H.Partner["KH01"]));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, px.Id);
        var hd = await fx.Inv.CreateAsync(fx.H.Preparer, new InvoiceInput(InvoiceKind.Sales, fx.H.Partner["KH01"], "1C26TBB", "1", D(3, 2), D(3, 2), "Bán", [new InvoiceLineInput(100_000, px.Id, 1, VatRate: 10)]));
        await fx.Inv.PostAsync(fx.H.Approver, hd.Id);

        var back = await orders.RecallAsync(fx.H.Preparer, o.Id, "Khách lấy thêm");
        Assert.Equal(0m, await Held());
        await orders.UpdateDraftAsync(fx.H.Preparer, o.Id, back.RowVersion, OrderOf(fx, InvoiceKind.Sales, (fx.Add, 12, 100_000)));
        // Phải thu 660.000 + phần chưa lập hóa đơn 6 × 100.000 × 1,1 = 1.320.000, trong hạn mức 1.500.000.
        await orders.ConfirmAsync(fx.H.Approver, o.Id);
        Assert.Equal(6m, await Held());
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(async () =>
        {
            var again = await orders.RecallAsync(fx.H.Preparer, o.Id, "Đổi giá");
            await orders.UpdateDraftAsync(fx.H.Preparer, o.Id, again.RowVersion, OrderOf(fx, InvoiceKind.Sales, (fx.Add, 12, 90_000)));   // dòng đã lập hóa đơn theo giá cũ
        }));
    }

    /// <summary>Sửa phiếu nhập nháp 6 → 9 của đơn 10 chỉ dùng thêm 3; 11 thì vượt. Số phiếu giữ nguyên, không ghi sổ gì.</summary>
    [Fact]
    public async Task Draft_StockDocument_EditUsesTheDifference_NotTheWholeNewQuantity()
    {
        using var fx = await SetupAsync();
        var o = await ConfirmedOrderAsync(fx, InvoiceKind.Purchase, (fx.Add, 10, 100));
        var d = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, ReceiptFor(fx, o, (1, 6)));
        var e = await fx.S.Stock.UpdateDraftAsync(fx.H.Preparer, d.Id, d.RowVersion, ReceiptFor(fx, o, (1, 9)));
        Assert.Equal((d.Id, d.Number, 9m), (e.Id, e.Number, e.Lines.Single().Quantity));
        Assert.Equal(ErrorCodes.OverDelivered, await CodeOf(() => fx.S.Stock.UpdateDraftAsync(fx.H.Preparer, d.Id, e.RowVersion, ReceiptFor(fx, o, (1, 11)))));
        // Nguồn cho màn sửa: phần phiếu đang sửa giữ được tính là còn nhận được; màn lập mới vẫn chỉ thấy phần còn lại.
        Assert.Equal((1m, 10m), ((await OrdersOf(fx).DeliverableAsync(fx.H.Preparer, InvoiceKind.Purchase, null, o.Id)).Single().Outstanding,
            (await OrdersOf(fx).DeliverableAsync(fx.H.Preparer, InvoiceKind.Purchase, null, o.Id, d.Id)).Single().Outstanding));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => fx.S.Stock.UpdateDraftAsync(fx.H.Preparer, d.Id, 1, ReceiptFor(fx, o, (1, 1)))));
        fx.S.Db.ChangeTracker.Clear();
        Assert.Equal(9m, (await fx.S.Db.StockDocumentLines.AsNoTracking().SingleAsync()).Quantity);
        Assert.Equal(0, await fx.S.Db.StockMovements.CountAsync());
        var posted = await fx.S.Stock.PostDocumentAsync(fx.H.Approver, d.Id);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => fx.S.Stock.UpdateDraftAsync(fx.H.Preparer, d.Id, posted.RowVersion, ReceiptFor(fx, o, (1, 1)))));
        Assert.Equal(9m, await fx.S.Db.StockMovements.SumAsync(m => m.Quantity));
    }

    /// <summary>Phiếu nháp đang làm nguồn: có hóa đơn nháp thì chặn; có kết quả đo thì không đổi vật tư, số lượng của dòng đã đo.</summary>
    [Fact]
    public async Task Draft_StockDocument_UsedAsSource_KeepsItsDependents()
    {
        using var fx = await SetupAsync();
        StockDocumentInput In(decimal mt, string text = "Nhập dăm") => new(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), text, [new StockLineInput(fx.Dam, mt, 0, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]);
        var d = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, In(100));
        await fx.S.Dryness.RecordAsync(fx.H.Preparer, new MeasurementInput(d.Id, 1, 50m, EvidenceType.InternalReport, "PĐ-9", D(3, 2)));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => fx.S.Stock.UpdateDraftAsync(fx.H.Preparer, d.Id, d.RowVersion, In(120))));
        var e = await fx.S.Stock.UpdateDraftAsync(fx.H.Preparer, d.Id, d.RowVersion, In(100, "Nhập dăm, sửa diễn giải"));
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "E1", new InvoiceLineInput(3_000_000, d.Id, 1, Basis: PricingBasis.Bdmt)));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => fx.S.Stock.UpdateDraftAsync(fx.H.Preparer, d.Id, e.RowVersion, In(100, "x"))));
        await fx.Inv.CancelAsync(fx.H.Preparer, inv.Id, "Lập nhầm");
        await fx.S.Stock.UpdateDraftAsync(fx.H.Preparer, d.Id, e.RowVersion, In(100, "x"));
    }

    /// <summary>7.7: phiếu 10, đã ghi sổ 4, nháp 3. Sửa nháp lên 6 được, 7 thì vượt; bỏ dòng thì nhả đúng phần của nó.</summary>
    [Fact]
    public async Task Draft_Invoice_EditExcludesItself_AndFreesRemovedLines()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), true, (10, 1_000_000), (4, 400_000));
        await PostPartAsync(fx, "I1", false, (r.Id, 1, 4, 100_000));
        InvoiceInput In(string no, params InvoiceLineInput[] l) => Purchase(fx, no, l);
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, In("I2", new InvoiceLineInput(100_000, r.Id, 1, 3, VatRate: 10), new InvoiceLineInput(100_000, r.Id, 2, 4)));
        Assert.Equal($"{r.Number}/1:3", await RemainingAsync(fx));

        var e = await fx.Inv.UpdateDraftAsync(fx.H.Preparer, inv.Id, inv.RowVersion, In("I2", new InvoiceLineInput(100_000, r.Id, 1, 6, VatRate: 8)) with { Description = "Sửa" });
        Assert.Equal((inv.Id, inv.Number, "Sửa", 48_000m), (e.Id, e.Number, e.Description, e.Lines.Single().VatAmount));
        Assert.Equal($"{r.Number}/2:4", await RemainingAsync(fx));
        Assert.Equal([(1, 6m), (2, 4m)], (await fx.Inv.SourcesAsync(fx.H.Preparer, InvoiceKind.Purchase, D(12, 31), inv.Id)).Select(x => (x.LineNo, x.RemainingQuantity)));
        Assert.Equal(ErrorCodes.OverInvoiced, await CodeOf(() => fx.Inv.UpdateDraftAsync(fx.H.Preparer, inv.Id, e.RowVersion, In("I2", new InvoiceLineInput(100_000, r.Id, 1, 7)))));
        Assert.Equal(ErrorCodes.DuplicateInvoice, await CodeOf(() => fx.Inv.UpdateDraftAsync(fx.H.Preparer, inv.Id, e.RowVersion, In("I1", new InvoiceLineInput(100_000, r.Id, 1, 1)))));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => fx.Inv.UpdateDraftAsync(fx.H.Preparer, inv.Id, 1, In("I2", new InvoiceLineInput(100_000, r.Id, 1, 1)))));
        fx.S.Db.ChangeTracker.Clear();
        var posted = await fx.Inv.PostAsync(fx.H.Approver, inv.Id);
        Assert.Equal(-(440_000m + 648_000m), await fx.Bal("AP"));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => fx.Inv.UpdateDraftAsync(fx.H.Preparer, inv.Id, posted.RowVersion, In("I2", new InvoiceLineInput(1, r.Id, 1, 1)))));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Hóa đơn đang gửi phát hành không sửa được; bị từ chối thì sửa được, vẫn chờ số, và lần phát hành lại gửi nội dung mới.</summary>
    [Fact]
    public async Task Draft_Invoice_InFlightIsLocked_ButARejectedOneIsFixedAndReissued()
    {
        var (fx, sim, svc, _) = await EInvoiceSetupAsync(); using var _fx = fx;
        await fx.S.Db.BusinessPartners.Where(p => p.Id == fx.H.Partner["KH01"]).ExecuteUpdateAsync(s => s.SetProperty(p => p.TaxCode, "123"));
        var inv = await AwaitingSaleAsync(fx);
        var rejected = await svc.IssueAsync(fx.H.Approver, inv.Id);
        Assert.Equal("Rejected", rejected.Status);
        await fx.S.Db.BusinessPartners.Where(p => p.Id == fx.H.Partner["KH01"]).ExecuteUpdateAsync(s => s.SetProperty(p => p.TaxCode, "0301234567"));
        fx.S.Db.ChangeTracker.Clear();
        var now = await fx.S.Db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).SingleAsync(i => i.Id == inv.Id);
        var l = now.Lines.Single();
        InvoiceInput In(decimal price) => new(InvoiceKind.Sales, now.PartnerId, "", "", now.InvoiceDate.AddDays(1), now.PostingDate.AddDays(1), "Sửa giá",
            [new InvoiceLineInput(price, l.StockDocumentId, l.StockLineNo, l.StockQuantity, l.Basis, l.StockDocumentId is null ? l.BasisQuantity : null, l.AccountId, l.VatRate)], AwaitIssue: true);
        var e = await fx.Inv.UpdateDraftAsync(fx.H.Preparer, inv.Id, now.RowVersion, In(l.UnitPrice * 2));
        Assert.Equal((now.InvoiceSeries, now.InvoiceNo), (e.InvoiceSeries, e.InvoiceNo));
        var ok = await svc.RetryAsync(fx.H.Approver, rejected.Id);
        Assert.Equal(("Issued", now.InvoiceDate.AddDays(1), 2_200_000m), (ok.Status, ok.IssueDate, await fx.Bal("AR", fx.H.Partner["KH01"])));

        var second = await AwaitingSaleAsync(fx);
        fx.S.Db.EInvoiceDocuments.Add(new Hak.Domain.Tax.EInvoiceDocument { Id = Ids.New(), CompanyId = fx.H.CompanyId, InvoiceId = second.Id, Provider = "Simulated", TemplateCode = "1", IssueDate = second.InvoiceDate,
            Status = Hak.Domain.Tax.EInvoiceDocStatus.Issuing, Relation = Hak.Domain.Tax.EInvoiceRelation.Original, RequestedBy = fx.H.Approver.UserId, RequestedAt = fx.H.Clock.UtcNow, RowVersion = 1 });
        await fx.S.Db.SaveChangesAsync();
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => fx.Inv.UpdateDraftAsync(fx.H.Preparer, second.Id, second.RowVersion, In(1))));
    }

    /// <summary>UX06: đổi tên giữ ID và mã; đổi đơn vị khi đã có chứng từ, ngừng dùng khi còn tồn hoặc còn chứng từ mở đều bị chặn kèm lý do.</summary>
    [Fact]
    public async Task Catalog_Item_AndWarehouse_AreRenamedAndRetired_WithoutLosingHistory()
    {
        using var fx = await SetupAsync();
        var (h, stock) = (fx.H, fx.S.Stock);
        var free = await stock.CreateItemAsync(h.Admin, "MOI", "Hàng mới", "cái", "INV");
        var it = await stock.UpdateItemAsync(h.Admin, free.Id, new("Hàng mới", "cái", true), new("Hàng đổi tên", "hộp", true));
        Assert.Equal((free.Id, "MOI", "Hàng đổi tên", "hộp"), (it.Id, it.Code, it.Name, it.Unit));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => stock.UpdateItemAsync(h.Admin, free.Id, new("Hàng mới", "cái", true), new("Khác", "hộp", true))));
        await stock.UpdateItemAsync(h.Admin, free.Id, new("Hàng đổi tên", "hộp", true), new("Hàng đổi tên", "hộp", false));
        await stock.UpdateItemAsync(h.Admin, free.Id, new("Hàng đổi tên", "hộp", false), new("Hàng đổi tên", "hộp", true));   // dùng lại

        await PostedReceiptAsync(fx, 10, 1_000_000, D(3, 1), fx.Add);
        CatalogBasics seen = new("Phụ gia", "kg", true);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => stock.UpdateItemAsync(h.Admin, fx.Add, seen, seen with { Unit = "tấn" })));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => stock.UpdateItemAsync(h.Admin, fx.Add, seen, seen with { IsActive = false })));      // còn 10 kg
        await stock.UpdateItemAsync(h.Admin, fx.Add, seen, seen with { Name = "Phụ gia A" });
        CatalogBasics yard = new("Bãi dăm", null, true);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => stock.UpdateWarehouseAsync(h.Admin, fx.Wh, yard, yard with { IsActive = false })));
        await PostedIssueAsync(fx, 10, D(3, 2), fx.Add);
        await stock.UpdateItemAsync(h.Admin, fx.Add, seen with { Name = "Phụ gia A" }, seen with { Name = "Phụ gia A", IsActive = false });
        await stock.UpdateWarehouseAsync(h.Admin, fx.Wh, yard, new("Bãi dăm cũ", null, false));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => stock.UpdateItemAsync(h.Auditor, free.Id, seen, seen)));
    }

    /// <summary>V13.5 SO06: chiết khấu chung 100 trên 600 và 400 chia theo giá trị: 60 và 40, thuế 54 và 36, thanh toán 990, không trừ lần hai.</summary>
    [Fact]
    public async Task SO06_SharedDiscount_SplitByValue_TaxesTheNetAmountOnce()
    {
        using var fx = await SetupAsync();
        var lines = new List<InvoiceLineInput>();
        await PostedReceiptAsync(fx, 10, 1_000, D(3, 1), fx.Add);
        foreach (var (price, discount) in new[] { (600m, 60m), (400m, 40m) })
            lines.Add(new InvoiceLineInput(price, (await PostedIssueAsync(fx, 1, D(3, 2), fx.Add)).Id, 1, VatRate: 10, DiscountAmount: discount));
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, new InvoiceInput(InvoiceKind.Sales, fx.H.Partner["KH01"], "1C26TBB", "0000777", D(3, 3), D(3, 3), "SO06", lines));
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id);
        Assert.Equal([(540m, 54m), (360m, 36m)], inv.Lines.OrderBy(l => l.LineNo).Select(l => (l.Amount, l.VatAmount)));
        Assert.Equal((990m, -900m, -90m), (await fx.Bal("AR"), await fx.Bal("SALESREV"), await fx.Bal("VATOUT")));
    }
}
