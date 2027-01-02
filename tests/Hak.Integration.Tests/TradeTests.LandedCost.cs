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
    private static LandedCostService Landed(Fx fx) => new(fx.S.Db, fx.S.Engine, fx.S.Stock, fx.S.Audit, fx.H.Clock);

    /// <summary>Chi phí mua treo ở tài khoản FREIGHT (Nợ FREIGHT / Có 111 thử), trả về id dòng Nợ.</summary>
    private static async Task<(Guid Line, Voucher Voucher)> FreightAsync(Fx fx, decimal amount, DateOnly d)
    {
        if (!fx.H.Acc.ContainsKey("FREIGHT"))
        {
            fx.H.Acc["FREIGHT"] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "FREIGHT", "Chi phí mua hàng (thử)")).Id;
            await PostAsync([new(fx.A("CASH"), Side.Debit, 10_000), new(fx.A("SALESREV"), Side.Credit, 10_000)]);   // tiền để trả cước
        }
        var v = await PostAsync([new(fx.A("FREIGHT"), Side.Debit, amount), new(fx.A("CASH"), Side.Credit, amount)]);
        async Task<Voucher> PostAsync(IReadOnlyList<VoucherLineInput> lines)
        {
            var x = await fx.S.Engine.CreateDraftAsync(fx.H.Preparer, new VoucherInput(VoucherTypes.General, d, d, "Cước vận chuyển", lines));
            await fx.S.Engine.SubmitAsync(fx.H.Preparer, x.Id);
            await fx.S.Engine.ApproveAsync(fx.H.Approver, x.Id);
            await fx.S.Engine.PostAsync(fx.H.Approver, x.Id);
            return x;
        }
        return (await fx.S.Db.JournalLines.Where(l => l.CompanyId == fx.H.Preparer.CompanyId && l.AccountId == fx.A("FREIGHT") && l.Side == Side.Debit).Join(fx.S.Db.JournalEntries.Where(e => e.VoucherId == v.Id), l => l.JournalEntryId, e => e.Id, (l, _) => l.Id).SingleAsync(), v);
    }

    private static async Task<LandedCost> LandAsync(Fx fx, LandedCostInput input)
    {
        var draft = await Landed(fx).SaveDraftAsync(fx.H.Preparer, input);
        var p = await Landed(fx).PreviewAsync(fx.H.Approver, draft.Id);
        return await Landed(fx).PostAsync(fx.H.Approver, draft.Id, p.Fingerprint, draft.RowVersion);
    }

    /// <summary>Cước 300 cho hai lô 1.000 và 2.000 (cùng 10 kg): theo giá trị 100/200, theo số lượng 150/150. Phiếu xuất sau đó lấy giá đã gồm cước.</summary>
    [Theory]
    [InlineData(LandedCostBasis.Value, 1_100), InlineData(LandedCostBasis.Quantity, 1_150)]
    public async Task LandedCost_RaisesTheStockValue_ByValueOrQuantity(LandedCostBasis basis, int firstLot)
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-FIFO", CostingMethod.Fifo);
        var a = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        var b = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 2_000, D(3, 2));
        var (cost, _) = await FreightAsync(fx, 300, D(3, 3));

        Assert.Empty(await Landed(fx).SourceOptionsAsync(fx.H.Auditor, fx.A("FREIGHT"), D(3, 1), D(3, 31), asOf: D(3, 2)));
        Assert.Equal(300m, Assert.Single(await Landed(fx).SourceOptionsAsync(fx.H.Auditor, fx.A("FREIGHT"), D(3, 1), D(3, 31))).Remaining);
        Assert.Equal(2, (await Landed(fx).ReceiptOptionsAsync(fx.H.Auditor, D(3, 1), D(3, 31))).Count);
        var done = await LandAsync(fx, new(D(3, 4), basis, "Cước tháng 3", [new(cost, 300)], [new(a.Id, 1), new(b.Id, 1)]));

        Assert.Equal(300m, done.Targets.Sum(t => t.InventoryPart));
        Assert.Equal(3_300m, await fx.Bal("INV"));
        Assert.Equal(0m, await fx.Bal("FREIGHT"));
        Assert.Empty(await Landed(fx).SourceOptionsAsync(fx.H.Auditor, fx.A("FREIGHT"), D(3, 1), D(3, 31)));
        Assert.Equal((decimal)firstLot, await IssueValue(fx, await Move137Async(fx, StockDocumentType.Issue, k, 10, null, D(3, 5), "COGS")));
        await Reconciled137Async(fx);
    }

    /// <summary>Lô 10 kg đã xuất 4 bán, 2 dùng cho chi phí khác, còn 4: cước 100 chia 40 kho, 40 giá vốn, 20 chi phí. Cả ba cách tính giá có giá ngay hoặc sau.</summary>
    [Theory]
    [InlineData(CostingMethod.Fifo), InlineData(CostingMethod.MovingAverage)]
    public async Task LandedCost_IssuedPart_FollowsTheAccountsThatReceivedTheGoods(CostingMethod method)
    {
        using var fx = await SetupAsync();
        fx.H.Acc["USE"] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "USE", "Chi phí sử dụng (thử)")).Id;
        var k = await Warehouse137Async(fx, "K-1", method);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Issue, k, 4, null, D(3, 2), "COGS");
        var wrong = await Move137Async(fx, StockDocumentType.Issue, k, 3, null, D(3, 2), "COGS");
        await fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, wrong.Id, D(3, 2), "Xuất nhầm");
        await Move137Async(fx, StockDocumentType.Issue, k, 2, null, D(3, 3), "USE");
        var (cost, voucher) = await FreightAsync(fx, 100, D(3, 3));
        var done = await LandAsync(fx, new(D(3, 4), LandedCostBasis.Value, "Cước", [new(cost, 100)], [new(r.Id, 1)]));

        Assert.Equal((440m, 440m, 220m), (await fx.Bal("INV"), await fx.Bal("COGS"), await fx.Bal("USE")));
        await Reconciled137Async(fx);

        // Đã phân bổ thì không đảo được chứng từ chi phí, không đảo được phiếu nhập, không sửa hay xóa thẳng bảng.
        Assert.Contains(done.Number, (await Assert.ThrowsAsync<DomainException>(() => fx.S.Engine.ReverseAsync(fx.H.Approver, voucher.Id, D(3, 5), "Sai"))).Message);
        Assert.Contains(done.Number, (await Assert.ThrowsAsync<DomainException>(() => fx.S.Stock.ReverseDocumentAsync(fx.H.Approver, r.Id, D(3, 5), "Sai"))).Message);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => Landed(fx).CancelAsync(fx.H.Preparer, done.Id, "x", done.RowVersion)));
        await Assert.ThrowsAnyAsync<Exception>(() => fx.S.Db.Database.ExecuteSqlRawAsync("UPDATE landed_costs SET description = 'x'"));
        await Assert.ThrowsAnyAsync<Exception>(() => fx.S.Db.Database.ExecuteSqlRawAsync("UPDATE landed_cost_targets SET line_no = 9"));
        await Assert.ThrowsAnyAsync<Exception>(() => fx.S.Db.Database.ExecuteSqlRawAsync("DELETE FROM landed_cost_sources"));

        // Đảo: trả lại nguyên trạng, sau đó chứng từ chi phí đảo được.
        await Landed(fx).ReverseAsync(fx.H.Approver, done.Id, D(3, 5), "Phân bổ nhầm lô", done.RowVersion);
        Assert.Equal((400m, 400m, 200m, 100m), (await fx.Bal("INV"), await fx.Bal("COGS"), await fx.Bal("USE"), await fx.Bal("FREIGHT")));
        await fx.S.Engine.ReverseAsync(fx.H.Approver, voucher.Id, D(3, 6), "Sai");
        await Reconciled137Async(fx);
    }

    /// <summary>Hàng xuất tiếp sau khi phân bổ rồi mới đảo: phần cước đã theo hàng ra giá vốn được gỡ khỏi giá vốn, sổ kho khớp sổ cái.</summary>
    [Fact]
    public async Task LandedCost_ReversedAfterMoreIssues_KeepsStockAndLedgerTogether()
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-1", CostingMethod.Fifo);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        var (cost, _) = await FreightAsync(fx, 100, D(3, 1));
        var done = await LandAsync(fx, new(D(3, 2), LandedCostBasis.Value, "Cước", [new(cost, 100)], [new(r.Id, 1)]));
        await Move137Async(fx, StockDocumentType.Issue, k, 6, null, D(3, 3), "COGS");
        Assert.Equal(660m, await fx.Bal("COGS"));
        await Landed(fx).ReverseAsync(fx.H.Approver, done.Id, D(3, 4), "Phân bổ nhầm", done.RowVersion);
        Assert.Equal((400m, 600m, 100m), (await fx.Bal("INV"), await fx.Bal("COGS"), await fx.Bal("FREIGHT")));
        await Reconciled137Async(fx);
    }

    /// <summary>Kho bình quân tháng: phiếu xuất còn chờ giá nhận cước khi tính giá, không chia hai lần.</summary>
    [Fact]
    public async Task LandedCost_MonthlyAverage_GoesIntoTheMonthPrice()
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-MON", CostingMethod.MonthlyAverage);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 1));
        await Move137Async(fx, StockDocumentType.Issue, k, 6, null, D(3, 5), "COGS");
        var (cost, _) = await FreightAsync(fx, 100, D(3, 6));
        var done = await LandAsync(fx, new(D(3, 6), LandedCostBasis.Value, "Cước", [new(cost, 100)], [new(r.Id, 1)]));
        Assert.Equal(100m, Assert.Single(done.Targets).InventoryPart);
        var march = await fx.S.Db.AccountingPeriods.Where(p => p.CompanyId == fx.H.Admin.CompanyId && p.StartDate == D(3, 1)).Select(p => p.Id).SingleAsync();
        await fx.S.Stock.RunMonthlyCostingAsync(fx.H.Approver, k, march);
        Assert.Equal((440m, 660m), (await fx.Bal("INV"), await fx.Bal("COGS")));
        await Reconciled137Async(fx);
    }

    /// <summary>Hai nháp cùng lấy một khoản cước: nháp không giữ chỗ, nhưng bản ghi sổ sau phải bị chặn vì hết tiền; bản xem trước cũ cũng bị chặn khi kho đã đổi.</summary>
    [Fact]
    public async Task LandedCost_RefusesOverspending_StalePreview_AndSelfPosting()
    {
        using var fx = await SetupAsync();
        var k = await Warehouse137Async(fx, "K-1", CostingMethod.Fifo);
        var r = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 2));
        var (cost, _) = await FreightAsync(fx, 100, D(3, 2));
        var input = new LandedCostInput(D(3, 5), LandedCostBasis.Value, "Cước", [new(cost, 60)], [new(r.Id, 1)]);
        var one = await Landed(fx).SaveDraftAsync(fx.H.Preparer, input);
        var two = await Landed(fx).SaveDraftAsync(fx.H.Preparer, input);
        var seen = await Landed(fx).PreviewAsync(fx.H.Approver, one.Id);
        await Move137Async(fx, StockDocumentType.Issue, k, 5, null, D(3, 4), "COGS");
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => Landed(fx).PostAsync(fx.H.Approver, one.Id, seen.Fingerprint, one.RowVersion)));
        fx.S.Db.ChangeTracker.Clear();
        seen = await Landed(fx).PreviewAsync(fx.H.Approver, one.Id);
        Assert.Equal((30m, 30m), (seen.InventoryTotal, seen.IssuedTotal));
        await Landed(fx).PostAsync(fx.H.Approver, one.Id, seen.Fingerprint, one.RowVersion);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => Landed(fx).PreviewAsync(fx.H.Approver, two.Id)));

        // Sửa nháp hai còn 40 thì ghi được; người lập không tự ghi sổ.
        two = await Landed(fx).SaveDraftAsync(fx.H.Approver, input with { Sources = [new(cost, 40)] }, two.Id, two.RowVersion);
        seen = await Landed(fx).PreviewAsync(fx.H.Approver, two.Id);
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => Landed(fx).PostAsync(fx.H.Approver, two.Id, seen.Fingerprint, two.RowVersion)));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => Landed(fx).SaveDraftAsync(fx.H.Preparer, input, two.Id, two.RowVersion - 1)));

        // Trước ngày phiếu nhập, khác đơn vị khi chia theo số lượng, dòng tiền: đều bị từ chối.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => Landed(fx).SaveDraftAsync(fx.H.Preparer, input with { PostingDate = D(3, 1), Sources = [new(cost, 1)] })));
        var wood = await Move137Async(fx, StockDocumentType.Receipt, k, 10, 1_000, D(3, 2), item: fx.Dam);
        Assert.Contains("đơn vị tính", (await Assert.ThrowsAsync<DomainException>(() => Landed(fx).SaveDraftAsync(fx.H.Preparer, input with { Basis = LandedCostBasis.Quantity, Sources = [new(cost, 1)], Targets = [new(r.Id, 1), new(wood.Id, 1)] }))).Message);
        var cash = await fx.S.Db.JournalLines.Where(l => l.AccountId == fx.A("CASH") && l.CompanyId == fx.H.Admin.CompanyId).Select(l => l.Id).FirstAsync();
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => Landed(fx).SaveDraftAsync(fx.H.Preparer, input with { Sources = [new(cash, 1)] })));
        await Reconciled137Async(fx);
    }

    /// <summary>Chia theo giá trị dùng tiền hàng trên hóa đơn mua khi đã có hóa đơn; hóa đơn của phiếu đã nhận cước không đảo được.</summary>
    [Fact]
    public async Task LandedCost_WeighsByTheInvoicedValue_AndBlocksReversingThatInvoice()
    {
        using var fx = await SetupAsync();
        var a = await PostedReceiptAsync(fx, 10, 1_000, D(3, 1), fx.Add);
        var b = await PostedReceiptAsync(fx, 10, 1_000, D(3, 1), fx.Add);
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "0000801", new InvoiceLineInput(300, a.Id, 1, VatRate: 10)));
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, acknowledgePriceDifferences: true);
        var (cost, _) = await FreightAsync(fx, 400, D(3, 4));
        var done = await LandAsync(fx, new(D(3, 5), LandedCostBasis.Value, "Cước", [new(cost, 400)], [new(a.Id, 1), new(b.Id, 1)]));
        Assert.Equal([300m, 100m], done.Targets.OrderBy(t => t.LineNo).Select(t => t.Amount!.Value));
        Assert.Contains(done.Number, (await Assert.ThrowsAsync<DomainException>(() => fx.Inv.ReverseAsync(fx.H.Approver, inv.Id, D(3, 6), "Sai"))).Message);
        await Reconciled137Async(fx);
    }
}
