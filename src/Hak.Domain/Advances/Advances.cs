namespace Hak.Domain.Advances;

public enum AdvanceStatus
{
    /// <summary>Đề nghị tạm ứng đã lập, chờ duyệt.</summary>
    Requested = 1,
    /// <summary>Đã duyệt (người duyệt khác người đề nghị), chờ lập chứng từ chi.</summary>
    Approved = 2,
    /// <summary>Chứng từ chi đã ghi sổ: người nhận đang giữ tiền tạm ứng.</summary>
    Paid = 3,
    /// <summary>Chứng từ quyết toán (hoàn ứng) đã ghi sổ.</summary>
    Settled = 4,
    Rejected = 5,
    Cancelled = 6,
    /// <summary>Đã quyết toán một phần (hoặc chi vượt còn chờ chi bổ sung): còn số dư trên TK tạm ứng của nhân viên.</summary>
    PartiallySettled = 7,
}

/// <summary>Loại dòng bảng kê hoàn ứng: khoản chi phí (có thể kèm hóa đơn GTGT đầu vào) hoặc trả hộ công nợ nhà cung cấp bằng tiền tạm ứng.</summary>
public enum AdvanceLineKind { Expense = 1, SupplierPayment = 2 }

/// <summary>Cách xử lý phần chênh lệch ở đợt quyết toán.</summary>
public static class AdvanceHandling
{
    /// <summary>Không có chênh lệch, hoặc đợt quyết toán một phần (phần còn lại tiếp tục theo dõi trên TK tạm ứng).</summary>
    public const string None = "NONE";
    /// <summary>Chi ít hơn: thu lại tiền ngay bằng phiếu thu 01-TT hoặc báo Có.</summary>
    public const string RefundNow = "REFUND_NOW";
    /// <summary>Chi ít hơn: giữ trên số dư TK tạm ứng của nhân viên, thu sau hoặc chuyển sang đợt sau.</summary>
    public const string Keep = "KEEP";
    /// <summary>Chi ít hơn: khấu trừ vào lương phải trả (Nợ TK phải trả người lao động / Có TK tạm ứng).</summary>
    public const string Payroll = "PAYROLL";
    /// <summary>Chi vượt: chi bổ sung ngay bằng phiếu chi 02-TT, báo Nợ hoặc lệnh thanh toán.</summary>
    public const string ExtraNow = "EXTRA_NOW";
    /// <summary>Chi vượt: ghi Có TK tạm ứng phần vượt, chi trả sau.</summary>
    public const string ExtraLater = "EXTRA_LATER";
    public static readonly IReadOnlySet<string> All = new HashSet<string> { None, RefundNow, Keep, Payroll, ExtraNow, ExtraLater };
}

/// <summary>
/// Đề nghị tạm ứng của nhân viên. Không tự ghi Nhật ký: chứng từ chi và chứng từ quyết toán là chứng từ nháp đi qua luồng duyệt – ghi sổ thông thường;
/// trạng thái Đã chi / Đã quyết toán lấy theo trạng thái của hai chứng từ đó.
/// </summary>
public sealed class AdvanceRequest
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public Guid EmployeeId { get; set; }
    public string Purpose { get; set; } = "";
    public decimal Amount { get; set; }
    public DateOnly RequestDate { get; set; }
    /// <summary>Hạn quyết toán: quá hạn mà chưa quyết toán thì báo trên báo cáo tuổi nợ tạm ứng.</summary>
    public DateOnly DueDate { get; set; }
    public AdvanceStatus Status { get; set; } = AdvanceStatus.Requested;
    public string? DecisionNote { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public Guid? PaymentVoucherId { get; set; }
    /// <summary>Chứng từ quyết toán của cách làm cũ (một lần, trước đợt nâng cấp 27/12/2026). Đợt quyết toán mới ghi ở <see cref="AdvanceSettlement"/>.</summary>
    public Guid? SettlementVoucherId { get; set; }
    /// <summary>Tổng chi thực tế khi quyết toán theo cách làm cũ.</summary>
    public decimal? SpentAmount { get; set; }
    /// <summary>Bộ phận của người nhận (in trên 03-TT, 04-TT, phiếu chi).</summary>
    public string? Department { get; set; }
    /// <summary>Lệnh thanh toán (UNC) chi tạm ứng qua ngân hàng; chứng từ báo Nợ sinh ra khi ngân hàng đã chi.</summary>
    public Guid? PaymentOrderId { get; set; }
    /// <summary>Lý do người duyệt cho ứng tiếp khi nhân viên còn khoản quá hạn quyết toán.</summary>
    public string? OverdueOverride { get; set; }
    public long RowVersion { get; set; } = 1;
    public ICollection<AdvanceSettlementLine> Lines { get; set; } = [];
}

/// <summary>
/// Một đợt thanh toán hoặc hoàn ứng của khoản tạm ứng. Một khoản có thể quyết toán nhiều đợt cho tới khi số dư TK tạm ứng của khoản đó bằng 0.
/// Đợt không tự ghi sổ: chứng từ quyết toán (chi phí, thuế, trả hộ nhà cung cấp, trừ lương / Có TK tạm ứng) và chứng từ tiền (phiếu thu, phiếu chi, báo Có, báo Nợ, lệnh thanh toán)
/// là chứng từ nháp đi qua luồng duyệt và ghi sổ; đợt còn hiệu lực khi các chứng từ đó còn hiệu lực.
/// </summary>
public sealed class AdvanceSettlement
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AdvanceId { get; set; }
    public int RoundNo { get; set; }
    public DateOnly SettlementDate { get; set; }
    /// <summary>Tổng tiền thanh toán trên bảng kê của đợt (tiền trước thuế + thuế GTGT + trả hộ nhà cung cấp).</summary>
    public decimal Spent { get; set; }
    /// <summary>Tiền nhân viên nộp lại ở đợt này.</summary>
    public decimal Refund { get; set; }
    /// <summary>Phần khấu trừ lương.</summary>
    public decimal Payroll { get; set; }
    /// <summary>Phần chi vượt số đã tạm ứng (công ty còn phải trả nhân viên).</summary>
    public decimal Extra { get; set; }
    public string Handling { get; set; } = AdvanceHandling.None;
    public bool IsFinal { get; set; }
    /// <summary>Chứng từ quyết toán (loại GJ). Trống khi đợt chỉ nộp lại tiền.</summary>
    public Guid? VoucherId { get; set; }
    /// <summary>Phiếu thu, báo Có (nộp lại) hoặc phiếu chi, báo Nợ (chi bổ sung) của đợt.</summary>
    public Guid? CashVoucherId { get; set; }
    /// <summary>Lệnh thanh toán chi bổ sung qua ngân hàng.</summary>
    public Guid? PaymentOrderId { get; set; }
    public Guid? CashAccountId { get; set; }
    public string? Note { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class AdvanceSettlementLine
{
    public Guid Id { get; set; }
    public Guid AdvanceId { get; set; }
    /// <summary>Đợt quyết toán chứa dòng này (dòng của cách làm cũ được gán đợt 1 khi nâng cấp).</summary>
    public Guid? SettlementId { get; set; }
    /// <summary>Thứ tự dòng trong khoản tạm ứng, nối tiếp qua các đợt.</summary>
    public int LineNo { get; set; }
    public AdvanceLineKind Kind { get; set; } = AdvanceLineKind.Expense;
    /// <summary>TK chi phí (khoản chi) hoặc TK phải trả người bán (trả hộ nhà cung cấp).</summary>
    public Guid ExpenseAccountId { get; set; }
    /// <summary>Tiền trước thuế (khoản chi) hoặc số tiền trả nhà cung cấp.</summary>
    public decimal Amount { get; set; }
    /// <summary>Nhà cung cấp, người bán (trả hộ công nợ, hoặc người bán ghi trên hóa đơn GTGT).</summary>
    public Guid? PartnerId { get; set; }
    /// <summary>Dòng công nợ phải trả được tất toán (trả hộ nhà cung cấp).</summary>
    public Guid? SettleJournalLineId { get; set; }
    /// <summary>Tên, mã số thuế người bán khi người bán chưa có trong danh mục.</summary>
    public string? SellerName { get; set; }
    public string? SellerTaxCode { get; set; }
    /// <summary>Ký hiệu hóa đơn GTGT mua vào.</summary>
    public string? InvoiceSeries { get; set; }
    /// <summary>Thuế suất GTGT (%); trống là không có hóa đơn GTGT hoặc không chịu thuế.</summary>
    public decimal? VatRate { get; set; }
    public decimal VatAmount { get; set; }
    public Guid? VatAccountId { get; set; }
    public string? Description { get; set; }
    /// <summary>Số và ngày chứng từ gốc (hóa đơn, biên lai) kèm theo bảng kê quyết toán.</summary>
    public string? DocumentNo { get; set; }
    public DateOnly? DocumentDate { get; set; }
}

public enum CashCountStatus { Draft = 1, Confirmed = 2, Cancelled = 3 }

/// <summary>
/// Biên bản kiểm kê quỹ tiền mặt (mẫu 08a-TT/BB): đếm theo mệnh giá, đối chiếu số dư sổ quỹ tại ngày kiểm kê. Số dư sổ chốt lúc xác nhận.
/// Chênh lệch xử lý bằng chứng từ nháp riêng (thiếu: tài khoản chờ xử lý tài sản thiếu; thừa: tài khoản chờ xử lý tài sản thừa).
/// </summary>
public sealed class CashCount
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public Guid CashAccountId { get; set; }
    public DateOnly CountDate { get; set; }
    public CashCountStatus Status { get; set; } = CashCountStatus.Draft;
    /// <summary>Loại tiền đếm; trống là đồng tiền hạch toán. Số đếm, số sổ và chênh lệch đều theo loại tiền này.</summary>
    public string? Currency { get; set; }
    public decimal CountedTotal { get; set; }
    public decimal? BookBalance { get; set; }
    /// <summary>Giá trị ghi sổ theo đồng tiền hạch toán của số dư ngoại tệ, chốt cùng lúc để in biên bản.</summary>
    public decimal? BookValue { get; set; }
    public decimal? Difference { get; set; }
    public string? Note { get; set; }
    public string? Participants { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? ConfirmedBy { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public Guid? AdjustmentVoucherId { get; set; }
    public string? CancelReason { get; set; }
    public ICollection<CashCountLine> Lines { get; set; } = [];
}

public sealed class CashCountLine
{
    public Guid Id { get; set; }
    public Guid CashCountId { get; set; }
    public decimal Denomination { get; set; }
    public int Quantity { get; set; }
}
