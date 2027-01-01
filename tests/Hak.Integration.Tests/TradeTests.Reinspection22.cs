using Hak.Application.Cycles;
using Hak.Application.Inventory;
using Hak.Domain.Common;
using Hak.Domain.Cycles;
using Hak.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// ERP 22 (chị duyệt 01/01/2027): phiếu bắt buộc kiểm tra chất lượng đã ghi sổ không mất biên bản lúc ghi; kiểm lại bằng biên bản hậu kiểm riêng, người khác duyệt, không đảo phiếu,
/// không đổi số dư. Ca của rà soát P1: hủy biên bản đạt 100 rồi lập biên bản đạt 0, phiếu vẫn Đã ghi sổ. Số liệu là số thử.
/// </summary>
public partial class TradeTests
{
    private static GoodsReinspectionService Reinspections(Scope s, TestHost h) => new(s.Db, s.Stock, s.Audit, h.Clock);

    private static async Task<(StockDocument Doc, GoodsInspection Bb)> PostedInspectedAsync(Fx fx, decimal qty = 100)
    {
        await fx.S.Stock.SetItemRequiresQcAsync(fx.H.Admin, fx.Add, true);
        var doc = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), "Nhập phụ gia",
            [new StockLineInput(fx.Add, qty, qty * 50_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]));
        var bb = await Inspections(fx.S, fx.H).CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 2), "Ban kiểm nghiệm", "Đạt", [new InspectionLineInput(1, qty)], doc.RowVersion));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id);
        return (doc, bb);
    }

    [Fact]
    public async Task R22_PostedQcReceipt_InspectionCannotBeCancelled_ButNonQcOrDraftStillCan()
    {
        using var fx = await SetupAsync();
        var (doc, bb) = await PostedInspectedAsync(fx);
        var insp = Inspections(fx.S, fx.H);
        // Lỗi cũ (rà soát P1): hủy được rồi lập biên bản đạt 0, phiếu vẫn Đã ghi sổ.
        var ex = await Assert.ThrowsAsync<DomainException>(() => insp.CancelAsync(fx.H.Preparer, bb.Id, "Thử thay kết quả"));
        Assert.Equal(ErrorCodes.InvalidStateTransition, ex.Code);
        Assert.Contains("hậu kiểm", ex.Message);
        Assert.False((await fx.S.Db.GoodsInspections.AsNoTracking().SingleAsync(i => i.Id == bb.Id)).IsCancelled);
        // Tắt bắt buộc sau khi ghi: lúc ghi đang bắt buộc (theo nhật ký) nên vẫn giữ.
        await fx.S.Stock.SetItemRequiresQcAsync(fx.H.Admin, fx.Add, false);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => insp.CancelAsync(fx.H.Preparer, bb.Id, "Thử")));

        // Đối chứng: phiếu nháp (chưa ghi) thì vẫn hủy để lập lại như cũ; vật tư không bắt buộc đã ghi sổ cũng hủy được.
        await fx.S.Stock.SetItemRequiresQcAsync(fx.H.Admin, fx.Add, true);
        var draft = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 3), D(3, 3), "Nhập nháp",
            [new StockLineInput(fx.Add, 10, 500_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]));
        var d1 = await insp.CreateAsync(fx.H.Preparer, new InspectionInput(draft.Id, D(3, 3), "Ban", null, [new InspectionLineInput(1, 8)]));
        await insp.CancelAsync(fx.H.Preparer, d1.Id, "Lập lại sau tuyển chọn");
        var plain = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 3), D(3, 3), "Nhập đá",
            [new StockLineInput(fx.Dam, 10, 500_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, plain.Id);
        var d2 = await insp.CreateAsync(fx.H.Preparer, new InspectionInput(plain.Id, D(3, 4), "Ban", null, [new InspectionLineInput(1, 10)]));
        await insp.CancelAsync(fx.H.Preparer, d2.Id, "Lập lại");
    }

    [Fact]
    public async Task R22_Reinspection_KeepsTheOriginal_NeedsAnotherApprover_AndChangesNoBalance()
    {
        using var fx = await SetupAsync();
        var (doc, bb) = await PostedInspectedAsync(fx);
        var re = Reinspections(fx.S, fx.H);
        var before = (await fx.S.Db.JournalEntries.CountAsync(), await fx.S.Db.StockMovements.CountAsync());
        // Hậu kiểm cùng quy tắc kết quả: trống hay thiếu dòng bị từ chối.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => re.CreateAsync(fx.H.Preparer, new ReinspectionInput(bb.Id, D(3, 10), "Ban hậu kiểm", null, []))));
        var r = await re.CreateAsync(fx.H.Preparer, new ReinspectionInput(bb.Id, D(3, 10), "Ban hậu kiểm", "Phát hiện ẩm", [new InspectionLineInput(1, 0, "Ẩm toàn lô")], bb.RowVersion));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => re.CreateAsync(fx.H.Preparer, new ReinspectionInput(bb.Id, D(3, 10), "Ban khác", null, [new InspectionLineInput(1, 50)]))));
        // Người lập không tự duyệt; người duyệt khác duyệt được.
        var preparerWithApprove = fx.H.Preparer with { Permissions = new HashSet<string>([.. fx.H.Preparer.Permissions, "voucher.approve"]) };
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => re.ApproveAsync(preparerWithApprove, r.Id, null, r.RowVersion)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => re.ApproveAsync(fx.H.Preparer, r.Id, null, r.RowVersion)));
        var ok = await re.ApproveAsync(fx.H.Approver, r.Id, "Đồng ý kết quả hậu kiểm", r.RowVersion);
        Assert.Equal(ReinspectionStatus.Approved, ok.Status);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => re.CancelAsync(fx.H.Preparer, r.Id, "Thử", ok.RowVersion)));

        // Biên bản lúc ghi giữ nguyên, phiếu vẫn Đã ghi sổ, không thêm bút toán hay dòng sổ kho.
        using var v = fx.H.NewScope();
        var original = await v.Db.GoodsInspections.AsNoTracking().Include(i => i.Lines).SingleAsync(i => i.Id == bb.Id);
        Assert.Equal((false, 100m), (original.IsCancelled, Assert.Single(original.Lines).AcceptedQty));
        Assert.Equal(StockDocumentStatus.Posted, (await v.Db.StockDocuments.AsNoTracking().SingleAsync(d => d.Id == doc.Id)).Status);
        Assert.Equal(before, (await v.Db.JournalEntries.CountAsync(), await v.Db.StockMovements.CountAsync()));

        // Ảnh hưởng của phần không đạt: 100 còn trong kho, chưa xuất, chưa có hóa đơn, kỳ mở; có hướng xử lý.
        var view = Assert.Single(await Reinspections(v, fx.H).ListAsync(fx.H.Auditor, D(3, 31), doc.Id));
        var line = Assert.Single(view.Lines);
        Assert.Equal(("Approved", 100m, 0m), (view.Status, line.OriginalAcceptedQty, line.AcceptedQty));
        Assert.Equal((100m, 100m, 0m, false), (line.Impact!.Rejected, line.Impact.InStock, line.Impact.Issued, line.Impact.PeriodLocked));
        Assert.Contains(line.Impact.Guidance, g => g.Contains("trả nhà cung cấp"));
    }

    [Fact]
    public async Task R22_Reinspection_ImpactShowsIssuedPart_AndOnlyPostedReceipts()
    {
        using var fx = await SetupAsync();
        var (doc, bb) = await PostedInspectedAsync(fx);
        var issue = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Issue, fx.Wh, D(3, 5), D(3, 5), "Xuất dùng",
            [new StockLineInput(fx.Add, 70, null, fx.A("COGS"))]));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, issue.Id);
        var re = Reinspections(fx.S, fx.H);
        var r = await re.CreateAsync(fx.H.Preparer, new ReinspectionInput(bb.Id, D(3, 10), "Ban hậu kiểm", null, [new InspectionLineInput(1, 60)]));
        var line = Assert.Single(Assert.Single(await re.ListAsync(fx.H.Auditor, D(3, 31))).Lines);
        Assert.Equal((40m, 30m, 70m), (line.Impact!.Rejected, line.Impact.InStock, line.Impact.Issued));
        Assert.Contains(line.Impact.Guidance, g => g.Contains("đã rời kho"));
        // Hủy hậu kiểm chờ duyệt: cần lý do, giữ lại làm lịch sử.
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => re.CancelAsync(fx.H.Preparer, r.Id, " ", r.RowVersion)));
        var cancelled = await re.CancelAsync(fx.H.Preparer, r.Id, "Lập nhầm", r.RowVersion);
        Assert.Equal(ReinspectionStatus.Cancelled, cancelled.Status);
        // Phiếu nháp: không hậu kiểm, sửa biên bản như thường.
        var draft = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 6), D(3, 6), "Nhập nháp",
            [new StockLineInput(fx.Add, 10, 500_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]));
        var dbb = await Inspections(fx.S, fx.H).CreateAsync(fx.H.Preparer, new InspectionInput(draft.Id, D(3, 6), "Ban", null, [new InspectionLineInput(1, 10)]));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => re.CreateAsync(fx.H.Preparer, new ReinspectionInput(dbb.Id, D(3, 10), "Ban", null, [new InspectionLineInput(1, 5)]))));
    }
}
