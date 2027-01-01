using System.Text.Json;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Cycles;
using Hak.Domain.Inventory;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

/// <param name="InspectionRowVersion">Phiên bản biên bản lúc ghi sổ người hậu kiểm đã xem.</param>
public sealed record ReinspectionInput(Guid InspectionId, DateOnly InspectionDate, string Inspector, string? Conclusion, IReadOnlyList<InspectionLineInput> Lines, long? InspectionRowVersion = null);

/// <summary>Ảnh hưởng của phần không đạt khi hậu kiểm (chỉ để xem; không ghi gì).</summary>
/// <param name="InStock">Lượng của dòng phiếu nhập còn trong kho hôm nay (theo hàng qua chuyển kho).</param>
/// <param name="Issued">Lượng đã xuất hẳn (bán, xuất cho lệnh, xuất khác).</param>
public sealed record ReinspectionImpact(decimal Rejected, decimal InStock, decimal Issued, IReadOnlyList<string> Invoices, bool PeriodLocked, IReadOnlyList<string> Guidance);

public sealed record ReinspectionLineView(int StockLineNo, string ItemCode, string ItemName, string Unit, decimal ReceivedQty, decimal OriginalAcceptedQty, decimal AcceptedQty, string? Note, ReinspectionImpact? Impact);
public sealed record ReinspectionView(Guid Id, string Number, Guid InspectionId, string InspectionNumber, Guid StockDocumentId, string StockNumber, DateOnly PostingDate, string PartnerName,
    DateOnly InspectionDate, string Inspector, string? Conclusion, string Status, Guid CreatedBy, DateTime? DecidedAt, string? DecisionNote, long RowVersion, IReadOnlyList<ReinspectionLineView> Lines);

/// <summary>
/// ERP 22 (chị duyệt 01/01/2027): hậu kiểm hàng của phiếu nhập đã ghi sổ. Biên bản kiểm nghiệm lúc ghi sổ giữ nguyên (không hủy được khi phiếu bắt buộc kiểm tra chất lượng đã ghi sổ);
/// hậu kiểm là biên bản riêng: người lập đề nghị, người khác duyệt, lưu cả lịch sử. Không ghi Nhật ký, không đảo phiếu, không đổi số dư; phần không đạt hiện ảnh hưởng
/// (còn tồn, đã xuất, đã có hóa đơn mua, kỳ đã khóa) và hướng xử lý để người dùng lập chứng từ theo nghiệp vụ.
/// </summary>
public sealed class GoodsReinspectionService(HakDbContext db, StockService stock, AuditService audit, IClock clock)
{
    public async Task<GoodsReinspection> CreateAsync(SessionContext ctx, ReinspectionInput input)
    {
        ctx.Require(Permissions.StockDocument);
        if (string.IsNullOrWhiteSpace(input.Inspector)) throw new DomainException(ErrorCodes.ValidationFailed, "Phải ghi người hoặc ban hậu kiểm.");
        return await db.InTransactionAsync(async () =>
        {
            var bb = await db.GoodsInspections.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == input.InspectionId && i.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.NotFound, "Biên bản kiểm nghiệm không tồn tại.");
            if (bb.IsCancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Biên bản {bb.Number} đã hủy; hậu kiểm theo biên bản còn hiệu lực.");
            if (input.InspectionRowVersion is { } seen && seen != bb.RowVersion)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Biên bản {bb.Number} đã thay đổi sau khi bạn mở hậu kiểm. Tải lại rồi lập lại.");
            var doc = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstAsync(d => d.Id == bb.StockDocumentId);
            if (doc.Status != StockDocumentStatus.Posted)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} chưa ghi sổ (hoặc đã đảo): sửa biên bản kiểm nghiệm thay vì hậu kiểm.");
            if (await db.GoodsReinspections.AnyAsync(r => r.InspectionId == bb.Id && r.Status == ReinspectionStatus.Pending))
                throw new DomainException(ErrorCodes.DuplicateSource, $"Biên bản {bb.Number} đang có hậu kiểm chờ duyệt; duyệt hoặc hủy hậu kiểm đó trước.");
            // Cùng quy tắc kết quả với biên bản kiểm nghiệm: đủ từng dòng, không trùng, không âm, không vượt số nhận, không quá 4 chữ số thập phân.
            var given = GoodsInspectionService.ValidateLines(doc, new InspectionInput(doc.Id, input.InspectionDate, input.Inspector, input.Conclusion, input.Lines));
            var fy = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate <= input.InspectionDate && f.EndDate >= input.InspectionDate)
                     ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa ngày {input.InspectionDate.Vn()}.");
            var r = new GoodsReinspection
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Number = await Numbering.NextAsync(db, ctx.CompanyId, fy, "BBHK"), InspectionId = bb.Id, StockDocumentId = doc.Id,
                InspectionDate = input.InspectionDate, Inspector = input.Inspector.Trim(), Conclusion = string.IsNullOrWhiteSpace(input.Conclusion) ? null : input.Conclusion.Trim(),
                Status = ReinspectionStatus.Pending, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1,
            };
            db.GoodsReinspections.Add(r);
            foreach (var l in doc.Lines.OrderBy(x => x.LineNo))
            {
                var g = given[l.LineNo];
                db.GoodsReinspectionLines.Add(new GoodsReinspectionLine { Id = Ids.New(), ReinspectionId = r.Id, CompanyId = ctx.CompanyId, StockLineNo = l.LineNo, ItemId = l.ItemId,
                    ReceivedQty = l.Quantity, OriginalAcceptedQty = bb.Lines.FirstOrDefault(x => x.StockLineNo == l.LineNo)?.AcceptedQty ?? 0, AcceptedQty = g.AcceptedQty,
                    Note = string.IsNullOrWhiteSpace(g.Note) ? null : g.Note.Trim() });
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "goods_reinspection.create", "goods_reinspection", r.Id.ToString(), new { r.Number, inspection = bb.Number, stock = doc.Number, r.Inspector }, r.RowVersion);
            await db.SaveChangesAsync();
            return r;
        });
    }

    /// <summary>Duyệt hậu kiểm: người duyệt khác người lập. Chỉ đổi trạng thái của biên bản hậu kiểm; biên bản lúc ghi sổ, phiếu nhập, số dư giữ nguyên.</summary>
    public async Task<GoodsReinspection> ApproveAsync(SessionContext ctx, Guid id, string? note, long expectedRowVersion)
    {
        ctx.Require(Permissions.VoucherApprove);
        return await db.InTransactionAsync(async () =>
        {
            var r = await db.GoodsReinspections.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Biên bản hậu kiểm không tồn tại.");
            RowVersionCheck.Require(expectedRowVersion, r.RowVersion, $"Biên bản hậu kiểm {r.Number}");
            if (r.Status != ReinspectionStatus.Pending) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Biên bản hậu kiểm {r.Number} không còn chờ duyệt.");
            if (r.CreatedBy == ctx.UserId) throw new DomainException(ErrorCodes.SodViolation, "Người duyệt hậu kiểm phải khác người lập.");
            r.Status = ReinspectionStatus.Approved; r.DecidedAt = clock.UtcNow; r.DecidedBy = ctx.UserId; r.DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(); r.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "goods_reinspection.approve", "goods_reinspection", r.Id.ToString(), new { r.Number, note = r.DecisionNote }, r.RowVersion);
            await db.SaveChangesAsync();
            return r;
        });
    }

    /// <summary>Hủy hậu kiểm còn chờ duyệt (ghi lý do). Hậu kiểm đã duyệt là lịch sử, không hủy.</summary>
    public async Task<GoodsReinspection> CancelAsync(SessionContext ctx, Guid id, string reason, long expectedRowVersion)
    {
        ctx.Require(Permissions.StockDocument);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy hậu kiểm.");
        return await db.InTransactionAsync(async () =>
        {
            var r = await db.GoodsReinspections.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Biên bản hậu kiểm không tồn tại.");
            RowVersionCheck.Require(expectedRowVersion, r.RowVersion, $"Biên bản hậu kiểm {r.Number}");
            if (r.Status != ReinspectionStatus.Pending) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Biên bản hậu kiểm {r.Number} đã {(r.Status == ReinspectionStatus.Approved ? "duyệt, giữ làm lịch sử" : "hủy")}.");
            r.Status = ReinspectionStatus.Cancelled; r.DecidedAt = clock.UtcNow; r.DecidedBy = ctx.UserId; r.DecisionNote = reason.Trim(); r.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "goods_reinspection.cancel", "goods_reinspection", r.Id.ToString(), new { r.Number, reason }, r.RowVersion);
            await db.SaveChangesAsync();
            return r;
        });
    }

    /// <summary>Các biên bản hậu kiểm (mới nhất trước), kèm ảnh hưởng của phần không đạt tính tại <paramref name="asOf"/>. Chỉ đọc.</summary>
    public async Task<IReadOnlyList<ReinspectionView>> ListAsync(SessionContext ctx, DateOnly asOf, Guid? stockDocumentId = null)
    {
        ctx.Require(Permissions.VoucherView);
        var q = db.GoodsReinspections.AsNoTracking().Include(r => r.Lines).Where(r => r.CompanyId == ctx.CompanyId);
        if (stockDocumentId is { } sd) q = q.Where(r => r.StockDocumentId == sd);
        var list = await q.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Number).Take(ListLimits.Rows).ToListAsync();
        if (list.Count == 0) return [];
        var docIds = list.Select(r => r.StockDocumentId).Distinct().ToList();
        var docs = await db.StockDocuments.AsNoTracking().Where(d => docIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id);
        var inspIds = list.Select(r => r.InspectionId).Distinct().ToList();
        var insp = await db.GoodsInspections.AsNoTracking().Where(i => inspIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number);
        var itemIds = list.SelectMany(r => r.Lines).Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var partnerIds = docs.Values.Where(d => d.PartnerId != null).Select(d => d.PartnerId!.Value).Distinct().ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var views = new List<ReinspectionView>();
        foreach (var r in list)
        {
            var d = docs[r.StockDocumentId];
            var lines = new List<ReinspectionLineView>();
            foreach (var l in r.Lines.OrderBy(x => x.StockLineNo))
            {
                var it = items[l.ItemId];
                var impact = r.Status != ReinspectionStatus.Cancelled && l.AcceptedQty < l.ReceivedQty ? await ImpactAsync(ctx.CompanyId, d, l, it.Unit, asOf) : null;
                lines.Add(new ReinspectionLineView(l.StockLineNo, it.Code, it.Name, it.Unit, l.ReceivedQty, l.OriginalAcceptedQty, l.AcceptedQty, l.Note, impact));
            }
            views.Add(new ReinspectionView(r.Id, r.Number, r.InspectionId, insp.GetValueOrDefault(r.InspectionId, ""), d.Id, d.Number, d.PostingDate, d.PartnerId is { } p ? partners.GetValueOrDefault(p, "") : "",
                r.InspectionDate, r.Inspector, r.Conclusion, r.Status.ToString(), r.CreatedBy, r.DecidedAt, r.DecisionNote, r.RowVersion, lines));
        }
        return views;
    }

    private async Task<ReinspectionImpact> ImpactAsync(Guid companyId, StockDocument d, GoodsReinspectionLine l, string unit, DateOnly asOf)
    {
        var rejected = l.ReceivedQty - l.AcceptedQty;
        var mv = await db.StockMovements.AsNoTracking().FirstOrDefaultAsync(m => m.DocumentId == d.Id && m.LineNo == l.StockLineNo && m.Quantity > 0 && m.ReversesMovementId == null);
        var issued = mv is null ? 0 : MoneyMath.Round((await stock.IssuedFromAsync(companyId, mv.Id, asOf)).Sum(x => x.Quantity), MoneyMath.StorageScale);
        var inStock = Math.Max(0, l.ReceivedQty - issued);
        var invoices = await (from il in db.CommercialInvoiceLines.AsNoTracking() join i in db.CommercialInvoices on il.InvoiceId equals i.Id
                              where il.StockDocumentId == d.Id && il.StockLineNo == l.StockLineNo && i.Status == InvoiceStatus.Posted select i.InvoiceSeries + "/" + i.InvoiceNo).Distinct().ToListAsync();
        var locked = await db.AccountingPeriods.AsNoTracking().AnyAsync(p => p.CompanyId == companyId && p.StartDate <= d.PostingDate && p.EndDate >= d.PostingDate && p.Status == PeriodStatus.Locked);
        var guidance = new List<string>();
        var rejectInStock = Math.Min(rejected, inStock);
        if (rejectInStock > 0) guidance.Add($"Còn trong kho {inStock.Vn()} {unit}: phần không đạt {rejectInStock.Vn()} {unit} xử lý bằng phiếu xuất trả nhà cung cấp hoặc xuất hủy có biên bản.");
        if (rejected > rejectInStock) guidance.Add($"Đã xuất {issued.Vn()} {unit}: {(rejected - rejectInStock).Vn()} {unit} không đạt đã rời kho; xem nơi đã dùng và lập chứng từ điều chỉnh nếu cần.");
        if (invoices.Count > 0) guidance.Add($"Đã có hóa đơn mua {string.Join(", ", invoices)}: đề nghị nhà cung cấp lập hóa đơn điều chỉnh giảm hoặc trả hàng theo hóa đơn.");
        if (locked) guidance.Add("Kỳ của phiếu nhập đã khóa: chứng từ điều chỉnh ghi vào kỳ đang mở, không sửa kỳ đã khóa.");
        return new ReinspectionImpact(rejected, inStock, issued, invoices, locked, guidance);
    }

    /// <summary>
    /// Biên bản kiểm nghiệm là căn cứ của phiếu đã ghi sổ khi lúc ghi vật tư bắt buộc kiểm tra chất lượng (lần bật/tắt gần nhất trước lần ghi sổ, theo nhật ký) hoặc nay đang bắt buộc.
    /// Dùng để chặn hủy biên bản đó (chị duyệt 01/01/2027): muốn kiểm lại thì lập biên bản hậu kiểm.
    /// </summary>
    internal static async Task<bool> IsPostingBasisAsync(HakDbContext db, StockDocument doc)
    {
        if (doc.Status != StockDocumentStatus.Posted || doc.Type != StockDocumentType.Receipt || doc.PartnerId is null) return false;
        var itemIds = doc.Lines.Select(l => l.ItemId).Distinct().ToList();
        if (await db.Items.AsNoTracking().AnyAsync(i => itemIds.Contains(i.Id) && i.RequiresQc)) return true;
        var key = doc.Id.ToString();
        var postSeq = await db.AuditLogs.AsNoTracking().Where(a => a.CompanyId == doc.CompanyId && a.Action == "stock.post" && a.EntityId == key).Select(a => (long?)a.Seq).MaxAsync();
        if (postSeq is null) return false;
        var keys = itemIds.Select(i => i.ToString()).ToList();
        var events = await db.AuditLogs.AsNoTracking().Where(a => a.CompanyId == doc.CompanyId && a.Action == "item.requires_qc" && a.Seq < postSeq && keys.Contains(a.EntityId!))
            .Select(a => new { a.EntityId, a.Seq, a.DataJson }).ToListAsync();
        return events.GroupBy(e => e.EntityId).Any(g => g.OrderByDescending(e => e.Seq).First().DataJson is { } j && j.Contains("\"requires\":true", StringComparison.OrdinalIgnoreCase));
    }
}
