using Hak.Application.Inventory;
using Hak.Application.Management;
using Hak.Application.Production;
using Hak.Application.Trade;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Anh duyệt 30/12/2026 (quy tắc 1): xuất kho gắn bộ phận theo dòng, lệnh sản xuất hoặc kho; giá vốn hàng bán theo bộ phận của dòng hóa đơn bán.
/// Bút toán chỉ gắn bộ phận ở bên chi phí, giá vốn, dở dang; bên tồn kho không gắn.
/// </summary>
public partial class TradeTests
{
    private static async Task<decimal> CenterBalanceAsync(Fx fx, string account, Guid? center)
    {
        var rows = await fx.S.Db.JournalLines.AsNoTracking().Where(l => l.AccountId == fx.A(account) && l.CostCenterId == center).Select(l => new { l.Side, l.Amount }).ToListAsync();
        return rows.Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount);
    }

    [Fact]
    public async Task StockIssue_TakesTheWarehouseCenter_AndTheSalesInvoiceMovesCogsToItsLineCenter()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var centers = new CostCenterService(s.Db, s.Audit, h.Clock);
        var store = (await centers.SaveAsync(h.Admin, null, new CostCenterInput("KHO", "Bộ phận kho"))).Id;
        var shop = (await centers.SaveAsync(h.Admin, null, new CostCenterInput("BAN", "Bộ phận bán hàng"))).Id;
        await s.Stock.SetWarehouseCostCenterAsync(h.Admin, fx.Wh, store);

        await PostedReceiptAsync(fx, 10, 1_000_000, D(3, 1), fx.Add);
        var issue = await PostedIssueAsync(fx, 4, D(3, 5), fx.Add);
        Assert.Equal((400_000m, 0m), (await CenterBalanceAsync(fx, "COGS", store), await CenterBalanceAsync(fx, "COGS", null)));
        Assert.Equal(store, (await s.Db.StockMovements.AsNoTracking().SingleAsync(m => m.DocumentId == issue.Id)).CostCenterId);
        Assert.DoesNotContain(await s.Db.JournalLines.AsNoTracking().Where(l => l.AccountId == fx.A("INV")).ToListAsync(), l => l.CostCenterId is not null);

        var sale = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26TXK", "0000501", D(3, 6), D(3, 6), "Bán phụ gia",
            [new InvoiceLineInput(150_000, issue.Id, 1, CostCenterId: shop)], DueDate: D(4, 6)));
        await fx.Inv.PostAsync(h.Approver, sale.Id);
        Assert.Equal((0m, 400_000m), (await CenterBalanceAsync(fx, "COGS", store), await CenterBalanceAsync(fx, "COGS", shop)));
        Assert.Equal(400_000m, await fx.Bal("COGS"));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task ProductionOrderIssue_CarriesTheOrdersCenter_AndALineCenterWinsOverTheWarehouse()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var centers = new CostCenterService(s.Db, s.Audit, h.Clock);
        var store = (await centers.SaveAsync(h.Admin, null, new CostCenterInput("KHO", "Bộ phận kho"))).Id;
        var plant = (await centers.SaveAsync(h.Admin, null, new CostCenterInput("XUONG", "Phân xưởng"))).Id;
        var office = (await centers.SaveAsync(h.Admin, null, new CostCenterInput("VP", "Văn phòng"))).Id;
        await s.Stock.SetWarehouseCostCenterAsync(h.Admin, fx.Wh, store);
        h.Acc["WIP"] = (await s.Setup.CreateAccountAsync(h.Admin, "WIP", "Chi phí SX dở dang (thử)")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "SP", "Keo trộn", "kg", "INV")).Id;
        var obj = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX-KEO", "Trộn keo", product, h.Acc["WIP"], 12_000));
        var orders = new ProductionOrderService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        await orders.SaveBomAsync(h.Preparer, product, [new(fx.Add, 1)], null);
        await PostedReceiptAsync(fx, 100, 1_000_000, D(3, 1), fx.Add);

        var order = await orders.CreateAsync(h.Preparer, new ProductionOrderInput(product, obj.Id, fx.Wh, 30, D(3, 2), CostCenterId: plant));
        await orders.ReleaseAsync(h.Approver, order.Id);
        var issue = await orders.CreateIssueAsync(h.Preparer, order.Id, null, D(3, 2));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        Assert.Equal(300_000m, await CenterBalanceAsync(fx, "WIP", plant));

        var own = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, 3), D(3, 3), "Xuất dùng văn phòng",
            [new StockLineInput(fx.Add, 5, CounterAccountId: fx.A("COGS"), CostCenterId: office)]));
        await s.Stock.PostDocumentAsync(h.Approver, own.Id);
        Assert.Equal((50_000m, 0m), (await CenterBalanceAsync(fx, "COGS", office), await CenterBalanceAsync(fx, "COGS", store)));

        await Assert.ThrowsAsync<Hak.Domain.Common.DomainException>(() => s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, 3), D(3, 3), "Bộ phận lạ",
            [new StockLineInput(fx.Add, 1, CounterAccountId: fx.A("COGS"), CostCenterId: Guid.NewGuid())])));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
