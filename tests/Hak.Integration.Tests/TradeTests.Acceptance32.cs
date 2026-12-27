using Hak.Application.Accounting;
using Hak.Application.Banking;
using Hak.Application.Cycles;
using Hak.Application.Inventory;
using Hak.Application.Loans;
using Hak.Application.Production;
using Hak.Application.Rules;
using Hak.Application.Security;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Banking;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Nghiệm thu xuyên phân hệ theo prompt 22/12/2026 (mục 6.1, 6.2, 6.5, 7, 8). Dữ liệu giả; không thay cho đối chiếu dữ liệu thật.</summary>
public partial class TradeTests
{
    /// <summary>6.2: một đơn, ba lần giao, hai hóa đơn, một phần trả lại, một phiếu thu gộp. Tổng không nhân lên khi nối nhiều bảng con.</summary>
    [Fact]
    public async Task Acceptance32_OrderWithThreeDeliveries_TwoInvoices_AReturn_AndOneCombinedReceipt_CountsEverythingOnce()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await Phase2Fixture.ConfigureAsync(h, s);
        await PostedReceiptAsync(fx, 100, 5_000_000, D(3, 1), fx.Add);
        var orders = Orders(fx);
        var order = await orders.CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], D(3, 2), "Bán phụ gia", [new OrderLineInput(fx.Add, 10, 100_000)]));
        await orders.ConfirmAsync(h.Approver, order.Id);
        async Task<Guid> Deliver(decimal qty, int day) => (await s.Stock.PostDocumentAsync(h.Approver, (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, day), D(3, day), "Giao",
            [new StockLineInput(fx.Add, qty, CounterAccountId: fx.A("COGS"), OrderId: order.Id, OrderLineNo: 1)], PartnerId: h.Partner["KH01"]))).Id)).Id;
        var (d1, d2, d3) = (await Deliver(4, 5), await Deliver(3, 6), await Deliver(3, 7));
        async Task<CommercialInvoice> Invoice(string no, params Guid[] docs) => await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26T", no, D(3, 8), D(3, 8), "Bán",
            [.. docs.Select(d => new InvoiceLineInput(100_000, d, 1))]))).Id);
        var i1 = await Invoice("801", d1, d2); var i2 = await Invoice("802", d3);
        var back = await fx.Inv.CreateReturnReceiptAsync(h.Preparer, i1.Id, 1, 1, D(3, 9));
        await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAdjustmentAsync(h.Preparer, new AdjustmentInput(i1.Id, InvoicePurpose.Return, "1C26T", "803", D(3, 9), D(3, 9), "Trả 1", [new AdjustmentLineInput(1, back.Id, 1)]))).Id);
        Assert.Equal(900_000m, await fx.Bal("AR", h.Partner["KH01"]));

        Guid Line(CommercialInvoice i) => Phase2Fixture.LineOf(s, i.VoucherId!.Value, fx.A("AR"));
        var receipt = await Phase2Fixture.PostDocAsync(h, s, new BusinessDocument(VoucherTypes.CashReceipt, "CUSTOMER_RECEIPT", D(3, 10), D(3, 10), "Thu gộp", h.Partner["KH01"], h.Acc["CASH"],
            [new BusinessDocumentLine(600_000, SettleJournalLineId: Line(i1)), new BusinessDocumentLine(300_000, SettleJournalLineId: Line(i2))]));
        Assert.Equal((0m, 900_000m), (await fx.Bal("AR", h.Partner["KH01"]), await fx.Bal("CASH")));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, fx.A("AR"), null, D(12, 31)));

        var flow = await new OrderFlowService(s.Db, orders, h.Clock).FlowAsync(h.Auditor, order.Id);
        Assert.Equal("Full", flow.Axes.Single(a => a.Axis == "Payment").State);
        Assert.Equal(flow.Documents.Count, flow.Documents.DistinctBy(d => (d.Kind, d.Id)).Count());
        var issues = flow.Documents.Where(d => d.Kind == "Phiếu xuất").ToList();
        Assert.Equal((3, 10m), (issues.Count, issues.Sum(d => d.Quantity ?? 0)));
        Assert.Equal((i1.Id, i2.Id, 1_000_000m), flow.Documents.Where(d => d.Kind == "Hóa đơn" && (d.Id == i1.Id || d.Id == i2.Id)).OrderBy(d => d.Number, StringComparer.Ordinal).ToList() is [var a, var b] ? (a.Id, b.Id, (a.Amount ?? 0) + (b.Amount ?? 0)) : default);
        Assert.Equal(900_000m, Assert.Single(flow.Documents, d => d.Kind == "Thanh toán / bù trừ" && d.Id == receipt.Id).Amount);   // một phiếu, hai phân bổ: một dòng, đúng tổng
        var sales = await new SalesReportService(s.Db, s.Settlement).AnalyseAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal(900_000m, sales.ByPartner.Sum(p => p.Revenue));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>6.1: kế hoạch tiền không cộng nghĩa vụ hai lần khi đã lập lệnh chi, chi một phần rồi hủy lệnh còn lại.</summary>
    [Fact]
    public async Task Acceptance32_CashPlan_PartlyPaidAndCancelledOrder_CountsOnlyWhatIsStillOwed()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await Phase2Fixture.ConfigureAsync(h, s);
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Góp vốn", [new(h.Acc["BANK"], Side.Debit, 20_000_000), new(h.Acc["EQUITY"], Side.Credit, 20_000_000)]));
        var inv = await PostedPurchaseOfAdditiveAsync(fx);   // còn phải trả 5.500.000
        var line = Phase2Fixture.LineOf(s, inv.VoucherId!.Value, fx.A("AP"));
        var plan = new CashPlanService(s.Db, s.Ledger, new SalesReportService(s.Db, s.Settlement), s.PaymentAcceptances, new LoanScheduleService(s.Db, s.Audit, h.Clock));
        async Task<(decimal, decimal, decimal)> Now() { var p = await plan.PlanAsync(h.Auditor, D(3, 31), 4); return (p.OpeningCash, p.TotalOutflow, p.EndingCash); }
        Assert.Equal((20_000_000m, 5_500_000m, 14_500_000m), await Now());

        PaymentOrderInput Order(decimal amount) => new(h.Acc["BANK"], h.Partner["NCC01"], amount, D(3, 10), "Trả tiền hàng", SettleJournalLineId: line);
        var first = await s.PaymentOrders.CreateAsync(h.Preparer, Order(2_000_000));
        Assert.Equal((20_000_000m, 5_500_000m, 14_500_000m), await Now());     // mới có lệnh: vẫn một nghĩa vụ
        await s.PaymentOrders.ApproveAsync(h.Approver, first.Id); await s.PaymentOrders.MarkSentAsync(h.Preparer, first.Id);
        var (_, v) = await s.PaymentOrders.MarkExecutedAsync(h.Preparer, first.Id, D(3, 11), "FT1");
        await s.Engine.SubmitAsync(h.Preparer, v.Id); await s.Engine.ApproveAsync(h.Approver, v.Id); await s.Engine.PostAsync(h.Approver, v.Id);
        Assert.Equal((18_000_000m, 3_500_000m, 14_500_000m), await Now());     // tiền đã ra chuyển từ "dự kiến" sang "đã chi"
        var second = await s.PaymentOrders.CreateAsync(h.Preparer, Order(3_500_000));
        await s.PaymentOrders.CancelAsync(h.Preparer, second.Id, "Hoãn");
        Assert.Equal((18_000_000m, 3_500_000m, 14_500_000m), await Now());     // hủy lệnh không làm mất nghĩa vụ
    }

    /// <summary>6.5: 100 đơn vị dịch vụ, nghiệm thu 60, lập hóa đơn 40: còn 20 đã nghiệm thu chưa lập hóa đơn, 40 chưa nghiệm thu; kho không đổi.</summary>
    [Fact]
    public async Task Acceptance32_Service100_Accept60_Invoice40_Leaves20And40_WithoutStock()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var orders = Orders(fx); var acc = new ServiceAcceptanceService(s.Db, s.Audit, h.Clock);
        var svc = await s.Stock.CreateServiceItemAsync(h.Admin, "DV", "Bốc xếp", "tấn", "SALESREV", null);
        var order = await orders.CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], D(3, 2), "Bốc xếp", [new OrderLineInput(svc.Id, 100, 50_000)]));
        await orders.ConfirmAsync(h.Approver, order.Id);
        await acc.DecideAsync(h.Approver, (await acc.CreateAsync(h.Preparer, new(order.Id, D(3, 5), [new(1, 60)]))).Id, true, null);
        await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26T", "DV1", D(3, 6), D(3, 6), "Đợt 1", [new InvoiceLineInput(50_000, Quantity: 40, OrderId: order.Id, OrderLineNo: 1)]));
        var c = Assert.Single(await acc.InvoiceCandidatesAsync(h.Auditor, InvoiceKind.Sales, h.Partner["KH01"]));
        Assert.Equal((60m, 40m, 20m), (c.Accepted, c.Invoiced, c.Remaining));
        Assert.Equal(ErrorCodes.OverDelivered, await CodeOf(() => acc.CreateAsync(h.Preparer, new(order.Id, D(3, 7), [new(1, 41)]))));
        await acc.CreateAsync(h.Preparer, new(order.Id, D(3, 7), [new(1, 40)]));                  // đúng 40 chưa nghiệm thu
        Assert.Equal(0, await s.Db.StockMovements.CountAsync());
    }

    private sealed record Books(SessionContext Auditor, SessionContext Approver, SessionContext Preparer, Dictionary<string, Guid> Acc, decimal Scale, Guid[] Periods);

    /// <summary>
    /// Mục 8: hai công ty dùng chung mã tài khoản, đối tượng, vật tư, cùng số hóa đơn. Mỗi công ty đi hết: số dư đầu → mua → sản xuất → bán → thu / chi → sao kê → thuế →
    /// kết chuyển → khóa kỳ → báo cáo. Số của công ty này không được lẫn sang công ty kia.
    /// </summary>
    [Fact]
    public async Task Acceptance32_FullCycleAcrossPeriods_ForTwoCompaniesWithTheSameCodes()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var a = await RunYearStartAsync(h, s, 1);
        await h.UseNewCompanyAsync("TEST02");
        var b = await RunYearStartAsync(h, s, 3);
        foreach (var x in new[] { a, b })
        {
            async Task<decimal> Bal(string acc) => await s.Ledger.AccountBalanceAsync(x.Auditor, x.Acc[acc], D(3, 31));
            // Tính tay (hệ số 1): NVL 100 tấn × 600.000; xuất SX 55 tấn = 33.000.000 → 50 MT, giá 660.000; bán 40 MT giá 1.000.000 + 10% thuế.
            Assert.Equal(27_000_000m * x.Scale + 6_600_000m * x.Scale, await Bal("INV"));
            Assert.Equal(0m, await Bal("WIP")); Assert.Equal(0m, await Bal("GRNI"));
            Assert.Equal((50_000_000m * x.Scale, 64_000_000m * x.Scale), (await Bal("CASH"), await Bal("BANK")));      // 100 + thu 30 − chi 66
            Assert.Equal((14_000_000m * x.Scale, 0m), (await Bal("AR"), await Bal("AP")));                              // 44 − 30; 66 − 66
            Assert.Equal((2_000_000m * x.Scale, 0m), (await Bal("VATIN"), await Bal("VATOUT")));                        // vào 6 − khấu trừ 4
            Assert.Equal(-13_600_000m * x.Scale, await Bal("RETAINED"));                                                // 40 − 26,4
            Assert.Equal((0m, 0m, 0m), (await Bal("SALESREV"), await Bal("COGS"), await Bal("RESULT")));

            var tb = await s.Ledger.TrialBalanceAsync(x.Auditor, D(1, 1), D(3, 31));
            Assert.Equal(tb.Rows.Sum(r => r.PeriodDebit), tb.Rows.Sum(r => r.PeriodCredit));
            Assert.Equal(tb.Rows.Sum(r => r.ClosingDebit), tb.Rows.Sum(r => r.ClosingCredit));
            Assert.All(tb.Rows, r => Assert.Equal(r.OpeningDebit - r.OpeningCredit + r.PeriodDebit - r.PeriodCredit, r.ClosingDebit - r.ClosingCredit));
            foreach (var m in new[] { 1, 2, 3 })
                Assert.All(await s.Stock.SummaryAsync(x.Auditor, D(m, 1), D(m, 1).AddMonths(1).AddDays(-1)), r =>
                    Assert.Equal((r.OpeningQty + r.InQty - r.OutQty, r.OpeningValue + r.InValue - r.OutValue), (r.ClosingQty, r.ClosingValue)));
            Assert.All(await s.Stock.ReconcileAsync(x.Auditor, D(3, 31)), r => Assert.Equal(0m, r.Difference));
            Assert.True((await s.Settlement.ReconcileAsync(x.Auditor, D(3, 31))).IsReconciled);
            Assert.Equal(14_000_000m * x.Scale, (await s.Settlement.OpenItemsAsync(x.Auditor, x.Acc["AR"], null, D(3, 31))).Sum(o => o.Open));
            var vat = new VatService(s.Db, s.Audit, h.Clock);
            Assert.Equal((6_000_000m * x.Scale, 4_000_000m * x.Scale), ((await vat.LedgerListingAsync(x.Auditor, TaxDirection.Input, D(1, 1), D(3, 31))).Sum(i => i.VatAmount), (await vat.LedgerListingAsync(x.Auditor, TaxDirection.Output, D(1, 1), D(3, 31))).Sum(i => i.VatAmount)));
            // Kỳ đã khóa: không ghi thêm được.
            var late = await s.Engine.CreateDraftAsync(x.Preparer, new VoucherInput(VoucherTypes.General, D(4, 1), D(4, 1), "x", [new(x.Acc["EXP"], Side.Debit, 1), new(x.Acc["CASH"], Side.Credit, 1)]));
            Assert.Equal(VoucherStatus.Draft, late.Status);
            Assert.Equal(ErrorCodes.PeriodLocked, await CodeOf(async () => { var v = await s.Engine.CreateDraftAsync(x.Preparer, new VoucherInput(VoucherTypes.General, D(3, 31), D(3, 31), "x", [new(x.Acc["EXP"], Side.Debit, 1), new(x.Acc["CASH"], Side.Credit, 1)])); await s.Engine.SubmitAsync(x.Preparer, v.Id); await s.Engine.ApproveAsync(x.Approver, v.Id); await s.Engine.PostAsync(x.Approver, v.Id); }));
        }
        // Không đọc / dùng chéo công ty dù mã giống hệt.
        var crossed = await s.Engine.CreateDraftAsync(a.Preparer, new VoucherInput(VoucherTypes.General, D(4, 1), D(4, 1), "x", [new(b.Acc["EXP"], Side.Debit, 1), new(a.Acc["CASH"], Side.Credit, 1)]));
        Assert.Equal(ErrorCodes.AccountWrongCompany, await CodeOf(() => s.Engine.SubmitAsync(a.Preparer, crossed.Id)));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    private static async Task<Books> RunYearStartAsync(TestHost h, Scope s, decimal k)
    {
        // Dispose của Fx sẽ đóng host dùng chung nên không using ở đây.
        var fx = await ConfigureTradeAsync(h, s);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Dở dang (thử)")).Id;
        await Phase2Fixture.ConfigureAsync(h, s);
        var wood = (await s.Stock.CreateItemAsync(h.Admin, "GOKEO", "Gỗ keo", "tấn", "INV")).Id;
        var chip = (await s.Stock.CreateItemAsync(h.Admin, "TPDAM", "Dăm thành phẩm", "MT", "INV")).Id;
        var periods = await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.PeriodNo <= 3).OrderBy(p => p.PeriodNo).Select(p => p.Id).ToArrayAsync();
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.OpeningBalance, D(1, 1), D(1, 1), "Số dư đầu kỳ",
            [new(h.Acc["CASH"], Side.Debit, 50_000_000 * k), new(h.Acc["BANK"], Side.Debit, 100_000_000 * k), new(h.Acc["EQUITY"], Side.Credit, 150_000_000 * k)]));

        // Tháng 1: nhập 100 tấn, hóa đơn 60.000.000 + 10%.
        var receipt = await DraftReceiptAsync(fx, 100, D(1, 10), wood);
        var bill = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Purchase, h.Partner["NCC01"], "1C26TAA", "0000001", D(1, 11), D(1, 11), "Mua gỗ", [new InvoiceLineInput(600_000 * k, receipt.Id, 1, VatRate: 10)], DueDate: D(2, 10)));
        bill = await fx.Inv.PostAsync(h.Approver, bill.Id);

        // Tháng 2: lệnh sản xuất 50 MT, xuất hai đợt (một phiếu nháp bị hủy rồi xuất lại đúng phần còn thiếu).
        var cost = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-DAM", "Sản xuất dăm", chip, h.Acc["WIP"], 660_000 * k));
        var prod = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await prod.SaveBomAsync(h.Preparer, chip, [new(wood, 1, 10)], null);
        var order = await prod.CreateAsync(h.Preparer, new ProductionOrderInput(chip, cost.Id, fx.Wh, 50, D(2, 2)));
        await prod.ReleaseAsync(h.Approver, order.Id);
        var part = await prod.CreateIssueAsync(h.Preparer, order.Id, [new(wood, 30)], D(2, 3));
        await s.Stock.PostDocumentAsync(h.Approver, part.Id);
        var wrong = await prod.CreateIssueAsync(h.Preparer, order.Id, null, D(2, 4));
        await s.Stock.CancelDocumentAsync(h.Preparer, wrong.Id, "Nhầm ngày");
        Assert.Equal(25m, Assert.Single(await prod.RequirementsAsync(h.Auditor, order.Id)).Remaining);
        await s.Stock.PostDocumentAsync(h.Approver, (await prod.CreateIssueAsync(h.Preparer, order.Id, null, D(2, 5))).Id);
        var done = await prod.CompleteAsync(h.Approver, order.Id, 50, D(2, 20));
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);

        // Tháng 3: bán 40 MT; thu 30.000.000 qua ngân hàng; trả hết nhà cung cấp bằng lệnh chi; sao kê khớp.
        var issue = await PostedIssueAsync(fx, 40, D(3, 2), chip);
        var sale = await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26T", "0000001", D(3, 2), D(3, 2), "Bán dăm", [new InvoiceLineInput(1_000_000 * k, issue.Id, 1, VatRate: 10)]))).Id);
        var got = await Phase2Fixture.PostDocAsync(h, s, Phase2Fixture.Receipt(h, 30_000_000 * k, D(3, 10), Phase2Fixture.LineOf(s, sale.VoucherId!.Value, h.Acc["AR"]), main: "BANK"));
        var pay = await s.PaymentOrders.CreateAsync(h.Preparer, new PaymentOrderInput(h.Acc["BANK"], h.Partner["NCC01"], 66_000_000 * k, D(3, 12), "Trả tiền gỗ", SettleJournalLineId: Phase2Fixture.LineOf(s, bill.VoucherId!.Value, h.Acc["AP"])));
        await s.PaymentOrders.ApproveAsync(h.Approver, pay.Id); await s.PaymentOrders.MarkSentAsync(h.Preparer, pay.Id);
        var (_, paid) = await s.PaymentOrders.MarkExecutedAsync(h.Preparer, pay.Id, D(3, 12), "FT0001");
        await s.Engine.SubmitAsync(h.Preparer, paid.Id); await s.Engine.ApproveAsync(h.Approver, paid.Id); await s.Engine.PostAsync(h.Approver, paid.Id);
        var vouchers = await s.Db.Vouchers.CountAsync();
        var st = await s.BankRecon.ImportAsync(h.Approver, new StatementInput(h.Acc["BANK"], D(3, 1), D(3, 31), 100_000_000 * k, 64_000_000 * k, "sao-ke-03.csv", $"file-{k}",
            [new(D(3, 10), 30_000_000 * k, got.Number, "KH01 tra tien"), new(D(3, 12), -66_000_000 * k, "FT0001", "Tra NCC01")]));
        await s.BankRecon.AutoMatchAsync(h.Approver, st.Id);
        Assert.Equal(PaymentOrderStatus.Reconciled, (await s.Db.PaymentOrders.AsNoTracking().SingleAsync(o => o.Id == pay.Id)).Status);
        Assert.Equal(vouchers, await s.Db.Vouchers.CountAsync());                                 // khớp sao kê không sinh thêm phiếu

        // Thuế, kết chuyển, khóa kỳ theo thứ tự.
        async Task Post(Guid id) { await s.Engine.SubmitAsync(h.Preparer, id); await s.Engine.ApproveAsync(h.Approver, id); await s.Engine.PostAsync(h.Approver, id); }
        await Post((await new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock).GenerateAsync(h.Preparer, periods[2])).Id);
        var rules = await s.Closing.CreateRuleSetAsync(h.Admin, "CLOSE", D(1, 1), null,
            [new ClosingStepInput("Doanh thu", "SALESREV", "RESULT"), new ClosingStepInput("Giá vốn", "COGS", "RESULT"), new ClosingStepInput("Lãi lỗ", "RESULT", "RETAINED")]);
        await s.Closing.ActivateRuleSetAsync(h.Admin, rules.Id);
        await Post((await s.Closing.GenerateAsync(h.Preparer, periods[2])).Id);
        foreach (var p in periods) await s.Setup.LockPeriodAsync(h.Approver, p);
        return new Books(h.Auditor, h.Approver, h.Preparer, new Dictionary<string, Guid>(h.Acc), k, periods);
    }
}
