using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Cycles;
using Hak.Application.Settlement;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

public sealed record OrderLineInput(Guid ItemId, decimal Quantity, decimal UnitPrice, PricingBasis Basis = PricingBasis.Quantity, decimal? VatRate = null, string? Description = null,
    /// <summary>Chiết khấu thương mại đã thỏa thuận trên dòng đơn (% trên tiền hàng); hóa đơn lập từ đơn mang theo tỷ lệ này.</summary>
    decimal? DiscountPercent = null,
    /// <summary>Dòng đề nghị mua hàng mà dòng đơn mua thực hiện; sửa đơn nháp mà không gửi thì giữ liên kết cũ của dòng cùng vị trí, cùng vật tư.</summary>
    Guid? PurchaseRequestLineId = null);

public sealed record OrderInput(InvoiceKind Kind, Guid PartnerId, DateOnly OrderDate, string Description, IReadOnlyList<OrderLineInput> Lines,
    DateOnly? ExpectedDate = null, string? ContractNo = null, string? Currency = null, decimal OverDeliveryTolerancePercent = 0, Guid? ContractId = null);

public sealed record OrderLineFulfilment(int LineNo, Guid ItemId, string ItemCode, decimal Ordered, PricingBasis Basis, decimal UnitPrice,
    decimal StockPosted, decimal StockDraft, decimal Bdmt, decimal Invoiced, decimal InvoicedAmount, decimal ReturnedQty, decimal ReturnedAmount, decimal Outstanding,
    decimal DiscountPercent = 0);

/// <summary>Dòng đơn đã xác nhận còn nhận / giao được. <paramref name="Outstanding"/> = đặt − đã ghi sổ − phiếu nháp (gợi ý); <paramref name="Limit"/> = tối đa còn nhận được khi tính dung sai.</summary>
public sealed record DeliverableLine(Guid OrderId, string OrderNumber, int OrderLineNo, Guid PartnerId, DateOnly OrderDate, Guid ItemId, string ItemCode, string ItemName, string Unit,
    decimal Ordered, decimal Posted, decimal Draft, decimal Outstanding, decimal Limit, PricingBasis Basis, decimal UnitPrice, decimal DiscountPercent, string? Currency);

public sealed record OrderInvoiceView(Guid InvoiceId, string Number, string InvoiceSeries, string InvoiceNo, InvoicePurpose Purpose, decimal Total, decimal Settled, decimal Open, DateOnly? DueDate = null);

public sealed record OrderFulfilment(Guid OrderId, string Number, InvoiceKind Kind, OrderStatus Status, IReadOnlyList<OrderLineFulfilment> Lines, IReadOnlyList<OrderInvoiceView> Invoices);

/// <summary>Purchase/sales orders and their fulfilment chain (order → stock → invoice → payment).</summary>
public sealed class OrderService(HakDbContext db, AuditService audit, IClock clock)
{
    public async Task<TradeOrder> CreateAsync(SessionContext ctx, OrderInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            var (contractNo, fy, lines) = await BuildAsync(ctx, input, null);
            var order = new TradeOrder
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Kind = input.Kind, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1,
                Number = await NextNumberAsync(ctx.CompanyId, fy, input.Kind == InvoiceKind.Purchase ? "DMH" : "DBH"),
            };
            Apply(order, input, contractNo, lines);
            db.TradeOrders.Add(order);
            await audit.AppendAsync(ctx.CompanyId, ctx, "order.create", "order", order.Id.ToString(), new { order.Number, order.Kind, lines = order.Lines.Count });
            await db.SaveChangesAsync();
            return order;
        });
    }

    /// <summary>Đơn còn hiệu lực (nháp, đã xác nhận) giống đơn sắp lưu: cùng chiều, đối tượng, loại tiền, mặt hàng, ngày đơn gần nhau và cùng giá trị (đơn chưa có giá thì cùng số lượng từng mặt hàng). Chỉ để nhắc.</summary>
    public async Task<IReadOnlyList<DocumentSuspect>> SuspectsAsync(SessionContext ctx, OrderInput input, Guid? excludeId = null)
    {
        ctx.Require(Permissions.InvoiceDocument);
        var lines = (await BuildAsync(ctx, input, excludeId)).Lines;   // cùng điều kiện với lúc lưu: đơn không lưu được thì báo lỗi đó, không hỏi nghi trùng
        var value = Value(lines);
        var quantities = Quantities(lines);
        var (from, to) = (input.OrderDate.AddDays(-VoucherSuspects.Days), input.OrderDate.AddDays(VoucherSuspects.Days));
        var near = await db.TradeOrders.AsNoTracking().Include(o => o.Lines)
            .Where(o => o.CompanyId == ctx.CompanyId && o.Kind == input.Kind && o.PartnerId == input.PartnerId && o.Currency == input.Currency && o.Id != excludeId
                && o.OrderDate >= from && o.OrderDate <= to && (o.Status == OrderStatus.Draft || o.Status == OrderStatus.Confirmed))
            .ToListAsync();
        return near.Where(o => Value(o.Lines) == value && Quantities(o.Lines) is var q && q.Keys.ToHashSet().SetEquals(quantities.Keys) && (value != 0 || q.All(x => quantities[x.Key] == x.Value)))
            .OrderBy(o => Math.Abs(o.OrderDate.DayNumber - input.OrderDate.DayNumber)).ThenBy(o => o.Number).Take(VoucherSuspects.Max)
            .Select(o => new DocumentSuspect(o.Id, o.Number, o.OrderDate, o.Description, o.Status.ToString(), value == 0 ? null : value)).ToList();

        static decimal Value(IEnumerable<TradeOrderLine> ls) => ls.Sum(l => l.Quantity * l.UnitPrice * (100 - (l.DiscountPercent ?? 0)) / 100);
        static Dictionary<Guid, decimal> Quantities(IEnumerable<TradeOrderLine> ls) => ls.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
    }

    /// <summary>
    /// Sửa đơn nháp đúng ID và số đơn. Đơn thu hồi sau khi đã nhận / giao một phần chỉ sửa được phần chưa thực hiện: dòng đã có chứng từ giữ vật tư và không giảm dưới lượng đã dùng.
    /// Người sửa thành người lập (như chứng từ kế toán) để kiểm soát hai người không bị lách.
    /// </summary>
    public async Task<TradeOrder> UpdateDraftAsync(SessionContext ctx, Guid id, long expectedRowVersion, OrderInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            var order = await LoadAsync(ctx, id);
            RowVersionCheck.Require(expectedRowVersion, order.RowVersion, $"Đơn {order.Number}");
            if (order.Status != OrderStatus.Draft)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đơn {order.Number} đang ở trạng thái {order.Status}; thu hồi xác nhận trước khi sửa.");
            if (input.Kind != order.Kind) throw new DomainException(ErrorCodes.ValidationFailed, "Không đổi được chiều mua / bán của đơn; hãy hủy và lập đơn mới.");
            // Màn sửa đơn không gửi liên kết đề nghị: dòng cùng vị trí, cùng vật tư giữ liên kết cũ.
            input = input with
            {
                Lines = [.. input.Lines.Select((l, i) => l.PurchaseRequestLineId is null && order.Lines.FirstOrDefault(o => o.LineNo == i + 1) is { PurchaseRequestLineId: { } keep } old && old.ItemId == l.ItemId
                    ? l with { PurchaseRequestLineId = keep } : l)],
            };
            var kept = order.Lines.Where(l => l.PurchaseRequestLineId != null).Select(l => l.PurchaseRequestLineId!.Value).ToHashSet();
            var (contractNo, fy, lines) = await BuildAsync(ctx, input, order.Id, kept);
            if (order.OrderDate < fy.StartDate || order.OrderDate > fy.EndDate)
                throw new DomainException(ErrorCodes.ValidationFailed, "Không chuyển đơn sang năm tài chính khác (số đơn theo năm).");
            CheckAgainstUsed(order, input, lines, await UsedLinesAsync(order.Id));
            var before = Snapshot(order);
            order.CreatedBy = ctx.UserId;
            db.TradeOrderLines.RemoveRange(order.Lines);
            Apply(order, input, contractNo, lines);
            db.TradeOrderLines.AddRange(order.Lines);
            order.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "order.update", "order", order.Id.ToString(), new { order.Number, before, after = Snapshot(order) }, order.RowVersion);
            await db.SaveChangesAsync();
            return order;
        });
    }

    /// <summary>Kiểm tra đầu vào và dựng các dòng đơn; không đụng tới bản ghi nào để lỗi giữa chừng không để lại gì.</summary>
    private async Task<(string? ContractNo, FiscalYear Year, List<TradeOrderLine> Lines)> BuildAsync(SessionContext ctx, OrderInput input, Guid? self, IReadOnlySet<Guid>? keptLinks = null)
    {
        if (input.Lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Đơn hàng chưa có dòng.");
        if (string.IsNullOrWhiteSpace(input.Description)) throw new DomainException(ErrorCodes.ValidationFailed, "Diễn giải bắt buộc.");
        if (input.OverDeliveryTolerancePercent is < 0 or > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Dung sai giao vượt từ 0 đến 100%.");
        var partner = await db.BusinessPartners.AsNoTracking().FirstOrDefaultAsync(p => p.Id == input.PartnerId && p.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.PartnerWrongCompany, "Đối tượng không thuộc công ty.");
        if (input.Kind == InvoiceKind.Purchase) RequireApprovedSupplier(partner);
        if (input.Currency is { } cur && !await db.Currencies.AnyAsync(c => c.Code == cur))
            throw new DomainException(ErrorCodes.ValidationFailed, $"Đồng tiền {cur} chưa khai báo.");
        string? contractNo = input.ContractNo;
        if (input.ContractId is { } cid)
        {
            await ContractControl.ValidateCallOffAsync(db, ctx.CompanyId, cid, input.Kind, input.PartnerId, input.OrderDate, input.Lines, self);
            var contract = await db.Contracts.AsNoTracking().Include(c => c.Lines).FirstAsync(c => c.Id == cid);
            contractNo = contract.Code;
            ContractControl.RequireSameTerms(contract, input.Currency, input.Lines);
        }
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).ToDictionaryAsync(i => i.Id);
        var fy = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate <= input.OrderDate && f.EndDate >= input.OrderDate)
                 ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa ngày {input.OrderDate.Vn()}.");
        var lines = new List<TradeOrderLine>();
        foreach (var l in input.Lines)
        {
            var n = lines.Count + 1;
            if (!items.TryGetValue(l.ItemId, out var item) || !item.IsActive) throw new DomainException(ErrorCodes.NotFound, $"Dòng {n}: vật tư không tồn tại.");
            if (l.Quantity <= 0 || !MoneyMath.HasAtMostDecimals(l.Quantity, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: số lượng không hợp lệ.");
            if (l.UnitPrice < 0 || !MoneyMath.HasAtMostDecimals(l.UnitPrice, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: đơn giá không hợp lệ.");
            if (l.Basis == PricingBasis.Bdmt && !item.TracksDryness) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: vật tư {item.Code} không theo dõi BDMT.");
            if (l.DiscountPercent is { } dp && (dp < 0 || dp > 100 || !MoneyMath.HasAtMostDecimals(dp, 4))) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: tỷ lệ chiết khấu từ 0 đến 100%, tối đa 4 chữ số thập phân.");
            lines.Add(new TradeOrderLine
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, LineNo = n, ItemId = l.ItemId, Quantity = l.Quantity, Basis = l.Basis,
                UnitPrice = l.UnitPrice, VatRate = l.VatRate, Description = l.Description, DiscountPercent = l.DiscountPercent is > 0 ? l.DiscountPercent : null,
                PurchaseRequestLineId = l.PurchaseRequestLineId,
            });
        }
        await Hak.Application.Cycles.PurchaseRequestControl.ValidateAsync(db, ctx.CompanyId, input.Kind,
            [.. lines.Where(l => l.PurchaseRequestLineId != null).Select(l => (l.LineNo, l.ItemId, l.Quantity, l.PurchaseRequestLineId!.Value))], self, keptLinks);
        return (contractNo, fy, lines);
    }

    private static void Apply(TradeOrder o, OrderInput input, string? contractNo, List<TradeOrderLine> lines)
    {
        o.PartnerId = input.PartnerId; o.ContractNo = contractNo; o.ContractId = input.ContractId; o.OrderDate = input.OrderDate; o.ExpectedDate = input.ExpectedDate;
        o.Currency = input.Currency; o.Description = input.Description.Trim(); o.OverDeliveryTolerancePercent = input.OverDeliveryTolerancePercent;
        foreach (var l in lines) l.OrderId = o.Id;
        o.Lines = lines;
    }

    private static object Snapshot(TradeOrder o) => new
    {
        o.PartnerId, o.OrderDate, o.ExpectedDate, o.Currency, o.ContractId, o.Description, o.OverDeliveryTolerancePercent,
        lines = o.Lines.OrderBy(l => l.LineNo).Select(l => new { l.LineNo, l.ItemId, l.Quantity, l.UnitPrice, l.Basis, l.VatRate, l.DiscountPercent, l.PurchaseRequestLineId }).ToList(),
    };

    /// <summary>
    /// Lượng của từng dòng đơn đã nằm trên chứng từ còn hiệu lực (kể cả nháp; biên bản nghiệm thu đã từ chối hoặc đã hủy thì không tính). Hai bước nối tiếp (lệnh bán → phiếu xuất)
    /// cùng một lượng nên lấy số lớn nhất, không cộng.
    /// </summary>
    private async Task<Dictionary<int, (decimal Quantity, bool Invoiced)>> UsedLinesAsync(Guid orderId)
    {
        var stock = await (from l in db.StockDocumentLines join d in db.StockDocuments on l.DocumentId equals d.Id
                           where l.OrderId == orderId && l.OrderLineNo != null && (d.Status == StockDocumentStatus.Draft || d.Status == StockDocumentStatus.Posted)
                           select new { Line = l.OrderLineNo!.Value, l.Quantity }).ToListAsync();
        var dispatched = await (from l in db.SalesDispatchLines join d in db.SalesDispatchOrders on l.DispatchOrderId equals d.Id
                                where d.OrderId == orderId && d.Status != Hak.Domain.Cycles.DispatchOrderStatus.Cancelled select new { Line = l.OrderLineNo, l.Quantity }).ToListAsync();
        var accepted = await (from l in db.ServiceAcceptanceLines join a in db.ServiceAcceptances on l.AcceptanceId equals a.Id
                              where a.OrderId == orderId && a.Status != ApprovalStatus.Rejected && a.Status != ApprovalStatus.Cancelled select new { Line = l.OrderLineNo, l.Quantity }).ToListAsync();
        var invoiced = await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                              where l.OrderId == orderId && l.OrderLineNo != null && i.Purpose == InvoicePurpose.Normal && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted)
                              select new { Line = l.OrderLineNo!.Value, Quantity = l.StockQuantity ?? l.BasisQuantity }).ToListAsync();
        var used = new Dictionary<int, (decimal Quantity, bool Invoiced)>();
        foreach (var step in new[] { stock, dispatched, accepted, invoiced })
            foreach (var g in step.GroupBy(x => x.Line))
                used[g.Key] = (Math.Max(used.GetValueOrDefault(g.Key).Quantity, g.Sum(x => x.Quantity)), used.GetValueOrDefault(g.Key).Invoiced || step == invoiced);
        return used;
    }

    private static void CheckAgainstUsed(TradeOrder order, OrderInput input, List<TradeOrderLine> lines, Dictionary<int, (decimal Quantity, bool Invoiced)> used)
    {
        if (used.Count == 0) return;
        if (input.PartnerId != order.PartnerId || input.Currency != order.Currency)
            throw new DomainException(ErrorCodes.OrderMismatch, $"Đơn {order.Number} đã có phiếu kho, nghiệm thu hoặc hóa đơn nên không đổi được đối tượng và loại tiền.");
        // Mục 38 của khảo sát: phần đã thực hiện thuộc hợp đồng đang gắn, nên đơn đã phát sinh không đổi sang hợp đồng khác, không bỏ hợp đồng.
        // Đơn cũ chưa gắn hợp đồng (chỉ có số gõ tay) vẫn gán được, và lần gán đó vẫn qua kiểm soát số lượng, giá trị cam kết của hợp đồng.
        if (order.ContractId is { } had && input.ContractId != had)
            throw new DomainException(ErrorCodes.OrderMismatch, $"Đơn {order.Number} đã có phiếu kho, nghiệm thu hoặc hóa đơn theo hợp đồng {order.ContractNo}, nên không đổi sang hợp đồng khác hay bỏ hợp đồng. "
                + "Muốn chuyển, hủy hoặc trả lại các chứng từ đã thực hiện trước, hoặc đóng đơn này và lập đơn mới theo hợp đồng đúng.");
        var tolerance = 1 + input.OverDeliveryTolerancePercent / 100m;
        foreach (var (no, u) in used.OrderBy(x => x.Key))
        {
            var old = order.Lines.Single(l => l.LineNo == no);
            var now = lines.SingleOrDefault(l => l.LineNo == no);
            if (now is null || now.ItemId != old.ItemId)
                throw new DomainException(ErrorCodes.OrderMismatch, $"Dòng {no} của đơn {order.Number} đã thực hiện {u.Quantity.Vn()}: giữ nguyên vị trí và vật tư của dòng này, vật tư khác thêm ở dòng mới.");
            if (now.Quantity < old.Quantity && now.Quantity * tolerance < u.Quantity)
                throw new DomainException(ErrorCodes.OrderMismatch, $"Dòng {no} của đơn {order.Number} đã thực hiện {u.Quantity.Vn()}, không giảm xuống {now.Quantity.Vn()}. Trả lại hoặc hủy chứng từ thực hiện trước.");
            if (u.Invoiced && (now.UnitPrice, now.Basis, now.VatRate, now.DiscountPercent) != (old.UnitPrice, old.Basis, old.VatRate, old.DiscountPercent))
                throw new DomainException(ErrorCodes.OrderMismatch, $"Dòng {no} của đơn {order.Number} đã lập hóa đơn nên giữ nguyên đơn giá, thuế và chiết khấu; phần mua bán theo giá mới thêm ở dòng mới.");
        }
    }

    /// <summary>Thu hồi xác nhận hoặc mở lại đơn đã đóng để sửa: nhả hàng đang giữ, đơn về nháp và phải xác nhận lại. Chứng từ đã thực hiện giữ nguyên.</summary>
    public Task<TradeOrder> RecallAsync(SessionContext ctx, Guid id, string reason, long? expectedRowVersion = null)
        => TransitionAsync(ctx, id, Permissions.InvoiceDocument, "recall", expectedRowVersion, async (o, _) =>
        {
            o.Recall(reason);
            await Hak.Application.Inventory.ReservationService.ReleaseOrderAsync(db, ctx.CompanyId, o.Id, ctx.UserId, clock.UtcNow, "Thu hồi đơn: " + reason);
        });

    /// <summary>
    /// Xác nhận đơn. Đơn bán VND của khách có hạn mức tín dụng: nếu số dư công nợ + giá trị đơn vượt hạn mức thì bị từ chối (CREDIT_LIMIT_EXCEEDED),
    /// trừ khi người có quyền credit.override xác nhận kèm lý do (được ghi nhật ký). Thiếu tồn kho không chặn.
    /// </summary>
    public Task<TradeOrder> ConfirmAsync(SessionContext ctx, Guid id, string? creditOverrideReason = null, long? expectedRowVersion = null) => TransitionAsync(ctx, id, Permissions.VoucherApprove, "confirm", expectedRowVersion, async (o, company) =>
    {
        o.Confirm(ctx.UserId, clock.UtcNow, company.RequireDistinctApprover);
        if (o.ContractId is { } cid)
        {
            var ls = await db.TradeOrderLines.AsNoTracking().Where(l => l.OrderId == o.Id).Select(l => new OrderLineInput(l.ItemId, l.Quantity, l.UnitPrice, l.Basis, l.VatRate, l.Description, l.DiscountPercent)).ToListAsync();
            await ContractControl.ValidateCallOffAsync(db, ctx.CompanyId, cid, o.Kind, o.PartnerId, o.OrderDate, ls, o.Id);
        }
        if (o.Kind == InvoiceKind.Purchase)
        {
            RequireApprovedSupplier(await db.BusinessPartners.AsNoTracking().FirstAsync(p => p.Id == o.PartnerId));
            // Đơn đã đóng thu hồi về nháp thì phần chưa nhận lại tính là đã đặt: kiểm lại trần của đề nghị mua hàng.
            var links = await db.TradeOrderLines.AsNoTracking().Where(l => l.OrderId == o.Id && l.PurchaseRequestLineId != null)
                .Select(l => new { l.LineNo, l.ItemId, l.Quantity, Link = l.PurchaseRequestLineId!.Value }).ToListAsync();
            await Hak.Application.Cycles.PurchaseRequestControl.ValidateAsync(db, ctx.CompanyId, o.Kind, [.. links.Select(l => (l.LineNo, l.ItemId, l.Quantity, l.Link))], o.Id,
                links.Select(l => l.Link).ToHashSet());
        }
        if (o.Kind != InvoiceKind.Sales) return;
        var check = await new SalesOrderCheckService(db, new SettlementService(db, audit, clock), clock, new Hak.Application.Inventory.DrynessService(db, audit, clock)).ComputeAsync(ctx, o);
        // Xác nhận thành công thì giữ hàng ngay (cùng transaction; lỗi tín dụng phía dưới hoàn tác cả phần giữ). Thiếu tồn: giữ phần có thể giữ, phần còn lại là phần chờ.
        Task Reserve() => Hak.Application.Inventory.ReservationService.ReserveOrderAsync(db, audit, clock, ctx, o, null);
        if (!check.ExceedsCredit) { await Reserve(); return; }
        var extra = check.DeliveredNotInvoiced + check.OpenCommitments > 0 ? $" + giao chưa hóa đơn {check.DeliveredNotInvoiced.Vn(0)} + cam kết chưa giao {check.OpenCommitments.Vn(0)}" : "";
        var detail = $"Số dư công nợ {check.CurrentBalance.Vn(0)}{extra} + đơn {check.OrderValue.Vn(0)} = {check.BalanceAfter.Vn(0)} vượt hạn mức tín dụng {check.CreditLimit.Vn(0)} của {check.PartnerName}.";
        if (string.IsNullOrWhiteSpace(creditOverrideReason))
            throw new DomainException(ErrorCodes.CreditLimitExceeded, detail + " Cần người có thẩm quyền xác nhận kèm lý do, hoặc yêu cầu khách thanh toán nợ cũ.");
        ctx.Require(Permissions.CreditOverride);
        await audit.AppendAsync(ctx.CompanyId, ctx, "order.credit_override", "order", o.Id.ToString(),
            new { o.Number, check.CreditLimit, check.CurrentBalance, check.OrderValue, check.BalanceAfter, reason = creditOverrideReason.Trim() });
        await Reserve();
    });

    private static void RequireApprovedSupplier(BusinessPartner p)
    {
        if (p.SupplierStatus == SupplierStatus.Approved) return;
        throw new DomainException(ErrorCodes.SupplierNotApproved,
            $"Nhà cung cấp {p.Code} – {p.Name} {(p.SupplierStatus == SupplierStatus.Pending ? "đang chờ duyệt" : "đã bị chặn")}; chưa được đặt hàng.");
    }

    public Task<TradeOrder> CloseAsync(SessionContext ctx, Guid id, string reason, long? expectedRowVersion = null)
        => TransitionAsync(ctx, id, Permissions.InvoiceDocument, "close", expectedRowVersion, async (o, _) =>
        {
            o.Close(reason);
            await Hak.Application.Inventory.ReservationService.ReleaseOrderAsync(db, ctx.CompanyId, o.Id, ctx.UserId, clock.UtcNow, "Đóng đơn: " + reason);
        });

    /// <summary>
    /// Hủy đơn bị từ chối khi đơn đã phát sinh: phiếu kho, hóa đơn, lệnh bán hàng chưa hủy hoặc biên bản nghiệm thu dịch vụ chưa bị từ chối, cùng tiêu chí "đã phát sinh"
    /// với khóa sửa đơn (<see cref="UsedLinesAsync"/>, PR 215). Khi đó đóng đơn thay vì hủy, để phần đã thực hiện còn gắn với đơn và hợp đồng (L3, rà 30/12/2026).
    /// </summary>
    public Task<TradeOrder> CancelAsync(SessionContext ctx, Guid id, string reason, long? expectedRowVersion = null)
        => TransitionAsync(ctx, id, Permissions.InvoiceDocument, "cancel", expectedRowVersion, async (o, _) =>
        {
            var used = await (from l in db.StockDocumentLines join d in db.StockDocuments on l.DocumentId equals d.Id
                              where l.OrderId == o.Id && d.Status != StockDocumentStatus.Cancelled select l.Id).AnyAsync()
                       || await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                                 where l.OrderId == o.Id && i.Status != InvoiceStatus.Cancelled select l.Id).AnyAsync()
                       || (await UsedLinesAsync(o.Id)).Count > 0;
            if (used) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đơn {o.Number} đã có phiếu kho, lệnh bán hàng, nghiệm thu dịch vụ hoặc hóa đơn; dùng chức năng đóng đơn.");
            o.Cancel(reason);
            await Hak.Application.Inventory.ReservationService.ReleaseOrderAsync(db, ctx.CompanyId, o.Id, ctx.UserId, clock.UtcNow, "Hủy đơn: " + reason);
        });

    public async Task<OrderFulfilment> FulfilmentAsync(SessionContext ctx, Guid orderId)
    {
        ctx.Require(Permissions.ReportView);
        var order = await db.TradeOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId && o.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Đơn hàng không tồn tại.");
        return (await FulfilmentsAsync(ctx, [order]))[order.Id];
    }

    /// <summary>Tiến độ của nhiều đơn một lượt (đơn đã nạp kèm dòng, cùng công ty): số truy vấn không tăng theo số đơn. Từng bảng con được gom riêng theo đơn rồi mới ghép nên không nhân dòng.</summary>
    internal async Task<IReadOnlyDictionary<Guid, OrderFulfilment>> FulfilmentsAsync(SessionContext ctx, IReadOnlyList<TradeOrder> list)
    {
        ctx.Require(Permissions.ReportView);
        return await FulfilmentsCoreAsync(ctx, list);
    }

    /// <summary>Như <see cref="FulfilmentsAsync"/> nhưng không đòi quyền xem báo cáo: chỉ cho thao tác nghiệp vụ đã kiểm quyền của chính nó (thanh lý hợp đồng). Vẫn kiểm công ty.</summary>
    internal async Task<IReadOnlyDictionary<Guid, OrderFulfilment>> FulfilmentsCoreAsync(SessionContext ctx, IReadOnlyList<TradeOrder> list)
    {
        if (list.Any(o => o.CompanyId != ctx.CompanyId)) throw new DomainException(ErrorCodes.Forbidden, "Dữ liệu không thuộc phạm vi công ty của phiên làm việc.");
        var orderIds = list.Select(o => o.Id).ToList();
        var itemIds = list.SelectMany(o => o.Lines).Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && itemIds.Contains(i.Id)).Select(i => new { i.Id, i.Code }).ToDictionaryAsync(i => i.Id, i => i.Code);
        var stock = (await (from l in db.StockDocumentLines join d in db.StockDocuments on l.DocumentId equals d.Id
                            where l.OrderId != null && orderIds.Contains(l.OrderId.Value) && (d.Status == StockDocumentStatus.Posted || d.Status == StockDocumentStatus.Draft)
                            select new { OrderId = l.OrderId!.Value, l.DocumentId, l.LineNo, l.OrderLineNo, l.Quantity, d.Status }).AsNoTracking().ToListAsync()).ToLookup(s => s.OrderId);
        var docIds = stock.SelectMany(g => g).Where(s => s.Status == StockDocumentStatus.Posted).Select(p => p.DocumentId).Distinct().ToList();
        var measures = (await db.StockMeasurements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && docIds.Contains(m.DocumentId) && m.SupersededAt == null)
            .Select(m => new { m.DocumentId, m.LineNo, m.Bdmt }).ToListAsync()).ToLookup(m => (m.DocumentId, m.LineNo), m => m.Bdmt);
        var invLines = (await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                               where l.OrderId != null && orderIds.Contains(l.OrderId.Value) && i.Status == InvoiceStatus.Posted
                               select new { OrderId = l.OrderId!.Value, i.Id, l.LineNo, l.OrderLineNo, l.StockQuantity, l.FunctionalAmount, i.Purpose }).AsNoTracking().ToListAsync()).ToLookup(x => x.OrderId);
        var origInvoiceIds = invLines.SelectMany(g => g).Select(x => x.Id).Distinct().ToList();
        var returns = (await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                              where i.Status == InvoiceStatus.Posted && i.Purpose == InvoicePurpose.Return && i.AdjustsInvoiceId != null && origInvoiceIds.Contains(i.AdjustsInvoiceId.Value)
                              select new { Orig = i.AdjustsInvoiceId!.Value, l.AdjustsLineNo, l.StockQuantity, l.FunctionalAmount }).AsNoTracking().ToListAsync()).ToLookup(r => (r.Orig, r.AdjustsLineNo));

        // Invoices touching the orders (and their adjustments) and how much of each is settled (paid / offset) per the AR/AP subledger.
        var invoices = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines)
            .Where(i => origInvoiceIds.Contains(i.Id) || i.AdjustsInvoiceId != null && origInvoiceIds.Contains(i.AdjustsInvoiceId.Value) && i.Status == InvoiceStatus.Posted).ToListAsync();
        var voucherIds = invoices.Where(i => i.VoucherId != null).Select(i => i.VoucherId!.Value).Distinct().ToList();
        var partyLines = (await (from jl in db.JournalLines join e in db.JournalEntries on jl.JournalEntryId equals e.Id
                                 join a in db.Accounts on jl.AccountId equals a.Id
                                 where e.CompanyId == ctx.CompanyId && voucherIds.Contains(e.VoucherId) && jl.PartnerId != null && a.OpenItemNature != Domain.Catalog.OpenItemNature.None
                                 select new { e.VoucherId, PartnerId = jl.PartnerId!.Value, jl.Id, jl.LineNo }).AsNoTracking().ToListAsync())
            .GroupBy(x => (x.VoucherId, x.PartnerId)).ToDictionary(g => g.Key, g => g.OrderBy(x => x.LineNo).First().Id);
        var partyIds = partyLines.Values.ToList();
        var allocations = await db.SettlementAllocations.AsNoTracking().Where(a => a.VoidedAt == null && (partyIds.Contains(a.DebitLineId) || partyIds.Contains(a.CreditLineId)))
            .Select(a => new { a.DebitLineId, a.CreditLineId, a.Amount }).ToListAsync();
        var settledByLine = allocations.SelectMany(a => new[] { (Line: a.DebitLineId, a.Amount), (Line: a.CreditLineId, a.Amount) }).GroupBy(x => x.Line).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        return list.ToDictionary(o => o.Id, order =>
        {
            var posted = stock[order.Id].Where(s => s.Status == StockDocumentStatus.Posted).ToList();
            var lines = order.Lines.OrderBy(l => l.LineNo).Select(ol =>
            {
                var p = posted.Where(s => s.OrderLineNo == ol.LineNo).ToList();
                var inv = invLines[order.Id].Where(x => x.OrderLineNo == ol.LineNo && x.Purpose == InvoicePurpose.Normal).ToList();
                var ret = inv.SelectMany(i => returns[(i.Id, (int?)i.LineNo)]).ToList();
                var bdmt = p.Select(s => (s.DocumentId, s.LineNo)).Distinct().SelectMany(k => measures[k]).Sum();
                var stockPosted = p.Sum(s => s.Quantity);
                return new OrderLineFulfilment(ol.LineNo, ol.ItemId, items[ol.ItemId], ol.Quantity, ol.Basis, ol.UnitPrice, stockPosted,
                    stock[order.Id].Where(s => s.Status == StockDocumentStatus.Draft && s.OrderLineNo == ol.LineNo).Sum(s => s.Quantity), bdmt,
                    inv.Sum(x => x.StockQuantity ?? 0), inv.Sum(x => x.FunctionalAmount), ret.Sum(r => r.StockQuantity ?? 0), ret.Sum(r => r.FunctionalAmount),
                    ol.Quantity - stockPosted, ol.DiscountPercent ?? 0);
            }).ToList();
            var own = invLines[order.Id].Select(x => x.Id).ToHashSet();
            var views = invoices.Where(i => own.Contains(i.Id) || i.AdjustsInvoiceId is { } orig && own.Contains(orig) && i.Status == InvoiceStatus.Posted).OrderBy(i => i.PostingDate).ThenBy(i => i.Number, StringComparer.Ordinal).Select(inv =>
            {
                var total = inv.Lines.Sum(l => l.FunctionalAmount + l.VatAmount);
                var settled = inv.VoucherId is { } vid && partyLines.TryGetValue((vid, inv.PartnerId), out var line) ? settledByLine.GetValueOrDefault(line) : 0;
                return new OrderInvoiceView(inv.Id, inv.Number, inv.InvoiceSeries, inv.InvoiceNo, inv.Purpose, total, settled, total - settled, inv.DueDate);
            }).ToList();
            return new OrderFulfilment(order.Id, order.Number, order.Kind, order.Status, lines, views);
        });
    }

    /// <summary>
    /// Các dòng hàng hóa của đơn đã xác nhận còn nhận (đơn mua) / giao (đơn bán) được, để lập phiếu kho từ đơn. Phiếu nháp cũng giữ chỗ, đúng như giới hạn mà
    /// <see cref="CheckStockAgainstOrderAsync"/> áp khi lập phiếu; dịch vụ không qua kho nên không có mặt. Hàng trả lại không mở lại lượng còn giao.
    /// </summary>
    public async Task<IReadOnlyList<DeliverableLine>> DeliverableAsync(SessionContext ctx, InvoiceKind kind, Guid? partnerId, Guid? orderId, Guid? editing = null)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.StockDocument);
        var rows = await (from l in db.TradeOrderLines join o in db.TradeOrders on l.OrderId equals o.Id join i in db.Items on l.ItemId equals i.Id
                          where o.CompanyId == ctx.CompanyId && o.Kind == kind && o.Status == OrderStatus.Confirmed && !i.IsService
                                && (partnerId == null || o.PartnerId == partnerId) && (orderId == null || o.Id == orderId)
                          select new { o.Id, o.Number, o.PartnerId, o.OrderDate, o.Currency, o.OverDeliveryTolerancePercent, l.LineNo, l.ItemId, i.Code, i.Name, i.Unit, l.Quantity, l.Basis, l.UnitPrice, l.DiscountPercent })
            .AsNoTracking().ToListAsync();
        var moved = await (from sl in db.StockDocumentLines join d in db.StockDocuments on sl.DocumentId equals d.Id join o in db.TradeOrders on sl.OrderId equals o.Id
                           where d.CompanyId == ctx.CompanyId && (d.Status == StockDocumentStatus.Draft || d.Status == StockDocumentStatus.Posted) && o.Kind == kind && o.Status == OrderStatus.Confirmed
                                 && (partnerId == null || o.PartnerId == partnerId) && (orderId == null || o.Id == orderId) && (editing == null || d.Id != editing)
                           select new { sl.OrderId, sl.OrderLineNo, sl.Quantity, d.Status }).AsNoTracking().ToListAsync();
        var byLine = moved.GroupBy(m => (m.OrderId!.Value, m.OrderLineNo!.Value)).ToDictionary(g => g.Key,
            g => (Posted: g.Where(x => x.Status == StockDocumentStatus.Posted).Sum(x => x.Quantity), Draft: g.Where(x => x.Status == StockDocumentStatus.Draft).Sum(x => x.Quantity)));
        return rows.Select(r =>
        {
            var m = byLine.GetValueOrDefault((r.Id, r.LineNo));
            var used = m.Posted + m.Draft;
            // Dung sai có thể sinh quá 4 chữ số: làm tròn xuống để gợi ý không bao giờ vượt giới hạn máy chủ áp.
            var limit = Math.Round(r.Quantity * (1 + r.OverDeliveryTolerancePercent / 100m) - used, 4, MidpointRounding.ToZero);
            return new DeliverableLine(r.Id, r.Number, r.LineNo, r.PartnerId, r.OrderDate, r.ItemId, r.Code, r.Name, r.Unit, r.Quantity, m.Posted, m.Draft,
                Math.Max(0, r.Quantity - used), Math.Max(0, limit), r.Basis, r.UnitPrice, r.DiscountPercent ?? 0, r.Currency);
        }).Where(l => l.Limit > 0).OrderBy(l => l.OrderDate).ThenBy(l => l.OrderNumber, StringComparer.Ordinal).ThenBy(l => l.OrderLineNo).ToList();
    }

    private async Task<TradeOrder> LoadAsync(SessionContext ctx, Guid id)
        => await db.TradeOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
           ?? throw new DomainException(ErrorCodes.NotFound, "Đơn hàng không tồn tại.");

    private async Task<TradeOrder> TransitionAsync(SessionContext ctx, Guid id, string permission, string action, long? expectedRowVersion, Func<TradeOrder, Company, Task> apply)
    {
        ctx.Require(permission);
        return await db.InTransactionAsync(async () =>
        {
            var o = await LoadAsync(ctx, id);
            RowVersionCheck.Require(expectedRowVersion, o.RowVersion, $"Đơn {o.Number}");
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            var from = o.Status;
            await apply(o, company);
            o.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, $"order.{action}", "order", o.Id.ToString(), new { o.Number, from, to = o.Status, o.StatusReason }, o.RowVersion);
            await db.SaveChangesAsync();
            return o;
        });
    }

    private Task<string> NextNumberAsync(Guid companyId, FiscalYear fy, string prefix) => Numbering.NextAsync(db, companyId, fy, "ORD-" + prefix);

    /// <summary>
    /// Shared guard used by stock documents: the order line must belong to a confirmed order of the right kind and
    /// partner, for the same item, and cumulative quantity (draft + posted) may not exceed ordered × (1 + tolerance).
    /// </summary>
    internal static async Task CheckStockAgainstOrderAsync(HakDbContext db, Guid companyId, StockDocumentType type, Guid? partnerId,
        Guid orderId, int orderLineNo, Guid itemId, decimal quantity, Guid? excludeDocumentId, decimal alsoInThisDocument)
    {
        var order = await db.TradeOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId && o.CompanyId == companyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Đơn hàng không tồn tại.");
        var expected = type switch { StockDocumentType.Receipt => InvoiceKind.Purchase, StockDocumentType.Issue => InvoiceKind.Sales, _ => (InvoiceKind?)null };
        if (expected is null || order.Kind != expected)
            throw new DomainException(ErrorCodes.OrderMismatch, $"Phiếu kho loại {type} không gắn được với đơn {order.Number}.");
        if (order.Status != OrderStatus.Confirmed)
            throw new DomainException(ErrorCodes.OrderMismatch, $"Đơn {order.Number} ở trạng thái {order.Status}; chỉ nhận/giao theo đơn đã xác nhận.");
        if (order.PartnerId != partnerId)
            throw new DomainException(ErrorCodes.OrderMismatch, $"Đối tượng của phiếu kho khác đối tượng của đơn {order.Number}.");
        var line = order.Lines.FirstOrDefault(l => l.LineNo == orderLineNo)
                   ?? throw new DomainException(ErrorCodes.NotFound, $"Đơn {order.Number} không có dòng {orderLineNo}.");
        if (line.ItemId != itemId) throw new DomainException(ErrorCodes.OrderMismatch, $"Vật tư khác vật tư ở dòng {orderLineNo} của đơn {order.Number}.");
        var used = (await (from l in db.StockDocumentLines join d in db.StockDocuments on l.DocumentId equals d.Id
                           where l.OrderId == orderId && l.OrderLineNo == orderLineNo && d.Id != excludeDocumentId
                                 && (d.Status == StockDocumentStatus.Draft || d.Status == StockDocumentStatus.Posted)
                           select l.Quantity).ToListAsync()).Sum();
        var limit = line.Quantity * (1 + order.OverDeliveryTolerancePercent / 100m);
        if (used + alsoInThisDocument + quantity > limit)
            throw new DomainException(ErrorCodes.OverDelivered,
                $"Đơn {order.Number} dòng {orderLineNo}: đặt {line.Quantity} (dung sai {order.OverDeliveryTolerancePercent}%), đã có {used + alsoInThisDocument}, thêm {quantity} vượt giới hạn {limit.Vn()}.");
    }
}
