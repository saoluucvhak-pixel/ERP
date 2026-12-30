using Hak.Application.Books;
using Hak.Application.Loans;
using Hak.Domain.Books;
using Hak.Domain.Common;
using Hak.Domain.Loans;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Đợt 3: lịch trả nợ niên kim, ân hạn; vốn hóa lãi vay vào công trình xây dựng cơ bản dở dang, khớp sổ chi tiết công trình (S52) và đảo khi hủy lần trích.</summary>
public partial class LoanTests
{
    [Fact]
    public async Task SchedulePreview_Annuity_WithGrace_AndSeparateInterestPeriod()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var schedule = new LoanScheduleService(s.Db, s.Audit, h.Clock);
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 1), 2_000_000_000, drawdown: true)]);

        var annuity = await schedule.PreviewAsync(h.Auditor, loan.Id, new ScheduleOptions(RepaymentMethod.Annuity, 4, new(2026, 2, 1), GracePeriods: 2));
        Assert.Equal(6, annuity.Count);
        Assert.Equal([0m, 0m], annuity.Take(2).Select(r => r.PrincipalDue));                     // ân hạn: chỉ trả lãi
        Assert.Equal(2_000_000_000m, annuity.Sum(r => r.PrincipalDue));
        var totals = annuity.Skip(2).Take(3).Select(r => r.PrincipalDue + r.InterestDue).Distinct().ToList();
        Assert.Single(totals);                                                                     // niên kim: mỗi kỳ trả cùng số tiền, trừ kỳ cuối
        var quarterly = await schedule.PreviewAsync(h.Auditor, loan.Id, new ScheduleOptions(RepaymentMethod.EqualPrincipal, 6, new(2026, 2, 1), InterestMonths: 3));
        Assert.Equal([true, false, false, true, false, true], quarterly.Select(r => r.InterestDue > 0));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => schedule.PreviewAsync(h.Auditor, loan.Id, new ScheduleOptions(RepaymentMethod.EqualPrincipal, 3, new(2026, 2, 1), GracePeriods: -1))));
    }

    [Fact]
    public async Task Capitalization_DebitsTheConstructionAccount_MatchesS52_AndReversalUndoesIt()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        h.Acc["241"] = (await s.Setup.CreateAccountAsync(h.Admin, "241", "Xây dựng cơ bản dở dang (thử)", null, false)).Id;
        h.Acc["2412"] = (await s.Setup.CreateAccountAsync(h.Admin, "2412", "Xây dựng cơ bản (thử)", "241")).Id;
        var project = await s.Construction.SaveProjectAsync(h.Preparer, null, new ConstructionProjectInput("NX", "Nhà xưởng"));
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h) with { IsRelatedParty = true });
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 1), 2_000_000_000, drawdown: true)]);

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Loans.SetTermsAsync(h.Auditor, loan.Id, true, null)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Loans.SetTermsAsync(h.Preparer, loan.Id, true, new(project, h.Acc["INT_EXP"], 60))));   // không thuộc nhóm 241
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Loans.SetTermsAsync(h.Preparer, loan.Id, true, new(project, h.Acc["2412"], 120))));
        var terms = await s.Loans.TermsAsync(h.Auditor, loan.Id);
        Assert.True(terms.IsRelatedParty);
        await s.Loans.SetTermsAsync(h.Preparer, loan.Id, true, new(project, h.Acc["2412"], 60), terms.RowVersion);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Loans.SetTermsAsync(h.Preparer, loan.Id, true, null, terms.RowVersion)));

        // Tháng 1: lãi 2 tỷ × 10% × 31/365 = 16.986.301; vốn hóa 60% = 10.191.781 vào TK 2412, phần còn lại vào chi phí.
        var jan = await s.Loans.AccrueAsync(h.Preparer, await PeriodAsync(h, s, 1));
        Assert.Equal((10_191_781m, 6_794_520m, -16_986_301m), (await BalanceAsync(s, h.Acc["2412"]), await BalanceAsync(s, h.Acc["INT_EXP"]), await BalanceAsync(s, h.Acc["INT_ACC"])));
        var book = await s.Construction.BookAsync(h.Auditor, project, new(2026, 1, 1), new(2026, 1, 31));
        Assert.Equal(10_191_781m, book.Period.Total);
        Assert.Equal(10_191_781m, book.Period.Other);

        // Tháng 2: chỉ vốn hóa đến 14/02, 100%: lãi tháng 15.342.466, phần 14 ngày đủ điều kiện 7.671.233.
        terms = await s.Loans.TermsAsync(h.Auditor, loan.Id);
        Assert.Equal(10_191_781m, terms.Capitalized);
        await s.Loans.SetTermsAsync(h.Preparer, loan.Id, true, new(project, h.Acc["2412"], 100, To: new(2026, 2, 14)), terms.RowVersion);
        var feb = await s.Loans.AccrueAsync(h.Preparer, await PeriodAsync(h, s, 2));
        Assert.Equal(7_671_233m, (await s.Db.LoanInterestEntries.SingleAsync(e => e.RunId == feb.Id)).CapitalizedAmount);
        Assert.Equal(17_863_014m, await BalanceAsync(s, h.Acc["2412"]));
        book = await s.Construction.BookAsync(h.Auditor, project, new(2026, 1, 1), new(2026, 2, 28));
        Assert.Equal(await BalanceAsync(s, h.Acc["2412"]), book.Period.Total);

        // Hủy lần trích: chứng từ đảo theo phân loại công trình của chứng từ gốc, S52 về lại như trước.
        await s.Loans.ReverseRunAsync(h.Approver, feb.Id, "Trích lại");
        await s.Loans.ReverseRunAsync(h.Approver, jan.Id, "Trích lại");
        Assert.Equal((0m, 0m), (await BalanceAsync(s, h.Acc["2412"]), await BalanceAsync(s, h.Acc["INT_EXP"])));
        book = await s.Construction.BookAsync(h.Auditor, project, new(2026, 1, 1), new(2026, 2, 28));
        Assert.Equal(0m, book.Period.Total);
        Assert.Equal(0m, (await s.Loans.TermsAsync(h.Auditor, loan.Id)).Capitalized);
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("UPDATE loan_interest_entries SET capitalized_amount = 1"))).ToString());
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task Capitalization_RespectsProjectStartedOn_AndProtectsProjectDeletionAndLineClassification()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        h.Acc["241"] = (await s.Setup.CreateAccountAsync(h.Admin, "241", "Xây dựng cơ bản dở dang (thử)", null, false)).Id;
        h.Acc["2412"] = (await s.Setup.CreateAccountAsync(h.Admin, "2412", "Xây dựng cơ bản (thử)", "241")).Id;
        var project = await s.Construction.SaveProjectAsync(h.Preparer, null, new ConstructionProjectInput("NX", "Nhà xưởng", StartedOn: new(2026, 1, 22), CompletedOn: new(2026, 2, 10)));
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 1), 2_000_000_000, drawdown: true)]);
        await s.Loans.SetTermsAsync(h.Preparer, loan.Id, false, new(project, h.Acc["2412"], 100));

        // Chưa trích lãi kỳ nào vẫn không xóa được công trình đang gắn với khế ước vay vốn hóa.
        var pRow = await s.Db.ConstructionProjects.AsNoTracking().SingleAsync(x => x.Id == project);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Construction.DeleteProjectAsync(h.Preparer, project, pRow.RowVersion)));

        // Tháng 1 chỉ vốn hóa từ ngày khởi công 22/01 đến 31/01 (10 ngày): 2 tỷ × 10% × 10/365 = 5.479.452.
        var jan = await s.Loans.AccrueAsync(h.Preparer, await PeriodAsync(h, s, 1));
        Assert.Equal(5_479_452m, await BalanceAsync(s, h.Acc["2412"]));

        // Không cho phép phân loại tay đè hoặc xóa phân loại của dòng 2412 do trích lãi vay vốn hóa tự ghi.
        var capLineId = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id
                               where e.VoucherId == jan.VoucherId && l.AccountId == h.Acc["2412"] select l.Id).SingleAsync();
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Construction.ClassifyAsync(h.Preparer, capLineId, [])));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task Capitalization_StopsAfterTheProjectIsCompleted()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        h.Acc["241"] = (await s.Setup.CreateAccountAsync(h.Admin, "241", "Xây dựng cơ bản dở dang (thử)", null, false)).Id;
        h.Acc["2412"] = (await s.Setup.CreateAccountAsync(h.Admin, "2412", "Xây dựng cơ bản (thử)", "241")).Id;
        var project = await s.Construction.SaveProjectAsync(h.Preparer, null, new ConstructionProjectInput("NX", "Nhà xưởng", CompletedOn: new(2026, 1, 10)));
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 1), 2_000_000_000, drawdown: true)]);
        await s.Loans.SetTermsAsync(h.Preparer, loan.Id, false, new(project, h.Acc["2412"], 100));
        await s.Loans.AccrueAsync(h.Preparer, await PeriodAsync(h, s, 1));
        Assert.Equal(5_479_452m, await BalanceAsync(s, h.Acc["2412"]));                         // 01–10/01: 2 tỷ × 10% × 10/365
        await s.Loans.AccrueAsync(h.Preparer, await PeriodAsync(h, s, 2));
        Assert.Equal(5_479_452m, await BalanceAsync(s, h.Acc["2412"]));                         // sau ngày hoàn thành không vốn hóa
    }
}
