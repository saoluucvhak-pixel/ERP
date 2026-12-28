namespace Hak.Domain.Trade;

public enum AllowanceKind { Receivable = 1, Inventory = 2 }

/// <summary>Bậc trích dự phòng nợ phải thu theo thời gian quá hạn, do kế toán khai. Đổi bậc là thêm bản mới có ngày áp dụng; bản cũ giữ nguyên để giải thích các lần trích đã ghi.</summary>
public sealed class AllowancePolicy
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    /// <summary>JSON <c>[{fromMonths, percent}]</c>, tăng dần theo số tháng quá hạn.</summary>
    public string BracketsJson { get; set; } = "[]";
    public string Basis { get; set; } = "";
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Một lần xác định dự phòng tại một ngày: số cần có, số đang có trên sổ và chênh lệch đã lập chứng từ. Bất biến; hiệu lực theo trạng thái của chứng từ.</summary>
public sealed class AllowanceRun
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public AllowanceKind Kind { get; set; }
    public DateOnly AsOf { get; set; }
    public decimal Required { get; set; }
    /// <summary>Số dư dự phòng trên sổ trước lần này.</summary>
    public decimal Existing { get; set; }
    public Guid ProvisionAccountId { get; set; }
    public Guid ExpenseAccountId { get; set; }
    public Guid VoucherId { get; set; }
    public string Fingerprint { get; set; } = "";
    public string? Note { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<AllowanceLine> Lines { get; set; } = [];
}

public sealed class AllowanceLine
{
    public Guid Id { get; set; }
    public Guid RunId { get; set; }
    public Guid CompanyId { get; set; }
    public int LineNo { get; set; }
    public Guid? JournalLineId { get; set; }
    public Guid? PartnerId { get; set; }
    public Guid? ItemId { get; set; }
    public decimal? Quantity { get; set; }
    /// <summary>Số nợ còn mở, hoặc giá gốc hàng tồn.</summary>
    public decimal Amount { get; set; }
    public int? OverdueMonths { get; set; }
    public decimal? Percent { get; set; }
    /// <summary>Giá trị thuần có thể thực hiện được của cả lượng tồn.</summary>
    public decimal? NetRealizable { get; set; }
    public decimal Required { get; set; }
    /// <summary>Chứng cứ của giá trị thuần, hoặc lý do dùng tỷ lệ khác bậc.</summary>
    public string? Evidence { get; set; }
}

/// <summary>Một lần thu lại được tiền của khoản nợ đã xóa. Có hiệu lực khi chứng từ thu đã ghi sổ.</summary>
public sealed class DebtRecovery
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid WriteOffId { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>Số thu theo đồng tiền hạch toán.</summary>
    public decimal Amount { get; set; }
    public string? Currency { get; set; }
    public decimal? ForeignAmount { get; set; }
    public Guid VoucherId { get; set; }
    public string? Note { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}
