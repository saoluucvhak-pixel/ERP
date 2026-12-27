using Hak.Application.Accounting;
using Hak.Application.Fx;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>V13.6 mục 27.2: TG01–TG08 và bảng giải trình chênh lệch tỷ giá (IN08).</summary>
public partial class FxTests
{
    private static readonly DateOnly Mar1 = new(2026, 3, 1), Mar31 = new(2026, 3, 31);

    private static VoucherLineInput Fc(string currency, Guid account, Side side, decimal amount, decimal rate, Guid? partner = null)
        => new(account, side, MoneyMath.Convert(amount, rate, 0), partner, currency, amount, rate);

    private static async Task<Guid> SellAsync(TestHost h, Scope s, decimal usd, decimal rate)
    {
        await PostAsync(h, s, new(2026, 3, 2), "Bán USD", Usd(h.Acc["AR"], Side.Debit, usd, rate, h.Partner["KH01"]), new(h.Acc["REV"], Side.Credit, usd * rate));
        return (await InvoiceItemAsync(h, s, Mar31)).JournalLineId;
    }

    private static async Task<Voucher> PayAsync(TestHost h, Scope s, DateOnly date, Guid line, decimal usd, decimal? rate)
    {
        var v = await s.FxPayments.CreateDraftAsync(h.Preparer, new FxPaymentInput(date, h.Acc["BANKUSD"], rate, "Thanh toán", [new FxSettleItem(line, usd)]));
        await PostDraftAsync(h, s, v);
        return v;
    }

    private static void AssertTies(FxExplanation e)
    {
        Assert.All(e.Checks, c => Assert.Equal(0m, c.Difference));
        Assert.Equal(e.Net, e.Rows.Sum(r => r.Difference));
    }

    [Fact]
    public async Task TG01_TwoReceipts_GainThenLoss()
    {
        using var h = await HostWithRealisedAsync(); using var s = h.NewScope();
        var line = await SellAsync(h, s, 100, 25_000);
        await PayAsync(h, s, new(2026, 3, 10), line, 40, 25_200);
        await PayAsync(h, s, new(2026, 3, 20), line, 60, 24_900);
        var e = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        Assert.Equal([(40m, 1_000_000m, 1_008_000m, 8_000m), (60m, 1_500_000m, 1_494_000m, -6_000m)], e.Rows.Select(r => (r.Foreign, r.Before, r.After, r.Difference)));
        Assert.Equal((8_000m, 6_000m, 2_000m), (e.RealizedGain, e.RealizedLoss, e.Net));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], Mar31));
        AssertTies(e);
    }

    private static async Task<(TestHost, Scope, Guid)> PayableAsync()
    {
        var h = await HostWithRealisedAsync(); var s = h.NewScope();
        await PostAsync(h, s, new(2026, 3, 2), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 200, 24_800), new(h.Acc["EQUITY"], Side.Credit, 4_960_000));
        await PostAsync(h, s, new(2026, 3, 3), "Mua USD", new(h.Acc["EXP"], Side.Debit, 2_500_000), Usd(h.Acc["AP"], Side.Credit, 100, 25_000, h.Partner["NCC01"]));
        return (h, s, Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], h.Partner["NCC01"], Mar31)).JournalLineId);
    }

    [Fact]
    public async Task TG02_PaymentAtMovingAverage_LeavesBothSidesExact()
    {
        var (h, s, line) = await PayableAsync(); using var _ = h; using var __ = s;
        var v = await PayAsync(h, s, new(2026, 3, 10), line, 40, null);
        var e = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        var row = Assert.Single(e.Rows);
        Assert.Equal((FxExplainKind.Payment, 1_000_000m, 24_800m, 992_000m, 8_000m, v.Number), (row.Kind, row.Before, row.Rate, row.After, row.Difference, row.VoucherNumber));
        var ap = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], h.Partner["NCC01"], Mar31));
        Assert.Equal((60m, 1_500_000m), (ap.OpenForeign, ap.Open));
        var bank = (await s.Fx.BalancesAsync(h.Auditor, Mar31)).Single(b => b.AccountId == h.Acc["BANKUSD"]);
        Assert.Equal((160m, 3_968_000m), (bank.ForeignBalance, bank.BookBalance));
        AssertTies(e);
    }

    [Fact]
    public async Task TG03_NewInflowBeforePayment_InvalidatesThePreview()
    {
        var (h, s, line) = await PayableAsync(); using var _ = h; using var __ = s;
        var input = new FxPaymentInput(new(2026, 3, 10), h.Acc["BANKUSD"], null, "Trả 40", [new FxSettleItem(line, 40)]);
        var p = await s.FxPayments.PreviewAsync(h.Preparer, input);
        await PostAsync(h, s, new(2026, 3, 9), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 100, 25_400), new(h.Acc["EQUITY"], Side.Credit, 2_540_000));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.FxPayments.CreateDraftAsync(h.Preparer, input with { Expected = new(p.Currency, p.ForeignTotal, p.CashAmount, p.BookAmount, p.Difference) })));
        await PayAsync(h, s, new(2026, 3, 10), line, 40, null);
        var e = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        Assert.Equal((25_000m, 1_000_000m, 0m), (e.Rows[0].Rate, e.Rows[0].After, e.Rows[0].Difference));
        AssertTies(e);
    }

    [Fact]
    public async Task TG04_RevaluedReceivable_ThenReceived_CountsEachPartOnce_AndReversalMirrors()
    {
        using var h = await HostWithRealisedAsync(); using var s = h.NewScope();
        await SellAsync(h, s, 100, 25_000);
        await s.Fx.RevalueAsync(h.Approver, Mar31, [UsdRate(25_200, 25_200)], "NH thử");
        var line = (await InvoiceItemAsync(h, s, Mar31)).JournalLineId;
        var v = await PayAsync(h, s, new(2026, 4, 10), line, 100, 25_300);
        var e = await s.FxExplanation.GetAsync(h.Auditor, Mar1, new(2026, 4, 30));
        var reval = e.Rows.Single(r => r.Kind == FxExplainKind.Revaluation); var got = e.Rows.Single(r => r.Kind == FxExplainKind.Receipt);
        Assert.Equal((2_500_000m, 25_200m, 2_520_000m, 20_000m), (reval.Before, reval.Rate, reval.After, reval.Difference));
        Assert.Equal((2_520_000m, 2_530_000m, 10_000m), (got.Before, got.After, got.Difference));
        Assert.Equal(reval.OriginNumber, got.OriginNumber);                 // cùng truy về chứng từ bán gốc
        Assert.Equal((10_000m, 20_000m, 30_000m), (e.RealizedGain, e.UnrealizedGain, e.Net));
        Assert.True(await CodeOf(() => s.Fx.RevalueAsync(h.Approver, Mar31, [UsdRate(25_200, 25_200)], "NH thử")) == ErrorCodes.InvalidStateTransition);   // chạy lại cùng ngày không ghi hai lần
        AssertTies(e);

        await s.Engine.ReverseAsync(h.Approver, v.Id, new(2026, 5, 5), "Thu nhầm");
        var may = await s.FxExplanation.GetAsync(h.Auditor, new(2026, 5, 1), new(2026, 5, 31));
        var back = Assert.Single(may.Rows);
        Assert.Equal((true, -10_000m), (back.Reversal, back.Difference));
        AssertTies(may);
        AssertTies(await s.FxExplanation.GetAsync(h.Auditor, Mar1, new(2026, 5, 31)));
    }

    [Fact]
    public async Task TG05_RevaluedPayable_IsALoss_WithNoCash()
    {
        var (h, s, _) = await PayableAsync(); using var __ = h; using var ___ = s;
        var before = await BalanceAsync(s, h.Acc["BANK"]);
        await s.Fx.RevalueAsync(h.Approver, Mar31, [UsdRate(24_800, 25_200)], "NH thử");     // tiền giữ 24.800 để chỉ còn tác động của khoản nợ
        var e = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        var ap = e.Rows.Single(r => r.AccountCode == "AP");
        Assert.Equal((-100m, -2_500_000m, -2_520_000m, -20_000m), (ap.Foreign, ap.Before, ap.After, ap.Difference));
        Assert.Equal((0m, 20_000m, 0m), (e.UnrealizedGain, e.UnrealizedLoss, e.RealizedGain));
        var run = await s.Db.Vouchers.AsNoTracking().SingleAsync(v => v.VoucherType == VoucherTypes.Revaluation);
        Assert.Null((await s.PrintData.GetAsync(h.Auditor, "voucher", run.Id)).Money);
        Assert.Equal(before, await BalanceAsync(s, h.Acc["BANK"]));
        AssertTies(e);
    }

    [Fact]
    public async Task TG06_OffsettingItems_AreBothShown_NetZero()
    {
        using var h = await HostWithRealisedAsync(); using var s = h.NewScope();
        var kh = h.Partner["KH01"]; var d = new DateOnly(2026, 3, 5);
        await PostAsync(h, s, d, "Phải thu", Usd(h.Acc["AR"], Side.Debit, 100, 25_000, kh), new(h.Acc["REV"], Side.Credit, 2_500_000));
        await PostAsync(h, s, d, "Khách trả trước", new(h.Acc["EXP"], Side.Debit, 2_500_000), Usd(h.Acc["AR"], Side.Credit, 100, 25_000, kh));
        var advance = (await s.Fx.PreviewAsync(h.Auditor, Mar31, [])).Rows.Single(r => r.IsAdvance).JournalLineId!.Value;
        await s.Fx.RevalueAsync(h.Approver, Mar31, [UsdRate(25_200, 25_200)], "NH thử", refundable: [new(advance, "Biên bản hoàn tiền")]);
        var e = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        Assert.Equal([-20_000m, 20_000m], e.Rows.Select(r => r.Difference).Order());
        Assert.Equal((20_000m, 20_000m, 0m), (e.UnrealizedGain, e.UnrealizedLoss, e.Net));
        Assert.Equal(2, (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], kh, Mar31)).Count);
        AssertTies(e);
    }

    [Fact]
    public async Task TG07_BankFee_StaysOutsideTheFxDifference()
    {
        using var h = await HostWithRealisedAsync(); using var s = h.NewScope();
        var line = await SellAsync(h, s, 100, 25_000);
        await PayAsync(h, s, new(2026, 3, 10), line, 100, 25_100);
        await PostAsync(h, s, new(2026, 3, 10), "Phí ngân hàng", new(h.Acc["FXLOSS"], Side.Debit, 10_000), new(h.Acc["BANK"], Side.Credit, 10_000));   // cùng tài khoản chi phí tài chính
        var e = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        Assert.Equal((10_000m, 0m), (e.RealizedGain, e.RealizedLoss));
        var check = e.Checks[0];
        Assert.Equal((10_000m, 0m, -10_000m), (check.Ledger, check.Difference, check.Other));
        Assert.Equal("Phí ngân hàng", Assert.Single(check.OtherEntries).Description);
    }

    [Fact]
    public async Task TG08_TwoCurrencies_ExclusionNeedsAReason_AndMissingRateBlocks()
    {
        using var h = await HostWithRealisedAsync(); using var s = h.NewScope();
        var kh = h.Partner["KH01"]; var d = new DateOnly(2026, 3, 5);
        await PostAsync(h, s, d, "Khách ứng để lấy hàng", new(h.Acc["EXP"], Side.Debit, 2_500_000), Usd(h.Acc["AR"], Side.Credit, 100, 25_000, kh));
        await PostAsync(h, s, d, "Bán EUR", Fc("EUR", h.Acc["AR"], Side.Debit, 100, 27_000, kh), new(h.Acc["REV"], Side.Credit, 2_700_000));
        var pending = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        Assert.Equal((false, ["EUR"]), (pending.RevaluedAtEnd, pending.Missing.Select(m => m.Currency).Order().ToArray()), new MissingComparer());

        var rows = (await s.Fx.PreviewAsync(h.Auditor, Mar31, [])).Rows;
        Guid advance = rows.Single(r => r.IsAdvance).JournalLineId!.Value, normal = rows.Single(r => !r.IsAdvance).JournalLineId!.Value;
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => s.Fx.RevalueAsync(h.Approver, Mar31, [new("EUR", 27_500, 27_500)], "NH thử", [new(advance, " ")])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Fx.RevalueAsync(h.Approver, Mar31, [UsdRate(25_200, 25_200)], "NH thử", [new(normal, "Bỏ qua")])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Fx.RevalueAsync(h.Approver, Mar31, [UsdRate(25_200, 25_200)], "NH thử", [new(advance, "Trả bằng hàng")])));   // thiếu EUR
        await s.Fx.RevalueAsync(h.Approver, Mar31, [new("EUR", 27_500, 27_500)], "NH thử", [new(advance, "Trả bằng hàng")]);

        var e = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        var skipped = Assert.Single(e.Excluded);
        Assert.Equal(("USD", -100m, -2_500_000m, "Trả bằng hàng"), (skipped.Currency, skipped.Foreign, skipped.Book, skipped.Reason));
        Assert.NotEqual("", skipped.By);
        Assert.Equal(("EUR", 50_000m), (Assert.Single(e.Totals).Currency, e.Totals[0].UnrealizedGain));
        Assert.True(e.RevaluedAtEnd);
        Assert.Empty(e.Missing);
        AssertTies(e);
    }

    private sealed class MissingComparer : IEqualityComparer<(bool, string[])>
    {
        public bool Equals((bool, string[]) x, (bool, string[]) y) => x.Item1 == y.Item1 && x.Item2.SequenceEqual(y.Item2);
        public int GetHashCode((bool, string[]) x) => x.Item1.GetHashCode();
    }

    [Fact]
    public async Task CancelledRevaluation_LeavesNoRows_AndOffsetIsExplained()
    {
        using var h = await HostWithRealisedAsync(); using var s = h.NewScope();
        var kh = h.Partner["KH01"]; var d = new DateOnly(2026, 3, 5);
        await PostAsync(h, s, d, "Bán USD", Usd(h.Acc["AR"], Side.Debit, 100, 24_000, kh), new(h.Acc["REV"], Side.Credit, 2_400_000));
        await PostAsync(h, s, d, "Mua USD", new(h.Acc["EXP"], Side.Debit, 2_450_000), Usd(h.Acc["AP"], Side.Credit, 100, 24_500, kh));
        var run = await s.Fx.RevalueAsync(h.Approver, Mar31, [UsdRate(25_200.123456m, 25_200.123456m)], "NH thử");
        Assert.Equal(2, (await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31)).Roundings.Count);    // 2.520.012,3456 ghi 2.520.012
        await s.Fx.ReverseAsync(h.Approver, run.Id, "Sai tỷ giá");
        var ar = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], kh, Mar31)); var ap = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], kh, Mar31));
        await PostDraftAsync(h, s, await s.DebtOffset.CreateDraftAsync(h.Preparer, new(new(2026, 3, 10), kh, [new(ar.JournalLineId, 100)], [new(ap.JournalLineId, 100)], "BB 02")));
        var e = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        var row = Assert.Single(e.Rows);
        Assert.Equal((FxExplainKind.Offset, 2_400_000m, 2_450_000m, 50_000m), (row.Kind, row.Before, row.After, row.Difference));
        Assert.Empty(e.Checks[1].OtherEntries);
        AssertTies(e);
    }
}
