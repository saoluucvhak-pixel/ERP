using System.Text.Json;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

public sealed record CountMember(string Name, string? Title, string? Role);
/// <param name="Lots">Vật tư theo dõi lô, số sê-ri: số đếm từng lô (lô mới phát hiện thừa ghi kèm ngày sản xuất, hạn dùng), cộng bằng số đếm.</param>
public sealed record InventoryCountLineInput(Guid ItemId, decimal CountedQuantity, decimal DamagedQuantity = 0, string? Cause = null, decimal? SurplusValue = null, Guid? CounterAccountId = null, IReadOnlyList<LotPick>? Lots = null);
public sealed record InventoryCountInput(Guid WarehouseId, DateOnly CountDate, IReadOnlyList<InventoryCountLineInput> Lines, IReadOnlyList<CountMember>? Members = null, string? Note = null);
/// <summary>Giá trị hàng thừa hoặc tài khoản xử lý của riêng một mặt hàng, dùng khi lập phiếu điều chỉnh.</summary>
public sealed record CountResolution(Guid ItemId, decimal? SurplusValue = null, Guid? CounterAccountId = null);
/// <param name="Date">Ngày ghi phiếu điều chỉnh; trống là ngày kiểm kê.</param>
public sealed record InventoryCountAdjustInput(DateOnly? Date = null, Guid? SurplusAccountId = null, Guid? ShortageAccountId = null, IReadOnlyList<CountResolution>? Lines = null);

public sealed record InventoryCountRow(Guid Id, string Number, Guid WarehouseId, string WarehouseCode, string WarehouseName, DateOnly CountDate, InventoryCountStatus Status, int Lines, int Surplus, int Shortage,
    IReadOnlyList<InventoryCountDocument> Documents, string? Note, string? CancelReason, string? CreatedByName, string? ConfirmedByName, long RowVersion);
public sealed record InventoryCountDocument(Guid Id, string Number, string Type, string Status);
/// <param name="BookQuantity">Biên bản nháp: số sổ hiện thời, chưa chốt. Từ lúc xác nhận: số đã chốt.</param>
/// <param name="BookValue">Trống khi còn hàng chưa tính giá hoặc người xem không có quyền xem giá trị.</param>
public sealed record InventoryCountLineView(int LineNo, Guid ItemId, string ItemCode, string ItemName, string Unit, decimal BookQuantity, decimal? BookValue, decimal CountedQuantity, decimal Difference, decimal DamagedQuantity,
    decimal? DifferenceValue, decimal? SurplusValue, Guid? CounterAccountId, string? Cause, IReadOnlyList<LotPick>? Lots = null);
/// <param name="Uncounted">Mặt hàng còn tồn trên sổ nhưng không có trong biên bản (chỉ tính khi còn nháp).</param>
/// <param name="PendingDocuments">Phiếu kho nháp của kho này đến ngày kiểm kê: chưa ghi sổ thì số sổ chưa đủ.</param>
public sealed record InventoryCountView(InventoryCountRow Row, IReadOnlyList<CountMember> Members, IReadOnlyList<InventoryCountLineView> Lines, IReadOnlyList<string> Uncounted, IReadOnlyList<string> PendingDocuments);

/// <summary>
/// Biên bản kiểm kê vật tư, hàng hóa: nhập số đếm (Nháp), người khác xác nhận thì chốt số sổ tại ngày kiểm kê, rồi lập phiếu nhập hàng thừa và phiếu xuất hàng thiếu
/// ở trạng thái nháp để ghi sổ theo luồng thông thường. Đối ứng theo vai trò INVENTORY_SURPLUS, INVENTORY_SHORTAGE hoặc tài khoản kế toán chọn.
/// </summary>
public sealed class InventoryCountService(HakDbContext db, StockService stock, AuditService audit, IClock clock)
{
    public const string SurplusRole = "INVENTORY_SURPLUS";
    public const string ShortageRole = "INVENTORY_SHORTAGE";

    public async Task<InventoryCount> CreateAsync(SessionContext ctx, InventoryCountInput input)
    {
        ctx.Require(Permissions.StockDocument);
        return await db.InTransactionAsync(async () =>
        {
            await ValidateAsync(ctx, input);
            var c = new InventoryCount { Id = Ids.New(), CompanyId = ctx.CompanyId, Number = await Numbering.NextAsync(db, ctx.CompanyId, input.CountDate, "KKVT"), CreatedBy = ctx.UserId, CreatedAt = clock.UtcNow, RowVersion = 1 };
            Apply(c, input);
            db.InventoryCounts.Add(c);
            await audit.AppendAsync(ctx.CompanyId, ctx, "inventory_count.create", "inventory_count", c.Id.ToString(), Snapshot(c), c.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    /// <summary>Sửa số đếm khi còn nháp; người sửa thành người lập nên không tự xác nhận được.</summary>
    public async Task<InventoryCount> UpdateAsync(SessionContext ctx, Guid id, long rowVersion, InventoryCountInput input)
    {
        ctx.Require(Permissions.StockDocument);
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, id, rowVersion);
            if (c.Status != InventoryCountStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Biên bản {c.Number} đã xác nhận nên không sửa được; hủy và lập biên bản mới.");
            if (c.CountDate.Year != input.CountDate.Year) throw new DomainException(ErrorCodes.ValidationFailed, "Không chuyển biên bản sang năm khác (số biên bản theo năm).");
            await ValidateAsync(ctx, input);
            var before = Snapshot(c);
            db.InventoryCountLines.RemoveRange(c.Lines);
            Apply(c, input);
            db.InventoryCountLines.AddRange(c.Lines);
            c.CreatedBy = ctx.UserId; c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "inventory_count.update", "inventory_count", c.Id.ToString(), new { before, after = Snapshot(c) }, c.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    /// <summary>Xác nhận: chốt số sổ và giá trị sổ tại ngày kiểm kê. Từ đây số đếm, số sổ, ban kiểm kê không sửa được nữa.</summary>
    public async Task<InventoryCount> ConfirmAsync(SessionContext ctx, Guid id, long rowVersion)
    {
        ctx.Require(Permissions.VoucherApprove);
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, id, rowVersion);
            if (c.Status != InventoryCountStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Biên bản {c.Number} không ở trạng thái nháp.");
            if (await db.Companies.AnyAsync(x => x.Id == ctx.CompanyId && x.RequireDistinctApprover) && c.CreatedBy == ctx.UserId)
                throw new DomainException(ErrorCodes.SodViolation, "Người xác nhận biên bản kiểm kê phải khác người lập.");
            if (Members(c).Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Biên bản chưa có thành viên ban kiểm kê.");
            var book = await BookAsync(ctx, c.WarehouseId, c.CountDate);
            foreach (var l in c.Lines) (l.BookQuantity, l.BookValue) = book.GetValueOrDefault(l.ItemId, (0m, 0m));
            c.Status = InventoryCountStatus.Confirmed; c.ConfirmedBy = ctx.UserId; c.ConfirmedAt = clock.UtcNow; c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "inventory_count.confirm", "inventory_count", c.Id.ToString(),
                new { c.Number, lines = c.Lines.Where(l => l.Difference != 0).Select(l => new { l.ItemId, l.BookQuantity, l.CountedQuantity }) }, c.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    /// <summary>Lập phiếu nhập hàng thừa và phiếu xuất hàng thiếu (Nháp) trong một giao dịch: đủ cả hai hoặc không phiếu nào.</summary>
    public async Task<IReadOnlyList<StockDocument>> AdjustAsync(SessionContext ctx, Guid id, long rowVersion, InventoryCountAdjustInput input)
    {
        ctx.Require(Permissions.StockDocument);
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, id, rowVersion);
            if (c.Status is not (InventoryCountStatus.Confirmed or InventoryCountStatus.Adjusted)) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Biên bản {c.Number} chưa được xác nhận.");
            if ((await LiveDocumentsAsync(c.Id)).FirstOrDefault() is { } live) throw new DomainException(ErrorCodes.DuplicateSource, $"Biên bản {c.Number} đã có phiếu điều chỉnh {live.Number}; hủy hoặc đảo phiếu đó trước khi lập lại.");
            var date = input.Date ?? c.CountDate;
            if (date < c.CountDate) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày phiếu điều chỉnh không được trước ngày kiểm kê {c.CountDate.Vn()}.");
            var lotDiffs = new Dictionary<Guid, (List<LotPick> Short, List<LotPick> Surplus)>();
            // Vật tư theo dõi lô, số sê-ri luôn điều chỉnh theo từng lô (đếm 0 thì mọi lô trên sổ là thiếu), để phiếu xuất hàng thiếu ghi đúng lô, số sê-ri.
            var lineItems = c.Lines.Select(l => l.ItemId).Distinct().ToList();
            var tracked = (await db.Items.AsNoTracking().Where(i => lineItems.Contains(i.Id) && (i.TracksLot || i.TracksSerial)).Select(i => i.Id).ToListAsync()).ToHashSet();
            foreach (var l in c.Lines.Where(l => !string.IsNullOrWhiteSpace(l.LotsJson) || tracked.Contains(l.ItemId)))
                lotDiffs[l.Id] = await LotDifferencesAsync(ctx.CompanyId, c, l);
            var diff = c.Lines.Where(l => l.Difference != 0 || (lotDiffs.TryGetValue(l.Id, out var ld) && (ld.Short.Count > 0 || ld.Surplus.Count > 0))).OrderBy(l => l.LineNo).ToList();
            if (diff.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Số đếm khớp sổ kho: không có chênh lệch để lập phiếu.");
            await RequireCurrentAsync(db, c, diff.Select(l => l.ItemId).ToHashSet(), drafts: true);
            var codes = await db.Items.Where(i => i.CompanyId == ctx.CompanyId).Select(i => new { i.Id, i.Code }).ToDictionaryAsync(i => i.Id, i => i.Code);
            var special = (input.Lines ?? []).GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Last());
            var dp = await new Settlement.SettlementService(db, audit, clock).FunctionalDecimalsAsync(ctx.CompanyId);
            async Task<Guid> AccountAsync(InventoryCountLine l, Guid? chosen, string role, string what)
                => special.GetValueOrDefault(l.ItemId)?.CounterAccountId ?? l.CounterAccountId ?? chosen
                   ?? await db.AccountRoleMappings.Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == role).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
                   ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {role} ({what}). Khai vai trò hoặc chọn tài khoản xử lý chênh lệch.");
            List<StockLineInput> surplus = [], shortage = [];
            Dictionary<Guid, (decimal Quantity, decimal? Value)>? book = null;
            foreach (var l in diff)
            {
                var text = string.IsNullOrWhiteSpace(l.Cause) ? null : l.Cause;
                if (lotDiffs.TryGetValue(l.Id, out var lots))
                {
                    // Đếm theo lô: lô thiếu xuất ra, lô thừa nhập vào, kể cả khi tổng của mặt hàng khớp (nhầm lô). Giá hàng thừa theo đơn giá sổ của mặt hàng.
                    if (lots.Short.Count > 0)
                        shortage.Add(new StockLineInput(l.ItemId, lots.Short.Sum(x => x.Quantity), CounterAccountId: await AccountAsync(l, input.ShortageAccountId, ShortageRole, "hàng thiếu chờ xử lý"), Description: text, Lots: lots.Short));
                    if (lots.Surplus.Count > 0)
                    {
                        var qty = lots.Surplus.Sum(x => x.Quantity);
                        var given = special.GetValueOrDefault(l.ItemId)?.SurplusValue ?? l.SurplusValue;
                        var unitValue = given ?? (l.BookQuantity > 0 && l.BookValue is { } bv0 ? MoneyMath.Round(bv0 / l.BookQuantity!.Value * qty, dp)
                            : throw new DomainException(ErrorCodes.ValidationFailed, $"{codes[l.ItemId]}: sổ kho không có đơn giá (chưa có tồn hoặc còn phiếu chưa tính giá). Nhập giá trị hàng thừa."));
                        surplus.Add(new StockLineInput(l.ItemId, qty, unitValue, await AccountAsync(l, input.SurplusAccountId, SurplusRole, "hàng thừa chờ xử lý"), text, Lots: lots.Surplus));
                    }
                    continue;
                }
                if (l.Difference < 0) { shortage.Add(new StockLineInput(l.ItemId, -l.Difference!.Value, CounterAccountId: await AccountAsync(l, input.ShortageAccountId, ShortageRole, "hàng thiếu chờ xử lý"), Description: text)); continue; }
                var value = special.GetValueOrDefault(l.ItemId)?.SurplusValue ?? l.SurplusValue;
                if (value is null && l.BookQuantity > 0 && l.BookValue is { } bv)
                {
                    // Số lượng đã xét ở RequireCurrentAsync; giá trị sổ có thể đổi riêng (đảo rồi nhập lại, phân bổ chi phí mua, tính giá) nên đơn giá lúc xác nhận không còn đúng.
                    book ??= await BookAsync(ctx, c.WarehouseId, c.CountDate);
                    var now = book.GetValueOrDefault(l.ItemId, (0m, 0m)).Value;
                    if (now != bv) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"{codes[l.ItemId]}: giá trị sổ kho đến ngày {c.CountDate.Vn()} đã đổi từ {bv.Vn()} thành {(now is { } n ? n.Vn() : "chưa tính được")} sau khi xác nhận biên bản {c.Number} (số lượng giữ nguyên), nên đơn giá tính hàng thừa không còn đúng. Nhập giá trị hàng thừa cho mặt hàng này, hoặc hủy biên bản rồi lập lại.");
                }
                value ??= l.BookQuantity > 0 && l.BookValue is { } v ? MoneyMath.Round(v / l.BookQuantity!.Value * l.Difference!.Value, dp)
                        : throw new DomainException(ErrorCodes.ValidationFailed, $"{codes[l.ItemId]}: sổ kho không có đơn giá (chưa có tồn hoặc còn phiếu chưa tính giá). Nhập giá trị hàng thừa.");
                surplus.Add(new StockLineInput(l.ItemId, l.Difference!.Value, value, await AccountAsync(l, input.SurplusAccountId, SurplusRole, "hàng thừa chờ xử lý"), text));
            }
            var docs = new List<StockDocument>();
            foreach (var (type, lines, label) in new[] { (StockDocumentType.Receipt, surplus, "hàng thừa"), (StockDocumentType.Issue, shortage, "hàng thiếu") })
            {
                if (lines.Count == 0) continue;
                var d = await stock.CreateDocumentAsync(ctx, new StockDocumentInput(type, c.WarehouseId, date, date, $"Xử lý {label} theo biên bản kiểm kê {c.Number} ngày {c.CountDate.Vn()}", lines));
                d.InventoryCountId = c.Id;
                docs.Add(d);
            }
            c.Status = InventoryCountStatus.Adjusted; c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "inventory_count.adjust", "inventory_count", c.Id.ToString(), new { c.Number, documents = docs.Select(d => d.Number) }, c.RowVersion);
            await db.SaveChangesAsync();
            return (IReadOnlyList<StockDocument>)docs;
        });
    }

    /// <summary>
    /// Chênh lệch chỉ đúng khi số sổ tại ngày kiểm kê vẫn như lúc xác nhận (không kể phiếu điều chỉnh của chính biên bản) và chưa có biên bản khác điều chỉnh cùng mặt hàng;
    /// nếu không thì một khoản thừa, thiếu bị điều chỉnh hai lần. Xét lúc lập phiếu điều chỉnh và lúc ghi sổ phiếu.
    /// </summary>
    internal static async Task RequireCurrentAsync(HakDbContext db, InventoryCount c, IReadOnlyCollection<Guid> items, bool drafts)
    {
        var codes = await db.Items.Where(i => items.Contains(i.Id)).Select(i => new { i.Id, i.Code }).ToDictionaryAsync(i => i.Id, i => i.Code);
        // Phiếu của biên bản khác chưa ghi sổ, hoặc ghi vào ngày sau ngày kiểm kê này, chưa nằm trong số sổ bên dưới.
        var other = (await (from d in db.StockDocuments.AsNoTracking() join l in db.StockDocumentLines.AsNoTracking() on d.Id equals l.DocumentId join o in db.InventoryCounts.AsNoTracking() on d.InventoryCountId equals (Guid?)o.Id
                            where d.CompanyId == c.CompanyId && d.WarehouseId == c.WarehouseId && o.Id != c.Id && items.Contains(l.ItemId)
                                  && ((drafts && d.Status == StockDocumentStatus.Draft) || (d.Status == StockDocumentStatus.Posted && d.PostingDate > c.CountDate))
                            orderby d.Number select new { d.Number, Count = o.Number, l.ItemId }).ToListAsync()).FirstOrDefault();
        if (other is not null) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"{codes[other.ItemId]} đã được điều chỉnh ở phiếu {other.Number} theo biên bản {other.Count}; điều chỉnh thêm theo biên bản {c.Number} sẽ tính hai lần. Hủy hoặc đảo phiếu đó trước, hoặc hủy biên bản {c.Number}.");
        var moves = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == c.CompanyId && m.WarehouseId == c.WarehouseId && items.Contains(m.ItemId) && m.MovementDate <= c.CountDate).Select(m => new { m.Id, m.ItemId, m.DocumentId, m.ReversesMovementId, m.Quantity }).ToListAsync();
        var docs = (await db.StockDocuments.AsNoTracking().Where(d => d.InventoryCountId == c.Id).Select(d => d.Id).ToListAsync()).ToHashSet();
        var own = moves.Where(m => docs.Contains(m.DocumentId)).Select(m => m.Id).ToHashSet();
        // Số sổ từng vật tư cộng một lần (ERP 16–21 mục 21: quét lại cả danh sách cho từng dòng, 10.000 dòng mất khoảng 5 giây), bỏ phiếu của chính biên bản và dòng đảo của chúng như trước.
        var book = moves.Where(m => !own.Contains(m.Id) && !(m.ReversesMovementId is { } r && own.Contains(r))).GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.Sum(m => m.Quantity));
        foreach (var l in c.Lines.Where(l => items.Contains(l.ItemId)).OrderBy(l => l.LineNo))
        {
            var now = book.GetValueOrDefault(l.ItemId);
            if (now != (l.BookQuantity ?? 0)) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"{codes[l.ItemId]}: số sổ kho đến ngày {c.CountDate.Vn()} đã đổi từ {(l.BookQuantity ?? 0).Vn()} thành {now.Vn()} sau khi xác nhận biên bản {c.Number}, nên chênh lệch trên biên bản không còn đúng. Hủy biên bản rồi lập lại theo số sổ mới.");
        }
    }

    /// <summary>Chênh lệch từng lô giữa số đếm và sổ lô tại ngày kiểm kê. Lô thừa chưa từng có trên sổ giữ ngày sản xuất, hạn dùng người đếm ghi.</summary>
    private async Task<(List<LotPick> Short, List<LotPick> Surplus)> LotDifferencesAsync(Guid companyId, InventoryCount c, InventoryCountLine l)
    {
        var counted = StockService.LotsOf(l.LotsJson);
        var book = await (from e in db.StockLotEntries.AsNoTracking() join lot in db.StockLots on e.LotId equals lot.Id
                          where e.CompanyId == companyId && e.ItemId == l.ItemId && e.WarehouseId == c.WarehouseId && e.EntryDate <= c.CountDate
                          group e by lot.Code into g select new { Code = g.Key, Qty = g.Sum(x => x.Quantity) }).ToListAsync();
        var byCode = book.ToDictionary(b => b.Code.ToUpperInvariant(), b => b.Qty);
        var shortList = new List<LotPick>(); var surplus = new List<LotPick>();
        foreach (var p in counted)
        {
            var have = byCode.GetValueOrDefault(p.Code.Trim().ToUpperInvariant());
            if (p.Quantity > have) surplus.Add(p with { Code = p.Code.Trim(), Quantity = p.Quantity - have });
            else if (p.Quantity < have) shortList.Add(new LotPick(p.Code.Trim(), have - p.Quantity));
        }
        var countedCodes = counted.Select(p => p.Code.Trim().ToUpperInvariant()).ToHashSet();
        foreach (var b in book.Where(b => b.Qty > 0 && !countedCodes.Contains(b.Code.ToUpperInvariant())).OrderBy(b => b.Code, StringComparer.Ordinal)) shortList.Add(new LotPick(b.Code, b.Qty));
        return (shortList, surplus);
    }

    public async Task CancelAsync(SessionContext ctx, Guid id, long rowVersion, string reason)
    {
        ctx.Require(Permissions.StockDocument);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy biên bản.");
        await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, id, rowVersion);
            if (c.Status == InventoryCountStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, "Biên bản đã hủy.");
            if ((await LiveDocumentsAsync(c.Id)).FirstOrDefault() is { } live) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Biên bản đã có phiếu điều chỉnh {live.Number}; hủy hoặc đảo phiếu đó trước.");
            c.Status = InventoryCountStatus.Cancelled; c.CancelReason = reason.Trim(); c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "inventory_count.cancel", "inventory_count", c.Id.ToString(), new { c.Number, reason }, c.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------------ xem

    public async Task<IReadOnlyList<InventoryCountRow>> ListAsync(SessionContext ctx, DateOnly? from = null, DateOnly? to = null, Guid? warehouseId = null)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.StockDocument, Permissions.VoucherView);
        var list = await db.InventoryCounts.AsNoTracking().Include(c => c.Lines).Where(c => c.CompanyId == ctx.CompanyId && (from == null || c.CountDate >= from) && (to == null || c.CountDate <= to) && (warehouseId == null || c.WarehouseId == warehouseId)).ToListAsync();
        return (await RowsAsync(ctx, list)).OrderByDescending(r => r.CountDate).ThenByDescending(r => r.Number, StringComparer.Ordinal).ToList();
    }

    public async Task<InventoryCountView> GetAsync(SessionContext ctx, Guid id)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.StockDocument, Permissions.VoucherView);
        var c = await db.InventoryCounts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Biên bản kiểm kê không tồn tại.");
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).ToDictionaryAsync(i => i.Id);
        var draft = c.Status == InventoryCountStatus.Draft;
        var book = draft ? await BookAsync(ctx, c.WarehouseId, c.CountDate) : [];
        var showValues = ctx.Permissions.Contains(Permissions.ReportView);
        var dp = await new Settlement.SettlementService(db, audit, clock).FunctionalDecimalsAsync(ctx.CompanyId);
        var lines = c.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var (quantity, value) = draft ? book.GetValueOrDefault(l.ItemId, (0m, 0m)) : (l.BookQuantity ?? 0, l.BookValue);
            var diff = l.CountedQuantity - quantity; var i = items[l.ItemId];
            // Giá trị hàng thừa chỉ có nghĩa khi đếm thừa; dòng khớp hay thiếu mà còn giá trị (màn cũ gửi kèm) thì không hiện, không in.
            decimal? worth = diff == 0 ? 0 : diff > 0 && l.SurplusValue is { } s ? s : quantity > 0 && value is { } v ? MoneyMath.Round(v / quantity * diff, dp) : null;
            return new InventoryCountLineView(l.LineNo, l.ItemId, i.Code, i.Name, i.Unit, quantity, showValues ? value : null, l.CountedQuantity, diff, l.DamagedQuantity, showValues ? worth : null, diff > 0 ? l.SurplusValue : null, l.CounterAccountId, l.Cause, StockService.LotsOf(l.LotsJson) is { Count: > 0 } lots ? lots : null);
        }).ToList();
        var listed = c.Lines.Select(l => l.ItemId).ToHashSet();
        var pending = draft ? await db.StockDocuments.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && d.Status == StockDocumentStatus.Draft && d.PostingDate <= c.CountDate && (d.WarehouseId == c.WarehouseId || d.ToWarehouseId == c.WarehouseId))
            .OrderBy(d => d.Number).Select(d => d.Number).ToListAsync() : [];
        return new InventoryCountView((await RowsAsync(ctx, [c])).Single(), Members(c), lines,
            book.Where(b => b.Value.Quantity != 0 && !listed.Contains(b.Key)).Select(b => $"{items[b.Key].Code} – {items[b.Key].Name}").Order(StringComparer.Ordinal).ToList(), pending);
    }

    // ------------------------------------------------------------------

    /// <summary>Số lượng và giá trị theo sổ kho đến hết ngày; giá trị trống khi còn phiếu xuất chưa tính giá.</summary>
    private async Task<Dictionary<Guid, (decimal Quantity, decimal? Value)>> BookAsync(SessionContext ctx, Guid warehouseId, DateOnly date)
        => (await stock.SummaryCoreAsync(ctx.CompanyId, date, date, warehouseId)).ToDictionary(r => r.ItemId, r => (r.ClosingQty, r.PendingOutQty == 0 ? r.ClosingValue : (decimal?)null));

    private async Task ValidateAsync(SessionContext ctx, InventoryCountInput input)
    {
        if (input.Lines.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chưa nhập số đếm của mặt hàng nào.");
        if (input.Lines.GroupBy(l => l.ItemId).Any(g => g.Count() > 1)) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi mặt hàng chỉ một dòng.");
        if (input.Lines.Any(l => l.CountedQuantity < 0 || l.DamagedQuantity < 0 || l.DamagedQuantity > l.CountedQuantity || l.SurplusValue < 0)) throw new DomainException(ErrorCodes.ValidationFailed, "Số đếm không âm; phần kém phẩm chất nằm trong số đếm; giá trị hàng thừa không âm.");
        if (input.Lines.Any(l => !MoneyMath.HasAtMostDecimals(l.CountedQuantity, 4) || !MoneyMath.HasAtMostDecimals(l.DamagedQuantity, 4))) throw new DomainException(ErrorCodes.ValidationFailed, "Số lượng có tối đa 4 chữ số lẻ.");
        if ((input.Members ?? []).Any(m => string.IsNullOrWhiteSpace(m.Name))) throw new DomainException(ErrorCodes.ValidationFailed, "Thành viên ban kiểm kê phải có họ tên.");
        if (!await db.Warehouses.AnyAsync(w => w.Id == input.WarehouseId && w.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Kho không tồn tại.");
        var ids = input.Lines.Select(l => l.ItemId).ToList();
        if (await db.Items.CountAsync(i => i.CompanyId == ctx.CompanyId && ids.Contains(i.Id) && !i.IsService) != ids.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Có mặt hàng không tồn tại hoặc là dịch vụ (không quản lý tồn kho).");
        var accounts = input.Lines.Where(l => l.CounterAccountId != null).Select(l => l.CounterAccountId!.Value).Distinct().ToList();
        if (await db.Accounts.CountAsync(a => a.CompanyId == ctx.CompanyId && accounts.Contains(a.Id)) != accounts.Count) throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản xử lý chênh lệch không tồn tại.");
        var items = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        // L6: vật tư theo dõi lô, số sê-ri đếm theo từng lô ngay khi lưu biên bản, không để đến lúc lập phiếu điều chỉnh mới báo. Đếm 0 thì để trống: mọi lô trên sổ là thiếu.
        if (input.Lines.FirstOrDefault(l => (items[l.ItemId].TracksLot || items[l.ItemId].TracksSerial) && l.CountedQuantity > 0 && l.Lots is not { Count: > 0 }) is { } bare)
        {
            var item = items[bare.ItemId];
            throw new DomainException(ErrorCodes.ValidationFailed, $"{item.Code} theo dõi {(item.TracksSerial ? "số sê-ri" : "lô")}: ghi số đếm theo từng {(item.TracksSerial ? "số sê-ri" : "lô")}, tổng bằng số đếm của dòng.");
        }
        foreach (var l in input.Lines.Where(l => l.Lots is { Count: > 0 }))
        {
            var item = items[l.ItemId];
            if (!item.TracksLot && !item.TracksSerial) throw new DomainException(ErrorCodes.ValidationFailed, $"{item.Code} không theo dõi lô, số sê-ri; bỏ phần đếm theo lô.");
            if (l.Lots!.Any(x => string.IsNullOrWhiteSpace(x.Code) || x.Quantity < 0 || !MoneyMath.HasAtMostDecimals(x.Quantity, 4) || (item.TracksSerial && x.Quantity is not (0 or 1))))
                throw new DomainException(ErrorCodes.ValidationFailed, $"{item.Code}: mã lô không trống, số đếm từng lô không âm{(item.TracksSerial ? ", mỗi số sê-ri đếm 0 hoặc 1" : "")}.");
            if (l.Lots!.GroupBy(x => x.Code.Trim(), StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) throw new DomainException(ErrorCodes.ValidationFailed, $"{item.Code}: một lô ghi hai lần.");
            if (l.Lots!.Sum(x => x.Quantity) != l.CountedQuantity) throw new DomainException(ErrorCodes.ValidationFailed, $"{item.Code}: tổng số đếm theo lô khác số đếm của dòng.");
        }
    }

    private static void Apply(InventoryCount c, InventoryCountInput input)
    {
        c.WarehouseId = input.WarehouseId; c.CountDate = input.CountDate; c.Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        c.MembersJson = JsonSerializer.Serialize((input.Members ?? []).Select(m => new CountMember(m.Name.Trim(), m.Title?.Trim(), m.Role?.Trim())));
        c.Lines = input.Lines.Select((l, i) => new InventoryCountLine
        {
            Id = Ids.New(), CountId = c.Id, CompanyId = c.CompanyId, LineNo = i + 1, ItemId = l.ItemId, CountedQuantity = l.CountedQuantity, DamagedQuantity = l.DamagedQuantity,
            Cause = string.IsNullOrWhiteSpace(l.Cause) ? null : l.Cause.Trim(), SurplusValue = l.SurplusValue, CounterAccountId = l.CounterAccountId, LotsJson = StockService.LotsJsonOf(l.Lots),
        }).ToList();
    }

    private static object Snapshot(InventoryCount c) => new { c.Number, c.WarehouseId, c.CountDate, lines = c.Lines.Select(l => new { l.ItemId, l.CountedQuantity, l.DamagedQuantity }).ToList() };
    private static List<CountMember> Members(InventoryCount c) => JsonSerializer.Deserialize<List<CountMember>>(c.MembersJson) ?? [];

    private Task<List<StockDocument>> LiveDocumentsAsync(Guid countId)
        => db.StockDocuments.AsNoTracking().Where(d => d.InventoryCountId == countId && (d.Status == StockDocumentStatus.Draft || d.Status == StockDocumentStatus.Posted)).OrderBy(d => d.Number).ToListAsync();

    private async Task<InventoryCount> LoadAsync(SessionContext ctx, Guid id, long rowVersion)
    {
        var c = await db.InventoryCounts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Biên bản kiểm kê không tồn tại.");
        RowVersionCheck.Require(rowVersion, c.RowVersion, $"Biên bản {c.Number}");
        return c;
    }

    private async Task<List<InventoryCountRow>> RowsAsync(SessionContext ctx, IReadOnlyList<InventoryCount> list)
    {
        var ids = list.Select(c => c.Id).ToList();
        var docs = (await db.StockDocuments.AsNoTracking().Where(d => d.InventoryCountId != null && ids.Contains(d.InventoryCountId.Value)).OrderBy(d => d.Number).Select(d => new { Count = d.InventoryCountId!.Value, d.Id, d.Number, d.Type, d.Status }).ToListAsync()).ToLookup(d => d.Count);
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == ctx.CompanyId).ToDictionaryAsync(w => w.Id);
        var people = list.SelectMany(c => new[] { c.CreatedBy, c.ConfirmedBy ?? c.CreatedBy }).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return list.Select(c => new InventoryCountRow(c.Id, c.Number, c.WarehouseId, warehouses[c.WarehouseId].Code, warehouses[c.WarehouseId].Name, c.CountDate, c.Status, c.Lines.Count, c.Lines.Count(l => l.Difference > 0), c.Lines.Count(l => l.Difference < 0),
            docs[c.Id].Select(d => new InventoryCountDocument(d.Id, d.Number, d.Type.ToString(), d.Status.ToString())).ToList(), c.Note, c.CancelReason, names.GetValueOrDefault(c.CreatedBy), c.ConfirmedBy is { } by ? names.GetValueOrDefault(by) : null, c.RowVersion)).ToList();
    }
}
