namespace Hak.Domain.Inventory;

public enum LandedCostStatus { Draft = 1, Posted = 2, Reversed = 3, Cancelled = 4 }

/// <summary>Cách chia chi phí mua cho các dòng phiếu nhập: theo giá trị hàng hoặc theo số lượng (cùng đơn vị tính).</summary>
public enum LandedCostBasis { Value = 1, Quantity = 2 }

/// <summary>
/// Phân bổ chi phí mua (cước vận chuyển, bốc xếp, chi phí mua khác) vào các dòng phiếu nhập kho. Chi phí lấy từ dòng Nợ đã ghi sổ, không nhập lại số tiền.
/// Ghi sổ: phần thuộc hàng còn tồn tăng giá trị tồn kho, phần thuộc hàng đã xuất vào tài khoản đã nhận hàng (giá vốn, chi phí, dở dang). Sau khi ghi sổ là bất biến, sửa bằng cách đảo.
/// </summary>
public sealed class LandedCost
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public LandedCostStatus Status { get; set; } = LandedCostStatus.Draft;
    public DateOnly PostingDate { get; set; }
    public LandedCostBasis Basis { get; set; }
    public string Description { get; set; } = "";
    public Guid? VoucherId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? PostedAt { get; set; }
    public Guid? PostedBy { get; set; }
    public long RowVersion { get; set; }
    public List<LandedCostSource> Sources { get; set; } = [];
    public List<LandedCostTarget> Targets { get; set; } = [];
}

/// <summary>Một dòng Nợ đã ghi sổ (hóa đơn cước, phiếu chi…) và phần tiền của dòng đó được đem phân bổ.</summary>
public sealed class LandedCostSource
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LandedCostId { get; set; }
    public int LineNo { get; set; }
    public Guid JournalLineId { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>Dòng phiếu nhập nhận chi phí. Ba số tiền, số lượng được chốt lúc ghi sổ; bản nháp để trống vì tồn kho còn đổi.</summary>
public sealed class LandedCostTarget
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LandedCostId { get; set; }
    public int LineNo { get; set; }
    public Guid StockDocumentId { get; set; }
    public int StockLineNo { get; set; }
    public decimal? Amount { get; set; }
    public decimal? InventoryPart { get; set; }
    public decimal? QuantityInStock { get; set; }
}
