namespace Hak.Domain.Assets;

public enum InsuranceKind { FireCompulsory = 1, VehicleHull = 2, VehicleLiability = 3, Machinery = 4, Property = 5, Other = 9 }

public enum InsurancePolicyStatus { Active = 1, Cancelled = 9 }

/// <summary>Đơn, hợp đồng bảo hiểm tài sản. Một đơn có thể gồm nhiều tài sản (<see cref="AssetInsuranceItem"/>). Không ghi Nhật ký: phí ghi sổ bằng hóa đơn hoặc phiếu chi, phân bổ bằng thẻ chi phí trả trước.</summary>
public sealed class AssetInsurancePolicy
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string PolicyNo { get; set; } = "";
    /// <summary>Doanh nghiệp bảo hiểm: chọn trong danh mục đối tượng, hoặc chỉ ghi tên.</summary>
    public Guid? InsurerPartnerId { get; set; }
    public string? InsurerName { get; set; }
    public InsuranceKind Kind { get; set; }
    public DateOnly FromDate { get; set; }
    /// <summary>Ngày cuối còn hiệu lực.</summary>
    public DateOnly ToDate { get; set; }
    public decimal SumInsured { get; set; }
    public decimal Premium { get; set; }
    /// <summary>Thẻ chi phí trả trước phân bổ phí bảo hiểm.</summary>
    public Guid? PrepaidAssetId { get; set; }
    /// <summary>Chứng từ, hóa đơn ghi nhận phí.</summary>
    public Guid? VoucherId { get; set; }
    public InsurancePolicyStatus Status { get; set; } = InsurancePolicyStatus.Active;
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; }
    public List<AssetInsuranceItem> Items { get; set; } = [];
}

/// <summary>Tài sản được bảo hiểm trong một đơn.</summary>
public sealed class AssetInsuranceItem
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PolicyId { get; set; }
    public Guid AssetId { get; set; }
    /// <summary>Số tiền bảo hiểm của riêng tài sản này, nếu đơn tách.</summary>
    public decimal? SumInsured { get; set; }
}

public enum InsuranceClaimStatus { Filed = 1, Accepted = 2, Paid = 3, Rejected = 4, Cancelled = 9 }

/// <summary>Yêu cầu bồi thường của một phiếu sửa chữa sự cố theo đơn bảo hiểm. Tiền bồi thường ghi sổ bằng chứng từ riêng; ở đây chỉ nối với dòng Có đã ghi sổ.</summary>
public sealed class AssetInsuranceClaim
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PolicyId { get; set; }
    public Guid RepairId { get; set; }
    public InsuranceClaimStatus Status { get; set; } = InsuranceClaimStatus.Filed;
    public DateOnly ClaimedOn { get; set; }
    public decimal ClaimAmount { get; set; }
    public decimal? ApprovedAmount { get; set; }
    /// <summary>Dòng Có đã ghi sổ ghi nhận tiền bồi thường.</summary>
    public Guid? JournalLineId { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; }
}

public enum InspectionKind { Vehicle = 1, PressureEquipment = 2, LiftingEquipment = 3, WeighingScale = 4, FireSafety = 5, Other = 9 }

/// <summary>Giấy chứng nhận kiểm định, đăng kiểm của tài sản. Gia hạn thì ghi giấy mới, giấy cũ giữ làm lịch sử.</summary>
public sealed class AssetInspectionCert
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; set; }
    public InspectionKind Kind { get; set; }
    public string CertNo { get; set; } = "";
    public string? Issuer { get; set; }
    public DateOnly IssuedOn { get; set; }
    /// <summary>Ngày cuối còn hiệu lực.</summary>
    public DateOnly ExpiresOn { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public long RowVersion { get; set; }
}
