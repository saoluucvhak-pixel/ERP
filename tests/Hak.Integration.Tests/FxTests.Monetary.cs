using Hak.Application.Fx;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>FX01, quyết định 15, 16 (29/12/2026): chỉ đánh giá lại khoản mục tiền tệ (tiền, phải thu, phải trả, vay); nguyên tệ trên dòng doanh thu chỉ để tra cứu. Số liệu của hồ sơ tỷ giá.</summary>
public partial class FxTests
{
    [Fact]
    public async Task Fx01_RevenueLineWithForeignAmount_IsNotRevalued_BankIs()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        // Bán 1.000 USD, tỷ giá 25.000, có ghi nguyên tệ ở cả dòng doanh thu.
        await PostAsync(h, s, new(2026, 3, 5), "Bán hàng thu USD", Usd(h.Acc["BANKUSD"], Side.Debit, 1_000, 25_000), Usd(h.Acc["REV"], Side.Credit, 1_000, 25_000));

        var balances = await s.Fx.BalancesAsync(h.Auditor, new(2026, 3, 31));
        var rev = balances.Single(b => b.AccountId == h.Acc["REV"]);
        Assert.False(rev.Revalued);
        Assert.Contains("KMTT", rev.Note);

        var plan = await s.Fx.PreviewAsync(h.Auditor, new(2026, 3, 31), [UsdRate(26_000, 26_000)]);
        var revRow = plan.Rows.Single(r => r.AccountId == h.Acc["REV"]);
        Assert.True(revRow.Excluded);
        Assert.Null(revRow.Adjustment);

        await s.Fx.RevalueAsync(h.Approver, new(2026, 3, 31), [UsdRate(26_000, 26_000)], "Vietcombank 31/03/2026");
        Assert.Equal(26_000_000m, await BalanceAsync(s, h.Acc["BANKUSD"]));     // tiền 26 triệu
        Assert.Equal(-25_000_000m, await BalanceAsync(s, h.Acc["REV"]));        // doanh thu giữ 25 triệu
        Assert.Equal(-1_000_000m, await BalanceAsync(s, h.Acc["FXDIFF"]));      // lãi đánh giá lại 1 triệu
    }

    [Fact]
    public async Task Fx02_LaterPostingMakesTheRunStale_SupplementaryRunSameDateSameRatesClearsIt()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        await PostAsync(h, s, new(2026, 3, 5), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 1_000, 25_000), new(h.Acc["EQUITY"], Side.Credit, 25_000_000));
        var rate = UsdRate(26_000, 26_000);
        await s.Fx.RevalueAsync(h.Approver, new(2026, 3, 31), [rate], "Vietcombank 31/03/2026");
        Assert.False((await s.Fx.StalenessAsync(h.Auditor, new(2026, 3, 31)))!.Stale);       // bút toán của chính lần chạy không là phát sinh mới
        Assert.Equal(Hak.Domain.Common.ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Fx.RevalueAsync(h.Approver, new(2026, 3, 31), [rate], "Chạy lại")));   // không có chênh mới

        await PostAsync(h, s, new(2026, 3, 30), "Nhận thêm USD ghi sau", Usd(h.Acc["BANKUSD"], Side.Debit, 100, 25_000), new(h.Acc["EQUITY"], Side.Credit, 2_500_000));
        var stale = (await s.Fx.StalenessAsync(h.Auditor, new(2026, 3, 31)))!;
        Assert.Equal((true, 100_000m), (stale.Stale, stale.Pending));

        Assert.Equal(Hak.Domain.Common.ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Fx.RevalueAsync(h.Approver, new(2026, 3, 31), [UsdRate(26_100, 26_100)], "Đổi tỷ giá")));
        await s.Fx.RevalueAsync(h.Approver, new(2026, 3, 31), [rate], "Vietcombank 31/03/2026, chạy bổ sung");
        Assert.Equal(28_600_000m, await BalanceAsync(s, h.Acc["BANKUSD"]));                    // 1.100 USD × 26.000
        Assert.False((await s.Fx.StalenessAsync(h.Auditor, new(2026, 3, 31)))!.Stale);
    }

    [Fact]
    public async Task Fx03_BackdatedReceipt_ListsThePostedPaymentWhoseAverageChanged_WithoutChangingIt()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        await PostAsync(h, s, new(2026, 3, 1), "Nhận USD", Usd(h.Acc["BANKUSD"], Side.Debit, 1_000, 25_000), new(h.Acc["EQUITY"], Side.Credit, 25_000_000));
        var pay = await PostAsync(h, s, new(2026, 3, 10), "Chi USD theo bình quân 25.000", new(h.Acc["EXP"], Side.Debit, 12_500_000), Usd(h.Acc["BANKUSD"], Side.Credit, 500, 25_000));
        Assert.Empty(await FxPaymentService.AverageShiftsAsync(s.Db, h.CompanyId, new(2026, 3, 1), new(2026, 3, 31)));

        // Phiếu thu ngày 09/03 nhập sau phiếu chi ngày 10/03: bình quân đúng lúc chi là (25 + 26 triệu) / 2.000 = 25.500.
        await PostAsync(h, s, new(2026, 3, 9), "Thu USD ghi lùi ngày", Usd(h.Acc["BANKUSD"], Side.Debit, 1_000, 26_000), new(h.Acc["EQUITY"], Side.Credit, 26_000_000));
        var shift = Assert.Single(await FxPaymentService.AverageShiftsAsync(s.Db, h.CompanyId, new(2026, 3, 1), new(2026, 3, 31)));
        Assert.Equal((pay.Id, 12_500_000m, 12_750_000m, 250_000m), (shift.VoucherId, shift.Booked, shift.Expected, shift.Difference));
        Assert.Equal(12_500_000m, (await s.Db.JournalLines.Where(l => l.AccountId == h.Acc["BANKUSD"] && l.Side == Side.Credit).SingleAsync()).Amount);   // phiếu đã ghi giữ nguyên

        var cash = (await s.Reconciliation.RunAsync(h.Auditor, null, new(2026, 3, 1), new(2026, 3, 31))).Items.Single(i => i.Code == "CASH");
        Assert.Contains(cash.Lines, l => l.Check == "Chi ngoại tệ và giá bình quân" && l.Status == Hak.Application.Reconciliation.ReconcileStatus.Warning && l.Target.OpenId == pay.Id);
    }
}
