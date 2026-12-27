using Hak.Application.Accounting;
using Hak.Application.Loans;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Loans;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Loan contracts: linked drawdowns/repayments, interest accrual runs, rate changes, foreign loans, reconciliation.</summary>
public partial class LoanTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    private static async Task<TestHost> HostAsync()
    {
        var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        foreach (var (code, name) in new[] { ("LOAN", "Vay ngắn hạn (mã thử)"), ("INT_EXP", "Chi phí lãi vay (mã thử)"), ("INT_ACC", "Lãi vay phải trả (mã thử)") })
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, name)).Id;
        h.Acc["USDBANK"] = (await s.Setup.CreateAccountAsync(h.Admin, "USDBANK", "Tiền gửi USD (mã thử)", cashKind: CashKind.Bank)).Id;
        h.Partner["VCB"] = (await s.Setup.CreatePartnerAsync(h.Admin, "VCB", "Ngân hàng cho vay (thử)", PartnerRoles.Other)).Id;
        return h;
    }

    private static Task<Guid> PeriodAsync(TestHost h, Scope s, int month)
        => s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.StartDate == new DateOnly(2026, month, 1)).Select(p => p.Id).SingleAsync();

    private static async Task<decimal> BalanceAsync(Scope s, Guid account)
    {
        var lines = await s.Db.JournalLines.AsNoTracking().Where(l => l.AccountId == account).Select(l => new { l.Side, l.Amount }).ToListAsync();
        return lines.Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount);
    }

    /// <summary>Posts a VND drawdown (Dr BANK / Cr LOAN) or repayment and returns the LOAN line.</summary>
    private static async Task<Guid> MoveAsync(TestHost h, Scope s, DateOnly d, decimal amount, bool drawdown)
    {
        var loanSide = drawdown ? Side.Credit : Side.Debit;
        var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, d, d, drawdown ? "Giải ngân" : "Trả nợ gốc",
            [new VoucherLineInput(h.Acc["BANK"], drawdown ? Side.Debit : Side.Credit, amount), new VoucherLineInput(h.Acc["LOAN"], loanSide, amount, h.Partner["VCB"])]));
        return await LoanLineAsync(h, s, v.Id);
    }

    private static Task<Guid> LoanLineAsync(TestHost h, Scope s, Guid voucherId)
        => (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id
            where e.VoucherId == voucherId && l.AccountId == h.Acc["LOAN"] select l.Id).SingleAsync();

    private static LoanInput Vnd(TestHost h, string code = "KU-01") => new(code, "Vay vốn lưu động", h.Partner["VCB"], h.Acc["LOAN"], h.Acc["INT_EXP"], h.Acc["INT_ACC"],
        2_000_000_000, new(2026, 1, 1), new(2026, 12, 31), 10m);

    /// <summary>Số liệu cho sổ chi tiết tiền vay (S34): mở theo từng khế ước, chỉ gồm bút toán đã gắn, kể cả lần đảo.</summary>
    [Fact]
    public async Task LoanBook_HasOneContract_WithDueDate_CounterAccounts_AndReversals()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        var jan = await MoveAsync(h, s, new(2026, 1, 1), 500_000_000, true);
        var feb = await MoveAsync(h, s, new(2026, 2, 3), 300_000_000, true);
        var back = await MoveAsync(h, s, new(2026, 2, 20), 100_000_000, false);
        await MoveAsync(h, s, new(2026, 2, 21), 7_000_000, true);   // chưa gắn khế ước nào
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [jan, feb, back]);
        var wrong = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where l.Id == back select e.VoucherId).SingleAsync();
        await s.Engine.ReverseAsync(h.Approver, wrong, new(2026, 2, 25), "Trả nhầm");

        var b = await s.Loans.BookAsync(h.Auditor, loan.Id, new(2026, 2, 1), new(2026, 2, 28));
        Assert.Equal(("KU-01", "LOAN", "VCB", (decimal?)10m, -500_000_000m), (b.Code, b.AccountCode, b.LenderCode, b.AnnualRatePercent, b.OpeningBalance));
        Assert.Equal([(new DateOnly(2026, 2, 3), 0m, 300_000_000m, (DateOnly?)new DateOnly(2026, 12, 31)), (new DateOnly(2026, 2, 20), 100_000_000m, 0m, null), (new DateOnly(2026, 2, 25), 0m, 100_000_000m, null)],
            b.Rows.Select(r => (r.PostingDate, r.Debit, r.Credit, r.DueDate)));
        Assert.All(b.Rows, r => Assert.Equal("BANK", r.CounterAccounts));
        Assert.Equal((100_000_000m, 400_000_000m, -800_000_000m), (b.TotalDebit, b.TotalCredit, b.ClosingBalance));
        Assert.Equal(b.ClosingBalance, -Assert.Single(await s.Loans.RegisterAsync(h.Auditor, new(2026, 2, 28))).Outstanding);
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => s.Loans.BookAsync(h.Auditor, Guid.NewGuid(), new(2026, 2, 1), new(2026, 2, 28))));
    }

    [Fact]
    public async Task LoanBook_PutsTheOpeningVoucherInTheOpeningBalance()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.OpeningBalance, new(2026, 1, 1), new(2026, 1, 1), "Số dư đầu",
            [new VoucherLineInput(h.Acc["BANK"], Side.Debit, 90_000_000), new VoucherLineInput(h.Acc["LOAN"], Side.Credit, 90_000_000, h.Partner["VCB"])]));
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await LoanLineAsync(h, s, v.Id)]);
        var b = await s.Loans.BookAsync(h.Auditor, loan.Id, new(2026, 1, 1), new(2026, 1, 31));
        Assert.Empty(b.Rows);
        Assert.Equal((-90_000_000m, -90_000_000m), (b.OpeningBalance, b.ClosingBalance));
    }

    [Fact]
    public async Task RepaymentSchedule_EqualPrincipal_StatusFromRepayments_AndFeedsCashPlan()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var schedule = new LoanScheduleService(s.Db, s.Audit, h.Clock);
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 1), 2_000_000_000, drawdown: true)]);

        // Sinh lịch trả gốc đều 4 kỳ từ 01/04: lãi theo dư nợ đầu kỳ, số ngày thực tế / 365; kỳ cuối trả hết gốc.
        var draft = await schedule.PreviewEqualPrincipalAsync(h.Auditor, loan.Id, 4, new(2026, 4, 1), null);
        Assert.Equal(4, draft.Count);
        Assert.Equal((new DateOnly(2026, 4, 1), 500_000_000m, 49_315_068m), (draft[0].DueDate, draft[0].PrincipalDue, draft[0].InterestDue));
        Assert.Equal((500_000_000m, 12_328_767m), (draft[1].PrincipalDue, draft[1].InterestDue));      // 1,5 tỷ × 10% × 30 ngày / 365
        Assert.Equal(2_000_000_000m, draft.Sum(d => d.PrincipalDue));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => schedule.PreviewEqualPrincipalAsync(h.Auditor, loan.Id, 4, new(2025, 12, 1), null)));   // trả trước ngày giải ngân

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => schedule.SaveAsync(h.Auditor, loan.Id, draft)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => schedule.SaveAsync(h.Preparer, loan.Id, [.. draft, new(new DateOnly(2027, 1, 1), 1, 0)])));  // gốc vượt khế ước
        await schedule.SaveAsync(h.Preparer, loan.Id, draft);

        var before = await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 4, 10));
        Assert.Equal((ScheduleStatus.Overdue, ScheduleStatus.Pending), (before[0].Status, before[1].Status));
        var plan = await schedule.UpcomingAsync(h.Auditor, new(2026, 4, 10));
        Assert.Equal(4, plan.Count);
        Assert.Equal(549_315_068m, plan[0].Total);

        // Trả gốc kỳ 1 (đã ghi sổ và gắn khế ước) → kỳ 1 đã trả, còn 3 kỳ.
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 4, 2), 500_000_000, drawdown: false)]);
        var after = await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 4, 10));
        Assert.Equal((ScheduleStatus.Paid, 0m, ScheduleStatus.Pending), (after[0].Status, after[0].PrincipalOpen, after[1].Status));
        Assert.Equal(3, (await schedule.UpcomingAsync(h.Auditor, new(2026, 4, 10))).Count);
    }

    [Fact]
    public async Task UsdLoanSchedule_ComparesRepaymentsInUsd_AndConvertsForTheCashPlan()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var schedule = new LoanScheduleService(s.Db, s.Audit, h.Clock);
        async Task<LoanContract> UsdLoan(string code)
        {
            var l = await s.Loans.CreateAsync(h.Preparer, new LoanInput(code, "Vay USD", h.Partner["VCB"], h.Acc["LOAN"], h.Acc["INT_EXP"], h.Acc["INT_ACC"], 100_000, new(2026, 1, 1), new(2027, 6, 30), 6m, DayCountBasis.Actual360, "USD"));
            await s.Loans.ActivateAsync(h.Approver, l.Id);
            await schedule.SaveAsync(h.Preparer, l.Id, [new(new DateOnly(2026, 4, 1), 50_000, 500), new(new DateOnly(2026, 7, 1), 50_000, 250)]);
            return l;
        }
        async Task Move(LoanContract l, DateOnly date, decimal usd, decimal rate, bool draw)
        {
            var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, date, date, "USD",
            [
                new VoucherLineInput(h.Acc["USDBANK"], draw ? Side.Debit : Side.Credit, usd * rate, null, "USD", usd, rate),
                new VoucherLineInput(h.Acc["LOAN"], draw ? Side.Credit : Side.Debit, usd * rate, h.Partner["VCB"], "USD", usd, rate),
            ]));
            await s.Loans.LinkAsync(h.Preparer, l.Id, [await LoanLineAsync(h, s, v.Id)]);
        }
        h.Acc["FXREVAL"] = (await s.Setup.CreateAccountAsync(h.Admin, "FXREVAL", "Chênh lệch đánh giá lại (mã thử)")).Id;
        foreach (var (role, account) in new[] { ("FX_REVALUATION", "FXREVAL"), ("AR_TRADE", "AR"), ("AP_TRADE", "AP") }) await s.Rules.SetRoleMappingAsync(h.Admin, role, account);
        var loan = await UsdLoan("KU-USD1");
        await Move(loan, new(2026, 1, 1), 100_000, 25_000, draw: true);
        await Move(loan, new(2026, 2, 1), 20_000, 25_000, draw: false);

        // Trả 20.000 USD không được hiểu là 500 triệu USD: kỳ 1 còn 30.000, kỳ 2 còn nguyên.
        var rows = await schedule.ListAsync(h.Auditor, loan.Id, new(2026, 3, 1));
        Assert.Equal([30_000m, 50_000m], rows.Select(r => r.PrincipalOpen));

        var due = await schedule.UpcomingAsync(h.Auditor, new(2026, 3, 1));
        Assert.Equal(("USD", 30_500m, 25_000m, 762_500_000m), (due[0].Currency, due[0].Total, due[0].Rate, due[0].Functional));   // chưa đánh giá lại: tỷ giá nhận nợ
        await s.Fx.RevalueAsync(h.Approver, new(2026, 3, 31), [new FxRate("USD", 25_800, 26_000)], "NH 31/03");
        Assert.Equal((26_000m, 793_000_000m), ((await schedule.UpcomingAsync(h.Auditor, new(2026, 3, 31)))[0] is var x) ? (x.Rate, x.Functional) : default);
        Assert.Equal(25_000m, (await schedule.UpcomingAsync(h.Auditor, new(2026, 3, 1)))[0].Rate);   // ngày trước lần đánh giá lại không dùng tỷ giá về sau

        // Khế ước chưa giải ngân và chưa có tỷ giá nào: nêu ra, không cộng 0.
        await UsdLoan("KU-USD2");
        var early = (await schedule.UpcomingAsync(h.Auditor, new(2026, 3, 1))).Where(r => r.LoanCode == "KU-USD2").ToList();
        Assert.All(early, r => Assert.Null(r.Functional));
        var plan = await new Hak.Application.Cycles.CashPlanService(s.Db, s.Ledger, new(s.Db, s.Settlement), s.PaymentAcceptances, schedule).PlanAsync(h.Auditor, new(2026, 3, 1), 8);
        Assert.Contains("KU-USD2", Assert.Single(plan.Notes));
        Assert.Equal(762_500_000m + 50_250m * 25_000m, plan.TotalOutflow);
    }

    [Fact]
    public async Task VndLoan_DrawdownRateChangeRepayment_InterestPerPeriod_AndReconciliation()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => s.Loans.ActivateAsync(h.Preparer, loan.Id)));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);

        await MoveAsync(h, s, new(2026, 1, 10), 1_000_000_000, drawdown: true);
        var candidate = Assert.Single(await s.Loans.CandidatesAsync(h.Auditor, loan.Id));
        Assert.Equal("Giải ngân", candidate.Side);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [candidate.JournalLineId]);
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => s.Loans.LinkAsync(h.Preparer, loan.Id, [candidate.JournalLineId])));

        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 1));
        Assert.Equal(6_027_397m, await BalanceAsync(s, h.Acc["INT_EXP"]));
        Assert.Equal(ErrorCodes.PeriodAccrued, await CodeOf(() => s.Loans.AddRateAsync(h.Preparer, loan.Id, new(2026, 1, 20), 12m, "Phụ lục 01")));
        await s.Loans.AddRateAsync(h.Preparer, loan.Id, new(2026, 2, 15), 12m, "Phụ lục 01");

        var repayment = await MoveAsync(h, s, new(2026, 2, 20), 500_000_000, drawdown: false);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [repayment]);
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 2));
        // 14 days × 1e9 × 10% + 5 days × 1e9 × 12% + 9 days × 5e8 × 12% = 254e9 / 36,500
        Assert.Equal(6_027_397m + 6_958_904m, await BalanceAsync(s, h.Acc["INT_EXP"]));
        Assert.Equal(-(6_027_397m + 6_958_904m), await BalanceAsync(s, h.Acc["INT_ACC"]));

        var row = Assert.Single(await s.Loans.RegisterAsync(h.Auditor, new(2026, 2, 28)));
        Assert.Equal((1_000_000_000m, 500_000_000m, 500_000_000m, 12m, true, 12_986_301m),
            (row.Drawn, row.Repaid, row.Outstanding, row.CurrentRatePercent!.Value, row.DueWithin12Months, row.InterestAccrued));
        Assert.Equal(0m, Assert.Single(await s.Loans.ReconcileAsync(h.Auditor, new(2026, 2, 28))).Difference);

        // A drawdown dated in an accrued period cannot be linked without recomputing that period; unlinked it shows as a difference.
        var late = await MoveAsync(h, s, new(2026, 2, 25), 100_000_000, drawdown: true);
        Assert.Equal(ErrorCodes.PeriodAccrued, await CodeOf(() => s.Loans.LinkAsync(h.Preparer, loan.Id, [late])));
        Assert.Equal(100_000_000m, Assert.Single(await s.Loans.ReconcileAsync(h.Auditor, new(2026, 2, 28))).Difference);

        // Runs reverse latest first; their vouchers belong to the loan module.
        var runs = await s.Loans.RunsAsync(h.Auditor);
        var feb = runs.First();
        Assert.Equal(ErrorCodes.PeriodAccrued, await CodeOf(() => s.Loans.ReverseRunAsync(h.Approver, runs.Last().Id, "x")));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Engine.ReverseAsync(h.Approver, feb.VoucherId!.Value, new(2026, 2, 28), "x")));
        await s.Loans.ReverseRunAsync(h.Approver, feb.Id, "Sót giải ngân 25/02");
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [late]);
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 2));
        Assert.Equal(0m, Assert.Single(await s.Loans.ReconcileAsync(h.Auditor, new(2026, 2, 28))).Difference);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Loans.CloseAsync(h.Preparer, loan.Id)));
    }

    [Fact]
    public async Task UsdLoan_InterestInLoanCurrency_ConvertedAtRunRate_FirstRunGuard_AndClose()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var loan = await s.Loans.CreateAsync(h.Preparer, new LoanInput("KU-USD", "Vay USD thanh toán nhập khẩu", h.Partner["VCB"], h.Acc["LOAN"], h.Acc["INT_EXP"],
            h.Acc["INT_ACC"], 200_000, new(2026, 1, 1), new(2027, 6, 30), 6m, DayCountBasis.Actual360, "USD"));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, new(2026, 1, 1), new(2026, 1, 1), "Giải ngân USD",
        [
            new VoucherLineInput(h.Acc["USDBANK"], Side.Debit, 2_500_000_000, null, "USD", 100_000, 25_000),
            new VoucherLineInput(h.Acc["LOAN"], Side.Credit, 2_500_000_000, h.Partner["VCB"], "USD", 100_000, 25_000),
        ]));
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await LoanLineAsync(h, s, v.Id)]);

        Assert.Equal(ErrorCodes.InterestPending, await CodeOf(async () => await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 2), [new FxRate("USD", 25_400, 25_400)])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(async () => await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 1))));
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 1), [new FxRate("USD", 25_400, 25_400)]);
        // 100,000 × 6% × 31 / 360 = 516.67 USD × 25,400
        Assert.Equal(13_123_418m, await BalanceAsync(s, h.Acc["INT_EXP"]));
        var accrued = await s.Db.JournalLines.AsNoTracking().SingleAsync(l => l.AccountId == h.Acc["INT_ACC"]);
        Assert.Equal(("USD", 516.67m), (accrued.ForeignCurrency, accrued.ForeignAmount!.Value));

        var row = Assert.Single(await s.Loans.RegisterAsync(h.Auditor, new(2026, 1, 31)));
        Assert.Equal((100_000m, false), (row.OutstandingForeign!.Value, row.DueWithin12Months));

        var repay = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, new(2026, 2, 5), new(2026, 2, 5), "Trả hết nợ gốc USD",
        [
            new VoucherLineInput(h.Acc["LOAN"], Side.Debit, 2_540_000_000, h.Partner["VCB"], "USD", 100_000, 25_400),
            new VoucherLineInput(h.Acc["USDBANK"], Side.Credit, 2_540_000_000, null, "USD", 100_000, 25_400),
        ]));
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await LoanLineAsync(h, s, repay.Id)]);
        // Đã trả hết gốc ngày 05/02 nhưng mới trích lãi đến 31/01: chưa được tất toán, nếu không sẽ mất lãi 01–04/02 (chị chốt 21/10/2026).
        Assert.Equal(ErrorCodes.InterestPending, await CodeOf(() => s.Loans.CloseAsync(h.Preparer, loan.Id)));
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 2), [new FxRate("USD", 25_400, 25_400)]);
        Assert.Equal(LoanStatus.Closed, (await s.Loans.CloseAsync(h.Preparer, loan.Id)).Status);
        Assert.Equal(0m, Assert.Single(await s.Loans.ReconcileAsync(h.Auditor, new(2026, 2, 28))).Difference);
    }

    [Fact]
    public async Task ContractRules_AndImmutability()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Loans.CreateAsync(h.Preparer, Vnd(h) with { PrincipalAccountId = h.Acc["AP"] })));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Loans.CreateAsync(h.Preparer, Vnd(h) with { MaturityDate = new(2025, 1, 1) })));
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        Assert.Equal(ErrorCodes.DuplicateCode, await CodeOf(() => s.Loans.CreateAsync(h.Preparer, Vnd(h))));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        var line = await MoveAsync(h, s, new(2026, 1, 10), 1_000, drawdown: true);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [line]);

        using (var s2 = h.NewScope())
        {
            var tracked = await s2.Db.LoanContracts.SingleAsync(l => l.Id == loan.Id);
            tracked.ContractAmount = 1;
            Assert.Equal(ErrorCodes.LedgerImmutable, (await Assert.ThrowsAsync<DomainException>(() => s2.Db.SaveChangesAsync())).Code);
        }
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("DELETE FROM loan_links"))).Message);
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("UPDATE loan_rates SET annual_rate_percent = 0"))).Message);
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("UPDATE loan_contracts SET maturity_date = start_date"))).Message);
    }

    private static async Task<(TestHost H, Scope S, LoanContract Loan, Guid Draw)> DrawnLoanAsync()
    {
        var h = await HostAsync();
        var s = h.NewScope();
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        var draw = await MoveAsync(h, s, new(2026, 1, 1), 1_000_000_000, drawdown: true);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [draw]);
        return (h, s, loan, draw);
    }

    private static Task<Guid> VoucherOfAsync(Scope s, Guid lineId)
        => (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where l.Id == lineId select e.VoucherId).SingleAsync();

    [Fact]
    public async Task LoanRepaidOnTheFirstDayOfAPeriod_CanBeClosed_WhenThatPeriodIsAccruedWithZeroInterest()
    {
        var (h, s, loan, _) = await DrawnLoanAsync();
        using var _h = h; using var _s = s;
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 2, 1), 1_000_000_000, drawdown: false)]);
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 1));
        Assert.Equal(ErrorCodes.InterestPending, await CodeOf(() => s.Loans.CloseAsync(h.Preparer, loan.Id)));
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 2));   // trả ngày 01/02: tháng 2 không có lãi
        // Kỳ 2 đã trích (lãi 0): không được gắn thêm giải ngân trong kỳ đó mà không trích lại.
        var late = await MoveAsync(h, s, new(2026, 2, 10), 100_000_000, drawdown: true);
        Assert.Equal(ErrorCodes.PeriodAccrued, await CodeOf(() => s.Loans.LinkAsync(h.Preparer, loan.Id, [late])));
        Assert.Equal(LoanStatus.Closed, (await s.Loans.CloseAsync(h.Preparer, loan.Id)).Status);
    }

    [Fact]
    public async Task ReversingAnInterestRun_ReopensTheClosedLoan_SoReaccrualKeepsItsInterest()
    {
        var (h, s, loan, _) = await DrawnLoanAsync();
        using var _h = h; using var _s = s;
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 21), 1_000_000_000, drawdown: false)]);
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 1));
        await s.Loans.CloseAsync(h.Preparer, loan.Id);
        var interest = await BalanceAsync(s, h.Acc["INT_EXP"]);
        Assert.Equal(5_479_452m, interest);   // 1 tỷ × 10% × 20 / 365
        await s.Loans.ReverseRunAsync(h.Approver, (await s.Loans.RunsAsync(h.Auditor)).First().Id, "Trích lại");
        Assert.Equal(LoanStatus.Active, (await s.Loans.RegisterAsync(h.Auditor, new(2026, 1, 31))).Single().Status);
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 1));
        Assert.Equal(interest, await BalanceAsync(s, h.Acc["INT_EXP"]));
        Assert.Equal(LoanStatus.Closed, (await s.Loans.CloseAsync(h.Preparer, loan.Id)).Status);
    }

    [Fact]
    public async Task LinkedVoucher_CannotBeReversedInAnAccruedPeriod_AndItsReversalIsNeverOfferedAsARepayment()
    {
        var (h, s, loan, draw) = await DrawnLoanAsync();
        using var _h = h; using var _s = s;
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 1));
        var voucher = await VoucherOfAsync(s, draw);
        Assert.Equal(ErrorCodes.PeriodAccrued, await CodeOf(() => s.Engine.ReverseAsync(h.Approver, voucher, new(2026, 1, 31), "Nhầm khế ước")));
        await s.Loans.ReverseRunAsync(h.Approver, (await s.Loans.RunsAsync(h.Auditor)).First().Id, "Giải ngân nhầm");
        var rev = await s.Engine.ReverseAsync(h.Approver, voucher, new(2026, 1, 31), "Nhầm khế ước");
        Assert.Empty(await s.Loans.CandidatesAsync(h.Auditor, loan.Id));
        var mirror = await LoanLineAsync(h, s, rev.Id);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Loans.LinkAsync(h.Preparer, loan.Id, [mirror])));
        Assert.Equal(0m, (await s.Loans.RegisterAsync(h.Auditor, new(2026, 1, 31))).Single().Outstanding);
    }

    /// <summary>LT23: đảo phiếu trả gốc ở kỳ sau; dư từng ngày phải khớp sổ cái và "đã trả" không biến thành giải ngân.</summary>
    [Fact]
    public async Task V13_ReversedRepayment_KeepsTheBalanceOfEveryPastDay()
    {
        var (h, s, loan, _) = await DrawnLoanAsync();
        using var _h = h; using var _s = s;
        var pay = await MoveAsync(h, s, new(2026, 1, 20), 300_000_000, drawdown: false);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [pay]);
        await s.Engine.ReverseAsync(h.Approver, await VoucherOfAsync(s, pay), new(2026, 2, 10), "Trả nhầm");
        foreach (var (day, repaid) in new[] { (new DateOnly(2026, 1, 19), 0m), (new(2026, 1, 31), 300_000_000m), (new(2026, 2, 9), 300_000_000m), (new(2026, 2, 10), 0m) })
        {
            var r = (await s.Loans.RegisterAsync(h.Auditor, day)).Single();
            Assert.Equal((1_000_000_000m, repaid, 1_000_000_000m - repaid), (r.Drawn, r.Repaid, r.Outstanding));
            Assert.Equal(0m, Assert.Single(await s.Loans.ReconcileAsync(h.Auditor, day)).Difference);
        }
        // Lãi tháng 1 tính trên dư theo sổ: 19 ngày × 1 tỷ + 12 ngày × 700 triệu.
        await s.Loans.AccrueAsync(h.Approver, await PeriodAsync(h, s, 1));
        Assert.Equal(Math.Round((19 * 1_000_000_000m + 12 * 700_000_000m) * 0.1m / 365, 0, MidpointRounding.AwayFromZero), await BalanceAsync(s, h.Acc["INT_EXP"]));
    }
}
