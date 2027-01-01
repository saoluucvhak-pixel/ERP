using Hak.Application.Accounting;
using Hak.Application.Advances;
using Hak.Application.Backup;
using Hak.Application.Cycles;
using Hak.Application.Reconciliation;
using Hak.Application.Tax;
using Hak.Data;
using Hak.Domain.Advances;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Tạm ứng / hoàn ứng và kiểm kê quỹ.</summary>
public partial class AdvanceTests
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
        // Quỹ và tài khoản ngân hàng có sẵn tiền để chi.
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

    private static async Task<AdvanceRequest> PaidAsync(TestHost h, Scope s, AdvanceService adv, Guid emp, decimal amount, DateOnly date, DateOnly due, Guid? cash = null)
    {
        var a = await adv.CreateAsync(h.Preparer, new(emp, "Công tác", amount, date, due));
        await adv.DecideAsync(h.Approver, a.Id, true, "Đồng ý");
        await PostAsync(h, s, (await adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, cash ?? h.Acc["CASH"], date)).Id);
        return a;
    }

    private static Task<decimal> LedgerAsync(TestHost h, Scope s, Guid emp, DateOnly day) => s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["ADV"], day, emp);
    private static Task<decimal> ExcessAsync(TestHost h, Scope s, Guid emp, DateOnly day) => s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["ADVX"], day, emp);

    [Fact]
    public async Task Advance_Request_Approve_Pay_Settle_WithRefund()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        Assert.Equal(ErrorCodes.AmountNotPositive, await CodeOf(() => adv.CreateAsync(h.Preparer, new(emp, "Công tác", 0, D(3, 10), D(3, 20)))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => adv.CreateAsync(h.Preparer, new(h.Partner["KH01"], "Công tác", 1, D(3, 10), D(3, 20)))));  // không phải nhân viên
        var a = await adv.CreateAsync(h.Preparer, new(emp, "Công tác Hà Nội", 10_000_000, D(3, 10), D(3, 20), "Phòng kinh doanh"));
        Assert.Equal("TU2026-000001", a.Number);

        // Chưa duyệt: chưa lập chứng từ chi; người lập không tự duyệt; duyệt xong mới lập.
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, h.Acc["CASH"], D(3, 11))));
        await adv.DecideAsync(h.Approver, a.Id, true, null);
        var pay = await adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, h.Acc["CASH"], D(3, 11));
        Assert.Equal(VoucherTypes.CashPayment, pay.VoucherType);                                                  // tiền mặt: phiếu chi 02-TT, lên sổ quỹ
        Assert.Equal("Phòng kinh doanh", pay.CounterpartyUnit);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, h.Acc["CASH"], D(3, 11))));   // đã có chứng từ chờ ghi sổ
        var row = (await adv.ListAsync(h.Auditor, D(3, 11))).Single();
        Assert.Equal((AdvanceStatus.Approved, true, 0m), (row.Status, row.PaymentPending, row.Outstanding));

        // Ghi sổ chứng từ chi → Đã chi, số dư mở = số tạm ứng; chưa hết hạn.
        await PostAsync(h, s, pay.Id);
        row = (await adv.ListAsync(h.Auditor, D(3, 15))).Single();
        Assert.Equal((AdvanceStatus.Paid, 10_000_000m, 0, 10_000_000m), (row.Status, row.Outstanding, row.OverdueDays, row.Paid));
        // Quá hạn 12 ngày, rơi vào cột 1–30.
        var aging = (await adv.AgingAsync(h.Auditor, D(4, 1))).Single();
        Assert.Equal((0m, 10_000_000m, 10_000_000m), (aging.NotDue, aging.Over1To30, aging.Total));

        // Quyết toán chi 7,5 triệu, thu lại 2,5 triệu: chọn thiếu cách xử lý thì lỗi; TK chi phí sai bị chặn.
        var lines = new AdvanceLineInput[] { new(h.Acc["EXP"], 5_000_000, "Vé máy bay", "HĐ-001", D(3, 12)), new(h.Acc["EXP"], 2_500_000, "Khách sạn", "HĐ-002", D(3, 13)) };
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => adv.SettleAsync(h.Preparer, a.Id, D(3, 16), lines, null)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => adv.SettleAsync(h.Preparer, a.Id, D(3, 16), [new(h.Acc["AR"], 1_000, null)], h.Acc["CASH"])));
        var set = await adv.SettleAsync(h.Preparer, a.Id, D(3, 16), lines, h.Acc["CASH"]);
        Assert.Equal((AdvanceHandling.RefundNow, 7_500_000m, 2_500_000m), (set.Round.Handling, set.Round.Spent, set.Round.Refund));
        Assert.Equal(VoucherTypes.General, set.Voucher!.VoucherType);
        Assert.Equal(VoucherTypes.CashReceipt, set.CashVoucher!.VoucherType);                                      // tiền nộp lại là phiếu thu 01-TT riêng
        Assert.Equal(2_500_000m, set.CashVoucher.Lines.Where(l => l.AccountId == h.Acc["CASH"]).Sum(l => l.Amount));
        Assert.DoesNotContain(set.Voucher.Lines, l => l.AccountId == h.Acc["CASH"]);                               // chứng từ quyết toán không có dòng tiền
        row = (await adv.ListAsync(h.Auditor, D(3, 16))).Single();
        Assert.Equal((AdvanceStatus.Paid, true), (row.Status, row.SettlementPending));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => adv.SettleAsync(h.Preparer, a.Id, D(3, 16), lines, h.Acc["CASH"])));
        await PostRoundAsync(h, s, set);

        row = (await adv.ListAsync(h.Auditor, D(3, 16))).Single();
        Assert.Equal((AdvanceStatus.Settled, 0m, (decimal?)7_500_000m, 2_500_000m), (row.Status, row.Outstanding, row.SpentAmount, row.Refunded));
        // Sổ cái: TK tạm ứng của nhân viên về 0, chi phí 7,5 triệu, quỹ giảm đúng 7,5 triệu.
        Assert.Equal(0m, await LedgerAsync(h, s, emp, D(3, 31)));
        Assert.Equal(7_500_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["EXP"], D(3, 31)));
        Assert.Equal(92_500_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["CASH"], D(3, 31)));
        var view = await adv.GetAsync(h.Auditor, a.Id);
        Assert.Equal(2, view.Lines.Count);
        var round = Assert.Single(view.Rounds);
        Assert.Equal((D(3, 16), 0m, 10_000_000m, true), (round.Date, round.CarriedIn, round.AdvancedNow, round.Live));
        Assert.Equal(D(3, 11), Assert.Single(view.Payments).Date);
        Assert.Empty(await adv.AgingAsync(h.Auditor, D(4, 1)));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADV"], emp, D(3, 31)));
    }

    /// <summary>Chi vượt số tạm ứng ghi Có TK phải trả nhân viên phần chi vượt (3388), không ghi Có TK tạm ứng; chi bổ sung ghi Nợ tài khoản đó (chị chốt 30/12/2026).</summary>
    [Fact]
    public async Task Overspend_IsBookedToTheExcessPayable_PaidNowOrLater_LeavesNoOpenItems()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        // Chi bổ sung ngay: chứng từ quyết toán Có TK tạm ứng 4tr (số đang giữ) + Có TK phải trả phần chi vượt 1tr; phiếu chi 02-TT riêng Nợ TK đó; ghi sổ xong hai dòng tự ghép.
        var a = await PaidAsync(h, s, adv, emp, 4_000_000, D(3, 10), D(3, 15));
        var set = await adv.SettleAsync(h.Preparer, a.Id, D(3, 14), [new(h.Acc["EXP"], 5_000_000, "Vật tư")], h.Acc["CASH"]);
        Assert.Equal((AdvanceHandling.ExtraNow, 1_000_000m, VoucherTypes.CashPayment), (set.Round.Handling, set.Round.Extra, set.CashVoucher!.VoucherType));
        Assert.Equal(4_000_000m, set.Voucher!.Lines.Where(l => l.AccountId == h.Acc["ADV"] && l.Side == Side.Credit).Sum(l => l.Amount));
        Assert.Equal((1_000_000m, (Guid?)emp), set.Voucher.Lines.Where(l => l.AccountId == h.Acc["ADVX"]).Select(l => (l.Side == Side.Credit ? l.Amount : -l.Amount, l.PartnerId)).Single());
        Assert.Equal((1_000_000m, (Guid?)emp), set.CashVoucher.Lines.Where(l => l.AccountId == h.Acc["ADVX"] && l.Side == Side.Debit).Select(l => (l.Amount, l.PartnerId)).Single());
        Assert.DoesNotContain(set.CashVoucher.Lines, l => l.AccountId == h.Acc["ADV"]);
        await PostAsync(h, s, set.CashVoucher.Id);              // phiếu chi ghi sổ trước chứng từ quyết toán
        await PostAsync(h, s, set.Voucher.Id);
        Assert.Equal((0m, 0m), (await LedgerAsync(h, s, emp, D(3, 14)), await ExcessAsync(h, s, emp, D(3, 31))));
        Assert.Equal(95_000_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["CASH"], D(3, 31)));   // chi 4tr tạm ứng + 1tr bổ sung
        var done = (await adv.ListAsync(h.Auditor, D(3, 31))).Single();
        Assert.Equal((AdvanceStatus.Settled, 0m, 0m, 1_000_000m), (done.Status, done.Outstanding, done.Owed, done.ExtraPaid));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADV"], emp, D(3, 31)));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADVX"], emp, D(3, 31)));

        // Ghi nhận để chi sau: TK tạm ứng về 0, phần vượt nằm trên TK phải trả cho tới khi lập lệnh, phiếu chi bổ sung.
        var b = await PaidAsync(h, s, adv, emp, 2_000_000, D(3, 10), D(3, 15));
        var later = await adv.SettleAsync(h.Preparer, b.Id, new AdvanceSettleInput(D(3, 14), [new(h.Acc["EXP"], 2_600_000, "Xăng xe")], Handling: AdvanceHandling.ExtraLater));
        Assert.Null(later.CashVoucher);
        await PostAsync(h, s, later.Voucher!.Id);
        var row = (await adv.ListAsync(h.Auditor, D(3, 20))).Single(r => r.Id == b.Id);
        Assert.Equal((AdvanceStatus.PartiallySettled, 0m, 600_000m, 0, 0), (row.Status, row.Outstanding, row.Owed, row.OverdueDays, (await adv.HoldingsAsync(h.Auditor, emp, D(3, 20))).Count));
        var aging = (await adv.AgingAsync(h.Auditor, D(3, 20))).Single();
        Assert.Equal((600_000m, 0m), (aging.Owed, aging.Total));                                      // cột Tổng vẫn bằng số dư TK tạm ứng
        Assert.Equal((0m, -600_000m), (await LedgerAsync(h, s, emp, D(3, 20)), await ExcessAsync(h, s, emp, D(3, 20))));
        Assert.Equal(1, (await adv.PageAsync(h.Auditor, new AdvanceQuery(AsOf: D(3, 20), Status: "open"))).Total);
        var recon = (await s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 20))).Items.Single(i => i.Code == "ADVANCES");
        Assert.DoesNotContain(recon.Lines, l => l.Status == ReconcileStatus.Difference);
        Assert.Contains(recon.Lines, l => l.Status == ReconcileStatus.CarryOver && l.Left == -600_000m);
        var extra = await adv.PayExtraAsync(h.Preparer, b.Id, h.Acc["BANK"], D(3, 21));
        Assert.Equal(VoucherTypes.BankPayment, extra.CashVoucher!.VoucherType);
        Assert.Equal(600_000m, extra.CashVoucher.Lines.Where(l => l.AccountId == h.Acc["ADVX"] && l.Side == Side.Debit && l.PartnerId == emp).Sum(l => l.Amount));
        await PostAsync(h, s, extra.CashVoucher.Id);
        row = (await adv.ListAsync(h.Auditor, D(3, 31))).Single(r => r.Id == b.Id);
        Assert.Equal((AdvanceStatus.Settled, 0m, 600_000m), (row.Status, row.Owed, row.ExtraPaid));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => adv.PayExtraAsync(h.Preparer, b.Id, h.Acc["BANK"], D(3, 21))));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADV"], emp, D(3, 31)));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADVX"], emp, D(3, 31)));
        Assert.Equal(0m, await ExcessAsync(h, s, emp, D(3, 31)));

        // Chưa ánh xạ vai trò: không lập được chứng từ chi.
        var h2 = await TestHost.CreateAsync(); using var _h2 = h2; using var s3 = h2.NewScope();
        var emp2 = (await s3.Setup.CreatePartnerAsync(h2.Admin, "NV01", "NV", PartnerRoles.Employee)).Id;
        h2.Clock.UtcNow = new DateTime(2026, 3, 10, 8, 0, 0, DateTimeKind.Utc);
        var adv2 = s3.Advances;
        var c = await adv2.CreateAsync(h2.Preparer, new(emp2, "x", 1000, D(3, 10), D(3, 12)));
        await adv2.DecideAsync(h2.Approver, c.Id, true, null);
        Assert.Equal(ErrorCodes.RuleRoleUnmapped, await CodeOf(() => adv2.CreatePaymentVoucherAsync(h2.Preparer, c.Id, h2.Acc["CASH"], D(3, 10))));
    }

    /// <summary>Chưa khai TK phải trả phần chi vượt: quyết toán chi vượt báo thiếu vai trò, chỉ chỗ khai, không lập chứng từ nào. Quyết toán không chi vượt vẫn làm được.</summary>
    [Fact]
    public async Task Overspend_WithoutTheExcessRole_IsRefusedAndNamesTheRole()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        await s.Db.AccountRoleMappings.Where(m => m.CompanyId == h.CompanyId && m.RoleCode == AdvanceService.ExcessRole).ExecuteDeleteAsync();
        var a = await PaidAsync(h, s, adv, emp, 1_000_000, D(3, 10), D(3, 15));
        var e = await Assert.ThrowsAsync<DomainException>(() => adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 14), [new(h.Acc["EXP"], 1_200_000, "Vật tư")], Handling: AdvanceHandling.ExtraLater)));
        Assert.Equal(ErrorCodes.RuleRoleUnmapped, e.Code);
        Assert.Contains(AdvanceService.ExcessRole, e.Message);
        Assert.Empty(await s.Db.AdvanceSettlements.Where(r => r.AdvanceId == a.Id).ToListAsync());
        await PostRoundAsync(h, s, await adv.SettleAsync(h.Preparer, a.Id, D(3, 14), [new(h.Acc["EXP"], 1_000_000, "Vật tư")], null));
        Assert.Equal(AdvanceStatus.Settled, (await adv.ListAsync(h.Auditor, D(3, 31))).Single().Status);
    }

    /// <summary>
    /// Khoản quyết toán trước 30/12/2026 ghi phần chi vượt Có TK tạm ứng (số dư âm): vẫn hiện còn phải chi bổ sung, và Chi bổ sung vẫn ghi Nợ TK tạm ứng để TK tạm ứng về 0.
    /// </summary>
    [Fact]
    public async Task LegacyOverspend_OnTheAdvanceAccount_IsStillPaidAgainstTheAdvanceAccount()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await PaidAsync(h, s, adv, emp, 2_000_000, D(3, 10), D(3, 15));
        var pay = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADV"], emp, D(3, 10))).Single().JournalLineId;
        // Dữ liệu kiểu cũ: chứng từ quyết toán Có TK tạm ứng cả phần chi vượt 600.000 (không bù trừ dòng nào).
        var old = await s.Engine.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, D(3, 14), D(3, 14), "Quyết toán tạm ứng (cách cũ)",
            [new(h.Acc["EXP"], Side.Debit, 2_600_000), new(h.Acc["ADV"], Side.Credit, 2_000_000, emp, SettleJournalLineId: pay), new(h.Acc["ADV"], Side.Credit, 600_000, emp)],
            SourceSystem: AdvanceService.Source, SourceId: $"{a.Id}:r1"));
        s.Db.AdvanceSettlements.Add(new AdvanceSettlement
        {
            Id = Guid.NewGuid(), CompanyId = h.CompanyId, AdvanceId = a.Id, RoundNo = 1, SettlementDate = D(3, 14), Spent = 2_600_000, Extra = 600_000, Handling = AdvanceHandling.ExtraLater,
            IsFinal = true, VoucherId = old.Id, CreatedBy = h.Preparer.UserId, CreatedAt = h.Clock.UtcNow,
        });
        await s.Db.SaveChangesAsync();
        await PostAsync(h, s, old.Id);
        var row = (await adv.ListAsync(h.Auditor, D(3, 20))).Single();
        Assert.Equal((AdvanceStatus.PartiallySettled, -600_000m, 600_000m), (row.Status, row.Outstanding, row.Owed));
        Assert.Equal((600_000m, -600_000m), (await adv.AgingAsync(h.Auditor, D(3, 20))).Select(x => (x.Owed, x.Total)).Single());
        var extra = await adv.PayExtraAsync(h.Preparer, a.Id, h.Acc["CASH"], D(3, 21));
        Assert.Equal(600_000m, extra.CashVoucher!.Lines.Where(l => l.AccountId == h.Acc["ADV"] && l.Side == Side.Debit).Sum(l => l.Amount));
        Assert.DoesNotContain(extra.CashVoucher.Lines, l => l.AccountId == h.Acc["ADVX"]);
        await PostAsync(h, s, extra.CashVoucher.Id);
        row = (await adv.ListAsync(h.Auditor, D(3, 31))).Single();
        Assert.Equal((AdvanceStatus.Settled, 0m, 0m), (row.Status, row.Outstanding, row.Owed));
        Assert.Equal(0m, await LedgerAsync(h, s, emp, D(3, 31)));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADV"], emp, D(3, 31)));
    }

    [Fact]
    public async Task Settlement_SpendingExactlyTheAdvance_NeedsNoCash()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await PaidAsync(h, s, adv, emp, 10_000_000, D(3, 11), D(3, 20));
        var set = await adv.SettleAsync(h.Preparer, a.Id, D(3, 16), [new(h.Acc["EXP"], 10_000_000, "Vé máy bay")], null);   // không hoàn, không chi thêm: không cần quỹ
        Assert.Null(set.CashVoucher);
        await PostRoundAsync(h, s, set);
        Assert.Equal((AdvanceStatus.Settled, 0m), (await adv.ListAsync(h.Auditor, D(3, 16))).Select(r => (r.Status, r.Outstanding)).Single());
        Assert.Equal(90_000_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["CASH"], D(3, 31)));
        Assert.Equal(0m, await LedgerAsync(h, s, emp, D(3, 31)));
    }

    [Fact]
    public async Task PartialRounds_VatInvoice_ThenFullRefund_And04TTCarriesTheBalance()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        await s.Db.Companies.Where(c => c.Id == h.CompanyId).ExecuteUpdateAsync(x => x.SetProperty(c => c.TaxCode, "0312345678"));
        var a = await PaidAsync(h, s, adv, emp, 10_000_000, D(3, 10), D(3, 31));
        // Đợt 1, một phần: khách sạn có hóa đơn GTGT 10% (tiền trước thuế 2.000.000, thuế 200.000) và một vé xe không hóa đơn.
        var hotel = new AdvanceLineInput(h.Acc["EXP"], 2_000_000, "Khách sạn", "0000123", D(3, 12), SellerName: "Khách sạn Thử", SellerTaxCode: "0400999888", InvoiceSeries: "1C26TKS", VatRate: 10, VatAmount: 200_000);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 13), [hotel with { InvoiceSeries = null }], Final: false))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 13), [hotel with { SellerTaxCode = null }], Final: false))));
        var first = await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 13), [hotel, new(h.Acc["EXP"], 300_000, "Vé xe")], Final: false));
        Assert.Equal(200_000m, first.Voucher!.Lines.Where(l => l.AccountId == h.Acc["VATIN"]).Sum(l => l.Amount));
        await PostRoundAsync(h, s, first);
        var row = (await adv.ListAsync(h.Auditor, D(3, 13))).Single();
        Assert.Equal((AdvanceStatus.PartiallySettled, 7_500_000m, (decimal?)2_500_000m), (row.Status, row.Outstanding, row.SpentAmount));
        Assert.Equal(7_500_000m, await LedgerAsync(h, s, emp, D(3, 13)));

        // Hóa đơn đã ghi sổ lên bảng kê thuế đầu vào và khớp 3 chiều với HĐĐT.
        var vat = new VatService(s.Db, s.Audit, h.Clock);
        var listed = Assert.Single(await vat.LedgerListingAsync(h.Auditor, TaxDirection.Input, D(3, 1), D(3, 31)));
        Assert.Equal(("0400999888", "1C26TKS", "0000123", 2_000_000m, 200_000m, (Guid?)a.Id), (listed.CounterpartyTaxCode, listed.Series, listed.InvoiceNo, listed.AmountBeforeVat, listed.VatAmount, listed.AdvanceId));
        var before = await vat.ReconcileAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Contains(before.Differences, d => d.Type == TaxDiffType.MissingEInvoice && d.InvoiceId == listed.InvoiceId);
        await vat.ImportEInvoicesAsync(h.Approver, "ks.csv", "ks1", [new(TaxDirection.Input, "0400999888", "Khách sạn Thử", "1C26TKS", "0000123", D(3, 12), 2_000_000, 200_000, 2_200_000,
            EInvoiceStatus.Original, [new EInvoiceRateInput(10, 2_000_000, 200_000)], BuyerTaxCode: "0312345678")]);
        var after = await vat.ReconcileAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.DoesNotContain(after.Differences, d => d.Key.Contains("0000123") || d.InvoiceId == listed.InvoiceId);
        Assert.Equal(1, after.Matched);
        var tax = (await s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 31))).Items.Single(i => i.Code == "TAX");
        Assert.DoesNotContain(tax.Lines, l => l.Status == ReconcileStatus.Difference);

        // Đợt 2: chuyến công tác dừng, nhân viên nộp lại toàn bộ phần còn lại bằng tiền mặt, không có dòng chi phí.
        var back = await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 20), [], h.Acc["CASH"], Refund: 7_500_000));
        Assert.Null(back.Voucher);
        Assert.Equal((VoucherTypes.CashReceipt, 7_500_000m), (back.CashVoucher!.VoucherType, back.CashVoucher.Lines.Where(l => l.AccountId == h.Acc["CASH"]).Sum(l => l.Amount)));
        await PostRoundAsync(h, s, back);
        row = (await adv.ListAsync(h.Auditor, D(3, 20))).Single();
        Assert.Equal((AdvanceStatus.Settled, 0m, 7_500_000m, 2, (decimal?)2_500_000m), (row.Status, row.Outstanding, row.Refunded, row.Rounds, row.SpentAmount));
        var view = await adv.GetAsync(h.Auditor, a.Id);
        Assert.Equal([(0m, 10_000_000m), (7_500_000m, 0m)], view.Rounds.Select(r => (r.CarriedIn, r.AdvancedNow)).ToList());   // mục I.1, I.2 của 04-TT từng đợt
        Assert.Equal((0m, 7_500_000m), (view.Rounds[1].Spent, view.Rounds[1].Refund));
        Assert.Equal([1, 1], view.Lines.Select(l => l.Round ?? 0).ToList());
        Assert.Equal(("0400999888", 200_000m, "VATIN"), (view.Lines[0].SellerTaxCode, view.Lines[0].VatAmount, view.Lines[0].VatAccountCode));
    }

    [Fact]
    public async Task FinalRound_KeepOnBalance_PayrollDeduction_AndSupplierPaidFromTheAdvance()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        // Hóa đơn mua chưa trả của nhà cung cấp: Nợ chi phí / Có phải trả 3.000.000.
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 5), D(3, 5), "Mua dịch vụ chưa trả", [new(h.Acc["EXP"], Side.Debit, 3_000_000), new(h.Acc["AP"], Side.Credit, 3_000_000, h.Partner["NCC01"])]));
        var apLine = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], h.Partner["NCC01"], D(3, 31))).Single().JournalLineId;
        var a = await PaidAsync(h, s, adv, emp, 5_000_000, D(3, 10), D(3, 31));

        // Nhân viên dùng tiền tạm ứng trả nợ nhà cung cấp; phần còn thừa giữ trên TK tạm ứng.
        var pay = new AdvanceLineInput(h.Acc["AP"], 3_000_000, "Trả tiền dịch vụ", Kind: AdvanceLineKind.SupplierPayment, PartnerId: h.Partner["NCC01"], SettleJournalLineId: apLine);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 12), [pay with { PartnerId = null }]))));
        var keep = await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 12), [pay], Handling: AdvanceHandling.Keep));
        Assert.False(keep.Round.IsFinal);
        await PostRoundAsync(h, s, keep);
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], h.Partner["NCC01"], D(3, 31)));      // công nợ nhà cung cấp đã tất toán
        Assert.Equal((AdvanceStatus.PartiallySettled, 2_000_000m), (await adv.ListAsync(h.Auditor, D(3, 12))).Select(r => (r.Status, r.Outstanding)).Single());

        // Đợt cuối: chi thêm 500.000, phần còn lại 1.500.000 trừ vào lương phải trả. Phải chọn khoản lương để trừ.
        var noWage = await Assert.ThrowsAsync<DomainException>(() => adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 25), [new(h.Acc["EXP"], 500_000, "Ăn uống")], Handling: AdvanceHandling.Payroll)));
        Assert.Equal(ErrorCodes.ValidationFailed, noWage.Code);
        Assert.Contains("chọn khoản lương phải trả", noWage.Message);
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 25), D(3, 25), "Lương tháng 3", [new(h.Acc["EXP"], Side.Debit, 6_000_000), new(h.Acc["SALPAY"], Side.Credit, 6_000_000, emp)]));
        var wage = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["SALPAY"], emp, D(3, 25))).Single().JournalLineId;
        var final = await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 25), [new(h.Acc["EXP"], 500_000, "Ăn uống")], Handling: AdvanceHandling.Payroll, PayrollJournalLineId: wage));
        Assert.Equal(1_500_000m, final.Round.Payroll);
        Assert.Equal(1_500_000m, final.Voucher!.Lines.Where(l => l.AccountId == h.Acc["SALPAY"] && l.Side == Side.Debit && l.PartnerId == emp).Sum(l => l.Amount));
        await PostRoundAsync(h, s, final);
        var row = (await adv.ListAsync(h.Auditor, D(3, 31))).Single();
        Assert.Equal((AdvanceStatus.Settled, 0m, 1_500_000m), (row.Status, row.Outstanding, row.Payroll));
        Assert.Equal(0m, await LedgerAsync(h, s, emp, D(3, 31)));
        Assert.Equal(-4_500_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["SALPAY"], D(3, 31), emp));    // lương 6tr còn phải trả 4,5tr
        Assert.Equal(4_500_000m, Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["SALPAY"], emp, D(3, 31))).Open);
    }

    /// <summary>Trừ lương chỉ trừ vào khoản lương phải trả của chính nhân viên, còn mở đủ số trừ; chọn sai thì báo lỗi rõ, không lập chứng từ.</summary>
    [Fact]
    public async Task PayrollDeduction_RefusesAWageItemOfSomeoneElse_OrTooSmall()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var other = (await s.Setup.CreatePartnerAsync(h.Admin, "NV02", "Trần Thị B", PartnerRoles.Employee)).Id;
        var a = await PaidAsync(h, s, adv, emp, 2_000_000, D(3, 10), D(3, 31));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 31), D(3, 31), "Lương tháng 3",
            [new(h.Acc["EXP"], Side.Debit, 9_000_000), new(h.Acc["SALPAY"], Side.Credit, 8_000_000, other), new(h.Acc["SALPAY"], Side.Credit, 1_000_000, emp)]));
        var theirs = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["SALPAY"], other, D(3, 31))).Single().JournalLineId;
        var small = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["SALPAY"], emp, D(3, 31))).Single().JournalLineId;
        AdvanceSettleInput With(Guid line) => new(D(3, 31), [new(h.Acc["EXP"], 500_000, "Vé xe")], Handling: AdvanceHandling.Payroll, PayrollJournalLineId: line);
        Assert.Contains("không phải khoản lương phải trả", (await Assert.ThrowsAsync<DomainException>(() => adv.SettleAsync(h.Preparer, a.Id, With(theirs)))).Message);
        Assert.Contains("chỉ còn", (await Assert.ThrowsAsync<DomainException>(() => adv.SettleAsync(h.Preparer, a.Id, With(small)))).Message);   // trừ 1,5tr, khoản chỉ còn 1tr
        Assert.Empty(await s.Db.AdvanceSettlements.Where(r => r.AdvanceId == a.Id).ToListAsync());
    }

    /// <summary>Trừ lương có chọn khoản lương phải trả: số còn chờ trả của khoản đó giảm đúng phần đã trừ, không trả thừa cho nhân viên.</summary>
    [Fact]
    public async Task PayrollDeduction_AgainstAChosenWageItem_ReducesWhatIsLeftToPay()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await PaidAsync(h, s, adv, emp, 2_000_000, D(3, 10), D(3, 31));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 31), D(3, 31), "Lương tháng 3", [new(h.Acc["EXP"], Side.Debit, 8_000_000), new(h.Acc["SALPAY"], Side.Credit, 8_000_000, emp)]));
        var wage = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["SALPAY"], emp, D(3, 31))).Single().JournalLineId;
        await PostRoundAsync(h, s, await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 31), [new(h.Acc["EXP"], 500_000, "Vé xe")], Handling: AdvanceHandling.Payroll, PayrollJournalLineId: wage)));
        var left = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["SALPAY"], emp, D(3, 31)));
        Assert.Equal((wage, 6_500_000m), (left.JournalLineId, left.Open));
        Assert.Equal((AdvanceStatus.Settled, 0m, 1_500_000m), (await adv.ListAsync(h.Auditor, D(3, 31))).Select(r => (r.Status, r.Outstanding, r.Payroll)).Single());
    }

    /// <summary>Không lập được chứng từ chi, lệnh chi ghi ngày trước ngày đề nghị: sổ theo dõi ở khoảng giữa sẽ lệch sổ cái.</summary>
    [Fact]
    public async Task Payment_BeforeTheRequestDate_IsRefused()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await adv.CreateAsync(h.Preparer, new(emp, "Công tác", 1_000_000, D(3, 10), D(3, 20)));
        await adv.DecideAsync(h.Approver, a.Id, true, null);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, h.Acc["CASH"], D(3, 9))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => adv.CreatePaymentOrderAsync(h.Preparer, a.Id, h.Acc["BANK"], D(3, 9))));
        await adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, h.Acc["CASH"], D(3, 10));
    }

    /// <summary>Chuyển SQLite ↔ PostgreSQL (hoặc cùng loại khi không có máy chủ thử) giữ nguyên đề nghị, đợt quyết toán, bảng kê và số còn giữ.</summary>
    [Fact]
    public async Task DatabaseMove_KeepsRequestsRoundsAndLines()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await PaidAsync(h, s, adv, emp, 5_000_000, D(3, 10), D(3, 31));
        await PostRoundAsync(h, s, await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 12),
            [new(h.Acc["EXP"], 1_000_000, "Khách sạn", "0000001", D(3, 11), SellerName: "Khách sạn", SellerTaxCode: "0400999888", InvoiceSeries: "1C26TKS", VatRate: 10, VatAmount: 100_000)], Handling: AdvanceHandling.Keep)));
        await PostRoundAsync(h, s, await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 20), [], h.Acc["CASH"], 1_000_000, Final: false)));
        var tables = new[] { "advance_requests", "advance_settlements", "advance_settlement_lines" };
        var before = (await DatabaseMove.FingerprintAsync(s.Db)).Where(t => tables.Contains(t.Table)).ToList();
        Assert.Equal([1L, 1L, 2L], before.Select(t => (long)t.Rows).Order());

        var file = Path.Combine(TestHost.Root, $"adv-move-{Guid.NewGuid():N}.db");
        using var pg = TestHost.PostgresServer is null || h.IsPostgres ? null : ScratchPostgresDatabase.Create();
        try
        {
            await using var target = new HakDbContext(pg is null ? HakDb.SqliteOptions(file) : HakDb.PostgresOptions(pg.ConnectionString));
            await using (var move = await DatabaseMove.StartAsync(s.Db, s.Audit, h.AdminId)) await move.CopyToAsync(target);
            Assert.Equal(before, (await DatabaseMove.FingerprintAsync(target)).Where(t => tables.Contains(t.Table)));
            Assert.Equal(2_900_000m, (await target.AdvanceSettlements.AsNoTracking().Where(r => r.AdvanceId == a.Id).ToListAsync()).Aggregate(5_000_000m, (left, r) => left - r.Spent - r.Refund));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); foreach (var f in new[] { file, file + "-wal", file + "-shm" }) if (File.Exists(f)) File.Delete(f); }
    }

    [Fact]
    public async Task AsOf_PastDates_MatchTheLedger_AndIgnoreLaterRequests()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        h.Clock.UtcNow = new DateTime(2026, 8, 20, 8, 0, 0, DateTimeKind.Utc);
        var a = await PaidAsync(h, s, adv, emp, 6_000_000, D(6, 25), D(7, 5));
        var part = await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(7, 3), [new(h.Acc["EXP"], 1_000_000, "Đợt 1")], Final: false));
        await PostRoundAsync(h, s, part);
        var last = await adv.SettleAsync(h.Preparer, a.Id, D(7, 10), [new(h.Acc["EXP"], 5_000_000, "Đợt 2")], null);
        await PostRoundAsync(h, s, last);
        var later = await adv.CreateAsync(h.Preparer, new(emp, "Đề nghị sau", 1_000_000, D(7, 15), D(7, 30)));
        // Đảo chứng từ quyết toán đợt 2 ở kỳ sau: báo cáo tại các ngày trước đó không đổi.
        await s.Engine.ReverseAsync(h.Approver, last.Voucher!.Id, D(8, 5), "Sai khoản mục");

        foreach (var (day, outstanding, status, overdue) in new[]
                 {
                     (D(6, 24), 0m, (AdvanceStatus?)null, 0), (D(6, 30), 6_000_000m, AdvanceStatus.Paid, 0), (D(7, 3), 5_000_000m, AdvanceStatus.PartiallySettled, 0),
                     (D(7, 8), 5_000_000m, AdvanceStatus.PartiallySettled, 3), (D(7, 10), 0m, AdvanceStatus.Settled, 0), (D(8, 5), 5_000_000m, AdvanceStatus.PartiallySettled, 31),
                 })
        {
            var rows = await adv.ListAsync(h.Auditor, day);
            if (day < D(7, 15)) Assert.DoesNotContain(rows, r => r.Id == later.Id);
            var row = rows.SingleOrDefault(r => r.Id == a.Id);
            Assert.Equal(status, row?.Status);
            Assert.Equal(outstanding, row?.Outstanding ?? 0);
            Assert.Equal(overdue, row?.OverdueDays ?? 0);
            Assert.Equal(await LedgerAsync(h, s, emp, day), (await adv.AgingAsync(h.Auditor, day)).Sum(x => x.Total));   // tổng còn nợ = sổ cái TK tạm ứng tại ngày đó
        }
        Assert.Contains(await adv.ListAsync(h.Auditor, D(7, 15)), r => r.Id == later.Id);
        // Chi tạm ứng bị đảo ở kỳ sau cũng không đổi số liệu tại ngày trước.
        var b = await PaidAsync(h, s, adv, emp, 2_000_000, D(7, 1), D(7, 2));
        await s.Engine.ReverseAsync(h.Approver, (await adv.GetAsync(h.Auditor, b.Id)).Row.PaymentVoucherId!.Value, D(7, 20), "Chi nhầm");
        Assert.Equal((AdvanceStatus.Paid, 2_000_000m), (await adv.ListAsync(h.Auditor, D(7, 19))).Where(r => r.Id == b.Id).Select(r => (r.Status, r.Outstanding)).Single());
        Assert.Equal((AdvanceStatus.Approved, 0m), (await adv.ListAsync(h.Auditor, D(7, 20))).Where(r => r.Id == b.Id).Select(r => (r.Status, r.Outstanding)).Single());
        foreach (var day in new[] { D(7, 1), D(7, 19), D(7, 20), D(8, 31) })
            Assert.Equal(await LedgerAsync(h, s, emp, day), (await adv.AgingAsync(h.Auditor, day)).Sum(x => x.Total));
    }

    [Fact]
    public async Task Overdue_CountsOnlyMoneyStillHeld_ApproverMustGiveAReason_AndRowVersionIsChecked()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        h.Clock.UtcNow = new DateTime(2026, 5, 20, 8, 0, 0, DateTimeKind.Utc);
        // Khoản cũ đã quyết toán xong (dù đã qua hạn) không được tính là quá hạn.
        var settled = await PaidAsync(h, s, adv, emp, 1_000_000, D(3, 1), D(3, 5));
        await PostRoundAsync(h, s, await adv.SettleAsync(h.Preparer, settled.Id, D(3, 10), [new(h.Acc["EXP"], 1_000_000, "Xong")], null));
        var clean = await adv.CreateAsync(h.Preparer, new(emp, "Lần 2", 500_000, D(4, 1), D(4, 10)));
        Assert.Empty((await adv.GetAsync(h.Auditor, clean.Id)).Holdings);
        Assert.Contains(await s.Db.AuditLogs.AsNoTracking().Where(l => l.Action == "advance.create" && l.EntityId == clean.Id.ToString()).Select(l => l.DataJson).ToListAsync(), p => p!.Contains("overdueBefore"));
        await adv.DecideAsync(h.Approver, clean.Id, true, null);                                                  // không có khoản quá hạn: không cần lý do

        // Khoản đang giữ tiền đã quá hạn: duyệt khoản mới phải ghi lý do, lý do vào ghi chú duyệt và nhật ký.
        var held = await PaidAsync(h, s, adv, emp, 3_000_000, D(4, 2), D(4, 12));
        var next = await adv.CreateAsync(h.Preparer, new(emp, "Lần 3", 700_000, D(4, 20), D(4, 30)));
        var holding = Assert.Single((await adv.GetAsync(h.Auditor, next.Id)).Holdings, x => x.Id == held.Id);
        Assert.Equal((3_000_000m, 8), (holding.Outstanding, holding.OverdueDays));
        Assert.Contains("TU2026-", (await Assert.ThrowsAsync<DomainException>(() => adv.DecideAsync(h.Approver, next.Id, true, null))).Message);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => adv.DecideAsync(h.Approver, next.Id, true, "Công tác gấp", next.RowVersion + 5)));
        var ok = await adv.DecideAsync(h.Approver, next.Id, true, "Công tác gấp, đã nhắc quyết toán", next.RowVersion);
        Assert.Equal("Công tác gấp, đã nhắc quyết toán", ok.OverdueOverride);
        Assert.Contains(await s.Db.AuditLogs.AsNoTracking().Where(l => l.Action == "advance.approve" && l.EntityId == next.Id.ToString()).Select(l => l.DataJson).ToListAsync(), p => System.Text.RegularExpressions.Regex.Unescape(p!).Contains("đã nhắc quyết toán"));
        Assert.Equal(1, (await adv.ListAsync(h.Auditor, D(5, 20))).Count(r => r.OverdueDays > 0));

        // Sửa khi còn chờ duyệt; người sửa thành người lập; sai phiên bản thì không ghi đè.
        var draft = await adv.CreateAsync(h.Approver, new(emp, "Nháp", 100_000, D(5, 1), D(5, 5)));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => adv.UpdateAsync(h.Preparer, draft.Id, new(emp, "Sửa", 200_000, D(5, 1), D(5, 6)), draft.RowVersion - 1)));
        var edited = await adv.UpdateAsync(h.Preparer, draft.Id, new(emp, "Sửa", 200_000, D(5, 1), D(5, 6), "Kho"), draft.RowVersion);
        Assert.Equal((200_000m, "Kho", h.PreparerId), (edited.Amount, edited.Department, edited.CreatedBy));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => adv.CancelAsync(h.Preparer, draft.Id, "x", draft.RowVersion - 1)));
        await adv.DecideAsync(h.Approver, draft.Id, true, "Đồng ý", edited.RowVersion);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => adv.UpdateAsync(h.Preparer, draft.Id, new(emp, "Sửa nữa", 1, D(5, 1), D(5, 6)))));

        var home = new HomeService(s.Db, s.PaymentAcceptances, new SalesReportService(s.Db, s.Settlement), new PayrollPaymentService(s.Db, s.Settlement, s.PaymentOrders, s.Audit),
            new ReorderService(s.Db), new Hak.Application.Loans.LoanScheduleService(s.Db, s.Audit, h.Clock), h.Clock, advances: adv);
        var item = (await home.WorkQueueAsync(h.Approver)).Single(q => q.Screen == "advances");
        Assert.Contains("quá hạn quyết toán", item.Hint);
        Assert.Contains("đã duyệt chờ chi", item.Hint);
    }

    [Fact]
    public async Task Rejection_NeedsReason_And_CancelBeforePayment()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await adv.CreateAsync(h.Preparer, new(emp, "Thử", 1_000_000, D(3, 10), D(3, 12)));
        var own = await adv.CreateAsync(h.Approver, new(emp, "Tự lập", 1_000_000, D(3, 10), D(3, 12)));
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => adv.DecideAsync(h.Approver, own.Id, true, null)));   // người lập không tự duyệt
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => adv.DecideAsync(h.Approver, a.Id, false, " ")));
        await adv.DecideAsync(h.Approver, a.Id, false, "Chưa cần");
        Assert.Equal(AdvanceStatus.Rejected, (await adv.ListAsync(h.Auditor, D(3, 10))).Single(r => r.Id == a.Id).Status);
        var b = await adv.CreateAsync(h.Preparer, new(emp, "Thử 2", 1_000_000, D(3, 10), D(3, 12)));
        await adv.CancelAsync(h.Preparer, b.Id, "Nhập nhầm");
        Assert.Contains(await adv.ListAsync(h.Auditor, D(3, 10)), r => r.Id == b.Id && r.Status == AdvanceStatus.Cancelled);
        var page = await adv.PageAsync(h.Auditor, new AdvanceQuery(Status: "Rejected,Cancelled", Take: 1));
        Assert.Equal((2, 1, true), (page.Total, page.Items.Count, page.HasMore));
        Assert.Equal(3, page.Counts["all"]);
        Assert.Single((await adv.PageAsync(h.Auditor, new AdvanceQuery(Text: "Thử 2"))).Items);
    }

    [Fact]
    public async Task PaymentByPaymentOrder_GoesThroughTheBankFlow()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await adv.CreateAsync(h.Preparer, new(emp, "Công tác", 3_000_000, D(3, 10), D(3, 20)));
        await adv.DecideAsync(h.Approver, a.Id, true, null);
        var po = await adv.CreatePaymentOrderAsync(h.Preparer, a.Id, h.Acc["BANK"], D(3, 10));
        Assert.Equal((AdvanceService.PaymentEvent, 3_000_000m, emp), (po.BusinessEvent, po.Amount, po.PartnerId));
        var row = (await adv.ListAsync(h.Auditor, D(3, 10))).Single();
        Assert.Equal((AdvanceStatus.Approved, true, po.Number), (row.Status, row.PaymentPending, row.PaymentOrderNumber));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, h.Acc["CASH"], D(3, 10))));
        await s.PaymentOrders.ApproveAsync(h.Approver, po.Id);
        await s.PaymentOrders.MarkSentAsync(h.Preparer, po.Id);
        var (_, voucher) = await s.PaymentOrders.MarkExecutedAsync(h.Preparer, po.Id, D(3, 11), "FT2607000001");
        await PostAsync(h, s, voucher.Id);
        row = (await adv.ListAsync(h.Auditor, D(3, 11))).Single();
        Assert.Equal((AdvanceStatus.Paid, false, 3_000_000m), (row.Status, row.PaymentPending, row.Outstanding));
        Assert.Equal(3_000_000m, await LedgerAsync(h, s, emp, D(3, 11)));
        await PostRoundAsync(h, s, await adv.SettleAsync(h.Preparer, a.Id, D(3, 15), [new(h.Acc["EXP"], 3_000_000, "Vé")], null));
        Assert.Equal(AdvanceStatus.Settled, (await adv.ListAsync(h.Auditor, D(3, 15))).Single().Status);
    }

    [Fact]
    public async Task Reconciliation_AdvancesItem_IsCleanForAdvances_AndFlagsAManualEntryByItsAmount()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await PaidAsync(h, s, adv, emp, 4_000_000, D(3, 10), D(3, 20));
        await PostRoundAsync(h, s, await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 12), [new(h.Acc["EXP"], 1_000_000, "Một phần")], Final: false)));
        var item = (await s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 31))).Items.Single(i => i.Code == "ADVANCES");
        Assert.Equal((ReconcileStatus.Matched, 0), (item.Status, item.Lines.Count));

        // Bút toán ghi tay thẳng vào TK tạm ứng, không qua hồ sơ tạm ứng: một dòng lệch đúng số tiền, mở thẳng chứng từ.
        var manual = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 15), D(3, 15), "Ứng tiền ghi tay", [new(h.Acc["ADV"], Side.Debit, 750_000, emp), new(h.Acc["CASH"], Side.Credit, 750_000)]));
        item = (await s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 31))).Items.Single(i => i.Code == "ADVANCES");
        var line = Assert.Single(item.Lines);
        Assert.Equal((ReconcileStatus.Difference, (decimal?)-750_000m, (Guid?)manual.Id), (line.Status, line.Difference, line.Target.OpenId));
        Assert.Equal((750_000m, 1), (item.Amount, item.WrongCount));
        // Số dư tuổi nợ + dòng ghi tay = sổ cái.
        Assert.Equal(await LedgerAsync(h, s, emp, D(3, 31)), (await adv.AgingAsync(h.Auditor, D(3, 31))).Sum(x => x.Total) + 750_000m);
    }

    [Fact]
    public async Task ReversedVouchers_CanBeRecreated_ForAdvancePaymentSettlementAndCashCount()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await adv.CreateAsync(h.Preparer, new(emp, "Công tác", 2_000_000, D(3, 10), D(3, 20)));
        await adv.DecideAsync(h.Approver, a.Id, true, null);
        var pay = await adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, h.Acc["CASH"], D(3, 11));
        await PostAsync(h, s, pay.Id);
        await s.Engine.ReverseAsync(h.Approver, pay.Id, D(3, 11), "Chi nhầm quỹ");
        pay = await adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, h.Acc["CASH"], D(3, 12));
        await PostAsync(h, s, pay.Id);

        AdvanceLineInput[] lines = [new(h.Acc["EXP"], 2_000_000, "Vé xe")];
        var set = await adv.SettleAsync(h.Preparer, a.Id, D(3, 16), lines, null);
        await PostRoundAsync(h, s, set);
        await s.Engine.ReverseAsync(h.Approver, set.Voucher!.Id, D(3, 16), "Sai khoản mục");
        set = await adv.SettleAsync(h.Preparer, a.Id, D(3, 17), lines, null);
        Assert.Equal(2, set.Round.RoundNo);
        await PostRoundAsync(h, s, set);
        Assert.Equal(AdvanceStatus.Settled, (await adv.ListAsync(h.Auditor, D(3, 31))).Single().Status);
        Assert.Equal(0m, await LedgerAsync(h, s, emp, D(3, 31)));
        Assert.Equal(98_000_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["CASH"], D(3, 31)));
        var view = await adv.GetAsync(h.Auditor, a.Id);
        Assert.Equal([false, true], view.Rounds.Select(r => r.Live).ToList());
        Assert.Single(view.Lines);                                                                                  // bảng kê của đợt đã đảo không hiện

        h.Acc["SHORT"] = (await s.Setup.CreateAccountAsync(h.Admin, "SHORT", "Tài sản thiếu chờ xử lý (thử)")).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, CashCountService.ShortageRole, "SHORT");
        var counts = new CashCountService(s.Db, s.Engine, s.Ledger, s.Audit, h.Clock);
        var c = await counts.CreateAsync(h.Preparer, new(h.Acc["CASH"], D(3, 31), [new(500_000, 195)]));   // 97,5 triệu, thiếu 500.000
        await counts.ConfirmAsync(h.Approver, c.Id);
        var adj = await counts.CreateAdjustmentVoucherAsync(h.Preparer, c.Id, D(3, 31));
        await PostAsync(h, s, adj.Id);
        await s.Engine.ReverseAsync(h.Approver, adj.Id, D(3, 31), "Lập lại");
        await PostAsync(h, s, (await counts.CreateAdjustmentVoucherAsync(h.Preparer, c.Id, D(3, 31))).Id);
        Assert.Equal(500_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["SHORT"], D(3, 31)));
    }

    [Fact]
    public async Task LegacySingleSettlement_BecomesRoundOne_AfterUpgrade()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        // Dữ liệu theo cách làm cũ: một chứng từ quyết toán GJ (chi phí + tiền hoàn lại / Có TK tạm ứng), bảng kê ghi ở khoản, chưa có bảng đợt.
        var a = await PaidAsync(h, s, adv, emp, 2_000_000, D(3, 10), D(3, 20));
        var payLine = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADV"], emp, D(3, 31))).Single().JournalLineId;
        var old = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 15), D(3, 15), "Quyết toán cũ",
            [new(h.Acc["EXP"], Side.Debit, 1_500_000), new(h.Acc["CASH"], Side.Debit, 500_000), new(h.Acc["ADV"], Side.Credit, 2_000_000, emp, SettleJournalLineId: payLine)],
            SourceSystem: AdvanceService.Source, SourceId: $"{a.Id}:settle"));
        var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(s.Db);
        await migrator.MigrateAsync(s.Db.Database.GetMigrations().Single(m => m.EndsWith("_Phase54Consignment", StringComparison.Ordinal)));
        string Money(decimal v) => h.IsPostgres ? v.ToString(System.Globalization.CultureInfo.InvariantCulture) : MoneyMath.ToStorage(v).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string Date(DateOnly d) => h.IsPostgres ? $"DATE '{d:yyyy-MM-dd}'" : $"'{d:yyyy-MM-dd}'";
        await s.Db.Database.ExecuteSqlRawAsync($"UPDATE advance_requests SET settlement_voucher_id = {h.SqlGuidLiteral(old.Id)}, spent_amount = {Money(1_500_000)} WHERE id = {h.SqlGuidLiteral(a.Id)}");
        await s.Db.Database.ExecuteSqlRawAsync($"INSERT INTO advance_settlement_lines (id, advance_id, line_no, expense_account_id, amount, description, document_no, document_date) VALUES ({h.SqlGuidLiteral(Guid.NewGuid())}, {h.SqlGuidLiteral(a.Id)}, 1, {h.SqlGuidLiteral(h.Acc["EXP"])}, {Money(1_500_000)}, 'Vé tàu', 'V1', {Date(D(3, 14))})");
        HakDb.Migrate(s.Db);
        s.Db.ChangeTracker.Clear();
        var round = await s.Db.AdvanceSettlements.AsNoTracking().SingleAsync(r => r.AdvanceId == a.Id);
        Assert.Equal((a.Id, 1, (Guid?)old.Id, 1_500_000m, 500_000m, AdvanceHandling.RefundNow, D(3, 15)), (round.Id, round.RoundNo, round.VoucherId, round.Spent, round.Refund, round.Handling, round.SettlementDate));
        var line = await s.Db.AdvanceSettlementLines.AsNoTracking().SingleAsync(l => l.AdvanceId == a.Id);
        Assert.Equal(((Guid?)a.Id, AdvanceLineKind.Expense), (line.SettlementId, line.Kind));
        using var fresh = h.NewScope();
        var row = (await fresh.Advances.ListAsync(h.Auditor, D(3, 31))).Single();
        Assert.Equal((AdvanceStatus.Settled, 0m, (decimal?)1_500_000m, 1L), (row.Status, row.Outstanding, row.SpentAmount, row.RowVersion));
        Assert.Single((await fresh.Advances.GetAsync(h.Auditor, a.Id)).Lines);
    }

    [Fact]
    public async Task CashCount_BackdatedPostingAfterConfirm_DoesNotChangeTheFrozenCount()
    {
        var (h, s, _, _) = await SetupAsync();
        using var _h = h; using var __ = s;
        h.Acc["SHORT"] = (await s.Setup.CreateAccountAsync(h.Admin, "SHORT", "Tài sản thiếu chờ xử lý (thử)")).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, CashCountService.ShortageRole, "SHORT");
        var counts = new CashCountService(s.Db, s.Engine, s.Ledger, s.Audit, h.Clock);
        var c = await counts.CreateAsync(h.Preparer, new(h.Acc["CASH"], D(3, 31), [new(500_000, 199)]));
        await counts.ConfirmAsync(h.Approver, c.Id);
        // Sau khi xác nhận mới ghi một phiếu chi lùi ngày trước ngày kiểm kê: biên bản giữ nguyên số đã chốt, bút toán xử lý theo số đã chốt.
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 20), D(3, 20), "Chi bổ sung", [new(h.Acc["EXP"], Side.Debit, 300_000), new(h.Acc["CASH"], Side.Credit, 300_000)]));
        var row = (await counts.GetAsync(h.Auditor, c.Id)).Row;
        Assert.Equal((100_000_000m, -500_000m), (row.BookBalance, row.Difference));
        await PostAsync(h, s, (await counts.CreateAdjustmentVoucherAsync(h.Preparer, c.Id, D(3, 31))).Id);
        Assert.Equal(500_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["SHORT"], D(3, 31)));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => counts.CreateAdjustmentVoucherAsync(h.Preparer, c.Id, D(3, 31))));
    }

    [Fact]
    public async Task CashCount_Confirm_FreezesBookBalance_And_AdjustsShortageAndSurplus()
    {
        var (h, s, _, _) = await SetupAsync();
        using var _h = h; using var __ = s;
        h.Acc["SHORT"] = (await s.Setup.CreateAccountAsync(h.Admin, "SHORT", "Tài sản thiếu chờ xử lý (thử)")).Id;
        h.Acc["OVER"] = (await s.Setup.CreateAccountAsync(h.Admin, "OVER", "Tài sản thừa chờ xử lý (thử)")).Id;
        var counts = new CashCountService(s.Db, s.Engine, s.Ledger, s.Audit, h.Clock);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => counts.CreateAsync(h.Preparer, new(h.Acc["BANK"], D(3, 31), [new(500_000, 1)]))));   // không phải quỹ tiền mặt
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => counts.CreateAsync(h.Preparer, new(h.Acc["CASH"], D(3, 31), [new(500_000, 1), new(500_000, 2)]))));

        // Sổ quỹ 100 triệu; đếm được 99.5 triệu → thiếu 500.000.
        var c = await counts.CreateAsync(h.Preparer, new(h.Acc["CASH"], D(3, 31), [new(500_000, 198), new(200_000, 2), new(100_000, 1)], "Kiểm kê cuối tháng", "Thủ quỹ, KTT"));
        Assert.Equal(99_500_000m, c.CountedTotal);
        var own = await counts.CreateAsync(h.Approver, new(h.Acc["CASH"], D(3, 31), [new(500_000, 1)]));
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => counts.ConfirmAsync(h.Approver, own.Id)));
        await counts.CancelAsync(h.Approver, own.Id, "Thử");
        await counts.ConfirmAsync(h.Approver, c.Id);
        var row = (await counts.ListAsync(h.Auditor, null, null)).Single(r => r.Id == c.Id);
        Assert.Equal((CashCountStatus.Confirmed, 100_000_000m, -500_000m), (row.Status, row.BookBalance, row.Difference));
        Assert.Equal(ErrorCodes.RuleRoleUnmapped, await CodeOf(() => counts.CreateAdjustmentVoucherAsync(h.Preparer, c.Id, D(3, 31))));

        await s.Rules.SetRoleMappingAsync(h.Admin, CashCountService.ShortageRole, "SHORT");
        await s.Rules.SetRoleMappingAsync(h.Admin, CashCountService.SurplusRole, "OVER");
        var v = await counts.CreateAdjustmentVoucherAsync(h.Preparer, c.Id, D(3, 31));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => counts.CreateAdjustmentVoucherAsync(h.Preparer, c.Id, D(3, 31))));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => counts.CancelAsync(h.Preparer, c.Id, "x")));
        await PostAsync(h, s, v.Id);
        Assert.Equal(99_500_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["CASH"], D(3, 31)));
        Assert.Equal(500_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["SHORT"], D(3, 31)));
        var view = await counts.GetAsync(h.Auditor, c.Id);
        Assert.Equal(3, view.Lines.Count);
        Assert.Equal("Kế toán trưởng", view.ConfirmedByName);

        // Đếm lại sau khi đã khớp sổ (99,5 triệu): khớp thì không có chênh lệch để xử lý.
        var c2 = await counts.CreateAsync(h.Preparer, new(h.Acc["CASH"], D(4, 1), [new(500_000, 199)]));
        await counts.ConfirmAsync(h.Approver, c2.Id);
        Assert.Equal(0m, (await counts.GetAsync(h.Auditor, c2.Id)).Row.Difference);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => counts.CreateAdjustmentVoucherAsync(h.Preparer, c2.Id, D(4, 1))));
        await counts.CancelAsync(h.Preparer, c2.Id, "Đếm nhầm");
        Assert.Equal(CashCountStatus.Cancelled, (await counts.GetAsync(h.Auditor, c2.Id)).Row.Status);
    }
}
