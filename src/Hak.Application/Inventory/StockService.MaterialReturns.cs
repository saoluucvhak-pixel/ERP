using Hak.Application.Security;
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

    // ------------------------------------------------------------------ ERP 22: đảo chứng từ nguồn khi vật tư đã trả lại kho sau lần ghi sổ

    /// <summary>
    /// Kế hoạch gỡ một nhóm điều chỉnh dòng xuất (cùng phiếu nhập, dòng xuất, tài khoản) mà một phần đã theo phiếu trả về kho sau lần ghi chứng từ nguồn.
    /// <c>Keep</c>: phần dòng xuất gốc (lệnh A) còn giữ, gỡ ở đó. <c>Returns</c>: phần của từng phiếu trả, với nơi hàng đó đang nằm lúc đảo.
    /// </summary>
    internal sealed record ReturnedIssueCost(IssueCostAdjustment First, decimal Keep, string? FromNote, List<ReturnedPart> Returns)
    {
        /// <summary>Số đã ghi vào dòng xuất gốc (lúc ghi chứng từ nguồn). Chỉ dùng cho báo cáo.</summary>
        public decimal Booked { get; init; }
        /// <summary>Báo cáo: không đối chiếu được phần đã rời dòng xuất với phiếu trả nào (lời giải thích); lúc đảo thì dừng thay vì ghi.</summary>
        public string? Problem { get; init; }
        /// <summary>Báo cáo: phần đã gỡ ở dòng xuất gốc khi đảo (số âm); null nếu chưa đảo.</summary>
        public decimal? ReversedOnOrder { get; init; }
        /// <summary>Báo cáo: ngày ghi lúc ghi chứng từ nguồn.</summary>
        public DateOnly BookedOn { get; init; }
    }

    /// <summary>Phần của một phiếu trả: còn trong kho theo lô (<c>Held</c>), đã xuất tiếp theo dòng xuất (<c>Issued</c>), phần không theo được tới đâu về giá vốn (<c>Rest</c>).</summary>
    internal sealed record ReturnedPart(StockMovement Return, decimal Quantity, decimal Amount, List<(StockMovement Lot, decimal Value)> Held,
        List<(StockMovement Movement, decimal Quantity, decimal Amount)> Issued, decimal Rest);

    /// <summary>
    /// ERP 22 (chị duyệt 01/01/2027, mở rộng giới hạn L9 dòng 66): chứng từ nguồn (cước, chênh giá, chiết khấu, giá thành) ghi phần của hàng đã xuất vào chính nơi nhận của dòng xuất
    /// (dở dang lệnh A) rồi lệnh trả vật tư về kho. Giá phiếu trả là giá bình quân phần lệnh còn giữ, gồm cả phần này (<c>ProductionOrderService.ReturnableCoreAsync</c>), nên phần theo
    /// vật tư trả lại đã rời lệnh A. Khi đảo, phần đó trừ ở nơi hàng đang nằm theo cùng phép theo hàng của L9: còn trong kho thì giảm giá trị lô, đã xuất cho lệnh khác thì ghi giảm nơi nhận
    /// của dòng xuất đó, đã bán, xuất khác thì giá vốn. Lệnh A chỉ bị trừ phần còn giữ; phần lẻ làm tròn ở lại dòng của A một lần.
    /// Cách nhận ra phần đã trả SAU lần ghi: lúc ghi, lượng của dòng xuất là lượng theo hàng khi đó (đã trừ phiếu trả đã có); nay theo hàng lại, lượng còn ở dòng xuất giảm đúng phần
    /// các phiếu trả ghi sau. Phần giảm đó ứng với các phiếu trả mới nhất của dòng xuất. Không đối chiếu được (phần giảm không có phiếu trả tương ứng) thì dừng, nêu chứng từ vướng.
    /// Chỉ đọc; không ghi gì.
    /// </summary>
    /// <param name="report">Báo cáo chỉ đọc (cả nguồn đã đảo): tính theo các dòng ghi lúc ghi chứng từ nguồn, không dừng khi không đối chiếu được mà ghi vào <see cref="ReturnedIssueCost.Problem"/>.</param>
    private async Task<Dictionary<(Guid, Guid, Guid?), ReturnedIssueCost>> ReturnedIssueCostAsync(Guid companyId, Guid sourceId, DateOnly periodStart, int dp, string what, bool report = false)
    {
        var plan = new Dictionary<(Guid, Guid, Guid?), ReturnedIssueCost>();
        var rows = await db.IssueCostAdjustments.AsNoTracking().Where(a => a.CompanyId == companyId && a.SourceId == sourceId).ToListAsync();
        foreach (var g in rows.GroupBy(a => (a.ReceiptMovementId, a.IssueMovementId, a.AccountId)))
        {
            var firstDate = g.Min(a => a.AdjustmentDate);
            var original = g.Where(a => a.AdjustmentDate == firstDate).ToList();
            var left = report ? original.Sum(a => a.Amount) : g.Sum(a => a.Amount);
            decimal? reversedOnOrder = report && g.Any(a => a.AdjustmentDate != firstDate) ? g.Where(a => a.AdjustmentDate != firstDate).Sum(a => a.Amount) : null;
            if (left == 0 || g.Key.AccountId is null) continue;
            var m = await db.StockMovements.AsNoTracking().SingleAsync(x => x.Id == g.Key.IssueMovementId);
            // Chỉ phần ghi vào chính tài khoản nhận hàng của dòng xuất mới vào giá phiếu trả; phần đã vào giá vốn (chênh giá hóa đơn mua của hàng đã xuất) không theo phiếu trả.
            if (m.CounterAccountId != g.Key.AccountId || m.Quantity >= 0) continue;
            var backs = (await ReturnedFromAsync(companyId, [m])).GetValueOrDefault(m.Id);
            if (backs is null || backs.Count == 0) continue;
            var booked = g.Where(a => a.Amount != 0 && Math.Sign(a.Amount) == Math.Sign(left)).Select(a => a.Quantity).DefaultIfEmpty(0).Max();
            if (booked <= 0) continue;
            var receipt = await db.StockMovements.AsNoTracking().SingleAsync(x => x.Id == g.Key.ReceiptMovementId);
            var shares = new Dictionary<Guid, decimal>();
            var trace = await TraceAsync(companyId, receipt, receipt.Quantity, receipt.Sequence, periodStart, shares);
            var stays = trace.Issued.Where(x => x.Movement.Id == m.Id).Sum(x => x.Quantity);
            var gone = booked - stays;
            if (gone <= 0.0001m) continue;
            var line = -m.Quantity;
            var traced = shares.GetValueOrDefault(m.Id);
            // Phiếu trả mới nhất trước: phần của lô này trong mỗi phiếu trả theo tỷ lệ lượng như L9 (TraceAsync).
            var picked = new List<(StockMovement Back, decimal Quantity)>();
            var need = gone;
            foreach (var (back, rq) in backs.OrderByDescending(b => b.Return.Sequence))
            {
                if (need <= 0.0001m) break;
                var part = Math.Min(traced * rq / line, need);
                if (part <= 0) continue;
                picked.Add((back, part));
                need -= part;
            }
            if (need > 0.0001m)
            {
                var doc = await db.StockDocuments.AsNoTracking().Where(d => d.Id == m.DocumentId).Select(d => d.Number).FirstAsync();
                var problem = $"không đối chiếu được phần vật tư của phiếu xuất {doc} dòng {m.LineNo} đã rời lệnh ({MoneyMath.Round(need, MoneyMath.StorageScale).Vn()} chưa khớp phiếu trả nào)";
                if (report) { plan[g.Key] = new ReturnedIssueCost(g.First(), left, null, []) { Booked = left, Problem = problem, ReversedOnOrder = reversedOnOrder, BookedOn = firstDate }; continue; }
                throw new DomainException(ErrorCodes.InvalidStateTransition,
                    $"{what}: {problem}; chưa đảo. Kiểm tra phiếu xuất, phiếu trả của lệnh, hoặc lập chứng từ điều chỉnh.");
            }
            picked.Reverse();   // theo thứ tự ghi sổ của phiếu trả
            var parts = new List<ReturnedPart>();
            decimal moved = 0, cumQ = 0, cumA = 0;
            var scale = MoneyMath.HasAtMostDecimals(left, dp) ? dp : MoneyMath.StorageScale;
            foreach (var (back, q) in picked)
            {
                cumQ += q;
                var upTo = MoneyMath.Round(left * cumQ / booked, scale);
                var amount = upTo - cumA;   // cộng dồn rồi lấy hiệu: tổng các phần khớp đúng phần đã rời lệnh
                cumA = upTo;
                if (amount == 0) continue;
                var forward = await TraceAsync(companyId, back, q, back.Sequence, periodStart);
                var held = forward.Allocate(amount, scale).Where(x => x.Amount != 0).Select(x => (x.Share.Lot, x.Amount)).ToList();
                var rest = amount - held.Sum(x => x.Amount);
                var issued = forward.Issued.Where(x => x.Quantity > 0).GroupBy(x => x.Movement.Id).Select(x => (Movement: x.First().Movement, Quantity: x.Sum(y => y.Quantity)))
                    .OrderBy(x => x.Movement.Sequence).ToList();
                var issuedParts = new List<(StockMovement, decimal, decimal)>();
                if (rest != 0 && issued.Count > 0)
                {
                    var spread = Production.ProductionCostService.Spread(rest, issued.Select(x => x.Quantity).ToList(), scale);
                    for (var i = 0; i < issued.Count; i++) if (spread[i] != 0) issuedParts.Add((issued[i].Movement, issued[i].Quantity, spread[i]));
                    rest -= spread.Sum();
                }
                parts.Add(new ReturnedPart(back, q, amount, held, issuedParts, rest));
                moved += amount;
            }
            if (moved == 0) continue;
            var from = await (from i in db.ProductionOrderIssues.AsNoTracking() join o in db.ProductionOrders on i.OrderId equals o.Id where i.StockDocumentId == m.DocumentId select o.Number).FirstOrDefaultAsync();
            plan[g.Key] = new ReturnedIssueCost(g.First(), left - moved, from is null ? null : "lệnh " + from, parts) { Booked = left, ReversedOnOrder = reversedOnOrder, BookedOn = firstDate };
        }
        return plan;
    }

    /// <summary>Báo cáo chỉ đọc (ERP 22, nhóm 3): phần chứng từ nguồn đã ghi vào lệnh rồi theo vật tư trả lại kho sau đó, kể cả nguồn đã đảo; không ghi gì.</summary>
    internal async Task<IReadOnlyList<ReturnedIssueCost>> ReturnedIssueCostReportAsync(Guid companyId, Guid sourceId, DateOnly asOf)
    {
        var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId));
        return (await ReturnedIssueCostAsync(companyId, sourceId, await PeriodStartAsync(companyId, asOf), dp, "", report: true)).Values.ToList();
    }

    /// <summary>Nơi nhận của các dòng xuất tiếp (lệnh B, phiếu bán) trong kế hoạch; nơi nhận đã chốt chi phí (lệnh đã hoàn thành, kỳ giá thành đã chốt) thì chặn đảo trước mọi thao tác ghi, như L8.</summary>
    private async Task<Dictionary<Guid, IssueTarget>> ReturnedTargetsAsync(Guid companyId, IReadOnlyDictionary<(Guid, Guid, Guid?), ReturnedIssueCost> plan, DateOnly date, string what)
    {
        var moves = plan.Values.SelectMany(p => p.Returns).SelectMany(r => r.Issued).Select(x => x.Movement).DistinctBy(m => m.Id).ToList();
        var targets = moves.Count == 0 ? new Dictionary<Guid, IssueTarget>() : await ReversalTargetsAsync(companyId, moves, date);
        var locked = plan.Values.SelectMany(p => p.Returns).SelectMany(r => r.Issued).Where(x => x.Amount != 0).Select(x => targets[x.Movement.Id]).Where(t => t.Lock != IssueLock.None).ToList();
        if (locked.Count > 0) throw ReversalLocked(what, locked);
        return targets;
    }

    /// <summary>
    /// Ghi phần theo vật tư trả lại: lô còn hàng giảm giá trị, dòng xuất cho lệnh đang chạy, phiếu sửa chữa đang mở ghi <c>IssueCostAdjustments</c> âm (thẻ giá thành trừ theo);
    /// trả về các dòng chuyển để người gọi ghi Nợ lại nơi nhận gốc (lệnh A) và ghi Có nơi hàng đang nằm (<see cref="RepriceShiftLinesAsync"/>).
    /// </summary>
    private async Task<List<RepriceShift>> ApplyReturnedIssueCostAsync(SessionContext ctx, Guid sourceId, DateOnly date, string reason,
        IReadOnlyDictionary<(Guid, Guid, Guid?), ReturnedIssueCost> plan, IReadOnlyDictionary<Guid, IssueTarget> targets)
    {
        var text = reason.Length > 500 ? reason[..500] : reason;
        var shifts = new List<RepriceShift>();
        foreach (var p in plan.Values)
        {
            var from = p.First.AccountId!.Value;
            foreach (var r in p.Returns)
            {
                foreach (var (lot, value) in r.Held)
                {
                    await AddValueAdjustmentAsync(ctx, lot, -value, date, sourceId, reason, null);
                    shifts.Add(new RepriceShift(p.First.ItemId, value, FromAccountId: from, ToInventory: true, FromNote: p.FromNote));
                }
                foreach (var (m, quantity, amount) in r.Issued)
                {
                    var to = targets[m.Id];
                    if (to.Account == Guid.Empty) { shifts.Add(new RepriceShift(p.First.ItemId, amount, FromAccountId: from, FromNote: p.FromNote)); continue; }
                    db.IssueCostAdjustments.Add(new IssueCostAdjustment
                    {
                        Id = Ids.New(), CompanyId = ctx.CompanyId, SourceId = sourceId, AdjustmentDate = date, ReceiptMovementId = p.First.ReceiptMovementId, IssueMovementId = m.Id,
                        IssueDocumentId = m.DocumentId, IssueLineNo = m.LineNo, ItemId = m.ItemId, Quantity = MoneyMath.Round(quantity, MoneyMath.StorageScale), Amount = -amount,
                        AccountId = to.Account, Reason = text, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
                    });
                    shifts.Add(new RepriceShift(p.First.ItemId, amount, to.Account, to.Partner, to.Note, from, FromNote: p.FromNote));
                }
                if (r.Rest != 0) shifts.Add(new RepriceShift(p.First.ItemId, r.Rest, FromAccountId: from, FromNote: p.FromNote));
            }
        }
        return shifts;
    }
}
