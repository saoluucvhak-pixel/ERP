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
        bool TracksDryness, decimal? DefaultVatRate, decimal Quantity, decimal? Amount, decimal Invoiced, decimal? Bdmt, Guid? OrderId, int? OrderLineNo)
    {
        public decimal Remaining => Quantity - Invoiced;
    }

    /// <summary>
    /// RS04: dòng phiếu kho chưa lập đủ hóa đơn TẠI NGÀY <paramref name="asOf"/>. Mua: phiếu nhập treo ở hàng về chưa có hóa đơn (GRNI); bán: phiếu xuất bán chưa có hóa đơn.
    /// Trục thời gian là ngày hạch toán: chứng từ ghi sổ sau ngày này chưa có, chứng từ đảo sau ngày này vẫn còn hiệu lực. Hóa đơn nháp không vào số lịch sử.
    /// Lượng còn lập được hôm nay nằm riêng ở <see cref="UninvoicedLine.AvailableNow"/>.
    /// </summary>
    public async Task<IReadOnlyList<UninvoicedLine>> UninvoicedAsync(SessionContext ctx, InvoiceKind kind, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var docs = SourceDocuments(ctx.CompanyId, kind).Where(d => d.PostingDate <= asOf
            && (d.Status == StockDocumentStatus.Posted
                || d.Status == StockDocumentStatus.Reversed && !db.StockDocuments.Any(r => r.ReversesDocumentId == d.Id && r.PostingDate <= asOf)));
        var lines = await SourceLinesAsync(ctx.CompanyId, kind, docs);
        if (lines.Count == 0) return [];
        // Mọi hóa đơn từng ghi sổ đến ngày báo cáo, kèm ngày bút toán đảo (nếu đã đảo).
        var booked = (await (from l in db.CommercialInvoiceLines
                             join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                             where i.CompanyId == ctx.CompanyId && i.PostingDate <= asOf && (i.Status == InvoiceStatus.Posted || i.Status == InvoiceStatus.Reversed)
                                   && l.StockDocumentId != null && docs.Any(d => d.Id == l.StockDocumentId)
                             select new { Doc = l.StockDocumentId!.Value, LineNo = l.StockLineNo ?? 0, l.StockQuantity, l.ReceiptValue, Reversed = i.Status == InvoiceStatus.Reversed,
                                 ReversedOn = db.Vouchers.Where(v => v.CompanyId == ctx.CompanyId && v.ReversesVoucherId != null && v.ReversesVoucherId == i.VoucherId).Min(v => (DateOnly?)v.PostingDate) })
                .AsNoTracking().ToListAsync()).ToLookup(x => (x.Doc, x.LineNo));
        var now = await HeldNowAsync(ctx.CompanyId, docs);
        var result = new List<UninvoicedLine>();
        foreach (var l in lines)
        {
            var key = (l.DocumentId, l.LineNo);
            var active = booked[key].Where(x => !x.Reversed || x.ReversedOn > asOf).ToList();
            var unknown = booked[key].Any(x => x.Reversed && x.ReversedOn is null);
            var quantity = active.Sum(x => x.StockQuantity ?? 0);
            if (l.Quantity - quantity <= 0 && !unknown) continue;
            decimal? value = kind == InvoiceKind.Purchase && l.Amount is { } amount ? amount - active.Sum(x => x.ReceiptValue ?? amount) : null;
            var held = now[key].ToList();
            result.Add(new UninvoicedLine(l.DocumentId, l.Number, l.PostingDate, l.LineNo, l.ItemId, l.ItemCode, l.Quantity, quantity, l.Bdmt, l.PartnerId, l.Quantity - quantity,
                l.ItemName, l.Unit, value, held.Where(x => x.Draft).Sum(x => x.Quantity ?? 0), l.Status == StockDocumentStatus.Posted ? l.Quantity - Held(held) : 0, unknown));
        }
        return result;
    }

    /// <summary>
    /// Nguồn để lập hóa đơn: các dòng phiếu đã ghi sổ còn lập được hóa đơn HÔM NAY (trừ cả hóa đơn nháp) và (chiều mua) phiếu nhập còn nháp, kèm đối tượng, đơn vị, phép đo đang hiệu lực và điều khoản của dòng đơn.
    /// Chỉ gợi ý để điền sẵn; khi lập và khi ghi sổ máy chủ vẫn kiểm tra lại số còn lại, đối tượng và phép đo.
    /// </summary>
    /// <param name="asOf">Chỉ lọc theo ngày ghi sổ của phiếu; lượng còn lại luôn là lượng hiện tại, không phải số tại ngày này.</param>
    /// <param name="editing">Hóa đơn nháp đang sửa: phần chính nó đang giữ được coi là còn lập được.</param>
    public async Task<IReadOnlyList<InvoiceSource>> SourcesAsync(SessionContext ctx, InvoiceKind kind, DateOnly asOf, Guid? editing = null)
    {
        ctx.Require(Permissions.ReportView);
        var lines = await OpenStockLinesAsync(ctx.CompanyId, kind, asOf, editing);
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

    /// <summary>Phiếu nhập mua / xuất bán có thể gắn hóa đơn, chưa xét trạng thái và ngày.</summary>
    private IQueryable<StockDocument> SourceDocuments(Guid companyId, InvoiceKind kind)
    {
        var type = kind == InvoiceKind.Purchase ? StockDocumentType.Receipt : StockDocumentType.Issue;
        return db.StockDocuments.Where(d => d.CompanyId == companyId && d.Type == type && d.ReversesDocumentId == null
                                            && !db.ProductionOrderIssues.Any(p => p.StockDocumentId == d.Id)      // nguyên liệu xuất cho lệnh sản xuất không phải hàng bán
                                            && !db.AssetRepairMaterials.Any(m => m.StockDocumentId == d.Id));     // phụ tùng sửa chữa tài sản cũng vậy
    }

    /// <summary>Các dòng của phiếu nguồn kèm phép đo đang hiệu lực; chưa tính số đã lập hóa đơn.</summary>
    private async Task<List<OpenStockLine>> SourceLinesAsync(Guid companyId, InvoiceKind kind, IQueryable<StockDocument> docs)
    {
        var grni = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == "GRNI").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        // Phiếu trả hàng (SourceInvoiceId) thuộc hóa đơn điều chỉnh, không lập hóa đơn thường.
        var rows = await (from d in docs
                          join l in db.StockDocumentLines on d.Id equals l.DocumentId
                          join i in db.Items on l.ItemId equals i.Id
                          where l.SourceInvoiceId == null
                          select new { d.Id, d.Number, d.PostingDate, d.Status, d.PartnerId, l.LineNo, l.Quantity, l.Amount, l.CounterAccountId, l.OrderId, l.OrderLineNo,
                              ItemId = i.Id, i.Code, i.Name, i.Unit, i.TracksDryness, i.DefaultVatRate }).AsNoTracking().ToListAsync();
        var lines = rows.Where(l => kind == InvoiceKind.Purchase ? l.Status == StockDocumentStatus.Draft || l.CounterAccountId == grni : grni is null || l.CounterAccountId != grni).ToList();
        if (lines.Count == 0) return [];
        var bdmt = (await db.StockMeasurements.AsNoTracking().Where(m => m.CompanyId == companyId && m.SupersededAt == null && docs.Any(d => d.Id == m.DocumentId))
            .Select(m => new { m.DocumentId, m.LineNo, m.Bdmt }).ToListAsync()).GroupBy(m => (m.DocumentId, m.LineNo)).ToDictionary(g => g.Key, g => g.First().Bdmt);
        return lines.Select(l => new OpenStockLine(l.Id, l.Number, l.PostingDate, l.Status, l.PartnerId, l.LineNo, l.ItemId, l.Code, l.Name, l.Unit, l.TracksDryness, l.DefaultVatRate, l.Quantity, l.Amount,
                0, bdmt.TryGetValue((l.Id, l.LineNo), out var b) ? b : null, l.OrderId, l.OrderLineNo))
            .OrderBy(l => l.PostingDate).ThenBy(l => l.Number, StringComparer.Ordinal).ThenBy(l => l.LineNo).ToList();
    }

    private async Task<ILookup<(Guid, int), HoldRow>> HeldNowAsync(Guid companyId, IQueryable<StockDocument> docs, Guid? except = null, Guid? alsoExcept = null)
        => (await LiveInvoiceLines(companyId, except, alsoExcept).Where(l => docs.Any(d => d.Id == l.Doc)).ToListAsync()).ToLookup(x => (x.Doc, x.LineNo));

    /// <summary>Dòng còn lập được hóa đơn hôm nay. Gom số đã lập và phép đo trong một lần đọc cho mỗi loại, thay vì hai truy vấn cho mỗi dòng.</summary>
    private async Task<List<OpenStockLine>> OpenStockLinesAsync(Guid companyId, InvoiceKind kind, DateOnly asOf, Guid? editing)
    {
        var drafts = kind == InvoiceKind.Purchase;
        var docs = SourceDocuments(companyId, kind).Where(d => d.Status == StockDocumentStatus.Posted && d.PostingDate <= asOf || drafts && d.Status == StockDocumentStatus.Draft);
        var lines = await SourceLinesAsync(companyId, kind, docs);
        if (lines.Count == 0) return [];
        // Đang sửa nháp thay thế thì phần hóa đơn gốc giữ cũng dùng được, vì gốc bị đảo ngay khi bản thay thế ghi sổ.
        var original = editing is null ? null : await db.CommercialInvoices.Where(i => i.Id == editing && i.CompanyId == companyId).Select(i => i.ReplacesInvoiceId).FirstOrDefaultAsync();
        var held = await HeldNowAsync(companyId, docs, editing, original);
        return lines.Select(l => l with { Invoiced = Held(held[(l.DocumentId, l.LineNo)]) }).Where(l => l.Remaining > 0).ToList();
    }
}
