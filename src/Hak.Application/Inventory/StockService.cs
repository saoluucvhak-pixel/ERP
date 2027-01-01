using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

/// <param name="Lots">Lô hoặc số sê-ri của dòng khi vật tư theo dõi lô, số sê-ri. Phiếu nhập bắt buộc; phiếu xuất, chuyển kho để trống thì tự chọn theo hạn dùng gần nhất khi ghi sổ.</param>
public sealed record StockLineInput(Guid ItemId, decimal Quantity, decimal? Amount = null, Guid? CounterAccountId = null, string? Description = null,
    Guid? OrderId = null, int? OrderLineNo = null, Guid? SourceInvoiceId = null, int? SourceInvoiceLineNo = null, IReadOnlyList<LotPick>? Lots = null, Guid? CostCenterId = null);

public sealed record StockDocumentInput(StockDocumentType Type, Guid WarehouseId, DateOnly DocumentDate, DateOnly PostingDate, string Description,
    IReadOnlyList<StockLineInput> Lines, Guid? ToWarehouseId = null, Guid? PartnerId = null);

/// <summary>Phần sửa được của vật tư / kho (mã là khóa ổn định, không sửa). Đơn vị tính chỉ áp cho vật tư.</summary>
public sealed record CatalogBasics(string Name, string? Unit, bool IsActive);

/// <summary>Value of one stock document line according to the stock ledger (absolute); null while a movement of the line is not costed yet.</summary>
public sealed record StockLineValueRow(int LineNo, decimal? Value);

public sealed record StockQuantityRow(Guid WarehouseId, string WarehouseCode, Guid ItemId, string ItemCode, string ItemName, string Unit, decimal ClosingQty);

public sealed record InventorySummaryRow(Guid WarehouseId, string WarehouseCode, Guid ItemId, string ItemCode, string ItemName, string Unit,
    decimal OpeningQty, decimal OpeningValue, decimal InQty, decimal InValue, decimal OutQty, decimal OutValue,
    decimal ClosingQty, decimal ClosingValue, decimal PendingOutQty, string? AccountCode = null, string? AccountName = null);

public sealed record StockCardRow(DateOnly Date, string DocumentNumber, string? Description, decimal InQty, decimal OutQty, decimal? Value,
    decimal BalanceQty, decimal? BalanceValue, Guid? DocumentId = null, int LineNo = 0,
    DateOnly DocumentDate = default, string? CounterAccount = null, decimal? UnitCost = null, decimal? InValue = null, decimal? OutValue = null);

/// <summary>Sổ chi tiết một vật tư ở một kho: tồn đầu, từng dòng, cộng nhập, xuất, tồn cuối. Giá trị tồn là null khi còn dòng xuất chưa tính giá (PendingRows > 0 trong kỳ hoặc trước kỳ).</summary>
public sealed record StockBook(string WarehouseCode, string WarehouseName, string ItemCode, string ItemName, string Unit, string? AccountCode, string? AccountName, DateOnly From, DateOnly To,
    decimal OpeningQty, decimal? OpeningValue, IReadOnlyList<StockCardRow> Rows, decimal InQty, decimal InValue, decimal OutQty, decimal OutValue, decimal ClosingQty, decimal? ClosingValue, int PendingRows);

/// <summary>Vì sao một dòng xuất có giá đó. FIFO: các lớp nhập đã dùng. Bình quân: cơ sở lượng và giá trị trước khi xuất (tháng: cả kỳ). Value null = chưa tính giá.
/// Rounding = giá trị ghi sổ − lượng × cơ sở giá trị ÷ cơ sở lượng.</summary>
public sealed record IssueCostExplanation(string DocumentNumber, int LineNo, string ItemCode, string Unit, string WarehouseCode, CostingMethod Method, decimal Quantity, decimal? Value,
    decimal BaseQuantity, decimal BaseValue, decimal? UnitCost, decimal Rounding, IReadOnlyList<IssueLayer> Layers, Guid? CostingRunId, Guid? VoucherId, string? VoucherNumber);
/// <summary>Phần chênh giá vào tồn kho của một kho. <c>Moved</c>: hàng đã chuyển từ kho nhập sang.</summary>
public sealed record PriceDifferenceStock(string WarehouseCode, decimal Quantity, decimal Amount, bool Moved);
/// <summary>Phần hàng của một phiếu nhập đã xuất hẳn đi đâu, theo tài khoản đối ứng.</summary>
/// <param name="Orders">Lệnh sản xuất đã nhận hàng qua nhóm này, kèm tình trạng: chênh lệch giá hóa đơn vào giá vốn nên giá thành của các lệnh không đổi.</param>
public sealed record IssueDestination(string? AccountCode, string Name, decimal Quantity, string? Orders = null);
public sealed record IssueLayer(string? ReceiptNumber, DateOnly? ReceiptDate, decimal Quantity, decimal Value);

/// <summary>Một mặt hàng ở kho nhập trước xuất trước có giá trị các lớp hàng khác giá trị sổ kho.</summary>
public sealed record FifoLayerDifference(string WarehouseCode, string ItemCode, decimal LayerValue, decimal BookValue);

/// <param name="PendingIssueQty">Tổng số lượng xuất chờ tính giá (cộng nhiều vật tư, có thể khác đơn vị): chỉ để tương thích, xem <paramref name="PendingIssueLines"/>.</param>
/// <param name="UnpostedCostingValue">Phần giá trị kho đã giảm theo lần tính giá bình quân cuối tháng mà bút toán (ghi ngày cuối kỳ) chưa có hiệu lực ở ngày xem: chênh do thời điểm, không phải sai.</param>
/// <param name="PendingIssueLines">Số dòng phiếu xuất chưa có giá vốn.</param>
public sealed record InventoryReconcileRow(Guid AccountId, string AccountCode, decimal StockValue, decimal LedgerBalance, decimal Difference, decimal PendingIssueQty, decimal UnpostedCostingValue = 0, int PendingIssueLines = 0);

/// <summary>Một dòng phiếu xuất chưa có giá vốn (kho bình quân cuối tháng chưa tính giá).</summary>
public sealed record PendingIssueLine(Guid DocumentId, string DocumentNumber, int LineNo, DateOnly MovementDate, Guid WarehouseId, string ItemCode, string Unit, decimal Quantity);

/// <summary>
/// Inventory (master prompt §15): stock documents, the immutable quantity ledger, issue costing by the warehouse's
/// method (FIFO / moving average at posting time; monthly average by a month-end run) and the GL entries.
/// Stock documents are posted in strict date order per warehouse/item, so FIFO layers and running averages are
/// never rewritten after the fact; a correction is a reversal or a new document.
/// </summary>
public sealed partial class StockService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string StockSource = "HAK.STOCK";
    public const string CostingSource = "HAK.COSTING";

    // ------------------------------------------------------------------ catalog & policy

    public async Task<Warehouse> CreateWarehouseAsync(SessionContext ctx, string code, string name)
    {
        ctx.Require(Permissions.CatalogManage);
        return await db.InTransactionAsync(async () =>
        {
            if (await db.Warehouses.AnyAsync(w => w.CompanyId == ctx.CompanyId && w.Code == code))
                throw new DomainException(ErrorCodes.DuplicateCode, $"Mã kho {code} đã tồn tại.");
            var w = new Warehouse { Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, Name = name, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
            db.Warehouses.Add(w);
            await audit.AppendAsync(ctx.CompanyId, ctx, "warehouse.create", "warehouse", w.Id.ToString(), new { code, name });
            await db.SaveChangesAsync();
            return w;
        });
    }

    /// <summary>Đặt bộ phận mặc định của phiếu xuất ở kho này (anh duyệt 30/12/2026). Chỉ áp cho phiếu ghi sổ sau đó; phiếu đã ghi sổ giữ nguyên.</summary>
    public async Task SetWarehouseCostCenterAsync(SessionContext ctx, Guid id, Guid? costCenterId)
    {
        ctx.Require(Permissions.CatalogManage);
        await db.InTransactionAsync(async () =>
        {
            var w = await db.Warehouses.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Kho không tồn tại.");
            await Management.CostCenterService.RequireActiveAsync(db, ctx.CompanyId, [costCenterId]);
            var before = w.CostCenterId;
            w.CostCenterId = costCenterId;
            await audit.AppendAsync(ctx.CompanyId, ctx, "warehouse.cost_center", "warehouse", w.Id.ToString(), new { w.Code, before, after = costCenterId });
            await db.SaveChangesAsync();
            return w;
        });
    }

    /// <summary>Đổi tên, ngừng dùng hoặc dùng lại kho. <paramref name="seen"/> là giá trị người dùng đang xem: đã bị người khác đổi thì từ chối, không ghi đè.</summary>
    public async Task<Warehouse> UpdateWarehouseAsync(SessionContext ctx, Guid id, CatalogBasics seen, CatalogBasics next)
    {
        ctx.Require(Permissions.CatalogManage);
        if (string.IsNullOrWhiteSpace(next.Name)) throw new DomainException(ErrorCodes.ValidationFailed, "Tên kho bắt buộc.");
        return await db.InTransactionAsync(async () =>
        {
            var w = await db.Warehouses.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Kho không tồn tại.");
            RequireUnchanged(seen, new(w.Name, null, w.IsActive), $"Kho {w.Code}");
            if (w.IsActive && !next.IsActive)
            {
                var left = (await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.WarehouseId == id).Select(m => new { m.ItemId, m.Quantity }).ToListAsync())
                    .GroupBy(m => m.ItemId).Count(g => g.Sum(m => m.Quantity) != 0);
                if (left > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Kho {w.Code} còn tồn {left} mặt hàng; điều chuyển hoặc xuất hết trước khi ngừng dùng.");
                if (await db.StockDocuments.AnyAsync(d => d.CompanyId == ctx.CompanyId && d.Status == StockDocumentStatus.Draft && (d.WarehouseId == id || d.ToWarehouseId == id)))
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Kho {w.Code} còn phiếu kho nháp; ghi sổ hoặc hủy trước khi ngừng dùng.");
            }
            w.Name = next.Name.Trim(); w.IsActive = next.IsActive;
            await audit.AppendAsync(ctx.CompanyId, ctx, "warehouse.update", "warehouse", w.Id.ToString(), new { w.Code, before = seen, after = new { w.Name, w.IsActive } });
            await db.SaveChangesAsync();
            return w;
        });
    }

    /// <summary>
    /// Đổi tên, đơn vị tính, ngừng dùng hoặc dùng lại vật tư; ID và mã giữ nguyên nên lịch sử không đứt. Đơn vị tính không đổi được khi đã có chứng từ (số lượng cũ sẽ sai nghĩa);
    /// không ngừng dùng khi còn tồn hoặc còn chứng từ mở, vì sau đó không lập được phiếu để xử lý phần còn lại.
    /// </summary>
    public async Task<Item> UpdateItemAsync(SessionContext ctx, Guid id, CatalogBasics seen, CatalogBasics next)
    {
        ctx.Require(Permissions.CatalogManage);
        if (string.IsNullOrWhiteSpace(next.Name) || string.IsNullOrWhiteSpace(next.Unit)) throw new DomainException(ErrorCodes.ValidationFailed, "Tên và đơn vị tính bắt buộc.");
        return await db.InTransactionAsync(async () =>
        {
            var i = await db.Items.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư không tồn tại.");
            RequireUnchanged(seen, new(i.Name, i.Unit, i.IsActive), $"Vật tư {i.Code}");
            var unit = next.Unit.Trim();
            if (unit != i.Unit) unit = await Hak.Application.Setup.UnitService.RequireAsync(db, ctx.CompanyId, unit);
            if (unit != i.Unit)
            {
                if (await db.StockDocumentLines.AnyAsync(l => l.ItemId == id) || await db.TradeOrderLines.AnyAsync(l => l.ItemId == id) || await db.CommercialInvoiceLines.AnyAsync(l => l.ItemId == id)
                    || await db.ContractLines.AnyAsync(l => l.ItemId == id))
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Vật tư {i.Code} đã có chứng từ theo đơn vị {i.Unit}, không đổi được đơn vị tính. Khai đơn vị quy đổi, hoặc lập mã mới.");
                if (string.Equals(unit, i.AltUnit, StringComparison.OrdinalIgnoreCase)) throw new DomainException(ErrorCodes.ValidationFailed, "Đơn vị chính phải khác đơn vị quy đổi.");
            }
            if (i.IsActive && !next.IsActive)
            {
                var onHand = (await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.ItemId == id).Select(m => m.Quantity).ToListAsync()).Sum();
                if (onHand != 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Vật tư {i.Code} còn tồn {onHand.Vn()} {i.Unit}; xuất hết trước khi ngừng dùng.");
                if (await (from l in db.StockDocumentLines join d in db.StockDocuments on l.DocumentId equals d.Id where l.ItemId == id && d.Status == StockDocumentStatus.Draft select l.Id).AnyAsync()
                    || await (from l in db.TradeOrderLines join o in db.TradeOrders on l.OrderId equals o.Id
                              where l.ItemId == id && (o.Status == Domain.Trade.OrderStatus.Draft || o.Status == Domain.Trade.OrderStatus.Confirmed) select l.Id).AnyAsync())
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Vật tư {i.Code} còn phiếu kho nháp hoặc đơn hàng chưa đóng; xử lý xong mới ngừng dùng.");
            }
            i.Name = next.Name.Trim(); i.Unit = unit; i.IsActive = next.IsActive;
            await audit.AppendAsync(ctx.CompanyId, ctx, "item.update", "item", i.Id.ToString(), new { i.Code, before = seen, after = new { i.Name, i.Unit, i.IsActive } });
            await db.SaveChangesAsync();
            return i;
        });
    }

    private static void RequireUnchanged(CatalogBasics seen, CatalogBasics current, string what)
    {
        if (seen != current) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"{what} đã được người khác thay đổi. Vui lòng tải lại rồi sửa.");
    }

    public async Task<Item> CreateItemAsync(SessionContext ctx, string code, string name, string unit, string inventoryAccountCode, bool tracksDryness = false)
    {
        ctx.Require(Permissions.CatalogManage);
        return await db.InTransactionAsync(async () =>
        {
            if (await db.Items.AnyAsync(i => i.CompanyId == ctx.CompanyId && i.Code == code))
                throw new DomainException(ErrorCodes.DuplicateCode, $"Mã vật tư {code} đã tồn tại.");
            var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.CompanyId == ctx.CompanyId && a.Code == inventoryAccountCode)
                      ?? throw new DomainException(ErrorCodes.AccountNotFound, $"Tài khoản {inventoryAccountCode} không tồn tại.");
            if (!acc.IsPostable || acc.CashKind != CashKind.None || acc.OpenItemNature != OpenItemNature.None || acc.RequiresPartner)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Tài khoản {acc.Code} không dùng làm tài khoản hàng tồn kho (phải là TK chi tiết, không phải tiền/công nợ).");
            unit = await Hak.Application.Setup.UnitService.RequireAsync(db, ctx.CompanyId, unit);
            var item = new Item { Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, Name = name, Unit = unit, InventoryAccountId = acc.Id, TracksDryness = tracksDryness, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
            db.Items.Add(item);
            await audit.AppendAsync(ctx.CompanyId, ctx, "item.create", "item", item.Id.ToString(), new { code, name, unit, inventoryAccountCode, tracksDryness });
            await db.SaveChangesAsync();
            return item;
        });
    }

    /// <summary>
    /// Dịch vụ (vận chuyển thuê, tư vấn…): không theo dõi kho. Khai tài khoản doanh thu (khi bán) và / hoặc tài khoản chi phí (khi mua) mặc định; bỏ trống thì bán lấy theo vai trò SALES_REVENUE,
    /// mua phải chọn tài khoản chi phí khi lập hóa đơn.
    /// </summary>
    public async Task<Item> CreateServiceItemAsync(SessionContext ctx, string code, string name, string unit, string? revenueAccountCode, string? expenseAccountCode, bool isPassThroughFee = false, string? liabilityAccountCode = null)
    {
        ctx.Require(Permissions.CatalogManage);
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(unit)) throw new DomainException(ErrorCodes.ValidationFailed, "Mã, tên và đơn vị tính của dịch vụ bắt buộc.");
        if (isPassThroughFee && (!string.IsNullOrWhiteSpace(revenueAccountCode) || !string.IsNullOrWhiteSpace(expenseAccountCode)))
            throw new DomainException(ErrorCodes.ValidationFailed, "Khoản thu hộ không ghi doanh thu, chi phí; chỉ khai tài khoản phải trả thu hộ.");
        if (!isPassThroughFee && !string.IsNullOrWhiteSpace(liabilityAccountCode))
            throw new DomainException(ErrorCodes.ValidationFailed, "Tài khoản phải trả thu hộ chỉ khai cho khoản thu hộ.");
        return await db.InTransactionAsync(async () =>
        {
            if (await db.Items.AnyAsync(i => i.CompanyId == ctx.CompanyId && i.Code == code))
                throw new DomainException(ErrorCodes.DuplicateCode, $"Mã {code} đã tồn tại.");
            async Task<Guid?> Acc(string? c, string what)
            {
                if (string.IsNullOrWhiteSpace(c)) return null;
                var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == ctx.CompanyId && x.Code == c) ?? throw new DomainException(ErrorCodes.AccountNotFound, $"Tài khoản {c} không tồn tại.");
                if (!a.IsPostable || !a.IsActive || a.CashKind != CashKind.None || a.OpenItemNature != OpenItemNature.None || a.RequiresPartner)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Tài khoản {a.Code} không dùng làm tài khoản {what} (phải là TK chi tiết đang dùng, không phải tiền / công nợ).");
                return a.Id;
            }
            unit = await Hak.Application.Setup.UnitService.RequireAsync(db, ctx.CompanyId, unit);
            var item = new Item { Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code.Trim(), Name = name.Trim(), Unit = unit, IsService = true,
                RevenueAccountId = await Acc(revenueAccountCode, "doanh thu"), ExpenseAccountId = await Acc(expenseAccountCode, "chi phí"),
                IsPassThroughFee = isPassThroughFee, LiabilityAccountId = await Acc(liabilityAccountCode, "phải trả thu hộ"), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
            db.Items.Add(item);
            await audit.AppendAsync(ctx.CompanyId, ctx, "item.create_service", "item", item.Id.ToString(), new { code, name, unit, revenueAccountCode, expenseAccountCode, isPassThroughFee, liabilityAccountCode });
            await db.SaveChangesAsync();
            return item;
        });
    }

    /// <summary>Giá bán, thuế suất GTGT mặc định, tồn tối thiểu, số lượng đặt tối ưu của vật tư (danh mục hàng hóa theo tệp phân tích ERP).</summary>
    /// <summary>
    /// Khai báo hoặc xóa đơn vị tính quy đổi cố định của vật tư (1 đơn vị quy đổi = <paramref name="factor"/> đơn vị chính). Không dùng cho vật tư theo dõi độ khô:
    /// đơn vị quy đổi của dăm gỗ là BDMT, hệ số theo độ khô đo tại từng thời điểm (DrynessService). Số lượng trên sổ kho luôn giữ theo đơn vị chính.
    /// </summary>
    public async Task<Item> SetItemAltUnitAsync(SessionContext ctx, Guid itemId, string? altUnit, decimal? factor)
    {
        ctx.Require(Permissions.CatalogManage);
        var clear = string.IsNullOrWhiteSpace(altUnit) && factor is null;
        if (!clear)
        {
            if (string.IsNullOrWhiteSpace(altUnit) || factor is null) throw new DomainException(ErrorCodes.ValidationFailed, "Đơn vị quy đổi cần có cả tên đơn vị và hệ số.");
            if (altUnit.Trim().Length > 20) throw new DomainException(ErrorCodes.ValidationFailed, "Tên đơn vị quy đổi tối đa 20 ký tự.");
            if (factor <= 0 || !MoneyMath.HasAtMostDecimals(factor.Value, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Hệ số quy đổi phải lớn hơn 0 (tối đa 4 chữ số thập phân).");
        }
        return await db.InTransactionAsync(async () =>
        {
            var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == ctx.CompanyId)
                       ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư không tồn tại.");
            if (!clear && item.TracksDryness) throw new DomainException(ErrorCodes.ValidationFailed, $"{item.Code} theo dõi độ khô: đơn vị quy đổi là BDMT theo độ khô từng thời điểm, không khai báo hệ số cố định.");
            if (!clear && string.Equals(altUnit!.Trim(), item.Unit, StringComparison.OrdinalIgnoreCase)) throw new DomainException(ErrorCodes.ValidationFailed, "Đơn vị quy đổi phải khác đơn vị chính.");
            var old = new { item.AltUnit, item.AltFactor };
            var alt = clear ? null : await Hak.Application.Setup.UnitService.RequireAsync(db, ctx.CompanyId, altUnit!, "Đơn vị quy đổi");
            if (alt is not null && string.Equals(alt, item.Unit, StringComparison.OrdinalIgnoreCase)) throw new DomainException(ErrorCodes.ValidationFailed, "Đơn vị quy đổi phải khác đơn vị chính.");
            item.AltUnit = alt; item.AltFactor = clear ? null : factor;
            await audit.AppendAsync(ctx.CompanyId, ctx, "item.alt_unit", "item", item.Id.ToString(), new { old, item.AltUnit, item.AltFactor });
            await db.SaveChangesAsync();
            return item;
        });
    }

    public async Task<Item> UpdateItemCommercialAsync(SessionContext ctx, Guid itemId, decimal? salePrice, decimal? defaultVatRate, decimal? minStock, decimal? reorderQty)
    {
        ctx.Require(Permissions.CatalogManage);
        if (salePrice is < 0 || minStock is < 0 || reorderQty is < 0) throw new DomainException(ErrorCodes.ValidationFailed, "Giá bán, tồn tối thiểu và số lượng đặt không được âm.");
        if (defaultVatRate is < 0 or > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Thuế suất GTGT từ 0 đến 100%.");
        return await db.InTransactionAsync(async () =>
        {
            var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == ctx.CompanyId)
                       ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư không tồn tại.");
            var old = new { item.SalePrice, item.DefaultVatRate, item.MinStock, item.ReorderQty };
            item.SalePrice = salePrice; item.DefaultVatRate = defaultVatRate; item.MinStock = minStock; item.ReorderQty = reorderQty;
            await audit.AppendAsync(ctx.CompanyId, ctx, "item.update_commercial", "item", item.Id.ToString(), new { old, salePrice, defaultVatRate, minStock, reorderQty });
            await db.SaveChangesAsync();
            return item;
        });
    }

    /// <summary>
    /// Sets the warehouse costing method from <paramref name="effectiveFrom"/>, which must be the first day of a fiscal
    /// year with no stock movement on or after it (consistency principle: no retroactive change of method).
    /// Sang FIFO khi kho đã có hàng thì lớp dựng lại phải bằng sổ kho, và sổ kho bằng sổ cái (<see cref="RequireFifoMatchesBooksAsync"/>).
    /// </summary>
    public async Task<CostingPolicy> SetCostingPolicyAsync(SessionContext ctx, Guid warehouseId, CostingMethod method, DateOnly effectiveFrom, string note)
    {
        ctx.Require(Permissions.ConfigManage);
        if (string.IsNullOrWhiteSpace(note)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi căn cứ/quyết định áp dụng phương pháp tính giá.");
        if (method == CostingMethod.SpecificIdentification || !Enum.IsDefined(method))
            throw new DomainException(ErrorCodes.ValidationFailed, "Kho chỉ chọn nhập trước xuất trước, bình quân tức thời hoặc bình quân cuối tháng. Thực tế đích danh khai trên từng vật tư theo dõi lô, số sê-ri.");
        return await db.InTransactionAsync(async () =>
        {
            await LoadWarehouseAsync(ctx, warehouseId);
            if (!await db.FiscalYears.AnyAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate == effectiveFrom))
                throw new DomainException(ErrorCodes.ValidationFailed, "Phương pháp tính giá chỉ được áp dụng/thay đổi từ ngày đầu một năm tài chính.");
            if (await db.StockMovements.AnyAsync(m => m.CompanyId == ctx.CompanyId && m.WarehouseId == warehouseId && m.MovementDate >= effectiveFrom))
                throw new DomainException(ErrorCodes.ValidationFailed, "Kho đã có nghiệp vụ từ ngày hiệu lực; không được đổi phương pháp hồi tố.");
            if (await db.CostingPolicies.AnyAsync(p => p.CompanyId == ctx.CompanyId && p.WarehouseId == warehouseId && p.EffectiveFrom == effectiveFrom))
                throw new DomainException(ErrorCodes.DuplicateCode, "Đã có phương pháp tính giá cho kho từ ngày này.");
            if (method == CostingMethod.Fifo) await RequireFifoMatchesBooksAsync(ctx.CompanyId, warehouseId, effectiveFrom);
            var p = new CostingPolicy { Id = Ids.New(), CompanyId = ctx.CompanyId, WarehouseId = warehouseId, Method = method, EffectiveFrom = effectiveFrom, Note = note, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
            db.CostingPolicies.Add(p);
            await audit.AppendAsync(ctx.CompanyId, ctx, "costing_policy.set", "warehouse", warehouseId.ToString(), new { method, effectiveFrom, note });
            await db.SaveChangesAsync();
            return p;
        });
    }

    /// <summary>
    /// Kho đã xuất theo bình quân thì lịch sử không chia được thành lớp FIFO đúng giá trị sổ: xuất tiếp sẽ lấy giá của lớp dựng lại và làm tồn kho dư hoặc âm giá trị.
    /// Chặn và nêu số của từng mặt hàng; không tự gộp tồn cuối kỳ thành một lớp, vì đó là chính sách giá vốn của công ty.
    /// </summary>
    private async Task RequireFifoMatchesBooksAsync(Guid companyId, Guid warehouseId, DateOnly effectiveFrom)
    {
        var moves = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.WarehouseId == warehouseId).OrderBy(m => m.Sequence).ToListAsync();
        if (moves.Count == 0) return;
        var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId));
        var values = await ActiveValuesAsync(moves.Select(m => m.Id).ToList());
        if (moves.Any(m => !values.ContainsKey(m.Id)))
            throw new DomainException(ErrorCodes.CostingPending, "Kho còn phiếu xuất chưa tính giá; tính giá xuất kho hết các kỳ cũ rồi mới chuyển sang nhập trước xuất trước.");
        var ids = moves.Select(m => m.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var wrong = new List<string>();
        foreach (var g in moves.GroupBy(m => m.ItemId).Where(g => !Specific(items[g.Key])).OrderBy(g => items[g.Key].Code, StringComparer.Ordinal))
        {
            var costed = await CostedHistoryAsync(companyId, warehouseId, g.Key, g.ToList(), values);
            var (layers, book) = (CostingCalculator.FifoLayerValue(costed, dp), costed.Sum(m => m.Value ?? 0));
            if (layers != book) wrong.Add($"{items[g.Key].Code}: lớp FIFO {layers.Vn()}, sổ kho {book.Vn()}");
        }
        if (wrong.Count > 0) throw FifoMismatch($"{string.Join("; ", wrong.Take(10))}{(wrong.Count > 10 ? $" và {wrong.Count - 10} mặt hàng khác" : "")}");
        var accounts = items.Values.Select(i => i.InventoryAccountId).ToHashSet();
        var ledger = (await ReconcileCoreAsync(companyId, effectiveFrom.AddDays(-1))).Where(r => accounts.Contains(r.AccountId) && r.Difference != 0).ToList();
        if (ledger.Count > 0)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Sổ kho và sổ cái chưa khớp đến ngày {effectiveFrom.AddDays(-1).Vn()}: {string.Join("; ", ledger.Select(r => $"TK {r.AccountCode} sổ kho {r.StockValue.Vn()}, sổ cái {r.LedgerBalance.Vn()}"))}. Xử lý chênh lệch trước khi đổi phương pháp tính giá.");
    }

    /// <summary>
    /// Kho đang dùng nhập trước xuất trước tại <paramref name="asOf"/>: giá trị các lớp hàng còn lại dựng từ lịch sử so với giá trị sổ kho, chỉ trả mặt hàng lệch. Chỉ đọc.
    /// </summary>
    internal async Task<IReadOnlyList<FifoLayerDifference>> FifoDifferencesAsync(Guid companyId, DateOnly asOf)
    {
        var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId));
        var policies = await db.CostingPolicies.AsNoTracking().Where(p => p.CompanyId == companyId && p.EffectiveFrom <= asOf).ToListAsync();
        var fifo = policies.GroupBy(p => p.WarehouseId).Where(g => g.MaxBy(p => p.EffectiveFrom)!.Method == CostingMethod.Fifo).Select(g => g.Key).ToList();
        var result = new List<FifoLayerDifference>();
        foreach (var wh in await db.Warehouses.AsNoTracking().Where(w => fifo.Contains(w.Id)).OrderBy(w => w.Code).ToListAsync())
        {
            var moves = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.WarehouseId == wh.Id && m.MovementDate <= asOf).OrderBy(m => m.Sequence).ToListAsync();
            var values = await ActiveValuesAsync(moves.Select(m => m.Id).ToList());
            var ids = moves.Select(m => m.ItemId).Distinct().ToList();
            var codes = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Code);
            var specific = (await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id) && i.CostingMethod == CostingMethod.SpecificIdentification).Select(i => i.Id).ToListAsync()).ToHashSet();
            foreach (var g in moves.GroupBy(m => m.ItemId).Where(g => !specific.Contains(g.Key) && g.All(m => values.ContainsKey(m.Id))).OrderBy(g => codes[g.Key], StringComparer.Ordinal))
            {
                var costed = await CostedHistoryAsync(companyId, wh.Id, g.Key, g.ToList(), values, asOf);
                var (layers, book) = (CostingCalculator.FifoLayerValue(costed, dp), costed.Sum(m => m.Value ?? 0));
                if (layers != book) result.Add(new(wh.Code, codes[g.Key], layers, book));
            }
        }
        return result;
    }

    private static DomainException FifoMismatch(string detail)
        => new(ErrorCodes.ValidationFailed, $"Lớp hàng nhập trước xuất trước dựng lại từ lịch sử không bằng giá trị đang ghi sổ, vì kho đã từng xuất theo bình quân ({detail}). Xuất tiếp sẽ làm lệch tồn kho. Lập kho mới dùng nhập trước xuất trước rồi chuyển hàng tồn sang vào ngày cuối năm cũ: giá trị sổ đi theo hàng thành lớp đầu tiên.");

    public async Task<CostingMethod> MethodForAsync(Guid companyId, Guid warehouseId, DateOnly date)
        => (await db.CostingPolicies.AsNoTracking().Where(p => p.CompanyId == companyId && p.WarehouseId == warehouseId && p.EffectiveFrom <= date)
               .OrderByDescending(p => p.EffectiveFrom).FirstOrDefaultAsync())?.Method
           ?? throw new DomainException(ErrorCodes.CostingPolicyMissing, $"Kho chưa được thiết lập phương pháp tính giá xuất kho tại ngày {date.Vn()}. Khai ở Danh mục, tab Kho, vật tư.");

    // ------------------------------------------------------------------ documents

    public async Task<StockDocument> CreateDocumentAsync(SessionContext ctx, StockDocumentInput input)
    {
        ctx.Require(Permissions.StockDocument);
        return await db.InTransactionAsync(async () =>
        {
            var fy = await ValidateInputAsync(ctx, input, null);
            var prefix = input.Type switch { StockDocumentType.Receipt => "PN", StockDocumentType.Issue => "PX", _ => "DC" };
            var doc = new StockDocument
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Number = await NextNumberAsync(ctx.CompanyId, fy, prefix), Type = input.Type,
                CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1,
            };
            ApplyInput(doc, input);
            db.StockDocuments.Add(doc);
            await audit.AppendAsync(ctx.CompanyId, ctx, "stock.create", "stock_document", doc.Id.ToString(), new { doc.Number, doc.Type, lines = doc.Lines.Count });
            await db.SaveChangesAsync();
            return doc;
        });
    }

    /// <summary>
    /// Phiếu kho nghi trùng với nội dung sắp lưu: cùng loại, kho, đối tượng, cùng mặt hàng, ngày hạch toán cách nhau không quá <see cref="VoucherSuspects.Days"/> ngày.
    /// Phiếu nhập có giá trị thì so tổng giá trị; phiếu xuất, chuyển kho, nhập chờ hóa đơn chưa có tiền nên so số lượng từng mặt hàng. Chỉ để nhắc, không chặn.
    /// </summary>
    public async Task<IReadOnlyList<DocumentSuspect>> SuspectsAsync(SessionContext ctx, StockDocumentInput input, Guid? excludeId = null)
    {
        ctx.Require(Permissions.StockDocument);
        if (input.Lines.Count == 0 || input.PostingDate == default) return [];   // chưa có ngày thì chưa có gì để so
        var (from, to) = (input.PostingDate.AddDays(-VoucherSuspects.Days), input.PostingDate.AddDays(VoucherSuspects.Days));
        var near = await db.StockDocuments.AsNoTracking().Include(d => d.Lines)
            .Where(d => d.CompanyId == ctx.CompanyId && d.Type == input.Type && d.WarehouseId == input.WarehouseId && d.ToWarehouseId == input.ToWarehouseId && d.PartnerId == input.PartnerId
                && d.PostingDate >= from && d.PostingDate <= to && (d.Status == StockDocumentStatus.Draft || d.Status == StockDocumentStatus.Posted) && d.ReversesDocumentId == null && d.Id != excludeId)
            .ToListAsync();
        var value = input.Lines.Sum(l => l.Amount ?? 0);
        var items = input.Lines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        bool Same(StockDocument d)
        {
            var other = d.Lines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
            return other.Count == items.Count && d.Lines.Sum(l => l.Amount ?? 0) == value && items.All(i => other.TryGetValue(i.Key, out var q) && (value != 0 || q == i.Value));
        }
        return near.Where(Same).OrderBy(d => Math.Abs(d.PostingDate.DayNumber - input.PostingDate.DayNumber)).ThenBy(d => d.Number).Take(VoucherSuspects.Max)
            .Select(d => new DocumentSuspect(d.Id, d.Number, d.PostingDate, d.Description, d.Status.ToString(), value == 0 ? null : value)).ToList();
    }

    /// <summary>
    /// Sửa phiếu kho nháp đúng ID và số phiếu; hạn mức đơn hàng tính theo chênh lệch vì loại chính phiếu này ra. Phiếu do phân hệ khác lập, hoặc đang làm nguồn cho hóa đơn nháp,
    /// phải sửa ở nơi lập. Người sửa thành người lập để kiểm soát hai người không bị lách.
    /// </summary>
    public async Task<StockDocument> UpdateDraftAsync(SessionContext ctx, Guid documentId, long expectedRowVersion, StockDocumentInput input)
    {
        ctx.Require(Permissions.StockDocument);
        return await db.InTransactionAsync(async () =>
        {
            var doc = await db.StockDocuments.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == documentId && d.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu kho không tồn tại.");
            RowVersionCheck.Require(expectedRowVersion, doc.RowVersion, $"Phiếu {doc.Number}");
            if (doc.Status != StockDocumentStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} không còn là nháp; phiếu đã ghi sổ thì đảo rồi lập lại.");
            if (input.Type != doc.Type) throw new DomainException(ErrorCodes.ValidationFailed, "Không đổi được loại phiếu kho; hãy hủy và lập phiếu mới.");
            await EnsureEditableAsync(doc, input);
            var fy = await ValidateInputAsync(ctx, input, doc.Id);
            if (doc.PostingDate < fy.StartDate || doc.PostingDate > fy.EndDate)
                throw new DomainException(ErrorCodes.ValidationFailed, "Không chuyển phiếu sang năm tài chính khác (số phiếu theo năm).");
            var before = Snapshot(doc);
            doc.CreatedBy = ctx.UserId;
            db.StockDocumentLines.RemoveRange(doc.Lines);
            ApplyInput(doc, input);
            db.StockDocumentLines.AddRange(doc.Lines);
            doc.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "stock.update", "stock_document", doc.Id.ToString(), new { doc.Number, before, after = Snapshot(doc) }, doc.RowVersion);
            await db.SaveChangesAsync();
            return doc;
        });
    }

    /// <summary>
    /// Đổi số lượng một dòng của phiếu trả hàng còn nháp, do hóa đơn trả hàng nháp gắn với phiếu gọi (người dùng sửa hóa đơn, phiếu đổi theo). Dòng đã đo độ khô hoặc đã kiểm nghiệm thì không đổi được.
    /// Giới hạn "không trả quá số đã bán, đã mua" do bên gọi kiểm tra trong cùng giao dịch.
    /// </summary>
    internal async Task ChangeReturnQuantityAsync(SessionContext ctx, Guid documentId, int lineNo, decimal quantity, decimal? amount)
    {
        var doc = await db.StockDocuments.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == documentId && d.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu kho trả hàng không tồn tại.");
        var line = doc.Lines.FirstOrDefault(l => l.LineNo == lineNo && l.SourceInvoiceId is not null) ?? throw new DomainException(ErrorCodes.ValidationFailed, $"Phiếu {doc.Number} không lập từ hóa đơn gốc; đổi số lượng trên phiếu.");
        if (doc.Status != StockDocumentStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} không còn là nháp; số lượng trả phải bằng số trên phiếu.");
        if (quantity <= 0 || !MoneyMath.HasAtMostDecimals(quantity, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng trả lại phải lớn hơn 0, tối đa 4 chữ số thập phân.");
        if (await db.StockMeasurements.AnyAsync(m => m.DocumentId == doc.Id && m.LineNo == lineNo && m.SupersededAt == null)
            || await (from l in db.GoodsInspectionLines join i in db.GoodsInspections on l.InspectionId equals i.Id where i.StockDocumentId == doc.Id && l.StockLineNo == lineNo && !i.IsCancelled select l.Id).AnyAsync())
            throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} dòng {lineNo} đã đo độ khô hoặc đã kiểm nghiệm theo số lượng cũ; hủy hóa đơn và phiếu rồi lập lại.");
        // T11: phiếu trả tự lập có lô của chứng từ gốc; một lô thì đổi theo số lượng mới, nhiều lô thì không biết bớt lô nào nên lập lại.
        if (LotsOf(line.LotsJson) is { Count: > 0 } lots)
        {
            if (lots.Count > 1) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} dòng {lineNo} ghi nhiều lô, số sê-ri; hủy hóa đơn và phiếu rồi lập lại với số lượng mới.");
            if (await db.Items.AsNoTracking().AnyAsync(i => i.Id == line.ItemId && i.TracksSerial) && quantity != lots[0].Quantity)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} dòng {lineNo}: mỗi số sê-ri là một đơn vị; hủy hóa đơn và phiếu rồi lập lại.");
        }
        var before = Snapshot(doc);
        line.Quantity = quantity;
        if (amount is not null) line.Amount = amount;
        if (LotsOf(line.LotsJson) is [var only]) line.LotsJson = LotsJsonOf([only with { Quantity = quantity }]);
        doc.CreatedBy = ctx.UserId;
        doc.RowVersion++;
        await audit.AppendAsync(ctx.CompanyId, ctx, "stock.update", "stock_document", doc.Id.ToString(), new { doc.Number, before, after = Snapshot(doc), by = "invoice.adjustment.update" }, doc.RowVersion);
        await db.SaveChangesAsync();
    }

    private static object Snapshot(StockDocument d) => new
    {
        d.WarehouseId, d.ToWarehouseId, d.DocumentDate, d.PostingDate, d.PartnerId, d.Description,
        lines = d.Lines.OrderBy(l => l.LineNo).Select(l => new { l.LineNo, l.ItemId, l.Quantity, l.Amount, l.CounterAccountId, l.OrderId, l.OrderLineNo, l.LotsJson }).ToList(),
    };

    /// <summary>Phụ thuộc của phiếu nháp: chứng từ khác đang dựa vào phiếu thì chỉ sửa được phần không làm lệch chứng từ đó.</summary>
    private async Task EnsureEditableAsync(StockDocument doc, StockDocumentInput input)
    {
        DomainException Blocked(string why) => new(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} {why}");
        if (doc.InventoryCountId is not null) throw Blocked("lập từ biên bản kiểm kê nên không sửa riêng; hủy phiếu rồi lập lại phiếu điều chỉnh từ biên bản.");
        if (await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                   where l.StockDocumentId == doc.Id && i.Status == Domain.Trade.InvoiceStatus.Draft select l.Id).AnyAsync())
            throw Blocked("đang gắn với hóa đơn nháp; hủy hóa đơn nháp trước khi sửa phiếu.");
        if (await db.SalesDeliveries.AnyAsync(d => d.StockDocumentId == doc.Id && !d.IsCancelled)) throw Blocked("lập từ phiếu giao hàng; hủy phiếu giao hàng rồi lập lại ở màn Giao hàng.");
        if (await db.ProductionOrderIssues.AnyAsync(i => i.StockDocumentId == doc.Id) || await db.ProductionOrders.AnyAsync(o => o.ReceiptDocumentId == doc.Id)) throw Blocked("lập từ lệnh sản xuất; hủy phiếu rồi lập lại ở lệnh sản xuất.");
        if (await db.AssetRepairMaterials.AnyAsync(m => m.StockDocumentId == doc.Id)) throw Blocked("lập từ phiếu sửa chữa tài sản; hủy phiếu rồi lập lại ở phiếu sửa chữa.");
        if (doc.Lines.Any(l => l.SourceInvoiceId is not null)) throw Blocked("là phiếu trả hàng theo hóa đơn gốc; hủy phiếu rồi lập lại từ hóa đơn đó.");
        StockLineInput? Now(int lineNo) => lineNo <= input.Lines.Count ? input.Lines[lineNo - 1] : null;
        var measured = await db.StockMeasurements.AsNoTracking().Where(m => m.DocumentId == doc.Id && m.SupersededAt == null).Select(m => m.LineNo).ToListAsync();
        foreach (var l in doc.Lines.Where(l => measured.Contains(l.LineNo)))
            if (Now(l.LineNo) is not { } n || n.ItemId != l.ItemId || n.Quantity != l.Quantity)
                throw Blocked($"đã có kết quả đo độ khô ở dòng {l.LineNo} (BDMT tính trên {l.Quantity.Vn()}); giữ nguyên vật tư và số lượng dòng này, hoặc hủy phiếu và lập lại.");
        var inspected = await (from l in db.GoodsInspectionLines join i in db.GoodsInspections on l.InspectionId equals i.Id where i.StockDocumentId == doc.Id && !i.IsCancelled select l.StockLineNo).ToListAsync();
        foreach (var l in doc.Lines.Where(l => inspected.Contains(l.LineNo)))
            if (Now(l.LineNo) is not { } n || n.ItemId != l.ItemId || n.Quantity > l.Quantity)
                throw Blocked($"đã kiểm nghiệm dòng {l.LineNo}; chỉ được giảm số lượng về phần đạt. Muốn đổi khác thì hủy biên bản kiểm nghiệm trước.");
    }

    private static void ApplyInput(StockDocument doc, StockDocumentInput input)
    {
        doc.WarehouseId = input.WarehouseId; doc.ToWarehouseId = input.ToWarehouseId; doc.DocumentDate = input.DocumentDate; doc.PostingDate = input.PostingDate;
        doc.Description = input.Description.Trim(); doc.PartnerId = input.PartnerId;
        doc.Lines = input.Lines.Select((l, i) => new StockDocumentLine
        {
            Id = Ids.New(), DocumentId = doc.Id, CompanyId = doc.CompanyId, LineNo = i + 1, ItemId = l.ItemId, Quantity = l.Quantity,
            Amount = l.Amount, CounterAccountId = l.CounterAccountId, Description = l.Description, OrderId = l.OrderId, OrderLineNo = l.OrderLineNo,
            SourceInvoiceId = l.SourceInvoiceId, SourceInvoiceLineNo = l.SourceInvoiceLineNo, LotsJson = LotsJsonOf(l.Lots), CostCenterId = l.CostCenterId,
        }).ToList();
    }

    /// <summary>Kiểm tra nội dung phiếu trước khi lưu (lập mới hoặc sửa phiếu <paramref name="self"/>); trả năm tài chính chứa ngày hạch toán.</summary>
    private async Task<Domain.Organization.FiscalYear> ValidateInputAsync(SessionContext ctx, StockDocumentInput input, Guid? self)
    {
        if (input.Lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Phiếu kho chưa có dòng.");
        if (string.IsNullOrWhiteSpace(input.Description)) throw new DomainException(ErrorCodes.ValidationFailed, "Diễn giải bắt buộc.");
        await LoadWarehouseAsync(ctx, input.WarehouseId);
        if (input.Type == StockDocumentType.Transfer && input.Lines.Any(l => l.CostCenterId is not null))
            throw new DomainException(ErrorCodes.ValidationFailed, "Phiếu chuyển kho không gắn bộ phận.");
        // L2: bộ phận chép từ chứng từ gốc (lệnh sản xuất, dòng hóa đơn hoặc dòng xuất khi trả hàng) do phân hệ lập phiếu khai là kế thừa; đã ngừng dùng vẫn được.
        await Management.CostCenterService.RequireActiveAsync(db, ctx.CompanyId, input.Lines.Select(l => l.CostCenterId), engine.InheritedCostCenters);
        if (input.Type == StockDocumentType.Transfer)
        {
            if (input.ToWarehouseId is not { } to || to == input.WarehouseId)
                throw new DomainException(ErrorCodes.ValidationFailed, "Phiếu điều chuyển phải có kho nhận khác kho xuất.");
            await LoadWarehouseAsync(ctx, to);
        }
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
        var dp = await db.Currencies.Where(c => c.Code == company.FunctionalCurrency).Select(c => c.DecimalPlaces).FirstAsync();
        var itemIds = input.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id) && i.CompanyId == ctx.CompanyId).ToDictionaryAsync(i => i.Id);
        foreach (var (l, n) in input.Lines.Select((l, i) => (l, i + 1)))
        {
            if (!items.TryGetValue(l.ItemId, out var item) || !item.IsActive)
                throw new DomainException(ErrorCodes.NotFound, $"Dòng {n}: vật tư không tồn tại hoặc ngừng sử dụng.");
            if (item.IsService)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: {item.Code} là dịch vụ, không đi qua kho; dịch vụ nghiệm thu rồi lập hóa đơn.");
            if (l.Quantity <= 0 || !MoneyMath.HasAtMostDecimals(l.Quantity, MoneyMath.StorageScale))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: số lượng phải lớn hơn 0, tối đa 4 chữ số thập phân.");
            if (input.Type == StockDocumentType.Receipt && (l.Amount is not { } a || a < 0 || !MoneyMath.HasAtMostDecimals(a, dp)))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: phiếu nhập phải có giá trị ≥ 0, tối đa {dp} chữ số thập phân.");
            if (input.Type != StockDocumentType.Receipt && l.Amount is not null)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: giá trị xuất kho do hệ thống tính theo phương pháp của kho, không nhập tay.");
            if (input.Type != StockDocumentType.Transfer)
            {
                var counter = l.CounterAccountId is { } cid ? await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == cid && a.CompanyId == ctx.CompanyId) : null;
                if (counter is null || !counter.IsPostable || !counter.IsActive)
                    throw new DomainException(ErrorCodes.AccountNotFound, $"Dòng {n}: thiếu tài khoản đối ứng hợp lệ.");
                if (counter.RequiresPartner && input.PartnerId is null)
                    throw new DomainException(ErrorCodes.PartnerRequired, $"Dòng {n}: tài khoản đối ứng {counter.Code} yêu cầu đối tượng.");
            }
            ValidateLots(item, input.Type, l, n);
            if ((l.SourceInvoiceId is null) != (l.SourceInvoiceLineNo is null))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: liên kết hóa đơn gốc phải có cả hóa đơn và dòng hóa đơn.");
            if (l.SourceInvoiceId is { } sid)
            {
                // Hàng trả lại: nguồn hợp lệ và không vượt số lượng đã bán / đã mua, tính cả các dòng cùng nguồn đang tạo trong phiếu này (nháp cũng giữ chỗ).
                await Hak.Application.Trade.SalesApprovalService.ValidateReturnSourceAsync(db, ctx.CompanyId, input.Type, input.PartnerId, l.ItemId, sid, l.SourceInvoiceLineNo!.Value, $"Dòng {n}");
                var earlierReturn = input.Lines.Take(n - 1).Where(x => x.SourceInvoiceId == sid && x.SourceInvoiceLineNo == l.SourceInvoiceLineNo).Sum(x => x.Quantity);
                await Hak.Application.Trade.SalesApprovalService.EnsureReturnWithinSoldAsync(db, ctx.CompanyId, sid, l.SourceInvoiceLineNo!.Value, l.Quantity + earlierReturn, null, $"Dòng {n}");
            }
            if ((l.OrderId is null) != (l.OrderLineNo is null))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: liên kết đơn hàng phải có cả đơn và dòng đơn.");
            if (l.OrderId is { } oid)
            {
                var earlier = input.Lines.Take(n - 1).Where(x => x.OrderId == oid && x.OrderLineNo == l.OrderLineNo).Sum(x => x.Quantity);
                await Trade.OrderService.CheckStockAgainstOrderAsync(db, ctx.CompanyId, input.Type, input.PartnerId, oid, l.OrderLineNo!.Value, l.ItemId, l.Quantity, self, earlier);
            }
        }

        if (input.Type == StockDocumentType.Issue) await EnsureReservedWarehouseAsync(ctx.CompanyId, input.WarehouseId, input.Lines.Select(l => (l.OrderId, l.OrderLineNo, l.Quantity)), "Phiếu xuất");
        RequireUniqueSerials(items, input.Lines);

        return await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate <= input.PostingDate && f.EndDate >= input.PostingDate)
                 ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa ngày {input.PostingDate.Vn()}.");
    }

    /// <summary>Đầu diễn giải của phiếu điều chỉnh lập trước khi có biên bản kiểm kê; phiếu mới nối bằng <see cref="StockDocument.InventoryCountId"/>.</summary>
    public const string CountDescription = "Kiểm kê kho ngày ";

    /// <summary>
    /// Posts a stock document: quantity ledger + valuation (FIFO / moving average immediately, monthly average later)
    /// + the GL voucher for whatever value is known now. One transaction; any failure leaves the document a Draft.
    /// </summary>
    /// <summary>
    /// Kiểm tra chất lượng trước nhập kho: phiếu nhập có đối tác (mua hàng, khách trả lại) chứa vật tư bắt buộc kiểm tra chất lượng chỉ ghi sổ được khi có biên bản kiểm nghiệm
    /// còn hiệu lực và các dòng đó đạt toàn bộ số lượng (số không đạt phải bỏ khỏi phiếu hoặc nhập riêng sau xử lý). Nhập thành phẩm, tồn đầu kỳ không có đối tác nên không bị chặn.
    /// </summary>
    private async Task RequireQualityCheckAsync(StockDocument doc, IReadOnlyDictionary<Guid, Item> items)
    {
        if (doc.Type != StockDocumentType.Receipt || doc.PartnerId is null || doc.ReversesDocumentId is not null) return;
        var needed = doc.Lines.Where(l => items[l.ItemId].RequiresQc).ToList();
        if (needed.Count == 0) return;
        var bb = await db.GoodsInspections.AsNoTracking().FirstOrDefaultAsync(i => i.StockDocumentId == doc.Id && !i.IsCancelled);
        if (bb is null)
            throw new DomainException(ErrorCodes.QualityCheckRequired, $"Phiếu {doc.Number} có vật tư bắt buộc kiểm tra chất lượng ({string.Join(", ", needed.Select(l => items[l.ItemId].Code).Distinct())}); lập biên bản kiểm nghiệm đạt trước khi ghi sổ.");
        var lines = await db.GoodsInspectionLines.AsNoTracking().Where(l => l.InspectionId == bb.Id).ToDictionaryAsync(l => l.StockLineNo);
        foreach (var l in needed)
        {
            // ERP 22: biên bản lập cho dòng khác (phiếu nháp đã đổi vật tư của dòng sau khi kiểm nghiệm) không phải căn cứ cho dòng hiện tại.
            if (lines.TryGetValue(l.LineNo, out var other) && other.ItemId != l.ItemId)
                throw new DomainException(ErrorCodes.QualityCheckRequired, $"Dòng {l.LineNo} ({items[l.ItemId].Code}) đã đổi vật tư sau khi lập biên bản {bb.Number}; hủy biên bản và kiểm nghiệm lại.");
            if (!lines.TryGetValue(l.LineNo, out var il) || il.AcceptedQty < l.Quantity)
                throw new DomainException(ErrorCodes.QualityCheckRequired, $"Dòng {l.LineNo} ({items[l.ItemId].Code}) chưa đạt kiểm tra chất lượng: đạt {(lines.TryGetValue(l.LineNo, out var x) ? x.AcceptedQty : 0)}/{l.Quantity}; chỉ nhập phần đạt (sửa số lượng phiếu) hoặc lập lại biên bản.");
        }
    }

    public async Task SetItemRequiresQcAsync(SessionContext ctx, Guid itemId, bool requires)
    {
        ctx.Require(Permissions.CatalogManage);
        await db.InTransactionAsync(async () =>
        {
            var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư không tồn tại.");
            item.RequiresQc = requires;
            await audit.AppendAsync(ctx.CompanyId, ctx, "item.requires_qc", "item", item.Id.ToString(), new { requires });
            await db.SaveChangesAsync();
        });
    }

    public async Task<StockDocument> PostDocumentAsync(SessionContext ctx, Guid documentId, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.VoucherPost);
        return await db.InTransactionAsync(async () =>
        {
            var doc = await db.StockDocuments.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == documentId && d.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu kho không tồn tại.");
            if (expectedRowVersion is { } rv && doc.RowVersion != rv)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Phiếu {doc.Number} đã được thay đổi (phiên bản {doc.RowVersion}, bạn đang xem phiên bản {rv}). Vui lòng tải lại.");
            if (doc.Status != StockDocumentStatus.Draft)
                throw new DomainException(doc.Status == StockDocumentStatus.Posted ? ErrorCodes.AlreadyPosted : ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} ở trạng thái {doc.Status}.");
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            if (company.RequireDistinctApprover && doc.CreatedBy == ctx.UserId)
                throw new DomainException(ErrorCodes.SodViolation, "Người ghi sổ phiếu kho không được trùng người lập.");
            await RequireOpenPeriodAsync(ctx.CompanyId, doc.PostingDate);
            if (doc.InventoryCountId is { } countId)
                await InventoryCountService.RequireCurrentAsync(db, await db.InventoryCounts.AsNoTracking().Include(c => c.Lines).FirstAsync(c => c.Id == countId), doc.Lines.Select(l => l.ItemId).ToHashSet(), drafts: false);
            foreach (var ol in doc.Lines.Where(l => l.OrderId is not null))
            {
                var order = await db.TradeOrders.AsNoTracking().FirstAsync(o => o.Id == ol.OrderId);
                if (order.Status != Domain.Trade.OrderStatus.Confirmed)
                    throw new DomainException(ErrorCodes.OrderMismatch, $"Đơn {order.Number} ở trạng thái {order.Status}; không ghi sổ phiếu theo đơn này.");
            }
            if (doc.Type == StockDocumentType.Issue) await EnsureReservedWarehouseAsync(ctx.CompanyId, doc.WarehouseId, doc.Lines.Select(l => (l.OrderId, l.OrderLineNo, l.Quantity)), $"Phiếu {doc.Number}");
            // Giới hạn vật lý của hàng trả lại: tái kiểm tra ngay khi ghi sổ (phiếu nháp cũ, hai phiếu cùng dòng hóa đơn gốc, chứng từ lập sau).
            var returnKeys = doc.Lines.Where(l => l.SourceInvoiceId is not null).Select(l => (doc.Id, l.LineNo)).ToList();
            foreach (var g in doc.Lines.Where(l => l.SourceInvoiceId is not null && l.SourceInvoiceLineNo is not null).GroupBy(l => (l.SourceInvoiceId!.Value, l.SourceInvoiceLineNo!.Value)))
                await Hak.Application.Trade.SalesApprovalService.EnsureReturnWithinSoldAsync(db, ctx.CompanyId, g.Key.Item1, g.Key.Item2, g.Sum(l => l.Quantity), returnKeys, $"Phiếu {doc.Number}, dòng hóa đơn gốc {g.Key.Item2}");
            var dp = await DecimalsAsync(company);
            var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).ToDictionaryAsync(i => i.Id);
            await RequireQualityCheckAsync(doc, items);
            if (doc.Type != StockDocumentType.Receipt) await ReservationService.EnsureFreeAsync(db, doc, items);
            var seq = await MaxSequenceAsync(ctx.CompanyId);
            var via = (await MaterialViaAsync(db, ctx.CompanyId, doc.PostingDate, [doc.Id])).GetValueOrDefault(doc.Id);
            // Bộ phận của dòng (anh duyệt 30/12/2026): dòng ghi sẵn (lệnh sản xuất, phiếu sửa chữa, người lập chọn), không thì bộ phận của kho xuất. Chỉ ghi bên chi phí, không ghi bên tồn kho.
            var warehouseCenter = doc.Type == StockDocumentType.Issue ? await db.Warehouses.AsNoTracking().Where(w => w.Id == doc.WarehouseId).Select(w => w.CostCenterId).FirstAsync() : null;

            var glLines = new List<VoucherLineInput>();
            foreach (var line in doc.Lines.OrderBy(l => l.LineNo))
            {
                var item = items[line.ItemId];
                switch (doc.Type)
                {
                    case StockDocumentType.Receipt:
                    {
                        await GuardOrderAsync(ctx.CompanyId, doc.WarehouseId, item.Id, doc.PostingDate);
                        var mv = await AddMovementAsync(doc, line, doc.WarehouseId, line.Quantity, line.Amount!.Value, ++seq, line.CounterAccountId, doc.PartnerId);
                        mv.CostCenterId = line.CostCenterId;
                        if (Tracked(item)) await ReceiveLotsAsync(ctx, doc, line, item, mv, dp);
                        AddGl(glLines, item.InventoryAccountId!.Value, via ?? line.CounterAccountId!.Value, doc.PartnerId, line.Amount.Value, line.Description, creditCenter: line.CostCenterId);
                        if (via is { } back) AddGl(glLines, back, line.CounterAccountId!.Value, null, line.Amount.Value, line.Description, debitCenter: line.CostCenterId, creditCenter: line.CostCenterId);
                        break;
                    }

                    case StockDocumentType.Issue:
                    {
                        var method = await GuardOrderAsync(ctx.CompanyId, doc.WarehouseId, item.Id, doc.PostingDate);
                        if (line.OrderId is { } reservedOrder && line.OrderLineNo is { } reservedLine)
                            await ReservationService.ConsumeAsync(db, ctx.CompanyId, reservedOrder, reservedLine, doc.WarehouseId, line.Quantity, ctx.UserId, clock.UtcNow);
                        var picks = Tracked(item) ? await PickLotsAsync(ctx.CompanyId, doc, line, item, doc.WarehouseId, dp) : null;
                        var value = picks is not null && Specific(item) ? picks.Sum(p => p.Value!.Value) : await IssueValueAsync(ctx.CompanyId, doc.WarehouseId, item.Id, line.Quantity, method, dp);
                        var mv = await AddMovementAsync(doc, line, doc.WarehouseId, -line.Quantity, value is null ? null : -value.Value, ++seq, line.CounterAccountId, doc.PartnerId);
                        mv.CostCenterId = line.CostCenterId ?? warehouseCenter;
                        if (picks is not null) AddLotEntries(mv, picks, -1);
                        if (value is { } v)
                        {
                            AddGl(glLines, via ?? line.CounterAccountId!.Value, item.InventoryAccountId!.Value, doc.PartnerId, v, line.Description, debitPartner: true, debitCenter: mv.CostCenterId);
                            if (via is { } direct) AddGl(glLines, line.CounterAccountId!.Value, direct, null, v, line.Description, debitCenter: mv.CostCenterId, creditCenter: mv.CostCenterId);
                        }
                        break;
                    }

                    case StockDocumentType.Transfer:
                    {
                        var method = await GuardOrderAsync(ctx.CompanyId, doc.WarehouseId, item.Id, doc.PostingDate);
                        var receiving = await GuardOrderAsync(ctx.CompanyId, doc.ToWarehouseId!.Value, item.Id, doc.PostingDate);
                        // Kho nhận tính giá ngay thì phải biết giá hàng về lúc ghi sổ; kho bình quân cuối tháng chỉ có giá khi tính giá cuối kỳ.
                        if (method == CostingMethod.MonthlyAverage && receiving != CostingMethod.MonthlyAverage && !Specific(item))
                            throw new DomainException(ErrorCodes.ValidationFailed,
                                "Kho xuất tính giá bình quân cuối tháng nên hàng chuyển đi chưa có giá, còn kho nhận cần giá ngay khi nhập. Chỉ chuyển được sang kho cũng tính bình quân cuối tháng.");
                        var picks = Tracked(item) ? await PickLotsAsync(ctx.CompanyId, doc, line, item, doc.WarehouseId, dp) : null;
                        var value = picks is not null && Specific(item) ? picks.Sum(p => p.Value!.Value)
                            : await IssueValueAsync(ctx.CompanyId, doc.WarehouseId, item.Id, line.Quantity, method, dp);   // null: hai chiều cùng chờ lần tính giá của kho xuất
                        var outMv = await AddMovementAsync(doc, line, doc.WarehouseId, -line.Quantity, value is null ? null : -value.Value, ++seq, null, null);
                        var inMv = await AddMovementAsync(doc, line, doc.ToWarehouseId!.Value, line.Quantity, value, ++seq, null, null);
                        if (picks is not null) { AddLotEntries(outMv, picks, -1); AddLotEntries(inMv, picks, 1); }
                        // Same item ⇒ same inventory account on both sides: no GL entry needed.
                        break;
                    }
                }
            }

            if (glLines.Count > 0)
            {
                var v = await engine.WithInheritedCentersAsync(await InheritedCentersAsync(doc), () => engine.PostSystemVoucherAsync(ctx, new VoucherInput(
                    doc.Type == StockDocumentType.Receipt ? VoucherTypes.InventoryReceipt : VoucherTypes.InventoryIssue,
                    doc.DocumentDate, doc.PostingDate, $"{doc.Description} ({doc.Number})", glLines, SourceSystem: StockSource, SourceId: doc.Id.ToString())));
                doc.VoucherId = v.Id;
            }
            doc.Status = StockDocumentStatus.Posted;
            doc.PostedBy = ctx.UserId;
            doc.PostedAt = clock.UtcNow;
            doc.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "stock.post", "stock_document", doc.Id.ToString(), new { doc.Number, doc.VoucherId }, doc.RowVersion);
            await CapturePrintAsync(ctx, doc, doc.Lines.Select(l => l.ItemId));
            await db.SaveChangesAsync();
            return doc;
        });
    }

    private Task CapturePrintAsync(SessionContext ctx, StockDocument doc, IEnumerable<Guid> items)
        => Printing.PrintCapture.AddAsync(db, clock, ctx.CompanyId, ctx.UserId, Domain.Printing.PrintDocumentTypes.Stock, doc.Id, doc.PostingDate,
            new Printing.PrintKeys([doc.PartnerId], doc.Lines.Select(l => l.CounterAccountId), items.Select(i => (Guid?)i), [doc.WarehouseId, doc.ToWarehouseId]));

    /// <summary>LT31: cộng các dòng cùng dòng đơn trong phiếu rồi kiểm tra không lấy phần đang giữ ở kho khác.</summary>
    private async Task EnsureReservedWarehouseAsync(Guid companyId, Guid warehouseId, IEnumerable<(Guid? OrderId, int? OrderLineNo, decimal Quantity)> lines, string who)
    {
        foreach (var g in lines.Where(l => l.OrderId is not null && l.OrderLineNo is not null).GroupBy(l => (l.OrderId!.Value, l.OrderLineNo!.Value)))
            await ReservationService.EnsureWarehouseAsync(db, companyId, g.Key.Item1, g.Key.Item2, warehouseId, g.Sum(l => l.Quantity), who);
    }

    /// <summary>
    /// Reverses a posted stock document with mirror movements and the reversal of its GL voucher. Refused when the
    /// item has later movements in the warehouse (their FIFO/average cost depended on this document) or when the
    /// month has been costed, or while a posted purchase invoice still references the document.
    /// </summary>
    public async Task<StockDocument> ReverseDocumentAsync(SessionContext ctx, Guid documentId, DateOnly reversalDate, string reason, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.VoucherReverse);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do đảo phiếu kho.");
        return await db.InTransactionAsync(async () =>
        {
            var doc = await db.StockDocuments.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == documentId && d.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu kho không tồn tại.");
            RowVersionCheck.Require(expectedRowVersion, doc.RowVersion, $"Phiếu {doc.Number}");
            if (doc.Status != StockDocumentStatus.Posted) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} chưa ghi sổ hoặc đã đảo.");
            // BIZ-06 (chị chốt 24/10): phiếu xuất NVL / phiếu nhập thành phẩm của lệnh sản xuất đã hoàn thành không đảo được — giá thành của lệnh đã chốt trên giá trị phiếu này.
            var finishedOrders = new[] { Hak.Domain.Production.ProductionOrderStatus.Completed, Hak.Domain.Production.ProductionOrderStatus.Closed };
            var lockedBy = await db.ProductionOrders.AsNoTracking()
                .Where(o => o.CompanyId == ctx.CompanyId && finishedOrders.Contains(o.Status) && (o.ReceiptDocumentId == doc.Id || db.ProductionOrderIssues.Any(i => i.OrderId == o.Id && i.StockDocumentId == doc.Id)))
                .OrderBy(o => o.Number).Select(o => o.Number).ToListAsync();
            if (lockedBy.Count > 0)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} thuộc lệnh sản xuất đã hoàn thành ({string.Join(", ", lockedBy)}); không đảo được khi giá thành đã chốt.");
            // Giá phiếu trả vật tư lấy từ các phiếu xuất của lệnh; đảo một phiếu xuất khi còn phiếu trả nháp thì lượng và giá của phiếu trả không còn nguồn.
            var returns = await (from i in db.ProductionOrderIssues join r in db.ProductionOrderIssues on i.OrderId equals r.OrderId join d in db.StockDocuments on r.StockDocumentId equals d.Id
                                 where i.StockDocumentId == doc.Id && i.Kind == Hak.Domain.Production.ProductionDocumentKind.MaterialIssue
                                       && r.Kind == Hak.Domain.Production.ProductionDocumentKind.MaterialReturn && d.Status == StockDocumentStatus.Draft select d.Number).ToListAsync();
            if (returns.Count > 0)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh sản xuất của phiếu {doc.Number} còn phiếu trả nguyên vật liệu nháp ({string.Join(", ", returns)}). Ghi sổ hoặc hủy phiếu trả trước.");
            if (reversalDate < doc.PostingDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày đảo không được trước ngày ghi sổ phiếu.");
            await RequireOpenPeriodAsync(ctx.CompanyId, reversalDate);
            // Chi phí ghi sau khi xuất (cước phân bổ, chênh giá hóa đơn, chiết khấu mua) đã vào nơi nhận hàng của phiếu này: đảo phiếu thì khoản đó treo ở nơi nhận.
            await RequireNoIssueAdjustmentsAsync(ctx.CompanyId, doc.Id, doc.Number);

            await LandedCostService.CheckReceiptsAsync(db, [doc.Id], $"Phiếu {doc.Number}");
            await Trade.ConsignmentService.GuardMovementsAsync(db, ctx.CompanyId, db.StockMovements.Where(m => m.CompanyId == ctx.CompanyId && m.DocumentId == doc.Id), $"Phiếu {doc.Number}");
            var movements = await db.StockMovements.Where(m => m.CompanyId == ctx.CompanyId && m.DocumentId == doc.Id).OrderBy(m => m.Sequence).ToListAsync();
            foreach (var m in movements)
            {
                if (await db.StockMovements.AnyAsync(x => x.CompanyId == ctx.CompanyId && x.WarehouseId == m.WarehouseId && x.ItemId == m.ItemId
                                                          && x.Sequence > m.Sequence && x.DocumentId != doc.Id)
                    || await db.StockValueAdjustments.AnyAsync(a => a.CompanyId == ctx.CompanyId && a.WarehouseId == m.WarehouseId && a.ItemId == m.ItemId && a.Sequence > m.Sequence))
                    throw new DomainException(ErrorCodes.StockBackdated,
                        $"Vật tư trong phiếu {doc.Number} đã có nghiệp vụ kho phát sinh sau; không đảo được (giá xuất các phiếu sau phụ thuộc phiếu này). Lập phiếu điều chỉnh.");
                await GuardCostedAsync(ctx.CompanyId, m.WarehouseId, m.MovementDate);
                await GuardCostedAsync(ctx.CompanyId, m.WarehouseId, reversalDate);
            }
            // Chị duyệt 24/12/2026: hóa đơn mua (kể cả hóa đơn trả hàng) đã ghi sổ đã đối trừ "hàng về chưa có hóa đơn" của phiếu này; đảo riêng phiếu thì tài khoản đó treo số dư.
            var invoices = await db.CommercialInvoices.AsNoTracking()
                .Where(i => i.CompanyId == ctx.CompanyId && i.Kind == Domain.Trade.InvoiceKind.Purchase && i.Status == Domain.Trade.InvoiceStatus.Posted && i.Lines.Any(l => l.StockDocumentId == doc.Id))
                .OrderBy(i => i.Number).Select(i => new { i.Number, i.InvoiceSeries, i.InvoiceNo }).ToListAsync();
            if (invoices.Count > 0)
                throw new DomainException(ErrorCodes.InvalidStateTransition,
                    $"Phiếu {doc.Number} còn hóa đơn mua đã ghi sổ ({string.Join(", ", invoices.Select(i => $"{i.Number}, số {i.InvoiceSeries}/{i.InvoiceNo}"))}). Đảo các hóa đơn này trước rồi mới đảo phiếu.");
            var values = await ActiveValuesAsync(movements.Select(m => m.Id).ToList());
            // BIZ-03 (chị duyệt 22/12/2026): phiếu xuất kho bình quân cuối tháng chưa tính giá thì dòng đảo cũng không có giá trị. Hai dòng chỉ tự triệt tiêu khi cùng kỳ tính giá;
            // đảo sang kỳ khác thì kỳ gốc vẫn tính giá vốn, hàng về kho kỳ sau có số lượng mà không có giá trị và các kỳ sau nữa không tính giá được.
            if (movements.FirstOrDefault(m => !values.ContainsKey(m.Id)) is { } uncosted
                && !await db.AccountingPeriods.AnyAsync(p => p.CompanyId == ctx.CompanyId && p.StartDate <= uncosted.MovementDate && p.EndDate >= uncosted.MovementDate
                                                             && p.StartDate <= reversalDate && p.EndDate >= reversalDate))
                throw new DomainException(ErrorCodes.CostingPending,
                    $"Phiếu {doc.Number} chưa được tính giá bình quân tháng {uncosted.MovementDate:MM/yyyy} nên không đảo sang tháng khác được. Chọn ngày đảo trong tháng {uncosted.MovementDate:MM/yyyy}; nếu tháng đó đã khóa sổ thì mở lại kỳ, hoặc lập phiếu nhập điều chỉnh có giá trị.");

            var fy = await db.FiscalYears.AsNoTracking().FirstAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate <= reversalDate && f.EndDate >= reversalDate);
            var rev = new StockDocument
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Number = await NextNumberAsync(ctx.CompanyId, fy, "DP"), Type = doc.Type, WarehouseId = doc.WarehouseId,
                ToWarehouseId = doc.ToWarehouseId, DocumentDate = reversalDate, PostingDate = reversalDate, Description = $"Đảo phiếu {doc.Number}: {reason.Trim()}",
                PartnerId = doc.PartnerId, Status = StockDocumentStatus.Posted, ReversesDocumentId = doc.Id, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
                PostedBy = ctx.UserId, PostedAt = clock.UtcNow, RowVersion = 1,
            };
            db.StockDocuments.Add(rev);
            var seq = await MaxSequenceAsync(ctx.CompanyId);
            foreach (var m in movements.AsEnumerable().Reverse())   // ngược thứ tự ghi để các lớp FIFO trở về đúng chỗ khi phiếu có nhiều dòng cùng mặt hàng
            {
                var mirror = new StockMovement
                {
                    Id = Ids.New(), CompanyId = ctx.CompanyId, WarehouseId = m.WarehouseId, ItemId = m.ItemId, DocumentId = rev.Id, LineNo = m.LineNo,
                    MovementDate = reversalDate, Sequence = ++seq, Quantity = -m.Quantity, CounterAccountId = m.CounterAccountId, PartnerId = m.PartnerId,
                    ReversesMovementId = m.Id, RestoresLayers = m.Quantity < 0,
                };
                db.StockMovements.Add(mirror);
                await MirrorLotEntriesAsync(m, mirror);
                if (values.TryGetValue(m.Id, out var val))
                    db.StockValuations.Add(new StockValuation { Id = Ids.New(), CompanyId = ctx.CompanyId, MovementId = mirror.Id, Value = -val, CreatedAt = clock.UtcNow });
                else
                    // Cặp xuất – đảo chưa tính giá trong cùng kỳ triệt tiêu nhau: chốt giá trị 0 cho cả hai, nếu không chúng mãi "chờ tính giá" và chặn tính giá mọi kỳ sau.
                    foreach (var id in new[] { m.Id, mirror.Id })
                        db.StockValuations.Add(new StockValuation { Id = Ids.New(), CompanyId = ctx.CompanyId, MovementId = id, Value = 0, CreatedAt = clock.UtcNow });
            }
            if (doc.VoucherId is { } vid)
                rev.ReversalVoucherId = (await engine.ReverseCoreAsync(ctx, vid, reversalDate, $"Đảo phiếu kho {doc.Number}: {reason}", allowModuleOwned: true)).Id;
            doc.Status = StockDocumentStatus.Reversed;
            doc.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "stock.reverse", "stock_document", doc.Id.ToString(), new { doc.Number, reversal = rev.Number, reason }, doc.RowVersion);
            await CapturePrintAsync(ctx, rev, movements.Select(m => m.ItemId));
            await db.SaveChangesAsync();
            return rev;
        });
    }

    /// <summary>
    /// Purchase-invoice hook: values a Draft receipt line from the invoice (BDMT × price) and points it at the
    /// goods-received-not-invoiced account, so stock value and invoice value are identical by construction.
    /// </summary>
    internal async Task SetDraftReceiptValueAsync(Guid companyId, Guid documentId, int lineNo, decimal amount, Guid counterAccountId)
    {
        var doc = await db.StockDocuments.Include(d => d.Lines).FirstAsync(d => d.Id == documentId && d.CompanyId == companyId);
        if (doc.Status != StockDocumentStatus.Draft || doc.Type != StockDocumentType.Receipt)
            throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} không còn là phiếu nhập nháp.");
        var line = doc.Lines.Single(l => l.LineNo == lineNo);
        line.Amount = amount;
        line.CounterAccountId = counterAccountId;
        doc.RowVersion++;
        await db.SaveChangesAsync();
    }

    /// <summary>Cancels a Draft stock document (frees its order quantity). Refused while a draft invoice still references it.</summary>
    public async Task<StockDocument> CancelDocumentAsync(SessionContext ctx, Guid documentId, string reason, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.StockDocument);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy phiếu.");
        return await db.InTransactionAsync(async () =>
        {
            var doc = await db.StockDocuments.FirstOrDefaultAsync(d => d.Id == documentId && d.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu kho không tồn tại.");
            RowVersionCheck.Require(expectedRowVersion, doc.RowVersion, $"Phiếu {doc.Number}");
            if (doc.Status != StockDocumentStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ hủy được phiếu kho nháp; phiếu đã ghi sổ thì đảo.");
            if (await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                       where l.StockDocumentId == doc.Id && i.Status == Domain.Trade.InvoiceStatus.Draft select l.Id).AnyAsync())
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} đang gắn với hóa đơn nháp; hủy hóa đơn trước.");
            doc.Status = StockDocumentStatus.Cancelled;
            doc.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "stock.cancel", "stock_document", doc.Id.ToString(), new { doc.Number, reason }, doc.RowVersion);
            await db.SaveChangesAsync();
            return doc;
        });
    }

    /// <summary>
    /// How a purchase price difference on a posted receipt line splits between stock still on hand and goods already issued.
    /// <c>Stock</c>: phần còn tồn nằm ở từng lô: kho nhập và các kho hàng đã chuyển sang (GV-B, chị chốt 25/12/2026).
    /// </summary>
    public sealed record PriceDifferenceSplit(Guid ReceiptMovementId, decimal ReceiptQuantity, decimal QuantityInStock, decimal InStockPart, decimal IssuedPart, CostingMethod Method,
        IReadOnlyList<PriceDifferenceStock> Stock);

    /// <summary>
    /// Splits <paramref name="difference"/> (invoice value − receipt value) by the quantity of this receipt still in stock, theo hàng qua mọi lần chuyển kho:
    /// FIFO uses the receipt's own remaining layer; average methods use <see cref="CostingCalculator.AverageRemaining"/>. Every movement up to now counts
    /// (goods issued after the invoice date no longer carry value on the stock ledger). Phiếu xuất kho bình quân cuối tháng còn chờ giá trong kỳ của <paramref name="date"/> trở đi chưa mang giá trị nào:
    /// lần tính giá tháng sẽ chia cả phần chênh lệch này cho nó, nên ở đây nó chưa phải hàng đã xuất. Read-only: used for the warning shown before posting and by the posting itself.
    /// </summary>
    public async Task<PriceDifferenceSplit> PriceDifferenceSplitAsync(Guid companyId, Guid receiptDocumentId, int lineNo, decimal difference, DateOnly date)
        => (await SplitAsync(companyId, receiptDocumentId, lineNo, difference, date)).Split;

    private async Task<(PriceDifferenceSplit Split, List<(LotShare Share, decimal Amount)> Parts, List<(StockMovement Movement, decimal Quantity)> Issued, int Decimals)> SplitAsync(Guid companyId, Guid receiptDocumentId, int lineNo, decimal difference, DateOnly date)
    {
        var mv = await db.StockMovements.AsNoTracking().SingleAsync(m => m.CompanyId == companyId && m.DocumentId == receiptDocumentId && m.LineNo == lineNo && m.Quantity > 0);
        var trace = await TraceAsync(companyId, mv, mv.Quantity, mv.Sequence, await PeriodStartAsync(companyId, date));
        var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId));
        var parts = trace.Allocate(difference, dp);
        var ids = trace.Held.Select(h => h.Lot.WarehouseId).ToList();
        var codes = await db.Warehouses.AsNoTracking().Where(w => ids.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code);
        var inStock = parts.Sum(p => p.Amount);
        var split = new PriceDifferenceSplit(mv.Id, mv.Quantity, trace.QuantityInStock, inStock, difference - inStock, await MethodForAsync(companyId, mv.WarehouseId, mv.MovementDate),
            parts.GroupBy(p => p.Share.Lot.WarehouseId).Select(g => new PriceDifferenceStock(codes[g.Key], g.Sum(p => p.Share.Quantity), g.Sum(p => p.Amount), g.Key != mv.WarehouseId)).ToList());
        return (split, parts, trace.Issued, dp);
    }

    /// <summary>
    /// Writes the inventory part of a purchase price difference as value-only adjustments of the lots that hold the goods now, dated
    /// <paramref name="date"/>. Called inside the invoice-posting transaction; the GL entry is booked by the invoice (chuyển kho không đổi tài khoản tồn kho nên tổng là đủ).
    /// </summary>
    /// <param name="issuedAccount">Tài khoản chứng từ nguồn ghi phần của hàng đã xuất, theo từng dòng xuất. Bỏ trống là cả phần đó vào giá vốn (vai trò COGS).</param>
    /// <param name="issuedTotals">Số chứng từ nguồn đã ghi vào từng tài khoản ở trên; có thì phần của từng tài khoản khớp đúng dòng bút toán, không lệch do làm tròn.</param>
    internal async Task<PriceDifferenceSplit> AdjustReceiptValueAsync(SessionContext ctx, Guid receiptDocumentId, int lineNo, decimal difference, DateOnly date,
        Guid sourceInvoiceId, string reason, Func<StockMovement, Guid?>? issuedAccount = null, IReadOnlyDictionary<Guid, decimal>? issuedTotals = null)
    {
        var (split, parts, issued, dp) = await SplitAsync(ctx.CompanyId, receiptDocumentId, lineNo, difference, date);
        if (issuedAccount is null && split.IssuedPart != 0)
        {
            var cogs = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "COGS").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
            issuedAccount = _ => cogs;
        }
        AddIssueCostAdjustments(ctx, split, issued, dp, date, sourceInvoiceId, reason, issuedAccount ?? (_ => null), issuedTotals);
        if (split.InStockPart == 0) return split;
        await RequireOpenPeriodAsync(ctx.CompanyId, date);
        foreach (var (share, amount) in parts.Where(p => p.Amount != 0))
            await AddValueAdjustmentAsync(ctx, share.Lot, amount, date, sourceInvoiceId, reason, share.LotRemaining);
        return split;
    }

    /// <summary>
    /// Ghi lại phần của hàng đã xuất (<see cref="PriceDifferenceSplit.IssuedPart"/>) theo từng dòng phiếu xuất, chia theo lượng đã lấy của phiếu nhập, để sổ S35 và phân tích tiêu thụ
    /// thấy được khoản điều chỉnh giá vốn sau khi bán. Không tạo bút toán: chứng từ nguồn vẫn tự ghi sổ phần này như trước.
    /// </summary>
    private void AddIssueCostAdjustments(SessionContext ctx, PriceDifferenceSplit split, List<(StockMovement Movement, decimal Quantity)> issued, int dp, DateOnly date, Guid sourceId, string reason,
        Func<StockMovement, Guid?> accountOf, IReadOnlyDictionary<Guid, decimal>? totals)
    {
        if (split.IssuedPart == 0) return;
        var byLine = issued.Where(x => x.Quantity > 0).GroupBy(x => x.Movement.Id).Select(g => (Movement: g.First().Movement, Quantity: g.Sum(x => x.Quantity)))
            .OrderBy(x => x.Movement.Sequence).ToList();
        if (byLine.Count == 0) return;
        var scale = MoneyMath.HasAtMostDecimals(split.IssuedPart, dp) ? dp : MoneyMath.StorageScale;
        // Mỗi tài khoản một nhóm theo thứ tự dòng xuất đầu tiên; một tài khoản thì cả phần đã xuất chia thẳng theo dòng như trước.
        var groups = byLine.GroupBy(x => accountOf(x.Movement)).Select(g => (Account: g.Key, Lines: g.ToList())).ToList();
        var groupAmounts = groups.Count == 1 ? new[] { split.IssuedPart }
            : totals is not null && groups.All(g => g.Account is { } a && totals.ContainsKey(a)) && groups.Sum(g => totals[g.Account!.Value]) == split.IssuedPart
                ? groups.Select(g => totals[g.Account!.Value]).ToArray()
                : Production.ProductionCostService.Spread(split.IssuedPart, groups.Select(g => g.Lines.Sum(x => x.Quantity)).ToList(), scale);
        var text = reason.Length > 500 ? reason[..500] : reason;
        for (var k = 0; k < groups.Count; k++)
        {
            var lines = groups[k].Lines;
            var amounts = Production.ProductionCostService.Spread(groupAmounts[k], lines.Select(x => x.Quantity).ToList(), MoneyMath.HasAtMostDecimals(groupAmounts[k], dp) ? dp : MoneyMath.StorageScale);
            for (var i = 0; i < lines.Count; i++)
            {
                if (amounts[i] == 0) continue;
                var m = lines[i].Movement;
                db.IssueCostAdjustments.Add(new IssueCostAdjustment
                {
                    Id = Ids.New(), CompanyId = ctx.CompanyId, SourceId = sourceId, AdjustmentDate = date, ReceiptMovementId = split.ReceiptMovementId, IssueMovementId = m.Id,
                    IssueDocumentId = m.DocumentId, IssueLineNo = m.LineNo, ItemId = m.ItemId, Quantity = MoneyMath.Round(lines[i].Quantity, MoneyMath.StorageScale), Amount = amounts[i],
                    AccountId = groups[k].Account, Reason = text, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
                });
            }
        }
    }

    /// <summary>
    /// Đảo chứng từ nguồn: ghi dòng âm cho mọi phần đã chia cho hàng đã xuất của nguồn đó, ngày đảo. <paramref name="carried"/>: phần phiếu trả vật tư ghi sau đã mang về kho
    /// (<see cref="ReturnCarriedAsync"/>, ERP 16–21 mục 18), không gỡ ở dòng xuất gốc mà gỡ ở nơi hàng trả đang nằm.
    /// </summary>
    private async Task ReverseIssueCostAdjustmentsAsync(SessionContext ctx, Guid sourceId, DateOnly date, string reason, IReadOnlyDictionary<(Guid, Guid, Guid?), decimal>? carried = null)
    {
        var rows = await db.IssueCostAdjustments.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.SourceId == sourceId).ToListAsync();
        var text = reason.Length > 500 ? reason[..500] : reason;
        foreach (var g in rows.GroupBy(a => (a.ReceiptMovementId, a.IssueMovementId, a.AccountId)))
        {
            var left = g.Sum(a => a.Amount) - (carried?.GetValueOrDefault(g.Key) ?? 0);
            if (left == 0) continue;
            var first = g.First();
            db.IssueCostAdjustments.Add(new IssueCostAdjustment
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, SourceId = sourceId, AdjustmentDate = date, ReceiptMovementId = first.ReceiptMovementId, IssueMovementId = first.IssueMovementId,
                IssueDocumentId = first.IssueDocumentId, IssueLineNo = first.IssueLineNo, ItemId = first.ItemId, Quantity = first.Quantity, Amount = -left, AccountId = first.AccountId,
                Reason = text, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            });
        }
    }

    /// <summary>Ghi một điều chỉnh giá trị vào lô. Hàng về kho sau ngày ghi (chuyển kho kỳ sau) thì điều chỉnh thuộc kỳ hàng về, nên kỳ phải còn chưa tính giá là kỳ đó.</summary>
    private async Task AddValueAdjustmentAsync(SessionContext ctx, StockMovement lot, decimal value, DateOnly date, Guid sourceId, string reason, decimal? lotRemaining)
    {
        await GuardCostedAsync(ctx.CompanyId, lot.WarehouseId, CostedOn(date, lot.MovementDate));
        var adjustment = new StockValueAdjustment
        {
            Id = Ids.New(), CompanyId = ctx.CompanyId, WarehouseId = lot.WarehouseId, ItemId = lot.ItemId, TargetMovementId = lot.Id,
            Sequence = await MaxSequenceAsync(ctx.CompanyId) + 1, AdjustmentDate = date, Value = value, SourceInvoiceId = sourceId,
            QuantityInStock = lotRemaining, Reason = reason, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
        };
        db.StockValueAdjustments.Add(adjustment);
        if (await IsSpecificAsync(lot.ItemId)) await AllocateAdjustmentToLotsAsync(ctx.CompanyId, lot, adjustment);
    }

    /// <summary>Ngày một điều chỉnh giá trị có hiệu lực khi tính giá bình quân tháng: không sớm hơn ngày lô hàng về kho.</summary>
    private static DateOnly CostedOn(DateOnly adjusted, DateOnly arrived) => adjusted > arrived ? adjusted : arrived;

    // ------------------------------------------------------------------ theo hàng của một lô qua các kho

    /// <summary>Phần hàng đang theo dõi còn nằm trong một lô. <c>LotRemaining</c>: cả lô còn bao nhiêu, gồm hàng của phiếu nhập khác đã trộn vào khi chuyển kho.</summary>
    private sealed record LotShare(StockMovement Lot, decimal Quantity, decimal LotRemaining);

    /// <param name="Returned">Phần theo hàng đã về kho qua phiếu trả vật tư của lệnh (L9): dòng xuất gốc, lô của phiếu trả, lượng. Dùng khi đảo (<see cref="ReturnCarriedAsync"/>).</param>
    private sealed record LotTrace(decimal Total, List<LotShare> Held, List<(StockMovement Movement, decimal Quantity)> Issued, List<(StockMovement Issue, StockMovement Return, decimal Quantity)> Returned)
    {
        /// <summary>Không có hàng nào xuất hẳn thì lấy đúng số gốc, bỏ phần lẻ do làm tròn từng lô.</summary>
        public decimal QuantityInStock { get; } = Held.Sum(h => h.Quantity) is var q && Issued.Count == 0 && Math.Abs(Total - q) <= 0.0001m * Held.Count ? Total : Math.Min(q, Total);

        /// <summary>Phần của một số tiền thuộc hàng còn tồn, chia cho từng lô theo lượng; phần còn lại là của hàng đã xuất.</summary>
        public List<(LotShare Share, decimal Amount)> Allocate(decimal amount, int decimals)
        {
            if (Held.Count == 0) return [];
            var stock = QuantityInStock == Total ? amount : MoneyMath.Round(amount * QuantityInStock / Total, decimals);
            var parts = Production.ProductionCostService.Spread(stock, Held.Select(h => h.Quantity).ToList(), decimals);
            return Held.Select((h, i) => (h, parts[i])).ToList();
        }
    }

    /// <summary>
    /// Theo <paramref name="quantity"/> của một lô từ sau số thứ tự <paramref name="after"/>: hàng chuyển kho thì theo tiếp sang lô ở kho nhận (trộn với hàng khác trong lô thì chia theo tỷ lệ),
    /// hàng xuất hẳn thì vào <c>Issued</c>. Lô ở kho nhận luôn ghi sau nên xét theo số thứ tự, mỗi lô một lần, kể cả khi hàng đi vòng về kho cũ.
    /// L9 (chị chốt 31/12/2026): hàng xuất cho lệnh sản xuất mà lệnh đã trả lại kho (phiếu trả vật tư đã ghi sổ, chưa đảo) thì phần trả lại theo tiếp sang lô của phiếu trả
    /// (<see cref="ReturnedFromAsync"/>), như hàng về kho nhận của phiếu chuyển kho; chỉ phần lệnh còn dùng ở lại <c>Issued</c>.
    /// </summary>
    private async Task<LotTrace> TraceAsync(Guid companyId, StockMovement lot, decimal quantity, long after, DateOnly? pendingFrom)
    {
        var queue = new SortedDictionary<long, (StockMovement Lot, decimal Share, decimal Size)> { [lot.Sequence] = (lot, quantity, quantity) };
        var held = new List<LotShare>();
        var issued = new List<(StockMovement, decimal)>();
        var backs = new List<(StockMovement, StockMovement, decimal)>();
        while (queue.Count > 0)
        {
            var (seq, (current, share, size)) = queue.First();
            queue.Remove(seq);
            decimal Mine(decimal q) => share == size ? q : q * share / size;
            var remaining = Math.Min(await InStockQuantityAsync(companyId, current, null, pendingFrom), size);
            if (MoneyMath.Round(Mine(remaining), MoneyMath.StorageScale) is > 0 and var mine) held.Add(new LotShare(current, mine, remaining));
            var taken = (await ConsumedByAsync(companyId, current, pendingFrom)).Where(t => t.Movement.Sequence > after).ToList();
            var docs = taken.Where(t => t.Movement.CounterAccountId is null).Select(t => t.Movement.DocumentId).Distinct().ToList();
            var arrivals = docs.Count == 0 ? [] : (await db.StockMovements.AsNoTracking()
                .Where(m => m.CompanyId == companyId && docs.Contains(m.DocumentId) && m.Quantity > 0 && m.ReversesMovementId == null).ToListAsync()).ToDictionary(m => (m.DocumentId, m.LineNo));
            // L9: dòng xuất cho lệnh sản xuất mà lệnh đã trả lại một phần về kho (phiếu trả đã ghi sổ, chưa đảo): phần trả lại về lô của phiếu trả, theo tiếp như hàng về kho nhận.
            var returned = await ReturnedFromAsync(companyId, taken.Where(t => !arrivals.ContainsKey((t.Movement.DocumentId, t.Movement.LineNo))).Select(t => t.Movement).ToList());
            void Arrive(StockMovement arrival, decimal part) => queue[arrival.Sequence] = (arrival, part + (queue.TryGetValue(arrival.Sequence, out var before) ? before.Share : 0), arrival.Quantity);
            foreach (var (m, q) in taken)
            {
                if (arrivals.TryGetValue((m.DocumentId, m.LineNo), out var arrival)) { Arrive(arrival, Mine(q)); continue; }
                if (!returned.TryGetValue(m.Id, out var returnsOf)) { issued.Add((m, Mine(q))); continue; }
                // Phiếu trả lấy của dòng xuất theo tỷ lệ lượng (giá bình quân của phần lệnh còn giữ), nên phần của lô này trong dòng xuất về kho cùng tỷ lệ.
                var traced = Mine(q);
                var stays = traced;
                foreach (var (back, rq) in returnsOf)
                {
                    var part = traced * rq / -m.Quantity;
                    if (part == 0) continue;
                    Arrive(back, part);
                    backs.Add((m, back, part));
                    stays -= part;
                }
                if (MoneyMath.Round(stays, MoneyMath.StorageScale) > 0) issued.Add((m, stays));
            }
        }
        return new LotTrace(quantity, held, issued, backs);
    }

    /// <summary>
    /// Phần giá trị của chứng từ nguồn bị đảo mà hàng đã xuất ra khỏi kho sau lần điều chỉnh. <c>AccountId</c>: nơi nhận hàng phải ghi giảm (dở dang của lệnh đang chạy,
    /// chi phí của phiếu sửa chữa đang mở; L8, chị chốt 31/12/2026); null là phần người gọi chuyển sang giá vốn như quy tắc 21/10/2026. <c>Note</c>: số lệnh, số phiếu sửa chữa.
    /// </summary>
    public sealed record RepriceShift(Guid ItemId, decimal Amount, Guid? AccountId = null, Guid? PartnerId = null, string? Note = null);

    /// <summary>
    /// Offsets the value-only adjustments booked by an invoice or a production cost run that is being reversed (inside the reversal transaction), re-splitting
    /// them with the same rule as posting (company decision 15/10/2026, "tính lại đơn giá" confirmed 21/10/2026): only the part
    /// attributable to stock STILL on hand comes off the stock ledger; the part already carried out by issued goods stays in those
    /// issues and is returned as <see cref="RepriceShift"/> so the caller moves it out of inventory in the ledger (<see cref="RepriceShiftLinesAsync"/>).
    /// L8 (chị chốt 31/12/2026, "cách 1"): phần đó chia theo từng dòng xuất đã mang nó đi (cùng phép theo hàng <see cref="TraceAsync"/> lúc ghi sổ) và theo nơi nhận
    /// (<see cref="ReversalTargetsAsync"/>): vào lệnh đang chạy, phiếu sửa chữa đang mở thì ghi Có tài khoản đối ứng của dòng xuất và ghi <c>IssueCostAdjustments</c> âm cho đúng dòng xuất
    /// (thẻ giá thành, chi phí phiếu sửa chữa trừ theo, đối xứng với lúc ghi dương); vào lệnh đã hoàn thành, phiếu đã đóng, kỳ giá thành đã chốt thì chặn đảo (<paramref name="what"/> nêu chứng từ),
    /// trước mọi thao tác ghi; còn lại (đã bán, xuất khác, hàng gửi đại lý) về giá vốn như cũ.
    /// </summary>
    internal async Task<IReadOnlyList<RepriceShift>> ReverseValueAdjustmentsAsync(SessionContext ctx, Guid sourceInvoiceId, DateOnly date, string reason, string what)
    {
        var originals = await db.StockValueAdjustments.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.SourceInvoiceId == sourceInvoiceId).ToListAsync();
        // Tổng theo từng phiếu nhập, không theo cả nguồn: hai phiếu +20 và −20 vẫn là hai điều chỉnh phải gỡ.
        var groups = originals.GroupBy(a => (a.WarehouseId, a.ItemId, a.TargetMovementId)).Where(g => g.Sum(a => a.Value) != 0).ToList();
        var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId));
        var periodStart = await PeriodStartAsync(ctx.CompanyId, date);
        // ERP 16–21 mục 18 (anh chọn cách 1, 01/01/2027): phần đã vào dòng xuất cho lệnh mà phiếu trả vật tư ghi sau đã mang về kho theo giá phiếu trả.
        var carried = await ReturnCarriedAsync(ctx.CompanyId, sourceInvoiceId, periodStart, dp);
        if (groups.Count == 0 && carried.Count == 0)
        {
            await ReverseIssueCostAdjustmentsAsync(ctx, sourceInvoiceId, date, reason);
            return [];
        }
        await RequireOpenPeriodAsync(ctx.CompanyId, date);
        var back = new Dictionary<Guid, (StockMovement Lot, decimal Value)>();
        // Phần đã ra khỏi kho: theo từng (phiếu nhập được điều chỉnh, dòng xuất); dòng xuất null là phần không theo được tới dòng xuất nào (về giá vốn như cũ).
        var gone = new Dictionary<(Guid Item, Guid Receipt, Guid? Issue), (StockMovement? Movement, decimal Quantity, decimal Amount)>();
        void Gone(Guid item, Guid receipt, StockMovement? m, decimal quantity, decimal amount)
        {
            var key = (item, receipt, m?.Id);
            var before = gone.TryGetValue(key, out var x) ? x : (m, 0m, 0m);
            gone[key] = (m, before.Item2 + quantity, before.Item3 + amount);
        }
        foreach (var g in groups)
        {
            var booked = g.Sum(a => a.Value);
            // Mỗi điều chỉnh đã được chia theo số lượng còn trong kho LÚC ghi sổ; nay chỉ phần thuộc số lượng còn trong kho BÂY GIỜ (kho cũ và các kho hàng đã chuyển sang sau đó) ở lại với hàng tồn.
            // Phần còn lại đã theo các dòng xuất sau lần điều chỉnh: chia cho từng dòng xuất theo lượng đã lấy, như lúc ghi sổ chia phần đã xuất (AddIssueCostAdjustments).
            var mv = await db.StockMovements.AsNoTracking().SingleAsync(m => m.Id == g.Key.TargetMovementId);
            decimal keep = 0, traced = 0;
            foreach (var a in g)
            {
                var then = a.QuantityInStock ?? await InStockQuantityAsync(ctx.CompanyId, mv, a.Sequence, null);
                if (then == 0) continue;
                var trace = await TraceAsync(ctx.CompanyId, mv, then, a.Sequence, periodStart);
                decimal kept = 0;
                foreach (var (share, amount) in trace.Allocate(a.Value, dp))
                {
                    kept += amount;
                    back[share.Lot.Id] = (share.Lot, amount + (back.TryGetValue(share.Lot.Id, out var x) ? x.Value : 0));
                }
                keep += kept;
                var issued = trace.Issued.Where(x => x.Quantity > 0).GroupBy(x => x.Movement.Id).Select(x => (Movement: x.First().Movement, Quantity: x.Sum(y => y.Quantity)))
                    .OrderBy(x => x.Movement.Sequence).ToList();
                var left = a.Value - kept;
                if (left == 0 || issued.Count == 0) continue;
                var parts = Production.ProductionCostService.Spread(left, issued.Select(x => x.Quantity).ToList(), MoneyMath.HasAtMostDecimals(left, dp) ? dp : MoneyMath.StorageScale);
                for (var i = 0; i < issued.Count; i++)
                {
                    if (parts[i] == 0) continue;
                    Gone(g.Key.ItemId, mv.Id, issued[i].Movement, issued[i].Quantity, parts[i]);
                    traced += parts[i];
                }
            }
            // Phần không theo được tới dòng xuất nào (điều chỉnh ghi khi lô đã hết hàng): về giá vốn như quy tắc 21/10/2026.
            if (booked - keep - traced != 0) Gone(g.Key.ItemId, mv.Id, null, 0, booked - keep - traced);
        }
        // Phần phiếu trả đã mang về kho: theo tiếp từ lô của phiếu trả như hàng về kho (L9): còn tồn thì gỡ khỏi giá trị lô, đã xuất tiếp thì theo nơi nhận mới, còn lại về giá vốn.
        // Dòng xuất gốc không gỡ phần này (ReverseIssueCostAdjustmentsAsync trừ ra); bút toán đảo chứng từ nguồn đã ghi Có cả phần này ở nơi nhận của dòng xuất gốc, nên ghi Nợ lại nơi đó, Có tồn kho.
        var undo = new List<(StockMovement Issue, Guid? Account, decimal Amount)>();
        foreach (var c in carried)
        {
            undo.Add((c.Issue, c.Account, c.Amount));
            var trace = await TraceAsync(ctx.CompanyId, c.Return, c.Quantity, c.Return.Sequence, periodStart);
            decimal kept = 0, traced = 0;
            foreach (var (share, amount) in trace.Allocate(c.Amount, dp))
            {
                kept += amount;
                back[share.Lot.Id] = (share.Lot, amount + (back.TryGetValue(share.Lot.Id, out var x) ? x.Value : 0));
            }
            var issued = trace.Issued.Where(x => x.Quantity > 0).GroupBy(x => x.Movement.Id).Select(x => (Movement: x.First().Movement, Quantity: x.Sum(y => y.Quantity)))
                .OrderBy(x => x.Movement.Sequence).ToList();
            var left = c.Amount - kept;
            if (left != 0 && issued.Count > 0)
            {
                var parts = Production.ProductionCostService.Spread(left, issued.Select(x => x.Quantity).ToList(), MoneyMath.HasAtMostDecimals(left, dp) ? dp : MoneyMath.StorageScale);
                for (var i = 0; i < issued.Count; i++)
                {
                    if (parts[i] == 0) continue;
                    Gone(c.Issue.ItemId, c.Return.Id, issued[i].Movement, issued[i].Quantity, parts[i]);
                    traced += parts[i];
                }
            }
            if (c.Amount - kept - traced != 0) Gone(c.Issue.ItemId, c.Return.Id, null, 0, c.Amount - kept - traced);
        }

        var moves = gone.Values.Where(x => x.Movement is not null).Select(x => x.Movement!).Concat(undo.Select(u => u.Issue)).DistinctBy(m => m.Id).ToList();
        var targets = moves.Count == 0 ? new Dictionary<Guid, IssueTarget>() : await ReversalTargetsAsync(ctx.CompanyId, moves, date);
        // Nơi nhận đã chốt chi phí: chặn trước mọi thao tác ghi.
        var locked = gone.Values.Where(x => x.Movement is not null && x.Amount != 0).Select(x => targets[x.Movement!.Id])
            .Concat(undo.Where(u => u.Amount != 0).Select(u => targets[u.Issue.Id])).Where(t => t.Lock != IssueLock.None).ToList();
        if (locked.Count > 0) throw ReversalLocked(what, locked);

        await ReverseIssueCostAdjustmentsAsync(ctx, sourceInvoiceId, date, reason, carried.GroupBy(c => (c.Receipt, c.Issue.Id, c.Account)).ToDictionary(g => g.Key, g => g.Sum(c => c.Amount)));
        var text = reason.Length > 500 ? reason[..500] : reason;
        var shifts = new List<RepriceShift>();
        foreach (var ((item, receipt, _), (m, quantity, amount)) in gone.OrderBy(x => x.Value.Movement?.Sequence ?? long.MaxValue))
        {
            if (amount == 0) continue;
            var to = m is null ? null : targets[m.Id];
            if (to is null || to.Account == Guid.Empty) { shifts.Add(new RepriceShift(item, amount)); continue; }
            // Đối xứng với lúc ghi dương: chi phí của dòng xuất (thẻ giá thành lệnh, chi phí phiếu sửa chữa) giảm đúng phần ghi Có nơi nhận.
            db.IssueCostAdjustments.Add(new IssueCostAdjustment
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, SourceId = sourceInvoiceId, AdjustmentDate = date, ReceiptMovementId = receipt, IssueMovementId = m!.Id,
                IssueDocumentId = m.DocumentId, IssueLineNo = m.LineNo, ItemId = m.ItemId, Quantity = MoneyMath.Round(quantity, MoneyMath.StorageScale), Amount = -amount,
                AccountId = to.Account, Reason = text, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            });
            shifts.Add(new RepriceShift(item, amount, to.Account, to.Partner, to.Note));
        }
        // Phần phiếu trả đã mang về kho: bút toán đảo ghi Có nơi nhận của dòng xuất gốc cả phần này, nên ghi Nợ lại đúng tài khoản đó, Có tồn kho (số âm của RepriceShift).
        foreach (var (issue, account, amount) in undo)
        {
            if (amount == 0) continue;
            var to = targets[issue.Id];
            shifts.Add(account is not { } at ? new RepriceShift(issue.ItemId, -amount) : new RepriceShift(issue.ItemId, -amount, at, at == to.Account ? to.Partner : null, to.Note ?? "dòng xuất gốc"));
        }
        foreach (var (lot, value) in back.Values.Where(x => x.Value != 0).OrderBy(x => x.Lot.Sequence))
            await AddValueAdjustmentAsync(ctx, lot, -value, date, sourceInvoiceId, reason, null);
        return shifts;
    }

    /// <summary>Ngày đầu kỳ kế toán chứa một ngày (không có kỳ thì ngày đầu tháng).</summary>
    private async Task<DateOnly> PeriodStartAsync(Guid companyId, DateOnly date)
        => await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == companyId && p.StartDate <= date && p.EndDate >= date).Select(p => (DateOnly?)p.StartDate).FirstOrDefaultAsync()
           ?? new DateOnly(date.Year, date.Month, 1);

    /// <summary>
    /// Quantity of a receipt line still in stock, counting only movements before <paramref name="beforeSequence"/> (null = all up to now):
    /// FIFO uses the receipt's own remaining layer; average methods use <see cref="CostingCalculator.AverageRemaining"/>. An issue that was reversed did not consume anything.
    /// <paramref name="pendingFrom"/>: phiếu xuất chờ tính giá tháng từ ngày này trở đi chưa tính là đã xuất (null = tính như đã xuất).
    /// </summary>
    private async Task<decimal> InStockQuantityAsync(Guid companyId, StockMovement mv, long? beforeSequence, DateOnly? pendingFrom)
    {
        if (await IsSpecificAsync(mv.ItemId)) return (await LotRemainingAsync(companyId, mv, beforeSequence)).Sum(r => r.Remaining);
        var history = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.WarehouseId == mv.WarehouseId && m.ItemId == mv.ItemId && (beforeSequence == null || m.Sequence < beforeSequence))
            .OrderBy(m => m.Sequence).ToListAsync();
        if (await MethodForAsync(companyId, mv.WarehouseId, mv.MovementDate) != CostingMethod.Fifo)
        {
            var ids = history.Select(m => m.Id).ToHashSet();
            var undone = history.Where(m => m.ReversesMovementId is { } o && ids.Contains(o)).SelectMany(m => new[] { m.Id, m.ReversesMovementId!.Value }).ToHashSet();
            if (pendingFrom is { } from) undone.UnionWith((await PendingIssuesAsync(companyId, mv, from)).Select(m => m.Id));
            return CostingCalculator.AverageRemaining(history.Where(m => !undone.Contains(m.Id)).Select(m => (m.Sequence, m.Quantity)), mv.Sequence);
        }
        var values = await ActiveValuesAsync(history.Select(m => m.Id).ToList());
        return CostingCalculator.FifoRemaining(await CostedHistoryAsync(companyId, mv.WarehouseId, mv.ItemId, history, values), mv.Sequence,
            await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId)));
    }

    /// <summary>Các dòng xuất hẳn đã lấy hàng của một dòng nhập và lượng đã lấy, kể cả xuất từ kho hàng đã chuyển sang; cùng cách đếm với <see cref="PriceDifferenceSplitAsync"/>.</summary>
    internal async Task<List<(StockMovement Movement, decimal Quantity)>> IssuedFromAsync(Guid companyId, Guid receiptMovementId, DateOnly date)
    {
        var mv = await db.StockMovements.AsNoTracking().SingleAsync(m => m.Id == receiptMovementId && m.CompanyId == companyId);
        return (await TraceAsync(companyId, mv, mv.Quantity, mv.Sequence, await PeriodStartAsync(companyId, date))).Issued;
    }

    /// <summary>
    /// Các phiếu đã xuất hẳn hàng của những phiếu nhập này, theo hàng qua mọi lần chuyển kho. Phiếu chờ tính giá tháng cũng tính là đã xuất:
    /// dùng để chặn thao tác, nên hàng đã rời kho là đủ, không đợi có giá.
    /// </summary>
    /// <param name="until">Chỉ cần biết hàng có vào một trong các phiếu này không: gặp phiếu đầu tiên thì dừng, khỏi theo hết mọi lô.</param>
    internal async Task<HashSet<Guid>> IssuingDocumentsAsync(Guid companyId, IReadOnlyCollection<Guid> receiptDocumentIds, IReadOnlySet<Guid>? until = null)
    {
        var lots = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && receiptDocumentIds.Contains(m.DocumentId) && m.Quantity > 0 && m.ReversesMovementId == null).ToListAsync();
        var documents = new HashSet<Guid>();
        foreach (var lot in lots)
        {
            documents.UnionWith((await TraceAsync(companyId, lot, lot.Quantity, lot.Sequence, null)).Issued.Select(x => x.Movement.DocumentId));
            if (until is not null && documents.Overlaps(until)) break;
        }
        return documents;
    }

    /// <summary>Các dòng xuất của chính kho đó (gồm chiều xuất của phiếu chuyển kho) đã lấy hàng của một lô.</summary>
    private async Task<List<(StockMovement Movement, decimal Quantity)>> ConsumedByAsync(Guid companyId, StockMovement mv, DateOnly? pendingFrom)
    {
        if (await IsSpecificAsync(mv.ItemId)) return await LotConsumedAsync(companyId, mv);
        var history = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.WarehouseId == mv.WarehouseId && m.ItemId == mv.ItemId).OrderBy(m => m.Sequence).ToListAsync();
        IReadOnlyList<(long Sequence, decimal Quantity)> taken;
        if (await MethodForAsync(companyId, mv.WarehouseId, mv.MovementDate) != CostingMethod.Fifo)
        {
            var undone = history.Where(m => m.ReversesMovementId is not null).SelectMany(m => new[] { m.Id, m.ReversesMovementId!.Value }).ToHashSet();
            if (pendingFrom is { } from) undone.UnionWith((await PendingIssuesAsync(companyId, mv, from)).Select(m => m.Id));
            taken = CostingCalculator.AverageConsumed(history.Where(m => !undone.Contains(m.Id)).Select(m => (m.Sequence, m.Quantity)), mv.Sequence);
        }
        else
        {
            var values = await ActiveValuesAsync(history.Select(m => m.Id).ToList());
            taken = CostingCalculator.FifoConsumed(await CostedHistoryAsync(companyId, mv.WarehouseId, mv.ItemId, history, values), mv.Sequence,
                await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId)));
        }
        var bySequence = history.ToDictionary(m => m.Sequence);
        return taken.Select(t => (bySequence[t.Sequence], t.Quantity)).ToList();
    }

    /// <summary>Phiếu xuất cùng kho, cùng mặt hàng chưa có giá, từ một ngày trở đi: chỉ có ở kho bình quân cuối tháng.</summary>
    private async Task<List<StockMovement>> PendingIssuesAsync(Guid companyId, StockMovement mv, DateOnly from)
        => await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.WarehouseId == mv.WarehouseId && m.ItemId == mv.ItemId && m.Quantity < 0 && m.MovementDate >= from
                                                             && !db.StockValuations.Any(v => v.MovementId == m.Id && v.VoidedAt == null)).ToListAsync();

    /// <summary>Lượng của phiếu nhập này đã xuất hẳn sau <paramref name="date"/>: phần chênh lệch giá của lượng này vào giá vốn của ngày hóa đơn, không phải kỳ xuất.</summary>
    internal async Task<decimal> IssuedAfterAsync(Guid companyId, Guid receiptMovementId, DateOnly date)
        => MoneyMath.Round((await IssuedFromAsync(companyId, receiptMovementId, date)).Where(x => x.Movement.MovementDate > date).Sum(x => x.Quantity), MoneyMath.StorageScale);

    /// <summary>Nơi nhận phần hàng của phiếu nhập này đã xuất hẳn, theo số lượng, để người ghi sổ thấy. Số tiền ghi vào từng nơi: <see cref="IssuedSharesAsync"/> (anh duyệt 30/12/2026).</summary>
    internal async Task<IReadOnlyList<IssueDestination>> IssueDestinationsAsync(Guid companyId, Guid receiptMovementId, DateOnly date)
    {
        var issued = await IssuedFromAsync(companyId, receiptMovementId, date);
        var ids = issued.Select(x => x.Movement.CounterAccountId).OfType<Guid>().Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var docs = issued.Select(x => x.Movement.DocumentId).Distinct().ToList();
        var orders = (await (from i in db.ProductionOrderIssues.AsNoTracking() join o in db.ProductionOrders on i.OrderId equals o.Id where docs.Contains(i.StockDocumentId)
                             select new { i.StockDocumentId, o.Number, o.Status }).ToListAsync()).ToLookup(x => x.StockDocumentId);
        string? OrdersOf(IEnumerable<StockMovement> moves)
        {
            var list = moves.SelectMany(m => orders[m.DocumentId]).DistinctBy(x => x.Number).OrderBy(x => x.Number, StringComparer.Ordinal)
                .Select(x => x.Status is Hak.Domain.Production.ProductionOrderStatus.Completed or Hak.Domain.Production.ProductionOrderStatus.Closed ? $"{x.Number} (đã chốt giá thành)" : x.Number).ToList();
            return list.Count == 0 ? null : string.Join(", ", list);
        }
        return issued.GroupBy(x => x.Movement.CounterAccountId).Select(g => (Id: g.Key, Quantity: MoneyMath.Round(g.Sum(x => x.Quantity), MoneyMath.StorageScale), Orders: OrdersOf(g.Select(x => x.Movement)))).Where(g => g.Quantity > 0)
            .Select(g => g.Id is { } id ? new IssueDestination(accounts[id].Code, accounts[id].Name, g.Quantity, g.Orders) : new IssueDestination(null, "Điều chuyển kho khác", g.Quantity))
            .OrderBy(d => d.AccountCode, StringComparer.Ordinal).ToList();
    }

    /// <summary>Highest sequence used by movements or value adjustments (they share one processing order per company).</summary>
    private async Task<long> MaxSequenceAsync(Guid companyId)
    {
        var m = await db.StockMovements.Where(x => x.CompanyId == companyId).MaxAsync(x => (long?)x.Sequence) ?? 0;
        var a = await db.StockValueAdjustments.Where(x => x.CompanyId == companyId).MaxAsync(x => (long?)x.Sequence) ?? 0;
        var local = db.StockValueAdjustments.Local.Select(x => x.Sequence).DefaultIfEmpty(0).Max();
        return Math.Max(Math.Max(m, a), local);
    }

    /// <summary>Movement history merged with value-only adjustments, in processing order, for the costing calculators.</summary>
    private async Task<List<CostedMovement>> CostedHistoryAsync(Guid companyId, Guid warehouseId, Guid itemId, IReadOnlyList<StockMovement> history,
        IReadOnlyDictionary<Guid, decimal> values, DateOnly? asOf = null)
    {
        var seqById = history.ToDictionary(m => m.Id, m => m.Sequence);
        var policies = await db.CostingPolicies.AsNoTracking().Where(p => p.CompanyId == companyId && p.WarehouseId == warehouseId).OrderByDescending(p => p.EffectiveFrom).ToListAsync();
        CostingMethod? MethodAt(DateOnly d) => policies.FirstOrDefault(p => p.EffectiveFrom <= d)?.Method;
        var adjs = await db.StockValueAdjustments.AsNoTracking().Where(a => a.CompanyId == companyId && a.WarehouseId == warehouseId && a.ItemId == itemId
            && (asOf == null || a.AdjustmentDate <= asOf)).ToListAsync();
        // Đảo phiếu nhập luôn gỡ đúng lô của phiếu đó (giá trị ghi sổ là của lô đó); đảo phiếu xuất chỉ trả về lớp cũ với dòng ghi từ bản Phase43.
        return history.Select(m => new CostedMovement(m.Sequence, m.Quantity, values.TryGetValue(m.Id, out var v) ? v : null,
                ReversesSequence: m.ReversesMovementId is { } o && (m.Quantity < 0 || m.RestoresLayers) && seqById.TryGetValue(o, out var original) ? original : null))
            .Concat(adjs.Select(a => new CostedMovement(a.Sequence, 0, a.Value, seqById.GetValueOrDefault(a.TargetMovementId), Averaged: MethodAt(a.AdjustmentDate) != CostingMethod.Fifo)))
            .OrderBy(x => x.Sequence).ToList();
    }

    // ------------------------------------------------------------------ monthly average costing

    public async Task ReverseCostingRunAsync(SessionContext ctx, Guid runId, string reason)
    {
        ctx.Require(Permissions.VoucherReverse);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy lần tính giá.");
        await db.InTransactionAsync(async () =>
        {
            var run = await db.CostingRuns.FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Lần tính giá không tồn tại.");
            if (run.Status != CostingRunStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, "Lần tính giá đã bị hủy.");
            if (await db.CostingRuns.AnyAsync(r => r.CompanyId == ctx.CompanyId && r.WarehouseId == run.WarehouseId && r.Status == CostingRunStatus.Active && r.PeriodStart > run.PeriodStart))
                throw new DomainException(ErrorCodes.PeriodCosted, "Các kỳ sau đã tính giá; hủy từ kỳ gần nhất trở về trước.");
            await RequireOpenPeriodAsync(ctx.CompanyId, run.PeriodEnd);
            // Các kho chuyển hàng qua lại được tính giá cùng lúc nên giá của kho này nằm trong giá của kho kia: hủy cả nhóm.
            var group = run.GroupId is { } gid ? await db.CostingRuns.Where(r => r.CompanyId == ctx.CompanyId && r.GroupId == gid && r.Status == CostingRunStatus.Active).ToListAsync() : [run];
            foreach (var other in group.Where(o => o.Id != run.Id))
                if (await db.CostingRuns.AnyAsync(r => r.CompanyId == ctx.CompanyId && r.WarehouseId == other.WarehouseId && r.Status == CostingRunStatus.Active && r.PeriodStart > run.PeriodStart))
                    throw new DomainException(ErrorCodes.PeriodCosted, $"Kho {await WarehouseCodeAsync(other.WarehouseId)} được tính giá cùng lần này và đã tính giá kỳ sau; hủy từ kỳ gần nhất trở về trước.");
            await GuardReceiversAsync(ctx.CompanyId, group);
            foreach (var one in group)
            {
                await GuardProductionUsesAsync(ctx.CompanyId, one);
                await Trade.ConsignmentService.GuardMovementsAsync(db, ctx.CompanyId, from v in db.StockValuations join m in db.StockMovements on v.MovementId equals m.Id where v.CostingRunId == one.Id && v.VoidedAt == null select m, $"Lần tính giá {run.PeriodStart:MM/yyyy}");
                // T5: đảo các chứng từ chuyển bộ phận của giá vốn dựa trên giá trị của lần tính này (hóa đơn ghi sổ sau khi tính giá, trả về khi đảo hóa đơn).
                await UndoCostingCenterMovesAsync(ctx, one, $"Hủy tính giá: {reason}");
                foreach (var v in await db.StockValuations.Where(v => v.CostingRunId == one.Id && v.VoidedAt == null).ToListAsync())
                    v.VoidedAt = clock.UtcNow;
                if (one.VoucherId is { } vid) await engine.ReverseCoreAsync(ctx, vid, one.PeriodEnd, $"Hủy tính giá: {reason}", allowModuleOwned: true);
                one.Status = CostingRunStatus.Reversed;
                one.ReversedAt = clock.UtcNow;
                one.ReversedBy = ctx.UserId;
                await audit.AppendAsync(ctx.CompanyId, ctx, "costing.reverse", "costing_run", one.Id.ToString(), new { reason, group = run.GroupId });
            }
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Giá vật tư của lần tính này đã đi vào giá thành thì phải hủy giá thành trước (thứ tự ngược phụ thuộc); lệnh sản xuất đã hoàn thành thì giá thành đã chốt (chị chốt 24/10/2026).</summary>
    private async Task GuardProductionUsesAsync(Guid companyId, CostingRun run)
    {
        var valued = from v in db.StockValuations join m in db.StockMovements on v.MovementId equals m.Id where v.CostingRunId == run.Id && v.VoidedAt == null select m;
        var orders = await (from m in valued join i in db.ProductionOrderIssues on m.DocumentId equals i.StockDocumentId join o in db.ProductionOrders on i.OrderId equals o.Id
                            where o.Status == Hak.Domain.Production.ProductionOrderStatus.Completed || o.Status == Hak.Domain.Production.ProductionOrderStatus.Closed
                            select o.Number).Distinct().ToListAsync();
        if (orders.Count > 0) throw new DomainException(ErrorCodes.PeriodCosted, $"Giá xuất vật tư kỳ {run.PeriodStart:MM/yyyy} đã vào giá thành đã chốt của lệnh {string.Join(", ", orders.Order().Take(5))}; không hủy lần tính giá này được.");
        var returned = await (from m in valued join i in db.ProductionOrderIssues on m.DocumentId equals i.StockDocumentId join r in db.ProductionOrderIssues on i.OrderId equals r.OrderId
                              join d in db.StockDocuments on r.StockDocumentId equals d.Id
                              where i.Kind == Hak.Domain.Production.ProductionDocumentKind.MaterialIssue && r.Kind == Hak.Domain.Production.ProductionDocumentKind.MaterialReturn
                                    && (d.Status == StockDocumentStatus.Draft || d.Status == StockDocumentStatus.Posted) select d.Number).Distinct().ToListAsync();
        if (returned.Count > 0) throw new DomainException(ErrorCodes.PeriodCosted, $"Giá xuất vật tư kỳ {run.PeriodStart:MM/yyyy} đã dùng cho phiếu trả nguyên vật liệu {string.Join(", ", returned.Order().Take(5))}; đảo hoặc hủy phiếu trả trước.");
        var objects = await (from m in valued join c in db.CostObjects on m.CounterAccountId equals c.WipAccountId join r in db.ProductionCostRuns on c.Id equals r.CostObjectId
                             where c.CompanyId == companyId && r.Status == Hak.Domain.Production.ProductionRunStatus.Active && r.PeriodEnd >= run.PeriodStart
                             select c.Code).Distinct().ToListAsync();
        if (objects.Count > 0) throw new DomainException(ErrorCodes.PeriodCosted, $"Đã tính giá thành {string.Join(", ", objects)} dựa trên giá xuất vật tư này; hủy lần tính giá thành trước.");
    }

    // ------------------------------------------------------------------ reports

    /// <summary>Giá trị từng dòng của một phiếu đã ghi sổ kho. Phiếu chuyển kho có hai biến động mỗi dòng: lấy chiều xuất để không cộng đôi.</summary>
    public async Task<IReadOnlyList<StockLineValueRow>> DocumentValuesAsync(SessionContext ctx, Guid documentId)
    {
        ctx.Require(Permissions.VoucherView);
        var type = await db.StockDocuments.Where(d => d.Id == documentId && d.CompanyId == ctx.CompanyId).Select(d => (StockDocumentType?)d.Type).FirstOrDefaultAsync()
                   ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu kho không tồn tại.");
        var q = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.DocumentId == documentId);
        if (type == StockDocumentType.Transfer) q = q.Where(m => m.Quantity < 0);
        var moves = await q.ToListAsync();
        var values = await ActiveValuesAsync(q, moves.Select(m => m.Id).ToHashSet());
        return moves.GroupBy(m => m.LineNo).OrderBy(g => g.Key)
            .Select(g => new StockLineValueRow(g.Key, g.All(m => values.ContainsKey(m.Id)) ? Math.Abs(g.Sum(m => values[m.Id])) : null)).ToList();
    }

    /// <summary>
    /// Giá trị cả phiếu để tìm theo số tiền: phiếu đã vào sổ kho lấy theo sổ (phiếu chưa tính giá xong thì không có trong kết quả), phiếu chưa vào sổ lấy số tiền nhập trên dòng.
    /// Xem giá trị sổ kho cần quyền xem chứng từ như <see cref="DocumentValuesAsync"/>.
    /// </summary>
    public async Task<Dictionary<Guid, decimal>> DocumentAmountsAsync(SessionContext ctx, IQueryable<StockDocument> docs)
    {
        ctx.Require(Permissions.VoucherView);
        var entered = await docs.Select(d => new { d.Id, d.Type, Amounts = d.Lines.Select(l => l.Amount).ToList() }).AsSplitQuery().ToListAsync();
        var scope = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && docs.Any(d => d.Id == m.DocumentId && (d.Type != StockDocumentType.Transfer || m.Quantity < 0)));
        var moves = await scope.Select(m => new { m.Id, m.DocumentId }).ToListAsync();
        var values = await ActiveValuesAsync(scope, moves.Select(m => m.Id).ToHashSet());
        var booked = moves.GroupBy(m => m.DocumentId).ToDictionary(g => g.Key, g => g.All(m => values.ContainsKey(m.Id)) ? Math.Abs(g.Sum(m => values[m.Id])) : (decimal?)null);
        var result = new Dictionary<Guid, decimal>();
        foreach (var d in entered)
        {
            var amount = booked.TryGetValue(d.Id, out var b) ? b : d.Type == StockDocumentType.Receipt ? d.Amounts.Sum(a => a) : null;
            if (amount is { } x) result[d.Id] = x;
        }
        return result;
    }

    /// <summary>Số lượng tồn theo sổ kho đến hết một ngày, KHÔNG kèm giá trị: dùng cho kiểm kê của người chỉ có quyền phiếu kho.</summary>
    public async Task<IReadOnlyList<StockQuantityRow>> QuantitiesAsync(SessionContext ctx, DateOnly asOf, Guid? warehouseId = null)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.StockDocument);
        var rows = await (from m in db.StockMovements join i in db.Items on m.ItemId equals i.Id join w in db.Warehouses on m.WarehouseId equals w.Id
                          where m.CompanyId == ctx.CompanyId && m.MovementDate <= asOf && (warehouseId == null || m.WarehouseId == warehouseId)
                          select new { WarehouseId = w.Id, WarehouseCode = w.Code, i.Id, i.Code, i.Name, i.Unit, m.Quantity }).AsNoTracking().ToListAsync();
        return rows.GroupBy(r => (r.WarehouseId, r.WarehouseCode, r.Id, r.Code, r.Name, r.Unit))
            .Select(g => new StockQuantityRow(g.Key.WarehouseId, g.Key.WarehouseCode, g.Key.Id, g.Key.Code, g.Key.Name, g.Key.Unit, g.Sum(r => r.Quantity)))
            .OrderBy(r => r.WarehouseCode, StringComparer.Ordinal).ThenBy(r => r.ItemCode, StringComparer.Ordinal).ToList();
    }

    /// <summary>Nhập – xuất – tồn per warehouse/item. Issues not yet costed are counted in PendingOutQty and carry no value yet.</summary>
    public async Task<IReadOnlyList<InventorySummaryRow>> SummaryAsync(SessionContext ctx, DateOnly from, DateOnly to, Guid? warehouseId = null)
    {
        ctx.Require(Permissions.ReportView);
        return await SummaryCoreAsync(ctx.CompanyId, from, to, warehouseId);
    }

    internal async Task<IReadOnlyList<InventorySummaryRow>> SummaryCoreAsync(Guid companyId, DateOnly from, DateOnly to, Guid? warehouseId = null)
    {
        var q = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.MovementDate <= to);
        if (warehouseId is not null) q = q.Where(m => m.WarehouseId == warehouseId);
        var moves = await q.ToListAsync();
        var values = await ActiveValuesAsync(q, moves.Select(m => m.Id).ToHashSet());
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId).ToDictionaryAsync(i => i.Id);
        var whs = await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == companyId).ToDictionaryAsync(w => w.Id);
        var labels = await Regime.RegimeResolver.LabelsAsync(db, companyId, to);
        var adjQ = db.StockValueAdjustments.AsNoTracking().Where(a => a.CompanyId == companyId && a.AdjustmentDate <= to);
        if (warehouseId is not null) adjQ = adjQ.Where(a => a.WarehouseId == warehouseId);
        var adjs = await adjQ.ToListAsync();
        return moves.GroupBy(m => (m.WarehouseId, m.ItemId)).Select(g =>
        {
            decimal V(StockMovement m) => values.GetValueOrDefault(m.Id);
            var before = g.Where(m => m.MovementDate < from).ToList();
            var inside = g.Where(m => m.MovementDate >= from).ToList();
            var ins = inside.Where(m => m.Quantity > 0).ToList();
            var outs = inside.Where(m => m.Quantity < 0).ToList();
            var it = items[g.Key.ItemId];
            var adj = adjs.Where(a => a.WarehouseId == g.Key.WarehouseId && a.ItemId == g.Key.ItemId).ToList();
            var oq = before.Sum(m => m.Quantity); var ov = before.Sum(V) + adj.Where(a => a.AdjustmentDate < from).Sum(a => a.Value);
            var iq = ins.Sum(m => m.Quantity); var iv = ins.Sum(V) + adj.Where(a => a.AdjustmentDate >= from).Sum(a => a.Value);
            var xq = -outs.Sum(m => m.Quantity); var xv = -outs.Sum(V);
            return new InventorySummaryRow(g.Key.WarehouseId, whs[g.Key.WarehouseId].Code, it.Id, it.Code, it.Name, it.Unit, oq, ov, iq, iv, xq, xv,
                oq + iq - xq, ov + iv - xv, -g.Where(m => !values.ContainsKey(m.Id) && m.Quantity < 0).Sum(m => m.Quantity),
                it.InventoryAccountId is { } acc ? labels[acc].Code : null, it.InventoryAccountId is { } acn ? labels[acn].Name : null);
        }).OrderBy(r => r.WarehouseCode, StringComparer.Ordinal).ThenBy(r => r.ItemCode, StringComparer.Ordinal).ToList();
    }

    /// <summary>Thẻ kho: movements with running quantity; running value is shown only while every movement so far is valued.</summary>
    public async Task<IReadOnlyList<StockCardRow>> StockCardAsync(SessionContext ctx, Guid warehouseId, Guid itemId, DateOnly from, DateOnly to)
        => (await StockBookAsync(ctx, warehouseId, itemId, from, to)).Rows;

    public async Task<StockBook> StockBookAsync(SessionContext ctx, Guid warehouseId, Guid itemId, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư không tồn tại.");
        var wh = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == warehouseId && w.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Kho không tồn tại.");
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        var moves = await (from m in db.StockMovements
                           join d in db.StockDocuments on m.DocumentId equals d.Id
                           where m.CompanyId == ctx.CompanyId && m.WarehouseId == warehouseId && m.ItemId == itemId && m.MovementDate <= to
                           orderby m.Sequence
                           select new { m, d.Number, d.Description, d.DocumentDate }).AsNoTracking().ToListAsync();
        var values = await ActiveValuesAsync(moves.Select(x => x.m.Id).ToList());
        var adjs = await (from a in db.StockValueAdjustments
                          join i in db.CommercialInvoices on a.SourceInvoiceId equals (Guid?)i.Id into ij
                          from i in ij.DefaultIfEmpty()
                          where a.CompanyId == ctx.CompanyId && a.WarehouseId == warehouseId && a.ItemId == itemId && a.AdjustmentDate <= to
                          select new { A = a, InvoiceNumber = i == null ? null : i.Number, InvoiceDate = i == null ? (DateOnly?)null : i.InvoiceDate }).AsNoTracking().ToListAsync();
        decimal qty = 0, openQty = 0; decimal? val = 0, openVal = 0;
        var rows = new List<StockCardRow>();
        var events = moves.Select((x, i) => (Seq: x.m.Sequence, Move: i, Adj: -1)).Concat(adjs.Select((x, i) => (Seq: x.A.Sequence, Move: -1, Adj: i))).OrderBy(e => e.Seq).ToList();
        foreach (var e in events)
        {
            if (e.Adj >= 0)
            {
                var (a, number, day) = (adjs[e.Adj].A, adjs[e.Adj].InvoiceNumber, adjs[e.Adj].InvoiceDate);
                val += a.Value;
                // Điều chỉnh giá trị của lô đã nhập thuộc cột nhập, giống bảng nhập xuất tồn.
                if (a.AdjustmentDate >= from) rows.Add(new StockCardRow(a.AdjustmentDate, number ?? "ĐCGT", a.Reason, 0, 0, a.Value, qty, val, DocumentDate: day ?? a.AdjustmentDate, InValue: a.Value));
                else openVal += a.Value;
                continue;
            }
            var x = moves[e.Move];
            var q = x.m.Quantity;
            qty += q;
            var has = values.TryGetValue(x.m.Id, out var v);
            val = has ? val + v : null;
            if (x.m.MovementDate < from) { openQty += q; openVal = has ? openVal + v : null; continue; }
            rows.Add(new StockCardRow(x.m.MovementDate, x.Number, x.Description, q > 0 ? q : 0, q < 0 ? -q : 0, has ? Math.Abs(v) : null, qty, val, x.m.DocumentId, x.m.LineNo, x.DocumentDate,
                x.m.CounterAccountId is { } c ? labels[c].Code : null, has && q != 0 ? Math.Round(v / q, 4, MidpointRounding.AwayFromZero) : null, has && q > 0 ? v : null, has && q < 0 ? -v : null));
        }
        var account = item.InventoryAccountId is { } acc ? labels[acc] : null;
        return new StockBook(wh.Code, wh.Name, item.Code, item.Name, item.Unit, account?.Code, account?.Name, from, to, openQty, openVal, rows,
            rows.Sum(r => r.InQty), rows.Sum(r => r.InValue ?? 0), rows.Sum(r => r.OutQty), rows.Sum(r => r.OutValue ?? 0), qty, val, moves.Count(x => !values.ContainsKey(x.m.Id)));
    }

    /// <summary>Giải thích giá của một dòng xuất (hoặc chiều xuất của phiếu điều chuyển): dựng lại đúng lịch sử trước dòng đó bằng cùng bộ tính đã dùng khi ghi sổ.</summary>
    public async Task<IssueCostExplanation> ExplainIssueCostAsync(SessionContext ctx, Guid documentId, int lineNo)
    {
        ctx.Require(Permissions.ReportView);
        var mv = await db.StockMovements.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.DocumentId == documentId && m.LineNo == lineNo && m.Quantity < 0)
                 ?? throw new DomainException(ErrorCodes.NotFound, "Dòng này không phải dòng xuất kho đã ghi sổ.");
        var doc = await db.StockDocuments.AsNoTracking().FirstAsync(d => d.Id == documentId);
        if (mv.ReversesMovementId is not null) throw new DomainException(ErrorCodes.ValidationFailed, $"Phiếu {doc.Number} đảo một phiếu nhập: giá trị lấy đúng bằng phiếu gốc, không tính lại.");
        var item = await db.Items.AsNoTracking().FirstAsync(i => i.Id == mv.ItemId);
        var wh = await db.Warehouses.AsNoTracking().FirstAsync(w => w.Id == mv.WarehouseId);
        var valuation = await db.StockValuations.AsNoTracking().FirstOrDefaultAsync(v => v.MovementId == mv.Id && v.VoidedAt == null);
        var method = Specific(item) ? CostingMethod.SpecificIdentification : await MethodForAsync(ctx.CompanyId, mv.WarehouseId, mv.MovementDate);
        var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId));
        var qty = -mv.Quantity;
        decimal? value = valuation is null ? null : -valuation.Value;
        decimal baseQty = 0, baseValue = 0;
        IReadOnlyList<IssueLayer> layers = [];
        var voucherId = doc.VoucherId;
        if (method == CostingMethod.SpecificIdentification)
            // Đích danh: mỗi lô, số sê-ri xuất theo giá trị đang tồn của chính nó ở kho; dòng "lớp" là từng lô đã lấy.
            layers = (await (from e in db.StockLotEntries.AsNoTracking() join l in db.StockLots on e.LotId equals l.Id where e.MovementId == mv.Id orderby l.Code select new { l.Code, l.ExpiryDate, e.Quantity, e.Value }).ToListAsync())
                .Select(e => new IssueLayer($"{(item.TracksSerial ? "Số sê-ri" : "Lô")} {e.Code}", e.ExpiryDate, -e.Quantity, -(e.Value ?? 0))).ToList();
        else if (method == CostingMethod.MonthlyAverage)
        {
            if (valuation?.CostingRunId is { } runId)
            {
                var run = await db.CostingRuns.AsNoTracking().FirstAsync(r => r.Id == runId);
                voucherId = run.VoucherId;
                using var json = JsonDocument.Parse(run.ResultJson);
                var row = json.RootElement.EnumerateArray().First(e => e.GetProperty("item").GetString() == item.Code);
                (baseQty, baseValue) = (row.GetProperty("totalQty").GetDecimal(), row.GetProperty("totalValue").GetDecimal());
            }
        }
        else
        {
            var history = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.WarehouseId == mv.WarehouseId && m.ItemId == mv.ItemId && m.Sequence < mv.Sequence).OrderBy(m => m.Sequence).ToListAsync();
            var costed = (await CostedHistoryAsync(ctx.CompanyId, mv.WarehouseId, mv.ItemId, history, await ActiveValuesAsync(history.Select(m => m.Id).ToList()))).Where(m => m.Sequence < mv.Sequence).ToList();
            (baseQty, baseValue) = (costed.Sum(m => m.Quantity), costed.Sum(m => m.Value ?? 0));
            if (method == CostingMethod.Fifo)
            {
                var used = CostingCalculator.FifoConsumption(costed, qty, dp);
                var bySeq = history.ToDictionary(m => m.Sequence, m => m.DocumentId);
                var ids = used.Select(u => bySeq[u.Sequence]).Distinct().ToList();
                var docs = await db.StockDocuments.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id);
                layers = used.Select(u => new IssueLayer(docs[bySeq[u.Sequence]].Number, docs[bySeq[u.Sequence]].PostingDate, u.Quantity, u.Value)).ToList();
            }
        }
        var unit = value is { } val0 ? MoneyMath.Round(method is CostingMethod.Fifo or CostingMethod.SpecificIdentification || baseQty == 0 ? val0 / qty : baseValue / baseQty, 4) : (decimal?)null;
        var rounding = value is { } val1 && method is not (CostingMethod.Fifo or CostingMethod.SpecificIdentification) && baseQty != 0 ? MoneyMath.Round(val1 - baseValue * qty / baseQty, 4) : 0;
        var number = voucherId is null ? null : await db.Vouchers.Where(v => v.Id == voucherId).Select(v => v.Number).FirstOrDefaultAsync();
        return new IssueCostExplanation(doc.Number, lineNo, item.Code, item.Unit, wh.Code, method, qty, value, baseQty, baseValue, unit, rounding, layers, valuation?.CostingRunId, voucherId, number);
    }

    /// <summary>Inventory subledger (Σ valuations) vs GL balance of each inventory account.</summary>
    public async Task<IReadOnlyList<InventoryReconcileRow>> ReconcileAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        return await ReconcileCoreAsync(ctx.CompanyId, asOf);
    }

    private async Task<IReadOnlyList<InventoryReconcileRow>> ReconcileCoreAsync(Guid companyId, DateOnly asOf)
    {
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId).ToDictionaryAsync(i => i.Id);
        var movesQ = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.MovementDate <= asOf);
        var moves = await movesQ.ToListAsync();
        var values = await ActiveValuesAsync(movesQ, moves.Select(m => m.Id).ToHashSet());
        var adjs = await db.StockValueAdjustments.AsNoTracking().Where(a => a.CompanyId == companyId && a.AdjustmentDate <= asOf).ToListAsync();
        var unposted = await UnpostedCostingAsync(companyId, asOf);
        var rows = new List<InventoryReconcileRow>();
        foreach (var accId in items.Values.Where(i => i.InventoryAccountId != null).Select(i => i.InventoryAccountId!.Value).Distinct())
        {
            var acc = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == accId);
            var accMoves = moves.Where(m => items[m.ItemId].InventoryAccountId == accId).ToList();
            var stock = accMoves.Sum(m => values.GetValueOrDefault(m.Id)) + adjs.Where(a => items[a.ItemId].InventoryAccountId == accId).Sum(a => a.Value);
            var ledger = (await db.JournalLines.Where(l => l.CompanyId == companyId && l.AccountId == accId && l.PostingDate <= asOf)
                .GroupBy(l => l.Side).Select(g => new { g.Key, T = g.Sum(x => x.Amount) }).ToListAsync()).Sum(x => (int)x.Key * x.T);
            var pending = accMoves.Where(m => m.Quantity < 0 && !values.ContainsKey(m.Id)).ToList();
            rows.Add(new InventoryReconcileRow(accId, acc.Code, stock, ledger, stock - ledger, -pending.Sum(m => m.Quantity),
                unposted.Where(u => items[u.ItemId].InventoryAccountId == accId).Sum(u => u.Value), pending.Select(m => (m.DocumentId, m.LineNo)).Distinct().Count()));
        }
        return rows;
    }

    /// <summary>
    /// Giá trị xuất đã tính bằng lần tính giá bình quân cuối tháng còn hiệu lực, của vận động đến ngày <paramref name="asOf"/>, mà bút toán của lần tính ghi sau ngày đó
    /// (ngày cuối kỳ): sổ kho đã giảm, sổ cái chưa. Dùng để tách chênh do thời điểm khỏi chênh thật khi đối chiếu giữa tháng.
    /// </summary>
    private async Task<List<(Guid ItemId, decimal Value)>> UnpostedCostingAsync(Guid companyId, DateOnly asOf)
    {
        var rows = await (from v in db.StockValuations.AsNoTracking()
                          join m in db.StockMovements.AsNoTracking() on v.MovementId equals m.Id
                          join r in db.CostingRuns.AsNoTracking() on v.CostingRunId equals r.Id
                          join vo in db.Vouchers.AsNoTracking() on r.VoucherId equals vo.Id
                          where v.CompanyId == companyId && v.VoidedAt == null && r.Status == CostingRunStatus.Active && m.MovementDate <= asOf && vo.PostingDate > asOf
                          select new { m.ItemId, v.Value }).ToListAsync();
        return rows.Select(r => (r.ItemId, r.Value)).ToList();
    }

    /// <summary>Các dòng phiếu xuất đến ngày <paramref name="asOf"/> chưa có giá vốn (bình quân cuối tháng chưa tính giá), không kể vận động đã đảo.</summary>
    public async Task<IReadOnlyList<PendingIssueLine>> PendingIssuesAsync(Guid companyId, DateOnly asOf)
    {
        var rows = await (from m in db.StockMovements join d in db.StockDocuments on m.DocumentId equals d.Id join i in db.Items on m.ItemId equals i.Id
                          where m.CompanyId == companyId && m.MovementDate <= asOf && m.Quantity < 0 && !db.StockValuations.Any(v => v.MovementId == m.Id && v.VoidedAt == null)
                                && m.ReversesMovementId == null && !db.StockMovements.Any(r => r.ReversesMovementId == m.Id)
                          select new { d.Id, d.Number, m.LineNo, m.MovementDate, m.WarehouseId, i.Code, i.Unit, m.Quantity }).AsNoTracking().ToListAsync();
        return rows.Select(r => new PendingIssueLine(r.Id, r.Number, r.LineNo, r.MovementDate, r.WarehouseId, r.Code, r.Unit, -r.Quantity))
            .OrderBy(r => r.MovementDate).ThenBy(r => r.DocumentNumber, StringComparer.Ordinal).ThenBy(r => r.LineNo).ToList();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Documents must be posted in date order per warehouse/item (no backdating before a later movement) and never
    /// into a month already costed. Returns the warehouse's costing method on that date.
    /// </summary>
    private async Task<CostingMethod> GuardOrderAsync(Guid companyId, Guid warehouseId, Guid itemId, DateOnly date)
    {
        var method = await MethodForAsync(companyId, warehouseId, date);
        var last = await db.StockMovements.Where(m => m.CompanyId == companyId && m.WarehouseId == warehouseId && m.ItemId == itemId)
            .MaxAsync(m => (DateOnly?)m.MovementDate);
        var lastAdj = await db.StockValueAdjustments.Where(a => a.CompanyId == companyId && a.WarehouseId == warehouseId && a.ItemId == itemId)
            .MaxAsync(a => (DateOnly?)a.AdjustmentDate);
        if (lastAdj is { } la && (last is null || la > last)) last = la;
        var local = db.StockMovements.Local.Where(m => m.WarehouseId == warehouseId && m.ItemId == itemId).Select(m => (DateOnly?)m.MovementDate).Max();
        if ((last is { } l && l > date) || (local is { } lc && lc > date))
            throw new DomainException(ErrorCodes.StockBackdated,
                $"Kho đã có nghiệp vụ của vật tư này sau ngày {date.Vn()}; không ghi sổ lùi ngày để không làm sai giá xuất đã tính.");
        await GuardCostedAsync(companyId, warehouseId, date);
        return method;
    }

    private async Task GuardCostedAsync(Guid companyId, Guid warehouseId, DateOnly date)
    {
        if (await db.CostingRuns.AnyAsync(r => r.CompanyId == companyId && r.WarehouseId == warehouseId && r.Status == CostingRunStatus.Active && r.PeriodEnd >= date))
            throw new DomainException(ErrorCodes.PeriodCosted, $"Kho đã tính giá bình quân cho kỳ chứa hoặc sau ngày {date.Vn()}; hủy lần tính giá trước.");
    }

    private async Task<decimal?> IssueValueAsync(Guid companyId, Guid warehouseId, Guid itemId, decimal qty, CostingMethod method, int dp)
    {
        var scope = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.WarehouseId == warehouseId && m.ItemId == itemId);
        var stored = await scope.OrderBy(m => m.Sequence).ToListAsync();
        var history = stored.Concat(db.StockMovements.Local.Where(m => m.WarehouseId == warehouseId && m.ItemId == itemId && db.Entry(m).State == EntityState.Added))
            .OrderBy(m => m.Sequence).ToList();
        var values = await ActiveValuesAsync(scope, history.Select(m => m.Id).ToHashSet());

        if (method == CostingMethod.MonthlyAverage)
        {
            var onHand = history.Sum(m => m.Quantity);
            if (qty > onHand) throw new DomainException(ErrorCodes.InsufficientStock, $"Không đủ tồn kho: cần {qty}, hiện có {onHand}.");
            return null; // valued by the month-end run
        }
        var costed = await CostedHistoryAsync(companyId, warehouseId, itemId, history, values);
        if (method != CostingMethod.Fifo) return CostingCalculator.MovingAverage(costed, qty, dp).Value;
        var fifo = CostingCalculator.Fifo(costed, qty, dp);
        // Kho đổi từ bình quân sang: chính sách có thể đặt trước, rồi năm cũ còn phát sinh thêm, nên kiểm lại ở mỗi lần xuất.
        var book = costed.Sum(m => m.Value ?? 0);
        if (fifo.ValueOnHandBefore != book && await db.CostingPolicies.AnyAsync(p => p.CompanyId == companyId && p.WarehouseId == warehouseId && p.Method != CostingMethod.Fifo))
            throw FifoMismatch($"{await db.Items.Where(i => i.Id == itemId).Select(i => i.Code).FirstAsync()}: lớp FIFO {fifo.ValueOnHandBefore.Vn()}, sổ kho {book.Vn()}");
        return fifo.Value;
    }

    private async Task<StockMovement> AddMovementAsync(StockDocument doc, StockDocumentLine line, Guid warehouseId, decimal qty, decimal? value, long seq, Guid? counter, Guid? partner)
    {
        var m = new StockMovement
        {
            Id = Ids.New(), CompanyId = doc.CompanyId, WarehouseId = warehouseId, ItemId = line.ItemId, DocumentId = doc.Id, LineNo = line.LineNo,
            MovementDate = doc.PostingDate, Sequence = seq, Quantity = qty, CounterAccountId = counter, PartnerId = partner,
        };
        db.StockMovements.Add(m);
        if (value is { } v)
            db.StockValuations.Add(new StockValuation { Id = Ids.New(), CompanyId = doc.CompanyId, MovementId = m.Id, Value = v, CreatedAt = clock.UtcNow });
        await Task.CompletedTask;
        return m;
    }

    /// <summary>Active valuation per movement, merging rows pending in this unit of work.</summary>
    private async Task<Dictionary<Guid, decimal>> ActiveValuesAsync(IReadOnlyCollection<Guid> movementIds)
    {
        var result = new Dictionary<Guid, decimal>();
        foreach (var chunk in movementIds.Chunk(500))
            foreach (var v in await db.StockValuations.AsNoTracking().Where(v => chunk.Contains(v.MovementId) && v.VoidedAt == null).ToListAsync())
                result[v.MovementId] = v.Value;
        MergePendingValuations(result, movementIds);
        return result;
    }

    /// <summary>
    /// Same result as <see cref="ActiveValuesAsync(IReadOnlyCollection{Guid})"/> for the movements selected by <paramref name="scope"/>, but in ONE joined query
    /// instead of one query per 500 ids (đo 21/10/2026: lịch sử 100.000 biến động = 200 truy vấn mỗi dòng xuất).
    /// </summary>
    private async Task<Dictionary<Guid, decimal>> ActiveValuesAsync(IQueryable<StockMovement> scope, IReadOnlyCollection<Guid> movementIds)
    {
        var rows = await (from v in db.StockValuations.AsNoTracking() join m in scope on v.MovementId equals m.Id where v.VoidedAt == null select new { v.MovementId, v.Value }).ToListAsync();
        var result = new Dictionary<Guid, decimal>(rows.Count);
        foreach (var r in rows) result[r.MovementId] = r.Value;
        MergePendingValuations(result, movementIds);
        return result;
    }

    private void MergePendingValuations(Dictionary<Guid, decimal> result, IReadOnlyCollection<Guid> movementIds)
    {
        var wanted = movementIds as ISet<Guid> ?? movementIds.ToHashSet();
        foreach (var e in db.ChangeTracker.Entries<StockValuation>())
        {
            if (!wanted.Contains(e.Entity.MovementId)) continue;
            if (e.Entity.VoidedAt is null) result[e.Entity.MovementId] = e.Entity.Value;
            else result.Remove(e.Entity.MovementId);
        }
    }

    /// <summary>Adds one Dr/Cr pair; the partner goes on whichever side's account requires it.</summary>
    public const string DirectMaterialRole = "PROD_MATERIAL_DIRECT";

    /// <summary>
    /// Phiếu xuất, trả nguyên vật liệu của lệnh sản xuất trong năm áp dụng TT99 đi qua tài khoản chi phí nguyên vật liệu trực tiếp (621) rồi chuyển ngay sang tài khoản dở dang của lệnh trong cùng chứng từ:
    /// 621 không có số dư, giá thành theo lệnh và bước kết chuyển cuối kỳ không đổi. TT133 (Điều 26) ghi thẳng tài khoản dở dang. Sổ kho vẫn giữ đối ứng là tài khoản dở dang của lệnh.
    /// </summary>
    internal static async Task<Dictionary<Guid, Guid?>> MaterialViaAsync(HakDbContext db, Guid companyId, DateOnly date, IReadOnlyCollection<Guid> documents)
    {
        var ids = await db.ProductionOrderIssues.AsNoTracking()
            .Where(i => i.CompanyId == companyId && documents.Contains(i.StockDocumentId)
                        && (i.Kind == Domain.Production.ProductionDocumentKind.MaterialIssue || i.Kind == Domain.Production.ProductionDocumentKind.MaterialReturn))
            .Select(i => i.StockDocumentId).Distinct().ToListAsync();
        if (ids.Count == 0 || Regime.RegimeChangeService.PackOf((await Regime.RegimeResolver.AtAsync(db, companyId, date)).Code) != "TT99") return [];
        var account = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == DirectMaterialRole).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        if (account is null)   // chưa ánh xạ: dùng 621 khi chỉ có một tài khoản ghi sổ được
        {
            var found = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && a.IsPostable && a.IsActive && a.Code.StartsWith("621")).Select(a => a.Id).Take(2).ToListAsync();
            account = found.Count == 1 ? found[0] : throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {DirectMaterialRole} (chi phí nguyên vật liệu trực tiếp 621, dùng khi xuất vật tư cho lệnh sản xuất theo TT99).");
        }
        return ids.ToDictionary(i => i, _ => account);
    }

    /// <param name="debitCenter">Bộ phận của dòng Nợ (bên chi phí khi xuất); bên tồn kho không gắn bộ phận.</param>
    private static void AddGl(List<VoucherLineInput> lines, Guid debitAccount, Guid creditAccount, Guid? partner, decimal amount, string? description, bool debitPartner = false,
        Guid? debitCenter = null, Guid? creditCenter = null)
    {
        if (amount == 0) return;
        lines.Add(new VoucherLineInput(debitAccount, Side.Debit, amount, debitPartner ? partner : null, Description: description, CostCenterId: debitCenter));
        lines.Add(new VoucherLineInput(creditAccount, Side.Credit, amount, debitPartner ? null : partner, Description: description, CostCenterId: creditCenter));
    }

    private async Task<int> DecimalsAsync(Company company)
        => await db.Currencies.Where(c => c.Code == company.FunctionalCurrency).Select(c => c.DecimalPlaces).FirstAsync();

    private async Task<Warehouse> LoadWarehouseAsync(SessionContext ctx, Guid id)
        => await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == ctx.CompanyId && w.IsActive)
           ?? throw new DomainException(ErrorCodes.NotFound, "Kho không tồn tại hoặc ngừng sử dụng.");

    private async Task RequireOpenPeriodAsync(Guid companyId, DateOnly date)
    {
        var p = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.StartDate <= date && x.EndDate >= date)
                ?? throw new DomainException(ErrorCodes.PeriodNotFound, $"Không có kỳ kế toán chứa ngày {date.Vn()}.");
        if (p.Status == PeriodStatus.Locked) throw new DomainException(ErrorCodes.PeriodLocked, $"Kỳ {p.StartDate:MM/yyyy} đã khóa sổ.");
    }

    private Task<string> NextNumberAsync(Guid companyId, FiscalYear fy, string prefix) => Numbering.NextAsync(db, companyId, fy, "STK-" + prefix);
}
