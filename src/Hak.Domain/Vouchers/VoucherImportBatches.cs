namespace Hak.Domain.Vouchers;

/// <summary>
/// Một lần nhập tệp chứng từ (lô nhập): công ty, thời điểm, người nhập, nguồn (tên tệp, trang) và danh sách chứng từ nháp đã tạo. Chỉ thêm, không sửa:
/// gửi duyệt, duyệt và ghi sổ hàng loạt chọn theo lô; chống trùng vẫn theo mã nguồn của chứng từ qua mọi lô.
/// </summary>
public sealed class VoucherImportBatch
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>Loại dữ liệu nhập, hiện chỉ có chứng từ (vouchers).</summary>
    public string Kind { get; set; } = "vouchers";
    public string? FileName { get; set; }
    public string? SheetName { get; set; }
    public int VoucherCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

/// <summary>Chứng từ thuộc lô nhập; mỗi chứng từ thuộc đúng một lô.</summary>
public sealed class VoucherImportBatchLink
{
    public Guid BatchId { get; set; }
    public Guid VoucherId { get; set; }
    public Guid CompanyId { get; set; }
}
