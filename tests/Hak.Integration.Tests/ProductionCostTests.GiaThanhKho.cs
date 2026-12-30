using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Reconciliation;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Sửa lỗi rà soát 30/12/2026, nhóm giá thành và kho: C1, C2, T1, T3 (`docs/audit/2026-12-31-sua-loi-gia-thanh-kho.md`).</summary>
public partial class ProductionCostTests
{
    /// <summary>
    /// C1: bán thành phẩm SX-1 xuất 10 cái cho lệnh của SX-2; tính giá thành SX-1 đưa chênh lệch 500 vào dở dang SX-2, lệnh SX-2 hoàn thành ghi Có 154 cả phần đó.
    /// Hủy lần tính của SX-1 lúc này sẽ ghi Có 154 của SX-2 lần nữa (154 treo −500): bị chặn, nêu số lệnh, không bảo "mở lại lệnh" (L7).
    /// </summary>
    [Fact]
    public async Task C1_ReversingTheEarlierStep_AfterTheNextStepsOrderCompleted_IsBlocked()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        h.Acc["WIP1"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP1", "Dở dang công đoạn 1 (mã thử)")).Id;
        h.Acc["WIP2"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP2", "Dở dang công đoạn 2 (mã thử)")).Id;
        var semi = (await s.Stock.CreateItemAsync(h.Admin, "BTP", "Bán thành phẩm", "cái", "FG")).Id;
        var final = (await s.Stock.CreateItemAsync(h.Admin, "TP2", "Thành phẩm công đoạn 2", "cái", "FG")).Id;
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var step1 = await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-1", "Công đoạn 1", semi, h.Acc["WIP1"], 100));
        var step2 = await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-2", "Công đoạn 2", final, h.Acc["WIP2"], 200));
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, fx.Log, 10, 1_500, h.Acc["EQUITY"], D(3, 1));
        await PostDocAsync(s, h, StockDocumentType.Issue, fx.Wh, fx.Log, 10, null, h.Acc["WIP1"], D(3, 2));
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, semi, 10, 1_000, h.Acc["WIP1"], D(3, 3));           // giá kế hoạch 100

        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, final, [new(semi, 1, 0)], null);
        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(final, step2.Id, fx.Wh, 10, D(3, 3)));
        await orders.ReleaseAsync(h.Approver, order.Id);
        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 4));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);

        var first = await costing.RunAsync(h.Approver, step1.Id, fx.March, 0, "");
        Assert.Equal(500m, first.Difference);
        Assert.Equal(1_500m, await BalanceAsync(s, h.Acc["WIP2"]));                                                      // 1.000 + 500 của công đoạn trước
        var done = await orders.CompleteAsync(h.Approver, order.Id, 10, D(3, 10));
        Assert.Equal(1_500m, done.TotalCost);
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);
        Assert.Equal((0m, 0m), (await BalanceAsync(s, h.Acc["WIP1"]), await BalanceAsync(s, h.Acc["WIP2"])));

        var blocked = await Assert.ThrowsAsync<DomainException>(() => costing.ReverseAsync(h.Approver, first.Id, "Tính lại"));
        Assert.Equal(ErrorCodes.InvalidStateTransition, blocked.Code);
        Assert.Contains(order.Number, blocked.Message);
        Assert.DoesNotContain("Mở lại", blocked.Message);
        s.Db.ChangeTracker.Clear();
        Assert.Equal(ProductionRunStatus.Active, (await s.Db.ProductionCostRuns.AsNoTracking().SingleAsync(r => r.Id == first.Id)).Status);
        Assert.Equal((0m, 0m), (await BalanceAsync(s, h.Acc["WIP1"]), await BalanceAsync(s, h.Acc["WIP2"])));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// C2: xuất hết 150 tấn gỗ vào dở dang, sau đó phân bổ cước 15 triệu (cả 15 triệu Nợ 154 vì không còn tồn). Đảo phiếu xuất lúc này trả 90 triệu về kho còn 15 triệu treo ở 154:
    /// bị chặn và nêu bảng phân bổ phải đảo trước. Đảo bảng phân bổ rồi thì đảo phiếu xuất được, 154 về 0.
    /// </summary>
    [Fact]
    public async Task C2_ReversingAnIssue_ThatLaterReceivedLandedCost_IsBlockedUntilTheSourceIsReversed()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var (receipt, freight) = await SupplierReceiptAndFreightAsync(s, h, fx, 15_000_000, D(3, 4));
        var issue = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, 3), D(3, 3), "Xuất hết gỗ vào sản xuất",
            [new StockLineInput(fx.Log, 150, null, h.Acc["WIP"])]));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        var landed = await LandAsync(s, h, D(3, 5), receipt, freight, 15_000_000);
        Assert.Equal(0m, Assert.Single(landed.Targets).InventoryPart);
        Assert.Equal(105_000_000m, await BalanceAsync(s, h.Acc["WIP"]));

        var blocked = await Assert.ThrowsAsync<DomainException>(() => s.Stock.ReverseDocumentAsync(h.Approver, issue.Id, D(3, 6), "Xuất nhầm"));
        Assert.Equal(ErrorCodes.InvalidStateTransition, blocked.Code);
        Assert.Contains(landed.Number, blocked.Message);
        s.Db.ChangeTracker.Clear();
        Assert.Equal(StockDocumentStatus.Posted, (await s.Db.StockDocuments.AsNoTracking().SingleAsync(d => d.Id == issue.Id)).Status);
        Assert.Equal(105_000_000m, await BalanceAsync(s, h.Acc["WIP"]));

        await new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).ReverseAsync(h.Approver, landed.Id, D(3, 6), "Phân bổ nhầm", landed.RowVersion);
        s.Db.ChangeTracker.Clear();
        await s.Stock.ReverseDocumentAsync(h.Approver, issue.Id, D(3, 6), "Xuất nhầm");
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["WIP"]));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// T1: kỳ 3 đã tính giá thành. Cước của lô gỗ nhập 1/3 lập ngày 25/3, gỗ xuất vào dở dang ngày 2/4: bút toán ghi ngày 25/3 nên Nợ 154 sẽ rơi vào kỳ 3 đã chốt.
    /// Phần đã xuất vào giá vốn, ghi chú "giá thành đã chốt"; dở dang không đổi.
    /// </summary>
    [Fact]
    public async Task T1_LandedCostDatedInACostedPeriod_ForGoodsIssuedLater_GoesToCogs()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var aux = (await s.Stock.CreateItemAsync(h.Admin, "PHU", "Vật tư phụ", "kg", "RAW")).Id;
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, aux, 10, 1_000_000, h.Acc["EQUITY"], D(3, 1));
        await PostDocAsync(s, h, StockDocumentType.Issue, fx.Wh, aux, 10, null, h.Acc["WIP"], D(3, 2));
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, fx.Chip, 1, 1_000_000, h.Acc["WIP"], D(3, 20));
        await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).RunAsync(h.Approver, fx.Object, fx.March, 0, "Hết dở dang");
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["WIP"]));

        var (receipt, freight) = await SupplierReceiptAndFreightAsync(s, h, fx, 15_000_000, D(3, 24));
        await PostDocAsync(s, h, StockDocumentType.Issue, fx.Wh, fx.Log, 110, null, h.Acc["WIP"], D(4, 2));
        Assert.Equal(66_000_000m, await BalanceAsync(s, h.Acc["WIP"]));
        var cogsBefore = await BalanceAsync(s, h.Acc["COGS"]);

        var svc = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var draft = await svc.SaveDraftAsync(h.Preparer, new LandedCostInput(D(3, 25), LandedCostBasis.Value, "Cước gỗ", [new(freight, 15_000_000)], [new(receipt, 1)]));
        var part = Assert.Single(Assert.Single((await svc.PreviewAsync(h.Approver, draft.Id)).Targets).Issued);
        Assert.Equal(("COGS", 11_000_000m), (part.AccountCode, part.Amount));
        Assert.Equal("giá thành đã chốt", part.Note);
        var posted = await svc.PostAsync(h.Approver, draft.Id, (await svc.PreviewAsync(h.Approver, draft.Id)).Fingerprint, draft.RowVersion);

        Assert.Equal(66_000_000m, await BalanceAsync(s, h.Acc["WIP"]));
        Assert.Equal(cogsBefore + 11_000_000m, await BalanceAsync(s, h.Acc["COGS"]));
        Assert.Equal(h.Acc["COGS"], (await s.Db.IssueCostAdjustments.AsNoTracking().SingleAsync(a => a.SourceId == posted.Id)).AccountId);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>T3: lệnh có phế liệu thu hồi 1 triệu, hoàn thành, nhập kho đủ: màn Đối chiếu không báo lệch giả giữa vật tư theo sổ kho và chi phí vật tư của lệnh.</summary>
    [Fact]
    public async Task T3_Reconcile_OrderWithScrapRecovery_IsClean()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var (svc, order, _) = await RunningOrderAsync(fx, s);
        var sawdust = (await s.Stock.CreateItemAsync(h.Admin, "MUN", "Mùn cưa thu hồi", "tấn", "RAW")).Id;
        await s.Stock.PostDocumentAsync(h.Approver, (await svc.CreateScrapRecoveryAsync(h.Preparer, order.Id, [new(sawdust, 5, 1_000_000)], D(3, 6))).Id);
        var done = await svc.CompleteAsync(h.Approver, order.Id, 100, D(3, 10));
        Assert.Equal(66_000_000m, done.MaterialCost);
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);

        var item = await s.Reconciliation.ItemAsync(h.Auditor, "PRODUCTION", fx.March, null, null);
        Assert.True(item.Status == ReconcileStatus.Matched, string.Join(" | ", item.Lines.Select(l => l.Note)));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// T3: cước 15 triệu phân bổ sau khi xuất 110 tấn cho lệnh (11 triệu Nợ 154 của lệnh). Lệnh còn chạy: dở dang giải thích được bằng lệnh, 77 triệu, không cảnh báo.
    /// Lệnh hoàn thành, nhập kho: chi phí vật tư 77 triệu khớp sổ kho cộng phần cước, không báo lệch.
    /// </summary>
    [Fact]
    public async Task T3_Reconcile_OrderThatReceivedLandedCost_CountsItAsMaterial()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var svc = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await svc.SaveBomAsync(h.Preparer, fx.Chip, [new(fx.Log, 1, 10)], null);
        var (receipt, freight) = await SupplierReceiptAndFreightAsync(s, h, fx, 15_000_000, D(3, 4));
        var order = await svc.CreateAsync(h.Preparer, new ProductionOrderInput(fx.Chip, fx.Object, fx.Wh, 100, D(3, 2)));
        await svc.ReleaseAsync(h.Approver, order.Id);
        var issue = await svc.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 3));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        await LandAsync(s, h, D(3, 5), receipt, freight, 15_000_000);
        Assert.Equal(77_000_000m, await BalanceAsync(s, h.Acc["WIP"]));
        async Task<ReconcileItem> March() => await s.Reconciliation.ItemAsync(h.Auditor, "PRODUCTION", fx.March, null, null);

        var open = Assert.Single((await March()).Lines);
        Assert.Equal((ReconcileStatus.CarryOver, 77_000_000m, order.Id), (open.Status, open.Difference, open.Target.OpenId!.Value));

        var done = await svc.CompleteAsync(h.Approver, order.Id, 100, D(3, 10));
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);
        var clean = await March();
        Assert.True(clean.Status == ReconcileStatus.Matched, string.Join(" | ", clean.Lines.Select(l => l.Note)));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
