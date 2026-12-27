using Hak.Application.Accounting;
using Hak.Application.Trade;
using Hak.Domain.Ledger;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>Sổ nhật ký mua hàng (S03a3), bán hàng (S03a4) lập từ hóa đơn thật.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task SpecialBook_Purchases_AddUpToThePayable_AndReturnsAreNegative()
    {
        using var fx = await SetupAsync();
        await PostedReceiptAsync(fx, 10, 500_000, D(3, 1), fx.Add);          // hàng về chưa có hóa đơn
        var invoice = await PostedPurchaseOfAdditiveAsync(fx);               // 100 kg, 5.000.000, thuế 10%
        var issue = await fx.Inv.CreatePurchaseReturnIssueAsync(fx.H.Preparer, invoice.Id, 1, 20, D(3, 10));
        var credit = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, new AdjustmentInput(invoice.Id, InvoicePurpose.Return, "1C26TAA", "0000311", D(3, 10), D(3, 10), "Trả 20 kg", [new AdjustmentLineInput(1, issue.Id, 1)]));
        await fx.Inv.PostAsync(fx.H.Approver, credit.Id);

        var f = await new SpecialJournalService(fx.S.Db).FormAsync(fx.H.Auditor, SpecialJournal.Purchases, D(3, 1), D(3, 31), null, []);
        Assert.Equal("INV", f.Columns[0].Code);
        Assert.Equal(f.Total.Main, f.Total.Amounts.Sum() + f.Total.Other);
        Assert.Contains(f.Rows, r => r.Main < 0);
        // Có phải trả trừ Nợ phải trả trên sổ cái, gồm cả hàng về chưa có hóa đơn.
        var tb = (await fx.S.Ledger.TrialBalanceAsync(fx.H.Auditor, D(3, 1), D(3, 31))).Rows;
        Assert.Equal(tb.Where(r => r.AccountCode is "AP" or "GRNI").Sum(r => r.PeriodCredit - r.PeriodDebit), f.Total.Main);
        Assert.Equal(tb.Single(r => r.AccountCode == "VATIN") is var vat ? vat.PeriodDebit - vat.PeriodCredit : 0, f.Total.Other);
    }

    [Fact]
    public async Task SpecialBook_Sales_CountRevenueOnly_AndGroupAccountsBeyondThreeColumns()
    {
        using var fx = await SetupAsync();
        foreach (var code in new[] { "R2", "R3", "R4" }) fx.H.Acc[code] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, code, "Doanh thu " + code)).Id;
        var books = new SpecialJournalService(fx.S.Db); var no = 0;
        async Task Sell(string account, decimal price)
        {
            var i = await fx.Inv.CreateAsync(fx.H.Preparer, ServiceInvoice(fx, InvoiceKind.Sales, $"{++no:0000000}", new InvoiceLineInput(price, Quantity: 1, AccountId: fx.A(account), VatRate: 10)));
            await fx.Inv.PostAsync(fx.H.Approver, i.Id);
        }
        await Sell("SALESREV", 100_000); await Sell("SALESREV", 200_000); await Sell("R2", 30_000); await Sell("R2", 30_000); await Sell("R3", 40_000);
        var three = await books.FormAsync(fx.H.Auditor, SpecialJournal.Sales, D(3, 1), D(3, 31), null, []);
        Assert.False(three.HasOther); Assert.Equal(["R2", "R3", "SALESREV"], three.Columns.Select(c => c.Code));
        Assert.Equal((400_000m, 5), (three.Total.Main, three.Rows.Count));   // không gồm thuế 40.000
        await Sell("R4", 50_000);
        var four = await books.FormAsync(fx.H.Auditor, SpecialJournal.Sales, D(3, 1), D(3, 31), null, []);
        Assert.True(four.HasOther); Assert.Equal(["R2", "SALESREV"], four.Columns.Select(c => c.Code));
        Assert.Equal((450_000m, 90_000m), (four.Total.Main, four.Total.Other)); Assert.Equal(four.Total.Main, four.Total.Amounts.Sum() + four.Total.Other);
        var last = fx.S.Db.CommercialInvoices.Single(i => i.InvoiceNo == "0000006");
        await fx.Inv.ReverseAsync(fx.H.Approver, last.Id, D(3, 25), "Lập nhầm");
        Assert.Equal(400_000m, (await books.FormAsync(fx.H.Auditor, SpecialJournal.Sales, D(3, 1), D(3, 31), null, [])).Total.Main);   // sổ còn doanh thu thuần
        Assert.Equal(["R3", "R4"], four.Rows.Where(r => r.Other != null).Select(r => r.OtherAccount));
    }
}
