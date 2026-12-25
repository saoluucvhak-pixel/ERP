using Hak.Application.Fx;
using Hak.Application.Setup;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Prompt V13.7 mục 27.4: tỷ giá riêng từng ngân hàng, phần nợ đã dự phòng, giá trị quy đổi làm tròn về 0, dấu bản xem trước.</summary>
public partial class FxTests
{
    private static FxRate Own(Guid account, decimal rate, string? source = "Ngân hàng A 31/03") => new("USD", rate, rate, account, source);

    private static async Task<(TestHost, Scope)> TwoBanksAsync()
    {
        var h = await HostAsync(); var s = h.NewScope();
        h.Acc["BANKUSD2"] = (await s.Setup.CreateAccountAsync(h.Admin, "BANKUSD2", "Tiền gửi USD ngân hàng B (mã thử)", cashKind: CashKind.Bank)).Id;
        h.Acc["CASHUSD"] = (await s.Setup.CreateAccountAsync(h.Admin, "CASHUSD", "Quỹ USD (mã thử)", cashKind: CashKind.Cash)).Id;
        await PostAsync(h, s, new(2026, 3, 5), "Hai ngân hàng", Usd(h.Acc["BANKUSD"], Side.Debit, 10_000, 25_000), Usd(h.Acc["BANKUSD2"], Side.Debit, 20_000, 25_000), new(h.Acc["EQUITY"], Side.Credit, 750_000_000));
        return (h, s);
    }

    [Fact]
    public async Task FxA_EachBankUsesTheRateOfTheBankHoldingTheAccount()
    {
        var (h, s) = await TwoBanksAsync(); using var _ = h; using var __ = s;
        FxRate[] rates = [UsdRate(25_250, 25_250), Own(h.Acc["BANKUSD"], 25_300)];
        var plan = await s.Fx.PreviewAsync(h.Approver, Mar31, rates);
        Assert.Equal(758_000_000m, plan.Rows.Sum(r => r.Target));
        Assert.Contains("Ngân hàng A", plan.Rows.Single(r => r.AccountCode == "BANKUSD").Note!);
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => s.Fx.RevalueAsync(h.Approver, Mar31, [rates[0], Own(h.Acc["BANKUSD"], 25_300, " ")], "NH thường xuyên giao dịch")));
        await s.Fx.RevalueAsync(h.Approver, Mar31, rates, "NH thường xuyên giao dịch", expectedFingerprint: plan.Fingerprint);
        Assert.Equal((253_000_000m, 505_000_000m, -8_000_000m), (await BalanceAsync(s, h.Acc["BANKUSD"]), await BalanceAsync(s, h.Acc["BANKUSD2"]), await BalanceAsync(s, h.Acc["FXDIFF"])));

        // Bảng giải trình nêu đủ hai nguồn; mỗi dòng dùng đúng tỷ giá của nó nên không có chênh do làm tròn.
        var x = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        Assert.Contains(Assert.Single(x.Sources).Rates, r => r.AccountId == h.Acc["BANKUSD"] && r.Source == "Ngân hàng A 31/03");
        Assert.All(x.Roundings, r => Assert.Equal(0m, r.Rounding));
        // Tỷ giá riêng không trở thành tỷ giá chung của loại tiền cho dự báo.
        Assert.Equal(25_250m, (await CurrentRates.AtAsync(s.Db, h.CompanyId, new(2026, 4, 1)))["USD"].ReceivableRate);
    }

    /// <summary>Hai người cùng đánh giá lại ngày 31/03 với tỷ giá riêng khác nhau của ngân hàng A: chỉ một lần được ghi và sổ theo đúng tỷ giá của lần đó.</summary>
    [Fact]
    public async Task FxA_TwoPeopleRevaluingWithDifferentBankRates_OnlyOneRunIsBooked()
    {
        var (h, s) = await TwoBanksAsync(); using var _ = h; using var __ = s;
        using var s1 = h.NewScope(); using var s2 = h.NewScope();
        async Task Run(Scope x, decimal own)
        {
            FxRate[] rates = [UsdRate(25_250, 25_250), Own(h.Acc["BANKUSD"], own)];
            await x.Fx.RevalueAsync(h.Approver, Mar31, rates, "NH thường xuyên giao dịch", expectedFingerprint: (await x.Fx.PreviewAsync(h.Approver, Mar31, rates)).Fingerprint);
        }
        var (ok, failed) = await ConcurrencyTests.RaceAsync(() => Run(s1, 25_300), () => Run(s2, 25_400));
        Assert.Equal(1, ok); Assert.All(failed, f => Assert.IsType<DomainException>(f));
        using var check = h.NewScope();
        Assert.Single(await check.Db.FxRevaluationRuns.AsNoTracking().ToListAsync());
        var (a, b) = (await BalanceAsync(check, h.Acc["BANKUSD"]), await BalanceAsync(check, h.Acc["BANKUSD2"]));
        Assert.Contains(a, new[] { 253_000_000m, 254_000_000m }); Assert.Equal(505_000_000m, b);
        Assert.Equal(750_000_000m - a - b, await BalanceAsync(check, h.Acc["FXDIFF"]));
        await LedgerInvariants.AssertAsync(check.Db);
    }

    [Fact]
    public async Task FxA_OwnRatesAloneAreEnough_ButOnlyForBankAccountsWithABalance()
    {
        var (h, s) = await TwoBanksAsync(); using var _ = h; using var __ = s;
        var plan = await s.Fx.PreviewAsync(h.Approver, Mar31, [Own(h.Acc["BANKUSD"], 25_300), Own(h.Acc["BANKUSD2"], 25_250)]);
        Assert.Equal((0, 758_000_000m), (plan.MissingRates.Count, plan.Rows.Sum(r => r.Target)));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Fx.PreviewAsync(h.Approver, Mar31, [UsdRate(1, 1), Own(h.Acc["CASHUSD"], 25_300)])));

        await PostAsync(h, s, new(2026, 3, 6), "Quỹ USD", Usd(h.Acc["CASHUSD"], Side.Debit, 100, 25_000), new(h.Acc["EQUITY"], Side.Credit, 2_500_000));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Fx.PreviewAsync(h.Approver, Mar31, [UsdRate(1, 1), Own(h.Acc["CASHUSD"], 25_300)])));
        Assert.Equal(["USD"], (await s.Fx.PreviewAsync(h.Approver, Mar31, [Own(h.Acc["BANKUSD"], 25_300), Own(h.Acc["BANKUSD2"], 25_250)])).MissingRates);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Fx.PreviewAsync(h.Approver, Mar31, [UsdRate(1, 1), Own(h.Acc["BANKUSD"], 1), Own(h.Acc["BANKUSD"], 2)])));
    }

    private static async Task<(TestHost, Scope, Guid Line)> ReceivableAsync(decimal usd, decimal rate)
    {
        var h = await HostWithRealisedAsync(); var s = h.NewScope();
        await PostAsync(h, s, Mar1, "Bán USD", Usd(h.Acc["AR"], Side.Debit, usd, rate, h.Partner["KH01"]), new(h.Acc["REV"], Side.Credit, MoneyMath.Convert(usd, rate, 0)));
        return (h, s, (await InvoiceItemAsync(h, s, Mar31)).JournalLineId);
    }

    [Fact]
    public async Task FxB_OnlyTheProvisionedPartKeepsItsBookValue()
    {
        var (h, s, line) = await ReceivableAsync(10_000, 25_000); using var _ = h; using var __ = s;
        FxRate[] rates = [UsdRate(25_300, 25_300)];
        FxExclusion[] part = [new(line, "Trích lập dự phòng theo QĐ 01", 4_000)];
        var plan = await s.Fx.PreviewAsync(h.Approver, Mar31, rates, part);
        Assert.Equal((1_800_000m, 251_800_000m, 4_000m), (plan.Gains, plan.Rows.Single().Target, plan.Rows.Single().ExcludedForeign));
        Assert.NotEqual(plan.Fingerprint, (await s.Fx.PreviewAsync(h.Approver, Mar31, rates)).Fingerprint);

        // Không loại cả khoản khi không ghi số; không loại quá số còn mở; phải có lý do.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Fx.PreviewAsync(h.Approver, Mar31, rates, [new(line, "x")])));
        foreach (var bad in new[] { 0m, -1m, 10_000.01m }) Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Fx.PreviewAsync(h.Approver, Mar31, rates, [new(line, "x", bad)])));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => s.Fx.RevalueAsync(h.Approver, Mar31, rates, "NH", [new(line, " ", 4_000)])));

        await s.Fx.RevalueAsync(h.Approver, Mar31, rates, "NH", part, plan.Fingerprint);
        Assert.Equal(-1_800_000m, await BalanceAsync(s, h.Acc["FXDIFF"]));
        var item = await InvoiceItemAsync(h, s, Mar31);                     // vẫn là một khoản nợ, đủ 10.000 USD
        Assert.Equal((251_800_000m, 10_000m), (item.Open, item.OpenForeign));
        var x = await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31);
        Assert.Equal((4_000m, 100_000_000m, "Trích lập dự phòng theo QĐ 01"), Assert.Single(x.Excluded) is { } e ? (e.Foreign, e.Book, e.Reason) : default);
        Assert.All(x.Roundings, r => Assert.Equal(0m, r.Rounding));
    }

    [Fact]
    public async Task FxB_FullyProvisionedReceivable_IsNotRevalued()
    {
        var (h, s, line) = await ReceivableAsync(10_000, 25_000); using var _ = h; using var __ = s;
        var plan = await s.Fx.PreviewAsync(h.Approver, Mar31, [UsdRate(25_300, 25_300)], [new(line, "Dự phòng 100%", 10_000)]);
        Assert.Equal((0m, 0m, true), (plan.Gains, plan.Losses, plan.Rows.Single().Excluded));
    }

    [Fact]
    public async Task FxAB_Tt133_AllowsNeitherOwnRatesNorTheProvisionException()
    {
        var (h, s, line) = await ReceivableAsync(100, 25_000); using var _ = h; using var __ = s;
        await PostAsync(h, s, new(2026, 3, 5), "USD", Usd(h.Acc["BANKUSD"], Side.Debit, 100, 25_000), new(h.Acc["EQUITY"], Side.Credit, 2_500_000));
        var v133 = (await s.Setup.CreateRegimeVersionAsync(h.AdminId, "TT133", "Doanh nghiệp nhỏ và vừa", "2016", new(2017, 1, 1), null, [new LegalSourceInput("FINANCIAL_STATEMENTS", "133/2016/TT-BTC", null, null, null)])).Id;
        await s.Db.FiscalYears.Where(y => y.CompanyId == h.CompanyId).ExecuteUpdateAsync(u => u.SetProperty(y => y.RegimeVersionId, v133));
        FxRate[] rates = [UsdRate(25_300, 25_300)];
        var plan = await s.Fx.PreviewAsync(h.Approver, Mar31, rates);
        Assert.Equal(60_000m, plan.Gains);
        Assert.All(plan.Rows, r => Assert.False(r.OwnRateAllowed || r.ProvisionAllowed));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Fx.PreviewAsync(h.Approver, Mar31, [rates[0], Own(h.Acc["BANKUSD"], 25_200)])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Fx.PreviewAsync(h.Approver, Mar31, rates, [new(line, "Dự phòng", 50)])));
    }

    [Fact]
    public async Task FxC_ForeignBalanceWithZeroBookValue_BlocksUntilExplained()
    {
        // 1 USD theo 40 = 40 đồng; thu 0,99 USD xóa đủ 40 đồng, còn 0,01 USD giá trị 0. Theo 25.000 khoản này đáng 250 đồng.
        var (h, s, line) = await ReceivableAsync(1, 40); using var _ = h; using var __ = s;
        await PostDraftAsync(h, s, await s.FxPayments.CreateDraftAsync(h.Preparer, new FxPaymentInput(new(2026, 3, 10), h.Acc["BANKUSD"], 40, "Thu", [new FxSettleItem(line, 0.99m)])));
        FxRate[] rates = [UsdRate(25_000, 25_000)];
        Assert.Contains("USD", (await s.Fx.PreviewAsync(h.Approver, Mar31, [])).NeededRates);
        var plan = await s.Fx.PreviewAsync(h.Approver, Mar31, rates);
        var open = plan.Rows.Single(r => r.AccountCode == "AR");
        Assert.Equal((0.01m, 0m, 250m, true), (open.ForeignBalance, open.BookBalance, open.Target, open.Unresolved));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Fx.RevalueAsync(h.Approver, Mar31, rates, "NH", expectedFingerprint: plan.Fingerprint)));

        FxExclusion[] noted = [new(line, "Số lẻ, xóa ở kỳ sau")];
        plan = await s.Fx.PreviewAsync(h.Approver, Mar31, rates, noted);
        Assert.DoesNotContain(plan.Rows, r => r.Unresolved);
        await s.Fx.RevalueAsync(h.Approver, Mar31, rates, "NH", noted, plan.Fingerprint);
        Assert.Contains((await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31)).Excluded, e => e.Foreign == 0.01m && e.Reason == "Số lẻ, xóa ở kỳ sau");
    }

    [Fact]
    public async Task FxC_CashWithZeroBookValue_IsRevalued()
    {
        using var h = await HostAsync(); using var s = h.NewScope();
        await PostAsync(h, s, new(2026, 3, 5), "Thu", Usd(h.Acc["BANKUSD"], Side.Debit, 1, 40), new(h.Acc["EQUITY"], Side.Credit, 40));
        await PostAsync(h, s, new(2026, 3, 6), "Chi", new(h.Acc["EXP"], Side.Debit, 40), Usd(h.Acc["BANKUSD"], Side.Credit, 0.99m, 40));
        Assert.Equal(["USD"], (await s.Fx.PreviewAsync(h.Approver, Mar31, [])).NeededRates);
        await s.Fx.RevalueAsync(h.Approver, Mar31, [UsdRate(25_000, 25_000)], "NH");
        Assert.Equal(250m, await BalanceAsync(s, h.Acc["BANKUSD"]));
    }

    [Fact]
    public async Task FxD_PreviewIsStale_WhenTheReceivingAccountOrTheDataChanges()
    {
        var (h, s) = await TwoBanksAsync(); using var _ = h; using var __ = s;
        FxRate[] rates = [UsdRate(25_300, 25_300)];
        var plan = await s.Fx.PreviewAsync(h.Approver, Mar31, rates);
        Assert.Equal("FXDIFF", plan.RevaluationAccount);
        await s.Setup.CreateAccountAsync(h.Admin, "FXDIFF2", "Chênh lệch khác (mã thử)");
        await s.Rules.SetRoleMappingAsync(h.Admin, FxService.RevaluationRole, "FXDIFF2");
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Fx.RevalueAsync(h.Approver, Mar31, rates, "NH", expectedFingerprint: plan.Fingerprint)));
        plan = await s.Fx.PreviewAsync(h.Approver, Mar31, rates);
        await PostAsync(h, s, new(2026, 3, 7), "Thu thêm", Usd(h.Acc["BANKUSD"], Side.Debit, 1, 25_000), new(h.Acc["EQUITY"], Side.Credit, 25_000));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Fx.RevalueAsync(h.Approver, Mar31, rates, "NH", expectedFingerprint: plan.Fingerprint)));
        Assert.Empty(await s.Fx.RunsAsync(h.Auditor));
    }
}
