using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Nhắc hóa đơn, phiếu kho nghi nhập trùng: chỉ hỏi, không chặn, không ghi gì.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task InvoiceSuspects_SamePartnerTotalAndNearbyDate_IsOnlyAReminder()
    {
        using var fx = await SetupAsync();
        InvoiceInput Bill(string no, DateOnly date, decimal price = 1_000_000, string partner = "NCC01")
            => new(InvoiceKind.Purchase, fx.H.Partner[partner], "1C26T", no, date, date, "Thuê xe", [new InvoiceLineInput(price, Quantity: 1, AccountId: fx.A("EXP"), VatRate: 10)]);
        Task<IReadOnlyList<Hak.Application.Accounting.DocumentSuspect>> Find(InvoiceInput i, Guid? except = null) => fx.Inv.SuspectsAsync(fx.H.Preparer, i, except);

        var first = await fx.Inv.CreateAsync(fx.H.Preparer, Bill("S1", D(3, 10)));
        var hit = Assert.Single(await Find(Bill("S2", D(3, 13))));
        Assert.Equal((first.Id, 1_100_000m, "Draft"), (hit.Id, hit.Amount!.Value, hit.Status));
        Assert.Empty(await Find(Bill("S2", D(3, 14))));
        Assert.Empty(await Find(Bill("S2", D(3, 10), 1_000_001)));
        Assert.Empty(await Find(Bill("S2", D(3, 10), partner: "KH02")));
        Assert.Empty(await Find(Bill("S1", D(3, 10)), first.Id));                       // đang sửa chính hóa đơn đó
        Assert.Equal(1, await fx.S.Db.CommercialInvoices.CountAsync());                 // hỏi thì không ghi gì

        var second = await fx.Inv.CreateAsync(fx.H.Preparer, Bill("S2", D(3, 10)));     // vẫn lưu được
        Assert.Equal(2, (await Find(Bill("S3", D(3, 10)))).Count);
        await fx.Inv.PostAsync(fx.H.Approver, second.Id);
        await fx.Inv.ReverseAsync(fx.H.Approver, second.Id, D(3, 11), "Nhập trùng");
        Assert.Equal(first.Id, Assert.Single(await Find(Bill("S3", D(3, 10)))).Id);     // hóa đơn đã đảo không tính
    }

    [Fact]
    public async Task StockSuspects_CompareValueForReceipts_AndQuantitiesForIssues()
    {
        using var fx = await SetupAsync();
        StockDocumentInput Move(StockDocumentType type, decimal qty, decimal? amount, DateOnly date, Guid? wh = null, string? partner = null)
            => new(type, wh ?? fx.Wh, date, date, "Phiếu thử", [new StockLineInput(fx.Add, qty, amount, fx.A(type == StockDocumentType.Receipt ? "GRNI" : "COGS"))], PartnerId: fx.H.Partner[partner ?? "NCC01"]);
        Task<IReadOnlyList<Hak.Application.Accounting.DocumentSuspect>> Find(StockDocumentInput i, Guid? except = null) => fx.S.Stock.SuspectsAsync(fx.H.Preparer, i, except);

        var receipt = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, Move(StockDocumentType.Receipt, 10, 500_000, D(3, 2)));
        Assert.Equal((receipt.Id, 500_000m), Assert.Single(await Find(Move(StockDocumentType.Receipt, 10, 500_000, D(3, 5)))) is var r ? (r.Id, r.Amount!.Value) : default);
        Assert.Empty(await Find(Move(StockDocumentType.Receipt, 10, 500_000, D(3, 6))));
        Assert.Empty(await Find(Move(StockDocumentType.Receipt, 10, 500_001, D(3, 2))));
        Assert.Empty(await Find(Move(StockDocumentType.Receipt, 10, 500_000, D(3, 2), partner: "KH02")));
        Assert.Empty(await Find(Move(StockDocumentType.Receipt, 10, 500_000, D(3, 2), await Warehouse137Async(fx, "K-KHAC", CostingMethod.MovingAverage))));
        Assert.Empty(await Find(Move(StockDocumentType.Receipt, 10, 500_000, D(3, 2)), receipt.Id));

        var issue = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, Move(StockDocumentType.Issue, 4, null, D(3, 3)));
        var same = Assert.Single(await Find(Move(StockDocumentType.Issue, 4, null, D(3, 3))));
        Assert.Equal((issue.Id, (decimal?)null), (same.Id, same.Amount));
        Assert.Empty(await Find(Move(StockDocumentType.Issue, 5, null, D(3, 3))));
        await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, Move(StockDocumentType.Issue, 4, null, D(3, 3)));   // vẫn lập được
        Assert.Equal(2, (await Find(Move(StockDocumentType.Issue, 4, null, D(3, 3)))).Count);
    }
}
