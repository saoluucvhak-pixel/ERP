using Hak.Application.Accounting;
using Hak.Application.Cycles;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Sổ chi tiết bán hàng (S35): doanh thu, khoản trừ, giá vốn khớp sổ cái, kể cả trả hàng, giảm giá, đảo hóa đơn và bút toán ghi ngoài hóa đơn.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task SalesBook_TiesToTheLedger_WithReturnsDiscountsReversalsAndManualEntries()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        await PostedReceiptAsync(fx, 200, 12_000_000, D(3, 1), fx.Add);                                    // 60.000/kg
        async Task<CommercialInvoice> Sell(string no, decimal qty, decimal price, int day)
        {
            var issue = await PostedIssueAsync(fx, qty, D(3, day), fx.Add);
            return await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26T", no, D(3, day), D(3, day), "Bán phụ gia", [new InvoiceLineInput(price, issue.Id, 1, VatRate: 10)]))).Id);
        }
        var first = await Sell("1", 50, 100_000, 3);
        var service = await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, ServiceInvoice(fx, InvoiceKind.Sales, "2", new InvoiceLineInput(700_000, Quantity: 1, AccountId: fx.A("SALESREV"), VatRate: 10)))).Id);
        var back = await fx.Inv.CreateReturnReceiptAsync(h.Preparer, first.Id, 1, 10, D(3, 10));
        await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAdjustmentAsync(h.Preparer, new AdjustmentInput(first.Id, InvoicePurpose.Return, "1C26T", "3", D(3, 10), D(3, 10), "Trả 10 kg", [new AdjustmentLineInput(1, back.Id, 1)]))).Id);
        await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAdjustmentAsync(h.Preparer, new AdjustmentInput(first.Id, InvoicePurpose.Discount, "1C26T", "4", D(3, 11), D(3, 11), "Giảm giá", [new AdjustmentLineInput(1, Amount: 250_000)]))).Id);

        var books = new SalesReportService(s.Db, s.Settlement);
        async Task<SalesBook> All(DateOnly from, DateOnly to)
        {
            var b = await books.SalesBookAsync(h.Auditor, null, from, to);
            var tb = (await s.Ledger.TrialBalanceAsync(h.Auditor, from, to)).Rows.ToDictionary(r => r.AccountCode);
            decimal Net(string code) => tb.TryGetValue(code, out var r) ? r.PeriodCredit - r.PeriodDebit : 0;
            Assert.Equal((Net("SALESREV"), -Net("SALESRET") - Net("SALESDISC")), (b.Revenue + b.OutsideRevenue, b.Deduction + b.OutsideDeduction));
            Assert.Equal(-Net("COGS"), b.Cost);
            Assert.Equal((0, 0), (b.UncostedLines, b.Unmatched.Count));
            return b;
        }
        var march = await All(D(3, 1), D(3, 31));
        Assert.Equal((5_700_000m, 1_250_000m, 4_450_000m, 2_400_000m, 2_050_000m), (march.Revenue, march.Deduction, march.NetRevenue, march.Cost, march.GrossProfit));
        Assert.Equal((50m, "kg", 100_000m, 5_000_000m, null), (march.Rows[0].Quantity, march.Rows[0].Unit, march.Rows[0].UnitPrice, march.Rows[0].Revenue, march.Rows[0].Deduction));

        // Mở theo từng mặt hàng: chỉ các dòng của mặt hàng đó, tổng các mặt hàng và dòng không gắn mặt hàng bằng cả sổ.
        var one = await books.SalesBookAsync(h.Auditor, fx.Add, D(3, 1), D(3, 31));
        Assert.Equal((5_000_000m, 1_250_000m, 2_400_000m, 3), (one.Revenue, one.Deduction, one.Cost, one.Rows.Count));
        Assert.Equal("PHU", Assert.Single(one.Items).Code);

        // Hóa đơn đảo ở tháng sau: tháng 3 giữ nguyên, tháng 4 ghi số âm. Bút toán tay vào doanh thu nằm ở phần ngoài hóa đơn.
        await fx.Inv.ReverseAsync(h.Approver, service.Id, D(4, 2), "Lập nhầm");
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(4, 3), D(4, 3), "Doanh thu ghi tay", [new(h.Acc["CASH"], Side.Debit, 90_000), new(fx.A("SALESREV"), Side.Credit, 90_000)]));
        Assert.Equal(5_700_000m, (await All(D(3, 1), D(3, 31))).Revenue);
        var april = await All(D(4, 1), D(4, 30));
        Assert.Equal((-700_000m, 90_000m), (april.Revenue, april.OutsideRevenue));
        Assert.StartsWith("Đảo: ", Assert.Single(april.Rows).Description);
        Assert.Equal((-1m, -700_000m), (april.Rows[0].Quantity, april.Rows[0].Revenue));

        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => books.SalesBookAsync(h.Auditor, Guid.NewGuid(), D(3, 1), D(3, 31))));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => books.SalesBookAsync(h.Preparer with { Permissions = new HashSet<string>() }, null, D(3, 1), D(3, 31))));
    }
}
