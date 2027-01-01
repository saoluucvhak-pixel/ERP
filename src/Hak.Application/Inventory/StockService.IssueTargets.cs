using Hak.Application.Accounting;
using Hak.Application.Common;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

/// <summary>
/// Nơi nhận phần chi phí mua phát sinh sau khi vật tư đã xuất (phân bổ chi phí mua, chênh giá hóa đơn, hóa đơn điều chỉnh, chiết khấu thương mại mua).
/// Anh duyệt 30/12/2026 (thay quyết định 15/10/2026 cho phần đã xuất vào sản xuất, sửa chữa): theo tài khoản đã nhận hàng trên phiếu xuất —
/// lệnh còn chạy vào dở dang của lệnh, sửa chữa vào chi phí của phiếu, hàng đã bán vào giá vốn; hàng đã trả nhà cung cấp, lệnh đã hoàn thành, kỳ giá thành đã chốt thì vào giá vốn.
/// Sửa lỗi 31/12/2026: phiếu sửa chữa đã đóng, hàng gửi đại lý cũng vào giá vốn; kỳ giá thành xét cả ngày chứng từ nguồn.
/// </summary>
public sealed partial class StockService
{
    /// <summary>Nơi nhận của dòng xuất đã chốt chi phí: khi lập chứng từ thì phần của dòng đó vào giá vốn, khi đảo chứng từ thì chặn (L8, chị chốt 31/12/2026).</summary>
    internal enum IssueLock { None, DoneOrder, ClosedRepair, CostedPeriod }

    /// <summary>
    /// Nơi nhận của một dòng xuất. <c>Note</c>: vì sao về giá vốn thay vì nơi nhận hàng (để người ghi sổ biết). <c>Lock</c>: nơi nhận hàng đã chốt chi phí
    /// (lệnh đã hoàn thành hoặc đóng, phiếu sửa chữa đã đóng, kỳ giá thành đã chốt).
    /// </summary>
    internal sealed record IssueTarget(Guid Account, Guid? Partner, string? Note, IssueLock Lock = IssueLock.None);

    /// <summary>Phần của hàng đã xuất ghi vào một tài khoản.</summary>
    internal sealed record IssuedShare(Guid AccountId, string AccountCode, Guid? PartnerId, decimal Amount, string? Note);

    /// <summary>
    /// Nơi nhận phần chi phí của từng dòng xuất; xem ghi chú của lớp. Phân bổ chi phí mua (<c>LandedCostService</c>) dùng cùng hàm, bỏ ngoại lệ tài sản (<paramref name="assets"/> = false).
    /// <paramref name="date"/>: ngày chứng từ nguồn, cũng là ngày bút toán ghi phần này. Kỳ giá thành đã chốt khi lần tính giá thành còn hiệu lực phủ ngày xuất hoặc ngày chứng từ nguồn:
    /// ghi Nợ dở dang vào kỳ đã chốt thì lần tính đó không còn khớp sổ cái mà chứng từ lại không đảo được (<see cref="RequireNoLockedWipAsync"/>).
    /// Hàng gửi đại lý (vai trò CONSIGNMENT_GOODS) vào giá vốn: sổ hàng gửi của bảng 01-BH chỉ tính giá trị phiếu kho, ghi thêm vào 157 thì treo số dư (chọn 31/12/2026, cùng cách với lệnh đã chốt).
    /// Phiếu sửa chữa đã đóng vào giá vốn như lệnh sản xuất đã hoàn thành: chi phí của phiếu đã chốt (chi phí, 242, nâng cấp), ghi thêm vào TK nhận hàng thì nằm ngoài phiếu.
    /// </summary>
    internal async Task<Dictionary<Guid, IssueTarget>> IssueTargetsAsync(Guid companyId, IReadOnlyList<StockMovement> moves, Guid cogs, DateOnly date, bool assets = true)
    {
        var docIds = moves.Select(m => m.DocumentId).Distinct().ToList();
        var returns = (await db.StockDocumentLines.AsNoTracking().Where(l => docIds.Contains(l.DocumentId) && l.SourceInvoiceId != null).Select(l => new { l.DocumentId, l.LineNo }).ToListAsync()).Select(x => (x.DocumentId, x.LineNo)).ToHashSet();
        var grni = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == "GRNI").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        var consigned = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == Trade.ConsignmentService.GoodsRole).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        var done = await DoneOrdersAsync(docIds);
        var closed = await ClosedRepairsAsync(docIds);
        // Hàng đã thành tài sản, công cụ dụng cụ (TK nguyên giá của thẻ): nguyên giá thẻ không tự đổi theo, nên vào giá vốn như trước. Phiếu xuất cho sửa chữa tài sản thì vẫn theo phiếu.
        var fixedAssets = assets ? (await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == companyId).Select(a => a.AssetAccountId).Distinct().ToListAsync()).ToHashSet() : new HashSet<Guid>();
        var repairs = (await db.AssetRepairMaterials.AsNoTracking().Where(x => x.StockDocumentId != null && docIds.Contains(x.StockDocumentId.Value)).Select(x => x.StockDocumentId!.Value).Distinct().ToListAsync()).ToHashSet();
        var costed = await (from r in db.ProductionCostRuns.AsNoTracking() join o in db.CostObjects on r.CostObjectId equals o.Id where r.CompanyId == companyId && r.Status == ProductionRunStatus.Active select new { o.WipAccountId, r.PeriodEnd }).ToListAsync();
        IssueTarget To(StockMovement m)
        {
            if (returns.Contains((m.DocumentId, m.LineNo)) || m.CounterAccountId == grni) return new(cogs, null, "hàng đã trả nhà cung cấp");
            if (done.TryGetValue(m.DocumentId, out var orders)) return new(cogs, null, $"giá thành đã chốt, lệnh {orders}", IssueLock.DoneOrder);
            if (closed.TryGetValue(m.DocumentId, out var repair)) return new(cogs, null, $"phiếu sửa chữa {repair} đã đóng", IssueLock.ClosedRepair);
            if (costed.Any(c => c.WipAccountId == m.CounterAccountId && (c.PeriodEnd >= m.MovementDate || c.PeriodEnd >= date))) return new(cogs, null, "giá thành đã chốt", IssueLock.CostedPeriod);
            if (consigned is not null && m.CounterAccountId == consigned) return new(cogs, null, "hàng gửi đại lý");
            if (m.CounterAccountId is { } asset && fixedAssets.Contains(asset) && !repairs.Contains(m.DocumentId)) return new(cogs, null, "hàng đã thành tài sản");
            return m.CounterAccountId is { } a ? new(a, m.PartnerId, null) : new(cogs, null, null);
        }
        return moves.DistinctBy(m => m.Id).ToDictionary(m => m.Id, To);
    }

    /// <summary>
    /// Nơi nhận phần đã theo hàng xuất SAU lần điều chỉnh khi đảo chứng từ nguồn (<see cref="ReverseValueAdjustmentsAsync"/>; L8, chị chốt 31/12/2026 "cách 1").
    /// Chỉ dòng xuất cho lệnh sản xuất, phiếu sửa chữa theo nơi nhận hàng (cùng quy tắc <see cref="IssueTargetsAsync"/>, xét kỳ giá thành theo ngày xuất và ngày đảo <paramref name="date"/>):
    /// lệnh còn chạy, phiếu còn mở thì ghi Có đúng tài khoản đối ứng của dòng xuất; lệnh đã hoàn thành hoặc đóng, phiếu đã đóng, kỳ giá thành đã chốt thì <c>Lock</c> để người gọi chặn đảo.
    /// Mọi dòng xuất khác (đã bán, xuất khác, hàng gửi đại lý, hàng đã thành tài sản, trả nhà cung cấp) giữ quy tắc 21/10/2026: <c>Account</c> = <see cref="Guid.Empty"/>, người gọi ghi vào giá vốn
    /// (hoặc tài khoản nguồn tự chọn). <c>Note</c>: số lệnh, số phiếu sửa chữa.
    /// </summary>
    internal async Task<Dictionary<Guid, IssueTarget>> ReversalTargetsAsync(Guid companyId, IReadOnlyList<StockMovement> moves, DateOnly date)
    {
        var docIds = moves.Select(m => m.DocumentId).Distinct().ToList();
        var orders = (await (from i in db.ProductionOrderIssues.AsNoTracking() join o in db.ProductionOrders on i.OrderId equals o.Id
                             where docIds.Contains(i.StockDocumentId) select new { i.StockDocumentId, o.Number }).ToListAsync())
            .GroupBy(x => x.StockDocumentId).ToDictionary(g => g.Key, g => "lệnh " + string.Join(", ", g.Select(x => x.Number).Distinct().Order(StringComparer.Ordinal)));
        var repairs = (await (from x in db.AssetRepairMaterials.AsNoTracking() join r in db.AssetRepairs on x.RepairId equals r.Id
                              where x.StockDocumentId != null && docIds.Contains(x.StockDocumentId.Value) select new { Doc = x.StockDocumentId!.Value, r.Number }).ToListAsync())
            .GroupBy(x => x.Doc).ToDictionary(g => g.Key, g => "phiếu sửa chữa " + string.Join(", ", g.Select(x => x.Number).Distinct().Order(StringComparer.Ordinal)));
        var basis = await IssueTargetsAsync(companyId, moves, Guid.Empty, date);
        IssueTarget To(StockMovement m)
        {
            var of = orders.GetValueOrDefault(m.DocumentId) ?? repairs.GetValueOrDefault(m.DocumentId);
            if (of is null) return new(Guid.Empty, null, null);
            var t = basis[m.Id];
            return t.Lock != IssueLock.None ? new(Guid.Empty, null, of, t.Lock) : t.Account == Guid.Empty ? new(Guid.Empty, null, null) : t with { Note = of };
        }
        return moves.DistinctBy(m => m.Id).ToDictionary(m => m.Id, To);
    }

    /// <summary>Thông báo chặn đảo khi phần đã theo hàng xuất sau lần điều chỉnh nằm ở nơi nhận đã chốt chi phí; cùng kiểu thông báo của <see cref="RequireNoLockedWipAsync"/>.</summary>
    private static DomainException ReversalLocked(string what, IReadOnlyCollection<IssueTarget> locked)
    {
        string Of(IssueLock k) => string.Join(", ", locked.Where(t => t.Lock == k).Select(t => t.Note!).Distinct().Order(StringComparer.Ordinal));
        if (locked.Any(t => t.Lock == IssueLock.DoneOrder))
            return new(ErrorCodes.InvalidStateTransition,
                $"{what}: vật tư xuất sau lần ghi sổ đã mang phần chi phí này vào chi phí sản xuất dở dang của {Of(IssueLock.DoneOrder)}; lệnh đã hoàn thành nên không đảo được (lệnh sản xuất đã hoàn thành không mở lại được). Lập chứng từ điều chỉnh thay vì đảo.");
        if (locked.Any(t => t.Lock == IssueLock.ClosedRepair))
            return new(ErrorCodes.InvalidStateTransition,
                $"{what}: vật tư xuất sau lần ghi sổ đã mang phần chi phí này vào chi phí của {Of(IssueLock.ClosedRepair)}; phiếu đã đóng nên không đảo được (phiếu sửa chữa đã đóng không mở lại được). Lập chứng từ điều chỉnh thay vì đảo.");
        return new(ErrorCodes.InvalidStateTransition,
            $"{what}: vật tư xuất sau lần ghi sổ đã mang phần chi phí này vào chi phí sản xuất dở dang của kỳ giá thành đã chốt ({Of(IssueLock.CostedPeriod)}); hủy lần tính giá thành rồi đảo, hoặc lập chứng từ điều chỉnh.");
    }

    /// <summary>
    /// Dòng bút toán chuyển phần đã theo hàng xuất khi đảo chứng từ nguồn (<see cref="RepriceShift"/>): bút toán đảo đã ghi Có tồn kho cả phần này, nên ghi Nợ lại tồn kho,
    /// Có nơi nhận: dở dang của lệnh, chi phí của phiếu sửa chữa (<c>AccountId</c>), còn lại <paramref name="defaultAccount"/> (giá vốn, hoặc tài khoản người gọi chọn). Số âm thì ngược chiều.
    /// Dùng chung cho đảo hóa đơn mua, phân bổ chi phí mua, chiết khấu mua, hủy tính giá thành.
    /// </summary>
    internal async Task<List<VoucherLineInput>> RepriceShiftLinesAsync(IReadOnlyList<RepriceShift> shifts, Guid defaultAccount, string what)
    {
        var lines = new List<VoucherLineInput>();
        if (shifts.All(s => s.Amount == 0)) return lines;
        var itemIds = shifts.Select(s => s.ItemId).Distinct().ToList();
        var inventory = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.InventoryAccountId);
        var targetIds = shifts.Where(s => s.AccountId is not null).Select(s => s.AccountId!.Value).Distinct().ToList();
        var needsPartner = (await db.Accounts.AsNoTracking().Where(a => targetIds.Contains(a.Id) && a.RequiresPartner).Select(a => a.Id).ToListAsync()).ToHashSet();
        var fromIds = shifts.Where(s => s.FromAccountId is not null).Select(s => s.FromAccountId!.Value).Distinct().ToList();
        if (fromIds.Count > 0)
            needsPartner.UnionWith(await db.Accounts.AsNoTracking().Where(a => fromIds.Contains(a.Id) && a.RequiresPartner).Select(a => a.Id).ToListAsync());
        Guid InventoryOf(RepriceShift s) => inventory[s.ItemId] ?? throw new DomainException(ErrorCodes.ValidationFailed, "Vật tư chưa có tài khoản tồn kho.");
        foreach (var g in shifts.GroupBy(s => (From: s.FromAccountId ?? InventoryOf(s), Target: s.ToInventory ? InventoryOf(s) : s.AccountId ?? defaultAccount,
                     Partner: s.AccountId is { } a && needsPartner.Contains(a) ? s.PartnerId : null, s.Note, s.FromNote, Moved: s.FromAccountId is not null, s.ToInventory))
                     .OrderBy(g => g.Key.Moved ? 1 : 0).ThenBy(g => g.Key.Note is null ? 0 : 1).ThenBy(g => g.Key.Note, StringComparer.Ordinal))
        {
            var amount = g.Sum(x => x.Amount);
            if (amount == 0) continue;
            if (g.Key.From == g.Key.Target) continue;   // cùng một tài khoản: không cần bút toán chuyển
            var text = g.Key.Moved
                ? $"{what}: phần theo vật tư {g.Key.FromNote ?? "lệnh"} đã trả lại kho, ghi lại {g.Key.FromNote ?? "nơi nhận gốc"} và giảm ở {(g.Key.ToInventory ? "hàng trả lại còn trong kho" : g.Key.Note ?? "giá vốn")}"
                : g.Key.Note is null ? $"{what}: phần hàng đã xuất chuyển từ tồn kho sang giá vốn" : $"{what}: phần vật tư đã xuất cho {g.Key.Note} ghi giảm chi phí của nơi nhận";
            lines.Add(new VoucherLineInput(g.Key.From, amount > 0 ? Side.Debit : Side.Credit, Math.Abs(amount), Description: text));
            lines.Add(new VoucherLineInput(g.Key.Target, amount > 0 ? Side.Credit : Side.Debit, Math.Abs(amount), g.Key.Partner, Description: text));
        }
        return lines;
    }

    /// <summary>Phiếu xuất vào lệnh sản xuất đã hoàn thành hoặc đóng, kèm số lệnh.</summary>
    private async Task<Dictionary<Guid, string>> DoneOrdersAsync(IReadOnlyCollection<Guid> docIds)
        => (await (from i in db.ProductionOrderIssues.AsNoTracking() join o in db.ProductionOrders on i.OrderId equals o.Id
                   where docIds.Contains(i.StockDocumentId) && (o.Status == ProductionOrderStatus.Completed || o.Status == ProductionOrderStatus.Closed) select new { i.StockDocumentId, o.Number }).ToListAsync())
            .GroupBy(x => x.StockDocumentId).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Number).Distinct().Order(StringComparer.Ordinal)));

    /// <summary>Phiếu xuất vật tư cho phiếu sửa chữa đã đóng, kèm số phiếu sửa chữa.</summary>
    private async Task<Dictionary<Guid, string>> ClosedRepairsAsync(IReadOnlyCollection<Guid> docIds)
        => (await (from x in db.AssetRepairMaterials.AsNoTracking() join r in db.AssetRepairs on x.RepairId equals r.Id
                   where x.StockDocumentId != null && docIds.Contains(x.StockDocumentId.Value) && r.Status == RepairStatus.Closed select new { Doc = x.StockDocumentId!.Value, r.Number }).ToListAsync())
            .GroupBy(x => x.Doc).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Number).Distinct().Order(StringComparer.Ordinal)));

    /// <summary>
    /// Chia phần đã xuất (<see cref="PriceDifferenceSplit.IssuedPart"/>) theo nơi nhận, cùng cách chia với <see cref="AdjustReceiptValueAsync"/> khi truyền
    /// <c>AccountOf</c> và tổng theo tài khoản của các phần này. Không có dòng xuất nào thì cả phần vào giá vốn.
    /// </summary>
    internal async Task<(Func<StockMovement, Guid?> AccountOf, IReadOnlyList<IssuedShare> Parts)> IssuedSharesAsync(Guid companyId, PriceDifferenceSplit split, DateOnly date, Guid cogs, int decimals)
    {
        if (split.IssuedPart == 0) return (_ => cogs, []);
        var used = await IssuedFromAsync(companyId, split.ReceiptMovementId, date);
        if (used.Sum(u => u.Quantity) == 0) used = [];
        var to = await IssueTargetsAsync(companyId, used.Select(u => u.Movement).ToList(), cogs, date);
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
    /// Chặn đảo chứng từ nguồn khi phần đã xuất của nó đã vào dở dang của lệnh sản xuất nay đã hoàn thành, đóng, hoặc của kỳ giá thành đã chốt, hoặc vào chi phí của phiếu sửa chữa nay đã đóng:
    /// đảo sẽ ghi Có dở dang của lệnh đã chốt giá thành, chi phí của phiếu đã chốt (cùng quy tắc chặn đảo hóa đơn gắn lệnh đã hoàn thành, chốt 24/10/2026).
    /// Kỳ giá thành xét theo ngày chứng từ nguồn (<c>AdjustmentDate</c>), là ngày của bút toán Nợ dở dang sẽ bị đảo. Phần mềm không có chức năng mở lại lệnh sản xuất, phiếu sửa chữa đã hoàn thành,
    /// nên thông báo chỉ cách làm thật: lập chứng từ điều chỉnh thay vì đảo.
    /// </summary>
    internal async Task RequireNoLockedWipAsync(Guid companyId, Guid sourceId, string what)
    {
        var rows = await db.IssueCostAdjustments.AsNoTracking().Where(a => a.CompanyId == companyId && a.SourceId == sourceId && a.AccountId != null).ToListAsync();
        if (rows.Count == 0) return;
        var closed = await ClosedRepairsAsync(rows.Select(r => r.IssueDocumentId).Distinct().ToList());
        if (closed.Count > 0)
        {
            // Chỉ phần ghi vào đúng TK nhận hàng của dòng xuất (chi phí của phiếu); phần đã vào giá vốn không thuộc phiếu.
            var moveIds = rows.Where(r => closed.ContainsKey(r.IssueDocumentId)).Select(r => r.IssueMovementId).Distinct().ToList();
            var counter = await db.StockMovements.AsNoTracking().Where(m => moveIds.Contains(m.Id)).Select(m => new { m.Id, m.CounterAccountId }).ToDictionaryAsync(m => m.Id, m => m.CounterAccountId);
            var locked = rows.Where(r => closed.ContainsKey(r.IssueDocumentId) && counter.GetValueOrDefault(r.IssueMovementId) == r.AccountId)
                .GroupBy(r => (r.IssueDocumentId, r.AccountId)).Where(g => g.Sum(r => r.Amount) != 0).Select(g => closed[g.Key.IssueDocumentId]).Distinct().Order(StringComparer.Ordinal).ToList();
            if (locked.Count > 0)
                throw new DomainException(ErrorCodes.InvalidStateTransition,
                    $"{what} đã ghi phần của vật tư đã xuất vào chi phí của phiếu sửa chữa {string.Join(", ", locked)}; phiếu đã đóng nên không đảo được (phiếu sửa chữa đã đóng không mở lại được). Lập chứng từ điều chỉnh thay vì đảo.");
        }
        var wip = (await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == companyId).Select(o => o.WipAccountId).ToListAsync()).ToHashSet();
        var held = rows.Where(r => wip.Contains(r.AccountId!.Value)).GroupBy(r => (r.IssueDocumentId, r.AccountId!.Value)).Where(g => g.Sum(r => r.Amount) != 0).Select(g => g.Key).ToList();
        if (held.Count == 0) return;
        var done = await DoneOrdersAsync(held.Select(h => h.IssueDocumentId).Distinct().ToList());
        var orders = held.Where(h => done.ContainsKey(h.IssueDocumentId)).Select(h => done[h.IssueDocumentId]).Distinct().Order(StringComparer.Ordinal).ToList();
        if (orders.Count > 0)
            throw new DomainException(ErrorCodes.InvalidStateTransition,
                $"{what} đã ghi phần của vật tư đã xuất vào chi phí sản xuất dở dang của lệnh {string.Join(", ", orders)}; lệnh đã hoàn thành nên không đảo được (lệnh sản xuất đã hoàn thành không mở lại được). Lập chứng từ điều chỉnh thay vì đảo.");
        var accounts = held.Select(h => h.Value).Distinct().ToList();
        var dates = rows.Where(r => accounts.Contains(r.AccountId!.Value)).Select(r => r.AdjustmentDate).ToList();
        var first = dates.Min();
        if (await (from r in db.ProductionCostRuns.AsNoTracking() join o in db.CostObjects on r.CostObjectId equals o.Id
                   where r.CompanyId == companyId && r.Status == ProductionRunStatus.Active && accounts.Contains(o.WipAccountId) && r.PeriodEnd >= first select r.Id).AnyAsync())
            throw new DomainException(ErrorCodes.InvalidStateTransition,
                $"{what} đã ghi phần của vật tư đã xuất vào chi phí sản xuất dở dang của kỳ giá thành đã chốt; hủy lần tính giá thành rồi đảo, hoặc lập chứng từ điều chỉnh.");
    }

    /// <summary>
    /// Chặn đảo phiếu xuất khi còn phần chi phí phát sinh sau khi xuất (chi phí mua phân bổ, chênh giá hóa đơn mua, chiết khấu mua, giá thành thực tế) đã ghi vào phiếu này mà chưa đảo:
    /// đảo phiếu xuất trả hàng về kho theo giá xuất cũ, còn khoản đã ghi vào nơi nhận hàng (dở dang, chi phí sửa chữa, giá vốn) ở lại, nên tài khoản đó treo số dư.
    /// Dòng ghi trước Phase74 (chưa có tài khoản) không xét. Thông báo nêu chứng từ nguồn phải đảo trước.
    /// </summary>
    internal async Task RequireNoIssueAdjustmentsAsync(Guid companyId, Guid documentId, string number)
    {
        var rows = await db.IssueCostAdjustments.AsNoTracking().Where(a => a.CompanyId == companyId && a.IssueDocumentId == documentId && a.AccountId != null)
            .Select(a => new { a.SourceId, a.AccountId, a.Amount, a.Reason, a.AdjustmentDate, a.CreatedAt }).ToListAsync();
        var live = rows.GroupBy(r => (r.SourceId, r.AccountId)).Where(g => g.Sum(r => r.Amount) != 0).Select(g => g.Key.SourceId).Distinct().ToList();
        if (live.Count == 0) return;
        var first = rows.Where(r => live.Contains(r.SourceId)).GroupBy(r => r.SourceId).ToDictionary(g => g.Key, g => g.OrderBy(r => r.AdjustmentDate).ThenBy(r => r.CreatedAt).First().Reason);
        var names = await SourceNamesAsync(companyId, live);
        var list = live.Select(id => names.TryGetValue(id, out var n) ? n : first[id]).Distinct().Order(StringComparer.Ordinal).ToList();
        throw new DomainException(ErrorCodes.InvalidStateTransition,
            $"Phiếu {number} đã nhận phần chi phí ghi sau khi xuất từ {string.Join("; ", list)}. Đảo các chứng từ đó trước rồi mới đảo phiếu; chứng từ đã đảo (phần của phiếu này đã ghi giảm vào nơi nhận hàng) hoặc không đảo được thì lập chứng từ điều chỉnh thay vì đảo phiếu.");
    }

    /// <summary>Tên chứng từ nguồn của điều chỉnh sau xuất để nêu trong thông báo: bảng phân bổ chi phí mua, hóa đơn, lần tính giá thành, lệnh sản xuất, chứng từ chiết khấu.</summary>
    private async Task<Dictionary<Guid, string>> SourceNamesAsync(Guid companyId, IReadOnlyList<Guid> ids)
    {
        var names = new Dictionary<Guid, string>();
        // L8: chứng từ nguồn đã đảo mà phiếu vẫn còn phần (dòng âm ghi giảm nơi nhận khi đảo) thì nêu "đã đảo" để người dùng biết phải lập chứng từ điều chỉnh.
        foreach (var x in await db.LandedCosts.AsNoTracking().Where(c => c.CompanyId == companyId && ids.Contains(c.Id)).Select(c => new { c.Id, c.Number, c.Status }).ToListAsync())
            names[x.Id] = $"bảng phân bổ chi phí mua {x.Number}{(x.Status == LandedCostStatus.Reversed ? " (đã đảo)" : "")}";
        foreach (var x in await db.CommercialInvoices.AsNoTracking().Where(i => i.CompanyId == companyId && ids.Contains(i.Id)).Select(i => new { i.Id, i.Number, i.Status }).ToListAsync())
            names[x.Id] = $"hóa đơn {x.Number}{(x.Status == Domain.Trade.InvoiceStatus.Reversed ? " (đã đảo)" : "")}";
        foreach (var x in await (from r in db.ProductionCostRuns.AsNoTracking() join o in db.CostObjects on r.CostObjectId equals o.Id where r.CompanyId == companyId && ids.Contains(r.Id) select new { r.Id, o.Code, r.PeriodStart, r.Status }).ToListAsync())
            names[x.Id] = $"lần tính giá thành {x.Code} kỳ {x.PeriodStart:MM/yyyy}{(x.Status == ProductionRunStatus.Reversed ? " (đã hủy)" : "")}";
        foreach (var x in await db.ProductionOrders.AsNoTracking().Where(o => o.CompanyId == companyId && ids.Contains(o.Id)).Select(o => new { o.Id, o.Number }).ToListAsync()) names[x.Id] = $"giá thành thực tế lệnh {x.Number}";
        var keys = ids.Where(id => !names.ContainsKey(id)).Select(id => id.ToString()).ToList();
        if (keys.Count > 0)
            foreach (var x in await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.SourceId != null && keys.Contains(v.SourceId) && v.ReversesVoucherId == null).Select(v => new { v.SourceId, v.Number }).ToListAsync())
                if (Guid.TryParse(x.SourceId, out var source)) names.TryAdd(source, $"chứng từ {x.Number}");
        return names;
    }
}
