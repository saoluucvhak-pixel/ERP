namespace Hak.Domain.Vouchers;

/// <summary>
/// Đợt chuyển số đầu kỳ (rà soát đợt 23): khai trước khi nhập số dư ban đầu, gồm công ty, ngày cắt, năm tài chính, đồng tiền, hệ thống nguồn, mã lô, phiên bản,
/// người lập, người kiểm, trạng thái và tổng kiểm soát lấy độc lập từ hệ thống cũ (theo tài khoản). Tổng kiểm soát là nguồn thứ ba để đối chiếu với sổ cái và sổ chi tiết:
/// nhập lặp làm cả sổ cái lẫn sổ chi tiết cùng tăng gấp đôi thì hai sổ vẫn khớp nhau nhưng lệch tổng kiểm soát. Khai báo kho và TK trung gian để biết phiếu nhập tồn nào
/// phải có, không suy từ phiếu đã có. Công ty mới có thể xác nhận không có số đầu kỳ (<see cref="NoOpening"/>) kèm lý do.
/// Chỉ là dữ liệu kiểm soát: không tạo, không sửa chứng từ hay sổ cái.
/// </summary>
public sealed class OpeningBatch
{
    /// <summary>Draft: đang khai, nhập được. Checked: người kiểm đã xác nhận đối chiếu khớp (chỉ được khi không còn chênh lệch, đủ dữ liệu). Cancelled: bỏ đợt.</summary>
    public const string Draft = "Draft", Checked = "Checked", Cancelled = "Cancelled";

    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>Mã lô do người lập đặt, duy nhất trong công ty.</summary>
    public string Code { get; set; } = "";
    /// <summary>Tăng mỗi lần sửa khai báo hoặc mở lại sau khi đã kiểm.</summary>
    public int Version { get; set; } = 1;
    public DateOnly Cutoff { get; set; }
    public Guid FiscalYearId { get; set; }
    public string Currency { get; set; } = "";
    /// <summary>Hệ thống nguồn (tên phần mềm cũ, tệp, người cung cấp số).</summary>
    public string SourceSystem { get; set; } = "";
    public bool NoOpening { get; set; }
    public string? NoOpeningReason { get; set; }
    /// <summary>Phân hệ áp dụng, mã cách nhau dấu phẩy (xem <see cref="OpeningModules"/>).</summary>
    public string Modules { get; set; } = "";
    /// <summary>TK trung gian của tồn kho đầu kỳ: chứng từ số dư đầu kỳ ghi Nợ TK này thay cho TK kho, phiếu nhập tồn ghi Có; phải về 0 tại ngày cắt.</summary>
    public Guid? ClearingAccountId { get; set; }
    /// <summary>Số dòng số dư của nguồn cũ (chứng từ số dư đầu kỳ), null nếu không khai.</summary>
    public int? ExpectedLines { get; set; }
    public string? Note { get; set; }
    public string Status { get; set; } = Draft;
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public Guid? CheckedBy { get; set; }
    public DateTime? CheckedAt { get; set; }
    public long RowVersion { get; set; }

    public List<OpeningBatchTotal> Totals { get; set; } = [];
    public List<OpeningBatchWarehouse> Warehouses { get; set; } = [];
}

/// <summary>Tổng kiểm soát của một tài khoản lấy từ hệ thống cũ tại ngày cắt: dư Nợ, dư Có để riêng hai phía (tài khoản lưỡng tính).</summary>
public sealed class OpeningBatchTotal
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public Guid AccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
}

/// <summary>Kho khai trong đợt: mỗi kho phải có phiếu nhập tồn đầu kỳ đã ghi sổ đúng ngày cắt (hoặc khai không có tồn bằng cách bỏ khỏi đợt).</summary>
public sealed class OpeningBatchWarehouse
{
    public Guid BatchId { get; set; }
    public Guid WarehouseId { get; set; }
}

/// <summary>
/// Một lần nhập thuộc đợt (số dư tài khoản hoặc tồn kho): dấu nội dung (không phụ thuộc thứ tự dòng) để gửi lại đúng cùng yêu cầu chỉ trả kết quả đã có.
/// <see cref="ReleasedAt"/>: chứng từ của lần nhập đã bị hủy hoặc đảo, nên nhập lại cùng nội dung là lần mới.
/// </summary>
public sealed class OpeningBatchEntry
{
    public const string Balances = "OPB", Stock = "STOCK";

    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid BatchId { get; set; }
    public string Kind { get; set; } = Balances;
    public string ContentHash { get; set; } = "";
    public Guid? VoucherId { get; set; }
    /// <summary>Số phiếu nhập tồn đã tạo (cách nhau dấu phẩy).</summary>
    public string? Documents { get; set; }
    /// <summary>Lý do khi nhập dù có chứng từ nghi trùng (lô bổ sung hợp lệ).</summary>
    public string? Reason { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReleasedAt { get; set; }
}

/// <summary>Mã phân hệ khai trong đợt chuyển số và phân hệ nào có sổ chi tiết để đối chiếu.</summary>
public static class OpeningModules
{
    public const string Ledger = "GL", Partners = "ARAP", Stock = "STOCK", Assets = "ASSETS", Cash = "CASH", Advances = "ADVANCES", Loans = "LOANS", Prepaid = "PREPAID", Wip = "WIP";
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Ledger] = "Số dư tài khoản", [Partners] = "Công nợ khách hàng, nhà cung cấp", [Stock] = "Tồn kho", [Assets] = "TSCĐ, CCDC", [Cash] = "Quỹ, tiền gửi",
        [Advances] = "Tạm ứng", [Loans] = "Vay", [Prepaid] = "Chi phí trả trước", [Wip] = "Chi phí sản xuất dở dang",
    };
    /// <summary>Phân hệ chưa có sổ chi tiết riêng để so tại ngày cắt: chỉ so được tổng kiểm soát với sổ cái, phải báo rõ giới hạn.</summary>
    public static readonly IReadOnlySet<string> WithoutDetail = new HashSet<string>(StringComparer.Ordinal) { Wip };
}
