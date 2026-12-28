namespace Hak.Domain.Management;

/// <summary>
/// Trung tâm chi phí: bộ phận, nhà máy, trạm bơm, chi nhánh. Là chiều quản trị tùy chọn trên dòng chứng từ và dòng sổ cái, không ảnh hưởng số dư tài khoản hay báo cáo tài chính.
/// </summary>
public sealed class CostCenter
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? ParentId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; }
}

/// <summary>Cách phần mềm xử lý chứng từ làm chi phí vượt ngân sách đã duyệt.</summary>
public enum BudgetControl { Warn = 0, Block = 1, Off = 2 }

public enum BudgetStatus { Draft = 1, Submitted = 2, Approved = 3, Superseded = 4, Cancelled = 5 }

/// <summary>
/// Một phiên bản ngân sách của năm tài chính. Mỗi năm chỉ có một phiên bản đang hiệu lực: duyệt bản mới thì bản cũ chuyển sang Đã thay thế và giữ nguyên số liệu.
/// </summary>
public sealed class Budget
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid FiscalYearId { get; set; }
    public int Version { get; set; }
    public string Name { get; set; } = "";
    public string? Note { get; set; }
    public BudgetStatus Status { get; set; } = BudgetStatus.Draft;
    public List<BudgetLine> Lines { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public string? CloseReason { get; set; }
    public long RowVersion { get; set; }
}

/// <summary>
/// Hạn mức của một tài khoản (gồm tài khoản con), có thể riêng cho một trung tâm chi phí (gồm trung tâm con). <see cref="PeriodNo"/> trống là hạn mức cả năm; có số kỳ là hạn mức của kỳ đó.
/// </summary>
public sealed class BudgetLine
{
    public Guid Id { get; set; }
    public Guid BudgetId { get; set; }
    public Guid CompanyId { get; set; }
    public int LineNo { get; set; }
    public Guid AccountId { get; set; }
    public Guid? CostCenterId { get; set; }
    public int? PeriodNo { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }
}

/// <summary>
/// Một lần đặt cấp trên của trung tâm chi phí, có hiệu lực từ <see cref="EffectiveFrom"/>. Chỉ thêm, không sửa: báo cáo kỳ cũ cộng theo cấp trên lúc phát sinh.
/// <see cref="Assumed"/>: cấp trên trước lần đổi đầu tiên, ghi lại khi đổi vì trước đó chưa lưu lịch sử (áp cho mọi ngày trước lần đổi).
/// </summary>
public sealed class CostCenterParentChange
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid CostCenterId { get; set; }
    public Guid? ParentId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public bool Assumed { get; set; }
    public DateTime RecordedAt { get; set; }
    public Guid RecordedBy { get; set; }
}
