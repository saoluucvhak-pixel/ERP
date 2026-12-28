using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Rules;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Banking;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Ledger;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Banking;

public sealed record PaymentOrderInput(Guid BankAccountId, Guid PartnerId, decimal Amount, DateOnly RequestedDate, string Description,
    string? BeneficiaryAccountNo = null, string? BeneficiaryBank = null, Guid? SettleJournalLineId = null, string BusinessEvent = "SUPPLIER_PAYMENT", string? BeneficiaryName = null, string? Currency = null);

public sealed record TransferFileItem(Guid Id, long RowVersion);
public sealed record TransferFileRow(Guid Id, string Number, string BeneficiaryName, string BeneficiaryAccountNo, string BeneficiaryBank, decimal Amount, string Description, int ExportNo);
/// <summary>Nội dung tệp chuyển tiền do máy chủ dựng. <c>Copy</c>: có lệnh đã nằm trong một tệp xuất trước đó hoặc đã gửi ngân hàng.</summary>
public sealed record TransferFile(IReadOnlyList<TransferFileRow> Rows, decimal Total, bool Copy, DateTime ExportedAt, string? Currency = null);

/// <summary>
/// Payment orders (ủy nhiệm chi). Created → Approved → SentToBank → ExecutedByBank → Posted → Reconciled.
/// No accounting entry exists until the bank has executed the order; the BP voucher generated then goes
/// through the normal approval workflow, and the order becomes Posted only when that voucher is posted.
/// </summary>
public sealed class PaymentOrderService(HakDbContext db, BusinessDocumentService documents, AuditService audit, IClock clock)
{
    public async Task<PaymentOrder> CreateAsync(SessionContext ctx, PaymentOrderInput input)
    {
        ctx.Require(Permissions.BankDocument);
        if (input.Amount <= 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền lệnh chi phải lớn hơn 0.");
        if (string.IsNullOrWhiteSpace(input.Description)) throw new DomainException(ErrorCodes.ValidationFailed, "Nội dung thanh toán bắt buộc.");
        return await db.InTransactionAsync(async () =>
        {
            var bank = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.BankAccountId && a.CompanyId == ctx.CompanyId);
            if (bank is null || bank.CashKind != CashKind.Bank)
                throw new DomainException(ErrorCodes.ValidationFailed, "Tài khoản chi phải là tài khoản tiền gửi ngân hàng của công ty.");
            if (!await db.BusinessPartners.AnyAsync(p => p.Id == input.PartnerId && p.CompanyId == ctx.CompanyId))
                throw new DomainException(ErrorCodes.PartnerWrongCompany, "Đối tượng nhận tiền không thuộc công ty.");
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            var currency = await Fx.FxPaymentService.ForeignCodeAsync(db, ctx.CompanyId, input.Currency);
            if (currency is not null && input.SettleJournalLineId is null && input.BusinessEvent != "SUPPLIER_PAYMENT")
                throw new DomainException(ErrorCodes.ValidationFailed, "Lệnh chi ngoại tệ ngoài thanh toán nhà cung cấp phải chọn khoản phải trả.");
            var dp = await db.Currencies.Where(c => c.Code == (currency ?? company.FunctionalCurrency)).Select(c => c.DecimalPlaces).FirstAsync();
            if (!MoneyMath.HasAtMostDecimals(input.Amount, dp))
                throw new DomainException(ErrorCodes.AmountPrecision, $"Số tiền vượt quá {dp} chữ số thập phân.");
            var fy = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate <= input.RequestedDate && f.EndDate >= input.RequestedDate)
                     ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa ngày {input.RequestedDate.Vn()}.");

            var uncNumber = await Numbering.NextAsync(db, ctx.CompanyId, fy, "UNC");

            // Không nhập tay thông tin thụ hưởng: lấy tài khoản ngân hàng mặc định của đối tượng (chụp lại, đổi danh mục sau không đổi lệnh).
            var beneficiaryNo = input.BeneficiaryAccountNo; var beneficiaryBank = input.BeneficiaryBank; var beneficiaryName = input.BeneficiaryName;
            var known = await db.PartnerBankAccounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.PartnerId == input.PartnerId && a.IsActive).ToListAsync();
            if (string.IsNullOrWhiteSpace(beneficiaryNo) && string.IsNullOrWhiteSpace(beneficiaryBank))
            {
                // Nhiều tài khoản mà không có đúng một tài khoản mặc định thì để trống cho người lập chọn, không tự lấy cái đầu tiên.
                var def = known.Count(a => a.IsDefault) == 1 ? known.Single(a => a.IsDefault) : known.Count == 1 ? known[0] : null;
                if (def is not null) { beneficiaryNo = def.AccountNo; beneficiaryBank = BankLabel(def); beneficiaryName = def.AccountName; }
            }
            else if (string.IsNullOrWhiteSpace(beneficiaryName)) beneficiaryName = NameOf(known, beneficiaryNo, beneficiaryBank);
            // Đánh giá lại tỷ giá mở khoản nợ ngoại tệ ở dòng mới: lệnh luôn giữ dòng gốc để các lệnh của cùng hóa đơn cộng đúng với nhau.
            var settle = input.SettleJournalLineId is { } asked && currency is not null ? await RootLineAsync(db, ctx.CompanyId, asked) : input.SettleJournalLineId;
            await EnsurePayableAsync(ctx.CompanyId, settle, input.PartnerId, input.Amount, currency, null, "Lệnh chi");

            var po = new PaymentOrder
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Number = uncNumber, BankAccountId = input.BankAccountId,
                PartnerId = input.PartnerId, BusinessEvent = input.BusinessEvent, Amount = input.Amount, RequestedDate = input.RequestedDate,
                Description = input.Description.Trim(), BeneficiaryAccountNo = beneficiaryNo, BeneficiaryBank = beneficiaryBank, BeneficiaryName = string.IsNullOrWhiteSpace(beneficiaryName) ? null : beneficiaryName.Trim(),
                Currency = currency, SettleJournalLineId = settle, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1,
            };
            db.PaymentOrders.Add(po);
            await audit.AppendAsync(ctx.CompanyId, ctx, "payment_order.create", "payment_order", po.Id.ToString(), new { po.Number, po.Amount, po.Currency, po.PartnerId }, po.RowVersion);
            await db.SaveChangesAsync();
            return po;
        });
    }

    public async Task<PaymentOrder> ApproveAsync(SessionContext ctx, Guid id, long? expectedRowVersion = null)
    {
        var distinct = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.RequireDistinctApprover).FirstAsync();
        return await TransitionAsync(ctx, id, Permissions.PaymentOrderApprove, "approve", po => po.Approve(ctx.UserId, distinct), expectedRowVersion, checkPayable: true);
    }

    public Task<PaymentOrder> MarkSentAsync(SessionContext ctx, Guid id)
        => TransitionAsync(ctx, id, Permissions.BankDocument, "send", po => po.MarkSent(ctx.UserId, clock.UtcNow), checkPayable: true);

    public Task<PaymentOrder> CancelAsync(SessionContext ctx, Guid id, string reason, long? expectedRowVersion = null)
        => TransitionAsync(ctx, id, Permissions.BankDocument, "cancel", po => po.Cancel(reason), expectedRowVersion);

    private static readonly PaymentOrderStatus[] Outstanding = [PaymentOrderStatus.Created, PaymentOrderStatus.Approved, PaymentOrderStatus.SentToBank, PaymentOrderStatus.ExecutedByBank];

    private static string BankLabel(PartnerBankAccount a) => string.IsNullOrWhiteSpace(a.Branch) ? a.BankName : $"{a.BankName} – {a.Branch}";

    /// <summary>Tên chủ tài khoản theo danh mục, chỉ khi khớp đúng một tài khoản (cùng số; trùng số ở hai ngân hàng thì phải khớp cả ngân hàng).</summary>
    private static string? NameOf(IReadOnlyList<PartnerBankAccount> known, string? accountNo, string? bank)
    {
        var same = known.Where(a => a.AccountNo == accountNo).ToList();
        if (same.Count > 1) same = same.Where(a => a.BankName == bank || BankLabel(a) == bank).ToList();
        return same.Count == 1 ? same[0].AccountName : null;
    }

    /// <summary>
    /// Các lệnh chưa hạch toán của cùng khoản phải trả, cộng cả lệnh này, không vượt số còn nợ hiện tại (LT04): khoản đó có thể đã được trả hoặc bù trừ ở màn khác.
    /// Không tự giảm số tiền của lệnh đã lập hay đã duyệt.
    /// </summary>
    private async Task EnsurePayableAsync(Guid companyId, Guid? lineId, Guid partnerId, decimal amount, string? currency, Guid? self, string who)
    {
        if (lineId is not { } id) return;
        var line = await db.JournalLines.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id && l.CompanyId == companyId)
                   ?? throw new DomainException(ErrorCodes.SettlementMismatch, $"{who}: khoản phải trả không tồn tại.");
        if (line.PartnerId != partnerId) throw new DomainException(ErrorCodes.SettlementMismatch, $"{who}: khoản phải trả thuộc đối tượng khác.");
        if (line.ForeignCurrency != currency)
            throw new DomainException(ErrorCodes.SettlementMismatch, $"{who}: khoản phải trả theo {line.ForeignCurrency ?? "đồng tiền hạch toán"} nên lệnh cũng phải lập theo loại tiền đó.");
        var settlement = new SettlementService(db, audit, clock);
        var (openForeign, openAmount) = await settlement.OpenBothAsync(currency is null ? line : await CurrentLineAsync(settlement, companyId, line));
        var open = currency is null ? openAmount : openForeign;
        string N(decimal n) => currency is null ? n.Vn() : $"{n.Vn(2)} {currency}";
        var others = await db.PaymentOrders.AsNoTracking().Where(o => o.CompanyId == companyId && o.SettleJournalLineId == id && o.Id != self && Outstanding.Contains(o.Status))
            .Select(o => new { o.Number, o.Amount }).ToListAsync();
        var left = open - others.Sum(o => o.Amount);
        if (amount > left)
            throw new DomainException(ErrorCodes.SettlementExceedsOpen, $"{who}: số chi {N(amount)} vượt số còn phải trả {N(Math.Max(left, 0))} (còn nợ {N(open)}"
                + (others.Count > 0 ? $", lệnh khác đang chờ: {string.Join(", ", others.Select(o => $"{o.Number} {N(o.Amount)}"))}" : "") + "). Hủy lệnh hoặc rút chấp nhận thanh toán rồi lập lại theo số còn nợ.");
    }

    /// <summary>Dòng công nợ gốc của một khoản có thể đã được mở lại qua các lần đánh giá lại tỷ giá.</summary>
    private static async Task<Guid> RootLineAsync(HakDbContext db, Guid companyId, Guid lineId)
        => (await new SettlementService(db, null!, null!).OriginLinesAsync(companyId, [lineId])).TryGetValue(lineId, out var origin) ? origin.LineId : lineId;

    /// <summary>Dòng đang mở của khoản nợ ngoại tệ gốc; đã trả hết thì trả lại chính dòng gốc (còn mở 0).</summary>
    private async Task<JournalLine> CurrentLineAsync(SettlementService settlement, Guid companyId, JournalLine root)
    {
        var open = (await settlement.OpenItemsCoreAsync(companyId, root.AccountId, root.PartnerId, DateOnly.MaxValue)).FirstOrDefault(i => i.HasOpen && (i.OriginLineId ?? i.JournalLineId) == root.Id);
        return open is null || open.JournalLineId == root.Id ? root : await db.JournalLines.AsNoTracking().FirstAsync(l => l.Id == open.JournalLineId);
    }

    /// <summary>Phần của khoản phải trả đã nằm trong lệnh gửi ngân hàng nhưng chưa hạch toán (theo loại tiền của khoản nợ), không kể lệnh sinh ra chính chứng từ này.</summary>
    internal static async Task<(decimal Amount, string Number)> AtBankAsync(HakDbContext db, Voucher v, Guid lineId, string? currency)
    {
        var own = OrderIdOf(v);
        if (await db.JournalLines.Where(l => l.Id == lineId).Select(l => l.ForeignCurrency).FirstOrDefaultAsync() is not null) lineId = await RootLineAsync(db, v.CompanyId, lineId);
        var sent = await db.PaymentOrders.AsNoTracking().Where(o => o.CompanyId == v.CompanyId && o.SettleJournalLineId == lineId && o.Id != own && o.Currency == currency
            && (o.Status == PaymentOrderStatus.SentToBank || o.Status == PaymentOrderStatus.ExecutedByBank)).Select(o => new { o.Number, o.Amount }).ToListAsync();
        return (sent.Sum(o => o.Amount), string.Join(", ", sent.Select(o => o.Number)));
    }

    /// <summary>Xác nhận tên chủ tài khoản cho lệnh chưa có (lệnh cũ hoặc số tài khoản nhập tay).</summary>
    public Task<PaymentOrder> ConfirmBeneficiaryAsync(SessionContext ctx, Guid id, string name, long? expectedRowVersion = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException(ErrorCodes.ValidationFailed, "Tên chủ tài khoản bắt buộc.");
        return TransitionAsync(ctx, id, Permissions.BankDocument, "beneficiary", po =>
        {
            if (po.Status is not (PaymentOrderStatus.Created or PaymentOrderStatus.Approved)) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {po.Number} ở trạng thái {po.Status}; không đổi được thông tin thụ hưởng.");
            if (!string.IsNullOrWhiteSpace(po.BeneficiaryName) && po.Status != PaymentOrderStatus.Created) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {po.Number} đã duyệt với tên thụ hưởng \"{po.BeneficiaryName}\"; muốn đổi thì hủy và lập lệnh mới.");
            po.BeneficiaryName = name.Trim();
        }, expectedRowVersion);
    }

    /// <summary>
    /// Nội dung tệp chuyển tiền (LT22). Máy chủ đọc lại cả lô ngay lúc xuất: chỉ nhận lệnh đã duyệt (hoặc đã gửi, đánh dấu bản sao), đúng phiên bản đang xem, đủ thông tin thụ hưởng.
    /// Một lệnh không đạt thì không xuất cả lô. Không đổi trạng thái lệnh; mỗi lần xuất ghi vào nhật ký.
    /// </summary>
    public async Task<TransferFile> TransferFileAsync(SessionContext ctx, IReadOnlyList<TransferFileItem> items)
    {
        ctx.Require(Permissions.VoucherView);
        if (items.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chưa chọn lệnh nào.");
        if (items.Select(i => i.Id).Distinct().Count() != items.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi lệnh chỉ chọn một lần.");
        return await db.InTransactionAsync(async () =>
        {
            var ids = items.Select(i => i.Id).ToList();
            var orders = await db.PaymentOrders.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            var problems = new List<string>();
            foreach (var i in items)
            {
                if (!orders.TryGetValue(i.Id, out var po)) { problems.Add("Có lệnh không tồn tại trong công ty này."); continue; }
                if (po.Status is not (PaymentOrderStatus.Approved or PaymentOrderStatus.SentToBank))
                    problems.Add($"{po.Number}: {po.Status switch { PaymentOrderStatus.Created => "chưa duyệt", PaymentOrderStatus.Cancelled => "đã hủy", _ => "ngân hàng đã chi" }}");
                else if (po.RowVersion != i.RowVersion) problems.Add($"{po.Number}: đã thay đổi sau khi bạn xem");
                else if (string.IsNullOrWhiteSpace(po.BeneficiaryAccountNo) || string.IsNullOrWhiteSpace(po.BeneficiaryBank)) problems.Add($"{po.Number}: thiếu số tài khoản hoặc ngân hàng thụ hưởng");
                else if (string.IsNullOrWhiteSpace(po.BeneficiaryName)) problems.Add($"{po.Number}: chưa xác nhận tên chủ tài khoản");
            }
            if (orders.Values.Select(o => o.Currency).Distinct().Count() > 1) problems.Add("các lệnh khác loại tiền, xuất riêng từng loại tiền");
            if (problems.Count > 0) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Chưa xuất tệp chuyển tiền: {string.Join("; ", problems)}. Tải lại danh sách và chọn lại.");
            var keys = ids.Select(i => i.ToString()).ToList();
            var before = (await db.AuditLogs.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.Action == "payment_order.transfer_file" && keys.Contains(a.EntityId!)).Select(a => a.EntityId!).ToListAsync())
                .CountBy(x => x).ToDictionary(x => x.Key, x => x.Value);
            var total = ids.Sum(i => orders[i].Amount);
            var rows = new List<TransferFileRow>();
            foreach (var id in ids)
            {
                var po = orders[id];
                var no = before.GetValueOrDefault(id.ToString()) + 1;
                rows.Add(new TransferFileRow(po.Id, po.Number, po.BeneficiaryName!, po.BeneficiaryAccountNo!, po.BeneficiaryBank!, po.Amount, po.Description, no));
                await audit.AppendAsync(ctx.CompanyId, ctx, "payment_order.transfer_file", "payment_order", po.Id.ToString(), new { po.Number, po.Amount, po.BeneficiaryAccountNo, exportNo = no, batch = ids.Count, total }, po.RowVersion);
                await db.SaveChangesAsync();
            }
            return new TransferFile(rows, total, rows.Any(r => r.ExportNo > 1) || ids.Any(i => orders[i].Status == PaymentOrderStatus.SentToBank), clock.UtcNow, orders[ids[0]].Currency);
        });
    }

    /// <summary>
    /// Records the bank's execution and generates the BP Draft voucher (via the posting rule for the order's
    /// business event). The voucher description carries the bank reference so statement matching can find it.
    /// </summary>
    public async Task<(PaymentOrder Order, Voucher Voucher)> MarkExecutedAsync(SessionContext ctx, Guid id, DateOnly executedDate, string bankReference)
    {
        ctx.Require(Permissions.BankDocument);
        return await db.InTransactionAsync(async () =>
        {
            var po = await LoadAsync(ctx, id);
            po.MarkExecuted(executedDate, bankReference);
            po.RowVersion++;
            var v = await CreateVoucherCoreAsync(ctx, po);
            await audit.AppendAsync(ctx.CompanyId, ctx, "payment_order.execute", "payment_order", po.Id.ToString(),
                new { po.Number, executedDate, bankReference, voucher = v.Number }, po.RowVersion);
            await db.SaveChangesAsync();
            return (po, v);
        });
    }

    /// <summary>Regenerates the accounting voucher after the previous one was cancelled or reversed.</summary>
    public async Task<Voucher> RecreateVoucherAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.BankDocument);
        return await db.InTransactionAsync(async () =>
        {
            var po = await LoadAsync(ctx, id);
            if (po.Status != PaymentOrderStatus.ExecutedByBank)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {po.Number} ở trạng thái {po.Status}; chỉ lập lại chứng từ khi ngân hàng đã thực hiện mà chưa hạch toán.");
            if (po.VoucherId is { } existing && await db.Vouchers.AnyAsync(v => v.Id == existing && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed))
                throw new DomainException(ErrorCodes.DuplicateSource, "Lệnh đã có chứng từ hạch toán đang hiệu lực; một khoản chi không được ghi sổ hai lần.");
            var v = await CreateVoucherCoreAsync(ctx, po);
            po.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "payment_order.voucher", "payment_order", po.Id.ToString(), new { po.Number, voucher = v.Number }, po.RowVersion);
            await db.SaveChangesAsync();
            return v;
        });
    }

    private async Task<Voucher> CreateVoucherCoreAsync(SessionContext ctx, PaymentOrder po)
    {
        var attempt = await db.Vouchers.CountAsync(v => v.CompanyId == po.CompanyId && v.SourceSystem == PaymentOrder.SourceSystem
                                                        && v.SourceId != null && v.SourceId.StartsWith(po.Id.ToString())) + 1;
        var date = po.ExecutedDate!.Value;
        var v = po.Currency is not null ? await CreateForeignVoucherAsync(ctx, po, attempt) : await documents.CreateAsync(ctx, new BusinessDocument(VoucherTypes.BankPayment, po.BusinessEvent, date, date,
            $"{po.Description} (UNC {po.Number}, GD NH {po.BankReference})", po.PartnerId, po.BankAccountId,
            [new BusinessDocumentLine(po.Amount, SettleJournalLineId: po.SettleJournalLineId, Description: $"{po.Description} - {po.BankReference}")],
            PaymentOrder.SourceSystem, $"{po.Id}:{attempt}"));
        po.VoucherId = v.Id;
        return v;
    }

    /// <summary>Chi ngoại tệ: Nợ công nợ theo giá trị ghi sổ (hoặc trả trước nhà cung cấp) / Có tiền theo tỷ giá bình quân, chênh lệch vào lãi, lỗ tỷ giá đã thực hiện.</summary>
    private async Task<Voucher> CreateForeignVoucherAsync(SessionContext ctx, PaymentOrder po, int attempt)
    {
        var settlement = new SettlementService(db, audit, clock);
        var target = po.SettleJournalLineId is { } id ? await CurrentLineAsync(settlement, po.CompanyId, await db.JournalLines.AsNoTracking().FirstAsync(l => l.Id == id && l.CompanyId == po.CompanyId)) : null;
        var advance = target?.AccountId ?? await db.AccountRoleMappings.Where(m => m.CompanyId == po.CompanyId && m.RoleCode == "AP_TRADE").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
                      ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa ánh xạ vai trò tài khoản AP_TRADE (phải trả người bán).");
        var date = po.ExecutedDate!.Value;
        var lines = await Fx.FxPaymentService.PaymentLinesAsync(db, settlement, po.CompanyId, po.BankAccountId, po.Currency!, po.Amount, date, $"{po.Description} - {po.BankReference}", target, advance, po.PartnerId);
        return await documents.CreateLinesAsync(ctx, new Accounting.VoucherInput(VoucherTypes.General, date, date, $"{po.Description} (UNC {po.Number}, GD NH {po.BankReference})", lines,
            SourceSystem: PaymentOrder.SourceSystem, SourceId: $"{po.Id}:{attempt}"));
    }

    private async Task<PaymentOrder> TransitionAsync(SessionContext ctx, Guid id, string permission, string action, Action<PaymentOrder> apply, long? expectedRowVersion = null, bool checkPayable = false)
    {
        ctx.Require(permission);
        return await db.InTransactionAsync(async () =>
        {
            var po = await LoadAsync(ctx, id);
            if (expectedRowVersion is { } rv && po.RowVersion != rv)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Lệnh {po.Number} đã được thay đổi (phiên bản {po.RowVersion}, bạn đang xem phiên bản {rv}). Vui lòng tải lại.");
            var from = po.Status;
            apply(po);
            if (checkPayable) await EnsurePayableAsync(ctx.CompanyId, po.SettleJournalLineId, po.PartnerId, po.Amount, po.Currency, po.Id, $"Lệnh {po.Number}");
            if (action == "approve")
                await Printing.PrintCapture.AddAsync(db, clock, ctx.CompanyId, ctx.UserId, Domain.Printing.PrintDocumentTypes.Payment, po.Id, po.RequestedDate, new Printing.PrintKeys([po.PartnerId], [po.BankAccountId], PayerAccount: po.BankAccountId));
            po.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, $"payment_order.{action}", "payment_order", po.Id.ToString(), new { po.Number, from, to = po.Status, po.CancelReason }, po.RowVersion);
            await db.SaveChangesAsync();
            return po;
        });
    }

    private async Task<PaymentOrder> LoadAsync(SessionContext ctx, Guid id)
        => await db.PaymentOrders.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == ctx.CompanyId)
           ?? throw new DomainException(ErrorCodes.NotFound, "Lệnh thanh toán không tồn tại.");

    /// <summary>Called by the posting engine inside the posting/reversal transaction.</summary>
    internal static async Task OnVoucherPostedAsync(HakDbContext db, Voucher v)
    {
        if (OrderIdOf(v) is not { } id) return;
        var po = await db.PaymentOrders.FirstAsync(p => p.Id == id && p.CompanyId == v.CompanyId);
        po.MarkPosted(v.Id);
        po.RowVersion++;
    }

    internal static async Task OnVoucherReversedAsync(HakDbContext db, Voucher original)
    {
        if (OrderIdOf(original) is not { } id) return;
        var po = await db.PaymentOrders.FirstAsync(p => p.Id == id && p.CompanyId == original.CompanyId);
        if (po.Status == PaymentOrderStatus.Reconciled)
            throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {po.Number} đã đối chiếu sao kê; hủy kết quả đối chiếu trước khi đảo chứng từ.");
        po.UndoPosting();
        po.RowVersion++;
    }

    private static Guid? OrderIdOf(Voucher v)
        => v.SourceSystem == PaymentOrder.SourceSystem && v.SourceId is { } s && Guid.TryParse(s.Split(':')[0], out var id) ? id : null;
}
