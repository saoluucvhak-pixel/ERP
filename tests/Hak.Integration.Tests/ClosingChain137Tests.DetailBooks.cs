using Hak.Application.Accounting;
using Hak.Application.Production;
using Hak.Domain.Common;

namespace Hak.Integration.Tests;

/// <summary>Sổ S36, S37, S51, S52 trên hệ thống tài khoản thật của TT99, TT133: mọi số phải khớp Bảng cân đối số phát sinh và Sổ Cái cùng kỳ.</summary>
public partial class ClosingChain137Tests
{
    private static async Task<(TrialBalanceRow Tb, MainLedger Main)> BothAsync(Books b, string account)
    {
        var tb = await b.S.Ledger.TrialBalanceAsync(b.H.Auditor, Mar1, Mar31, rollup: true);
        return (tb.Rows.Concat(tb.Groups).Single(r => r.AccountId == b.A[account]), await b.S.Ledger.MainLedgerAsync(b.H.Auditor, b.A[account], Mar1, Mar31));
    }

    [Fact]
    public async Task ExpenseBook_SplitsByCounterOrSubAccount_AndAgreesWithTrialBalanceAndMainLedger()
    {
        var (b, costing, obj, march) = await WorkshopAsync(); using var _ = b; var (h, s) = (b.H, b.S);
        await costing.RunAsync(h.Approver, obj, march, 5 * M, "Kiểm kê");
        foreach (var code in new[] { "154", "621", "622", "627", "632" })
            foreach (var byCounter in new[] { false, true })
            {
                var x = await s.Ledger.ExpenseBookAsync(h.Auditor, b.A[code], Mar1, Mar31, byCounter);
                var (tb, main) = await BothAsync(b, code);
                Assert.Equal((tb.OpeningDebit - tb.OpeningCredit, tb.PeriodDebit, tb.PeriodCredit, tb.ClosingDebit - tb.ClosingCredit), (x.Opening, x.Debit, x.Credit, x.Closing));
                Assert.Equal((main.TotalDebit, main.TotalCredit, main.ClosingDebit - main.ClosingCredit), (x.Debit, x.Credit, x.Closing));
                Assert.Equal((x.Debit, x.Debit, x.Closing), (x.Rows.Sum(r => r.Amount), x.DebitParts.Sum(), x.Opening + x.Debit - x.Credit));
                if (x.BySubAccount) Assert.Equal((x.Opening, x.Credit, x.Closing), (x.OpeningParts!.Sum(), x.CreditParts!.Sum(), x.ClosingParts!.Sum()));
            }

        // 154 nhận chi phí từ một chứng từ chuyển nhiều cặp: mỗi tài khoản nguồn một cột đúng số của nó.
        var wip = await s.Ledger.ExpenseBookAsync(h.Auditor, b.A["154"], Mar1, Mar31, true);
        Assert.Equal([("621", 40 * M), ("622", 20 * M), ("6274", 20 * M), ("6277", 10 * M)], wip.Columns.Select((c, i) => (c.Code, wip.DebitParts[i])).Take(4));
        Assert.Equal(["SX – Sản xuất"], wip.Products);
        var overhead = await s.Ledger.ExpenseBookAsync(h.Auditor, b.A["627"], Mar1, Mar31);
        Assert.True(overhead.BySubAccount);
        Assert.Equal([("6274", 20 * M), ("6277", 10 * M)], overhead.Columns.Select((c, i) => (c.Code, overhead.DebitParts[i])));
        Assert.All(overhead.ClosingParts!, v => Assert.Equal(0m, v));                       // đã chuyển hết sang dở dang
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Ledger.ExpenseBookAsync(h.Preparer with { Permissions = new HashSet<string>() }, b.A["154"], Mar1, Mar31)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Ledger.ExpenseBookAsync(h.Auditor, b.A["154"], new(2025, 12, 1), Mar31)));
    }

    [Theory]
    [InlineData(5, null)] [InlineData(0, 60.0)]
    public async Task CostCard_FollowsTheWipAccount_BeforeAndAfterCosting_AndAfterReversal(int wipM, double? percent)
    {
        var (b, costing, obj, march) = await WorkshopAsync(); using var _ = b; var (h, s) = (b.H, b.S);
        async Task<CostCard> Card()
        {
            var c = await costing.CostCardAsync(h.Auditor, obj, Mar1, Mar31);
            var (tb, main) = await BothAsync(b, "154");
            Assert.Equal((tb.OpeningDebit, tb.ClosingDebit), (c.Opening, c.Closing));
            Assert.Equal(main.ClosingDebit, c.Opening + c.Incurred - c.Cost);
            Assert.Equal(c.Incurred, c.IncurredParts.Sum());
            Assert.Equal(c.Columns.Count, c.IncurredParts.Count);
            return c;
        }
        var before = await Card();
        Assert.Equal((90 * M, 80 * M, 10 * M, false), (before.Incurred, before.Cost, before.Closing, before.Costed));       // giá thành còn là giá tạm

        var idle = percent is null ? 0 : 8 * M;
        var run = await costing.RunAsync(h.Approver, obj, march, wipM * M, "Kiểm kê", null, percent is { } p ? new OverheadCapacityInput(20 * M, (decimal)p) : null);
        var after = await Card();
        Assert.Equal((run.ActualCost, run.ClosingWip, true, (decimal?)10m), (after.Cost, after.Closing, after.Costed, after.OutputQuantity));
        Assert.Equal((90 * M - idle, idle), (after.Incurred, after.IdleOverhead));
        Assert.Equal(["621", "622", "6274", "6277"], after.Columns.Take(4).Select(c => c.Code));

        await costing.ReverseAsync(h.Approver, run.Id, "Tính lại");
        var again = await Card();
        Assert.Equal((90 * M, 80 * M, 10 * M, false), (again.Incurred, again.Cost, again.Closing, again.Costed));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => costing.CostCardAsync(h.Auditor, Guid.NewGuid(), Mar1, Mar31)));
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task CapitalBook_KeepsCapitalAndPremiumApart_AndAgreesWithTheTrialBalance(bool tt99)
    {
        using var b = await StartAsync(tt99); var (h, s) = (b.H, b.S);
        await b.PostAsync(new(2026, 2, 1), b.D(b.Vnd, 1_000 * M, cf: "31"), b.C(b.Capital, 1_000 * M));
        await b.PostAsync(new(2026, 3, 5), b.D(b.Vnd, 300 * M, cf: "31"), b.C(b.Capital, 200 * M), b.C("4112", 100 * M));
        await b.PostAsync(new(2026, 3, 9), b.D("4112", 40 * M), b.C("4118", 40 * M));
        var x = await s.Ledger.CapitalBookAsync(h.Auditor, Mar1, Mar31);
        Assert.Equal([1_000 * M, 0m, 0m, 0m], x.Opening);
        Assert.Equal([0m, 40 * M, 0m, 0m], x.Decrease);
        Assert.Equal([200 * M, 100 * M, 0m, 40 * M], x.Increase);
        Assert.Equal([1_200 * M, 60 * M, 0m, 40 * M], x.Closing);
        Assert.Equal(x.Closing, x.Opening.Select((v, i) => v + x.Rows.Where(r => r.Column == i).Sum(r => r.Amount)));
        var (tb, main) = await BothAsync(b, "411");
        Assert.Equal((tb.OpeningCredit, tb.PeriodDebit, tb.PeriodCredit, tb.ClosingCredit), (x.Opening.Sum(), x.Decrease.Sum(), x.Increase.Sum(), x.Closing.Sum()));
        Assert.Equal((main.TotalDebit, main.TotalCredit, main.Rows.Count), (x.Decrease.Sum(), x.Increase.Sum(), x.Rows.Count));
        Assert.StartsWith("411 – ", Assert.Single(x.Accounts));
    }

    [Fact]
    public async Task ConstructionBook_SplitsByAccountTag_ShowsWhatIsUntagged_AndAccumulatesToTheBalance()
    {
        using var b = await StartAsync(true); var (h, s) = (b.H, b.S);
        await s.Setup.AddChildAccountAsync(h.Admin, b.A["2412"], "24121", "Xưởng 2, xây lắp", new(ReportTags: "XD_XL"));
        await s.Setup.AddChildAccountAsync(h.Admin, b.A["2412"], "24122", "Xưởng 2, thiết bị cần lắp", new(ReportTags: "XD_TBL"));
        await s.Setup.AddChildAccountAsync(h.Admin, b.A["2412"], "24129", "Xưởng 2, chưa phân loại");
        foreach (var a in s.Db.Accounts.Where(a => a.CompanyId == h.CompanyId && a.Code.StartsWith("2412"))) b.A[a.Code] = a.Id;
        await b.PostAsync(new(2026, 1, 5), b.D("24121", 50 * M), b.C("331", 50 * M, b.Supplier));
        await b.PostAsync(new(2026, 3, 5), b.D("24121", 30 * M), b.D("24122", 70 * M), b.C("331", 100 * M, b.Supplier));
        await b.PostAsync(new(2026, 3, 6), b.D("24129", 4 * M), b.C("331", 4 * M, b.Supplier));
        await b.PostAsync(new(2026, 3, 20), b.D("331", 5 * M, b.Supplier), b.C("24121", 5 * M));          // giảm giá: số âm
        var x = await s.Ledger.ConstructionBookAsync(h.Auditor, b.A["2412"], Mar1, Mar31);
        Assert.Equal([50 * M, 0m, 0m, 0m, 0m, 0m], x.Opening);
        Assert.Equal([25 * M, 70 * M, 0m, 0m, 0m, 4 * M], x.Period);
        Assert.Equal([75 * M, 70 * M, 0m, 0m, 0m, 4 * M], x.Closing);
        Assert.Equal(x.Closing, x.Quarter); Assert.Equal(x.Closing, x.Year); Assert.Equal(new DateOnly(2026, 1, 1), x.QuarterStart);   // khởi công trong quý, trong năm
        Assert.Equal(["24129"], x.Untagged); Assert.Single(x.Rows, r => r.Column is null);
        var (tb, main) = await BothAsync(b, "2412");
        Assert.Equal((tb.OpeningDebit, tb.PeriodDebit - tb.PeriodCredit, tb.ClosingDebit), (x.Opening.Sum(), x.Period.Sum(), x.Closing.Sum()));
        Assert.Equal((main.TotalDebit - main.TotalCredit, main.Rows.Count), (x.Rows.Sum(r => r.Amount), x.Rows.Count));
    }
}
