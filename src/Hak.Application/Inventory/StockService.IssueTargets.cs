using Hak.Application.Common;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

/// <summary>
/// Nơi nhận phần chi phí mua phát sinh sau khi vật tư đã xuất (phân bổ chi phí mua, chênh giá hóa đơn, hóa đơn điều chỉnh, chiết khấu thương mại mua).
/// Anh duyệt 30/12/2026 (thay quyết định 15/10/2026 cho phần đã xuất vào sản xuất, sửa chữa): theo tài khoản đã nhận hàng trên phiếu xuất —
/// lệnh còn chạy vào dở dang của lệnh, sửa chữa vào chi phí của phiếu, hàng đã bán vào giá vốn; hàng đã trả nhà cung cấp, lệnh đã hoàn thành, kỳ giá thành đã chốt thì vào giá vốn.
/// </summary>
public sealed partial class StockService
{
    /// <summary>Nơi nhận của một dòng xuất. <c>Note</c>: vì sao về giá vốn thay vì nơi nhận hàng (để người ghi sổ biết).</summary>
    internal sealed record IssueTarget(Guid Account, Guid? Partner, string? Note);

    /// <summary>Phần của hàng đã xuất ghi vào một tài khoản.</summary>
    internal sealed record IssuedShare(Guid AccountId, string AccountCode, Guid? PartnerId, decimal Amount, string? Note);

    /// <summary>Nơi nhận phần chi phí của từng dòng xuất; xem ghi chú của lớp. Phân bổ chi phí mua dùng cùng quy tắc ở <c>LandedCostService.DestinationsAsync</c> (chưa gồm ngoại lệ tài sản).</summary>
    internal async Task<Dictionary<Guid, IssueTarget>> IssueTargetsAsync(Guid companyId, IReadOnlyList<StockMovement> moves, Guid cogs)
    {
        var docIds = moves.Select(m => m.DocumentId).Distinct().ToList();
        var returns = (await db.StockDocumentLines.AsNoTracking().Where(l => docIds.Contains(l.DocumentId) && l.SourceInvoiceId != null).Select(l => new { l.DocumentId, l.LineNo }).ToListAsync()).Select(x => (x.DocumentId, x.LineNo)).ToHashSet();
        var grni = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == "GRNI").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        var done = await DoneOrdersAsync(docIds);
        // Hàng đã thành tài sản, công cụ dụng cụ (TK nguyên giá của thẻ): nguyên giá thẻ không tự đổi theo, nên vào giá vốn như trước. Phiếu xuất cho sửa chữa tài sản thì vẫn theo phiếu.
        var assets = (await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == companyId).Select(a => a.AssetAccountId).Distinct().ToListAsync()).ToHashSet();
        var repairs = (await db.AssetRepairMaterials.AsNoTracking().Where(x => x.StockDocumentId != null && docIds.Contains(x.StockDocumentId.Value)).Select(x => x.StockDocumentId!.Value).Distinct().ToListAsync()).ToHashSet();
        var costed = await (from r in db.ProductionCostRuns.AsNoTracking() join o in db.CostObjects on r.CostObjectId equals o.Id where r.CompanyId == companyId && r.Status == ProductionRunStatus.Active select new { o.WipAccountId, r.PeriodEnd }).ToListAsync();
        IssueTarget To(StockMovement m)
        {
            if (returns.Contains((m.DocumentId, m.LineNo)) || m.CounterAccountId == grni) return new(cogs, null, "hàng đã trả nhà cung cấp");
            if (done.TryGetValue(m.DocumentId, out var orders)) return new(cogs, null, $"giá thành đã chốt, lệnh {orders}");
            if (costed.Any(c => c.WipAccountId == m.CounterAccountId && c.PeriodEnd >= m.MovementDate)) return new(cogs, null, "giá thành đã chốt");
            if (m.CounterAccountId is { } asset && assets.Contains(asset) && !repairs.Contains(m.DocumentId)) return new(cogs, null, "hàng đã thành tài sản");
            return m.CounterAccountId is { } a ? new(a, m.PartnerId, null) : new(cogs, null, null);
        }
        return moves.DistinctBy(m => m.Id).ToDictionary(m => m.Id, To);
    }

    /// <summary>Phiếu xuất vào lệnh sản xuất đã hoàn thành hoặc đóng, kèm số lệnh.</summary>
    private async Task<Dictionary<Guid, string>> DoneOrdersAsync(IReadOnlyCollection<Guid> docIds)
        => (await (from i in db.ProductionOrderIssues.AsNoTracking() join o in db.ProductionOrders on i.OrderId equals o.Id
                   where docIds.Contains(i.StockDocumentId) && (o.Status == ProductionOrderStatus.Completed || o.Status == ProductionOrderStatus.Closed) select new { i.StockDocumentId, o.Number }).ToListAsync())
            .GroupBy(x => x.StockDocumentId).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Number).Distinct().Order(StringComparer.Ordinal)));

    /// <summary>
    /// Chia phần đã xuất (<see cref="PriceDifferenceSplit.IssuedPart"/>) theo nơi nhận, cùng cách chia với <see cref="AdjustReceiptValueAsync"/> khi truyền
    /// <c>AccountOf</c> và tổng theo tài khoản của các phần này. Không có dòng xuất nào thì cả phần vào giá vốn.
    /// </summary>
    internal async Task<(Func<StockMovement, Guid?> AccountOf, IReadOnlyList<IssuedShare> Parts)> IssuedSharesAsync(Guid companyId, PriceDifferenceSplit split, DateOnly date, Guid cogs, int decimals)
    {
        if (split.IssuedPart == 0) return (_ => cogs, []);
        var used = await IssuedFromAsync(companyId, split.ReceiptMovementId, date);
        if (used.Sum(u => u.Quantity) == 0) used = [];
        var to = await IssueTargetsAsync(companyId, used.Select(u => u.Movement).ToList(), cogs);
        var groups = used.GroupBy(u => to[u.Movement.Id]).Select(g => (g.Key, Quantity: g.Sum(x => x.Quantity))).Where(g => g.Quantity > 0).ToList();
        if (groups.Count == 0) groups = [(new IssueTarget(cogs, null, null), 1)];
        var accountIds = groups.Select(g => g.Key.Account).ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var parts = Production.ProductionCostService.Spread(split.IssuedPart, groups.Select(g => g.Quantity).ToList(), decimals);
        var shares = groups.Select((g, i) => new IssuedShare(g.Key.Account, accounts[g.Key.Account].Code, accounts[g.Key.Account].RequiresPartner ? g.Key.Partner : null, parts[i], g.Key.Note))
            .Where(x => x.Amount != 0).OrderBy(x => x.AccountCode, StringComparer.Ordinal).ThenBy(x => x.Note, StringComparer.Ordinal).ToList();
        return (m => to.TryGetValue(m.Id, out var d) ? d.Account : cogs, shares);
    }

    /// <summary>Tổng theo tài khoản của các phần đã xuất, để <see cref="AdjustReceiptValueAsync"/> ghi sổ kho khớp đúng dòng bút toán.</summary>
    internal static IReadOnlyDictionary<Guid, decimal> TotalsByAccount(IReadOnlyList<IssuedShare> parts) => parts.GroupBy(p => p.AccountId).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));

    /// <summary>
    /// Chặn đảo chứng từ nguồn khi phần đã xuất của nó đã vào dở dang của lệnh sản xuất nay đã hoàn thành, đóng, hoặc của kỳ giá thành đã chốt:
    /// đảo sẽ ghi Có dở dang của lệnh đã chốt giá thành (cùng quy tắc chặn đảo hóa đơn gắn lệnh đã hoàn thành, chốt 24/10/2026).
    /// </summary>
    internal async Task RequireNoLockedWipAsync(Guid companyId, Guid sourceId, string what)
    {
        var rows = await db.IssueCostAdjustments.AsNoTracking().Where(a => a.CompanyId == companyId && a.SourceId == sourceId && a.AccountId != null).ToListAsync();
        if (rows.Count == 0) return;
        var wip = (await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == companyId).Select(o => o.WipAccountId).ToListAsync()).ToHashSet();
        var held = rows.Where(r => wip.Contains(r.AccountId!.Value)).GroupBy(r => (r.IssueDocumentId, r.AccountId!.Value)).Where(g => g.Sum(r => r.Amount) != 0).Select(g => g.Key).ToList();
        if (held.Count == 0) return;
        var done = await DoneOrdersAsync(held.Select(h => h.IssueDocumentId).Distinct().ToList());
        var orders = held.Where(h => done.ContainsKey(h.IssueDocumentId)).Select(h => done[h.IssueDocumentId]).Distinct().Order(StringComparer.Ordinal).ToList();
        if (orders.Count > 0)
            throw new DomainException(ErrorCodes.InvalidStateTransition,
                $"{what} đã ghi phần của vật tư đã xuất vào chi phí sản xuất dở dang của lệnh {string.Join(", ", orders)}; lệnh đã hoàn thành nên không đảo được. Mở lại lệnh rồi đảo, hoặc lập chứng từ điều chỉnh.");
        var accounts = held.Select(h => h.Value).Distinct().ToList();
        var dates = rows.Where(r => accounts.Contains(r.AccountId!.Value)).Select(r => r.AdjustmentDate).ToList();
        var first = dates.Min();
        if (await (from r in db.ProductionCostRuns.AsNoTracking() join o in db.CostObjects on r.CostObjectId equals o.Id
                   where r.CompanyId == companyId && r.Status == ProductionRunStatus.Active && accounts.Contains(o.WipAccountId) && r.PeriodEnd >= first select r.Id).AnyAsync())
            throw new DomainException(ErrorCodes.InvalidStateTransition,
                $"{what} đã ghi phần của vật tư đã xuất vào chi phí sản xuất dở dang của kỳ giá thành đã chốt; hủy lần tính giá thành rồi đảo, hoặc lập chứng từ điều chỉnh.");
    }
}
