using Hak.Application.Cycles;
using Hak.Application.Loans;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Trade;
using Xunit;

namespace Hak.Integration.Tests;

/// <summary>Kế hoạch tiền và hàng chờ thu / chi tính cả hóa đơn ngoại tệ, kể cả sau khi đánh giá lại cuối kỳ.</summary>
public partial class TradeTests
{
    private static CashPlanService CashPlanOf(Fx fx)
        => new(fx.S.Db, fx.S.Ledger, new SalesReportService(fx.S.Db, fx.S.Settlement), fx.S.PaymentAcceptances, new LoanScheduleService(fx.S.Db, fx.S.Audit, fx.H.Clock));

    private static async Task<CommercialInvoice> UsdSaleAsync(Fx fx, string no, decimal amount, decimal? vat = null, DateOnly? day = null, decimal rate = 25_000)
    {
        var on = day ?? D(3, 5);
        var d = await fx.Inv.CreateAsync(fx.H.Preparer, new(InvoiceKind.Sales, fx.H.Partner["KH01"], "TFS", no, on, on, "Bán USD",
            [new(amount, Quantity: 1, AccountId: fx.A("SALESREV"), VatRate: vat)], DueDate: D(4, 10), Currency: "USD", ExchangeRate: rate));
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

    /// <summary>Kế hoạch tiền quy đổi theo tỷ giá mới nhất đã biết, không theo tỷ giá lúc lập từng hóa đơn; sổ sách và hàng chờ không đổi.</summary>
    [Fact]
    public async Task FxCashPlan_ConvertsEveryForeignInvoiceAtTheCurrentRate()
    {
        using var fx = await FxQueueSetupAsync();
        await UsdPurchaseAsync(fx, "N1");                                  // 1.000 USD ở 25.000 + thuế 2.500.000 đồng
        await UsdSaleAsync(fx, "N2", 2_000);                                // 2.000 USD ở 25.000
        await UsdSaleAsync(fx, "N3", 100, day: D(3, 20), rate: 26_000);     // tỷ giá mới hơn
        var svc = CashPlanOf(fx);
        var p = await svc.PlanAsync(fx.H.Auditor, D(3, 20), 4);
        Assert.Equal((54_600_000m, 28_500_000m), (p.TotalInflow, p.TotalOutflow));
        var r = Assert.Single(p.Rates);
        Assert.Equal(("USD", 26_000m, 26_000m, (DateOnly?)D(3, 20)), (r.Currency, r.ReceivableRate, r.PayableRate, r.Date));
        // Xem lại một ngày trước đó thì không dùng tỷ giá của ngày sau.
        Assert.Equal((50_000_000m, 25_000m), await svc.PlanAsync(fx.H.Auditor, D(3, 19), 4) is var q ? (q.TotalInflow, q.Rates[0].ReceivableRate) : default);
        // Giá trị ghi sổ còn nợ không đổi.
        Assert.Equal(52_600_000m, (await new SalesReportService(fx.S.Db, fx.S.Settlement).ReceivableQueueAsync(fx.H.Auditor, D(3, 20))).Sum(x => x.Open));

        // Đánh giá lại mới hơn hóa đơn: phải thu theo tỷ giá dư Nợ, phải trả theo tỷ giá dư Có.
        await fx.S.Fx.RevalueAsync(fx.H.Approver, D(3, 31), [new FxRate("USD", 25_500, 25_700)], "NH 31/03");
        p = await svc.PlanAsync(fx.H.Auditor, D(3, 31), 4);
        Assert.Equal((53_550_000m, 28_200_000m), (p.TotalInflow, p.TotalOutflow));
    }

    [Fact]
    public async Task FxCashPlan_UsesTheRateTypedByTheUser_AndRefusesBadOnes()
    {
        using var fx = await FxQueueSetupAsync();
        await UsdPurchaseAsync(fx, "T1");
        await UsdSaleAsync(fx, "T2", 2_000);
        var svc = CashPlanOf(fx);
        var p = await svc.PlanAsync(fx.H.Auditor, D(3, 31), 4, CashPlanService.ParseRates("usd:27000.5"));
        Assert.Equal((54_001_000m, 29_500_500m), (p.TotalInflow, p.TotalOutflow));
        Assert.Equal((27_000.5m, "người xem nhập"), (p.Rates[0].PayableRate, p.Rates[0].Source));
        foreach (var bad in new[] { "USD", "USD:0", "USD:-1", "USD:abc", "USD:1,USD:2", "USD:1.1234567" })
            Assert.Equal(ErrorCodes.ValidationFailed, Assert.Throws<DomainException>(() => CashPlanService.ParseRates(bad)).Code);
        Assert.Empty(CashPlanService.ParseRates(null));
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

    /// <summary>Đợt rà mã 29/12/2026: báo cáo thu tiền tính cả thu ngoại tệ theo hóa đơn, phiếu thu bị đảo thì bút toán đảo trừ lại vào ngày đảo.</summary>
    [Fact]
    public async Task Collections_CountForeignReceipts_AndReversedReceiptsAreTakenBackOnTheReversalDate()
    {
        using var fx = await FxQueueSetupAsync();
        var (h, s) = (fx.H, fx.S);
        await Phase2Fixture.ConfigureAsync(h, s);
        await UsdSaleAsync(fx, "K1", 1_000);                                                // 1.000 USD ở 25.000 = 25.000.000
        var reports = new SalesReportService(s.Db, s.Settlement);
        var row = Assert.Single(await reports.ReceivableQueueAsync(h.Auditor, D(3, 31)));
        await PostVoucherAsync(fx, (await s.FxPayments.CreateDraftAsync(h.Preparer, new(D(3, 10), fx.A("BANKUSD"), 25_000, "Thu USD", [new(row.SettleJournalLineId, 1_000)]))).Id);
        var wrong = await Phase2Fixture.PostDocAsync(h, s, Phase2Fixture.Receipt(h, 500_000, D(3, 25)));
        var late = await Phase2Fixture.PostDocAsync(h, s, Phase2Fixture.Receipt(h, 300_000, D(3, 27)));
        var march = Assert.Single((await reports.CollectionsAsync(h.Auditor, D(3, 1), D(3, 31))).ByPartner);
        Assert.Equal((25_800_000m, 3), (march.Collected, march.Receipts));

        // Đảo trong tháng: phiếu 500.000 không còn tính. Đảo sang tháng 4: tháng 3 giữ 300.000, tháng 4 trừ lại.
        await s.Engine.ReverseAsync(h.Approver, wrong.Id, D(3, 26), "Thu nhầm");
        h.Clock.UtcNow = new DateTime(2026, 4, 5, 8, 0, 0, DateTimeKind.Utc);
        await s.Engine.ReverseAsync(h.Approver, late.Id, D(4, 2), "Thu nhầm");
        march = Assert.Single((await reports.CollectionsAsync(h.Auditor, D(3, 1), D(3, 31))).ByPartner);
        Assert.Equal((25_300_000m, 2), (march.Collected, march.Receipts));
        var april = await reports.CollectionsAsync(h.Auditor, D(4, 1), D(4, 30));
        Assert.Equal((-300_000m, 0), Assert.Single(april.ByPartner) is var x ? (x.Collected, x.Receipts) : default);
        Assert.Equal(25_000_000m, (await reports.CollectionsAsync(h.Auditor, D(3, 1), D(4, 30))).Total);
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
