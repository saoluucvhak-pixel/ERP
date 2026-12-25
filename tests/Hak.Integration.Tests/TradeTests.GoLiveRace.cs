using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Hai người cùng làm trên các luồng của V13.7 và đợt vận hành: phân bổ chi phí mua, giá thành, chênh giá theo hàng chuyển kho. Mỗi người một kết nối riêng.</summary>
public partial class TradeTests
{
    private static LandedCostService Landed(Fx fx, Scope s) => new(s.Db, s.Engine, s.Stock, s.Audit, fx.H.Clock);
    private static ProductionCostService Costing(Fx fx, Scope s) => new(s.Db, s.Engine, s.Stock, s.Audit, fx.H.Clock);

    private static async Task<(int Ok, List<Exception> Failed)> TwoPeopleAsync(Fx fx, Func<Scope, Task> first, Func<Scope, Task> second)
    {
        using var s1 = fx.H.NewScope();
        using var s2 = fx.H.NewScope();
        var result = await ConcurrencyTests.RaceAsync(() => first(s1), () => second(s2));
        Assert.All(result.Failed, f => Assert.IsType<DomainException>(f));      // người thua nhận lời giải thích, không phải lỗi cơ sở dữ liệu
        fx.S.Db.ChangeTracker.Clear();
        return result;
    }

    /// <summary>Cùng một khoản cước 300: ghi hai lần một bảng, hoặc hai bảng cùng lấy khoản đó, chỉ một lần vào kho.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task LandedCost_TwoPeoplePostingTheSameCost_OnlyOneReachesTheStock(bool sameDraft)
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-1", CostingMethod.Fifo);
        var receipt = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        var (cost, _) = await FreightAsync(fx, 300, D(3, 3));
        var input = new LandedCostInput(D(3, 4), LandedCostBasis.Value, "Cước", [new(cost, 300)], [new(receipt.Id, 1)]);
        var a = await Landed(fx).SaveDraftAsync(fx.H.Preparer, input);
        var b = sameDraft ? a : await Landed(fx).SaveDraftAsync(fx.H.Preparer, input);
        var (seenA, seenB) = ((await Landed(fx).PreviewAsync(fx.H.Approver, a.Id)).Fingerprint, (await Landed(fx).PreviewAsync(fx.H.Approver, b.Id)).Fingerprint);

        var (ok, _) = await TwoPeopleAsync(fx, s => Landed(fx, s).PostAsync(fx.H.Approver, a.Id, seenA, a.RowVersion), s => Landed(fx, s).PostAsync(fx.H.Approver, b.Id, seenB, b.RowVersion));
        Assert.Equal(1, ok);
        Assert.Equal((1_300m, 0m), (await fx.Bal("INV"), await fx.Bal("FREIGHT")));
        await Reconciled137Async(fx);
    }

    /// <summary>Một người ghi phân bổ cước, một người chuyển hàng sang kho khác. Ai trước cũng được: cước đi theo hàng, hoặc bảng đã xem bị từ chối và xem lại rồi ghi được.</summary>
    [Fact]
    public async Task LandedCost_AgainstATransfer_AlwaysFollowsTheGoods()
    {
        using var fx = await SetupAsync();
        var k1 = await Warehouse137Async(fx, "K-1", CostingMethod.Fifo); var k2 = await Warehouse137Async(fx, "K-2", CostingMethod.Fifo);
        var receipt = await Move137Async(fx, StockDocumentType.Receipt, k1, 10, 1_000, D(3, 1));
        var (cost, _) = await FreightAsync(fx, 300, D(3, 3));
        var draft = await Landed(fx).SaveDraftAsync(fx.H.Preparer, new(D(3, 4), LandedCostBasis.Value, "Cước", [new(cost, 300)], [new(receipt.Id, 1)]));
        var seen = (await Landed(fx).PreviewAsync(fx.H.Approver, draft.Id)).Fingerprint;
        var move = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Transfer, k1, D(3, 4), D(3, 4), "Chuyển kho", [new StockLineInput(fx.Add, 4)], ToWarehouseId: k2));

        await TwoPeopleAsync(fx, s => Landed(fx, s).PostAsync(fx.H.Approver, draft.Id, seen, draft.RowVersion), s => s.Stock.PostDocumentAsync(fx.H.Approver, move.Id));
        Assert.Equal(StockDocumentStatus.Posted, (await fx.S.Db.StockDocuments.AsNoTracking().SingleAsync(d => d.Id == move.Id)).Status);
        var now = await fx.S.Db.LandedCosts.AsNoTracking().SingleAsync(l => l.Id == draft.Id);
        if (now.Status == LandedCostStatus.Draft) await Landed(fx).PostAsync(fx.H.Approver, draft.Id, (await Landed(fx).PreviewAsync(fx.H.Approver, draft.Id)).Fingerprint, now.RowVersion);
        await AssertValuesAsync(fx, (k1, 780m), (k2, 520m));
    }

    /// <summary>Hóa đơn mua về giá 110 (phiếu nhập 100) đúng lúc 4 trong 10 đơn vị được chuyển kho: chênh giá vẫn chia 6 và 4 theo hàng, không mất và không tính hai lần.</summary>
    [Theory]
    [InlineData(CostingMethod.Fifo)] [InlineData(CostingMethod.MovingAverage)]
    public async Task PriceDifference_AgainstATransfer_AlwaysFollowsTheGoods(CostingMethod method)
    {
        using var fx = await SetupAsync();
        var k1 = await Warehouse137Async(fx, "K-1", method); var k2 = await Warehouse137Async(fx, "K-2", method);
        var receipt = await Move137Async(fx, StockDocumentType.Receipt, k1, 10, 1_000, D(3, 1));
        var invoice = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "RACE-1", new InvoiceLineInput(110, receipt.Id, 1, VatRate: 10)));
        var move = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Transfer, k1, D(3, 3), D(3, 3), "Chuyển kho", [new StockLineInput(fx.Add, 4)], ToWarehouseId: k2));

        InvoiceService Inv(Scope s) => new(s.Db, s.Engine, s.Stock, s.Audit, fx.H.Clock);
        var (ok, failed) = await TwoPeopleAsync(fx, s => Inv(s).PostAsync(fx.H.Approver, invoice.Id, acknowledgePriceDifferences: true), s => s.Stock.PostDocumentAsync(fx.H.Approver, move.Id));
        Assert.True(ok == 2, string.Join("; ", failed.Select(f => f.Message)));
        await AssertValuesAsync(fx, (k1, 660m), (k2, 440m));

        // Rồi một người đảo hóa đơn, một người chuyển nốt: phần chênh rời khỏi đúng nơi hàng đang nằm.
        var rest = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Transfer, k1, D(3, 5), D(3, 5), "Chuyển nốt", [new StockLineInput(fx.Add, 6)], ToWarehouseId: k2));
        (ok, failed) = await TwoPeopleAsync(fx, s => Inv(s).ReverseAsync(fx.H.Approver, invoice.Id, D(3, 5), "Hóa đơn sai"), s => s.Stock.PostDocumentAsync(fx.H.Approver, rest.Id));
        Assert.True(ok == 2, string.Join("; ", failed.Select(f => f.Message)));
        await AssertValuesAsync(fx, (k1, 0m), (k2, 1_000m));
    }

    private static async Task AssertValuesAsync(Fx fx, params (Guid Warehouse, decimal Value)[] expected)
    {
        var rows = await fx.S.Stock.SummaryAsync(fx.H.Auditor, D(1, 1), D(12, 31));
        foreach (var (w, v) in expected) Assert.Equal(v, rows.Where(r => r.WarehouseId == w).Sum(r => r.ClosingValue));
        await Reconciled137Async(fx);
    }

    /// <summary>Đối tượng giá thành có chi phí 700 cho 10 thành phẩm nhập tạm 500; trả về kỳ, đối tượng và kho vật liệu còn 30 đơn vị giá 10.</summary>
    private static async Task<(Guid Period, Guid Object, Guid Raw)> CostedMonthAsync(Fx fx)
    {
        fx.H.Acc["WIP"] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "WIP", "Dở dang (thử)")).Id;
        var raw = await Warehouse137Async(fx, "K-VL", CostingMethod.MovingAverage); var done = await Warehouse137Async(fx, "K-TP", CostingMethod.MovingAverage);
        var product = (await fx.S.Stock.CreateItemAsync(fx.H.Admin, "TP", "Thành phẩm", "cái", "INV")).Id;
        await Move137Async(fx, StockDocumentType.Receipt, raw, 100, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Issue, raw, 70, null, D(3, 2), "WIP");
        await Move137Async(fx, StockDocumentType.Receipt, done, 10, 500, D(3, 10), "WIP", item: product);
        var obj = (await Costing(fx, fx.S).CreateCostObjectAsync(fx.H.Admin, new CostObjectInput("SX", "Sản xuất", product, fx.A("WIP"), 50))).Id;
        return (await fx.S.Db.AccountingPeriods.Where(p => p.CompanyId == fx.H.CompanyId && p.PeriodNo == 3).Select(p => p.Id).SingleAsync(), obj, raw);
    }

    [Fact]
    public async Task ProductionCosting_TwoPeopleRunningTheSamePeriod_OnlyOneRunIsBooked()
    {
        using var fx = await SetupAsync();
        var (period, obj, _) = await CostedMonthAsync(fx);
        var seen = (await Costing(fx, fx.S).PreviewAsync(fx.H.Auditor, obj, period, 0)).Fingerprint;
        Task Run(Scope s) => Costing(fx, s).RunAsync(fx.H.Approver, obj, period, 0, "Cuối tháng", seen);
        Assert.Equal(1, (await TwoPeopleAsync(fx, Run, Run)).Ok);
        Assert.Equal(1, await fx.S.Db.ProductionCostRuns.CountAsync());
        Assert.Equal((0m, 1_000m), (await fx.Bal("WIP"), await fx.Bal("INV")));
        await Reconciled137Async(fx);

        // Hai người cùng hủy lần tính đó: chênh lệch chỉ trả về dở dang một lần.
        var run = await fx.S.Db.ProductionCostRuns.Select(r => r.Id).SingleAsync();
        Task Undo(Scope s) => Costing(fx, s).ReverseAsync(fx.H.Approver, run, "Tính lại");
        Assert.Equal(1, (await TwoPeopleAsync(fx, Undo, Undo)).Ok);
        Assert.Equal((200m, 800m), (await fx.Bal("WIP"), await fx.Bal("INV")));
        await Reconciled137Async(fx);
    }

    /// <summary>Một người tính giá thành theo số đã xem, một người ghi thêm phiếu xuất vật liệu cùng kỳ: hoặc bị báo số đã đổi, hoặc phiếu sau nằm lại dở dang. Không có khoản nào mất.</summary>
    [Fact]
    public async Task ProductionCosting_AgainstALateMaterialIssue_NeverBooksAStaleCost()
    {
        using var fx = await SetupAsync();
        var (period, obj, raw) = await CostedMonthAsync(fx);
        var seen = (await Costing(fx, fx.S).PreviewAsync(fx.H.Auditor, obj, period, 0)).Fingerprint;
        var late = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Issue, raw, D(3, 20), D(3, 20), "Xuất thêm", [new StockLineInput(fx.Add, 30, CounterAccountId: fx.A("WIP"))]));
        var (ok, failed) = await TwoPeopleAsync(fx, s => Costing(fx, s).RunAsync(fx.H.Approver, obj, period, 0, "Cuối tháng", seen), s => s.Stock.PostDocumentAsync(fx.H.Approver, late.Id));
        Assert.Equal(StockDocumentStatus.Posted, (await fx.S.Db.StockDocuments.AsNoTracking().SingleAsync(d => d.Id == late.Id)).Status);
        if (ok == 1) Assert.Equal(ErrorCodes.ConcurrencyConflict, ((DomainException)failed.Single()).Code);
        Assert.Equal(ok == 2 ? 300m : 500m, await fx.Bal("WIP"));
        Assert.Equal(1_000m, await fx.Bal("WIP") + await fx.Bal("INV"));
        await Reconciled137Async(fx);
    }
}
