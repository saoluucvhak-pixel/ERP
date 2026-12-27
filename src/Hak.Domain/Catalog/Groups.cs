namespace Hak.Domain.Catalog;

/// <summary>Loại danh mục được phân nhóm. Mỗi loại có cây nhóm riêng.</summary>
public enum GroupDomain { Partner = 1, Item = 2, Asset = 3, Warehouse = 4 }

/// <summary>
/// Nhóm danh mục nhiều cấp (nhóm cha – nhóm con) để phân loại và quản lý theo nhóm: nhóm đối tượng (khách hàng theo khu vực, ngành, nhà cung cấp theo loại hàng…),
/// nhóm vật tư, nhóm tài sản / CCDC, nhóm kho. Một mục thuộc được NHIỀU nhóm (<see cref="CatalogGroupMember"/>); lọc / báo cáo theo nhóm cha gồm cả mọi nhóm con.
/// Nhóm chỉ để phân tích và lọc, không ảnh hưởng số liệu đã ghi sổ.
/// </summary>
public sealed class CatalogGroup
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public GroupDomain Domain { get; set; }
    /// <summary>Mã nhóm (chữ hoa, số, dấu -), duy nhất trong công ty và loại danh mục.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? ParentId { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Note { get; set; }
    /// <summary>Mặc định cho nhóm đối tượng: hạn mức tín dụng (VND) và số ngày hạn thanh toán, dùng khi chính đối tượng chưa khai báo. Xem GroupDefaults.</summary>
    public decimal? DefaultCreditLimit { get; set; }
    public int? DefaultPaymentTermsDays { get; set; }
    /// <summary>Mặc định cho nhóm vật tư: thuế suất GTGT (%) khi vật tư chưa khai.</summary>
    public decimal? DefaultVatRate { get; set; }
    /// <summary>Mặc định cho nhóm tài sản / CCDC (như Asset Class của SAP, Asset Category của ERPNext, Asset Model của Odoo): điền sẵn khi lập thẻ mới; thẻ vẫn lưu giá trị riêng và sửa được.</summary>
    public Guid? DefaultAssetAccountId { get; set; }
    public Guid? DefaultAccumulatedAccountId { get; set; }
    public Guid? DefaultExpenseAccountId { get; set; }
    public int? DefaultUsefulLifeMonths { get; set; }
    public int? DefaultDepreciationMethod { get; set; }
    /// <summary>Nhóm tài sản chỉ nhận một loại thẻ; null = dùng chung cho cả ba loại (nhóm lập trước khi tách ba tab). Nhóm con luôn theo loại của nhóm cha.</summary>
    public AssetGroupKind? AssetKind { get; set; }
    /// <summary>Mặc định cho nhóm vật tư, chỉ điền sẵn khi thêm vật tư, dịch vụ mới: đơn vị tính, TK kho, TK doanh thu; TK chi phí dùng <see cref="DefaultExpenseAccountId"/>. Vật tư vẫn lưu giá trị riêng.</summary>
    public string? DefaultUnit { get; set; }
    public Guid? DefaultInventoryAccountId { get; set; }
    public Guid? DefaultRevenueAccountId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

/// <summary>Loại thẻ mà một nhóm tài sản nhận, khớp ba tab TSCĐ, CCDC, Chi phí trả trước.</summary>
public enum AssetGroupKind { FixedAsset = 1, Tool = 2, Prepaid = 3 }

/// <summary>Một mục (đối tượng, vật tư, tài sản, kho) thuộc một nhóm.</summary>
public sealed class CatalogGroupMember
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid GroupId { get; set; }
    public Guid EntityId { get; set; }
    /// <summary>Nhóm chính của mục (như nhóm hàng / danh mục chính ở SAP, Odoo, ERPNext): mặc định theo nhóm lấy từ nhóm chính. Mục chỉ ở một nhóm thì nhóm đó mặc nhiên là nhóm chính.</summary>
    public bool IsPrimary { get; set; }
}
