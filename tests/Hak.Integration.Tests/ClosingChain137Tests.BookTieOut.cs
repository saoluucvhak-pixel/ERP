using Hak.Application.Accounting;
using Hak.Application.Books;
using Hak.Domain.Books;

namespace Hak.Integration.Tests;

/// <summary>Đối chiếu chéo sổ S36, S37, S51, S52 trên hệ thống tài khoản của TT99, TT133: số dư, phát sinh phải bằng cả Bảng cân đối số phát sinh lẫn Sổ Cái cùng kỳ.</summary>
public partial class ClosingChain137Tests
{
    private static async Task<(decimal Opening, decimal Debit, decimal Credit, decimal Closing)> BothAsync(Books b, string account)
    {
        var tb = await b.S.Ledger.TrialBalanceAsync(b.H.Auditor, Mar1, Mar31, rollup: true);
        var row = tb.Rows.Concat(tb.Groups).Single(r => r.AccountId == b.A[account]);
        var main = await b.S.Ledger.MainLedgerAsync(b.H.Auditor, b.A[account], Mar1, Mar31);
        var found = (row.OpeningDebit - row.OpeningCredit, row.PeriodDebit, row.PeriodCredit, row.ClosingDebit - row.ClosingCredit);
        Assert.Equal((main.OpeningDebit - main.OpeningCredit, main.TotalDebit, main.TotalCredit, main.ClosingDebit - main.ClosingCredit), found);
        return found;
    }

    [Fact]
    public async Task CostBooksAndCostCard_EqualTheTrialBalanceAndTheMainLedger()
    {
        var (b, costing, obj, march) = await WorkshopAsync(); using var _ = b; var (h, s) = (b.H, b.S);
        var run = await costing.RunAsync(h.Approver, obj, march, 5 * M, "Kiểm kê"); var books = new DetailBookService(s.Db);
        foreach (var code in new[] { "154", "621", "622", "627", "632" })
        {
            var x = await books.CostAsync(h.Auditor, b.A[code], Mar1, Mar31, CostSplit.Auto, []);
            Assert.Equal(await BothAsync(b, code), (x.Opening.Total, x.TotalDebit.Total, x.TotalCredit.Total, x.Closing.Total));
            Assert.Equal(x.TotalDebit.Total, x.Rows.Sum(r => r.Total));
        }
        var card = await books.CostCardAsync(h.Auditor, run.Id, WipSplit.Ratio); var wip = await BothAsync(b, "154");
        Assert.Equal((wip.Opening, wip.Closing), (card.Opening.Total, card.Closing.Total));
        Assert.Equal(wip.Closing, card.Opening.Total + card.Incurred.Total - card.Output.Total);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task CapitalAndConstructionBooks_EqualTheTrialBalanceAndTheMainLedger(bool tt99)
    {
        using var b = await StartAsync(tt99); var (h, s) = (b.H, b.S);
        await b.PostAsync(new(2026, 2, 1), b.D(b.Vnd, 1_000 * M, cf: "31"), b.C(b.Capital, 1_000 * M));
        await b.PostAsync(new(2026, 3, 5), b.D(b.Vnd, 300 * M, cf: "31"), b.C(b.Capital, 200 * M), b.C("4112", 100 * M));
        await b.PostAsync(new(2026, 3, 9), b.D("4112", 40 * M), b.C("4118", 40 * M));
        var capital = await new DetailBookService(s.Db).CapitalAsync(h.Auditor, Mar1, Mar31);
        Assert.Equal(await BothAsync(b, "411"), (-capital.Opening.Sum(), capital.TotalDecrease.Sum(), capital.TotalIncrease.Sum(), -capital.Closing.Sum()));
        Assert.Equal(capital.Closing, capital.Rows[^1].Balance);

        await b.PostAsync(new(2026, 2, 5), b.D("2412", 50 * M), b.C("331", 50 * M, b.Supplier));
        await b.PostAsync(new(2026, 3, 6), b.D("2412", 70 * M), b.C("331", 70 * M, b.Supplier));
        await b.PostAsync(new(2026, 3, 20), b.D("331", 5 * M, b.Supplier), b.C("2412", 5 * M));           // nhà thầu giảm giá: chi phí âm
        var svc = new ConstructionService(s.Db, s.Audit, h.Clock); var project = await svc.SaveProjectAsync(h.Preparer, null, new("NX", "Nhà xưởng"));
        foreach (var l in await svc.CostLinesAsync(h.Auditor, new(2026, 1, 1), Mar31, true)) await svc.ClassifyAsync(h.Preparer, l.JournalLineId, [new(project, ConstructionCostKind.Building, l.Amount)]);
        var x = await svc.BookAsync(h.Auditor, project, Mar1, Mar31); var ledger = await BothAsync(b, "2412");
        Assert.Equal((ledger.Opening, ledger.Debit - ledger.Credit, ledger.Closing), (x.OpeningCost.Total - x.OpeningHandedOver, x.Period.Total - x.PeriodHandedOver, x.SinceStart.Total - x.SinceStartHandedOver));
        Assert.Equal(0, x.Unassigned);
    }
}
