using Hak.Application.Fx;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP 27, nhóm 2: tiền thu, chi ngoại tệ chỉ vào tài khoản tiền đang dùng, ghi được chi tiết; kiểm ở xem trước, lập nháp và ghi sổ.</summary>
public partial class FxTests
{
    private static async Task<(TestHost, Scope, FxPaymentInput)> ReceiptAsync()
    {
        var h = await HostWithRealisedAsync(); var s = h.NewScope();
        await PostAsync(h, s, new(2026, 3, 5), "Bán hàng USD", Usd(h.Acc["AR"], Side.Debit, 1_000, 25_000, h.Partner["KH01"]), new(h.Acc["REV"], Side.Credit, 25_000_000));
        return (h, s, new FxPaymentInput(new(2026, 3, 20), h.Acc["BANKUSD"], 25_200, "Thu tiền KH01 400 USD", [new FxSettleItem((await InvoiceItemAsync(h, s, Mar31)).JournalLineId, 400)]));
    }

    [Fact]
    public async Task PaymentAccount_MustBeAnActivePostableCashAccount_FromPreviewOn()
    {
        var (h, s, input) = await ReceiptAsync(); using var _ = h; using var __ = s;
        var off = (await s.Setup.CreateAccountAsync(h.Admin, "BANKOFF", "Ngừng dùng (mã thử)", cashKind: CashKind.Bank)).Id;
        var parent = (await s.Setup.CreateAccountAsync(h.Admin, "BANKSUM", "Tổng hợp (mã thử)", cashKind: CashKind.Bank)).Id;
        await s.Db.Accounts.Where(a => a.Id == off).ExecuteUpdateAsync(u => u.SetProperty(a => a.IsActive, false));
        await s.Db.Accounts.Where(a => a.Id == parent).ExecuteUpdateAsync(u => u.SetProperty(a => a.IsPostable, false));
        foreach (var bad in new[] { h.Acc["REV"], h.Acc["EXP"], off, parent })
        {
            Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.FxPayments.PreviewAsync(h.Preparer, input with { CashAccountId = bad })));
            Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.FxPayments.CreateDraftAsync(h.Preparer, input with { CashAccountId = bad })));
        }
        Assert.Single(await s.Db.Vouchers.AsNoTracking().ToListAsync());                                  // không để lại nháp

        var ok = await s.FxPayments.PreviewAsync(h.Preparer, input);
        Assert.Equal((10_080_000m, 10_000_000m, 80_000m), (ok.CashAmount, ok.BookAmount, ok.Difference));
        await PostDraftAsync(h, s, await s.FxPayments.CreateDraftAsync(h.Preparer, input));
        Assert.Equal((10_080_000m, 15_000_000m, -25_000_000m), (await BalanceAsync(s, h.Acc["BANKUSD"]), await BalanceAsync(s, h.Acc["AR"]), await BalanceAsync(s, h.Acc["REV"])));
    }

    /// <summary>Nháp lập trước khi có kiểm tra này (hoặc tài khoản đổi loại sau khi lập): gửi duyệt, ghi sổ đều bị từ chối, sổ không đổi.</summary>
    [Fact]
    public async Task PaymentAccount_OldDraftOnARevenueAccount_CannotBePosted()
    {
        var (h, s, input) = await ReceiptAsync(); using var _ = h; using var __ = s;
        Task Kind(CashKind k) => s.Db.Accounts.Where(a => a.Id == h.Acc["REV"]).ExecuteUpdateAsync(u => u.SetProperty(a => a.CashKind, k));
        await Kind(CashKind.Bank);
        var draft = await s.FxPayments.CreateDraftAsync(h.Preparer, input with { CashAccountId = h.Acc["REV"] });
        await Kind(CashKind.None);
        using var later = h.NewScope();
        Assert.Contains(await later.Engine.ValidateAsync(h.Preparer, draft.Id), e => e.Code == ErrorCodes.ValidationFailed && e.Message.Contains("REV"));
        await Assert.ThrowsAnyAsync<DomainException>(() => PostDraftAsync(h, later, draft));
        Assert.Equal(-25_000_000m, await BalanceAsync(later, h.Acc["REV"]));
        Assert.Empty(await later.Db.SettlementAllocations.AsNoTracking().ToListAsync());
    }

    /// <summary>Chi: nháp cũ trên tài khoản không phải tiền cũng bị chặn theo đúng lý do, không chỉ vì thiếu số dư.</summary>
    [Fact]
    public async Task PaymentAccount_PayingFromANonCashAccount_IsRefused()
    {
        using var h = await HostWithRealisedAsync(); using var s = h.NewScope();
        await PostAsync(h, s, new(2026, 3, 5), "Có USD trên tài khoản không phải tiền", Usd(h.Acc["EXP"], Side.Debit, 1_000, 25_000), Usd(h.Acc["AP"], Side.Credit, 1_000, 25_000, h.Partner["NCC01"]));
        var line = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], h.Partner["NCC01"], Mar31)).Single().JournalLineId;
        var e = await Assert.ThrowsAsync<DomainException>(() => s.FxPayments.PreviewAsync(h.Preparer, new FxPaymentInput(new(2026, 3, 20), h.Acc["EXP"], null, "Chi", [new FxSettleItem(line, 400)])));
        Assert.Contains("không phải tài khoản tiền", e.Message);
    }
}
