using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Cycles;
using Hak.Domain.Inventory;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

/// <summary>Kết quả một dòng phiếu nhập. <c>ItemId</c>, <c>ReceivedQty</c>: vật tư và số lượng nhận của dòng người kiểm nghiệm đã xem (gửi thì máy chủ so với phiếu hiện tại).</summary>
public sealed record InspectionLineInput(int StockLineNo, decimal AcceptedQty, string? Note = null, Guid? ItemId = null, decimal? ReceivedQty = null);
/// <summary>
/// Biên bản kiểm nghiệm (ERP 22). <c>Lines</c> phải có đúng một kết quả cho mỗi dòng phiếu: 0 là không đạt, nhỏ hơn số nhận là đạt một phần. Danh sách rỗng không còn ngầm hiểu
/// là đạt toàn bộ: muốn xác nhận đạt toàn bộ mà không kê từng dòng thì gửi <c>ConfirmAllAccepted = true</c> kèm <c>StockDocumentRowVersion</c> của phiếu đã xem.
/// <c>StockDocumentRowVersion</c>: phiên bản phiếu nhập người kiểm nghiệm đã xem; khác phiếu hiện tại thì từ chối, bắt tải lại.
/// </summary>
public sealed record InspectionInput(Guid StockDocumentId, DateOnly InspectionDate, string Inspector, string? Conclusion, IReadOnlyList<InspectionLineInput>? Lines = null,
    long? StockDocumentRowVersion = null, bool ConfirmAllAccepted = false);

public sealed record InspectionLineView(int StockLineNo, string ItemCode, string ItemName, string Unit, decimal ReceivedQty, decimal AcceptedQty, decimal RejectedQty, string? Note);
public sealed record InspectionView(Guid Id, string Number, DateOnly InspectionDate, string Inspector, string? Conclusion, IReadOnlyList<InspectionLineView> Lines);
public sealed record ReceiptInspectionRow(Guid StockDocumentId, string StockNumber, DateOnly DocumentDate, string Status, Guid? PartnerId, string PartnerName, string Description,
    decimal TotalQty, InspectionView? Inspection);

/// <summary>Biên bản kiểm nghiệm cho phiếu nhập kho (chu trình cung ứng). Không ghi Nhật ký; mỗi phiếu nhập có tối đa một biên bản còn hiệu lực.</summary>
public sealed class GoodsInspectionService(HakDbContext db, AuditService audit, IClock clock)
{
    public async Task<GoodsInspection> CreateAsync(SessionContext ctx, InspectionInput input)
    {
        ctx.Require(Permissions.StockDocument);
        if (string.IsNullOrWhiteSpace(input.Inspector)) throw new DomainException(ErrorCodes.ValidationFailed, "Phải ghi người hoặc ban kiểm nghiệm.");
        return await db.InTransactionAsync(async () =>
        {
            var doc = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == input.StockDocumentId && d.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu nhập kho không tồn tại.");
            if (doc.Type != StockDocumentType.Receipt) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ kiểm nghiệm phiếu nhập kho.");
            if (doc.Status is StockDocumentStatus.Cancelled or StockDocumentStatus.Reversed)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} đã {(doc.Status == StockDocumentStatus.Cancelled ? "hủy" : "đảo")}.");
            if (await db.GoodsInspections.AnyAsync(i => i.StockDocumentId == doc.Id && !i.IsCancelled))
                throw new DomainException(ErrorCodes.DuplicateSource, $"Phiếu {doc.Number} đã có biên bản kiểm nghiệm; hủy biên bản cũ để lập lại.");
            var given = ValidateLines(doc, input);
            var fy = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate <= input.InspectionDate && f.EndDate >= input.InspectionDate)
                     ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa ngày {input.InspectionDate.Vn()}.");
            var bb = new GoodsInspection
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Number = await NextNumberAsync(ctx.CompanyId, fy), StockDocumentId = doc.Id, PartnerId = doc.PartnerId,
                InspectionDate = input.InspectionDate, Inspector = input.Inspector.Trim(), Conclusion = string.IsNullOrWhiteSpace(input.Conclusion) ? null : input.Conclusion.Trim(),
                CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1,
            };
            db.GoodsInspections.Add(bb);
            foreach (var l in doc.Lines.OrderBy(x => x.LineNo))   // ValidateLines: mỗi dòng có kết quả, trừ khi người kiểm nghiệm xác nhận đạt toàn bộ
            {
                given.TryGetValue(l.LineNo, out var g);
                db.GoodsInspectionLines.Add(new GoodsInspectionLine { Id = Ids.New(), InspectionId = bb.Id, CompanyId = ctx.CompanyId, StockLineNo = l.LineNo, ItemId = l.ItemId,
                    ReceivedQty = l.Quantity, AcceptedQty = g?.AcceptedQty ?? l.Quantity, Note = string.IsNullOrWhiteSpace(g?.Note) ? null : g!.Note!.Trim() });
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "goods_inspection.create", "goods_inspection", bb.Id.ToString(),
                new { bb.Number, stock = doc.Number, stockRowVersion = doc.RowVersion, bb.Inspector, confirmAll = input.ConfirmAllAccepted }, bb.RowVersion);
            await db.SaveChangesAsync();
            return bb;
        });
    }

    public async Task<GoodsInspection> CancelAsync(SessionContext ctx, Guid id, string reason)
    {
        ctx.Require(Permissions.StockDocument);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy biên bản.");
        return await db.InTransactionAsync(async () =>
        {
            var bb = await db.GoodsInspections.FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Biên bản không tồn tại.");
            if (bb.IsCancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, "Biên bản đã hủy.");
            // ERP 22 (chị duyệt 01/01/2027): biên bản là căn cứ của phiếu bắt buộc kiểm tra chất lượng đã ghi sổ thì giữ nguyên; kiểm lại bằng biên bản hậu kiểm có duyệt.
            var doc = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstAsync(d => d.Id == bb.StockDocumentId);
            if (await GoodsReinspectionService.IsPostingBasisAsync(db, doc))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} đã ghi sổ với biên bản {bb.Number} làm căn cứ kiểm tra chất lượng; không hủy biên bản này. Muốn kiểm lại thì lập biên bản hậu kiểm.");
            bb.IsCancelled = true; bb.CancelReason = reason.Trim(); bb.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "goods_inspection.cancel", "goods_inspection", bb.Id.ToString(), new { bb.Number, reason }, bb.RowVersion);
            await db.SaveChangesAsync();
            return bb;
        });
    }

    /// <summary>Phiếu nhập kho (không hủy, không đảo) kèm biên bản kiểm nghiệm còn hiệu lực, mới nhất trước, tối đa <see cref="ListLimits.Rows"/> phiếu (sau khi lọc).</summary>
    public async Task<IReadOnlyList<ReceiptInspectionRow>> ReceiptsAsync(SessionContext ctx, bool onlyPending = false)
    {
        ctx.Require(Permissions.VoucherView);
        var q = db.StockDocuments.AsNoTracking().Include(d => d.Lines)
            .Where(d => d.CompanyId == ctx.CompanyId && d.Type == StockDocumentType.Receipt && d.Status != StockDocumentStatus.Cancelled && d.Status != StockDocumentStatus.Reversed);
        // "Chờ kiểm nghiệm" lọc ở cơ sở dữ liệu trước giới hạn: phiếu cũ chưa kiểm nghiệm không bị các phiếu mới đã kiểm nghiệm che mất.
        if (onlyPending) q = q.Where(d => !db.GoodsInspections.Any(i => i.StockDocumentId == d.Id && !i.IsCancelled));
        var docs = await q.OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.Number).ThenBy(d => d.Id).Take(ListLimits.Rows).ToListAsync();
        var ids = docs.Select(d => d.Id).ToList();
        var bbs = await db.GoodsInspections.AsNoTracking().Include(i => i.Lines).Where(i => ids.Contains(i.StockDocumentId) && !i.IsCancelled).ToListAsync();
        // N3: chỉ nạp vật tư của các biên bản và nhà cung cấp của các phiếu trong danh sách.
        var itemIds = bbs.SelectMany(i => i.Lines).Select(l => l.ItemId).Distinct().ToList();
        var partnerIds = docs.Where(d => d.PartnerId != null).Select(d => d.PartnerId!.Value).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var rows = docs.Select(d =>
        {
            var bb = bbs.FirstOrDefault(i => i.StockDocumentId == d.Id);
            var view = bb is null ? null : new InspectionView(bb.Id, bb.Number, bb.InspectionDate, bb.Inspector, bb.Conclusion, bb.Lines.OrderBy(l => l.StockLineNo)
                .Select(l => new InspectionLineView(l.StockLineNo, items[l.ItemId].Code, items[l.ItemId].Name, items[l.ItemId].Unit, l.ReceivedQty, l.AcceptedQty, l.ReceivedQty - l.AcceptedQty, l.Note)).ToList());
            return new ReceiptInspectionRow(d.Id, d.Number, d.DocumentDate, d.Status.ToString(), d.PartnerId, d.PartnerId is { } p ? partners[p].Name : "", d.Description, d.Lines.Sum(l => l.Quantity), view);
        });
        return (onlyPending ? rows.Where(r => r.Inspection is null) : rows).ToList();
    }

    /// <summary>
    /// ERP 22: kết quả gửi lên phải khớp phiếu đang có (phiên bản, dòng, vật tư, số nhận) và đủ từng dòng. Không gửi dòng nào chỉ được khi người kiểm nghiệm xác nhận rõ đạt toàn bộ
    /// cho đúng phiên bản phiếu đã xem; lỗi tải, dữ liệu cũ hay ô để trống ở màn hình không bao giờ thành "đạt 100%".
    /// </summary>
    internal static Dictionary<int, InspectionLineInput> ValidateLines(StockDocument doc, InspectionInput input)
    {
        if (input.StockDocumentRowVersion is { } seen && seen != doc.RowVersion)
            throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Phiếu {doc.Number} đã thay đổi sau khi bạn mở biên bản (phiên bản {doc.RowVersion}, bạn đang xem phiên bản {seen}). Tải lại dòng phiếu rồi kiểm nghiệm lại.");
        var lines = input.Lines ?? [];
        if (doc.Lines.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Phiếu {doc.Number} không có dòng nào để kiểm nghiệm.");
        if (lines.Count == 0 && !input.ConfirmAllAccepted)
            throw new DomainException(ErrorCodes.ValidationFailed, "Biên bản chưa có kết quả kiểm nghiệm: nhập số lượng đạt cho từng dòng (0 là không đạt), hoặc xác nhận đạt toàn bộ sau khi xem đủ các dòng.");
        if (input.ConfirmAllAccepted && input.StockDocumentRowVersion is null)
            throw new DomainException(ErrorCodes.ValidationFailed, "Xác nhận đạt toàn bộ phải kèm phiên bản phiếu nhập đã xem.");
        var duplicate = lines.GroupBy(l => l.StockLineNo).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {duplicate.Key} có {duplicate.Count()} kết quả; mỗi dòng phiếu chỉ một kết quả.");
        var given = lines.ToDictionary(l => l.StockLineNo);
        foreach (var g in given.Values)
        {
            var line = doc.Lines.FirstOrDefault(l => l.LineNo == g.StockLineNo) ?? throw new DomainException(ErrorCodes.NotFound, $"Phiếu {doc.Number} không có dòng {g.StockLineNo}.");
            if (g.ItemId is { } item && item != line.ItemId)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Dòng {g.StockLineNo} của phiếu {doc.Number} nay là vật tư khác với dòng bạn đã xem. Tải lại dòng phiếu rồi kiểm nghiệm lại.");
            if (g.ReceivedQty is { } received && received != line.Quantity)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Dòng {g.StockLineNo} của phiếu {doc.Number} nay nhận {line.Quantity}, bạn đã xem {received}. Tải lại dòng phiếu rồi kiểm nghiệm lại.");
            if (g.AcceptedQty < 0 || g.AcceptedQty > line.Quantity)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {g.StockLineNo}: số lượng đạt phải từ 0 đến số lượng nhận {line.Quantity}.");
            if (!MoneyMath.HasAtMostDecimals(g.AcceptedQty, MoneyMath.StorageScale))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {g.StockLineNo}: số lượng đạt tối đa {MoneyMath.StorageScale} chữ số thập phân.");
            if (input.ConfirmAllAccepted && g.AcceptedQty != line.Quantity)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {g.StockLineNo}: đã chọn xác nhận đạt toàn bộ nhưng số lượng đạt {g.AcceptedQty} khác số nhận {line.Quantity}.");
        }
        if (!input.ConfirmAllAccepted)
        {
            var missing = doc.Lines.Where(l => !given.ContainsKey(l.LineNo)).Select(l => l.LineNo).OrderBy(n => n).ToList();
            if (missing.Count > 0)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Chưa có kết quả kiểm nghiệm của dòng {string.Join(", ", missing)}: nhập số lượng đạt cho từng dòng (0 là không đạt).");
        }
        return given;
    }

    private Task<string> NextNumberAsync(Guid companyId, FiscalYear fy) => Numbering.NextAsync(db, companyId, fy, "BBKN");
}
