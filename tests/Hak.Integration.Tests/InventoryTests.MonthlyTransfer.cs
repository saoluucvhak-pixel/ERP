using Hak.Application.Inventory;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Điều chuyển từ kho tính giá bình quân cuối tháng: giá của hàng chuyển có khi tính giá kho xuất, kho nhận nhận đúng số đó.</summary>
public partial class InventoryTests
{
    private static async Task<Guid> MonthlyWarehouseAsync(Inv x, string code)
    {
        var id = (await x.S.Stock.CreateWarehouseAsync(x.H.Admin, code, $"Kho {code}")).Id;
        await x.S.Stock.SetCostingPolicyAsync(x.H.Admin, id, CostingMethod.MonthlyAverage, D(1, 1), "QĐ test");
        return id;
    }

    private static async Task<StockDocument> TransferAsync(Inv x, Guid from, Guid to, DateOnly date, decimal qty, Guid? item = null)
    {
        var d = await x.S.Stock.CreateDocumentAsync(x.H.Preparer, new StockDocumentInput(StockDocumentType.Transfer, from, date, date, "Chuyển kho", [new StockLineInput(item ?? x.Dam, qty)], ToWarehouseId: to));
        return await x.S.Stock.PostDocumentAsync(x.H.Approver, d.Id);
    }

    private static async Task<Guid> PeriodAsync(Inv x, int no) => (await x.S.Db.AccountingPeriods.SingleAsync(p => p.PeriodNo == no)).Id;

    /// <summary>Giá trị hai chiều của phiếu chuyển; null = chờ tính giá.</summary>
    private static async Task<(decimal? Out, decimal? In)> TransferValueAsync(Inv x, StockDocument doc)
    {
        var moves = await x.S.Db.StockMovements.AsNoTracking().Where(m => m.DocumentId == doc.Id).ToListAsync();
        async Task<decimal?> V(StockMovement m) => (await x.S.Db.StockValuations.AsNoTracking().SingleOrDefaultAsync(v => v.MovementId == m.Id && v.VoidedAt == null))?.Value;
        return (await V(moves.Single(m => m.Quantity < 0)), await V(moves.Single(m => m.Quantity > 0)));
    }

    private static async Task<decimal> ClosingAsync(Inv x, Guid wh, DateOnly asOf)
        => (await x.S.Stock.SummaryAsync(x.H.Auditor, asOf, asOf, wh)).Sum(r => r.ClosingValue);

    [Fact]
    public async Task MonthlyTransfer_IsValuedWithTheSourceWarehouse_AndTheReceiverMustWait()
    {
        using var x = await SetupAsync();
        var second = await MonthlyWarehouseAsync(x, "K-MON2");
        await ReceiveAsync(x, x.Monthly, D(3, 1), 10, 1_000_000);
        await ReceiveAsync(x, second, D(3, 2), 5, 800_000);
        var move = await TransferAsync(x, x.Monthly, second, D(3, 5), 5);
        await ReceiveAsync(x, x.Monthly, D(3, 20), 10, 1_600_000);                     // giá tháng của kho xuất: 2.600.000 / 20 = 130.000
        var issue = await IssueAsync(x, second, D(3, 25), 4);
        Assert.Equal((null, null), await TransferValueAsync(x, move));
        Assert.Null(move.VoucherId);

        var march = await PeriodAsync(x, 3);
        var early = await Assert.ThrowsAsync<DomainException>(() => x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, second, march));
        Assert.Equal(ErrorCodes.CostingPending, early.Code);
        Assert.Contains("K-MON", early.Message); Assert.Contains(move.Number, early.Message);

        var source = await x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, x.Monthly, march);
        Assert.Equal((-650_000m, 650_000m), await TransferValueAsync(x, move));
        Assert.Null(source.VoucherId);                                                    // chỉ có hàng chuyển kho: tồn kho không đổi tài khoản, không có bút toán
        var receiver = await x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, second, march);
        Assert.Equal(580_000m, await IssueValueAsync(x, issue));                         // (800.000 + 650.000) / 10 × 4
        Assert.Equal(2_820_000m, await Balance(x, "INV", D(3, 31)));
        Assert.Equal(0m, Assert.Single(await x.S.Stock.ReconcileAsync(x.H.Auditor, D(3, 31))).Difference);

        // Hủy ngược: kho nhận đã tính giá trên lô này thì chưa hủy được kho xuất.
        var blocked = await Assert.ThrowsAsync<DomainException>(() => x.S.Stock.ReverseCostingRunAsync(x.H.Approver, source.Id, "Bổ sung phiếu nhập"));
        Assert.Equal(ErrorCodes.PeriodCosted, blocked.Code); Assert.Contains("K-MON2", blocked.Message);
        await x.S.Stock.ReverseCostingRunAsync(x.H.Approver, receiver.Id, "Tính lại");
        await x.S.Stock.ReverseCostingRunAsync(x.H.Approver, source.Id, "Tính lại");
        Assert.Equal((null, null), await TransferValueAsync(x, move));
        await x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, x.Monthly, march);
        await x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, second, march);
        Assert.Equal(580_000m, await IssueValueAsync(x, issue));
    }

    [Fact]
    public async Task MonthlyTransfer_ToAWarehouseWithImmediateCost_IsRefused_ButTheOtherWayWorks()
    {
        using var x = await SetupAsync();
        await ReceiveAsync(x, x.Monthly, D(3, 1), 10, 1_000_000);
        await ReceiveAsync(x, x.Fifo, D(3, 1), 10, 1_200_000);
        foreach (var to in new[] { x.Fifo, x.Avg })
        {
            var error = await Assert.ThrowsAsync<DomainException>(() => TransferAsync(x, x.Monthly, to, D(3, 5), 5));
            Assert.Equal(ErrorCodes.ValidationFailed, error.Code);
            Assert.Contains("bình quân cuối tháng", error.Message);
        }
        var move = await TransferAsync(x, x.Fifo, x.Monthly, D(3, 6), 5);
        Assert.Equal((-600_000m, 600_000m), await TransferValueAsync(x, move));
    }

    /// <summary>Hai kho chuyển qua lại trong tháng: không kho nào tính trước được, nên tính cùng lúc; tổng giá trị không đổi một đồng.</summary>
    [Fact]
    public async Task MonthlyTransfer_BothWays_CostsTheTwoWarehousesTogether_AndReversesTogether()
    {
        using var x = await SetupAsync();
        var second = await MonthlyWarehouseAsync(x, "K-MON2");
        await ReceiveAsync(x, x.Monthly, D(3, 1), 10, 1_000_001);
        await ReceiveAsync(x, second, D(3, 1), 7, 900_000);
        var there = await TransferAsync(x, x.Monthly, second, D(3, 5), 3);
        var back = await TransferAsync(x, second, x.Monthly, D(3, 8), 4);
        var (i1, i2) = (await IssueAsync(x, x.Monthly, D(3, 20), 5), await IssueAsync(x, second, D(3, 21), 6));   // kho thứ hai xuất hết

        var march = await PeriodAsync(x, 3);
        var run = await x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, x.Monthly, march);
        Assert.Equal(x.Monthly, run.WarehouseId);
        Assert.Equal(2, await x.S.Db.CostingRuns.CountAsync(r => r.Status == CostingRunStatus.Active));
        // p1 = (1.000.001 + 4·p2)/14, p2 = (900.000 + 3·p1)/10 → p1 = 106.250,08; p2 = 121.875,02
        Assert.Equal((-318_750m, 318_750m), await TransferValueAsync(x, there));
        Assert.Equal((-487_500m, 487_500m), await TransferValueAsync(x, back));
        Assert.Equal(531_250m, await IssueValueAsync(x, i1));
        Assert.Equal(731_250m, await IssueValueAsync(x, i2));
        Assert.Equal(0m, await ClosingAsync(x, second, D(3, 31)));
        Assert.Equal(1_900_001m, await Balance(x, "INV", D(3, 31)) + await Balance(x, "EXP", D(3, 31)));
        Assert.Equal(0m, Assert.Single(await x.S.Stock.ReconcileAsync(x.H.Auditor, D(3, 31))).Difference);

        await x.S.Stock.ReverseCostingRunAsync(x.H.Approver, run.Id, "Tính lại");
        Assert.Equal(0, await x.S.Db.CostingRuns.CountAsync(r => r.Status == CostingRunStatus.Active));
        Assert.Equal(0m, await Balance(x, "EXP", D(3, 31)));
        Assert.Equal((null, null), await TransferValueAsync(x, there));
    }

    /// <summary>Kho hết hàng mà chỉ có phiếu chuyển đi: phần lẻ làm tròn phải theo hàng sang kho nhận, không đọng lại ở kho số lượng bằng 0.</summary>
    [Fact]
    public async Task MonthlyTransfer_RoundTrip_LeavesNoValueInAnEmptyWarehouse()
    {
        using var x = await SetupAsync();
        var second = await MonthlyWarehouseAsync(x, "K-MON2");
        await ReceiveAsync(x, x.Monthly, D(3, 1), 7, 1_000_003);
        await TransferAsync(x, x.Monthly, second, D(3, 5), 5);
        await TransferAsync(x, second, x.Monthly, D(3, 8), 2);
        await TransferAsync(x, x.Monthly, second, D(3, 9), 3);
        await TransferAsync(x, x.Monthly, second, D(3, 10), 1);                                                    // kho thứ nhất hết hàng
        await x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, second, await PeriodAsync(x, 3));
        Assert.Equal((0m, 1_000_003m), (await ClosingAsync(x, x.Monthly, D(3, 31)), await ClosingAsync(x, second, D(3, 31))));
    }

    [Fact]
    public async Task MonthlyTransfer_ReversedInTheSameMonth_NeedsNoCost_AndNextMonthNamesTheSource()
    {
        using var x = await SetupAsync();
        var second = await MonthlyWarehouseAsync(x, "K-MON2");
        await ReceiveAsync(x, x.Monthly, D(3, 1), 10, 1_000_000);
        var wrong = await TransferAsync(x, x.Monthly, second, D(3, 5), 5);
        await x.S.Stock.ReverseDocumentAsync(x.H.Approver, wrong.Id, D(3, 6), "Chuyển nhầm");
        Assert.Equal(1_000_000m, await ClosingAsync(x, x.Monthly, D(3, 31)));

        await TransferAsync(x, x.Monthly, second, D(3, 7), 5);
        await IssueAsync(x, second, D(4, 2), 1);
        var error = await Assert.ThrowsAsync<DomainException>(() => x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, second, x.S.Db.AccountingPeriods.Single(p => p.PeriodNo == 4).Id));
        Assert.Equal(ErrorCodes.CostingPending, error.Code); Assert.Contains("kho K-MON ", error.Message);
        await x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, x.Monthly, await PeriodAsync(x, 3));
        await x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, second, await PeriodAsync(x, 4));
        Assert.Equal(100_000m, await Balance(x, "EXP", D(4, 30)));
    }
}
