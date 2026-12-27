using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Domain.Common;
using Hak.Domain.Cycles;
using Hak.Domain.Inventory;

namespace Hak.Integration.Tests;

/// <summary>Lỗi N1: lọc "chờ kiểm nghiệm" phải áp trước giới hạn số phiếu. Số phiếu, số biên bản là số thử.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task Inspection_OnlyPending_FindsOlderReceipt_WhenNewestLimitAreInspected()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await Phase2Fixture.ConfigureAsync(h, s);
        var inspections = new Hak.Application.Cycles.GoodsInspectionService(s.Db, s.Audit, h.Clock);
        var pending = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), "Nhập chờ kiểm nghiệm",
            [new StockLineInput(fx.Add, 5, 0, fx.A("GRNI"))], PartnerId: h.Partner["NCC01"]));

        // Đúng ListLimits.Rows phiếu nhập mới hơn, phiếu nào cũng đã có biên bản (nạp thẳng để test nhanh).
        var now = h.Clock.UtcNow;
        for (var i = 0; i < ListLimits.Rows; i++)
        {
            var doc = new StockDocument { Id = Ids.New(), CompanyId = h.CompanyId, Number = $"TEST-PN-{i:00000}", Type = StockDocumentType.Receipt, WarehouseId = fx.Wh,
                DocumentDate = D(3, 20), PostingDate = D(3, 20), Description = "Phiếu thử đã kiểm nghiệm", CreatedAt = now, CreatedBy = h.PreparerId, RowVersion = 1 };
            s.Db.StockDocuments.Add(doc);
            s.Db.GoodsInspections.Add(new GoodsInspection { Id = Ids.New(), CompanyId = h.CompanyId, Number = $"TEST-BBKN-{i:00000}", StockDocumentId = doc.Id, InspectionDate = D(3, 20),
                Inspector = "Ban thử", CreatedAt = now, CreatedBy = h.PreparerId, RowVersion = 1 });
        }
        await s.Db.SaveChangesAsync();
        s.Db.ChangeTracker.Clear();

        var only = Assert.Single(await inspections.ReceiptsAsync(h.Auditor, onlyPending: true));
        Assert.Equal(pending.Id, only.StockDocumentId);
        Assert.Null(only.Inspection);
        var all = await inspections.ReceiptsAsync(h.Auditor);
        Assert.Equal(ListLimits.Rows, all.Count);                                                      // không lọc: giữ giới hạn, phiếu mới nhất trước
        Assert.All(all, r => Assert.NotNull(r.Inspection));
    }
}
