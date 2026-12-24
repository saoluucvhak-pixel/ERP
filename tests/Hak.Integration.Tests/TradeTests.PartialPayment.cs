using Hak.Application.Banking;
using Hak.Domain.Banking;
using Hak.Domain.Common;

namespace Hak.Integration.Tests;

/// <summary>V13.2 điểm 12, V13.3 mục 7.6: thanh toán từng phần, lập lại lệnh sau khi hủy, so lại số còn nợ trước mỗi bước chi.</summary>
public partial class TradeTests
{
    private static async Task PayAsync(Fx fx, Guid orderId, string reference)
    {
        var (h, s) = (fx.H, fx.S);
        await s.PaymentOrders.ApproveAsync(h.Approver, orderId);
        await s.PaymentOrders.MarkSentAsync(h.Preparer, orderId);
        var (_, v) = await s.PaymentOrders.MarkExecutedAsync(h.Preparer, orderId, D(3, 20), reference);
        await s.Engine.SubmitAsync(h.Preparer, v.Id); await s.Engine.ApproveAsync(h.Approver, v.Id); await s.Engine.PostAsync(h.Approver, v.Id);
    }

    [Fact]
    public async Task PartialPayment_RestCanBeAcceptedOnlyAfterTheFirstPartIsPosted()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await Phase2Fixture.ConfigureAsync(h, s);
        var inv = await PostedPurchaseOfAdditiveAsync(fx);   // còn nợ 5.500.000
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, null, amount: 5_500_001)));
        Assert.Equal(ErrorCodes.AmountNotPositive, await CodeOf(() => s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, null, amount: 0)));
        var first = await s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, "Trả trước 2 triệu", amount: 2_000_000);
        var po = await s.PaymentAcceptances.CreateOrderAsync(h.Preparer, first.Id, h.Acc["BANK"]);
        Assert.Equal(2_000_000m, po.Amount);
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, null, amount: 1_000_000)));
        await PayAsync(fx, po.Id, "FT-1");

        h.Clock.UtcNow = new DateTime(2026, 3, 31, 8, 0, 0, DateTimeKind.Utc);
        var row = Assert.Single(await s.PaymentAcceptances.PayableQueueAsync(h.Auditor, D(3, 31)));
        Assert.Equal((3_500_000m, "NOT_ACCEPTED", null), (row.Open, row.Stage, row.AcceptanceId));
        var second = await s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, null);
        Assert.Equal(3_500_000m, second.Amount);
        await PayAsync(fx, (await s.PaymentAcceptances.CreateOrderAsync(h.Preparer, second.Id, h.Acc["BANK"])).Id, "FT-2");
        Assert.Empty(await s.PaymentAcceptances.PayableQueueAsync(h.Auditor, D(3, 31)));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, null)));
        Assert.Equal(["PAID", "PAID"], (await s.PaymentAcceptances.InboxAsync(h.Auditor)).Select(r => r.Stage));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task CancelledOrder_ReturnsToTheInbox_AndADebtPaidElsewhereMustBeReviewed()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await Phase2Fixture.ConfigureAsync(h, s);
        var inv = await PostedPurchaseOfAdditiveAsync(fx);
        var acc = await s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, null);
        var po = await s.PaymentAcceptances.CreateOrderAsync(h.Preparer, acc.Id, h.Acc["BANK"]);
        await s.PaymentOrders.CancelAsync(h.Preparer, po.Id, "Sai tài khoản chi");
        Assert.Equal(("AWAITING_ORDER", false), Assert.Single(await s.PaymentAcceptances.InboxAsync(h.Auditor)) is var r ? (r.Stage, r.NeedsReview) : default);

        // Trả 2 triệu ở màn khác: số chấp nhận cũ vượt số còn nợ, không tự hạ số tiền.
        var direct = await s.PaymentOrders.CreateAsync(h.Preparer, new PaymentOrderInput(h.Acc["BANK"], inv.PartnerId, 2_000_000, D(3, 20), "Trả trực tiếp", SettleJournalLineId: acc.SettleJournalLineId));
        await PayAsync(fx, direct.Id, "FT-3");
        h.Clock.UtcNow = new DateTime(2026, 3, 31, 8, 0, 0, DateTimeKind.Utc);
        Assert.True(Assert.Single(await s.PaymentAcceptances.InboxAsync(h.Auditor)).NeedsReview);
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.PaymentAcceptances.CreateOrderAsync(h.Preparer, acc.Id, h.Acc["BANK"])));
        s.Db.ChangeTracker.Clear();

        await s.PaymentAcceptances.RejectAsync(h.Preparer, acc.Id, "Đã trả một phần ở màn Ngân hàng");
        var again = await s.PaymentAcceptances.AcceptAsync(h.Preparer, inv.Id, null);
        Assert.Equal(3_500_000m, again.Amount);
        Assert.Equal(PaymentOrderStatus.Created, (await s.PaymentAcceptances.CreateOrderAsync(h.Preparer, again.Id, h.Acc["BANK"])).Status);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.PaymentAcceptances.CreateOrderAsync(h.Preparer, again.Id, h.Acc["BANK"])));
    }
}
