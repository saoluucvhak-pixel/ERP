using Hak.Application.Books;

namespace Hak.Integration.Tests;

/// <summary>Thẻ tính giá thành sản phẩm (S37) lập từ lần tính giá thành đã ghi.</summary>
public partial class ClosingChain137Tests
{
    [Fact]
    public async Task CostCard_GroupsBySourceAccount_AndSplitsClosingWipTheWayTheUserPicks()
    {
        var (b, costing, obj, march) = await WorkshopAsync(); using var _ = b; var (h, s) = (b.H, b.S); var cards = new DetailBookService(s.Db);
        var run = await costing.RunAsync(h.Approver, obj, march, 9 * M, "Kiểm kê dở dang");                 // chi phí 90, dở dang 9, giá thành 81

        var none = await cards.CostCardAsync(h.Auditor, run.Id, WipSplit.None);
        Assert.Equal("Nguyên liệu, vật liệu", none.Columns[0]); Assert.Equal(4, none.Columns.Count);          // 621, 622, 6274, 6277
        Assert.Equal([40 * M, 20 * M, 20 * M, 10 * M], none.Incurred.Amounts!);
        Assert.Equal((0m, 90 * M, 81 * M, 9 * M), (none.Opening.Total, none.Incurred.Total, none.Output.Total, none.Closing.Total));
        Assert.Null(none.Closing.Amounts); Assert.Null(none.Output.Amounts);

        var material = await cards.CostCardAsync(h.Auditor, run.Id, WipSplit.Material);
        Assert.Equal([9 * M, 0, 0, 0], material.Closing.Amounts!); Assert.Equal([31 * M, 20 * M, 20 * M, 10 * M], material.Output.Amounts!);
        var ratio = await cards.CostCardAsync(h.Auditor, run.Id, WipSplit.Ratio);
        Assert.Equal([4 * M, 2 * M, 2 * M, 1 * M], ratio.Closing.Amounts!);
        Assert.All(new[] { material, ratio }, c => { Assert.Equal(c.Output.Total, c.Output.Amounts!.Sum()); Assert.Equal(run.ActualCost, c.Output.Total); Assert.DoesNotContain(c.Notes, n => n.Contains("không khớp")); });
        Assert.Equal((10m, 8.1m * M), (ratio.Quantity, ratio.UnitCost));
    }
}
