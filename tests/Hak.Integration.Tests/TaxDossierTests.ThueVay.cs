using Hak.Application.Accounting;
using Hak.Application.Reports;
using Hak.Application.Tax;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Sửa lỗi 31/12/2026 nhóm thuế, vay: trần lãi vay áp cho doanh nghiệp có giao dịch liên kết theo lời khai từng năm, trên toàn bộ lãi vay (kể cả vay ngân hàng);
/// EBITDA lấy lợi nhuận thuần từ hoạt động kinh doanh (mã 30), không gồm thu nhập khác, chi phí khác; phần vượt trần năm trước chuyển vào B11, khoản cũ đã nhận vào B12 vẫn tính là đã chuyển.
/// </summary>
public sealed partial class TaxDossierTests
{
    /// <summary>
    /// Doanh thu 100 triệu, lãi tiền gửi 2 triệu, chi phí 40 triệu, lãi vay ngoài khế ước 30 triệu, thu nhập khác 50 triệu, chi phí khác 5 triệu; vay ngân hàng (không phải bên liên kết) 2 tỷ từ 01/12,
    /// trích lãi tháng 12: 2 tỷ × 12% × 31/365 = 20.383.562. Mã 30 = 100 + 2 − 40 − 50.383.562 = 11.616.438; mã 50 = mã 30 + 45 triệu.
    /// </summary>
    private static async Task<Kit> InterestSetupAsync(decimal capPercent = 30)
    {
        var k = await SetupAsync();
        var (h, s) = (k.H, k.S);
        foreach (var (code, name) in new[] { ("LOANB", "Vay ngân hàng"), ("INTX", "Chi phí lãi vay"), ("INTACC", "Lãi vay phải trả"), ("INTINC", "Lãi tiền gửi"), ("OTHI", "Thu nhập khác"), ("OTHE", "Chi phí khác") })
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, name + " (thử)")).Id;
        h.Partner["NH"] = (await s.Setup.CreatePartnerAsync(h.Admin, "NH", "Ngân hàng thương mại (thử)", PartnerRoles.Other)).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, CitService.InterestExpenseRole, "INTX");
        await s.Rules.SetRoleMappingAsync(h.Admin, CitService.InterestIncomeRole, "INTINC");
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Doanh thu", [new(h.Acc["BANK"], Side.Debit, 100_000_000), new(h.Acc["REV"], Side.Credit, 100_000_000)]));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 31), D(3, 31), "Lãi tiền gửi", [new(h.Acc["BANK"], Side.Debit, 2_000_000), new(h.Acc["INTINC"], Side.Credit, 2_000_000)]));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(4, 1), D(4, 1), "Chi phí", [new(h.Acc["EXP"], Side.Debit, 40_000_000), new(h.Acc["BANK"], Side.Credit, 40_000_000)]));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(6, 30), D(6, 30), "Lãi vay ngoài khế ước", [new(h.Acc["INTX"], Side.Debit, 30_000_000), new(h.Acc["BANK"], Side.Credit, 30_000_000)]));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(7, 1), D(7, 1), "Thanh lý tài sản", [new(h.Acc["BANK"], Side.Debit, 50_000_000), new(h.Acc["OTHI"], Side.Credit, 50_000_000)]));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(7, 2), D(7, 2), "Tiền phạt hợp đồng", [new(h.Acc["OTHE"], Side.Debit, 5_000_000), new(h.Acc["BANK"], Side.Credit, 5_000_000)]));
        await s.Reports.SaveDraftAsync(h.Preparer, new ReportDefinitionInput("B02-DN", "KQKD thử", "T", null,
        [
            new("30", "Lợi nhuận thuần từ hoạt động kinh doanh", "PS_C(REV) + PS_C(INTINC) - PS_D(EXP) - PS_D(INTX)"),
            new("40", "Lợi nhuận khác", "PS_C(OTHI) - PS_D(OTHE)"),
            new("50", "Tổng lợi nhuận kế toán trước thuế", "LINE(30) + LINE(40)"),
        ]));
        var loan = await s.Loans.CreateAsync(h.Preparer, new("KU-NH", "Vay ngân hàng", h.Partner["NH"], h.Acc["LOANB"], h.Acc["INTX"], h.Acc["INTACC"], 2_000_000_000, D(12, 1), new(2027, 11, 30), 12m));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        var draw = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(12, 1), D(12, 1), "Giải ngân", [new(h.Acc["BANK"], Side.Debit, 2_000_000_000), new(h.Acc["LOANB"], Side.Credit, 2_000_000_000, h.Partner["NH"])]));
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == draw.Id && l.AccountId == h.Acc["LOANB"] select l.Id).SingleAsync();
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [line]);
        await s.Loans.AccrueAsync(h.Preparer, await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.StartDate == D(12, 1)).Select(p => p.Id).SingleAsync());
        await k.Cit.AddInterestCapRuleAsync(k.Maker, new(new DateOnly(2020, 1, 1), capPercent, 5, "Căn cứ thử"));
        return k;
    }

    /// <summary>Q1: công ty có giao dịch liên kết (mua bán nội bộ) nhưng chỉ vay ngân hàng vẫn bị áp trần trên toàn bộ lãi vay thuần. Lời khai theo năm, chỉ thêm, hủy một lần.</summary>
    [Fact]
    public async Task InterestCap_AppliesToAllInterest_WhenTheYearIsDeclaredRelatedParty_EvenWithOnlyBankLoans()
    {
        using var k = await InterestSetupAsync();
        var sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        Assert.False(sheet.Applies);                                                                // chưa khai: không tự coi là có hay không
        Assert.Null(sheet.RelatedParty);
        Assert.Null(sheet.Excess);
        Assert.Contains(sheet.Notes, n => n.Contains("Chưa khai năm 2026 công ty có giao dịch liên kết"));
        Assert.DoesNotContain((await k.Cit.SuggestAdjustmentsAsync(k.Maker, 2026)).Items, i => i.Source == "InterestCap");

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Cit.AddRelatedPartyYearAsync(k.Clerk, new(2026, true, "Mua bán nội bộ"))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Cit.AddRelatedPartyYearAsync(k.Maker, new(2026, true, " "))));
        var id = await k.Cit.AddRelatedPartyYearAsync(k.Maker, new(2026, true, "Mua bán dăm gỗ với công ty mẹ và chi nhánh trong nhóm"));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => k.Cit.AddRelatedPartyYearAsync(k.Maker, new(2026, false, "Khai lại"))));

        // Lãi vay thuần = 50.383.562 − 2.000.000 = 48.383.562; EBITDA = 11.616.438 + 48.383.562 = 60.000.000; trần 30% = 18.000.000; vượt trần 30.383.562.
        sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        Assert.True(sheet.Applies);
        Assert.Equal((true, 50_383_562m, 2_000_000m, 48_383_562m, 60_000_000m, 18_000_000m, 30_383_562m), (sheet.RelatedParty!.Value, sheet.InterestExpense, sheet.InterestIncome, sheet.NetInterest, sheet.Ebitda!.Value, sheet.Cap!.Value, sheet.Excess!.Value));
        var found = (await k.Cit.SuggestAdjustmentsAsync(k.Maker, 2026)).Items.Single(i => i.Source == "InterestCap");
        Assert.Equal(("B4", 30_383_562m), (found.Indicator, found.Amount));

        // Đổi lời khai: hủy kèm lý do rồi khai lại; dòng cũ còn trong sổ, có nhật ký.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Cit.VoidRelatedPartyYearAsync(k.Maker, id, "")));
        await k.Cit.VoidRelatedPartyYearAsync(k.Maker, id, "Khai nhầm");
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => k.Cit.VoidRelatedPartyYearAsync(k.Maker, id, "Lần nữa")));
        await k.Cit.AddRelatedPartyYearAsync(k.Maker, new(2026, false, "Không có giao dịch với bên liên kết"));
        sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        Assert.Equal((false, false), (sheet.Applies, sheet.RelatedParty!.Value));
        Assert.Null(sheet.Excess);
        Assert.Contains(sheet.Notes, n => n.Contains("không có giao dịch liên kết"));
        var view = Assert.Single(await k.Cit.RelatedPartyYearsAsync(k.Reviewer));
        Assert.False(view.HasRelatedParty);
        var db = k.S.Db;
        Assert.Equal(2, await db.CitRelatedPartyYears.CountAsync(r => r.CompanyId == k.H.CompanyId && r.Year == 2026));
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "tax.cit.related_party"));
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "tax.cit.related_party_void"));

        // Bất biến ở cả hai lớp: trigger cơ sở dữ liệu và bộ chặn của ứng dụng.
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("UPDATE cit_related_party_years SET basis = 'Sửa'"))).ToString());
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM cit_related_party_years"))).ToString());
        db.ChangeTracker.Clear();
        var row = await db.CitRelatedPartyYears.FirstAsync(r => r.Id == id);
        row.Basis = "Sửa qua ứng dụng";
        Assert.Equal(ErrorCodes.LedgerImmutable, (await Assert.ThrowsAsync<DomainException>(() => db.SaveChangesAsync())).Code);
        db.ChangeTracker.Clear();
    }

    /// <summary>Q2: EBITDA lấy mã 30 (lợi nhuận thuần từ hoạt động kinh doanh), không lấy mã 50: thu nhập khác 50 triệu, chi phí khác 5 triệu không làm tăng trần.</summary>
    [Fact]
    public async Task InterestCap_Ebitda_UsesOperatingProfit_NotOtherIncomeOrExpense()
    {
        using var k = await InterestSetupAsync();
        await k.Cit.AddRelatedPartyYearAsync(k.Maker, new(2026, true, "Vay, mua bán trong nhóm"));
        var sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        Assert.Equal(11_616_438m, sheet.OperatingProfit);                                           // mã 50 là 56.616.438
        Assert.Contains("Mã số 30", sheet.ProfitNote);
        Assert.Equal((60_000_000m, 18_000_000m), (sheet.Ebitda!.Value, sheet.Cap!.Value));
        Assert.Equal(56_616_438m, (await k.Cit.WorksheetAsync(k.Maker, 2026)).AccountingProfit);   // bảng tính thuế vẫn lấy mã 50

        // Mẫu chưa có mã 30: không tự lấy mã 50, để trống và cho nhập tay.
        await k.S.Reports.SaveDraftAsync(k.H.Preparer, new ReportDefinitionInput("B02-DN", "KQKD thử", "T", null, [new("50", "Tổng lợi nhuận kế toán trước thuế", "PS_C(REV) - PS_D(EXP)")]));
        sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        Assert.Null(sheet.OperatingProfit);
        Assert.Null(sheet.Cap);
        sheet = await k.Cit.InterestCapAsync(k.Maker, 2026, 20_000_000);
        Assert.Equal((20_000_000m, 68_383_562m), (sheet.OperatingProfit!.Value, sheet.Ebitda!.Value));
        Assert.StartsWith("Lợi nhuận thuần từ hoạt động kinh doanh do người dùng nhập", sheet.ProfitNote);
    }

    /// <summary>T9: phần vượt trần năm trước chuyển trừ vào B11 (không phải B12); khoản đã nhận vào B12 ở bản trước vẫn tính là đã chuyển nên không gợi ý trùng.</summary>
    [Fact]
    public async Task InterestCarry_GoesToB11_AndLegacyB12CarriesStillCount()
    {
        // Năm 2025 có 5 triệu vượt trần đã nhận vào B4; trần 99% để năm 2026 còn dư địa chuyển trừ.
        using var k = await InterestSetupAsync(capPercent: 99);
        await k.Cit.AddRelatedPartyYearAsync(k.Maker, new(2026, true, "Vay, mua bán trong nhóm"));
        await k.Cit.AddAdjustmentAsync(k.Maker, new(2025, "B4", 5_000_000, "Chi phí lãi vay vượt trần năm 2025", "Căn cứ thử", "Theo gợi ý: lãi vay vượt trần năm 2025, chứng từ X"));

        // EBITDA 60.000.000 × 99% = 59.400.000; còn dưới trần 59.400.000 − 48.383.562 = 11.016.438, đủ chuyển hết 5 triệu của năm 2025.
        var sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        Assert.Equal(11_016_438m, sheet.Room);
        var carry = Assert.Single(sheet.Carried);
        Assert.Equal((2025, 5_000_000m, 5_000_000m, 0m), (carry.FromYear, carry.Remaining, carry.SuggestedUse, carry.UsedThisYear));
        var item = (await k.Cit.SuggestAdjustmentsAsync(k.Maker, 2026)).Items.Single(i => i.Source == "InterestCarry");
        Assert.Equal(("B11", 5_000_000m, false), (item.Indicator, item.Amount, item.AlreadyAdded));

        // Khoản đã nhận vào B12 theo bản trước (cùng câu chứng cứ): vẫn là đã chuyển, chỉ nhắc chuyển sang B11.
        await k.Cit.AddAdjustmentAsync(k.Maker, new(2026, "B12", item.Amount, item.Description, item.Basis, item.Evidence, item.VoucherId));
        sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        carry = Assert.Single(sheet.Carried);
        Assert.Equal((5_000_000m, 0m, 0m, 5_000_000m), (carry.Used, carry.Remaining, carry.SuggestedUse, carry.UsedThisYear));
        Assert.Contains(sheet.Notes, n => n.Contains("đã nhận vào chỉ tiêu B12") && n.Contains("B11"));
        var again = await k.Cit.SuggestAdjustmentsAsync(k.Maker, 2026);
        Assert.True(again.Items.Single(i => i.Source == "InterestCarry").AlreadyAdded);
        Assert.Contains(again.Notes, n => n.Contains("đã nhận vào chỉ tiêu B12"));

        // Nhận đúng vào B11 thay cho khoản cũ: bảng tính thuế cộng B11, không còn nhắc.
        var legacy = await k.S.Db.CitAdjustments.AsNoTracking().SingleAsync(a => a.Year == 2026 && a.Indicator == "B12");
        await k.Cit.VoidAsync(k.Maker, "adjustment", legacy.Id, "Chuyển sang B11");
        await k.Cit.AddAdjustmentAsync(k.Maker, new(2026, item.Indicator, item.Amount, item.Description, item.Basis, item.Evidence, item.VoucherId));
        sheet = await k.Cit.InterestCapAsync(k.Maker, 2026);
        Assert.Equal(5_000_000m, Assert.Single(sheet.Carried).Used);
        Assert.DoesNotContain(sheet.Notes, n => n.Contains("đã nhận vào chỉ tiêu B12"));
        var w = await k.Cit.WorksheetAsync(k.Maker, 2026);
        Assert.Equal(5_000_000m, w.ByIndicator["B11"]);
        Assert.False(w.ByIndicator.ContainsKey("B12"));
    }
}
