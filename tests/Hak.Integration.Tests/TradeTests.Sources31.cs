using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Nguồn lập hóa đơn (prompt 22/12/2026, mục 2 và 4): số còn lại do máy chủ tính, kèm đối tượng và điều khoản của dòng đơn; không lẫn phiếu không phải bán/mua hàng.</summary>
public partial class TradeTests
{
    private static InvoiceInput Sale(Fx fx, string no, params InvoiceLineInput[] lines)
        => new(InvoiceKind.Sales, fx.H.Partner["KH01"], "1C26T", no, D(3, 20), D(3, 20), "Bán hàng", lines, DueDate: D(4, 20));

    [Fact]
    public async Task InvoiceSources_ReportRemainingQuantity_PerPartner_AndFollowCancelReversal()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 200, 10_000_000, D(3, 1), fx.Add);
        var d = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, 10), D(3, 10), "Giao KH01",
            [new StockLineInput(fx.Add, 100, CounterAccountId: fx.A("COGS"))], PartnerId: fx.H.Partner["KH01"]));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, d.Id);
        async Task<InvoiceSource> Src() => Assert.Single(await fx.Inv.SourcesAsync(fx.H.Preparer, InvoiceKind.Sales, D(12, 31)));

        var first = await fx.Inv.CreateAsync(fx.H.Preparer, Sale(fx, "1", new InvoiceLineInput(80_000, d.Id, 1, StockQuantity: 40)));
        await fx.Inv.PostAsync(fx.H.Approver, first.Id);
        var s = await Src();
        Assert.Equal((100m, 40m, 60m, "kg", false, true), (s.Quantity, s.InvoicedQuantity, s.RemainingQuantity, s.Unit, s.TracksDryness, s.CanSplit));
        Assert.Equal((fx.H.Partner["KH01"], "KH01"), (s.PartnerId, s.PartnerCode));

        var second = await fx.Inv.CreateAsync(fx.H.Preparer, Sale(fx, "2", new InvoiceLineInput(80_000, d.Id, 1, StockQuantity: 25)));
        Assert.Equal(35m, (await Src()).RemainingQuantity);                                     // hóa đơn nháp cũng giữ chỗ số lượng
        await fx.Inv.CancelAsync(fx.H.Preparer, second.Id, "Lập lại");
        Assert.Equal(60m, (await Src()).RemainingQuantity);
        await fx.Inv.ReverseAsync(fx.H.Approver, first.Id, D(3, 25), "Sai giá");
        Assert.Equal(100m, (await Src()).RemainingQuantity);

        // Hai người cùng lấy phần còn lại: người sau bị từ chối, không ghi vượt.
        await fx.Inv.CreateAsync(fx.H.Preparer, Sale(fx, "3", new InvoiceLineInput(80_000, d.Id, 1, StockQuantity: 100)));
        Assert.Equal(ErrorCodes.OverInvoiced, await CodeOf(() => fx.Inv.CreateAsync(fx.H.Preparer, Sale(fx, "4", new InvoiceLineInput(80_000, d.Id, 1, StockQuantity: 100)))));
        Assert.Empty(await fx.Inv.SourcesAsync(fx.H.Preparer, InvoiceKind.Sales, D(12, 31)));
    }

    [Fact]
    public async Task InvoiceSources_CarryOrderTerms_AndBdmtOnlyWhenMeasuredAndUntouched()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 200, 300_000_000, D(3, 1), fx.Dam);
        var orders = Orders(fx);
        var order = await orders.CreateAsync(fx.H.Preparer, new OrderInput(InvoiceKind.Sales, fx.H.Partner["KH01"], D(3, 2), "Đơn dăm",
            [new OrderLineInput(fx.Dam, 100, 4_000_000, PricingBasis.Bdmt, 0m, "Dăm loại A", DiscountPercent: 2)]));
        await orders.ConfirmAsync(fx.H.Approver, order.Id);
        var d = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, 10), D(3, 10), "Giao theo đơn",
            [new StockLineInput(fx.Dam, 60, CounterAccountId: fx.A("COGS"), OrderId: order.Id, OrderLineNo: 1)], PartnerId: fx.H.Partner["KH01"]));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, d.Id);
        async Task<InvoiceSource> Src() => Assert.Single(await fx.Inv.SourcesAsync(fx.H.Preparer, InvoiceKind.Sales, D(12, 31)));

        var s = await Src();
        Assert.Equal((true, null, false), (s.TracksDryness, s.Bdmt, s.CanUseBdmt));             // chưa đo: null, không phải 0
        Assert.Equal((order.Number, 1, 4_000_000m, PricingBasis.Bdmt, 0m, "Dăm loại A", 2m), (s.OrderNumber, s.OrderLineNo, s.OrderUnitPrice, s.OrderBasis, s.OrderVatRate, s.OrderDescription, s.OrderDiscountPercent));
        await fx.S.Dryness.RecordAsync(fx.H.Preparer, new MeasurementInput(d.Id, 1, 50m, EvidenceType.Certificate, "CT-1", D(3, 11)));
        s = await Src();
        Assert.Equal((30m, true), (s.Bdmt, s.CanUseBdmt));
        await fx.Inv.CreateAsync(fx.H.Preparer, Sale(fx, "10", new InvoiceLineInput(2_000_000, d.Id, 1, StockQuantity: 20)));
        s = await Src();
        Assert.Equal((40m, false), (s.RemainingQuantity, s.CanUseBdmt));                        // đã tách theo MT thì không còn trọn dòng để tính BDMT
    }

    [Fact]
    public async Task InvoiceSources_Purchase_SeparateDraftReceipts_AndSkipReturnsAndProductionIssues()
    {
        using var fx = await SetupAsync();
        var bought = await PostedPurchaseOfAdditiveAsync(fx);                                    // đã có hóa đơn: không còn là nguồn
        var draft = await DraftReceiptAsync(fx, 30, D(3, 5), fx.Add);
        var posted = await PostedReceiptAsync(fx, 20, 1_000_000, D(3, 6), fx.Add);
        await fx.Inv.CreatePurchaseReturnIssueAsync(fx.H.Preparer, bought.Id, 1, 5, D(3, 7));
        var returned = await fx.S.Db.StockDocuments.AsNoTracking().SingleAsync(x => x.Type == StockDocumentType.Issue);
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, returned.Id);

        var buy = await fx.Inv.SourcesAsync(fx.H.Preparer, InvoiceKind.Purchase, D(12, 31));
        Assert.Equal([(draft.Id, true, 30m, false), (posted.Id, false, 20m, false)], buy.OrderByDescending(x => x.IsDraft).Select(x => (x.StockDocumentId, x.IsDraft, x.RemainingQuantity, x.CanSplit)));
        await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "900", new InvoiceLineInput(50_000, draft.Id, 1)));
        Assert.Equal(posted.Id, Assert.Single(await fx.Inv.SourcesAsync(fx.H.Preparer, InvoiceKind.Purchase, D(12, 31))).StockDocumentId);   // phiếu nháp đã nằm trên hóa đơn khác

        // Phiếu xuất trả nhà cung cấp và phiếu xuất nguyên liệu cho lệnh sản xuất không phải hàng bán chưa lập hóa đơn.
        var forProduction = await PostedIssueAsync(fx, 4, D(3, 8), fx.Add);
        var cost = new CostObject { Id = Ids.New(), CompanyId = fx.H.CompanyId, Code = "CO31", Name = "Dăm", ItemId = fx.Dam, WipAccountId = fx.A("INV"), CreatedAt = fx.H.Clock.UtcNow, CreatedBy = fx.H.AdminId };
        var order = new ProductionOrder { Id = Ids.New(), CompanyId = fx.H.CompanyId, Number = "LSX2026-000031", ItemId = fx.Dam, CostObjectId = cost.Id, WarehouseId = fx.Wh, PlannedQuantity = 10,
            PlannedStart = D(3, 2), Status = ProductionOrderStatus.InProgress, CreatedAt = fx.H.Clock.UtcNow, CreatedBy = fx.H.AdminId };
        fx.S.Db.CostObjects.Add(cost); fx.S.Db.ProductionOrders.Add(order);
        fx.S.Db.ProductionOrderIssues.Add(new ProductionOrderIssue { Id = Ids.New(), CompanyId = fx.H.CompanyId, OrderId = order.Id, StockDocumentId = forProduction.Id });
        await fx.S.Db.SaveChangesAsync();
        Assert.Empty(await fx.Inv.SourcesAsync(fx.H.Preparer, InvoiceKind.Sales, D(12, 31)));
        Assert.Empty(await fx.Inv.UninvoicedAsync(fx.H.Auditor, InvoiceKind.Sales, D(12, 31)));
    }

    [Fact]
    public async Task Uninvoiced_UsesAConstantNumberOfQueries_WhateverTheNumberOfLines()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 5_000, 250_000_000, D(3, 1), fx.Add);
        async Task<(int Queries, int Rows)> MeasureAsync()
        {
            var counter = new QueryCounter();
            using var s = fx.H.NewScope(counter);
            var inv = new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, fx.H.Clock);
            var rows = await inv.UninvoicedAsync(fx.H.Auditor, InvoiceKind.Sales, D(12, 31));
            return (counter.Count, rows.Count);
        }
        async Task IssueAsync(int lines)
        {
            var d = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, 10), D(3, 10), $"Giao {lines} dòng",
                Enumerable.Range(1, lines).Select(_ => new StockLineInput(fx.Add, 1, CounterAccountId: fx.A("COGS"))).ToList(), PartnerId: fx.H.Partner["KH01"]));
            await fx.S.Stock.PostDocumentAsync(fx.H.Approver, d.Id);
        }
        await IssueAsync(1);
        var one = await MeasureAsync();
        await IssueAsync(99);
        var hundred = await MeasureAsync();
        await IssueAsync(901);
        var thousand = await MeasureAsync();
        output.WriteLine($"Số câu truy vấn: 1 dòng = {one.Queries}, 100 dòng = {hundred.Queries}, 1.001 dòng = {thousand.Queries}");
        Assert.Equal((1, 100, 1_001), (one.Rows, hundred.Rows, thousand.Rows));
        Assert.True(thousand.Queries == one.Queries && thousand.Queries <= 5, $"1 dòng {one.Queries}, 100 dòng {hundred.Queries}, 1.001 dòng {thousand.Queries} câu");
    }
}
