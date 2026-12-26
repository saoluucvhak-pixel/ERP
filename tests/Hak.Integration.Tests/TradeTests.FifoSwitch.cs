using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Đổi kho đang dùng sang FIFO: lớp hàng dựng lại từ lịch sử phải bằng giá trị trên sổ kho và sổ cái, nếu không lần xuất đầu tiên đã làm lệch tồn kho.</summary>
public partial class TradeTests
{
    private static DateOnly Next(int m, int d) => new(2027, m, d);

    private static Task NextYearAsync(Fx fx) => fx.S.Setup.CreateFiscalYearAsync(fx.H.Admin, "2027", Next(1, 1), Next(12, 31));

    /// <summary>Nhập 10 giá 100, 10 giá 200, xuất 10 theo bình quân 150: sổ còn 1.500 nhưng lớp FIFO dựng lại còn 2.000.</summary>
    private static async Task<Guid> MixedAverageStockAsync(Fx fx, CostingMethod method = CostingMethod.MovingAverage)
    {
        var k = await Warehouse137Async(fx, "K-DOI", method);
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 2_000, D(3, 2));
        await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 3), "COGS");
        return k;
    }

    [Fact]
    public async Task SwitchingToFifo_IsRefused_WhenTheRebuiltLayersDifferFromTheBooks()
    {
        using var fx = await SetupAsync();
        await NextYearAsync(fx);
        var k = await MixedAverageStockAsync(fx);
        var e = await Assert.ThrowsAsync<DomainException>(() => fx.S.Stock.SetCostingPolicyAsync(fx.H.Admin, k, CostingMethod.Fifo, Next(1, 1), "QĐ đổi sang FIFO"));
        Assert.Equal(ErrorCodes.ValidationFailed, e.Code);
        Assert.Contains("lớp FIFO 2.000", e.Message);
        Assert.Contains("sổ kho 1.500", e.Message);
        Assert.Equal(CostingMethod.MovingAverage, await fx.S.Stock.MethodForAsync(fx.H.CompanyId, k, Next(1, 1)));

        // Đường không cần đổi phương pháp hồi tố: chuyển hàng sang kho mới dùng FIFO, giá trị sổ đi theo hàng thành một lớp.
        var fresh = await Warehouse137Async(fx, "K-FIFO-MOI", CostingMethod.Fifo);
        await Move137Async(fx, StockDocumentType.Transfer, k, 10, null, D(12, 31), to: fresh);
        await Move137Async(fx, StockDocumentType.Issue, fresh, 10, null, Next(1, 5), "COGS");
        Assert.Equal(0m, (await fx.S.Stock.SummaryAsync(fx.H.Auditor, Next(1, 1), Next(1, 31))).Where(r => r.WarehouseId == fresh || r.WarehouseId == k).Sum(r => Math.Abs(r.ClosingValue) + Math.Abs(r.ClosingQty)));
        await Reconciled137Async(fx);
    }

    /// <summary>Hết hàng, hoặc lớp dựng lại đúng bằng sổ (chưa xuất lần nào), thì đổi được và xuất đúng giá từng lớp.</summary>
    [Fact]
    public async Task SwitchingToFifo_IsAllowed_WhenLayersMatch_AndIssuesTheOldestLayer()
    {
        using var fx = await SetupAsync();
        await NextYearAsync(fx);
        var k = await Warehouse137Async(fx, "K-DOI", CostingMethod.MovingAverage);
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 2_000, D(3, 2));
        await fx.S.Stock.SetCostingPolicyAsync(fx.H.Admin, k, CostingMethod.Fifo, Next(1, 1), "QĐ đổi sang FIFO");
        Assert.Equal(1_000m, await IssueValue(fx, await Move137Async(fx, StockDocumentType.Issue, k, 10, null, Next(1, 5), "COGS")));
        Assert.Equal(2_000m, await IssueValue(fx, await Move137Async(fx, StockDocumentType.Issue, k, 10, null, Next(1, 6), "COGS")));
        await Reconciled137Async(fx);
    }

    /// <summary>Đặt chính sách từ trước rồi mới phát sinh xuất bình quân trong năm cũ: chốt chặn nằm ở lần xuất FIFO đầu tiên.</summary>
    [Fact]
    public async Task IssuingAfterTheSwitch_IsRefused_WhenTheOldYearMovedOn()
    {
        using var fx = await SetupAsync();
        await NextYearAsync(fx);
        var k = await Warehouse137Async(fx, "K-DOI", CostingMethod.MovingAverage);
        await fx.S.Stock.SetCostingPolicyAsync(fx.H.Admin, k, CostingMethod.Fifo, Next(1, 1), "QĐ đổi sang FIFO");
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 2_000, D(3, 2));
        await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 3), "COGS");
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => Move137Async(fx, StockDocumentType.Issue, k, 10, null, Next(1, 5), "COGS")));
        await Reconciled137Async(fx);
    }

    [Fact]
    public async Task SwitchingToFifo_IsRefused_WhileIssuesAreUnpriced_OrTheLedgerDiffers()
    {
        using var fx = await SetupAsync();
        await NextYearAsync(fx);
        var k = await MixedAverageStockAsync(fx, CostingMethod.MonthlyAverage);
        Assert.Equal(ErrorCodes.CostingPending, await CodeOf(() => fx.S.Stock.SetCostingPolicyAsync(fx.H.Admin, k, CostingMethod.Fifo, Next(1, 1), "QĐ đổi sang FIFO")));

        // Bút toán tay làm sổ cái tồn kho khác sổ kho: lớp FIFO có khớp sổ kho cũng chưa được đổi.
        var clean = await Warehouse137Async(fx, "K-SACH", CostingMethod.MovingAverage);
        await Move137Async(fx, StockDocumentType.Receipt, clean, 10, 1_000, D(3, 4));
        await fx.H.PostedAsync(fx.S, new(Hak.Domain.Vouchers.VoucherTypes.General, D(3, 5), D(3, 5), "Ghi tay vào tồn kho",
            [new(fx.A("INV"), Hak.Domain.Vouchers.Side.Debit, 7), new(fx.A("COGS"), Hak.Domain.Vouchers.Side.Credit, 7)]));
        var e = await Assert.ThrowsAsync<DomainException>(() => fx.S.Stock.SetCostingPolicyAsync(fx.H.Admin, clean, CostingMethod.Fifo, Next(1, 1), "QĐ đổi sang FIFO"));
        Assert.Contains("sổ cái", e.Message);
    }

    /// <summary>Hóa đơn đến muộn chỉnh giá phiếu nhập lúc kho còn bình quân; theo FIFO thì lô đó đã hết. Kho đã xuất hết hàng thì vẫn đổi và xuất tiếp được, kể cả khi đặt chính sách từ trước.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task SwitchingToFifo_Works_WhenALateInvoiceRepricedAveragedStock_AndTheWarehouseIsEmpty(bool policyFirst)
    {
        using var fx = await SetupAsync();
        await NextYearAsync(fx);
        var k = await Warehouse137Async(fx, "K-DOI", CostingMethod.MovingAverage);
        if (policyFirst) await fx.S.Stock.SetCostingPolicyAsync(fx.H.Admin, k, CostingMethod.Fifo, Next(1, 1), "QĐ đổi sang FIFO");
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 2_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 2), "COGS");
        await InvoiceAsync(fx, "MUON", r.Id, 200);
        await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 25), "COGS");
        Assert.Equal(0m, await StockValueAsync(fx, k));
        if (!policyFirst) await fx.S.Stock.SetCostingPolicyAsync(fx.H.Admin, k, CostingMethod.Fifo, Next(1, 1), "QĐ đổi sang FIFO");
        await Move137Async(fx, StockDocumentType.Receipt, k, 5, 500, Next(1, 5));
        Assert.Equal(500m, await IssueValue(fx, await Move137Async(fx, StockDocumentType.Issue, k, 5, null, Next(1, 6), "COGS")));
    }

    /// <summary>Cùng tình huống nhưng còn hàng và sổ kho 2.500 khác lớp FIFO 2.000: từ chối, nêu số lệch và cách xử lý.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task SwitchingToFifo_ExplainsTheDifference_WhenRepricedAveragedStockIsLeft(bool policyFirst)
    {
        using var fx = await SetupAsync();
        await NextYearAsync(fx);
        var k = await Warehouse137Async(fx, "K-DOI", CostingMethod.MovingAverage);
        if (policyFirst) await fx.S.Stock.SetCostingPolicyAsync(fx.H.Admin, k, CostingMethod.Fifo, Next(1, 1), "QĐ đổi sang FIFO");
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Receipt, k, 10, 2_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 2), "COGS");
        await InvoiceAsync(fx, "MUON", r.Id, 300);
        var e = await Assert.ThrowsAsync<DomainException>(() => policyFirst
            ? Move137Async(fx, StockDocumentType.Issue, k, 1, null, Next(1, 5), "COGS")
            : fx.S.Stock.SetCostingPolicyAsync(fx.H.Admin, k, CostingMethod.Fifo, Next(1, 1), "QĐ đổi sang FIFO"));
        Assert.Contains("Lập kho mới", e.Message);
        await Reconciled137Async(fx);
    }
}
