namespace Hak.Integration.Tests;

/// <summary>ERP-10 đợt E: tổng ngân sách không cộng trần con, hạn mức giao nhau thì không đưa ra số tổng.</summary>
public partial class TaxBudgetTests
{
    [Fact]
    public async Task Erp10_BudgetTotal_SkipsNestedCaps_AndRefusesATotal_WhenCapsOverlapWithoutNesting()
    {
        using var fx = await SetupAsync(); var h = fx.H;
        var (_, a, b) = await CentersAsync(fx);
        var nested = await fx.Budgets.SaveAsync(h.Preparer, null, new(h.FiscalYearId, "Lồng nhau", [new(h.Acc["EXP"], 100_000_000, null, null), new(h.Acc["EXP"], 10_000_000, a, 3)]));
        var overlap = await fx.Budgets.SaveAsync(h.Preparer, null, new(h.FiscalYearId, "Giao nhau", [new(h.Acc["EXP"], 100, a, null), new(h.Acc["EXP"], 50, null, 3)]));
        var apart = await fx.Budgets.SaveAsync(h.Preparer, null, new(h.FiscalYearId, "Rời nhau", [new(h.Acc["EXP"], 100, a, null), new(h.Acc["EXP"], 200, b, null)]));
        var list = await fx.Budgets.ListAsync(h.Auditor);

        var n = list.Single(x => x.Id == nested.Id);
        Assert.Equal(100_000_000m, n.Total);
        Assert.Equal([null, 1], n.Lines.Select(l => l.WithinLine));
        Assert.Contains(n.TotalNotes!, x => x.Contains("trần con"));

        var o = list.Single(x => x.Id == overlap.Id);
        Assert.Null(o.Total);
        Assert.Contains(o.TotalNotes!, x => x.Contains("có phần chung"));
        Assert.All(o.Lines, l => Assert.Null(l.WithinLine));

        var p = list.Single(x => x.Id == apart.Id);
        Assert.Equal((300m, 0), (p.Total, p.TotalNotes!.Count));
    }
}
