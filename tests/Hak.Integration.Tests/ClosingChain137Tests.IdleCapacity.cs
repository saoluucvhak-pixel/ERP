using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Chi phí sản xuất chung cố định dưới công suất bình thường: 621, 622, 627 → 154 → 155 → 632, phần không phân bổ vào thẳng 632.</summary>
public partial class ClosingChain137Tests
{
    /// <summary>Tháng 3 của một xưởng TT99, chưa chuyển chi phí: 621 = 40, 622 = 20, 6274 (cố định) = 20, 6277 = 10; nhập 10 thành phẩm giá tạm 8, đã bán 4.</summary>
    private static async Task<(Books B, ProductionCostService Costing, Guid Object, Guid March)> WorkshopAsync(bool collected = true)
    {
        var b = await StartAsync(true); var (h, s) = (b.H, b.S);
        DateOnly D(int d) => new(2026, 3, d);
        if (collected) await b.CollectCostsAsync();
        var (material, wage, machine, other) = collected ? ("621", "622", "6274", "6277") : ("154", "154", "154", "154");
        await b.PostAsync(new(2026, 2, 1), b.D("112", 1_000 * M, cf: "31"), b.C("41111", 1_000 * M));
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO", "Kho thử")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.MovingAverage, new(2026, 1, 1), "QĐ thử");
        var raw = (await s.Stock.CreateItemAsync(h.Admin, "VL", "Vật liệu", "kg", "152")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm", "cái", "155")).Id;
        async Task Move(StockDocumentType type, Guid item, decimal qty, decimal? value, DateOnly d, string counter, Guid? partner = null) => await s.Stock.PostDocumentAsync(h.Approver,
            (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(type, wh, d, d, type.ToString(), [new StockLineInput(item, qty, value, b.A[counter])], PartnerId: partner))).Id);
        await Move(StockDocumentType.Receipt, raw, 100, 100 * M, new(2026, 2, 6), "331", b.Supplier);
        await Move(StockDocumentType.Issue, raw, 40, null, D(2), material);
        await b.PostAsync(D(5), b.D(wage, 20 * M), b.C("334", 20 * M, b.Supplier));
        await b.PostAsync(D(6), b.D(machine, 20 * M), b.C("2141", 20 * M));
        await b.PostAsync(D(7), b.D(other, 10 * M), b.C("331", 10 * M, b.Supplier));
        await Move(StockDocumentType.Receipt, product, 10, 80 * M, D(10), "154");
        await Move(StockDocumentType.Issue, product, 4, null, D(20), "632");
        await b.PostAsync(D(20), b.D("112", 60 * M, cf: "01"), b.C("511", 60 * M));
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var obj = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", product, b.A["154"], 8 * M))).Id;
        if (collected) await b.CloseAsync(3, production: true);
        return (b, costing, obj, await b.PeriodAsync(3));
    }

    /// <summary>
    /// Tổng chi phí 90. Đủ công suất: giá thành 90, giá vốn 4/10 = 36, tồn 54. Công suất 60%: 8 của 20 chi phí cố định vào thẳng 632, giá thành 82, giá vốn 32,8 + 8, tồn 49,2.
    /// Khai tỷ lệ hay khai sản lượng bình thường tương ứng (10 / 16) cho cùng cách tính. Hủy thì mọi tài khoản về như trước.
    /// </summary>
    [Theory]
    [InlineData(null, null, 0, true)] [InlineData(100.0, null, 0, true)] [InlineData(125.0, null, 0, true)]
    [InlineData(60.0, null, 8.0, true)] [InlineData(null, 16.0, 7.5, true)] [InlineData(0.0, null, 20.0, true)] [InlineData(60.0, null, 8.0, false)]
    public async Task IdleCapacity_GoesStraightToCostOfSales_AndNeverIntoTheProduct(double? percent, double? normal, double idleM, bool collected)
    {
        var (b, costing, obj, march) = await WorkshopAsync(collected); using var _ = b; var (h, s) = (b.H, b.S);
        var idle = (decimal)idleM * M;
        var capacity = percent is null && normal is null ? null : new OverheadCapacityInput(20 * M, (decimal?)percent, (decimal?)normal);
        var cost = 90 * M - idle;

        var seen = await costing.PreviewAsync(h.Auditor, obj, march, 0, capacity);
        Assert.Equal((cost, 90 * M - 80 * M), (seen.ActualCost, seen.WipBalanceBefore));
        Assert.Equal(seen.WipBalanceBefore - idle, seen.Sources.Sum(x => x.Amount));
        if (idle == 0) Assert.DoesNotContain(seen.Sources, x => x.Kind == CostSourceKind.IdleOverhead);
        else Assert.Equal(-idle, Assert.Single(seen.Sources, x => x.Kind == CostSourceKind.IdleOverhead).Amount);

        var run = await costing.RunAsync(h.Approver, obj, march, 0, "Đủ kỳ", seen.Fingerprint, capacity);
        Assert.Equal((cost, idle, capacity is null ? 0 : 20 * M), (run.ActualCost, run.UnabsorbedOverhead, run.FixedOverhead));
        var sold = cost * 4 / 10;
        Assert.Equal((0m, cost - sold, sold + idle), (await b.BalanceAsync("154"), await b.BalanceAsync("155"), await b.BalanceAsync("632")));
        Assert.All(await s.Stock.ReconcileAsync(h.Auditor, Mar31), r => Assert.Equal(0m, r.Difference));

        // Chi phí dưới công suất nằm trong giá vốn của B02, hàng tồn trên B01 không chứa nó.
        var closing = await b.CloseAsync(3);
        var (balance, income) = (await b.ReportAsync("01"), await b.ReportAsync("02"));
        Assert.Equal((sold + idle, 60 * M - sold - idle), (income["11"], income["50"]));
        Assert.Equal(60 * M + cost - sold, balance["140"]);
        Assert.Equal(balance["280"], balance["440"]);
        await LedgerInvariants.AssertAsync(s.Db);

        await s.Engine.ReverseAsync(h.Approver, closing.Id, Mar31, "Tính lại");
        await costing.ReverseAsync(h.Approver, run.Id, "Tính lại công suất");
        Assert.Equal((10 * M, 48 * M, 32 * M), (await b.BalanceAsync("154"), await b.BalanceAsync("155"), await b.BalanceAsync("632")));
        Assert.All(await s.Stock.ReconcileAsync(h.Auditor, Mar31), r => Assert.Equal(0m, r.Difference));
        await LedgerInvariants.AssertAsync(s.Db);
        // Tính lại sau khi hủy, đủ công suất: ra đúng giá thành đầy đủ, số lần trước không sót lại.
        Assert.Equal(90 * M, (await costing.RunAsync(h.Approver, obj, march, 0, "Tính lại")).ActualCost);
        Assert.Equal((0m, 54 * M, 36 * M), (await b.BalanceAsync("154"), await b.BalanceAsync("155"), await b.BalanceAsync("632")));
    }

    /// <summary>Dừng máy cả tháng: không có thành phẩm, toàn bộ chi phí cố định vào giá vốn, phần còn lại nằm ở dở dang.</summary>
    [Fact]
    public async Task IdleCapacity_WithoutAnyOutput_LeavesOnlyTheOtherCostsInWip()
    {
        using var b = await StartAsync(true); var (h, s) = (b.H, b.S);
        await b.PostAsync(new(2026, 3, 6), b.D("154", 20 * M), b.C("2141", 20 * M));
        await b.PostAsync(new(2026, 3, 7), b.D("154", 5 * M), b.C("331", 5 * M, b.Supplier));
        var product = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm", "cái", "155")).Id;
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var obj = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", product, b.A["154"], 8 * M))).Id;
        var run = await costing.RunAsync(h.Approver, obj, await b.PeriodAsync(3), 5 * M, "Dừng máy", null, new OverheadCapacityInput(20 * M, NormalOutput: 100));
        Assert.Equal((0m, 0m, 20 * M, (decimal?)0m), (run.ActualCost, run.OutputQuantity, run.UnabsorbedOverhead, run.CapacityPercent));
        Assert.Equal((5 * M, 20 * M), (await b.BalanceAsync("154"), await b.BalanceAsync("632")));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task IdleCapacity_IsPartOfWhatWasSeen_AndWrongInputIsRefused()
    {
        var (b, costing, obj, march) = await WorkshopAsync(); using var _ = b; var h = b.H;
        Task<ProductionCostPreview> See(OverheadCapacityInput? c) => costing.PreviewAsync(h.Auditor, obj, march, 0, c);
        Assert.Equal(0m, (await See(null)).SuggestedFixedOverhead);
        await b.S.Rules.SetRoleMappingAsync(h.Admin, ProductionCostService.FixedOverheadRole, "6274");
        Assert.Equal(20 * M, (await See(null)).SuggestedFixedOverhead);       // gợi ý từ bút toán chuyển 6274, không tự áp

        var seen = await See(new(20 * M, 60));
        foreach (var other in new OverheadCapacityInput?[] { null, new(20 * M, 61), new(19 * M, 60) })
            Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => costing.RunAsync(h.Approver, obj, march, 0, "Đổi số", seen.Fingerprint, other)));
        foreach (var wrong in new OverheadCapacityInput[] { new(-1, 60), new(0, 60), new(20 * M, -1), new(20 * M, 60, 16), new(20 * M, null, 0), new(20 * M + 0.5m, 60), new(51 * M, 60) })
            Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => See(wrong)));
        Assert.Equal(0, await b.S.Db.ProductionCostRuns.CountAsync());
        Assert.NotNull(await costing.RunAsync(h.Approver, obj, march, 0, "Đúng số đã xem", seen.Fingerprint, new(20 * M, 60)));
    }
}
