using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

/// <summary>Một dòng phiếu kho có thể gắn vào hóa đơn trả hàng. <c>ForThisLine</c>: phiếu được lập từ chính dòng hóa đơn gốc này.</summary>
public sealed record ReturnStockLine(Guid DocumentId, string Number, int LineNo, DateOnly PostingDate, StockDocumentStatus Status, string WarehouseCode, decimal Quantity, decimal? Value, string Description, bool ForThisLine);

/// <summary>Một dòng của hóa đơn gốc với phần đã trả, đang chờ và còn được trả (theo số lượng kho).</summary>
/// <param name="Lots">Hàng theo dõi lô, số sê-ri: phần còn trả được của từng lô theo phiếu kho gốc (trả nhà cung cấp: không quá tồn của lô ở kho), để chọn lô khi lập phiếu trả; hàng thường là null.</param>
public sealed record ReturnLineOption(int LineNo, Guid? ItemId, string? ItemCode, string? ItemName, string? Unit, string? Description, string? StockNumber, string? WarehouseCode, decimal UnitPrice, decimal Amount,
    decimal? Quantity, decimal Returned, decimal Pending, decimal Remaining, IReadOnlyList<ReturnStockLine> StockLines, bool TracksLot = false, bool TracksSerial = false, IReadOnlyList<LotPick>? Lots = null);

public sealed partial class InvoiceService
{
    /// <summary>
    /// Các dòng của hóa đơn gốc kèm các dòng phiếu kho trả hàng chưa dùng, để người dùng chọn đúng CẶP dòng hóa đơn – dòng phiếu (LT26) thay vì gõ số dòng.
    /// Phiếu đã lập từ một dòng gốc khác thì không đưa vào, dù cùng mã hàng.
    /// </summary>
    public async Task<IReadOnlyList<ReturnLineOption>> ReturnOptionsAsync(SessionContext ctx, Guid invoiceId)
    {
        ctx.Require(Permissions.VoucherView);
        var inv = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId)
                  ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn gốc không tồn tại.");
        var purchase = inv.Kind == InvoiceKind.Purchase;
        var type = purchase ? StockDocumentType.Issue : StockDocumentType.Receipt;
        var itemIds = inv.Lines.Where(l => l.ItemId != null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == ctx.CompanyId).ToDictionaryAsync(w => w.Id, w => w.Code);
        var sourceIds = inv.Lines.Where(l => l.StockDocumentId != null).Select(l => l.StockDocumentId!.Value).Distinct().ToList();
        var sources = await db.StockDocuments.AsNoTracking().Where(d => sourceIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => new { d.Number, d.WarehouseId });
        var free = await (from l in db.StockDocumentLines.AsNoTracking() join d in db.StockDocuments.AsNoTracking() on l.DocumentId equals d.Id
                          where d.CompanyId == ctx.CompanyId && d.Type == type && d.PartnerId == inv.PartnerId && itemIds.Contains(l.ItemId)
                                && (d.Status == StockDocumentStatus.Draft || purchase && d.Status == StockDocumentStatus.Posted)
                                && (l.SourceInvoiceId == inv.Id || l.SourceInvoiceId == null && l.OrderId == null)
                                && !db.CommercialInvoiceLines.Any(x => x.StockDocumentId == d.Id && x.StockLineNo == l.LineNo
                                    && db.CommercialInvoices.Any(i => i.Id == x.InvoiceId && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted)))
                          select new { d.Id, d.Number, d.PostingDate, d.Status, d.WarehouseId, d.Description, l.LineNo, l.ItemId, l.Quantity, l.Amount, l.SourceInvoiceId, l.SourceInvoiceLineNo }).ToListAsync();
        var posted = await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                            where i.AdjustsInvoiceId == inv.Id && i.Purpose == InvoicePurpose.Return && i.Status == InvoiceStatus.Posted
                            select new { l.AdjustsLineNo, l.StockQuantity }).AsNoTracking().ToListAsync();
        var result = new List<ReturnLineOption>();
        foreach (var l in inv.Lines.OrderBy(x => x.LineNo))
        {
            var item = l.ItemId is { } id ? items.GetValueOrDefault(id) : null;
            var source = l.StockDocumentId is { } sid ? sources.GetValueOrDefault(sid) : null;
            var returned = posted.Where(p => p.AdjustsLineNo == l.LineNo).Sum(p => p.StockQuantity ?? 0);
            var used = source is null ? 0 : await SalesApprovalService.ReturnUsedAsync(db, inv.Id, l.LineNo);
            // T11: lô còn trả được theo dòng sổ của phiếu gốc, cùng cách tính lúc lập phiếu trả (chỉ hàng theo dõi lô, số sê-ri).
            var lots = source is null || item is null || !(item.TracksLot || item.TracksSerial) || l.StockLineNo is not { } stockLineNo ? null
                : await stock.ReturnableLotsAsync(ctx.CompanyId, item.Id, await stock.SourceMovementIdsAsync(ctx.CompanyId, l.StockDocumentId!.Value, stockLineNo, item.Id),
                    purchase ? await PurchaseReturnedLotsAsync(ctx.CompanyId, inv.Id, l.LineNo) : await ReturnedLotsAsync(ctx.CompanyId, l.StockDocumentId!.Value, stockLineNo),
                    purchase ? source.WarehouseId : null);
            result.Add(new ReturnLineOption(l.LineNo, l.ItemId, item?.Code, item?.Name, item?.Unit, l.Description, source?.Number, source is null ? null : warehouses.GetValueOrDefault(source.WarehouseId), l.UnitPrice, l.Amount,
                source is null ? null : l.StockQuantity, returned, used - returned, source is null ? 0 : (l.StockQuantity ?? 0) - used,
                source is null ? [] : free.Where(f => f.ItemId == l.ItemId && (f.SourceInvoiceId is null || f.SourceInvoiceLineNo == l.LineNo)).OrderByDescending(f => f.SourceInvoiceId is not null).ThenBy(f => f.PostingDate).ThenBy(f => f.Number).ThenBy(f => f.LineNo)
                    .Select(f => new ReturnStockLine(f.Id, f.Number, f.LineNo, f.PostingDate, f.Status, warehouses.GetValueOrDefault(f.WarehouseId, ""), f.Quantity, f.Amount, f.Description, f.SourceInvoiceId is not null)).ToList(),
                item?.TracksLot ?? false, item?.TracksSerial ?? false, lots));
        }
        return result;
    }
}
