using Hak.Application.Assets;
using Hak.Application.Inventory;
using Hak.Application.Reconciliation;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Sửa lỗi rà soát 30/12/2026, nhóm giá thành và kho: T4 (`docs/audit/2026-12-31-sua-loi-gia-thanh-kho.md`).</summary>
public partial class AssetLifecycleTests
{
    /// <summary>
    /// T4: hai bạc đạn (lô 2,5 và 3,5 triệu) xuất cho phiếu sửa chữa. Cước 600.000 của lô đầu phân bổ khi phiếu còn làm: vào chi phí sửa chữa của phiếu (6,6 triệu).
    /// Đóng phiếu (chi phí đã chốt). Đảo bảng phân bổ đó lúc này sẽ ghi Có chi phí của phiếu đã đóng: bị chặn, nêu số phiếu, như lệnh sản xuất đã hoàn thành.
    /// Cước 700.000 của lô sau phân bổ sau khi đóng: vào giá vốn, ghi chú nêu phiếu đã đóng; chi phí của phiếu và TK sửa chữa không đổi, đối chiếu không báo lệch.
    /// </summary>
    [Fact]
    public async Task T4_LandedCostAfterTheRepairIsClosed_GoesToCogs_AndReversingAnEarlierOneIsBlocked()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        h.Acc["COGS"] = (await s.Setup.CreateAccountAsync(h.Admin, "COGS", "Giá vốn (mã thử)")).Id;
        h.Acc["FREIGHT"] = (await s.Setup.CreateAccountAsync(h.Admin, "FREIGHT", "Chi phí mua hàng (mã thử)")).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "COGS", "COGS");
        var repairs = new AssetRepairService(s.Db, s.Stock, s.Audit, h.Clock);
        var asset = await CardAsync(h, s, "TS01", 120 * M, D(1, 10));
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "PT", "Kho phụ tùng")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.Fifo, D(1, 1), "QĐ thử");
        var bearing = (await s.Stock.CreateItemAsync(h.Admin, "BD01", "Bạc đạn", "cái", "INV")).Id;
        var lots = new List<Guid>();
        foreach (var (d, value) in new[] { (D(1, 5), 2_500_000m), (D(1, 20), 3_500_000m) })
        {
            var doc = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh, d, d, "Nhập", [new StockLineInput(bearing, 1, value, h.Acc["AP"])], PartnerId: h.Partner["NCC01"]));
            await s.Stock.PostDocumentAsync(h.Approver, doc.Id);
            lots.Add(doc.Id);
        }
        var wo = await repairs.CreateAsync(h.Preparer, new(asset.Id, RepairType.Emergency, D(2, 3), "Hỏng bạc đạn", null, null, "Cơ khí A", null, "Mòn bạc đạn", "Thay 2 bạc đạn", 1 * M, [new(bearing, 2, 2_500_000)]));
        await repairs.SubmitAsync(h.Preparer, wo.Id); await repairs.DecideAsync(h.Approver, wo.Id, true, null);
        h.Clock.UtcNow = new DateTime(2026, 2, 3, 8, 0, 0, DateTimeKind.Utc); await repairs.StartAsync(h.Preparer, wo.Id);
        var issue = await repairs.IssueMaterialsAsync(Boss(h), wo.Id, wh, h.Acc["REPAIR"], D(2, 4));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);

        var landed = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        async Task<LandedCostPreview> DraftAsync(DateOnly d, Guid lot, decimal amount)
        {
            var freight = await DebitLineAsync(s, (await PostAsync(h, s, d, "FREIGHT", amount, "Cước bạc đạn")).Id);
            var draft = await landed.SaveDraftAsync(h.Preparer, new LandedCostInput(d, LandedCostBasis.Value, "Cước", [new(freight, amount)], [new(lot, 1)]));
            return await landed.PreviewAsync(h.Approver, draft.Id);
        }
        async Task<decimal> Balance(string code) => (await s.Db.JournalLines.AsNoTracking().Where(l => l.AccountId == h.Acc[code]).Select(l => new { l.Side, l.Amount }).ToListAsync())
            .Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount);

        var before = await DraftAsync(D(2, 5), lots[0], 600_000);
        Assert.Equal("REPAIR", Assert.Single(Assert.Single(before.Targets).Issued).AccountCode);
        var first = await landed.PostAsync(h.Approver, before.Id, before.Fingerprint, (await s.Db.LandedCosts.AsNoTracking().SingleAsync(x => x.Id == before.Id)).RowVersion);
        h.Clock.UtcNow = new DateTime(2026, 2, 3, 14, 0, 0, DateTimeKind.Utc);
        await repairs.RequestAcceptanceAsync(h.Preparer, wo.Id, 0, null);
        await repairs.AcceptAsync(h.Preparer, wo.Id, true, null);
        await repairs.CloseAsync(h.Approver, wo.Id, RepairNature.Expense);
        s.Db.ChangeTracker.Clear();
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Equal(6_600_000m, v.BookedCost));
        var repairBefore = await Balance("REPAIR");

        var blocked = await Assert.ThrowsAsync<DomainException>(() => landed.ReverseAsync(h.Approver, first.Id, D(2, 8), "Phân bổ nhầm", first.RowVersion));
        Assert.Equal(ErrorCodes.InvalidStateTransition, blocked.Code);
        Assert.Contains(wo.Number, blocked.Message);
        s.Db.ChangeTracker.Clear();
        Assert.Equal(LandedCostStatus.Posted, (await s.Db.LandedCosts.AsNoTracking().SingleAsync(x => x.Id == first.Id)).Status);

        var after = await DraftAsync(D(2, 9), lots[1], 700_000);
        var part = Assert.Single(Assert.Single(after.Targets).Issued);
        Assert.Equal(("COGS", 700_000m), (part.AccountCode, part.Amount));
        Assert.Contains(wo.Number, part.Note);
        await landed.PostAsync(h.Approver, after.Id, after.Fingerprint, (await s.Db.LandedCosts.AsNoTracking().SingleAsync(x => x.Id == after.Id)).RowVersion);
        s.Db.ChangeTracker.Clear();

        Assert.Equal((repairBefore, 700_000m), (await Balance("REPAIR"), await Balance("COGS")));
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Equal(6_600_000m, v.BookedCost));
        Assert.DoesNotContain((await RepairsCheckAsync(h, s, 2)).Lines, l => l.Status == ReconcileStatus.Difference);
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
