using Hak.Application.Management;
using Hak.Domain.Common;
using Hak.Domain.Ledger;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP-10 đợt D: kết quả theo bộ phận phân nhóm theo khai báo trên bước kết chuyển, cộng lên cấp trên theo cơ cấu lúc phát sinh.</summary>
public partial class TaxBudgetTests
{
    private static async Task RulesAsync(Fx fx, bool grouped = true)
    {
        var (h, s) = (fx.H, fx.S);
        var id = (await s.Closing.CreateRuleSetAsync(h.Admin, "KC", D(1, 1), null, [new("Doanh thu", "SALESREV", "RESULT", ResultGroup: grouped ? "Revenue" : null),
            new("Chi phí", "EXP", "RESULT", ResultGroup: grouped ? "Expense" : null), new("Lãi lỗ", "RESULT", "RETAINED")])).Id;
        await s.Closing.ActivateRuleSetAsync(h.Admin, id);
    }

    [Fact]
    public async Task Erp10_Refund_ByAnotherCenter_StaysAnExpenseReduction_AndCenterAIsUnchanged()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var (_, a, b) = await CentersAsync(fx);
        await RulesAsync(fx);
        await fx.Manual(D(3, 6), fx.L("EXP", Side.Debit, 100, a), fx.L("EQUITY", Side.Credit, 100));
        await fx.Manual(D(3, 7), fx.L("EXP", Side.Credit, 100, b), fx.L("BANK", Side.Debit, 100));
        foreach (var day in new[] { 7, 8 })
        {
            if (day == 8) await fx.Manual(D(3, 8), fx.L("EXP", Side.Credit, 10, b), fx.L("BANK", Side.Debit, 10));
            var one = await fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(3, day), a);
            Assert.Equal((0m, 100m, -100m), (one.Revenue, one.Expense, one.Profit));
        }
        var all = await fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(3, 8));
        Assert.Equal((0m, -110m, 110m), (all.Rows.Single(r => r.Id == b).Revenue, all.Rows.Single(r => r.Id == b).Expense, all.Rows.Single(r => r.Id == b).Profit));
        Assert.Equal(-110m, Assert.Single(all.Details, d => d.CostCenterId == b).Amount);
        // Đối chiếu cả ba chỉ tiêu với sổ: chi phí thuần = số dư Nợ thuần của EXP trong kỳ, doanh thu 0.
        Assert.Equal((0m, await fx.Bal("EXP", 3, 8), -await fx.Bal("EXP", 3, 8)), (all.Revenue, all.Expense, all.Profit));
    }

    [Fact]
    public async Task Erp10_StepsWithoutAGroup_AreShownAsUnclassified_NotGuessed_AndGroupsCanBeSetOnAnActiveSet()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var (_, a, _) = await CentersAsync(fx);
        await RulesAsync(fx, grouped: false);
        await fx.Manual(D(3, 6), fx.L("EXP", Side.Debit, 100, a), fx.L("EQUITY", Side.Credit, 100));
        var pnl = await fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal((0m, 0m, 100m), (pnl.Revenue, pnl.Expense, pnl.Unclassified));
        Assert.Contains(pnl.Notes, n => n.Contains("chưa khai nhóm") && n.Contains("EXP"));
        var set = (await s.Closing.ListRuleSetsAsync(h.Auditor)).Single(r => r.Status == "Active");
        await s.Closing.SetResultGroupsAsync(h.Admin, set.Id, ["Revenue", "Expense", null]);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Closing.SetResultGroupsAsync(h.Admin, set.Id, ["Revenue"])));
        Assert.Equal(ErrorCodes.RuleInvalid, await CodeOf(() => s.Closing.SetResultGroupsAsync(h.Admin, set.Id, ["Lãi", null, null])));
        var after = await fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal((0m, 100m, 0m), (after.Revenue, after.Expense, after.Unclassified));
        Assert.Equal(["Revenue", "Expense", null], (await s.Closing.ListRuleSetsAsync(h.Auditor)).Single(r => r.Id == set.Id).Steps.Select(x => x.ResultGroup));
    }

    [Fact]
    public async Task Erp10_Reparent_KeepsMarchUnderTheOldParent_ByDefault_CurrentViewIsLabelled_AndBudgetAndLedgerAgree()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var (parent, a, _) = await CentersAsync(fx);
        await RulesAsync(fx);
        var budget = await fx.Budgets.SaveAsync(h.Preparer, null, new(h.FiscalYearId, "NS", [new(h.Acc["EXP"], 1_000, parent, 3)]));
        await fx.Budgets.SubmitAsync(h.Preparer, budget.Id); await fx.Budgets.ApproveAsync(h.Approver, budget.Id);
        await fx.Manual(D(3, 6), fx.L("EXP", Side.Debit, 100, a), fx.L("EQUITY", Side.Credit, 100));
        async Task<decimal> March(CostCenterBasis basis = CostCenterBasis.History) => (await fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(3, 31), basis: basis)).Rows.Single(x => x.Id == parent).Expense;
        Assert.Equal(100m, await March());

        h.Clock.UtcNow = new DateTime(2026, 4, 15, 8, 0, 0, DateTimeKind.Utc);
        var version = await s.Db.CostCenters.Where(c => c.Id == a).Select(c => c.RowVersion).SingleAsync();
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Centers.SaveAsync(h.Admin, a, new("NM1", "Nhà máy 1", null, true, DateOnly.MinValue), version)));
        await fx.Centers.SaveAsync(h.Admin, a, new("NM1", "Nhà máy 1", null, true, D(4, 1)), version);
        await fx.Manual(D(4, 2), fx.L("EXP", Side.Debit, 50, a), fx.L("EQUITY", Side.Credit, 50));

        Assert.Equal(100m, await March());                                           // theo lịch sử: tháng 3 A vẫn thuộc X
        Assert.Equal(0m, await March(CostCenterBasis.Current));                      // theo cơ cấu hiện tại: có nhãn rõ
        Assert.Contains((await fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(3, 31), basis: CostCenterBasis.Current)).Notes, n => n.Contains("cơ cấu bộ phận hiện tại"));
        var april = await fx.Centers.PnlAsync(h.Auditor, D(4, 1), D(4, 30));
        Assert.Equal((0m, 50m), (april.Rows.Single(x => x.Id == parent).Expense, april.Rows.Single(x => x.Id == a).Expense));
        Assert.Equal(100m, (await fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(4, 30), parent)).Expense);   // lọc theo X: chỉ phần A thuộc X
        Assert.Equal(100m, (await s.Ledger.AccountLedgerAsync(h.Auditor, h.Acc["EXP"], D(3, 1), D(4, 30), costCenterId: parent)).TotalDebit);
        Assert.Equal(100m, (await fx.Budgets.CompareAsync(h.Auditor, h.FiscalYearId, 4))!.Rows.Single().Actual);
    }

    [Fact]
    public async Task Reparent_WithInterleavedDates_CannotMakeTwoCentersEachOthersParentInThePast()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var (parent, a, _) = await CentersAsync(fx);   // a thuộc parent
        await RulesAsync(fx);
        await fx.Manual(D(4, 6), fx.L("EXP", Side.Debit, 100, a), fx.L("EQUITY", Side.Credit, 100));
        h.Clock.UtcNow = new DateTime(2026, 7, 15, 8, 0, 0, DateTimeKind.Utc);
        async Task MoveAsync(Guid id, Guid? to, DateOnly from)
        {
            var c = await s.Db.CostCenters.AsNoTracking().SingleAsync(x => x.Id == id);
            await fx.Centers.SaveAsync(h.Admin, id, new(c.Code, c.Name, to, true, from), c.RowVersion);
        }
        await MoveAsync(a, null, D(6, 1));                                                                       // a tách ra gốc từ 1/6
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => MoveAsync(parent, a, D(3, 1))));            // tháng 3 đến tháng 5 a vẫn thuộc parent
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => MoveAsync(parent, a, D(5, 31))));
        await MoveAsync(parent, a, D(6, 1));                                                                     // đúng ngày đã tách thì được
        foreach (var month in new[] { 4, 6 })
        {
            var pnl = await fx.Centers.PnlAsync(h.Auditor, D(4, 1), D(month, 30));
            Assert.Equal(100m, pnl.Expense);
            Assert.Equal(pnl.Expense, pnl.Rows.Sum(r => r.OwnExpense));   // mọi số trong tổng đều có dòng
        }
    }
}
