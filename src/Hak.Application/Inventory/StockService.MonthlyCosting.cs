using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

/// <summary>
/// Tính giá xuất kho bình quân cuối tháng. Hàng chuyển sang kho khác cũng nhận giá ở đây: giá trị xuất của kho này là giá trị nhập của kho kia, nên kho xuất phải tính trước.
/// Các kho chuyển hàng qua lại trong tháng phụ thuộc lẫn nhau, không kho nào tính trước được: đơn giá của chúng là nghiệm chung của một hệ phương trình và được tính cùng lúc.
/// </summary>
public sealed partial class StockService
{
    /// <summary>Số liệu trong kỳ của một kho để tính giá.</summary>
    private sealed record CostingSheet(Guid WarehouseId, string Code, List<StockMovement> Moves, Dictionary<Guid, decimal> Values, HashSet<Guid> Cancelled, List<(Guid ItemId, DateOnly Date, decimal Value)> Adjustments);

    /// <summary>Một mặt hàng ở một kho: phần đã có giá, phiếu xuất và phiếu chuyển đi chờ giá.</summary>
    private sealed class CostingCell
    {
        public decimal OpeningQty, OpeningValue, ReceiptQty, ReceiptValue;
        public List<StockMovement> Pending = [];
        /// <summary>Hàng chuyển sang kho cùng nhóm: đơn giá lấy từ hệ phương trình, không chia theo phần dư như phiếu xuất.</summary>
        public List<(StockMovement Out, StockMovement In, decimal Value)> Exchanged = [];
        public decimal Quantity => OpeningQty + ReceiptQty;
        public decimal Value => OpeningValue + ReceiptValue;
    }

    /// <summary>
    /// Values every pending issue of a monthly-average warehouse for one period and posts one IC voucher
    /// (Dr counter accounts / Cr inventory). Periods must be costed in order; a costed period refuses new postings.
    /// </summary>
    public async Task<CostingRun> RunMonthlyCostingAsync(SessionContext ctx, Guid warehouseId, Guid periodId)
    {
        ctx.Require(Permissions.VoucherPost);
        return await db.InTransactionAsync(async () =>
        {
            await LoadWarehouseAsync(ctx, warehouseId);
            var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
                         ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
            if (period.Status == PeriodStatus.Locked) throw new DomainException(ErrorCodes.PeriodLocked, "Kỳ đã khóa sổ.");
            var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId));
            var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).ToDictionaryAsync(i => i.Id);

            var transfers = await PendingTransfersAsync(ctx.CompanyId, period.EndDate);
            var group = CostedTogether(warehouseId, transfers.Where(t => t.Out.MovementDate >= period.StartDate).Select(t => (t.Out.WarehouseId, t.In.WarehouseId)).ToHashSet());
            var sheets = new List<CostingSheet>();
            foreach (var w in group) sheets.Add(await CostingSheetAsync(ctx.CompanyId, w, period));
            await RequireSourcesCostedAsync(transfers.Where(t => group.Contains(t.In.WarehouseId) && !(t.Out.MovementDate >= period.StartDate && group.Contains(t.Out.WarehouseId))).ToList());

            var groupId = group.Count > 1 ? Ids.New() : (Guid?)null;
            var runs = sheets.ToDictionary(s => s.WarehouseId, s => new CostingRun
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, WarehouseId = s.WarehouseId, PeriodId = periodId, PeriodStart = period.StartDate, GroupId = groupId,
                PeriodEnd = period.EndDate, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            });
            var arrivals = transfers.ToDictionary(t => t.Out.Id, t => t.In);
            var glLines = sheets.ToDictionary(s => s.WarehouseId, _ => new List<VoucherLineInput>());
            var results = sheets.ToDictionary(s => s.WarehouseId, _ => new List<object>());
            var via = await MaterialViaAsync(db, ctx.CompanyId, period.EndDate, sheets.SelectMany(s => s.Moves).Where(m => m.MovementDate >= period.StartDate && m.Quantity < 0 && m.CounterAccountId is not null).Select(m => m.DocumentId).Distinct().ToList());
            // Giá vốn hàng bán theo bộ phận của dòng hóa đơn bán đã ghi sổ (anh duyệt 30/12/2026). T5: ghi theo bộ phận đã ghi trên dòng xuất rồi chuyển phần của từng dòng hóa đơn đã ghi sổ,
            // phần chưa có hóa đơn ở lại bộ phận của dòng xuất để hóa đơn ghi sổ sau chuyển đúng từ đó; các dòng hóa đơn đã chuyển lưu vào kết quả lần tính.
            var invoiced = await SalesInvoicePartsAsync(ctx.CompanyId, sheets.SelectMany(s => s.Moves).Where(m => m.MovementDate >= period.StartDate && m.Quantity < 0).ToList());
            void Value(CostingRun run, StockMovement m, decimal value)
                => db.StockValuations.Add(new StockValuation { Id = Ids.New(), CompanyId = ctx.CompanyId, MovementId = m.Id, Value = value, CostingRunId = run.Id, CreatedAt = clock.UtcNow });

            foreach (var itemId in sheets.SelectMany(s => s.Moves.Select(m => m.ItemId)).Distinct())
            {
                var cells = sheets.ToDictionary(s => s.WarehouseId, s => Cell(s, itemId, period.StartDate));
                if (cells.Values.All(c => c.Pending.Count == 0)) continue;
                PriceExchanges(cells, arrivals, dp);
                foreach (var (w, cell) in cells)
                {
                    var exchangedQty = -cell.Exchanged.Sum(e => e.Out.Quantity);
                    var exchangedValue = cell.Exchanged.Sum(e => e.Value);
                    if (cell.Pending.Count == 0 && cell.Exchanged.Count == 0) continue;
                    var item = items[itemId];
                    var invoiceLines = new List<Guid>();
                    var issueValues = CostingCalculator.MonthlyAverage(cell.OpeningQty, cell.OpeningValue, cell.ReceiptQty - exchangedQty, cell.ReceiptValue - exchangedValue,
                        cell.Pending.Select(m => -m.Quantity).ToList(), dp);
                    foreach (var (m, value) in cell.Pending.Zip(issueValues))
                    {
                        Value(runs[w], m, -value);
                        if (arrivals.TryGetValue(m.Id, out var arrival)) Value(runs[w], arrival, value);     // hàng chuyển kho: tài khoản tồn kho không đổi nên không có bút toán
                        else if (value > 0)
                        {
                            var direct = via.GetValueOrDefault(m.DocumentId);
                            AddGl(glLines[w], direct ?? m.CounterAccountId!.Value, item.InventoryAccountId!.Value, m.PartnerId, value, $"Giá vốn xuất {item.Code}", debitPartner: true, debitCenter: m.CostCenterId);
                            if (direct is { } d) AddGl(glLines[w], m.CounterAccountId!.Value, d, null, value, $"Chuyển chi phí nguyên vật liệu trực tiếp {item.Code}", debitCenter: m.CostCenterId, creditCenter: m.CostCenterId);
                            if (invoiced.TryGetValue(m.Id, out var parts)) glLines[w].AddRange(CostingCenterMoves(m, value, parts, dp));
                        }
                        // Dòng hóa đơn đã ghi sổ của dòng xuất này đã được tính ở đây (kể cả khi không phải chuyển): hủy lần tính, đảo hóa đơn dựa vào danh sách này.
                        if (!arrivals.ContainsKey(m.Id) && invoiced.TryGetValue(m.Id, out var seen)) invoiceLines.AddRange(seen.Select(p => p.LineId));
                    }
                    foreach (var e in cell.Exchanged) { Value(runs[w], e.Out, -e.Value); Value(runs[w], e.In, e.Value); }
                    results[w].Add(new { item = item.Code, totalQty = cell.Quantity, totalValue = cell.Value, issuedQty = -cell.Pending.Sum(m => m.Quantity) + exchangedQty, issuedValue = issueValues.Sum() + exchangedValue, invoiceLines });
                }
            }
            if (results.Values.All(r => r.Count == 0)) throw new DomainException(ErrorCodes.VoucherNoLines, "Không có phiếu xuất nào chờ tính giá trong kỳ.");

            foreach (var s in sheets)
            {
                var run = runs[s.WarehouseId];
                db.CostingRuns.Add(run);
                run.ResultJson = JsonSerializer.Serialize(results[s.WarehouseId]);
                // L2: bộ phận trên bút toán tính giá đều chép từ dòng xuất, dòng hóa đơn đã ghi sổ (kế thừa), đã ngừng dùng vẫn ghi được.
                if (glLines[s.WarehouseId].Count > 0)
                    run.VoucherId = (await engine.WithInheritedCentersAsync(glLines[s.WarehouseId].Select(l => l.CostCenterId), () => engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.InventoryCosting, period.EndDate, period.EndDate,
                        $"Tính giá xuất kho bình quân tháng {period.StartDate:MM/yyyy} kho {s.Code}", glLines[s.WarehouseId], SourceSystem: CostingSource, SourceId: run.Id.ToString())))).Id;
                await audit.AppendAsync(ctx.CompanyId, ctx, "costing.run", "costing_run", run.Id.ToString(), new { warehouseId = s.WarehouseId, period = period.StartDate, group = groupId, result = results[s.WarehouseId] });
            }
            await db.SaveChangesAsync();
            return runs[warehouseId];
        });
    }

    /// <summary>Các dòng chuyển kho chưa có giá đến hết một ngày, ghép chiều xuất với chiều nhập. Phiếu đã đảo thì cả hai chiều được chốt giá trị 0 nên không còn ở đây.</summary>
    private async Task<List<(StockMovement Out, StockMovement In)>> PendingTransfersAsync(Guid companyId, DateOnly until)
    {
        var pending = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.MovementDate <= until && m.CounterAccountId == null && m.ReversesMovementId == null
            && !db.StockMovements.Any(r => r.ReversesMovementId == m.Id) && !db.StockValuations.Any(v => v.MovementId == m.Id && v.VoidedAt == null)).ToListAsync();
        var arrivals = pending.Where(m => m.Quantity > 0).ToDictionary(m => (m.DocumentId, m.LineNo));
        return pending.Where(m => m.Quantity < 0).Select(m => (m, arrivals[(m.DocumentId, m.LineNo)])).ToList();
    }

    /// <summary>Kho này và các kho vừa nhận hàng của nó vừa chuyển hàng về nó (kể cả qua kho khác).</summary>
    private static List<Guid> CostedTogether(Guid start, IReadOnlySet<(Guid From, Guid To)> flows)
    {
        HashSet<Guid> Reach(Func<Guid, IEnumerable<Guid>> next)
        {
            var seen = new HashSet<Guid> { start };
            var queue = new Queue<Guid>([start]);
            while (queue.TryDequeue(out var w)) foreach (var n in next(w)) if (seen.Add(n)) queue.Enqueue(n);
            return seen;
        }
        var downstream = Reach(w => flows.Where(f => f.From == w).Select(f => f.To));
        return Reach(w => flows.Where(f => f.To == w).Select(f => f.From)).Where(downstream.Contains).OrderBy(w => w != start).ToList();
    }

    private async Task<CostingSheet> CostingSheetAsync(Guid companyId, Guid warehouseId, AccountingPeriod period)
    {
        var code = await WarehouseCodeAsync(warehouseId);
        if (await MethodForAsync(companyId, warehouseId, period.EndDate) != CostingMethod.MonthlyAverage || await MethodForAsync(companyId, warehouseId, period.StartDate) != CostingMethod.MonthlyAverage)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Kho {code} không áp dụng bình quân cuối tháng trong kỳ này.");
        if (await db.CostingRuns.AnyAsync(r => r.CompanyId == companyId && r.WarehouseId == warehouseId && r.PeriodId == period.Id && r.Status == CostingRunStatus.Active))
            throw new DomainException(ErrorCodes.PeriodCosted, $"Kho {code} đã được tính giá kỳ này; hủy lần tính giá trước khi tính lại.");
        var all = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.WarehouseId == warehouseId && m.MovementDate <= period.EndDate).OrderBy(m => m.Sequence).ToListAsync();
        var values = await ActiveValuesAsync(all.Select(m => m.Id).ToList());
        if (all.Any(m => m.MovementDate < period.StartDate && m.Quantity < 0 && !values.ContainsKey(m.Id)))
            throw new DomainException(ErrorCodes.CostingPending, $"Kho {code} còn nghiệp vụ xuất kho của kỳ trước chưa tính giá; tính giá các kỳ trước theo thứ tự.");
        var adjustments = (await (from a in db.StockValueAdjustments.AsNoTracking() join m in db.StockMovements on a.TargetMovementId equals m.Id
                                  where a.CompanyId == companyId && a.WarehouseId == warehouseId && a.AdjustmentDate <= period.EndDate && m.MovementDate <= period.EndDate
                                  select new { a.ItemId, a.AdjustmentDate, m.MovementDate, a.Value }).ToListAsync()).Select(a => (a.ItemId, Date: CostedOn(a.AdjustmentDate, a.MovementDate), a.Value)).ToList();
        // A pending issue reversed within the same month cancels out and is not valued.
        var cancelled = all.Where(m => m.MovementDate >= period.StartDate && m.ReversesMovementId is not null && !values.ContainsKey(m.Id)).SelectMany(m => new[] { m.Id, m.ReversesMovementId!.Value }).ToHashSet();
        return new CostingSheet(warehouseId, code, all, values, cancelled, adjustments);
    }

    /// <summary>Hàng nhận từ kho ngoài nhóm phải có giá trước: nêu rõ kho nào, phiếu nào, tháng nào.</summary>
    private async Task RequireSourcesCostedAsync(IReadOnlyList<(StockMovement Out, StockMovement In)> waiting)
    {
        if (waiting.Count == 0) return;
        var ids = waiting.Select(t => t.Out.DocumentId).Distinct().ToList();
        var numbers = await db.StockDocuments.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Number);
        var codes = await db.Warehouses.AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Code);
        var parts = waiting.GroupBy(t => (t.Out.WarehouseId, t.Out.MovementDate.Year, t.Out.MovementDate.Month)).OrderBy(g => (g.Key.Year, g.Key.Month)).ThenBy(g => codes[g.Key.WarehouseId], StringComparer.Ordinal)
            .Select(g => $"kho {codes[g.Key.WarehouseId]} tháng {g.Key.Month:00}/{g.Key.Year} (phiếu {string.Join(", ", g.Select(t => numbers[t.Out.DocumentId]).Distinct().Order().Take(5))})").ToList();
        throw new DomainException(ErrorCodes.CostingPending, $"Kho {codes[waiting[0].In.WarehouseId]} có hàng chuyển đến chưa có giá. Tính giá trước: {string.Join("; ", parts)}.");
    }

    private static CostingCell Cell(CostingSheet s, Guid itemId, DateOnly start)
    {
        var moves = s.Moves.Where(m => m.ItemId == itemId).ToList();
        var opening = moves.Where(m => m.MovementDate < start).ToList();
        var valued = moves.Where(m => m.MovementDate >= start && s.Values.ContainsKey(m.Id)).ToList();
        // Purchase price adjustments are value-only: before the period they are part of the opening value, inside it of the receipts.
        var adjustments = s.Adjustments.Where(a => a.ItemId == itemId).ToList();
        return new CostingCell
        {
            OpeningQty = opening.Sum(m => m.Quantity), OpeningValue = opening.Sum(m => s.Values[m.Id]) + adjustments.Where(a => a.Date < start).Sum(a => a.Value),
            ReceiptQty = valued.Sum(m => m.Quantity), ReceiptValue = valued.Sum(m => s.Values[m.Id]) + adjustments.Where(a => a.Date >= start).Sum(a => a.Value),
            Pending = moves.Where(m => m.MovementDate >= start && m.Quantity < 0 && !s.Values.ContainsKey(m.Id) && !s.Cancelled.Contains(m.Id)).ToList(),
        };
    }

    /// <summary>
    /// Định giá hàng chuyển giữa các kho cùng nhóm. Đơn giá tháng của mỗi kho = (giá trị đã có + hàng nhận từ kho cùng nhóm theo đơn giá của kho đó) ÷ tổng lượng, giải đồng thời.
    /// Giá trị từng phiếu làm tròn theo đồng; kho không còn hàng và không có phiếu xuất để nhận phần lẻ thì phần lẻ đi theo hàng đến kho còn nhận được.
    /// </summary>
    private static void PriceExchanges(Dictionary<Guid, CostingCell> cells, IReadOnlyDictionary<Guid, StockMovement> arrivals, int dp)
    {
        if (cells.Count == 1) return;
        var warehouses = cells.Keys.ToList();
        foreach (var (_, cell) in cells)
        {
            cell.Exchanged = cell.Pending.Where(m => arrivals.TryGetValue(m.Id, out var a) && cells.ContainsKey(a.WarehouseId)).Select(m => (m, arrivals[m.Id], 0m)).ToList();
            cell.Pending = cell.Pending.Except(cell.Exchanged.Select(e => e.Out)).ToList();
        }
        var flows = cells.Values.SelectMany(c => c.Exchanged).ToList();
        if (flows.Count == 0) return;

        var prices = CostingCalculator.SimultaneousAverage(warehouses.Select(w => (cells[w].Quantity, cells[w].Value)).ToList(),
            flows.Select(f => (warehouses.IndexOf(f.Out.WarehouseId), warehouses.IndexOf(f.In.WarehouseId), f.In.Quantity)).ToList());
        foreach (var cell in cells.Values) cell.Exchanged = cell.Exchanged.Select(e => (e.Out, e.In, MoneyMath.Round(e.In.Quantity * prices[warehouses.IndexOf(e.Out.WarehouseId)], dp))).ToList();

        var received = flows.GroupBy(f => f.In.WarehouseId).ToDictionary(g => g.Key, g => g.Sum(f => f.In.Quantity));
        bool Absorbs(Guid w) => cells[w].Pending.Count > 0 || cells[w].Quantity + received.GetValueOrDefault(w) + cells[w].Exchanged.Sum(e => e.Out.Quantity) > 0;
        decimal Left(Guid w) => cells[w].Value + cells.Values.SelectMany(c => c.Exchanged).Where(e => e.In.WarehouseId == w).Sum(e => e.Value) - cells[w].Exchanged.Sum(e => e.Value);
        // Số bước tới kho nhận được phần lẻ; đi theo số bước giảm dần nên mỗi kho chỉ xử lý một lần.
        var steps = warehouses.Where(Absorbs).ToDictionary(w => w, _ => 0);
        for (var n = 0; n < warehouses.Count; n++)
            foreach (var f in flows.Where(f => !steps.ContainsKey(f.Out.WarehouseId) && steps.TryGetValue(f.In.WarehouseId, out var s) && s == n).ToList()) steps[f.Out.WarehouseId] = n + 1;
        foreach (var w in steps.Where(s => s.Value > 0).OrderByDescending(s => s.Value).Select(s => s.Key))
        {
            if (Left(w) is not (not 0 and var rest)) continue;
            var i = cells[w].Exchanged.FindIndex(e => steps.GetValueOrDefault(e.In.WarehouseId, int.MaxValue) < steps[w]);
            cells[w].Exchanged[i] = cells[w].Exchanged[i] with { Value = cells[w].Exchanged[i].Value + rest };
        }
        foreach (var e in cells.Values.SelectMany(c => c.Exchanged)) { cells[e.In.WarehouseId].ReceiptQty += e.In.Quantity; cells[e.In.WarehouseId].ReceiptValue += e.Value; }
    }

    /// <summary>Giá hàng chuyển đi của lần tính này đã nằm trong giá của kho nhận: hủy lần tính giá của kho nhận trước.</summary>
    private async Task GuardReceiversAsync(Guid companyId, IReadOnlyCollection<CostingRun> group)
    {
        var runIds = group.Select(r => r.Id).ToList();
        var inside = group.Select(r => r.WarehouseId).ToHashSet();
        var start = group.First().PeriodStart;
        var end = group.First().PeriodEnd;
        var receivers = (await (from v in db.StockValuations join m in db.StockMovements on v.MovementId equals m.Id
                                where v.CostingRunId != null && runIds.Contains(v.CostingRunId.Value) && v.VoidedAt == null && m.Quantity > 0 select m.WarehouseId).Distinct().ToListAsync()).Where(w => !inside.Contains(w)).ToList();
        foreach (var w in receivers)
        {
            if (await db.CostingRuns.AnyAsync(r => r.CompanyId == companyId && r.WarehouseId == w && r.Status == CostingRunStatus.Active && r.PeriodEnd >= start))
                throw new DomainException(ErrorCodes.PeriodCosted, $"Kho {await WarehouseCodeAsync(w)} đã tính giá dựa trên hàng chuyển từ kho này; hủy lần tính giá của kho {await WarehouseCodeAsync(w)} trước.");
            // Kho nhận đã đổi sang cách tính giá ngay thì các phiếu xuất sau đó đã lấy giá của lô này.
            var later = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.WarehouseId == w && m.MovementDate > end && m.Quantity < 0).Select(m => (DateOnly?)m.MovementDate).MinAsync();
            if (later is { } date && await MethodForAsync(companyId, w, date) != CostingMethod.MonthlyAverage)
                throw new DomainException(ErrorCodes.PeriodCosted, $"Kho {await WarehouseCodeAsync(w)} đã xuất hàng theo giá của lô chuyển từ kho này; không hủy lần tính giá được.");
        }
    }

    private Task<string> WarehouseCodeAsync(Guid id) => db.Warehouses.AsNoTracking().Where(w => w.Id == id).Select(w => w.Code).FirstAsync();
}
