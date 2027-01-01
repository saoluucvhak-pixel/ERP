using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Banking;
using Hak.Application.Common;
using Hak.Application.Rules;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Advances;
using Hak.Domain.Banking;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Ledger;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Advances;

public sealed record AdvanceInput(Guid EmployeeId, string Purpose, decimal Amount, DateOnly RequestDate, DateOnly DueDate, string? Department = null);

/// <summary>
/// Một dòng bảng kê hoàn ứng. Khoản chi: TK chi phí, tiền trước thuế, kèm hóa đơn GTGT mua vào nếu có (người bán, ký hiệu, số, ngày, thuế suất, tiền thuế, TK thuế).
/// Trả hộ nhà cung cấp: TK phải trả, nhà cung cấp, dòng công nợ được tất toán.
/// </summary>
public sealed record AdvanceLineInput(Guid ExpenseAccountId, decimal Amount, string? Description = null, string? DocumentNo = null, DateOnly? DocumentDate = null,
    AdvanceLineKind Kind = AdvanceLineKind.Expense, Guid? PartnerId = null, Guid? SettleJournalLineId = null, string? SellerName = null, string? SellerTaxCode = null,
    string? InvoiceSeries = null, decimal? VatRate = null, decimal VatAmount = 0, Guid? VatAccountId = null);

/// <param name="Lines">Bảng kê của đợt; trống khi đợt chỉ nộp lại tiền.</param>
/// <param name="Refund">Tiền nhân viên nộp lại ở đợt này (thu bằng phiếu thu 01-TT hoặc báo Có vào <paramref name="CashAccountId"/>).</param>
/// <param name="Final">Đợt cuối: phần chênh lệch phải xử lý theo <paramref name="Handling"/>. Đợt không phải đợt cuối giữ phần còn lại trên TK tạm ứng.</param>
/// <param name="ViaPaymentOrder">Chi bổ sung qua lệnh thanh toán (UNC) thay cho báo Nợ.</param>
/// <param name="PayrollJournalLineId">Khoản lương phải trả (Có TK phải trả người lao động của nhân viên) được trừ khi khấu trừ lương. Bắt buộc khi trừ lương (chị chốt 30/12/2026).</param>
public sealed record AdvanceSettleInput(DateOnly Date, IReadOnlyList<AdvanceLineInput> Lines, Guid? CashAccountId = null, decimal Refund = 0, bool Final = true, string? Handling = null,
    bool ViaPaymentOrder = false, string? Note = null, Guid? PayrollJournalLineId = null);

public sealed record AdvanceSettleResult(AdvanceSettlement Round, Voucher? Voucher, Voucher? CashVoucher, PaymentOrder? Order);

/// <summary>
/// Tạm ứng và hoàn ứng. Đề nghị (người lập) → duyệt (người khác) → chi tạm ứng: phiếu chi 02-TT, báo Nợ hoặc lệnh thanh toán (Nợ TK tạm ứng theo từng người / Có tiền)
/// → quyết toán một hoặc nhiều đợt cho tới khi số dư TK tạm ứng của khoản bằng 0. Mỗi đợt: chứng từ quyết toán (Nợ chi phí, thuế GTGT đầu vào, phải trả nhà cung cấp,
/// phải trả người lao động / Có TK tạm ứng) và chứng từ tiền riêng (phiếu thu 01-TT, báo Có khi nộp lại; phiếu chi 02-TT, báo Nợ, lệnh thanh toán khi chi bổ sung).
/// TK tạm ứng lấy từ vai trò ADVANCE, phải theo dõi theo đối tượng. Phần chi vượt ghi Có TK vai trò ADVANCE_EXCESS_PAYABLE (phải trả nhân viên, thường 3388), chi bổ sung ghi Nợ tài khoản đó,
/// nên TK tạm ứng không mang số dư Có. Trạng thái và số còn nợ lấy từ sổ cái (<see cref="AdvanceBook"/>), không ghi riêng.
/// </summary>
public sealed partial class AdvanceService(HakDbContext db, AccountingEngine engine, BusinessDocumentService documents, PaymentOrderService orders, AuditService audit, IClock clock)
{
    /// <summary>Ngày xét trạng thái khi thao tác: mọi chứng từ đã ghi sổ, kể cả ghi lùi hay ghi trước ngày hôm nay (chi tạm ứng ghi ngày mai vẫn là đã chi).</summary>
    private static readonly DateOnly Ever = new(9998, 12, 31);
    public const string Role = "ADVANCE";
    public const string Source = "HAK.ADVANCE";
    /// <summary>Nghiệp vụ thu, chi của quy tắc định khoản: chi tạm ứng hoặc chi bổ sung (Nợ TK tạm ứng / Có tiền) và nhân viên nộp lại tiền (Nợ tiền / Có TK tạm ứng).</summary>
    public const string PaymentEvent = "ADVANCE_PAYMENT", RefundEvent = "ADVANCE_REFUND";
    /// <summary>Chi bổ sung phần chi vượt: Nợ TK phải trả nhân viên phần chi vượt (vai trò <see cref="ExcessRole"/>) / Có tiền.</summary>
    public const string ExtraEvent = "ADVANCE_EXTRA_PAYMENT";
    public const string PayrollRole = "PAYROLL_PAYABLE", VatInputRole = "VAT_INPUT";
    /// <summary>Phải trả nhân viên phần chi vượt số tạm ứng (thường 3388). Quyết toán chi vượt ghi Có tài khoản này, không ghi Có TK tạm ứng (chị chốt 30/12/2026).</summary>
    public const string ExcessRole = "ADVANCE_EXCESS_PAYABLE";

    private readonly SettlementService settlement = new(db, audit, clock);

    public async Task<AdvanceRequest> CreateAsync(SessionContext ctx, AdvanceInput input)
    {
        ctx.Require(Permissions.CashDocument);
        Validate(input);
        return await db.InTransactionAsync(async () =>
        {
            var emp = await EmployeeAsync(ctx, input.EmployeeId);
            var holdings = await HoldingsAsync(ctx.CompanyId, emp.Id, input.RequestDate, null);
            var a = new AdvanceRequest
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, EmployeeId = emp.Id, Purpose = input.Purpose.Trim(), Amount = input.Amount, RequestDate = input.RequestDate,
                DueDate = input.DueDate, Department = Clean(input.Department), CreatedBy = ctx.UserId, CreatedAt = clock.UtcNow, RowVersion = 1,
            };
            a.Number = await NextNumberAsync(ctx.CompanyId, input.RequestDate);
            db.AdvanceRequests.Add(a);
            await audit.AppendAsync(ctx.CompanyId, ctx, "advance.create", "advance", a.Id.ToString(), new
            {
                a.Number, emp = emp.Code, a.Amount, a.DueDate, overdueBefore = holdings.Count(h => h.OverdueDays > 0),
                holding = holdings.Sum(h => h.Outstanding), overdueAmount = holdings.Where(h => h.OverdueDays > 0).Sum(h => h.Outstanding),
            }, a.RowVersion);
            await db.SaveChangesAsync();
            return a;
        });
    }

    /// <summary>Sửa đề nghị khi còn chờ duyệt. Người sửa trở thành người lập (người duyệt phải khác người này).</summary>
    public async Task<AdvanceRequest> UpdateAsync(SessionContext ctx, Guid id, AdvanceInput input, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.CashDocument);
        Validate(input);
        return await db.InTransactionAsync(async () =>
        {
            var a = await LoadAsync(ctx, id);
            CheckVersion(a, expectedRowVersion);
            if (a.Status != AdvanceStatus.Requested) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đề nghị {a.Number} đã được duyệt, từ chối hoặc hủy; chỉ sửa được khi còn chờ duyệt.");
            var emp = await EmployeeAsync(ctx, input.EmployeeId);
            var before = new { a.EmployeeId, a.Purpose, a.Amount, a.RequestDate, a.DueDate, a.Department };
            a.EmployeeId = emp.Id; a.Purpose = input.Purpose.Trim(); a.Amount = input.Amount; a.RequestDate = input.RequestDate; a.DueDate = input.DueDate;
            a.Department = Clean(input.Department); a.CreatedBy = ctx.UserId;
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "advance.update", "advance", a.Id.ToString(), new { a.Number, before, after = new { a.EmployeeId, a.Purpose, a.Amount, a.RequestDate, a.DueDate, a.Department } }, a.RowVersion);
            await db.SaveChangesAsync();
            return a;
        });
    }

    /// <summary>
    /// Duyệt hoặc từ chối. Nhân viên còn khoản tạm ứng QUÁ HẠN quyết toán tại ngày đề nghị thì người duyệt phải ghi lý do cho ứng tiếp (lưu ở ghi chú duyệt và nhật ký).
    /// </summary>
    public async Task<AdvanceRequest> DecideAsync(SessionContext ctx, Guid id, bool approve, string? note, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.VoucherApprove);
        if (!approve && string.IsNullOrWhiteSpace(note)) throw new DomainException(ErrorCodes.ReasonRequired, "Từ chối phải ghi lý do.");
        return await db.InTransactionAsync(async () =>
        {
            var a = await LoadAsync(ctx, id);
            CheckVersion(a, expectedRowVersion);
            if (a.Status != AdvanceStatus.Requested) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đề nghị {a.Number} không ở trạng thái chờ duyệt.");
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            if (company.RequireDistinctApprover && a.CreatedBy == ctx.UserId) throw new DomainException(ErrorCodes.SodViolation, "Người duyệt tạm ứng phải khác người lập đề nghị.");
            var holdings = await HoldingsAsync(ctx.CompanyId, a.EmployeeId, a.RequestDate, a.Id);
            var overdue = holdings.Where(h => h.OverdueDays > 0).ToList();
            if (approve && overdue.Count > 0 && string.IsNullOrWhiteSpace(note))
                throw new DomainException(ErrorCodes.ReasonRequired,
                    $"Nhân viên còn {overdue.Count} khoản tạm ứng quá hạn quyết toán ({string.Join("; ", overdue.Select(h => $"{h.Number}: còn {h.Outstanding.Vn()}, quá {h.OverdueDays} ngày"))}). Ghi lý do cho ứng tiếp để duyệt.");
            a.Status = approve ? AdvanceStatus.Approved : AdvanceStatus.Rejected;
            a.DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(); a.DecidedBy = ctx.UserId; a.DecidedAt = clock.UtcNow;
            if (approve && overdue.Count > 0) a.OverdueOverride = a.DecisionNote;
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, approve ? "advance.approve" : "advance.reject", "advance", a.Id.ToString(), new
            {
                a.Number, note, holding = holdings.Select(h => new { h.Number, h.Outstanding, h.OverdueDays }),
                overdueOverride = approve && overdue.Count > 0 ? a.DecisionNote : null,
            }, a.RowVersion);
            await db.SaveChangesAsync();
            return a;
        });
    }

    public async Task CancelAsync(SessionContext ctx, Guid id, string reason, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.CashDocument);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy.");
        await db.InTransactionAsync(async () =>
        {
            var a = await LoadAsync(ctx, id);
            CheckVersion(a, expectedRowVersion);
            var row = (await RowsAsync(ctx, [a], Ever)).Single();
            if (row.Status is not (AdvanceStatus.Requested or AdvanceStatus.Approved) || row.PaymentPending || row.Paid != 0)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đề nghị {a.Number} đã lập chứng từ chi hoặc đã chi; hủy chứng từ chi trước.");
            if (a.PaymentOrderId is { } po && await db.PaymentOrders.AnyAsync(o => o.Id == po && o.Status != PaymentOrderStatus.Cancelled))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đề nghị {a.Number} đang có lệnh thanh toán; hủy lệnh trước.");
            a.Status = AdvanceStatus.Cancelled; a.DecisionNote = reason.Trim();
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "advance.cancel", "advance", a.Id.ToString(), new { a.Number, reason }, a.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    /// <summary>
    /// Chứng từ chi tạm ứng nháp: tiền mặt thì phiếu chi 02-TT, tiền gửi thì báo Nợ (Nợ TK tạm ứng theo người nhận, hạn quyết toán / Có TK tiền). Đi qua luồng duyệt, ghi sổ như mọi chứng từ.
    /// Cần quy tắc định khoản của nghiệp vụ "chi tạm ứng" (Thiết lập → Hạch toán tự động → Phiếu thu, phiếu chi).
    /// </summary>
    public async Task<Voucher> CreatePaymentVoucherAsync(SessionContext ctx, Guid id, Guid cashAccountId, DateOnly date, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var (a, row) = await ReadyToPayAsync(ctx, id, date, expectedRowVersion);
            await AdvanceAccountAsync(ctx);
            var cash = await CashAccountAsync(ctx, cashAccountId);
            var type = cash.CashKind == CashKind.Cash ? VoucherTypes.CashPayment : VoucherTypes.BankPayment;
            var v = await documents.CreateAsync(ctx, new BusinessDocument(type, PaymentEvent, date, date, $"Chi tạm ứng {a.Number} – {row.EmployeeName}: {a.Purpose}", a.EmployeeId, cashAccountId,
                [new BusinessDocumentLine(a.Amount, Description: $"Tạm ứng {a.Number}", DueDate: a.DueDate)],
                Source, await SourceKeys.NextAsync(db, ctx.CompanyId, Source, $"{a.Id}:pay"), CounterpartyName: row.EmployeeName, CounterpartyUnit: a.Department));
            a.PaymentVoucherId = v.Id;
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "advance.payment_voucher", "advance", a.Id.ToString(), new { a.Number, voucher = v.Number, v.VoucherType }, a.RowVersion);
            await db.SaveChangesAsync();
            return v;
        });
    }

    /// <summary>Chi tạm ứng qua ngân hàng bằng lệnh thanh toán (UNC): đi qua luồng duyệt lệnh, gửi ngân hàng, đối chiếu sao kê; ngân hàng chi xong thì sinh báo Nợ ghi Nợ TK tạm ứng.</summary>
    public async Task<PaymentOrder> CreatePaymentOrderAsync(SessionContext ctx, Guid id, Guid bankAccountId, DateOnly date, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.BankDocument);
        return await db.InTransactionAsync(async () =>
        {
            var (a, row) = await ReadyToPayAsync(ctx, id, date, expectedRowVersion);
            await AdvanceAccountAsync(ctx);
            await RequireRuleAsync(ctx, VoucherTypes.BankPayment, PaymentEvent, date);
            var po = await orders.CreateAsync(ctx, new PaymentOrderInput(bankAccountId, a.EmployeeId, a.Amount, date, $"Tạm ứng {a.Number} – {row.EmployeeName}: {a.Purpose}", BusinessEvent: PaymentEvent));
            a.PaymentOrderId = po.Id;
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "advance.payment_order", "advance", a.Id.ToString(), new { a.Number, order = po.Number }, a.RowVersion);
            await db.SaveChangesAsync();
            return po;
        });
    }

    /// <summary>Cách gọi gọn: một lần quyết toán toàn bộ; chênh lệch thu, chi ngay qua <paramref name="cashAccountId"/>.</summary>
    public Task<AdvanceSettleResult> SettleAsync(SessionContext ctx, Guid id, DateOnly date, IReadOnlyList<AdvanceLineInput> lines, Guid? cashAccountId, long? expectedRowVersion = null)
        => SettleAsync(ctx, id, new AdvanceSettleInput(date, lines, cashAccountId), expectedRowVersion);

    /// <summary>
    /// Một đợt quyết toán hoặc hoàn ứng. Bảng kê ghi Nợ chi phí (tiền trước thuế), Nợ thuế GTGT đầu vào (tiền thuế), Nợ phải trả nhà cung cấp (trả hộ), Nợ phải trả người lao động
    /// (khấu trừ lương) / Có TK tạm ứng, bù trừ đúng khoản đã chi. Nộp lại tiền là phiếu thu hoặc báo Có riêng; chi vượt ghi Có TK tạm ứng phần vượt, chi bổ sung bằng phiếu chi,
    /// báo Nợ hoặc lệnh thanh toán riêng (ngay, hoặc sau bằng <see cref="PayExtraAsync"/>). Mọi chứng từ là nháp, đi qua luồng duyệt và ghi sổ.
    /// </summary>
    public async Task<AdvanceSettleResult> SettleAsync(SessionContext ctx, Guid id, AdvanceSettleInput input, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.CashDocument); ctx.Require(Permissions.VoucherCreate);
        if (input.Lines.Any(l => l.Amount <= 0)) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền mỗi khoản chi phải lớn hơn 0.");
        if (input.Lines.Any(l => l.VatAmount < 0)) throw new DomainException(ErrorCodes.AmountNotPositive, "Tiền thuế GTGT không được âm.");
        if (input.Refund < 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền nộp lại không được âm.");
        if (input.Handling is { } hd && !AdvanceHandling.All.Contains(hd)) throw new DomainException(ErrorCodes.ValidationFailed, $"Cách xử lý chênh lệch '{hd}' không hợp lệ.");
        return await db.InTransactionAsync(async () =>
        {
            var a = await LoadAsync(ctx, id);
            CheckVersion(a, expectedRowVersion);
            var row = (await RowsAsync(ctx, [a], Ever)).Single();
            if (row.SettlementPending) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khoản {a.Number} còn chứng từ quyết toán, thu hoặc chi của đợt trước chưa ghi sổ; ghi sổ hoặc hủy trước khi lập đợt mới.");
            if (row.Paid <= 0 || row.PaymentPending) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khoản tạm ứng {a.Number} chưa chi (chứng từ chi chưa ghi sổ).");
            var advance = await AdvanceAccountAsync(ctx);
            var open = await OpenPaymentLinesAsync(ctx, a, advance.Id);
            var available = open.Sum(o => o.Open);
            if (available <= 0) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khoản tạm ứng {a.Number} đã quyết toán hết.");

            var prepared = await PrepareLinesAsync(ctx, input.Lines);
            await CheckSupplierTargetsAsync(ctx, input.Date, input.Lines);
            var spent = input.Lines.Sum(l => l.Amount + l.VatAmount);
            var refund = input.Refund;
            decimal payroll = 0, extra = 0;
            var handling = input.Handling;
            var final = input.Final || spent + refund >= available;
            if (!final)
            {
                if (handling is not (null or AdvanceHandling.None)) throw new DomainException(ErrorCodes.ValidationFailed, "Đợt quyết toán một phần không xử lý chênh lệch; phần còn lại tiếp tục theo dõi trên TK tạm ứng.");
                handling = AdvanceHandling.None;
            }
            else
            {
                var diff = available - spent - refund;                // > 0 còn thừa, < 0 chi vượt
                handling ??= diff == 0 ? AdvanceHandling.None
                    : input.CashAccountId is null ? throw new DomainException(ErrorCodes.ValidationFailed, diff > 0 ? "Chi ít hơn tạm ứng: chọn cách xử lý phần còn thừa (thu lại tiền, giữ trên TK tạm ứng hoặc trừ lương)." : "Chi nhiều hơn tạm ứng: chọn cách xử lý phần chi vượt (chi bổ sung ngay hoặc ghi nhận để chi sau).")
                    : diff > 0 ? AdvanceHandling.RefundNow : AdvanceHandling.ExtraNow;
                if (handling == AdvanceHandling.None && diff != 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Còn chênh lệch {Math.Abs(diff).Vn()}: chọn cách xử lý.");
                if (handling is AdvanceHandling.RefundNow or AdvanceHandling.Keep or AdvanceHandling.Payroll && diff < 0)
                    throw new DomainException(ErrorCodes.ValidationFailed, "Chi vượt số tạm ứng: chỉ chọn được chi bổ sung ngay hoặc ghi nhận để chi sau.");
                if (handling is AdvanceHandling.ExtraNow or AdvanceHandling.ExtraLater && (diff > 0 || refund > 0))
                    throw new DomainException(ErrorCodes.ValidationFailed, "Chi chưa hết số tạm ứng: không có phần chi vượt để chi bổ sung.");
                if (handling == AdvanceHandling.RefundNow) refund += diff;
                if (handling == AdvanceHandling.Payroll) payroll = diff;
                if (handling is AdvanceHandling.ExtraNow or AdvanceHandling.ExtraLater) extra = -diff;
                final = handling != AdvanceHandling.Keep || diff == 0;
            }
            if (extra == 0 && spent + refund + payroll > available)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Số quyết toán và nộp lại ({(spent + refund).Vn()}) vượt số tạm ứng còn lại {available.Vn()}.");
            if (spent == 0 && refund == 0 && payroll == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Đợt quyết toán chưa có khoản chi, tiền nộp lại hay khấu trừ nào.");
            if (payroll > 0) await CheckPayrollLineAsync(ctx, a.EmployeeId, input.PayrollJournalLineId, payroll, input.Date);
            var excess = extra > 0 ? await ExcessAccountAsync(ctx, advance.Id) : null;
            // Đã chi bổ sung ở đợt trước mà chứng từ quyết toán của đợt đó bị đảo (phiếu chi bổ sung còn nguyên): dòng Nợ TK phải trả phần chi vượt còn mở, nhân viên đang
            // nợ lại số đó. Chi bổ sung ngay chỉ chi phần chênh; đã chi đủ thì không chi nữa: ghi nhận để chi sau, khi ghi sổ chứng từ quyết toán tự bù trừ khoản đã chi (T13).
            decimal prepaid = 0, payNow = extra;
            if (extra > 0 && handling == AdvanceHandling.ExtraNow)
            {
                prepaid = (await OpenPrepaidExtraLinesAsync(ctx, a, excess!.Id)).Sum(o => o.Open);
                payNow = extra - prepaid;
                if (payNow <= 0)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Khoản {a.Number} đã chi bổ sung {prepaid.Vn()} ở đợt quyết toán đã đảo, đủ phần chi vượt {extra.Vn()} của đợt này: không chi thêm. "
                        + "Chọn \"Ghi nhận, chi bổ sung sau\": khi ghi sổ, chứng từ quyết toán tự bù trừ vào khoản đã chi.");
            }
            Domain.Catalog.Account? cash = null;
            if (refund > 0 || (extra > 0 && handling == AdvanceHandling.ExtraNow))
            {
                if (input.CashAccountId is not { } cid) throw new DomainException(ErrorCodes.ValidationFailed, refund > 0 ? "Chọn quỹ hoặc tài khoản ngân hàng nhận tiền nộp lại." : "Chọn quỹ hoặc tài khoản ngân hàng chi bổ sung.");
                cash = await CashAccountAsync(ctx, cid);
                if (input.ViaPaymentOrder && (refund > 0 || cash.CashKind != CashKind.Bank)) throw new DomainException(ErrorCodes.ValidationFailed, "Lệnh thanh toán chỉ dùng để chi bổ sung từ tài khoản tiền gửi ngân hàng.");
            }

            var roundNo = await db.AdvanceSettlements.Where(r => r.AdvanceId == a.Id).Select(r => (int?)r.RoundNo).MaxAsync() ?? 0;
            var round = new AdvanceSettlement
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, AdvanceId = a.Id, RoundNo = roundNo + 1, SettlementDate = input.Date, Spent = spent, Refund = refund, Payroll = payroll, Extra = extra,
                Handling = handling ?? AdvanceHandling.None, IsFinal = final, CashAccountId = cash?.Id, Note = Clean(input.Note), CreatedBy = ctx.UserId, CreatedAt = clock.UtcNow,
            };

            // Có TK tạm ứng bù trừ các khoản chi tạm ứng còn mở (cũ nhất trước); phần còn lại để cho phiếu thu nộp lại; phần chi vượt ghi Có không bù trừ.
            var left = open.Select(o => (o.LineId, o.Open)).ToList();
            List<(Guid? Line, decimal Amount)> Take(decimal amount)
            {
                var list = new List<(Guid?, decimal)>();
                for (var i = 0; i < left.Count && amount > 0; i++)
                {
                    var take = Math.Min(left[i].Open, amount);
                    if (take <= 0) continue;
                    list.Add((left[i].LineId, take));
                    left[i] = (left[i].LineId, left[i].Open - take);
                    amount -= take;
                }
                if (amount > 0) list.Add((null, amount));
                return list;
            }

            Voucher? gj = null;
            if (spent > 0 || payroll > 0)
            {
                var vl = new List<VoucherLineInput>();
                foreach (var (l, p) in input.Lines.Zip(prepared))
                {
                    var text = string.Join(" – ", new[] { l.Description, l.DocumentNo is null ? null : $"{(l.InvoiceSeries is null ? "CT" : $"HĐ {l.InvoiceSeries}")} {l.DocumentNo}" }.Where(x => !string.IsNullOrWhiteSpace(x)));
                    vl.Add(new VoucherLineInput(l.ExpenseAccountId, Side.Debit, l.Amount, l.Kind == AdvanceLineKind.SupplierPayment ? l.PartnerId : null,
                        Description: string.IsNullOrWhiteSpace(text) ? $"Quyết toán tạm ứng {a.Number}" : text, SettleJournalLineId: l.Kind == AdvanceLineKind.SupplierPayment ? l.SettleJournalLineId : null));
                    if (l.VatAmount > 0) vl.Add(new VoucherLineInput(p.VatAccountId!.Value, Side.Debit, l.VatAmount, p.VatPartner, Description: $"Thuế GTGT HĐ {l.InvoiceSeries} {l.DocumentNo}"));
                }
                if (payroll > 0)
                {
                    var (payAcc, payPartner) = await PayrollAccountAsync(ctx, a.EmployeeId);
                    vl.Add(new VoucherLineInput(payAcc, Side.Debit, payroll, payPartner, Description: $"Trừ lương hoàn ứng {a.Number}", SettleJournalLineId: input.PayrollJournalLineId));
                }
                // Phần đã giữ: Có TK tạm ứng, bù trừ đúng dòng chi tạm ứng. Phần chi vượt (không còn dòng chi để bù): Có TK phải trả nhân viên phần chi vượt, theo nhân viên.
                foreach (var (line, amount) in Take(spent + payroll))
                    vl.Add(line is null
                        ? new VoucherLineInput(excess!.Id, Side.Credit, amount, a.EmployeeId, Description: $"Chi vượt tạm ứng {a.Number}, phải trả nhân viên")
                        : new VoucherLineInput(advance.Id, Side.Credit, amount, a.EmployeeId, SettleJournalLineId: line, Description: $"Quyết toán tạm ứng {a.Number} đợt {round.RoundNo}"));
                var papers = input.Lines.Count(l => l.DocumentNo is not null);
                gj = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, input.Date, input.Date, $"Quyết toán tạm ứng {a.Number} đợt {round.RoundNo} – {row.EmployeeName}", vl,
                    SourceSystem: Source, SourceId: await SourceKeys.NextAsync(db, ctx.CompanyId, Source, $"{a.Id}:r{round.RoundNo}"), AttachedCount: papers > 0 ? papers : null));
                round.VoucherId = gj.Id;
            }

            Voucher? money = null; PaymentOrder? po = null;
            if (refund > 0)
            {
                var type = cash!.CashKind == CashKind.Cash ? VoucherTypes.CashReceipt : VoucherTypes.BankReceipt;
                var lines = Take(refund).Select(x => new BusinessDocumentLine(x.Amount, SettleJournalLineId: x.Line, Description: $"Nộp lại tạm ứng {a.Number}")).ToList();
                money = await documents.CreateAsync(ctx, new BusinessDocument(type, RefundEvent, input.Date, input.Date, $"Thu hoàn ứng {a.Number} đợt {round.RoundNo} – {row.EmployeeName}", a.EmployeeId, cash.Id, lines,
                    Source, await SourceKeys.NextAsync(db, ctx.CompanyId, Source, $"{a.Id}:h{round.RoundNo}"), CounterpartyName: row.EmployeeName, CounterpartyUnit: a.Department));
                round.CashVoucherId = money.Id;
            }
            if (extra > 0 && handling == AdvanceHandling.ExtraNow)
                (money, po) = await ExtraPaymentAsync(ctx, a, row.EmployeeName, round, cash!, input.ViaPaymentOrder, payNow, input.Date, null, ExtraEvent);

            db.AdvanceSettlements.Add(round);
            var no = await db.AdvanceSettlementLines.Where(l => l.AdvanceId == a.Id).Select(l => (int?)l.LineNo).MaxAsync() ?? 0;
            foreach (var (l, p) in input.Lines.Zip(prepared))
                db.AdvanceSettlementLines.Add(new AdvanceSettlementLine
                {
                    Id = Ids.New(), AdvanceId = a.Id, SettlementId = round.Id, LineNo = ++no, Kind = l.Kind, ExpenseAccountId = l.ExpenseAccountId, Amount = l.Amount,
                    Description = Clean(l.Description), DocumentNo = Clean(l.DocumentNo), DocumentDate = l.DocumentDate, PartnerId = l.PartnerId, SettleJournalLineId = l.SettleJournalLineId,
                    SellerName = Clean(l.SellerName), SellerTaxCode = Clean(l.SellerTaxCode), InvoiceSeries = Clean(l.InvoiceSeries), VatRate = l.VatRate, VatAmount = l.VatAmount,
                    VatAccountId = p.VatAccountId,
                });
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "advance.settle", "advance", a.Id.ToString(), new
            {
                a.Number, round = round.RoundNo, spent, refund, payroll, extra, prepaid, handling = round.Handling, final, available,
                voucher = gj?.Number, cash = money?.Number, order = po?.Number,
            }, a.RowVersion);
            await db.SaveChangesAsync();
            return new AdvanceSettleResult(round, gj, money, po);
        });
    }

    /// <summary>
    /// Chi bổ sung phần chi vượt đã ghi nhận ở đợt trước: phiếu chi 02-TT, báo Nợ hoặc lệnh thanh toán, bù trừ đúng các dòng Có còn mở. Phần chi vượt ghi trên TK phải trả nhân viên
    /// (vai trò ADVANCE_EXCESS_PAYABLE) chi theo nghiệp vụ <see cref="ExtraEvent"/>; phần chi vượt ghi Có TK tạm ứng theo cách làm trước 30/12/2026 vẫn chi theo nghiệp vụ chi tạm ứng.
    /// </summary>
    public async Task<AdvanceSettleResult> PayExtraAsync(SessionContext ctx, Guid id, Guid cashAccountId, DateOnly date, bool viaPaymentOrder = false, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var a = await LoadAsync(ctx, id);
            CheckVersion(a, expectedRowVersion);
            var row = (await RowsAsync(ctx, [a], Ever)).Single();
            if (row.SettlementPending) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khoản {a.Number} còn chứng từ của đợt trước chưa ghi sổ.");
            var advance = await AdvanceAccountAsync(ctx);
            var legacy = await OpenExtraLinesAsync(ctx, a, advance.Id);
            var excess = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == ExcessRole).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
            var (owed, businessEvent) = legacy.Count > 0 || excess is null ? (legacy, PaymentEvent) : (await OpenExtraLinesAsync(ctx, a, excess.Value), ExtraEvent);
            var amount = owed.Sum(o => o.Open);
            // Phần chi vượt đọc theo tài khoản đã ghi trên chứng từ quyết toán (L10): còn số mà không thấy trên tài khoản đang gán vai trò là đã đổi ánh xạ sau khi quyết toán.
            if (amount <= 0 && row.Owed > 0)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khoản {a.Number} còn {row.Owed.Vn()} chi vượt chờ chi bổ sung, ghi trên tài khoản khác tài khoản đang gán vai trò {ExcessRole} "
                    + "(đã đổi ánh xạ sau khi quyết toán). Gán lại vai trò về tài khoản đã ghi trên chứng từ quyết toán rồi chi bổ sung.");
            if (amount <= 0) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khoản {a.Number} không còn phần chi vượt chờ chi bổ sung (hoặc chứng từ quyết toán chưa ghi sổ).");
            var cash = await CashAccountAsync(ctx, cashAccountId);
            if (viaPaymentOrder && cash.CashKind != CashKind.Bank) throw new DomainException(ErrorCodes.ValidationFailed, "Lệnh thanh toán chỉ chi từ tài khoản tiền gửi ngân hàng.");
            var roundNo = await db.AdvanceSettlements.Where(r => r.AdvanceId == a.Id).Select(r => (int?)r.RoundNo).MaxAsync() ?? 0;
            var round = new AdvanceSettlement
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, AdvanceId = a.Id, RoundNo = roundNo + 1, SettlementDate = date, Extra = amount, Handling = AdvanceHandling.ExtraNow, IsFinal = true,
                CashAccountId = cash.Id, Note = "Chi bổ sung phần chi vượt", CreatedBy = ctx.UserId, CreatedAt = clock.UtcNow,
            };
            var (money, po) = await ExtraPaymentAsync(ctx, a, row.EmployeeName, round, cash, viaPaymentOrder, amount, date, owed, businessEvent);
            db.AdvanceSettlements.Add(round);
            a.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "advance.pay_extra", "advance", a.Id.ToString(), new { a.Number, round = round.RoundNo, amount, cash = money?.Number, order = po?.Number }, a.RowVersion);
            await db.SaveChangesAsync();
            return new AdvanceSettleResult(round, null, money, po);
        });
    }

    private async Task<(Voucher? Voucher, PaymentOrder? Order)> ExtraPaymentAsync(SessionContext ctx, AdvanceRequest a, string employee, AdvanceSettlement round, Domain.Catalog.Account cash, bool viaPaymentOrder, decimal amount,
        DateOnly date, IReadOnlyList<(Guid LineId, decimal Open)>? owed, string businessEvent)
    {
        var text = $"Chi bổ sung tạm ứng {a.Number} đợt {round.RoundNo} – {employee}";
        if (viaPaymentOrder)
        {
            await RequireRuleAsync(ctx, VoucherTypes.BankPayment, businessEvent, date);
            Guid? target = owed is { Count: 1 } ? owed[0].LineId : null;     // lệnh chỉ tất toán được một dòng; nhiều dòng thì ghép khi ghi sổ
            var po = await orders.CreateAsync(ctx, new PaymentOrderInput(cash.Id, a.EmployeeId, amount, date, text, SettleJournalLineId: target, BusinessEvent: businessEvent));
            round.PaymentOrderId = po.Id;
            return (null, po);
        }
        var type = cash.CashKind == CashKind.Cash ? VoucherTypes.CashPayment : VoucherTypes.BankPayment;
        List<BusinessDocumentLine> lines = owed is { Count: > 0 } ? owed.Select(o => new BusinessDocumentLine(o.Open, SettleJournalLineId: o.LineId, Description: $"Chi bổ sung tạm ứng {a.Number}")).ToList()
            : [new BusinessDocumentLine(amount, Description: $"Chi bổ sung tạm ứng {a.Number}")];
        var v = await documents.CreateAsync(ctx, new BusinessDocument(type, businessEvent, date, date, text, a.EmployeeId, cash.Id, lines,
            Source, await SourceKeys.NextAsync(db, ctx.CompanyId, Source, $"{a.Id}:x{round.RoundNo}"), CounterpartyName: employee, CounterpartyUnit: a.Department));
        round.CashVoucherId = v.Id;
        return (v, null);
    }

    // ------------------------------------------------------------------ ghép tự động khi ghi sổ

    /// <summary>
    /// Gọi trong giao dịch ghi sổ: dòng TK tạm ứng, dòng TK phải trả phần chi vượt của nhân viên không chỉ định khoản bù trừ (phần chi vượt, phiếu chi bổ sung lập cùng lúc
    /// với chứng từ quyết toán) được ghép với dòng ngược chiều còn mở cùng tài khoản của chính khoản tạm ứng đó, để công nợ chi tiết không treo hai khoản bù nhau.
    /// </summary>
    internal static async Task OnVoucherPostedAsync(HakDbContext db, SettlementService settlement, Voucher v, JournalEntry entry, Guid userId)
    {
        Guid? aid = null;
        if (v.SourceSystem == Source) aid = AdvanceBook.AdvanceIdOf(v.SourceId);
        else if (v.SourceSystem == PaymentOrder.SourceSystem && AdvanceBook.AdvanceIdOf(v.SourceId) is { } po)
            aid = await db.AdvanceRequests.Where(x => x.PaymentOrderId == po).Select(x => (Guid?)x.Id).FirstOrDefaultAsync()
                  ?? await db.AdvanceSettlements.Where(r => r.PaymentOrderId == po).Select(r => (Guid?)r.AdvanceId).FirstOrDefaultAsync();
        if (aid is null) return;
        var a = await db.AdvanceRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == aid && x.CompanyId == v.CompanyId);
        var accounts = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == v.CompanyId && (m.RoleCode == Role || m.RoleCode == ExcessRole)).Select(m => m.AccountId).Distinct().ToListAsync();
        if (a is null || accounts.Count == 0) return;
        var named = v.Lines.Where(l => l.SettleJournalLineId is not null).Select(l => l.LineNo).ToHashSet();
        var fresh = entry.Lines.Where(l => accounts.Contains(l.AccountId) && l.PartnerId == a.EmployeeId && !named.Contains(l.LineNo)).ToList();
        if (fresh.Count == 0) return;
        var rounds = await db.AdvanceSettlements.AsNoTracking().Where(r => r.AdvanceId == a.Id).ToListAsync();
        var ids = (await AdvanceBook.VouchersAsync(db, v.CompanyId, [a], rounds)).Select(x => x.Id).Where(x => x != v.Id).ToList();
        if (ids.Count == 0) return;
        var others = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                            where ids.Contains(e.VoucherId) && accounts.Contains(l.AccountId) && l.PartnerId == a.EmployeeId
                            orderby l.PostingDate select l).ToListAsync();
        foreach (var line in fresh)
            foreach (var other in others.Where(o => o.Side != line.Side && o.AccountId == line.AccountId))
            {
                var (_, mine) = await settlement.OpenBothAsync(line);
                if (mine <= 0) break;
                var (_, theirs) = await settlement.OpenBothAsync(other);
                if (theirs <= 0) continue;
                var (debit, credit) = line.Side == Side.Debit ? (line, other) : (other, line);
                await settlement.AllocateCoreAsync(v.CompanyId, debit, credit, Math.Min(mine, theirs), debit.PostingDate > credit.PostingDate ? debit.PostingDate : credit.PostingDate,
                    Domain.Settlement.SettlementOrigins.Auto, v.Id, userId);
            }
    }

    // ------------------------------------------------------------------ helpers

    private static void Validate(AdvanceInput input)
    {
        if (input.Amount <= 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền tạm ứng phải lớn hơn 0.");
        if (string.IsNullOrWhiteSpace(input.Purpose)) throw new DomainException(ErrorCodes.ValidationFailed, "Phải ghi lý do tạm ứng.");
        if (input.DueDate < input.RequestDate) throw new DomainException(ErrorCodes.ValidationFailed, "Hạn quyết toán không được trước ngày đề nghị.");
        if (input.Department is { Length: > 200 }) throw new DomainException(ErrorCodes.ValidationFailed, "Tên bộ phận tối đa 200 ký tự.");
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static void CheckVersion(AdvanceRequest a, long? expected)
    {
        if (expected is { } rv && a.RowVersion != rv)
            throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Đề nghị {a.Number} đã được thay đổi (phiên bản {a.RowVersion}, bạn đang xem phiên bản {rv}). Vui lòng tải lại.");
    }

    private async Task<BusinessPartner> EmployeeAsync(SessionContext ctx, Guid id)
    {
        var emp = await db.BusinessPartners.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == ctx.CompanyId)
                  ?? throw new DomainException(ErrorCodes.PartnerWrongCompany, "Người nhận tạm ứng không tồn tại.");
        if ((emp.Roles & PartnerRoles.Employee) == 0) throw new DomainException(ErrorCodes.ValidationFailed, $"{emp.Code} không phải nhân viên (đối tượng cần có vai trò Nhân viên).");
        return emp;
    }

    private async Task<(AdvanceRequest A, AdvanceRow Row)> ReadyToPayAsync(SessionContext ctx, Guid id, DateOnly date, long? expectedRowVersion)
    {
        var a = await LoadAsync(ctx, id);
        CheckVersion(a, expectedRowVersion);
        // Sổ theo dõi tại một ngày chỉ gồm đề nghị lập đến hết ngày đó: chi trước ngày đề nghị sẽ làm sổ lệch sổ cái ở khoảng giữa.
        if (date < a.RequestDate) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày chi {date.Vn()} trước ngày đề nghị tạm ứng {a.RequestDate.Vn()}: sửa lại ngày chi.");
        var row = (await RowsAsync(ctx, [a], Ever)).Single();
        if (row.PaymentPending) throw new DomainException(ErrorCodes.InvalidStateTransition, row.PaymentVoucherNumber is not null
            ? $"Đã có chứng từ chi {row.PaymentVoucherNumber} chờ ghi sổ." : $"Đã có lệnh thanh toán {row.PaymentOrderNumber} đang xử lý.");
        if (row.Status != AdvanceStatus.Approved || row.Paid != 0) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đề nghị {a.Number} chưa được duyệt hoặc đã chi.");
        if (a.PaymentOrderId is { } po && await db.PaymentOrders.AnyAsync(o => o.Id == po && o.Status != PaymentOrderStatus.Cancelled && o.Status != PaymentOrderStatus.Posted && o.Status != PaymentOrderStatus.Reconciled))
            throw new DomainException(ErrorCodes.InvalidStateTransition, "Đề nghị đang có lệnh thanh toán chưa hoàn tất; hủy lệnh trước khi chi cách khác.");
        return (a, row);
    }

    private async Task RequireRuleAsync(SessionContext ctx, string type, string businessEvent, DateOnly date)
    {
        var found = await db.PostingRules.AsNoTracking().AnyAsync(r => r.CompanyId == ctx.CompanyId && r.DocumentType == type && r.BusinessEvent == businessEvent
                                                                       && r.Status == Domain.Rules.RuleStatus.Active && r.EffectiveFrom <= date && (r.EffectiveTo == null || r.EffectiveTo >= date));
        if (!found) throw new DomainException(ErrorCodes.RuleMissing,
            $"Công ty chưa khai định khoản cho nghiệp vụ \"{(businessEvent == PaymentEvent ? "Báo nợ, chi tạm ứng" : businessEvent == ExtraEvent ? "Báo nợ, chi bổ sung phần chi vượt tạm ứng" : "Báo có, nhân viên nộp lại tạm ứng")}\" ở ngày {date.Vn()}. Vào Thiết lập, tab Hạch toán tự động, mục Phiếu thu, phiếu chi để khai.");
    }

    /// <summary>Kiểm tra từng dòng bảng kê; trả TK thuế GTGT (mặc định theo vai trò VAT_INPUT) và đối tượng ghi trên dòng thuế.</summary>
    private async Task<List<(Guid? VatAccountId, Guid? VatPartner)>> PrepareLinesAsync(SessionContext ctx, IReadOnlyList<AdvanceLineInput> lines)
    {
        var result = new List<(Guid?, Guid?)>();
        Guid? vatDefault = null;
        foreach (var l in lines)
        {
            var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == l.ExpenseAccountId && x.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản trên bảng kê không tồn tại.");
            BusinessPartner? partner = null;
            if (l.PartnerId is { } pid)
                partner = await db.BusinessPartners.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid && p.CompanyId == ctx.CompanyId)
                          ?? throw new DomainException(ErrorCodes.PartnerWrongCompany, "Nhà cung cấp, người bán trên bảng kê không tồn tại.");
            if (l.Kind == AdvanceLineKind.SupplierPayment)
            {
                if (!acc.IsPostable || !acc.RequiresPartner || acc.OpenItemNature != OpenItemNature.Payable)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"TK {acc.Code} không phải TK phải trả theo dõi theo đối tượng: không dùng để trả hộ nhà cung cấp.");
                if (partner is null) throw new DomainException(ErrorCodes.ValidationFailed, "Trả hộ nhà cung cấp phải chọn nhà cung cấp.");
                if (l.VatAmount != 0 || l.VatRate is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Trả hộ nhà cung cấp không kê thuế GTGT: thuế đã ghi trên hóa đơn mua hàng.");
                result.Add((null, null));
                continue;
            }
            if (l.Kind != AdvanceLineKind.Expense) throw new DomainException(ErrorCodes.ValidationFailed, "Loại dòng bảng kê không hợp lệ.");
            if (!acc.IsPostable || acc.RequiresPartner || acc.OpenItemNature != OpenItemNature.None || acc.CashKind != CashKind.None)
                throw new DomainException(ErrorCodes.ValidationFailed, $"TK {acc.Code} không dùng làm TK chi phí quyết toán (tổng hợp, theo đối tượng, công nợ hoặc tiền).");
            if (l.SettleJournalLineId is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ dòng trả hộ nhà cung cấp mới chọn khoản công nợ cần tất toán.");
            var invoice = l.VatAmount > 0 || l.VatRate is not null || !string.IsNullOrWhiteSpace(l.InvoiceSeries);
            if (!invoice) { result.Add((null, null)); continue; }
            if (string.IsNullOrWhiteSpace(l.InvoiceSeries) || string.IsNullOrWhiteSpace(l.DocumentNo) || l.DocumentDate is null)
                throw new DomainException(ErrorCodes.ValidationFailed, "Hóa đơn GTGT trên bảng kê phải có ký hiệu, số và ngày hóa đơn.");
            if (string.IsNullOrWhiteSpace(partner?.TaxCode) && string.IsNullOrWhiteSpace(l.SellerTaxCode))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Hóa đơn {l.InvoiceSeries}/{l.DocumentNo}: ghi mã số thuế người bán (hoặc chọn người bán có mã số thuế trong danh mục).");
            if (l.VatAmount > 0 && l.VatRate is null) throw new DomainException(ErrorCodes.ValidationFailed, $"Hóa đơn {l.InvoiceSeries}/{l.DocumentNo}: chọn thuế suất GTGT.");
            if (l.VatRate is < 0 or > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Thuế suất GTGT từ 0 đến 100%.");
            vatDefault ??= await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == VatInputRole).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
            var vatId = l.VatAccountId ?? vatDefault
                        ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {VatInputRole} (thuế GTGT được khấu trừ): chọn TK thuế trên dòng hoặc gán vai trò ở Thiết lập.");
            var vat = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == vatId && x.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.AccountNotFound, "TK thuế GTGT đầu vào không tồn tại.");
            if (!vat.IsPostable || vat.CashKind != CashKind.None || vat.OpenItemNature != OpenItemNature.None)
                throw new DomainException(ErrorCodes.ValidationFailed, $"TK {vat.Code} không dùng làm TK thuế GTGT đầu vào.");
            if (vat.RequiresPartner && partner is null) throw new DomainException(ErrorCodes.ValidationFailed, $"TK thuế {vat.Code} theo dõi theo đối tượng: chọn người bán trong danh mục.");
            result.Add((vat.Id, vat.RequiresPartner ? partner!.Id : null));
        }
        return result;
    }

    /// <summary>
    /// ERP 25: dòng trả hộ nhà cung cấp chọn khoản phải trả cần tất toán thì máy chủ kiểm lại lúc lưu, không tin danh sách giao diện đã tải: khoản phải là dòng Có đã ghi sổ
    /// của đúng TK phải trả và đúng nhà cung cấp trên dòng, ghi sổ không sau ngày quyết toán, và còn mở đủ số trả (cộng các dòng cùng chọn một khoản).
    /// </summary>
    private async Task CheckSupplierTargetsAsync(SessionContext ctx, DateOnly date, IReadOnlyList<AdvanceLineInput> lines)
    {
        var asked = new Dictionary<Guid, decimal>();
        foreach (var (l, i) in lines.Select((l, i) => (l, i + 1)))
        {
            if (l.Kind != AdvanceLineKind.SupplierPayment || l.SettleJournalLineId is not { } id) continue;
            var target = await db.JournalLines.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id && j.CompanyId == ctx.CompanyId)
                         ?? throw new DomainException(ErrorCodes.SettlementMismatch, $"Dòng {i}: khoản phải trả đã chọn không tồn tại hoặc chưa ghi sổ; chọn lại khoản phải trả.");
            if (target.AccountId != l.ExpenseAccountId || target.PartnerId != l.PartnerId || target.Side != Side.Credit)
                throw new DomainException(ErrorCodes.SettlementMismatch, $"Dòng {i}: khoản phải trả đã chọn không thuộc TK và nhà cung cấp của dòng; chọn lại khoản phải trả.");
            if (target.PostingDate > date)
                throw new DomainException(ErrorCodes.SettlementMismatch, $"Dòng {i}: khoản phải trả đã chọn ghi sổ ngày {target.PostingDate.Vn()}, sau ngày quyết toán {date.Vn()}; chọn khoản đã có tại ngày quyết toán.");
            if (target.ForeignCurrency is not null) continue;      // khoản ngoại tệ: bộ kiểm chứng từ báo lỗi riêng
            asked[id] = asked.GetValueOrDefault(id) + l.Amount;
            var (_, open) = await settlement.OpenBothAsync(target);
            if (asked[id] > open)
                throw new DomainException(ErrorCodes.SettlementExceedsOpen, $"Dòng {i}: khoản phải trả đã chọn chỉ còn mở {open.Vn()}, không đủ trả {asked[id].Vn()}; tải lại danh sách khoản phải trả và chọn lại.");
        }
    }

    private async Task<(Guid Account, Guid? Partner)> PayrollAccountAsync(SessionContext ctx, Guid employeeId)
    {
        var map = await db.AccountRoleMappings.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.RoleCode == PayrollRole)
                  ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {PayrollRole} (phải trả người lao động) để trừ lương.");
        var acc = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == map.AccountId);
        return (acc.Id, acc.RequiresPartner ? employeeId : null);
    }

    /// <summary>
    /// Trừ lương phải chọn khoản lương phải trả để trừ: dòng Có TK phải trả người lao động của chính nhân viên, đã ghi sổ, còn mở đủ số trừ. Không cho để khoản trừ chưa ghép
    /// (kế toán dễ quên trừ khi trả lương; chị chốt 30/12/2026).
    /// </summary>
    private async Task CheckPayrollLineAsync(SessionContext ctx, Guid employeeId, Guid? lineId, decimal amount, DateOnly date)
    {
        if (lineId is not { } id)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Trừ lương {amount.Vn()}: chọn khoản lương phải trả của nhân viên để trừ. Chưa có khoản lương nào còn mở thì ghi sổ bảng lương trước, hoặc chọn cách xử lý khác (nộp lại tiền, giữ lại trên TK tạm ứng).");
        var (payAcc, payPartner) = await PayrollAccountAsync(ctx, employeeId);
        if (payPartner is null)
            throw new DomainException(ErrorCodes.ValidationFailed, "TK phải trả người lao động (vai trò PAYROLL_PAYABLE) phải theo dõi theo đối tượng thì mới trừ tạm ứng vào đúng khoản lương của nhân viên.");
        var line = await db.JournalLines.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id && l.CompanyId == ctx.CompanyId);
        if (line is null || line.AccountId != payAcc || line.PartnerId != payPartner || line.Side != Side.Credit)
            throw new DomainException(ErrorCodes.ValidationFailed, "Khoản lương đã chọn không phải khoản lương phải trả (Có TK phải trả người lao động) của nhân viên này: chọn lại khoản lương.");
        // ERP 25: giao diện có thể còn giữ khoản lương tải theo ngày khác; khoản ghi sổ sau ngày quyết toán chưa tồn tại tại ngày đó.
        if (line.PostingDate > date)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Khoản lương đã chọn ghi sổ ngày {line.PostingDate.Vn()}, sau ngày quyết toán {date.Vn()}: chọn khoản lương đã có tại ngày quyết toán.");
        var (_, open) = await settlement.OpenBothAsync(line);
        if (open < amount)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Khoản lương đã chọn chỉ còn {open.Vn()} chưa trả, không đủ trừ {amount.Vn()}: chọn khoản lương khác hoặc chọn cách xử lý khác.");
    }

    /// <summary>TK phải trả nhân viên phần chi vượt (vai trò ADVANCE_EXCESS_PAYABLE): theo dõi theo đối tượng, công nợ phải trả, khác TK tạm ứng.</summary>
    private async Task<Domain.Catalog.Account> ExcessAccountAsync(SessionContext ctx, Guid advanceAccountId)
    {
        var map = await db.AccountRoleMappings.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.RoleCode == ExcessRole)
                  ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chi vượt số tạm ứng: chưa ánh xạ vai trò tài khoản {ExcessRole} (phải trả nhân viên phần chi vượt tạm ứng, thường là 3388). Chọn tài khoản ở Thiết lập, tab Vai trò tài khoản, rồi bấm \"Khai định khoản\" ở tab Hạch toán tự động.");
        var acc = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == map.AccountId);
        if (acc.Id == advanceAccountId || !acc.IsPostable || !acc.RequiresPartner || acc.OpenItemNature != OpenItemNature.Payable)
            throw new DomainException(ErrorCodes.ValidationFailed, $"TK {acc.Code} (vai trò {ExcessRole}) phải là tài khoản chi tiết khác TK tạm ứng, theo dõi theo đối tượng và công nợ phải trả, để bù trừ khi chi bổ sung.");
        if (await db.AccountRoleMappings.AsNoTracking().AnyAsync(m => m.CompanyId == ctx.CompanyId && m.RoleCode == PayrollRole && m.AccountId == acc.Id))
            throw new DomainException(ErrorCodes.ValidationFailed, $"TK {acc.Code} đang gán cả vai trò {ExcessRole} và {PayrollRole} (phải trả người lao động): phần chi vượt tạm ứng sẽ lẫn với lương phải trả. Chọn tài khoản riêng (thường 3388).");
        return acc;
    }

    /// <summary>Dòng Nợ chi bổ sung (đã ghi sổ, chưa đảo) trên TK phải trả phần chi vượt còn mở: đã chi cho nhân viên mà không còn khoản chi vượt nào để bù (đợt quyết toán đã đảo).</summary>
    private async Task<List<(Guid LineId, decimal Open)>> OpenPrepaidExtraLinesAsync(SessionContext ctx, AdvanceRequest a, Guid accountId)
    {
        var rounds = await db.AdvanceSettlements.AsNoTracking().Where(r => r.AdvanceId == a.Id).ToListAsync();
        var vouchers = (await AdvanceBook.VouchersAsync(db, ctx.CompanyId, [a], rounds)).Where(v => v.Role == AdvanceVoucherRole.Extra && v.Reverses is null && v.Status == VoucherStatus.Posted).Select(v => v.Id).ToList();
        return await OpenLinesAsync(ctx, a, accountId, vouchers, Side.Debit);
    }

    /// <summary>Các dòng Nợ chi tạm ứng (chứng từ chi, báo Nợ của lệnh thanh toán) đã ghi sổ còn mở, cũ nhất trước.</summary>
    private async Task<List<(Guid LineId, decimal Open)>> OpenPaymentLinesAsync(SessionContext ctx, AdvanceRequest a, Guid accountId)
    {
        var rounds = await db.AdvanceSettlements.AsNoTracking().Where(r => r.AdvanceId == a.Id).ToListAsync();
        var vouchers = (await AdvanceBook.VouchersAsync(db, ctx.CompanyId, [a], rounds)).Where(v => v.Role == AdvanceVoucherRole.Payment && v.Reverses is null && v.Status == VoucherStatus.Posted).Select(v => v.Id).ToList();
        return await OpenLinesAsync(ctx, a, accountId, vouchers, Side.Debit);
    }

    /// <summary>Các dòng Có phần chi vượt (đã ghi sổ) còn mở của khoản trên tài khoản <paramref name="accountId"/> (TK phải trả phần chi vượt, hoặc TK tạm ứng với dữ liệu cũ).</summary>
    private async Task<List<(Guid LineId, decimal Open)>> OpenExtraLinesAsync(SessionContext ctx, AdvanceRequest a, Guid accountId)
    {
        var rounds = await db.AdvanceSettlements.AsNoTracking().Where(r => r.AdvanceId == a.Id).ToListAsync();
        var vouchers = (await AdvanceBook.VouchersAsync(db, ctx.CompanyId, [a], rounds)).Where(v => v.Role == AdvanceVoucherRole.Settlement && v.Reverses is null && v.Status == VoucherStatus.Posted).Select(v => v.Id).ToList();
        return await OpenLinesAsync(ctx, a, accountId, vouchers, Side.Credit);
    }

    private async Task<List<(Guid LineId, decimal Open)>> OpenLinesAsync(SessionContext ctx, AdvanceRequest a, Guid accountId, List<Guid> vouchers, Side side)
    {
        if (vouchers.Count == 0) return [];
        var lines = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                           where l.CompanyId == ctx.CompanyId && vouchers.Contains(e.VoucherId) && l.AccountId == accountId && l.PartnerId == a.EmployeeId && l.Side == side
                           orderby l.PostingDate, l.LineNo select l).ToListAsync();
        var result = new List<(Guid, decimal)>();
        foreach (var l in lines)
        {
            var (_, open) = await settlement.OpenBothAsync(l);
            if (open > 0) result.Add((l.Id, open));
        }
        return result;
    }

    private async Task<AdvanceRequest> LoadAsync(SessionContext ctx, Guid id)
        => await db.AdvanceRequests.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Đề nghị tạm ứng không tồn tại.");

    private async Task<Domain.Catalog.Account> AdvanceAccountAsync(SessionContext ctx)
    {
        var map = await db.AccountRoleMappings.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.RoleCode == Role)
                  ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {Role} (TK tạm ứng nhân viên).");
        var acc = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == map.AccountId);
        if (!acc.RequiresPartner || acc.OpenItemNature == OpenItemNature.None)
            throw new DomainException(ErrorCodes.ValidationFailed, $"TK {acc.Code} (vai trò {Role}) phải theo dõi theo đối tượng và theo từng khoản (công nợ phải thu) để bù trừ khi quyết toán.");
        return acc;
    }

    private async Task<Domain.Catalog.Account> CashAccountAsync(SessionContext ctx, Guid id)
    {
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id && a.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản tiền không tồn tại.");
        if (acc.CashKind is not (CashKind.Cash or CashKind.Bank)) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {acc.Code} không phải quỹ tiền mặt hay tài khoản tiền gửi ngân hàng.");
        return acc;
    }

    /// <summary>
    /// Dòng Nợ đã ghi sổ của chứng từ chi tạm ứng (phiếu chi, báo nợ, UNC, cả cách làm cũ) theo số khoản: bảng lương bù trừ vào dòng này khi trừ tạm ứng vào lương.
    /// Null khi khoản không có, chưa chi, đã đảo hoặc của người khác.
    /// </summary>
    internal static async Task<Guid?> PaymentLineAsync(HakDbContext db, Guid companyId, string number, Guid employeeId)
    {
        var a = await db.AdvanceRequests.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.Number == number && x.EmployeeId == employeeId);
        if (a is null) return null;
        var rounds = await db.AdvanceSettlements.AsNoTracking().Where(r => r.AdvanceId == a.Id).ToListAsync();
        var vouchers = await AdvanceBook.VouchersAsync(db, companyId, [a], rounds);
        var reversed = vouchers.Where(v => v.Reverses != null && v.Status == VoucherStatus.Posted).Select(v => v.Reverses!.Value).ToHashSet();
        var pay = vouchers.Where(v => v.Role == AdvanceVoucherRole.Payment && v.Reverses is null && v.Status == VoucherStatus.Posted && !reversed.Contains(v.Id)).Select(v => v.Id).ToList();
        if (pay.Count == 0) return null;
        var account = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == Role).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        return await (from e in db.JournalEntries join l in db.JournalLines on e.Id equals l.JournalEntryId
                      where pay.Contains(e.VoucherId) && l.Side == Side.Debit && l.PartnerId == employeeId && (account == null || l.AccountId == account)
                      orderby l.PostingDate, l.LineNo select (Guid?)l.Id).FirstOrDefaultAsync();
    }

    private Task<string> NextNumberAsync(Guid companyId, DateOnly date) => Numbering.NextAsync(db, companyId, date, "TU");
}
