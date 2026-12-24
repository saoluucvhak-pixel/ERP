using Hak.Application.Cycles;
using Hak.Application.Loans;
using Hak.Domain.Fx;
using Hak.Domain.Trade;
using Xunit;

namespace Hak.Integration.Tests;

/// <summary>Kế hoạch tiền và hàng chờ thu / chi tính cả hóa đơn ngoại tệ, kể cả sau khi đánh giá lại cuối kỳ.</summary>
public partial class TradeTests
{
    private static CashPlanService CashPlanOf(Fx fx)
        => new(fx.S.Db, fx.S.Ledger, new SalesReportService(fx.S.Db, fx.S.Settlement), fx.S.PaymentAcceptances, new LoanScheduleService(fx.S.Db, fx.S.Audit, fx.H.Clock));

    private static async Task<CommercialInvoice> UsdSaleAsync(Fx fx, string no, decimal amount, decimal? vat = null)
    {
        var d = await fx.Inv.CreateAsync(fx.H.Preparer, new(InvoiceKind.Sales, fx.H.Partner["KH01"], "TFS", no, D(3, 5), D(3, 5), "Bán USD",
            [new(amount, Quantity: 1, AccountId: fx.A("SALESREV"), VatRate: vat)], DueDate: D(4, 10), Currency: "USD", ExchangeRate: 25_000));
        return await fx.Inv.PostAsync(fx.H.Approver, d.Id);
    }

    [Fact]
    public async Task FxCashPlan_CountsForeignInvoicesOnBothSides_WithForeignAmountsPerBucket()
    {
        using var fx = await FxQueueSetupAsync();
        await UsdPurchaseAsync(fx, "C1");            // 1.000 USD + thuế 2.500.000, hạn 20/03
        await UsdSaleAsync(fx, "C2", 2_000);         // 2.000 USD, hạn 10/04
        var plan = await CashPlanOf(fx).PlanAsync(fx.H.Auditor, D(3, 31), 4);

        Assert.Equal((50_000_000m, 27_500_000m), (plan.TotalInflow, plan.TotalOutflow));
        Assert.Equal((0m, 27_500_000m), (plan.Buckets[0].Inflow, plan.Buckets[0].Outflow));
        Assert.Equal((50_000_000m, 0m), (plan.Buckets[2].Inflow, plan.Buckets[2].Outflow));
        Assert.Equal(new CashPlanCurrency("USD", 0, 1_000), Assert.Single(plan.Buckets[0].Foreign));
        Assert.Equal(new CashPlanCurrency("USD", 2_000, 0), Assert.Single(plan.Buckets[2].Foreign));
        Assert.Empty(plan.Buckets[1].Foreign);
        Assert.Empty(plan.Notes);
    }

    [Fact]
    public async Task FxReceivableQueue_ShowsForeignAndFunctionalParts_AndLeavesWhenBothAreCollected()
    {
        using var fx = await FxQueueSetupAsync();
        var (h, s) = (fx.H, fx.S);
        await UsdSaleAsync(fx, "S1", 1_000, vat: 10);
        var reports = new SalesReportService(s.Db, s.Settlement);
        var row = Assert.Single(await reports.ReceivableQueueAsync(h.Auditor, D(4, 15)));
        Assert.Equal(("USD", 1_000m, 1_000m, 2_500_000m, 27_500_000m, 27_500_000m), (row.Currency, row.ForeignTotal, row.OpenForeign, row.OpenFunctionalPart, row.Open, row.Total));
        Assert.Equal((h.Acc["AR"], 5), (row.ReceivableAccountId, row.DaysOverdue));

        var overdue = Assert.Single(Assert.Single(await reports.OverdueNoticesAsync(h.Auditor, D(4, 15))).Invoices);
        Assert.Equal(("USD", 1_000m, 2_500_000m), (overdue.Currency, overdue.OpenForeign, overdue.OpenFunctionalPart));

        await PostVoucherAsync(fx, (await s.FxPayments.CreateDraftAsync(h.Preparer, new(D(3, 10), fx.A("BANKUSD"), 25_000, "Thu USD", [new(row.SettleJournalLineId, 1_000)]))).Id);
        row = Assert.Single(await reports.ReceivableQueueAsync(h.Auditor, D(4, 15)));   // còn phần thuế bằng đồng
        Assert.Equal((0m, 2_500_000m, 2_500_000m), (row.OpenForeign, row.OpenFunctionalPart, row.Open));
    }

    [Fact]
    public async Task FxQueues_AfterRevaluation_KeepTheInvoiceAtTheNewRate_AndPointAtTheReopenedLine()
    {
        using var fx = await FxQueueSetupAsync();
        var (h, s) = (fx.H, fx.S);
        var inv = await UsdPurchaseAsync(fx, "R1");
        await UsdSaleAsync(fx, "R2", 2_000);
        var before = Assert.Single(await s.PaymentAcceptances.PayableQueueAsync(h.Auditor, D(3, 30)));
        await s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, null);
        await s.Fx.RevalueAsync(h.Approver, D(3, 31), [new FxRate("USD", 26_000, 26_000)], "NH 31/03");

        var row = Assert.Single(await s.PaymentAcceptances.PayableQueueAsync(h.Auditor, D(3, 31)));
        Assert.Equal((1_000m, 28_500_000m, "AWAITING_ORDER"), (row.OpenForeign, row.Open, row.Stage));
        Assert.NotEqual(before.SettleJournalLineId, row.SettleJournalLineId);
        Assert.Equal(("AWAITING_ORDER", 1_000m), Assert.Single(await s.PaymentAcceptances.InboxAsync(h.Auditor)) is var i ? (i.Stage, i.OpenForeign) : default);
        var due = Assert.Single(await new SalesReportService(s.Db, s.Settlement).ReceivableQueueAsync(h.Auditor, D(3, 31)));
        Assert.Equal((2_000m, 52_000_000m), (due.OpenForeign, due.Open));
        Assert.Equal((52_000_000m, 28_500_000m), await CashPlanOf(fx).PlanAsync(h.Auditor, D(3, 31), 4) is var p ? (p.TotalInflow, p.TotalOutflow) : default);

        // Chứng từ chi lập trên khoản đã mở lại vẫn được nhận ra là đang chờ ghi sổ.
        var pay = await s.FxPayments.CreateDraftAsync(h.Preparer, new(D(3, 31), fx.A("BANKUSD"), null, "Trả NCC", [new(row.SettleJournalLineId!.Value, 1_000)]));
        Assert.Equal(("VOUCHER_PENDING", pay.Id), Assert.Single(await s.PaymentAcceptances.PayableQueueAsync(h.Auditor, D(3, 31))) is var q ? (q.Stage, q.PendingVoucherId!.Value) : default);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task CashPlan_PartlyAcceptedInvoice_CountsOnlyTheAcceptedPartAsAccepted()
    {
        using var fx = await SetupAsync();
        await Phase2Fixture.ConfigureAsync(fx.H, fx.S);
        var inv = await PostedPurchaseOfAdditiveAsync(fx);   // còn nợ 5.500.000, hạn 02/04
        await fx.S.PaymentAcceptances.AcceptAsync(fx.H.Preparer, inv.Id, null, amount: 2_000_000);
        var bucket = (await CashPlanOf(fx).PlanAsync(fx.H.Auditor, D(3, 31), 4)).Buckets[1];
        Assert.Equal((5_500_000m, 2_000_000m), (bucket.Outflow, bucket.OutflowAccepted));
    }
}
