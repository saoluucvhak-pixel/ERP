using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>V13.2 mục 7.6 và LT03: hóa đơn mua từng phần của dòng phiếu nhập đã ghi sổ; phiếu nháp nhiều dòng phải xác nhận dòng chưa có hóa đơn.</summary>
public partial class TradeTests
{
    private static async Task<StockDocument> ReceiptOfAsync(Fx fx, DateOnly date, bool post, params (decimal Qty, decimal Value)[] lines)
    {
        var d = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, date, date, "Nhập nhiều dòng",
            lines.Select(l => new StockLineInput(fx.Add, l.Qty, l.Value, fx.A("GRNI"))).ToList(), PartnerId: fx.H.Partner["NCC01"]));
        return post ? await fx.S.Stock.PostDocumentAsync(fx.H.Approver, d.Id) : d;
    }

    private static async Task<CommercialInvoice> PostPartAsync(Fx fx, string no, bool acknowledge, params (Guid Doc, int Line, decimal Qty, decimal Price)[] parts)
    {
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, no, parts.Select(p => new InvoiceLineInput(p.Price, p.Doc, p.Line, p.Qty, VatRate: 10)).ToArray()));
        return await fx.Inv.PostAsync(fx.H.Approver, inv.Id, acknowledge);
    }

    /// <summary>Lượng còn lập được hóa đơn hôm nay (đã trừ hóa đơn nháp), không phải số lịch sử tại ngày.</summary>
    private static async Task<string> RemainingAsync(Fx fx)
        => string.Join(" ", (await fx.Inv.UninvoicedAsync(fx.H.Auditor, InvoiceKind.Purchase, D(12, 31))).Where(l => l.AvailableNow > 0).Select(l => $"{l.StockDocumentNumber}/{l.LineNo}:{l.AvailableNow:0.##}"));

    /// <summary>Đặt 10, nhận 6 và 4, hóa đơn 5: còn 1 và 4. Hóa đơn sau lấy hết: GRNI về 0, tồn kho không nhập lần hai.</summary>
    [Fact]
    public async Task PartialInvoice_OfPostedReceipts_KeepsTheRest_AndClearsGrniWhenComplete()
    {
        using var fx = await SetupAsync();
        var r6 = await ReceiptOfAsync(fx, D(3, 1), true, (6, 600_000));
        var r4 = await ReceiptOfAsync(fx, D(3, 2), true, (4, 400_000));
        await PostPartAsync(fx, "P1", false, (r6.Id, 1, 5, 100_000));
        Assert.Equal($"{r6.Number}/1:1 {r4.Number}/1:4", await RemainingAsync(fx));
        Assert.Equal((-500_000m, 1_000_000m, -550_000m), (await fx.Bal("GRNI"), await fx.Bal("INV"), await fx.Bal("AP")));

        await PostPartAsync(fx, "P2", false, (r6.Id, 1, 1, 100_000), (r4.Id, 1, 4, 100_000));
        Assert.Equal("", await RemainingAsync(fx));
        Assert.Equal((0m, 1_000_000m, -1_100_000m), (await fx.Bal("GRNI"), await fx.Bal("INV"), await fx.Bal("AP")));
        Assert.Equal(10m, await fx.S.Db.StockMovements.AsNoTracking().Where(m => m.ItemId == fx.Add).SumAsync(m => m.Quantity));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Phiếu hai dòng 6 và 4, hóa đơn 5 và 2: còn 1 và 2. Đảo thì trả lại 6 và 4.</summary>
    [Fact]
    public async Task PartialInvoice_ReversedOrCancelled_ReturnsTheQuantityOfEachLine()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), true, (6, 600_000), (4, 200_000));
        var inv = await PostPartAsync(fx, "P1", false, (r.Id, 1, 5, 100_000), (r.Id, 2, 2, 50_000));
        Assert.Equal($"{r.Number}/1:1 {r.Number}/2:2", await RemainingAsync(fx));
        Assert.Equal(-200_000m, await fx.Bal("GRNI"));
        await fx.Inv.ReverseAsync(fx.H.Approver, inv.Id, D(3, 5), "Sai số lượng");
        Assert.Equal($"{r.Number}/1:6 {r.Number}/2:4", await RemainingAsync(fx));
        Assert.Equal((-800_000m, 800_000m), (await fx.Bal("GRNI"), await fx.Bal("INV")));

        var draft = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "P2", new InvoiceLineInput(100_000, r.Id, 1, 5)));
        Assert.Equal($"{r.Number}/1:1 {r.Number}/2:4", await RemainingAsync(fx));
        await fx.Inv.CancelAsync(fx.H.Preparer, draft.Id, "Lập nhầm");
        Assert.Equal($"{r.Number}/1:6 {r.Number}/2:4", await RemainingAsync(fx));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>1.000.000 chia ba phần không tròn: hóa đơn cuối nhận phần còn lại nên GRNI đúng 0, kể cả khi một hóa đơn giữa chừng bị đảo và lập lại.</summary>
    [Fact]
    public async Task PartialInvoice_RoundingGoesToTheLastInvoice_EvenAfterAReversalInTheMiddle()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), true, (3, 1_000_000));
        var a = await PostPartAsync(fx, "R1", true, (r.Id, 1, 1, 333_333));
        await PostPartAsync(fx, "R2", true, (r.Id, 1, 1, 333_333));
        await PostPartAsync(fx, "R3", true, (r.Id, 1, 1, 333_334));
        Assert.Equal(0m, await fx.Bal("GRNI"));
        Assert.Equal(1_000_000m, await fx.Bal("INV"));
        await fx.Inv.ReverseAsync(fx.H.Approver, a.Id, D(3, 5), "Lập lại");
        await PostPartAsync(fx, "R4", true, (r.Id, 1, 1, 333_333));
        Assert.Equal((0m, 1_000_000m), (await fx.Bal("GRNI"), await fx.Bal("INV")));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Hóa đơn một phần lệch giá: chỉ so với phần giá trị phiếu tương ứng, phần chênh chia tồn kho / giá vốn như hóa đơn trọn dòng.</summary>
    [Fact]
    public async Task PartialInvoice_AtAnotherPrice_AdjustsOnlyItsOwnShare()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), true, (10, 1_000_000));
        await PostedIssueAsync(fx, 4, D(3, 2), fx.Add);
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "G1", new InvoiceLineInput(110_000, r.Id, 1, 5, VatRate: 10)));
        var w = Assert.Single(await fx.Inv.PriceDifferencesAsync(fx.H.Approver, inv.Id));
        Assert.Equal((500_000m, 550_000m, 50_000m, 30_000m, 20_000m), (w.ReceiptValue, w.InvoiceValue, w.Difference, w.InventoryPart, w.CogsPart));
        Assert.Equal(ErrorCodes.PriceDifference, await CodeOf(() => fx.Inv.PostAsync(fx.H.Approver, inv.Id)));
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, acknowledgePriceDifferences: true);
        Assert.Equal((-500_000m, 630_000m, 420_000m, -605_000m), (await fx.Bal("GRNI"), await fx.Bal("INV"), await fx.Bal("COGS"), await fx.Bal("AP")));
        Assert.Equal(0m, Assert.Single(await fx.S.Stock.ReconcileAsync(fx.H.Auditor, D(12, 31))).Difference);
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Hai phiên cùng lập 7 và 6 trên 10: chỉ một phiên được.</summary>
    [Fact]
    public async Task PartialInvoice_TwoSessionsCannotTakeMoreThanTheReceipt()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), true, (10, 1_000_000));
        async Task<string?> Take(string no, decimal qty)
        {
            using var s = fx.H.NewScope();
            var svc = new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, fx.H.Clock);
            try { await svc.CreateAsync(fx.H.Preparer, Purchase(fx, no, new InvoiceLineInput(100_000, r.Id, 1, qty))); return null; }
            catch (DomainException e) { return e.Code; }
        }
        var results = await Task.WhenAll(Take("S1", 7), Take("S2", 6));
        Assert.Single(results, x => x is null);
        Assert.Single(results, x => x == ErrorCodes.OverInvoiced);
    }

    /// <summary>Trả hàng của hóa đơn từng phần chỉ trong số lượng của chính hóa đơn đó.</summary>
    [Fact]
    public async Task PartialInvoice_PurchaseReturn_IsLimitedToThatInvoice()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), true, (10, 1_000_000));
        var inv = await PostPartAsync(fx, "T1", false, (r.Id, 1, 4, 100_000));
        await Assert.ThrowsAsync<DomainException>(() => fx.Inv.CreatePurchaseReturnIssueAsync(fx.H.Preparer, inv.Id, 1, 5, D(3, 7)));
        fx.S.Db.ChangeTracker.Clear();
        await fx.Inv.CreatePurchaseReturnIssueAsync(fx.H.Preparer, inv.Id, 1, 4, D(3, 7));
    }

    /// <summary>LT03: phiếu nháp hai dòng, hóa đơn chỉ có dòng 1. Ghi sổ kéo theo cả phiếu nên phải báo dòng 2 và bắt xác nhận.</summary>
    [Fact]
    public async Task DraftReceipt_LinesOutsideTheInvoice_AreShownAndMustBeAcknowledged()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), false, (6, 0), (4, 0));
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "N1", new InvoiceLineInput(100_000, r.Id, 1)));
        var w = Assert.Single(await fx.Inv.PriceDifferencesAsync(fx.H.Approver, inv.Id));
        Assert.Equal((PriceDifferenceWarning.UninvoicedLine, 2, 4m, 0m, "PHU"), (w.Kind, w.LineNo, w.ReceiptQuantity, w.ReceiptValue, w.ItemCode));
        Assert.Equal(ErrorCodes.PriceDifference, await CodeOf(() => fx.Inv.PostAsync(fx.H.Approver, inv.Id)));
        fx.S.Db.ChangeTracker.Clear();
        Assert.Equal(StockDocumentStatus.Draft, (await fx.S.Db.StockDocuments.AsNoTracking().SingleAsync(d => d.Id == r.Id)).Status);
        Assert.Equal((0m, 0m), (await fx.Bal("INV"), await fx.Bal("AP")));

        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, acknowledgePriceDifferences: true);
        Assert.Equal($"{r.Number}/2:4", await RemainingAsync(fx));
        // Hóa đơn của dòng còn lại đến sau: chênh so với giá tạm 0 vào tồn kho sau khi xác nhận, phiếu không nhập lần hai.
        await PostPartAsync(fx, "N2", true, (r.Id, 2, 4, 50_000));
        Assert.Equal((0m, 800_000m), (await fx.Bal("GRNI"), await fx.Bal("INV")));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Hóa đơn bao đủ các dòng của phiếu nháp: đặt giá hết rồi mới ghi phiếu một lần, không sinh điều chỉnh giá trị và không hỏi lại.</summary>
    [Fact]
    public async Task DraftReceipt_AllLinesOnTheInvoice_AreValuedBeforeTheReceiptIsPosted()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), false, (6, 0), (4, 0));
        await PostPartAsync(fx, "N1", false, (r.Id, 1, 6, 100_000), (r.Id, 2, 4, 50_000));
        Assert.Equal((0m, 800_000m), (await fx.Bal("GRNI"), await fx.Bal("INV")));
        Assert.Empty(await fx.S.Db.StockValueAdjustments.AsNoTracking().ToListAsync());
    }

    /// <summary>Phiếu còn nháp thì hóa đơn vẫn phải trọn dòng: một dòng phiếu chỉ có một giá nhập kho.</summary>
    [Fact]
    public async Task DraftReceipt_PartialInvoice_IsRefusedUntilTheReceiptIsPosted()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), false, (10, 1_000_000));
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "N1", new InvoiceLineInput(100_000, r.Id, 1, 4)));
        var e = await Assert.ThrowsAsync<DomainException>(() => fx.Inv.PostAsync(fx.H.Approver, inv.Id));
        Assert.Contains("ghi sổ phiếu nhập trước", e.Message);
        fx.S.Db.ChangeTracker.Clear();
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, r.Id);
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id);
        Assert.Equal((-600_000m, 1_000_000m), (await fx.Bal("GRNI"), await fx.Bal("INV")));
    }

    /// <summary>Phiếu nhập còn hóa đơn mua đã ghi sổ thì không đảo được (GRNI sẽ treo dư Nợ); đảo hết hóa đơn rồi thì đảo được. Hóa đơn nháp không chặn nhưng cũng không ghi sổ được trên phiếu đã đảo.</summary>
    [Fact]
    public async Task ReceiptWithAPostedPurchaseInvoice_IsReversedOnlyAfterItsInvoices()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), true, (10, 1_000_000));
        var a = await PostPartAsync(fx, "P1", false, (r.Id, 1, 4, 100_000));
        var b = await PostPartAsync(fx, "P2", false, (r.Id, 1, 6, 100_000));

        var e = await Assert.ThrowsAsync<DomainException>(() => fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, r.Id, D(3, 5), "Nhập nhầm"));
        Assert.Equal(ErrorCodes.InvalidStateTransition, e.Code);
        Assert.Contains(a.Number, e.Message);
        Assert.Contains(b.Number, e.Message);
        fx.S.Db.ChangeTracker.Clear();
        Assert.Equal((0m, 1_000_000m), (await fx.Bal("GRNI"), await fx.Bal("INV")));

        await fx.Inv.ReverseAsync(fx.H.Approver, a.Id, D(3, 5), "Sai");
        e = await Assert.ThrowsAsync<DomainException>(() => fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, r.Id, D(3, 5), "Nhập nhầm"));
        Assert.DoesNotContain(a.Number, e.Message);
        fx.S.Db.ChangeTracker.Clear();
        await fx.Inv.ReverseAsync(fx.H.Approver, b.Id, D(3, 5), "Sai");

        var draft = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "P3", new InvoiceLineInput(100_000, r.Id, 1, 10)));
        await fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, r.Id, D(3, 5), "Nhập nhầm");
        Assert.Equal((0m, 0m, 0m), (await fx.Bal("GRNI"), await fx.Bal("INV"), await fx.Bal("AP")));
        await Assert.ThrowsAsync<DomainException>(() => fx.Inv.PostAsync(fx.H.Approver, draft.Id, true));
        fx.S.Db.ChangeTracker.Clear();
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Phiếu xuất trả nhà cung cấp cũng đi qua GRNI: còn hóa đơn điều chỉnh giảm đã ghi sổ thì không đảo phiếu.</summary>
    [Fact]
    public async Task PurchaseReturnIssue_WithAPostedCreditNote_IsNotReversed()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), true, (10, 1_000_000));
        var inv = await PostPartAsync(fx, "T1", false, (r.Id, 1, 10, 100_000));
        var issue = await fx.Inv.CreatePurchaseReturnIssueAsync(fx.H.Preparer, inv.Id, 1, 4, D(3, 7));
        var credit = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, new AdjustmentInput(inv.Id, InvoicePurpose.Return, "1C26TAA", "T2", D(3, 7), D(3, 7),
            "Trả hàng", [new AdjustmentLineInput(1, issue.Id, 1)]));
        await fx.Inv.PostAsync(fx.H.Approver, credit.Id);
        var before = (await fx.Bal("GRNI"), await fx.Bal("INV"), await fx.Bal("AP"));
        var e = await Assert.ThrowsAsync<DomainException>(() => fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, issue.Id, D(3, 8), "Trả nhầm"));
        Assert.Contains(credit.Number, e.Message);
        fx.S.Db.ChangeTracker.Clear();
        Assert.Equal(before, (await fx.Bal("GRNI"), await fx.Bal("INV"), await fx.Bal("AP")));

        await fx.Inv.ReverseAsync(fx.H.Approver, credit.Id, D(3, 8), "Trả nhầm");
        await fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, issue.Id, D(3, 8), "Trả nhầm");
        Assert.Equal((0m, 1_000_000m, -1_100_000m), (await fx.Bal("GRNI"), await fx.Bal("INV"), await fx.Bal("AP")));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }
}
