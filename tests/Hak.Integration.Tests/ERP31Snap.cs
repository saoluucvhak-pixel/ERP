using Hak.Application.Accounting;
using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Production costing: logs chipped into wood chips, finished goods received at planned cost, period-end actual cost.</summary>
public partial class ProductionCostTests
{
    [Theory]
    [InlineData(3, 25)]
    [InlineData(4, 2)]
    public async Task ERP31_IssueInvalidatesPreview(int month, int day)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var svc = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);

        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, fx.Log, 100, 50_000_000, h.Acc["EQUITY"], D(3, 1)); // buy 100 t of logs
        await PostDocAsync(s, h, StockDocumentType.Issue, fx.Wh, fx.Log, 100, null, h.Acc["WIP"], D(3, 2));         // into production: WIP 50,000,000
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 31), D(3, 31), "Kết chuyển lương + chi phí chung SX",
            [new VoucherLineInput(h.Acc["WIP"], Side.Debit, 15_000_000), new VoucherLineInput(h.Acc["LABOUR"], Side.Credit, 15_000_000)]));
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, fx.Chip, 80, 56_000_000, h.Acc["WIP"], D(3, 20));  // 80 MT at planned 700,000
        var before = await svc.PreviewAsync(h.Auditor, fx.Object, fx.March, 3000000);
        await PostDocAsync(s, h, StockDocumentType.Issue, fx.Wh, fx.Chip, 30, null, h.Acc["COGS"], D(month, day));
        var after = await svc.PreviewAsync(h.Auditor, fx.Object, fx.March, 3000000);
        Assert.NotEqual(before.Fingerprint, after.Fingerprint);
        var ex = await Assert.ThrowsAsync<DomainException>(() => svc.RunAsync(h.Approver, fx.Object, fx.March, 3000000, "Test", before.Fingerprint));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, ex.Code);
    }
}
