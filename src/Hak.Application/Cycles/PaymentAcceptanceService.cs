using Hak.Application.Audit;
using Hak.Application.Banking;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Banking;
using Hak.Domain.Common;
using Hak.Domain.Cycles;
using Hak.Domain.Ledger;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

/// <summary>
/// Một hóa đơn mua còn nợ trong hàng chờ thanh toán theo ngày đáo hạn (chu trình Cung ứng). Total và Open luôn là tiền hạch toán của cả hóa đơn.
/// Hóa đơn ngoại tệ có hai khoản nợ: nguyên tệ (SettleJournalLineId, còn OpenForeign, trả ở màn Ngoại tệ) và thuế GTGT bằng tiền hạch toán (FunctionalLineId, còn OpenFunctionalPart, trả bằng phiếu chi).
/// </summary>
public sealed record PayableQueueRow(Guid InvoiceId, string Number, string InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, DateOnly? DueDate,
    Guid PartnerId, string PartnerCode, string PartnerName, decimal Total, decimal Open, bool HasReceiptLink, bool FromOrder,
    Guid? AcceptanceId, string Stage, int MismatchCount = 0, IReadOnlyList<string>? MatchNotes = null, bool VarianceApproved = false, Guid? SettleJournalLineId = null,
    string? Currency = null, decimal? ForeignTotal = null, decimal? OpenForeign = null, decimal OpenFunctionalPart = 0, Guid? FunctionalLineId = null, Guid? PayableAccountId = null,
    Guid? PendingVoucherId = null, string? PendingVoucherNumber = null, decimal? AcceptedAmount = null);

/// <summary>Một bàn giao trong hộp thư của chu trình thanh toán.</summary>
public sealed record PaymentInboxRow(Guid AcceptanceId, Guid InvoiceId, string InvoiceNumber, string InvoiceSeries, string InvoiceNo, Guid PartnerId, string PartnerName,
    decimal Amount, decimal Open, DateOnly? DueDate, string Stage, Guid? PaymentOrderId, string? PaymentOrderNumber, string? PaymentOrderStatus,
    DateTime AcceptedAt, string? Note, string? CloseReason, string? Currency = null, decimal? OpenForeign = null, Guid? PendingVoucherId = null, string? PendingVoucherNumber = null, bool NeedsReview = false);

/// <summary>
/// Cung ứng → Thanh toán (docs/10, mục 3). Chấp nhận thanh toán không ghi Nhật ký; chu trình thanh toán nhận bàn giao và tự tạo
/// lệnh thanh toán Nháp khi công ty đã ánh xạ vai trò BANK_PAYMENT_DEFAULT và người chấp nhận có quyền lập lệnh; nếu không, bàn giao
/// nằm trong hộp thư để người thanh toán tạo lệnh. Hóa đơn ngoại tệ không lập lệnh thanh toán (lệnh chỉ bằng tiền hạch toán): sau khi chấp nhận,
/// người thanh toán lập chứng từ chi ở màn Ngoại tệ và phiếu chi cho phần thuế. Duyệt lệnh vẫn là người khác (tách nhiệm vụ trong PaymentOrderService).
/// </summary>
public sealed class PaymentAcceptanceService(HakDbContext db, PaymentOrderService orders, SettlementService settlement, AuditService audit, IClock clock)
{
    private PurchaseVarianceService Variance => new(db, audit, clock);

    public const string BankRole = "BANK_PAYMENT_DEFAULT";

    // Stage codes shown to users; "Paid" is derived from the payable line, never stored.
    public static class Stages
    {
        public const string NotAccepted = "NOT_ACCEPTED";
        public const string AwaitingOrder = "AWAITING_ORDER";
        public const string OrderCreated = "ORDER_CREATED";
        /// <summary>Hóa đơn ngoại tệ đã có chứng từ chi, chờ duyệt / ghi sổ.</summary>
        public const string VoucherPending = "VOUCHER_PENDING";
        public const string OrderApproved = "ORDER_APPROVED";
        public const string SentToBank = "SENT_TO_BANK";
        public const string BankExecuted = "BANK_EXECUTED";
        public const string Paid = "PAID";
        public const string Rejected = "REJECTED";
        public const string Cancelled = "CANCELLED";
    }

    // ---------------------------------------------------------------- queries

    /// <summary>Hóa đơn mua thường (tiền hạch toán và ngoại tệ) đã ghi sổ còn nợ đến <paramref name="asOf"/>, xếp theo ngày đáo hạn.</summary>
    public async Task<IReadOnlyList<PayableQueueRow>> PayableQueueAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var ap = await RoleAccountAsync(ctx.CompanyId, "AP_TRADE") ?? throw Unmapped("AP_TRADE");
        var invoices = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines)
            .Where(i => i.CompanyId == ctx.CompanyId && i.Kind == InvoiceKind.Purchase && i.Purpose == InvoicePurpose.Normal
                        && i.Status == InvoiceStatus.Posted && i.VoucherId != null && i.PostingDate <= asOf).ToListAsync();
        var lines = await PayableLinesAsync(ctx.CompanyId, ap, invoices);
        var open = SettlementService.ByOriginalLine(await settlement.OpenItemsAsync(ctx, ap, null, asOf));
        var accept = await ActiveAcceptancesAsync(ctx.CompanyId);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id);
        var orderStatus = await OrderStatusesAsync(accept.Values.Select(a => a.PaymentOrderId).OfType<Guid>().ToList());
        var pending = await PendingVouchersAsync(ctx.CompanyId, lines.Values.Where(l => l.IsForeign).ToList(), open);
        var matcher = new PurchaseMatchService(db);
        var approvedHashes = (await db.PurchaseVarianceApprovals.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Status == VarianceApprovalStatus.Active)
            .Select(x => new { x.InvoiceId, x.SnapshotHash }).ToListAsync()).Select(x => (x.InvoiceId, x.SnapshotHash)).ToHashSet();

        var rows = new List<PayableQueueRow>();
        foreach (var inv in invoices)
        {
            if (!lines.TryGetValue(inv.Id, out var line)) continue;
            var left = Remaining(line, open);
            if (!left.HasOpen) continue;
            var voucher = pending.GetValueOrDefault(line.Main.Id);
            accept.TryGetValue(inv.Id, out var acc);
            var match = await matcher.MatchCoreAsync(ctx.CompanyId, inv.Id);
            var p = partners[inv.PartnerId];
            rows.Add(new PayableQueueRow(inv.Id, inv.Number, inv.InvoiceSeries, inv.InvoiceNo, inv.InvoiceDate, inv.DueDate, inv.PartnerId, p.Code, p.Name,
                line.Total, left.Open, inv.Lines.Any(l => l.StockDocumentId != null), inv.Lines.Any(l => l.OrderId != null),
                acc?.Id, acc is null ? Stages.NotAccepted : StageOf(acc, acc.PaymentOrderId is { } o ? orderStatus.GetValueOrDefault(o) : null, left.HasOpen, voucher is not null),
                match.BlockingCount, match.Flags.Select(f => f.Message).ToList(), match.BlockingCount > 0 && approvedHashes.Contains((inv.Id, match.SnapshotHash)), open.GetValueOrDefault(line.Main.Id)?.JournalLineId ?? line.Main.Id,
                line.Main.ForeignCurrency, line.Main.ForeignAmount, left.Foreign, left.FunctionalPart, line.Functional?.Id, ap, voucher?.Id, voucher?.Number, acc?.Amount));
        }
        return rows.OrderBy(r => r.DueDate ?? DateOnly.MaxValue).ThenBy(r => r.InvoiceDate).ThenBy(r => r.Number, StringComparer.Ordinal).ToList();
    }

    /// <summary>Hộp thư chu trình thanh toán: mọi bàn giao chưa đóng (kể cả đã tạo lệnh) và các bàn giao bị từ chối/hủy gần đây.</summary>
    public async Task<IReadOnlyList<PaymentInboxRow>> InboxAsync(SessionContext ctx, bool includeClosed = false)
    {
        ctx.Require(Permissions.ReportView);
        var q = db.PaymentAcceptances.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId);
        if (!includeClosed) q = q.Where(a => a.Status == PaymentAcceptanceStatus.Pending || a.Status == PaymentAcceptanceStatus.OrderCreated);
        var list = await q.OrderBy(a => a.DueDate).ThenBy(a => a.AcceptedAt).ToListAsync();
        var invs = await db.CommercialInvoices.AsNoTracking().Where(i => list.Select(a => a.InvoiceId).Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id);
        var pos = await db.PaymentOrders.AsNoTracking().Where(o => list.Select(a => a.PaymentOrderId).Contains(o.Id)).ToDictionaryAsync(o => o.Id);
        var asOf = clock.Today();
        var ap = await RoleAccountAsync(ctx.CompanyId, "AP_TRADE");
        var open = ap is null ? [] : SettlementService.ByOriginalLine(await settlement.OpenItemsAsync(ctx, ap.Value, null, asOf, includeSettled: true));
        var lines = ap is null ? [] : await PayableLinesAsync(ctx.CompanyId, ap.Value, invs.Values.Where(i => i.VoucherId != null).ToList());
        var pending = await PendingVouchersAsync(ctx.CompanyId, lines.Values.Where(l => l.IsForeign).ToList(), open);
        return list.Select(a =>
        {
            var inv = invs[a.InvoiceId]; pos.TryGetValue(a.PaymentOrderId ?? Guid.Empty, out var po);
            var foreign = lines.TryGetValue(a.InvoiceId, out var line) && line.IsForeign && line.Main.Id == a.SettleJournalLineId ? line : null;
            var rest = foreign is null ? null : Remaining(foreign, open);
            var left = rest?.Open ?? (open.TryGetValue(a.SettleJournalLineId, out var it) ? it.Open : a.Amount);
            var voucher = foreign is null ? null : pending.GetValueOrDefault(foreign.Main.Id);
            return new PaymentInboxRow(a.Id, a.InvoiceId, inv.Number, inv.InvoiceSeries, inv.InvoiceNo, a.PartnerId, partners[a.PartnerId].Name, a.Amount, left, a.DueDate,
                StageOf(a, po?.Status, rest?.HasOpen ?? left > 0, voucher is not null), po?.Id, po?.Number, po?.Status.ToString(), a.AcceptedAt, a.Note, a.CloseReason,
                foreign?.Main.ForeignCurrency, rest?.Foreign, voucher?.Id, voucher?.Number,
                NeedsReview: foreign is null && left > 0 && a.Amount > left && po?.Status is (null or PaymentOrderStatus.Cancelled or PaymentOrderStatus.Created or PaymentOrderStatus.Approved));
        }).ToList();
    }

    // ---------------------------------------------------------------- commands

    /// <summary>
    /// Chấp nhận thanh toán một hóa đơn mua đã ghi sổ. Không ghi Nhật ký. Bàn giao sang thanh toán trong cùng giao dịch.
    /// <paramref name="amount"/> nhỏ hơn số còn nợ là chấp nhận một phần; phần còn lại chỉ chấp nhận tiếp được khi lệnh chi của phần trước đã hạch toán, để không có hai bàn giao cùng tranh một khoản nợ.
    /// </summary>
    public async Task<PaymentAcceptance> AcceptAsync(SessionContext ctx, Guid invoiceId, string? note, bool acknowledgeMismatch = false, decimal? amount = null)
    {
        ctx.Require(Permissions.PaymentAccept);
        return await db.InTransactionAsync(async () =>
        {
            var inv = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines)
                          .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn không tồn tại.");
            if (inv.Kind != InvoiceKind.Purchase || inv.Purpose != InvoicePurpose.Normal)
                throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ hóa đơn mua thông thường mới được chấp nhận thanh toán.");
            if (inv.Status != InvoiceStatus.Posted || inv.VoucherId is null)
                throw new DomainException(ErrorCodes.InvalidStateTransition, "Hóa đơn phải đã ghi sổ mới chấp nhận thanh toán.");
            var active = db.PaymentAcceptances.Where(a => a.CompanyId == ctx.CompanyId && a.InvoiceId == invoiceId
                && (a.Status == PaymentAcceptanceStatus.Pending || a.Status == PaymentAcceptanceStatus.OrderCreated));
            if (await active.AnyAsync(a => !db.PaymentOrders.Any(o => o.Id == a.PaymentOrderId && (o.Status == PaymentOrderStatus.Posted || o.Status == PaymentOrderStatus.Reconciled))))
                throw new DomainException(ErrorCodes.DuplicateSource, "Hóa đơn đã được chấp nhận thanh toán và chưa chi xong phần đó.");

            // Đối chiếu nhiều bên trước khi chấp nhận (tệp mục V.2.2.3): lệch số lượng thực nhận đạt hoặc lệch đơn giá phải xử lý, hoặc xác nhận kèm lý do (ghi nhật ký).
            var match = await new PurchaseMatchService(db).MatchCoreAsync(ctx.CompanyId, inv.Id);
            var mismatchNote = match.Lines.SelectMany(l => l.Flags.Where(f => f.Blocking).Select(f => $"Dòng {l.LineNo}: {f.Message}")).ToList();
            Guid? approvalId = null;
            if (mismatchNote.Count > 0 && await PurchaseVarianceService.HasValidApprovalAsync(db, ctx.CompanyId, inv.Id, match.SnapshotHash))
                approvalId = (await db.PurchaseVarianceApprovals.AsNoTracking().FirstAsync(x => x.CompanyId == ctx.CompanyId && x.InvoiceId == inv.Id && x.Status == VarianceApprovalStatus.Active && x.SnapshotHash == match.SnapshotHash)).Id;
            else if (mismatchNote.Count > 0)
            {
                if (!acknowledgeMismatch)
                    throw new DomainException(ErrorCodes.PaymentMatchFailed, $"Hóa đơn {inv.Number} lệch khi đối chiếu: {string.Join(" | ", mismatchNote)}. Xử lý chênh lệch (trả hàng, giảm giá, sửa hóa đơn) hoặc xác nhận chấp nhận kèm lý do.");
                ctx.Require(Permissions.PaymentVariance);   // duyệt sai lệch là quyền riêng, không suy ra từ quyền chấp nhận thanh toán
                if (string.IsNullOrWhiteSpace(note)) throw new DomainException(ErrorCodes.ReasonRequired, "Chấp nhận thanh toán hóa đơn đang lệch phải ghi lý do.");
                approvalId = (await Variance.CreateAsync(ctx, inv, match, note.Trim())).Id;
            }

            var ap = await RoleAccountAsync(ctx.CompanyId, "AP_TRADE") ?? throw Unmapped("AP_TRADE");
            var line = (await PayableLinesAsync(ctx.CompanyId, ap, [inv])).GetValueOrDefault(inv.Id)
                       ?? throw new DomainException(ErrorCodes.NotFound, "Không tìm thấy dòng công nợ phải trả của hóa đơn.");
            var today = clock.Today();
            var asOf = today > inv.PostingDate ? today : inv.PostingDate;
            var left = Remaining(line, SettlementService.ByOriginalLine(await settlement.OpenItemsAsync(ctx, ap, inv.PartnerId, asOf)));
            if (!left.HasOpen)
                throw await active.AnyAsync() ? new DomainException(ErrorCodes.DuplicateSource, "Hóa đơn đã được chấp nhận và thanh toán đủ.")
                    : new DomainException(ErrorCodes.InvalidStateTransition, "Hóa đơn không còn khoản phải trả.");
            if (amount is { } part)
            {
                if (part <= 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền chấp nhận thanh toán phải lớn hơn 0.");
                if (line.IsForeign && part != left.Open)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Hóa đơn {inv.Number} bằng {line.Main.ForeignCurrency}: chấp nhận cả hóa đơn, trả từng phần nguyên tệ ở màn Ngoại tệ.");
                if (part > left.Open) throw new DomainException(ErrorCodes.SettlementExceedsOpen, $"Số chấp nhận {part.Vn()} vượt số còn phải trả {left.Open.Vn()} của hóa đơn {inv.Number}.");
                var currency = await db.Companies.Where(c => c.Id == ctx.CompanyId).Select(c => c.FunctionalCurrency).FirstAsync();
                var dp = await db.Currencies.Where(c => c.Code == currency).Select(c => c.DecimalPlaces).FirstAsync();
                if (!MoneyMath.HasAtMostDecimals(part, dp)) throw new DomainException(ErrorCodes.AmountPrecision, $"Số tiền vượt quá {dp} chữ số thập phân.");
            }

            var acc = new PaymentAcceptance
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, InvoiceId = inv.Id, PartnerId = inv.PartnerId, SettleJournalLineId = line.Main.Id, Amount = amount ?? left.Open,
                DueDate = inv.DueDate, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), AcceptedBy = ctx.UserId, AcceptedAt = clock.UtcNow, RowVersion = 1,
            };
            db.PaymentAcceptances.Add(acc);
            await audit.AppendAsync(ctx.CompanyId, ctx, "payment_acceptance.accept", "payment_acceptance", acc.Id.ToString(),
                new { invoice = inv.Number, amount = acc.Amount, open = left.Open, currency = line.Main.ForeignCurrency, foreignAmount = left.Foreign, acc.DueDate, mismatchAcknowledged = mismatchNote.Count > 0, mismatch = mismatchNote, varianceApproval = approvalId }, acc.RowVersion);
            await db.SaveChangesAsync();

            // Chu trình thanh toán tự nhận: tạo lệnh Nháp nếu đã có tài khoản ngân hàng mặc định và người chấp nhận có quyền lập lệnh.
            var bank = await RoleAccountAsync(ctx.CompanyId, BankRole);
            if (!line.IsForeign && bank is { } bankId && ctx.Permissions.Contains(Permissions.BankDocument))
                await CreateOrderCoreAsync(ctx, acc, inv, bankId);
            return acc;
        });
    }

    /// <summary>Người thanh toán tạo lệnh cho bàn giao đang chờ (khi chưa có tài khoản ngân hàng mặc định).</summary>
    public async Task<PaymentOrder> CreateOrderAsync(SessionContext ctx, Guid acceptanceId, Guid bankAccountId)
    {
        ctx.Require(Permissions.BankDocument);
        return await db.InTransactionAsync(async () =>
        {
            var acc = await LoadAsync(ctx, acceptanceId);
            // Lệnh trước đã hủy thì bàn giao trở lại hộp thư: lập lệnh mới, số còn nợ được kiểm tra lại khi lập.
            if (!await AwaitsOrderAsync(acc))
                throw new DomainException(ErrorCodes.InvalidStateTransition, "Bàn giao không còn ở trạng thái chờ tạo lệnh.");
            var inv = await db.CommercialInvoices.AsNoTracking().FirstAsync(i => i.Id == acc.InvoiceId);
            return await CreateOrderCoreAsync(ctx, acc, inv, bankAccountId);
        });
    }

    /// <summary>Chu trình thanh toán từ chối bàn giao (kèm lý do), trả về Cung ứng.</summary>
    public async Task<PaymentAcceptance> RejectAsync(SessionContext ctx, Guid acceptanceId, string reason)
    {
        ctx.Require(Permissions.BankDocument);
        return await CloseAsync(ctx, acceptanceId, reason, PaymentAcceptanceStatus.Rejected, "reject", requirePending: true);
    }

    /// <summary>Cung ứng rút lại chấp nhận; nếu lệnh đã tạo thì lệnh phải chưa duyệt và bị hủy theo.</summary>
    public async Task<PaymentAcceptance> CancelAsync(SessionContext ctx, Guid acceptanceId, string reason)
    {
        ctx.Require(Permissions.PaymentAccept);
        return await CloseAsync(ctx, acceptanceId, reason, PaymentAcceptanceStatus.Cancelled, "cancel", requirePending: false);
    }

    // ---------------------------------------------------------------- internals

    private async Task<PaymentOrder> CreateOrderCoreAsync(SessionContext ctx, PaymentAcceptance acc, CommercialInvoice inv, Guid bankAccountId)
    {
        // Lệnh thanh toán chỉ mang tiền hạch toán; trả khoản nguyên tệ bằng lệnh này sẽ sai tỷ giá xuất tiền và để sót số nguyên tệ.
        if (inv.Currency is not null)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Hóa đơn {inv.Number} bằng {inv.Currency}: lập chứng từ chi ở màn Ngoại tệ, không lập lệnh thanh toán.");
        // Dữ liệu nguồn (lượng nhận/đạt, hóa đơn khác, giá, chính sách) có thể đổi sau khi chấp nhận: còn sai lệch chặn thì phải có chốt duyệt trùng dữ liệu hiện tại.
        var match = await new PurchaseMatchService(db).MatchCoreAsync(ctx.CompanyId, inv.Id);
        if (match.BlockingCount > 0 && !await PurchaseVarianceService.HasValidApprovalAsync(db, ctx.CompanyId, inv.Id, match.SnapshotHash))
            throw new DomainException(ErrorCodes.PaymentMatchFailed, $"Dữ liệu đối chiếu của hóa đơn {inv.Number} đã thay đổi sau lần duyệt: {string.Join(" | ", match.Lines.SelectMany(l => l.Flags.Where(f => f.Blocking).Select(f => $"Dòng {l.LineNo}: {f.Message}")))}. Cần người có quyền duyệt sai lệch duyệt lại trước khi lập lệnh chi.");
        var today = clock.Today();
        var requested = acc.DueDate is { } d && d > today ? d : today;
        var po = await orders.CreateAsync(ctx, new PaymentOrderInput(bankAccountId, acc.PartnerId, acc.Amount, requested,
            $"Thanh toán hóa đơn {inv.InvoiceSeries}/{inv.InvoiceNo}", SettleJournalLineId: acc.SettleJournalLineId));
        var tracked = await db.PaymentAcceptances.FirstAsync(a => a.Id == acc.Id);
        tracked.PaymentOrderId = po.Id;
        tracked.Status = PaymentAcceptanceStatus.OrderCreated;
        tracked.RowVersion++;
        await audit.AppendAsync(ctx.CompanyId, ctx, "payment_acceptance.order_created", "payment_acceptance", acc.Id.ToString(),
            new { order = po.Number, invoice = inv.Number }, tracked.RowVersion);
        await db.SaveChangesAsync();
        return po;
    }

    private async Task<PaymentAcceptance> CloseAsync(SessionContext ctx, Guid id, string reason, PaymentAcceptanceStatus to, string action, bool requirePending)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do.");
        return await db.InTransactionAsync(async () =>
        {
            var acc = await LoadAsync(ctx, id);
            if (acc.Status is PaymentAcceptanceStatus.Rejected or PaymentAcceptanceStatus.Cancelled)
                throw new DomainException(ErrorCodes.InvalidStateTransition, "Bàn giao đã đóng.");
            if (requirePending && !await AwaitsOrderAsync(acc))
                throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ từ chối được bàn giao chưa tạo lệnh.");
            if (acc.PaymentOrderId is { } poId)
            {
                var po = await db.PaymentOrders.AsNoTracking().FirstAsync(o => o.Id == poId);
                if (po.Status == PaymentOrderStatus.Created) await orders.CancelAsync(ctx, poId, reason);
                else if (po.Status != PaymentOrderStatus.Cancelled)
                    throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {po.Number} đã {po.Status}; hủy lệnh ở màn Ngân hàng trước khi rút chấp nhận.");
            }
            var inv = await db.CommercialInvoices.AsNoTracking().FirstAsync(i => i.Id == acc.InvoiceId);
            if (inv.Currency is not null && await RoleAccountAsync(ctx.CompanyId, "AP_TRADE") is { } ap
                && (await PendingVouchersAsync(ctx.CompanyId, (await PayableLinesAsync(ctx.CompanyId, ap, [inv])).Values.ToList(),
                    SettlementService.ByOriginalLine(await settlement.OpenItemsAsync(ctx, ap, inv.PartnerId, DateOnly.MaxValue, includeSettled: true)))).Values.FirstOrDefault() is { } voucher)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn đã có chứng từ chi {voucher.Number} chờ ghi sổ; hủy chứng từ đó trước.");
            var tracked = await db.PaymentAcceptances.FirstAsync(a => a.Id == id);
            tracked.Status = to; tracked.ClosedBy = ctx.UserId; tracked.ClosedAt = clock.UtcNow; tracked.CloseReason = reason.Trim(); tracked.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, $"payment_acceptance.{action}", "payment_acceptance", id.ToString(), new { reason }, tracked.RowVersion);
            await db.SaveChangesAsync();
            return tracked;
        });
    }

    /// <summary>Bàn giao đang chờ lập lệnh: chưa có lệnh nào, hoặc lệnh gần nhất đã hủy.</summary>
    private async Task<bool> AwaitsOrderAsync(PaymentAcceptance acc)
        => acc.Status == PaymentAcceptanceStatus.Pending
           || acc.Status == PaymentAcceptanceStatus.OrderCreated && acc.PaymentOrderId is { } id && await db.PaymentOrders.AnyAsync(o => o.Id == id && o.Status == PaymentOrderStatus.Cancelled);

    private async Task<PaymentAcceptance> LoadAsync(SessionContext ctx, Guid id)
        => await db.PaymentAcceptances.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id && a.CompanyId == ctx.CompanyId)
           ?? throw new DomainException(ErrorCodes.NotFound, "Bàn giao không tồn tại.");

    private static string StageOf(PaymentAcceptance a, PaymentOrderStatus? order, bool hasOpen, bool voucherPending)
    {
        if (a.Status == PaymentAcceptanceStatus.Rejected) return Stages.Rejected;
        if (a.Status == PaymentAcceptanceStatus.Cancelled) return Stages.Cancelled;
        if (!hasOpen || order is PaymentOrderStatus.Posted or PaymentOrderStatus.Reconciled) return Stages.Paid;
        if (voucherPending) return Stages.VoucherPending;
        return order switch
        {
            null => Stages.AwaitingOrder,
            PaymentOrderStatus.Created => Stages.OrderCreated,
            PaymentOrderStatus.Approved => Stages.OrderApproved,
            PaymentOrderStatus.SentToBank => Stages.SentToBank,
            PaymentOrderStatus.ExecutedByBank => Stages.BankExecuted,
            _ => Stages.AwaitingOrder,   // order cancelled: back to the payment inbox
        };
    }

    private async Task<Guid?> RoleAccountAsync(Guid companyId, string role)
        => (await db.AccountRoleMappings.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == companyId && m.RoleCode == role))?.AccountId;

    private static DomainException Unmapped(string role) => new(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {role}.");

    private sealed record PayableLine(Guid Id, decimal Amount, string? ForeignCurrency, decimal? ForeignAmount);

    /// <summary>Các dòng phải trả của một hóa đơn. Main: dòng nguyên tệ của hóa đơn ngoại tệ, hoặc dòng công nợ duy nhất. Functional: phần thuế bằng tiền hạch toán của hóa đơn ngoại tệ.</summary>
    private sealed record PayableLines(PayableLine Main, PayableLine? Functional)
    {
        public bool IsForeign => Main.ForeignCurrency is not null;
        public decimal Total => Main.Amount + (Functional?.Amount ?? 0);
    }

    private sealed record Rest(decimal Open, decimal? Foreign, decimal FunctionalPart, bool HasOpen);
    private sealed record PendingVoucher(Guid Id, string Number);

    /// <summary>Số còn nợ của hóa đơn theo danh sách khoản mở; dòng không có trong danh sách là đã tất toán.</summary>
    private static Rest Remaining(PayableLines line, IReadOnlyDictionary<Guid, OpenItem> open)
    {
        var main = open.GetValueOrDefault(line.Main.Id);
        var part = line.Functional is { } f ? open.GetValueOrDefault(f.Id)?.Open ?? 0 : 0;
        var foreign = line.IsForeign ? main?.OpenForeign ?? 0 : (decimal?)null;
        return new Rest((main?.Open ?? 0) + part, foreign, part, (main?.Open ?? 0) > 0 || foreign > 0 || part > 0);
    }

    /// <summary>invoice id → its payable lines (AP, credit, same partner) on the voucher it was posted with.</summary>
    private async Task<Dictionary<Guid, PayableLines>> PayableLinesAsync(Guid companyId, Guid ap, IReadOnlyList<CommercialInvoice> invoices)
    {
        var voucherIds = invoices.Select(i => i.VoucherId!.Value).ToList();
        var rows = await (from e in db.JournalEntries.AsNoTracking().Where(e => e.CompanyId == companyId && voucherIds.Contains(e.VoucherId))
                          join l in db.JournalLines.AsNoTracking().Where(l => l.AccountId == ap && l.Side == Side.Credit) on e.Id equals l.JournalEntryId
                          select new { e.VoucherId, l.PartnerId, l.LineNo, l.Id, l.Amount, l.ForeignCurrency, l.ForeignAmount }).ToListAsync();
        var byVoucher = rows.ToLookup(r => r.VoucherId);
        var result = new Dictionary<Guid, PayableLines>();
        foreach (var inv in invoices)
        {
            var own = byVoucher[inv.VoucherId!.Value].Where(r => r.PartnerId == inv.PartnerId).OrderBy(r => r.LineNo).Select(r => new PayableLine(r.Id, r.Amount, r.ForeignCurrency, r.ForeignAmount)).ToList();
            if (own.Count == 0) continue;
            var main = own.FirstOrDefault(r => r.ForeignCurrency is not null) ?? own[0];
            result[inv.Id] = new PayableLines(main, main.ForeignCurrency is null ? null : own.FirstOrDefault(r => r.ForeignCurrency is null));
        }
        return result;
    }

    /// <summary>Chứng từ chi đã lập nhưng chưa ghi sổ cho hóa đơn ngoại tệ (cả phần nguyên tệ lẫn phần thuế), theo dòng nguyên tệ.</summary>
    private async Task<Dictionary<Guid, PendingVoucher>> PendingVouchersAsync(Guid companyId, IReadOnlyList<PayableLines> lines, IReadOnlyDictionary<Guid, OpenItem> open)
    {
        if (lines.Count == 0) return [];
        // Sau đánh giá lại, chứng từ chi trỏ vào dòng đã mở lại chứ không phải dòng gốc của hóa đơn.
        Guid Current(PayableLines l) => open.GetValueOrDefault(l.Main.Id)?.JournalLineId ?? l.Main.Id;
        var ids = lines.SelectMany(l => new[] { l.Main.Id, Current(l), l.Functional?.Id ?? l.Main.Id }).Distinct().ToList();
        var rows = await (from v in db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && (v.Status == VoucherStatus.Draft || v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved))
                          from l in v.Lines where l.SettleJournalLineId != null && ids.Contains(l.SettleJournalLineId.Value)
                          orderby v.Number select new { LineId = l.SettleJournalLineId!.Value, v.Id, v.Number }).ToListAsync();
        var byLine = rows.ToLookup(r => r.LineId, r => new PendingVoucher(r.Id, r.Number));
        var result = new Dictionary<Guid, PendingVoucher>();
        foreach (var l in lines)
            if ((byLine[Current(l)].FirstOrDefault() ?? byLine[l.Main.Id].FirstOrDefault() ?? (l.Functional is { } f ? byLine[f.Id].FirstOrDefault() : null)) is { } v) result[l.Main.Id] = v;
        return result;
    }

    /// <summary>Bàn giao đang chạy của từng hóa đơn; bàn giao có lệnh đã hạch toán là xong, phần còn nợ của hóa đơn lại chờ chấp nhận.</summary>
    private async Task<Dictionary<Guid, PaymentAcceptance>> ActiveAcceptancesAsync(Guid companyId)
        => (await db.PaymentAcceptances.AsNoTracking().Where(a => a.CompanyId == companyId
                && (a.Status == PaymentAcceptanceStatus.Pending || a.Status == PaymentAcceptanceStatus.OrderCreated)
                && !db.PaymentOrders.Any(o => o.Id == a.PaymentOrderId && (o.Status == PaymentOrderStatus.Posted || o.Status == PaymentOrderStatus.Reconciled))).ToListAsync())
            .GroupBy(a => a.InvoiceId).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.AcceptedAt).First());

    private async Task<Dictionary<Guid, PaymentOrderStatus>> OrderStatusesAsync(IReadOnlyList<Guid> ids)
        => ids.Count == 0 ? [] : await db.PaymentOrders.AsNoTracking().Where(o => ids.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Status);
}
