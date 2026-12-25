using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Sửa trực tiếp nháp hóa đơn thay thế, điều chỉnh và trả hàng: giữ liên kết với hóa đơn gốc, không giữ lượng nguồn hai lần.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task ReplacementDraft_IsEditedInPlace_AndTheSourceIsHeldOnce()
    {
        using var fx = await SetupAsync();
        var r = await ReceiptOfAsync(fx, D(3, 1), true, (10, 1_000_000));
        var a = await PostPartAsync(fx, "A", false, (r.Id, 1, 7, 100_000));
        InvoiceInput Replace(decimal qty, decimal price = 100_000) => new(InvoiceKind.Purchase, fx.H.Partner["NCC01"], "1C26TAA", "B", D(3, 4), D(3, 4), "Thay thế", [new InvoiceLineInput(price, r.Id, 1, qty, VatRate: 10)], ReplacesInvoiceId: a.Id);
        var b = await fx.Inv.CreateAsync(fx.H.Preparer, Replace(5));
        Assert.Equal($"{r.Number}/1:3", await RemainingAsync(fx));                                // gốc 7 và nháp 5 chỉ giữ 7
        // Màn sửa thấy cả phần hóa đơn gốc đang giữ.
        Assert.Equal(10m, (await fx.Inv.SourcesAsync(fx.H.Preparer, InvoiceKind.Purchase, D(12, 31), b.Id)).Single().RemainingQuantity);
        var e = await fx.Inv.UpdateDraftAsync(fx.H.Preparer, b.Id, b.RowVersion, Replace(9) with { ReplacesInvoiceId = null });
        Assert.Equal((b.Id, b.Number, a.Id, 9m), (e.Id, e.Number, e.ReplacesInvoiceId!.Value, e.Lines.Single().StockQuantity!.Value));
        Assert.Equal($"{r.Number}/1:1", await RemainingAsync(fx));
        Assert.Equal(ErrorCodes.OverInvoiced, await CodeOf(() => fx.Inv.UpdateDraftAsync(fx.H.Preparer, b.Id, e.RowVersion, Replace(11))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Inv.UpdateDraftAsync(fx.H.Preparer, b.Id, e.RowVersion, Replace(9) with { ReplacesInvoiceId = r.Id })));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Inv.UpdateDraftAsync(fx.H.Preparer, b.Id, e.RowVersion, Replace(9) with { PostingDate = D(3, 1), InvoiceDate = D(3, 1) })));
        fx.S.Db.ChangeTracker.Clear();
        await fx.Inv.PostAsync(fx.H.Approver, b.Id);
        Assert.Equal((-100_000m, -990_000m), (await fx.Bal("GRNI"), await fx.Bal("AP")));
        Assert.Equal(InvoiceStatus.Reversed, (await fx.S.Db.CommercialInvoices.AsNoTracking().SingleAsync(i => i.Id == a.Id)).Status);
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    [Fact]
    public async Task AdjustmentDraft_IsRecheckedWithoutCountingItself()
    {
        using var fx = await SetupAsync();
        var sale = await PostedSaleOfAdditiveAsync(fx);                                             // 10 × 100.000
        AdjustmentInput Cut(string no, decimal amount) => new(sale.Id, InvoicePurpose.Discount, "1C26T", no, D(3, 10), D(3, 10), "Giảm giá", [new AdjustmentLineInput(1, Amount: amount)]);
        await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, Cut("G1", 300_000));
        var g = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, Cut("G2", 600_000));
        var e = await fx.Inv.UpdateAdjustmentDraftAsync(fx.H.Preparer, g.Id, g.RowVersion, Cut("G3", 700_000) with { DiscountKind = DiscountKind.Trade });
        Assert.Equal((g.Id, g.Number, "G3", 700_000m, DiscountKind.Trade), (e.Id, e.Number, e.InvoiceNo, e.Lines.Single().Amount, e.DiscountKind));
        Assert.Equal(ErrorCodes.OverInvoiced, await CodeOf(() => fx.Inv.UpdateAdjustmentDraftAsync(fx.H.Preparer, g.Id, e.RowVersion, Cut("G3", 700_001))));
        Assert.Equal(ErrorCodes.DuplicateInvoice, await CodeOf(() => fx.Inv.UpdateAdjustmentDraftAsync(fx.H.Preparer, g.Id, e.RowVersion, Cut("G1", 1))));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => fx.Inv.UpdateAdjustmentDraftAsync(fx.H.Preparer, g.Id, g.RowVersion - 1, Cut("G3", 1))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Inv.UpdateAdjustmentDraftAsync(fx.H.Preparer, g.Id, e.RowVersion, Cut("G3", 1) with { Purpose = InvoicePurpose.Increase })));
        fx.S.Db.ChangeTracker.Clear();
        await fx.Inv.UpdateAdjustmentDraftAsync(fx.H.Approver, g.Id, e.RowVersion, Cut("G3", 500_000));
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => fx.Inv.PostAsync(fx.H.Approver, g.Id)));   // người sửa thành người lập
    }

    [Fact]
    public async Task ReturnDraft_ChangesTheReturnReceiptWithIt()
    {
        using var fx = await SetupAsync();
        var sale = await PostedSaleOfAdditiveAsync(fx);
        var receipt = await fx.Inv.CreateReturnReceiptAsync(fx.H.Preparer, sale.Id, 1, 4, D(3, 10));
        AdjustmentInput Back(decimal? qty) => new(sale.Id, InvoicePurpose.Return, "1C26T", "T1", D(3, 11), D(3, 11), "Trả hàng", [new AdjustmentLineInput(1, receipt.Id, 1, ReturnQuantity: qty)]);
        var t = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, Back(null));
        Assert.Equal(400_000m, t.Lines.Single().Amount);
        var e = await fx.Inv.UpdateAdjustmentDraftAsync(fx.H.Preparer, t.Id, t.RowVersion, Back(6));
        Assert.Equal((6m, 600_000m), (e.Lines.Single().StockQuantity!.Value, e.Lines.Single().Amount));
        fx.S.Db.ChangeTracker.Clear();
        var line = await fx.S.Db.StockDocumentLines.AsNoTracking().SingleAsync(l => l.DocumentId == receipt.Id);
        Assert.Equal((6m, 300_000m), (line.Quantity, line.Amount!.Value));                          // giá vốn gốc 50.000 / kg
        Assert.Equal(ErrorCodes.OverInvoiced, await CodeOf(() => fx.Inv.UpdateAdjustmentDraftAsync(fx.H.Preparer, t.Id, e.RowVersion, Back(11))));
        fx.S.Db.ChangeTracker.Clear();
        Assert.Equal(6m, (await fx.S.Db.StockDocumentLines.AsNoTracking().SingleAsync(l => l.DocumentId == receipt.Id)).Quantity);   // cả giao dịch hoàn lại
        await fx.Inv.PostAsync(fx.H.Approver, t.Id);
        Assert.Equal((600_000m, 200_000m), (await fx.Bal("SALESRET"), await fx.Bal("COGS")));        // giá vốn 500.000 − 300.000
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>10 kg phụ gia giá vốn 50.000 bán giá 100.000, chưa thuế.</summary>
    private static async Task<CommercialInvoice> PostedSaleOfAdditiveAsync(Fx fx)
    {
        await PostedReceiptAsync(fx, 100, 5_000_000, D(3, 1), fx.Add);
        var px = await PostedIssueAsync(fx, 10, D(3, 2), fx.Add);
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, new InvoiceInput(InvoiceKind.Sales, fx.H.Partner["KH01"], "1C26T", "S1", D(3, 3), D(3, 3), "Bán", [new InvoiceLineInput(100_000, px.Id, 1)], DueDate: D(4, 3)));
        return await fx.Inv.PostAsync(fx.H.Approver, inv.Id);
    }
}
