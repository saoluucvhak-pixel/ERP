namespace Hak.Domain.Reports;

public enum ReportNarrativeStatus { Draft = 1, Approved = 2, Superseded = 3 }

/// <summary>
/// Một mục diễn giải của thuyết minh báo cáo tài chính (BC06) cho một kỳ: nội dung ngoài sổ do người dùng soạn. Mục đã duyệt không sửa; muốn đổi thì lập phiên bản sau,
/// bản trước chuyển sang <see cref="ReportNarrativeStatus.Superseded"/> và vẫn còn để đối chiếu.
/// </summary>
public sealed class ReportNarrative
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    /// <summary>Đề mục, vd "I.1". Dùng để sắp xếp và làm khóa của mục trong kỳ.</summary>
    public string Section { get; set; } = "";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    /// <summary>Người chịu trách nhiệm nội dung và tài liệu làm căn cứ.</summary>
    public string? ResponsiblePerson { get; set; }
    public string? SourceReference { get; set; }
    /// <summary>Chỉ tiêu trên báo cáo chính mà mục này giải thích, vd "B01: 131".</summary>
    public string? RelatedLines { get; set; }
    public int Version { get; set; } = 1;
    public ReportNarrativeStatus Status { get; set; } = ReportNarrativeStatus.Draft;
    /// <summary>Mục của kỳ trước mà nội dung được chép sang. Phải có người đọc lại mới được duyệt.</summary>
    public Guid? CarriedFromId { get; set; }
    public bool ReviewedAfterCarry { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public long RowVersion { get; set; }
}
