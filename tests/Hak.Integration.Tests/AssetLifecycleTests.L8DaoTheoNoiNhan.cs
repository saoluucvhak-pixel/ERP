using Hak.Application.Assets;
using Hak.Application.Inventory;
using Hak.Application.Reconciliation;
using Hak.Application.Trade;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// L8 (chị chốt 31/12/2026, "cách 1"; `docs/audit/2026-12-31-l8-dao-theo-noi-nhan.md`), (d) phiếu sửa chữa: bạc đạn nhận cước, chênh giá hóa đơn khi còn trong kho rồi mới xuất
/// cho phiếu sửa chữa. Phiếu còn mở thì đảo chứng từ nguồn ghi Có đúng TK chi phí sửa chữa của dòng xuất và chi phí của phiếu trừ theo; phiếu đã đóng thì chặn.
/// </summary>
public partial class AssetLifecycleTests
{
    private sealed record L8Repair(AssetRepairService Repairs, AssetRepair Order, Guid Warehouse, Guid Bearing, Guid Receipt);

    /// <summary>Bạc đạn 2.500.000 nhập kho FIFO ngày 05/01 qua <paramref name="counter"/>; phiếu sửa chữa đã duyệt, đã bắt đầu, chưa xuất vật tư.</summary>
    private static async Task<L8Repair> L8RepairAsync(TestHost h, Scope s, string counter)
    {
        h.Acc["COGS"] = (await s.Setup.CreateAccountAsync(h.Admin, "COGS", "Giá vốn (mã thử)")).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "COGS", "COGS");
        var repairs = new AssetRepairService(s.Db, s.Stock, s.Audit, h.Clock);
        var asset = await CardAsync(h, s, "TS01", 120 * M, D(1, 10));
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "PT", "Kho phụ tùng")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.Fifo, D(1, 1), "QĐ thử");
        var bearing = (await s.Stock.CreateItemAsync(h.Admin, "BD01", "Bạc đạn", "cái", "INV")).Id;
        var doc = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh, D(1, 5), D(1, 5), "Nhập",
            [new StockLineInput(bearing, 1, 2_500_000, h.Acc[counter])], PartnerId: h.Partner["NCC01"]));
        await s.Stock.PostDocumentAsync(h.Approver, doc.Id);
        var wo = await repairs.CreateAsync(h.Preparer, new(asset.Id, RepairType.Emergency, D(2, 3), "Hỏng bạc đạn", null, null, "Cơ khí A", null, "Mòn bạc đạn", "Thay bạc đạn", 1 * M, [new(bearing, 1, 2_500_000)]));
        await repairs.SubmitAsync(h.Preparer, wo.Id); await repairs.DecideAsync(h.Approver, wo.Id, true, null);
        h.Clock.UtcNow = new DateTime(2026, 2, 3, 8, 0, 0, DateTimeKind.Utc); await repairs.StartAsync(h.Preparer, wo.Id);
        return new L8Repair(repairs, wo, wh, bearing, doc.Id);
    }

    private static async Task L8IssueAsync(TestHost h, Scope s, L8Repair r)
    {
        var issue = await r.Repairs.IssueMaterialsAsync(Boss(h), r.Order.Id, r.Warehouse, h.Acc["REPAIR"], D(2, 4));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
    }

    private static async Task<decimal> L8BalanceAsync(TestHost h, Scope s, string code) => (await s.Db.JournalLines.AsNoTracking().Where(l => l.AccountId == h.Acc[code]).Select(l => new { l.Side, l.Amount }).ToListAsync())
        .Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount);

    private static async Task<LandedCost> L8FreightAsync(TestHost h, Scope s, L8Repair r)
    {
        h.Acc["FREIGHT"] = (await s.Setup.CreateAccountAsync(h.Admin, "FREIGHT", "Chi phí mua hàng (mã thử)")).Id;
        var landed = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var freight = await DebitLineAsync(s, (await PostAsync(h, s, D(1, 6), "FREIGHT", 600_000, "Cước bạc đạn")).Id);
        var draft = await landed.SaveDraftAsync(h.Preparer, new LandedCostInput(D(1, 6), LandedCostBasis.Value, "Cước", [new(freight, 600_000)], [new(r.Receipt, 1)]));
        var preview = await landed.PreviewAsync(h.Approver, draft.Id);
        Assert.Equal(600_000m, Assert.Single(preview.Targets).InventoryPart);
        return await landed.PostAsync(h.Approver, draft.Id, preview.Fingerprint, draft.RowVersion);
    }

    /// <summary>
    /// (d) Cước 600.000 vào giá bạc đạn khi còn trong kho; bạc đạn xuất cho phiếu sửa chữa đang mở (chi phí 3.100.000). Đảo bảng phân bổ: Có TK sửa chữa 600.000 (không qua giá vốn),
    /// chi phí của phiếu về 2.500.000, đối chiếu sửa chữa không báo lệch.
    /// </summary>
    [Fact]
    public async Task L8_ReversingLandedCost_OfAPartLaterIssuedToAnOpenRepair_CreditsTheRepairAccount()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var r = await L8RepairAsync(h, s, "AP");
        var landed = await L8FreightAsync(h, s, r);
        await L8IssueAsync(h, s, r);
        Assert.Equal(3_100_000m, await L8BalanceAsync(h, s, "REPAIR"));
        s.Db.ChangeTracker.Clear();
        View(await r.Repairs.ListAsync(h.Auditor), r.Order.Id, v => Assert.Equal(3_100_000m, v.BookedCost));

        await new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).ReverseAsync(h.Approver, landed.Id, D(2, 5), "Cước tính nhầm", landed.RowVersion);
        s.Db.ChangeTracker.Clear();

        Assert.Equal((2_500_000m, 0m, 0m), (await L8BalanceAsync(h, s, "REPAIR"), await L8BalanceAsync(h, s, "COGS"), await L8BalanceAsync(h, s, "INV")));
        var row = Assert.Single(await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == landed.Id).ToListAsync());
        Assert.Equal((-600_000m, h.Acc["REPAIR"]), (row.Amount, row.AccountId!.Value));
        View(await r.Repairs.ListAsync(h.Auditor), r.Order.Id, v => Assert.Equal(2_500_000m, v.BookedCost));
        Assert.DoesNotContain((await RepairsCheckAsync(h, s, 2)).Lines, l => l.Status == ReconcileStatus.Difference);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>Phiếu sửa chữa nhận bạc đạn đã đóng (chi phí chốt 3.100.000): đảo bảng phân bổ bị chặn, nêu số phiếu, bảo lập chứng từ điều chỉnh.</summary>
    [Fact]
    public async Task L8_ReversingLandedCost_AfterTheReceivingRepairClosed_IsBlocked()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var r = await L8RepairAsync(h, s, "AP");
        var landed = await L8FreightAsync(h, s, r);
        await L8IssueAsync(h, s, r);
        h.Clock.UtcNow = new DateTime(2026, 2, 3, 14, 0, 0, DateTimeKind.Utc);
        await r.Repairs.RequestAcceptanceAsync(h.Preparer, r.Order.Id, 0, null);
        await r.Repairs.AcceptAsync(h.Preparer, r.Order.Id, true, null);
        await r.Repairs.CloseAsync(h.Approver, r.Order.Id, RepairNature.Expense);
        s.Db.ChangeTracker.Clear();
        var repairBefore = await L8BalanceAsync(h, s, "REPAIR");

        var svc = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var blocked = await Assert.ThrowsAsync<DomainException>(() => svc.ReverseAsync(h.Approver, landed.Id, D(2, 8), "Cước tính nhầm", landed.RowVersion));
        Assert.Equal(ErrorCodes.InvalidStateTransition, blocked.Code);
        Assert.Contains(r.Order.Number, blocked.Message);
        Assert.Contains("Lập chứng từ điều chỉnh", blocked.Message);
        s.Db.ChangeTracker.Clear();
        Assert.Equal(LandedCostStatus.Posted, (await s.Db.LandedCosts.AsNoTracking().SingleAsync(x => x.Id == landed.Id)).Status);
        Assert.Equal(repairBefore, await L8BalanceAsync(h, s, "REPAIR"));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// (d) Hóa đơn mua bạc đạn 2.600.000 (chênh 100.000 vào giá hàng còn trong kho); bạc đạn xuất cho phiếu sửa chữa đang mở (2.600.000). Đảo hóa đơn: Có TK sửa chữa 100.000,
    /// chi phí của phiếu về 2.500.000, giá vốn không đổi.
    /// </summary>
    [Fact]
    public async Task L8_ReversingAPurchaseInvoice_OfAPartLaterIssuedToAnOpenRepair_CreditsTheRepairAccount()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        foreach (var code in new[] { "GRNI", "VATIN" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code + " (mã thử)")).Id;
        await s.Setup.UpdateAccountAttributesAsync(h.Admin, h.Acc["GRNI"], true, Hak.Domain.Catalog.OpenItemNature.None, Hak.Domain.Catalog.CashKind.None, Hak.Domain.Catalog.NegativeBalancePolicy.None);
        foreach (var (role, code) in new[] { ("AP_TRADE", "AP"), ("GRNI", "GRNI"), ("VAT_INPUT", "VATIN") }) await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        var r = await L8RepairAsync(h, s, "GRNI");
        var invoices = new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var inv = await invoices.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Purchase, h.Partner["NCC01"], "1C26TAA", "960", D(1, 6), D(1, 6), "Mua bạc đạn",
            [new InvoiceLineInput(2_600_000, r.Receipt, 1)], DueDate: D(2, 6)));
        await invoices.PostAsync(h.Approver, inv.Id, acknowledgePriceDifferences: true);
        await L8IssueAsync(h, s, r);
        Assert.Equal(2_600_000m, await L8BalanceAsync(h, s, "REPAIR"));

        await invoices.ReverseAsync(h.Approver, inv.Id, D(2, 5), "Sai giá");
        s.Db.ChangeTracker.Clear();

        Assert.Equal((2_500_000m, 0m, 0m), (await L8BalanceAsync(h, s, "REPAIR"), await L8BalanceAsync(h, s, "COGS"), await L8BalanceAsync(h, s, "INV")));
        var row = Assert.Single(await s.Db.IssueCostAdjustments.AsNoTracking().Where(a => a.SourceId == inv.Id).ToListAsync());
        Assert.Equal((-100_000m, h.Acc["REPAIR"]), (row.Amount, row.AccountId!.Value));
        View(await r.Repairs.ListAsync(h.Auditor), r.Order.Id, v => Assert.Equal(2_500_000m, v.BookedCost));
        Assert.DoesNotContain((await RepairsCheckAsync(h, s, 2)).Lines, l => l.Status == ReconcileStatus.Difference);
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
