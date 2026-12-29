namespace Hak.Domain.Inventory;

public enum InventoryCountStatus
{
    /// <summary>Đang nhập số đếm, sửa được.</summary>
    Draft = 1,
    /// <summary>Đã xác nhận: số sổ, số đếm và thành phần ban kiểm kê được chốt, không sửa nữa.</summary>
    Confirmed = 2,
    /// <summary>Đã lập phiếu nhập hàng thừa, phiếu xuất hàng thiếu.</summary>
    Adjusted = 3,
    Cancelled = 4,
}

/// <summary>
/// Biên bản kiểm kê vật tư, hàng hóa của một kho tại một ngày. Số sổ chỉ được lấy lúc xác nhận và giữ nguyên từ đó: chứng từ ghi lùi ngày sau này
/// không làm đổi kết quả kiểm kê. Phiếu điều chỉnh nối về biên bản qua <see cref="StockDocument.InventoryCountId"/>.
/// </summary>
public sealed class InventoryCount
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public Guid WarehouseId { get; set; }
    public DateOnly CountDate { get; set; }
    public InventoryCountStatus Status { get; set; } = InventoryCountStatus.Draft;
    /// <summary>Thành viên ban kiểm kê: danh sách JSON <c>{name, title, role}</c>.</summary>
    public string MembersJson { get; set; } = "[]";
    public string? Note { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? ConfirmedBy { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public string? CancelReason { get; set; }
    public long RowVersion { get; set; }
    public List<InventoryCountLine> Lines { get; set; } = [];
}

public sealed class InventoryCountLine
{
    public Guid Id { get; set; }
    public Guid CountId { get; set; }
    public Guid CompanyId { get; set; }
    public int LineNo { get; set; }
    public Guid ItemId { get; set; }
    /// <summary>Tồn theo sổ kho cuối ngày kiểm kê; chỉ có từ lúc xác nhận.</summary>
    public decimal? BookQuantity { get; set; }
    /// <summary>Giá trị theo sổ kho cuối ngày kiểm kê; trống khi kho còn hàng chưa tính giá.</summary>
    public decimal? BookValue { get; set; }
    public decimal CountedQuantity { get; set; }
    /// <summary>Phần kém, mất phẩm chất nằm trong số đếm. Chỉ ghi nhận: giảm giá hàng tồn kho lập ở màn dự phòng.</summary>
    public decimal DamagedQuantity { get; set; }
    /// <summary>Giá trị hàng thừa do kế toán xác định; trống thì lấy đơn giá bình quân theo sổ.</summary>
    public decimal? SurplusValue { get; set; }
    /// <summary>Tài khoản xử lý chênh lệch của riêng dòng này; trống thì theo vai trò tài khoản.</summary>
    public Guid? CounterAccountId { get; set; }
    public string? Cause { get; set; }
    /// <summary>Vật tư theo dõi lô, số sê-ri: số đếm từng lô (JSON mảng <see cref="LotPick"/>), cộng bằng số đếm của dòng. Trống thì chênh lệch thiếu tự chọn lô khi ghi sổ.</summary>
    public string? LotsJson { get; set; }

    public decimal? Difference => BookQuantity is { } b ? CountedQuantity - b : null;
}
