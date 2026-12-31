using Hak.Application.Inventory;
using Hak.Application.Setup;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

public sealed record WarehouseRequest(string Code, string Name);
public sealed record CostCenterRef(Guid? CostCenterId);
public sealed record ReserveRequest(Guid? WarehouseId);
public sealed record ItemCommercialRequest(decimal? SalePrice, decimal? DefaultVatRate, decimal? MinStock, decimal? ReorderQty);
public sealed record ItemAltUnitRequest(string? AltUnit, decimal? AltFactor);
public sealed record ServiceItemRequest(string Code, string Name, string Unit, string? RevenueAccountCode, string? ExpenseAccountCode, Guid? GroupId = null, bool IsPassThroughFee = false, string? LiabilityAccountCode = null);
public sealed record ItemRequest(string Code, string Name, string Unit, string InventoryAccountCode, bool TracksDryness = false, Guid? GroupId = null);
public sealed record CostingPolicyRequest(Guid WarehouseId, CostingMethod Method, DateOnly EffectiveFrom, string Note);
public sealed record CostingRunRequest(Guid WarehouseId, Guid PeriodId);

public sealed record RequiresQcRequest(bool Requires);
public sealed record ItemTrackingRequest(bool TracksLot, bool TracksSerial, bool SpecificIdentification);

/// <summary>Sửa tên / đơn vị / trạng thái dùng: gửi kèm giá trị đang xem để không ghi đè thay đổi của người khác.</summary>
public sealed record CatalogBasicsRequest(CatalogBasics Seen, CatalogBasics Next);

public sealed record UnitMapRequest(string From, string To, int SeenItems);

public static class InventoryEndpoints
{
    private static object Dto(StockDocument d) => new
    {
        d.Id, d.Number, type = d.Type.ToString(), d.WarehouseId, d.ToWarehouseId, d.DocumentDate, d.PostingDate, d.Description, d.PartnerId,
        status = d.Status.ToString(), d.VoucherId, d.ReversesDocumentId, d.InventoryCountId, d.CreatedBy, d.RowVersion,
        lines = d.Lines.OrderBy(l => l.LineNo).Select(l => new { l.LineNo, l.ItemId, l.Quantity, l.Amount, l.CounterAccountId, l.Description, l.OrderId, l.OrderLineNo, l.SourceInvoiceId, l.CostCenterId, lots = StockService.LotsOf(l.LotsJson) }),
    };

    public static void MapInventoryEndpoints(this WebApplication app)
    {
        // Danh mục đơn vị tính: thêm, sửa tên, ngừng dùng; thống kê cách ghi trên vật tư; gộp cách ghi cũ vào mã danh mục khi người dùng xác nhận.
        app.MapGet("/api/units", async (HttpContext http, Hak.Application.Setup.UnitService s) => Results.Ok(await s.ListAsync(await http.SessionAsync())));
        app.MapPost("/api/units", async (HttpContext http, Hak.Application.Setup.UnitInput r, Hak.Application.Setup.UnitService s) => Results.Ok(new { (await s.SaveAsync(await http.SessionAsync(), null, r)).Id }));
        app.MapPut("/api/units/{id:guid}", async (HttpContext http, Guid id, long? rowVersion, Hak.Application.Setup.UnitInput r, Hak.Application.Setup.UnitService s) => Results.Ok(new { (await s.SaveAsync(await http.SessionAsync(), id, r, rowVersion)).Id }));
        app.MapGet("/api/units/usage", async (HttpContext http, Hak.Application.Setup.UnitService s) => Results.Ok(await s.UsageAsync(await http.SessionAsync())));
        app.MapPost("/api/units/map", async (HttpContext http, UnitMapRequest r, Hak.Application.Setup.UnitService s) => Results.Ok(await s.MapAsync(await http.SessionAsync(), r.From, r.To, r.SeenItems)));
        var api = app.MapGroup("/api");

        api.MapGet("/warehouses", async (HttpContext http, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.RequireAny(Permissions.VoucherView, Permissions.StockDocument);
            var whs = await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == ctx.CompanyId).OrderBy(w => w.Code).ToListAsync();
            var policies = await db.CostingPolicies.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToListAsync();
            return Results.Ok(whs.Select(w => new
            {
                w.Id, w.Code, w.Name, w.IsActive, w.CostCenterId,
                policies = policies.Where(p => p.WarehouseId == w.Id).OrderBy(p => p.EffectiveFrom).Select(p => new { method = p.Method.ToString(), p.EffectiveFrom, p.Note }),
            }));
        });
        api.MapPost("/warehouses", async (HttpContext http, WarehouseRequest r, StockService s) => Results.Ok(new { (await s.CreateWarehouseAsync(await http.SessionAsync(), r.Code, r.Name)).Id }));
        api.MapPost("/warehouses/costing-policy", async (HttpContext http, CostingPolicyRequest r, StockService s) =>
            Results.Ok(new { (await s.SetCostingPolicyAsync(await http.SessionAsync(), r.WarehouseId, r.Method, r.EffectiveFrom, r.Note)).Id }));
        api.MapGet("/items", async (HttpContext http, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.RequireAny(Permissions.VoucherView, Permissions.StockDocument);
            // Thủ kho không xem chứng từ: chỉ phần cần để chọn vật tư và tính đơn vị quy đổi, không có giá bán và tài khoản doanh thu / chi phí.
            if (!ctx.Permissions.Contains(Permissions.VoucherView))
                return Results.Ok(await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).OrderBy(i => i.Code)
                    .Select(i => new { i.Id, i.Code, i.Name, i.Unit, i.InventoryAccountId, i.IsService, i.IsPassThroughFee, i.LiabilityAccountId, i.IsActive, i.TracksDryness, i.RequiresQc, i.IssueDrynessBasis, i.AltUnit, i.AltFactor, i.TracksLot, i.TracksSerial, costingMethod = i.CostingMethod }).ToListAsync());
            return Results.Ok(await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).OrderBy(i => i.Code)
                .Select(i => new { i.Id, i.Code, i.Name, i.Unit, i.InventoryAccountId, i.IsService, i.IsPassThroughFee, i.LiabilityAccountId, i.RevenueAccountId, i.ExpenseAccountId, i.IsActive, i.TracksDryness, i.RequiresQc, i.IssueDrynessBasis, i.AltUnit, i.AltFactor, i.SalePrice, i.DefaultVatRate, i.MinStock, i.ReorderQty, i.TracksLot, i.TracksSerial, costingMethod = i.CostingMethod }).ToListAsync());
        });
        api.MapPut("/items/{id:guid}", async (HttpContext http, Guid id, CatalogBasicsRequest r, StockService s) => { await s.UpdateItemAsync(await http.SessionAsync(), id, r.Seen, r.Next); return Results.NoContent(); });
        api.MapPut("/warehouses/{id:guid}/cost-center", async (HttpContext http, Guid id, CostCenterRef r, StockService s) => { await s.SetWarehouseCostCenterAsync(await http.SessionAsync(), id, r.CostCenterId); return Results.NoContent(); });
        api.MapPut("/warehouses/{id:guid}", async (HttpContext http, Guid id, CatalogBasicsRequest r, StockService s) => { await s.UpdateWarehouseAsync(await http.SessionAsync(), id, r.Seen, r.Next); return Results.NoContent(); });
        api.MapPut("/items/{id:guid}/commercial", async (HttpContext http, Guid id, ItemCommercialRequest r, StockService s) =>
        { await s.UpdateItemCommercialAsync(await http.SessionAsync(), id, r.SalePrice, r.DefaultVatRate, r.MinStock, r.ReorderQty); return Results.NoContent(); });
        api.MapPut("/items/{id:guid}/alt-unit", async (HttpContext http, Guid id, ItemAltUnitRequest r, StockService s) =>
        { await s.SetItemAltUnitAsync(await http.SessionAsync(), id, r.AltUnit, r.AltFactor); return Results.NoContent(); });
        api.MapPut("/items/{id:guid}/tracking", async (HttpContext http, Guid id, ItemTrackingRequest r, StockService s) =>
        { await s.SetItemTrackingAsync(await http.SessionAsync(), id, r.TracksLot, r.TracksSerial, r.SpecificIdentification); return Results.NoContent(); });
        // Lô, số sê-ri: tồn theo lô và hạn dùng, gợi ý lô xuất theo hạn gần nhất, cảnh báo lô hết hạn trên phiếu, tình trạng và lịch sử số sê-ri.
        api.MapGet("/stock/lots", async (HttpContext http, DateOnly asOf, Guid? warehouseId, Guid? itemId, int? nearDays, bool? onlyNearExpiry, StockService s) =>
            Results.Ok(await s.LotStockAsync(await http.SessionAsync(), asOf, warehouseId, itemId, nearDays ?? 30, onlyNearExpiry ?? false)));
        api.MapGet("/stock/lots/suggest", async (HttpContext http, Guid warehouseId, Guid itemId, decimal quantity, DateOnly date, StockService s) =>
            Results.Ok(await s.SuggestLotsAsync(await http.SessionAsync(), warehouseId, itemId, quantity, date)));
        api.MapPost("/stock/lots/warnings", async (HttpContext http, StockDocumentInput input, StockService s) => Results.Ok(await s.LotWarningsAsync(await http.SessionAsync(), input)));
        api.MapGet("/stock/serials", async (HttpContext http, Guid? itemId, string? search, int? skip, int? take, StockService s) => Results.Ok(await s.SerialsAsync(await http.SessionAsync(), itemId, search, skip ?? 0, take ?? 500)));
        api.MapGet("/stock/serials/{id:guid}/history", async (HttpContext http, Guid id, StockService s) => Results.Ok(await s.SerialHistoryAsync(await http.SessionAsync(), id)));
        api.MapPost("/items/{id:guid}/requires-qc", async (HttpContext http, Guid id, RequiresQcRequest r, StockService s) => { await s.SetItemRequiresQcAsync(await http.SessionAsync(), id, r.Requires); return Results.NoContent(); });
        api.MapPost("/items/service", async (HttpContext http, ServiceItemRequest r, StockService s, GroupService g) =>
        {
            var ctx = await http.SessionAsync();
            return Results.Ok(new { id = await g.CreateInGroupAsync(ctx, GroupDomain.Item, r.GroupId, async () => (await s.CreateServiceItemAsync(ctx, r.Code, r.Name, r.Unit, r.RevenueAccountCode, r.ExpenseAccountCode, r.IsPassThroughFee, r.LiabilityAccountCode)).Id) });
        });
        api.MapPost("/items", async (HttpContext http, ItemRequest r, StockService s, GroupService g) =>
        {
            var ctx = await http.SessionAsync();
            return Results.Ok(new { id = await g.CreateInGroupAsync(ctx, GroupDomain.Item, r.GroupId, async () => (await s.CreateItemAsync(ctx, r.Code, r.Name, r.Unit, r.InventoryAccountCode, r.TracksDryness)).Id) });
        });

        // Giữ hàng theo kho cho đơn bán (Đợt 2): giữ không sinh bút toán và không trừ tồn thực.
        api.MapGet("/reservations", async (HttpContext http, Guid? orderId, bool? activeOnly, ReservationService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), orderId, activeOnly ?? true)));
        api.MapPost("/orders/{id:guid}/reserve", async (HttpContext http, Guid id, ReserveRequest? r, ReservationService s) => Results.Ok(await s.ReserveAsync(await http.SessionAsync(), id, r?.WarehouseId)));
        api.MapPost("/reservations/{id:guid}/release", async (HttpContext http, Guid id, ReasonRequest r, ReservationService s) => { await s.ReleaseAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
        api.MapGet("/stock/quantities", async (HttpContext http, DateOnly asOf, Guid? warehouseId, StockService s) => Results.Ok(await s.QuantitiesAsync(await http.SessionAsync(), asOf, warehouseId)));
        api.MapGet("/stock/availability", async (HttpContext http, Guid itemId, Guid? warehouseId, ReservationService s) => Results.Ok(await s.AvailabilityAsync(await http.SessionAsync(), itemId, warehouseId)));

        api.MapGet("/stock-documents", async (HttpContext http, HakDbContext db, DateOnly? from, DateOnly? to) =>
        {
            var ctx = await http.SessionAsync(); ctx.RequireAny(Permissions.VoucherView, Permissions.StockDocument);
            var q = db.StockDocuments.AsNoTracking().Include(d => d.Lines).Where(d => d.CompanyId == ctx.CompanyId);
            if (from is not null) q = q.Where(d => d.PostingDate >= from);
            if (to is not null) q = q.Where(d => d.PostingDate <= to);
            // Khi quá 1000 phiếu thì giữ 1000 phiếu MỚI nhất (không phải cũ nhất), vẫn trả theo thứ tự tăng dần.
            var docs = await q.OrderByDescending(d => d.PostingDate).ThenByDescending(d => d.Number).Take(1000).ToListAsync();
            docs.Reverse();
            return Results.Ok(docs.Select(Dto));
        });
        // Phân trang phía máy chủ (mới nhất trước) kèm tổng số và cờ còn thêm: giao diện tải được MỌI phiếu, không bị cắt 1000 như danh sách cũ.
        api.MapGet("/stock-documents/page", async (HttpContext http, HakDbContext db, DateOnly? from, DateOnly? to, int? skip, int? take, string? after, StockService stock,
            StockDocumentType? type, StockDocumentStatus? status, Guid? partnerId, bool? counted, string? text, Guid? warehouseId, Guid? partnerGroupId, Guid? itemGroupId) =>
        {
            var ctx = await http.SessionAsync(); ctx.RequireAny(Permissions.VoucherView, Permissions.StockDocument);
            var q = db.StockDocuments.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId);
            if (counted == true) q = q.Where(d => d.InventoryCountId != null || d.Description.StartsWith(StockService.CountDescription));   // phiếu điều chỉnh kiểm kê
            if (from is not null) q = q.Where(d => d.PostingDate >= from);
            if (to is not null) q = q.Where(d => d.PostingDate <= to);
            if (type is not null) q = q.Where(d => d.Type == type);
            if (status is not null) q = q.Where(d => d.Status == status);
            if (partnerId is not null) q = q.Where(d => d.PartnerId == partnerId);
            if (warehouseId is not null) q = q.Where(d => d.WarehouseId == warehouseId || d.ToWarehouseId == warehouseId);
            if (partnerGroupId is { } pg) { var of = await GroupScope.EntitiesAsync(db, ctx.CompanyId, GroupDomain.Partner, pg); q = q.Where(d => d.PartnerId != null && of.Contains(d.PartnerId.Value)); }
            if (itemGroupId is { } ig) { var of = await GroupScope.EntitiesAsync(db, ctx.CompanyId, GroupDomain.Item, ig); q = q.Where(d => d.Lines.Any(l => of.Contains(l.ItemId))); }
            var s = Math.Max(0, skip ?? 0); var t = Math.Clamp(take ?? 200, 1, 500);
            var ordered = q.OrderByDescending(d => d.PostingDate).ThenByDescending(d => d.Number).ThenByDescending(d => d.Id);
            var rest = ListCursor.Parse(after) is { } c ? ordered.Where(d => d.PostingDate < c.Date || (d.PostingDate == c.Date && (string.Compare(d.Number, c.Number) < 0 || (d.Number == c.Number && d.Id.CompareTo(c.Id) < 0)))) : null;
            List<Guid>? hits = null;
            var find = ListSearch.Parse(text, ListSearch.Partner, ListSearch.Item, ListSearch.Number).ThrowIfInvalid();
            if (!find.IsEmpty)
            {
                var (partners, items) = (await ListPages.PartnersAsync(db, ctx.CompanyId), await ListPages.ItemsAsync(db, ctx.CompanyId));
                // Giá trị phiếu cần quyền xem chứng từ như màn xem giá trị; báo rõ thay vì lỗi thiếu quyền chung (người chỉ có quyền phiếu kho vẫn tìm theo chữ được).
                if (find.HasAmount && !ctx.Permissions.Contains(Permissions.VoucherView))
                    throw new DomainException(ErrorCodes.ValidationFailed, "Tìm theo số tiền cần quyền xem chứng từ (xem giá trị phiếu kho). Bỏ điều kiện số tiền (như >500tr) để tìm theo số phiếu, diễn giải, đối tượng, vật tư.");
                var amounts = find.HasAmount ? await stock.DocumentAmountsAsync(ctx, q) : [];
                hits = (await ordered.Select(d => new { d.Id, d.Number, d.Description, d.PartnerId, Items = d.Lines.Select(l => l.ItemId).ToList() }).AsSplitQuery().ToListAsync())
                    .Where(d => find.Matches(new SearchRow(d.Number, [d.Description, partners.Text(d.PartnerId), .. d.Items.Select(i => items.Text(i))], amounts.TryGetValue(d.Id, out var v) ? [v] : [],
                        SearchRow.Of((ListSearch.Partner, partners.Text(d.PartnerId))), [.. d.Items.Select(i => SearchRow.Of((ListSearch.Item, items.Text(i))))]))).Select(d => d.Id).ToList();
            }
            var (docs, total, next) = await ListPages.PageAsync(ordered.Include(d => d.Lines), rest?.Include(d => d.Lines), hits, s, t, d => new ListCursor(d.PostingDate, d.Number, d.Id));
            return Results.Ok(new { items = docs.Select(Dto), total, hasMore = next is not null, next });
        });
        api.MapGet("/stock-documents/{id:guid}", async (HttpContext http, Guid id, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.RequireAny(Permissions.VoucherView, Permissions.StockDocument);
            var doc = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id && d.CompanyId == ctx.CompanyId)
                      ?? throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.NotFound, "Phiếu kho không tồn tại.");
            return Results.Ok(Dto(doc));
        });
        // Giá trị từng dòng theo sổ kho (phiếu xuất không mang giá trị nhập tay): null = chưa tính giá.
        api.MapGet("/stock-documents/{id:guid}/values", async (HttpContext http, Guid id, StockService s) => Results.Ok(await s.DocumentValuesAsync(await http.SessionAsync(), id)));
        api.MapPost("/stock-documents", async (HttpContext http, StockDocumentInput r, StockService s) => Results.Ok(Dto(await s.CreateDocumentAsync(await http.SessionAsync(), r))));
        // Hỏi trước khi lưu: có phiếu nào cùng nội dung chưa (POST vì mang theo nội dung phiếu; không ghi gì).
        api.MapPost("/stock-documents/suspects", async (HttpContext http, StockDocumentInput r, StockService s, Guid? excludeId) =>
            Results.Ok(await s.SuspectsAsync(await http.SessionAsync(), r, excludeId)));
        api.MapPut("/stock-documents/{id:guid}", async (HttpContext http, Guid id, long rowVersion, StockDocumentInput r, StockService s) => Results.Ok(Dto(await s.UpdateDraftAsync(await http.SessionAsync(), id, rowVersion, r))));
        var counts = api.MapGroup("/inventory-counts");
        counts.MapGet("", async (HttpContext http, DateOnly? from, DateOnly? to, Guid? warehouseId, InventoryCountService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), from, to, warehouseId)));
        counts.MapGet("/{id:guid}", async (HttpContext http, Guid id, InventoryCountService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), id)));
        counts.MapPost("", async (HttpContext http, InventoryCountInput r, InventoryCountService s) => { var c = await s.CreateAsync(await http.SessionAsync(), r); return Results.Ok(new { c.Id, c.Number, c.RowVersion }); });
        counts.MapPut("/{id:guid}", async (HttpContext http, Guid id, long rowVersion, InventoryCountInput r, InventoryCountService s) => { var c = await s.UpdateAsync(await http.SessionAsync(), id, rowVersion, r); return Results.Ok(new { c.Id, c.Number, c.RowVersion }); });
        counts.MapPost("/{id:guid}/confirm", async (HttpContext http, Guid id, long rowVersion, InventoryCountService s) => Results.Ok(new { (await s.ConfirmAsync(await http.SessionAsync(), id, rowVersion)).RowVersion }));
        counts.MapPost("/{id:guid}/adjust", async (HttpContext http, Guid id, long rowVersion, InventoryCountAdjustInput r, InventoryCountService s) => Results.Ok((await s.AdjustAsync(await http.SessionAsync(), id, rowVersion, r)).Select(Dto)));
        counts.MapPost("/{id:guid}/cancel", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, InventoryCountService s) => { await s.CancelAsync(await http.SessionAsync(), id, rowVersion, r.Reason); return Results.NoContent(); });
        api.MapPost("/stock-documents/{id:guid}/post", async (HttpContext http, Guid id, long rowVersion, StockService s) => Results.Ok(Dto(await s.PostDocumentAsync(await http.SessionAsync(), id, rowVersion))));
        api.MapPost("/stock-documents/{id:guid}/reverse", async (HttpContext http, Guid id, long rowVersion, ReverseRequest r, StockService s) =>
            Results.Ok(Dto(await s.ReverseDocumentAsync(await http.SessionAsync(), id, r.ReversalDate, r.Reason, rowVersion))));

        api.MapGet("/costing-runs", async (HttpContext http, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            return Results.Ok(await db.CostingRuns.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId).OrderByDescending(r => r.PeriodStart)
                .Select(r => new { r.Id, r.WarehouseId, r.PeriodId, r.PeriodStart, r.PeriodEnd, status = r.Status.ToString(), r.VoucherId, r.GroupId, r.ResultJson, r.CreatedAt }).ToListAsync());
        });
        api.MapPost("/costing-runs", async (HttpContext http, CostingRunRequest r, StockService s) =>
        {
            var run = await s.RunMonthlyCostingAsync(await http.SessionAsync(), r.WarehouseId, r.PeriodId);
            return Results.Ok(new { run.Id, run.VoucherId, run.ResultJson });
        });
        api.MapPost("/costing-runs/{id:guid}/reverse", async (HttpContext http, Guid id, ReasonRequest r, StockService s) =>
        { await s.ReverseCostingRunAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });

        api.MapGet("/reports/inventory-summary", async (HttpContext http, DateOnly from, DateOnly to, Guid? warehouseId, StockService s) =>
            Results.Ok(await s.SummaryAsync(await http.SessionAsync(), from, to, warehouseId)));
        api.MapGet("/reports/issue-cost", async (HttpContext http, Guid documentId, int lineNo, StockService s) =>
            Results.Ok(await s.ExplainIssueCostAsync(await http.SessionAsync(), documentId, lineNo)));
        api.MapGet("/reports/stock-book", async (HttpContext http, Guid warehouseId, Guid itemId, DateOnly from, DateOnly to, StockService s) =>
            Results.Ok(await s.StockBookAsync(await http.SessionAsync(), warehouseId, itemId, from, to)));
        api.MapGet("/reports/inventory-reconciliation", async (HttpContext http, DateOnly asOf, StockService s) =>
            Results.Ok(await s.ReconcileAsync(await http.SessionAsync(), asOf)));
    }
}
