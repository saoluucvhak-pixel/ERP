using Hak.Application.Accounting;
using Hak.Application.Fx;
using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Settlement;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Ca số học SO04, SO05, bảng GV và CP03, CP04 của prompt V13.5 mục 20, 21. Số kỳ vọng tính tay, không gọi hàm của phần mềm.</summary>
public class ReferenceFiguresTests
{
    private static DateOnly D(int m, int d) => new(2026, m, d);

    private static async Task<decimal> BalanceAsync(Scope s, Guid account)
        => (await s.Db.JournalLines.AsNoTracking().Where(l => l.AccountId == account).Select(l => new { l.Side, l.Amount }).ToListAsync()).Sum(l => (int)l.Side * l.Amount);

    private static async Task PostDraftAsync(TestHost h, Scope s, Voucher v)
    {
        await s.Engine.SubmitAsync(h.Preparer, v.Id);
        await s.Engine.ApproveAsync(h.Approver, v.Id);
        await s.Engine.PostAsync(h.Approver, v.Id);
    }

    private static async Task AccountsAsync(TestHost h, Scope s, params string[] codes)
    {
        foreach (var code in codes) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code + " (mã thử)")).Id;
    }

    private static async Task<StockDocument> StockAsync(TestHost h, Scope s, StockDocumentType type, Guid wh, Guid item, DateOnly date, decimal qty, decimal? value, string counter)
    {
        var d = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(type, wh, date, date, "Ca mẫu", [new StockLineInput(item, qty, value, h.Acc[counter])],
            PartnerId: counter == "AP" ? h.Partner["NCC01"] : null));
        return await s.Stock.PostDocumentAsync(h.Approver, d.Id);
    }

    [Fact]
    public async Task SO04_ForeignReceivable_40Of100Usd_Gains8000_AndLeaves60UsdAt1500000()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await AccountsAsync(h, s, "FXGAIN", "FXLOSS");
        await s.Setup.UpdateAccountAttributesAsync(h.Admin, h.Acc["AR"], true, OpenItemNature.Receivable, CashKind.None, NegativeBalancePolicy.None);
        h.Acc["BANKUSD"] = (await s.Setup.CreateAccountAsync(h.Admin, "BANKUSD", "Tiền gửi USD (mã thử)", cashKind: CashKind.Bank)).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "FX_REALIZED_GAIN", "FXGAIN");
        await s.Rules.SetRoleMappingAsync(h.Admin, "FX_REALIZED_LOSS", "FXLOSS");
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 5), D(3, 5), "Bán 100 USD",
            [new(h.Acc["AR"], Side.Debit, 2_500_000, h.Partner["KH01"], "USD", 100, 25_000), new(h.Acc["REV"], Side.Credit, 2_500_000)]));
        async Task<OpenItem> Item() => Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], D(3, 31)));

        await PostDraftAsync(h, s, await s.FxPayments.CreateDraftAsync(h.Preparer, new FxPaymentInput(D(3, 20), h.Acc["BANKUSD"], 25_200, "Thu 40 USD", [new FxSettleItem((await Item()).JournalLineId, 40)])));

        Assert.Equal((1_008_000m, 1_500_000m, -8_000m, 0m), (await BalanceAsync(s, h.Acc["BANKUSD"]), await BalanceAsync(s, h.Acc["AR"]), await BalanceAsync(s, h.Acc["FXGAIN"]), await BalanceAsync(s, h.Acc["FXLOSS"])));
        var left = await Item();
        Assert.Equal((60m, 1_500_000m), (left.OpenForeign!.Value, left.Open));
    }

    [Fact]
    public async Task SO05_Offset50_ThenCollect20_LeavesReceivable50_Payable30_AndOnly20InCash()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await Phase2Fixture.ConfigureAsync(h, s);
        var kh = h.Partner["KH01"];
        await h.PostedAsync(s, h.Sale(120, D(3, 1)));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 2), D(3, 2), "Mua hàng của KH01", [new(h.Acc["EXP"], Side.Debit, 80), new(h.Acc["AP"], Side.Credit, 80, kh)]));
        async Task<Guid> Line(string acc) => await s.Db.JournalLines.AsNoTracking().Where(l => l.AccountId == h.Acc[acc]).OrderBy(l => l.LineNo).Select(l => l.Id).FirstAsync();
        var (ar, ap) = (await Line("AR"), await Line("AP"));

        await PostDraftAsync(h, s, await s.DebtOffset.CreateDraftAsync(h.Preparer, new DebtOffsetInput(D(3, 10), kh, [new(ar, 50)], [new(ap, 50)], "BB cấn trừ")));
        await PostDraftAsync(h, s, await s.Documents.CreateAsync(h.Preparer, Phase2Fixture.Receipt(h, 20, D(3, 12), ar)));

        async Task<decimal> Open(string acc) => (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc[acc], kh, D(3, 31))).Sum(i => i.Open);
        Assert.Equal((50m, 30m), (await Open("AR"), await Open("AP")));
        var cash = await s.Db.Accounts.AsNoTracking().Where(a => a.CompanyId == h.CompanyId && a.CashKind != CashKind.None).Select(a => a.Id).ToListAsync();
        var moved = 0m;
        foreach (var a in cash) moved += await BalanceAsync(s, a);
        Assert.Equal(20m, moved);
    }

    /// <summary>Đầu kỳ 10 × 100, xuất 4, nhập 10 × 160, xuất 8. Tổng nguồn 2.600, cuối còn 8.</summary>
    [Theory]
    [InlineData(CostingMethod.Fifo, 400, 920, 1_280)]
    [InlineData(CostingMethod.MovingAverage, 400, 1_100, 1_100)]
    [InlineData(CostingMethod.MonthlyAverage, 520, 1_040, 1_040)]
    public async Task GV_ReferenceTable_StockLedgerAndGeneralLedgerAgree(CostingMethod method, int first, int second, int closing)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await AccountsAsync(h, s, "INV", "COGS");
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "K", "Kho")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, method, D(1, 1), "QĐ thử");
        var item = (await s.Stock.CreateItemAsync(h.Admin, "HH", "Hàng", "cái", "INV")).Id;
        await StockAsync(h, s, StockDocumentType.Receipt, wh, item, D(2, 1), 10, 1_000, "AP");
        var a = await StockAsync(h, s, StockDocumentType.Issue, wh, item, D(3, 5), 4, null, "COGS");
        await StockAsync(h, s, StockDocumentType.Receipt, wh, item, D(3, 10), 10, 1_600, "AP");
        var b = await StockAsync(h, s, StockDocumentType.Issue, wh, item, D(3, 20), 8, null, "COGS");
        if (method == CostingMethod.MonthlyAverage)
            await s.Stock.RunMonthlyCostingAsync(h.Approver, wh, await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.StartDate == D(3, 1)).Select(p => p.Id).SingleAsync());

        async Task<decimal> Cost(StockDocument d) => (await s.Stock.ExplainIssueCostAsync(h.Auditor, d.Id, 1)).Value!.Value;
        Assert.Equal((first, second), (await Cost(a), await Cost(b)));
        Assert.Equal((first + second, closing), (await BalanceAsync(s, h.Acc["COGS"]), await BalanceAsync(s, h.Acc["INV"])));
        Assert.All(await s.Stock.ReconcileAsync(h.Auditor, D(12, 31)), r => Assert.Equal(0m, r.Difference));
    }

    /// <summary>CP03: 100 + 500 + 200 + 100 − 150 − 30 = 720 cho 12 sản phẩm; bán 5. CP04: vật liệu tăng 120 thì giá vốn +50, thành phẩm +70, chạy lại không cộng hai lần.</summary>
    [Fact]
    public async Task CP03_CP04_ProductionCost_AndRecalculationAfterMaterialIncrease()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await AccountsAsync(h, s, "FG", "WIP", "COGS");
        await s.Rules.SetRoleMappingAsync(h.Admin, "COGS", "COGS");
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "K", "Kho")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.MovingAverage, D(1, 1), "QĐ thử");
        var item = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm", "cái", "FG")).Id;
        var svc = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var obj = (await svc.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", item, h.Acc["WIP"], 50))).Id;
        var march = await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.StartDate == D(3, 1)).Select(p => p.Id).SingleAsync();
        Task Wip(DateOnly d, string text, decimal amount) => h.PostedAsync(s, new VoucherInput(VoucherTypes.General, d, d, text, amount > 0
            ? [new(h.Acc["WIP"], Side.Debit, amount), new(h.Acc["EXP"], Side.Credit, amount)] : [new(h.Acc["EXP"], Side.Debit, -amount), new(h.Acc["WIP"], Side.Credit, -amount)]));
        await Wip(D(2, 28), "Dở dang đầu kỳ", 100);
        await Wip(D(3, 5), "Vật liệu", 500);
        await Wip(D(3, 6), "Nhân công", 200);
        await Wip(D(3, 7), "Chi phí chung", 100);
        await Wip(D(3, 8), "Thu hồi phế liệu", -30);
        await StockAsync(h, s, StockDocumentType.Receipt, wh, item, D(3, 20), 12, 600, "WIP");   // giá kế hoạch 50
        await StockAsync(h, s, StockDocumentType.Issue, wh, item, D(3, 25), 5, null, "COGS");
        async Task Check(decimal cost, decimal unit, decimal cogs, decimal stock)
        {
            var p = await svc.PreviewAsync(h.Auditor, obj, march, 150);
            Assert.Equal((cost, unit), (p.ActualCost, p.UnitCost));
            await svc.RunAsync(h.Approver, obj, march, 150, "Dở dang cuối kỳ");
            Assert.Equal((cogs, stock, 150m), (await BalanceAsync(s, h.Acc["COGS"]), await BalanceAsync(s, h.Acc["FG"]), await BalanceAsync(s, h.Acc["WIP"])));
        }
        await Check(720, 60, 300, 420);

        var run = await s.Db.ProductionCostRuns.AsNoTracking().SingleAsync();
        await svc.ReverseAsync(h.Approver, run.Id, "Vật liệu tăng 120");
        await Wip(D(3, 9), "Điều chỉnh giá vật liệu", 120);
        await Check(840, 70, 350, 490);
        Assert.All(await s.Stock.ReconcileAsync(h.Auditor, D(12, 31)), r => Assert.Equal(0m, r.Difference));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
