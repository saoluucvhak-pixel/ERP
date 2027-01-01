using Hak.Domain.Common;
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

    /// <summary>Phần điều chỉnh của chứng từ nguồn trên dòng xuất gốc mà một phiếu trả vật tư ghi sau đã mang về kho (<see cref="ReturnCarriedAsync"/>).</summary>
    private sealed record CarriedPart(Guid Receipt, StockMovement Issue, Guid? Account, StockMovement Return, decimal Quantity, decimal Amount);

    /// <summary>
    /// ERP 16–21 mục 18 (anh chọn cách 1, 01/01/2027). Chứng từ nguồn (phân bổ chi phí mua, chênh giá hóa đơn mua, chiết khấu mua, giá thành thực tế) ghi khi hàng của phiếu nhập đã xuất cho lệnh:
    /// phần của dòng xuất vào <c>IssueCostAdjustments</c> ghi vào dở dang của lệnh. Phiếu trả vật tư ghi SAU đó lấy giá bình quân của phần lệnh còn giữ, gồm cả khoản này (<c>ReturnableCoreAsync</c>),
    /// nên đã mang một phần về kho theo lô của phiếu trả. Hàm này tìm phần đó để khi đảo gỡ ở nơi hàng trả đang nằm, không gỡ hết ở lệnh.
    /// Cách tính không cần mốc thời gian: theo hàng của phiếu nhập như lúc ghi sổ (<see cref="TraceAsync"/>), phần của phiếu nhập trong dòng xuất là lượng còn ở lệnh cộng các phần đã theo phiếu trả;
    /// lượng dòng điều chỉnh ghi lúc đó (<c>Quantity</c>) là phần lệnh còn giữ khi ấy, nên các phiếu trả đầu tiên đủ phần chênh (đã xuất − lượng khi ấy) là phiếu trả trước, các phiếu sau là phiếu trả đã mang khoản này.
    /// Mỗi phiếu trả mang phần tiền theo lượng, như giá phiếu trả. Chỉ dòng điều chỉnh ghi vào đúng tài khoản nhận hàng của dòng xuất (cùng điều kiện với giá phiếu trả, <c>IssueAdjustmentsAsync</c>).
    /// Giới hạn đã biết: phiếu trả lập nháp trước khi ghi chứng từ nguồn rồi ghi sổ sau (giá phiếu trả không gồm khoản này) vẫn bị coi là đã mang; vật tư đích danh chia theo lượng dòng xuất, không theo lô (như L9).
    /// </summary>
    private async Task<List<CarriedPart>> ReturnCarriedAsync(Guid companyId, Guid sourceId, DateOnly periodStart, int dp)
    {
        var rows = await db.IssueCostAdjustments.AsNoTracking().Where(a => a.CompanyId == companyId && a.SourceId == sourceId && a.AccountId != null).ToListAsync();
        if (rows.Count == 0) return [];
        var issueIds = rows.Select(a => a.IssueMovementId).Distinct().ToList();
        var issues = await db.StockMovements.AsNoTracking().Where(m => issueIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id);
        var returned = await ReturnedFromAsync(companyId, issues.Values.ToList());
        if (returned.Count == 0) return [];
        var result = new List<CarriedPart>();
        var traces = new Dictionary<Guid, LotTrace>();
        foreach (var g in rows.GroupBy(a => (a.ReceiptMovementId, a.IssueMovementId, a.AccountId)))
        {
            var m = issues[g.Key.IssueMovementId];
            if (!returned.ContainsKey(m.Id) || g.Key.AccountId != m.CounterAccountId) continue;
            var left = g.Sum(a => a.Amount);
            var held = g.Where(a => a.Amount != 0).Select(a => a.Quantity).DefaultIfEmpty(0).Max();
            if (left == 0 || held <= 0) continue;
            if (!traces.TryGetValue(g.Key.ReceiptMovementId, out var trace))
            {
                var receipt = await db.StockMovements.AsNoTracking().SingleAsync(x => x.Id == g.Key.ReceiptMovementId);
                traces[receipt.Id] = trace = await TraceAsync(companyId, receipt, receipt.Quantity, receipt.Sequence, periodStart);
            }
            var backs = trace.Returned.Where(r => r.Issue.Id == m.Id).OrderBy(r => r.Return.Sequence).ToList();
            var stays = trace.Issued.Where(x => x.Movement.Id == m.Id).Sum(x => x.Quantity);
            var before = Math.Max(0, stays + backs.Sum(r => r.Quantity) - held);   // phần phiếu nhập trong dòng xuất đã trả trước khi ghi chứng từ nguồn
            var after = new List<(StockMovement Return, decimal Quantity)>();
            foreach (var (_, back, q) in backs)
            {
                var skip = Math.Min(before, q);
                before -= skip;
                if (MoneyMath.Round(q - skip, MoneyMath.StorageScale) > 0) after.Add((back, q - skip));
            }
            var moved = Math.Min(after.Sum(x => x.Quantity), held);
            if (after.Count == 0 || moved <= 0) continue;
            var amount = moved == held ? left : MoneyMath.Round(left * moved / held, MoneyMath.HasAtMostDecimals(left, dp) ? dp : MoneyMath.StorageScale);
            var parts = Production.ProductionCostService.Spread(amount, after.Select(x => x.Quantity).ToList(), MoneyMath.HasAtMostDecimals(amount, dp) ? dp : MoneyMath.StorageScale);
            for (var i = 0; i < after.Count; i++)
                if (parts[i] != 0) result.Add(new CarriedPart(g.Key.ReceiptMovementId, m, g.Key.AccountId, after[i].Return, after[i].Quantity, parts[i]));
        }
        return result;
    }
}
