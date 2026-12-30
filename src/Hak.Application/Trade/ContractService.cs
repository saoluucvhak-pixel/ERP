using System.Text.Json;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

public sealed record ContractLineInput(Guid ItemId, decimal CommittedQty, decimal UnitPrice, decimal DiscountRate = 0, decimal TaxRate = 0, string? Notes = null);
public sealed record ContractMilestoneInput(string Name, decimal? Percentage, decimal DueAmount, DateOnly DueDate);
/// <summary>
/// Nội dung hợp đồng khi lập hoặc sửa dự thảo. Loại tiền, tỷ giá, tiền thuế, ngày ký để trống (null) nghĩa là KHÔNG ĐỔI khi sửa,
/// và lấy mặc định (VND, 1, 0, chưa ký) khi lập mới; muốn xóa ngày ký đã có thì gửi <paramref name="ClearSignedDate"/>.
/// Nhờ vậy bản gửi thiếu trường (màn hình cũ, tích hợp) không ghi đè số đã có về mặc định.
/// </summary>
public sealed record ContractInput(InvoiceKind Kind, string Name, ContractCategory Category, Guid PartnerId, DateOnly EffectiveDate, DateOnly ExpirationDate,
    IReadOnlyList<ContractLineInput> Lines, DateOnly? SignedDate = null, string? Currency = null, decimal? ExchangeRate = null, string? PaymentTerms = null,
    decimal? TotalAmount = null, decimal? TaxAmount = null, IReadOnlyList<ContractMilestoneInput>? Milestones = null, bool ClearSignedDate = false);
public sealed record ContractLineChange(Guid ItemId, decimal QtyDelta);

/// <summary>Một dòng cam kết và tiến độ của nó (mục 40 khảo sát). <paramref name="OrderedQty"/> gồm cả đơn nháp vì đơn nháp đã giữ chỗ trong hạn mức;
/// <paramref name="DraftQty"/> là phần giữ chỗ của đơn nháp, <paramref name="ConfirmedQty"/> phần của đơn đã xác nhận hoặc đã đóng.
/// <paramref name="DeliveredQty"/>: hàng đã nhận / giao theo phiếu kho đã ghi sổ, dịch vụ đã nghiệm thu được xác nhận. <paramref name="InvoicedQty"/>: hóa đơn đã ghi sổ trừ hàng trả lại.</summary>
public sealed record ContractLineView(Guid Id, int LineNo, Guid ItemId, string ItemCode, string ItemName, string Unit, decimal CommittedQty, decimal UnitPrice, decimal DiscountRate, decimal TaxRate,
    decimal NetPrice, decimal CommittedAmount, decimal OrderedQty, decimal OrderedAmount, decimal RemainingQty, decimal? PercentDone, string? Notes,
    decimal DraftQty = 0, decimal ConfirmedQty = 0, decimal DeliveredQty = 0, decimal InvoicedQty = 0);
public sealed record ContractMilestoneView(Guid Id, string Name, decimal? Percentage, decimal DueAmount, DateOnly DueDate, decimal PaidAmount, string PaymentStatus, DateOnly? LastPaidDate,
    IReadOnlyList<MilestonePaymentView>? Payments = null);
/// <summary>Một lần thu / chi của mốc. Legacy: số cộng dồn từ trước khi lưu từng lần.</summary>
/// <param name="VoucherNumber">Chứng từ thu, chi đã gắn; trống là số nhập tay chưa xác minh.</param>
/// <param name="VoucherReversed">Chứng từ đã gắn bị đảo: lần này không còn tính vào số đã thanh toán.</param>
public sealed record MilestonePaymentView(Guid Id, decimal Amount, DateOnly PaidDate, string? Note, bool Legacy, DateTime RecordedAt, string RecordedBy,
    DateTime? CancelledAt = null, string? CancelledBy = null, string? CancelReason = null, Guid? VoucherId = null, string? VoucherNumber = null, bool VoucherReversed = false)
{
    public bool Verified => VoucherId is not null && !VoucherReversed;
}
public sealed record ContractAmendmentView(Guid Id, string Code, DateOnly AmendmentDate, string Summary, decimal ValueChange, DateOnly? NewExpirationDate);
public sealed record ContractDocumentView(Guid Id, string FileName, string FilePath, string? FileType, DateTime UploadedAt);
public sealed record ContractOrderView(Guid OrderId, string Number, DateOnly OrderDate, OrderStatus Status, decimal Amount);
/// <param name="PercentDone">Tỷ lệ thực hiện chung. Hợp đồng khung số lượng có các dòng khác đơn vị tính thì không cộng chung được (tấn với cái): để trống, xem theo từng dòng.</param>
/// <param name="MaxLinePercent">Hợp đồng khung số lượng: tỷ lệ của dòng dùng nhiều nhất, vì hạn mức kiểm theo từng dòng; cảnh báo "sắp hết hạn mức" dựa trên số này. Loại khác: bằng <paramref name="PercentDone"/>.</param>
public sealed record ContractRow(Guid Id, string Code, string Name, InvoiceKind Kind, ContractCategory Category, Guid PartnerId, string PartnerCode, string PartnerName, string Currency,
    DateOnly EffectiveDate, DateOnly ExpirationDate, decimal TotalAmount, decimal OrderedAmount, decimal? PercentDone, ContractStatus Status, bool Expired, int DaysToExpire, int Version,
    decimal? MaxLinePercent = null);
public sealed record ContractPage(IReadOnlyList<ContractRow> Items, int Total, bool HasMore);
public sealed record ContractView(ContractRow Header, string? PaymentTerms, DateOnly? SignedDate, decimal ExchangeRate, decimal TaxAmount, string? StatusReason,
    IReadOnlyList<ContractLineView> Lines, IReadOnlyList<ContractMilestoneView> Milestones, IReadOnlyList<ContractAmendmentView> Amendments,
    IReadOnlyList<ContractDocumentView> Documents, IReadOnlyList<ContractOrderView> Orders);

public sealed record PriceVarianceRow(Guid ContractId, string ContractCode, string ItemCode, string ItemName, decimal ContractPrice, decimal OrderedQty, decimal AveragePrice, decimal MinPrice, decimal MaxPrice, decimal VariancePercent);
public sealed record MilestoneScheduleRow(Guid ContractId, string ContractCode, InvoiceKind Kind, string PartnerName, Guid MilestoneId, string Name, DateOnly DueDate, decimal DueAmount, decimal PaidAmount, decimal Remaining, string PaymentStatus);
public sealed record ContractAlert(Guid ContractId, string ContractCode, string Kind, string Message, DateOnly? Date);

/// <summary>Một việc còn dở của hợp đồng khi thanh lý (mục 41 khảo sát). Kind: OPEN_ORDER, DRAFT_STOCK, NOT_DELIVERED, NOT_INVOICED, OPEN_INVOICE, MILESTONE_UNPAID.</summary>
public sealed record ContractOutstanding(string Kind, string Message, Guid? OrderId = null, Guid? InvoiceId = null, decimal? Amount = null);
/// <summary>Bảng tồn đọng trước khi thanh lý. Có dòng nào thì thanh lý cần quyền duyệt và lý do; thanh lý không xóa công nợ hay đóng đơn.</summary>
public sealed record ContractCloseCheck(Guid ContractId, string Code, IReadOnlyList<ContractOutstanding> Items)
{
    public bool Clean => Items.Count == 0;
}

/// <summary>
/// Quản lý hợp đồng mua bán (tệp phân tích quản lý hợp đồng trong ERP): dự thảo → duyệt (người duyệt khác người lập) → hiệu lực → đơn kế thừa trừ lùi → phụ lục → thanh lý.
/// Không ghi Nhật ký. Số đã thực hiện lấy từ đơn mua / đơn bán không hủy gắn với hợp đồng (một nguồn dữ liệu, không có sổ trừ lùi riêng).
/// </summary>
public sealed class ContractService(HakDbContext db, AuditService audit, IClock clock)
{
    private DateOnly Today => clock.Today();

    // ------------------------------------------------------------ dự thảo, duyệt

    public async Task<Contract> CreateAsync(SessionContext ctx, ContractInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            var c = new Contract { Id = Ids.New(), CompanyId = ctx.CompanyId, Kind = input.Kind, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1 };
            await ApplyAsync(ctx, c, input);
            c.Code = await NextCodeAsync(ctx.CompanyId, c.Kind, c.EffectiveDate);
            db.Contracts.Add(c);
            await audit.AppendAsync(ctx.CompanyId, ctx, "contract.create", "contract", c.Id.ToString(), new { c.Code, c.Kind, c.TotalAmount }, c.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    /// <summary>Sửa nội dung khi còn Nháp; mỗi lần sửa tăng số phiên bản. <paramref name="expectedVersion"/>: phiên bản người sửa đã mở; người khác lưu trước thì từ chối.</summary>
    public async Task<Contract> UpdateAsync(SessionContext ctx, Guid id, ContractInput input, int? expectedVersion = null)
    {
        ctx.Require(Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, id);
            if (expectedVersion is { } ev && c.Version != ev)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Hợp đồng {c.Code} vừa được người khác lưu (phiên bản {c.Version}, bạn đang sửa phiên bản {ev}). Tải lại rồi sửa tiếp.");
            if (c.Status != ContractStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hợp đồng {c.Code} đã gửi duyệt; chỉnh sửa bằng phụ lục.");
            if (input.Kind != c.Kind) throw new DomainException(ErrorCodes.ValidationFailed, "Không đổi loại hợp đồng mua / bán.");
            foreach (var l in c.Lines.ToList()) db.ContractLines.Remove(l);
            foreach (var m in c.Milestones.ToList()) db.ContractMilestones.Remove(m);
            c.Lines.Clear(); c.Milestones.Clear();
            await ApplyAsync(ctx, c, input);
            // Dòng, mốc mới có khóa Guid đặt sẵn: chỉ gắn vào danh sách thì EF coi là bản ghi cũ và cập nhật (0 dòng → báo xung đột), nên phải khai là thêm mới.
            db.ContractLines.AddRange(c.Lines); db.ContractMilestones.AddRange(c.Milestones);
            c.Version++; c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "contract.update", "contract", c.Id.ToString(), new { c.Code, c.Version, c.TotalAmount }, c.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    public Task<Contract> SubmitAsync(SessionContext ctx, Guid id, int? expectedVersion = null) => TransitionAsync(ctx, id, Permissions.InvoiceDocument, "contract.submit", (c, _) =>
    {
        if (c.Lines.Count == 0 && c.Category != ContractCategory.Value) throw new DomainException(ErrorCodes.VoucherNoLines, "Hợp đồng chưa có dòng hàng hóa.");
        c.Move(ContractStatus.Draft, ContractStatus.PendingApproval); c.SubmittedBy = ctx.UserId;
        return Task.CompletedTask;
    }, expectedVersion);

    /// <summary>Duyệt (→ Hiệu lực) hoặc từ chối (→ Nháp, cần lý do). Người duyệt khác người lập khi công ty bắt buộc tách người.</summary>
    public Task<Contract> DecideAsync(SessionContext ctx, Guid id, bool approve, string? note, int? expectedVersion = null) => TransitionAsync(ctx, id, Permissions.VoucherApprove, approve ? "contract.approve" : "contract.reject", (c, company) =>
    {
        if (c.Status != ContractStatus.PendingApproval) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hợp đồng {c.Code} không ở trạng thái chờ duyệt.");
        if (company.RequireDistinctApprover && c.CreatedBy == ctx.UserId) throw new DomainException(ErrorCodes.SodViolation, "Người duyệt hợp đồng không được trùng người lập.");
        if (!approve && string.IsNullOrWhiteSpace(note)) throw new DomainException(ErrorCodes.ReasonRequired, "Từ chối hợp đồng phải có lý do.");
        if (approve) { c.Move(ContractStatus.PendingApproval, ContractStatus.Active); c.ApprovedBy = ctx.UserId; c.ApprovedAt = clock.UtcNow; c.SignedDate ??= Today; }
        else { c.Move(ContractStatus.PendingApproval, ContractStatus.Draft); c.StatusReason = note!.Trim(); }
        return Task.CompletedTask;
    }, expectedVersion);

    /// <summary>
    /// Thanh lý / đóng hợp đồng đã thực hiện đủ hoặc hết hiệu lực (mục 41 khảo sát). Trước khi đóng, xét bảng tồn đọng (<see cref="CloseCheckAsync"/>): còn việc dở thì
    /// cần quyền duyệt chứng từ và lý do, bảng tồn đọng lúc đó ghi vào nhật ký. Thanh lý không đụng đơn, chứng từ hay công nợ: công nợ còn lại vẫn phải thu, phải trả như cũ.
    /// </summary>
    public Task<Contract> CompleteAsync(SessionContext ctx, Guid id, string? note, int? expectedVersion = null) => TransitionAsync(ctx, id, Permissions.InvoiceDocument, "contract.complete", async (c, _) =>
    {
        if (c.Status != ContractStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hợp đồng {c.Code} không ở trạng thái đang hiệu lực.");
        var check = await CheckAsync(ctx, c);
        if (!check.Clean)
        {
            if (string.IsNullOrWhiteSpace(note))
                throw new DomainException(ErrorCodes.ReasonRequired, $"Hợp đồng {c.Code} còn {check.Items.Count} việc chưa xong ({string.Join("; ", check.Items.Take(3).Select(i => i.Message))}{(check.Items.Count > 3 ? "; …" : "")}). "
                    + "Thanh lý khi còn việc dở cần người có quyền duyệt và ghi lý do.");
            ctx.Require(Permissions.VoucherApprove);
            await audit.AppendAsync(ctx.CompanyId, ctx, "contract.complete_outstanding", "contract", c.Id.ToString(), new { c.Code, reason = note!.Trim(), outstanding = check.Items }, c.RowVersion);
        }
        c.Move(ContractStatus.Active, ContractStatus.Completed); c.StatusReason = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }, expectedVersion);

    /// <summary>Bảng tồn đọng của hợp đồng để xem trước khi thanh lý; chỉ đọc.</summary>
    public async Task<ContractCloseCheck> CloseCheckAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.ReportView);
        var c = await db.Contracts.AsNoTracking().Include(x => x.Lines).Include(x => x.Milestones).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Hợp đồng không tồn tại.");
        return await CheckAsync(ctx, c);
    }

    private async Task<ContractCloseCheck> CheckAsync(SessionContext ctx, Contract c)
    {
        var items = new List<ContractOutstanding>();
        var orders = await db.TradeOrders.AsNoTracking().Include(o => o.Lines).Where(o => o.ContractId == c.Id && o.Status != OrderStatus.Cancelled).OrderBy(o => o.OrderDate).ThenBy(o => o.Number).ToListAsync();
        var itemIds = orders.SelectMany(o => o.Lines).Select(l => l.ItemId).Distinct().ToList();
        var codes = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => (i.Code, i.Unit, i.IsService));
        // Thanh lý đã kiểm quyền thanh lý ở CompleteAsync (xem trước thì CloseCheckAsync kiểm quyền xem): tiến độ đơn lấy không qua quyền xem báo cáo (L4, rà 30/12/2026).
        var fulfil = orders.Count == 0 ? new Dictionary<Guid, OrderFulfilment>() : (await new OrderService(db, audit, clock).FulfilmentsCoreAsync(ctx, orders)).ToDictionary(x => x.Key, x => x.Value);
        var ids = orders.Select(o => o.Id).ToList();
        var accepted = (await (from l in db.ServiceAcceptanceLines join a in db.ServiceAcceptances on l.AcceptanceId equals a.Id
                               where ids.Contains(a.OrderId) && a.Status == ApprovalStatus.Approved select new { a.OrderId, l.OrderLineNo, l.Quantity }).AsNoTracking().ToListAsync())
            .GroupBy(x => (x.OrderId, x.OrderLineNo)).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        var (got, give) = c.Kind == InvoiceKind.Sales ? ("giao", "thu") : ("nhận", "trả");
        foreach (var o in orders)
        {
            if (o.Status is OrderStatus.Draft or OrderStatus.Confirmed)
                items.Add(new("OPEN_ORDER", $"Đơn {o.Number} còn {(o.Status == OrderStatus.Draft ? "nháp" : "mở")}", o.Id));
            foreach (var f in fulfil[o.Id].Lines)
            {
                var (code, unit, service) = codes[f.ItemId];
                var done = f.StockPosted + accepted.GetValueOrDefault((o.Id, f.LineNo));
                if (f.StockDraft > 0) items.Add(new("DRAFT_STOCK", $"Đơn {o.Number} dòng {f.LineNo} ({code}) có phiếu kho nháp {f.StockDraft.Vn()} {unit}", o.Id));
                if (o.Status == OrderStatus.Confirmed && f.Ordered - done > 0)
                    items.Add(new("NOT_DELIVERED", $"Đơn {o.Number} dòng {f.LineNo} ({code}) chưa {got} {(f.Ordered - done).Vn()} {unit}", o.Id));
                // StockPosted là số đã nhận / giao theo phiếu kho của đơn, KHÔNG trừ hàng trả lại (phiếu trả hàng không gắn đơn); Invoiced là hóa đơn thường, ReturnedQty là
                // hóa đơn trả hàng. Hàng trả lại giảm cả hai phía như nhau, nên phần chưa lập hóa đơn = StockPosted − Invoiced (T7, rà 30/12/2026: trước trừ hàng trả lại hai lần).
                var notInvoiced = f.StockPosted - f.Invoiced;
                if (!service && notInvoiced > 0)
                    items.Add(new("NOT_INVOICED", $"Đơn {o.Number} dòng {f.LineNo} ({code}) đã {got} {notInvoiced.Vn()} {unit} chưa lập hóa đơn", o.Id));
            }
        }
        foreach (var inv in fulfil.Values.SelectMany(f => f.Invoices).Where(i => i.Purpose == InvoicePurpose.Normal && i.Open > 0).GroupBy(i => i.InvoiceId).Select(g => g.First()))
            items.Add(new("OPEN_INVOICE", $"Hóa đơn {inv.Number} còn phải {give} {inv.Open.Vn(0)}", null, inv.InvoiceId, inv.Open));
        // Số đã trả của mốc tính như màn xem (GetAsync): lần gắn chứng từ thu, chi đã bị đảo không còn tính (T8, rà 30/12/2026). Không ghi lại vào mốc.
        var paid = await EffectivePaidAsync(c);
        foreach (var m in c.Milestones.OrderBy(m => m.DueDate).Where(m => m.DueAmount - paid[m.Id] > 0))
            items.Add(new("MILESTONE_UNPAID", $"Mốc \"{m.Name}\" còn {(m.DueAmount - paid[m.Id]).Vn(0)} chưa thanh toán", null, null, m.DueAmount - paid[m.Id]));
        return new ContractCloseCheck(c.Id, c.Code, items);
    }

    /// <summary>
    /// Số đã thanh toán của từng mốc, bỏ các lần gắn chứng từ đã đảo, như <see cref="GetAsync"/>: mốc có lần gắn chứng từ đã đảo thì tính lại từ các lần còn hiệu lực;
    /// mốc khác giữ số đã lưu (gồm số cộng dồn cũ chưa dựng thành từng lần). Chỉ đọc, không đổi mốc đang theo dõi.
    /// </summary>
    private async Task<Dictionary<Guid, decimal>> EffectivePaidAsync(Contract c)
    {
        var mids = c.Milestones.Select(m => m.Id).ToList();
        var paid = await db.ContractMilestonePayments.AsNoTracking().Where(p => mids.Contains(p.MilestoneId)).ToListAsync();
        var reversed = await ReversedAsync(paid.Where(p => p.VoucherId != null).Select(p => p.VoucherId!.Value).Distinct().ToList());
        var byMilestone = paid.ToLookup(p => p.MilestoneId);
        return c.Milestones.ToDictionary(m => m.Id, m => byMilestone[m.Id].Any(p => p.VoucherId is { } vid && reversed.Contains(vid))
            ? byMilestone[m.Id].Where(p => p.CancelledAt == null && (p.VoucherId is not { } vid || !reversed.Contains(vid))).Sum(p => p.Amount)
            : m.PaidAmount);
    }

    public async Task<Contract> CancelAsync(SessionContext ctx, Guid id, string reason, int? expectedVersion = null)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Hủy hợp đồng phải có lý do.");
        return await TransitionAsync(ctx, id, Permissions.InvoiceDocument, "contract.cancel", async (c, _) =>
        {
            if (c.Status is not (ContractStatus.Draft or ContractStatus.PendingApproval or ContractStatus.Active))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hợp đồng {c.Code} không hủy được ở trạng thái hiện tại.");
            if (await db.TradeOrders.AnyAsync(o => o.ContractId == c.Id && o.Status != OrderStatus.Cancelled))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hợp đồng {c.Code} đã có đơn hàng kế thừa; hủy các đơn đó hoặc thanh lý hợp đồng.");
            c.Status = ContractStatus.Cancelled; c.StatusReason = reason.Trim();
        }, expectedVersion);
    }

    // ------------------------------------------------------------ phụ lục, mốc, tài liệu

    /// <summary>Phụ lục cho hợp đồng đang hiệu lực: tăng / giảm giá trị, đổi số lượng cam kết theo dòng, gia hạn. Mã {mã HĐ}-A{số}.</summary>
    public async Task<ContractAmendment> AmendAsync(SessionContext ctx, Guid id, DateOnly date, string summary, decimal valueChange, DateOnly? newExpiration, IReadOnlyList<ContractLineChange>? lineChanges = null)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (string.IsNullOrWhiteSpace(summary)) throw new DomainException(ErrorCodes.ValidationFailed, "Tóm tắt nội dung phụ lục bắt buộc.");
        if (!MoneyMath.HasAtMostDecimals(valueChange, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Giá trị thay đổi không hợp lệ.");
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, id);
            if (c.Status != ContractStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chỉ lập phụ lục cho hợp đồng đang hiệu lực; {c.Code} đang ở trạng thái {c.Status}.");
            if (newExpiration is { } ne && ne <= c.ExpirationDate) throw new DomainException(ErrorCodes.ValidationFailed, "Hạn mới phải sau hạn hiện tại.");
            var ordered = await OrderedByItemAsync(c);
            var dp = (await ContractControl.DecimalsAsync(db))[c.Currency];
            decimal fromLines = 0;
            foreach (var ch in lineChanges ?? [])
            {
                var line = c.Lines.FirstOrDefault(l => l.ItemId == ch.ItemId) ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư không có trong hợp đồng.");
                var qty = line.CommittedQty + ch.QtyDelta;
                if (qty < 0 || !MoneyMath.HasAtMostDecimals(ch.QtyDelta, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng cam kết sau phụ lục không hợp lệ.");
                if (qty < ordered.GetValueOrDefault(line.ItemId).Qty) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng cam kết không được thấp hơn số đã đặt hàng.");
                var before = line.CommittedAmount(dp);
                line.CommittedQty = qty; fromLines += line.CommittedAmount(dp) - before;
            }
            if (c.TotalAmount + valueChange + fromLines < 0) throw new DomainException(ErrorCodes.ValidationFailed, "Giá trị hợp đồng sau phụ lục không được âm.");
            c.TotalAmount += valueChange + fromLines;
            if (newExpiration is { } e) c.ExpirationDate = e;
            c.RowVersion++;
            var n = await db.ContractAmendments.CountAsync(a => a.ContractId == c.Id) + 1;
            var a = new ContractAmendment { Id = Ids.New(), ContractId = c.Id, CompanyId = ctx.CompanyId, Code = $"{c.Code}-A{n:D2}", AmendmentDate = date, Summary = summary.Trim(), ValueChange = valueChange + fromLines,
                NewExpirationDate = newExpiration, LineChangesJson = lineChanges is { Count: > 0 } ? JsonSerializer.Serialize(lineChanges) : null, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
            db.ContractAmendments.Add(a);
            await audit.AppendAsync(ctx.CompanyId, ctx, "contract.amend", "contract", c.Id.ToString(), new { a.Code, a.ValueChange, newExpiration }, c.RowVersion);
            await db.SaveChangesAsync();
            return a;
        });
    }

    /// <summary>
    /// Ghi nhận một lần thu / chi vào mốc thanh toán. Mỗi lần lưu riêng; số đã trả là tổng các lần, ngày trả gần nhất là ngày lớn nhất trong các lần,
    /// nên nhập bù một lần có ngày sớm hơn không kéo lùi ngày trả gần nhất. Mốc đã có số cộng dồn từ trước được dựng lại thành một lần (Legacy) trước khi thêm.
    /// </summary>
    public async Task<ContractMilestone> RecordPaymentAsync(SessionContext ctx, Guid contractId, Guid milestoneId, decimal amount, DateOnly date, string? note = null)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (amount <= 0 || !MoneyMath.HasAtMostDecimals(amount, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền phải lớn hơn 0.");
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, contractId);
            if (c.Status is not (ContractStatus.Active or ContractStatus.Completed)) throw new DomainException(ErrorCodes.InvalidStateTransition, "Hợp đồng chưa hiệu lực.");
            var m = c.Milestones.FirstOrDefault(x => x.Id == milestoneId) ?? throw new DomainException(ErrorCodes.NotFound, "Mốc thanh toán không tồn tại.");
            var payments = await db.ContractMilestonePayments.Where(p => p.MilestoneId == m.Id && p.CancelledAt == null).ToListAsync();
            if (payments.Count == 0 && await db.ContractMilestonePayments.AnyAsync(p => p.MilestoneId == m.Id)) m.PaidAmount = 0;   // mọi lần đã hủy: không dựng lại số cũ
            if (payments.Count == 0 && m.PaidAmount > 0)
                payments.Add(Payment(ctx, m, m.PaidAmount, m.LastPaidDate ?? date, "Số đã ghi nhận trước khi lưu từng lần", legacy: true));
            var reversed = await ReversedAsync(payments.Where(p => p.VoucherId != null).Select(p => p.VoucherId!.Value).ToList());
            if (payments.Where(p => p.VoucherId is not { } vid || !reversed.Contains(vid)).Sum(p => p.Amount) + amount > m.DueAmount)
                throw new DomainException(ErrorCodes.ValidationFailed, "Tổng đã thanh toán vượt số phải thanh toán của mốc.");
            payments.Add(Payment(ctx, m, amount, date, string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 500)], legacy: false));
            foreach (var p in payments.Where(p => db.Entry(p).State == EntityState.Detached)) db.ContractMilestonePayments.Add(p);
            Recompute(m, payments.Where(p => p.VoucherId is not { } vid || !reversed.Contains(vid)).ToList()); c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "contract.milestone_paid", "contract", c.Id.ToString(), new { c.Code, m.Name, amount, date, paid = m.PaidAmount, lastPaid = m.LastPaidDate }, c.RowVersion);
            await db.SaveChangesAsync();
            return m;
        });
    }

    /// <summary>
    /// Ghi nhận lần thanh toán của mốc từ chứng từ thu, chi đã ghi sổ (quyết định 24): số tiền lấy từ dòng công nợ của đúng đối tác (Có phải thu với hợp đồng bán, Nợ phải trả
    /// với hợp đồng mua), bằng nguyên tệ khi hợp đồng không bằng đồng tiền hạch toán; ngày là ngày ghi sổ của chứng từ. Một chứng từ chia được cho nhiều mốc, tổng không vượt số của chứng từ.
    /// Chứng từ chưa ghi sổ, đã đảo, là chứng từ đảo, chứng từ của hóa đơn hoặc không có dòng tiền thì từ chối. Lần thanh toán từ chứng từ là đã xác minh; lần nhập tay giữ là chưa xác minh.
    /// </summary>
    public async Task<ContractMilestone> RecordPaymentFromVoucherAsync(SessionContext ctx, Guid contractId, Guid milestoneId, string voucherNumber, decimal? amount = null)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (string.IsNullOrWhiteSpace(voucherNumber)) throw new DomainException(ErrorCodes.ValidationFailed, "Nhập số chứng từ thu, chi.");
        if (amount is { } a0 && (a0 <= 0 || !MoneyMath.HasAtMostDecimals(a0, MoneyMath.StorageScale))) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền phải lớn hơn 0.");
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, contractId);
            if (c.Status is not (ContractStatus.Active or ContractStatus.Completed)) throw new DomainException(ErrorCodes.InvalidStateTransition, "Hợp đồng chưa hiệu lực.");
            var m = c.Milestones.FirstOrDefault(x => x.Id == milestoneId) ?? throw new DomainException(ErrorCodes.NotFound, "Mốc thanh toán không tồn tại.");
            var number = voucherNumber.Trim();
            var v = await db.Vouchers.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == ctx.CompanyId && x.Number == number)
                    ?? throw new DomainException(ErrorCodes.NotFound, $"Không có chứng từ {number}.");
            if (v.Status != VoucherStatus.Posted) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {number} chưa ghi sổ.");
            if (await ReversedAsync([v.Id]) is { Count: > 0 }) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {number} đã bị đảo.");
            // Chỉ chứng từ thu, chi tiền: chứng từ đảo, chứng từ của hóa đơn (trả hàng, giảm giá cũng ghi Có phải thu / Nợ phải trả) và chứng từ không có dòng tiền mặt, tiền gửi thì từ chối.
            if (v.ReversesVoucherId is not null || v.VoucherType == VoucherTypes.Reversal)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ {number} là chứng từ đảo, không phải chứng từ thu, chi tiền.");
            if (v.SourceSystem == InvoiceService.Source)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ {number} là chứng từ của hóa đơn (trả hàng, giảm giá...), không phải chứng từ thu, chi tiền.");
            if (!await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join acc in db.Accounts on l.AccountId equals acc.Id
                        where e.VoucherId == v.Id && acc.CashKind != CashKind.None select l.Id).AnyAsync())
                throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ {number} không có dòng tiền mặt, tiền gửi: chỉ ghi nhận mốc từ chứng từ thu, chi tiền.");
            var functional = await db.Companies.AsNoTracking().Where(x => x.Id == ctx.CompanyId).Select(x => x.FunctionalCurrency).FirstAsync();
            var side = c.Kind == InvoiceKind.Sales ? Side.Credit : Side.Debit;
            var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join acc in db.Accounts on l.AccountId equals acc.Id
                               where e.VoucherId == v.Id && l.PartnerId == c.PartnerId && acc.OpenItemNature != OpenItemNature.None
                               select new { l.Side, l.Amount, l.ForeignCurrency, l.ForeignAmount }).AsNoTracking().ToListAsync();
            var foreign = c.Currency != functional;
            var total = lines.Where(l => !foreign || l.ForeignCurrency == c.Currency).Sum(l => (l.Side == side ? 1 : -1) * (foreign ? l.ForeignAmount ?? 0 : l.Amount));
            if (total <= 0)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ {number} không có khoản {(c.Kind == InvoiceKind.Sales ? "thu của khách" : "trả cho nhà cung cấp")} này{(foreign ? $" bằng {c.Currency}" : "")} trên tài khoản công nợ.");
            var used = await db.ContractMilestonePayments.Where(p => p.CompanyId == ctx.CompanyId && p.VoucherId == v.Id && p.CancelledAt == null).SumAsync(p => (decimal?)p.Amount) ?? 0;
            var payments = await db.ContractMilestonePayments.Where(p => p.MilestoneId == m.Id && p.CancelledAt == null).ToListAsync();
            if (payments.Count == 0 && await db.ContractMilestonePayments.AnyAsync(p => p.MilestoneId == m.Id)) m.PaidAmount = 0;
            if (payments.Count == 0 && m.PaidAmount > 0)
                payments.Add(Payment(ctx, m, m.PaidAmount, m.LastPaidDate ?? v.PostingDate, "Số đã ghi nhận trước khi lưu từng lần", legacy: true));
            var reversed = await ReversedAsync(payments.Where(p => p.VoucherId != null).Select(p => p.VoucherId!.Value).ToList());
            var paid = payments.Where(p => p.VoucherId is not { } vid || !reversed.Contains(vid)).Sum(p => p.Amount);
            var take = amount ?? Math.Min(total - used, m.DueAmount - paid);
            if (take <= 0) throw new DomainException(ErrorCodes.ValidationFailed, total - used <= 0 ? $"Chứng từ {number} đã gắn hết cho các mốc khác." : "Mốc đã thanh toán đủ.");
            if (take > total - used) throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ {number} còn {(total - used).Vn()} chưa gắn mốc, ít hơn số muốn ghi nhận.");
            if (paid + take > m.DueAmount) throw new DomainException(ErrorCodes.ValidationFailed, "Tổng đã thanh toán vượt số phải thanh toán của mốc.");
            var pay = Payment(ctx, m, take, v.PostingDate, v.Number, legacy: false);
            pay.VoucherId = v.Id;
            payments.Add(pay);
            foreach (var p in payments.Where(p => db.Entry(p).State == EntityState.Detached)) db.ContractMilestonePayments.Add(p);
            Recompute(m, payments.Where(p => p.VoucherId is not { } vid || !reversed.Contains(vid)).ToList()); c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "contract.milestone_paid", "contract", c.Id.ToString(), new { c.Code, m.Name, amount = take, date = v.PostingDate, voucher = v.Number, paid = m.PaidAmount, lastPaid = m.LastPaidDate }, c.RowVersion);
            await db.SaveChangesAsync();
            return m;
        });
    }

    /// <summary>Chứng từ trong danh sách đã có chứng từ đảo được ghi sổ.</summary>
    private async Task<HashSet<Guid>> ReversedAsync(IReadOnlyCollection<Guid> ids)
        => ids.Count == 0 ? [] : (await db.Vouchers.AsNoTracking().Where(r => r.ReversesVoucherId != null && ids.Contains(r.ReversesVoucherId!.Value) && r.Status == VoucherStatus.Posted)
            .Select(r => r.ReversesVoucherId!.Value).ToListAsync()).ToHashSet();

    public async Task<ContractDocument> AddDocumentAsync(SessionContext ctx, Guid contractId, string fileName, string filePath, string? fileType)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (string.IsNullOrWhiteSpace(fileName) || string.IsNullOrWhiteSpace(filePath)) throw new DomainException(ErrorCodes.ValidationFailed, "Tên tệp và đường dẫn bắt buộc.");
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, contractId);
            var d = new ContractDocument { Id = Ids.New(), ContractId = c.Id, CompanyId = ctx.CompanyId, FileName = fileName.Trim(), FilePath = filePath.Trim(), FileType = string.IsNullOrWhiteSpace(fileType) ? null : fileType.Trim(), UploadedAt = clock.UtcNow, UploadedBy = ctx.UserId };
            db.ContractDocuments.Add(d);
            await audit.AppendAsync(ctx.CompanyId, ctx, "contract.document", "contract", c.Id.ToString(), new { c.Code, d.FileName }, c.RowVersion);
            await db.SaveChangesAsync();
            return d;
        });
    }

    // ------------------------------------------------------------ xem, báo cáo

    /// <summary>Hợp đồng còn chọn được khi lập đơn: đang hiệu lực, chưa hết hạn. Lọc trước, không cắt số dòng, để hợp đồng cũ vẫn chọn được.</summary>
    public async Task<IReadOnlyList<ContractRow>> UsableAsync(SessionContext ctx, InvoiceKind? kind = null)
        => (await ListCoreAsync(ctx, kind, [ContractStatus.Active], null)).Where(r => !r.Expired).ToList();

    /// <summary>Danh sách hiển thị: tối đa 500 hợp đồng (mã giảm dần). KHÔNG dùng cho cảnh báo hay quyết định nghiệp vụ — dùng <see cref="ListCoreAsync"/> với đúng bộ lọc.</summary>
    public Task<IReadOnlyList<ContractRow>> ListAsync(SessionContext ctx, InvoiceKind? kind = null)
        => ListCoreAsync(ctx, kind, null, 500);

    /// <summary>Phân trang phía máy chủ (mã giảm dần): trả đúng một trang kèm tổng số hợp đồng khớp và cờ còn thêm, để giao diện tải được MỌI hợp đồng.</summary>
    public async Task<ContractPage> ListPageAsync(SessionContext ctx, InvoiceKind? kind, int skip, int take)
    {
        ctx.Require(Permissions.ReportView);
        skip = Math.Max(0, skip); take = Math.Clamp(take, 1, 500);
        var q = db.Contracts.AsNoTracking().Where(c => c.CompanyId == ctx.CompanyId);
        if (kind != null) q = q.Where(c => c.Kind == kind);
        var total = await q.CountAsync();
        var rows = await q.Include(c => c.Lines).OrderByDescending(c => c.Code).Skip(skip).Take(take).ToListAsync();
        return new ContractPage(await RowsAsync(rows), total, skip + rows.Count < total);
    }

    /// <summary>Lọc theo công ty/loại/trạng thái TRƯỚC khi giới hạn số dòng; <paramref name="take"/> null = toàn bộ tập khớp.</summary>
    private async Task<IReadOnlyList<ContractRow>> ListCoreAsync(SessionContext ctx, InvoiceKind? kind, ContractStatus[]? statuses, int? take)
    {
        ctx.Require(Permissions.ReportView);
        var q = db.Contracts.AsNoTracking().Include(c => c.Lines).Where(c => c.CompanyId == ctx.CompanyId);
        if (kind != null) q = q.Where(c => c.Kind == kind);
        if (statuses != null) q = q.Where(c => statuses.Contains(c.Status));
        var ordered = q.OrderByDescending(c => c.Code);
        var rows = take is { } n ? await ordered.Take(n).ToListAsync() : await ordered.ToListAsync();
        return await RowsAsync(rows);
    }

    public async Task<ContractView> GetAsync(SessionContext ctx, Guid id, Guid? editingOrder = null)
    {
        ctx.Require(Permissions.ReportView);
        var c = await db.Contracts.AsNoTracking().Include(x => x.Lines).Include(x => x.Milestones).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Hợp đồng không tồn tại.");
        var header = (await RowsAsync([c]))[0];
        var dp = (await ContractControl.DecimalsAsync(db))[c.Currency];
        var ordered = await OrderedByItemAsync(c, editingOrder);
        var itemIds = c.Lines.Select(l => l.ItemId).ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var orders = await db.TradeOrders.AsNoTracking().Include(o => o.Lines).Where(o => o.ContractId == id).OrderBy(o => o.OrderDate).ToListAsync();
        var progress = await ProgressByItemAsync(ctx, orders.Where(o => o.Status != OrderStatus.Cancelled && o.Id != editingOrder).ToList());
        var lines = c.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var o = ordered.GetValueOrDefault(l.ItemId);
            var g = progress.GetValueOrDefault(l.ItemId);
            var it = items[l.ItemId];
            return new ContractLineView(l.Id, l.LineNo, l.ItemId, it.Code, it.Name, it.Unit, l.CommittedQty, l.UnitPrice, l.DiscountRate, l.TaxRate, l.NetPrice, l.CommittedAmount(dp), o.Qty, o.Amount,
                l.CommittedQty - o.Qty, LinePercent(o.Qty, l.CommittedQty), l.Notes, g.Draft, g.Confirmed, g.Delivered, g.Invoiced);
        }).ToList();
        var paid = await db.ContractMilestonePayments.AsNoTracking().Where(p => p.ContractId == id).ToListAsync();
        var who = paid.Select(p => p.RecordedBy).Concat(paid.Where(p => p.CancelledBy != null).Select(p => p.CancelledBy!.Value)).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => who.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var byMilestone = paid.ToLookup(p => p.MilestoneId);
        // Chứng từ đã gắn bị đảo sau khi ghi nhận: lần đó không còn tính vào số đã thanh toán và ngày trả gần nhất (chỉ trên bản xem, không ghi lại).
        var reversed = await ReversedAsync(paid.Where(p => p.VoucherId != null).Select(p => p.VoucherId!.Value).Distinct().ToList());
        var vnums = await db.Vouchers.AsNoTracking().Where(v => paid.Select(p => p.VoucherId).Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Number);
        foreach (var m in c.Milestones.Where(m => byMilestone[m.Id].Any(p => p.VoucherId is { } vid && reversed.Contains(vid))))
            Recompute(m, byMilestone[m.Id].Where(p => p.CancelledAt == null && (p.VoucherId is not { } vid || !reversed.Contains(vid))).ToList());
        var ms = c.Milestones.OrderBy(m => m.DueDate).Select(m => new ContractMilestoneView(m.Id, m.Name, m.Percentage, m.DueAmount, m.DueDate, m.PaidAmount, m.PaymentStatus(Today), m.LastPaidDate,
            byMilestone[m.Id].OrderBy(p => p.PaidDate).ThenBy(p => p.RecordedAt).Select(p => new MilestonePaymentView(p.Id, p.Amount, p.PaidDate, p.Note, p.Legacy, p.RecordedAt, names.GetValueOrDefault(p.RecordedBy, ""),
                p.CancelledAt, p.CancelledBy is { } x ? names.GetValueOrDefault(x) : null, p.CancelReason, p.VoucherId, p.VoucherId is { } vi ? vnums.GetValueOrDefault(vi) : null,
                p.VoucherId is { } vr && reversed.Contains(vr))).ToList())).ToList();
        var am = await db.ContractAmendments.AsNoTracking().Where(a => a.ContractId == id).OrderBy(a => a.Code).Select(a => new ContractAmendmentView(a.Id, a.Code, a.AmendmentDate, a.Summary, a.ValueChange, a.NewExpirationDate)).ToListAsync();
        var docs = await db.ContractDocuments.AsNoTracking().Where(d => d.ContractId == id).OrderBy(d => d.UploadedAt).Select(d => new ContractDocumentView(d.Id, d.FileName, d.FilePath, d.FileType, d.UploadedAt)).ToListAsync();
        return new ContractView(header, c.PaymentTerms, c.SignedDate, c.ExchangeRate, c.TaxAmount, c.StatusReason, lines, ms, am, docs,
            orders.Select(o => new ContractOrderView(o.Id, o.Number, o.OrderDate, o.Status, o.Lines.Sum(l => LineMoney.Net(l.Quantity, l.UnitPrice, l.DiscountPercent, dp)))).ToList());
    }

    /// <summary>Tiến độ thực hiện: cam kết so với đã đặt qua đơn kế thừa, phần trăm hoàn thành và phần còn lại.</summary>
    public async Task<IReadOnlyList<ContractRow>> FulfilmentReportAsync(SessionContext ctx, InvoiceKind? kind = null)
        => await ListCoreAsync(ctx, kind, [ContractStatus.Active, ContractStatus.Completed], null);

    public async Task<IReadOnlyList<MilestoneScheduleRow>> MilestoneScheduleAsync(SessionContext ctx, InvoiceKind? kind = null)
    {
        ctx.Require(Permissions.ReportView);
        var q = db.Contracts.AsNoTracking().Include(c => c.Milestones).Where(c => c.CompanyId == ctx.CompanyId && (c.Status == ContractStatus.Active || c.Status == ContractStatus.Completed));
        if (kind != null) q = q.Where(c => c.Kind == kind);
        var cs = await q.ToListAsync();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id, p => p.Name);
        return cs.SelectMany(c => c.Milestones.Select(m => new MilestoneScheduleRow(c.Id, c.Code, c.Kind, partners.GetValueOrDefault(c.PartnerId) ?? "", m.Id, m.Name, m.DueDate, m.DueAmount, m.PaidAmount,
            m.DueAmount - m.PaidAmount, m.PaymentStatus(Today)))).OrderBy(r => r.DueDate).ToList();
    }

    /// <summary>So đơn giá cam kết (sau chiết khấu) với đơn giá thực tế trên đơn kế thừa.</summary>
    public async Task<IReadOnlyList<PriceVarianceRow>> PriceVarianceAsync(SessionContext ctx, Guid? contractId = null, InvoiceKind? kind = null)
    {
        ctx.Require(Permissions.ReportView);
        var q = db.Contracts.AsNoTracking().Include(c => c.Lines).Where(c => c.CompanyId == ctx.CompanyId && c.Status != ContractStatus.Draft && c.Status != ContractStatus.Cancelled);
        if (contractId != null) q = q.Where(c => c.Id == contractId);
        if (kind != null) q = q.Where(c => c.Kind == kind);   // hợp đồng mua và bán là hai chu trình: báo cáo theo từng chiều
        var cs = await q.ToListAsync();
        var ids = cs.Select(c => c.Id).ToList();
        var orders = await db.TradeOrders.AsNoTracking().Include(o => o.Lines).Where(o => o.ContractId != null && ids.Contains(o.ContractId.Value) && o.Status != OrderStatus.Cancelled).ToListAsync();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).ToDictionaryAsync(i => i.Id);
        var rows = new List<PriceVarianceRow>();
        foreach (var c in cs)
            foreach (var l in c.Lines)
            {
                var ls = orders.Where(o => o.ContractId == c.Id).SelectMany(o => o.Lines).Where(x => x.ItemId == l.ItemId).ToList();
                if (ls.Count == 0) continue;
                var qty = ls.Sum(x => x.Quantity);
                // Giá hợp đồng là giá sau chiết khấu nên giá trên đơn cũng phải trừ chiết khấu mới so được.
                static decimal Price(TradeOrderLine x) => x.UnitPrice * (100 - (x.DiscountPercent ?? 0)) / 100;
                var avg = ls.Sum(x => x.Quantity * Price(x)) / qty;
                rows.Add(new PriceVarianceRow(c.Id, c.Code, items[l.ItemId].Code, items[l.ItemId].Name, l.NetPrice, qty, MoneyMath.Round(avg, 4), ls.Min(Price), ls.Max(Price),
                    l.NetPrice == 0 ? 0 : MoneyMath.Round((avg - l.NetPrice) / l.NetPrice * 100, 2)));
            }
        return rows.OrderByDescending(r => Math.Abs(r.VariancePercent)).ToList();
    }

    /// <summary>Cảnh báo: sắp hết hạn (60 ngày; nhấn mạnh 30 ngày), đã hết hạn còn hiệu lực, mốc thanh toán quá hạn, dùng hết ≥ 90% hạn mức.</summary>
    public async Task<IReadOnlyList<ContractAlert>> AlertsAsync(SessionContext ctx, InvoiceKind? kind = null)
    {
        ctx.Require(Permissions.ReportView);
        var list = new List<ContractAlert>();
        var rows = await ListCoreAsync(ctx, kind, [ContractStatus.Active], null);   // toàn bộ hợp đồng còn hiệu lực của công ty, không bị cắt 500 của danh sách
        foreach (var r in rows)
        {
            if (r.Expired) list.Add(new(r.Id, r.Code, "expired", $"Hợp đồng {r.Code} đã hết hạn từ {r.ExpirationDate:dd/MM/yyyy} nhưng chưa thanh lý.", r.ExpirationDate));
            else if (r.DaysToExpire <= 60) list.Add(new(r.Id, r.Code, r.DaysToExpire <= 30 ? "expiring30" : "expiring60", $"Hợp đồng {r.Code} còn {r.DaysToExpire} ngày đến hạn ({r.ExpirationDate:dd/MM/yyyy}).", r.ExpirationDate));
            if (r.Category == ContractCategory.Quantity && r.MaxLinePercent is >= 90 && r.PercentDone is not >= 90)
                list.Add(new(r.Id, r.Code, "limit", $"Hợp đồng {r.Code} có dòng hàng đã dùng {r.MaxLinePercent.Vn(2)}% số lượng cam kết.", null));
            else if (r.PercentDone is >= 90 || r.MaxLinePercent is >= 90) list.Add(new(r.Id, r.Code, "limit", $"Hợp đồng {r.Code} đã dùng {(r.PercentDone ?? r.MaxLinePercent).Vn(2)}% hạn mức cam kết.", null));
        }
        foreach (var m in (await MilestoneScheduleAsync(ctx, kind)).Where(m => m.PaymentStatus == "OVERDUE"))
            list.Add(new(m.ContractId, m.ContractCode, "milestone_overdue", $"Mốc \"{m.Name}\" của {m.ContractCode} quá hạn từ {m.DueDate:dd/MM/yyyy}, còn {m.Remaining.Vn(0)}.", m.DueDate));
        return list;
    }

    // ------------------------------------------------------------ internals

    private async Task<Contract> TransitionAsync(SessionContext ctx, Guid id, string permission, string action, Func<Contract, Hak.Domain.Organization.Company, Task> change, int? expectedVersion = null)
    {
        ctx.Require(permission);
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, id);
            // Phiên bản NỘI DUNG hợp đồng (tăng mỗi lần sửa) mà người dùng đã xem; người khác sửa sau đó thì phải xem lại.
            if (expectedVersion is { } ev && c.Version != ev)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Hợp đồng {c.Code} đã được sửa (phiên bản {c.Version}, bạn đang xem phiên bản {ev}). Vui lòng tải lại.");
            var company = await db.Companies.AsNoTracking().FirstAsync(x => x.Id == ctx.CompanyId);
            await change(c, company);
            c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, action, "contract", c.Id.ToString(), new { c.Code, status = c.Status.ToString() }, c.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    private async Task ApplyAsync(SessionContext ctx, Contract c, ContractInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw new DomainException(ErrorCodes.ValidationFailed, "Tên hợp đồng bắt buộc.");
        if (input.ExpirationDate < input.EffectiveDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày hết hạn không được trước ngày hiệu lực.");
        // Bỏ trống = giữ số đang có (sửa) hoặc mặc định (lập mới); xem ContractInput.
        var currency = string.IsNullOrWhiteSpace(input.Currency) ? (c.Currency is { Length: > 0 } had ? had : "VND") : input.Currency.Trim().ToUpperInvariant();
        if (input.ExchangeRate is null && currency != "VND" && currency != c.Currency) throw new DomainException(ErrorCodes.ValidationFailed, $"Hợp đồng bằng {currency}: nhập tỷ giá.");
        var rate = input.ExchangeRate ?? (currency == c.Currency ? c.ExchangeRate : 1);
        var taxAmount = input.TaxAmount ?? c.TaxAmount;
        if (rate <= 0 || !MoneyMath.HasAtMostDecimals(rate, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, $"Tỷ giá phải lớn hơn 0, tối đa {MoneyMath.StorageScale} chữ số lẻ.");
        if (currency == "VND" && rate != 1) throw new DomainException(ErrorCodes.ValidationFailed, "Hợp đồng bằng VND thì tỷ giá là 1.");
        if (!MoneyMath.HasAtMostDecimals(taxAmount, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, $"Tiền thuế tối đa {MoneyMath.StorageScale} chữ số lẻ.");
        if (input.SignedDate is { } sd && sd > input.ExpirationDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày ký không được sau ngày hết hạn.");
        var partner = await db.BusinessPartners.AsNoTracking().FirstOrDefaultAsync(p => p.Id == input.PartnerId && p.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.PartnerWrongCompany, "Đối tượng không thuộc công ty.");
        var need = input.Kind == InvoiceKind.Sales ? PartnerRoles.Customer : PartnerRoles.Supplier;
        if (!partner.Roles.HasFlag(need)) throw new DomainException(ErrorCodes.ValidationFailed, $"Đối tượng {partner.Code} không phải {(need == PartnerRoles.Customer ? "khách hàng" : "nhà cung cấp")}.");
        var decimals = await ContractControl.DecimalsAsync(db);
        if (!decimals.ContainsKey(currency)) throw new DomainException(ErrorCodes.ValidationFailed, $"Đồng tiền {currency} chưa khai báo.");
        var ids = input.Lines.Select(l => l.ItemId).ToList();
        if (ids.Distinct().Count() != ids.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi vật tư chỉ một dòng trong hợp đồng.");
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (!items.ContainsKey(l.ItemId)) throw new DomainException(ErrorCodes.NotFound, $"Dòng {n}: vật tư không tồn tại.");
            if (l.CommittedQty <= 0 || l.UnitPrice < 0 || l.DiscountRate is < 0 or > 100 || l.TaxRate < 0
                || !MoneyMath.HasAtMostDecimals(l.CommittedQty, MoneyMath.StorageScale) || !MoneyMath.HasAtMostDecimals(l.UnitPrice, MoneyMath.StorageScale))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: số lượng, đơn giá, chiết khấu hoặc thuế suất không hợp lệ.");
            c.Lines.Add(new ContractLine { Id = Ids.New(), ContractId = c.Id, CompanyId = ctx.CompanyId, LineNo = n, ItemId = l.ItemId, CommittedQty = l.CommittedQty, UnitPrice = l.UnitPrice,
                DiscountRate = l.DiscountRate, TaxRate = l.TaxRate, Notes = string.IsNullOrWhiteSpace(l.Notes) ? null : l.Notes.Trim() });
        }
        c.Name = input.Name.Trim(); c.Category = input.Category; c.PartnerId = input.PartnerId; c.Currency = currency; c.ExchangeRate = rate;
        c.SignedDate = input.ClearSignedDate ? null : input.SignedDate ?? c.SignedDate; c.EffectiveDate = input.EffectiveDate; c.ExpirationDate = input.ExpirationDate;
        c.PaymentTerms = string.IsNullOrWhiteSpace(input.PaymentTerms) ? null : input.PaymentTerms.Trim();
        c.TaxAmount = taxAmount;
        c.TotalAmount = input.Category == ContractCategory.Value ? input.TotalAmount ?? throw new DomainException(ErrorCodes.ValidationFailed, "Hợp đồng khung giá trị phải khai tổng giá trị.") : c.Lines.Sum(l => l.CommittedAmount(decimals[currency]));
        if (c.TotalAmount < 0 || c.TaxAmount < 0) throw new DomainException(ErrorCodes.ValidationFailed, "Giá trị hợp đồng không được âm.");
        var ms = input.Milestones ?? [];
        if (ms.Any(m => string.IsNullOrWhiteSpace(m.Name) || m.DueAmount <= 0 || m.Percentage is < 0 or > 100)) throw new DomainException(ErrorCodes.ValidationFailed, "Mốc thanh toán: tên, số tiền (> 0) và % (0–100) không hợp lệ.");
        if (ms.Sum(m => m.DueAmount) > c.TotalAmount + c.TaxAmount) throw new DomainException(ErrorCodes.ValidationFailed, "Tổng các mốc thanh toán vượt giá trị hợp đồng (gồm thuế).");
        var k = 0;
        foreach (var m in ms)
            c.Milestones.Add(new ContractMilestone { Id = Ids.New(), ContractId = c.Id, CompanyId = ctx.CompanyId, LineNo = ++k, Name = m.Name.Trim(), Percentage = m.Percentage, DueAmount = m.DueAmount, DueDate = m.DueDate });
    }

    /// <summary>
    /// Hủy một lần thu / chi ghi nhầm của mốc: lần đó vẫn giữ lại kèm lý do và người hủy, không còn tính vào số đã trả; số đã trả và ngày trả gần nhất tính lại từ các lần còn lại.
    /// Ghi nhận mốc không sinh bút toán nên việc hủy không đụng sổ. Lần dựng lại từ số cộng dồn cũ (Legacy) cũng hủy được.
    /// </summary>
    public async Task<ContractMilestone> CancelPaymentAsync(SessionContext ctx, Guid contractId, Guid paymentId, string reason)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy.");
        var why = reason.Trim()[..Math.Min(reason.Trim().Length, 500)];
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, contractId);
            if (c.Status is not (ContractStatus.Active or ContractStatus.Completed)) throw new DomainException(ErrorCodes.InvalidStateTransition, "Hợp đồng chưa hiệu lực.");
            var p = await db.ContractMilestonePayments.FirstOrDefaultAsync(x => x.Id == paymentId && x.ContractId == c.Id && x.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Lần thanh toán không tồn tại.");
            if (p.CancelledAt is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, "Lần thanh toán này đã hủy.");
            var m = c.Milestones.First(x => x.Id == p.MilestoneId);
            p.CancelledAt = clock.UtcNow; p.CancelledBy = ctx.UserId; p.CancelReason = why;
            var active = await db.ContractMilestonePayments.Where(x => x.MilestoneId == m.Id && x.CancelledAt == null && x.Id != p.Id).ToListAsync();
            var gone = await ReversedAsync(active.Where(x => x.VoucherId != null).Select(x => x.VoucherId!.Value).ToList());
            Recompute(m, active.Where(x => x.VoucherId is not { } vid || !gone.Contains(vid)).ToList()); c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "contract.milestone_payment_cancel", "contract", c.Id.ToString(), new { c.Code, m.Name, p.Amount, p.PaidDate, reason = why, paid = m.PaidAmount, lastPaid = m.LastPaidDate }, c.RowVersion);
            await db.SaveChangesAsync();
            return m;
        });
    }

    private ContractMilestonePayment Payment(SessionContext ctx, ContractMilestone m, decimal amount, DateOnly date, string? note, bool legacy)
        => new() { Id = Ids.New(), CompanyId = ctx.CompanyId, ContractId = m.ContractId, MilestoneId = m.Id, Amount = amount, PaidDate = date, Note = note, Legacy = legacy, RecordedAt = clock.UtcNow, RecordedBy = ctx.UserId };

    /// <summary>Số đã trả và ngày trả gần nhất của mốc, tính từ các lần còn hiệu lực.</summary>
    private static void Recompute(ContractMilestone m, IReadOnlyCollection<ContractMilestonePayment> active)
    {
        m.PaidAmount = active.Sum(p => p.Amount);
        m.LastPaidDate = active.Count == 0 ? null : active.Max(p => p.PaidDate);
    }

    private async Task<Contract> LoadAsync(SessionContext ctx, Guid id)
        => await db.Contracts.Include(c => c.Lines).Include(c => c.Milestones).FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == ctx.CompanyId)
           ?? throw new DomainException(ErrorCodes.NotFound, "Hợp đồng không tồn tại.");

    private async Task<Dictionary<Guid, (decimal Qty, decimal Amount)>> OrderedByItemAsync(Contract c, Guid? exceptOrder = null)
    {
        var dp = (await ContractControl.DecimalsAsync(db))[c.Currency];
        var lines = await (from l in db.TradeOrderLines join o in db.TradeOrders on l.OrderId equals o.Id
                           where o.ContractId == c.Id && o.Status != OrderStatus.Cancelled && (exceptOrder == null || o.Id != exceptOrder) select new { l.ItemId, l.Quantity, l.UnitPrice, l.DiscountPercent }).AsNoTracking().ToListAsync();
        return lines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => (g.Sum(x => x.Quantity), g.Sum(x => LineMoney.Net(x.Quantity, x.UnitPrice, x.DiscountPercent, dp))));
    }

    private async Task<IReadOnlyList<ContractRow>> RowsAsync(List<Contract> cs)
    {
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => cs.Select(c => c.PartnerId).Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var ids = cs.Select(c => c.Id).ToList();
        var lines = await (from l in db.TradeOrderLines join o in db.TradeOrders on l.OrderId equals o.Id
                           where o.ContractId != null && ids.Contains(o.ContractId.Value) && o.Status != OrderStatus.Cancelled
                           select new { o.ContractId, l.ItemId, l.Quantity, l.UnitPrice, l.DiscountPercent }).AsNoTracking().ToListAsync();
        var decimals = await ContractControl.DecimalsAsync(db);
        var lineItems = cs.SelectMany(c => c.Lines).Select(l => l.ItemId).Distinct().ToList();
        var units = await db.Items.AsNoTracking().Where(i => lineItems.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Unit.Trim().ToLowerInvariant());
        return cs.Select(c =>
        {
            var mine = lines.Where(l => l.ContractId == c.Id).ToList();
            var amount = mine.Sum(l => LineMoney.Net(l.Quantity, l.UnitPrice, l.DiscountPercent, decimals[c.Currency]));
            decimal? pct, maxLine;
            if (c.Category == ContractCategory.Quantity)
            {
                var used = c.Lines.Select(l => (Line: l, Qty: mine.Where(m => m.ItemId == l.ItemId).Sum(m => m.Quantity))).ToList();
                // Cộng chung chỉ khi mọi dòng cùng đơn vị tính; khác đơn vị (tấn, cái) thì tỷ lệ chung vô nghĩa, xem theo từng dòng.
                var oneUnit = c.Lines.Select(l => units.GetValueOrDefault(l.ItemId, "")).Distinct().Count() <= 1;
                pct = oneUnit && c.Lines.Sum(l => l.CommittedQty) is var tq && tq > 0 ? MoneyMath.Round(used.Sum(u => Math.Min(u.Qty, u.Line.CommittedQty)) / tq * 100, 2) : null;
                maxLine = used.Select(u => LinePercent(u.Qty, u.Line.CommittedQty)).Max();
            }
            else maxLine = pct = c.TotalAmount > 0 ? MoneyMath.Round(amount / c.TotalAmount * 100, 2) : null;
            var p = partners[c.PartnerId];
            return new ContractRow(c.Id, c.Code, c.Name, c.Kind, c.Category, c.PartnerId, p.Code, p.Name, c.Currency, c.EffectiveDate, c.ExpirationDate, c.TotalAmount, amount, pct, c.Status,
                c.Status == ContractStatus.Active && c.IsExpiredAt(Today), c.ExpirationDate.DayNumber - Today.DayNumber, c.Version, maxLine);
        }).ToList();
    }

    private static decimal? LinePercent(decimal used, decimal committed) => committed > 0 ? MoneyMath.Round(used / committed * 100, 2) : null;

    /// <summary>
    /// Tiến độ theo vật tư của các đơn kế thừa (không gồm đơn hủy): phần của đơn nháp, của đơn đã xác nhận hoặc đã đóng, đã nhận / giao (phiếu kho đã ghi sổ; dịch vụ theo nghiệm thu
    /// đã xác nhận), đã lập hóa đơn (hóa đơn thường đã ghi sổ trừ hàng trả lại). Cùng nguồn với tiến độ của đơn (<see cref="OrderService.FulfilmentsAsync"/>).
    /// </summary>
    private async Task<Dictionary<Guid, (decimal Draft, decimal Confirmed, decimal Delivered, decimal Invoiced)>> ProgressByItemAsync(SessionContext ctx, List<TradeOrder> orders)
    {
        var result = new Dictionary<Guid, (decimal Draft, decimal Confirmed, decimal Delivered, decimal Invoiced)>();
        if (orders.Count == 0) return result;
        var fulfil = await new OrderService(db, audit, clock).FulfilmentsAsync(ctx, orders);
        var ids = orders.Select(o => o.Id).ToList();
        var accepted = (await (from l in db.ServiceAcceptanceLines join a in db.ServiceAcceptances on l.AcceptanceId equals a.Id
                               where ids.Contains(a.OrderId) && a.Status == ApprovalStatus.Approved select new { a.OrderId, l.OrderLineNo, l.Quantity }).AsNoTracking().ToListAsync())
            .GroupBy(x => (x.OrderId, x.OrderLineNo)).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        foreach (var o in orders)
            foreach (var l in o.Lines)
            {
                var f = fulfil[o.Id].Lines.First(x => x.LineNo == l.LineNo);
                var cur = result.GetValueOrDefault(l.ItemId);
                result[l.ItemId] = (cur.Draft + (o.Status == OrderStatus.Draft ? l.Quantity : 0), cur.Confirmed + (o.Status == OrderStatus.Draft ? 0 : l.Quantity),
                    cur.Delivered + f.StockPosted + accepted.GetValueOrDefault((o.Id, l.LineNo)), cur.Invoiced + f.Invoiced - f.ReturnedQty);
            }
        return result;
    }

    private Task<string> NextCodeAsync(Guid companyId, InvoiceKind kind, DateOnly date) => Numbering.NextAsync(db, companyId, date, kind == InvoiceKind.Sales ? "CTR-SAL" : "CTR-PUR");
}

/// <summary>Kiểm soát đơn kế thừa hợp đồng (giai đoạn 3–4): hợp đồng đang hiệu lực, chưa hết hạn, đúng đối tác và loại, vật tư có trong hợp đồng, không vượt số lượng / giá trị cam kết còn lại.</summary>
public static class ContractControl
{
    /// <summary>
    /// Dòng chứng từ gắn hợp đồng bán làm chi phí trực tiếp (quyết định của anh 30/12/2026): hợp đồng bán của công ty, đã duyệt (đang hiệu lực hoặc đã thanh lý).
    /// Chỉ gắn vào tài khoản chi phí, giá vốn (<see cref="IsDirectCostAccount"/>): dòng tiền, công nợ, hàng tồn kho, dở dang (154), chi phí trả trước (242), doanh thu
    /// không phải chi phí của kỳ và sẽ bị tính hai lần hoặc ra số âm (L1, rà 30/12/2026). Chứng từ đảo ghi lại đúng dòng gốc nên không kiểm lại.
    /// </summary>
    internal static async Task CheckDirectCostsAsync(HakDbContext db, Voucher v, IReadOnlyDictionary<Guid, Hak.Domain.Catalog.Account> accounts, List<ValidationError> errors)
    {
        if (v.VoucherType == VoucherTypes.Reversal) return;
        var tagged = v.Lines.Where(l => l.SalesContractId is not null).ToList();
        if (tagged.Count == 0) return;
        var ids = tagged.Select(l => l.SalesContractId!.Value).Distinct().ToList();
        var known = await db.Contracts.AsNoTracking().Where(c => ids.Contains(c.Id) && c.CompanyId == v.CompanyId).ToDictionaryAsync(c => c.Id);
        foreach (var l in tagged)
        {
            if (!known.TryGetValue(l.SalesContractId!.Value, out var c)) { errors.Add(new(ErrorCodes.NotFound, "Hợp đồng bán không tồn tại ở công ty này.", l.LineNo)); continue; }
            if (c.Kind != InvoiceKind.Sales) errors.Add(new(ErrorCodes.ValidationFailed, $"{c.Code} là hợp đồng mua; chi phí trực tiếp chỉ gắn vào hợp đồng bán.", l.LineNo));
            else if (c.Status is not (ContractStatus.Active or ContractStatus.Completed)) errors.Add(new(ErrorCodes.InvalidStateTransition, $"Hợp đồng {c.Code} chưa duyệt hoặc đã hủy, chưa gắn chi phí được.", l.LineNo));
            if (accounts.TryGetValue(l.AccountId, out var a) && (a.CashKind != Hak.Domain.Catalog.CashKind.None || a.OpenItemNature != Hak.Domain.Catalog.OpenItemNature.None))
                errors.Add(new(ErrorCodes.ValidationFailed, $"Tài khoản {a.Code} là tài khoản tiền hoặc công nợ; gắn hợp đồng bán vào dòng chi phí của chứng từ.", l.LineNo));
            else if (a is not null && !IsDirectCostAccount(a.Code))
                errors.Add(new(ErrorCodes.ValidationFailed, $"Tài khoản {a.Code} không phải tài khoản chi phí, giá vốn (loại 6, 8); chỉ gắn hợp đồng bán vào dòng chi phí. "
                    + "Chi phí còn qua dở dang, tồn kho hoặc trả trước thì gắn khi kết chuyển, phân bổ vào chi phí.", l.LineNo));
        }
    }

    /// <summary>
    /// Tài khoản nhận được chi phí trực tiếp của hợp đồng bán: tài khoản chi phí, giá vốn theo hệ thống tài khoản (số hiệu bắt đầu bằng 6 hoặc 8: 632, 635, 641, 642, 811, …).
    /// Cùng điều kiện ở màn Chứng từ (web/src/Vouchers.tsx).
    /// </summary>
    public static bool IsDirectCostAccount(string code) => code.TrimStart() is { Length: > 0 } c && c[0] is '6' or '8';

    /// <summary>Số chữ số lẻ của từng loại tiền.</summary>
    internal static Task<Dictionary<string, int>> DecimalsAsync(HakDbContext db) => db.Currencies.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.DecimalPlaces);

    /// <summary>
    /// Đơn kế thừa phải cùng loại tiền với hợp đồng (VND để trống hay ghi VND đều là VND): chưa có quy tắc quy đổi giữa hai loại tiền nên chặn, không tự đổi.
    /// Giá trên hợp đồng đã là giá sau chiết khấu (<see cref="ContractLine.NetPrice"/>), nên dòng đơn của vật tư có chiết khấu trong hợp đồng không được giảm thêm lần nữa.
    /// </summary>
    public static void RequireSameTerms(Contract c, string? orderCurrency, IReadOnlyList<OrderLineInput> lines)
    {
        static string Of(string? cur) => string.IsNullOrWhiteSpace(cur) ? "VND" : cur.Trim().ToUpperInvariant();
        if (Of(c.Currency) != Of(orderCurrency))
            throw new DomainException(ErrorCodes.ValidationFailed, $"Hợp đồng {c.Code} bằng {Of(c.Currency)}, đơn đang ghi {Of(orderCurrency)}. Chưa có quy tắc quy đổi giữa hai loại tiền nên chưa lưu được; chọn đúng loại tiền của hợp đồng.");
        var n = 0;
        foreach (var l in lines)
        {
            n++;
            if (l.DiscountPercent is > 0 && c.Lines.FirstOrDefault(x => x.ItemId == l.ItemId) is { DiscountRate: > 0 } term)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: giá trong hợp đồng {c.Code} đã trừ chiết khấu {term.DiscountRate.Vn()}%, không giảm thêm trên đơn. Bỏ chiết khấu của dòng này.");
        }
    }

    public static async Task ValidateCallOffAsync(HakDbContext db, Guid companyId, Guid contractId, InvoiceKind kind, Guid partnerId, DateOnly orderDate, IReadOnlyList<OrderLineInput> lines, Guid? excludeOrderId = null)
    {
        var c = await db.Contracts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == contractId && x.CompanyId == companyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Hợp đồng không tồn tại.");
        if (c.Status != ContractStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hợp đồng {c.Code} chưa hiệu lực hoặc đã đóng ({c.Status}).");
        if (c.Kind != kind) throw new DomainException(ErrorCodes.ValidationFailed, $"Hợp đồng {c.Code} là hợp đồng {(c.Kind == InvoiceKind.Sales ? "bán" : "mua")}, không dùng cho loại đơn này.");
        if (c.PartnerId != partnerId) throw new DomainException(ErrorCodes.ValidationFailed, $"Đối tác của đơn khác đối tác của hợp đồng {c.Code}.");
        if (orderDate < c.EffectiveDate || orderDate > c.ExpirationDate)
            throw new DomainException(ErrorCodes.ContractExpired, $"Ngày đơn {orderDate:dd/MM/yyyy} nằm ngoài hiệu lực hợp đồng {c.Code} ({c.EffectiveDate:dd/MM/yyyy} – {c.ExpirationDate:dd/MM/yyyy}).");
        var prior = await (from l in db.TradeOrderLines join o in db.TradeOrders on l.OrderId equals o.Id
                           where o.ContractId == contractId && o.Status != OrderStatus.Cancelled && o.Id != excludeOrderId select new { l.ItemId, l.Quantity, l.UnitPrice, l.DiscountPercent }).AsNoTracking().ToListAsync();
        var thisQty = lines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        foreach (var itemId in thisQty.Keys)
            if (c.Category != ContractCategory.Value && c.Lines.All(l => l.ItemId != itemId))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Vật tư không có trong danh mục cam kết của hợp đồng {c.Code}.");
        if (c.Category == ContractCategory.Quantity)
            foreach (var l in c.Lines)
            {
                var used = prior.Where(p => p.ItemId == l.ItemId).Sum(p => p.Quantity) + thisQty.GetValueOrDefault(l.ItemId);
                if (used > l.CommittedQty) throw new DomainException(ErrorCodes.ContractLimitExceeded,
                    $"Vượt số lượng cam kết của hợp đồng {c.Code}: đã đặt (cả đơn này) {used.Vn()} / cam kết {l.CommittedQty.Vn()}.");
            }
        else if (c.Category == ContractCategory.Value)
        {
            // Giá trị cam kết so với giá trị đơn sau chiết khấu, chưa thuế (chị duyệt 28/12/2026).
            var dp = (await DecimalsAsync(db))[c.Currency];
            var used = prior.Sum(p => LineMoney.Net(p.Quantity, p.UnitPrice, p.DiscountPercent, dp)) + lines.Sum(l => LineMoney.Net(l.Quantity, l.UnitPrice, l.DiscountPercent, dp));
            if (used > c.TotalAmount) throw new DomainException(ErrorCodes.ContractLimitExceeded, $"Vượt giá trị cam kết của hợp đồng {c.Code}: {used.Vn(0)} / {c.TotalAmount.Vn(0)}.");
        }
    }
}
