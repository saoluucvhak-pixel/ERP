using Hak.Application.Inventory;
using Hak.Application.Printing;
using Hak.Application.Production;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

public partial class ClosingChain137Tests
{
    /// <summary>
    /// Vật tư của lệnh sản xuất: TT99 ghi Nợ 621 rồi chuyển 154 trong cùng chứng từ, TT133 ghi thẳng 154. Dở dang, giá thành và số dư 621 (bằng 0) như nhau,
    /// cả khi kho tính giá cuối tháng, khi trả vật tư thừa và khi đảo phiếu.
    /// </summary>
    [Theory]
    [InlineData(true, false)] [InlineData(true, true)] [InlineData(false, false)] [InlineData(false, true)]
    public async Task OrderMaterials_GoThroughDirectMaterialCost_OnlyUnderTt99(bool tt99, bool monthly)
    {
        using var b = await StartAsync(tt99); var (h, s) = (b.H, b.S);
        DateOnly D(int d) => new(2026, 3, d);
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO", "Kho thử")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, monthly ? CostingMethod.MonthlyAverage : CostingMethod.MovingAverage, new(2026, 1, 1), "QĐ thử");
        var raw = (await s.Stock.CreateItemAsync(h.Admin, "VL", "Vật liệu", "kg", "152")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm", "cái", "155")).Id;
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var obj = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", product, b.A["154"], 5 * M))).Id;
        await s.Stock.PostDocumentAsync(h.Approver, (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh, D(1), D(1), "Nhập", [new StockLineInput(raw, 100, 100 * M, b.A["331"])], PartnerId: b.Supplier))).Id);

        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(raw, 5, 0)], null);
        var order = (await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj, wh, 10, D(2)))).Id;
        await orders.ReleaseAsync(h.Approver, order);
        var issue = await orders.CreateIssueAsync(h.Preparer, order, null, D(3));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        var march = await b.PeriodAsync(3);
        if (monthly)
        {
            Assert.Equal(0m, await b.BalanceAsync("154"));                                      // chưa có giá thì chưa ghi sổ
            await s.Stock.RunMonthlyCostingAsync(h.Approver, wh, march);
        }
        async Task<(decimal Debit, decimal Credit)> Direct()
        {
            if (!b.A.TryGetValue("621", out var id)) return (0, 0);
            var l = await s.Db.JournalLines.AsNoTracking().Where(x => x.AccountId == id).Select(x => new { x.Side, x.Amount }).ToListAsync();
            return (l.Where(x => x.Side == Side.Debit).Sum(x => x.Amount), l.Where(x => x.Side == Side.Credit).Sum(x => x.Amount));
        }
        var through = tt99 ? 50 * M : 0;
        Assert.Equal((50 * M, 50 * M), (await b.BalanceAsync("154"), await b.BalanceAsync("152")));
        Assert.Equal((through, through), await Direct());
        Assert.Equal((50 * M, 50 * M), ((await orders.CostSheetAsync(h.Auditor, order)).MaterialCost, (await costing.PreviewAsync(h.Auditor, obj, march, 50 * M)).WipBalanceBefore));
        // Bảng phân bổ nguyên liệu, vật liệu in đúng tài khoản ghi Nợ của phiếu xuất.
        var form = await new VoucherFormService(s.Db).MaterialsAsync(h.Auditor, D(1));
        Assert.Equal((tt99 ? "621" : "154", 50 * M), (Assert.Single(form.Rows).Code, form.Rows[0].Amounts.Values.Sum()));

        if (!monthly)
        {
            var back = await orders.CreateReturnAsync(h.Preparer, order, [new(raw, 10)], D(5));
            await s.Stock.PostDocumentAsync(h.Approver, back.Id);
            Assert.Equal((40 * M, 60 * M), (await b.BalanceAsync("154"), await b.BalanceAsync("152")));
            Assert.Equal(tt99 ? (60 * M, 60 * M) : (0m, 0m), await Direct());
            await s.Stock.ReverseDocumentAsync(h.Approver, back.Id, D(6), "Trả nhầm");
            Assert.Equal(50 * M, await b.BalanceAsync("154"));
        }
        Assert.All(await s.Stock.ReconcileAsync(h.Auditor, Mar31), r => Assert.Equal(0m, r.Difference));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
