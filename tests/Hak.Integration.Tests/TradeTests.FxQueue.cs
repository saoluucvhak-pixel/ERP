using Hak.Application.Banking;
using Hak.Application.Cycles;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Cycles;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Hak.Integration.Tests;

/// <summary>Hóa đơn mua ngoại tệ trong hàng chờ thanh toán: phần nguyên tệ trả ở màn Ngoại tệ, phần thuế GTGT tính bằng tiền hạch toán trả bằng phiếu chi.</summary>
public partial class TradeTests
{
    private static async Task<CommercialInvoice> UsdPurchaseAsync(Fx fx, string no, decimal? vat = 10)
    {
        var d = await fx.Inv.CreateAsync(fx.H.Preparer, new(InvoiceKind.Purchase, fx.H.Partner["NCC01"], "TFX", no, D(3, 3), D(3, 3), "Mua USD",
            [new(1_000, Quantity: 1, AccountId: fx.A("COGS"), VatRate: vat)], DueDate: D(3, 20), Currency: "USD", ExchangeRate: 25_000));
        return await fx.Inv.PostAsync(fx.H.Approver, d.Id);
    }

    private static async Task<Fx> FxQueueSetupAsync()
    {
        var fx = await SetupAsync();
        await ConfigureFx28Async(fx);
        await fx.H.PostedAsync(fx.S, new(VoucherTypes.General, D(3, 1), D(3, 1), "Số dư USD", [new(fx.A("BANKUSD"), Side.Debit, 26_000_000, ForeignCurrency: "USD", ForeignAmount: 1_000, ExchangeRate: 26_000), new(fx.A("EQUITY"), Side.Credit, 26_000_000)]));
        fx.H.Clock.UtcNow = new DateTime(2026, 3, 31, 8, 0, 0, DateTimeKind.Utc);
        return fx;
    }

    [Fact]
    public async Task FxQueue_ForeignPurchase_IsQueuedAcceptedPaidInParts_AndLeavesWhenBothPartsAreSettled()
    {
        using var fx = await FxQueueSetupAsync();
        var (h, s) = (fx.H, fx.S);
        await s.Rules.SetRoleMappingAsync(h.Admin, "BANK_PAYMENT_DEFAULT", "BANK");
        var inv = await UsdPurchaseAsync(fx, "Q1");
        async Task<PayableQueueRow> Row() => Assert.Single(await s.PaymentAcceptances.PayableQueueAsync(h.Auditor, D(3, 31)));

        var row = await Row();
        Assert.Equal(("USD", 1_000m, 1_000m, 2_500_000m, 27_500_000m, 27_500_000m), (row.Currency, row.ForeignTotal, row.OpenForeign, row.OpenFunctionalPart, row.Open, row.Total));
        Assert.Equal((D(3, 20), "NOT_ACCEPTED", h.Acc["AP"]), (row.DueDate, row.Stage, row.PayableAccountId));
        Assert.NotNull(row.FunctionalLineId);
        Assert.NotEqual(row.SettleJournalLineId, row.FunctionalLineId);

        // Có TK ngân hàng mặc định vẫn không tự lập lệnh chi VND cho khoản nguyên tệ.
        var acc = await s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, null);
        Assert.Equal((PaymentAcceptanceStatus.Pending, 27_500_000m, null, row.SettleJournalLineId), (acc.Status, acc.Amount, acc.PaymentOrderId, (Guid?)acc.SettleJournalLineId));
        Assert.Empty(await s.Db.PaymentOrders.ToListAsync());
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.PaymentAcceptances.CreateOrderAsync(h.Preparer, acc.Id, h.Acc["BANK"])));
        var inbox = Assert.Single(await s.PaymentAcceptances.InboxAsync(h.Auditor));
        Assert.Equal(("AWAITING_ORDER", "USD", 1_000m, 27_500_000m), (inbox.Stage, inbox.Currency, inbox.OpenForeign, inbox.Open));

        // Chứng từ chi nháp: hàng chờ báo đang chờ ghi sổ, không cho rút chấp nhận khi nháp còn sống.
        var pay = await s.FxPayments.CreateDraftAsync(h.Preparer, new(D(3, 10), fx.A("BANKUSD"), null, "Trả NCC", [new(row.SettleJournalLineId!.Value, 400)]));
        row = await Row();
        Assert.Equal(("VOUCHER_PENDING", pay.Id, pay.Number), (row.Stage, row.PendingVoucherId, row.PendingVoucherNumber));
        Assert.Equal(("VOUCHER_PENDING", pay.Id), (Assert.Single(await s.PaymentAcceptances.InboxAsync(h.Auditor)) is var i ? (i.Stage, i.PendingVoucherId!.Value) : default));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.PaymentAcceptances.CancelAsync(h.Preparer, acc.Id, "Hoãn")));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.PaymentAcceptances.RejectAsync(h.Preparer, acc.Id, "Hoãn")));

        await PostVoucherAsync(fx, pay.Id);
        row = await Row();
        Assert.Equal(("AWAITING_ORDER", 600m, 17_500_000m), (row.Stage, row.OpenForeign, row.Open));

        await PostVoucherAsync(fx, (await s.FxPayments.CreateDraftAsync(h.Preparer, new(D(3, 11), fx.A("BANKUSD"), null, "Trả nốt", [new(row.SettleJournalLineId!.Value, 600)]))).Id);
        row = await Row();   // còn phần thuế bằng tiền hạch toán: chưa được rời hàng chờ
        Assert.Equal((0m, 2_500_000m, 2_500_000m), (row.OpenForeign, row.OpenFunctionalPart, row.Open));
        await h.PostedAsync(s, new(VoucherTypes.General, D(3, 12), D(3, 12), "Trả phần thuế", [new(h.Acc["AP"], Side.Debit, 2_500_000, h.Partner["NCC01"], SettleJournalLineId: row.FunctionalLineId), new(h.Acc["EQUITY"], Side.Credit, 2_500_000)]));
        Assert.Empty(await s.PaymentAcceptances.PayableQueueAsync(h.Auditor, D(3, 31)));
        Assert.Equal("PAID", Assert.Single(await s.PaymentAcceptances.InboxAsync(h.Auditor)).Stage);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task FxQueue_WithoutVat_CanBeCancelled_AndCashPlanStaysInFunctionalCurrencyOnly()
    {
        using var fx = await FxQueueSetupAsync();
        var (h, s) = (fx.H, fx.S);
        var inv = await UsdPurchaseAsync(fx, "Q2", vat: null);
        var row = Assert.Single(await s.PaymentAcceptances.PayableQueueAsync(h.Auditor, D(3, 31)));
        Assert.Equal((25_000_000m, 0m, null), (row.Open, row.OpenFunctionalPart, row.FunctionalLineId));
        var acc = await s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, null);
        await s.PaymentAcceptances.CancelAsync(h.Preparer, acc.Id, "Hoãn");
        Assert.Equal("NOT_ACCEPTED", Assert.Single(await s.PaymentAcceptances.PayableQueueAsync(h.Auditor, D(3, 31))).Stage);

        // Phía thu của kế hoạch tiền chưa tính hóa đơn ngoại tệ, nên phía chi cũng không tính để hai phía cùng phạm vi.
        var plan = await new CashPlanService(s.Db, s.Ledger, new SalesReportService(s.Db, s.Settlement), s.PaymentAcceptances, new Hak.Application.Loans.LoanScheduleService(s.Db, s.Audit, h.Clock)).PlanAsync(h.Auditor, D(3, 31));
        Assert.Equal(0m, plan.TotalOutflow);
    }

    [Fact]
    public async Task FxQueue_PriceToleranceInFunctionalCurrency_IsConvertedAtTheInvoiceRate()
    {
        using var fx = await FxQueueSetupAsync();
        var (h, s) = (fx.H, fx.S);
        var order = await Orders(fx).CreateAsync(h.Preparer, new(InvoiceKind.Purchase, h.Partner["NCC01"], D(3, 2), "Đơn USD", [new(fx.Add, 10, 12.5m)], Currency: "USD"));
        await Orders(fx).ConfirmAsync(h.Approver, order.Id);
        await new PurchaseVarianceService(s.Db, s.Audit, h.Clock).SetPolicyAsync(h.Approver, new(MatchPolicyScope.Company, null, 0, 50_000, 0, D(1, 1)));   // 50.000 đồng = 2 USD
        async Task<PurchaseMatch> Match(string no, decimal price)
        {
            var receipt = await s.Stock.CreateDocumentAsync(h.Preparer, new(Hak.Domain.Inventory.StockDocumentType.Receipt, fx.Wh, D(3, 3), D(3, 3), "Nhập",
                [new(fx.Add, 1, 0, h.Acc["GRNI"], OrderId: order.Id, OrderLineNo: 1)], PartnerId: h.Partner["NCC01"]));
            var inv = await fx.Inv.CreateAsync(h.Preparer, new(InvoiceKind.Purchase, h.Partner["NCC01"], "TFX", no, D(3, 3), D(3, 3), "Mua USD", [new(price, receipt.Id, 1)], Currency: "USD", ExchangeRate: 25_000));
            return await new PurchaseMatchService(s.Db).MatchAsync(h.Auditor, inv.Id);
        }
        Assert.Contains((await Match("P1", 14m)).Flags, f => f.Code == "PRICE_WITHIN_TOLERANCE");
        var over = (await Match("P2", 15m)).Flags.Single(f => f.Code == "PRICE_DIFF");
        Assert.Contains("(12,5)", over.Message);
    }
}
