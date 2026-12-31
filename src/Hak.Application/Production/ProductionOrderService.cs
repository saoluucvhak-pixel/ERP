using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Organization;
using Hak.Domain.Production;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Production;

public sealed record BomLineInput(Guid RawItemId, decimal QuantityPerUnit, decimal ScrapRate = 0);

public sealed record BomView(Guid Id, Guid ItemId, string ItemCode, string ItemName, string? Note, IReadOnlyList<BomLineView> Lines);
public sealed record BomLineView(Guid RawItemId, string RawCode, string RawName, string Unit, decimal QuantityPerUnit, decimal ScrapRate);

/// <param name="CostCenterId">Bộ phận nhận chi phí của lệnh; trống thì theo bộ phận của kho.</param>
public sealed record ProductionOrderInput(Guid ItemId, Guid CostObjectId, Guid WarehouseId, decimal PlannedQuantity, DateOnly PlannedStart, string? Note = null, Guid? CostCenterId = null);

public sealed record RequirementRow(Guid RawItemId, string Code, string Name, string Unit, decimal Required, decimal Issued, decimal Remaining, decimal OnHand, decimal Shortage);

public sealed record MaterialUsageRow(Guid RawItemId, string Code, string Name, string Unit, decimal StandardQuantity, decimal IssuedQuantity, decimal Variance, decimal Cost);

/// <summary>
/// Bảng tính giá thành của lệnh: chi phí nguyên vật liệu (621), nhân công (622), sản xuất chung (627), trừ phế liệu thu hồi đã nhập kho (ghi Có dở dang),
/// tổng dồn vào TK dở dang (154), giá thành đơn vị. TotalCost = MaterialCost + LaborCost + OverheadCost − ScrapRecovery.
/// </summary>
public sealed record CostSheet(Guid OrderId, string Number, ProductionOrderStatus Status, decimal Quantity, bool QuantityIsActual, decimal MaterialCost, decimal LaborCost, decimal OverheadCost,
    decimal TotalCost, decimal UnitCost, IReadOnlyList<MaterialUsageRow> Materials, decimal LaborHours, decimal MachineHours, decimal ScrapRecovery = 0);

/// <summary>Một dòng phế liệu, sản phẩm phụ thu hồi: số lượng và giá trị thu hồi ước tính (giá trị thuần có thể thực hiện) do người dùng nhập.</summary>
/// <param name="Lots">Phế liệu theo dõi lô, số sê-ri: lô của hàng thu hồi (T11), tổng bằng số lượng.</param>
public sealed record ScrapLineInput(Guid ItemId, decimal Quantity, decimal Value, IReadOnlyList<LotPick>? Lots = null);

/// <summary>Một dòng của bảng nổ định mức: cấp 1 là vật tư trực tiếp của thành phẩm; bán thành phẩm có định mức riêng thì nổ tiếp ở cấp dưới.</summary>
public sealed record ExplodedRow(int Level, string ParentCode, Guid ItemId, string Code, string Name, string Unit, decimal Required, bool IsSemiFinished);

/// <summary>Nhu cầu vật tư gốc (không có định mức riêng) cộng qua mọi cấp, so với tồn khả dụng hiện tại (tồn thực trừ hàng đang giữ cho đơn).</summary>
public sealed record ExplodedMaterial(Guid ItemId, string Code, string Name, string Unit, decimal Required, decimal OnHand, decimal Reserved, decimal Available, decimal Shortage);

public sealed record BomExplosion(Guid ItemId, string Code, string Name, string Unit, decimal Quantity, Guid? WarehouseId, IReadOnlyList<ExplodedRow> Levels, IReadOnlyList<ExplodedMaterial> Materials);

public sealed record ProductionOrderRow(Guid Id, string Number, Guid ItemId, string ItemCode, string ItemName, string Unit, decimal PlannedQuantity, decimal? ActualQuantity,
    DateOnly PlannedStart, DateOnly? CompletedDate, ProductionOrderStatus Status, decimal TotalCost, decimal UnitCost, Guid? ReceiptDocumentId, string? Note, Guid? WarehouseId = null);

public sealed record ConfirmationRow(Guid Id, DateOnly WorkDate, string WorkCenterCode, string WorkCenterName, decimal LaborHours, decimal MachineHours, decimal LaborCost, decimal OverheadCost,
    string? Note, bool Voided, string? VoidReason);

/// <summary>Phiếu kho của lệnh. <c>Quantity</c> chỉ có với phiếu nhập thành phẩm (một mặt hàng); <c>Value</c> là giá trị trên phiếu nhập, phiếu xuất do kho tính giá.</summary>
public sealed record OrderIssueRow(Guid StockDocumentId, string Number, StockDocumentStatus Status, DateOnly Date, ProductionDocumentKind Kind, decimal? Quantity, decimal? Value);

/// <summary>Nguyên vật liệu còn trả lại kho được: đã xuất và ghi sổ trừ phần đã trả (kể cả phiếu trả nháp), giá trị tương ứng theo giá đã xuất cho lệnh.</summary>
/// <param name="Lots">Nguyên vật liệu theo dõi lô, số sê-ri: phần còn trả được của từng lô (lô đã xuất cho lệnh trừ các phiếu trả nháp hoặc đã ghi); vật tư thường là null.</param>
public sealed record ReturnableRow(Guid RawItemId, string Code, string Name, string Unit, decimal Quantity, decimal? Value, IReadOnlyList<LotPick>? Lots = null);
/// <param name="Lots">Nguyên vật liệu theo dõi lô, số sê-ri: lô của hàng trả, trong các lô đã xuất cho lệnh (T11). Để trống thì lấy theo phiếu xuất khi chỉ có một cách hiểu.</param>
public sealed record MaterialReturnLine(Guid RawItemId, decimal Quantity, IReadOnlyList<LotPick>? Lots = null);

/// <summary>
/// Chu trình sản xuất theo tài liệu thiết kế (định mức → lệnh sản xuất → xuất nguyên vật liệu → báo công → nhập thành phẩm → giá thành).
/// Nguyên vật liệu xuất bằng phiếu kho thường (đối ứng TK dở dang của đối tượng tính giá thành, giá vốn do kho tính); báo công chỉ ghi giờ;
/// khi hoàn thành lệnh: ghi Nhật ký phân bổ nhân công, sản xuất chung (Nợ dở dang / Có vai trò PROD_LABOR_APPLIED, PROD_OVERHEAD_APPLIED) và lập phiếu nhập
/// thành phẩm Nháp theo giá thành thực tế của lệnh (Có dở dang). Không dùng số hiệu TK pháp lý cố định: TK do kế toán ánh xạ, chờ xác minh.
/// </summary>
public sealed class ProductionOrderService(HakDbContext db, AccountingEngine engine, StockService stock, AuditService audit, IClock clock)
{
    public const string AllocationSource = "HAK.PRODUCTION_ORDER";

    // ------------------------------------------------------------ danh mục: định mức, tổ xưởng

    public async Task<BomView> SaveBomAsync(SessionContext ctx, Guid itemId, IReadOnlyList<BomLineInput> lines, string? note)
    {
        ctx.Require(Permissions.ProductionManage);
        if (lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Định mức chưa có nguyên vật liệu nào.");
        if (lines.Select(l => l.RawItemId).Distinct().Count() != lines.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi nguyên vật liệu chỉ có một dòng trong định mức.");
        if (lines.Any(l => l.QuantityPerUnit <= 0 || !MoneyMath.HasAtMostDecimals(l.QuantityPerUnit, MoneyMath.StorageScale)))
            throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng định mức phải lớn hơn 0 (tối đa 4 chữ số thập phân).");
        if (lines.Any(l => l.ScrapRate is < 0 or > 100 || !MoneyMath.HasAtMostDecimals(l.ScrapRate, 2)))
            throw new DomainException(ErrorCodes.ValidationFailed, "Tỷ lệ hao hụt từ 0 đến 100% (tối đa 2 chữ số thập phân).");
        if (lines.Any(l => l.RawItemId == itemId)) throw new DomainException(ErrorCodes.ValidationFailed, "Thành phẩm không thể là nguyên vật liệu của chính nó.");
        return await db.InTransactionAsync(async () =>
        {
            var ids = lines.Select(l => l.RawItemId).Append(itemId).Distinct().ToList();
            var found = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && i.IsActive && ids.Contains(i.Id)).CountAsync();
            if (found != ids.Count) throw new DomainException(ErrorCodes.NotFound, "Có vật tư không tồn tại hoặc đã ngừng dùng.");
            await RequireNoCycleAsync(ctx.CompanyId, itemId, lines.Select(l => l.RawItemId).ToList());
            var bom = await db.Boms.Include(b => b.Lines).FirstOrDefaultAsync(b => b.CompanyId == ctx.CompanyId && b.ItemId == itemId);
            if (bom is null)
            {
                bom = new Bom { Id = Ids.New(), CompanyId = ctx.CompanyId, ItemId = itemId, RowVersion = 1 };
                db.Boms.Add(bom);
            }
            else { db.BomLines.RemoveRange(bom.Lines); bom.RowVersion++; }
            bom.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(); bom.UpdatedAt = clock.UtcNow; bom.UpdatedBy = ctx.UserId;
            foreach (var l in lines)
                db.BomLines.Add(new BomLine { Id = Ids.New(), BomId = bom.Id, CompanyId = ctx.CompanyId, RawItemId = l.RawItemId, QuantityPerUnit = l.QuantityPerUnit, ScrapRate = l.ScrapRate });
            await audit.AppendAsync(ctx.CompanyId, ctx, "bom.save", "bom", bom.Id.ToString(), new { itemId, lines }, bom.RowVersion);
            await db.SaveChangesAsync();
            return await BomCoreAsync(ctx.CompanyId, itemId) ?? throw new InvalidOperationException();
        });
    }

    public async Task<IReadOnlyList<BomView>> BomsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var items = await db.Boms.AsNoTracking().Where(b => b.CompanyId == ctx.CompanyId).Select(b => b.ItemId).ToListAsync();
        var list = new List<BomView>();
        foreach (var id in items) list.Add((await BomCoreAsync(ctx.CompanyId, id))!);
        return list.OrderBy(b => b.ItemCode, StringComparer.Ordinal).ToList();
    }

    public async Task<WorkCenter> SaveWorkCenterAsync(SessionContext ctx, Guid? id, string code, string name, decimal laborRate, decimal overheadRate, bool isActive = true)
    {
        ctx.Require(Permissions.ProductionManage);
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name)) throw new DomainException(ErrorCodes.ValidationFailed, "Mã và tên tổ xưởng bắt buộc.");
        if (laborRate < 0 || overheadRate < 0 || !MoneyMath.HasAtMostDecimals(laborRate, 4) || !MoneyMath.HasAtMostDecimals(overheadRate, 4))
            throw new DomainException(ErrorCodes.ValidationFailed, "Đơn giá theo giờ không âm (tối đa 4 chữ số thập phân).");
        return await db.InTransactionAsync(async () =>
        {
            code = code.Trim();
            WorkCenter w;
            if (id is null)
            {
                if (await db.WorkCenters.AnyAsync(x => x.CompanyId == ctx.CompanyId && x.Code == code)) throw new DomainException(ErrorCodes.DuplicateCode, $"Mã tổ xưởng {code} đã tồn tại.");
                w = new WorkCenter { Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1 };
                db.WorkCenters.Add(w);
            }
            else
            {
                w = await db.WorkCenters.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Tổ xưởng không tồn tại.");
                w.RowVersion++;
            }
            w.Name = name.Trim(); w.LaborRatePerHour = laborRate; w.OverheadRatePerHour = overheadRate; w.IsActive = isActive;
            await audit.AppendAsync(ctx.CompanyId, ctx, id is null ? "work_center.create" : "work_center.update", "work_center", w.Id.ToString(), new { w.Code, w.Name, laborRate, overheadRate, isActive }, w.RowVersion);
            await db.SaveChangesAsync();
            return w;
        });
    }

    public async Task<IReadOnlyList<WorkCenter>> WorkCentersAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        return await db.WorkCenters.AsNoTracking().Where(w => w.CompanyId == ctx.CompanyId).OrderBy(w => w.Code).ToListAsync();
    }

    // ------------------------------------------------------------ lệnh sản xuất

    public async Task<ProductionOrder> CreateAsync(SessionContext ctx, ProductionOrderInput input)
    {
        ctx.Require(Permissions.ProductionManage);
        if (input.PlannedQuantity <= 0 || !MoneyMath.HasAtMostDecimals(input.PlannedQuantity, MoneyMath.StorageScale))
            throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng kế hoạch phải lớn hơn 0.");
        return await db.InTransactionAsync(async () =>
        {
            if (!await db.Boms.AnyAsync(b => b.CompanyId == ctx.CompanyId && b.ItemId == input.ItemId))
                throw new DomainException(ErrorCodes.ValidationFailed, "Thành phẩm chưa có định mức nguyên vật liệu; lập định mức trước.");
            var obj = await db.CostObjects.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CostObjectId && c.CompanyId == ctx.CompanyId && c.IsActive)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Đối tượng tính giá thành không tồn tại.");
            if (obj.ItemId != input.ItemId) throw new DomainException(ErrorCodes.ValidationFailed, "Đối tượng tính giá thành thuộc thành phẩm khác.");
            var warehouse = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == input.WarehouseId && w.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Kho không tồn tại.");
            await Management.CostCenterService.RequireActiveAsync(db, ctx.CompanyId, [input.CostCenterId]);
            var o = new ProductionOrder
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, ItemId = input.ItemId, CostObjectId = input.CostObjectId, WarehouseId = input.WarehouseId, CostCenterId = input.CostCenterId ?? warehouse.CostCenterId,
                PlannedQuantity = input.PlannedQuantity, PlannedStart = input.PlannedStart, Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(),
                CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1, Number = await NextNumberAsync(ctx.CompanyId, input.PlannedStart),
            };
            db.ProductionOrders.Add(o);
            await audit.AppendAsync(ctx.CompanyId, ctx, "production_order.create", "production_order", o.Id.ToString(), new { o.Number, o.ItemId, o.PlannedQuantity }, o.RowVersion);
            await db.SaveChangesAsync();
            return o;
        });
    }

    public async Task<ProductionOrder> ReleaseAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.VoucherApprove);
        return await db.InTransactionAsync(async () =>
        {
            var o = await LoadAsync(ctx, id);
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            o.Release(ctx.UserId, clock.UtcNow, company.RequireDistinctApprover);
            // Chụp định mức lúc ban hành: sửa định mức về sau không đổi nhu cầu vật tư và chênh lệch định mức của lệnh này.
            var bom = await db.Boms.AsNoTracking().Include(b => b.Lines).FirstAsync(b => b.CompanyId == ctx.CompanyId && b.ItemId == o.ItemId);
            foreach (var l in bom.Lines)
                db.ProductionOrderBomLines.Add(new ProductionOrderBomLine { Id = Ids.New(), CompanyId = ctx.CompanyId, OrderId = o.Id, RawItemId = l.RawItemId, QuantityPerUnit = l.QuantityPerUnit, ScrapRate = l.ScrapRate });
            o.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "production_order.release", "production_order", o.Id.ToString(), new { o.Number }, o.RowVersion);
            await db.SaveChangesAsync();
            return o;
        });
    }

    public async Task<ProductionOrder> CancelAsync(SessionContext ctx, Guid id, string reason)
    {
        ctx.Require(Permissions.ProductionManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Hủy lệnh sản xuất phải có lý do.");
        return await db.InTransactionAsync(async () =>
        {
            var o = await LoadAsync(ctx, id);
            if (o.Status is not (ProductionOrderStatus.Draft or ProductionOrderStatus.Released))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {o.Number} đã phát sinh sản xuất hoặc đã hoàn thành, không hủy được.");
            if (await db.ProductionOrderIssues.AnyAsync(i => i.OrderId == id) || await db.ProductionConfirmations.AnyAsync(c => c.OrderId == id && c.VoidedAt == null))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {o.Number} đã có phiếu xuất nguyên vật liệu hoặc báo công.");
            o.Status = ProductionOrderStatus.Cancelled; o.CancelReason = reason.Trim(); o.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "production_order.cancel", "production_order", o.Id.ToString(), new { o.Number, reason }, o.RowVersion);
            await db.SaveChangesAsync();
            return o;
        });
    }

    /// <summary>Nhu cầu nguyên vật liệu của lệnh theo định mức (kể cả hao hụt cho phép), đã xuất và còn thiếu so với tồn kho (khâu lập kế hoạch và nhu cầu vật tư).</summary>
    public async Task<IReadOnlyList<RequirementRow>> RequirementsAsync(SessionContext ctx, Guid orderId)
    {
        ctx.Require(Permissions.ReportView);
        var o = await LoadAsync(ctx, orderId, tracking: false);
        var norm = await NormAsync(ctx.CompanyId, o);
        var rawIds = norm.Select(l => l.RawItemId).ToList();
        var items = await db.Items.AsNoTracking().Where(i => rawIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var issued = await IssuedQuantitiesAsync(o.Id);
        var moves = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.WarehouseId == o.WarehouseId && rawIds.Contains(m.ItemId)).Select(m => new { m.ItemId, m.Quantity }).ToListAsync();
        var onHand = moves.GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.Sum(m => m.Quantity));
        var qty = o.ActualQuantity ?? o.PlannedQuantity;
        return norm.Select(l =>
        {
            var required = StandardQty(l, qty);
            var done = issued.GetValueOrDefault(l.RawItemId);
            var remaining = Math.Max(0, required - done);
            var have = onHand.GetValueOrDefault(l.RawItemId);
            var it = items[l.RawItemId];
            return new RequirementRow(it.Id, it.Code, it.Name, it.Unit, required, done, remaining, have, Math.Max(0, remaining - have));
        }).OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
    }

    /// <summary>Lập phiếu xuất kho nguyên vật liệu Nháp cho lệnh: mặc định phần còn thiếu so với định mức, đối ứng TK dở dang của lệnh. Ghi sổ phiếu ở màn Kho.</summary>
    /// <param name="lots">
    /// Nguyên vật liệu theo dõi lô, số sê-ri: lô, số sê-ri của hàng xuất theo từng vật tư, ghi vào dòng phiếu nháp (T12: vật tư theo số sê-ri phải có số mới ghi sổ được;
    /// vật tư theo lô để trống thì lúc ghi sổ tự chọn lô hạn gần nhất). Tổng, số sê-ri do phiếu kho kiểm như phiếu lập tay.
    /// </param>
    public async Task<StockDocument> CreateIssueAsync(SessionContext ctx, Guid orderId, IReadOnlyList<BomLineInput>? lines, DateOnly date, IReadOnlyList<ItemLotsInput>? lots = null)
    {
        ctx.Require(Permissions.ProductionManage);
        ctx.Require(Permissions.StockDocument);
        return await db.InTransactionAsync(async () =>
        {
            var o = await LoadAsync(ctx, orderId);
            if (o.Status is not (ProductionOrderStatus.Released or ProductionOrderStatus.InProgress))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {o.Number} chưa ban hành hoặc đã hoàn thành; không xuất nguyên vật liệu.");
            var wip = (await db.CostObjects.AsNoTracking().FirstAsync(c => c.Id == o.CostObjectId)).WipAccountId;
            var toIssue = lines is { Count: > 0 }
                ? lines.Select(l => (l.RawItemId, Qty: l.QuantityPerUnit)).ToList()
                : (await RequirementsAsync(ctx, orderId)).Where(r => r.Remaining > 0).Select(r => (r.RawItemId, Qty: r.Remaining)).ToList();
            if (toIssue.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Đã xuất đủ nguyên vật liệu theo định mức.");
            var bomItems = (await NormAsync(ctx.CompanyId, o)).Select(l => l.RawItemId).ToList();
            if (toIssue.Any(l => !bomItems.Contains(l.RawItemId))) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ xuất nguyên vật liệu có trong định mức của thành phẩm.");
            var lotOf = LotsByItem(lots, toIssue.Select(l => l.RawItemId).ToList());
            // L2: bộ phận của lệnh là kế thừa, đã ngừng dùng vẫn lập phiếu được.
            var doc = await engine.WithInheritedCentersAsync([o.CostCenterId], () => stock.CreateDocumentAsync(ctx, new StockDocumentInput(StockDocumentType.Issue, o.WarehouseId, date, date, $"Xuất nguyên vật liệu cho lệnh sản xuất {o.Number}",
                toIssue.Select(l => new StockLineInput(l.RawItemId, l.Qty, CounterAccountId: wip, CostCenterId: o.CostCenterId, Lots: lotOf.GetValueOrDefault(l.RawItemId))).ToList())));
            db.ProductionOrderIssues.Add(new ProductionOrderIssue { Id = Ids.New(), CompanyId = ctx.CompanyId, OrderId = o.Id, StockDocumentId = doc.Id });
            if (o.Status == ProductionOrderStatus.Released) { o.Status = ProductionOrderStatus.InProgress; }
            o.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "production_order.issue", "production_order", o.Id.ToString(), new { o.Number, doc = doc.Number }, o.RowVersion);
            await db.SaveChangesAsync();
            return doc;
        });
    }

    /// <summary>Lô theo vật tư của phiếu xuất: mỗi vật tư một lần, chỉ vật tư có trên phiếu, vật tư có hai dòng thì không biết lô thuộc dòng nào nên báo.</summary>
    private static Dictionary<Guid, IReadOnlyList<LotPick>> LotsByItem(IReadOnlyList<ItemLotsInput>? lots, IReadOnlyList<Guid> lineItems)
    {
        var given = (lots ?? []).Where(l => l.Lots is { Count: > 0 }).ToList();
        if (given.GroupBy(l => l.ItemId).Any(g => g.Count() > 1)) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi nguyên vật liệu chỉ ghi lô, số sê-ri một lần.");
        foreach (var l in given)
        {
            var n = lineItems.Count(i => i == l.ItemId);
            if (n == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Có lô, số sê-ri của nguyên vật liệu không có trên phiếu xuất.");
            if (n > 1) throw new DomainException(ErrorCodes.ValidationFailed, "Nguyên vật liệu có hai dòng trên phiếu xuất; gộp thành một dòng rồi ghi lô, số sê-ri.");
        }
        return given.ToDictionary(l => l.ItemId, l => l.Lots);
    }

    public async Task<IReadOnlyList<ReturnableRow>> ReturnableAsync(SessionContext ctx, Guid orderId)
    {
        ctx.Require(Permissions.ReportView);
        var o = await LoadAsync(ctx, orderId, tracking: false);
        var rows = await ReturnableCoreAsync(orderId);
        // Nguyên vật liệu theo dõi lô, số sê-ri: kèm phần còn trả được của từng lô để màn hình gợi ý (cùng cách tính lúc lập phiếu trả).
        var result = new List<ReturnableRow>(rows.Count);
        foreach (var r in rows)
        {
            var (issued, returned) = await ReturnSourcesAsync(o.Id, r.RawItemId);
            result.Add(r with { Lots = await stock.ReturnableLotsAsync(ctx.CompanyId, r.RawItemId, issued, returned, null) });
        }
        return result;
    }

    /// <summary>Dòng sổ xuất của nguyên vật liệu cho lệnh (đã ghi sổ, không phải dòng đảo) và lô đã ghi trên các phiếu trả nháp hoặc đã ghi của lệnh.</summary>
    private async Task<(List<Guid> Issued, List<string?> Returned)> ReturnSourcesAsync(Guid orderId, Guid rawItemId)
    {
        var issued = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id join m in db.StockMovements on d.Id equals m.DocumentId
                            where i.OrderId == orderId && i.Kind == ProductionDocumentKind.MaterialIssue && d.Status == StockDocumentStatus.Posted && m.ItemId == rawItemId && m.Quantity < 0 && m.ReversesMovementId == null
                            select m.Id).ToListAsync();
        var returned = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id join dl in db.StockDocumentLines on d.Id equals dl.DocumentId
                              where i.OrderId == orderId && i.Kind == ProductionDocumentKind.MaterialReturn && (d.Status == StockDocumentStatus.Draft || d.Status == StockDocumentStatus.Posted) && dl.ItemId == rawItemId
                              select dl.LotsJson).ToListAsync();
        return (issued, returned);
    }

    /// <summary>
    /// Lập phiếu nhập lại nguyên vật liệu thừa (Nháp): giá trị theo giá bình quân đã xuất cho lệnh, trả hết thì lấy trọn phần còn lại; đối ứng TK dở dang nên giảm đúng chi phí của lệnh.
    /// Kho bình quân cuối tháng chưa tính giá thì chưa có giá để trả, không tự lấy giá 0.
    /// </summary>
    public async Task<StockDocument> CreateReturnAsync(SessionContext ctx, Guid orderId, IReadOnlyList<MaterialReturnLine> lines, DateOnly date)
    {
        ctx.Require(Permissions.ProductionManage);
        ctx.Require(Permissions.StockDocument);
        if (lines.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chưa nhập nguyên vật liệu trả lại.");
        if (lines.Select(l => l.RawItemId).Distinct().Count() != lines.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi nguyên vật liệu chỉ có một dòng trong phiếu trả.");
        if (lines.Any(l => l.Quantity <= 0 || !MoneyMath.HasAtMostDecimals(l.Quantity, MoneyMath.StorageScale))) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng trả lại phải lớn hơn 0 (tối đa 4 chữ số thập phân).");
        return await db.InTransactionAsync(async () =>
        {
            var o = await LoadAsync(ctx, orderId);
            if (o.Status != ProductionOrderStatus.InProgress) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {o.Number} không ở trạng thái đang sản xuất; không trả nguyên vật liệu.");
            var left = (await ReturnableCoreAsync(orderId)).ToDictionary(r => r.RawItemId);
            var firstIssue = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id
                                    where i.OrderId == orderId && i.Kind == ProductionDocumentKind.MaterialIssue && d.Status == StockDocumentStatus.Posted select (DateOnly?)d.PostingDate).MinAsync();
            if (firstIssue is { } f && date < f) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày trả không được trước ngày xuất nguyên vật liệu {f.Vn()}.");
            var dp = await DecimalsAsync(ctx.CompanyId);
            var input = new List<StockLineInput>();
            var wip = (await db.CostObjects.AsNoTracking().FirstAsync(c => c.Id == o.CostObjectId)).WipAccountId;
            foreach (var l in lines)
            {
                if (!left.TryGetValue(l.RawItemId, out var r) || l.Quantity > r.Quantity)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Số trả lại {l.Quantity.Vn()} vượt số còn trả được {(r?.Quantity ?? 0).Vn()}{(r is null ? "" : $" {r.Unit} {r.Code}")} của lệnh {o.Number}.");
                if (r.Value is not { } value)
                    throw new DomainException(ErrorCodes.CostingPending, $"{r.Code}: phiếu xuất cho lệnh chưa có giá xuất. Tính giá xuất kho tháng đó ở màn Kho rồi mới lập phiếu trả.");
                // T11: lô, số sê-ri của hàng trả lấy trong các lô đã xuất cho lệnh, trừ phần các phiếu trả trước đã ghi.
                var (issued, returned) = await ReturnSourcesAsync(o.Id, l.RawItemId);
                var lots = await stock.SourceLotsAsync(ctx.CompanyId, l.RawItemId, issued, returned, l.Quantity, l.Lots, null, $"Lệnh {o.Number}, trả {r.Code}");
                input.Add(new StockLineInput(l.RawItemId, l.Quantity, l.Quantity == r.Quantity ? value : Math.Round(value * l.Quantity / r.Quantity, dp, MidpointRounding.AwayFromZero), wip, CostCenterId: o.CostCenterId, Lots: lots));
            }
            var doc = await engine.WithInheritedCentersAsync([o.CostCenterId], () => stock.CreateDocumentAsync(ctx, new StockDocumentInput(StockDocumentType.Receipt, o.WarehouseId, date, date, $"Nhập lại nguyên vật liệu thừa của lệnh sản xuất {o.Number}", input)));
            return await LinkAsync(ctx, o, doc, ProductionDocumentKind.MaterialReturn, "production_order.return");
        });
    }

    /// <summary>
    /// Nhập thành phẩm một đợt khi lệnh còn đang chạy (phiếu Nháp), theo giá thành kế hoạch của đối tượng tính giá thành như phiếu nhập thành phẩm thường.
    /// Chênh lệch với giá thành thực tế được phân bổ lại khi hoàn thành lệnh.
    /// </summary>
    /// <param name="lots">Thành phẩm theo dõi lô, số sê-ri: lô của đợt nhập (T11), tổng bằng số lượng.</param>
    public async Task<StockDocument> CreateOutputAsync(SessionContext ctx, Guid orderId, decimal quantity, DateOnly date, IReadOnlyList<LotPick>? lots = null)
    {
        ctx.Require(Permissions.ProductionManage);
        ctx.Require(Permissions.StockDocument);
        if (quantity <= 0 || !MoneyMath.HasAtMostDecimals(quantity, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng thành phẩm nhập đợt này phải lớn hơn 0.");
        return await db.InTransactionAsync(async () =>
        {
            var o = await LoadAsync(ctx, orderId);
            if (o.Status != ProductionOrderStatus.InProgress) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {o.Number} không ở trạng thái đang sản xuất; không nhập thành phẩm từng đợt.");
            await RequireOutputLotsAsync(o, lots);
            var obj = await db.CostObjects.AsNoTracking().FirstAsync(c => c.Id == o.CostObjectId);
            var value = Math.Round(quantity * obj.PlannedUnitCost, await DecimalsAsync(ctx.CompanyId), MidpointRounding.AwayFromZero);
            if (value <= 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Đối tượng {obj.Code} chưa có giá thành kế hoạch nên chưa có giá để nhập thành phẩm từng đợt. Hoàn thành lệnh một lần, hoặc dùng đối tượng có giá thành kế hoạch.");
            var doc = await engine.WithInheritedCentersAsync([o.CostCenterId], () => stock.CreateDocumentAsync(ctx, new StockDocumentInput(StockDocumentType.Receipt, o.WarehouseId, date, date, $"Nhập thành phẩm từng đợt lệnh sản xuất {o.Number}",
                [new StockLineInput(o.ItemId, quantity, value, obj.WipAccountId, CostCenterId: o.CostCenterId, Lots: lots)])));
            return await LinkAsync(ctx, o, doc, ProductionDocumentKind.Output, "production_order.output");
        });
    }

    /// <summary>
    /// T11: thành phẩm theo dõi lô, số sê-ri phải có lô khi nhập (đợt nhập hoặc phần nhập lúc hoàn thành). Báo ngay ở bước của lệnh, trước khi ghi gì,
    /// thay vì để phiếu nhập báo "dòng 1 thiếu lô". Thành phẩm không theo dõi thì không được ghi lô.
    /// </summary>
    private async Task RequireOutputLotsAsync(ProductionOrder o, IReadOnlyList<LotPick>? lots)
    {
        var item = await db.Items.AsNoTracking().FirstAsync(i => i.Id == o.ItemId);
        var tracked = item.TracksLot || item.TracksSerial;
        if (tracked && lots is not { Count: > 0 })
            throw new DomainException(ErrorCodes.ValidationFailed, $"Thành phẩm {item.Code} của lệnh {o.Number} theo dõi {(item.TracksSerial ? "số sê-ri" : "lô")}: ghi {(item.TracksSerial ? "số sê-ri" : "mã lô, ngày sản xuất, hạn dùng")} của thành phẩm nhập kho (ô lô ở bước nhập thành phẩm, hoàn thành lệnh).");
        if (!tracked && lots is { Count: > 0 })
            throw new DomainException(ErrorCodes.ValidationFailed, $"Thành phẩm {item.Code} không theo dõi lô, số sê-ri; bỏ phần lô.");
    }

    private async Task<StockDocument> LinkAsync(SessionContext ctx, ProductionOrder o, StockDocument doc, ProductionDocumentKind kind, string action)
    {
        db.ProductionOrderIssues.Add(new ProductionOrderIssue { Id = Ids.New(), CompanyId = ctx.CompanyId, OrderId = o.Id, StockDocumentId = doc.Id, Kind = kind });
        o.RowVersion++;
        await audit.AppendAsync(ctx.CompanyId, ctx, action, "production_order", o.Id.ToString(), new { o.Number, doc = doc.Number }, o.RowVersion);
        await db.SaveChangesAsync();
        return doc;
    }

    public async Task<ProductionConfirmation> ConfirmWorkAsync(SessionContext ctx, Guid orderId, Guid workCenterId, DateOnly date, decimal laborHours, decimal machineHours, string? note)
    {
        ctx.Require(Permissions.ProductionManage);
        if (laborHours < 0 || machineHours < 0 || laborHours + machineHours == 0 || !MoneyMath.HasAtMostDecimals(laborHours, 2) || !MoneyMath.HasAtMostDecimals(machineHours, 2))
            throw new DomainException(ErrorCodes.ValidationFailed, "Giờ nhân công, giờ máy không âm, tối đa 2 chữ số thập phân và phải có ít nhất một loại giờ.");
        return await db.InTransactionAsync(async () =>
        {
            var o = await LoadAsync(ctx, orderId);
            if (o.Status is not (ProductionOrderStatus.Released or ProductionOrderStatus.InProgress))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {o.Number} chưa ban hành hoặc đã hoàn thành; không báo công.");
            var w = await db.WorkCenters.AsNoTracking().FirstOrDefaultAsync(x => x.Id == workCenterId && x.CompanyId == ctx.CompanyId && x.IsActive)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Tổ xưởng không tồn tại hoặc đã ngừng dùng.");
            var dp = await DecimalsAsync(ctx.CompanyId);
            var c = new ProductionConfirmation
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, OrderId = o.Id, WorkCenterId = w.Id, WorkDate = date, LaborHours = laborHours, MachineHours = machineHours,
                LaborRate = w.LaborRatePerHour, OverheadRate = w.OverheadRatePerHour,
                LaborCost = Math.Round(laborHours * w.LaborRatePerHour, dp, MidpointRounding.AwayFromZero),
                OverheadCost = Math.Round(machineHours * w.OverheadRatePerHour, dp, MidpointRounding.AwayFromZero),
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            db.ProductionConfirmations.Add(c);
            if (o.Status == ProductionOrderStatus.Released) o.Status = ProductionOrderStatus.InProgress;
            o.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "production_order.confirm", "production_order", o.Id.ToString(), new { o.Number, w.Code, laborHours, machineHours, c.LaborCost, c.OverheadCost }, o.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    public async Task VoidConfirmationAsync(SessionContext ctx, Guid confirmationId, string reason)
    {
        ctx.Require(Permissions.ProductionManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Hủy báo công phải có lý do.");
        await db.InTransactionAsync(async () =>
        {
            var c = await db.ProductionConfirmations.FirstOrDefaultAsync(x => x.Id == confirmationId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Báo công không tồn tại.");
            var o = await LoadAsync(ctx, c.OrderId);
            if (o.Status is not (ProductionOrderStatus.Released or ProductionOrderStatus.InProgress)) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {o.Number} đã hoàn thành; không hủy báo công.");
            if (c.VoidedAt != null) throw new DomainException(ErrorCodes.InvalidStateTransition, "Báo công đã hủy.");
            c.VoidedAt = clock.UtcNow; c.VoidReason = reason.Trim(); o.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "production_order.void_confirmation", "production_order", o.Id.ToString(), new { o.Number, confirmation = c.Id, reason }, o.RowVersion);
            await db.SaveChangesAsync();
            return 0;
        });
    }

    /// <summary>Giá thành của lệnh: lệnh đã hoàn thành lấy số đã chốt, lệnh đang chạy tính tạm theo số liệu hiện có và số lượng kế hoạch.</summary>
    public async Task<CostSheet> CostSheetAsync(SessionContext ctx, Guid orderId)
    {
        ctx.Require(Permissions.ReportView);
        var o = await LoadAsync(ctx, orderId, tracking: false);
        return await CostSheetCoreAsync(ctx.CompanyId, o, o.ActualQuantity ?? o.PlannedQuantity, o.ActualQuantity != null, requireCosted: false);
    }

    /// <summary>
    /// Hoàn thành lệnh với số lượng thực nhập: mọi phiếu xuất nguyên vật liệu đã ghi sổ (hoặc hủy) và đã có giá xuất; ghi Nhật ký phân bổ nhân công và sản xuất chung;
    /// lập phiếu nhập thành phẩm Nháp theo tổng giá thành của lệnh; chốt giá thành đơn vị = tổng giá thành ÷ số lượng thực nhập.
    /// </summary>
    /// <param name="lots">Thành phẩm theo dõi lô, số sê-ri: lô của phần nhập lúc hoàn thành (số thực nhập trừ các đợt đã nhập), T11.</param>
    public async Task<ProductionOrder> CompleteAsync(SessionContext ctx, Guid orderId, decimal actualQuantity, DateOnly date, IReadOnlyList<LotPick>? lots = null)
    {
        ctx.Require(Permissions.ProductionManage);
        ctx.Require(Permissions.VoucherPost);
        ctx.Require(Permissions.StockDocument);
        if (actualQuantity <= 0 || !MoneyMath.HasAtMostDecimals(actualQuantity, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng thành phẩm thực nhập phải lớn hơn 0.");
        return await db.InTransactionAsync(async () =>
        {
            var o = await LoadAsync(ctx, orderId);
            if (o.Status != ProductionOrderStatus.InProgress) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {o.Number} chưa có sản xuất phát sinh hoặc đã hoàn thành.");
            var drafts = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id
                                where i.OrderId == o.Id && d.Status == StockDocumentStatus.Draft select d.Number).ToListAsync();
            if (drafts.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Còn phiếu kho của lệnh chưa ghi sổ: {string.Join(", ", drafts)}. Ghi sổ hoặc hủy trước khi hoàn thành lệnh.");
            var batches = await OutputsAsync(o.Id);
            var received = batches.Sum(b => b.Quantity);
            if (actualQuantity < received) throw new DomainException(ErrorCodes.ValidationFailed, $"Tổng thành phẩm {actualQuantity.Vn()} nhỏ hơn số đã nhập từng đợt {received.Vn()}. Nhập tổng số của cả lệnh, gồm các đợt đã nhập.");
            if (batches.Count > 0 && date < batches.Max(b => b.Date)) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày hoàn thành không được trước đợt nhập thành phẩm gần nhất {batches.Max(b => b.Date).Vn()}.");
            if (actualQuantity > received) await RequireOutputLotsAsync(o, lots);
            else if (lots is { Count: > 0 }) throw new DomainException(ErrorCodes.ValidationFailed, "Đã nhập đủ thành phẩm qua các đợt; lúc hoàn thành không có phần nhập thêm nên bỏ phần lô.");
            var sheet = await CostSheetCoreAsync(ctx.CompanyId, o, actualQuantity, true, requireCosted: true);
            // Phiếu nhập thành phẩm phải ghi được vào kho của lệnh: kho đã tính giá bình quân tháng thì chỉ nhận phiếu của tháng sau.
            if (await db.CostingRuns.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && r.WarehouseId == o.WarehouseId && r.Status == CostingRunStatus.Active && r.PeriodEnd >= date).MaxAsync(r => (DateOnly?)r.PeriodEnd) is { } costedTo)
                throw new DomainException(ErrorCodes.PeriodCosted, $"Kho của lệnh đã tính giá bình quân đến {costedTo.Vn()} nên không nhập thành phẩm ngày {date.Vn()} được. Chọn ngày hoàn thành từ {costedTo.AddDays(1).Vn()}; để nhập thành phẩm cùng tháng thì tách kho thành phẩm khỏi kho nguyên liệu.");
            if (sheet.TotalCost <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Lệnh chưa có chi phí nào (chưa xuất nguyên vật liệu hoặc báo công).");
            var obj = await db.CostObjects.AsNoTracking().FirstAsync(c => c.Id == o.CostObjectId);

            if (sheet.LaborCost + sheet.OverheadCost > 0)
            {
                async Task<Guid> Role(string code) => (await db.AccountRoleMappings.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.RoleCode == code))?.AccountId
                    ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {code} (phân bổ chi phí chế biến cho lệnh sản xuất).");
                var gl = new List<VoucherLineInput>();
                if (sheet.LaborCost > 0) gl.Add(new VoucherLineInput(await Role("PROD_LABOR_APPLIED"), Side.Credit, sheet.LaborCost, Description: $"Phân bổ nhân công {o.Number}"));
                if (sheet.OverheadCost > 0) gl.Add(new VoucherLineInput(await Role("PROD_OVERHEAD_APPLIED"), Side.Credit, sheet.OverheadCost, Description: $"Phân bổ máy, sản xuất chung {o.Number}"));
                gl.Insert(0, new VoucherLineInput(obj.WipAccountId, Side.Debit, sheet.LaborCost + sheet.OverheadCost, Description: $"Chi phí chế biến {o.Number}"));
                var v = await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.InventoryCosting, date, date,
                    $"Phân bổ chi phí chế biến lệnh sản xuất {o.Number}", gl, SourceSystem: AllocationSource, SourceId: o.Id.ToString()));
                o.AllocationVoucherId = v.Id;
            }
            // Giá thành chia đều theo số lượng cho các đợt đã nhập và phần nhập lần này; phần chia khớp đúng tổng.
            var last = actualQuantity - received;
            var shares = ProductionCostService.Spread(sheet.TotalCost, batches.Select(b => b.Quantity).Append(last).ToList(), await DecimalsAsync(ctx.CompanyId));
            await RevalueOutputsAsync(ctx, o, obj, batches, shares, date);
            StockDocument? receipt = null;
            if (last > 0)
                receipt = await engine.WithInheritedCentersAsync([o.CostCenterId], () => stock.CreateDocumentAsync(ctx, new StockDocumentInput(StockDocumentType.Receipt, o.WarehouseId, date, date, $"Nhập thành phẩm lệnh sản xuất {o.Number}",
                    [new StockLineInput(o.ItemId, last, shares[^1], obj.WipAccountId, CostCenterId: o.CostCenterId, Lots: lots)])));
            o.ReceiptDocumentId = receipt?.Id ?? batches[^1].DocumentId;
            o.ActualQuantity = actualQuantity; o.CompletedDate = date;
            o.MaterialCost = sheet.MaterialCost; o.LaborCost = sheet.LaborCost; o.OverheadCost = sheet.OverheadCost; o.TotalCost = sheet.TotalCost;
            o.UnitCost = Math.Round(sheet.TotalCost / actualQuantity, 4, MidpointRounding.AwayFromZero);
            o.Status = ProductionOrderStatus.Completed; o.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "production_order.complete", "production_order", o.Id.ToString(),
                new { o.Number, actualQuantity, sheet.MaterialCost, sheet.LaborCost, sheet.OverheadCost, sheet.TotalCost, o.UnitCost, receipt = receipt?.Number, batches = batches.Count }, o.RowVersion);
            await db.SaveChangesAsync();
            return o;
        });
    }

    private sealed record OutputBatch(Guid DocumentId, int LineNo, DateOnly Date, decimal Quantity, decimal Value);

    /// <summary>Các đợt thành phẩm đã ghi sổ của lệnh, giá trị gồm cả điều chỉnh giá thành cuối kỳ đã ghi.</summary>
    private async Task<IReadOnlyList<OutputBatch>> OutputsAsync(Guid orderId)
    {
        var moves = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id join m in db.StockMovements on d.Id equals m.DocumentId
                           where i.OrderId == orderId && i.Kind == ProductionDocumentKind.Output && d.Status == StockDocumentStatus.Posted && m.ReversesMovementId == null
                           orderby m.Sequence select new { m.Id, m.DocumentId, m.LineNo, m.MovementDate, m.Quantity }).AsNoTracking().ToListAsync();
        var ids = moves.Select(m => m.Id).ToList();
        var docs = moves.Select(m => m.DocumentId).ToList();
        var values = await db.StockValuations.AsNoTracking().Where(v => ids.Contains(v.MovementId) && v.VoidedAt == null).ToDictionaryAsync(v => v.MovementId, v => v.Value);
        // Phần chênh lệch kỳ trước đã ghi nằm ở sổ kho (còn tồn) và giá vốn (đã xuất); số của cả hai phần lấy ở lần tính giá thành.
        var booked = await BookedDifferencesAsync(orderId, moves.Select(m => m.MovementDate).ToList());
        return moves.Select(m => new OutputBatch(m.DocumentId, m.LineNo, m.MovementDate, m.Quantity, values.GetValueOrDefault(m.Id) + booked.GetValueOrDefault(m.Id))).ToList();
    }

    /// <summary>Chênh lệch giá thành cuối kỳ đã ghi cho từng phiếu nhập thành phẩm, chia lại đúng cách lần tính giá thành đã chia.</summary>
    private async Task<Dictionary<Guid, decimal>> BookedDifferencesAsync(Guid orderId, IReadOnlyList<DateOnly> dates)
    {
        var result = new Dictionary<Guid, decimal>();
        if (dates.Count == 0) return result;
        var (first, last) = (dates.Min(), dates.Max());
        var o = await db.ProductionOrders.AsNoTracking().FirstAsync(x => x.Id == orderId);
        var obj = await db.CostObjects.AsNoTracking().FirstAsync(c => c.Id == o.CostObjectId);
        var runs = await db.ProductionCostRuns.AsNoTracking().Where(r => r.CostObjectId == obj.Id && r.Status == ProductionRunStatus.Active && r.PeriodStart <= last && r.PeriodEnd >= first).ToListAsync();
        foreach (var run in runs)
        {
            var receipts = await ProductionCostService.ReceiptsAsync(db, o.CompanyId, obj, run.PeriodStart, run.PeriodEnd);
            if (receipts.Sum(r => r.Quantity) != run.OutputQuantity)
                throw new DomainException(ErrorCodes.PeriodCosted, $"Phiếu nhập thành phẩm kỳ {run.PeriodStart:MM/yyyy} đã đổi sau lần tính giá thành {obj.Code}; hủy lần tính đó và tính lại trước khi hoàn thành lệnh.");
            if (run.ResultJson is { } json)
            {
                var stored = JsonSerializer.Deserialize<ProductionCostBasis>(json)!.Receipts.ToDictionary(r => (r.DocumentId, r.LineNo), r => r.Adjustment);
                foreach (var r in receipts) result[r.Id] = stored.GetValueOrDefault((r.DocumentId, r.LineNo));
                continue;
            }
            var shares = ProductionCostService.Spread(run.Difference, receipts.Select(r => r.Quantity).ToList(), await DecimalsAsync(o.CompanyId));
            for (var i = 0; i < receipts.Count; i++) result[receipts[i].Id] = shares[i];
        }
        return result;
    }

    /// <summary>
    /// Đưa các đợt đã nhập theo giá kế hoạch về giá thành thực tế: phần còn tồn vào tồn kho, phần đã xuất vào giá vốn (chính sách chênh lệch giá chị xác nhận 15/10/2026), đối ứng dở dang.
    /// Bán thành phẩm đã xuất vào dở dang của công đoạn sau còn chưa tính giá thành thì phần đó vào dở dang công đoạn sau (tính giá thành phân bước).
    /// </summary>
    private async Task RevalueOutputsAsync(SessionContext ctx, ProductionOrder o, CostObject obj, IReadOnlyList<OutputBatch> batches, decimal[] targets, DateOnly date)
    {
        decimal inStock = 0;
        var issued = new Dictionary<Guid, decimal>();
        var cogs = (await db.AccountRoleMappings.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "COGS"))?.AccountId;
        var dp = await DecimalsAsync(ctx.CompanyId);
        for (var i = 0; i < batches.Count; i++)
        {
            var difference = targets[i] - batches[i].Value;
            if (difference == 0) continue;
            Func<StockMovement, Guid?>? accountOf = null;
            Dictionary<Guid, decimal>? totals = null;
            if (cogs is { } c) (accountOf, totals) = await ProductionCostService.StepIssuedAsync(db, stock, ctx.CompanyId, obj.Id, batches[i].DocumentId, batches[i].LineNo, difference, date, c, dp);
            var split = await stock.AdjustReceiptValueAsync(ctx, batches[i].DocumentId, batches[i].LineNo, difference, date, o.Id, $"Giá thành thực tế lệnh {o.Number}", accountOf, totals);
            inStock += split.InStockPart;
            if (split.IssuedPart != 0)
            {
                if (cogs is null) throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa ánh xạ vai trò tài khoản COGS.");
                foreach (var (account, amount) in totals!) issued[account] = issued.GetValueOrDefault(account) + amount;
            }
            await db.SaveChangesAsync();
        }
        if (inStock == 0 && issued.Values.All(v => v == 0)) return;
        var item = await db.Items.AsNoTracking().FirstAsync(i => i.Id == o.ItemId);
        var label = $"Giá thành lệnh {o.Number}";
        var gl = new List<VoucherLineInput>();
        if (inStock != 0) gl.Add(new VoucherLineInput(item.InventoryAccountId!.Value, inStock > 0 ? Side.Debit : Side.Credit, Math.Abs(inStock), Description: $"{label}: thành phẩm còn tồn"));
        if (cogs is { } cogsAccount) gl.AddRange(await ProductionCostService.IssuedLinesAsync(db, ctx.CompanyId, issued, cogsAccount, label));
        var total = inStock + issued.Values.Sum();
        if (total != 0) gl.Add(new VoucherLineInput(obj.WipAccountId, total > 0 ? Side.Credit : Side.Debit, Math.Abs(total), Description: $"{label}: chênh lệch so với giá kế hoạch"));
        await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.InventoryCosting, date, date, $"Điều chỉnh giá thành các đợt đã nhập của lệnh {o.Number}", gl,
            SourceSystem: AllocationSource, SourceId: $"{o.Id}:outputs"));
    }

    /// <summary>Đóng lệnh sau khi phiếu nhập thành phẩm đã ghi sổ: khóa mọi thay đổi.</summary>
    public async Task<ProductionOrder> CloseAsync(SessionContext ctx, Guid orderId)
    {
        ctx.Require(Permissions.ProductionManage);
        return await db.InTransactionAsync(async () =>
        {
            var o = await LoadAsync(ctx, orderId);
            if (o.Status != ProductionOrderStatus.Completed) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {o.Number} chưa hoàn thành hoặc đã đóng.");
            var receipt = await db.StockDocuments.AsNoTracking().FirstAsync(d => d.Id == o.ReceiptDocumentId);
            if (receipt.Status != StockDocumentStatus.Posted) throw new DomainException(ErrorCodes.ValidationFailed, $"Phiếu nhập thành phẩm {receipt.Number} chưa ghi sổ.");
            o.Status = ProductionOrderStatus.Closed; o.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "production_order.close", "production_order", o.Id.ToString(), new { o.Number }, o.RowVersion);
            await db.SaveChangesAsync();
            return o;
        });
    }

    /// <summary>
    /// Lập phiếu nhập kho phế liệu, sản phẩm phụ thu hồi (Nháp) của lệnh đang sản xuất: giá trị thu hồi ước tính do người dùng nhập, đối ứng TK dở dang của đối tượng tính giá thành
    /// (Nợ tồn kho phế liệu / Có dở dang khi ghi sổ ở màn Kho). Giá trị đã ghi sổ trừ khỏi giá thành của lệnh, không tính vào sản lượng thành phẩm.
    /// </summary>
    public async Task<StockDocument> CreateScrapRecoveryAsync(SessionContext ctx, Guid orderId, IReadOnlyList<ScrapLineInput> lines, DateOnly date, Guid? warehouseId = null)
    {
        ctx.Require(Permissions.ProductionManage);
        ctx.Require(Permissions.StockDocument);
        if (lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Chưa nhập phế liệu thu hồi.");
        if (lines.Select(l => l.ItemId).Distinct().Count() != lines.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi loại phế liệu chỉ có một dòng trong phiếu.");
        if (lines.Any(l => l.Quantity <= 0 || !MoneyMath.HasAtMostDecimals(l.Quantity, MoneyMath.StorageScale)))
            throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng phế liệu thu hồi phải lớn hơn 0 (tối đa 4 chữ số thập phân).");
        return await db.InTransactionAsync(async () =>
        {
            var o = await LoadAsync(ctx, orderId);
            if (o.Status != ProductionOrderStatus.InProgress) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Lệnh {o.Number} không ở trạng thái đang sản xuất; không nhập phế liệu thu hồi.");
            var dp = await DecimalsAsync(ctx.CompanyId);
            if (lines.Any(l => l.Value <= 0 || !MoneyMath.HasAtMostDecimals(l.Value, dp)))
                throw new DomainException(ErrorCodes.AmountNotPositive, $"Giá trị thu hồi ước tính phải lớn hơn 0 (tối đa {dp} chữ số lẻ).");
            if (lines.Any(l => l.ItemId == o.ItemId)) throw new DomainException(ErrorCodes.ValidationFailed, "Thành phẩm của lệnh nhập bằng phiếu nhập thành phẩm, không nhập như phế liệu thu hồi.");
            var itemIds = lines.Select(l => l.ItemId).ToList();
            var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && i.IsActive && itemIds.Contains(i.Id)).ToListAsync();
            if (items.Count != itemIds.Count) throw new DomainException(ErrorCodes.NotFound, "Có phế liệu không tồn tại hoặc đã ngừng dùng.");
            if (items.FirstOrDefault(i => i.InventoryAccountId is null) is { } bare) throw new DomainException(ErrorCodes.ValidationFailed, $"{bare.Code} chưa có tài khoản tồn kho.");
            // T11: phế liệu theo dõi lô, số sê-ri phải ghi lô của hàng thu hồi ngay ở bước này.
            if (items.FirstOrDefault(i => (i.TracksLot || i.TracksSerial) && lines.First(l => l.ItemId == i.Id).Lots is not { Count: > 0 }) is { } untracked)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Phế liệu {untracked.Code} theo dõi {(untracked.TracksSerial ? "số sê-ri" : "lô")}: ghi {(untracked.TracksSerial ? "số sê-ri" : "lô")} của hàng thu hồi.");
            var wh = warehouseId ?? o.WarehouseId;
            if (!await db.Warehouses.AnyAsync(w => w.Id == wh && w.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Kho không tồn tại.");
            // Phế liệu thu hồi giảm chi phí đã tập hợp: tổng (gồm phiếu nháp) không vượt chi phí hiện có của lệnh.
            var sheet = await CostSheetCoreAsync(ctx.CompanyId, o, o.PlannedQuantity, false, requireCosted: false);
            var pending = await ScrapAsync(o.Id, includeDrafts: true);
            var gross = sheet.MaterialCost + sheet.LaborCost + sheet.OverheadCost;
            if (pending + lines.Sum(l => l.Value) > gross)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Giá trị phế liệu thu hồi {(pending + lines.Sum(l => l.Value)).Vn()} (gồm phiếu đã lập) vượt chi phí đã tập hợp của lệnh {o.Number} ({gross.Vn()}).");
            var wip = (await db.CostObjects.AsNoTracking().FirstAsync(c => c.Id == o.CostObjectId)).WipAccountId;
            var doc = await engine.WithInheritedCentersAsync([o.CostCenterId], () => stock.CreateDocumentAsync(ctx, new StockDocumentInput(StockDocumentType.Receipt, wh, date, date, $"Nhập phế liệu thu hồi của lệnh sản xuất {o.Number}",
                lines.Select(l => new StockLineInput(l.ItemId, l.Quantity, l.Value, wip, CostCenterId: o.CostCenterId, Lots: l.Lots)).ToList())));
            return await LinkAsync(ctx, o, doc, ProductionDocumentKind.ScrapRecovery, "production_order.scrap");
        });
    }

    /// <summary>
    /// Nổ định mức nhiều cấp cho một sản lượng kế hoạch: bán thành phẩm có định mức riêng thì nổ tiếp đến vật tư gốc; hao hụt cho phép tính ở từng cấp.
    /// Nhu cầu vật tư gốc so với tồn khả dụng hiện tại (cả công ty hoặc một kho). Chỉ đọc.
    /// </summary>
    public async Task<BomExplosion> ExplodeBomAsync(SessionContext ctx, Guid itemId, decimal quantity, Guid? warehouseId = null)
    {
        ctx.Require(Permissions.ReportView);
        if (quantity <= 0 || !MoneyMath.HasAtMostDecimals(quantity, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, "Sản lượng kế hoạch phải lớn hơn 0 (tối đa 4 chữ số thập phân).");
        var graph = await BomGraphAsync(ctx.CompanyId);
        if (!graph.ContainsKey(itemId)) throw new DomainException(ErrorCodes.NotFound, "Thành phẩm chưa có định mức nguyên vật liệu.");
        var all = graph.Keys.Concat(graph.Values.SelectMany(v => v.Select(l => l.RawItemId))).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => all.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var levels = new List<(int Level, Guid Parent, Guid Item, decimal Required, bool Semi)>();
        var leaves = new Dictionary<Guid, decimal>();
        void Walk(Guid parent, decimal qty, int level, HashSet<Guid> path)
        {
            foreach (var l in graph[parent].OrderBy(l => items[l.RawItemId].Code, StringComparer.Ordinal))
            {
                var need = l.QuantityPerUnit * (1 + l.ScrapRate / 100m) * qty;
                var semi = graph.ContainsKey(l.RawItemId);
                levels.Add((level, parent, l.RawItemId, need, semi));
                if (!semi) { leaves[l.RawItemId] = leaves.GetValueOrDefault(l.RawItemId) + need; continue; }
                if (!path.Add(l.RawItemId)) throw new DomainException(ErrorCodes.ValidationFailed, "Định mức đang có vòng lặp; sửa định mức trước khi nổ.");
                Walk(l.RawItemId, need, level + 1, path);
                path.Remove(l.RawItemId);
            }
        }
        Walk(itemId, quantity, 1, [itemId]);
        var leafIds = leaves.Keys.ToList();
        var onHand = (await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && leafIds.Contains(m.ItemId) && (warehouseId == null || m.WarehouseId == warehouseId))
            .Select(m => new { m.ItemId, m.Quantity }).ToListAsync()).GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.Sum(m => m.Quantity));
        var reserved = (await db.StockReservations.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && leafIds.Contains(r.ItemId) && r.Status == ReservationStatus.Active && (warehouseId == null || r.WarehouseId == warehouseId))
            .ToListAsync()).GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.Sum(r => r.Remaining));
        decimal Q(decimal v) => MoneyMath.Round(v, MoneyMath.StorageScale);
        var materials = leaves.Select(x =>
        {
            var it = items[x.Key];
            var (have, held) = (onHand.GetValueOrDefault(x.Key), reserved.GetValueOrDefault(x.Key));
            var free = have - held;
            return new ExplodedMaterial(it.Id, it.Code, it.Name, it.Unit, Q(x.Value), have, held, free, Math.Max(0, Q(x.Value) - free));
        }).OrderBy(m => m.Code, StringComparer.Ordinal).ToList();
        var product = items[itemId];
        return new BomExplosion(itemId, product.Code, product.Name, product.Unit, quantity, warehouseId,
            levels.Select(x => new ExplodedRow(x.Level, items[x.Parent].Code, x.Item, items[x.Item].Code, items[x.Item].Name, items[x.Item].Unit, Q(x.Required), x.Semi)).ToList(), materials);
    }

    public async Task<IReadOnlyList<ProductionOrderRow>> ListAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var orders = await db.ProductionOrders.AsNoTracking().Where(o => o.CompanyId == ctx.CompanyId).OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Number).ThenBy(o => o.Id).Take(ListLimits.Rows).ToListAsync();
        var ids = orders.Select(o => o.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        return orders.Select(o => new ProductionOrderRow(o.Id, o.Number, o.ItemId, items[o.ItemId].Code, items[o.ItemId].Name, items[o.ItemId].Unit, o.PlannedQuantity, o.ActualQuantity,
            o.PlannedStart, o.CompletedDate, o.Status, o.TotalCost, o.UnitCost, o.ReceiptDocumentId, o.Note, o.WarehouseId)).ToList();
    }

    public async Task<IReadOnlyList<ConfirmationRow>> ConfirmationsAsync(SessionContext ctx, Guid orderId)
    {
        ctx.Require(Permissions.ReportView);
        await LoadAsync(ctx, orderId, tracking: false);
        return await (from c in db.ProductionConfirmations.AsNoTracking() join w in db.WorkCenters on c.WorkCenterId equals w.Id
                      where c.OrderId == orderId orderby c.WorkDate, c.CreatedAt
                      select new ConfirmationRow(c.Id, c.WorkDate, w.Code, w.Name, c.LaborHours, c.MachineHours, c.LaborCost, c.OverheadCost, c.Note, c.VoidedAt != null, c.VoidReason)).ToListAsync();
    }

    public async Task<IReadOnlyList<OrderIssueRow>> IssuesAsync(SessionContext ctx, Guid orderId)
    {
        ctx.Require(Permissions.ReportView);
        await LoadAsync(ctx, orderId, tracking: false);
        return await (from i in db.ProductionOrderIssues.AsNoTracking() join d in db.StockDocuments on i.StockDocumentId equals d.Id
                      where i.OrderId == orderId orderby d.DocumentDate, d.Number 
                      select new OrderIssueRow(d.Id, d.Number, d.Status, d.DocumentDate, i.Kind,
                          i.Kind == ProductionDocumentKind.Output ? d.Lines.Select(l => (decimal?)l.Quantity).FirstOrDefault() : null,
                          i.Kind == ProductionDocumentKind.Output ? d.Lines.Select(l => l.Amount).FirstOrDefault() : null)).ToListAsync();
    }

    // ------------------------------------------------------------ internals

    private sealed record NormLine(Guid RawItemId, decimal QuantityPerUnit, decimal ScrapRate);

    private static decimal StandardQty(NormLine l, decimal outputQty) => Math.Round(l.QuantityPerUnit * (1 + l.ScrapRate / 100m) * outputQty, MoneyMath.StorageScale, MidpointRounding.AwayFromZero);

    /// <summary>Định mức của lệnh: bản chụp lúc ban hành; lệnh còn lập (hoặc ban hành trước khi có bản chụp) dùng định mức hiện hành.</summary>
    private async Task<IReadOnlyList<NormLine>> NormAsync(Guid companyId, ProductionOrder o)
    {
        var frozen = await db.ProductionOrderBomLines.AsNoTracking().Where(l => l.OrderId == o.Id).Select(l => new NormLine(l.RawItemId, l.QuantityPerUnit, l.ScrapRate)).ToListAsync();
        if (frozen.Count > 0) return frozen;
        return await db.BomLines.AsNoTracking().Where(l => l.CompanyId == companyId && db.Boms.Any(b => b.Id == l.BomId && b.ItemId == o.ItemId))
            .Select(l => new NormLine(l.RawItemId, l.QuantityPerUnit, l.ScrapRate)).ToListAsync();
    }

    /// <summary>Phiếu kho mang vật tư của lệnh: xuất và trả lại. Thành phẩm, phế liệu thu hồi tính riêng.</summary>
    private static readonly ProductionDocumentKind[] MaterialKinds = [ProductionDocumentKind.MaterialIssue, ProductionDocumentKind.MaterialReturn];

    private async Task<Dictionary<Guid, decimal>> IssuedQuantitiesAsync(Guid orderId)
    {
        var rows = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id
                          join l in db.StockDocumentLines on d.Id equals l.DocumentId
                          where i.OrderId == orderId && MaterialKinds.Contains(i.Kind) && d.Status == StockDocumentStatus.Posted select new { l.ItemId, l.Quantity, i.Kind }).ToListAsync();
        return rows.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.Sum(r => r.Kind == ProductionDocumentKind.MaterialReturn ? -r.Quantity : r.Quantity));
    }

    private async Task<IReadOnlyList<ReturnableRow>> ReturnableCoreAsync(Guid orderId)
    {
        var posted = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id join m in db.StockMovements on d.Id equals m.DocumentId
                            where i.OrderId == orderId && MaterialKinds.Contains(i.Kind) && d.Status == StockDocumentStatus.Posted select new { m.Id, m.ItemId, m.Quantity, m.CounterAccountId }).AsNoTracking().ToListAsync();
        var ids = posted.Select(m => m.Id).ToList();
        var later = await IssueAdjustmentsAsync(db, posted.Select(m => (m.Id, m.CounterAccountId)).ToList(), null);
        // Giá trị đã xuất cho lệnh gồm cả chi phí mua phân bổ về sau vào dở dang của lệnh: trả lại kho thì giảm đúng phần đó.
        var values = (await db.StockValuations.AsNoTracking().Where(v => v.VoidedAt == null && ids.Contains(v.MovementId)).ToListAsync()).GroupBy(v => v.MovementId)
            .ToDictionary(g => g.Key, g => g.Sum(v => v.Value) - later.GetValueOrDefault(g.Key));
        var drafts = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id join l in db.StockDocumentLines on d.Id equals l.DocumentId
                            where i.OrderId == orderId && i.Kind == ProductionDocumentKind.MaterialReturn && d.Status == StockDocumentStatus.Draft select new { l.ItemId, l.Quantity, l.Amount }).AsNoTracking().ToListAsync();
        var itemIds = posted.Select(m => m.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        return posted.GroupBy(m => m.ItemId).Select(g =>
        {
            var held = drafts.Where(d => d.ItemId == g.Key).ToList();
            var known = g.All(m => values.ContainsKey(m.Id));
            return new ReturnableRow(g.Key, items[g.Key].Code, items[g.Key].Name, items[g.Key].Unit, -g.Sum(m => m.Quantity) - held.Sum(d => d.Quantity),
                known ? -g.Sum(m => values[m.Id]) - held.Sum(d => d.Amount ?? 0) : null);
        }).Where(r => r.Quantity > 0).OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
    }

    private async Task<CostSheet> CostSheetCoreAsync(Guid companyId, ProductionOrder o, decimal quantity, bool isActual, bool requireCosted)
    {
        if (o.Status is ProductionOrderStatus.Completed or ProductionOrderStatus.Closed)
        {
            var frozen = await MaterialsAsync(companyId, o, quantity, requireCosted: false);
            var hours = await HoursAsync(o.Id);
            // Số đã chốt lúc hoàn thành: tổng giá thành đã trừ phế liệu thu hồi, nên phần thu hồi là phần chênh của ba khoản chi phí với tổng.
            return new CostSheet(o.Id, o.Number, o.Status, quantity, true, o.MaterialCost, o.LaborCost, o.OverheadCost, o.TotalCost, o.UnitCost, frozen.Rows, hours.Labor, hours.Machine,
                o.MaterialCost + o.LaborCost + o.OverheadCost - o.TotalCost);
        }
        var m = await MaterialsAsync(companyId, o, quantity, requireCosted);
        var conf = await db.ProductionConfirmations.AsNoTracking().Where(c => c.OrderId == o.Id && c.VoidedAt == null).ToListAsync();
        var labor = conf.Sum(c => c.LaborCost); var overhead = conf.Sum(c => c.OverheadCost);
        var scrap = await ScrapAsync(o.Id, includeDrafts: false);
        var total = m.Total + labor + overhead - scrap;
        return new CostSheet(o.Id, o.Number, o.Status, quantity, isActual, m.Total, labor, overhead, total, quantity > 0 ? Math.Round(total / quantity, 4, MidpointRounding.AwayFromZero) : 0,
            m.Rows, conf.Sum(c => c.LaborHours), conf.Sum(c => c.MachineHours), scrap);
    }

    /// <summary>Giá trị phế liệu thu hồi của lệnh theo phiếu nhập: phiếu đã ghi sổ (và phiếu nháp khi <paramref name="includeDrafts"/>); phiếu đã đảo, hủy không tính.</summary>
    private async Task<decimal> ScrapAsync(Guid orderId, bool includeDrafts)
    {
        var amounts = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id join l in db.StockDocumentLines on d.Id equals l.DocumentId
                             where i.OrderId == orderId && i.Kind == ProductionDocumentKind.ScrapRecovery && (d.Status == StockDocumentStatus.Posted || includeDrafts && d.Status == StockDocumentStatus.Draft)
                             select l.Amount).ToListAsync();
        return amounts.Sum(a => a ?? 0);
    }

    /// <summary>Định mức của cả công ty: thành phẩm hoặc bán thành phẩm → các dòng vật tư.</summary>
    private async Task<Dictionary<Guid, List<NormLine>>> BomGraphAsync(Guid companyId)
        => (await (from l in db.BomLines.AsNoTracking() join b in db.Boms on l.BomId equals b.Id where b.CompanyId == companyId select new { b.ItemId, Line = new NormLine(l.RawItemId, l.QuantityPerUnit, l.ScrapRate) }).ToListAsync())
            .GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => g.Select(x => x.Line).ToList());

    /// <summary>Chặn vòng lặp định mức: lưu định mức này mà từ một vật tư của nó đi ngược về chính thành phẩm (A dùng B, B dùng lại A) thì từ chối, nêu đường vòng.</summary>
    private async Task RequireNoCycleAsync(Guid companyId, Guid itemId, IReadOnlyList<Guid> raws)
    {
        var graph = (await BomGraphAsync(companyId)).ToDictionary(x => x.Key, x => x.Value.Select(l => l.RawItemId).ToList());
        graph[itemId] = raws.ToList();
        List<Guid>? Path(Guid from, HashSet<Guid> seen)
        {
            if (from == itemId) return [from];
            if (!seen.Add(from) || !graph.TryGetValue(from, out var next)) return null;
            foreach (var n in next) if (Path(n, seen) is { } p) return [from, .. p];
            return null;
        }
        foreach (var raw in raws)
        {
            if (Path(raw, []) is not { } loop) continue;
            var ids = loop.Prepend(itemId).Distinct().ToList();
            var codes = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Code);
            throw new DomainException(ErrorCodes.ValidationFailed, $"Định mức tạo vòng lặp: {string.Join(" → ", loop.Prepend(itemId).Select(i => codes[i]))}. Một vật tư không được dùng lại thành phẩm (hoặc bán thành phẩm) chứa nó.");
        }
    }

    private async Task<(decimal Total, IReadOnlyList<MaterialUsageRow> Rows)> MaterialsAsync(Guid companyId, ProductionOrder o, decimal quantity, bool requireCosted)
    {
        var docs = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id
                          where i.OrderId == o.Id && MaterialKinds.Contains(i.Kind) && d.Status == StockDocumentStatus.Posted select d.Id).ToListAsync();
        var moves = await db.StockMovements.AsNoTracking().Where(mv => docs.Contains(mv.DocumentId)).ToListAsync();
        var moveIds = moves.Select(mv => mv.Id).ToList();
        var vals = (await db.StockValuations.AsNoTracking().Where(v => v.VoidedAt == null && moveIds.Contains(v.MovementId)).ToListAsync())
            .GroupBy(v => v.MovementId).ToDictionary(g => g.Key, g => g.Sum(v => v.Value));
        var later = await IssueAdjustmentsAsync(db, moves.Select(mv => (mv.Id, mv.CounterAccountId)).ToList(), null);
        var uncosted = moves.Count(mv => !vals.ContainsKey(mv.Id));
        if (requireCosted && uncosted > 0)
            throw new DomainException(ErrorCodes.CostingPending, $"{uncosted} dòng xuất nguyên vật liệu chưa được tính giá xuất (chạy tính giá cuối tháng ở màn Kho) nên chưa tính được giá thành.");
        var norm = await NormAsync(companyId, o);
        var rawIds = moves.Select(mv => mv.ItemId).Concat(norm.Select(l => l.RawItemId)).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => rawIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var rows = rawIds.Select(id =>
        {
            var line = norm.FirstOrDefault(l => l.RawItemId == id);
            var mine = moves.Where(mv => mv.ItemId == id).ToList();
            var issuedQty = -mine.Sum(mv => mv.Quantity);   // phiếu trả mang dấu dương nên tự trừ
            var cost = -mine.Sum(mv => vals.GetValueOrDefault(mv.Id)) + mine.Sum(mv => later.GetValueOrDefault(mv.Id));
            var standard = line is null ? 0 : StandardQty(line, quantity);
            return new MaterialUsageRow(id, items[id].Code, items[id].Name, items[id].Unit, standard, issuedQty, issuedQty - standard, cost);
        }).OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
        return (rows.Sum(r => r.Cost), rows);
    }

    private async Task<(decimal Labor, decimal Machine)> HoursAsync(Guid orderId)
    {
        var c = await db.ProductionConfirmations.AsNoTracking().Where(x => x.OrderId == orderId && x.VoidedAt == null).ToListAsync();
        return (c.Sum(x => x.LaborHours), c.Sum(x => x.MachineHours));
    }

    private async Task<BomView?> BomCoreAsync(Guid companyId, Guid itemId)
    {
        var bom = await db.Boms.AsNoTracking().Include(b => b.Lines).FirstOrDefaultAsync(b => b.CompanyId == companyId && b.ItemId == itemId);
        if (bom is null) return null;
        var ids = bom.Lines.Select(l => l.RawItemId).Append(itemId).ToList();
        var items = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        return new BomView(bom.Id, itemId, items[itemId].Code, items[itemId].Name, bom.Note,
            bom.Lines.Select(l => new BomLineView(l.RawItemId, items[l.RawItemId].Code, items[l.RawItemId].Name, items[l.RawItemId].Unit, l.QuantityPerUnit, l.ScrapRate))
                .OrderBy(l => l.RawCode, StringComparer.Ordinal).ToList());
    }

    private async Task<ProductionOrder> LoadAsync(SessionContext ctx, Guid id, bool tracking = true)
    {
        var q = tracking ? db.ProductionOrders : db.ProductionOrders.AsNoTracking();
        return await q.FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Lệnh sản xuất không tồn tại.");
    }

    private async Task<int> DecimalsAsync(Guid companyId)
    {
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId);
        return await db.Currencies.Where(c => c.Code == company.FunctionalCurrency).Select(c => c.DecimalPlaces).FirstAsync();
    }

    /// <summary>
    /// Đối chiếu dở dang cuối kỳ nhập tay với các lệnh của đối tượng tính giá thành còn đang làm đến <paramref name="end"/> (đã ban hành, chưa hoàn thành hoặc hoàn thành sau ngày đó):
    /// vật tư đã xuất trừ trả lại theo giá xuất đến ngày đó, cộng nhân công và sản xuất chung theo báo công. Chỉ trả lời cảnh báo, không đổi số người dùng nhập; đối tượng
    /// không dùng lệnh sản xuất thì không có gì để so.
    /// </summary>
    internal static async Task<string?> OpenWipWarningAsync(HakDbContext db, Guid companyId, Guid costObjectId, DateOnly end, decimal closingWip)
    {
        var orders = await db.ProductionOrders.AsNoTracking().Where(o => o.CompanyId == companyId && o.CostObjectId == costObjectId).ToListAsync();
        if (orders.Count == 0) return null;
        var open = orders.Where(o => o.Status is not (ProductionOrderStatus.Draft or ProductionOrderStatus.Cancelled) && (o.CompletedDate is null || o.CompletedDate > end)).ToList();
        if (open.Count == 0)
            return closingWip == 0 ? null : $"Dở dang cuối kỳ nhập {closingWip.Vn()} nhưng đối tượng không có lệnh sản xuất nào đang làm dở đến {end.Vn()}.";
        var ids = open.Select(o => o.Id).ToList();
        var moves = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id join m in db.StockMovements on d.Id equals m.DocumentId
                           where ids.Contains(i.OrderId) && MaterialKinds.Contains(i.Kind) && d.Status == StockDocumentStatus.Posted && m.MovementDate <= end
                           select new { m.Id, m.CounterAccountId }).ToListAsync();
        var moveIds = moves.Select(m => m.Id).ToList();
        var values = await db.StockValuations.AsNoTracking().Where(v => v.VoidedAt == null && moveIds.Contains(v.MovementId)).Select(v => new { v.MovementId, v.Value }).ToListAsync();
        var unpriced = moveIds.Except(values.Select(v => v.MovementId)).Count();
        var later = await IssueAdjustmentsAsync(db, moves.Select(m => (m.Id, m.CounterAccountId)).ToList(), end);
        var material = -values.Sum(v => v.Value) + later.Values.Sum();
        var conversion = await db.ProductionConfirmations.AsNoTracking().Where(c => ids.Contains(c.OrderId) && c.VoidedAt == null && c.WorkDate <= end)
            .Select(c => new { c.LaborCost, c.OverheadCost }).ToListAsync();
        var applied = conversion.Sum(c => c.LaborCost + c.OverheadCost);
        var scrap = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id join l in db.StockDocumentLines on d.Id equals l.DocumentId
                           where ids.Contains(i.OrderId) && i.Kind == ProductionDocumentKind.ScrapRecovery && d.Status == StockDocumentStatus.Posted && d.PostingDate <= end select l.Amount).ToListAsync();
        var recovered = scrap.Sum(a => a ?? 0);
        var total = material + applied - recovered;
        if (total == closingWip && unpriced == 0) return null;
        var names = string.Join(", ", open.OrderBy(o => o.Number, StringComparer.Ordinal).Take(5).Select(o => o.Number)) + (open.Count > 5 ? ", …" : "");
        return $"Dở dang cuối kỳ nhập {closingWip.Vn()} khác chi phí của {open.Count} lệnh đang làm dở đến {end.Vn()} ({names}): vật tư {material.Vn()}, nhân công và sản xuất chung theo báo công {applied.Vn()}{(recovered != 0 ? $", trừ phế liệu thu hồi {recovered.Vn()}" : "")}, cộng {total.Vn()}"
               + (unpriced > 0 ? $"; {unpriced} dòng xuất vật tư của các lệnh này chưa có giá xuất." : ".")
               + " Kiểm tra lại số dở dang hoặc tình trạng các lệnh trước khi tính giá thành.";
    }

    /// <summary>
    /// Phần chênh lệch về sau (chi phí mua phân bổ, chênh giá hóa đơn) của từng dòng xuất mà chứng từ nguồn đã ghi vào chính tài khoản nhận hàng của dòng đó
    /// (dở dang của lệnh, chi phí sửa chữa), mang dấu của chi phí tăng thêm. Phần đã vào giá vốn không thuộc chi phí của nơi nhận hàng nên không cộng.
    /// </summary>
    internal static async Task<Dictionary<Guid, decimal>> IssueAdjustmentsAsync(HakDbContext db, IReadOnlyList<(Guid Id, Guid? CounterAccountId)> moves, DateOnly? until)
    {
        if (moves.Count == 0) return [];
        var ids = moves.Select(m => m.Id).ToList();
        var account = moves.Where(m => m.CounterAccountId is not null).ToDictionary(m => m.Id, m => m.CounterAccountId!.Value);
        var rows = await db.IssueCostAdjustments.AsNoTracking().Where(a => ids.Contains(a.IssueMovementId) && a.AccountId != null && (until == null || a.AdjustmentDate <= until))
            .Select(a => new { a.IssueMovementId, a.AccountId, a.Amount }).ToListAsync();
        return rows.Where(a => account.TryGetValue(a.IssueMovementId, out var to) && to == a.AccountId).GroupBy(a => a.IssueMovementId).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
    }

    private Task<string> NextNumberAsync(Guid companyId, DateOnly date) => Numbering.NextAsync(db, companyId, date, "PROD-LSX");
}
