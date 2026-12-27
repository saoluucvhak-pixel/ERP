using Hak.Domain.Common;

namespace Hak.Domain.Assets;

/// <summary>
/// Lý do đánh giá lại TSCĐ, quyết định tài khoản nhận chênh lệch (Phụ lục II Thông tư 99/2025, tài khoản 412 mục 1.b, 1.c):
/// quyết định của Nhà nước và trường hợp khác theo pháp luật vào 412; góp vốn vào đơn vị khác và tổ chức lại doanh nghiệp vào 711 (lãi) hoặc 811 (lỗ).
/// </summary>
public enum RevaluationReason { StateDecision = 1, OtherByLaw = 2, CapitalContribution = 3, Restructuring = 4 }

/// <summary>
/// Kết quả đánh giá lại một TSCĐ theo biên bản 04-TSCĐ, lập cùng chứng từ nháp. Chỉ có hiệu lực khi chứng từ đang Đã ghi sổ; đảo hoặc hủy chứng từ thì hết hiệu lực, nên không có trạng thái riêng.
/// Chỉ thêm, không sửa, không xóa. Từ <see cref="ScheduleStart"/> thẻ khấu hao theo giá trị còn lại mới và thời gian còn lại ghi ở đây.
/// </summary>
public sealed class AssetRevaluation
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>Biên bản 04-TSCĐ.</summary>
    public Guid RecordId { get; set; }
    public Guid AssetId { get; set; }
    public Guid VoucherId { get; set; }
    public DateOnly Date { get; set; }
    public RevaluationReason Reason { get; set; }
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
    /// <summary>Giá trị còn lại tăng (dương) hoặc giảm (âm): số vào 412, 711 hoặc 811.</summary>
    public decimal NetChange => CostChange - WearChange;
}
