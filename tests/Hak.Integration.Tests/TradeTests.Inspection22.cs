using Hak.Application.Cycles;
using Hak.Application.Inventory;
using Hak.Domain.Common;
using Hak.Domain.Inventory;

namespace Hak.Integration.Tests;

/// <summary>
/// ERP 22 (rà soát 01/01/2027), kiểm nghiệm hàng mua: biên bản trống hay thiếu dòng không được thành "đạt 100%"; kết quả phải khớp phiếu đang có (phiên bản, dòng, vật tư, số nhận).
/// Tách từ Inspection22.cs của bộ rà soát thành các ca độc lập. Số phiếu, số lượng, giá trị là số thử.
/// </summary>
public partial class TradeTests
{
    private static GoodsInspectionService Inspections(Scope s, TestHost h) => new(s.Db, s.Audit, h.Clock);

    private static async Task<StockDocument> QcReceiptAsync(Fx fx, params decimal[] quantities)
    {
        await fx.S.Stock.SetItemRequiresQcAsync(fx.H.Admin, fx.Add, true);
        return await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), "Nhập phụ gia",
            quantities.Select(q => new StockLineInput(fx.Add, q, q * 50_000, fx.A("GRNI"))).ToList(), PartnerId: fx.H.Partner["NCC01"]));
    }

    [Fact]
    public async Task R22_EmptyInspection_IsRejected_AndTheReceiptStaysBlocked()
    {
        using var fx = await SetupAsync();
        var insp = Inspections(fx.S, fx.H);
        var doc = await QcReceiptAsync(fx, 100);
        // Lỗi cũ: lines = [] (lỗi tải bảng, xóa trắng ô) lưu đạt 100/100 và cho ghi sổ.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban kiểm nghiệm", null, []))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban kiểm nghiệm", null))));
        Assert.Empty(fx.S.Db.GoodsInspections.Where(i => i.StockDocumentId == doc.Id));
        Assert.Equal(ErrorCodes.QualityCheckRequired, await CodeOf(() => fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id)));
    }

    [Fact]
    public async Task R22_OneLineLeftBlank_OnAMultiLineReceipt_IsRejected()
    {
        using var fx = await SetupAsync();
        var insp = Inspections(fx.S, fx.H);
        var doc = await QcReceiptAsync(fx, 100, 40);
        var ex = await Assert.ThrowsAsync<DomainException>(() => insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban kiểm nghiệm", null, [new InspectionLineInput(1, 100)])));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Contains("dòng 2", ex.Message);
        // Đủ hai dòng: ghi được.
        await insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban kiểm nghiệm", null, [new InspectionLineInput(1, 100), new InspectionLineInput(2, 40)]));
        Assert.Equal(StockDocumentStatus.Posted, (await fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id)).Status);
    }

    [Theory]
    [InlineData(0, false)]      // không đạt
    [InlineData(80, false)]     // đạt một phần
    [InlineData(100, true)]     // đạt toàn bộ, nêu rõ
    public async Task R22_ExplicitResults_ZeroPartialFull(int accepted, bool posts)
    {
        using var fx = await SetupAsync();
        var insp = Inspections(fx.S, fx.H);
        var doc = await QcReceiptAsync(fx, 100);
        var bb = await insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban kiểm nghiệm", null,
            [new InspectionLineInput(1, accepted, ItemId: fx.Add, ReceivedQty: 100)], StockDocumentRowVersion: doc.RowVersion));
        Assert.Equal((100m, (decimal)accepted), (Assert.Single(bb.Lines).ReceivedQty, bb.Lines[0].AcceptedQty));
        if (posts) Assert.Equal(StockDocumentStatus.Posted, (await fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id)).Status);
        else Assert.Equal(ErrorCodes.QualityCheckRequired, await CodeOf(() => fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id)));
    }

    [Fact]
    public async Task R22_ConfirmAllAccepted_NeedsTheVersionSeen_AndAgreesWithTheLines()
    {
        using var fx = await SetupAsync();
        var insp = Inspections(fx.S, fx.H);
        var doc = await QcReceiptAsync(fx, 100, 40);
        // Thiếu phiên bản phiếu đã xem.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban", null, ConfirmAllAccepted: true))));
        // Xác nhận đạt toàn bộ mà một dòng gửi số khác số nhận: mâu thuẫn.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => insp.CreateAsync(fx.H.Preparer,
            new InspectionInput(doc.Id, D(3, 3), "Ban", null, [new InspectionLineInput(2, 39)], doc.RowVersion, ConfirmAllAccepted: true))));
        var bb = await insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban", null, StockDocumentRowVersion: doc.RowVersion, ConfirmAllAccepted: true));
        Assert.Equal([100m, 40m], bb.Lines.OrderBy(l => l.StockLineNo).Select(l => l.AcceptedQty));
        Assert.Equal(StockDocumentStatus.Posted, (await fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id)).Status);
    }

    [Fact]
    public async Task R22_BadLines_DuplicateExtraNegativeOverPrecision_AreRejected()
    {
        using var fx = await SetupAsync();
        var insp = Inspections(fx.S, fx.H);
        var doc = await QcReceiptAsync(fx, 100);
        Task<string> Try(params InspectionLineInput[] lines) => CodeOf(() => insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban", null, lines)));
        Assert.Equal(ErrorCodes.ValidationFailed, await Try(new(1, 50), new(1, 50)));          // trùng dòng
        Assert.Equal(ErrorCodes.NotFound, await Try(new(1, 100), new(2, 1)));                  // dòng không có trên phiếu
        Assert.Equal(ErrorCodes.ValidationFailed, await Try(new InspectionLineInput(1, -1)));  // âm
        Assert.Equal(ErrorCodes.ValidationFailed, await Try(new InspectionLineInput(1, 101))); // vượt số nhận
        Assert.Equal(ErrorCodes.ValidationFailed, await Try(new InspectionLineInput(1, 99.00001m)));   // quá 4 chữ số thập phân
        Assert.Empty(fx.S.Db.GoodsInspections.Where(i => i.StockDocumentId == doc.Id));
    }

    [Fact]
    public async Task R22_ReceiptChangedAfterItWasOpened_IsRejectedUntilReloaded()
    {
        using var fx = await SetupAsync();
        var doc = await QcReceiptAsync(fx, 100);
        // Phiên A mở biên bản (đã xem phiên bản 1); phiên B sửa phiếu nháp thành 90.
        using var b = fx.H.NewScope();
        var changed = await b.Stock.UpdateDraftAsync(fx.H.Preparer, doc.Id, doc.RowVersion, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), "Nhập phụ gia",
            [new StockLineInput(fx.Add, 90, 4_500_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]));
        using var a = fx.H.NewScope();
        var insp = Inspections(a, fx.H);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => insp.CreateAsync(fx.H.Preparer,
            new InspectionInput(doc.Id, D(3, 3), "Ban", null, [new InspectionLineInput(1, 100, ItemId: fx.Add, ReceivedQty: 100)], doc.RowVersion))));
        // Không gửi phiên bản nhưng gửi số nhận đã xem: vẫn nhận ra dòng đã đổi.
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => insp.CreateAsync(fx.H.Preparer,
            new InspectionInput(doc.Id, D(3, 3), "Ban", null, [new InspectionLineInput(1, 90, ItemId: fx.Add, ReceivedQty: 100)]))));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => insp.CreateAsync(fx.H.Preparer,
            new InspectionInput(doc.Id, D(3, 3), "Ban", null, [new InspectionLineInput(1, 90, ItemId: fx.Dam, ReceivedQty: 90)]))));
        // Tải lại rồi kiểm nghiệm đúng phiên bản mới: ghi sổ được.
        await insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban", null, [new InspectionLineInput(1, 90, ItemId: fx.Add, ReceivedQty: 90)], changed.RowVersion));
        Assert.Equal(StockDocumentStatus.Posted, (await a.Stock.PostDocumentAsync(fx.H.Approver, doc.Id)).Status);
    }

    [Fact]
    public async Task R22_InspectedLineCannotChangeItem_ButLoweringToTheAcceptedQuantityStillPosts()
    {
        using var fx = await SetupAsync();
        var insp = Inspections(fx.S, fx.H);
        await fx.S.Stock.SetItemRequiresQcAsync(fx.H.Admin, fx.Dam, true);
        var doc = await QcReceiptAsync(fx, 100, 40);
        await insp.CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban", null, [new InspectionLineInput(1, 100), new InspectionLineInput(2, 30)]));
        // Đổi vật tư của dòng đã kiểm nghiệm: phiếu nháp không cho sửa (biên bản của dòng cũ không phải căn cứ cho vật tư khác); khi ghi sổ cũng so lại vật tư từng dòng.
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => fx.S.Stock.UpdateDraftAsync(fx.H.Preparer, doc.Id, doc.RowVersion, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), "Nhập phụ gia",
            [new StockLineInput(fx.Add, 100, 5_000_000, fx.A("GRNI")), new StockLineInput(fx.Dam, 30, 1_500_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]))));
        Assert.Equal(ErrorCodes.QualityCheckRequired, await CodeOf(() => fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id)));   // dòng 2 chỉ đạt 30/40
        // Quy ước có sẵn: chỉ nhập phần đạt (sửa số lượng phiếu xuống bằng số đạt) thì ghi sổ được.
        await fx.S.Stock.UpdateDraftAsync(fx.H.Preparer, doc.Id, doc.RowVersion, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), "Nhập phụ gia",
            [new StockLineInput(fx.Add, 100, 5_000_000, fx.A("GRNI")), new StockLineInput(fx.Add, 30, 1_500_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]));
        Assert.Equal(StockDocumentStatus.Posted, (await fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id)).Status);
    }

    [Fact]
    public async Task R22_TwoSessionsCreatingAtOnce_OnlyOneInspectionStands()
    {
        using var fx = await SetupAsync();
        var doc = await QcReceiptAsync(fx, 100);
        using var a = fx.H.NewScope();
        using var b = fx.H.NewScope();
        var results = await Task.WhenAll(
            Record(() => Inspections(a, fx.H).CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban A", null, [new InspectionLineInput(1, 100)], doc.RowVersion))),
            Record(() => Inspections(b, fx.H).CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban B", null, [new InspectionLineInput(1, 0)], doc.RowVersion))));
        Assert.Single(results, r => r is null);
        Assert.Single(results, r => r is ErrorCodes.DuplicateSource or ErrorCodes.ConcurrencyConflict);
        using var v = fx.H.NewScope();
        Assert.Single(v.Db.GoodsInspections.Where(i => i.StockDocumentId == doc.Id && !i.IsCancelled));

        static async Task<string?> Record(Func<Task> act)
        {
            try { await act(); return null; }
            catch (DomainException ex) { return ex.Code; }
        }
    }

    [Fact]
    public async Task R22_PermissionsAndCompany_AreCheckedOnTheServer()
    {
        using var fx = await SetupAsync();
        var insp = Inspections(fx.S, fx.H);
        var doc = await QcReceiptAsync(fx, 100);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => insp.CreateAsync(fx.H.Auditor, new InspectionInput(doc.Id, D(3, 3), "Ban", null, [new InspectionLineInput(1, 100)]))));
        // Người dùng chuyển sang công ty khác: mã phiếu của công ty cũ không tồn tại ở công ty này.
        await fx.H.UseBareCompanyAsync("R22B", fx.H.RegimeVersionId, new DateOnly(2026, 1, 1));
        using var other = fx.H.NewScope();
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => Inspections(other, fx.H).CreateAsync(fx.H.Preparer, new InspectionInput(doc.Id, D(3, 3), "Ban", null, [new InspectionLineInput(1, 100)]))));
    }

    [Fact]
    public async Task R22_ItemsWithoutQc_StillPostWithoutAnyInspection()
    {
        using var fx = await SetupAsync();
        var doc = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 2), D(3, 2), "Nhập phụ gia",
            [new StockLineInput(fx.Add, 100, 5_000_000, fx.A("GRNI"))], PartnerId: fx.H.Partner["NCC01"]));
        Assert.Equal(StockDocumentStatus.Posted, (await fx.S.Stock.PostDocumentAsync(fx.H.Approver, doc.Id)).Status);
    }
}
