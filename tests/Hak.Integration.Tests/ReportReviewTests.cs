using Hak.Application.Accounting;
using Hak.Application.Loans;
using Hak.Application.Reports;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>V13 mục 15 (BC05, BC06): ngoại lệ phân loại trước khi phát hành báo cáo và phần diễn giải của thuyết minh. Mẫu và mã tài khoản đều là dữ liệu thử.</summary>
public class ReportReviewTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static readonly DateOnly From = new(2026, 1, 1), To = new(2026, 12, 31);

    [Fact]
    public async Task Review_FindsBalancesLeftOut_TakenTwice_OrOnlyOneSide_EvenWhenTheSheetBalances()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        VoucherInput V(string text, params VoucherLineInput[] lines) => new(VoucherTypes.General, new(2026, 3, 5), new(2026, 3, 5), text, lines);
        await h.PostedAsync(s, V("Góp vốn", new(h.Acc["CASH"], Side.Debit, 1_000), new(h.Acc["EQUITY"], Side.Credit, 1_000)));
        await h.PostedAsync(s, V("Bán chịu", new(h.Acc["AR"], Side.Debit, 500, h.Partner["KH01"]), new(h.Acc["REV"], Side.Credit, 500)));
        await h.PostedAsync(s, V("Khách trả trước", new(h.Acc["BANK"], Side.Debit, 500), new(h.Acc["AR"], Side.Credit, 500, h.Partner["KH02"])));
        var review = new ClassificationReviewService(s.Db, s.Reports, s.Settlement, s.Loans);
        async Task<ClassificationReview> Run(string code, ReportLineInput[] lines, ReportCheckInput[]? checks = null)
            => await review.ReviewAsync(h.Auditor, (await s.Reports.SaveDraftAsync(h.Preparer, new(code, "Mẫu thử", "Kiểm thử", null, lines, checks ?? []))).Id, From, To);

        // Đủ và đúng: không có ngoại lệ. Dòng "trong đó" không góp vào tổng nên không bị coi là trùng.
        ReportCheckInput[] check = [new("LINE(200) = LINE(300)", "Cân")];
        var good = await Run("T-OK", [new("110", "Tiền", "BAL_D(CASH, BANK)"), new("111", "Trong đó: tiền mặt", "BAL_D(CASH)"), new("120", "Phải thu", "GROSS_D(AR)"), new("200", "Tài sản", "LINE(110) + LINE(120)"),
            new("310", "Trả trước", "GROSS_C(AR)"), new("320", "Vốn", "BAL_C(EQUITY, REV)"), new("300", "Nguồn vốn", "LINE(310) + LINE(320)")], check);
        Assert.True(good.Applicable);
        Assert.Empty(good.Unmapped);

        // Bỏ sót tiền gửi 500 và bên dư Có 500 của phải thu: hai tổng vẫn bằng nhau (1.500) nhưng thiếu số.
        var hidden = await Run("T-THIEU", [new("110", "Tiền", "BAL_D(CASH)"), new("120", "Phải thu", "GROSS_D(AR)"), new("200", "Tài sản", "LINE(110) + LINE(120)"),
            new("300", "Nguồn vốn", "BAL_C(EQUITY, REV)")], check);
        Assert.Equal([("AR", "Partial", 0m, 500m), ("BANK", "Missing", 500m, 0m)], hidden.Unmapped.Select(u => (u.AccountCode, u.Problem, u.Closing, u.Taken)));

        var twice = await Run("T-TRUNG", [new("110", "Tiền", "BAL_D(CASH, BANK)"), new("165", "Tài sản khác", "BAL_D(BANK)"), new("120", "Phải thu", "GROSS_D(AR) - GROSS_C(AR)"), new("300", "Vốn", "BAL_C(EQUITY, REV)")]);
        var dup = Assert.Single(twice.Unmapped);
        Assert.Equal(("BANK", "Duplicate", 500m, 1_000m), (dup.AccountCode, dup.Problem, dup.Closing, dup.Taken));
        Assert.Equal(["110", "165"], dup.LineCodes);

        // Mẫu theo phát sinh (kết quả kinh doanh) không áp dụng phép rà số dư.
        Assert.False((await Run("T-KQ", [new("01", "Doanh thu", "MOV_C(REV)")])).Applicable);
    }

    [Fact]
    public async Task Review_ListsLoanPartsAndOpenItems_WhoseDueDateDisagreesWithTheLongTermLabel()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        foreach (var code in new[] { "LOAN", "INT_EXP", "INT_ACC" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code + " (mã thử)")).Id;
        var lender = (await s.Setup.CreatePartnerAsync(h.Admin, "VCB", "Ngân hàng (thử)", Hak.Domain.Catalog.PartnerRoles.Other)).Id;
        var loan = await s.Loans.CreateAsync(h.Preparer, new LoanInput("KU-01", "Vay trung hạn", lender, h.Acc["LOAN"], h.Acc["INT_EXP"], h.Acc["INT_ACC"], 900, new(2026, 1, 1), new(2028, 6, 30), 10m));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, new(2026, 1, 1), new(2026, 1, 1), "Giải ngân", [new(h.Acc["BANK"], Side.Debit, 900), new(h.Acc["LOAN"], Side.Credit, 900, lender)]));
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == v.Id && l.AccountId == h.Acc["LOAN"] select l.Id).SingleAsync();
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [line]);
        await new LoanScheduleService(s.Db, s.Audit, h.Clock).SaveAsync(h.Preparer, loan.Id, [new(new(2027, 6, 30), 300, 0), new(new(2028, 6, 30), 600, 0)]);
        var def = await s.Reports.SaveDraftAsync(h.Preparer, new("T-NO", "Mẫu thử", "Kiểm thử", null, [new("320", "Vay", "BAL_C(LOAN)")], []));
        var review = new ClassificationReviewService(s.Db, s.Reports, s.Settlement, s.Loans);

        // Chưa gắn nhãn dài hạn: phần 600 đến hạn sau 31/12/2027 phải được nêu ra.
        var plain = Assert.Single((await review.ReviewAsync(h.Auditor, def.Id, From, To)).Maturity);
        Assert.Equal(("LOAN", 600m, true), (plain.AccountCode, plain.Amount, plain.ExpectedLongTerm));

        // Gắn nhãn dài hạn: phần 300 đến hạn trong 12 tháng phải chuyển sang ngắn hạn. Phép rà không tự đổi nhãn.
        await s.Db.Accounts.Where(a => a.Id == h.Acc["LOAN"]).ExecuteUpdateAsync(u => u.SetProperty(a => a.ReportTags, "DH"));
        var tagged = Assert.Single((await review.ReviewAsync(h.Auditor, def.Id, From, To)).Maturity);
        Assert.Equal(("LOAN", 300m, false), (tagged.AccountCode, tagged.Amount, tagged.ExpectedLongTerm));
    }

    [Fact]
    public async Task Narratives_KeepApprovedVersions_NeedASecondPerson_AndCarriedTextMustBeReviewed()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var notes = new ReportNarrativeService(s.Db, s.Audit, h.Clock);
        DateOnly from25 = new(2025, 1, 1), to25 = new(2025, 12, 31);

        Assert.Equal(3, await notes.AddOutlineAsync(h.Preparer, from25, to25, [new("I.10", "Mục mười"), new("II.1", "Kỳ kế toán"), new("I.2", "Lĩnh vực")]));
        Assert.Equal(1, await notes.AddOutlineAsync(h.Preparer, from25, to25, [new("I.2", "Lĩnh vực"), new("IX.1", "Khác")]));
        var rows = await notes.ListAsync(h.Auditor, from25, to25);
        Assert.Equal(["I.2", "I.10", "II.1", "IX.1"], rows.Select(r => r.Section));

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => notes.ApproveAsync(h.Approver, rows[0].Id, rows[0].RowVersion)));   // còn trống
        var saved = await notes.SaveAsync(h.Preparer, new(from25, to25, "I.2", "Lĩnh vực", "Sản xuất dăm gỗ", "Kế toán A", "Giấy đăng ký"), rows[0].RowVersion);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => notes.SaveAsync(h.Preparer, new(from25, to25, "I.2", "Lĩnh vực", "Khác"), rows[0].RowVersion)));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => notes.ApproveAsync(h.Approver, saved.Id, rows[0].RowVersion)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => notes.ApproveAsync(h.Preparer, saved.Id, saved.RowVersion)));
        await notes.ApproveAsync(h.Approver, saved.Id, saved.RowVersion);

        // Sửa mục đã duyệt = phiên bản sau; bản đã duyệt còn hiệu lực đến khi bản mới được duyệt.
        var v2 = await notes.SaveAsync(h.Preparer, new(from25, to25, "I.2", "Lĩnh vực", "Sản xuất và thương mại dăm gỗ"), null);
        Assert.Equal((2, "Draft"), (v2.Version, v2.Status));
        Assert.Equal(["Draft", "Approved"], (await notes.ListAsync(h.Auditor, from25, to25)).Where(r => r.Section == "I.2").Select(r => r.Status));
        await notes.ApproveAsync(h.Approver, v2.Id, v2.RowVersion);
        Assert.Equal([("Approved", "Sản xuất và thương mại dăm gỗ"), ("Superseded", "Sản xuất dăm gỗ")],
            (await notes.ListAsync(h.Auditor, from25, to25, includeOld: true)).Where(r => r.Section == "I.2").Select(r => (r.Status, r.Content)));

        // Chép sang 2026: chỉ mục đã duyệt, thành nháp có đánh dấu; chưa rà thì không duyệt được; chép lần hai không đè.
        Assert.Equal(1, await notes.CarryOverAsync(h.Preparer, from25, to25, From, To));
        Assert.Equal(0, await notes.CarryOverAsync(h.Preparer, from25, to25, From, To));
        var carried = Assert.Single(await notes.ListAsync(h.Auditor, From, To));
        Assert.Equal(("Draft", true, false), (carried.Status, carried.CarriedOver, carried.ReviewedAfterCarry));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => notes.ApproveAsync(h.Approver, carried.Id, carried.RowVersion)));
        var reviewed = await notes.SaveAsync(h.Preparer, new(From, To, "I.2", carried.Title, carried.Content, ReviewedAfterCarry: true), carried.RowVersion);
        await notes.ApproveAsync(h.Approver, reviewed.Id, reviewed.RowVersion);
        Assert.Equal("Approved", Assert.Single(await notes.ListAsync(h.Auditor, From, To)).Status);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => notes.SaveAsync(h.Auditor, new(From, To, "I.3", "x", "y"), null)));
    }
}
