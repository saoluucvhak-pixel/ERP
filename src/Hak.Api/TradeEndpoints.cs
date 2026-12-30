using Hak.Application.Setup;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

public sealed record ReturnReceiptRequest(int OriginalLineNo, decimal Quantity, DateOnly Date, Guid? WarehouseId, string? Description, IReadOnlyList<Hak.Domain.Inventory.LotPick>? Lots = null);

public sealed record ConfirmOrderRequest(string? CreditOverrideReason);

/// <summary>Yêu cầu lập hóa đơn điều chỉnh. Cố ý KHÔNG có cờ "theo thỏa thuận" của AdjustmentInput: cờ đó bỏ qua phê duyệt từng dòng nên chỉ dịch vụ thỏa thuận chiết khấu được đặt.</summary>
public sealed record AdjustmentRequest(Guid OriginalInvoiceId, InvoicePurpose Purpose, string InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, DateOnly PostingDate,
    string Description, IReadOnlyList<AdjustmentLineInput> Lines, DiscountKind? DiscountKind = null, InvoiceAdjustmentReason AdjustmentReason = InvoiceAdjustmentReason.Unspecified);

public static class TradeEndpoints
{
    private static object Dto(CommercialInvoice i) => new
    {
        i.Id, i.Number, kind = i.Kind.ToString(), purpose = i.Purpose.ToString(), discountKind = i.DiscountKind?.ToString(), i.AdjustsInvoiceId, adjustmentReason = i.AdjustmentReason.ToString(), i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, i.PostingDate, i.DueDate, i.PartnerId, i.Currency, i.ExchangeRate,
        i.Description, status = i.Status.ToString(), i.VoucherId, i.CreatedBy, i.RowVersion, i.ReplacesInvoiceId, i.PaymentDiscountPercent, i.PaymentDiscountDays, i.PartnerOverrideReason,
        total = i.Lines.Sum(l => l.FunctionalAmount), vat = i.Lines.Sum(l => l.VatAmount), tradeDiscount = i.Lines.Sum(l => l.FunctionalDiscountAmount),
        lines = i.Lines.OrderBy(l => l.LineNo).Select(l => new
        {
            l.LineNo, l.AdjustsLineNo, l.ItemId, l.StockDocumentId, l.StockLineNo, l.StockQuantity, l.AccountId, basis = l.Basis.ToString(), l.BasisQuantity, l.UnitPrice,
            l.OrderId, l.OrderLineNo, l.Amount, l.FunctionalAmount, l.DiscountPercent, l.DiscountAmount, l.FunctionalDiscountAmount, l.VatRate, l.VatAmount, l.Description, l.IsPassThroughFee, l.CostCenterId, l.SalesContractId,
        }),
    };

    private static object OrderDto(TradeOrder o) => new
    {
        o.Id, o.Number, kind = o.Kind.ToString(), o.PartnerId, o.ContractNo, o.ContractId, o.OrderDate, o.ExpectedDate, o.Currency, o.Description,
        o.OverDeliveryTolerancePercent, status = o.Status.ToString(), o.StatusReason, o.CreatedBy, o.RowVersion,
        lines = o.Lines.OrderBy(l => l.LineNo).Select(l => new { l.LineNo, l.ItemId, l.Quantity, basis = l.Basis.ToString(), l.UnitPrice, l.VatRate, l.DiscountPercent, l.Description }),
    };

    private const int DefaultCap = 500, MaxPageSize = 200;

    /// <summary><paramref name="hits"/>: các dòng khớp đã được chọn sẵn bằng ô tìm. <paramref name="rest"/>: các dòng sau dòng cuối đã tải (tham số `after`).</summary>
    /// <paramref name="sums"/>: tổng của toàn bộ kết quả lọc, chỉ tính khi xem theo trang (danh sách cũ trả mảng thì không có chỗ ghi).
    private static async Task<IResult> PagedAsync<T, R>(HttpContext http, IQueryable<T> ordered, IQueryable<T>? rest, List<Guid>? hits, int? page, int? pageSize, Func<T, ListCursor> keyOf, Func<T, R> map,
        Func<Task<List<ListSum>>>? sums = null) where T : class
    {
        if (page is null && rest is null)
        {
            var (rows, all, _) = await ListPages.PageAsync(ordered, null, hits, 0, DefaultCap, keyOf);
            http.Response.Headers["X-Total-Count"] = all.ToString();
            if (all > DefaultCap) http.Response.Headers["X-Truncated"] = "true";
            return Results.Ok(rows.Select(map));
        }
        var size = Math.Clamp(pageSize ?? 50, 1, MaxPageSize);
        var no = Math.Max(page ?? 1, 1);
        var (items, total, next) = await ListPages.PageAsync(ordered, rest, hits, (no - 1) * size, size, keyOf);
        return Results.Ok(new { items = items.Select(map), total, page = no, pageSize = size, next, sums = sums is null || rest is not null ? null : await sums() });   // tải tiếp: giao diện giữ tổng của lần đầu
    }

    /// <summary>Khoản ứng trước áp cho hóa đơn trên URL: "mã dòng sổ cái:số nguyên tệ,…"; rỗng là không áp khoản nào, không gửi là chưa chọn.</summary>
    private static List<InvoiceAdvance>? Advances(string? csv) => csv is null ? null : QueryLists.Parts(csv).Select(p =>
        p.Split(':') is [var id, var amount] && Guid.TryParse(id, out var line) && decimal.TryParse(amount, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? new InvoiceAdvance(line, value) : throw new BadHttpRequestException($"Khoản ứng trước '{p}' không hợp lệ.")).ToList();

    public static void MapTradeEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        // Không có `page` → mảng như cũ (tối đa 500 dòng mới nhất; X-Total-Count / X-Truncated báo nếu bị cắt).
        // Có `page` (từ 1) → { items, total, page, pageSize } lọc và phân trang ở máy chủ.
        api.MapGet("/invoices", async (HttpContext http, HakDbContext db, InvoiceKind? kind, InvoiceStatus? status, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "from")] DateOnly? dateFrom, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "to")] DateOnly? dateTo, string? search, int? page, int? pageSize, string? after,
            InvoicePurpose? purpose, Guid? partnerId, Guid? partnerGroupId, Guid? itemGroupId) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            var q = db.CommercialInvoices.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId);
            if (kind is not null) q = q.Where(i => i.Kind == kind);
            if (status is not null) q = q.Where(i => i.Status == status);
            if (dateFrom is not null) q = q.Where(i => i.PostingDate >= dateFrom);
            if (dateTo is not null) q = q.Where(i => i.PostingDate <= dateTo);
            if (purpose is not null) q = q.Where(i => i.Purpose == purpose);
            if (partnerId is not null) q = q.Where(i => i.PartnerId == partnerId);
            if (partnerGroupId is { } pg) { var of = await GroupScope.EntitiesAsync(db, ctx.CompanyId, GroupDomain.Partner, pg); q = q.Where(i => of.Contains(i.PartnerId)); }
            if (itemGroupId is { } ig) { var of = await GroupScope.EntitiesAsync(db, ctx.CompanyId, GroupDomain.Item, ig); q = q.Where(i => i.Lines.Any(l => l.ItemId != null && of.Contains(l.ItemId.Value))); }
            var ordered = q.OrderByDescending(i => i.PostingDate).ThenByDescending(i => i.Number).ThenByDescending(i => i.Id);
            var rest = ListCursor.Parse(after) is { } c ? ordered.Where(i => i.PostingDate < c.Date || (i.PostingDate == c.Date && (string.Compare(i.Number, c.Number) < 0 || (i.Number == c.Number && i.Id.CompareTo(c.Id) < 0)))) : null;
            List<Guid>? hits = null;
            var find = ListSearch.Parse(search, ListSearch.Partner, ListSearch.Item, ListSearch.Number).ThrowIfInvalid();
            if (!find.IsEmpty)
            {
                var (partners, items) = (await ListPages.PartnersAsync(db, ctx.CompanyId), await ListPages.ItemsAsync(db, ctx.CompanyId));
                hits = (await ordered.Select(i => new { i.Id, i.Number, i.InvoiceSeries, i.InvoiceNo, i.Description, i.PartnerId, i.Currency, Lines = i.Lines.Select(l => new { l.ItemId, l.Description, l.FunctionalAmount, l.VatAmount }).ToList() }).AsSplitQuery().ToListAsync())
                    .Where(i => find.Matches(new SearchRow(i.Number, [$"{i.InvoiceSeries}/{i.InvoiceNo}", i.Description, i.Currency, partners.Text(i.PartnerId), .. i.Lines.Select(l => items.Text(l.ItemId)), .. i.Lines.Select(l => l.Description)],
                        [i.Lines.Sum(l => l.FunctionalAmount), i.Lines.Sum(l => l.FunctionalAmount + l.VatAmount)],
                        SearchRow.Of((ListSearch.Partner, partners.Text(i.PartnerId))), [.. i.Lines.Select(l => SearchRow.Of((ListSearch.Item, items.Text(l.ItemId))))]))).Select(i => i.Id).ToList();
            }
            // Tổng toàn bộ kết quả lọc như cột trên màn: tiền hàng, thuế theo tiền ghi sổ; tiền hàng nguyên tệ mỗi loại tiền một dòng, không cộng chung.
            async Task<List<ListSum>> Sums()
            {
                var all = await ordered.Select(i => new { i.Id, i.Currency, Lines = i.Lines.Select(l => new { l.Amount, l.FunctionalAmount, l.VatAmount }).ToList() }).AsSplitQuery().ToListAsync();
                return ListSum.Of(ListSum.Matching(all, hits, i => i.Id),
                    new("goods", i => i.Lines.Sum(l => l.FunctionalAmount)), new("vat", i => i.Lines.Sum(l => l.VatAmount)),
                    new("foreign", i => i.Currency is null ? null : i.Lines.Sum(l => l.Amount), i => i.Currency));
            }
            return await PagedAsync(http, ordered.Include(i => i.Lines), rest?.Include(i => i.Lines), hits, page, pageSize, i => new ListCursor(i.PostingDate, i.Number, i.Id), i => Dto(i), Sums);
        });
        // Giá trị SAU điều chỉnh của hóa đơn gốc đã ghi sổ: hóa đơn điều chỉnh (đã ghi sổ) điều chỉnh số liệu của hóa đơn gốc — trả hàng / giảm giá / chiết khấu trừ, điều chỉnh tăng cộng. Hóa đơn gốc không bị sửa.
        api.MapGet("/invoices/adjusted", async (HttpContext http, HakDbContext db, string ids) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            var list = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Take(200).ToList();
            var adj = await (from i in db.CommercialInvoices.AsNoTracking()
                             join l in db.CommercialInvoiceLines.AsNoTracking() on i.Id equals l.InvoiceId
                             where i.CompanyId == ctx.CompanyId && i.Status == InvoiceStatus.Posted && i.AdjustsInvoiceId != null && list.Contains(i.AdjustsInvoiceId.Value)
                             select new { Orig = i.AdjustsInvoiceId!.Value, i.Purpose, l.FunctionalAmount, l.VatAmount }).ToListAsync();
            var result = adj.GroupBy(x => x.Orig).ToDictionary(g => g.Key, g => new
            {
                amount = g.Sum(x => x.Purpose == InvoicePurpose.Increase ? x.FunctionalAmount : -x.FunctionalAmount),
                vat = g.Sum(x => x.Purpose == InvoicePurpose.Increase ? x.VatAmount : -x.VatAmount),
            });
            return Results.Ok(result);
        });
        api.MapPost("/invoices", async (HttpContext http, InvoiceInput r, InvoiceService s) => Results.Ok(Dto(await s.CreateAsync(await http.SessionAsync(), r))));
        // Hỏi trước khi lưu: có hóa đơn nào cùng nội dung chưa (không ghi gì).
        api.MapPost("/invoices/suspects", async (HttpContext http, InvoiceInput r, InvoiceService s, Guid? excludeId) =>
            Results.Ok(await s.SuspectsAsync(await http.SessionAsync(), r, excludeId)));
        api.MapPut("/invoices/{id:guid}", async (HttpContext http, Guid id, long rowVersion, InvoiceInput r, InvoiceService s) => Results.Ok(Dto(await s.UpdateDraftAsync(await http.SessionAsync(), id, rowVersion, r))));
        api.MapGet("/invoices/{id:guid}", async (HttpContext http, Guid id, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            var inv = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == ctx.CompanyId)
                      ?? throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.NotFound, "Hóa đơn không tồn tại.");
            return Results.Ok(Dto(inv));
        });
        // Nguồn điền sẵn cho hóa đơn: số còn lại và điều khoản đơn hàng do máy chủ tính, gồm cả phiếu nhập còn nháp ở chiều mua.
        api.MapGet("/invoices/sources", async (HttpContext http, InvoiceKind kind, DateOnly asOf, Guid? editing, InvoiceService s) => Results.Ok(await s.SourcesAsync(await http.SessionAsync(), kind, asOf, editing)));
        api.MapGet("/invoices/{id:guid}/price-differences", async (HttpContext http, Guid id, string? advances, InvoiceService s) => Results.Ok(await s.PriceDifferencesAsync(await http.SessionAsync(), id, Advances(advances))));
        api.MapGet("/invoices/{id:guid}/advances", async (HttpContext http, Guid id, InvoiceService s) => Results.Ok(await s.AdvancesAsync(await http.SessionAsync(), id)));
        api.MapGet("/invoices/{id:guid}/replacement-allocations", async (HttpContext http, Guid id, InvoiceService s) => Results.Ok(await s.ReplacementAllocationsAsync(await http.SessionAsync(), id)));
        api.MapPost("/invoices/{id:guid}/post", async (HttpContext http, Guid id, long rowVersion, bool? acknowledgePriceDifferences, string? advances, InvoiceService s) =>   // rowVersion bắt buộc: thiếu → 400, cũ → 409
            Results.Ok(Dto(await s.PostAsync(await http.SessionAsync(), id, acknowledgePriceDifferences ?? false, rowVersion, Advances(advances)))));
        api.MapPost("/invoices/{id:guid}/cancel", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, InvoiceService s) => Results.Ok(Dto(await s.CancelAsync(await http.SessionAsync(), id, r.Reason, rowVersion))));
        api.MapPost("/invoices/{id:guid}/reverse", async (HttpContext http, Guid id, long rowVersion, ReverseRequest r, InvoiceService s) =>
            Results.Ok(Dto(await s.ReverseAsync(await http.SessionAsync(), id, r.ReversalDate, r.Reason, rowVersion))));
        // Purchase return, step 1: a Draft issue back to the supplier (valued by the warehouse costing method when posted).
        api.MapPost("/invoices/{id:guid}/return-issue", async (HttpContext http, Guid id, ReturnReceiptRequest r, InvoiceService s) =>
        {
            var d = await s.CreatePurchaseReturnIssueAsync(await http.SessionAsync(), id, r.OriginalLineNo, r.Quantity, r.Date, r.Description, r.Lots);
            return Results.Ok(new { d.Id, d.Number });
        });
        api.MapPost("/invoices/{id:guid}/return-receipt", async (HttpContext http, Guid id, ReturnReceiptRequest r, InvoiceService s) =>
        {
            var d = await s.CreateReturnReceiptAsync(await http.SessionAsync(), id, r.OriginalLineNo, r.Quantity, r.Date, r.WarehouseId, r.Description, r.Lots);
            return Results.Ok(new { d.Id, d.Number, value = d.Lines[0].Amount });
        });
        api.MapGet("/invoices/{id:guid}/return-options", async (HttpContext http, Guid id, InvoiceService s) => Results.Ok(await s.ReturnOptionsAsync(await http.SessionAsync(), id)));
        api.MapPut("/invoices/adjustments/{id:guid}", async (HttpContext http, Guid id, long rowVersion, AdjustmentRequest r, InvoiceService s) => Results.Ok(Dto(await s.UpdateAdjustmentDraftAsync(await http.SessionAsync(), id, rowVersion,
            new AdjustmentInput(r.OriginalInvoiceId, r.Purpose, r.InvoiceSeries, r.InvoiceNo, r.InvoiceDate, r.PostingDate, r.Description, r.Lines, r.DiscountKind, AdjustmentReason: r.AdjustmentReason)))));
        api.MapPost("/invoices/adjustments/suspects", async (HttpContext http, AdjustmentRequest r, InvoiceService s) => Results.Ok(await s.AdjustmentSuspectsAsync(await http.SessionAsync(),
            new AdjustmentInput(r.OriginalInvoiceId, r.Purpose, r.InvoiceSeries, r.InvoiceNo, r.InvoiceDate, r.PostingDate, r.Description, r.Lines, r.DiscountKind, AdjustmentReason: r.AdjustmentReason))));
        api.MapPost("/invoices/adjustments", async (HttpContext http, AdjustmentRequest r, InvoiceService s) => Results.Ok(Dto(await s.CreateAdjustmentAsync(await http.SessionAsync(),
            new AdjustmentInput(r.OriginalInvoiceId, r.Purpose, r.InvoiceSeries, r.InvoiceNo, r.InvoiceDate, r.PostingDate, r.Description, r.Lines, r.DiscountKind, AdjustmentReason: r.AdjustmentReason)))));
        api.MapGet("/orders", async (HttpContext http, HakDbContext db, InvoiceKind? kind, OrderStatus? status, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "from")] DateOnly? dateFrom, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "to")] DateOnly? dateTo, string? search, int? page, int? pageSize, string? after,
            Guid? partnerId, Guid? partnerGroupId, Guid? itemGroupId, bool? byContract) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            var q = db.TradeOrders.AsNoTracking().Where(o => o.CompanyId == ctx.CompanyId);
            if (kind is not null) q = q.Where(o => o.Kind == kind);
            if (status is not null) q = q.Where(o => o.Status == status);
            if (dateFrom is not null) q = q.Where(o => o.OrderDate >= dateFrom);
            if (dateTo is not null) q = q.Where(o => o.OrderDate <= dateTo);
            if (byContract == true) q = q.Where(o => o.ContractNo != null && o.ContractNo != "");
            if (partnerId is not null) q = q.Where(o => o.PartnerId == partnerId);
            if (partnerGroupId is { } pg) { var of = await GroupScope.EntitiesAsync(db, ctx.CompanyId, GroupDomain.Partner, pg); q = q.Where(o => of.Contains(o.PartnerId)); }
            if (itemGroupId is { } ig) { var of = await GroupScope.EntitiesAsync(db, ctx.CompanyId, GroupDomain.Item, ig); q = q.Where(o => o.Lines.Any(l => of.Contains(l.ItemId))); }
            var ordered = q.OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Number).ThenByDescending(o => o.Id);
            var rest = ListCursor.Parse(after) is { } c ? ordered.Where(o => o.OrderDate < c.Date || (o.OrderDate == c.Date && (string.Compare(o.Number, c.Number) < 0 || (o.Number == c.Number && o.Id.CompareTo(c.Id) < 0)))) : null;
            List<Guid>? hits = null;
            var find = ListSearch.Parse(search, ListSearch.Partner, ListSearch.Item, ListSearch.Number).ThrowIfInvalid();
            if (!find.IsEmpty)
            {
                var (partners, items) = (await ListPages.PartnersAsync(db, ctx.CompanyId), await ListPages.ItemsAsync(db, ctx.CompanyId));
                // Giá trị đơn tính như hóa đơn, theo loại tiền của đơn: sau chiết khấu chưa thuế, hoặc gồm thuế; một trong hai khớp là được.
                var functional = await db.Companies.Where(x => x.Id == ctx.CompanyId).Select(x => x.FunctionalCurrency).FirstAsync();
                var decimals = await db.Currencies.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.DecimalPlaces);
                hits = (await ordered.Select(o => new { o.Id, o.Number, o.ContractNo, o.Description, o.PartnerId, o.Currency, Lines = o.Lines.Select(l => new { l.ItemId, l.Quantity, l.UnitPrice, l.DiscountPercent, l.VatRate }).ToList() }).AsSplitQuery().ToListAsync())
                    .Where(o =>
                    {
                        var dp = decimals.GetValueOrDefault(o.Currency ?? functional, 2);
                        var nets = o.Lines.Select(l => (Net: LineMoney.Net(l.Quantity, l.UnitPrice, l.DiscountPercent, dp), l.VatRate)).ToList();
                        return find.Matches(new SearchRow(o.Number, [o.ContractNo, o.Description, o.Currency, partners.Text(o.PartnerId), .. o.Lines.Select(l => items.Text(l.ItemId))],
                            [nets.Sum(n => n.Net), nets.Sum(n => n.Net + LineMoney.Tax(n.Net, n.VatRate, dp))],
                            SearchRow.Of((ListSearch.Partner, partners.Text(o.PartnerId))), [.. o.Lines.Select(l => SearchRow.Of((ListSearch.Item, items.Text(l.ItemId))))]));
                    }).Select(o => o.Id).ToList();
            }
            return await PagedAsync(http, ordered.Include(o => o.Lines), rest?.Include(o => o.Lines), hits, page, pageSize, o => new ListCursor(o.OrderDate, o.Number, o.Id), OrderDto);
        });
        api.MapGet("/orders/{id:guid}", async (HttpContext http, Guid id, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            return Results.Ok(OrderDto(await db.TradeOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == ctx.CompanyId)
                                       ?? throw new Hak.Domain.Common.DomainException(Hak.Domain.Common.ErrorCodes.NotFound, "Đơn hàng không tồn tại.")));
        });
        api.MapPost("/orders/suspects", async (HttpContext http, OrderInput r, OrderService s, Guid? excludeId) => Results.Ok(await s.SuspectsAsync(await http.SessionAsync(), r, excludeId)));
        api.MapPut("/orders/{id:guid}", async (HttpContext http, Guid id, long rowVersion, OrderInput r, OrderService s) => Results.Ok(OrderDto(await s.UpdateDraftAsync(await http.SessionAsync(), id, rowVersion, r))));
        api.MapPost("/orders/{id:guid}/recall", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, OrderService s) => Results.Ok(OrderDto(await s.RecallAsync(await http.SessionAsync(), id, r.Reason, rowVersion))));
        api.MapPost("/orders", async (HttpContext http, OrderInput r, OrderService s) =>
        {
            var o = await s.CreateAsync(await http.SessionAsync(), r);
            return Results.Ok(new { o.Id, o.Number });
        });
        api.MapGet("/orders/deliverable", async (HttpContext http, InvoiceKind kind, Guid? partnerId, Guid? orderId, Guid? editing, OrderService s, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync();
            var lines = await s.DeliverableAsync(ctx, kind, partnerId, orderId, editing);
            // Tài khoản đối ứng thường dùng theo vai trò công ty đã ánh xạ; chưa ánh xạ thì để người lập chọn.
            var role = kind == InvoiceKind.Purchase ? "GRNI" : "COGS";
            var counter = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == role).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
            // Giao hàng bán không cần giá bán: người không xem báo cáo thì không nhận giá. Nhận hàng mua vẫn có giá vì phiếu nhập phải có giá trị.
            if (kind == InvoiceKind.Sales && !ctx.Permissions.Contains(Permissions.ReportView)) lines = lines.Select(l => l with { UnitPrice = 0, DiscountPercent = 0 }).ToList();
            return Results.Ok(new { counterAccountId = counter, lines });
        });
        api.MapPost("/orders/{id:guid}/confirm", async (HttpContext http, Guid id, long rowVersion, ConfirmOrderRequest? r, OrderService s) => { await s.ConfirmAsync(await http.SessionAsync(), id, r?.CreditOverrideReason, rowVersion); return Results.NoContent(); });
        api.MapPost("/orders/{id:guid}/close", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, OrderService s) => { await s.CloseAsync(await http.SessionAsync(), id, r.Reason, rowVersion); return Results.NoContent(); });
        api.MapPost("/orders/{id:guid}/cancel", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, OrderService s) => { await s.CancelAsync(await http.SessionAsync(), id, r.Reason, rowVersion); return Results.NoContent(); });
        api.MapGet("/orders/{id:guid}/fulfilment", async (HttpContext http, Guid id, OrderService s) => Results.Ok(await s.FulfilmentAsync(await http.SessionAsync(), id)));
        api.MapPost("/stock-documents/{id:guid}/cancel", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, Hak.Application.Inventory.StockService s) =>
        { await s.CancelDocumentAsync(await http.SessionAsync(), id, r.Reason, rowVersion); return Results.NoContent(); });
        api.MapGet("/reports/uninvoiced", async (HttpContext http, InvoiceKind kind, DateOnly asOf, InvoiceService s) =>
            Results.Ok(await s.UninvoicedAsync(await http.SessionAsync(), kind, asOf)));
    }
}
