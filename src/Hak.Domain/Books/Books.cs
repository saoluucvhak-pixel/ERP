namespace Hak.Domain.Books;

/// <summary>Dự án, công trình (hạng mục) để mở sổ chi phí đầu tư xây dựng (S52). Không có bút toán riêng.</summary>
public sealed class ConstructionProject
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Công trình, hạng mục công trình thuộc dự án.</summary>
    public string? WorkItem { get; set; }
    public DateOnly? StartedOn { get; set; }
    public DateOnly? CompletedOn { get; set; }
    public decimal? Budget { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; } = 1;
}

/// <summary>Nội dung chi phí theo cột của mẫu S52. Handover: giá trị bàn giao, quyết toán (ghi Có), không phải chi phí phát sinh.</summary>
public enum ConstructionCostKind { Building = 1, EquipmentToInstall = 2, EquipmentReady = 3, Tools = 4, Other = 5, Handover = 6 }

/// <summary>Phần của một dòng sổ cái (tài khoản xây dựng cơ bản dở dang) thuộc một công trình và một nội dung chi phí. Chỉ là phân loại để lập sổ, không đổi bút toán.</summary>
public sealed class ConstructionCost
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid JournalLineId { get; set; }
    public Guid ProjectId { get; set; }
    public ConstructionCostKind Kind { get; set; }
    public decimal Amount { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

/// <summary>
/// Biên bản nghiệm thu bàn giao đưa vào sử dụng: chuyển chi phí đã tập hợp của một công trình thành tài sản. Bất biến, chỉ có hiệu lực khi chứng từ (nguồn HAK.XDCB) đã ghi sổ; lập sai thì hủy chứng từ rồi lập biên bản khác.
/// </summary>
public sealed class ConstructionHandover
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    public string Number { get; set; } = "";
    public DateOnly Date { get; set; }
    /// <summary>Hạng mục hoàn thành được bàn giao.</summary>
    public string WorkItem { get; set; } = "";
    public string? Note { get; set; }
    public Guid VoucherId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public List<ConstructionHandoverLine> Lines { get; set; } = [];
}

/// <summary>Phần chi phí của một nội dung, lấy từ một tài khoản xây dựng cơ bản, tính vào nguyên giá của một tài sản trên biên bản.</summary>
public sealed class ConstructionHandoverLine
{
    public Guid Id { get; set; }
    public Guid HandoverId { get; set; }
    public Guid CompanyId { get; set; }
    public int LineNo { get; set; }
    /// <summary>Thứ tự tài sản trên biên bản, trùng số dòng ghi Nợ trên chứng từ.</summary>
    public int AssetNo { get; set; }
    public string AssetName { get; set; } = "";
    public Guid AssetAccountId { get; set; }
    public ConstructionCostKind Kind { get; set; }
    public Guid CostAccountId { get; set; }
    public decimal Amount { get; set; }
}

public enum VatReliefKind { Refund = 1, Exemption = 2 }

/// <summary>
/// Dòng của sổ thuế GTGT được hoàn lại (S62) hoặc được miễn giảm (S63), ghi theo quyết định, thông báo của cơ quan thuế. Settled = đã hoàn, đã miễn giảm; ngược lại là số được hoàn, được miễn giảm.
/// Sổ theo dõi, không tạo bút toán. Ghi sai thì hủy rồi ghi lại.
/// </summary>
public sealed class VatReliefEntry
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public VatReliefKind Kind { get; set; }
    public bool Settled { get; set; }
    public decimal Amount { get; set; }
    public DateOnly EntryDate { get; set; }
    public string DocumentNo { get; set; } = "";
    public DateOnly DocumentDate { get; set; }
    public string Description { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}
