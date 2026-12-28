namespace Hak.Domain.Production;

/// <summary>Tiêu thức phân bổ chi phí sản xuất chung cho nhiều đối tượng tính giá thành.</summary>
public enum OverheadBasis { OutputQuantity = 1, DirectMaterial = 2, DirectLabour = 3, Manual = 4 }

/// <summary>
/// Cách phân bổ chi phí sản xuất chung của một kỳ, thay cho đích duy nhất của bước kết chuyển. Mỗi kỳ một cách; chỉ đổi được khi chứng từ chuyển chi phí sản xuất của kỳ chưa lập hoặc đã hủy, đảo.
/// Số tiền không lưu ở đây: chứng từ kết chuyển là số chính thức.
/// </summary>
public sealed class OverheadAllocation
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PeriodId { get; set; }
    public OverheadBasis Basis { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public List<OverheadAllocationAccount> Accounts { get; set; } = [];
    public List<OverheadAllocationShare> Shares { get; set; } = [];
}

/// <summary>Tài khoản được phân bổ (IsBasis = false), hoặc tài khoản làm căn cứ tính tiêu thức vật liệu, nhân công (IsBasis = true).</summary>
public sealed class OverheadAllocationAccount
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AllocationId { get; set; }
    public Guid AccountId { get; set; }
    public bool IsBasis { get; set; }
}

/// <summary>Đối tượng nhận phân bổ và số tiêu thức lúc lập (với tiêu thức nhập tay là số người dùng nhập).</summary>
public sealed class OverheadAllocationShare
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AllocationId { get; set; }
    public Guid CostObjectId { get; set; }
    public decimal Weight { get; set; }
}
