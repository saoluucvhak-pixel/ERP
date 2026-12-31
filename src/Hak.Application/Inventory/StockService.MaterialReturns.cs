using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

/// <summary>
/// L9 (chị chốt 31/12/2026): phiếu trả nguyên vật liệu của lệnh sản xuất nối vào dòng xuất gốc của cùng lệnh khi theo hàng của một phiếu nhập (<see cref="TraceAsync"/>).
/// Phần lệnh trả lại kho không còn là "đã xuất": nó về lô của phiếu trả và được theo tiếp như hàng về kho nhận của phiếu chuyển kho.
/// </summary>
public sealed partial class StockService
{
    /// <summary>
    /// Lượng mỗi phiếu trả vật tư đã ghi sổ (chưa đảo) lấy lại từ từng dòng xuất của cùng lệnh, cùng vật tư, trong số <paramref name="issues"/>.
    /// Cách chia theo cách tính giá phiếu trả (<c>ProductionOrderService.CreateReturnAsync</c>, <c>ReturnableCoreAsync</c>): giá phiếu trả là giá bình quân của phần lệnh còn giữ
    /// (đã xuất trừ các lần trả trước), nên mỗi phiếu trả lấy của từng dòng xuất ghi trước nó theo tỷ lệ lượng dòng đó còn ở lệnh; dòng cuối nhận phần lẻ để tổng đúng bằng số trả.
    /// Dòng xuất không thuộc lệnh nào, hoặc lệnh không có phiếu trả của vật tư đó, không có trong kết quả (kết quả theo hàng giữ nguyên như trước L9).
    /// </summary>
    private async Task<Dictionary<Guid, List<(StockMovement Return, decimal Quantity)>>> ReturnedFromAsync(Guid companyId, IReadOnlyCollection<StockMovement> issues)
    {
        var docs = issues.Where(m => m.Quantity < 0 && m.CounterAccountId != null && m.ReversesMovementId == null).Select(m => m.DocumentId).Distinct().ToList();
        if (docs.Count == 0) return [];
        var orders = await db.ProductionOrderIssues.AsNoTracking()
            .Where(i => i.CompanyId == companyId && docs.Contains(i.StockDocumentId) && i.Kind == ProductionDocumentKind.MaterialIssue).Select(i => i.OrderId).Distinct().ToListAsync();
        if (orders.Count == 0) return [];
        var kinds = new[] { ProductionDocumentKind.MaterialIssue, ProductionDocumentKind.MaterialReturn };
        var rows = await (from i in db.ProductionOrderIssues.AsNoTracking() join d in db.StockDocuments on i.StockDocumentId equals d.Id join m in db.StockMovements on d.Id equals m.DocumentId
                          where i.CompanyId == companyId && orders.Contains(i.OrderId) && kinds.Contains(i.Kind) && d.Status == StockDocumentStatus.Posted && m.ReversesMovementId == null
                          select new { i.OrderId, i.Kind, Movement = m }).ToListAsync();
        var wanted = issues.Select(m => m.Id).ToHashSet();
        var result = new Dictionary<Guid, List<(StockMovement Return, decimal Quantity)>>();
        foreach (var g in rows.GroupBy(r => (r.OrderId, r.Movement.ItemId)))
        {
            var returns = g.Where(r => r.Kind == ProductionDocumentKind.MaterialReturn && r.Movement.Quantity > 0).Select(r => r.Movement).OrderBy(m => m.Sequence).ToList();
            if (returns.Count == 0) continue;
            var lines = g.Where(r => r.Kind == ProductionDocumentKind.MaterialIssue && r.Movement.Quantity < 0).Select(r => r.Movement).OrderBy(m => m.Sequence).ToList();
            var left = lines.ToDictionary(m => m.Id, m => -m.Quantity);
            foreach (var back in returns)
            {
                var pool = lines.Where(m => m.Sequence < back.Sequence && left[m.Id] > 0).ToList();
                var held = pool.Sum(m => left[m.Id]);
                if (held <= 0) continue;
                var take = Math.Min(back.Quantity, held);
                decimal given = 0;
                for (var k = 0; k < pool.Count; k++)
                {
                    var m = pool[k];
                    var q = k == pool.Count - 1 ? take - given : take * left[m.Id] / held;
                    q = Math.Clamp(q, 0, left[m.Id]);
                    given += q;
                    left[m.Id] -= q;
                    if (q == 0 || !wanted.Contains(m.Id)) continue;
                    if (!result.TryGetValue(m.Id, out var list)) result[m.Id] = list = [];
                    list.Add((back, q));
                }
            }
        }
        return result;
    }
}
