using Hak.Application.Accounting;
using Hak.Application.Reconciliation;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Lỗi P2-1: bút toán ghi thẳng vào tài khoản lệch nhiều hơn mức xem nhanh thì phải báo còn nữa, và xem đủ mục thì thấy hết. Số tiền là số thử.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task Reconcile_StrayPostingsBeyondPreview_AreFlagged_AndItemShowsThemAll_WithoutChangingTheTotal()
    {
        using var fx = await SetupAsync();
        var count = ReconciliationCenterService.SuspectPreviewLimit + 1;
        var lines = Enumerable.Range(0, count).Select(_ => new VoucherLineInput(fx.A("INV"), Side.Debit, 1_000)).ToList();
        lines.Add(new(fx.A("EQUITY"), Side.Credit, 1_000m * count));
        await fx.H.PostedAsync(fx.S, new VoucherInput(VoucherTypes.General, D(3, 5), D(3, 5), "Ghi thẳng tồn kho nhiều dòng", lines));   // sổ cái cao hơn sổ kho, sổ kho không có dòng nào

        var run = Of(await ReconcileMarchAsync(fx), "INVENTORY");
        Assert.Contains("mở xem đủ mục này", run.Detail);
        var item = await fx.S.Reconciliation.ItemAsync(fx.H.Auditor, "INVENTORY", null, D(3, 1), D(3, 31));
        var stray = item.Lines.Where(l => l.Check == "Bút toán không qua phân hệ").ToList();
        Assert.Equal(count, stray.Count);
        Assert.DoesNotContain("Còn hơn", item.Detail);
        Assert.All(stray, l => Assert.Null(l.Difference));                                             // gợi ý, không cộng vào tổng lệch
        Assert.All(stray, l => Assert.Equal(ReconcileStatus.Warning, l.Status));                         // cần xem, không phải chênh lệch (quyết định 9)
        Assert.Equal((ReconcileStatus.Difference, 1), (item.Status, item.WrongCount));                  // chỉ đếm TK kho lệch, không đếm 201 gợi ý
        var gap = Assert.Single(item.Lines, l => l.Check == "Sổ kho và sổ cái");
        Assert.Equal(-1_000m * count, gap.Difference);
        Assert.Equal(1_000m * count, item.Amount);                                                      // tổng lệch chỉ là dòng sổ kho và sổ cái
        Assert.Equal(item.Lines.Select(l => l.Reference), (await fx.S.Reconciliation.ItemAsync(fx.H.Auditor, "INVENTORY", null, D(3, 1), D(3, 31))).Lines.Select(l => l.Reference));
    }
}
