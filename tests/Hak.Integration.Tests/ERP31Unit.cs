using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Rules;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Đợt TSCĐ 27/12/2026, hạng mục 4: khấu hao máy dùng chung vào 6274, chi phí khác vào 6277; chia 627 cho hai sản phẩm (1541, 1542) theo sản lượng hoặc theo vật liệu trực tiếp
/// không lệch một đồng; tính giá thành bị chặn khi quên chạy khấu hao; chứng từ phân bổ không đảo được khi còn lần tính giá thành của kỳ.
/// </summary>
public partial class ClosingChain137Tests
{
    [Fact]
    public async Task ERP31_RejectMixedOutputUnits()
    {
        using var b = await StartAsync(true); var (h, s) = (b.H, b.S);
        foreach (var (code, name) in new[] { ("1541", "Dở dang sản phẩm A"), ("1542", "Dở dang sản phẩm B") })
            b.A[code] = (await s.Setup.AddChildAccountAsync(h.Admin, b.A["154"], code, name)).Id;
        await s.Closing.ActivateRuleSetAsync(h.Admin, (await s.Closing.CreateRuleSetAsync(h.Admin, "KC", new(2026, 1, 1), null,
            [new("Chi phí sản xuất chung", "627", "1541"), new("Doanh thu", "511,515,711", "911"), new("Chi phí", "632,635,641,642,811,821", "911"), new("Lãi, lỗ", "911", "4212")])).Id);

        // Máy dùng chung 600 triệu, 60 tháng: 10 triệu mỗi tháng vào 6274. Dịch vụ mua ngoài 1.000.001 vào 6277 (số lẻ để thấy cách chia phần dư).
        var buy = await b.PostAsync(Mar1, b.D("211", 600 * M), b.C("331", 600 * M, b.Supplier));
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == buy.Id && l.Side == Side.Debit select l.Id).SingleAsync();
        var machine = await s.Assets.CreateAsync(h.Preparer, new AssetInput("MAYCHUNG", "Máy dùng chung", AssetClass.FixedAsset, b.A["211"], b.A["2141"], b.A["6274"], ProrationPolicy.FullMonth, 0, 60, Mar1, [new(line, 600 * M)]));
        await s.Assets.ActivateAsync(h.Approver, machine.Id);
        await b.PostAsync(new(2026, 3, 6), b.D("6277", 1_000_001), b.C("331", 1_000_001, b.Supplier));

        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO", "Kho thử")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.MovingAverage, new(2026, 1, 1), "QĐ thử");
        var raw = (await s.Stock.CreateItemAsync(h.Admin, "VL", "Vật liệu", "kg", "152")).Id;
        var itemA = (await s.Stock.CreateItemAsync(h.Admin, "TPA", "Sản phẩm A", "kg", "155")).Id;
        var itemB = (await s.Stock.CreateItemAsync(h.Admin, "TPB", "Sản phẩm B", "tấn", "155")).Id;
        async Task Move(StockDocumentType type, Guid item, decimal qty, decimal? value, DateOnly d, string counter, Guid? partner = null) => await s.Stock.PostDocumentAsync(h.Approver,
            (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(type, wh, d, d, type.ToString(), [new StockLineInput(item, qty, value, b.A[counter])], PartnerId: partner))).Id);
        await Move(StockDocumentType.Receipt, raw, 100, 100 * M, new(2026, 2, 6), "331", b.Supplier);
        await Move(StockDocumentType.Issue, raw, 40, null, new(2026, 3, 2), "1541");             // vật liệu A 40
        await Move(StockDocumentType.Issue, raw, 60, null, new(2026, 3, 2), "1542");             // vật liệu B 60
        await Move(StockDocumentType.Receipt, itemA, 3, 3 * M, new(2026, 3, 10), "1541");        // 3 sản phẩm A, giá tạm
        await Move(StockDocumentType.Receipt, itemB, 7, 7 * M, new(2026, 3, 10), "1542");        // 7 sản phẩm B, giá tạm

        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var objA = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("A", "Sản phẩm A", itemA, b.A["1541"], 0))).Id;
        var objB = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("B", "Sản phẩm B", itemB, b.A["1542"], 0))).Id;
        var march = await b.PeriodAsync(3);

        // Quên chạy khấu hao: xem trước nêu thẻ còn thiếu, ghi sổ giá thành bị từ chối với mã riêng.
        Assert.Contains("MAYCHUNG", (await costing.PreviewAsync(h.Auditor, objA, march, 0)).Warnings.Single(w => w.Contains("Chưa chạy khấu hao")));
        Assert.Equal(ErrorCodes.DepreciationPending, await CodeOf(() => costing.RunAsync(h.Approver, objA, march, 0, "Quên khấu hao")));
        await s.Assets.RunAsync(h.Approver, march);
        Assert.DoesNotContain((await costing.PreviewAsync(h.Auditor, objA, march, 0)).Warnings, w => w.Contains("Chưa chạy khấu hao"));
        Assert.Equal(10 * M, await b.BalanceAsync("6274"));

        // Phân bổ 627 cho hai đối tượng: mỗi tài khoản chia theo phần dư lớn nhất, tổng đúng bằng số dư.
        var options = await s.Closing.OverheadOptionsAsync(h.Auditor, march);
        Assert.Equal((10 * M, 1_000_001m), (options.Accounts.Single(a => a.Code == "6274").Balance, options.Accounts.Single(a => a.Code == "6277").Balance));
        var input = new OverheadAllocationInput(OverheadBasis.OutputQuantity, options.Accounts.Where(a => a.Code is "6274" or "6277").Select(a => a.Id).ToList(), [new(objA), new(objB)]);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Closing.PreviewOverheadAsync(h.Auditor, march, input)));
    }
}
