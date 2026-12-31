using Hak.Application.Inventory;
using Hak.Application.Management;
using Hak.Application.Production;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Rà soát 30/12/2026, nhóm bộ phận, lô, sê-ri: T5 (giá vốn theo bộ phận ở kho bình quân cuối tháng không tính hai lần), T6 (hàng bán bị trả lại giảm giá vốn đúng bộ phận),
/// L2 (bộ phận kế thừa đã ngừng dùng vẫn ghi sổ được). Mọi số là số minh họa.
/// </summary>
public partial class TradeTests
{
    private sealed record CenterFx(Fx Fx, Guid Store, Guid Shop, Guid Warehouse, StockDocument Issue, CostCenterService Centers);

    /// <summary>Kho bình quân cuối tháng gắn bộ phận KHO; nhập 10 kg 1.000.000 ngày 01/03, xuất bán 10 kg ngày 05/03 (giá vốn chờ tính giá).</summary>
    private static async Task<CenterFx> MonthlyCentersAsync()
    {
        var fx = await SetupAsync();
        var centers = new CostCenterService(fx.S.Db, fx.S.Audit, fx.H.Clock);
        var store = (await centers.SaveAsync(fx.H.Admin, null, new CostCenterInput("KHO", "Bộ phận kho"))).Id;
        var shop = (await centers.SaveAsync(fx.H.Admin, null, new CostCenterInput("BAN", "Bộ phận bán hàng"))).Id;
        var k = await Warehouse137Async(fx, "K-BQT", CostingMethod.MonthlyAverage);
        await fx.S.Stock.SetWarehouseCostCenterAsync(fx.H.Admin, k, store);
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000_000, D(3, 1));
        var issue = await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 5), "COGS");
        return new CenterFx(fx, store, shop, k, issue, centers);
    }

    private static async Task<CommercialInvoice> SoldToCenterAsync(Fx fx, Guid issueId, decimal qty, DateOnly d, string no, Guid center)
    {
        var sale = await fx.Inv.CreateAsync(fx.H.Preparer, new InvoiceInput(InvoiceKind.Sales, fx.H.Partner["KH01"], "1C26TBP", no, d, d, "Bán theo bộ phận",
            [new InvoiceLineInput(150_000, issueId, 1, StockQuantity: qty, CostCenterId: center)], DueDate: d.AddDays(30)));
        return await fx.Inv.PostAsync(fx.H.Approver, sale.Id);
    }

    private static async Task<CostingRun> CostMarchAsync(Fx fx, Guid warehouse)
        => await fx.S.Stock.RunMonthlyCostingAsync(fx.H.Approver, warehouse, (await fx.S.Db.AccountingPeriods.SingleAsync(p => p.PeriodNo == 3)).Id);

    private static async Task<(decimal Store, decimal Shop, decimal None)> CogsByCenterAsync(CenterFx c)
        => (await CenterBalanceAsync(c.Fx, "COGS", c.Store), await CenterBalanceAsync(c.Fx, "COGS", c.Shop), await CenterBalanceAsync(c.Fx, "COGS", null));

    /// <summary>T5: hóa đơn 4 kg ghi sổ trước khi tính giá, 6 kg ghi sổ sau. Trước đây bộ phận bán nhận 1.000.000 lúc tính giá rồi thêm 600.000 lúc ghi hóa đơn thứ hai, kho âm 600.000.</summary>
    [Fact]
    public async Task T5_PartlyInvoicedBeforeMonthlyCosting_GivesTheSalesCenterTheCostOnce()
    {
        var c = await MonthlyCentersAsync();
        using var fx = c.Fx;
        await SoldToCenterAsync(fx, c.Issue.Id, 4, D(3, 6), "0000701", c.Shop);
        Assert.Equal((0m, 0m, 0m), await CogsByCenterAsync(c));                       // chưa có giá: chưa có gì để chuyển

        var run = await CostMarchAsync(fx, c.Warehouse);
        Assert.Equal((600_000m, 400_000m, 0m), await CogsByCenterAsync(c));           // phần chưa có hóa đơn ở lại bộ phận của dòng xuất
        Assert.Contains("invoiceLines", run.ResultJson);                              // dòng hóa đơn đã chuyển được lưu cùng kết quả
        await SoldToCenterAsync(fx, c.Issue.Id, 6, D(3, 20), "0000702", c.Shop);
        Assert.Equal((0m, 1_000_000m, 0m), await CogsByCenterAsync(c));
        Assert.Equal(1_000_000m, await fx.Bal("COGS"));
        await Reconciled137Async(fx);
    }

    /// <summary>
    /// T5: tính giá, ghi sổ hóa đơn (chuyển 1.000.000 sang BAN), hủy lần tính giá rồi tính lại. Trước đây BAN nhận 2.000.000, KHO âm 1.000.000.
    /// Đảo hóa đơn sau khi tính lại thì phần lần tính giá đã chuyển trở về KHO; hủy lần tính thứ hai thì không còn gì ở bộ phận nào.
    /// </summary>
    [Fact]
    public async Task T5_CancellingAndRecostingAfterTheInvoice_DoesNotChargeTheSalesCenterTwice()
    {
        var c = await MonthlyCentersAsync();
        using var fx = c.Fx;
        var first = await CostMarchAsync(fx, c.Warehouse);
        Assert.Equal((1_000_000m, 0m, 0m), await CogsByCenterAsync(c));
        var sale = await SoldToCenterAsync(fx, c.Issue.Id, 10, D(3, 20), "0000711", c.Shop);
        Assert.Equal((0m, 1_000_000m, 0m), await CogsByCenterAsync(c));

        fx.H.Clock.UtcNow = fx.H.Clock.UtcNow.AddMinutes(1);
        await fx.S.Stock.ReverseCostingRunAsync(fx.H.Approver, first.Id, "Tính lại");
        Assert.Equal((0m, 0m, 0m), await CogsByCenterAsync(c));                       // giá trị của lần tính đã hủy không còn ở bộ phận nào
        Assert.Equal(0m, await fx.Bal("COGS"));

        var second = await CostMarchAsync(fx, c.Warehouse);
        Assert.Equal((0m, 1_000_000m, 0m), await CogsByCenterAsync(c));
        Assert.Equal(1_000_000m, await fx.Bal("COGS"));

        // Hóa đơn đã có trong lần tính: bút toán hóa đơn không có phần chuyển nên đảo hóa đơn phải trả phần đó về bộ phận của dòng xuất.
        await fx.Inv.ReverseAsync(fx.H.Approver, sale.Id, D(3, 25), "Lập nhầm");
        Assert.Equal((1_000_000m, 0m, 0m), await CogsByCenterAsync(c));
        await fx.S.Stock.ReverseCostingRunAsync(fx.H.Approver, second.Id, "Tính lại lần nữa");
        Assert.Equal((0m, 0m, 0m), await CogsByCenterAsync(c));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>T6: khách trả 1 kg của hóa đơn bộ phận BAN: phiếu nhập trả hàng mang bộ phận BAN nên giảm giá vốn của BAN, không ghi vào cột không gắn bộ phận.</summary>
    [Fact]
    public async Task T6_SalesReturn_ReducesCogsOfTheInvoiceLineCenter()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var centers = new CostCenterService(s.Db, s.Audit, h.Clock);
        var store = (await centers.SaveAsync(h.Admin, null, new CostCenterInput("KHO", "Bộ phận kho"))).Id;
        var shop = (await centers.SaveAsync(h.Admin, null, new CostCenterInput("BAN", "Bộ phận bán hàng"))).Id;
        await s.Stock.SetWarehouseCostCenterAsync(h.Admin, fx.Wh, store);
        await PostedReceiptAsync(fx, 10, 1_000_000, D(3, 1), fx.Add);
        var issue = await PostedIssueAsync(fx, 4, D(3, 5), fx.Add);
        var sale = await SoldToCenterAsync(fx, issue.Id, 4, D(3, 6), "0000721", shop);
        Assert.Equal((0m, 400_000m), (await CenterBalanceAsync(fx, "COGS", store), await CenterBalanceAsync(fx, "COGS", shop)));

        var ret = await fx.Inv.CreateReturnReceiptAsync(h.Preparer, sale.Id, 1, 1, D(3, 7));
        Assert.Equal(shop, Assert.Single(ret.Lines).CostCenterId);
        var credit = await fx.Inv.CreateAdjustmentAsync(h.Preparer, new AdjustmentInput(sale.Id, InvoicePurpose.Return, "1C26TBP", "0000722", D(3, 7), D(3, 7), "Khách trả 1 kg", [new AdjustmentLineInput(1, ret.Id, 1)]));
        await fx.Inv.PostAsync(h.Approver, credit.Id);
        Assert.Equal((0m, 300_000m, 0m), (await CenterBalanceAsync(fx, "COGS", store), await CenterBalanceAsync(fx, "COGS", shop), await CenterBalanceAsync(fx, "COGS", null)));

        // Dòng hóa đơn không gắn bộ phận: phiếu trả lấy bộ phận đã ghi trên dòng xuất.
        var issue2 = await PostedIssueAsync(fx, 2, D(3, 8), fx.Add);
        var sale2 = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26TBP", "0000723", D(3, 8), D(3, 8), "Bán không bộ phận",
            [new InvoiceLineInput(150_000, issue2.Id, 1, StockQuantity: 2)], DueDate: D(4, 8)));
        await fx.Inv.PostAsync(h.Approver, sale2.Id);
        Assert.Equal(store, Assert.Single((await fx.Inv.CreateReturnReceiptAsync(h.Preparer, sale2.Id, 1, 1, D(3, 9))).Lines).CostCenterId);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// L2: bộ phận KHO (dòng xuất) và BAN (dòng hóa đơn) ngừng dùng sau khi chứng từ gốc đã ghi: tính giá cuối tháng, ghi sổ hóa đơn chuyển bộ phận, phiếu trả hàng vẫn ghi sổ được.
    /// Người lập chọn bộ phận đã ngừng dùng trên phiếu mới thì vẫn bị chặn.
    /// </summary>
    [Fact]
    public async Task L2_InheritedInactiveCenters_StillPost_ButANewChoiceIsRefused()
    {
        var c = await MonthlyCentersAsync();
        using var fx = c.Fx;
        var (h, s) = (fx.H, fx.S);
        var sale = await SoldToCenterAsync(fx, c.Issue.Id, 4, D(3, 6), "0000731", c.Shop);
        var store = await s.Db.CostCenters.AsNoTracking().SingleAsync(x => x.Id == c.Store);
        await c.Centers.SaveAsync(h.Admin, c.Store, new CostCenterInput("KHO", "Bộ phận kho", IsActive: false), store.RowVersion);

        await CostMarchAsync(fx, c.Warehouse);                                         // trước đây: "Trung tâm chi phí KHO đã ngừng dùng"
        Assert.Equal((600_000m, 400_000m, 0m), await CogsByCenterAsync(c));
        await SoldToCenterAsync(fx, c.Issue.Id, 6, D(3, 20), "0000732", c.Shop);    // chuyển 600.000 từ KHO (đã ngừng dùng)
        Assert.Equal((0m, 1_000_000m, 0m), await CogsByCenterAsync(c));

        var shop = await s.Db.CostCenters.AsNoTracking().SingleAsync(x => x.Id == c.Shop);
        await c.Centers.SaveAsync(h.Admin, c.Shop, new CostCenterInput("BAN", "Bộ phận bán hàng", IsActive: false), shop.RowVersion);
        // Tháng 3 đã tính giá bình quân nên phiếu nhập trả lại lập sang tháng 4.
        var ret = await fx.Inv.CreateReturnReceiptAsync(h.Preparer, sale.Id, 1, 1, D(4, 2));
        var credit = await fx.Inv.CreateAdjustmentAsync(h.Preparer, new AdjustmentInput(sale.Id, InvoicePurpose.Return, "1C26TBP", "0000733", D(4, 2), D(4, 2), "Khách trả 1 kg", [new AdjustmentLineInput(1, ret.Id, 1)]));
        await fx.Inv.PostAsync(h.Approver, credit.Id);
        Assert.Equal(900_000m, await CenterBalanceAsync(fx, "COGS", c.Shop));

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(4, 3), D(4, 3), "Chọn bộ phận đã ngừng dùng",
            [new StockLineInput(fx.Add, 1, CounterAccountId: fx.A("COGS"), CostCenterId: c.Shop)]))));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>L2: lệnh sản xuất giữ bộ phận Phân xưởng đã ngừng dùng: xuất nguyên vật liệu và ghi sổ vẫn được, dở dang mang bộ phận của lệnh.</summary>
    [Fact]
    public async Task L2_ProductionOrderWithAnInactiveCenter_StillIssuesAndPosts()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var centers = new CostCenterService(s.Db, s.Audit, h.Clock);
        var plant = (await centers.SaveAsync(h.Admin, null, new CostCenterInput("XUONG", "Phân xưởng"))).Id;
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Chi phí SX dở dang (thử)")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "SP", "Keo trộn", "kg", "INV")).Id;
        var obj = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-KEO", "Trộn keo", product, h.Acc["WIP"], 12_000));
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(fx.Add, 1)], null);
        await PostedReceiptAsync(fx, 100, 1_000_000, D(3, 1), fx.Add);
        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj.Id, fx.Wh, 30, D(3, 2), CostCenterId: plant));
        await orders.ReleaseAsync(h.Approver, order.Id);
        var row = await s.Db.CostCenters.AsNoTracking().SingleAsync(x => x.Id == plant);
        await centers.SaveAsync(h.Admin, plant, new CostCenterInput("XUONG", "Phân xưởng", IsActive: false), row.RowVersion);

        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 2));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        Assert.Equal(300_000m, await CenterBalanceAsync(fx, "WIP", plant));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
