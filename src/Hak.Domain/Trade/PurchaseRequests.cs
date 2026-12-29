using Hak.Domain.Common;

namespace Hak.Domain.Trade;

/// <summary>Trạng thái lưu của đề nghị mua hàng. "Đặt một phần", "đặt đủ" không lưu: tính từ các dòng đơn mua gắn vào đề nghị.</summary>
public enum PurchaseRequestStatus { Draft = 1, Submitted = 2, Approved = 3, Closed = 4, Cancelled = 9 }

/// <summary>
/// Đề nghị mua vật tư, hàng hóa (tệp phân tích ERP, mục V.2.2 "nhận biết nhu cầu": yêu cầu mua hàng + chi tiết). Không ghi Nhật ký, không giữ hàng, không kiểm ngân sách.
/// Đã duyệt thì lập đơn mua (một dòng đề nghị chia được cho nhiều đơn, nhiều nhà cung cấp; tổng đặt không vượt số được duyệt), rồi đi tiếp chu trình cung ứng → thanh toán.
/// Từ chối thì trả về Nháp kèm lý do để người lập sửa và gửi lại.
/// </summary>
public sealed class PurchaseRequest
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>DNMH{năm}-{số}.</summary>
    public string Number { get; set; } = "";
    public DateOnly RequestDate { get; set; }
    /// <summary>Bộ phận đề nghị (ghi chữ); công ty đã khai trung tâm chi phí thì chọn ở <see cref="CostCenterId"/>.</summary>
    public string? Department { get; set; }
    public Guid? CostCenterId { get; set; }
    public DateOnly NeededDate { get; set; }
    public string Reason { get; set; } = "";
    public PurchaseRequestStatus Status { get; set; } = PurchaseRequestStatus.Draft;
    /// <summary>Lý do lần từ chối gần nhất (đề nghị đã về Nháp); xóa khi gửi duyệt lại thành công.</summary>
    public string? RejectNote { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? ApprovalNote { get; set; }
    /// <summary>Lý do hủy hoặc đóng phần chưa đặt.</summary>
    public string? CloseReason { get; set; }
    public DateTime? ClosedAt { get; set; }
    public Guid? ClosedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; }
    public List<PurchaseRequestLine> Lines { get; set; } = [];

    public void Submit(Guid userId, DateTime at)
    {
        if (Status != PurchaseRequestStatus.Draft) throw Invalid("gửi duyệt");
        Status = PurchaseRequestStatus.Submitted; SubmittedBy = userId; SubmittedAt = at;
    }

    /// <summary>Người lập (hoặc người cùng quyền lập) rút đề nghị đang chờ duyệt về Nháp để sửa.</summary>
    public void Recall()
    {
        if (Status != PurchaseRequestStatus.Submitted) throw Invalid("thu hồi");
        Status = PurchaseRequestStatus.Draft; SubmittedBy = null; SubmittedAt = null;
    }

    public void Decide(bool approve, Guid userId, DateTime at, string? note, bool requireDistinct)
    {
        if (Status != PurchaseRequestStatus.Submitted) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đề nghị {Number} không còn chờ duyệt.");
        if (requireDistinct && userId == CreatedBy) throw new DomainException(ErrorCodes.SodViolation, "Người duyệt đề nghị mua hàng không được trùng người lập.");
        if (!approve && string.IsNullOrWhiteSpace(note)) throw new DomainException(ErrorCodes.ReasonRequired, "Từ chối đề nghị phải có lý do.");
        if (approve)
        {
            Status = PurchaseRequestStatus.Approved; ApprovedBy = userId; ApprovedAt = at; ApprovalNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(); RejectNote = null;
        }
        else
        {
            Status = PurchaseRequestStatus.Draft; RejectNote = note!.Trim(); SubmittedBy = null; SubmittedAt = null;
        }
    }

    public void Cancel(string reason, Guid userId, DateTime at)
    {
        if (Status is PurchaseRequestStatus.Closed or PurchaseRequestStatus.Cancelled) throw Invalid("hủy");
        Require(reason);
        Status = PurchaseRequestStatus.Cancelled; CloseReason = reason.Trim(); ClosedBy = userId; ClosedAt = at;
    }

    /// <summary>Đóng đề nghị đã duyệt: phần chưa đặt không đặt nữa. Đơn mua đã lập giữ nguyên.</summary>
    public void Close(string reason, Guid userId, DateTime at)
    {
        if (Status != PurchaseRequestStatus.Approved) throw Invalid("đóng");
        Require(reason);
        Status = PurchaseRequestStatus.Closed; CloseReason = reason.Trim(); ClosedBy = userId; ClosedAt = at;
    }

    private static void Require(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do.");
    }

    private DomainException Invalid(string action) => new(ErrorCodes.InvalidStateTransition, $"Không thể {action} đề nghị {Number} đang ở trạng thái {Status}.");
}

public sealed class PurchaseRequestLine
{
    public Guid Id { get; set; }
    public Guid RequestId { get; set; }
    public Guid CompanyId { get; set; }
    public int LineNo { get; set; }
    public Guid ItemId { get; set; }
    /// <summary>Số lượng đề nghị theo đơn vị chính của vật tư; là mức trần cho tổng số đặt của mọi đơn mua gắn vào dòng.</summary>
    public decimal Quantity { get; set; }
    /// <summary>Đơn giá dự kiến (VND, chưa thuế), chỉ để tham khảo và gợi ý khi lập đơn.</summary>
    public decimal? EstimatedPrice { get; set; }
    public Guid? SuggestedPartnerId { get; set; }
    public string? Note { get; set; }
}
