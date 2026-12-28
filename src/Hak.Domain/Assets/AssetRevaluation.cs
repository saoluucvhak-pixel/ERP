using Hak.Domain.Common;

namespace Hak.Domain.Assets;

/// <summary>
/// Lý do đánh giá lại TSCĐ, quyết định tài khoản nhận chênh lệch (Phụ lục II Thông tư 99/2025, tài khoản 412 mục 1.b, 1.c):
/// quyết định của Nhà nước và trường hợp khác theo pháp luật vào 412; góp vốn vào đơn vị khác và tổ chức lại doanh nghiệp vào 711 (lãi) hoặc 811 (lỗ).
/// </summary>
public enum RevaluationReason { StateDecision = 1, OtherByLaw = 2, CapitalContribution = 3, Restructuring = 4 }

/// <summary>
/// Một lần thay đổi giá trị của thẻ đang dùng (đánh giá lại, nâng cấp): từ <see cref="ScheduleStart"/> thẻ khấu hao theo giá trị và thời gian còn lại ghi ở đây.
/// Các lần xếp theo ngày thành từng đoạn lịch nối nhau, dùng chung một phép tính (AssetService.Stage).
/// </summary>
public abstract class AssetValueChange
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; set; }
    public DateOnly Date { get; set; }
    public decimal OldCost { get; set; }
    public decimal OldWear { get; set; }
    public decimal NewCost { get; set; }
    public decimal NewWear { get; set; }
    /// <summary>Ngày đầu của kỳ đầu tiên khấu hao theo giá trị mới.</summary>
    public DateOnly ScheduleStart { get; set; }
    /// <summary>Số tháng còn lại từ <see cref="ScheduleStart"/> (đường thẳng, số dư giảm dần).</summary>
    public int? RemainingMonths { get; set; }
    /// <summary>Ngày kết thúc (phương pháp theo thời gian).</summary>
    public DateOnly? ScheduleEnd { get; set; }
    /// <summary>Sản lượng còn lại từ <see cref="ScheduleStart"/> (phương pháp theo sản lượng).</summary>
    public decimal? RemainingUnits { get; set; }
    public decimal? DecliningFactor { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }

    public decimal CostChange => NewCost - OldCost;
    public decimal WearChange => NewWear - OldWear;
    /// <summary>Giá trị còn lại tăng (dương) hoặc giảm (âm).</summary>
    public decimal NetChange => CostChange - WearChange;
}

/// <summary>
/// Kết quả đánh giá lại một TSCĐ theo biên bản 04-TSCĐ, lập cùng chứng từ nháp. Chỉ có hiệu lực khi chứng từ đang Đã ghi sổ; đảo hoặc hủy chứng từ thì hết hiệu lực, nên không có trạng thái riêng.
/// Chỉ thêm, không sửa, không xóa. Phần giá trị còn lại tăng, giảm vào 412, 711 hoặc 811.
/// </summary>
public sealed class AssetRevaluation : AssetValueChange
{
    /// <summary>Biên bản 04-TSCĐ.</summary>
    public Guid RecordId { get; set; }
    public Guid VoucherId { get; set; }
    public RevaluationReason Reason { get; set; }
}

/// <summary>
/// Nâng cấp, cải tạo làm tăng nguyên giá của TSCĐ đang dùng, từ các dòng Nợ tài khoản nguyên giá ĐÃ ghi sổ (<see cref="AssetImprovementSource"/>). Phần mềm không lập thêm bút toán:
/// số tiền đã ở sổ cái, bản ghi này đưa nó vào thẻ. Bất biến; lập sai thì hủy một lần kèm lý do khi chưa khấu hao theo giá trị mới.
/// </summary>
public sealed class AssetImprovement : AssetValueChange
{
    /// <summary>Phiếu sửa chữa (SCTS) dẫn đến lần nâng cấp, nếu có.</summary>
    public Guid? RepairId { get; set; }
    /// <summary>Biên bản nghiệm thu, quyết định làm căn cứ.</summary>
    public string? DocumentNo { get; set; }
    public string Description { get; set; } = "";
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

/// <summary>Phần của một dòng Nợ tài khoản nguyên giá đã ghi sổ được tính vào lần nâng cấp. Chỉ thêm.</summary>
public sealed class AssetImprovementSource
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ImprovementId { get; set; }
    public Guid JournalLineId { get; set; }
    public decimal Amount { get; set; }
}
