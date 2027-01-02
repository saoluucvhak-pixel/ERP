using Hak.Application.Accounting;
using Hak.Application.Inventory;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Màn chọn nguồn chi phí mua: điều kiện "còn tiền, chưa là nguyên giá" phải áp trước giới hạn số dòng. Mọi mã tài khoản, số tiền là số thử.</summary>
public partial class TradeTests
{
    /// <summary>Một chứng từ, <paramref name="count"/> dòng Nợ FREIGHT mỗi dòng <paramref name="each"/>; trả các dòng Nợ theo thứ tự dòng.</summary>
    private static async Task<List<Guid>> ManyFreightAsync(Fx fx, int count, decimal each, DateOnly d)
    {
        var lines = Enumerable.Range(0, count).Select(_ => new VoucherLineInput(fx.A("FREIGHT"), Side.Debit, each)).ToList();
        lines.Add(new(fx.A("CASH"), Side.Credit, each * count));
        var v = await fx.S.Engine.CreateDraftAsync(fx.H.Preparer, new VoucherInput(VoucherTypes.General, d, d, "Cước nhiều chuyến", lines));
        await fx.S.Engine.SubmitAsync(fx.H.Preparer, v.Id);
        await fx.S.Engine.ApproveAsync(fx.H.Approver, v.Id);
        await fx.S.Engine.PostAsync(fx.H.Approver, v.Id);
        return await (from l in fx.S.Db.JournalLines join e in fx.S.Db.JournalEntries on l.JournalEntryId equals e.Id
                      where e.VoucherId == v.Id && l.Side == Side.Debit orderby l.LineNo select l.Id).ToListAsync();
    }

    /// <summary>Lỗi P1-2: 500 dòng chi phí mới nhất đã phân bổ hết, dòng cũ hơn còn 300 vẫn phải hiện với đúng số còn lại.</summary>
    [Fact]
    public async Task LandedCost_SourceOptions_FindOlderOpenLine_WhenNewestLimitAreAllocated()
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-FIFO", CostingMethod.Fifo);
        var a = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        var (old, _) = await FreightAsync(fx, 300, D(3, 2));
        var recent = await ManyFreightAsync(fx, LandedCostService.OptionLimit, 10, D(3, 10));
        await LandAsync(fx, new(D(3, 11), LandedCostBasis.Value, "Cước nhiều chuyến", recent.Select(l => new LandedCostSourceInput(l, 10)).ToList(), [new(a.Id, 1)]));

        var found = Assert.Single(await Landed(fx).SourceOptionsAsync(fx.H.Auditor, fx.A("FREIGHT"), D(3, 1), D(3, 31)));
        Assert.Equal((old, 300m, 0m, 300m), (found.JournalLineId, found.Amount, found.Allocated, found.Remaining));
        await Reconciled137Async(fx);
    }

    /// <summary>Mốc N−1, N, N+1 dòng còn chọn được: đủ số, không trùng, cùng thứ tự ở mọi lần gọi; phân bổ một phần thì còn đúng phần dư.</summary>
    [Theory, InlineData(-1), InlineData(0), InlineData(1)]
    public async Task LandedCost_SourceOptions_AtTheLimit_AreStable_AndKeepPartialRemainders(int delta)
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-FIFO", CostingMethod.Fifo);
        var a = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await FreightAsync(fx, 1, D(3, 2));                                                            // tạo tài khoản FREIGHT và tiền trả cước
        var count = LandedCostService.OptionLimit + delta;
        var lines = await ManyFreightAsync(fx, count, 10, D(3, 10));
        await LandAsync(fx, new(D(3, 11), LandedCostBasis.Value, "Phân bổ một phần", [new(lines[0], 4)], [new(a.Id, 1)]));

        var first = await Landed(fx).SourceOptionsAsync(fx.H.Auditor, fx.A("FREIGHT"), D(3, 1), D(3, 31));
        var rest = await Landed(fx).SourceOptionsAsync(fx.H.Auditor, fx.A("FREIGHT"), D(3, 1), D(3, 31), first.Count);
        Assert.Equal(count + 1, first.Concat(rest).Select(r => r.JournalLineId).Distinct().Count());
        var again = await Landed(fx).SourceOptionsAsync(fx.H.Auditor, fx.A("FREIGHT"), D(3, 1), D(3, 31));
        Assert.Equal(Math.Min(count + 1, LandedCostService.OptionLimit), first.Count);                // + dòng cước 1 đồng ngày 2/3
        Assert.Equal(first.Select(o => o.JournalLineId), again.Select(o => o.JournalLineId));
        Assert.Equal(first.Count, first.Select(o => o.JournalLineId).Distinct().Count());
        Assert.All(first, o => Assert.True(o.Remaining > 0));
        if (first.FirstOrDefault(o => o.JournalLineId == lines[0]) is { } partial) Assert.Equal((4m, 6m), (partial.Allocated, partial.Remaining));
    }
}
