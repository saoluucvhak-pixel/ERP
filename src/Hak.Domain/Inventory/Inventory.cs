namespace Hak.Domain.Inventory;

public sealed class Warehouse
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    /// <summary>Bộ phận mặc định của phiếu xuất kho này (xuất dùng, xuất bán): dòng xuất để trống bộ phận thì lấy bộ phận này (anh duyệt 30/12/2026).</summary>
    public Guid? CostCenterId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

public sealed class Item
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    /// <summary>Inventory (asset) account the item's value is carried on. Taken from the catalog, never hard-coded.</summary>
    public Guid? InventoryAccountId { get; set; }
    /// <summary>Dịch vụ (vận chuyển thuê, tư vấn…): không theo dõi kho, không có tài khoản kho / giá vốn; bán ghi doanh thu, mua ghi chi phí theo tài khoản khai ở đây (như Service ở SAP / Odoo, non-stock Item ở ERPNext). Dịch vụ đi qua đơn hàng → nghiệm thu → hóa đơn.</summary>
    public bool IsService { get; set; }
    /// <summary>Tài khoản doanh thu / chi phí mặc định của dịch vụ khi lập hóa đơn bán / mua (null = lấy theo vai trò SALES_REVENUE; mua phải khai).</summary>
    public Guid? RevenueAccountId { get; set; }
    public Guid? ExpenseAccountId { get; set; }
    /// <summary>Khoản thu hộ, phí nhà nước (phí bảo vệ môi trường nước thải, tiền dịch vụ môi trường rừng): không phải doanh thu, không chịu thuế GTGT, ghi Có tài khoản phải trả thu hộ.</summary>
    public bool IsPassThroughFee { get; set; }
    /// <summary>Tài khoản phải trả của khoản thu hộ; null = theo vai trò PASSTHROUGH_FEE_PAYABLE.</summary>
    public Guid? LiabilityAccountId { get; set; }
    /// <summary>Wood chips etc.: every receipt/issue line needs a dryness measurement to derive BDMT.</summary>
    public bool TracksDryness { get; set; }
    /// <summary>Hàng phải qua kiểm tra chất lượng (biên bản kiểm nghiệm đạt toàn bộ số lượng) trước khi ghi sổ phiếu nhập từ nhà cung cấp / khách trả lại.</summary>
    public bool RequiresQc { get; set; }
    /// <summary>Cách tính BDMT tạm cho phiếu xuất / chuyển kho chưa có chứng thư (vật tư theo dõi độ khô): bình quân độ khô của kho xuất lúc xuất (mặc định) hoặc độ khô công bố theo ngày.</summary>
    public IssueDrynessBasis IssueDrynessBasis { get; set; } = IssueDrynessBasis.WarehouseAverage;
    /// <summary>
    /// Đơn vị tính quy đổi cố định (ví dụ 1 tấn = 1000 kg, 1 thùng = 12 chai): sổ kho chỉ giữ số lượng theo đơn vị chính, số theo đơn vị quy đổi suy ra bằng
    /// <see cref="AltFactor"/>. Vật tư theo dõi độ khô (dăm gỗ) không dùng hệ số cố định: đơn vị quy đổi của nó là BDMT với hệ số theo độ khô đo tại từng thời điểm.
    /// </summary>
    public string? AltUnit { get; set; }
    /// <summary>Số đơn vị chính trong 1 đơn vị quy đổi.</summary>
    public decimal? AltFactor { get; set; }
    /// <summary>Giá bán mặc định (VND/đơn vị chính), thuế suất GTGT mặc định (%), tồn tối thiểu và số lượng đặt tối ưu (danh mục hàng hóa theo tệp phân tích ERP). Null = chưa khai báo.</summary>
    public decimal? SalePrice { get; set; }
    public decimal? DefaultVatRate { get; set; }
    public decimal? MinStock { get; set; }
    public decimal? ReorderQty { get; set; }
    /// <summary>Theo dõi lô: mỗi dòng nhập, xuất, chuyển kho ghi mã lô, ngày sản xuất, hạn dùng; tồn từng lô không âm. Chỉ đổi được khi vật tư chưa có nghiệp vụ kho.</summary>
    public bool TracksLot { get; set; }
    /// <summary>Theo dõi số sê-ri: mỗi đơn vị một số duy nhất, lưu lịch sử nhập, xuất, chuyển, trả lại. Chỉ đổi được khi vật tư chưa có nghiệp vụ kho.</summary>
    public bool TracksSerial { get; set; }
    /// <summary>Cách tính giá riêng của vật tư, thay cho phương pháp của kho. Chỉ nhận <see cref="CostingMethod.SpecificIdentification"/> cho vật tư theo dõi lô hoặc số sê-ri; null là theo kho.</summary>
    public CostingMethod? CostingMethod { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

/// <summary>The three issue-costing methods the business uses, each configured per warehouse.</summary>
public enum CostingMethod
{
    /// <summary>Nhập trước xuất trước.</summary>
    Fifo = 1,
    /// <summary>Bình quân gia quyền tức thời (sau mỗi lần nhập).</summary>
    MovingAverage = 2,
    /// <summary>Bình quân gia quyền cuối tháng: issues are valued by a month-end costing run.</summary>
    MonthlyAverage = 3,
    /// <summary>Thực tế đích danh: xuất theo giá của đúng lô, số sê-ri đã chọn. Khai trên vật tư theo dõi lô hoặc số sê-ri, không khai cho kho.</summary>
    SpecificIdentification = 4,
}

/// <summary>Dated costing method of a warehouse. Changes take effect only from the start of a fiscal year.</summary>
public sealed class CostingPolicy
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid WarehouseId { get; set; }
    public CostingMethod Method { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

public enum StockDocumentType { Receipt = 1, Issue = 2, Transfer = 3 }

public enum IssueDrynessBasis { WarehouseAverage = 1, DailyRate = 2 }

public enum StockDocumentStatus { Draft = 1, Posted = 4, Reversed = 5, Cancelled = 9 }

public sealed class StockDocument
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public StockDocumentType Type { get; set; }
    public Guid WarehouseId { get; set; }
    /// <summary>Destination warehouse for transfers.</summary>
    public Guid? ToWarehouseId { get; set; }
    public DateOnly DocumentDate { get; set; }
    public DateOnly PostingDate { get; set; }
    public string Description { get; set; } = "";
    public Guid? PartnerId { get; set; }
    public StockDocumentStatus Status { get; set; } = StockDocumentStatus.Draft;
    public Guid? VoucherId { get; set; }
    public Guid? ReversalVoucherId { get; set; }
    public Guid? ReversesDocumentId { get; set; }
    /// <summary>Biên bản kiểm kê đã sinh ra phiếu điều chỉnh này.</summary>
    public Guid? InventoryCountId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public Guid? PostedBy { get; set; }
    public DateTime? PostedAt { get; set; }
    public long RowVersion { get; set; }
    public List<StockDocumentLine> Lines { get; set; } = [];
}

public sealed class StockDocumentLine
{
    public Guid Id { get; set; }
    public Guid DocumentId { get; set; }
    public Guid CompanyId { get; set; }
    public int LineNo { get; set; }
    public Guid ItemId { get; set; }
    public decimal Quantity { get; set; }
    /// <summary>Receipt value (functional currency). Issues and transfers are valued by the costing engine.</summary>
    public decimal? Amount { get; set; }
    /// <summary>Counter account: supplier payable / goods-in-transit for receipts, expense / COGS for issues.</summary>
    public Guid? CounterAccountId { get; set; }
    public string? Description { get; set; }
    /// <summary>Purchase/sales order line this stock line fulfils.</summary>
    public Guid? OrderId { get; set; }
    public int? OrderLineNo { get; set; }
    /// <summary>Hàng bán trả lại: dòng hóa đơn bán gốc mà phiếu nhập này nhận lại (để đối chiếu phạm vi đã duyệt trả hàng).</summary>
    public Guid? SourceInvoiceId { get; set; }
    public int? SourceInvoiceLineNo { get; set; }
    /// <summary>Lô hoặc số sê-ri của dòng (JSON mảng <see cref="LotPick"/>), khi vật tư theo dõi lô, số sê-ri. Phiếu xuất, chuyển kho để trống thì lúc ghi sổ tự chọn lô theo hạn dùng gần nhất; vật tư theo số sê-ri phải ghi số sê-ri trước khi ghi sổ.</summary>
    public string? LotsJson { get; set; }
    /// <summary>Bộ phận nhận chi phí của dòng xuất (giá vốn, chi phí dùng, dở dang). Trống thì theo lệnh sản xuất, phiếu sửa chữa hoặc kho.</summary>
    public Guid? CostCenterId { get; set; }
}

/// <summary>Immutable quantity ledger row. Quantity is signed: + in, − out. Value lives in <see cref="StockValuation"/>.</summary>
public sealed class StockMovement
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid ItemId { get; set; }
    public Guid DocumentId { get; set; }
    public int LineNo { get; set; }
    public DateOnly MovementDate { get; set; }
    /// <summary>Strictly increasing per company: the processing order used by FIFO and moving average.</summary>
    public long Sequence { get; set; }
    public decimal Quantity { get; set; }
    public Guid? CounterAccountId { get; set; }
    public Guid? PartnerId { get; set; }
    /// <summary>Set on the mirror movement created when a stock document is reversed.</summary>
    public Guid? ReversesMovementId { get; set; }
    /// <summary>Dòng đảo phiếu xuất trả hàng về đúng các lớp FIFO đã lấy. Dòng đảo ghi trước bản Phase43 là false: hàng đã xếp cuối hàng đợi và các phiếu xuất sau đó đã tính giá theo thứ tự ấy.</summary>
    public bool RestoresLayers { get; set; }
    /// <summary>Bộ phận đã ghi cho dòng xuất lúc ghi sổ (dòng phiếu, lệnh, phiếu sửa chữa hoặc kho); tính giá cuối tháng ghi giá vốn theo bộ phận này.</summary>
    public Guid? CostCenterId { get; set; }
}

/// <summary>
/// Value of a movement (signed like the quantity). Append-only; a monthly costing run that is reversed voids
/// its valuations so the month can be recosted. At most one active valuation per movement.
/// </summary>
public sealed class StockValuation
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid MovementId { get; set; }
    public decimal Value { get; set; }
    public Guid? CostingRunId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? VoidedAt { get; set; }
}

/// <summary>
/// Value-only change of a receipt already in stock (purchase price difference between the posted receipt and the
/// supplier invoice). Shares the movement sequence so costing replays it in order. Immutable.
/// </summary>
public sealed class StockValueAdjustment
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid ItemId { get; set; }
    /// <summary>The receipt movement whose value is adjusted.</summary>
    public Guid TargetMovementId { get; set; }
    public long Sequence { get; set; }
    public DateOnly AdjustmentDate { get; set; }
    public decimal Value { get; set; }
    public Guid? SourceInvoiceId { get; set; }
    /// <summary>Lượng của phiếu nhập còn trong kho lúc ghi điều chỉnh, dùng khi gỡ điều chỉnh. Null ở dòng ghi trước bản Phase43 và ở dòng gỡ.</summary>
    public decimal? QuantityInStock { get; set; }
    public string Reason { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

/// <summary>
/// Phần chênh lệch giá trị của một dòng phiếu nhập (chi phí mua phân bổ, chênh giá hóa đơn mua, chiết khấu mua) thuộc hàng ĐÃ XUẤT lúc ghi điều chỉnh,
/// chia cho từng dòng phiếu xuất theo lượng đã lấy. Dùng cho báo cáo (sổ S35, phân tích tiêu thụ) và cho chi phí vật tư của lệnh sản xuất, phiếu sửa chữa: sổ cái giữ nguyên bút toán của chứng từ nguồn.
/// Chỉ ghi thêm; đảo chứng từ nguồn thì ghi dòng âm cùng nguồn. Có từ Phase70, các lần điều chỉnh trước đó không có dòng ở đây.
/// </summary>
public sealed class IssueCostAdjustment
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    /// <summary>Chứng từ nguồn của điều chỉnh: bảng phân bổ chi phí mua, hóa đơn mua, lần quyết toán chiết khấu (cùng khóa với <see cref="StockValueAdjustment.SourceInvoiceId"/>).</summary>
    public Guid SourceId { get; set; }
    public DateOnly AdjustmentDate { get; set; }
    public Guid ReceiptMovementId { get; set; }
    public Guid IssueMovementId { get; set; }
    public Guid IssueDocumentId { get; set; }
    public int IssueLineNo { get; set; }
    public Guid ItemId { get; set; }
    /// <summary>Lượng của phiếu nhập mà dòng xuất đã lấy, dùng làm trọng số chia.</summary>
    public decimal Quantity { get; set; }
    public decimal Amount { get; set; }
    /// <summary>
    /// Tài khoản sổ cái chứng từ nguồn đã ghi phần này: giá vốn (chênh giá hóa đơn mua, giá thành thực tế), tài khoản chiết khấu, hay tài khoản đã nhận hàng trên phiếu xuất
    /// (dở dang của lệnh sản xuất, chi phí sửa chữa) với chi phí mua phân bổ. Lệnh sản xuất, phiếu sửa chữa chỉ cộng dòng ghi vào đúng tài khoản đã nhận hàng của phiếu xuất,
    /// để thẻ giá thành khớp sổ cái. Null ở dòng ghi trước Phase74.
    /// </summary>
    public Guid? AccountId { get; set; }
    public string Reason { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

public enum CostingRunStatus { Active = 1, Reversed = 2 }

/// <summary>Month-end weighted-average costing of one warehouse and period, with the GL voucher it produced.</summary>
public sealed class CostingRun
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid PeriodId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public CostingRunStatus Status { get; set; } = CostingRunStatus.Active;
    /// <summary>Các kho chuyển hàng qua lại trong tháng được tính giá cùng lúc và hủy cùng lúc; null = kho tính riêng.</summary>
    public Guid? GroupId { get; set; }
    public Guid? VoucherId { get; set; }
    public string ResultJson { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? ReversedAt { get; set; }
    public Guid? ReversedBy { get; set; }
}
