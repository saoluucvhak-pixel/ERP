using Hak.Application.Cycles;
using Hak.Application.Inventory;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// ERP 22, nhóm 3: danh sách chỉ đọc phiếu nhập đã ghi sổ mà biên bản kiểm nghiệm nay thiếu, đạt thiếu, bị hủy hoặc thay sau khi ghi. Quy định lúc ghi theo nhật ký bật/tắt, không theo cờ hiện tại.
/// Số phiếu, số lượng là số thử.
/// </summary>
public partial class TradeTests
{
    private static async Task<(StockDocument Doc, GoodsInspectionService Insp)> PostedQcReceiptAsync(Fx fx)
    {
        var insp = new GoodsInspectionService(fx.S.Db, fx.S.Audit, fx.H.Clock);
        await fx.S.Stock.SetItemRequiresQcAsync(fx.H.Admin, fx.Add, true);
        var doc = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), "Nhập phụ gia",
            [new StockLineInput(fx.Add, 100, 5_000_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]));
        await insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 2), "Ban kiểm nghiệm", "Đạt", [new InspectionLineInput(1, 100)]));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id);
        return (doc, insp);
    }

    /// <summary>
    /// Dựng dữ liệu cũ: trước ERP 22 biên bản của phiếu QC đã ghi sổ hủy được (nay bị chặn, phải lập hậu kiểm). Ghi đúng như bản cũ đã ghi
    /// (cờ hủy, lý do, nhật ký goods_inspection.cancel) để báo cáo đối chiếu còn nhận ra dữ liệu lịch sử.
    /// </summary>
    private static async Task LegacyCancelAsync(Fx fx, Guid inspectionId, string reason)
    {
        var bb = await fx.S.Db.GoodsInspections.SingleAsync(i => i.Id == inspectionId);
        bb.IsCancelled = true; bb.CancelReason = reason; bb.RowVersion++;
        await fx.S.Audit.AppendAsync(bb.CompanyId, fx.H.Preparer, "goods_inspection.cancel", "goods_inspection", bb.Id.ToString(), new { bb.Number, reason }, bb.RowVersion);
        await fx.S.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task R22_QcAudit_CancelledAndReplacedAfterPosting_AreListed_AndNothingChanges()
    {
        using var fx = await SetupAsync();
        var audit = new QcPostingAuditService(fx.S.Db);
        var (doc, insp) = await PostedQcReceiptAsync(fx);
        Assert.Empty(await audit.ListAsync(fx.H.Auditor));   // đối chứng: đạt đủ, không có gì lạ

        // Ca của rà soát (P1): hủy biên bản đạt 100 sau ghi sổ, lập biên bản đạt 0. Phiếu vẫn Đã ghi sổ; danh sách nêu cả hai.
        var first = fx.S.Db.GoodsInspections.Single(i => i.StockDocumentId == doc.Id && !i.IsCancelled);
        await LegacyCancelAsync(fx, first.Id, "Thử thay kết quả");
        var rows = await audit.ListAsync(fx.H.Auditor);
        Assert.Equal([QcAuditIssue.CancelledAfterPosting, QcAuditIssue.Missing], rows.Select(r => r.Issue));
        Assert.All(rows, r => Assert.True(r.RuleKnown));
        await insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 4), "Ban kiểm nghiệm", "Không đạt", [new InspectionLineInput(1, 0)]));
        rows = await audit.ListAsync(fx.H.Auditor);
        Assert.Equal([QcAuditIssue.CancelledAfterPosting, QcAuditIssue.Partial, QcAuditIssue.ReplacedAfterPosting], rows.Select(r => r.Issue));
        Assert.Equal(0m, rows.Single(r => r.Issue == QcAuditIssue.Partial).AcceptedQty);
        // Chỉ đọc: phiếu vẫn Đã ghi sổ, không có bút toán nào mới.
        Assert.Equal(StockDocumentStatus.Posted, (await fx.S.Db.StockDocuments.AsNoTracking().SingleAsync(d => d.Id == doc.Id)).Status);
    }

    [Fact]
    public async Task R22_QcAudit_UsesTheRuleInForceWhenPosted_NotTheCurrentFlag()
    {
        using var fx = await SetupAsync();
        var audit = new QcPostingAuditService(fx.S.Db);
        // Phiếu ghi sổ khi vật tư chưa bắt buộc; bật bắt buộc sau đó: không phải sai lệch.
        var early = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 1), D(3, 1), "Nhập trước khi bật",
            [new StockLineInput(fx.Add, 10, 500_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, early.Id);
        var (doc, _) = await PostedQcReceiptAsync(fx);
        Assert.Empty(await audit.ListAsync(fx.H.Auditor));
        // Tắt bắt buộc rồi hủy biên bản của phiếu ghi khi đang bắt buộc: vẫn nêu (quy định lúc ghi là bắt buộc).
        await fx.S.Stock.SetItemRequiresQcAsync(fx.H.Admin, fx.Add, false);
        await LegacyCancelAsync(fx, fx.S.Db.GoodsInspections.Single(i => i.StockDocumentId == doc.Id && !i.IsCancelled).Id, "Thử");
        var rows = await audit.ListAsync(fx.H.Auditor);
        Assert.All(rows, r => Assert.Equal(doc.Id, r.StockDocumentId));
        Assert.Contains(rows, r => r.Issue == QcAuditIssue.Missing);
    }

    [Fact]
    public async Task R22_QcAudit_WithoutFlagHistory_SaysTheRuleIsUnknown()
    {
        using var fx = await SetupAsync();
        var audit = new QcPostingAuditService(fx.S.Db);
        var doc = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 1), D(3, 1), "Dữ liệu chuyển sang",
            [new StockLineInput(fx.Add, 10, 500_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id);
        // Cờ bật thẳng trong dữ liệu (như dữ liệu chuyển từ hệ thống cũ), không có nhật ký bật/tắt.
        await fx.S.Db.Items.Where(i => i.Id == fx.Add).ExecuteUpdateAsync(u => u.SetProperty(i => i.RequiresQc, true));
        var row = Assert.Single(await audit.ListAsync(fx.H.Auditor));
        Assert.Equal((QcAuditIssue.Missing, false), (row.Issue, row.RuleKnown));
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => audit.ListAsync(fx.H.Auditor with { Permissions = new HashSet<string>() }))).Code);
    }
}
