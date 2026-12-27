using Hak.Application.Accounting;
using Hak.Application.Loans;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Lịch trả nợ theo ngày xem, kỳ ân hạn gốc, hạn trả của lãi trích, trần giải ngân theo số tiền khế ước (rà soát vay 27/12/2026).</summary>
public partial class LoanTests
{
    /// <summary>Trả lãi cho bên cho vay: Nợ TK lãi vay phải trả / Có tiền gửi.</summary>
    private static Task<Voucher> PayInterestAsync(TestHost h, Scope s, DateOnly d, decimal amount)
        => h.PostedAsync(s, new VoucherInput(VoucherTypes.General, d, d, "Trả lãi vay",
            [new VoucherLineInput(h.Acc["INT_ACC"], Side.Debit, amount, h.Partner["VCB"]), new VoucherLineInput(h.Acc["BANK"], Side.Credit, amount)]));

    [Fact]
    public async Task Schedule_AsOf_IgnoresLaterRepayments_AndKeepsAReversedRepaymentUntilItsReversalDate()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var schedule = new LoanScheduleService(s.Db, s.Audit, h.Clock);
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 1), 2_000_000_000, drawdown: true)]);
        await schedule.SaveAsync(h.Preparer, loan.Id, [new(new DateOnly(2026, 4, 1), 1_000_000_000, 0), new(new DateOnly(2026, 7, 1), 1_000_000_000, 0)]);
        var repayment = await MoveAsync(h, s, new(2026, 4, 1), 1_000_000_000, drawdown: false);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [repayment]);

        // Xem ngày 31/03: khoản trả ngày 01/04 chưa xảy ra.
        var march = await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 3, 31));
        Assert.Equal((ScheduleStatus.Pending, 1_000_000_000m), (march[0].Status, march[0].PrincipalOpen));
        Assert.Equal(ScheduleStatus.Paid, (await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 4, 5)))[0].Status);

        // Đảo khoản trả nợ ngày 10/05: trước ngày đảo vẫn là đã trả, từ ngày đảo thì kỳ 1 quá hạn.
        await s.Engine.ReverseAsync(h.Approver, await VoucherOfAsync(s, repayment), new(2026, 5, 10), "Trả nhầm khế ước");
        Assert.Equal(ScheduleStatus.Paid, (await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 4, 5)))[0].Status);
        var may = await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 5, 15));
        Assert.Equal((ScheduleStatus.Overdue, 1_000_000_000m), (may[0].Status, may[0].PrincipalOpen));
        Assert.Equal(2, (await schedule.UpcomingAsync(h.Auditor, new(2026, 5, 15))).Count);
        Assert.Single(await schedule.UpcomingAsync(h.Auditor, new(2026, 4, 5)));
    }

    [Fact]
    public async Task GracePeriod_InterestOnlyInstalment_IsPaidOnceInterestIsPaid_NotOverdueForever()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var schedule = new LoanScheduleService(s.Db, s.Audit, h.Clock);
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 1), 2_000_000_000, drawdown: true)]);
        await schedule.SaveAsync(h.Preparer, loan.Id,
            [new(new DateOnly(2026, 2, 1), 0, 17_000_000), new(new DateOnly(2026, 3, 1), 0, 15_000_000), new(new DateOnly(2026, 4, 1), 2_000_000_000, 17_000_000)]);

        Assert.Equal([ScheduleStatus.Overdue, ScheduleStatus.Overdue, ScheduleStatus.Pending], (await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 3, 5))).Select(r => r.Status));
        await PayInterestAsync(h, s, new(2026, 2, 1), 17_000_000);
        var rows = await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 3, 5));
        Assert.Equal([ScheduleStatus.Paid, ScheduleStatus.Overdue, ScheduleStatus.Pending], rows.Select(r => r.Status));
        Assert.Equal([new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1)], (await schedule.UpcomingAsync(h.Auditor, new(2026, 3, 5))).Select(r => r.DueDate));

        // Trả lãi kỳ 2 rồi đảo: từ ngày đảo, kỳ 2 lại quá hạn.
        var second = await PayInterestAsync(h, s, new(2026, 3, 2), 15_000_000);
        Assert.Equal(ScheduleStatus.Paid, (await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 3, 5)))[1].Status);
        await s.Engine.ReverseAsync(h.Approver, second.Id, new(2026, 3, 4), "Trả nhầm");
        Assert.Equal(ScheduleStatus.Overdue, (await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 3, 5)))[1].Status);
        Assert.Equal(ScheduleStatus.Paid, (await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 3, 3)))[1].Status);
    }

    [Fact]
    public async Task InterestAccrual_IsDueOnTheNextScheduledInstalment_NotOnMaturity()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var schedule = new LoanScheduleService(s.Db, s.Audit, h.Clock);
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 1), 1_000_000_000, drawdown: true)]);
        await schedule.SaveAsync(h.Preparer, loan.Id, [new(new DateOnly(2026, 2, 5), 0, 8_000_000), new(new DateOnly(2026, 12, 31), 1_000_000_000, 8_000_000)]);

        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 1));
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 2));
        var dues = await s.Db.JournalLines.AsNoTracking().Where(l => l.AccountId == h.Acc["INT_ACC"] && l.Side == Side.Credit).OrderBy(l => l.PostingDate).Select(l => l.DueDate).ToListAsync();
        Assert.Equal([(DateOnly?)new DateOnly(2026, 2, 5), new DateOnly(2026, 12, 31)], dues);   // tháng 2 trả ở kỳ kế tiếp có lãi
    }

    [Fact]
    public async Task InterestAccrual_WithoutSchedule_StillUsesMaturity()
    {
        var (h, s, loan, _) = await DrawnLoanAsync();
        using (h) using (s)
        {
            await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 1));
            var due = await s.Db.JournalLines.AsNoTracking().Where(l => l.AccountId == h.Acc["INT_ACC"] && l.Side == Side.Credit).Select(l => l.DueDate).SingleAsync();
            Assert.Equal(loan.MaturityDate, due);
        }
    }

    [Fact]
    public async Task Link_RefusesADrawdownThatTakesTheBalanceAboveTheContractAmount_ButNotARepayment()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));   // khế ước 2 tỷ
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 5), 1_500_000_000, drawdown: true)]);
        var over = await MoveAsync(h, s, new(2026, 2, 1), 600_000_000, drawdown: true);
        var ex = await Assert.ThrowsAsync<DomainException>(() => s.Loans.LinkAsync(h.Preparer, loan.Id, [over]));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Contains("vượt số tiền khế ước", ex.Message);
        Assert.Empty(await s.Db.LoanLinks.Where(k => k.JournalLineId == over).ToListAsync());

        // Trả bớt rồi giải ngân lại trong hạn mức thì được (dư nợ cao nhất 1,6 tỷ).
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 20), 500_000_000, drawdown: false)]);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [over]);
        Assert.Equal(1_600_000_000m, Assert.Single(await s.Loans.RegisterAsync(h.Auditor, new(2026, 2, 28))).Outstanding);
    }
}
