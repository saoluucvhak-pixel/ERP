using Hak.Application.Accounting;
using Hak.Application.Reports;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>V13.2 LT15, LT19: đảo số dư đầu kỳ rồi nhập lại thì đầu kỳ chỉ có số mới, không sinh phát sinh hay dòng tiền giả.</summary>
public class OpeningReversalTests
{
    private static readonly DateOnly Jan1 = new(2026, 1, 1), Dec31 = new(2026, 12, 31);

    private static readonly ReportDefinitionInput Flow = new("TEST-CF", "Dòng tiền (mẫu thử)", "Kiểm thử", null,
    [
        new("OPEN", "Đầu kỳ", "OPEN_D(CASH)"), new("IN", "Thu trong kỳ", "PS_D(CASH)"), new("OUT", "Chi trong kỳ", "PS_C(CASH)"),
        new("MOVE", "Đối ứng vốn", "MOV_D(CASH ; EQUITY) + MOV_C(CASH ; EQUITY)"), new("CF", "Dòng tiền", "CF(31)"), new("END", "Cuối kỳ", "BAL_D(CASH)"),
    ], []);

    private static VoucherInput Opening(TestHost h, DateOnly date, decimal amount) => new(VoucherTypes.OpeningBalance, date, date, "Số dư đầu kỳ",
        [new(h.Acc["CASH"], Side.Debit, amount, CashFlowCode: "31"), new(h.Acc["EQUITY"], Side.Credit, amount)]);

    [Fact]
    public async Task ReversedAndReimportedOpening_IsCountedOnce_EverywhereWithNoMovement()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var first = await h.PostedAsync(s, Opening(h, Jan1, 1_000));
        await s.Engine.ReverseAsync(h.Approver, first.Id, Jan1, "Nhập sai");
        await h.PostedAsync(s, Opening(h, Jan1, 1_000));

        var tb = (await s.Ledger.TrialBalanceAsync(h.Auditor, Jan1, Dec31)).Rows.Single(r => r.AccountCode == "CASH");
        Assert.Equal((1_000m, 0m, 0m, 1_000m), (tb.OpeningDebit, tb.PeriodDebit, tb.PeriodCredit, tb.ClosingDebit));
        var book = await s.Ledger.AccountLedgerAsync(h.Auditor, h.Acc["CASH"], Jan1, Dec31);
        Assert.Equal((1_000m, 0, 1_000m), (book.OpeningBalance, book.Rows.Count, book.ClosingBalance));

        var def = await s.Reports.SaveDraftAsync(h.Preparer, Flow);
        var run = await s.Reports.RunAsync(h.Auditor, def.Id, Jan1, Dec31);
        Assert.Equal("OPEN=1000 IN=0 OUT=0 MOVE=0 CF=0 END=1000", string.Join(" ", run.Lines.Select(l => $"{l.Code}={l.Value ?? 0:0}")));

        var journals = await new SpecialJournalService(s.Db).ReportAsync(h.Auditor, Jan1, Dec31);
        Assert.All(journals.Books.Where(b => b.Journal != Domain.Ledger.SpecialJournal.General), b => Assert.Empty(b.Entries));
    }

    /// <summary>Đảo vào ngày khác thì báo cáo giữa hai ngày có cả số cũ lẫn số mới, và cuối kỳ trước khác đầu kỳ sau.</summary>
    [Fact]
    public async Task OpeningReversal_OnAnotherDate_IsRefused_AndLeavesNothing()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var v = await h.PostedAsync(s, Opening(h, Jan1, 1_000));
        foreach (var date in new[] { new DateOnly(2026, 4, 10), new DateOnly(2027, 1, 1) })
        {
            var e = await Assert.ThrowsAsync<DomainException>(() => s.Engine.ReverseAsync(h.Approver, v.Id, date, "Nhập sai"));
            Assert.Contains("01/01/2026", e.Message);
            s.Db.ChangeTracker.Clear();
        }
        Assert.Equal(1_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["CASH"], new(2027, 12, 31)));
        await s.Engine.ReverseAsync(h.Approver, v.Id, Jan1, "Nhập sai");
        Assert.Equal(0m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["CASH"], Dec31));
    }

    /// <summary>Bút toán đảo nghiệp vụ thường trong kỳ vẫn là phát sinh: quy tắc mới chỉ dành cho số dư đầu kỳ.</summary>
    [Fact]
    public async Task ReversalOfAnOrdinaryVoucher_StaysAMovement()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var v = await h.PostedAsync(s, Opening(h, Jan1, 700) with { VoucherType = VoucherTypes.General });
        await s.Engine.ReverseAsync(h.Approver, v.Id, new(2026, 1, 9), "Ghi nhầm");
        var tb = (await s.Ledger.TrialBalanceAsync(h.Auditor, Jan1, Dec31)).Rows.Single(r => r.AccountCode == "CASH");
        Assert.Equal((0m, 700m, 700m), (tb.OpeningDebit, tb.PeriodDebit, tb.PeriodCredit));
    }
}
