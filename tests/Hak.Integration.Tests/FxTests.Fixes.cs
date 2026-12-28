using Hak.Application.Accounting;
using Hak.Application.Banking;
using Hak.Application.Fx;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Rà soát ngoại tệ 27/12/2026: số dư nguyên tệ lớn, chi ngoại tệ ngoài màn Ngoại tệ, lệnh chi đang ở ngân hàng cho khoản ngoại tệ.</summary>
public partial class FxTests
{
    /// <summary>
    /// 1.000.000,01 USD × 25.000,1 và 1.999.999,99 USD × 25.000: số dư 3.000.000 USD, giá trị ghi sổ 75.000.100.000, không tỷ giá 6 chữ số nào nhân ra đúng số này.
    /// Trước đây chi hết số dư ở màn Ngoại tệ bị chặn FX_BOOK_VALUE.
    /// </summary>
    [Fact]
    public async Task LargeUsdBalance_PayingItAllOut_TakesTheWholeCarryingAmount()
    {
        using var h = await HostWithRealisedAsync(); using var s = h.NewScope();
        await PostAsync(h, s, new(2026, 3, 2), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 1_000_000.01m, 25_000.1m), new(h.Acc["EQUITY"], Side.Credit, MoneyMath.Convert(1_000_000.01m, 25_000.1m, 0)));
        await PostAsync(h, s, new(2026, 3, 3), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 1_999_999.99m, 25_000), new(h.Acc["EQUITY"], Side.Credit, MoneyMath.Convert(1_999_999.99m, 25_000, 0)));
        await PostAsync(h, s, new(2026, 3, 4), "Mua USD", new(h.Acc["EXP"], Side.Debit, 75_300_000_000), Usd(h.Acc["AP"], Side.Credit, 3_000_000, 25_100, h.Partner["NCC01"]));
        var bank = (await s.Fx.BalancesAsync(h.Auditor, Mar31)).Single(b => b.AccountId == h.Acc["BANKUSD"]);
        Assert.Equal((3_000_000m, 75_000_100_000m), (bank.ForeignBalance, bank.BookBalance));
        var ap = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], h.Partner["NCC01"], Mar31)).JournalLineId;

        var draft = await s.FxPayments.CreateDraftAsync(h.Preparer, new FxPaymentInput(new(2026, 3, 10), h.Acc["BANKUSD"], null, "Trả hết", [new FxSettleItem(ap, 3_000_000)]));
        await PostDraftAsync(h, s, draft);
        var after = (await s.Fx.BalancesAsync(h.Auditor, Mar31)).Where(b => b.AccountId == h.Acc["BANKUSD"]).ToList();
        Assert.True(after.Count == 0 || after.Single() is { ForeignBalance: 0m, BookBalance: 0m });
        Assert.Equal(300_000_000 - 100_000m, -await BalanceAsync(s, h.Acc["FXGAIN"]));   // nợ 75.300.000.000 trả bằng tiền ghi sổ 75.000.100.000
    }

    [Fact]
    public async Task GeneralVoucher_PayingMoreUsdThanTheBalance_IsRefused_AndOffAverageIsAWarning()
    {
        using var h = await HostAsync(); using var s = h.NewScope();
        await PostAsync(h, s, new(2026, 3, 2), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 1_000, 25_000), new(h.Acc["EQUITY"], Side.Credit, 25_000_000));
        await PostAsync(h, s, new(2026, 3, 3), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 1_000, 25_400), new(h.Acc["EQUITY"], Side.Credit, 25_400_000));

        // Chi quá số dư nguyên tệ: chặn, không để âm nguyên tệ.
        var ex = await Assert.ThrowsAsync<DomainException>(() => PostAsync(h, s, new(2026, 3, 5), "Chi USD",
            new(h.Acc["EXP"], Side.Debit, 63_000_000), Usd(h.Acc["BANKUSD"], Side.Credit, 2_500, 25_200)));
        Assert.Contains("không đủ chi", ex.Message);

        // Chi theo tỷ giá giao dịch thay vì bình quân 25.200: vẫn ghi được, phiếu kiểm tra có cảnh báo kèm số đúng.
        var v = await s.Engine.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, new(2026, 3, 6), new(2026, 3, 6), "Chi USD",
            [new(h.Acc["EXP"], Side.Debit, 25_500_000), Usd(h.Acc["BANKUSD"], Side.Credit, 1_000, 25_500)]));
        var warning = Assert.Single(await s.Engine.ValidateAsync(h.Preparer, v.Id), e => e.Code == FxPaymentService.CarryingWarning);
        Assert.Contains("25.200.000", warning.Message);
        await PostDraftAsync(h, s, v);

        // Còn 1.000 USD, giá trị ghi sổ 24.900.000: ghi đúng giá bình quân thì không có cảnh báo.
        var ok = await s.Engine.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, new(2026, 3, 7), new(2026, 3, 7), "Chi USD",
            [new(h.Acc["EXP"], Side.Debit, 24_900_000), Usd(h.Acc["BANKUSD"], Side.Credit, 1_000, 24_900)]));
        Assert.DoesNotContain(await s.Engine.ValidateAsync(h.Preparer, ok.Id), e => e.Code == FxPaymentService.CarryingWarning);
    }

    [Fact]
    public async Task ForeignPayable_WithAnOrderAtTheBank_CannotBePaidAgainElsewhere()
    {
        using var h = await HostWithRealisedAsync(); using var s = h.NewScope();
        await PostAsync(h, s, new(2026, 3, 2), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 200, 24_800), new(h.Acc["EQUITY"], Side.Credit, 4_960_000));
        await PostAsync(h, s, new(2026, 3, 3), "Mua USD", new(h.Acc["EXP"], Side.Debit, 2_500_000), Usd(h.Acc["AP"], Side.Credit, 100, 25_000, h.Partner["NCC01"]));
        var ap = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], h.Partner["NCC01"], Mar31)).JournalLineId;
        var po = await s.PaymentOrders.CreateAsync(h.Preparer, new PaymentOrderInput(h.Acc["BANKUSD"], h.Partner["NCC01"], 100, new(2026, 3, 8), "Trả NCC01",
            "123456789", "NH A", ap, BeneficiaryName: "NCC 01", Currency: "USD"));
        await s.PaymentOrders.ApproveAsync(h.Approver, po.Id);
        await s.PaymentOrders.MarkSentAsync(h.Preparer, po.Id);

        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(async () =>
            await PostDraftAsync(h, s, await s.FxPayments.CreateDraftAsync(h.Preparer, new FxPaymentInput(new(2026, 3, 10), h.Acc["BANKUSD"], null, "Trả lần nữa", [new FxSettleItem(ap, 100)])))));
    }
}
