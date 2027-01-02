using Hak.Application.Inventory;
using Hak.Domain.Inventory;

namespace Hak.Integration.Tests;

public partial class TradeTests
{
    [Fact]
    public async Task ERP32_FilterBeforePaging_AndLastRow()
    {
        using var fx = await SetupAsync();
        var db = fx.S.Db;
        var ctx = fx.H.Auditor;
        db.LandedCosts.AddRange(Enumerable.Range(1, 5001).Select(i => new LandedCost
        {
            Id = Guid.NewGuid(), Number = $"PB{i:D5}", CompanyId = ctx.CompanyId, CreatedBy = fx.H.Preparer.UserId,
            CreatedAt = DateTime.UtcNow, PostingDate = D(3, 1), Basis = LandedCostBasis.Value, Description = "Vận chuyển"
        }));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var svc = Landed(fx);
        var last = await svc.PageAsync(ctx, null, null, null, null, 5000, 100);
        Assert.Equal(5001, last.Total);
        Assert.Equal("PB00001", Assert.Single(last.Items).Number);
        var hit = await svc.PageAsync(ctx, D(3, 1), D(3, 1), LandedCostStatus.Draft, "PB00001", 0, 100);
        Assert.Equal(1, hit.Total);
        Assert.Equal("PB00001", Assert.Single(hit.Items).Number);
        Assert.Empty((await svc.PageAsync(ctx, D(3, 2), null, null, "PB00001", 0, 100)).Items);
    }

    [Fact]
    public async Task ERP32_Receipt501OnSameDayIsSelectable()
    {
        using var fx = await SetupAsync();
        var day = D(3, 1);
        var lines = Enumerable.Range(1, 501).Select(_ => new StockLineInput(fx.Add, 1, 100, fx.A("GRNI"))).ToList();
        var receipt = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer,
            new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, day, day, "Nhập nhiều dòng", lines, PartnerId: fx.H.Partner["NCC01"]));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, receipt.Id);
        var svc = Landed(fx);
        var first = await svc.ReceiptOptionsAsync(fx.H.Auditor, day, day, day);
        var rest = await svc.ReceiptOptionsAsync(fx.H.Auditor, day, day, day, first.Count);
        Assert.Equal(500, first.Count);
        Assert.Equal(501, first.Concat(rest).Where(r => r.StockDocumentId == receipt.Id).Select(r => r.StockLineNo).Distinct().Count());
        Assert.Empty(await svc.ReceiptOptionsAsync(fx.H.Auditor, day, day, day.AddDays(-1)));
    }
}
