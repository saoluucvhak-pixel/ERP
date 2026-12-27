using Hak.Application.Production;
using Hak.Application.Reconciliation;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Vouchers;
using Hak.Application.Accounting;

namespace Hak.Integration.Tests;

public partial class ProductionCostTests
{
    /// <summary>Vật tư xuất cho lệnh chưa tính giá thành là dở dang giải thích được; lệnh hoàn thành, nhập kho đủ thì sạch; bút toán tay vào tài khoản dở dang thì lộ ra đúng số.</summary>
    [Fact]
    public async Task Reconcile_OrderMaterialNotCosted_IsPending_CompletedIsClean_ManualEntryStandsOut()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var (svc, order, _) = await RunningOrderAsync(fx, s);
        async Task<ReconcileItem> March() => await s.Reconciliation.ItemAsync(h.Auditor, "PRODUCTION", fx.March, null, null);
        var open = Assert.Single((await March()).Lines);
        Assert.Equal((ReconcileStatus.CarryOver, 66_000_000m, "productionOrder", order.Id), (open.Status, open.Difference, open.Target.OpenType, open.Target.OpenId!.Value));

        var stray = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 9), D(3, 9), "Ghi thẳng dở dang", [new(h.Acc["WIP"], Side.Debit, 1_500_000), new(h.Acc["EQUITY"], Side.Credit, 1_500_000)]));
        var off = Assert.Single((await March()).Lines, l => l.Status == ReconcileStatus.Warning);
        Assert.Equal((67_500_000m, 66_000_000m, 1_500_000m, "production"), (off.Left, off.Right, off.Difference, off.Target.Screen));
        await s.Engine.ReverseAsync(h.Approver, stray.Id, D(3, 9), "Ghi nhầm");

        var done = await svc.CompleteAsync(h.Approver, order.Id, 98, D(3, 10));
        var receipt = Assert.Single((await March()).Lines);
        Assert.Equal((ReconcileStatus.CarryOver, 66_000_000m, "stockDocument"), (receipt.Status, receipt.Difference, receipt.Target.OpenType));
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);
        var clean = await March();
        Assert.True(clean.Status == ReconcileStatus.Matched, string.Join(" | ", clean.Lines.Select(l => l.Note)));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task Reconcile_EntryAfterCosting_MakesClosingWipDifferFromTheLedger()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, fx.Log, 150, 90_000_000, h.Acc["EQUITY"], D(3, 1));
        await PostDocAsync(s, h, StockDocumentType.Issue, fx.Wh, fx.Log, 100, null, h.Acc["WIP"], D(3, 5));
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, fx.Chip, 80, 56_000_000, h.Acc["WIP"], D(3, 20));
        async Task<ReconcileItem> March() => await s.Reconciliation.ItemAsync(h.Auditor, "PRODUCTION", fx.March, null, null);
        Assert.Equal((ReconcileStatus.Warning, 4_000_000m), ((await March()).Status, (await March()).PendingAmount));       // còn ở dở dang mà chưa chạy giá thành, không có lệnh nào giải thích
        await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).RunAsync(h.Approver, fx.Object, fx.March, 10_000_000, "Kiểm kê");
        Assert.Equal(ReconcileStatus.Matched, (await March()).Status);
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 31), D(3, 31), "Ghi thêm", [new(h.Acc["WIP"], Side.Debit, 250_000), new(h.Acc["EQUITY"], Side.Credit, 250_000)]));
        var line = Assert.Single((await March()).Lines);
        Assert.Equal((ReconcileStatus.Difference, 10_000_000m, 10_250_000m, -250_000m), (line.Status, line.Left, line.Right, line.Difference));
    }
}
