using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

/// <summary>Đơn mua còn hiệu lực (nháp hoặc đã xác nhận) có vật tư chưa nhận đủ. <paramref name="Remaining"/> = đặt − đã nhập kho (phiếu đã ghi sổ).</summary>
public sealed record ReorderOrder(Guid OrderId, string Number, string Status, decimal Remaining);

public sealed record ReorderRow(Guid ItemId, string Code, string Name, string Unit, decimal OnHand, decimal MinStock, decimal SuggestedQty, decimal? LastPrice, Guid? LastPartnerId,
    decimal OnOrder, IReadOnlyList<ReorderOrder> Orders);

/// <summary>
/// Danh mục cần đặt hàng (tệp phân tích ERP, mục V.2.2 "nhận biết nhu cầu"): vật tư có tồn hiện tại thấp hơn tồn tối thiểu; số lượng đề xuất là
/// số lượng đặt tối ưu của vật tư (nếu chưa khai báo thì phần thiếu so với tồn tối thiểu). Tính khi xem, không lưu: luôn khớp với sổ kho.
/// </summary>
public sealed class ReorderService(HakDbContext db)
{
    public async Task<IReadOnlyList<ReorderRow>> ListAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && i.IsActive && i.MinStock != null).ToListAsync();
        if (items.Count == 0) return [];
        var ids = items.Select(i => i.Id).ToList();
        var moves = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && ids.Contains(m.ItemId)).Select(m => new { m.ItemId, m.Quantity }).ToListAsync();
        var onHand = moves.GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.Sum(m => m.Quantity));
        var low = items.Select(i => (Item: i, Have: onHand.GetValueOrDefault(i.Id))).Where(x => x.Have < x.Item.MinStock!.Value).ToList();
        // Giá và nhà cung cấp của đơn mua gần nhất (đơn không bị hủy) để gợi ý khi tạo đơn mua nháp.
        var lowIds = low.Select(x => x.Item.Id).ToList();
        var recent = await (from l in db.TradeOrderLines join o in db.TradeOrders on l.OrderId equals o.Id
                            where o.CompanyId == ctx.CompanyId && o.Kind == InvoiceKind.Purchase && o.Status != OrderStatus.Cancelled && lowIds.Contains(l.ItemId)
                            orderby o.OrderDate descending, o.Number descending
                            select new { l.ItemId, l.UnitPrice, o.PartnerId, l.Basis, o.Currency }).ToListAsync();
        var last = recent.Where(r => r.Basis == PricingBasis.Quantity && r.Currency == null).GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.First());
        // Lượng đã đặt chưa về: chỉ hiển thị để người mua biết, không tự trừ đề xuất (hai yêu cầu cùng vật tư có thể đều hợp lệ).
        var open = await (from l in db.TradeOrderLines join o in db.TradeOrders on l.OrderId equals o.Id
                          where o.CompanyId == ctx.CompanyId && o.Kind == InvoiceKind.Purchase && (o.Status == OrderStatus.Draft || o.Status == OrderStatus.Confirmed) && lowIds.Contains(l.ItemId)
                          select new { l.OrderId, o.Number, o.Status, l.LineNo, l.ItemId, l.Quantity }).ToListAsync();
        var received = (await (from sl in db.StockDocumentLines join d in db.StockDocuments on sl.DocumentId equals d.Id join o in db.TradeOrders on sl.OrderId equals o.Id
                               where d.CompanyId == ctx.CompanyId && d.Status == StockDocumentStatus.Posted && d.Type == StockDocumentType.Receipt && o.Kind == InvoiceKind.Purchase
                                     && (o.Status == OrderStatus.Draft || o.Status == OrderStatus.Confirmed) && lowIds.Contains(sl.ItemId)
                               select new { sl.OrderId, sl.OrderLineNo, sl.Quantity }).ToListAsync())
            .GroupBy(x => (x.OrderId, x.OrderLineNo)).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        var pending = open.Select(l => (l.ItemId, l.OrderId, l.Number, l.Status, Left: Math.Max(0, l.Quantity - received.GetValueOrDefault((l.OrderId, l.LineNo)))))
            .Where(l => l.Left > 0).GroupBy(l => l.ItemId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ReorderOrder>)[.. g.GroupBy(l => (l.OrderId, l.Number, l.Status))
                .Select(o => new ReorderOrder(o.Key.OrderId, o.Key.Number, o.Key.Status.ToString(), o.Sum(l => l.Left))).OrderBy(o => o.Number, StringComparer.Ordinal)]);
        return low
            .Select(x => new ReorderRow(x.Item.Id, x.Item.Code, x.Item.Name, x.Item.Unit, x.Have, x.Item.MinStock!.Value, x.Item.ReorderQty ?? x.Item.MinStock!.Value - x.Have,
                last.TryGetValue(x.Item.Id, out var r) ? r.UnitPrice : null, last.TryGetValue(x.Item.Id, out var r2) ? r2.PartnerId : null,
                pending.TryGetValue(x.Item.Id, out var p) ? p.Sum(o => o.Remaining) : 0, pending.GetValueOrDefault(x.Item.Id) ?? []))
            .OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
    }
}
