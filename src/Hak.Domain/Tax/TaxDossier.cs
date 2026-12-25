namespace Hak.Domain.Tax;

public enum TaxDossierKind { Original = 1, Supplementary = 2 }

/// <summary>Lập → soát → duyệt → đã nộp (ngoài phần mềm) → cơ quan thuế đã nhận → chấp nhận hoặc không chấp nhận.</summary>
public enum TaxDossierStatus { Draft = 1, Reviewed = 2, Approved = 3, Submitted = 4, Received = 5, Accepted = 6, Rejected = 7, Cancelled = 8 }

/// <summary>
/// Hồ sơ khai thuế dự thảo. Phần mềm không ký, không gửi, không nộp thay: từ <see cref="TaxDossierStatus.Submitted"/> trở đi chỉ ghi lại kết quả người dùng đã làm bên ngoài.
/// Từ lúc đã nộp, số liệu và thông tin nhận diện không đổi (interceptor + trigger); khai bổ sung là hồ sơ mới nối về hồ sơ trước qua <see cref="PreviousId"/>.
/// </summary>
public sealed class TaxDossier
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string TaxType { get; set; } = "";
    /// <summary>Khóa mẫu trong danh mục, ví dụ 01/GTGT@TT89.</summary>
    public string FormKey { get; set; } = "";
    public string FormCode { get; set; } = "";
    /// <summary>Băm định nghĩa mẫu lúc lập: định nghĩa đổi thì phải tính lại.</summary>
    public string FormHash { get; set; } = "";
    public string? FormReason { get; set; }
    public string PeriodKind { get; set; } = "";
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    /// <summary>Phạm vi đơn vị kê khai: rỗng = toàn công ty, hoặc mã đơn vị phụ thuộc kê khai riêng.</summary>
    public string UnitScope { get; set; } = "";
    public TaxDossierKind Kind { get; set; } = TaxDossierKind.Original;
    /// <summary>0 = tờ khai lần đầu, 1, 2… = bổ sung lần mấy.</summary>
    public int SupplementNo { get; set; }
    /// <summary>Lập lại sau khi cơ quan thuế không chấp nhận hoặc sau khi hủy bản nháp.</summary>
    public int Attempt { get; set; } = 1;
    public Guid? PreviousId { get; set; }
    public string? SupplementReason { get; set; }
    public TaxDossierStatus Status { get; set; } = TaxDossierStatus.Draft;
    /// <summary>Vân tay của mẫu, số nguồn và số đang ghi; soát và duyệt phải đúng bản đang xem.</summary>
    public string DataHash { get; set; } = "";
    /// <summary>Vân tay riêng của số lấy từ sổ: sổ đổi sau khi lập thì phải tính lại trước khi soát, duyệt.</summary>
    public string SourceHash { get; set; } = "";
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public Guid PreparedBy { get; set; }
    public DateTime PreparedAt { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? SubmissionReference { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public Guid? SubmittedBy { get; set; }
    public string? ReceiptReference { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public long RowVersion { get; set; } = 1;
    public List<TaxDossierLine> Lines { get; set; } = [];

    /// <summary>Đã nộp và chưa bị từ chối.</summary>
    public bool IsFiled => Status is TaxDossierStatus.Submitted or TaxDossierStatus.Received or TaxDossierStatus.Accepted;
}

public sealed class TaxDossierLine
{
    public Guid Id { get; set; }
    public Guid DossierId { get; set; }
    public int LineNo { get; set; }
    public string Code { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>Số phần mềm tính được tại lúc lập; null = không tính được hoặc chỉ tiêu nhập tay.</summary>
    public decimal? Computed { get; set; }
    public decimal? Amount { get; set; }
    /// <summary>Người lập đã nhập số (khác số tính được thì bắt buộc có lý do).</summary>
    public bool Entered { get; set; }
    public string? OverrideReason { get; set; }
    public Guid? OverrideBy { get; set; }
    /// <summary>Nguồn của số tính được để xem ngược (loại hóa đơn, số người, ghi chú thiếu dữ liệu).</summary>
    public string? SourceNote { get; set; }
}

/// <summary>
/// Bản chụp một phụ lục lúc duyệt hồ sơ (hoặc lúc ghi nhận đã nộp, với hồ sơ duyệt trước khi có chức năng này). Chỉ thêm, không sửa, không xóa; trả hồ sơ về nháp rồi duyệt lại thì chụp lần mới.
/// </summary>
public sealed class TaxDossierAppendix
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid DossierId { get; set; }
    /// <summary>Lần chụp thứ mấy của hồ sơ.</summary>
    public int Round { get; set; }
    public string AppendixKey { get; set; } = "";
    public string Code { get; set; } = "";
    /// <summary>Toàn bộ nội dung phụ lục dạng JSON, đúng như lúc chụp.</summary>
    public string Content { get; set; } = "";
    public string ContentHash { get; set; } = "";
    /// <summary>Vân tay số liệu của tờ khai chính lúc chụp.</summary>
    public string DossierHash { get; set; } = "";
    /// <summary>Vân tay chung của tờ khai chính và mọi phụ lục trong lần chụp.</summary>
    public string PackageHash { get; set; } = "";
    public DateTime TakenAt { get; set; }
    public Guid TakenBy { get; set; }
}

/// <summary>Nhật ký chỉ thêm của hồ sơ: mỗi bước, mỗi lần xuất, kèm vân tay số liệu lúc đó.</summary>
public sealed class TaxDossierEvent
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid DossierId { get; set; }
    public string Action { get; set; } = "";
    public string DataHash { get; set; } = "";
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public DateTime At { get; set; }
    public Guid By { get; set; }
}

/// <summary>Kế toán trưởng xác nhận đã đối chiếu mẫu (hoặc bảng tham số) với văn bản gốc. Gắn với băm định nghĩa: định nghĩa đổi thì xác nhận cũ hết giá trị.</summary>
public sealed class TaxFormVerification
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string FormKey { get; set; } = "";
    public string FormHash { get; set; } = "";
    public string LegalReference { get; set; } = "";
    public DateTime VerifiedAt { get; set; }
    public Guid VerifiedBy { get; set; }
}

public enum TaxObligationEntryKind { Declared = 1, Adjustment = 2, Payment = 3, Offset = 4, Refund = 5 }

/// <summary>Một nghĩa vụ thuế: sắc thuế, cơ quan quản lý, đơn vị, kỳ, mã nghĩa vụ. Số dư luôn tính từ các dòng, không lưu số tổng.</summary>
public sealed class TaxObligation
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string TaxType { get; set; } = "";
    public string Authority { get; set; } = "";
    public string UnitScope { get; set; } = "";
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public string Code { get; set; } = "";
    public DateOnly? DueDate { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; } = 1;
}

/// <summary>
/// Dòng chỉ thêm của sổ nghĩa vụ. Ghi sai thì thêm dòng ngược (<see cref="ReversesEntryId"/>). Nộp tiền chỉ nối tới dòng sổ cái đã ghi, không tự tạo bút toán;
/// chứng từ bị đảo thì dòng nộp tự hết hiệu lực từ ngày đảo.
/// </summary>
public sealed class TaxObligationEntry
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ObligationId { get; set; }
    public TaxObligationEntryKind Kind { get; set; }
    /// <summary>Số ghi dương theo nghĩa của loại dòng; điều chỉnh và dòng ngược có thể âm; bù trừ dương = được trừ vào nghĩa vụ này, âm = chuyển phần nộp thừa đi.</summary>
    public decimal Amount { get; set; }
    public DateOnly EntryDate { get; set; }
    public Guid? DossierId { get; set; }
    public Guid? JournalLineId { get; set; }
    public Guid? CounterEntryId { get; set; }
    public Guid? ReversesEntryId { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }

    /// <summary>Ảnh hưởng tới số còn phải nộp.</summary>
    public decimal Effect => Kind is TaxObligationEntryKind.Payment or TaxObligationEntryKind.Offset ? -Amount : Amount;
}
