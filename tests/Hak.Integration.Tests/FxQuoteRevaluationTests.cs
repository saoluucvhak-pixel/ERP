using Hak.Application.Fx;
using Hak.Application.Banking;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Fx;

namespace Hak.Integration.Tests;

/// <summary>
/// Đánh giá lại và dự báo lấy tỷ giá từ bảng tỷ giá (chị duyệt 28/12/2026): số dư Nợ dùng tỷ giá mua, số dư Có dùng tỷ giá bán của ngân hàng mặc định chọn trong app;
/// tiền gửi lấy tỷ giá mua của ngân hàng mở tài khoản; ngày chưa có thì lấy ngày gần nhất trước đó và báo. Số liệu giả.
/// </summary>
public class FxQuoteRevaluationTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    [Fact]
    public async Task RevaluationRates_BuyForDebit_SellForCredit_FromTheChosenBank_WithEarlierDayAndOwnBankRates()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = new FxQuoteService(s.Db, s.Audit, h.Clock);
        var date = new DateOnly(2026, 12, 31);
        await fx.SaveAsync(h.Admin, new("USD", new(2026, 12, 30), "Vietcombank", FxQuoteKind.Buy, 25_100));
        await fx.SaveAsync(h.Admin, new("USD", new(2026, 12, 30), "Vietcombank", FxQuoteKind.Sell, 25_400));
        await fx.SaveAsync(h.Admin, new("USD", date, "BIDV", FxQuoteKind.Buy, 25_150));
        await fx.SaveAsync(h.Admin, new("USD", date, "BIDV", FxQuoteKind.Sell, 25_450));
        await fx.SaveAsync(h.Admin, new("EUR", date, "Vietcombank", FxQuoteKind.Buy, 27_000));   // chưa có tỷ giá bán EUR

        // Chưa chọn ngân hàng: ngày 31 có một ngân hàng (BIDV) thì lấy được; có báo chưa chọn ngân hàng.
        var none = await fx.RevaluationRatesAsync(h.Auditor, date);
        Assert.Null(none.Bank);
        var usd0 = none.Rates.Single(r => r.Currency == "USD");
        Assert.Equal((25_150m, 25_450m, "BIDV"), (usd0.Debit!.Rate, usd0.Credit!.Rate, usd0.Debit.Source));
        Assert.Contains(none.Warnings, w => w.Contains("Chưa chọn ngân hàng"));

        // Chọn ngân hàng cần quyền thiết lập; danh sách gồm nguồn trong bảng và ngân hàng mở tài khoản.
        h.Acc["BANKUSD"] = (await s.Setup.CreateAccountAsync(h.Admin, "BANKUSD", "Tiền gửi USD (mã thử)", cashKind: CashKind.Bank)).Id;
        await new BankAccountService(s.Db, s.Audit, h.Clock).AddCompanyAccountAsync(h.Admin, new CompanyBankAccountInput(h.Acc["BANKUSD"], "Ngân hàng TMCP Đầu tư và Phát triển Việt Nam (BIDV)", "Quảng Nam", "999000111", "CONG TY THU"));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => fx.SetBankAsync(h.Auditor, "Vietcombank")));
        await fx.SetBankAsync(h.Admin, "Vietcombank");
        var setting = await fx.BankAsync(h.Auditor);
        Assert.Equal("Vietcombank", setting.Bank);
        Assert.Contains("BIDV", setting.Options);
        Assert.Contains("Ngân hàng TMCP Đầu tư và Phát triển Việt Nam (BIDV)", setting.Options);

        // Đã chọn Vietcombank: ngày 31 Vietcombank chưa có USD nên lấy ngày 30 và báo; EUR thiếu tỷ giá bán thì để trống, không lấy tỷ giá mua thay.
        var plan = await fx.RevaluationRatesAsync(h.Auditor, date);
        var usd = plan.Rates.Single(r => r.Currency == "USD");
        Assert.Equal((25_100m, 25_400m, new DateOnly(2026, 12, 30)), (usd.Debit!.Rate, usd.Credit!.Rate, usd.Debit.Date));
        Assert.Contains(plan.Warnings, w => w.Contains("USD") && w.Contains("30/12/2026"));
        var eur = plan.Rates.Single(r => r.Currency == "EUR");
        Assert.Equal(27_000m, eur.Debit!.Rate);
        Assert.Null(eur.Credit);
        Assert.Contains(plan.Warnings, w => w.Contains("bán EUR"));

        // Tiền gửi: tỷ giá mua của chính ngân hàng mở tài khoản (BIDV), không phải ngân hàng mặc định.
        var own = Assert.Single(plan.OwnRates);
        Assert.Equal((h.Acc["BANKUSD"], "USD", 25_150m, "BIDV"), (own.AccountId, own.Currency, own.Rate!.Rate, own.Rate.Source));

        // Dự báo ưu tiên bảng tỷ giá: phải thu theo tỷ giá mua, phải trả theo tỷ giá bán của ngân hàng mặc định; thiếu một loại thì không dùng bảng.
        var current = await CurrentRates.AtAsync(s.Db, h.CompanyId, date);
        Assert.Equal((25_100m, 25_400m), (current["USD"].ReceivableRate, current["USD"].PayableRate));
        Assert.Contains("Vietcombank", current["USD"].Source);
        Assert.False(current.ContainsKey("EUR"));

        // Bỏ chọn ngân hàng thì ngày 30 và 31 mỗi ngày một ngân hàng: lấy ngày gần nhất.
        await fx.SetBankAsync(h.Admin, null);
        Assert.Null((await fx.BankAsync(h.Auditor)).Bank);
    }

    [Theory]
    [InlineData("BIDV", "Ngân hàng TMCP Đầu tư và Phát triển Việt Nam (BIDV)", true)]
    [InlineData("Vietcombank", "VIETCOMBANK", true)]
    [InlineData("Ngân hàng Á Châu", "ngan hang a chau", true)]
    [InlineData("VCB", "BIDV", false)]
    [InlineData("A", "Ngân hàng A Châu", false)]
    public void SameBank_IgnoresCaseAccentsAndSpaces(string a, string b, bool same) => Assert.Equal(same, FxQuoteService.SameBank(a, b));
}
