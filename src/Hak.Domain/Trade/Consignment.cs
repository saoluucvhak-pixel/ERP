namespace Hak.Domain.Trade;

/// <summary>Các chứng từ lập được từ một bảng thanh toán hàng đại lý, ký gửi (01-BH). Bên có hàng: 1 đến 3; bên nhận bán: 4, 5.</summary>
public enum ConsignmentStep { Sale = 1, CostOfSale = 2, Commission = 3, Collection = 4, CommissionIncome = 5 }

/// <summary>
/// Hàng gửi đại lý đã bán: số lượng và giá vốn xóa khỏi tài khoản hàng gửi đi bán, lập cùng chứng từ nháp Nợ giá vốn / Có hàng gửi.
/// Chỉ có hiệu lực khi chứng từ đang Đã ghi sổ. Chỉ thêm, không sửa, không xóa.
/// </summary>
public sealed class ConsignmentCost
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>Bảng 01-BH.</summary>
    public Guid RecordId { get; set; }
    public Guid VoucherId { get; set; }
    /// <summary>Đại lý đang giữ hàng.</summary>
    public Guid PartnerId { get; set; }
    public Guid ItemId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Quantity { get; set; }
    public decimal Value { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

/// <summary>Hóa đơn nháp lập từ bảng 01-BH; mỗi việc của một bảng chỉ có một hóa đơn còn hiệu lực (nháp hoặc đã ghi sổ). Chỉ thêm.</summary>
public sealed class ConsignmentInvoice
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid RecordId { get; set; }
    public ConsignmentStep Step { get; set; }
    public Guid InvoiceId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}
