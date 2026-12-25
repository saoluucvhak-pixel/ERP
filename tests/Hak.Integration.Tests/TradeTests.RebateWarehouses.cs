using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>CKTM mua khi hàng nằm ở nhiều kho: nhập A, chuyển B, xuất bán hoặc xuất sản xuất, áp chiết khấu, đảo và hủy.</summary>
public partial class TradeTests
{
    /// <summary>Điều chỉnh giá trị tồn kho mà các hóa đơn của một lần quyết toán đã ghi, cộng theo kho.</summary>
    private static async Task<List<(string Warehouse, decimal Value)>> SplitOfAsync(Fx fx, Guid runId)
    {
        var invoices = await fx.S.Db.DiscountAgreementRunInvoices.Where(i => i.RunId == runId).Select(i => i.AdjustmentInvoiceId).ToListAsync();
        var rows = await (from a in fx.S.Db.StockValueAdjustments join w in fx.S.Db.Warehouses on a.WarehouseId equals w.Id where a.SourceInvoiceId != null && invoices.Contains(a.SourceInvoiceId.Value) select new { w.Code, a.Value }).AsNoTracking().ToListAsync();
        return rows.GroupBy(r => r.Code).OrderBy(g => g.Key).Select(g => (g.Key, g.Sum(r => r.Value))).ToList();
    }

    /// <summary>40 kg ở A, 60 kg sang B, B bán 15: chiết khấu bổ sung hoặc thu hồi chia 40% A, 45% B, 15% giá vốn. Đảo thì từng kho, tồn kho và giá vốn về đúng số cũ, rồi áp lại được.</summary>
    [Theory]
    [InlineData(CostingMethod.MovingAverage)] [InlineData(CostingMethod.Fifo)]
    public async Task RebateAmendment_FollowsTheGoodsInEachWarehouse_AndUndoesExactly(CostingMethod method)
    {
        using var fx = await SetupAsync();
        var (service, agreement) = await AmendableRebateAsync(fx);
        var b = await Warehouse137Async(fx, "K-B", method);
        await Move137Async(fx, StockDocumentType.Transfer, fx.Wh, 60, null, D(4, 2), to: b);
        await Move137Async(fx, StockDocumentType.Issue, b, 15, null, D(4, 2), "COGS");
        var before = (Inv: await fx.Bal("INV"), Cogs: await fx.Bal("COGS"));

        var preview = await service.AmendmentPreviewAsync(fx.H.Auditor, agreement);
        var change = -preview.Difference;                          // thu hồi thì giá hàng tăng lại, bổ sung thì giảm
        Assert.NotEqual(0m, change);
        var child = await Amend28Async(fx, service, preview);
        await PostRun28Async(fx, child.Id);
        Assert.Equal([("BAI", change * 40 / 100), ("K-B", change * 45 / 100)], await SplitOfAsync(fx, child.Id));
        Assert.Equal((before.Inv + change * 85 / 100, before.Cogs + change * 15 / 100), (await fx.Bal("INV"), await fx.Bal("COGS")));
        await Reconciled137Async(fx);

        // Bán tiếp 9 kg ở B rồi mới đảo: phần của 9 kg đã theo giá xuất, trả về bằng giá vốn chứ không kéo tồn kho lệch.
        await Move137Async(fx, StockDocumentType.Issue, b, 9, null, D(4, 2), "COGS");
        foreach (var id in await fx.S.Db.DiscountAgreementRunInvoices.Where(i => i.RunId == child.Id).Select(i => i.AdjustmentInvoiceId).ToListAsync())
            await fx.Inv.ReverseAsync(fx.H.Approver, id, D(4, 2), "Áp nhầm");
        Assert.Equal(before.Inv + before.Cogs, await fx.Bal("INV") + await fx.Bal("COGS"));
        Assert.Equal(before.Inv - before.Inv * 9 / 85, await fx.Bal("INV"));
        await Reconciled137Async(fx);
        await service.VoidRunAsync(fx.H.Approver, agreement, "Lập lại");
        Assert.Equal(preview.Difference, (await service.AmendmentPreviewAsync(fx.H.Auditor, agreement)).Difference);
    }

    /// <summary>
    /// Hàng đi thẳng vào chi phí sản xuất (phiếu xuất ghi tài khoản dở dang, không qua lệnh) hoặc thành nguyên giá của thẻ tài sản: chặn như nhau ở kho nhập và ở kho nhận.
    /// Phiếu xuất bán thông thường cùng kho thì không chặn.
    /// </summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public async Task RebateAmendment_IsRefused_WhenTheGoodsBecameProductionCostOrAnAsset(bool viaTransfer, bool asset)
    {
        using var fx = await SetupAsync();
        var (service, agreement) = await AmendableRebateAsync(fx);
        fx.H.Acc["WIP"] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "WIP", "Dở dang (thử)")).Id;
        fx.S.Db.CostObjects.Add(new CostObject { Id = Ids.New(), CompanyId = fx.H.CompanyId, Code = "DT-KHO", Name = "Đối tượng", ItemId = fx.Dam, WipAccountId = fx.A("WIP"), CreatedAt = fx.H.Clock.UtcNow, CreatedBy = fx.H.AdminId });
        await fx.S.Db.SaveChangesAsync();
        var from = fx.Wh;
        if (viaTransfer)
        {
            from = await Warehouse137Async(fx, "K-B", CostingMethod.MovingAverage);
            await Move137Async(fx, StockDocumentType.Transfer, fx.Wh, 60, null, D(4, 2), to: from);
        }
        await Move137Async(fx, StockDocumentType.Issue, from, 5, null, D(4, 2), "COGS");
        await service.AmendmentPreviewAsync(fx.H.Auditor, agreement);                    // bán hàng thì không vướng
        var issue = await Move137Async(fx, StockDocumentType.Issue, from, 10, null, D(4, 2), asset ? "EXP" : "WIP");
        if (asset)
        {
            await service.AmendmentPreviewAsync(fx.H.Auditor, agreement);                // chưa thành nguyên giá thẻ nào
            var line = await (from l in fx.S.Db.JournalLines join e in fx.S.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == issue.VoucherId && l.Side == Side.Debit select l).SingleAsync();
            var card = await fx.S.Assets.CreateAsync(fx.H.Preparer, new Hak.Application.Assets.AssetInput("TS1", "Máy tự lắp", AssetClass.FixedAsset, fx.A("EXP"), fx.A("INV"), fx.A("COGS"), ProrationPolicy.FullMonth, 0, 60, D(4, 2), [new(line.Id, line.Amount)]));
            Assert.NotNull(card);
        }
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => service.AmendmentPreviewAsync(fx.H.Auditor, agreement)));
        Assert.Single(await service.HistoryAsync(fx.H.Auditor, agreement));
    }

    /// <summary>Quyết toán lần đầu không bị chặn (như khi xuất sản xuất từ kho nhập), nhưng xem trước phải báo hàng đã vào sản xuất, kể cả khi đi qua kho khác.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RebateSettlement_WarnsWhenTheGoodsWentToProduction_AlsoThroughAnotherWarehouse(bool viaTransfer)
    {
        using var fx = await SetupAsync();
        await PostedPurchaseOfAdditiveAsync(fx);
        var service = await RebateService27Async(fx, true);
        var a = await service.CreateAsync(fx.H.Approver, new(InvoiceKind.Purchase, fx.H.Partner["NCC01"], "CK-KHO", "CKTM", D(3, 1), D(3, 31), [new(0, 2)]));
        Assert.Null((await service.PreviewAsync(fx.H.Auditor, a.Id)).Warning);
        var from = fx.Wh;
        if (viaTransfer)
        {
            from = await Warehouse137Async(fx, "K-B", CostingMethod.Fifo);
            await Move137Async(fx, StockDocumentType.Transfer, fx.Wh, 60, null, D(3, 5), to: from);
        }
        await IssueToOrderAsync(fx, from, 20, D(3, 6));
        Assert.Contains("sản xuất", (await service.PreviewAsync(fx.H.Auditor, a.Id)).Warning);
        await PostRun28Async(fx, (await service.SettleAsync(fx.H.Preparer, a.Id, a.RowVersion, "T28", "ROOT", D(4, 1), D(4, 1))).Id);
        await Reconciled137Async(fx);
    }

    /// <summary>Hai người cùng ghi sổ một hóa đơn bổ sung, và ghi sổ đúng lúc người khác chuyển kho hoặc xuất sản xuất: chỉ ghi một lần, không có phần chiết khấu nào rơi sai chỗ.</summary>
    [Theory]
    [InlineData("post")] [InlineData("transfer")] [InlineData("production")]
    public async Task RebateAmendment_TwoPeopleAtTheSameTime(string rival)
    {
        using var fx = await SetupAsync();
        var (service, agreement) = await AmendableRebateAsync(fx);
        var b = await Warehouse137Async(fx, "K-B", CostingMethod.MovingAverage);
        await Move137Async(fx, StockDocumentType.Transfer, fx.Wh, 40, null, D(4, 2), to: b);
        fx.H.Acc["WIP"] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "WIP", "Dở dang (thử)")).Id;
        fx.S.Db.CostObjects.Add(new CostObject { Id = Ids.New(), CompanyId = fx.H.CompanyId, Code = "DT-KHO", Name = "Đối tượng", ItemId = fx.Dam, WipAccountId = fx.A("WIP"), CreatedAt = fx.H.Clock.UtcNow, CreatedBy = fx.H.AdminId });
        await fx.S.Db.SaveChangesAsync();
        var preview = await service.AmendmentPreviewAsync(fx.H.Auditor, agreement);
        var change = -preview.Difference;
        var child = await Amend28Async(fx, service, preview);
        var invoice = await fx.S.Db.DiscountAgreementRunInvoices.Where(i => i.RunId == child.Id).Select(i => i.AdjustmentInvoiceId).SingleAsync();
        var move = rival == "post" ? null : await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, rival == "transfer"
            ? new StockDocumentInput(StockDocumentType.Transfer, fx.Wh, D(4, 2), D(4, 2), "Chuyển thêm", [new StockLineInput(fx.Add, 30)], ToWarehouseId: b)
            : new StockDocumentInput(StockDocumentType.Issue, b, D(4, 2), D(4, 2), "Xuất sản xuất", [new StockLineInput(fx.Add, 30, CounterAccountId: fx.A("WIP"))]));
        Task Post(Scope s) => new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, fx.H.Clock).PostAsync(fx.H.Approver, invoice, true);
        var (ok, failed) = await TwoPeopleAsync(fx, Post, s => move is null ? Post(s) : s.Stock.PostDocumentAsync(fx.H.Approver, move.Id));

        fx.S.Db.ChangeTracker.Clear();
        var posted = (await fx.S.Db.CommercialInvoices.AsNoTracking().SingleAsync(i => i.Id == invoice)).Status == InvoiceStatus.Posted;
        Assert.Equal(rival == "transfer" ? 2 : rival == "post" ? 1 : posted ? 2 : 1, ok);
        Assert.All(failed, e => Assert.IsType<DomainException>(e));
        var split = await SplitOfAsync(fx, child.Id);
        Assert.Equal(posted ? change : 0, split.Sum(x => x.Value));   // hàng còn đủ trong kho lúc ghi sổ nên cả số tiền theo tồn kho
        await Reconciled137Async(fx);
    }

    /// <summary>Điều chỉnh bằng chứng từ (không hóa đơn) cũng phải xét lại lúc ghi sổ: nháp lập khi hàng còn trong kho, sau đó hàng chuyển kho rồi vào sản xuất thì không ghi được.</summary>
    [Fact]
    public async Task RebateAmendmentByVoucher_IsRecheckedAtPosting_WhenTheGoodsMovedIntoProduction()
    {
        using var fx = await SetupAsync();
        var original = await PostedPurchaseOfAdditiveAsync(fx);
        var service = await RebateService27Async(fx, true);
        var a = await service.CreateAsync(fx.H.Approver, new(InvoiceKind.Purchase, fx.H.Partner["NCC01"], "CK-CT", "CKTM bằng chứng từ", D(3, 1), D(3, 31), [new(0, 2)]));
        await PostVoucherAsync(fx, (await service.SettleByVoucherAsync(fx.H.Preparer, a.Id, a.RowVersion, D(4, 1))).VoucherId!.Value);
        var allowance = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, new(original.Id, InvoicePurpose.Discount, "T28", "ALLOW", D(4, 1), D(4, 1), "Giảm giá hàng mua", [new(1, Amount: 500_000)]));
        await fx.Inv.PostAsync(fx.H.Approver, allowance.Id);
        var p = await service.AmendmentPreviewAsync(fx.H.Auditor, a.Id, byVoucher: true);
        var child = await service.AmendByVoucherAsync(fx.H.Preparer, a.Id, p.RowVersion, p.PreviousRunId, p.SourceHash, "Giảm giá làm giảm doanh số", D(4, 2));

        var b = await Warehouse137Async(fx, "K-B", CostingMethod.Fifo);
        await Move137Async(fx, StockDocumentType.Transfer, fx.Wh, 60, null, D(4, 2), to: b);
        var issue = await IssueToOrderAsync(fx, b, 20, D(4, 2));
        var refused = await Assert.ThrowsAsync<DomainException>(() => PostVoucherAsync(fx, child.VoucherId!.Value));
        Assert.Contains("sản xuất", string.Join(" ", refused.Errors.Select(e => e.Message)) + refused.Message);
        fx.S.Db.ChangeTracker.Clear();
        Assert.NotEqual(VoucherStatus.Posted, (await fx.S.Db.Vouchers.AsNoTracking().SingleAsync(v => v.Id == child.VoucherId)).Status);
        Assert.Equal(StockDocumentStatus.Posted, (await fx.S.Db.StockDocuments.AsNoTracking().SingleAsync(d => d.Id == issue.Id)).Status);
        await Reconciled137Async(fx);
    }
}
