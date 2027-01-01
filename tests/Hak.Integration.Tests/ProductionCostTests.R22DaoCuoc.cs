using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// ERP 22 (rà soát 01/01/2027; chị duyệt cách chia 01/01/2027; `docs/audit/2027-01-01-r22-dao-cuoc.md`): đảo phân bổ cước khi lệnh A đã trả vật tư về kho SAU lần phân bổ.
/// Phần cước theo vật tư trả lại (đã nằm trong giá phiếu trả) không trừ ở A nữa mà trừ ở nơi hàng đang nằm lúc đảo: còn kho thì giảm giá trị lô, lệnh B đang chạy thì Có 154 của B,
/// đã xuất vào giá vốn thì giá vốn. Bộ dữ liệu (số thử): 1/3 nhập 100 giá 1.000.000; 2/3 xuất hết cho A; 10/3 phân bổ cước 100.000; trả 5/3 (đối chứng) hoặc 11/3; 12/3 B lấy;
/// 13/3 xuất giá vốn; 15/3 đảo cước. Kỳ vọng sau đảo bằng cột đối chứng (trả trước cước): đơn giá gốc 10.000 mỗi đơn vị.
/// </summary>
public partial class ProductionCostTests
{
    private static LandedCostService Landed(Scope s, TestHost h) => new(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);

    /// <summary>Ca của bộ rà soát (Audit22.cs): trả 40, chuyển B / giá vốn / chia B 20, giá vốn 10, còn 10. Trước sửa: cột trả sau cước sai 560/440… (A mất cả 100.000).</summary>
    [Theory]
    [InlineData(false, 40, 0)]
    [InlineData(true, 40, 0)]
    [InlineData(false, 0, 40)]
    [InlineData(true, 0, 40)]
    [InlineData(false, 20, 10)]
    [InlineData(true, 20, 10)]
    public async Task R22_ReverseFreight_ReturnedGoodsTakeBackTheirShareWhereTheyAreNow(bool earlyReturn, int next, int sale)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage, earlyReturn ? 40 : 0);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        if (!earlyReturn)
        {
            var back = await c.Orders.CreateReturnAsync(h.Preparer, c.A.Id, [new(fx.Log, 40)], D(3, 11));
            Assert.Equal(440_000m, Assert.Single(back.Lines).Amount);   // giá phiếu trả mang 40.000 cước về kho
            await s.Stock.PostDocumentAsync(h.Approver, back.Id);
        }
        Guid? b = null;
        if (next > 0) b = (await L9SecondOrderAsync(s, h, fx, c, next, D(3, 12))).Order.Id;
        if (sale > 0) await PostDocAsync(s, h, StockDocumentType.Issue, c.Wh, fx.Log, sale, null, h.Acc["COGS"], D(3, 13));

        await Landed(s, h).ReverseAsync(h.Approver, landed.Id, D(3, 15), "Cước tính nhầm", landed.RowVersion);

        var a = (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost;
        var bCost = b.HasValue ? (await c.Orders.CostSheetAsync(h.Auditor, b.Value)).MaterialCost : 0m;
        var (wip, raw, cogs) = (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"]), await BalanceAsync(s, h.Acc["COGS"]));
        Assert.Equal((600_000m, next * 10_000m, (40 - next - sale) * 10_000m, sale * 10_000m, 600_000m + next * 10_000m), (a, bCost, raw, cogs, wip));
        Assert.Equal(1_000_000m, raw + wip + cogs);
        await L9BalancedAsync(s, h);
    }

    /// <summary>Trả hết 100 rồi đảo (Full22.cs): trước sửa A = −100.000, tồn 1.100.000.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R22_ReverseFreight_AllReturned_OrderBackToZero(bool earlyReturn)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage, earlyReturn ? 100 : 0);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        if (!earlyReturn)
        {
            var back = await c.Orders.CreateReturnAsync(h.Preparer, c.A.Id, [new(fx.Log, 100)], D(3, 11));
            await s.Stock.PostDocumentAsync(h.Approver, back.Id);
        }
        await Landed(s, h).ReverseAsync(h.Approver, landed.Id, D(3, 15), "Cước tính nhầm", landed.RowVersion);
        Assert.Equal(0m, (await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost);
        Assert.Equal((0m, 1_000_000m, 0m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"]), await BalanceAsync(s, h.Acc["COGS"])));
        await L9BalancedAsync(s, h);
        // Đảo lần hai: bảng phân bổ đã đảo, bị từ chối, không ghi thêm gì.
        var again = await s.Db.LandedCosts.AsNoTracking().SingleAsync(x => x.Id == landed.Id);
        Assert.Equal(ErrorCodes.InvalidStateTransition, (await Assert.ThrowsAsync<DomainException>(() => Landed(s, h).ReverseAsync(h.Approver, landed.Id, D(3, 16), "Lặp", again.RowVersion))).Code);
    }

    /// <summary>Chuỗi A trả 40 → B lấy 40 → B trả 20 → C lấy 20, rồi đảo: A 600.000, B 200.000, C 200.000 (cước theo hàng đi qua hai lần trả).</summary>
    [Fact]
    public async Task R22_ReverseFreight_ThroughTwoReturns_ReachesTheLastOrder()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage, 0);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        await s.Stock.PostDocumentAsync(h.Approver, (await c.Orders.CreateReturnAsync(h.Preparer, c.A.Id, [new(fx.Log, 40)], D(3, 11))).Id);
        var (b, _) = await L9SecondOrderAsync(s, h, fx, c, 40, D(3, 12));
        var backB = await c.Orders.CreateReturnAsync(h.Preparer, b.Id, [new(fx.Log, 20)], D(3, 13));
        Assert.Equal(220_000m, Assert.Single(backB.Lines).Amount);
        await s.Stock.PostDocumentAsync(h.Approver, backB.Id);
        var (cOrder, _) = await L9SecondOrderAsync(s, h, fx, c, 20, D(3, 14));

        await Landed(s, h).ReverseAsync(h.Approver, landed.Id, D(3, 15), "Cước tính nhầm", landed.RowVersion);

        Assert.Equal((600_000m, 200_000m, 200_000m), ((await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost,
            (await c.Orders.CostSheetAsync(h.Auditor, b.Id)).MaterialCost, (await c.Orders.CostSheetAsync(h.Auditor, cOrder.Id)).MaterialCost));
        Assert.Equal((1_000_000m, 0m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"])));
        await L9BalancedAsync(s, h);
    }

    /// <summary>B đã hoàn thành: phần cước đã vào giá thành đã chốt của B nên chặn đảo như L8, không ghi gì (thao tác nguyên tử).</summary>
    [Fact]
    public async Task R22_ReverseFreight_NextOrderCompleted_IsBlockedAndWritesNothing()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage, 0);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        await s.Stock.PostDocumentAsync(h.Approver, (await c.Orders.CreateReturnAsync(h.Preparer, c.A.Id, [new(fx.Log, 40)], D(3, 11))).Id);
        var (b, _) = await L9SecondOrderAsync(s, h, fx, c, 40, D(3, 12));
        await c.Orders.CompleteAsync(h.Approver, b.Id, 40, D(3, 14));
        var before = (await s.Db.IssueCostAdjustments.CountAsync(), await s.Db.StockValueAdjustments.CountAsync(), await s.Db.JournalEntries.CountAsync());

        var ex = await Assert.ThrowsAsync<DomainException>(() => Landed(s, h).ReverseAsync(h.Approver, landed.Id, D(3, 15), "Cước tính nhầm", landed.RowVersion));
        Assert.Equal(ErrorCodes.InvalidStateTransition, ex.Code);
        Assert.Contains(b.Number, ex.Message);
        using var v = h.NewScope();
        Assert.Equal(before, (await v.Db.IssueCostAdjustments.CountAsync(), await v.Db.StockValueAdjustments.CountAsync(), await v.Db.JournalEntries.CountAsync()));
        Assert.Equal(LandedCostStatus.Posted, (await v.Db.LandedCosts.AsNoTracking().SingleAsync(x => x.Id == landed.Id)).Status);
    }

    /// <summary>FIFO: trả 40 sau cước, B lấy 40, đảo → A 600.000, B 400.000.</summary>
    [Fact]
    public async Task R22_ReverseFreight_Fifo_LateReturnTakenByB()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.Fifo, 0);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        await s.Stock.PostDocumentAsync(h.Approver, (await c.Orders.CreateReturnAsync(h.Preparer, c.A.Id, [new(fx.Log, 40)], D(3, 11))).Id);
        var (b, _) = await L9SecondOrderAsync(s, h, fx, c, 40, D(3, 12));

        await Landed(s, h).ReverseAsync(h.Approver, landed.Id, D(3, 15), "Cước tính nhầm", landed.RowVersion);

        Assert.Equal((600_000m, 400_000m), ((await c.Orders.CostSheetAsync(h.Auditor, c.A.Id)).MaterialCost, (await c.Orders.CostSheetAsync(h.Auditor, b.Id)).MaterialCost));
        Assert.Equal((1_000_000m, 0m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["RAW"])));
        await L9BalancedAsync(s, h);
    }
}

/// <summary>ERP 22, nhóm 3: báo cáo chỉ đọc phần cước đã vào lệnh rồi theo vật tư trả lại kho sau lần phân bổ.</summary>
public partial class ProductionCostTests
{
    [Fact]
    public async Task R22_ReturnedFreightReport_ListsNotReversedAndOldReversals_SkipsCorrectOnes()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage, 0);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        var svc = Landed(s, h);
        Assert.Empty(await svc.ReturnedAfterAllocationAsync(h.Auditor, D(3, 31)));   // chưa trả gì: không có dòng
        await s.Stock.PostDocumentAsync(h.Approver, (await c.Orders.CreateReturnAsync(h.Preparer, c.A.Id, [new(fx.Log, 40)], D(3, 11))).Id);
        await L9SecondOrderAsync(s, h, fx, c, 40, D(3, 12));

        // Chưa đảo: nêu phần 40.000 đã rời lệnh A, đang ở phiếu xuất của lệnh B.
        var row = Assert.Single(await svc.ReturnedAfterAllocationAsync(h.Auditor, D(3, 31)));
        Assert.Equal((ReturnedFreightKind.NotReversed, 100_000m, 40_000m, (decimal?)null), (row.Kind, row.OnOrder, row.Moved, row.ReversedOnOrder));
        Assert.Single(row.Returns);
        Assert.Contains(row.Where, w => w.Contains("40.000"));
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => svc.ReturnedAfterAllocationAsync(h.Auditor with { Permissions = new HashSet<string>() }, D(3, 31)))).Code);

        // Dữ liệu đảo theo cách cũ (gỡ cả 100.000 ở lệnh A, giả lập dòng cũ): sai lệch đã đối chiếu, lệnh bị trừ thừa 40.000.
        using (var raw = h.NewScope())
        {
            var first = await raw.Db.IssueCostAdjustments.AsNoTracking().SingleAsync(a => a.SourceId == landed.Id && a.IssueMovementId == c.IssueA);
            raw.Db.IssueCostAdjustments.Add(new IssueCostAdjustment { Id = Guid.NewGuid(), CompanyId = first.CompanyId, SourceId = first.SourceId, AdjustmentDate = D(3, 15), ReceiptMovementId = first.ReceiptMovementId,
                IssueMovementId = first.IssueMovementId, IssueDocumentId = first.IssueDocumentId, IssueLineNo = first.IssueLineNo, ItemId = first.ItemId, Quantity = first.Quantity, Amount = -first.Amount,
                AccountId = first.AccountId, Reason = "Đảo theo cách cũ (thử)", CreatedAt = DateTime.UtcNow, CreatedBy = first.CreatedBy });
            await raw.Db.SaveChangesAsync();
        }
        using var v = h.NewScope();
        var old = Assert.Single(await Landed(v, h).ReturnedAfterAllocationAsync(h.Auditor, D(3, 31)));
        Assert.Equal((ReturnedFreightKind.Confirmed, 40_000m, (decimal?)-100_000m), (old.Kind, old.Moved, old.ReversedOnOrder));
    }

    [Fact]
    public async Task R22_ReturnedFreightReport_AfterTheNewReversal_HasNothingLeft()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var c = await L9ReturnedAsync(s, h, fx, CostingMethod.MovingAverage, 0);
        var landed = await L9LandAsync(s, h, c, D(3, 10));
        await s.Stock.PostDocumentAsync(h.Approver, (await c.Orders.CreateReturnAsync(h.Preparer, c.A.Id, [new(fx.Log, 40)], D(3, 11))).Id);
        await Landed(s, h).ReverseAsync(h.Approver, landed.Id, D(3, 15), "Cước tính nhầm", landed.RowVersion);
        Assert.Empty(await Landed(s, h).ReturnedAfterAllocationAsync(h.Auditor, D(3, 31)));
    }
}
