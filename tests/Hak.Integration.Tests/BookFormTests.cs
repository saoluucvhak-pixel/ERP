using Hak.Application.Accounting;
using Hak.Application.Banking;
using Hak.Application.Inventory;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Số liệu cho sổ quỹ, sổ tiền gửi, sổ công nợ, sổ vật tư theo Phụ lục III Thông tư 99/2025.</summary>
public class BookFormTests
{
    private static DateOnly D(int month, int day) => new(2026, month, day);

    private static VoucherInput Gl(TestHost h, DateOnly voucher, DateOnly posting, string debit, string credit, decimal amount, string? partner, bool partnerOnDebit)
        => new(VoucherTypes.General, voucher, posting, "Thử", [
            new VoucherLineInput(h.Acc[debit], Side.Debit, amount, partner is not null && partnerOnDebit ? h.Partner[partner] : null),
            new VoucherLineInput(h.Acc[credit], Side.Credit, amount, partner is not null && !partnerOnDebit ? h.Partner[partner] : null)]);

    [Fact]
    public async Task Ledger_KeepsTheDocumentDateApartFromThePostingDate()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, Gl(h, D(3, 5), D(3, 8), "CASH", "REV", 1_000, null, true));
        var row = Assert.Single((await s.Ledger.AccountLedgerAsync(h.Auditor, h.Acc["CASH"], D(3, 1), D(3, 31))).Rows);
        Assert.Equal((D(3, 5), D(3, 8)), (row.DocumentDate, row.PostingDate));
        Assert.Null(row.DiscountUntil);
    }

    [Fact]
    public async Task ForeignLedger_KeepsBothAmounts_ForOneCurrency_AndRevaluationMovesOnlyTheHomeAmount()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        VoucherInput Usd(DateOnly d, decimal usd, decimal rate, bool receivable, string ccy = "USD") => new(VoucherTypes.General, d, d, receivable ? "Bán hàng" : "Khách trả", [
            new VoucherLineInput(h.Acc[receivable ? "AR" : "BANK"], Side.Debit, usd * rate, receivable ? h.Partner["KH01"] : null, ccy, usd, rate),
            new VoucherLineInput(h.Acc[receivable ? "REV" : "AR"], Side.Credit, usd * rate, receivable ? null : h.Partner["KH01"], receivable ? null : ccy, receivable ? null : usd, receivable ? null : rate)]);
        await h.PostedAsync(s, Usd(D(2, 1), 100, 25_000, true));                       // trước kỳ
        await h.PostedAsync(s, Usd(D(3, 5), 200, 25_200, true));
        await h.PostedAsync(s, Gl(h, D(3, 6), D(3, 6), "AR", "REV", 999, "KH01", true));  // tiền hạch toán: không thuộc sổ USD
        await h.PostedAsync(s, Usd(D(3, 9), 50, 25_100, false));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.Revaluation, D(3, 31), D(3, 31), "Đánh giá lại", [
            new VoucherLineInput(h.Acc["AR"], Side.Debit, 40_000, h.Partner["KH01"], "USD"), new VoucherLineInput(h.Acc["REV"], Side.Credit, 40_000)]));
        var b = await s.Ledger.AccountLedgerAsync(h.Auditor, h.Acc["AR"], D(3, 1), D(3, 31), h.Partner["KH01"], "USD");
        Assert.Equal((2_500_000m, (decimal?)100m), (b.OpeningBalance, b.OpeningForeign));
        Assert.Equal([(5_040_000m, 0m, (decimal?)200m, (decimal?)25_200m, 7_540_000m, (decimal?)300m), (0m, 1_255_000m, 50m, 25_100m, 6_285_000m, 250m), (40_000m, 0m, null, null, 6_325_000m, 250m)],
            b.Rows.Select(r => (r.Debit, r.Credit, r.ForeignAmount, r.ExchangeRate, r.RunningBalance, r.RunningForeign)));
        Assert.Equal(((decimal?)200m, (decimal?)50m, (decimal?)250m, 6_325_000m), (b.TotalForeignDebit, b.TotalForeignCredit, b.ClosingForeign, b.ClosingBalance));
        // Không chọn loại tiền thì là sổ bằng tiền hạch toán như trước, không có số nguyên tệ.
        var all = await s.Ledger.AccountLedgerAsync(h.Auditor, h.Acc["AR"], D(3, 1), D(3, 31), h.Partner["KH01"]);
        Assert.Equal((4, (decimal?)null), (all.Rows.Count, all.ClosingForeign));
        Assert.Equal(["USD"], (await s.Ledger.BookHeadAsync(h.Auditor, D(3, 31), h.Acc["AR"])).Currencies);
    }

    [Fact]
    public async Task ForeignLedger_PutsTheOpeningVoucherInTheOpeningBalance()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.OpeningBalance, D(1, 1), D(1, 1), "Số dư đầu", [
            new VoucherLineInput(h.Acc["AR"], Side.Debit, 2_500_000, h.Partner["KH01"], "USD", 100, 25_000), new VoucherLineInput(h.Acc["REV"], Side.Credit, 2_500_000)]));
        var b = await s.Ledger.AccountLedgerAsync(h.Auditor, h.Acc["AR"], D(1, 1), D(1, 31), null, "USD");
        Assert.Empty(b.Rows);
        Assert.Equal((2_500_000m, (decimal?)100m, (decimal?)0m), (b.OpeningBalance, b.OpeningForeign, b.TotalForeignDebit));
    }

    [Fact]
    public async Task PartnerBalances_ListEveryPartner_AndAgreeWithTheAccountLedger()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, Gl(h, D(2, 10), D(2, 10), "AR", "REV", 500, "KH01", true));    // phát sinh tháng trước: đầu kỳ
        await h.PostedAsync(s, Gl(h, D(3, 5), D(3, 5), "AR", "REV", 1_000, "KH01", true));
        await h.PostedAsync(s, Gl(h, D(3, 9), D(3, 9), "CASH", "AR", 1_800, "KH01", false));  // thu thừa: dư Có
        await h.PostedAsync(s, Gl(h, D(3, 12), D(3, 12), "AR", "REV", 70, "NCC01", true));
        var b = await s.Ledger.PartnerBalancesAsync(h.Auditor, h.Acc["AR"], D(3, 1), D(3, 31));
        Assert.Equal(["KH01", "NCC01"], b.Rows.Select(r => r.PartnerCode));
        Assert.Equal((500m, 0m, 1_000m, 1_800m, 0m, 300m), (b.Rows[0].OpeningDebit, b.Rows[0].OpeningCredit, b.Rows[0].PeriodDebit, b.Rows[0].PeriodCredit, b.Rows[0].ClosingDebit, b.Rows[0].ClosingCredit));
        var book = await s.Ledger.AccountLedgerAsync(h.Auditor, h.Acc["AR"], D(3, 1), D(3, 31));
        Assert.Equal((book.TotalDebit, book.TotalCredit, book.ClosingBalance), (b.Rows.Sum(r => r.PeriodDebit), b.Rows.Sum(r => r.PeriodCredit), b.Rows.Sum(r => r.ClosingDebit - r.ClosingCredit)));
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => s.Ledger.PartnerBalancesAsync(h.Preparer with { Permissions = new HashSet<string>() }, h.Acc["AR"], D(3, 1), D(3, 31)))).Code);
    }

    [Fact]
    public async Task PartnerBalances_PutTheOpeningVoucherInTheOpeningColumns()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, Gl(h, D(1, 1), D(1, 1), "AR", "REV", 900, "KH01", true) with { VoucherType = VoucherTypes.OpeningBalance });
        var r = Assert.Single((await s.Ledger.PartnerBalancesAsync(h.Auditor, h.Acc["AR"], D(1, 1), D(1, 31))).Rows);
        Assert.Equal((900m, 0m, 900m), (r.OpeningDebit, r.PeriodDebit, r.ClosingDebit));
    }

    [Fact]
    public async Task BookHead_NamesTheBankAccount_AndTheRegimeOfTheYear()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await new BankAccountService(s.Db, s.Audit, h.Clock).AddCompanyAccountAsync(h.Admin, new CompanyBankAccountInput(h.Acc["BANK"], "Ngân hàng thử", "Đà Nẵng", "0123456789", "CONG TY THU"));
        var head = await s.Ledger.BookHeadAsync(h.Auditor, D(3, 31), h.Acc["BANK"]);
        Assert.Equal(("Ngân hàng thử, Đà Nẵng", "0123456789"), (head.BankPlace, head.BankAccountNo));
        Assert.Null((await s.Ledger.BookHeadAsync(h.Auditor, D(3, 31), h.Acc["CASH"])).BankAccountNo);
    }

    [Fact]
    public async Task StockBook_HasOpening_UnitCost_CounterAccount_AndTotalsThatMatchTheSummary()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "K1", "Kho một")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.Fifo, D(1, 1), "QĐ thử");
        var item = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "INV")).Id;
        async Task Post(StockDocumentType type, DateOnly doc, DateOnly posting, decimal qty, decimal? amount, string counter)
        {
            var d = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(type, wh, doc, posting, "Thử", [new StockLineInput(item, qty, amount, h.Acc[counter])], PartnerId: type == StockDocumentType.Receipt ? h.Partner["NCC01"] : null));
            await s.Stock.PostDocumentAsync(h.Approver, d.Id);
        }
        await Post(StockDocumentType.Receipt, D(2, 1), D(2, 1), 10, 1_000_000, "AP");
        await Post(StockDocumentType.Receipt, D(3, 2), D(3, 3), 10, 1_200_000, "AP");
        await Post(StockDocumentType.Issue, D(3, 5), D(3, 5), 15, null, "EXP");
        var b = await s.Stock.StockBookAsync(h.Auditor, wh, item, D(3, 1), D(3, 31));
        Assert.Equal((10m, (decimal?)1_000_000m, "INV", "tấn", "K1"), (b.OpeningQty, b.OpeningValue, b.AccountCode, b.Unit, b.WarehouseCode));
        Assert.Equal((D(3, 2), D(3, 3), "AP", (decimal?)120_000m, (decimal?)1_200_000m), (b.Rows[0].DocumentDate, b.Rows[0].Date, b.Rows[0].CounterAccount, b.Rows[0].UnitCost, b.Rows[0].InValue));
        Assert.Equal(("EXP", (decimal?)1_600_000m, (decimal?)106_666.6667m), (b.Rows[1].CounterAccount, b.Rows[1].OutValue, b.Rows[1].UnitCost));
        var sum = Assert.Single(await s.Stock.SummaryAsync(h.Auditor, D(3, 1), D(3, 31)));
        Assert.Equal((sum.OpeningQty, sum.InQty, sum.InValue, sum.OutQty, sum.OutValue, sum.ClosingQty, (decimal?)sum.ClosingValue), (b.OpeningQty, b.InQty, b.InValue, b.OutQty, b.OutValue, b.ClosingQty, b.ClosingValue));
        Assert.Equal(("INV", "Hàng tồn kho (thử)"), (sum.AccountCode, sum.AccountName));
        // Kỳ không có phát sinh vẫn có số tồn mang sang.
        var april = await s.Stock.StockBookAsync(h.Auditor, wh, item, D(4, 1), D(4, 30));
        Assert.Empty(april.Rows);
        Assert.Equal((5m, (decimal?)600_000m, 5m), (april.OpeningQty, april.OpeningValue, april.ClosingQty));
    }

    [Fact]
    public async Task StockBook_LeavesTheValueEmpty_WhileAnIssueWaitsForItsMonthlyCost()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "K1", "Kho một")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.MonthlyAverage, D(1, 1), "QĐ thử");
        var item = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "INV")).Id;
        foreach (var (type, day, amount) in new[] { (StockDocumentType.Receipt, 2, (decimal?)1_000m), (StockDocumentType.Issue, 3, null) })
        {
            var d = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(type, wh, D(3, day), D(3, day), "Thử", [new StockLineInput(item, 4, amount, h.Acc[amount is null ? "EXP" : "AP"])], PartnerId: amount is null ? null : h.Partner["NCC01"]));
            await s.Stock.PostDocumentAsync(h.Approver, d.Id);
        }
        var b = await s.Stock.StockBookAsync(h.Auditor, wh, item, D(3, 1), D(3, 31));
        Assert.Equal((1, (decimal?)null, (decimal?)null), (b.PendingRows, b.Rows[1].OutValue, b.ClosingValue));
        Assert.Equal(0m, b.ClosingQty);
    }
}
