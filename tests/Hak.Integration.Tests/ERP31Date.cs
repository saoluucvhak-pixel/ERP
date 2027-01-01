using Hak.Application.Accounting;
using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Phân bổ chi phí mua (cước, bốc xếp) vào phiếu nhập: phần còn tồn vào giá trị kho, phần đã xuất theo tài khoản đã nhận hàng.</summary>
public partial class TradeTests
{
    [Theory]
    [InlineData(3, false)]
    [InlineData(10, false)]
    [InlineData(3, true)]
    public async Task ERP31_FreightUsesPostingCutoff(int day, bool reverse)
    {
        using var fx = await SetupAsync();
        var a = await PostedReceiptAsync(fx, 10, 1_000, D(3, 1), fx.Add);
        var b = await PostedReceiptAsync(fx, 10, 1_000, D(3, 1), fx.Add);
        var (cost, _) = await FreightAsync(fx, 400, D(3, 4));
        var draft = await Landed(fx).SaveDraftAsync(fx.H.Preparer, new(D(3, 5), LandedCostBasis.Value, "Cước", [new(cost, 400)], [new(a.Id, 1), new(b.Id, 1)]));
        _ = await Landed(fx).PreviewAsync(fx.H.Approver, draft.Id);
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "0000801", new InvoiceLineInput(300, a.Id, 1, VatRate: 10)) with { InvoiceDate = D(3, day), PostingDate = D(3, day) });
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, acknowledgePriceDifferences: true);
        if (reverse) await fx.Inv.ReverseAsync(fx.H.Approver, inv.Id, D(3, 8), "Sai giá");
        var post = await Landed(fx).PreviewAsync(fx.H.Approver, draft.Id);
        var done = await Landed(fx).PostAsync(fx.H.Approver, draft.Id, post.Fingerprint, draft.RowVersion);
        Assert.Equal(day == 3 ? new decimal[] { 300, 100 } : new decimal[] { 200, 200 }, done.Targets.OrderBy(t => t.LineNo).Select(t => t.Amount!.Value));
    }
}
