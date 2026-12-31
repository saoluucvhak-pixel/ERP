using Hak.Application.Accounting;
using Hak.Application.Reports;
using Hak.Application.Tax;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Đợt 3: trần chi phí lãi vay được trừ của năm đã khai có giao dịch liên kết. Tỷ lệ trần, số năm chuyển do người dùng khai; phần vượt trần gợi ý vào B4, năm sau còn dư địa thì gợi ý chuyển vào B11.</summary>
public sealed partial class TaxDossierTests
{
    [Fact]
    public async Task InterestCap_EbitdaSheet_SuggestsExcessInB4_AndCarriesItForward()
    {
        using var k = await SetupAsync();
        var (h, s) = (k.H, k.S);
        foreach (var (code, name) in new[] { ("LOANX", "Vay bên liên kết"), ("INTX", "Chi phí lãi vay"), ("INTACC", "Lãi vay phải trả") })
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, name + " (thử)")).Id;
        h.Partner["ME"] = (await s.Setup.CreatePartnerAsync(h.Admin, "ME", "Công ty mẹ (thử)", PartnerRoles.Other)).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, CitService.InterestExpenseRole, "INTX");
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Doanh thu", [new(h.Acc["BANK"], Side.Debit, 100_000_000), new(h.Acc["REV"], Side.Credit, 100_000_000)]));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(4, 1), D(4, 1), "Chi phí", [new(h.Acc["EXP"], Side.Debit, 40_000_000), new(h.Acc["BANK"], Side.Credit, 40_000_000)]));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(6, 30), D(6, 30), "Lãi vay ngoài khế ước", [new(h.Acc["INTX"], Side.Debit, 30_000_000), new(h.Acc["BANK"], Side.Credit, 30_000_000)]));
        await s.Reports.SaveDraftAsync(h.Preparer, new ReportDefinitionInput("B02-DN", "KQKD thử", "T", null, [new("30", "Lợi nhuận thuần từ hoạt động kinh doanh", "PS_C(REV) - PS_D(EXP) - PS_D(INTX)"), new("50", "Lợi nhuận trước thuế", "LINE(30)")]));

        // Vay công ty mẹ từ 01/12, trích lãi tháng 12: 2 tỷ × 12% × 31/365 = 20.383.562.
        var loan = await s.Loans.CreateAsync(h.Preparer, new("KU-ME", "Vay công ty mẹ", h.Partner["ME"], h.Acc["LOANX"], h.Acc["INTX"], h.Acc["INTACC"], 2_000_000_000, D(12, 1), new(2027, 11, 30), 12m));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        var draw = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(12, 1), D(12, 1), "Giải ngân", [new(h.Acc["BANK"], Side.Debit, 2_000_000_000), new(h.Acc["LOANX"], Side.Credit, 2_000_000_000, h.Partner["ME"])]));
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == draw.Id && l.AccountId == h.Acc["LOANX"] select l.Id).SingleAsync();
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [line]);
        await s.Loans.AccrueAsync(h.Preparer, await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.StartDate == D(12, 1)).Select(p => p.Id).SingleAsync());

        var sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        Assert.False(sheet.Applies);                                                               // chưa khai năm có giao dịch liên kết
        Assert.DoesNotContain((await k.Cit.SuggestAdjustmentsAsync(k.Maker, 2026)).Items, i => i.Source == "InterestCap");
        await k.Cit.AddRelatedPartyYearAsync(k.Maker, new(2026, true, "Vay công ty mẹ"));
        await k.Cit.AddRelatedPartyYearAsync(k.Maker, new(2027, true, "Vay công ty mẹ"));
        sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        Assert.True(sheet.Applies);
        Assert.Null(sheet.Cap);                                                                    // chưa khai trần: không tự đặt số
        Assert.Contains(sheet.Notes, n => n.Contains("Chưa khai tỷ lệ trần"));

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Cit.AddInterestCapRuleAsync(k.Clerk, new(D(1, 1), 30, 5, "Căn cứ thử"))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Cit.AddInterestCapRuleAsync(k.Maker, new(D(1, 1), 0, 5, "Căn cứ thử"))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Cit.AddInterestCapRuleAsync(k.Maker, new(D(1, 1), 30, -1, "Căn cứ thử"))));
        await k.Cit.AddInterestCapRuleAsync(k.Maker, new(new DateOnly(2020, 1, 1), 30, 5, "Căn cứ thử"));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => k.Cit.AddInterestCapRuleAsync(k.Maker, new(new DateOnly(2020, 1, 1), 25, 5, "Khác"))));

        // EBITDA = 9.616.438 + 50.383.562 = 60.000.000; trần 30% = 18.000.000; vượt trần 32.383.562.
        sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        Assert.Equal((9_616_438m, 50_383_562m, 60_000_000m, 18_000_000m, 32_383_562m, 0m), (sheet.OperatingProfit, sheet.NetInterest, sheet.Ebitda, sheet.Cap, sheet.Excess, sheet.Room));
        var found = (await k.Cit.SuggestAdjustmentsAsync(k.Maker, 2026)).Items.Single(i => i.Source == "InterestCap");
        Assert.Equal(("B4", 32_383_562m, false), (found.Indicator, found.Amount, found.AlreadyAdded));
        await k.Cit.AddAdjustmentAsync(k.Maker, new(2026, found.Indicator, found.Amount, found.Description, found.Basis, found.Evidence, found.VoucherId));
        Assert.True((await k.Cit.SuggestAdjustmentsAsync(k.Maker, 2026)).Items.Single(i => i.Source == "InterestCap").AlreadyAdded);
        Assert.Equal(32_383_562m, (await k.Cit.WorksheetAsync(k.Maker, 2026)).ByIndicator["B4"]);

        // Năm 2027 lãi vay dưới trần: còn dư địa 15 triệu (EBITDA nhập tay 50 triệu), gợi ý chuyển phần vượt trần năm 2026, hạn đến hết 2031.
        var next = await k.Cit.InterestCapAsync(k.Maker, 2027, 50_000_000);
        var carry = Assert.Single(next.Carried);
        Assert.Equal((2026, 32_383_562m, 32_383_562m, 2031, 15_000_000m), (carry.FromYear, carry.Excess, carry.Remaining, carry.LastYear, carry.SuggestedUse));
        await k.Cit.AddAdjustmentAsync(k.Maker, new(2027, "B11", 15_000_000, "Chuyển lãi vay vượt trần", "Căn cứ thử", "Theo gợi ý: chuyển lãi vay vượt trần năm 2026 sang năm 2027, chứng từ X"));
        carry = Assert.Single((await k.Cit.InterestCapAsync(k.Maker, 2027, 50_000_000)).Carried);
        Assert.Equal((15_000_000m, 17_383_562m, 0m), (carry.UsedThisYear, carry.Remaining, carry.SuggestedUse));
        await k.Cit.AddRelatedPartyYearAsync(k.Maker, new(2032, true, "Vay công ty mẹ"));
        carry = Assert.Single((await k.Cit.InterestCapAsync(k.Maker, 2032, 500_000_000)).Carried);
        Assert.Equal(0m, carry.SuggestedUse);                                                       // quá hạn chuyển
    }
}
