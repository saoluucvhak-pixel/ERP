namespace Hak.Domain.Vouchers;

/// <summary>
/// Một lần nhập tệp chứng từ (lô nhập): công ty, thời điểm, người nhập, nguồn (tên tệp, trang) và danh sách chứng từ nháp đã tạo. Chỉ thêm, không sửa:
/// gửi duyệt, duyệt và ghi sổ hàng loạt chọn theo lô; chống trùng vẫn theo mã nguồn của chứng từ qua mọi lô.
/// </summary>
public sealed class VoucherImportBatch
{
    /// <summary>Committed: đã tạo chứng từ nháp. Failed: lần bấm nhập bị từ chối vì tệp có lỗi, không tạo gì; giữ lại danh sách lỗi để tải về và sửa đúng dòng.</summary>
    public const string Committed = "Committed", Failed = "Failed";

    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>Loại dữ liệu nhập, hiện chỉ có chứng từ (vouchers).</summary>
    public string Kind { get; set; } = "vouchers";
    public string? FileName { get; set; }
    public string? SheetName { get; set; }
    public int VoucherCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public string Status { get; set; } = Committed;
    /// <summary>Số dòng của tệp đã đọc (kể cả dòng lỗi).</summary>
    public int LineCount { get; set; }
    /// <summary>Tổng Nợ của tệp lúc nhập (tiền hạch toán).</summary>
    public decimal TotalDebit { get; set; }
    /// <summary>Lần nhập lỗi: danh sách lỗi (dòng, cột, nội dung) dạng JSON, tối đa 1.000 lỗi đầu.</summary>
    public string? IssuesJson { get; set; }
}

/// <summary>Chứng từ thuộc lô nhập; mỗi chứng từ thuộc đúng một lô.</summary>
public sealed class VoucherImportBatchLink
{
    public Guid BatchId { get; set; }
    public Guid VoucherId { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>Dòng đầu tiên của chứng từ trong tệp nguồn (số dòng như lúc kiểm tra) và số dòng của chứng từ; lô nhập trước khi có cột này để trống.</summary>
    public int? SourceLine { get; set; }
    public int? LineCount { get; set; }
}
