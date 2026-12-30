using Hak.Domain.Common;
using Hak.Application.Accounting;
using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Đợt 1 (29/12/2026): chi phí mua phân bổ, chênh giá hóa đơn về sau cho vật tư đã xuất cho lệnh sản xuất. Phần chứng từ nguồn ghi vào dở dang của lệnh
/// (chi phí mua phân bổ khi lệnh còn chạy) vào giá thành của lệnh; phần ghi vào giá vốn (chênh giá hóa đơn, lệnh đã chốt) thì không, để thẻ giá thành khớp sổ cái 154.
/// </summary>
public partial class ProductionCostTests
{
    private static async Task<(Guid Doc, Guid Line)> SupplierReceiptAndFreightAsync(Scope s, TestHost h, Fx fx, decimal freight, DateOnly d)
    {
        var receipt = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 1), D(3, 1), "Nhập gỗ mua",
            [new StockLineInput(fx.Log, 150, 90_000_000, h.Acc["AP"])], PartnerId: h.Partner["NCC01"]));
        await s.Stock.PostDocumentAsync(h.Approver, receipt.Id);
        h.Acc["FREIGHT"] = (await s.Setup.CreateAccountAsync(h.Admin, "FREIGHT", "Chi phí mua hàng (thử)")).Id;
        var v = await s.Engine.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, d, d, "Cước chở gỗ",
            [new(h.Acc["FREIGHT"], Side.Debit, freight), new(h.Acc["EQUITY"], Side.Credit, freight)]));
        await s.Engine.SubmitAsync(h.Preparer, v.Id);
        await s.Engine.ApproveAsync(h.Approver, v.Id);
        await s.Engine.PostAsync(h.Approver, v.Id);
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id
                          where e.VoucherId == v.Id && l.AccountId == h.Acc["FREIGHT"] select l.Id).SingleAsync();
        return (receipt.Id, line);
    }

    private static async Task<LandedCost> LandAsync(Scope s, TestHost h, DateOnly d, Guid receipt, Guid line, decimal amount)
    {
        var svc = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var draft = await svc.SaveDraftAsync(h.Preparer, new LandedCostInput(d, LandedCostBasis.Value, "Cước gỗ", [new(line, amount)], [new(receipt, 1)]));
        var p = await svc.PreviewAsync(h.Approver, draft.Id);
        return await svc.PostAsync(h.Approver, draft.Id, p.Fingerprint, draft.RowVersion);
    }

    /// <summary>
    /// 150 tấn gỗ 90 triệu, xuất 110 tấn cho lệnh. Cước 15 triệu phân bổ sau khi xuất: 4 triệu còn tồn, 11 triệu vào dở dang của lệnh (Nợ WIP).
    /// Thẻ giá thành, phần vật tư còn trả lại được và cảnh báo dở dang cuối kỳ đều cộng 11 triệu; hoàn thành lệnh thì dở dang về 0.
    /// </summary>
    [Fact]
    public async Task LandedCostAfterIssue_GoesIntoTheOpenOrdersCost_AndWipClearsOnCompletion()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var svc = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await svc.SaveBomAsync(h.Preparer, fx.Chip, [new(fx.Log, 1, 10)], null);
        var (receipt, freight) = await SupplierReceiptAndFreightAsync(s, h, fx, 15_000_000, D(3, 4));
        var order = await svc.CreateAsync(h.Preparer, new ProductionOrderInput(fx.Chip, fx.Object, fx.Wh, 100, D(3, 2)));
        await svc.ReleaseAsync(h.Approver, order.Id);
        var issue = await svc.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 3));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        Assert.Equal(66_000_000m, (await svc.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);

        var landed = await LandAsync(s, h, D(3, 5), receipt, freight, 15_000_000);
        Assert.Equal(4_000_000m, Assert.Single(landed.Targets).InventoryPart);
        Assert.Equal(77_000_000m, await BalanceAsync(s, h.Acc["WIP"]));
        var rows = await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == landed.Id).ToListAsync();
        Assert.Equal((11_000_000m, h.Acc["WIP"]), (Assert.Single(rows).Amount, rows[0].AccountId!.Value));

        var sheet = await svc.CostSheetAsync(h.Auditor, order.Id);
        Assert.Equal((77_000_000m, 77_000_000m), (sheet.MaterialCost, Assert.Single(sheet.Materials).Cost));
        Assert.Equal(77_000_000m, Assert.Single(await svc.ReturnableAsync(h.Auditor, order.Id)).Value);
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        Assert.DoesNotContain((await costing.PreviewAsync(h.Auditor, fx.Object, fx.March, 77_000_000)).Warnings, w => w.Contains("lệnh đang làm dở"));
        Assert.Contains((await costing.PreviewAsync(h.Auditor, fx.Object, fx.March, 66_000_000)).Warnings, w => w.Contains("vật tư 77.000.000"));

        var done = await svc.CompleteAsync(h.Approver, order.Id, 100, D(3, 10));
        Assert.Equal(77_000_000m, done.TotalCost);
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["WIP"]));
        Assert.Equal(77_000_000m, (await svc.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// Cước phân bổ sau khi lệnh đã hoàn thành: phần đã xuất vào giá vốn, ghi chú nêu số lệnh; giá thành lệnh và dở dang không đổi.
    /// Đảo bảng phân bổ ghi dòng âm cùng tài khoản.
    /// </summary>
    [Fact]
    public async Task LandedCostAfterCompletion_GoesToCogs_NamesTheOrder_AndLeavesWipAlone()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var svc = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await svc.SaveBomAsync(h.Preparer, fx.Chip, [new(fx.Log, 1, 10)], null);
        var (receipt, freight) = await SupplierReceiptAndFreightAsync(s, h, fx, 15_000_000, D(3, 12));
        var order = await svc.CreateAsync(h.Preparer, new ProductionOrderInput(fx.Chip, fx.Object, fx.Wh, 100, D(3, 2)));
        await svc.ReleaseAsync(h.Approver, order.Id);
        var issue = await svc.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 3));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        var done = await svc.CompleteAsync(h.Approver, order.Id, 100, D(3, 10));
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);

        var preview = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var draft = await preview.SaveDraftAsync(h.Preparer, new LandedCostInput(D(3, 13), LandedCostBasis.Value, "Cước gỗ", [new(freight, 15_000_000)], [new(receipt, 1)]));
        var part = Assert.Single(Assert.Single((await preview.PreviewAsync(h.Approver, draft.Id)).Targets).Issued);
        Assert.Equal(("COGS", 11_000_000m), (part.AccountCode, part.Amount));
        Assert.Contains(order.Number, part.Note);
        var landed = await preview.PostAsync(h.Approver, draft.Id, (await preview.PreviewAsync(h.Approver, draft.Id)).Fingerprint, draft.RowVersion);

        Assert.Equal((0m, 11_000_000m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["COGS"])));
        Assert.Equal(h.Acc["COGS"], (await s.Db.IssueCostAdjustments.AsNoTracking().SingleAsync(a => a.SourceId == landed.Id)).AccountId);
        Assert.Equal(66_000_000m, (await svc.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);

        await preview.ReverseAsync(h.Approver, landed.Id, D(3, 14), "Phân bổ nhầm", landed.RowVersion);
        var rows = await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == landed.Id).ToListAsync();
        Assert.Equal((0m, 2), (rows.Sum(a => a.Amount), rows.Count(a => a.AccountId == h.Acc["COGS"])));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>Lệnh còn chạy, cước 15 triệu phân bổ vào dở dang rồi đảo: thẻ giá thành về lại 66 triệu cùng lúc với sổ cái 154.</summary>
    [Fact]
    public async Task ReversedLandedCost_TakesItsShareBackOutOfTheOrder()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var svc = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await svc.SaveBomAsync(h.Preparer, fx.Chip, [new(fx.Log, 1, 10)], null);
        var (receipt, freight) = await SupplierReceiptAndFreightAsync(s, h, fx, 15_000_000, D(3, 4));
        var order = await svc.CreateAsync(h.Preparer, new ProductionOrderInput(fx.Chip, fx.Object, fx.Wh, 100, D(3, 2)));
        await svc.ReleaseAsync(h.Approver, order.Id);
        var issue = await svc.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 3));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        var landed = await LandAsync(s, h, D(3, 5), receipt, freight, 15_000_000);
        await new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).ReverseAsync(h.Approver, landed.Id, D(3, 6), "Nhầm", landed.RowVersion);

        Assert.Equal(66_000_000m, await BalanceAsync(s, h.Acc["WIP"]));
        Assert.Equal(66_000_000m, (await svc.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// Cước 15 triệu phân bổ khi lệnh còn chạy (11 triệu vào dở dang, 4 triệu vào tồn), sau đó lệnh hoàn thành (154 về 0, giá thành chốt 77 triệu).
    /// Đảo bảng phân bổ lúc này sẽ ghi Có dở dang của lệnh đã chốt, nên bị chặn và nêu số lệnh (chị chọn 30/12/2026, cùng quy tắc chênh giá hóa đơn mua của PR 221);
    /// sổ cái, thẻ giá thành, bảng phân bổ giữ nguyên.
    /// </summary>
    [Fact]
    public async Task ReversingLandedCost_AfterOrderCompleted_IsBlocked_AndChangesNothing()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var svc = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await svc.SaveBomAsync(h.Preparer, fx.Chip, [new(fx.Log, 1, 10)], null);
        var (receipt, freight) = await SupplierReceiptAndFreightAsync(s, h, fx, 15_000_000, D(3, 4));
        var order = await svc.CreateAsync(h.Preparer, new ProductionOrderInput(fx.Chip, fx.Object, fx.Wh, 100, D(3, 2)));
        await svc.ReleaseAsync(h.Approver, order.Id);
        var issue = await svc.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 3));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);

        var landed = await LandAsync(s, h, D(3, 5), receipt, freight, 15_000_000);
        var done = await svc.CompleteAsync(h.Approver, order.Id, 100, D(3, 10));
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["WIP"]));
        var cogsBefore = await BalanceAsync(s, h.Acc["COGS"]);

        var landedSvc = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var blocked = await Assert.ThrowsAsync<DomainException>(() => landedSvc.ReverseAsync(h.Approver, landed.Id, D(3, 12), "Đảo cước sau khi hoàn thành lệnh", landed.RowVersion));
        Assert.Equal(ErrorCodes.InvalidStateTransition, blocked.Code);
        Assert.Contains(order.Number, blocked.Message);

        s.Db.ChangeTracker.Clear();
        Assert.Equal(LandedCostStatus.Posted, (await s.Db.LandedCosts.AsNoTracking().SingleAsync(x => x.Id == landed.Id)).Status);
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["WIP"]));
        Assert.Equal(cogsBefore, await BalanceAsync(s, h.Acc["COGS"]));
        Assert.Equal(77_000_000m, (await svc.CostSheetAsync(h.Auditor, order.Id)).MaterialCost);
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
