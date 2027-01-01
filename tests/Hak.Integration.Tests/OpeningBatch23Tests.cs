using Hak.Application.Reconciliation;
using Hak.Application.Security;
using Hak.Application.Setup;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Rà soát đợt 23 (P0): nhập lặp số dư đầu kỳ và thiếu toàn bộ phiếu nhập tồn đầu kỳ từng được báo "9 mục khớp". Các ca dựng lại từ Audit23.cs, More23.cs của bộ thử,
/// đổi dòng in kết quả thành assert nghiệp vụ. Số liệu giả, dữ liệu SQLite tạm.
/// </summary>
public class OpeningBatch23Tests
{
    private static readonly DateOnly Jan1 = new(2026, 1, 1);
    private static OpeningImportRow[] Cash(string amount = "10000000") => [new(2, "CASH", Debit: amount), new(3, "EQUITY", Credit: amount)];
    private static OpeningImportRow[] Open50() => [new(2, "OPEN", Debit: "50000000"), new(3, "EQUITY", Credit: "50000000")];

    private static async Task<decimal> BalanceAsync(Scope s, Guid account)
    {
        var lines = await s.Db.JournalLines.AsNoTracking().Where(l => l.AccountId == account).Select(l => new { l.Side, l.Amount }).ToListAsync();
        return lines.Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount);
    }

    private static async Task PostAsync(TestHost h, Scope s, Guid voucherId)
    {
        await s.Engine.SubmitAsync(h.Preparer, voucherId); await s.Engine.ApproveAsync(h.Approver, voucherId); await s.Engine.PostAsync(h.Approver, voucherId);
    }

    private static OpeningBatchService Batches(Scope s, TestHost h) => new(s.Db, h.Clock, s.Audit, new OpeningReconciliationService(s.Db, s.Reconciliation));

    private static async Task<OpeningReconcileReport> ReconcileAsync(TestHost h, Scope s) => await new OpeningReconciliationService(s.Db, s.Reconciliation).RunAsync(h.Auditor, Jan1);

    private static ReconcileItem ItemOf(OpeningReconcileReport r, string code) => r.Items.Single(i => i.Code == code);

    [Fact]
    public async Task Duplicate_SameFileTwice_IsRefusedWithoutReason_RetryReturnsTheSameVoucher_AndASupplementShowsAgainstControlTotals()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var batches = Batches(s, h);
        var batch = await batches.CreateAsync(h.Preparer, new("B23", Jan1, "Phần mềm cũ (thử)", ["GL", "CASH"], null, null, 2, [new("CASH", 10_000_000, 0), new("EQUITY", 0, 10_000_000)]));

        var first = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Cash(), true, batch.Id);
        Assert.True(first.Committed);
        await PostAsync(h, s, first.VoucherId!.Value);

        // Gửi lại đúng cùng yêu cầu (mất mạng rồi bấm lại, kể cả đổi thứ tự dòng): chỉ trả chứng từ đã có.
        var retry = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, [.. Cash().Reverse()], true, batch.Id);
        Assert.True(retry.Committed);
        Assert.Equal(first.VoucherId, retry.VoucherId);
        Assert.Contains(retry.Notes, n => n.Contains("đã nhập vào đợt B23"));
        Assert.Equal(1, await s.Db.Vouchers.CountAsync(v => v.VoucherType == VoucherTypes.OpeningBalance));

        // Cùng nội dung dưới tên tệp khác (không chọn đợt): xem trước đã nêu chứng từ nghi trùng; không có lý do thì không nhập.
        var preview = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Cash(), false);
        Assert.Contains(preview.Issues, i => i.Field == "Nghi nhập trùng");
        Assert.Contains(preview.Suspects!, x => x.Contains(first.VoucherNumber!) && x.Contains("trùng toàn bộ 2 dòng"));
        var refused = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Cash(), true);
        Assert.False(refused.Committed);
        // Có lý do (lô bổ sung) thì xem trước nêu số dư dự kiến so với tổng kiểm soát của đợt để người nhập cân nhắc.
        var planned = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Cash(), false, batch.Id, "Quỹ phụ chưa chuyển ở lần đầu");
        Assert.Empty(planned.Issues);
        Assert.Contains(planned.Suspects!, x => x.Contains("TK CASH dư Nợ 20.000.000") && x.Contains("tổng kiểm soát của đợt B23"));
        Assert.Equal(1, await s.Db.Vouchers.CountAsync(v => v.VoucherType == VoucherTypes.OpeningBalance));

        // Đối chứng hợp lệ: trước lần nhập thứ hai, đối chiếu khớp tổng kiểm soát, người kiểm xác nhận được.
        var ok = await ReconcileAsync(h, s);
        Assert.Equal(OpeningReconcileState.Reconciled, ok.State);
        Assert.Equal(ReconcileStatus.Matched, ItemOf(ok, "OPENING_BATCH").Status);

        // Lô bổ sung có lý do thì nhập được, lý do vào diễn giải; sau khi ghi sổ CASH lên 20 triệu: lệch tổng kiểm soát 10 triệu dù sổ cái và sổ chi tiết vẫn khớp nhau.
        var second = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Cash(), true, batch.Id, "Quỹ phụ chưa chuyển ở lần đầu");
        Assert.True(second.Committed);
        Assert.Contains("Lô bổ sung, lý do: Quỹ phụ chưa chuyển ở lần đầu", (await s.Db.Vouchers.FindAsync(second.VoucherId))!.Description);
        await PostAsync(h, s, second.VoucherId!.Value);
        Assert.Equal(20_000_000m, await BalanceAsync(s, h.Acc["CASH"]));
        var dup = await ReconcileAsync(h, s);
        Assert.Equal(OpeningReconcileState.Difference, dup.State);
        var lines = ItemOf(dup, "OPENING_BATCH").Lines;
        Assert.Contains(lines, l => l.Reference == "TK CASH" && l.Left == 10_000_000 && l.Right == 20_000_000);
        Assert.Contains(lines, l => l.Reference == "Đợt B23" && l.Unit == "dòng");
        Assert.Equal(ReconcileStatus.Matched, ItemOf(dup, "OPENING_CASH").Status);
        await Assert.ThrowsAsync<DomainException>(() => Batches(s, h).CheckAsync(h.Approver, batch.Id, batch.RowVersion));

        // Bổ sung hợp lệ: sửa tổng kiểm soát theo nguồn cũ (phiên bản 2) thì khớp lại.
        var v2 = await batches.UpdateAsync(h.Preparer, batch.Id, batch.RowVersion, new("B23", Jan1, "Phần mềm cũ (thử)", ["GL", "CASH"], null, null, 4,
            [new("CASH", 20_000_000, 0), new("EQUITY", 0, 20_000_000)]));
        Assert.Equal(2, v2.Version);
        Assert.Equal(OpeningReconcileState.Reconciled, (await ReconcileAsync(h, s)).State);
        var checkedBatch = await batches.CheckAsync(h.Approver, batch.Id, v2.RowVersion);
        Assert.Equal(OpeningBatch.Checked, checkedBatch.Status);
        Assert.Equal(2, checkedBatch.Entries.Count);
        Assert.Equal("Quỹ phụ chưa chuyển ở lần đầu", checkedBatch.Entries[1].Reason);
    }

    [Fact]
    public async Task Warehouse50M_MissingReceipt_IsADifference_ThenMatches_AndBothImportedTwice_IsCaughtByControlTotals()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var inv = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var clearing = (await s.Setup.CreateAccountAsync(h.Admin, "OPEN", "Trung gian số dư đầu kỳ (thử)")).Id;
        var k1 = await s.Stock.CreateWarehouseAsync(h.Admin, "K1", "Kho 1");
        await s.Stock.SetCostingPolicyAsync(h.Admin, k1.Id, Domain.Inventory.CostingMethod.Fifo, Jan1, "Quyết định thử");
        Assert.True((await s.CatalogImport.ImportItemsAsync(h.Admin, [new(2, "VT01", "Dăm gỗ", "tấn", "INV")], commit: true)).Committed);
        var checklist = new SetupChecklistService(s.Db, h.Clock);

        // Chưa khai đợt: chỉ có OPB ghi Nợ OPEN, chưa có phiếu kho → "Chưa đủ dữ liệu", không phải khớp.
        var opb = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Open50(), true);
        await PostAsync(h, s, opb.VoucherId!.Value);
        var noBatch = await ReconcileAsync(h, s);
        Assert.Equal(OpeningReconcileState.InsufficientData, noBatch.State);
        Assert.Equal(ReconcileStatus.Warning, ItemOf(noBatch, "OPENING_BATCH").Status);
        Assert.False((await checklist.GetAsync(h.Approver)).Steps.Single(x => x.Key == "opening").Done);

        // Khai đợt: kho K1, TK trung gian OPEN, tổng kiểm soát INV 50 triệu. Chưa có phiếu nhập → báo thiếu ở cả ba chỗ.
        var batches = Batches(s, h);
        var batch = await batches.CreateAsync(h.Preparer, new("K23", Jan1, "Phần mềm cũ (thử)", ["GL", "STOCK"], "OPEN", ["K1"], 2, [new("INV", 50_000_000, 0), new("EQUITY", 0, 50_000_000)]));
        var before = await ReconcileAsync(h, s);
        Assert.Equal(OpeningReconcileState.Difference, before.State);
        Assert.Contains(ItemOf(before, "OPENING_CUTOFF").Lines, l => l.Reference == "Kho K1" && l.Status == ReconcileStatus.Difference);
        Assert.Contains(ItemOf(before, "OPENING_CLEARING").Lines, l => l.Reference == "TK OPEN" && l.Difference == 50_000_000);
        Assert.Contains(ItemOf(before, "OPENING_BATCH").Lines, l => l.Reference == "TK INV" && l.Left == 50_000_000 && l.Right == 0);
        Assert.Equal((0m, 50_000_000m), (await BalanceAsync(s, inv), await BalanceAsync(s, clearing)));

        // Nhập 10 đơn vị thành tiền 50 triệu vào đợt: OPEN về 0, kho và sổ đúng 50 triệu, đối chiếu khớp.
        OpeningStockRow[] stockRows = [new(2, "K1", "VT01", "10", "50000000")];
        var stock = await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, Jan1, "OPEN", null, stockRows, true, batch.Id);
        Assert.True(stock.Committed);
        foreach (var d in await s.Db.StockDocuments.Where(d => stock.Documents!.Contains(d.Number)).ToListAsync()) await s.Stock.PostDocumentAsync(h.Approver, d.Id);
        Assert.Equal((50_000_000m, 0m), (await BalanceAsync(s, inv), await BalanceAsync(s, clearing)));
        var after = await ReconcileAsync(h, s);
        Assert.Equal(OpeningReconcileState.Reconciled, after.State);
        Assert.Equal(0, after.Differences);
        var retry = await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, Jan1, "OPEN", null, stockRows, true, batch.Id);
        Assert.Equal(stock.Documents, retry.Documents);

        var checkedBatch = await batches.CheckAsync(h.Approver, batch.Id, batch.RowVersion);
        Assert.True((await checklist.GetAsync(h.Approver)).Steps.Single(x => x.Key == "opening").Done);

        // Nhập lặp cả hai (có lý do nên được ghi): kho và sổ cùng 100 triệu, OPEN vẫn 0, sổ kho vẫn khớp sổ cái, nhưng lệch tổng kiểm soát.
        var reopened = await batches.ReopenAsync(h.Preparer, batch.Id, checkedBatch.RowVersion);
        Assert.False((await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, Jan1, "OPEN", null, stockRows, false)).Issues.Count == 0);
        var opb2 = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Open50(), true, batch.Id, "Thử nhập lặp");
        await PostAsync(h, s, opb2.VoucherId!.Value);
        var stock2 = await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, Jan1, "OPEN", "Lần hai", stockRows, true, null, "Thử nhập lặp");
        Assert.True(stock2.Committed);
        h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(5);
        foreach (var d in await s.Db.StockDocuments.Where(d => stock2.Documents!.Contains(d.Number)).ToListAsync()) await s.Stock.PostDocumentAsync(h.Approver, d.Id);
        Assert.Equal((100_000_000m, 0m), (await BalanceAsync(s, inv), await BalanceAsync(s, clearing)));
        var twice = await ReconcileAsync(h, s);
        Assert.Equal(OpeningReconcileState.Difference, twice.State);
        Assert.Equal(ReconcileStatus.Matched, ItemOf(twice, "OPENING_CLEARING").Status);
        Assert.Equal(ReconcileStatus.Matched, ItemOf(twice, "OPENING_INVENTORY").Status);
        Assert.Contains(ItemOf(twice, "OPENING_BATCH").Lines, l => l.Reference == "TK INV" && l.Left == 50_000_000 && l.Right == 100_000_000);
        Assert.Equal(OpeningBatch.Draft, reopened.Status);
        Assert.False((await checklist.GetAsync(h.Approver)).Steps.Single(x => x.Key == "opening").Done);
    }

    [Fact]
    public async Task ReverseThenImportCorrectly_IsAllowed_AndTheReversedEntryNoLongerBlocks()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var batches = Batches(s, h);
        var batch = await batches.CreateAsync(h.Preparer, new("R23", Jan1, "Thử", ["GL"], null, null, null, [new("CASH", 12_000_000, 0), new("EQUITY", 0, 12_000_000)]));
        var wrong = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Cash(), true, batch.Id);
        await PostAsync(h, s, wrong.VoucherId!.Value);
        Assert.Equal(OpeningReconcileState.Difference, (await ReconcileAsync(h, s)).State);
        await s.Engine.ReverseAsync(h.Approver, wrong.VoucherId.Value, Jan1, "Nhập sai số quỹ");
        // Nhập lại đúng nội dung cũ sau khi đã đảo: lần nhập cũ hết hiệu lực nên là lần mới, không trả chứng từ đã đảo.
        var again = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Cash(), false, batch.Id);
        Assert.False(again.Committed);
        Assert.Empty(again.Issues);
        var right = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Cash("12000000"), true, batch.Id);
        Assert.True(right.Committed);
        Assert.NotEqual(wrong.VoucherId, right.VoucherId);
        await PostAsync(h, s, right.VoucherId!.Value);
        Assert.Equal(OpeningReconcileState.Reconciled, (await ReconcileAsync(h, s)).State);
    }

    [Fact]
    public async Task NewCompany_ConfirmsNoOpening_WithReason_AndCannotImportIntoThatBatch()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var batches = Batches(s, h);
        var e = await Assert.ThrowsAsync<DomainException>(() => batches.CreateAsync(h.Preparer, new("N23", Jan1, "Không có", null, null, null, null, null, NoOpening: true)));
        Assert.Contains("lý do", e.Message);
        var batch = await batches.CreateAsync(h.Preparer, new("N23", Jan1, "Không có", null, null, null, null, null, NoOpening: true, NoOpeningReason: "Công ty mới thành lập năm 2026"));
        var r = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, Jan1, null, Cash(), false, batch.Id);
        Assert.Contains(r.Issues, i => i.Field == "Đợt chuyển số");
        var report = await ReconcileAsync(h, s);
        Assert.Equal(OpeningReconcileState.Reconciled, report.State);
        await batches.CheckAsync(h.Approver, batch.Id, batch.RowVersion);
        var step = (await new SetupChecklistService(s.Db, h.Clock).GetAsync(h.Approver)).Steps.Single(x => x.Key == "opening");
        Assert.True(step.Done);
        Assert.Contains("không có số đầu kỳ", step.Detail);
        // Đợt khác cho cùng ngày cắt bị từ chối: bổ sung vào đợt đã có.
        await Assert.ThrowsAsync<DomainException>(() => batches.CreateAsync(h.Preparer, new("N24", Jan1, "Thử", ["GL"], null, null, null, [])));
    }

    [Fact]
    public async Task Batch_NeedsVoucherCreate_ToDeclare_AndADifferentPersonToCheck()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var batches = Batches(s, h);
        var viewer = h.Auditor with { Permissions = new HashSet<string> { "report.view" } };
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => batches.CreateAsync(viewer, new("P23", Jan1, "Thử", ["GL"], null, null, null, [])))).Code);
        var both = h.Approver;
        var batch = await batches.CreateAsync(both, new("P23", Jan1, "Thử", ["GL"], null, null, null, [new("CASH", 0, 0)]));
        var distinct = await s.Db.Companies.Where(c => c.Id == h.CompanyId).Select(c => c.RequireDistinctApprover).FirstAsync();
        if (distinct) Assert.Contains("khác người lập", (await Assert.ThrowsAsync<DomainException>(() => batches.CheckAsync(both, batch.Id, batch.RowVersion))).Message);
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => batches.CheckAsync(h.Preparer, batch.Id, batch.RowVersion))).Code);
    }
}
