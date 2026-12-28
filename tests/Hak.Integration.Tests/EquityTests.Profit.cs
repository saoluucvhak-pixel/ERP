using Hak.Application.Accounting;
using Hak.Application.Equity;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Equity;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Chặn chia cổ tức vượt lợi nhuận còn lại; góp vốn bằng ngoại tệ, tài sản, chuyển nợ thành vốn.</summary>
public partial class EquityTests
{
    private static async Task<(EquityService Eq, Shareholder Holder)> CapitalSetupAsync(TestHost h, Scope s)
    {
        h.Clock.UtcNow = new DateTime(2026, 6, 30, 8, 0, 0, DateTimeKind.Utc);
        h.Acc["VON"] = (await s.Setup.CreateAccountAsync(h.Admin, "VON", "Vốn góp (thử)")).Id;
        h.Acc["LNST"] = (await s.Setup.CreateAccountAsync(h.Admin, "LNST", "LNST chưa phân phối (thử)")).Id;
        h.Acc["CT"] = (await s.Setup.CreateAccountAsync(h.Admin, "CT", "Cổ tức phải trả (thử)", null, true, true, BalanceDisplay.GrossByPartner, OpenItemNature.Payable)).Id;
        h.Acc["TS"] = (await s.Setup.CreateAccountAsync(h.Admin, "TS", "Tài sản nhận góp (thử)")).Id;
        h.Acc["CLTG"] = (await s.Setup.CreateAccountAsync(h.Admin, "CLTG", "Chênh lệch tỷ giá (thử)")).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "CAPITAL_CONTRIBUTED", "VON");
        await s.Rules.SetRoleMappingAsync(h.Admin, "DIVIDEND_SOURCE", "LNST");
        await s.Rules.SetRoleMappingAsync(h.Admin, "DIVIDEND_PAYABLE", "CT");
        await s.Rules.SetRoleMappingAsync(h.Admin, "FX_REALIZED_GAIN", "CLTG");
        await s.Rules.SetRoleMappingAsync(h.Admin, "FX_REALIZED_LOSS", "CLTG");
        var eq = new EquityService(s.Db, s.Engine, s.Audit, h.Clock);
        var holder = await eq.AddShareholderAsync(h.Admin, new((await s.Setup.CreatePartnerAsync(h.Admin, "CDX", "Cổ đông X", PartnerRoles.Other)).Id, 900_000_000, false));
        return (eq, holder);
    }

    private static Task<Voucher> ProfitAsync(TestHost h, Scope s, decimal amount, DateOnly date) => h.PostedAsync(s, new VoucherInput(VoucherTypes.General, date, date, "Kết quả kinh doanh (thử)",
        amount > 0 ? [new(h.Acc["RESULT"], Side.Debit, amount), new(h.Acc["LNST"], Side.Credit, amount)] : [new(h.Acc["LNST"], Side.Debit, -amount), new(h.Acc["RESULT"], Side.Credit, -amount)]));

    private static async Task<DividendResolution> ApprovedAsync(TestHost h, EquityService eq, decimal amount, DateOnly date)
    {
        var d = await eq.CreateDividendAsync(h.Preparer, new(date, "NQ chia lợi nhuận", amount, 0));
        return await eq.DecideDividendAsync(h.Approver, d.Id, true, null);
    }

    [Fact]
    public async Task Dividend_IsBlocked_OnLoss_AndAboveTheProfitLeft_CountingOtherPendingDividends()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (eq, holder) = await CapitalSetupAsync(h, s);
        await PostAsync(h, s, (await eq.RecordMovementAsync(h.Preparer, new(holder.Id, CapitalMovementKind.Contribution, new(2026, 1, 5), 500_000_000, h.Acc["CASH"]))).Id);
        var day = new DateOnly(2026, 6, 30);

        await ProfitAsync(h, s, -20_000_000, new(2026, 3, 31));                                     // đang lỗ
        var first = await ApprovedAsync(h, eq, 60_000_000, day);
        var loss = await Assert.ThrowsAsync<DomainException>(() => eq.DeclareAsync(h.Preparer, first.Id, day));
        Assert.Contains("-20.000.000", loss.Message);
        Assert.Contains("LNST", loss.Message);

        await ProfitAsync(h, s, 120_000_000, new(2026, 6, 30));                                      // còn 100 triệu
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.DeclareAsync(h.Preparer, first.Id, new(2026, 5, 31))));   // tại ngày 31/5 vẫn lỗ
        var v1 = await eq.DeclareAsync(h.Preparer, first.Id, day);
        var second = await ApprovedAsync(h, eq, 40_000_001, day);
        var over = await Assert.ThrowsAsync<DomainException>(() => eq.DeclareAsync(h.Preparer, second.Id, day));   // 60 triệu của phương án trước còn chờ ghi sổ
        Assert.Contains("40.000.000", over.Message);
        var third = await ApprovedAsync(h, eq, 40_000_000, day);
        var v3 = await eq.DeclareAsync(h.Preparer, third.Id, day);
        await PostAsync(h, s, v1.Id);

        // Lợi nhuận giảm sau khi lập nháp: gửi duyệt phải kiểm lại, không ghi sổ âm lợi nhuận.
        await ProfitAsync(h, s, -5_000_000, day);
        await Assert.ThrowsAsync<DomainException>(() => s.Engine.SubmitAsync(h.Preparer, v3.Id));
        Assert.Equal(-35_000_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["LNST"], day));
    }

    [Fact]
    public async Task Capital_InForeignCash_IsBookedAtTheRate_AndWithdrawnAtTheAverageRate()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (eq, holder) = await CapitalSetupAsync(h, s);
        CapitalInput Usd(CapitalMovementKind kind, DateOnly date, decimal usd, decimal rate) => new(holder.Id, kind, date, 0, h.Acc["BANK2"], null, "USD", usd, rate);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, new(holder.Id, CapitalMovementKind.Contribution, new(2026, 1, 5), 5, h.Acc["BANK2"], null, "USD", 1_000, 25_000))));   // số vốn khai khác nguyên tệ × tỷ giá
        Assert.Equal(ErrorCodes.AmountNotPositive, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Usd(CapitalMovementKind.Contribution, new(2026, 1, 5), 1_000, 0))));
        await PostAsync(h, s, (await eq.RecordMovementAsync(h.Preparer, Usd(CapitalMovementKind.Contribution, new(2026, 1, 5), 1_000, 25_000))).Id);
        await PostAsync(h, s, (await eq.RecordMovementAsync(h.Preparer, Usd(CapitalMovementKind.Contribution, new(2026, 2, 5), 1_000.50m, 26_000))).Id);
        Assert.Equal(51_013_000m, (await eq.ShareholdersAsync(h.Auditor, new(2026, 6, 30))).Single().Contributed);

        // Rút 500 USD theo tỷ giá 26.000: vốn giảm 13 triệu, tiền xuất theo bình quân 51.013.000 / 2.000,5, chênh lệch vào tỷ giá đã thực hiện.
        var w = await eq.RecordMovementAsync(h.Preparer, Usd(CapitalMovementKind.Withdrawal, new(2026, 3, 5), 500, 26_000));
        await PostAsync(h, s, w.Id);
        Assert.Equal(51_013_000m - 12_750_062m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["BANK2"], new(2026, 6, 30)));
        Assert.Equal(-249_938m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["CLTG"], new(2026, 6, 30)));
        Assert.Equal(38_013_000m, (await eq.ShareholdersAsync(h.Auditor, new(2026, 6, 30))).Single().Contributed);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Usd(CapitalMovementKind.Withdrawal, new(2026, 3, 6), 1_500.51m, 20_000))));   // không đủ USD
        var row = (await eq.MovementsAsync(h.Auditor, null, null)).Single(r => r.Kind == CapitalMovementKind.Withdrawal);
        Assert.Equal(("USD", 500m, 26_000m), (row.Currency, row.ForeignAmount, row.ExchangeRate));
    }

    [Fact]
    public async Task Capital_ByAsset_ByDebtConversion_AndFromAPostedVoucher_KeepsContributedCorrect()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (eq, holder) = await CapitalSetupAsync(h, s);
        var day = new DateOnly(2026, 4, 1);
        CapitalInput Other(decimal amount, string account, string? evidence, Guid? settle = null) => new(holder.Id, CapitalMovementKind.Contribution, day, amount, null, null, CounterAccountId: h.Acc[account], Evidence: evidence, SettleJournalLineId: settle);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Other(300_000_000, "TS", null))));          // thiếu biên bản định giá
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Other(300_000_000, "CASH", "BB 01"))));    // tiền thì chọn ở ô tài khoản tiền
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Other(300_000_000, "VON", "BB 01"))));
        var va = await eq.RecordMovementAsync(h.Preparer, Other(300_000_000, "TS", "BB định giá 01"));
        Assert.Equal(0m, (await eq.ShareholdersAsync(h.Auditor, day)).Single().Contributed);                                                       // còn nháp
        await PostAsync(h, s, va.Id);
        Assert.Equal(300_000_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["TS"], day));

        // Chuyển nợ phải trả cổ đông thành vốn: khoản nợ gốc được bù trừ.
        var debt = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, day, day, "Mua của cổ đông", [new(h.Acc["EXP"], Side.Debit, 80_000_000), new(h.Acc["AP"], Side.Credit, 80_000_000, holder.PartnerId)]));
        var open = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], holder.PartnerId, day));
        await PostAsync(h, s, (await eq.RecordMovementAsync(h.Preparer, Other(50_000_000, "AP", "HĐ chuyển nợ thành vốn", open.JournalLineId))).Id);
        Assert.Equal(30_000_000m, Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], holder.PartnerId, day)).Open);

        // Tài sản đã ghi tăng bằng chứng từ của phân hệ khác: nối chứng từ đó, không ghi lần hai.
        var asset = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, day, day, "Nhận hàng góp vốn", [new(h.Acc["TS"], Side.Debit, 70_000_000), new(h.Acc["VON"], Side.Credit, 70_000_000)]));
        CapitalInput Link(decimal amount) => new(holder.Id, CapitalMovementKind.Contribution, day, amount, null, null, Evidence: "BB định giá 02", SourceVoucherId: asset.Id);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Link(70_000_001))));
        Assert.Equal(asset.Id, (await eq.RecordMovementAsync(h.Preparer, Link(70_000_000))).Id);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Link(1))));
        Assert.Equal(420_000_000m, (await eq.ShareholdersAsync(h.Auditor, day)).Single().Contributed);
        Assert.Equal(-420_000_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["VON"], day));
        Assert.NotEqual(debt.Id, asset.Id);
    }
}
