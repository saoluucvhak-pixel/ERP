using Hak.Application.Accounting;
using Hak.Application.Reconciliation;
using Hak.Application.Setup;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Rà soát nhập liệu giai đoạn 3: lịch sử lô nhập (lần nhập lỗi, dòng nguồn, nhập lại không sinh trùng) và đối chiếu số dư ban đầu tại ngày cắt. Số liệu giả.</summary>
public class ImportHistoryOpeningTests
{
    private static VoucherImportRow[] Pair(int line, string key, string amount, string account = "EXP") =>
        [new(line, key, "2026-01-05", key, "Thử", account, Debit: amount), new(line + 1, key, "2026-01-05", key, null, "EQUITY", Credit: amount)];

    [Fact]
    public async Task ImportHistory_KeepsFailedAttempts_SourceLines_AndARetryNeverDuplicates()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        VoucherImportRow[] file = [.. Pair(2, "A1", "100000"), .. Pair(4, "A2", "200000")];
        var ok = await s.CatalogImport.ImportVouchersAsync(h.Preparer, file, true, new("thang1.xlsx", "CT"));
        Assert.True(ok.Committed);

        // Tệp có một dòng sai tài khoản: không tạo gì, nhưng lần nhập được ghi lại kèm danh sách lỗi để tải về.
        var bad = await s.CatalogImport.ImportVouchersAsync(h.Preparer, [.. Pair(2, "B1", "50000", "KHONGCO")], true, new("thang2.xlsx", null));
        Assert.False(bad.Committed);
        Assert.NotNull(bad.BatchId);
        Assert.Equal(0, await s.Db.Vouchers.CountAsync(v => v.SourceId == "B1"));

        var list = await s.CatalogImport.ListImportBatchesAsync(h.Auditor);
        Assert.Equal([(VoucherImportBatch.Failed, 2, 0, 1), (VoucherImportBatch.Committed, 4, 2, 0)], list.Select(b => (b.Status, b.LineCount, b.VoucherCount, b.IssueCount)));
        Assert.Equal((300_000m, 300_000m), (list[1].FileTotal, list[1].Total));

        var detail = await s.CatalogImport.ImportBatchAsync(h.Auditor, ok.BatchId!.Value);
        Assert.Equal([("A1", 2, 2, 100_000m, "Draft"), ("A2", 4, 2, 200_000m, "Draft")], detail.Vouchers.Select(v => (v.SourceKey!, v.SourceLine!.Value, v.LineCount!.Value, v.Amount, v.Status)));
        Assert.Empty(detail.Issues);
        var failed = await s.CatalogImport.ImportBatchAsync(h.Auditor, bad.BatchId!.Value);
        Assert.Equal(2, Assert.Single(failed.Issues).Line);
        Assert.Empty(failed.Vouchers);

        // Mất kết nối rồi gửi lại đúng tệp đã nhập: báo trùng mã, không sinh chứng từ thứ hai.
        var retry = await s.CatalogImport.ImportVouchersAsync(h.Preparer, file, true, new("thang1.xlsx", "CT"));
        Assert.False(retry.Committed);
        Assert.Equal(2, retry.Issues.Count(i => i.Message.Contains("đã được nhập trước đây")));
        Assert.Equal(2, await s.Db.Vouchers.CountAsync(v => v.SourceSystem == CatalogImportService.ImportSource));

        Assert.Equal(ErrorCodes.NotFound, (await Assert.ThrowsAsync<DomainException>(() => s.CatalogImport.ImportBatchAsync(h.Auditor, Guid.NewGuid()))).Code);
    }

    [Fact]
    public async Task OpeningReconcile_FindsStockCountedTwice_OffDateOpening_AndClearsAfterTheFix()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var opening = new OpeningReconciliationService(s.Db, s.Reconciliation);
        var none = await opening.RunAsync(h.Auditor);
        Assert.Null(none.Cutoff);
        Assert.Equal(ReconcileStatus.Warning, Assert.Single(none.Items).Status);

        var inv = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var clearing = (await s.Setup.CreateAccountAsync(h.Admin, "OPEN", "Trung gian số dư đầu kỳ (thử)")).Id;
        var k1 = await s.Stock.CreateWarehouseAsync(h.Admin, "K1", "Kho 1");
        await s.Stock.SetCostingPolicyAsync(h.Admin, k1.Id, Domain.Inventory.CostingMethod.Fifo, new(2026, 1, 1), "Quyết định thử");
        Assert.True((await s.CatalogImport.ImportItemsAsync(h.Admin, [new(2, "VT01", "Dăm gỗ", "tấn", "INV")], commit: true)).Committed);

        // Sai thường gặp: chứng từ số dư đầu kỳ ghi thẳng Nợ TK kho, lại thêm phiếu nhập tồn đầu kỳ ghi Nợ kho, Có TK trung gian.
        async Task<Guid> PostOpening(DateOnly date, OpeningImportRow[] rows)
        {
            var r = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, date, null, rows, commit: true);
            Assert.True(r.Committed, string.Join(" | ", r.Issues.Select(i => i.Message)));
            await s.Engine.SubmitAsync(h.Preparer, r.VoucherId!.Value); await s.Engine.ApproveAsync(h.Approver, r.VoucherId!.Value); await s.Engine.PostAsync(h.Approver, r.VoucherId!.Value);
            return r.VoucherId!.Value;
        }
        var wrong = await PostOpening(new(2026, 1, 1), [new(2, "INV", Debit: "50000000"), new(3, "CASH", Debit: "10000000"), new(4, "EQUITY", Credit: "60000000")]);
        var stock = await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, new(2026, 1, 1), "OPEN", null, [new(2, "K1", "VT01", "10", "50000000")], commit: true);
        foreach (var d in await s.Db.StockDocuments.Where(d => stock.Documents!.Contains(d.Number)).ToListAsync()) await s.Stock.PostDocumentAsync(h.Approver, d.Id);

        var r1 = await opening.RunAsync(h.Auditor);
        Assert.Equal(new DateOnly(2026, 1, 1), r1.Cutoff);
        var cl = r1.Items.Single(i => i.Code == "OPENING_CLEARING");
        Assert.Equal(ReconcileStatus.Difference, cl.Status);
        var line = Assert.Single(cl.Lines);
        Assert.Equal((0m, 50_000_000m, -50_000_000m), (line.Left!.Value, line.Right!.Value, line.Difference!.Value));
        Assert.Contains("tính hai lần", line.Note);
        Assert.Equal(clearing, line.Target.AccountId);
        Assert.Equal(ReconcileStatus.Difference, r1.Items.Single(i => i.Code == "OPENING_INVENTORY").Status);   // sổ cái kho 100 triệu, sổ kho 50 triệu
        Assert.Equal(ReconcileStatus.Matched, r1.Items.Single(i => i.Code == "OPENING_CUTOFF").Status);

        // Sửa: đảo chứng từ số dư đầu kỳ sai, nhập lại ghi Nợ TK trung gian thay vì TK kho.
        await s.Engine.ReverseAsync(h.Approver, wrong, new(2026, 1, 1), "Kho tính hai lần (thử)");
        await PostOpening(new(2026, 1, 1), [new(2, "OPEN", Debit: "50000000"), new(3, "CASH", Debit: "10000000"), new(4, "EQUITY", Credit: "60000000")]);
        var r2 = await opening.RunAsync(h.Auditor);
        Assert.Equal(ReconcileStatus.Matched, r2.Items.Single(i => i.Code == "OPENING_CLEARING").Status);
        Assert.Equal(ReconcileStatus.Matched, r2.Items.Single(i => i.Code == "OPENING_INVENTORY").Status);

        // Một chứng từ số dư đầu kỳ khác ngày cắt, còn nháp: chênh lệch ngày và cảnh báo chưa ghi sổ.
        var late = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, new(2026, 1, 2), null, [new(2, "CASH", Debit: "1000"), new(3, "EQUITY", Credit: "1000")], commit: true);
        var cut = (await opening.RunAsync(h.Auditor)).Items.Single(i => i.Code == "OPENING_CUTOFF");
        Assert.Equal(ReconcileStatus.Difference, cut.Status);
        Assert.Contains(cut.Lines, l => l.Status == ReconcileStatus.Difference && l.Reference == late.VoucherNumber);
        Assert.Contains(cut.Lines, l => l.Status == ReconcileStatus.Warning && l.Reference == late.VoucherNumber);

        // Ngoại tệ: TK tiền mặt có số dư đầu kỳ không nguyên tệ, sau đó phát sinh USD: cảnh báo.
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, new(2026, 2, 1), new(2026, 2, 1), "Thu USD (thử)",
            [new VoucherLineInput(h.Acc["CASH"], Side.Debit, 2_500_000, null, "USD", 100, 25_000), new VoucherLineInput(h.Acc["EQUITY"], Side.Credit, 2_500_000)]));
        var fx = (await opening.RunAsync(h.Auditor, new(2026, 1, 1))).Items.Single(i => i.Code == "OPENING_FX");
        Assert.Equal(ReconcileStatus.Warning, fx.Status);
        Assert.Contains(fx.Lines, l => l.Reference.Contains("TK CASH") && l.Note.Contains("USD"));

        Assert.Equal(ErrorCodes.FiscalYearNotFound, (await Assert.ThrowsAsync<DomainException>(() => opening.RunAsync(h.Auditor, new(2030, 1, 1)))).Code);
    }
}
