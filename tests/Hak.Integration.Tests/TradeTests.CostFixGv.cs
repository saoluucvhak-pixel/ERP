using Hak.Application.Accounting;
using Hak.Application.Books;
using Hak.Application.Cycles;
using Hak.Application.Reconciliation;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Inventory;
using Hak.Application.Inventory;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Đợt giá vốn (GV01–GV05, quyết định 19–22): điều chỉnh giá vốn sau khi bán hiện trên S35 và phân tích tiêu thụ,: trả hàng và chia hóa đơn theo lũy kế, chênh do thời điểm khi tính giá bình quân cuối tháng,
/// bảng kiểm khóa kỳ đếm phiếu, dòng và đơn vị. Mọi số là số minh họa.
/// </summary>
public partial class TradeTests
{
    private static async Task<CommercialInvoice> SoldAsync(Fx fx, Guid issueId, decimal qty, DateOnly d, string no)
    {
        var sale = await fx.Inv.CreateAsync(fx.H.Preparer, new InvoiceInput(InvoiceKind.Sales, fx.H.Partner["KH01"], "S", no, d, d, "Bán",
            [new InvoiceLineInput(5000, issueId, 1, StockQuantity: qty, VatRate: 10)]));
        return await fx.Inv.PostAsync(fx.H.Approver, sale.Id);
    }

    /// <summary>GV02: bán 3 đơn vị rồi nhận lại đủ qua nhiều lần (1+1+1, 2+1, 1+2, một lần): kho nhận lại đúng giá gốc, giá vốn không còn dư.</summary>
    [Theory]
    [InlineData(10000, new[] { 1, 1, 1 })] [InlineData(10001, new[] { 1, 1, 1 })]
    [InlineData(10000, new[] { 2, 1 })] [InlineData(10001, new[] { 2, 1 })]
    [InlineData(10000, new[] { 1, 2 })] [InlineData(10001, new[] { 1, 2 })]
    [InlineData(10000, new[] { 3 })] [InlineData(10001, new[] { 3 })]
    public async Task Gv02_ReturningEverythingInParts_GivesBackTheExactCost(int cost, int[] parts)
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 3, cost, D(3, 1), fx.Add);
        var issue = await PostedIssueAsync(fx, 3, D(3, 2), fx.Add);
        var sale = await SoldAsync(fx, issue.Id, 3, D(3, 3), "123");
        for (var i = 0; i < parts.Length; i++)
        {
            var ret = await fx.Inv.CreateReturnReceiptAsync(fx.H.Preparer, sale.Id, 1, parts[i], D(3, 5 + i));
            await fx.S.Stock.PostDocumentAsync(fx.H.Approver, ret.Id);
        }
        Assert.Equal(0m, await fx.Bal("COGS"));
        Assert.Equal((decimal)cost, await fx.Bal("INV"));
        await Reconciled137Async(fx);
    }

    /// <summary>GV02: lập đủ các phiếu trả hàng nháp trước rồi mới ghi sổ, vẫn nhận lại đúng giá gốc; hủy một phiếu nháp thì phần đó được trả lại cho lần sau.</summary>
    [Fact]
    public async Task Gv02_DraftReturnsCountAsReturned_AndACancelledDraftFreesItsShare()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 3, 10000, D(3, 1), fx.Add);
        var issue = await PostedIssueAsync(fx, 3, D(3, 2), fx.Add);
        var sale = await SoldAsync(fx, issue.Id, 3, D(3, 3), "123");
        var a = await fx.Inv.CreateReturnReceiptAsync(fx.H.Preparer, sale.Id, 1, 1, D(3, 5));
        var b = await fx.Inv.CreateReturnReceiptAsync(fx.H.Preparer, sale.Id, 1, 1, D(3, 6));
        Assert.Equal((3333m, 3334m), (a.Lines.Single().Amount!.Value, b.Lines.Single().Amount!.Value));
        await fx.S.Stock.CancelDocumentAsync(fx.H.Preparer, a.Id, "Lập nhầm");
        var c = await fx.Inv.CreateReturnReceiptAsync(fx.H.Preparer, sale.Id, 1, 2, D(3, 7));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, b.Id);
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, c.Id);
        Assert.Equal(0m, await fx.Bal("COGS"));
        Assert.Equal(10000m, await fx.Bal("INV"));
        await Reconciled137Async(fx);
    }

    /// <summary>GV03: một phiếu xuất 3 đơn vị chia ba hóa đơn: phân tích tiêu thụ và S35 cộng đúng giá vốn; phần của một hóa đơn không đổi khi chỉ lọc ngày của nó.</summary>
    [Theory]
    [InlineData(10000, 3334)]
    [InlineData(10001, 3333)]
    public async Task Gv03_OneIssueOverThreeInvoices_KeepsTheTotal_AndEachShareIsStable(int cost, int second)
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 3, cost, D(3, 1), fx.Add);
        var issue = await PostedIssueAsync(fx, 3, D(3, 2), fx.Add);
        for (var i = 0; i < 3; i++) await SoldAsync(fx, issue.Id, 1, D(3, 3 + i), $"12{i}");
        var reports = new SalesReportService(fx.S.Db, fx.S.Settlement);
        var books = new DetailBookService(fx.S.Db);
        Assert.Equal((decimal)cost, await fx.Bal("COGS"));
        Assert.Equal((decimal)cost, (await reports.AnalyseAsync(fx.H.Auditor, D(3, 1), D(3, 31))).TotalCost);
        Assert.Equal((decimal?)cost, (await books.SalesAsync(fx.H.Auditor, fx.Add, D(3, 1), D(3, 31))).Cost);
        Assert.Equal((decimal)second, (await reports.AnalyseAsync(fx.H.Auditor, D(3, 4), D(3, 4))).TotalCost);
        Assert.Equal((decimal?)second, (await books.SalesAsync(fx.H.Auditor, fx.Add, D(3, 4), D(3, 4))).Cost);
    }

    /// <summary>GV03 đối chứng: một hóa đơn nhận cả dòng xuất như trước.</summary>
    [Fact]
    public async Task Gv03_OneInvoiceTakesTheWholeIssue()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 3, 10001, D(3, 1), fx.Add);
        var issue = await PostedIssueAsync(fx, 3, D(3, 2), fx.Add);
        await SoldAsync(fx, issue.Id, 3, D(3, 3), "123");
        Assert.Equal(10001m, (await new SalesReportService(fx.S.Db, fx.S.Settlement).AnalyseAsync(fx.H.Auditor, D(3, 1), D(3, 31))).TotalCost);
    }

    private static async Task<Guid> MonthlyAverageMarchAsync(Fx fx)
    {
        var k = await Warehouse137Async(fx, "K-BQT", CostingMethod.MonthlyAverage);
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Issue, k, 6, null, D(3, 5), "COGS");
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 2_000_000, D(3, 20));
        await Move137Async(fx, StockDocumentType.Issue, k, 8, null, D(3, 25), "COGS");
        return k;
    }

    /// <summary>GV04: sau khi tính giá bình quân tháng ngày 31/03, xem đối chiếu ngày 15/03: 900.000 là chênh do thời điểm (chuyển kỳ), không phải chênh lệch; cuối tháng khớp.</summary>
    [Fact]
    public async Task Gv04_MidMonthAfterMonthlyCosting_IsATimingDifference_NotAMismatch()
    {
        using var fx = await SetupAsync();
        var k = await MonthlyAverageMarchAsync(fx);
        await fx.S.Stock.RunMonthlyCostingAsync(fx.H.Approver, k, (await fx.S.Db.AccountingPeriods.SingleAsync(p => p.PeriodNo == 3)).Id);
        var row = (await fx.S.Stock.ReconcileAsync(fx.H.Auditor, D(3, 15))).Single(r => r.AccountCode == "INV");
        Assert.Equal((-900_000m, -900_000m), (row.Difference, row.UnpostedCostingValue));
        var item = await fx.S.Reconciliation.ItemAsync(fx.H.Auditor, "INVENTORY", null, D(3, 1), D(3, 15));
        Assert.Equal(ReconcileStatus.CarryOver, item.Status);
        Assert.Contains(item.Lines, l => l.Status == ReconcileStatus.CarryOver && l.Left == -900_000m);
        Assert.DoesNotContain(item.Lines, l => l.Status == ReconcileStatus.Difference);
        await Reconciled137Async(fx);
    }

    /// <summary>GV04: thêm bút toán tay 50.000 vào TK kho cùng kỳ: phần 50.000 vẫn là chênh lệch, không bị che bởi phần chênh do thời điểm.</summary>
    [Fact]
    public async Task Gv04_AManualEntryStillShowsAsADifference()
    {
        using var fx = await SetupAsync();
        var k = await MonthlyAverageMarchAsync(fx);
        await fx.S.Stock.RunMonthlyCostingAsync(fx.H.Approver, k, (await fx.S.Db.AccountingPeriods.SingleAsync(p => p.PeriodNo == 3)).Id);
        await fx.H.PostedAsync(fx.S, new VoucherInput(VoucherTypes.General, D(3, 10), D(3, 10), "Ghi tay vào kho", [new(fx.A("INV"), Side.Debit, 50_000), new(fx.A("COGS"), Side.Credit, 50_000)]));
        var item = await fx.S.Reconciliation.ItemAsync(fx.H.Auditor, "INVENTORY", null, D(3, 1), D(3, 15));
        Assert.Equal(ReconcileStatus.Difference, item.Status);
        var wrong = Assert.Single(item.Lines, l => l.Status == ReconcileStatus.Difference && l.Check == "Sổ kho và sổ cái");
        Assert.Equal(-50_000m, wrong.Difference);
        Assert.Contains(item.Lines, l => l.Status == ReconcileStatus.CarryOver && l.Left == -900_000m);
    }

    /// <summary>GV05: bảng kiểm khóa kỳ đếm phiếu và dòng chờ tính giá, ghi số lượng theo vật tư và đơn vị, không đặt số lượng vào cột tiền; vẫn chặn khóa.</summary>
    [Fact]
    public async Task Gv05_PendingCosting_CountsDocumentsAndLines_AndKeepsUnitsApart()
    {
        using var fx = await SetupAsync();
        var k = await MonthlyAverageMarchAsync(fx);
        var march = (await fx.S.Db.AccountingPeriods.SingleAsync(p => p.PeriodNo == 3)).Id;
        var check = new PeriodCloseChecklistService(fx.S.Db, fx.S.Stock, fx.S.Settlement, fx.S.Assets, fx.S.Loans, fx.Inv, fx.S.Setup, new VatOffsetService(fx.S.Db, fx.S.Engine, fx.S.Audit, fx.H.Clock), fx.S.Audit);
        var item = (await check.ForPeriodAsync(fx.H.Auditor, march)).Items.Single(i => i.Code == "COSTING_PENDING");
        Assert.Equal(("Blocking", 2, (decimal?)null), (item.Severity, item.Count, item.Amount));
        Assert.Contains("2 phiếu, 2 dòng", item.Detail);
        Assert.Contains("14", item.Detail);
        await fx.S.Stock.RunMonthlyCostingAsync(fx.H.Approver, k, march);
        item = (await check.ForPeriodAsync(fx.H.Auditor, march)).Items.Single(i => i.Code == "COSTING_PENDING");
        Assert.Equal(("Ok", 0), (item.Severity, item.Count));
    }

    /// <summary>
    /// GV01: nhập 10 đơn vị 10.000, xuất bán 4, cước 1.000 phân bổ trước hoặc sau khi bán. Sổ cái 4.400 / 6.600 như cũ; phân tích tiêu thụ và S35 đều ra 4.400.
    /// Cước về sau khi bán thì 400 là dòng điều chỉnh riêng theo ngày phân bổ (giá vốn gốc của hóa đơn vẫn 4.000).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Gv01_FreightAllocatedBeforeOrAfterTheSale_ShowsInTheSalesBook(bool early)
    {
        using var fx = await SetupAsync();
        var r = await PostedReceiptAsync(fx, 10, 10000, D(3, 1), fx.Add);
        async Task Land() { var (id, _) = await FreightAsync(fx, 1000, D(3, 2)); await LandAsync(fx, new(D(3, early ? 3 : 8), LandedCostBasis.Value, "Cước", [new(id, 1000)], [new(r.Id, 1)])); }
        if (early) await Land();
        var issue = await PostedIssueAsync(fx, 4, D(3, 5), fx.Add);
        await SoldAsync(fx, issue.Id, 4, D(3, 6), "123");
        if (!early) await Land();
        var rep = await new SalesReportService(fx.S.Db, fx.S.Settlement).AnalyseAsync(fx.H.Auditor, D(3, 1), D(3, 31));
        var book = await new DetailBookService(fx.S.Db).SalesAsync(fx.H.Auditor, fx.Add, D(3, 1), D(3, 31));
        Assert.Equal((4400m, 6600m), (await fx.Bal("COGS"), await fx.Bal("INV")));
        Assert.Equal((4400m, (decimal?)4400m), (rep.TotalCost, book.Cost));
        Assert.Equal(early ? 0m : 400m, book.CostAdjustment);
        Assert.Equal(4400m, Assert.Single(rep.ByPartner).Cost);
        // Kỳ chỉ gồm ngày bán (cước về ngày 8): giá vốn gốc 4.000; cước thuộc kỳ của ngày phân bổ, không đưa ngược về kỳ bán.
        if (!early) Assert.Equal(4000m, (await new SalesReportService(fx.S.Db, fx.S.Settlement).AnalyseAsync(fx.H.Auditor, D(3, 6), D(3, 6))).TotalCost);
        await Reconciled137Async(fx);
    }

    /// <summary>GV01: đảo bảng phân bổ cước đã ghi sau khi bán thì dòng điều chỉnh cũng được gỡ, báo cáo khớp sổ cái.</summary>
    [Fact]
    public async Task Gv01_ReversingTheFreight_TakesTheAdjustmentBackOut()
    {
        using var fx = await SetupAsync();
        var r = await PostedReceiptAsync(fx, 10, 10000, D(3, 1), fx.Add);
        var issue = await PostedIssueAsync(fx, 4, D(3, 5), fx.Add);
        await SoldAsync(fx, issue.Id, 4, D(3, 6), "123");
        var (id, _) = await FreightAsync(fx, 1000, D(3, 2));
        var done = await LandAsync(fx, new(D(3, 8), LandedCostBasis.Value, "Cước", [new(id, 1000)], [new(r.Id, 1)]));
        await Landed(fx).ReverseAsync(fx.H.Approver, done.Id, D(3, 9), "Phân bổ nhầm", done.RowVersion);
        var rep = await new SalesReportService(fx.S.Db, fx.S.Settlement).AnalyseAsync(fx.H.Auditor, D(3, 1), D(3, 31));
        Assert.Equal(await fx.Bal("COGS"), rep.TotalCost);
        Assert.Equal(4000m, rep.TotalCost);
        await Reconciled137Async(fx);
    }

    /// <summary>GV01: bán một phần lượng xuất (xuất 4, hóa đơn 2): cước sau bán chỉ tính phần của 2 đơn vị đã lập hóa đơn.</summary>
    [Fact]
    public async Task Gv01_OnlyTheInvoicedPartOfTheIssueTakesTheAdjustment()
    {
        using var fx = await SetupAsync();
        var r = await PostedReceiptAsync(fx, 10, 10000, D(3, 1), fx.Add);
        var issue = await PostedIssueAsync(fx, 4, D(3, 5), fx.Add);
        await SoldAsync(fx, issue.Id, 2, D(3, 6), "123");
        var (id, _) = await FreightAsync(fx, 1000, D(3, 2));
        await LandAsync(fx, new(D(3, 8), LandedCostBasis.Value, "Cước", [new(id, 1000)], [new(r.Id, 1)]));
        var book = await new DetailBookService(fx.S.Db).SalesAsync(fx.H.Auditor, fx.Add, D(3, 1), D(3, 31));
        Assert.Equal((200m, (decimal?)2200m), (book.CostAdjustment, book.Cost));
    }
}
