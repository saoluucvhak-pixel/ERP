using Hak.Application.Production;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Đợt 2 (29/12/2026): phế liệu thu hồi giảm giá thành, định mức nhiều cấp (chặn vòng lặp, nổ định mức), thứ tự tính giá thành phân bước.</summary>
public partial class ProductionCostTests
{
    /// <summary>
    /// Lệnh đã xuất 110 tấn gỗ (66 triệu). Thu hồi 5 tấn mùn cưa ước 1 triệu: Nợ tồn kho mùn / Có dở dang, thẻ giá thành 65 triệu; hoàn thành lệnh thì 154 về 0 và thẻ đã chốt vẫn nêu
    /// phần thu hồi. Phiếu phế liệu không vào sản lượng của lần tính giá thành cuối kỳ.
    /// </summary>
    [Fact]
    public async Task ScrapRecovery_ReducesTheOrdersCost_ButIsNotOutput()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var (svc, order, _) = await RunningOrderAsync(fx, s);
        var sawdust = (await s.Stock.CreateItemAsync(h.Admin, "MUN", "Mùn cưa thu hồi", "tấn", "RAW")).Id;

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateScrapRecoveryAsync(h.Preparer, order.Id, [new(fx.Chip, 1, 1_000)], D(3, 6))));          // thành phẩm
        Assert.Equal(ErrorCodes.AmountNotPositive, await CodeOf(() => svc.CreateScrapRecoveryAsync(h.Preparer, order.Id, [new(sawdust, 5, 0)], D(3, 6))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateScrapRecoveryAsync(h.Preparer, order.Id, [new(sawdust, 5, 66_000_001)], D(3, 6))));   // vượt chi phí của lệnh
        var doc = await svc.CreateScrapRecoveryAsync(h.Preparer, order.Id, [new(sawdust, 5, 1_000_000)], D(3, 6));
        Assert.Equal(66_000_000m, (await svc.CostSheetAsync(h.Auditor, order.Id)).TotalCost);   // phiếu còn nháp chưa trừ
        await s.Stock.PostDocumentAsync(h.Approver, doc.Id);
        Assert.Equal(65_000_000m, await BalanceAsync(s, h.Acc["WIP"]));
        var sheet = await svc.CostSheetAsync(h.Auditor, order.Id);
        Assert.Equal((66_000_000m, 1_000_000m, 65_000_000m), (sheet.MaterialCost, sheet.ScrapRecovery, sheet.TotalCost));
        Assert.DoesNotContain(sheet.Materials, m => m.RawItemId == sawdust);
        Assert.Equal(110m, Assert.Single(await svc.ReturnableAsync(h.Auditor, order.Id)).Quantity);
        Assert.Contains(await svc.IssuesAsync(h.Auditor, order.Id), i => i.Kind == ProductionDocumentKind.ScrapRecovery && i.StockDocumentId == doc.Id);

        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var preview = await costing.PreviewAsync(h.Auditor, fx.Object, fx.March, 65_000_000);
        Assert.Equal(0m, preview.OutputQuantity);
        Assert.Contains(preview.Sources, x => x.Kind == CostSourceKind.ScrapRecovery && x.Amount == -1_000_000);
        Assert.DoesNotContain(preview.Warnings, w => w.Contains("lệnh đang làm dở"));

        var done = await svc.CompleteAsync(h.Approver, order.Id, 100, D(3, 10));
        Assert.Equal((65_000_000m, 650_000m), (done.TotalCost, done.UnitCost));
        await s.Stock.PostDocumentAsync(h.Preparer, done.ReceiptDocumentId!.Value);
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["WIP"]));
        var frozen = await svc.CostSheetAsync(h.Auditor, order.Id);
        Assert.Equal((1_000_000m, 65_000_000m), (frozen.ScrapRecovery, frozen.TotalCost));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>Định mức A dùng B, B dùng C: lưu C dùng lại A thì từ chối và nêu đường vòng. Nổ A cho 10 đơn vị: B 22 (hao hụt 10%), X 10, Y 66 ở cấp 2; Y chỉ có 50 nên thiếu 16.</summary>
    [Fact]
    public async Task MultiLevelBom_BlocksLoops_AndExplodesToRawMaterials()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        var svc = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        async Task<Guid> Item(string code) => (await s.Stock.CreateItemAsync(h.Admin, code, "Vật tư " + code, "cái", "RAW")).Id;
        var (a, b, c, x, y) = (await Item("A"), await Item("B"), await Item("C"), await Item("X"), await Item("Y"));
        await svc.SaveBomAsync(h.Preparer, a, [new(b, 2, 10), new(x, 1, 0)], null);
        await svc.SaveBomAsync(h.Preparer, b, [new(y, 3, 0), new(c, 1, 0)], null);
        var loop = await Assert.ThrowsAsync<DomainException>(() => svc.SaveBomAsync(h.Preparer, c, [new(a, 1, 0)], null));
        Assert.Equal(ErrorCodes.ValidationFailed, loop.Code);
        Assert.Contains("C → A → B → C", loop.Message);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.SaveBomAsync(h.Preparer, b, [new(a, 1, 0)], null)));
        await svc.SaveBomAsync(h.Preparer, b, [new(y, 3, 0)], null);
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, y, 50, 500_000, h.Acc["EQUITY"], D(3, 1));

        var e = await svc.ExplodeBomAsync(h.Auditor, a, 10);
        Assert.Equal([(1, "B", 22m, true), (2, "Y", 66m, false), (1, "X", 10m, false)], e.Levels.Select(l => (l.Level, l.Code, l.Required, l.IsSemiFinished)).ToList());
        Assert.Equal([("X", 10m, 0m, 10m), ("Y", 66m, 50m, 16m)], e.Materials.Select(m => (m.Code, m.Required, m.Available, m.Shortage)).ToList());
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => svc.ExplodeBomAsync(h.Auditor, x, 1)));
    }

    /// <summary>
    /// Phân bước: bán thành phẩm BTP của đối tượng SX-1 xuất 10 cái vào dở dang SX-2. SX-2 không tính được trước SX-1. SX-1 tính xong thì phần chênh lệch 500 của bán thành phẩm đã xuất
    /// vào dở dang SX-2 (không vào giá vốn), nên SX-2 nhận giá thành thực tế; hủy thì SX-2 trước SX-1.
    /// </summary>
    [Fact]
    public async Task StepCosting_RunsEarlierStepFirst_AndPassesItsDifferenceToTheNextStep()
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
        await PostDocAsync(s, h, StockDocumentType.Issue, fx.Wh, fx.Log, 10, null, h.Acc["WIP1"], D(3, 2));              // 1.500 vào dở dang SX-1
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, semi, 10, 1_000, h.Acc["WIP1"], D(3, 3));              // giá kế hoạch 100
        await PostDocAsync(s, h, StockDocumentType.Issue, fx.Wh, semi, 10, null, h.Acc["WIP2"], D(3, 4));                // BTP vào công đoạn 2
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, final, 10, 2_000, h.Acc["WIP2"], D(3, 5));            // giá kế hoạch 200

        Assert.Contains((await costing.PreviewAsync(h.Auditor, step2.Id, fx.March, 0)).Warnings, w => w.Contains("tính giá thành SX-1"));
        Assert.Equal(ErrorCodes.CostingPending, await CodeOf(() => costing.RunAsync(h.Approver, step2.Id, fx.March, 0, "")));
        var first = await costing.RunAsync(h.Approver, step1.Id, fx.March, 0, "");
        Assert.Equal(500m, first.Difference);
        Assert.Equal((0m, -500m, 0m), (await BalanceAsync(s, h.Acc["WIP1"]), await BalanceAsync(s, h.Acc["WIP2"]), await BalanceAsync(s, h.Acc["COGS"])));   // 1.000 + 500 − 2.000
        var row = await s.Db.IssueCostAdjustments.AsNoTracking().SingleAsync(a => a.SourceId == first.Id);
        Assert.Equal((500m, h.Acc["WIP2"]), (row.Amount, row.AccountId!.Value));

        var second = await costing.RunAsync(h.Approver, step2.Id, fx.March, 0, "");
        Assert.Equal((1_500m, 150m), (second.ActualCost, second.UnitCost));                                          // 1.000 + 500 của công đoạn trước
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["WIP2"]));
        Assert.Equal(ErrorCodes.PeriodCosted, await CodeOf(() => costing.ReverseAsync(h.Approver, first.Id, "Tính lại")));
        await costing.ReverseAsync(h.Approver, second.Id, "Tính lại");
        await costing.ReverseAsync(h.Approver, first.Id, "Tính lại");
        Assert.Equal((500m, -1_000m), (await BalanceAsync(s, h.Acc["WIP1"]), await BalanceAsync(s, h.Acc["WIP2"])));   // về lại như trước khi tính
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>Thành phẩm còn tồn hết thì lần tính giá thành không cần vai trò giá vốn; chỉ báo thiếu khi thật sự có phần đã xuất phải ghi vào giá vốn.</summary>
    [Fact]
    public async Task CostRun_AllOutputInStock_DoesNotNeedTheCogsRole()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        s.Db.AccountRoleMappings.RemoveRange(await s.Db.AccountRoleMappings.Where(m => m.CompanyId == h.CompanyId && m.RoleCode == "COGS").ToListAsync());
        await s.Db.SaveChangesAsync();
        var svc = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, fx.Log, 100, 50_000_000, h.Acc["EQUITY"], D(3, 1));
        await PostDocAsync(s, h, StockDocumentType.Issue, fx.Wh, fx.Log, 100, null, h.Acc["WIP"], D(3, 2));
        await PostDocAsync(s, h, StockDocumentType.Receipt, fx.Wh, fx.Chip, 80, 56_000_000, h.Acc["WIP"], D(3, 20));
        await svc.RunAsync(h.Approver, fx.Object, fx.March, 0, "Hết dở dang");
        Assert.Equal((0m, 50_000_000m), (await BalanceAsync(s, h.Acc["WIP"]), await BalanceAsync(s, h.Acc["FG"])));
    }

    /// <summary>Phế liệu thu hồi ở chế độ TT99 ghi thẳng Nợ tồn kho phế liệu / Có TK dở dang, không vòng qua TK 621 và không đòi ánh xạ PROD_MATERIAL_DIRECT.</summary>
    [Fact]
    public async Task ScrapRecovery_UnderTt99_CreditsWipDirectly_WithoutNeeding621Role()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = await SetupAsync(s, h);
        // Mở hai TK 621x và bỏ ánh xạ PROD_MATERIAL_DIRECT: phiếu xuất NVL sẽ đòi ánh xạ, nhưng sau khi xuất xong mà bỏ ánh xạ thì phiếu thu hồi phế liệu vẫn ghi thẳng Có 154.
        await s.Setup.CreateAccountAsync(h.Admin, "621A", "Chi phí NVL trực tiếp A", null);
        await s.Setup.CreateAccountAsync(h.Admin, "621B", "Chi phí NVL trực tiếp B", null);
        var (svc, order, _) = await RunningOrderAsync(fx, s);
        s.Db.AccountRoleMappings.RemoveRange(await s.Db.AccountRoleMappings.Where(m => m.CompanyId == h.CompanyId && m.RoleCode == Hak.Application.Inventory.StockService.DirectMaterialRole).ToListAsync());
        await s.Db.SaveChangesAsync();

        var sawdust = (await s.Stock.CreateItemAsync(h.Admin, "MUN99", "Mùn cưa", "tấn", "RAW")).Id;
        var doc = await svc.CreateScrapRecoveryAsync(h.Preparer, order.Id, [new(sawdust, 2, 500_000)], D(3, 6));
        var posted = await s.Stock.PostDocumentAsync(h.Approver, doc.Id);
        var lines = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == posted.VoucherId select l).ToListAsync();
        Assert.Equal(2, lines.Count);
        Assert.Contains(lines, l => l.AccountId == h.Acc["WIP"] && l.Side == Hak.Domain.Vouchers.Side.Credit && l.Amount == 500_000m);
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
