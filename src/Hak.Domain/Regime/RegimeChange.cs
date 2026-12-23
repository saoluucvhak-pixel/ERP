namespace Hak.Domain.Regime;

/// <summary>Election: ghi nhận doanh nghiệp giữ hoặc chọn một chế độ (không đổi sổ). Conversion: chuyển sang chế độ khác từ ngày đầu một năm tài chính.</summary>
public enum RegimeChangeKind { Election = 1, Conversion = 2 }

public enum RegimeChangeStatus { Draft = 1, Applied = 2, Cancelled = 9 }

/// <summary>
/// Hồ sơ lựa chọn / chuyển chế độ kế toán của một công ty (TT133/2016 Điều 2, 3). Chỉ áp dụng từ ngày đầu một năm tài chính, sau khi đã mô phỏng;
/// không bao giờ tự chuyển theo doanh thu, số lao động hay ngày dương lịch. Đã áp dụng thì bất biến.
/// </summary>
public sealed class RegimeChange
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public RegimeChangeKind Kind { get; set; }
    public RegimeChangeStatus Status { get; set; } = RegimeChangeStatus.Draft;
    public Guid FromVersionId { get; set; }
    public Guid ToVersionId { get; set; }
    /// <summary>Năm tài chính đầu tiên theo chế độ mới (Conversion) hoặc năm ghi nhận lựa chọn (Election).</summary>
    public Guid FiscalYearId { get; set; }
    public DateOnly EffectiveDate { get; set; }
    /// <summary>Căn cứ áp dụng: quy mô, lĩnh vực, người có thẩm quyền quyết định.</summary>
    public string Basis { get; set; } = "";
    public string? NoticeNo { get; set; }
    public DateOnly? NoticeDate { get; set; }
    /// <summary>Giải trình trên thuyết minh: lý do chuyển, ảnh hưởng tới số so sánh.</summary>
    public string Explanation { get; set; } = "";
    /// <summary>Bảng tài khoản mới và ánh xạ do người lập nhập.</summary>
    public string InputJson { get; set; } = "{}";
    /// <summary>Kết quả mô phỏng đúng như lúc áp dụng (bảng chuyển đổi số dư) và mã băm SHA-256.</summary>
    public string? ResultJson { get; set; }
    public string? ResultHash { get; set; }
    /// <summary>Bút toán tách số dư (chỉ có khi một tài khoản tách thành nhiều tài khoản).</summary>
    public Guid? VoucherId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? AppliedAt { get; set; }
    public Guid? AppliedBy { get; set; }
    public string? CancelReason { get; set; }
    public long RowVersion { get; set; }
}

/// <summary>
/// Số hiệu, tên và cấp trên cũ của một tài khoản, còn đúng tới hết <see cref="ValidTo"/>. Chuyển chế độ đổi số hiệu của chính tài khoản đó (bút toán, thẻ, công nợ giữ nguyên);
/// sổ và báo cáo của năm cũ đọc lại số hiệu cũ từ đây. Chỉ thêm, không sửa, không xóa.
/// </summary>
public sealed class AccountCodeHistory
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ChangeId { get; set; }
    public Guid AccountId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? ParentId { get; set; }
    public DateOnly ValidTo { get; set; }
}
