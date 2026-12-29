namespace Hak.Domain.Inventory;

/// <summary>Một lô (hoặc một số sê-ri) trên dòng phiếu kho. Số sê-ri: <c>Code</c> là số sê-ri, số lượng 1.</summary>
public sealed record LotPick(string Code, decimal Quantity, DateOnly? ManufacturedDate = null, DateOnly? ExpiryDate = null);

/// <summary>
/// Lô hàng hoặc số sê-ri của một vật tư, tạo ở lần nhập đầu tiên. Mã duy nhất trong vật tư. Ngày sản xuất, hạn dùng cố định theo lần nhập đầu; nhập thêm cùng lô phải cùng ngày.
/// Chỉ thêm, không sửa, không xóa.
/// </summary>
public sealed class StockLot
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public string Code { get; set; } = "";
    public bool IsSerial { get; set; }
    public DateOnly? ManufacturedDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

/// <summary>
/// Sổ lô: lượng (có dấu) và giá trị của một lô ở một kho theo từng dòng sổ kho, hoặc phần điều chỉnh giá trị (chi phí mua phân bổ, chênh giá hóa đơn) chia cho lô đó.
/// Giá trị chỉ có ở vật tư tính giá thực tế đích danh. Chỉ thêm: đảo phiếu thì ghi dòng ngược.
/// </summary>
public sealed class StockLotEntry
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LotId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid? MovementId { get; set; }
    public Guid? AdjustmentId { get; set; }
    public long Sequence { get; set; }
    public DateOnly EntryDate { get; set; }
    public decimal Quantity { get; set; }
    public decimal? Value { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Tình trạng một số sê-ri suy từ sổ lô: còn trong kho, đã xuất (bán, lắp đặt, dùng), đã nhận trả lại về kho sau khi xuất.</summary>
public enum SerialStatus { InStock = 1, Issued = 2, Returned = 3 }
