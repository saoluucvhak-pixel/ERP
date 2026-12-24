using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>V13.3 mục 7.7: số chưa lập hóa đơn tại một ngày (RS04) và lượng giữ khi có nháp thay thế (RS05).</summary>
public partial class TradeTests
{
    private static InvoiceInput SaleOf(Fx fx, string no, DateOnly date, Guid? replaces, params (Guid Doc, int Line, decimal Qty)[] parts)
        => new(InvoiceKind.Sales, fx.H.Partner["KH01"], "1C26T", no, date, date, "Bán", parts.Select(p => new InvoiceLineInput(200_000, p.Doc, p.Line, p.Qty)).ToList(), ReplacesInvoiceId: replaces);

    private static async Task<StockDocument> SoldAsync(Fx fx, DateOnly date, params decimal[] quantities)
    {
        var d = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, date, date, "Giao hàng",
            quantities.Select(q => new StockLineInput(fx.Add, q, CounterAccountId: fx.A("COGS"))).ToList(), PartnerId: fx.H.Partner["KH01"]));
        return await fx.S.Stock.PostDocumentAsync(fx.H.Approver, d.Id);
    }

    private static async Task<string> OpenNowAsync(Fx fx, InvoiceKind kind = InvoiceKind.Sales)
        => string.Join(" ", (await fx.Inv.SourcesAsync(fx.H.Preparer, kind, D(12, 31))).Select(l => $"{l.LineNo}:{l.RemainingQuantity:0.##}"));

    [Theory]
    [InlineData(InvoiceKind.Sales)]
    [InlineData(InvoiceKind.Purchase)]
    public async Task Uninvoiced_AsOfADate_IsHistory_AndAvailableNowIsSeparate(InvoiceKind kind)
    {
        using var fx = await SetupAsync();
        Guid doc;
        if (kind == InvoiceKind.Purchase) doc = (await ReceiptOfAsync(fx, D(3, 28), true, (10, 1_000_000))).Id;
        else { await PostedReceiptAsync(fx, 50, 5_000_000, D(3, 1), fx.Add); doc = (await SoldAsync(fx, D(3, 28), 10)).Id; }
        async Task<(decimal Remaining, decimal Now, decimal Draft, decimal? Value)> At(int m, int d)
        {
            var l = (await fx.Inv.UninvoicedAsync(fx.H.Auditor, kind, D(m, d))).SingleOrDefault(x => x.StockDocumentId == doc);
            return l is null ? (0, -1, 0, null) : (l.RemainingQuantity, l.AvailableNow, l.DraftQuantity, l.RemainingValue);
        }
        InvoiceInput Input(string no, decimal qty, int m, int d) => kind == InvoiceKind.Purchase
            ? new(kind, fx.H.Partner["NCC01"], "1C26TAA", no, D(m, d), D(m, d), "Mua", [new InvoiceLineInput(100_000, doc, 1, qty)])
            : SaleOf(fx, no, D(m, d), null, (doc, 1, qty));
        decimal? V(decimal v) => kind == InvoiceKind.Purchase ? v : null;

        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Input("H1", 6, 4, 2));
        Assert.Equal((10, 4, 6, V(1_000_000)), await At(4, 2));                 // nháp giữ chỗ, chưa vào số trên sổ
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id);
        Assert.Equal((0, -1, 0, null), await At(3, 27));                       // phiếu kho chưa có
        Assert.Equal((10, 4, 0, V(1_000_000)), await At(3, 31));
        Assert.Equal((4, 4, 0, V(400_000)), await At(4, 2));
        Assert.Equal(ErrorCodes.OverInvoiced, await CodeOf(() => fx.Inv.CreateAsync(fx.H.Preparer, Input("H2", 5, 4, 3))));   // 10 của lịch sử không phải lượng được phép
        fx.S.Db.ChangeTracker.Clear();

        await fx.Inv.ReverseAsync(fx.H.Approver, inv.Id, D(4, 8), "Sai");
        Assert.Equal((4, 10, 0, V(400_000)), await At(4, 5));
        Assert.Equal((10, 10, 0, V(1_000_000)), await At(4, 8));
        if (kind == InvoiceKind.Purchase)
        {
            async Task<decimal> Grni(DateOnly d) => -await fx.S.Ledger.AccountBalanceAsync(fx.H.Auditor, fx.A("GRNI"), d);
            Assert.Equal((1_000_000m, 400_000m, 1_000_000m), (await Grni(D(3, 31)), await Grni(D(4, 5)), await Grni(D(4, 8))));   // khớp sổ cái từng ngày
        }

        // Phiếu kho đảo sau ngày báo cáo vẫn còn ở ngày đó, nhưng hôm nay không lập được nữa.
        await fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, doc, D(4, 10), "Nhầm");
        Assert.Equal((10, 0, 0, V(1_000_000)), await At(4, 9));
        Assert.Equal((0, -1, 0, null), await At(4, 10));
    }

    /// <summary>CK25: phiếu 10; ghi lùi 3 về 30/03 rồi lập 2 cho tháng 4: tại 31/03 tính lại còn 7, nay chỉ còn lập được 5.</summary>
    [Fact]
    public async Task CK25_BackdatedInvoice_ChangesTheHistory_AndTheLimitIsAlwaysTodays()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 50, 5_000_000, D(3, 1), fx.Add);
        var doc = (await SoldAsync(fx, D(3, 28), 10)).Id;
        async Task<(decimal, decimal)> At(DateOnly d) { var l = (await fx.Inv.UninvoicedAsync(fx.H.Auditor, InvoiceKind.Sales, d)).Single(x => x.StockDocumentId == doc); return (l.RemainingQuantity, l.AvailableNow); }
        Assert.Equal((10m, 10m), await At(D(3, 31)));
        await fx.Inv.PostAsync(fx.H.Approver, (await fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "K1", D(3, 30), null, (doc, 1, 3)))).Id);
        await fx.Inv.PostAsync(fx.H.Approver, (await fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "K2", D(4, 6), null, (doc, 1, 2)))).Id);
        Assert.Equal((7m, 5m), await At(D(3, 31)));
        Assert.Equal((5m, 5m), await At(D(4, 6)));
        Assert.Equal(ErrorCodes.OverInvoiced, await CodeOf(() => fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "K3", D(4, 7), null, (doc, 1, 6)))));
    }

    [Fact]
    public async Task ReplacementDraft_KeepsTheOriginalQuantity_UntilItIsPosted()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 50, 5_000_000, D(3, 1), fx.Add);
        var issue = await SoldAsync(fx, D(3, 2), 10);
        var a = await fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "A", D(3, 3), null, (issue.Id, 1, 10)));
        await fx.Inv.PostAsync(fx.H.Approver, a.Id);
        var b = await fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "B", D(3, 4), a.Id, (issue.Id, 1, 6)));

        Assert.Equal("", await OpenNowAsync(fx));
        Assert.Equal(ErrorCodes.OverInvoiced, await CodeOf(() => fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "C", D(3, 4), null, (issue.Id, 1, 4)))));
        fx.S.Db.ChangeTracker.Clear();
        await fx.Inv.CancelAsync(fx.H.Preparer, b.Id, "Không thay nữa");
        Assert.Equal("", await OpenNowAsync(fx));

        b = await fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "B2", D(3, 4), a.Id, (issue.Id, 1, 6)));
        await fx.Inv.PostAsync(fx.H.Approver, b.Id);
        Assert.Equal("1:4", await OpenNowAsync(fx));
        var c = await fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "C", D(3, 5), null, (issue.Id, 1, 4)));
        await fx.Inv.PostAsync(fx.H.Approver, c.Id);
        Assert.Equal(-2_000_000m, await fx.Bal("SALESREV"));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Phần chồng nhau giữ một lần theo từng dòng nguồn; không lấy chênh ròng giữa hai dòng khác nhau.</summary>
    [Fact]
    public async Task ReplacementDraft_LargerOrOnOtherLines_HoldsTheLargerQuantityPerLine()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 50, 5_000_000, D(3, 1), fx.Add);
        var issue = await SoldAsync(fx, D(3, 2), 10, 10);                    // hai dòng cùng mã hàng
        var a = await fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "A", D(3, 3), null, (issue.Id, 1, 6)));
        await fx.Inv.PostAsync(fx.H.Approver, a.Id);
        var b = await fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "B", D(3, 4), a.Id, (issue.Id, 1, 8), (issue.Id, 2, 3)));
        Assert.Equal("1:2 2:7", await OpenNowAsync(fx));
        await fx.Inv.CancelAsync(fx.H.Preparer, b.Id, "Lập lại");
        Assert.Equal("1:4 2:10", await OpenNowAsync(fx));

        b = await fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "B2", D(3, 4), a.Id, (issue.Id, 2, 6)));   // chuyển hẳn sang dòng 2
        Assert.Equal("1:4 2:4", await OpenNowAsync(fx));
        // Hai dòng hóa đơn cùng một dòng phiếu trong bản thay thế cộng dồn.
        await fx.Inv.CancelAsync(fx.H.Preparer, b.Id, "Lập lại");
        Assert.Equal(ErrorCodes.OverInvoiced, await CodeOf(() => fx.Inv.CreateAsync(fx.H.Preparer, SaleOf(fx, "B3", D(3, 4), a.Id, (issue.Id, 1, 6), (issue.Id, 1, 5)))));
        fx.S.Db.ChangeTracker.Clear();
    }

    /// <summary>Lỗi xảy ra SAU bước đảo hóa đơn gốc (chênh giá chưa xác nhận): cả giao dịch hoàn lại, gốc còn hiệu lực và vẫn giữ lượng.</summary>
    [Fact]
    public async Task ReplacementPosting_FailingAfterTheOriginalWasReversed_LeavesTheOriginalInForce()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), true, (10, 1_000_000));
        var a = await PostPartAsync(fx, "A", false, (r.Id, 1, 10, 100_000));
        InvoiceInput Replace(string no, decimal qty) => new(InvoiceKind.Purchase, fx.H.Partner["NCC01"], "1C26TAA", no, D(3, 4), D(3, 4), "Thay thế", [new InvoiceLineInput(110_000, r.Id, 1, qty, VatRate: 10)], ReplacesInvoiceId: a.Id);
        var b = await fx.Inv.CreateAsync(fx.H.Preparer, Replace("B", 6));
        Assert.Equal(ErrorCodes.PriceDifference, await CodeOf(() => fx.Inv.PostAsync(fx.H.Approver, b.Id)));
        fx.S.Db.ChangeTracker.Clear();
        Assert.Equal((0m, 1_000_000m, -1_100_000m), (await fx.Bal("GRNI"), await fx.Bal("INV"), await fx.Bal("AP")));
        Assert.Equal("", await OpenNowAsync(fx, InvoiceKind.Purchase));
        await fx.Inv.PostAsync(fx.H.Approver, b.Id, acknowledgePriceDifferences: true);
        Assert.Equal((-400_000m, 1_060_000m, -726_000m), (await fx.Bal("GRNI"), await fx.Bal("INV"), await fx.Bal("AP")));
        Assert.Equal("1:4", await OpenNowAsync(fx, InvoiceKind.Purchase));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }
}
