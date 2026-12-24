using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

/// <summary>Một dòng phiếu kho còn lập được hóa đơn, kèm mọi thông tin đã biết để người lập không phải nhập lại.</summary>
public sealed record InvoiceSource(Guid StockDocumentId, string StockDocumentNumber, DateOnly PostingDate, bool IsDraft, int LineNo, Guid ItemId, string ItemCode, string ItemName, string Unit,
    decimal Quantity, decimal InvoicedQuantity, decimal RemainingQuantity, bool CanSplit, bool TracksDryness, decimal? Bdmt, bool CanUseBdmt,
    Guid? PartnerId, string? PartnerCode, string? PartnerName, decimal? DefaultVatRate,
    Guid? OrderId, string? OrderNumber, int? OrderLineNo, string? OrderCurrency, decimal? OrderUnitPrice, PricingBasis? OrderBasis, decimal? OrderVatRate, decimal? OrderDiscountPercent, string? OrderDescription);

public sealed partial class InvoiceService
{
    private sealed record OpenStockLine(Guid DocumentId, string Number, DateOnly PostingDate, StockDocumentStatus Status, Guid? PartnerId, int LineNo, Guid ItemId, string ItemCode, string ItemName, string Unit,
        bool TracksDryness, decimal? DefaultVatRate, decimal Quantity, decimal Invoiced, decimal? Bdmt, Guid? OrderId, int? OrderLineNo)
    {
        public decimal Remaining => Quantity - Invoiced;
    }

    /// <summary>
    /// Stock lines not yet (fully) invoiced: for purchases, receipts carried on GRNI (hàng về chưa có hóa đơn);
    /// for sales, deliveries not yet invoiced (đối chiếu xuất bán ↔ hóa đơn).
    /// </summary>
    public async Task<IReadOnlyList<UninvoicedLine>> UninvoicedAsync(SessionContext ctx, InvoiceKind kind, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        return (await OpenStockLinesAsync(ctx.CompanyId, kind, asOf, includeDrafts: false))
            .Select(l => new UninvoicedLine(l.DocumentId, l.Number, l.PostingDate, l.LineNo, l.ItemId, l.ItemCode, l.Quantity, l.Invoiced, l.Bdmt, l.PartnerId, l.Remaining)).ToList();
    }

    /// <summary>
    /// Nguồn để lập hóa đơn: các dòng của <see cref="UninvoicedAsync"/> và (chiều mua) phiếu nhập còn nháp, kèm đối tượng, đơn vị, phép đo đang hiệu lực và điều khoản của dòng đơn.
    /// Chỉ gợi ý để điền sẵn; khi lập và khi ghi sổ máy chủ vẫn kiểm tra lại số còn lại, đối tượng và phép đo.
    /// </summary>
    public async Task<IReadOnlyList<InvoiceSource>> SourcesAsync(SessionContext ctx, InvoiceKind kind, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var lines = await OpenStockLinesAsync(ctx.CompanyId, kind, asOf, includeDrafts: kind == InvoiceKind.Purchase);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).Select(p => new { p.Id, p.Code, p.Name }).ToDictionaryAsync(p => p.Id);
        var orderLines = lines.All(l => l.OrderId is null) ? [] : (await (from ol in db.TradeOrderLines.AsNoTracking()
                join o in db.TradeOrders on ol.OrderId equals o.Id
                where o.CompanyId == ctx.CompanyId && o.Kind == kind && o.Status != OrderStatus.Draft && o.Status != OrderStatus.Cancelled
                select new { o.Id, o.Number, o.Currency, Line = ol }).ToListAsync()).ToDictionary(x => (x.Id, x.Line.LineNo));
        return lines.Select(l =>
        {
            var partner = l.PartnerId is { } pid ? partners.GetValueOrDefault(pid) : null;
            var order = l.OrderId is { } oid && l.OrderLineNo is { } oln ? orderLines.GetValueOrDefault((oid, oln)) : null;
            return new InvoiceSource(l.DocumentId, l.Number, l.PostingDate, l.Status == StockDocumentStatus.Draft, l.LineNo, l.ItemId, l.ItemCode, l.ItemName, l.Unit,
                l.Quantity, l.Invoiced, l.Remaining,
                CanSplit: kind == InvoiceKind.Sales || l.Status == StockDocumentStatus.Posted,   // phiếu nhập còn nháp thì hóa đơn mua phải trọn dòng (PostDraftReceiptsAsync)
                l.TracksDryness, l.Bdmt, CanUseBdmt: l is { TracksDryness: true, Bdmt: not null, Invoiced: 0 },
                l.PartnerId, partner?.Code, partner?.Name, l.DefaultVatRate,
                order?.Id, order?.Number, order?.Line.LineNo, order?.Currency, order?.Line.UnitPrice, order?.Line.Basis, order?.Line.VatRate, order?.Line.DiscountPercent, order?.Line.Description);
        }).ToList();
    }

    /// <summary>Gom số đã lập và phép đo hiệu lực trong một lần đọc cho mỗi loại, thay vì hai truy vấn cho mỗi dòng.</summary>
    private async Task<List<OpenStockLine>> OpenStockLinesAsync(Guid companyId, InvoiceKind kind, DateOnly asOf, bool includeDrafts)
    {
        var type = kind == InvoiceKind.Purchase ? StockDocumentType.Receipt : StockDocumentType.Issue;
        var docs = db.StockDocuments.Where(d => d.CompanyId == companyId && d.Type == type && d.ReversesDocumentId == null
                                                && (d.Status == StockDocumentStatus.Posted && d.PostingDate <= asOf || includeDrafts && d.Status == StockDocumentStatus.Draft)
                                                && !db.ProductionOrderIssues.Any(p => p.StockDocumentId == d.Id)      // nguyên liệu xuất cho lệnh sản xuất không phải hàng bán
                                                && !db.AssetRepairMaterials.Any(m => m.StockDocumentId == d.Id));     // phụ tùng sửa chữa tài sản cũng vậy
        var grni = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == "GRNI").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        // Phiếu trả hàng (SourceInvoiceId) thuộc hóa đơn điều chỉnh, không lập hóa đơn thường.
        var rows = await (from d in docs
                          join l in db.StockDocumentLines on d.Id equals l.DocumentId
                          join i in db.Items on l.ItemId equals i.Id
                          where l.SourceInvoiceId == null
                          select new { d.Id, d.Number, d.PostingDate, d.Status, d.PartnerId, l.LineNo, l.Quantity, l.CounterAccountId, l.OrderId, l.OrderLineNo,
                              ItemId = i.Id, i.Code, i.Name, i.Unit, i.TracksDryness, i.DefaultVatRate }).AsNoTracking().ToListAsync();
        var lines = rows.Where(l => kind == InvoiceKind.Purchase ? l.Status == StockDocumentStatus.Draft || l.CounterAccountId == grni : grni is null || l.CounterAccountId != grni).ToList();
        if (lines.Count == 0) return [];
        var invoiced = (await LiveInvoiceLines(companyId).Where(l => l.StockDocumentId != null && docs.Any(d => d.Id == l.StockDocumentId))
                .Select(l => new { Doc = l.StockDocumentId!.Value, LineNo = l.StockLineNo ?? 0, l.StockQuantity }).ToListAsync())
            .GroupBy(x => (x.Doc, x.LineNo)).ToDictionary(g => g.Key, g => g.Sum(x => x.StockQuantity ?? 0));
        var bdmt = (await db.StockMeasurements.AsNoTracking().Where(m => m.CompanyId == companyId && m.SupersededAt == null && docs.Any(d => d.Id == m.DocumentId))
            .Select(m => new { m.DocumentId, m.LineNo, m.Bdmt }).ToListAsync()).GroupBy(m => (m.DocumentId, m.LineNo)).ToDictionary(g => g.Key, g => g.First().Bdmt);
        return lines.Select(l => new OpenStockLine(l.Id, l.Number, l.PostingDate, l.Status, l.PartnerId, l.LineNo, l.ItemId, l.Code, l.Name, l.Unit, l.TracksDryness, l.DefaultVatRate, l.Quantity,
                invoiced.GetValueOrDefault((l.Id, l.LineNo)), bdmt.TryGetValue((l.Id, l.LineNo), out var b) ? b : null, l.OrderId, l.OrderLineNo))
            .Where(l => l.Remaining > 0).OrderBy(l => l.PostingDate).ThenBy(l => l.Number, StringComparer.Ordinal).ThenBy(l => l.LineNo).ToList();
    }
}
