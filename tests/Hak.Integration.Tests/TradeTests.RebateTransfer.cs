using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>CKTM mua bổ sung hoặc thu hồi khi vật tư đã chuyển sang kho khác rồi mới xuất vào lệnh sản xuất.</summary>
public partial class TradeTests
{
    /// <summary>Hóa đơn mua 100 kg đã quyết toán CKTM 2%, sau đó giảm giá nên có chênh lệch cần bổ sung.</summary>
    private static async Task<(DiscountAgreementService Service, Guid Agreement)> AmendableRebateAsync(Fx fx)
    {
        var original = await PostedPurchaseOfAdditiveAsync(fx);
        var service = await RebateService27Async(fx, true);
        var a = await service.CreateAsync(fx.H.Approver, new(InvoiceKind.Purchase, fx.H.Partner["NCC01"], "CK-KHO", "CKTM và chuyển kho", D(3, 1), D(3, 31), [new(0, 2)]));
        var root = await service.SettleAsync(fx.H.Preparer, a.Id, a.RowVersion, "T28", "ROOT", D(4, 1), D(4, 1));
        await PostRun28Async(fx, root.Id);
        var allowance = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, new(original.Id, InvoicePurpose.Discount, "T28", "ALLOW", D(4, 1), D(4, 1), "Giảm giá hàng mua", [new(1, Amount: 500_000)]));
        await fx.Inv.PostAsync(fx.H.Approver, allowance.Id);
        return (service, a.Id);
    }

    /// <summary>Phiếu xuất vật tư của một lệnh sản xuất ở kho <paramref name="wh"/>.</summary>
    private static async Task<StockDocument> IssueToOrderAsync(Fx fx, Guid wh, decimal qty, DateOnly date)
    {
        var issue = await Move137Async(fx, StockDocumentType.Issue, wh, qty, null, date, "COGS");
        var cost = new CostObject { Id = Ids.New(), CompanyId = fx.H.CompanyId, Code = "DT-KHO", Name = "Đối tượng giá thành", ItemId = fx.Dam, WipAccountId = fx.A("INV"), CreatedAt = fx.H.Clock.UtcNow, CreatedBy = fx.H.AdminId };
        var order = new ProductionOrder { Id = Ids.New(), CompanyId = fx.H.CompanyId, Number = "LSX-KHO", ItemId = fx.Dam, CostObjectId = cost.Id, WarehouseId = wh, PlannedQuantity = 10, PlannedStart = D(3, 2), Status = ProductionOrderStatus.InProgress, CreatedAt = fx.H.Clock.UtcNow, CreatedBy = fx.H.AdminId };
        fx.S.Db.CostObjects.Add(cost);
        fx.S.Db.ProductionOrders.Add(order);
        fx.S.Db.ProductionOrderIssues.Add(new() { Id = Ids.New(), CompanyId = fx.H.CompanyId, OrderId = order.Id, StockDocumentId = issue.Id });
        await fx.S.Db.SaveChangesAsync();
        return issue;
    }

    /// <summary>Hàng đi qua một hoặc hai kho rồi mới vào lệnh sản xuất vẫn là hàng của hóa đơn được chiết khấu, kể cả khi phiếu xuất còn chờ tính giá tháng.</summary>
    [Theory]
    [InlineData(CostingMethod.MovingAverage, false)]
    [InlineData(CostingMethod.Fifo, true)]
    [InlineData(CostingMethod.MonthlyAverage, false)]
    public async Task RebateAmendment_IsRefused_WhenTheGoodsWentToProductionFromAnotherWarehouse(CostingMethod method, bool twoHops)
    {
        using var fx = await SetupAsync();
        var (service, agreement) = await AmendableRebateAsync(fx);
        var last = await Warehouse137Async(fx, "K-XUONG", method);
        if (twoHops)
        {
            var middle = await Warehouse137Async(fx, "K-TRUNG", CostingMethod.MovingAverage);
            await Move137Async(fx, StockDocumentType.Transfer, fx.Wh, 60, null, D(4, 2), to: middle);
            await Move137Async(fx, StockDocumentType.Transfer, middle, 60, null, D(4, 2), to: last);
        }
        else await Move137Async(fx, StockDocumentType.Transfer, fx.Wh, 60, null, D(4, 2), to: last);
        Assert.NotEqual(0m, (await service.AmendmentPreviewAsync(fx.H.Auditor, agreement)).Difference);   // hàng còn nằm kho thì chưa vướng gì
        await IssueToOrderAsync(fx, last, 20, D(4, 3));

        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => service.AmendmentPreviewAsync(fx.H.Auditor, agreement)));
        Assert.Single(await service.HistoryAsync(fx.H.Auditor, agreement));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Lệnh sản xuất dùng cùng mặt hàng nhưng của phiếu nhập khác, ở kho khác: không liên quan, không chặn nhầm.</summary>
    [Fact]
    public async Task RebateAmendment_IsAllowed_WhenProductionUsedOtherGoodsOfTheSameItem()
    {
        using var fx = await SetupAsync();
        var (service, agreement) = await AmendableRebateAsync(fx);
        var other = await Warehouse137Async(fx, "K-RIENG", CostingMethod.Fifo);
        await Move137Async(fx, StockDocumentType.Receipt, other, 50, 2_500_000, D(4, 1));
        await Move137Async(fx, StockDocumentType.Transfer, fx.Wh, 60, null, D(4, 2), to: other);
        await IssueToOrderAsync(fx, other, 50, D(4, 2));   // FIFO: đúng 50 kg nhập riêng, hàng chuyển sang còn nguyên

        var child = await Amend28Async(fx, service, await service.AmendmentPreviewAsync(fx.H.Auditor, agreement));
        await PostRun28Async(fx, child.Id);
        await Reconciled137Async(fx);
    }

    /// <summary>Lúc lập còn được, đến lúc ghi sổ hàng đã vào sản xuất ở kho khác: việc ghi sổ phải kiểm lại.</summary>
    [Fact]
    public async Task RebateAmendment_IsCheckedAgainWhenPosting()
    {
        using var fx = await SetupAsync();
        var (service, agreement) = await AmendableRebateAsync(fx);
        var child = await Amend28Async(fx, service, await service.AmendmentPreviewAsync(fx.H.Auditor, agreement));
        var last = await Warehouse137Async(fx, "K-XUONG", CostingMethod.MovingAverage);
        await Move137Async(fx, StockDocumentType.Transfer, fx.Wh, 60, null, D(4, 2), to: last);
        var issue = await IssueToOrderAsync(fx, last, 20, D(4, 2));
        var entries = await fx.S.Db.JournalEntries.CountAsync();

        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => PostRun28Async(fx, child.Id)));
        Assert.Equal(entries, await fx.S.Db.JournalEntries.CountAsync());

        // Trả phiếu xuất của lệnh thì hàng lại nằm kho, ghi sổ được.
        await fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, issue.Id, D(4, 2), "Xuất nhầm lệnh");
        await PostRun28Async(fx, child.Id);
        await Reconciled137Async(fx);
    }
}
