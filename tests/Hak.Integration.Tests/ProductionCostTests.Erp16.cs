using Hak.Application.Inventory;
using Hak.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// ERP 16–21, mục 18: đảo cước (phân bổ chi phí mua) sau khi lệnh trả vật tư về kho.
/// 1/3 nhập 100 tấn 1.000.000; 2/3 xuất hết cho lệnh A; cước 100.000 phân bổ ngày 10/3; lệnh A trả 40 tấn; đảo hết cước ngày 15/3.
/// Chỉ đổi thời điểm trả: 5/3 (trước cước) hoặc 12/3 (sau cước). Trước đảo cả hai ca đều 660.000 ở lệnh, 440.000 ở kho.
/// Sau đảo phải là 600.000 ở lệnh, 400.000 ở kho, thẻ giá thành 600.000, vì hàng trả vẫn còn trong kho và không có biến động khác.
/// </summary>
public partial class ProductionCostTests
{
    [Theory]
    [InlineData(CostingMethod.MovingAverage, true)]
    [InlineData(CostingMethod.MovingAverage, false)]
    [InlineData(CostingMethod.Fifo, true)]
    [InlineData(CostingMethod.Fifo, false)]
    public async Task Erp16_ReversingFreight_AfterAMaterialReturn_TakesBackFromWhereTheValueNowSits(CostingMethod method, bool returnBeforeFreight)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, method, 0);
        async Task Back(int day)
        {
            var back = await c.Orders.CreateReturnAsync(h.Preparer, c.A.Id, [new(fx.Log, 40)], D(3, day));
            await s.Stock.PostDocumentAsync(h.Approver, back.Id);
        }
        if (returnBeforeFreight) await Back(5);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        if (!returnBeforeFreight) await Back(12);

        Assert.Equal((660_000m, 440_000m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"])));
        Assert.Equal(660_000m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);

        await new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).ReverseAsync(h.Approver, landed.Id, D(3, 15), "Cước tính nhầm", landed.RowVersion);

        Assert.Equal((600_000m, 400_000m, 0m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"]), await BalanceAsync(s, h.Acc["COGS"])));
        Assert.Equal(600_000m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);
        var left = Assert.Single(await c.Orders.ReturnableAsync(h.Auditor, c.A.Id));
        Assert.Equal((60m, 600_000m), (left.Quantity, left.Value));
        await L9BalancedAsync(s, h);
    }

    private static Task Erp16ReverseAsync(Scope s, TestHost h, LandedCost landed)
        => new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).ReverseAsync(h.Approver, landed.Id, D(3, 15), "Cước tính nhầm", landed.RowVersion);

    private static async Task<Guid> Erp16ReturnAsync(Scope s, TestHost h, L9Case c, Fx fx, decimal qty, DateOnly d)
    {
        var back = await c.Orders.CreateReturnAsync(h.Preparer, c.A.Id, [new(fx.Log, qty)], d);
        await s.Stock.PostDocumentAsync(h.Approver, back.Id);
        return await s.Db.StockMovements.Where(m => m.DocumentId == back.Id).Select(m => m.Id).SingleAsync();
    }

    private static async Task<decimal> Erp16LotAdjustedAsync(Scope s, Guid source, Guid lot)
        => (await s.Db.StockValueAdjustments.AsNoTracking().Where(a => a.SourceInvoiceId == source && a.TargetMovementId == lot).ToListAsync()).Sum(a => a.Value);

    /// <summary>Cước 10/3, trả 40 ngày 12/3 (phiếu trả 440.000), 30 tấn trả lại xuất cho lệnh B 13/3 (330.000), đảo 15/3: A 600.000, B 300.000, lô phiếu trả còn 10 tấn 100.000.</summary>
    [Fact]
    public async Task Erp16_ReturnCarriedFreight_ThenIssuedToAnotherRunningOrder_ReversesThere()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage, 0);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        var lot = await Erp16ReturnAsync(s, h, c, fx, 40, D(3, 12));
        var (b, issueB) = await L9SecondOrderAsync(s, h, fx, c, 30, D(3, 13));
        Assert.Equal(330_000m, (await c.Orders.CostSheetAsync(h.Auditor, b.Id)).MaterialCost);

        await Erp16ReverseAsync(s, h, landed);

        Assert.Equal((600_000m, 300_000m), ((await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost, (await c.Orders.CostSheetAsync(h.Auditor, b.Id)).MaterialCost));
        Assert.Equal((900_000m, 100_000m, 0m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"]), await BalanceAsync(s, h.Acc["COGS"])));
        Assert.Equal(-30_000m, (await L9IssuedAsync(s, landed.Id))[issueB].Amount);
        Assert.Equal(-10_000m, await Erp16LotAdjustedAsync(s, landed.Id, lot));
        await L9BalancedAsync(s, h);
    }

    /// <summary>Cước 10/3, trả 40 ngày 12/3, bán cả 40 tấn 13/3 (giá vốn 440.000), đảo 15/3: A 600.000, giá vốn 400.000, kho 0.</summary>
    [Fact]
    public async Task Erp16_ReturnCarriedFreight_ThenSold_ReversesFromCogs()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage, 0);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        await Erp16ReturnAsync(s, h, c, fx, 40, D(3, 12));
        await PostDocAsync(s, h, StockDocumentType.Issue, c.Wh, fx.Log, 40, null, h.Acc["COGS"], D(3, 13));
        Assert.Equal(440_000m, await BalanceAsync(s, h.Acc["COGS"]));

        await Erp16ReverseAsync(s, h, landed);

        Assert.Equal((600_000m, 0m, 400_000m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"]), await BalanceAsync(s, h.Acc["COGS"])));
        Assert.Equal(600_000m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);
        await L9BalancedAsync(s, h);
    }

    /// <summary>
    /// Trả hai lần: 20 tấn ngày 5/3 (trước cước), cước 10/3 (80.000 vào A, 20.000 vào lô trả thứ nhất), 20 tấn ngày 12/3 (mang 20.000), đảo 15/3:
    /// A giữ 60 tấn 600.000, mỗi lô trả 200.000.
    /// </summary>
    [Theory]
    [InlineData(CostingMethod.MovingAverage)]
    [InlineData(CostingMethod.Fifo)]
    public async Task Erp16_TwoReturns_BeforeAndAfterTheFreight_EachGivesBackItsOwnPart(CostingMethod method)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, method, 0);
        var first = await Erp16ReturnAsync(s, h, c, fx, 20, D(3, 5));
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        var second = await Erp16ReturnAsync(s, h, c, fx, 20, D(3, 12));
        Assert.Equal((660_000m, 440_000m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"])));

        await Erp16ReverseAsync(s, h, landed);

        Assert.Equal((600_000m, 400_000m, 0m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"]), await BalanceAsync(s, h.Acc["COGS"])));
        Assert.Equal(600_000m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);
        Assert.Equal((0m, -20_000m), (await Erp16LotAdjustedAsync(s, landed.Id, first), await Erp16LotAdjustedAsync(s, landed.Id, second)));
        await L9BalancedAsync(s, h);
    }

    /// <summary>Bình quân cuối tháng: xuất 2/3, tính giá tháng 3, cước 10/4 (cả 100.000 vào A), trả 40 ngày 12/4, đảo 15/4: A 600.000, kho 400.000.</summary>
    [Fact]
    public async Task Erp16_MonthlyAverage_ReturnAfterFreight_ReversesFromTheReturnedLot()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MonthlyAverage, 0);
        var landed = await L9LandAsync(s, h, c, D(4, 10));
        await Erp16ReturnAsync(s, h, c, fx, 40, D(4, 12));
        Assert.Equal((660_000m, 440_000m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"])));

        await new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).ReverseAsync(h.Approver, landed.Id, D(4, 15), "Cước tính nhầm", landed.RowVersion);

        Assert.Equal((600_000m, 400_000m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"])));
        Assert.Equal(600_000m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);
        await L9BalancedAsync(s, h);
    }
}
