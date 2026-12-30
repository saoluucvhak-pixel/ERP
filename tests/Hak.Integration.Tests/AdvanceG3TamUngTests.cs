using Hak.Application.Accounting;
using Hak.Application.Advances;
using Hak.Domain.Advances;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Đợt rà 30/12/2026, nhóm tạm ứng: đảo quyết toán đã chi bổ sung rồi quyết toán lại không chi bổ sung lần nữa (T13); phần chi vượt đọc theo tài khoản đã ghi trên chứng từ,
/// không theo tài khoản đang gán vai trò, và vai trò phải trả phần chi vượt không dùng chung tài khoản lương phải trả (L10). Số liệu giả.
/// </summary>
public class AdvanceG3TamUngTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static DateOnly D(int m, int d) => new(2026, m, d);

    private static async Task<(TestHost H, Scope S, AdvanceService Adv, Guid Emp)> SetupAsync()
    {
        var h = await TestHost.CreateAsync();
        var s = h.NewScope();
        h.Acc["ADV"] = (await s.Setup.CreateAccountAsync(h.Admin, "ADV", "Tạm ứng (thử)", null, true, true, BalanceDisplay.GrossByPartner, OpenItemNature.Receivable)).Id;
        h.Acc["VATIN"] = (await s.Setup.CreateAccountAsync(h.Admin, "VATIN", "Thuế GTGT được khấu trừ (thử)")).Id;
        h.Acc["SALPAY"] = (await s.Setup.CreateAccountAsync(h.Admin, "SALPAY", "Phải trả người lao động (thử)", null, true, true, BalanceDisplay.GrossByPartner, OpenItemNature.Payable)).Id;
        h.Acc["ADVX"] = (await s.Setup.CreateAccountAsync(h.Admin, "ADVX", "Phải trả nhân viên chi vượt tạm ứng (thử)", null, true, true, BalanceDisplay.GrossByPartner, OpenItemNature.Payable)).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "ADVANCE", "ADV");
        await s.Rules.SetRoleMappingAsync(h.Admin, "ADVANCE_EXCESS_PAYABLE", "ADVX");
        await s.Rules.SetRoleMappingAsync(h.Admin, "VAT_INPUT", "VATIN");
        await s.Rules.SetRoleMappingAsync(h.Admin, "PAYROLL_PAYABLE", "SALPAY");
        await s.Rules.EnableCashDefaultsAsync(h.Admin);
        var emp = (await s.Setup.CreatePartnerAsync(h.Admin, "NV01", "Nguyễn Văn A", PartnerRoles.Employee)).Id;
        h.Clock.UtcNow = new DateTime(2026, 3, 10, 8, 0, 0, DateTimeKind.Utc);
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(1, 2), D(1, 2), "Góp vốn",
            [new(h.Acc["CASH"], Side.Debit, 100_000_000), new(h.Acc["BANK"], Side.Debit, 100_000_000), new(h.Acc["EQUITY"], Side.Credit, 200_000_000)]));
        return (h, s, s.Advances, emp);
    }

    private static async Task PostAsync(TestHost h, Scope s, Guid voucherId)
    {
        await s.Engine.SubmitAsync(h.Preparer, voucherId);
        await s.Engine.ApproveAsync(h.Approver, voucherId);
        await s.Engine.PostAsync(h.Approver, voucherId);
    }

    private static async Task PostRoundAsync(TestHost h, Scope s, AdvanceSettleResult r)
    {
        if (r.Voucher is { } v) await PostAsync(h, s, v.Id);
        if (r.CashVoucher is { } c) await PostAsync(h, s, c.Id);
    }

    private static async Task<AdvanceRequest> PaidAsync(TestHost h, Scope s, AdvanceService adv, Guid emp, decimal amount, DateOnly date, DateOnly due)
    {
        var a = await adv.CreateAsync(h.Preparer, new(emp, "Công tác", amount, date, due));
        await adv.DecideAsync(h.Approver, a.Id, true, "Đồng ý");
        await PostAsync(h, s, (await adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, h.Acc["CASH"], date)).Id);
        return a;
    }

    private static Task<decimal> ExcessAsync(TestHost h, Scope s, Guid emp, DateOnly day) => s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["ADVX"], day, emp);

    private static async Task<AdvanceRow> RowAsync(AdvanceService adv, TestHost h, Guid id) => (await adv.ListAsync(h.Auditor, D(3, 31))).Single(r => r.Id == id);

    /// <summary>
    /// T13: tạm ứng 4 triệu, chi 5 triệu, chi bổ sung ngay 1 triệu; đảo chứng từ quyết toán (phiếu chi bổ sung giữ nguyên) thì nhân viên còn nợ lại 1 triệu trên TK phải trả phần chi vượt.
    /// Quyết toán lại 5 triệu: không chi bổ sung lần nữa (từ chối "chi bổ sung ngay", ghi nhận để chi sau thì tự bù trừ); quyết toán lại 5,5 triệu: chỉ chi thêm 0,5 triệu.
    /// </summary>
    [Fact]
    public async Task ReversedSettlement_AfterTheExtraWasPaid_DoesNotPayTheExtraAgain()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        AdvanceLineInput[] Spent(decimal amount) => [new(h.Acc["EXP"], amount, "Vật tư")];

        var a = await PaidAsync(h, s, adv, emp, 4_000_000, D(3, 10), D(3, 15));
        var first = await adv.SettleAsync(h.Preparer, a.Id, D(3, 14), Spent(5_000_000), h.Acc["CASH"]);
        Assert.Equal((AdvanceHandling.ExtraNow, 1_000_000m), (first.Round.Handling, first.Round.Extra));
        await PostRoundAsync(h, s, first);
        await s.Engine.ReverseAsync(h.Approver, first.Voucher!.Id, D(3, 15), "Sai khoản mục");
        var row = await RowAsync(adv, h, a.Id);
        Assert.Equal((AdvanceStatus.Paid, 4_000_000m, -1_000_000m), (row.Status, row.Outstanding, row.Owed));     // Owed âm: nhân viên còn nợ lại phần đã chi bổ sung
        Assert.Equal(1_000_000m, await ExcessAsync(h, s, emp, D(3, 31)));

        var e = await Assert.ThrowsAsync<DomainException>(() => adv.SettleAsync(h.Preparer, a.Id, D(3, 16), Spent(5_000_000), h.Acc["CASH"]));
        Assert.Equal(ErrorCodes.ValidationFailed, e.Code);
        Assert.Contains("Ghi nhận, chi bổ sung sau", e.Message);
        Assert.Single(await s.Db.AdvanceSettlements.Where(r => r.AdvanceId == a.Id).ToListAsync());
        var later = await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 16), Spent(5_000_000), Handling: AdvanceHandling.ExtraLater));
        Assert.Null(later.CashVoucher);
        await PostRoundAsync(h, s, later);
        row = await RowAsync(adv, h, a.Id);
        Assert.Equal((AdvanceStatus.Settled, 0m, 0m, 1_000_000m), (row.Status, row.Outstanding, row.Owed, row.ExtraPaid));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => adv.PayExtraAsync(h.Preparer, a.Id, h.Acc["CASH"], D(3, 17))));
        Assert.Equal(95_000_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["CASH"], D(3, 31)));      // chi 4 triệu tạm ứng + 1 triệu bổ sung, không phải 2 triệu

        // Quyết toán lại nhiều hơn: chỉ chi phần chênh 0,5 triệu.
        var b = await PaidAsync(h, s, adv, emp, 4_000_000, D(3, 10), D(3, 15));
        var firstB = await adv.SettleAsync(h.Preparer, b.Id, D(3, 14), Spent(5_000_000), h.Acc["CASH"]);
        await PostRoundAsync(h, s, firstB);
        await s.Engine.ReverseAsync(h.Approver, firstB.Voucher!.Id, D(3, 15), "Sai khoản mục");
        var again = await adv.SettleAsync(h.Preparer, b.Id, D(3, 16), Spent(5_500_000), h.Acc["CASH"]);
        Assert.Equal((AdvanceHandling.ExtraNow, 1_500_000m), (again.Round.Handling, again.Round.Extra));
        Assert.Equal(500_000m, again.CashVoucher!.Lines.Where(l => l.AccountId == h.Acc["ADVX"] && l.Side == Side.Debit).Sum(l => l.Amount));
        await PostRoundAsync(h, s, again);
        row = await RowAsync(adv, h, b.Id);
        Assert.Equal((AdvanceStatus.Settled, 0m, 1_500_000m), (row.Status, row.Owed, row.ExtraPaid));
        Assert.Equal(0m, await ExcessAsync(h, s, emp, D(3, 31)));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADV"], emp, D(3, 31)));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADVX"], emp, D(3, 31)));
        Assert.Equal(89_500_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["CASH"], D(3, 31)));
    }

    /// <summary>
    /// L10: đổi vai trò ADVANCE_EXCESS_PAYABLE sang tài khoản khác sau khi quyết toán chi vượt: khoản cũ vẫn còn số chờ chi bổ sung (đọc theo tài khoản trên chứng từ), chi bổ sung
    /// báo rõ phải gán lại tài khoản; vai trò này không gán được vào tài khoản của lương phải trả, và ngược lại.
    /// </summary>
    [Fact]
    public async Task Owed_FollowsTheAccountOnTheSettlement_AndTheExcessRoleCannotShareThePayrollAccount()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Rules.SetRoleMappingAsync(h.Admin, AdvanceService.ExcessRole, "SALPAY")));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Rules.SetRoleMappingAsync(h.Admin, AdvanceService.PayrollRole, "ADVX")));

        var a = await PaidAsync(h, s, adv, emp, 2_000_000, D(3, 10), D(3, 15));
        await PostRoundAsync(h, s, await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 14), [new(h.Acc["EXP"], 2_600_000, "Xăng xe")], Handling: AdvanceHandling.ExtraLater)));
        Assert.Equal(600_000m, (await RowAsync(adv, h, a.Id)).Owed);

        h.Acc["ADVX2"] = (await s.Setup.CreateAccountAsync(h.Admin, "ADVX2", "Phải trả nhân viên chi vượt, tài khoản mới (thử)", null, true, true, BalanceDisplay.GrossByPartner, OpenItemNature.Payable)).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, AdvanceService.ExcessRole, "ADVX2");
        var row = await RowAsync(adv, h, a.Id);
        Assert.Equal((AdvanceStatus.PartiallySettled, 600_000m), (row.Status, row.Owed));
        Assert.Equal(600_000m, (await adv.AgingAsync(h.Auditor, D(3, 31))).Single().Owed);
        var e = await Assert.ThrowsAsync<DomainException>(() => adv.PayExtraAsync(h.Preparer, a.Id, h.Acc["BANK"], D(3, 21)));
        Assert.Equal(ErrorCodes.InvalidStateTransition, e.Code);
        Assert.Contains("đổi ánh xạ", e.Message);

        // Gán lại đúng tài khoản đã ghi trên chứng từ quyết toán thì chi bổ sung như thường.
        await s.Rules.SetRoleMappingAsync(h.Admin, AdvanceService.ExcessRole, "ADVX");
        var extra = await adv.PayExtraAsync(h.Preparer, a.Id, h.Acc["BANK"], D(3, 21));
        await PostAsync(h, s, extra.CashVoucher!.Id);
        row = await RowAsync(adv, h, a.Id);
        Assert.Equal((AdvanceStatus.Settled, 0m, 600_000m), (row.Status, row.Owed, row.ExtraPaid));
        Assert.Equal(0m, await ExcessAsync(h, s, emp, D(3, 31)));
    }
}
