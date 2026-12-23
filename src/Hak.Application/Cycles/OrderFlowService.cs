using Hak.Application.Security;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

/// <summary>Một trục trạng thái của đơn: Approval (duyệt) / Fulfilment (thực hiện) / Invoicing (hóa đơn) / Payment (tiền). State: None, Partial, Full, NA, Closed.</summary>
public sealed record FlowAxis(string Axis, string State, string Label, string Detail);

/// <param name="Screen">Khóa màn hình của ứng dụng để đi tới chứng từ.</param>
/// <param name="OpenType">Loại hồ sơ mà màn đích mở được theo ID (stockDocument, invoice, voucher, order); cùng <paramref name="OpenId"/> để mở đúng hồ sơ thay vì chỉ mở màn hình.</param>
public sealed record FlowDocument(string Kind, Guid Id, string Number, string Status, DateOnly? Date, decimal? Quantity, decimal? Amount, string Screen, string? OpenType = null, Guid? OpenId = null);

public sealed record FlowNextAction(string Code, string Label, string Screen, Guid OwnerId, string OwnerName, DateOnly? Due);

public sealed record OrderFlow(Guid OrderId, string Number, string Kind, string Status, Guid PartnerId, string PartnerName, IReadOnlyList<FlowAxis> Axes,
    IReadOnlyList<FlowDocument> Documents, FlowNextAction? Next);

/// <param name="Total">Tổng số đơn còn việc (trước phân trang).</param>
public sealed record WorklistPage(IReadOnlyList<WorklistRow> Items, int Total, bool HasMore);

public sealed record WorklistRow(Guid OrderId, string Number, string Kind, string PartnerName, string ActionCode, string Action, string Screen, Guid OwnerId, string OwnerName,
    DateOnly? Due, int AgeDays, bool Overdue);

/// <summary>
/// Hồ sơ chu trình của một đơn (Đợt 4): bốn trục trạng thái độc lập — duyệt, thực hiện (giao / nhận), hóa đơn, tiền — cộng danh sách chứng từ liên quan để đi từ đơn xuống phiếu kho,
/// hóa đơn, bút toán, phân bổ tiền và quay lại; và hành động kế tiếp có người phụ trách (người xác nhận đơn, không có thì người lập) cùng hạn xử lý.
/// Chỉ đọc từ dữ liệu sẵn có (tiến độ đơn, phiếu kho, hóa đơn, phân bổ): không lưu trạng thái riêng nên không bao giờ lệch sổ.
/// </summary>
public sealed class OrderFlowService(HakDbContext db, OrderService orders, IClock clock)
{
    public async Task<OrderFlow> FlowAsync(SessionContext ctx, Guid orderId)
    {
        ctx.Require(Permissions.ReportView);
        var order = await db.TradeOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId && o.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Đơn hàng không tồn tại.");
        var names = await UserNamesAsync(ctx.CompanyId, [order.CreatedBy, order.ConfirmedBy ?? order.CreatedBy]);
        var f = await orders.FulfilmentAsync(ctx, order.Id);
        var flow = Build(order, f, await PartnerNamesAsync(ctx.CompanyId, [order]), await ServiceItemsAsync(ctx.CompanyId, [order]), names);
        return flow with { Documents = await DocumentsAsync(ctx, order, f) };
    }

    /// <summary>
    /// Việc cần làm theo đơn: mỗi đơn chưa xong một dòng kèm hành động kế tiếp, người phụ trách và hạn; đơn quá hạn xếp trước.
    /// Ưu tiên (quá hạn / hạn / tuổi) tính trên MỌI đơn đang mở rồi mới phân trang — không cắt "N đơn mới nhất" trước, nếu không đơn cũ quá hạn biến mất khỏi danh sách.
    /// Duyệt theo lô để không nạp cả tập vào bộ nhớ một lần.
    /// </summary>
    public async Task<WorklistPage> WorklistAsync(SessionContext ctx, InvoiceKind kind, int skip = 0, int take = 60)
    {
        ctx.Require(Permissions.ReportView);
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 200);
        var today = clock.Today();
        var rows = new List<WorklistRow>();
        const int batch = 100;
        for (var offset = 0; ; offset += batch)
        {
            var list = await db.TradeOrders.AsNoTracking().Include(o => o.Lines)
                .Where(o => o.CompanyId == ctx.CompanyId && o.Kind == kind && (o.Status == OrderStatus.Draft || o.Status == OrderStatus.Confirmed))
                .OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Number).ThenBy(o => o.Id).Skip(offset).Take(batch).ToListAsync();
            if (list.Count == 0) break;
            var names = await UserNamesAsync(ctx.CompanyId, list.SelectMany(o => new[] { o.CreatedBy, o.ConfirmedBy ?? o.CreatedBy }));
            var progress = await orders.FulfilmentsAsync(ctx, list);
            var partners = await PartnerNamesAsync(ctx.CompanyId, list);
            var services = await ServiceItemsAsync(ctx.CompanyId, list);
            foreach (var o in list)
            {
                var flow = Build(o, progress[o.Id], partners, services, names);
                if (flow.Next is not { } n) continue;
                rows.Add(new WorklistRow(o.Id, o.Number, kind.ToString(), flow.PartnerName, n.Code, n.Label, n.Screen, n.OwnerId, n.OwnerName, n.Due,
                    Math.Max(0, today.DayNumber - o.OrderDate.DayNumber), n.Due is { } d && d < today));
            }
            if (list.Count < batch) break;
        }
        var ordered = rows.OrderByDescending(r => r.Overdue).ThenBy(r => r.Due ?? DateOnly.MaxValue).ThenByDescending(r => r.AgeDays).ThenBy(r => r.Number, StringComparer.Ordinal).ThenBy(r => r.OrderId).ToList();
        return new WorklistPage(ordered.Skip(skip).Take(take).ToList(), ordered.Count, skip + take < ordered.Count);
    }

    private async Task<Dictionary<Guid, string>> PartnerNamesAsync(Guid companyId, IReadOnlyList<TradeOrder> list)
    {
        var ids = list.Select(o => o.PartnerId).Distinct().ToList();
        return await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == companyId && ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
    }

    private async Task<HashSet<Guid>> ServiceItemsAsync(Guid companyId, IReadOnlyList<TradeOrder> list)
    {
        var ids = list.SelectMany(o => o.Lines).Select(l => l.ItemId).Distinct().ToList();
        return (await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && ids.Contains(i.Id) && i.IsService).Select(i => i.Id).ToListAsync()).ToHashSet();
    }

    private static OrderFlow Build(TradeOrder order, OrderFulfilment f, IReadOnlyDictionary<Guid, string> partners, IReadOnlySet<Guid> services, IReadOnlyDictionary<Guid, string> names)
    {
        var sales = order.Kind == InvoiceKind.Sales;
        var owner = order.ConfirmedBy ?? order.CreatedBy;
        string Who(Guid id) => names.GetValueOrDefault(id, "");

        // ---- duyệt
        var approval = order.Status switch
        {
            OrderStatus.Draft => new FlowAxis("Approval", "None", "Chờ xác nhận", $"Lập bởi {Who(order.CreatedBy)}"),
            OrderStatus.Confirmed => new FlowAxis("Approval", "Full", "Đã xác nhận", $"{Who(order.ConfirmedBy ?? order.CreatedBy)} · {order.ConfirmedAt:dd/MM/yyyy}"),
            OrderStatus.Closed => new FlowAxis("Approval", "Closed", "Đã đóng", order.StatusReason ?? ""),
            _ => new FlowAxis("Approval", "Closed", "Đã hủy", order.StatusReason ?? ""),
        };

        // ---- thực hiện (hàng hóa; dịch vụ không qua kho)
        var goods = f.Lines.Where(l => !services.Contains(order.Lines.First(x => x.LineNo == l.LineNo).ItemId)).ToList();
        var ordered = goods.Sum(l => l.Ordered); var delivered = goods.Sum(l => l.StockPosted); var drafts = goods.Sum(l => l.StockDraft);
        var returned = goods.Sum(l => l.ReturnedQty);
        var verb = sales ? "giao" : "nhận";
        FlowAxis fulfilment = goods.Count == 0
            ? new FlowAxis("Fulfilment", "NA", "Không qua kho", "Dịch vụ: theo biên bản nghiệm thu")
            : delivered <= 0 ? new FlowAxis("Fulfilment", "None", $"Chưa {verb}", $"Đặt {ordered}" + (drafts > 0 ? $"; có phiếu nháp {drafts}" : ""))
            : delivered < ordered ? new FlowAxis("Fulfilment", "Partial", $"Đã {verb} một phần", $"{delivered}/{ordered}; còn {ordered - delivered}" + (returned > 0 ? $"; trả lại {returned}" : ""))
            : new FlowAxis("Fulfilment", "Full", $"Đã {verb} đủ", $"{delivered}/{ordered}" + (delivered > ordered ? " (vượt, trong dung sai)" : "") + (returned > 0 ? $"; trả lại {returned}" : ""));

        // ---- hóa đơn
        var normal = f.Invoices.Where(i => i.Purpose == InvoicePurpose.Normal).ToList();
        var invoicedQty = goods.Sum(l => l.Invoiced);
        var invoicedAmount = f.Lines.Sum(l => l.InvoicedAmount);
        FlowAxis invoicing;
        if (goods.Count == 0)
        {
            var expected = f.Lines.Sum(l => l.Ordered * l.UnitPrice * (100 - l.DiscountPercent) / 100m);   // sau chiết khấu thương mại đã thỏa thuận trên đơn
            invoicing = invoicedAmount <= 0 ? new FlowAxis("Invoicing", "None", "Chưa lập hóa đơn", "")
                : invoicedAmount < expected ? new FlowAxis("Invoicing", "Partial", "Lập một phần", $"{invoicedAmount}/{expected}")
                : new FlowAxis("Invoicing", "Full", "Đã lập đủ", $"{invoicedAmount}");
        }
        else if (invoicedQty <= 0) invoicing = new FlowAxis("Invoicing", "None", "Chưa lập hóa đơn", delivered > 0 ? $"Đã {verb} {delivered} chưa có hóa đơn" : "Chưa có hàng để lập");
        else if (invoicedQty < ordered || invoicedQty < delivered)
            invoicing = new FlowAxis("Invoicing", "Partial", "Lập một phần", $"Hóa đơn {invoicedQty}; đã {verb} {delivered}; {verb} chưa lập {Math.Max(0, delivered - invoicedQty)}");
        else invoicing = new FlowAxis("Invoicing", "Full", "Đã lập đủ", $"{invoicedQty}/{ordered}" + (f.Invoices.Any(i => i.Purpose != InvoicePurpose.Normal) ? "; có hóa đơn điều chỉnh" : ""));

        // ---- tiền
        var total = normal.Sum(i => i.Total); var settled = normal.Sum(i => i.Settled); var open = normal.Sum(i => i.Open);
        var money = sales ? "thu" : "trả";
        FlowAxis payment = normal.Count == 0 ? new FlowAxis("Payment", "None", "Chưa có công nợ", "")
            : open <= 0 ? new FlowAxis("Payment", "Full", $"Đã {money} đủ", $"{settled}/{total}")
            : settled <= 0 ? new FlowAxis("Payment", "None", $"Chưa {money}", $"Còn {open}")
            : new FlowAxis("Payment", "Partial", $"Đã {money} một phần", $"{settled}/{total}; còn {open}");

        // ---- hành động kế tiếp
        var firstDue = f.Invoices.Where(i => i.Purpose == InvoicePurpose.Normal && i.Open > 0 && i.DueDate != null).Min(i => i.DueDate);
        FlowNextAction? next = null;
        FlowNextAction Act(string code, string label, string screen, DateOnly? due) => new(code, label, screen, owner, Who(owner), due);
        if (order.Status == OrderStatus.Draft) next = Act("CONFIRM", "Xác nhận đơn", "orders", null);
        else if (order.Status == OrderStatus.Confirmed)
        {
            if (goods.Count > 0 && delivered < ordered) next = Act(sales ? "DELIVER" : "RECEIVE", sales ? "Giao hàng (lập phiếu xuất)" : "Nhận hàng (lập phiếu nhập)", "stock", order.ExpectedDate);
            else if (goods.Count > 0 && invoicedQty < delivered) next = Act("INVOICE", "Lập hóa đơn", "trade", null);
            else if (goods.Count == 0 && invoicing.State != "Full") next = Act("SERVICE_INVOICE", "Nghiệm thu và lập hóa đơn dịch vụ", "services", null);
            else if (open > 0) next = Act(sales ? "COLLECT" : "PAY", sales ? "Thu tiền" : "Chấp nhận và thanh toán", sales ? "revenue" : "procurement", firstDue);
            else if (invoicing.State == "Full" && payment.State == "Full") next = Act("CLOSE", "Đóng đơn", "orders", null);
        }

        return new OrderFlow(order.Id, order.Number, order.Kind.ToString(), order.Status.ToString(), order.PartnerId, partners[order.PartnerId], [approval, fulfilment, invoicing, payment], [], next);
    }

    private const string PaymentKind = "Thanh toán / bù trừ";

    private async Task<List<FlowDocument>> DocumentsAsync(SessionContext ctx, TradeOrder order, OrderFulfilment f)
    {
        var docs = new List<FlowDocument>();
        var stock = await (from l in db.StockDocumentLines join d in db.StockDocuments on l.DocumentId equals d.Id
                           where l.OrderId == order.Id && d.Status != StockDocumentStatus.Cancelled
                           select new { d.Id, d.Number, d.Type, d.Status, d.PostingDate, l.Quantity }).AsNoTracking().ToListAsync();
        foreach (var g in stock.GroupBy(s => s.Id))
        {
            var first = g.First();
            docs.Add(new FlowDocument(first.Type == StockDocumentType.Issue ? "Phiếu xuất" : "Phiếu nhập", first.Id, first.Number, first.Status.ToString(), first.PostingDate, g.Sum(x => x.Quantity), null, "stock", "stockDocument", first.Id));
        }
        var stockIds = stock.Select(s => s.Id).Distinct().ToList();
        foreach (var bb in await db.GoodsInspections.AsNoTracking().Where(i => stockIds.Contains(i.StockDocumentId) && !i.IsCancelled).ToListAsync())
            docs.Add(new FlowDocument("Biên bản kiểm nghiệm", bb.Id, bb.Number, "Active", bb.InspectionDate, null, null, "stock", "stockDocument", bb.StockDocumentId));   // biên bản xem cùng phiếu nhập của nó
        foreach (var r in await db.StockReservations.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && r.OrderId == order.Id).OrderBy(r => r.CreatedAt).ToListAsync())
            docs.Add(new FlowDocument("Giữ hàng", r.Id, $"Dòng {r.OrderLineNo}", r.Status.ToString(), DateOnly.FromDateTime(r.CreatedAt), r.Remaining, null, "orders", "order", order.Id));

        var invoiceIds = f.Invoices.Select(x => x.InvoiceId).ToList();
        var invoices = await db.CommercialInvoices.AsNoTracking().Where(i => invoiceIds.Contains(i.Id)).ToListAsync();
        foreach (var iv in f.Invoices)
        {
            var inv = invoices.First(x => x.Id == iv.InvoiceId);
            docs.Add(new FlowDocument(iv.Purpose == InvoicePurpose.Normal ? "Hóa đơn" : $"Hóa đơn điều chỉnh ({iv.Purpose})", iv.InvoiceId, iv.Number, inv.Status.ToString(), inv.PostingDate, null, iv.Total, "trade", "invoice", iv.InvoiceId));
            if (inv.VoucherId is { } vid)
            {
                var v = await db.Vouchers.AsNoTracking().Where(x => x.Id == vid).Select(x => new { x.Number, x.PostingDate }).FirstOrDefaultAsync();
                if (v is not null) docs.Add(new FlowDocument("Chứng từ kế toán", vid, v.Number, "Posted", v.PostingDate, null, iv.Total, "vouchers", "voucher", vid));
                // Tiền đã phân bổ vào công nợ của hóa đơn: chứng từ phía đối ứng (phiếu thu / chi, bù trừ).
                var partyLine = await (from jl in db.JournalLines join e in db.JournalEntries on jl.JournalEntryId equals e.Id
                                       join a in db.Accounts on jl.AccountId equals a.Id
                                       where e.VoucherId == vid && jl.PartnerId == inv.PartnerId && a.OpenItemNature != Domain.Catalog.OpenItemNature.None select jl.Id).FirstOrDefaultAsync();
                if (partyLine == Guid.Empty) continue;
                var allocs = await db.SettlementAllocations.AsNoTracking().Where(a => a.VoidedAt == null && (a.DebitLineId == partyLine || a.CreditLineId == partyLine)).ToListAsync();
                foreach (var a in allocs)
                {
                    var otherLine = a.DebitLineId == partyLine ? a.CreditLineId : a.DebitLineId;
                    var ov = await (from jl in db.JournalLines join e in db.JournalEntries on jl.JournalEntryId equals e.Id join vv in db.Vouchers on e.VoucherId equals vv.Id
                                    where jl.Id == otherLine select new { vv.Id, vv.Number, vv.PostingDate }).FirstOrDefaultAsync();
                    if (ov is null) continue;
                    // Một phiếu thu / chi gộp trả nhiều hóa đơn của đơn: một dòng, số tiền là tổng phần đã phân bổ (không lặp chứng từ).
                    var same = docs.FindIndex(d => d.Kind == PaymentKind && d.Id == ov.Id);
                    if (same >= 0) docs[same] = docs[same] with { Amount = docs[same].Amount + a.Amount };
                    else docs.Add(new FlowDocument(PaymentKind, ov.Id, ov.Number, "Posted", a.AllocationDate, null, a.Amount, "vouchers", "voucher", ov.Id));
                }
            }
        }
        return docs;
    }

    private async Task<Dictionary<Guid, string>> UserNamesAsync(Guid companyId, IEnumerable<Guid> ids)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }
}
