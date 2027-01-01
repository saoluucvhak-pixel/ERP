using Hak.Application.Accounting;
using Hak.Application.Fx;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP 27, nhóm 3: hướng dẫn đúng thao tác làm được, bảng giải trình đủ phần giữ nguyên và lũy kế, báo cáo chỉ đọc về dấu hiệu sai trong dữ liệu cũ.</summary>
public partial class FxTests
{
    private static readonly DateOnly Dec31 = new(2026, 12, 31);

    private static async Task<CloseCheckItem> YearEndFxAsync(TestHost h, Scope s)
    {
        var check = new PeriodCloseChecklistService(s.Db, s.Stock, s.Settlement, s.Assets, s.Loans, new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock), s.Setup, new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock), s.Audit, fx: s.Fx);
        var period = await s.Db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == h.CompanyId && p.EndDate == Dec31).Select(p => p.Id).SingleAsync();
        return (await check.ForPeriodAsync(h.Approver, period)).Items.Single(i => i.Code == "FX_REVALUATION");
    }

    private static VoucherLineInput Eur(Guid account, Side side, decimal amount, decimal rate) => new(account, side, amount * rate, null, "EUR", amount, rate);

    [Fact]
    public async Task Guidance_MoreOfTheSameCurrency_SupplementaryRun_ButANewCurrency_CancelThenRerun()
    {
        using var h = await HostAsync(); using var s = h.NewScope();
        await PostAsync(h, s, new(2026, 12, 5), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 1_000, 25_000), new(h.Acc["EQUITY"], Side.Credit, 25_000_000));
        await RunFxAsync(h, s, Dec31, 26_000);
        Assert.Equal(0, (await YearEndFxAsync(h, s)).Count);

        await PostAsync(h, s, new(2026, 12, 6), "Nhận thêm USD", Usd(h.Acc["BANKUSD"], Side.Debit, 100, 25_000), new(h.Acc["EQUITY"], Side.Credit, 2_500_000));
        var more = await YearEndFxAsync(h, s);
        Assert.Equal(100_000m, more.Amount); Assert.Contains("Chạy bổ sung", more.Detail); Assert.DoesNotContain("Hủy lần", more.Detail);

        await PostAsync(h, s, new(2026, 12, 7), "Nhận EUR", Eur(h.Acc["BANKUSD"], Side.Debit, 100, 27_000), new(h.Acc["EQUITY"], Side.Credit, 2_700_000));
        var added = await YearEndFxAsync(h, s);
        Assert.Contains("EUR", added.Detail); Assert.Contains("Hủy lần đánh giá lại ngày 31/12/2026", added.Detail); Assert.DoesNotContain("Chạy bổ sung", added.Detail);

        // Làm đúng hướng dẫn thì hết cũ; chạy bổ sung kèm EUR thì bị từ chối với cùng lời hướng dẫn.
        FxRate[] both = [UsdRate(26_000, 26_000), new("EUR", 28_000, 28_000)];
        var refused = await Assert.ThrowsAsync<DomainException>(() => s.Fx.RevalueAsync(h.Approver, Dec31, both, "NH"));
        Assert.Contains("Hủy lần đánh giá lại ngày 31/12/2026", refused.Message);
        await s.Fx.ReverseAsync(h.Approver, (await s.Fx.RunsAsync(h.Auditor)).Single().Id, "Thiếu tỷ giá EUR");
        await s.Fx.RevalueAsync(h.Approver, Dec31, both, "NH");
        Assert.Equal(0, (await YearEndFxAsync(h, s)).Count);
        Assert.Equal(1_100 * 26_000m + 100 * 28_000m, await BalanceAsync(s, h.Acc["BANKUSD"]));
    }

    [Fact]
    public async Task Guidance_PreviewOnTheSameDate_SaysWhatToDoBeforeAnythingIsPosted()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        Assert.Null((await PlanOf(h, s, Mar31, 25_300)).RateConflict);
        Assert.Null((await s.Fx.PreviewAsync(h.Approver, Mar31, [])).RateConflict);
        Assert.Null((await PlanOf(h, s, Apr30, 25_500)).RateConflict);
        await PostAsync(h, s, new(2026, 3, 30), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 100, 25_000), new(h.Acc["EQUITY"], Side.Credit, 2_500_000));
        foreach (FxRate[] rates in new FxRate[][] { [UsdRate(25_400, 25_400)], [UsdRate(25_300, 25_300), new("USD", 25_250, 25_250, h.Acc["BANKUSD"], "NH B")], [UsdRate(25_300, 25_300), new("EUR", 28_000, 28_000)] })
        {
            var text = (await s.Fx.PreviewAsync(h.Approver, Mar31, rates)).RateConflict;
            Assert.Contains("USD 25.300", text); Assert.Contains("Hủy lần đánh giá lại ngày 31/03/2026", text);
        }
    }

    [Fact]
    public async Task Explanation_ShowsTheKeptPart_TheRevaluedPart_AndTheCumulativeDifference()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        await RunFxAsync(h, s, Apr30, 25_500);
        await RunFxAsync(h, s, May31, 25_100);
        var e = await s.FxExplanation.GetAsync(h.Auditor, Mar1, May31);
        Assert.Equal([(1_800_000m, 1_800_000m), (1_200_000m, 3_000_000m), (-2_400_000m, 600_000m)], e.Rows.Select(r => (r.Difference, r.Cumulative!.Value)));
        Assert.All(e.Rows, r => Assert.Equal((4_000m, 100_000_000m, r.Before + r.Difference), (r.KeptForeign, r.KeptBook, r.After)));
        Assert.Single(e.Rows.Select(r => r.OriginNumber).Distinct());
        AssertTies(e);
        // Cùng phạm vi ngày: sổ cái, sổ công nợ và dòng cuối của bảng là một số.
        Assert.Equal((250_600_000m, 250_600_000m, 250_600_000m), (e.Rows[^1].After, await BalanceAsync(s, h.Acc["AR"]), (await InvoiceItemAsync(h, s, May31)).Open));
        Assert.Equal(600_000m, Assert.Single((await s.FxExplanation.GetAsync(h.Auditor, new(2026, 5, 1), May31)).Rows).Cumulative);   // xem riêng tháng 5 vẫn đủ lũy kế từ đầu
        Assert.Empty(e.Review);
    }

    [Fact]
    public async Task Review_ListsOldRepeatedRuns_AndReceiptsThatNeverReachedCash_WithoutPostingAnything()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        await MakeLegacyAsync(s, (await s.Fx.RunsAsync(h.Auditor)).Single().Id);
        var april = await RunFxAsync(h, s, Apr30, 25_500);
        await MakeLegacyAsync(s, april.Id);
        // Chứng từ cũ ghi tiền vào doanh thu: giả lập bằng cách đổi khai báo tài khoản sau khi ghi sổ.
        await PostAsync(h, s, new(2026, 4, 2), "Bán USD khách khác", Usd(h.Acc["AR"], Side.Debit, 400, 25_000, h.Partner["KH02"]), new(h.Acc["REV"], Side.Credit, 10_000_000));
        var line = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH02"], Apr30)).Single().JournalLineId;
        Task Kind(Hak.Domain.Catalog.CashKind k) => s.Db.Accounts.Where(a => a.Id == h.Acc["REV"]).ExecuteUpdateAsync(u => u.SetProperty(a => a.CashKind, k));
        await Kind(Hak.Domain.Catalog.CashKind.Bank);
        var pay = await s.FxPayments.CreateDraftAsync(h.Preparer, new FxPaymentInput(new(2026, 4, 20), h.Acc["REV"], 25_200, "Thu", [new FxSettleItem(line, 400)]));
        await PostDraftAsync(h, s, pay);
        await Kind(Hak.Domain.Catalog.CashKind.None);

        var vouchers = await s.Db.Vouchers.CountAsync();
        var review = (await s.FxExplanation.GetAsync(h.Auditor, new(2026, 4, 1), Apr30)).Review;
        Assert.Equal(vouchers, await s.Db.Vouchers.CountAsync());
        Assert.Equal([FxReviewKind.NotCash, FxReviewKind.KeptPart], review.Select(r => r.Kind));
        Assert.Equal((pay.Id, "REV", 400m, 10_080_000m), (review[0].VoucherId!.Value, review[0].AccountCode, review[0].Foreign, review[0].Amount));
        Assert.Equal((april.VoucherId, 0m), (review[1].VoucherId, review[1].Amount));      // giả lập chỉ xóa số lưu, bút toán vốn đúng nên chênh 0
        Assert.Contains("100.000.000", review[1].Note);
        Assert.Empty((await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31)).Review);      // lần đầu không sai
    }
}
