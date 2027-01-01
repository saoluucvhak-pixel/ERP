using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Rules;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Organization;
using Hak.Domain.Production;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Production;

public sealed record CostObjectInput(string Code, string Name, Guid ItemId, Guid WipAccountId, decimal PlannedUnitCost);

/// <summary>Một phiếu nhập thành phẩm trong kỳ. Value = giá trị đang ghi ở sổ kho, Target = giá trị sau lần tính này, Adjustment = phần phải điều chỉnh (Target − Value khi phiếu chưa điều chỉnh lần nào).</summary>
public sealed record ProductionReceiptLine(Guid DocumentId, string DocumentNumber, int LineNo, DateOnly Date, decimal Quantity, decimal Value, decimal Target = 0, decimal Adjustment = 0);

/// <summary>Loại chi phí của một nguồn vào, ra tài khoản dở dang.</summary>
public enum CostSourceKind { Opening = 0, Material = 1, MaterialReturn = 2, Depreciation = 3, OtherCost = 4, OtherCredit = 5, Output = 6, PriorCosting = 7, Transfer = 8, IdleOverhead = 9, ScrapRecovery = 10 }

/// <summary>Một chứng từ đã ghi vào tài khoản dở dang của đối tượng trong kỳ (Nợ dương, Có âm). VoucherId null = số dư đầu kỳ.</summary>
public sealed record CostSourceRow(CostSourceKind Kind, Guid? VoucherId, string? VoucherNumber, DateOnly? Date, string Description, decimal Amount);

/// <summary>
/// Chi phí sản xuất chung cố định trong kỳ và mức công suất, nhập theo một trong hai cách: tỷ lệ công suất thực tế so với bình thường (%), hoặc sản lượng ở công suất bình thường (tỷ lệ lấy theo sản lượng nhập kho trong kỳ).
/// Dưới 100% thì phần cố định không được phân bổ vào thẳng giá vốn; từ 100% trở lên phân bổ hết. Không nhập gì là chạy đủ công suất.
/// </summary>
public sealed record OverheadCapacityInput(decimal FixedOverhead, decimal? CapacityPercent = null, decimal? NormalOutput = null);

/// <summary>Kết quả tách: tỷ lệ công suất đã dùng (%, làm tròn 4 số lẻ để hiển thị) và phần chi phí cố định không phân bổ.</summary>
public sealed record OverheadSplit(decimal FixedOverhead, decimal CapacityPercent, decimal? NormalOutput, decimal Unabsorbed);

/// <summary>Căn cứ lưu cùng lần tính giá thành.</summary>
public sealed record ProductionCostBasis(IReadOnlyList<CostSourceRow> Sources, IReadOnlyList<ProductionReceiptLine> Receipts, OverheadSplit? Overhead = null);

/// <summary>What a run would book, shown before posting. Sources: cầu nối từ dở dang đầu kỳ qua từng chứng từ chi phí đến số dư trước khi tính; tổng đúng bằng WipBalanceBefore,
/// trừ dòng IdleOverhead (chi phí chung cố định không phân bổ, vào thẳng giá vốn) nếu có. SuggestedFixedOverhead: số đã chuyển trong kỳ từ tài khoản vai trò PROD_OVERHEAD_FIXED, chỉ để gợi ý.
/// Fingerprint gửi kèm khi ghi sổ để phát hiện nguồn đã đổi, kể cả khi tổng không đổi.</summary>
public sealed record ProductionCostPreview(Guid CostObjectId, DateOnly PeriodStart, DateOnly PeriodEnd, decimal WipBalanceBefore, decimal ProvisionalValue,
    decimal ClosingWip, decimal OutputQuantity, decimal ActualCost, decimal UnitCost, decimal Difference, IReadOnlyList<ProductionReceiptLine> Receipts,
    IReadOnlyList<CostSourceRow> Sources, IReadOnlyList<string> Warnings, string Fingerprint, OverheadSplit? Overhead = null, decimal SuggestedFixedOverhead = 0);

/// <summary>
/// Giá thành sản xuất (master prompt: COST). Costs reach the cost object's WIP account through the existing flows (material
/// issues against WIP, payroll / overhead moved by closing rules). Finished goods are received at the planned unit cost. The
/// period-end run computes actual cost = WIP balance at period end + provisional value of the period's receipts − closing WIP
/// (entered by the user: dở dang cuối kỳ, valuation method [CẦN XÁC MINH]) − fixed overhead left unallocated below normal capacity (straight to COGS) and brings every receipt to the same actual unit cost
/// (receipts of production orders, which are costed per order, only take their share of the total difference by quantity); each receipt's share follows the confirmed price-difference policy (still in stock →
/// inventory value, already issued → COGS). WIP then equals the closing WIP. Runs reverse latest first.
/// </summary>
public sealed class ProductionCostService(HakDbContext db, AccountingEngine engine, StockService stock, AuditService audit, IClock clock)
{
    public const string ProductionSource = "HAK.PRODUCTION";
    /// <summary>Tài khoản chi phí sản xuất chung cố định (gồm tài khoản con), để gợi ý số cố định khi chạy dưới công suất.</summary>
    public const string FixedOverheadRole = "PROD_OVERHEAD_FIXED";

    public async Task<CostObject> CreateCostObjectAsync(SessionContext ctx, CostObjectInput input)
    {
        ctx.Require(Permissions.CatalogManage);
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Name)) throw new DomainException(ErrorCodes.ValidationFailed, "Mã và tên đối tượng tính giá thành bắt buộc.");
        if (input.PlannedUnitCost < 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Giá thành kế hoạch không được âm.");
        return await db.InTransactionAsync(async () =>
        {
            var code = input.Code.Trim();
            if (await db.CostObjects.AnyAsync(o => o.CompanyId == ctx.CompanyId && o.Code == code))
                throw new DomainException(ErrorCodes.DuplicateCode, $"Đối tượng {code} đã tồn tại.");
            if (!await db.Items.AnyAsync(i => i.Id == input.ItemId && i.CompanyId == ctx.CompanyId))
                throw new DomainException(ErrorCodes.NotFound, "Thành phẩm không tồn tại.");
            var wip = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.WipAccountId && a.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.AccountNotFound, "TK chi phí dở dang không tồn tại.");
            if (!wip.IsPostable || wip.CashKind != CashKind.None || wip.OpenItemNature != OpenItemNature.None)
                throw new DomainException(ErrorCodes.ValidationFailed, $"TK {wip.Code} không dùng làm TK chi phí sản xuất dở dang.");
            if (await db.CostObjects.AnyAsync(o => o.CompanyId == ctx.CompanyId && o.WipAccountId == wip.Id))
                throw new DomainException(ErrorCodes.ValidationFailed, $"TK {wip.Code} đã dùng cho đối tượng tính giá thành khác; mỗi đối tượng một TK dở dang chi tiết.");
            var o = new CostObject
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, Name = input.Name.Trim(), ItemId = input.ItemId, WipAccountId = wip.Id,
                PlannedUnitCost = input.PlannedUnitCost, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            db.CostObjects.Add(o);
            await audit.AppendAsync(ctx.CompanyId, ctx, "cost_object.create", "cost_object", o.Id.ToString(), input);
            await db.SaveChangesAsync();
            return o;
        });
    }

    public async Task<IReadOnlyList<CostObject>> CostObjectsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        return await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == ctx.CompanyId).OrderBy(o => o.Code).ToListAsync();
    }

    public async Task<ProductionCostPreview> PreviewAsync(SessionContext ctx, Guid costObjectId, Guid periodId, decimal closingWip, OverheadCapacityInput? capacity = null)
    {
        ctx.Require(Permissions.ReportView);
        var (obj, period) = await LoadAsync(ctx, costObjectId, periodId);
        return await ComputeAsync(ctx.CompanyId, obj, period, closingWip, capacity);
    }

    /// <param name="expectedFingerprint">Dấu của bảng đã xem trước; nguồn chi phí, phiếu nhập hoặc giá trị đã đổi thì từ chối để xem lại.</param>
    public async Task<ProductionCostRun> RunAsync(SessionContext ctx, Guid costObjectId, Guid periodId, decimal closingWip, string note, string? expectedFingerprint = null, OverheadCapacityInput? capacity = null)
    {
        ctx.Require(Permissions.VoucherPost);
        return await db.InTransactionAsync(async () =>
        {
            var (obj, period) = await LoadAsync(ctx, costObjectId, periodId);
            if (period.Status == PeriodStatus.Locked) throw new DomainException(ErrorCodes.PeriodLocked, $"Kỳ {period.StartDate:MM/yyyy} đã khóa sổ.");
            if (await db.ProductionCostRuns.AnyAsync(r => r.CostObjectId == obj.Id && r.Status == ProductionRunStatus.Active && r.PeriodEnd >= period.StartDate))
                throw new DomainException(ErrorCodes.PeriodCosted, "Đối tượng đã tính giá thành kỳ này hoặc kỳ sau; hủy từ kỳ gần nhất nếu cần tính lại.");
            var p = await ComputeAsync(ctx.CompanyId, obj, period, closingWip, capacity);
            if (expectedFingerprint is not null && expectedFingerprint != p.Fingerprint)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Chi phí, công suất hoặc phiếu nhập thành phẩm đã đổi sau khi xem trước (nay tổng giá thành {p.ActualCost.Vn()}, đơn giá {p.UnitCost.Vn()}); xem trước lại rồi mới ghi sổ.");
            // Khấu hao xét trước: chạy khấu hao làm đổi số phải chuyển, nên báo thiếu chuyển trước thì người dùng phải chuyển hai lần.
            if (await UndepreciatedAsync(ctx.CompanyId, period) is { } forgotten)
                throw new DomainException(ErrorCodes.DepreciationPending, forgotten);
            // Quy tắc nói các tài khoản này thuộc dở dang của đối tượng: tính khi chưa chuyển thì giá thành thiếu, và sau đó không chuyển thêm được nữa.
            if ((await ClosingService.ProductionSourcesAsync(db, ctx.CompanyId, obj.WipAccountId, period)).Pending is { Count: > 0 } left)
                throw new DomainException(ErrorCodes.CostingPending, UntransferredText(left));
            await RequireStepOrderAsync(ctx.CompanyId, obj, period);
            if (p.OutputQuantity == 0 && p.Difference != 0)
                throw new DomainException(ErrorCodes.ValidationFailed,
                    $"Kỳ không có thành phẩm nhập kho; toàn bộ chi phí {p.WipBalanceBefore} là dở dang cuối kỳ (nhập đúng số này) hoặc kiểm tra phiếu nhập thành phẩm.");

            var run = new ProductionCostRun
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, CostObjectId = obj.Id, PeriodId = period.Id, PeriodStart = period.StartDate, PeriodEnd = period.EndDate,
                WipBalanceBefore = p.WipBalanceBefore, ProvisionalValue = p.ProvisionalValue, ClosingWip = closingWip, OutputQuantity = p.OutputQuantity,
                ActualCost = p.ActualCost, UnitCost = p.UnitCost, Difference = p.Difference, FixedOverhead = p.Overhead?.FixedOverhead ?? 0, CapacityPercent = p.Overhead?.CapacityPercent, NormalOutput = p.Overhead?.NormalOutput,
                UnabsorbedOverhead = p.Overhead?.Unabsorbed ?? 0, Note = note?.Trim() ?? "", CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            run.ResultJson = JsonSerializer.Serialize(new ProductionCostBasis(p.Sources, p.Receipts, p.Overhead));
            db.ProductionCostRuns.Add(run);
            var idle = p.Overhead?.Unabsorbed ?? 0;
            if (idle != 0 || p.Receipts.Any(r => r.Adjustment != 0))
            {
                var item = await db.Items.AsNoTracking().FirstAsync(i => i.Id == obj.ItemId);
                // Giá vốn chỉ cần khi có phần thành phẩm đã xuất vào giá vốn: chưa ánh xạ thì dùng khóa trống và báo khi thật sự phải ghi.
                var cogs = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "COGS").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync() ?? Guid.Empty;
                var dp = await DecimalsAsync(ctx.CompanyId);
                decimal inStock = 0;
                var issued = new Dictionary<Guid, decimal>();
                foreach (var r in p.Receipts.Where(r => r.Adjustment != 0))
                {
                    var (accountOf, totals) = await StepIssuedAsync(db, stock, ctx.CompanyId, obj.Id, r.DocumentId, r.LineNo, r.Adjustment, period.EndDate, cogs, dp);
                    var split = await stock.AdjustReceiptValueAsync(ctx, r.DocumentId, r.LineNo, r.Adjustment, period.EndDate, run.Id,
                        $"Giá thành thực tế {obj.Code} {period.StartDate:MM/yyyy}", accountOf, totals);
                    inStock += split.InStockPart;
                    foreach (var (account, amount) in totals) issued[account] = issued.GetValueOrDefault(account) + amount;
                }
                if (issued.GetValueOrDefault(Guid.Empty) != 0) await CogsAsync(ctx.CompanyId);
                var label = $"Giá thành {obj.Code} {period.StartDate:MM/yyyy}";
                var gl = new List<VoucherLineInput>();
                if (inStock != 0) gl.Add(new VoucherLineInput(item.InventoryAccountId!.Value, inStock > 0 ? Side.Debit : Side.Credit, Math.Abs(inStock), Description: $"{label} – thành phẩm còn tồn"));
                gl.AddRange(await IssuedLinesAsync(db, ctx.CompanyId, issued, cogs, label));
                if (p.Difference != 0) gl.Add(new VoucherLineInput(obj.WipAccountId, p.Difference > 0 ? Side.Credit : Side.Debit, Math.Abs(p.Difference), Description: $"{label} – kết chuyển chênh lệch so với giá kế hoạch"));
                if (idle != 0)
                {
                    var text = $"{label} – chi phí sản xuất chung cố định không phân bổ do dưới công suất ({p.Overhead!.CapacityPercent.Vn()}%)";
                    gl.Add(new VoucherLineInput(await CogsAsync(ctx.CompanyId), Side.Debit, idle, Description: text));
                    gl.Add(new VoucherLineInput(obj.WipAccountId, Side.Credit, idle, Description: text));
                }
                // Các phiếu bù trừ nhau trong cùng tài khoản tồn kho thì chỉ sổ kho đổi, sổ cái không có gì để ghi.
                if (gl.Count > 0)
                    run.VoucherId = (await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.InventoryCosting, period.EndDate, period.EndDate,
                        $"Tính giá thành {obj.Code} kỳ {period.StartDate:MM/yyyy}: {p.OutputQuantity} × {p.UnitCost}", gl, SourceSystem: ProductionSource, SourceId: run.Id.ToString()))).Id;
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "production.cost", "production_cost_run", run.Id.ToString(),
                new { obj.Code, period = period.StartDate, p.WipBalanceBefore, p.ProvisionalValue, closingWip, p.OutputQuantity, p.ActualCost, p.UnitCost, p.Difference, p.Overhead });
            await db.SaveChangesAsync();
            return run;
        });
    }

    public async Task ReverseAsync(SessionContext ctx, Guid runId, string reason)
    {
        ctx.Require(Permissions.VoucherReverse);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy tính giá thành.");
        await db.InTransactionAsync(async () =>
        {
            var run = await db.ProductionCostRuns.FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Lần tính giá thành không tồn tại.");
            if (run.Status != ProductionRunStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, "Lần tính giá thành đã bị hủy.");
            var own = await db.CostObjects.AsNoTracking().FirstAsync(o => o.Id == run.CostObjectId);
            var after = (await StepLinksAsync(db, ctx.CompanyId, run.PeriodStart, run.PeriodEnd)).Where(l => l.Upstream.Id == own.Id).Select(l => l.Downstream).DistinctBy(o => o.Id).ToList();
            if (after.Count > 0 && await db.ProductionCostRuns.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && r.Status == ProductionRunStatus.Active && r.PeriodStart == run.PeriodStart && after.Select(o => o.Id).Contains(r.CostObjectId))
                    .Select(r => r.CostObjectId).ToListAsync() is { Count: > 0 } later)
                throw new DomainException(ErrorCodes.PeriodCosted, $"Bán thành phẩm của {own.Code} đã vào giá thành {string.Join(", ", after.Where(o => later.Contains(o.Id)).Select(o => o.Code))} kỳ {run.PeriodStart:MM/yyyy}: hủy lần tính của công đoạn sau trước, rồi mới hủy {own.Code}.");
            if (await db.ProductionCostRuns.AnyAsync(r => r.CostObjectId == run.CostObjectId && r.Status == ProductionRunStatus.Active && r.PeriodStart > run.PeriodStart))
                throw new DomainException(ErrorCodes.PeriodCosted, "Kỳ sau đã tính giá thành; hủy từ kỳ gần nhất trở về trước.");
            // Chênh lệch của bán thành phẩm đã vào dở dang công đoạn sau: lệnh nhận hàng nay đã hoàn thành thì đã ghi Có 154 cả phần đó, hủy sẽ ghi Có lần nữa (cùng quy tắc HK-01).
            await stock.RequireNoLockedWipAsync(ctx.CompanyId, run.Id, $"Lần tính giá thành {own.Code} kỳ {run.PeriodStart:MM/yyyy}");
            if (run.VoucherId is { } vid) await engine.ReverseCoreAsync(ctx, vid, run.PeriodEnd, $"Hủy tính giá thành: {reason}", allowModuleOwned: true);
            // Phần chênh lệch đã đi theo hàng xuất sau lần tính: chuyển phần đó từ tồn kho sang nơi nhận để hai sổ cùng về giá trước khi tính. Bán thành phẩm đã xuất cho lệnh công đoạn sau
            // đang chạy thì ghi Có dở dang của lệnh đó (L8, chị chốt 31/12/2026); lệnh đó đã hoàn thành, kỳ giá thành đã chốt thì chặn; còn lại vào giá vốn.
            var obj = await db.CostObjects.AsNoTracking().FirstAsync(o => o.Id == run.CostObjectId);
            var shifts = await stock.ReverseValueAdjustmentsAsync(ctx, run.Id, run.PeriodEnd, $"Hủy tính giá thành: {reason}", $"Lần tính giá thành {own.Code} kỳ {run.PeriodStart:MM/yyyy}");
            if (shifts.Any(x => x.Amount != 0))
            {
                var text = $"Hủy giá thành {obj.Code} {run.PeriodStart:MM/yyyy}";
                var lines = await stock.RepriceShiftLinesAsync(shifts, await CogsAsync(ctx.CompanyId), text);
                if (lines.Count > 0)
                    await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.InventoryCosting, run.PeriodEnd, run.PeriodEnd, $"{text}: phần thành phẩm đã xuất", lines,
                        SourceSystem: ProductionSource, SourceId: run.Id + ":reprice"));
            }
            run.Status = ProductionRunStatus.Reversed;
            run.ReversedAt = clock.UtcNow;
            run.ReversedBy = ctx.UserId;
            await audit.AppendAsync(ctx.CompanyId, ctx, "production.cost_reverse", "production_cost_run", run.Id.ToString(), new { reason });
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<ProductionCostRun>> RunsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        return await db.ProductionCostRuns.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId)
            .OrderByDescending(r => r.PeriodStart).ThenByDescending(r => r.CreatedAt).ToListAsync();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Các cặp công đoạn trong khoảng ngày (tính giá thành phân bước): thành phẩm của đối tượng <c>Upstream</c> (bán thành phẩm) đã xuất làm vật tư vào dở dang của đối tượng <c>Downstream</c>.
    /// Phiếu xuất đã đảo không tính.
    /// </summary>
    internal static async Task<List<(CostObject Upstream, CostObject Downstream)>> StepLinksAsync(HakDbContext db, Guid companyId, DateOnly start, DateOnly end)
    {
        var objects = await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == companyId).ToListAsync();
        if (objects.Count < 2) return [];
        var wips = objects.Select(o => o.WipAccountId).ToList();
        var items = objects.Select(o => o.ItemId).Distinct().ToList();
        var used = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.Quantity < 0 && m.ReversesMovementId == null && m.MovementDate >= start && m.MovementDate <= end && items.Contains(m.ItemId)
                        && m.CounterAccountId != null && wips.Contains(m.CounterAccountId.Value) && !db.StockMovements.Any(r => r.ReversesMovementId == m.Id))
            .Select(m => new { m.ItemId, Wip = m.CounterAccountId!.Value }).Distinct().ToListAsync();
        return used.SelectMany(u => objects.Where(up => up.ItemId == u.ItemId).SelectMany(up => objects.Where(down => down.WipAccountId == u.Wip && down.Id != up.Id).Select(down => (up, down))))
            .DistinctBy(x => (x.up.Id, x.down.Id)).OrderBy(x => x.up.Code, StringComparer.Ordinal).ThenBy(x => x.down.Code, StringComparer.Ordinal).ToList();
    }

    /// <summary>Thứ tự công đoạn sai trong kỳ: công đoạn trước chưa tính giá thành, hoặc công đoạn sau đã tính theo giá tạm. Null khi đúng thứ tự.</summary>
    private async Task<string?> StepOrderProblemAsync(Guid companyId, CostObject obj, AccountingPeriod period)
    {
        var links = await StepLinksAsync(db, companyId, period.StartDate, period.EndDate);
        if (links.Count == 0) return null;
        var active = await db.ProductionCostRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == ProductionRunStatus.Active && r.PeriodStart == period.StartDate).Select(r => r.CostObjectId).ToListAsync();
        var before = links.Where(l => l.Downstream.Id == obj.Id && !active.Contains(l.Upstream.Id)).Select(l => l.Upstream.Code).Distinct().ToList();
        if (before.Count > 0)
            return $"Bán thành phẩm của {string.Join(", ", before)} đã xuất vào dở dang của {obj.Code} trong kỳ: tính giá thành {string.Join(", ", before)} kỳ {period.StartDate:MM/yyyy} trước, để {obj.Code} nhận giá thành thực tế của công đoạn trước.";
        var after = links.Where(l => l.Upstream.Id == obj.Id && active.Contains(l.Downstream.Id)).Select(l => l.Downstream.Code).Distinct().ToList();
        return after.Count == 0 ? null
            : $"{string.Join(", ", after)} đã tính giá thành kỳ {period.StartDate:MM/yyyy} theo giá tạm của bán thành phẩm {obj.Code}: hủy lần tính của {string.Join(", ", after)} trước, tính {obj.Code} rồi tính lại.";
    }

    private async Task RequireStepOrderAsync(Guid companyId, CostObject obj, AccountingPeriod period)
    {
        if (await StepOrderProblemAsync(companyId, obj, period) is { } problem) throw new DomainException(ErrorCodes.CostingPending, problem);
    }

    /// <summary>
    /// Phần chênh lệch giá thành của thành phẩm đã xuất đi theo nơi nhận: bán thành phẩm xuất vào dở dang của đối tượng tính giá thành khác mà công đoạn đó chưa tính giá thành kỳ của phiếu xuất hay kỳ của ngày ghi phần chênh lệch
    /// (và lệnh sản xuất nhận hàng chưa hoàn thành) thì vào dở dang đó, để công đoạn sau nhận giá thành thực tế; còn lại vào giá vốn như trước. Số của từng tài khoản khớp đúng dòng bút toán.
    /// </summary>
    internal static async Task<(Func<StockMovement, Guid?> AccountOf, Dictionary<Guid, decimal> Totals)> StepIssuedAsync(HakDbContext db, StockService stock, Guid companyId, Guid ownObjectId,
        Guid receiptDocumentId, int lineNo, decimal difference, DateOnly date, Guid cogs, int dp)
    {
        var split = await stock.PriceDifferenceSplitAsync(companyId, receiptDocumentId, lineNo, difference, date);
        if (split.IssuedPart == 0) return (_ => cogs, []);
        var used = (await stock.IssuedFromAsync(companyId, split.ReceiptMovementId, date)).Where(u => u.Quantity > 0).ToList();
        var others = await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == companyId && o.Id != ownObjectId).ToDictionaryAsync(o => o.WipAccountId);
        var costed = await db.ProductionCostRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == ProductionRunStatus.Active).Select(r => new { r.CostObjectId, r.PeriodEnd }).ToListAsync();
        var docs = used.Select(u => u.Movement.DocumentId).Distinct().ToList();
        var done = (await (from i in db.ProductionOrderIssues.AsNoTracking() join o in db.ProductionOrders on i.OrderId equals o.Id
                           where docs.Contains(i.StockDocumentId) && (o.Status == ProductionOrderStatus.Completed || o.Status == ProductionOrderStatus.Closed) select i.StockDocumentId).ToListAsync()).ToHashSet();
        Guid? To(StockMovement m) => m.CounterAccountId is { } a && others.TryGetValue(a, out var next) && !done.Contains(m.DocumentId)
                                     && !costed.Any(c => c.CostObjectId == next.Id && (c.PeriodEnd >= m.MovementDate || c.PeriodEnd >= date)) ? a : cogs;
        var groups = used.GroupBy(u => To(u.Movement)!.Value).Select(g => (Account: g.Key, Quantity: g.Sum(x => x.Quantity))).ToList();
        var scale = MoneyMath.HasAtMostDecimals(split.IssuedPart, dp) ? dp : MoneyMath.StorageScale;
        var parts = groups.Count <= 1 ? new[] { split.IssuedPart } : Spread(split.IssuedPart, groups.Select(g => g.Quantity).ToList(), scale);
        var totals = groups.Count == 0 ? new Dictionary<Guid, decimal> { [cogs] = split.IssuedPart } : groups.Select((g, i) => (g.Account, Amount: parts[i])).ToDictionary(x => x.Account, x => x.Amount);
        return (To, totals);
    }

    /// <summary>Dòng bút toán của phần thành phẩm đã xuất: giá vốn, hoặc dở dang của công đoạn sau (ghi rõ đối tượng nhận).</summary>
    internal static async Task<List<VoucherLineInput>> IssuedLinesAsync(HakDbContext db, Guid companyId, IReadOnlyDictionary<Guid, decimal> issued, Guid cogs, string label)
    {
        var codes = await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == companyId).ToDictionaryAsync(o => o.WipAccountId, o => o.Code);
        return issued.Where(x => x.Value != 0).OrderBy(x => x.Key == cogs ? 0 : 1).ThenBy(x => codes.GetValueOrDefault(x.Key), StringComparer.Ordinal)
            .Select(x => new VoucherLineInput(x.Key, x.Value > 0 ? Side.Debit : Side.Credit, Math.Abs(x.Value),
                Description: x.Key == cogs ? $"{label} – thành phẩm đã xuất" : $"{label} – bán thành phẩm đã xuất cho công đoạn {codes[x.Key]}")).ToList();
    }

    private async Task<Guid> CogsAsync(Guid companyId)
        => await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == "COGS").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
           ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa ánh xạ vai trò tài khoản COGS.");

    internal sealed record OutputMovement(Guid Id, Guid DocumentId, string Number, int LineNo, DateOnly MovementDate, decimal Quantity);

    /// <summary>Phiếu nhập thành phẩm đã ghi sổ của đối tượng trong khoảng ngày, theo thứ tự sổ kho.</summary>
    internal static async Task<List<OutputMovement>> ReceiptsAsync(HakDbContext db, Guid companyId, CostObject obj, DateOnly start, DateOnly end)
        => await (from m in db.StockMovements
                  join d in db.StockDocuments on m.DocumentId equals d.Id
                  where m.CompanyId == companyId && d.Type == StockDocumentType.Receipt && d.Status == StockDocumentStatus.Posted
                        && m.Quantity > 0 && m.ReversesMovementId == null && m.CounterAccountId == obj.WipAccountId && m.ItemId == obj.ItemId
                        && m.MovementDate >= start && m.MovementDate <= end
                        // Phế liệu thu hồi đã ghi Có dở dang: là khoản giảm chi phí, không phải thành phẩm nên không vào sản lượng, không điều chỉnh giá thành.
                        && !db.ProductionOrderIssues.Any(i => i.StockDocumentId == d.Id && i.Kind == ProductionDocumentKind.ScrapRecovery)
                  orderby m.Sequence
                  select new OutputMovement(m.Id, m.DocumentId, d.Number, m.LineNo, m.MovementDate, m.Quantity)).AsNoTracking().ToListAsync();

    private async Task<ProductionCostPreview> ComputeAsync(Guid companyId, CostObject obj, AccountingPeriod period, decimal closingWip, OverheadCapacityInput? capacity)
    {
        var dp = await DecimalsAsync(companyId);
        if (closingWip < 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Chi phí dở dang cuối kỳ không được âm.");
        if (!MoneyMath.HasAtMostDecimals(closingWip, dp)) throw new DomainException(ErrorCodes.ValidationFailed, $"Chi phí dở dang cuối kỳ {closingWip.Vn()} có quá {dp} chữ số lẻ của tiền hạch toán.");
        var receipts = await ReceiptsAsync(db, companyId, obj, period.StartDate, period.EndDate);
        // Vật tư đã xuất vào dở dang mà chưa có giá (kho bình quân cuối tháng) thì dở dang đang thiếu: dừng lại, không coi giá là 0. Cặp xuất – đảo chưa tính giá tự triệt tiêu.
        // Chi phí tập hợp ở 621, 622, 627 rồi mới chuyển sang thì xét cả các tài khoản đó.
        var (costAccounts, untransferred) = await ClosingService.ProductionSourcesAsync(db, companyId, obj.WipAccountId, period);
        var pending = await ClosingService.UnpricedIssuesAsync(db, companyId, [obj.WipAccountId, .. costAccounts], period.EndDate);
        if (pending.Count > 0)
            throw new DomainException(ErrorCodes.CostingPending, $"Phiếu xuất vật tư chưa tính giá: {string.Join(", ", pending.Select(x => x.Number).Distinct().Take(5))}. Tính giá xuất kho {string.Join(", ", pending.Select(x => x.Warehouse).Distinct())} kỳ {period.StartDate:MM/yyyy} trước rồi mới tính giá thành.");
        var ids = receipts.Select(r => r.Id).ToList();
        var valuations = await db.StockValuations.AsNoTracking().Where(v => ids.Contains(v.MovementId) && v.VoidedAt == null).ToDictionaryAsync(v => v.MovementId, v => v.Value);
        var adjustments = (await db.StockValueAdjustments.AsNoTracking().Where(a => ids.Contains(a.TargetMovementId) && a.AdjustmentDate <= period.EndDate)
            .Select(a => new { a.TargetMovementId, a.Value }).ToListAsync()).GroupBy(a => a.TargetMovementId).ToDictionary(g => g.Key, g => g.Sum(a => a.Value));
        var lines = receipts.Select(r => new ProductionReceiptLine(r.DocumentId, r.Number, r.LineNo, r.MovementDate, r.Quantity,
            valuations.GetValueOrDefault(r.Id) + adjustments.GetValueOrDefault(r.Id))).ToList();

        var wip = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == companyId && l.AccountId == obj.WipAccountId && l.PostingDate <= period.EndDate)
            .GroupBy(l => l.Side).Select(g => new { g.Key, Total = g.Sum(x => x.Amount) }).ToListAsync();
        var balance = wip.Sum(x => x.Key == Side.Debit ? x.Total : -x.Total);
        var provisional = lines.Sum(l => l.Value);
        var quantity = lines.Sum(l => l.Quantity);
        var sources = await SourcesAsync(companyId, obj, period);
        var overhead = capacity is null ? null : SplitOverhead(capacity, quantity, await ConversionCostAsync(companyId, sources, costAccounts, period), dp);
        var idle = overhead?.Unabsorbed ?? 0;
        if (idle != 0)
            sources.Add(new CostSourceRow(CostSourceKind.IdleOverhead, null, null, period.EndDate,
                $"Chi phí sản xuất chung cố định không phân bổ: công suất {overhead!.CapacityPercent.Vn()}% của {overhead.FixedOverhead.Vn()}, vào thẳng giá vốn", -idle));
        var actual = balance + provisional - closingWip - idle;
        if (actual < 0) throw new DomainException(ErrorCodes.ValidationFailed, idle == 0 ? $"Dở dang cuối kỳ {closingWip} lớn hơn tổng chi phí sản xuất {balance + provisional}."
            : $"Dở dang cuối kỳ {closingWip.Vn()} cộng chi phí chung không phân bổ {idle.Vn()} lớn hơn tổng chi phí sản xuất {(balance + provisional).Vn()}.");
        if (quantity != 0)
        {
            var adjust = await AdjustmentsAsync(companyId, lines, actual - provisional, dp);
            lines = lines.Select((l, i) => l with { Target = l.Value + adjust[i], Adjustment = adjust[i] }).ToList();
        }
        var warnings = new List<string>();
        if (await UndepreciatedAsync(companyId, period) is { } forgotten) warnings.Add(forgotten);
        if (untransferred.Count > 0) warnings.Add(UntransferredText(untransferred));
        if (await ProductionOrderService.OpenWipWarningAsync(db, companyId, obj.Id, period.EndDate, closingWip) is { } openWip) warnings.Add(openWip);
        if (await StepOrderProblemAsync(companyId, obj, period) is { } order) warnings.Add(order);
        var routes = new List<object>();
        if (receipts.Count > 0 && lines.Any(l => l.Adjustment != 0))
        {
            var after = 0m;
            var cogs = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == "COGS")
                .Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync() ?? Guid.Empty;
            foreach (var line in lines.Where(l => l.Adjustment != 0).OrderBy(l => l.DocumentId).ThenBy(l => l.LineNo))
            {
                var (_, totals) = await StepIssuedAsync(db, stock, companyId, obj.Id, line.DocumentId, line.LineNo, line.Adjustment, period.EndDate, cogs, dp);
                routes.Add(new { line.DocumentId, line.LineNo, Totals = totals.OrderBy(t => t.Key).ToArray() });
            }
            foreach (var r in receipts.OrderBy(r => r.Id))
            {
                var issues = await stock.IssuedFromAsync(companyId, r.Id, period.EndDate);
                after += issues.Where(x => x.Movement.MovementDate > period.EndDate).Sum(x => x.Quantity);
                foreach (var (m, qty) in issues.OrderBy(x => x.Movement.Id))
                    routes.Add(new { Receipt = r.Id, m.Id, m.DocumentId, m.MovementDate, m.CounterAccountId, qty });
            }
            if (after > 0) warnings.Add($"{after.Vn()} thành phẩm xuất sau ngày {period.EndDate.Vn()}: phần chênh lệch của số này vào giá vốn kỳ {period.StartDate:MM/yyyy}, không phải kỳ xuất.");
        }
        var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { obj.Id, Period = period.Id, closingWip, Sources = sources, Receipts = lines, Overhead = overhead, routes, warnings })))[..32];
        return new ProductionCostPreview(obj.Id, period.StartDate, period.EndDate, balance, provisional, closingWip, quantity, actual,
            quantity == 0 ? 0 : MoneyMath.Round(actual / quantity, dp + 2), actual - provisional, lines, sources, warnings, fingerprint,
            overhead, await SuggestedFixedOverheadAsync(companyId, obj, period));
    }

    /// <summary>Kiểm tra và tính phần chi phí chung cố định không phân bổ. Null khi chạy từ 100% trở lên mà không nhập chi phí cố định.</summary>
    private static OverheadSplit? SplitOverhead(OverheadCapacityInput input, decimal output, decimal gathered, int dp)
    {
        var (cost, percent, normal) = input;
        DomainException Invalid(string message) => new(ErrorCodes.ValidationFailed, message);
        if (cost < 0 || !MoneyMath.HasAtMostDecimals(cost, dp)) throw Invalid($"Chi phí sản xuất chung cố định phải không âm và tối đa {dp} chữ số lẻ.");
        if (percent is not null && normal is not null) throw Invalid("Chỉ nhập một trong hai: tỷ lệ công suất thực tế, hoặc sản lượng ở công suất bình thường.");
        if (percent < 0 || percent is { } typed && !MoneyMath.HasAtMostDecimals(typed, MoneyMath.StorageScale)) throw Invalid("Tỷ lệ công suất thực tế phải không âm và tối đa 4 chữ số lẻ.");
        if (normal is <= 0) throw Invalid("Sản lượng ở công suất bình thường phải lớn hơn 0.");
        // So bằng phép nhân để không mất phần lẻ của tỷ lệ: phần phân bổ = chi phí cố định × thực tế ÷ bình thường.
        var (used, full) = normal is { } n ? (output, n) : (percent ?? 100, 100m);
        if (cost == 0) return used >= full ? null : throw Invalid("Công suất dưới 100% thì phải nhập chi phí sản xuất chung cố định của kỳ.");
        // Chi phí cố định là một phần của chi phí (ngoài vật tư) đã vào dở dang trong kỳ; nhập quá số đó là nhầm và sẽ đẩy cả vật tư sang giá vốn.
        if (cost > gathered) throw Invalid($"Chi phí sản xuất chung cố định {cost.Vn()} lớn hơn chi phí ngoài vật tư đã tập hợp trong kỳ ({Math.Max(gathered, 0).Vn()}).");
        return new OverheadSplit(cost, MoneyMath.Round(used * 100 / full, MoneyMath.StorageScale), normal, used >= full ? 0 : cost - MoneyMath.Round(cost * used / full, dp));
    }

    /// <summary>Chi phí ngoài vật tư đã vào dở dang trong kỳ. Vật tư ghi qua 621 nằm trong bút toán chuyển nên phải trừ riêng.</summary>
    private async Task<decimal> ConversionCostAsync(Guid companyId, IReadOnlyList<CostSourceRow> sources, IReadOnlySet<Guid> costAccounts, AccountingPeriod period)
    {
        // Tài khoản chi phí chung chia cho nhiều đối tượng là chi phí chế biến trọn vẹn, và vật tư ghi ở đó không thuộc riêng đối tượng này.
        var direct = costAccounts.Except(await ClosingService.SharedAccountsAsync(db, companyId, period.Id)).ToList();
        var material = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                              where l.CompanyId == companyId && direct.Contains(l.AccountId) && l.PostingDate >= period.StartDate && l.PostingDate <= period.EndDate
                                  && (v.SourceSystem == StockService.StockSource || v.SourceSystem == StockService.CostingSource)
                              select new { l.Side, l.Amount }).AsNoTracking().ToListAsync();
        return sources.Where(s => s.Kind is CostSourceKind.Transfer or CostSourceKind.Depreciation or CostSourceKind.OtherCost or CostSourceKind.PriorCosting).Sum(s => s.Amount)
            - material.Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount);
    }

    /// <summary>Lời nhắc khi còn thẻ TSCĐ, CCDC của sản xuất phải ghi khấu hao, phân bổ trong kỳ mà chưa chạy; null khi đủ. Thiếu khoản này thì giá thành thấp hơn thực tế.</summary>
    private async Task<string?> UndepreciatedAsync(Guid companyId, AccountingPeriod period)
    {
        var accounts = await ClosingService.ProductionAccountsAsync(db, companyId);
        var codes = await new AssetService(db, engine, audit, clock).PendingExpenseAsync(companyId, period, accounts);
        return codes.Count == 0 ? null : $"Chưa chạy khấu hao TSCĐ / phân bổ CCDC kỳ {period.StartDate:MM/yyyy} cho các tài sản sản xuất: {string.Join(", ", codes.Take(5))}{(codes.Count > 5 ? $" và {codes.Count - 5} thẻ khác" : "")}. Hãy chạy khấu hao trước khi tính giá thành.";
    }

    /// <summary>
    /// Chi phí chung cố định đã vào dở dang của đối tượng trong kỳ: phần chuyển từ tài khoản vai trò <see cref="FixedOverheadRole"/> (gồm tài khoản con), cộng khấu hao TSCĐ ghi thẳng vào dở dang.
    /// </summary>
    private async Task<decimal> SuggestedFixedOverheadAsync(Guid companyId, CostObject obj, AccountingPeriod period)
    {
        var code = await (from m in db.AccountRoleMappings join a in db.Accounts on m.AccountId equals a.Id where m.CompanyId == companyId && m.RoleCode == FixedOverheadRole select a.Code).FirstOrDefaultAsync();
        var depreciation = await AssetService.DepreciationIntoAsync(db, companyId, obj.WipAccountId, period.StartDate, period.EndDate);
        if (code is null) return depreciation;
        var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id join a in db.Accounts on l.AccountId equals a.Id
                           where l.CompanyId == companyId && v.SourceSystem == ClosingService.ProductionSourceSystem && l.PostingDate >= period.StartDate && l.PostingDate <= period.EndDate
                               && (l.AccountId == obj.WipAccountId || a.Code.StartsWith(code))
                           select new { v.Id, l.AccountId, l.Side, l.Amount, l.Description }).AsNoTracking().ToListAsync();
        // Dòng nguồn và dòng đích của một tài khoản mang cùng diễn giải; lấy số ở dòng đích vì tài khoản nguồn có thể chia cho nhiều đối tượng.
        var from = lines.Where(l => l.AccountId != obj.WipAccountId).Select(l => (l.Id, l.Description)).ToHashSet();
        return depreciation + Math.Max(0, lines.Where(l => l.AccountId == obj.WipAccountId && from.Contains((l.Id, l.Description))).Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount));
    }

    /// <summary>
    /// Số điều chỉnh của từng phiếu nhập, tổng đúng bằng chênh lệch cả kỳ. Phiếu nhập trực tiếp là sản phẩm đồng nhất nên cùng về một đơn giá, kể cả khi các chênh lệch bù nhau bằng 0.
    /// Phiếu của lệnh sản xuất có giá thành theo lệnh: chỉ nhận phần chênh lệch theo lượng, không san bằng giá giữa các lệnh.
    /// </summary>
    private async Task<decimal[]> AdjustmentsAsync(Guid companyId, IReadOnlyList<ProductionReceiptLine> lines, decimal difference, int dp)
    {
        var shares = Spread(difference, lines.Select(l => l.Quantity).ToList(), dp);
        var ids = lines.Select(l => l.DocumentId).Distinct().ToList();
        var ofOrders = (await db.ProductionOrderIssues.AsNoTracking().Where(i => i.CompanyId == companyId && ids.Contains(i.StockDocumentId)).Select(i => i.StockDocumentId).ToListAsync())
            .Concat(await db.ProductionOrders.AsNoTracking().Where(o => o.CompanyId == companyId && o.ReceiptDocumentId != null && ids.Contains(o.ReceiptDocumentId.Value)).Select(o => o.ReceiptDocumentId!.Value).ToListAsync()).ToHashSet();
        var direct = Enumerable.Range(0, lines.Count).Where(i => !ofOrders.Contains(lines[i].DocumentId)).ToList();
        if (direct.Count < 2) return shares;
        var targets = Spread(direct.Sum(i => lines[i].Value + shares[i]), direct.Select(i => lines[i].Quantity).ToList(), dp);
        for (var k = 0; k < direct.Count; k++) shares[direct[k]] = targets[k] - lines[direct[k]].Value;
        return shares;
    }

    /// <summary>Cầu nối chi phí của tài khoản dở dang: số dư đầu kỳ rồi từng chứng từ đã ghi trong kỳ. Không nhập lại chi phí: mọi số lấy từ sổ cái.</summary>
    private async Task<List<CostSourceRow>> SourcesAsync(Guid companyId, CostObject obj, AccountingPeriod period)
    {
        var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                           where l.CompanyId == companyId && l.AccountId == obj.WipAccountId && l.PostingDate <= period.EndDate
                           select new { v.Id, v.Number, v.VoucherType, v.Description, v.SourceSystem, l.PostingDate, l.Side, l.Amount, Line = l.Description }).AsNoTracking().ToListAsync();
        decimal Signed(Side side, decimal amount) => side == Side.Debit ? amount : -amount;
        var rows = new List<CostSourceRow> { new(CostSourceKind.Opening, null, null, null, "Dở dang đầu kỳ", lines.Where(l => l.PostingDate < period.StartDate).Sum(l => Signed(l.Side, l.Amount))) };
        foreach (var g in lines.Where(l => l.PostingDate >= period.StartDate).GroupBy(l => l.Id).OrderBy(g => g.First().PostingDate).ThenBy(g => g.First().Number, StringComparer.Ordinal))
        {
            var (v, amount) = (g.First(), g.Sum(l => Signed(l.Side, l.Amount)));
            if (amount == 0) continue;
            if (v.SourceSystem == ClosingService.ProductionSourceSystem)
            {
                // Một dòng cho mỗi tài khoản nguồn (621, 622, 627x) để thấy giá thành gồm những khoản nào.
                rows.AddRange(g.GroupBy(l => l.Line ?? v.Description).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new CostSourceRow(CostSourceKind.Transfer, v.Id, v.Number, v.PostingDate, x.Key, x.Sum(l => Signed(l.Side, l.Amount)))));
                continue;
            }
            var stockDocument = v.SourceSystem == StockService.StockSource;
            rows.Add(new CostSourceRow(v.SourceSystem == ProductionSource ? CostSourceKind.PriorCosting
                : v.VoucherType == VoucherTypes.InventoryIssue || (v.SourceSystem == StockService.CostingSource && amount > 0) ? CostSourceKind.Material
                : v.VoucherType == VoucherTypes.InventoryReceipt && stockDocument ? await ReceiptKindAsync(v.Id, obj)
                : v.VoucherType == VoucherTypes.Depreciation ? CostSourceKind.Depreciation
                : amount > 0 ? CostSourceKind.OtherCost : CostSourceKind.OtherCredit, v.Id, v.Number, v.PostingDate, v.Description, amount));
        }
        return rows;
    }

    private static string UntransferredText(IReadOnlyList<(string Code, decimal Balance)> left)
        => $"Còn chi phí sản xuất chưa chuyển sang dở dang: {string.Join("; ", left.Select(x => $"{x.Code} {x.Balance.Vn()}"))}. Chuyển ở Kỳ kế toán (Xem trước kết chuyển, Chuyển chi phí sản xuất) và ghi sổ trước khi tính giá thành.";

    private async Task<CostSourceKind> ReceiptKindAsync(Guid voucherId, CostObject obj)
    {
        if (await (from d in db.StockDocuments join i in db.ProductionOrderIssues on d.Id equals i.StockDocumentId where d.VoucherId == voucherId && i.Kind == ProductionDocumentKind.ScrapRecovery select i.Id).AnyAsync())
            return CostSourceKind.ScrapRecovery;
        return await (from d in db.StockDocuments join m in db.StockMovements on d.Id equals m.DocumentId where d.VoucherId == voucherId && m.ItemId == obj.ItemId && m.CounterAccountId == obj.WipAccountId select m.Id).AnyAsync()
            ? CostSourceKind.Output : CostSourceKind.MaterialReturn;
    }

    /// <summary>Spreads <paramref name="total"/> by quantity with the largest-remainder method, so the shares add up exactly.
    /// Tính bằng số nguyên đơn vị tiền nhỏ nhất: số tiền có phần lẻ dưới đơn vị đó bị từ chối, và số đơn vị còn dư luôn ít hơn số phần nên phép chia chắc chắn dừng.</summary>
    public static decimal[] Spread(decimal total, IReadOnlyList<decimal> quantities, int decimals)
    {
        var scale = Pow(decimals);
        var units = total * scale;
        if (units != Math.Truncate(units)) throw new DomainException(ErrorCodes.ValidationFailed, $"Số tiền {total.Vn()} có phần lẻ dưới đơn vị tiền nhỏ nhất ({decimals} chữ số lẻ), không chia được.");
        var sum = quantities.Sum();
        if (units == 0) return new decimal[quantities.Count];
        if (sum <= 0 || quantities.Any(q => q < 0)) throw new DomainException(ErrorCodes.ValidationFailed, "Không có sản lượng để chia số tiền.");
        var exact = quantities.Select(q => units * q / sum).ToList();
        var shares = exact.Select(Math.Truncate).ToArray();
        var rest = (int)(units - shares.Sum());
        foreach (var i in Enumerable.Range(0, shares.Length).Where(i => quantities[i] > 0).OrderByDescending(i => Math.Abs(exact[i] - shares[i])).Take(Math.Abs(rest))) shares[i] += Math.Sign(rest);
        return shares.Select(x => x / scale).ToArray();
    }

    private static decimal Pow(int decimals) { decimal p = 1; for (var i = 0; i < decimals; i++) p *= 10; return p; }

    private async Task<(CostObject, AccountingPeriod)> LoadAsync(SessionContext ctx, Guid costObjectId, Guid periodId)
    {
        var obj = await db.CostObjects.AsNoTracking().FirstOrDefaultAsync(o => o.Id == costObjectId && o.CompanyId == ctx.CompanyId)
                  ?? throw new DomainException(ErrorCodes.NotFound, "Đối tượng tính giá thành không tồn tại.");
        var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
        return (obj, period);
    }

    private async Task<int> DecimalsAsync(Guid companyId)
    {
        var currency = await db.Companies.Where(c => c.Id == companyId).Select(c => c.FunctionalCurrency).FirstAsync();
        return await db.Currencies.Where(c => c.Code == currency).Select(c => c.DecimalPlaces).FirstAsync();
    }
}
