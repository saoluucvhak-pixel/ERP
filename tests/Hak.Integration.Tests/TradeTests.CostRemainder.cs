using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Application.Cycles;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>Lỗi 13 (đợt 5, 28/12/2026): một phiếu xuất chia cho nhiều hóa đơn, tổng giá vốn trên báo cáo phải bằng đúng giá trị phiếu xuất, phần lẻ dồn vào hóa đơn cuối. Dữ liệu giả.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task CostRemainder_IssueSplitAcrossThreeInvoices_ReportsTheWholeIssueValue()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await PostedReceiptAsync(fx, 3, 1_000_000, D(3, 1), fx.Add);
        var issue = await s.Stock.PostDocumentAsync(h.Approver, (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, 2), D(3, 2), "Xuất bán",
            [new StockLineInput(fx.Add, 3, CounterAccountId: fx.A("COGS"))], PartnerId: h.Partner["KH01"]))).Id);
        var issued = await fx.Bal("COGS");
        Assert.Equal(1_000_000m, issued);
        foreach (var no in new[] { "901", "902", "903" })
            await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26T", no, D(3, 3), D(3, 3), "Bán",
                [new InvoiceLineInput(500_000, issue.Id, 1, 1)]))).Id);

        var sales = await new SalesReportService(s.Db, s.Settlement).AnalyseAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal(1_000_000m, sales.TotalCost);                         // trước đây 999.999: mỗi hóa đơn làm tròn riêng 333.333
        Assert.Equal(1_000_000m, sales.ByItem.Sum(r => r.Cost));
        Assert.Equal(issued, await fx.Bal("COGS"));                         // sổ không đổi: chỉ báo cáo chia lại phần lẻ
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
