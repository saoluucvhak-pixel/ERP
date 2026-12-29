using Hak.Application.Assets;
using Hak.Application.Inventory;
using Hak.Application.Reconciliation;
using Hak.Domain.Assets;
using Hak.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

public partial class AssetLifecycleTests
{
    /// <summary>
    /// Đợt 1 (29/12/2026): cước 600.000 của lô bạc đạn đầu phân bổ sau khi đã xuất cho phiếu sửa chữa: phần đó ghi Nợ TK chi phí sửa chữa nên chi phí vật tư của phiếu
    /// là 6,6 triệu, đối chiếu phiếu sửa chữa vẫn khớp; đảo bảng phân bổ thì về lại 6 triệu.
    /// </summary>
    [Fact]
    public async Task RepairMaterialCost_IncludesLandedCostBookedToTheRepairAccount()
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
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Equal(6 * M, v.BookedCost));

        var freight = await DebitLineAsync(s, (await PostAsync(h, s, D(2, 5), "FREIGHT", 600_000, "Cước bạc đạn")).Id);
        var landed = new LandedCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var draft = await landed.SaveDraftAsync(h.Preparer, new LandedCostInput(D(2, 6), LandedCostBasis.Value, "Cước", [new(freight, 600_000)], [new(lots[0], 1)]));
        var posted = await landed.PostAsync(h.Approver, draft.Id, (await landed.PreviewAsync(h.Approver, draft.Id)).Fingerprint, draft.RowVersion);
        s.Db.ChangeTracker.Clear();
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Equal(6_600_000m, v.BookedCost));
        Assert.Equal(ReconcileStatus.Matched, (await RepairsCheckAsync(h, s, 2)).Status);

        await landed.ReverseAsync(h.Approver, posted.Id, D(2, 7), "Nhầm", posted.RowVersion);
        s.Db.ChangeTracker.Clear();
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Equal(6 * M, v.BookedCost));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
