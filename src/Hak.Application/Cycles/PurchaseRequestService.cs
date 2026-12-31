using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

public sealed record PurchaseRequestLineInput(Guid ItemId, decimal Quantity, decimal? EstimatedPrice = null, Guid? SuggestedPartnerId = null, string? Note = null);

public sealed record PurchaseRequestInput(DateOnly RequestDate, DateOnly NeededDate, string Reason, IReadOnlyList<PurchaseRequestLineInput> Lines, string? Department = null, Guid? CostCenterId = null);

/// <summary>Một dòng của đơn mua lập từ đề nghị: <paramref name="LineNo"/> là số dòng của đề nghị.</summary>
public sealed record PurchaseRequestOrderLine(int LineNo, decimal Quantity, decimal UnitPrice, decimal? VatRate = null);

public sealed record PurchaseRequestOrderInput(Guid PartnerId, IReadOnlyList<PurchaseRequestOrderLine> Lines, DateOnly? OrderDate = null, DateOnly? ExpectedDate = null);

/// <summary>
/// Tiến độ một dòng đề nghị. <paramref name="Ordered"/>: tổng đặt trên đơn mua còn hiệu lực (đơn đã đóng tính phần đã nhập); <paramref name="Remaining"/> = đề nghị − đã đặt
/// (đề nghị đã đóng, đã hủy thì 0). Đã nhập: phiếu nhập đã ghi sổ theo dòng đơn; đã lập hóa đơn: hóa đơn mua đã ghi sổ.
/// </summary>
public sealed record PurchaseRequestLineView(int LineNo, Guid LineId, Guid ItemId, string ItemCode, string ItemName, string Unit, decimal Quantity, decimal? EstimatedPrice,
    Guid? SuggestedPartnerId, string? SuggestedPartnerName, string? Note, decimal Ordered, decimal Received, decimal Invoiced, decimal Remaining);

public sealed record PurchaseRequestOrderRef(Guid OrderId, string Number, OrderStatus Status, DateOnly OrderDate, Guid PartnerId, string PartnerName);

public sealed record PurchaseRequestView(Guid Id, string Number, DateOnly RequestDate, DateOnly NeededDate, string? Department, Guid? CostCenterId, string? CostCenterName, string Reason,
    PurchaseRequestStatus Status, string Progress, string? RejectNote, string? ApprovalNote, string? CloseReason, Guid CreatedBy, string? CreatedByName, string? ApprovedByName,
    DateTime CreatedAt, DateTime? ApprovedAt, decimal EstimatedTotal, long RowVersion, IReadOnlyList<PurchaseRequestLineView> Lines, IReadOnlyList<PurchaseRequestOrderRef> Orders,
    IReadOnlyList<OrderInvoiceView> Invoices);

/// <summary>
/// Kiểm soát chung giữa đề nghị mua hàng và đơn mua (một công thức cho "đã đặt" dùng ở cả kiểm tra lúc lập, sửa, xác nhận đơn và màn hình).
/// </summary>
public static class PurchaseRequestControl
{
    /// <summary>
    /// Lượng đã đặt của từng dòng đề nghị trên các đơn mua chưa hủy, bỏ đơn <paramref name="excludeOrderId"/>. Đơn nháp, đã xác nhận: số đặt;
    /// đơn đã đóng: phần đã nhập kho (phiếu nhập đã ghi sổ), không quá số đặt, vì phần chưa nhận của đơn đóng không còn mua nữa.
    /// </summary>
    public static async Task<Dictionary<Guid, decimal>> OrderedAsync(HakDbContext db, Guid companyId, IReadOnlyCollection<Guid> requestLineIds, Guid? excludeOrderId = null)
    {
        if (requestLineIds.Count == 0) return [];
        var lines = await (from l in db.TradeOrderLines join o in db.TradeOrders on l.OrderId equals o.Id
                           where o.CompanyId == companyId && o.Kind == InvoiceKind.Purchase && o.Status != OrderStatus.Cancelled
                                 && l.PurchaseRequestLineId != null && requestLineIds.Contains(l.PurchaseRequestLineId.Value) && (excludeOrderId == null || o.Id != excludeOrderId)
                           select new { RequestLineId = l.PurchaseRequestLineId!.Value, l.OrderId, l.LineNo, l.Quantity, o.Status }).AsNoTracking().ToListAsync();
        var closed = lines.Where(l => l.Status == OrderStatus.Closed).Select(l => l.OrderId).Distinct().ToList();
        var received = closed.Count == 0 ? [] : (await (from sl in db.StockDocumentLines join d in db.StockDocuments on sl.DocumentId equals d.Id
                                                          where d.CompanyId == companyId && d.Status == StockDocumentStatus.Posted && sl.OrderId != null && closed.Contains(sl.OrderId.Value) && sl.OrderLineNo != null
                                                          select new { OrderId = sl.OrderId!.Value, LineNo = sl.OrderLineNo!.Value, sl.Quantity }).AsNoTracking().ToListAsync())
            .GroupBy(x => (x.OrderId, x.LineNo)).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        return lines.GroupBy(l => l.RequestLineId).ToDictionary(g => g.Key, g => g.Sum(l => l.Status == OrderStatus.Closed ? Math.Min(l.Quantity, received.GetValueOrDefault((l.OrderId, l.LineNo))) : l.Quantity));
    }

    /// <summary>Đề nghị đã duyệt còn dòng chưa đặt đủ (cho số việc chờ của màn Mua hàng → Thanh toán).</summary>
    public static async Task<int> AwaitingOrderCountAsync(HakDbContext db, Guid companyId)
    {
        var lines = await (from l in db.PurchaseRequestLines join r in db.PurchaseRequests on l.RequestId equals r.Id
                           where r.CompanyId == companyId && r.Status == PurchaseRequestStatus.Approved select new { l.Id, l.RequestId, l.Quantity }).AsNoTracking().ToListAsync();
        var ordered = await OrderedAsync(db, companyId, lines.Select(l => l.Id).ToList());
        return lines.Where(l => ordered.GetValueOrDefault(l.Id) < l.Quantity).Select(l => l.RequestId).Distinct().Count();
    }

    /// <summary>
    /// Kiểm tra các dòng đơn mua gắn dòng đề nghị: chỉ đơn mua; dòng đề nghị cùng công ty, cùng vật tư; đề nghị đã duyệt (dòng đã gắn từ trước trong <paramref name="keptLinks"/>
    /// thì đề nghị đã đóng vẫn được); tổng đặt của mọi đơn không vượt số đề nghị.
    /// </summary>
    public static async Task ValidateAsync(HakDbContext db, Guid companyId, InvoiceKind kind, IReadOnlyList<(int LineNo, Guid ItemId, decimal Quantity, Guid RequestLineId)> links,
        Guid? orderId, IReadOnlySet<Guid>? keptLinks = null)
    {
        if (links.Count == 0) return;
        if (kind != InvoiceKind.Purchase) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ đơn mua mới gắn được đề nghị mua hàng.");
        var ids = links.Select(l => l.RequestLineId).Distinct().ToList();
        var rows = await (from rl in db.PurchaseRequestLines join r in db.PurchaseRequests on rl.RequestId equals r.Id
                          where ids.Contains(rl.Id) && r.CompanyId == companyId
                          select new { rl.Id, rl.ItemId, rl.Quantity, rl.LineNo, r.Number, r.Status }).AsNoTracking().ToDictionaryAsync(x => x.Id);
        var ordered = await OrderedAsync(db, companyId, ids, orderId);
        foreach (var g in links.GroupBy(l => l.RequestLineId))
        {
            var first = g.First();
            if (!rows.TryGetValue(g.Key, out var rl)) throw new DomainException(ErrorCodes.NotFound, $"Dòng {first.LineNo}: dòng đề nghị mua hàng không tồn tại.");
            var allowed = rl.Status == PurchaseRequestStatus.Approved || rl.Status == PurchaseRequestStatus.Closed && keptLinks?.Contains(g.Key) == true;
            if (!allowed) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Dòng {first.LineNo}: đề nghị {rl.Number} chưa được duyệt hoặc đã đóng, hủy.");
            if (g.Any(l => l.ItemId != rl.ItemId)) throw new DomainException(ErrorCodes.OrderMismatch, $"Dòng {first.LineNo}: vật tư khác vật tư ở dòng {rl.LineNo} của đề nghị {rl.Number}.");
            var total = ordered.GetValueOrDefault(g.Key) + g.Sum(l => l.Quantity);
            if (total > rl.Quantity)
                throw new DomainException(ErrorCodes.OrderMismatch,
                    $"Dòng {first.LineNo}: dòng {rl.LineNo} của đề nghị {rl.Number} được duyệt {rl.Quantity.Vn()}, đã đặt {ordered.GetValueOrDefault(g.Key).Vn()}; không đặt thêm {g.Sum(l => l.Quantity).Vn()}.");
        }
    }
}

/// <summary>
/// Đề nghị mua vật tư, hàng hóa (khâu "nhận biết nhu cầu" của chu trình cung ứng, docs/10 mục 3). Không ghi Nhật ký, không đổi hạch toán, không thêm quyền:
/// lập, sửa, gửi duyệt, thu hồi, hủy, đóng = quyền lập phiếu kho hoặc hóa đơn; duyệt, từ chối = quyền duyệt chứng từ, khác người lập theo cài đặt công ty.
/// Lập đơn mua từ đề nghị đã duyệt đi qua <see cref="OrderService"/>, nên đơn vẫn theo mọi kiểm soát của đơn mua (nhà cung cấp đã duyệt, năm tài chính, xác nhận khác người lập).
/// </summary>
public sealed class PurchaseRequestService(HakDbContext db, AuditService audit, IClock clock, OrderService orders)
{
    public async Task<PurchaseRequestView> CreateAsync(SessionContext ctx, PurchaseRequestInput input)
    {
        ctx.RequireAny(Permissions.StockDocument, Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            var lines = await BuildAsync(ctx, input);
            var r = new PurchaseRequest
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1,
                Number = await Numbering.NextAsync(db, ctx.CompanyId, input.RequestDate, "PUR-DNMH"),
            };
            Apply(r, input, lines);
            db.PurchaseRequests.Add(r);
            await audit.AppendAsync(ctx.CompanyId, ctx, "purchase_request.create", "purchase_request", r.Id.ToString(), new { r.Number, lines = r.Lines.Count }, r.RowVersion);
            await db.SaveChangesAsync();
            return (await ViewsAsync(ctx, [r.Id]))[0];
        });
    }

    public async Task<PurchaseRequestView> UpdateAsync(SessionContext ctx, Guid id, long expectedRowVersion, PurchaseRequestInput input)
    {
        ctx.RequireAny(Permissions.StockDocument, Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            var r = await LoadAsync(ctx, id, expectedRowVersion);
            if (r.Status != PurchaseRequestStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đề nghị {r.Number} không còn nháp; thu hồi về nháp trước khi sửa.");
            var fy = await db.FiscalYears.AsNoTracking().FirstAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate <= r.RequestDate && f.EndDate >= r.RequestDate);
            if (input.RequestDate < fy.StartDate || input.RequestDate > fy.EndDate)
                throw new DomainException(ErrorCodes.ValidationFailed, "Không chuyển đề nghị sang năm tài chính khác (số đề nghị theo năm).");
            var lines = await BuildAsync(ctx, input);
            db.PurchaseRequestLines.RemoveRange(r.Lines);
            Apply(r, input, lines);
            db.PurchaseRequestLines.AddRange(r.Lines);
            r.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "purchase_request.update", "purchase_request", r.Id.ToString(), new { r.Number, lines = r.Lines.Count }, r.RowVersion);
            await db.SaveChangesAsync();
            return (await ViewsAsync(ctx, [r.Id]))[0];
        });
    }

    public Task<PurchaseRequestView> SubmitAsync(SessionContext ctx, Guid id, long expectedRowVersion) =>
        TransitionAsync(ctx, id, expectedRowVersion, "submit", (r, _) => { r.Submit(ctx.UserId, clock.UtcNow); return Task.CompletedTask; }, Permissions.StockDocument, Permissions.InvoiceDocument);

    public Task<PurchaseRequestView> RecallAsync(SessionContext ctx, Guid id, long expectedRowVersion) =>
        TransitionAsync(ctx, id, expectedRowVersion, "recall", (r, _) => { r.Recall(); return Task.CompletedTask; }, Permissions.StockDocument, Permissions.InvoiceDocument);

    public Task<PurchaseRequestView> DecideAsync(SessionContext ctx, Guid id, long expectedRowVersion, bool approve, string? note) =>
        TransitionAsync(ctx, id, expectedRowVersion, approve ? "approve" : "reject", async (r, _) =>
        {
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            r.Decide(approve, ctx.UserId, clock.UtcNow, note, company.RequireDistinctApprover);
        }, Permissions.VoucherApprove);

    /// <summary>Hủy đề nghị chưa có đơn mua nào (đơn đã hủy không tính). Đề nghị đã có đơn thì đóng phần còn lại.</summary>
    public Task<PurchaseRequestView> CancelAsync(SessionContext ctx, Guid id, long expectedRowVersion, string reason) =>
        TransitionAsync(ctx, id, expectedRowVersion, "cancel", async (r, _) =>
        {
            var lineIds = r.Lines.Select(l => l.Id).ToList();
            if (await (from l in db.TradeOrderLines join o in db.TradeOrders on l.OrderId equals o.Id
                       where l.PurchaseRequestLineId != null && lineIds.Contains(l.PurchaseRequestLineId.Value) && o.Status != OrderStatus.Cancelled select l.Id).AnyAsync())
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đề nghị {r.Number} đã có đơn mua; dùng chức năng đóng đề nghị.");
            r.Cancel(reason, ctx.UserId, clock.UtcNow);
        }, Permissions.StockDocument, Permissions.InvoiceDocument);

    public Task<PurchaseRequestView> CloseAsync(SessionContext ctx, Guid id, long expectedRowVersion, string reason) =>
        TransitionAsync(ctx, id, expectedRowVersion, "close", (r, _) => { r.Close(reason, ctx.UserId, clock.UtcNow); return Task.CompletedTask; },
            Permissions.StockDocument, Permissions.InvoiceDocument, Permissions.VoucherApprove);

    /// <summary>Lập đơn mua nháp từ đề nghị đã duyệt cho một nhà cung cấp, gồm các dòng đề nghị được chọn. Đơn vẫn phải xác nhận như đơn mua lập tay.</summary>
    public async Task<TradeOrder> CreateOrderAsync(SessionContext ctx, Guid id, PurchaseRequestOrderInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (input.Lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Chưa chọn dòng đề nghị nào để đặt.");
        return await db.InTransactionAsync(async () =>
        {
            var r = await db.PurchaseRequests.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Đề nghị mua hàng không tồn tại.");
            if (r.Status != PurchaseRequestStatus.Approved) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đề nghị {r.Number} chưa được duyệt hoặc đã đóng, hủy.");
            var lines = input.Lines.Select(l =>
            {
                var rl = r.Lines.FirstOrDefault(x => x.LineNo == l.LineNo) ?? throw new DomainException(ErrorCodes.NotFound, $"Đề nghị {r.Number} không có dòng {l.LineNo}.");
                return new OrderLineInput(rl.ItemId, l.Quantity, l.UnitPrice, VatRate: l.VatRate, Description: rl.Note, PurchaseRequestLineId: rl.Id);
            }).ToList();
            var order = await orders.CreateAsync(ctx, new OrderInput(InvoiceKind.Purchase, input.PartnerId, input.OrderDate ?? clock.Today(), $"Đặt hàng theo đề nghị {r.Number}: {r.Reason}", lines,
                input.ExpectedDate ?? r.NeededDate));
            await audit.AppendAsync(ctx.CompanyId, ctx, "purchase_request.order", "purchase_request", r.Id.ToString(), new { r.Number, order = order.Number, lines = lines.Count });
            await db.SaveChangesAsync();
            return order;
        });
    }

    public async Task<IReadOnlyList<PurchaseRequestView>> ListAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var ids = await db.PurchaseRequests.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId).OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Number)
            .Take(ListLimits.Rows).Select(r => r.Id).ToListAsync();
        return await ViewsAsync(ctx, ids);
    }

    public async Task<PurchaseRequestView> GetAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.ReportView);
        var views = await ViewsAsync(ctx, [id]);
        return views.Count == 1 ? views[0] : throw new DomainException(ErrorCodes.NotFound, "Đề nghị mua hàng không tồn tại.");
    }

    // ------------------------------------------------------------------ nội bộ

    private async Task<List<PurchaseRequestLine>> BuildAsync(SessionContext ctx, PurchaseRequestInput input)
    {
        if (input.Lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Đề nghị chưa có dòng vật tư.");
        if (string.IsNullOrWhiteSpace(input.Reason)) throw new DomainException(ErrorCodes.ValidationFailed, "Lý do đề nghị bắt buộc.");
        if (input.NeededDate < input.RequestDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày cần hàng không được trước ngày đề nghị.");
        if (!await db.FiscalYears.AnyAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate <= input.RequestDate && f.EndDate >= input.RequestDate))
            throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa ngày {input.RequestDate.Vn()}.");
        if (input.CostCenterId is { } cc && !await db.CostCenters.AnyAsync(c => c.Id == cc && c.CompanyId == ctx.CompanyId && c.IsActive))
            throw new DomainException(ErrorCodes.NotFound, "Bộ phận (trung tâm chi phí) không tồn tại hoặc đã ngừng dùng.");
        var itemIds = input.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var partnerIds = input.Lines.Where(l => l.SuggestedPartnerId != null).Select(l => l.SuggestedPartnerId!.Value).Distinct().ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && partnerIds.Contains(p.Id)).Select(p => p.Id).ToListAsync();
        var lines = new List<PurchaseRequestLine>();
        foreach (var l in input.Lines)
        {
            var n = lines.Count + 1;
            if (!items.TryGetValue(l.ItemId, out var item) || !item.IsActive) throw new DomainException(ErrorCodes.NotFound, $"Dòng {n}: vật tư không tồn tại hoặc đã ngừng dùng.");
            if (item.IsService) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: {item.Code} là dịch vụ; đề nghị mua hàng chỉ gồm vật tư, hàng hóa qua kho.");
            if (l.Quantity <= 0 || !MoneyMath.HasAtMostDecimals(l.Quantity, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: số lượng không hợp lệ.");
            if (l.EstimatedPrice is { } p && (p < 0 || !MoneyMath.HasAtMostDecimals(p, MoneyMath.StorageScale))) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: đơn giá dự kiến không hợp lệ.");
            if (l.SuggestedPartnerId is { } sp && !partners.Contains(sp)) throw new DomainException(ErrorCodes.PartnerWrongCompany, $"Dòng {n}: nhà cung cấp gợi ý không thuộc công ty.");
            lines.Add(new PurchaseRequestLine
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, LineNo = n, ItemId = l.ItemId, Quantity = l.Quantity, EstimatedPrice = l.EstimatedPrice,
                SuggestedPartnerId = l.SuggestedPartnerId, Note = NullIfBlank(l.Note),
            });
        }
        return lines;
    }

    private static void Apply(PurchaseRequest r, PurchaseRequestInput input, List<PurchaseRequestLine> lines)
    {
        r.RequestDate = input.RequestDate; r.NeededDate = input.NeededDate; r.Reason = input.Reason.Trim();
        r.Department = NullIfBlank(input.Department); r.CostCenterId = input.CostCenterId;
        foreach (var l in lines) l.RequestId = r.Id;
        r.Lines = lines;
    }

    private async Task<PurchaseRequest> LoadAsync(SessionContext ctx, Guid id, long expectedRowVersion)
    {
        var r = await db.PurchaseRequests.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Đề nghị mua hàng không tồn tại.");
        RowVersionCheck.Require(expectedRowVersion, r.RowVersion, $"Đề nghị {r.Number}");
        return r;
    }

    private async Task<PurchaseRequestView> TransitionAsync(SessionContext ctx, Guid id, long expectedRowVersion, string action, Func<PurchaseRequest, SessionContext, Task> change, params string[] anyOf)
    {
        ctx.RequireAny(anyOf);
        return await db.InTransactionAsync(async () =>
        {
            var r = await LoadAsync(ctx, id, expectedRowVersion);
            await change(r, ctx);
            r.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "purchase_request." + action, "purchase_request", r.Id.ToString(),
                new { r.Number, status = r.Status.ToString(), r.RejectNote, r.ApprovalNote, r.CloseReason }, r.RowVersion);
            await db.SaveChangesAsync();
            return (await ViewsAsync(ctx, [r.Id]))[0];
        });
    }

    /// <summary>Dựng màn xem cho nhiều đề nghị một lượt. Đã nhập, đã lập hóa đơn và tiền đã trả lấy từ tiến độ đơn (<see cref="OrderService"/>), không tính lại.</summary>
    private async Task<List<PurchaseRequestView>> ViewsAsync(SessionContext ctx, IReadOnlyList<Guid> ids)
    {
        if (ids.Count == 0) return [];
        var requests = await db.PurchaseRequests.AsNoTracking().Include(r => r.Lines).Where(r => r.CompanyId == ctx.CompanyId && ids.Contains(r.Id)).ToListAsync();
        var lineIds = requests.SelectMany(r => r.Lines).Select(l => l.Id).ToList();
        var ordered = await PurchaseRequestControl.OrderedAsync(db, ctx.CompanyId, lineIds);
        var linked = await db.TradeOrderLines.AsNoTracking().Where(l => l.PurchaseRequestLineId != null && lineIds.Contains(l.PurchaseRequestLineId.Value))
            .Select(l => new { RequestLineId = l.PurchaseRequestLineId!.Value, l.OrderId, l.LineNo }).ToListAsync();
        var orderIds = linked.Select(l => l.OrderId).Distinct().ToList();
        var orderList = await db.TradeOrders.AsNoTracking().Include(o => o.Lines).Where(o => o.CompanyId == ctx.CompanyId && orderIds.Contains(o.Id)).ToListAsync();
        var live = orderList.Where(o => o.Status != OrderStatus.Cancelled).ToList();
        var fulfil = live.Count == 0 ? new Dictionary<Guid, OrderFulfilment>() : (await orders.FulfilmentsAsync(ctx, live)).ToDictionary(x => x.Key, x => x.Value);
        var itemIds = requests.SelectMany(r => r.Lines).Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).Select(i => new { i.Id, i.Code, i.Name, i.Unit }).ToDictionaryAsync(i => i.Id);
        var partnerIds = requests.SelectMany(r => r.Lines).Where(l => l.SuggestedPartnerId != null).Select(l => l.SuggestedPartnerId!.Value).Concat(orderList.Select(o => o.PartnerId)).Distinct().ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => partnerIds.Contains(p.Id)).Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name);
        var userIds = requests.Select(r => r.CreatedBy).Concat(requests.Where(r => r.ApprovedBy != null).Select(r => r.ApprovedBy!.Value)).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var ccIds = requests.Where(r => r.CostCenterId != null).Select(r => r.CostCenterId!.Value).Distinct().ToList();
        var centers = await db.CostCenters.AsNoTracking().Where(c => ccIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        // Thành tiền dự kiến làm tròn từng dòng theo số lẻ của đồng tiền hạch toán, như phiếu in DNMH (PR 213); trước làm tròn 0 số lẻ nên lệch khi hạch toán USD (L11).
        var dp = await Hak.Application.Management.ManagementLedger.DecimalsAsync(db, ctx.CompanyId);

        var byId = requests.Select(r =>
        {
            var open = r.Status == PurchaseRequestStatus.Approved;
            var lines = r.Lines.OrderBy(l => l.LineNo).Select(l =>
            {
                var refs = linked.Where(x => x.RequestLineId == l.Id && fulfil.ContainsKey(x.OrderId)).ToList();
                var done = refs.Select(x => fulfil[x.OrderId].Lines.FirstOrDefault(fl => fl.LineNo == x.LineNo)).Where(fl => fl is not null).ToList();
                var o = ordered.GetValueOrDefault(l.Id);
                var item = items[l.ItemId];
                return new PurchaseRequestLineView(l.LineNo, l.Id, l.ItemId, item.Code, item.Name, item.Unit, l.Quantity, l.EstimatedPrice, l.SuggestedPartnerId,
                    l.SuggestedPartnerId is { } sp ? partners.GetValueOrDefault(sp) : null, l.Note, o, done.Sum(fl => fl!.StockPosted), done.Sum(fl => fl!.Invoiced),
                    open ? Math.Max(0, l.Quantity - o) : 0);
            }).ToList();
            var mine = linked.Where(x => r.Lines.Any(l => l.Id == x.RequestLineId)).Select(x => x.OrderId).Distinct().ToHashSet();
            var refsOut = orderList.Where(o => mine.Contains(o.Id)).OrderBy(o => o.OrderDate).ThenBy(o => o.Number, StringComparer.Ordinal)
                .Select(o => new PurchaseRequestOrderRef(o.Id, o.Number, o.Status, o.OrderDate, o.PartnerId, partners.GetValueOrDefault(o.PartnerId) ?? "")).ToList();
            var invoices = refsOut.Where(o => fulfil.ContainsKey(o.OrderId)).SelectMany(o => fulfil[o.OrderId].Invoices).GroupBy(i => i.InvoiceId).Select(g => g.First())
                .OrderBy(i => i.Number, StringComparer.Ordinal).ToList();
            var progress = r.Status is PurchaseRequestStatus.Approved or PurchaseRequestStatus.Closed
                ? lines.All(l => l.Ordered >= l.Quantity) ? "Full" : lines.Any(l => l.Ordered > 0) ? "Partial" : "None" : "None";
            return new PurchaseRequestView(r.Id, r.Number, r.RequestDate, r.NeededDate, r.Department, r.CostCenterId, r.CostCenterId is { } cc ? centers.GetValueOrDefault(cc) : null, r.Reason,
                r.Status, progress, r.RejectNote, r.ApprovalNote, r.CloseReason, r.CreatedBy, users.GetValueOrDefault(r.CreatedBy), r.ApprovedBy is { } ab ? users.GetValueOrDefault(ab) : null,
                r.CreatedAt, r.ApprovedAt, lines.Sum(l => MoneyMath.Round(l.Quantity * (l.EstimatedPrice ?? 0), dp)), r.RowVersion, lines, refsOut, invoices);
        }).ToDictionary(v => v.Id);
        return ids.Where(byId.ContainsKey).Select(i => byId[i]).ToList();
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
