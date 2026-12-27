namespace Hak.Domain.Forms;

public enum FormRecordStatus { Draft = 1, Confirmed = 2, Voided = 3 }

/// <summary>
/// Chứng từ ghi nhận số liệu theo mẫu Phụ lục I Thông tư 99/2025/TT-BTC (02 đến 06-LĐTL, 04-VT, 06-VT, 07-TT, 08b-TT, 04-TSCĐ, 01-BH, 02-BH) và phần chi tiết của 01-LĐTL.
/// Ô nhập, công thức của từng mẫu khai ở forms.json; giá trị lưu theo khóa ô, số là chữ số thập phân. Không tạo và không sửa bút toán.
/// </summary>
public sealed class FormRecord
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>Ký hiệu mẫu, ví dụ 02-LĐTL.</summary>
    public string Form { get; set; } = "";
    public string Number { get; set; } = "";
    public DateOnly RecordDate { get; set; }
    public DateOnly? PeriodFrom { get; set; }
    public DateOnly? PeriodTo { get; set; }
    public string? Department { get; set; }
    public Guid? PartnerId { get; set; }
    /// <summary>01-LĐTL: bảng lương đã nhận mà phần chi tiết này bổ sung.</summary>
    public Guid? PayrollSheetId { get; set; }
    /// <summary>Chứng từ kế toán liên quan, để in số chứng từ và tài khoản Nợ, Có.</summary>
    public Guid? VoucherId { get; set; }
    public string ValuesJson { get; set; } = "{}";
    /// <summary>Số tiền hiện ở danh sách; trống khi mẫu không có số tiền.</summary>
    public decimal? Total { get; set; }
    public FormRecordStatus Status { get; set; } = FormRecordStatus.Draft;
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public Guid? ConfirmedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
    public long RowVersion { get; set; } = 1;
    public List<FormRecordLine> Lines { get; set; } = [];
}

public sealed class FormRecordLine
{
    public Guid Id { get; set; }
    public Guid RecordId { get; set; }
    public Guid CompanyId { get; set; }
    public int LineNo { get; set; }
    public Guid? PartnerId { get; set; }
    public Guid? ItemId { get; set; }
    public Guid? AssetId { get; set; }
    public string ValuesJson { get; set; } = "{}";
}
