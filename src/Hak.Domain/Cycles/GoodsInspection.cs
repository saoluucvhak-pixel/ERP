namespace Hak.Domain.Cycles;

/// <summary>
/// Biên bản kiểm nghiệm hàng nhận (tệp phân tích ERP, mục V.2.2): ghi số lượng thực nhận đạt yêu cầu của từng dòng phiếu nhập kho.
/// Không ghi Nhật ký. Làm căn cứ đối chiếu hóa đơn mua (hóa đơn – đơn đặt hàng – phiếu nhập – biên bản kiểm nghiệm) trước khi chấp nhận thanh toán.
/// Phần không đạt (nhận − đạt) xử lý bằng hàng mua trả lại hoặc giảm giá hàng mua đã có.
/// </summary>
public sealed class GoodsInspection
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>BBKN{năm TC}-{số}.</summary>
    public string Number { get; set; } = "";
    public Guid StockDocumentId { get; set; }
    public Guid? PartnerId { get; set; }
    public DateOnly InspectionDate { get; set; }
    /// <summary>Người hoặc ban kiểm nghiệm.</summary>
    public string Inspector { get; set; } = "";
    public string? Conclusion { get; set; }
    public bool IsCancelled { get; set; }
    public string? CancelReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; }
    public List<GoodsInspectionLine> Lines { get; set; } = [];
}

public sealed class GoodsInspectionLine
{
    public Guid Id { get; set; }
    public Guid InspectionId { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>Số dòng của phiếu nhập kho được kiểm nghiệm.</summary>
    public int StockLineNo { get; set; }
    public Guid ItemId { get; set; }
    public decimal ReceivedQty { get; set; }
    public decimal AcceptedQty { get; set; }
    public string? Note { get; set; }
}

public enum ReinspectionStatus { Pending = 1, Approved = 2, Cancelled = 3 }

/// <summary>
/// Biên bản hậu kiểm (ERP 22, chị duyệt 01/01/2027): kiểm lại hàng của phiếu nhập đã ghi sổ mà không hủy biên bản kiểm nghiệm lúc ghi. Kết quả ban đầu giữ nguyên; hậu kiểm là kết quả riêng,
/// người lập đề nghị, người khác duyệt. Không ghi Nhật ký, không đảo phiếu, không đổi số dư: hậu kiểm không đạt chỉ nêu ảnh hưởng và hướng xử lý để người dùng lập chứng từ theo nghiệp vụ.
/// </summary>
public sealed class GoodsReinspection
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>BBHK{năm TC}-{số}.</summary>
    public string Number { get; set; } = "";
    /// <summary>Biên bản kiểm nghiệm lúc ghi sổ được kiểm lại (giữ nguyên).</summary>
    public Guid InspectionId { get; set; }
    public Guid StockDocumentId { get; set; }
    public DateOnly InspectionDate { get; set; }
    public string Inspector { get; set; } = "";
    public string? Conclusion { get; set; }
    public ReinspectionStatus Status { get; set; } = ReinspectionStatus.Pending;
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    /// <summary>Ý kiến người duyệt, hoặc lý do hủy.</summary>
    public string? DecisionNote { get; set; }
    public long RowVersion { get; set; }
    public List<GoodsReinspectionLine> Lines { get; set; } = [];
}

public sealed class GoodsReinspectionLine
{
    public Guid Id { get; set; }
    public Guid ReinspectionId { get; set; }
    public Guid CompanyId { get; set; }
    public int StockLineNo { get; set; }
    public Guid ItemId { get; set; }
    public decimal ReceivedQty { get; set; }
    /// <summary>Số đạt của biên bản lúc ghi sổ (để xem cạnh kết quả hậu kiểm).</summary>
    public decimal OriginalAcceptedQty { get; set; }
    public decimal AcceptedQty { get; set; }
    public string? Note { get; set; }
}
