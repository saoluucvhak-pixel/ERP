using System.Text.Json;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

/// <param name="Value">Giá trị đang tồn của lô ở kho; chỉ có với vật tư tính giá thực tế đích danh và người xem có quyền xem giá trị.</param>
/// <param name="DaysToExpiry">Số ngày còn lại đến hạn dùng tính từ ngày xem (âm là đã quá hạn); trống khi lô không có hạn dùng.</param>
public sealed record LotStockRow(Guid LotId, Guid WarehouseId, string WarehouseCode, Guid ItemId, string ItemCode, string ItemName, string Unit, string LotCode, bool IsSerial,
    DateOnly? ManufacturedDate, DateOnly? ExpiryDate, decimal Quantity, decimal? Value, int? DaysToExpiry, bool Expired, bool NearExpiry);
public sealed record SerialRow(Guid LotId, Guid ItemId, string ItemCode, string ItemName, string SerialNumber, SerialStatus Status, string? WarehouseCode, DateOnly LastDate, string LastDocument);
public sealed record SerialHistoryRow(DateOnly Date, string DocumentNumber, Guid DocumentId, StockDocumentType Type, string WarehouseCode, decimal Quantity, string? PartnerName, bool Reversal);
/// <param name="Shortfall">Phần chưa đủ hàng trong các lô còn tồn.</param>
public sealed record LotSuggestion(IReadOnlyList<LotSuggestionRow> Lots, decimal Shortfall);
public sealed record LotSuggestionRow(string Code, decimal Quantity, decimal Available, DateOnly? ExpiryDate, bool Expired);
/// <summary>Lô, số sê-ri người dùng ghi cho một vật tư trên phiếu kho do chức năng khác lập (xuất nguyên vật liệu cho lệnh sản xuất): tổng bằng số lượng dòng của vật tư đó.</summary>
public sealed record ItemLotsInput(Guid ItemId, IReadOnlyList<LotPick> Lots);
public sealed record LotWarning(int LineNo, string ItemCode, string LotCode, DateOnly ExpiryDate, string Message);

/// <summary>
/// Lô, số sê-ri và tính giá thực tế đích danh. Mọi nhánh ở đây chỉ chạy với vật tư bật theo dõi lô hoặc số sê-ri: vật tư khác giữ nguyên cách ghi sổ và tính giá cũ.
/// Sổ lô (<see cref="StockLotEntry"/>) là nguồn của tồn từng lô; vật tư đích danh còn lấy giá xuất từ đó: mỗi lô ở mỗi kho là một dòng giá riêng, xuất theo giá bình quân của chính lô.
/// Lô hết hạn chỉ cảnh báo, không chặn (anh chọn ngày 29/12/2026).
/// </summary>
public sealed partial class StockService
{
    private readonly Dictionary<Guid, bool> specificCache = [];
    private const int MaxLotCode = 60;
    private static readonly JsonSerializerOptions LotJson = new(JsonSerializerDefaults.Web);

    private static bool Tracked(Item item) => item.TracksLot || item.TracksSerial;
    private static bool Specific(Item item) => item.CostingMethod == CostingMethod.SpecificIdentification;

    private async Task<bool> IsSpecificAsync(Guid itemId)
    {
        if (specificCache.TryGetValue(itemId, out var known)) return known;
        return specificCache[itemId] = await db.Items.AsNoTracking().AnyAsync(i => i.Id == itemId && i.CostingMethod == CostingMethod.SpecificIdentification);
    }

    public static string? LotsJsonOf(IReadOnlyList<LotPick>? lots)
        => lots is null || lots.Count == 0 ? null : JsonSerializer.Serialize(lots.Select(l => l with { Code = l.Code.Trim() }).ToList(), LotJson);

    public static List<LotPick> LotsOf(string? json) => string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<LotPick>>(json, LotJson) ?? [];

    /// <summary>Kiểm tra lô, số sê-ri của một dòng khi lưu phiếu: chỉ vật tư theo dõi mới có, tổng bằng số lượng dòng, số sê-ri mỗi số một đơn vị.</summary>
    private static void ValidateLots(Item item, StockDocumentType type, StockLineInput line, int n)
    {
        var lots = line.Lots ?? [];
        if (!Tracked(item))
        {
            if (lots.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: {item.Code} không theo dõi lô, số sê-ri; bỏ phần lô của dòng.");
            return;
        }
        var what = item.TracksSerial ? "số sê-ri" : "lô";
        if (item.TracksSerial && line.Quantity != decimal.Truncate(line.Quantity))
            throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: {item.Code} theo dõi số sê-ri nên số lượng phải là số nguyên.");
        if (lots.Count == 0)
        {
            if (type == StockDocumentType.Receipt) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: {item.Code} theo dõi {what}; phiếu nhập phải ghi {what} của hàng nhập.");
            return;
        }
        foreach (var l in lots)
        {
            var code = l.Code?.Trim() ?? "";
            if (code.Length == 0 || code.Length > MaxLotCode) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: mã {what} không được trống, tối đa {MaxLotCode} ký tự.");
            if (l.Quantity <= 0 || !MoneyMath.HasAtMostDecimals(l.Quantity, MoneyMath.StorageScale))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}, {what} {code}: số lượng phải lớn hơn 0, tối đa 4 chữ số thập phân.");
            if (item.TracksSerial && l.Quantity != 1) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: mỗi số sê-ri là một đơn vị ({code} đang ghi {l.Quantity.Vn()}).");
            if (l.ExpiryDate is { } e && l.ManufacturedDate is { } m && e < m) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}, lô {code}: hạn dùng trước ngày sản xuất.");
        }
        if (lots.GroupBy(l => l.Code.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } dup)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: {what} {dup.Key} ghi hai lần; gộp thành một dòng lô.");
        if (lots.Sum(l => l.Quantity) != line.Quantity)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: tổng số lượng theo {what} ({lots.Sum(l => l.Quantity).Vn()}) khác số lượng dòng ({line.Quantity.Vn()}).");
    }

    private static void RequireUniqueSerials(IReadOnlyDictionary<Guid, Item> items, IReadOnlyList<StockLineInput> lines)
    {
        var dup = lines.Where(l => items.TryGetValue(l.ItemId, out var i) && i.TracksSerial).SelectMany(l => (l.Lots ?? []).Select(x => (l.ItemId, Code: x.Code.Trim().ToUpperInvariant())))
            .GroupBy(x => x).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new DomainException(ErrorCodes.ValidationFailed, $"Số sê-ri {dup.Key.Code} của {items[dup.Key.ItemId].Code} có ở hai dòng của phiếu.");
    }

    // ------------------------------------------------------------------ ghi sổ

    private sealed record LotAlloc(StockLot Lot, decimal Quantity, decimal? Value);

    /// <summary>Phiếu nhập: tạo lô mới hoặc nhận thêm vào lô đã có (cùng ngày sản xuất, hạn dùng). Số sê-ri đang trong kho thì không nhập lại được.</summary>
    private async Task ReceiveLotsAsync(SessionContext ctx, StockDocument doc, StockDocumentLine line, Item item, StockMovement mv, int dp)
    {
        var picks = LotsOf(line.LotsJson);
        if (picks.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Phiếu {doc.Number} dòng {line.LineNo}: {item.Code} theo dõi {(item.TracksSerial ? "số sê-ri" : "lô")}; nhập {(item.TracksSerial ? "số sê-ri" : "lô")} trước khi ghi sổ.");
        var values = Specific(item) ? Production.ProductionCostService.Spread(line.Amount!.Value, picks.Select(p => p.Quantity).ToList(), dp) : null;
        var allocs = new List<LotAlloc>();
        for (var i = 0; i < picks.Count; i++)
        {
            var p = picks[i];
            var lot = await FindLotAsync(ctx.CompanyId, item.Id, p.Code);
            if (lot is null)
            {
                lot = new StockLot { Id = Ids.New(), CompanyId = ctx.CompanyId, ItemId = item.Id, Code = p.Code.Trim(), IsSerial = item.TracksSerial, ManufacturedDate = p.ManufacturedDate,
                    ExpiryDate = p.ExpiryDate, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
                db.StockLots.Add(lot);
            }
            else if (item.TracksSerial)
            {
                if ((await OnHandAsync(ctx.CompanyId, item.Id, lot.Id, null)).Sum(x => x.Quantity) > 0)
                    throw new DomainException(ErrorCodes.DuplicateCode, $"Số sê-ri {lot.Code} của {item.Code} đang còn trong kho; không nhập trùng.");
            }
            else if ((p.ManufacturedDate is { } m && m != lot.ManufacturedDate) || (p.ExpiryDate is { } e && e != lot.ExpiryDate))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Lô {lot.Code} của {item.Code} đã nhập với ngày sản xuất {lot.ManufacturedDate?.Vn() ?? "trống"}, hạn dùng {lot.ExpiryDate?.Vn() ?? "trống"}; cùng lô phải cùng ngày, hoặc đặt mã lô khác.");
            allocs.Add(new LotAlloc(lot, p.Quantity, values?[i]));
        }
        AddLotEntries(mv, allocs, 1);
    }

    private async Task<StockLot?> FindLotAsync(Guid companyId, Guid itemId, string code)
    {
        var c = code.Trim().ToUpperInvariant();
        var exact = code.Trim();
        // Khớp đúng mã trước (dùng chỉ mục); không có thì so không phân biệt hoa thường ở máy chủ, vì upper() của SQLite chỉ đổi chữ ASCII ("lô" ≠ "LÔ").
        // L5: mã mới (phiếu nhập) không nạp mọi lô của vật tư: hai mã chỉ khác hoa thường có cùng số ký tự, nên CSDL lọc theo độ dài trước.
        // Mã có ký tự ngoài mặt phẳng cơ bản (cặp surrogate) thì .NET và CSDL đếm độ dài khác nhau, khi đó mới nạp đủ lô của vật tư.
        var candidates = db.StockLots.Where(l => l.CompanyId == companyId && l.ItemId == itemId);
        if (!exact.Any(char.IsSurrogate)) candidates = candidates.Where(l => l.Code.Length == exact.Length);
        return db.StockLots.Local.FirstOrDefault(l => l.ItemId == itemId && l.Code.ToUpperInvariant() == c)
               ?? await db.StockLots.FirstOrDefaultAsync(l => l.CompanyId == companyId && l.ItemId == itemId && l.Code == exact)
               ?? (await candidates.ToListAsync()).FirstOrDefault(l => l.Code.ToUpperInvariant() == c);
    }

    /// <summary>
    /// Phiếu xuất, chuyển kho: lô đã ghi trên dòng, hoặc (chỉ vật tư theo lô) tự chọn lô có hạn dùng gần nhất (rồi lô nhập trước) khi dòng để trống; vật tư theo số sê-ri phải ghi số. Tồn từng lô không âm.
    /// Vật tư đích danh: mỗi lô xuất theo giá trị đang tồn của chính lô ở kho đó.
    /// </summary>
    private async Task<List<LotAlloc>> PickLotsAsync(Guid companyId, StockDocument doc, StockDocumentLine line, Item item, Guid warehouseId, int dp)
    {
        var what = item.TracksSerial ? "Số sê-ri" : "Lô";
        var picks = LotsOf(line.LotsJson);
        if (picks.Count == 0)
        {
            // T12: số sê-ri trên phiếu phải là số thật của hàng xuất (khách trả lại theo đúng số đó), không tự gán. Vật tư theo lô vẫn tự chọn theo hạn dùng gần nhất.
            if (item.TracksSerial)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Phiếu {doc.Number} dòng {line.LineNo}: {item.Code} theo dõi số sê-ri; ghi đúng số sê-ri của hàng {(doc.Type == StockDocumentType.Transfer ? "chuyển kho" : "xuất")} trên dòng trước khi ghi sổ.");
            var auto = await SuggestCoreAsync(companyId, warehouseId, item.Id, line.Quantity, doc.PostingDate);
            if (auto.Shortfall > 0) throw new DomainException(ErrorCodes.InsufficientStock, $"Phiếu {doc.Number} dòng {line.LineNo}: các lô của {item.Code} ở kho chỉ đủ {(line.Quantity - auto.Shortfall).Vn()}, cần {line.Quantity.Vn()}.");
            picks = auto.Lots.Select(l => new LotPick(l.Code, l.Quantity)).ToList();
        }
        var allocs = new List<LotAlloc>();
        foreach (var p in picks)
        {
            var lot = await FindLotAsync(companyId, item.Id, p.Code) ?? throw new DomainException(ErrorCodes.NotFound, $"Phiếu {doc.Number} dòng {line.LineNo}: {what.ToLowerInvariant()} {p.Code} của {item.Code} chưa từng nhập kho.");
            var stream = (await OnHandAsync(companyId, item.Id, lot.Id, warehouseId)).SingleOrDefault();
            var onHand = stream?.Quantity ?? 0;
            if (onHand < p.Quantity)
                throw new DomainException(ErrorCodes.InsufficientStock, $"Phiếu {doc.Number} dòng {line.LineNo}: {what.ToLowerInvariant()} {lot.Code} của {item.Code} ở kho chỉ còn {onHand.Vn()}, cần {p.Quantity.Vn()}.");
            decimal? value = null;
            if (Specific(item))
            {
                var v = stream!.Value;
                value = p.Quantity == onHand ? v : MoneyMath.Round(v * p.Quantity / onHand, dp);
            }
            allocs.Add(new LotAlloc(lot, p.Quantity, value));
        }
        return allocs;
    }

    private void AddLotEntries(StockMovement mv, IReadOnlyList<LotAlloc> lots, int sign)
    {
        foreach (var a in lots)
            db.StockLotEntries.Add(new StockLotEntry
            {
                Id = Ids.New(), CompanyId = mv.CompanyId, LotId = a.Lot.Id, ItemId = mv.ItemId, WarehouseId = mv.WarehouseId, MovementId = mv.Id, Sequence = mv.Sequence,
                EntryDate = mv.MovementDate, Quantity = sign * a.Quantity, Value = a.Value is { } v ? sign * v : null, CreatedAt = clock.UtcNow,
            });
    }

    /// <summary>Đảo phiếu: mỗi dòng sổ lô của dòng gốc có một dòng ngược cùng lô, cùng kho.</summary>
    private async Task MirrorLotEntriesAsync(StockMovement original, StockMovement mirror)
    {
        foreach (var e in await db.StockLotEntries.AsNoTracking().Where(x => x.MovementId == original.Id).ToListAsync())
            db.StockLotEntries.Add(new StockLotEntry
            {
                Id = Ids.New(), CompanyId = e.CompanyId, LotId = e.LotId, ItemId = e.ItemId, WarehouseId = e.WarehouseId, MovementId = mirror.Id, Sequence = mirror.Sequence,
                EntryDate = mirror.MovementDate, Quantity = -e.Quantity, Value = e.Value is { } v ? -v : null, CreatedAt = clock.UtcNow,
            });
    }

    private sealed record StreamTotal(Guid LotId, Guid WarehouseId, decimal Quantity, decimal Value);

    /// <summary>Tồn và giá trị của lô theo từng kho (hoặc một kho), gồm các dòng sổ lô đang ghi trong cùng giao dịch.</summary>
    private async Task<List<StreamTotal>> OnHandAsync(Guid companyId, Guid itemId, Guid lotId, Guid? warehouseId)
    {
        var stored = await db.StockLotEntries.AsNoTracking().Where(e => e.CompanyId == companyId && e.ItemId == itemId && e.LotId == lotId && (warehouseId == null || e.WarehouseId == warehouseId))
            .Select(e => new { e.WarehouseId, e.Quantity, e.Value }).ToListAsync();
        var local = db.StockLotEntries.Local.Where(e => e.ItemId == itemId && e.LotId == lotId && (warehouseId == null || e.WarehouseId == warehouseId) && db.Entry(e).State == EntityState.Added)
            .Select(e => new { e.WarehouseId, e.Quantity, e.Value });
        return stored.Concat(local).GroupBy(e => e.WarehouseId).Select(g => new StreamTotal(lotId, g.Key, g.Sum(e => e.Quantity), g.Sum(e => e.Value ?? 0))).ToList();
    }

    // ------------------------------------------------------------------ theo dõi hàng của một phiếu nhập qua từng lô (giá đích danh)

    /// <summary>Dòng sổ lô có lượng của một lô ở một kho, theo thứ tự sổ kho, bỏ cặp phiếu đã đảo (như kho bình quân).</summary>
    private async Task<List<(long Sequence, decimal Quantity, Guid MovementId)>> StreamAsync(Guid companyId, Guid itemId, Guid warehouseId, Guid lotId, long? beforeSequence)
    {
        var rows = await (from e in db.StockLotEntries.AsNoTracking() join m in db.StockMovements on e.MovementId equals m.Id
                          where e.CompanyId == companyId && e.ItemId == itemId && e.WarehouseId == warehouseId && e.LotId == lotId && e.Quantity != 0 && (beforeSequence == null || e.Sequence < beforeSequence)
                          select new { e.Sequence, e.Quantity, MovementId = m.Id, m.ReversesMovementId }).ToListAsync();
        var ids = rows.Select(r => r.MovementId).ToHashSet();
        var undone = rows.Where(r => r.ReversesMovementId is { } o && ids.Contains(o)).SelectMany(r => new[] { r.MovementId, r.ReversesMovementId!.Value }).ToHashSet();
        return rows.Where(r => !undone.Contains(r.MovementId)).OrderBy(r => r.Sequence).Select(r => (r.Sequence, r.Quantity, r.MovementId)).ToList();
    }

    private async Task<List<(Guid LotId, decimal Remaining)>> LotRemainingAsync(Guid companyId, StockMovement mv, long? beforeSequence)
    {
        var lots = await db.StockLotEntries.AsNoTracking().Where(e => e.MovementId == mv.Id && e.Quantity > 0).Select(e => e.LotId).Distinct().ToListAsync();
        var result = new List<(Guid, decimal)>();
        foreach (var lot in lots)
            result.Add((lot, CostingCalculator.AverageRemaining((await StreamAsync(companyId, mv.ItemId, mv.WarehouseId, lot, beforeSequence)).Select(x => (x.Sequence, x.Quantity)), mv.Sequence)));
        return result;
    }

    private async Task<List<(StockMovement Movement, decimal Quantity)>> LotConsumedAsync(Guid companyId, StockMovement mv)
    {
        var taken = new Dictionary<Guid, decimal>();
        foreach (var lot in await db.StockLotEntries.AsNoTracking().Where(e => e.MovementId == mv.Id && e.Quantity > 0).Select(e => e.LotId).Distinct().ToListAsync())
        {
            var stream = await StreamAsync(companyId, mv.ItemId, mv.WarehouseId, lot, null);
            var bySeq = stream.ToDictionary(x => x.Sequence, x => x.MovementId);
            foreach (var (seq, qty) in CostingCalculator.AverageConsumed(stream.Select(x => (x.Sequence, x.Quantity)), mv.Sequence))
                taken[bySeq[seq]] = taken.GetValueOrDefault(bySeq[seq]) + qty;
        }
        if (taken.Count == 0) return [];
        var ids = taken.Keys.ToList();
        var moves = await db.StockMovements.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync();
        return moves.OrderBy(m => m.Sequence).Select(m => (m, taken[m.Id])).ToList();
    }

    /// <summary>Điều chỉnh giá trị một dòng nhập của vật tư đích danh: chia cho các lô của dòng đó theo phần hàng còn tồn của dòng trong từng lô.</summary>
    private async Task AllocateAdjustmentToLotsAsync(Guid companyId, StockMovement target, StockValueAdjustment adjustment)
    {
        var shares = await LotRemainingAsync(companyId, target, null);
        if (shares.Count == 0) return;
        var weights = shares.Select(s => s.Remaining).ToList();
        if (weights.All(w => w <= 0)) weights = shares.Select(_ => 1m).ToList();
        var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId));
        var parts = Production.ProductionCostService.Spread(adjustment.Value, weights, MoneyMath.HasAtMostDecimals(adjustment.Value, dp) ? dp : MoneyMath.StorageScale);
        for (var i = 0; i < shares.Count; i++)
        {
            if (parts[i] == 0) continue;
            db.StockLotEntries.Add(new StockLotEntry
            {
                Id = Ids.New(), CompanyId = companyId, LotId = shares[i].LotId, ItemId = target.ItemId, WarehouseId = target.WarehouseId, AdjustmentId = adjustment.Id,
                Sequence = adjustment.Sequence, EntryDate = adjustment.AdjustmentDate, Quantity = 0, Value = parts[i], CreatedAt = clock.UtcNow,
            });
        }
    }

    // ------------------------------------------------------------------ lô của phiếu tự lập từ chứng từ gốc (T11)

    /// <summary>
    /// T11: lô, số sê-ri cho dòng phiếu kho tự lập từ một dòng sổ kho gốc (trả hàng bán theo phiếu xuất, trả nhà cung cấp theo phiếu nhập, trả nguyên vật liệu thừa theo phiếu xuất cho lệnh).
    /// Phần còn lấy được của từng lô = lượng của lô trên các dòng sổ gốc trừ phần các phiếu trả khác (nháp hoặc đã ghi) đã ghi cho cùng nguồn; <paramref name="warehouseId"/> có thì không quá tồn của lô ở kho đó.
    /// Người lập chọn lô thì kiểm trong phần còn lấy được. Không chọn: lấy trọn khi số trả bằng đúng phần còn lại, hoặc lô duy nhất còn đủ; còn lại là không biết lô nào nên báo rõ để người lập chọn.
    /// Vật tư không theo dõi lô, số sê-ri thì trả null (không đọc sổ lô).
    /// </summary>
    internal async Task<IReadOnlyList<LotPick>?> SourceLotsAsync(Guid companyId, Guid itemId, IReadOnlyCollection<Guid> sourceMovementIds, IEnumerable<string?> usedLotsJson, decimal quantity,
        IReadOnlyList<LotPick>? chosen, Guid? warehouseId, string who)
    {
        var item = await db.Items.AsNoTracking().FirstAsync(i => i.Id == itemId && i.CompanyId == companyId);
        if (!Tracked(item))
        {
            if (chosen is { Count: > 0 }) throw new DomainException(ErrorCodes.ValidationFailed, $"{who}: {item.Code} không theo dõi lô, số sê-ri; bỏ phần lô.");
            return null;
        }
        var what = item.TracksSerial ? "số sê-ri" : "lô";
        var (sourceHasLots, left) = await LeftLotsAsync(companyId, itemId, sourceMovementIds, usedLotsJson, warehouseId);
        if (!sourceHasLots) throw new DomainException(ErrorCodes.ValidationFailed, $"{who}: chứng từ gốc của {item.Code} không ghi {what}; ghi {what} trên phiếu kho trước khi ghi sổ.");
        string Remaining() => left.Count == 0 ? "không còn" : string.Join(", ", left.Select(l => item.TracksSerial ? l.Code : $"{l.Code} ({l.Quantity.Vn()})"));
        if (chosen is { Count: > 0 })
        {
            foreach (var p in chosen)
            {
                var code = p.Code?.Trim() ?? "";
                var have = left.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));
                if (have.Code is null || p.Quantity > have.Quantity)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"{who}: {what} {code} của {item.Code} không thuộc chứng từ gốc hoặc vượt phần còn trả được (còn: {Remaining()}).");
            }
            return chosen.Select(p => new LotPick(left.First(l => string.Equals(l.Code, p.Code.Trim(), StringComparison.OrdinalIgnoreCase)).Code, p.Quantity)).ToList();
        }
        if (left.Sum(l => l.Quantity) == quantity) return left.Select(l => new LotPick(l.Code, l.Quantity)).ToList();
        if (left.Count == 1 && left[0].Quantity >= quantity && !item.TracksSerial) return [new LotPick(left[0].Code, quantity)];
        throw new DomainException(ErrorCodes.ValidationFailed,
            $"{who}: {item.Code} theo dõi {what}; chứng từ gốc còn {Remaining()}, cần {quantity.Vn()}. Chọn {what} của hàng trả trên phiếu.");
    }

    /// <summary>
    /// Phần còn trả được của từng lô theo chứng từ gốc (cùng cách tính với <see cref="SourceLotsAsync"/>), để màn hình gợi ý lô cho người lập phiếu trả.
    /// Vật tư không theo dõi lô, số sê-ri thì trả null; chứng từ gốc không ghi lô thì danh sách trống.
    /// </summary>
    internal async Task<IReadOnlyList<LotPick>?> ReturnableLotsAsync(Guid companyId, Guid itemId, IReadOnlyCollection<Guid> sourceMovementIds, IEnumerable<string?> usedLotsJson, Guid? warehouseId)
    {
        if (!await db.Items.AsNoTracking().AnyAsync(i => i.Id == itemId && i.CompanyId == companyId && (i.TracksLot || i.TracksSerial))) return null;
        return (await LeftLotsAsync(companyId, itemId, sourceMovementIds, usedLotsJson, warehouseId)).Left.Select(l => new LotPick(l.Code, l.Quantity)).ToList();
    }

    /// <summary>Lượng của từng lô trên các dòng sổ gốc, trừ phần đã ghi trên các phiếu trả khác, không quá tồn của lô ở <paramref name="warehouseId"/> (nếu có); xếp theo mã lô.</summary>
    private async Task<(bool SourceHasLots, List<(string Code, decimal Quantity)> Left)> LeftLotsAsync(Guid companyId, Guid itemId, IReadOnlyCollection<Guid> sourceMovementIds,
        IEnumerable<string?> usedLotsJson, Guid? warehouseId)
    {
        var source = await (from e in db.StockLotEntries.AsNoTracking() join l in db.StockLots on e.LotId equals l.Id
                            where e.CompanyId == companyId && e.MovementId != null && sourceMovementIds.Contains(e.MovementId.Value)
                            select new { l.Id, l.Code, e.Quantity }).ToListAsync();
        var available = source.GroupBy(x => (x.Id, x.Code)).Select(g => (g.Key.Id, g.Key.Code, Quantity: Math.Abs(g.Sum(x => x.Quantity)))).ToList();
        var used = usedLotsJson.SelectMany(LotsOf).GroupBy(p => p.Code.Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.Sum(p => p.Quantity));
        var left = new List<(string Code, decimal Quantity)>();
        foreach (var a in available.OrderBy(x => x.Code, StringComparer.Ordinal))
        {
            var q = a.Quantity - used.GetValueOrDefault(a.Code.ToUpperInvariant());
            if (warehouseId is { } w) q = Math.Min(q, (await OnHandAsync(companyId, itemId, a.Id, w)).Sum(x => x.Quantity));
            if (q > 0) left.Add((a.Code, q));
        }
        return (available.Count > 0, left);
    }

    /// <summary>Dòng sổ kho gốc của một dòng phiếu (dòng chính, không phải dòng đảo).</summary>
    internal async Task<List<Guid>> SourceMovementIdsAsync(Guid companyId, Guid documentId, int? lineNo, Guid? itemId = null)
        => await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.DocumentId == documentId && (lineNo == null || m.LineNo == lineNo) && (itemId == null || m.ItemId == itemId) && m.ReversesMovementId == null)
            .Select(m => m.Id).ToListAsync();

    // ------------------------------------------------------------------ thiết lập vật tư

    /// <summary>Bật, tắt theo dõi lô, số sê-ri và giá thực tế đích danh. Chỉ khi vật tư chưa có nghiệp vụ kho nào, để sổ lô luôn đủ từ đầu.</summary>
    public async Task<Item> SetItemTrackingAsync(SessionContext ctx, Guid itemId, bool tracksLot, bool tracksSerial, bool specificIdentification)
    {
        ctx.Require(Permissions.CatalogManage);
        if (tracksLot && tracksSerial) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn một trong hai: theo dõi lô hoặc theo dõi số sê-ri.");
        if (specificIdentification && !tracksLot && !tracksSerial) throw new DomainException(ErrorCodes.ValidationFailed, "Giá thực tế đích danh chỉ dùng cho vật tư theo dõi lô hoặc số sê-ri.");
        return await db.InTransactionAsync(async () =>
        {
            var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư không tồn tại.");
            if (item.IsService) throw new DomainException(ErrorCodes.ValidationFailed, $"{item.Code} là dịch vụ, không theo dõi kho.");
            var method = specificIdentification ? CostingMethod.SpecificIdentification : (CostingMethod?)null;
            if (item.TracksLot == tracksLot && item.TracksSerial == tracksSerial && item.CostingMethod == method) return item;
            if (await db.StockMovements.AnyAsync(m => m.CompanyId == ctx.CompanyId && m.ItemId == itemId))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"{item.Code} đã có nghiệp vụ kho; chỉ đổi cách theo dõi lô, số sê-ri, giá đích danh trước nghiệp vụ đầu tiên. Lập mã vật tư mới nếu cần.");
            if (await db.StockDocumentLines.AnyAsync(l => l.CompanyId == ctx.CompanyId && l.ItemId == itemId && db.StockDocuments.Any(d => d.Id == l.DocumentId && d.Status == StockDocumentStatus.Draft)))
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"{item.Code} đang có trên phiếu kho nháp; ghi sổ hoặc hủy phiếu đó trước.");
            (item.TracksLot, item.TracksSerial, item.CostingMethod) = (tracksLot, tracksSerial, method);
            specificCache.Remove(itemId);
            await audit.AppendAsync(ctx.CompanyId, ctx, "item.tracking", "item", item.Id.ToString(), new { tracksLot, tracksSerial, specificIdentification });
            await db.SaveChangesAsync();
            return item;
        });
    }

    // ------------------------------------------------------------------ gợi ý, cảnh báo, báo cáo

    /// <summary>Gợi ý lô xuất theo hạn dùng gần nhất trước (FEFO), lô không hạn dùng sau cùng, cùng hạn thì lô nhập trước. Lô đã hết hạn vẫn gợi ý nhưng có đánh dấu.</summary>
    public async Task<LotSuggestion> SuggestLotsAsync(SessionContext ctx, Guid warehouseId, Guid itemId, decimal quantity, DateOnly date)
    {
        ctx.RequireAny(Permissions.StockDocument, Permissions.VoucherView);
        return await SuggestCoreAsync(ctx.CompanyId, warehouseId, itemId, quantity, date);
    }

    private async Task<LotSuggestion> SuggestCoreAsync(Guid companyId, Guid warehouseId, Guid itemId, decimal quantity, DateOnly date)
    {
        var rows = await (from e in db.StockLotEntries.AsNoTracking() join l in db.StockLots on e.LotId equals l.Id
                          where e.CompanyId == companyId && e.ItemId == itemId && e.WarehouseId == warehouseId
                          group e by new { l.Id, l.Code, l.ExpiryDate, l.CreatedAt } into g
                          select new { g.Key.Id, g.Key.Code, g.Key.ExpiryDate, g.Key.CreatedAt, Qty = g.Sum(x => x.Quantity) }).ToListAsync();
        var local = db.StockLotEntries.Local.Where(e => e.ItemId == itemId && e.WarehouseId == warehouseId && db.Entry(e).State == EntityState.Added).GroupBy(e => e.LotId).ToDictionary(g => g.Key, g => g.Sum(e => e.Quantity));
        var left = quantity;
        var picks = new List<LotSuggestionRow>();
        foreach (var r in rows.Select(r => (r.Code, r.ExpiryDate, r.CreatedAt, Qty: r.Qty + local.GetValueOrDefault(r.Id))).Where(r => r.Qty > 0)
                     .OrderBy(r => r.ExpiryDate is null).ThenBy(r => r.ExpiryDate).ThenBy(r => r.CreatedAt).ThenBy(r => r.Code, StringComparer.Ordinal))
        {
            if (left <= 0) break;
            var take = Math.Min(left, r.Qty);
            picks.Add(new LotSuggestionRow(r.Code, take, r.Qty, r.ExpiryDate, r.ExpiryDate is { } e && e < date));
            left -= take;
        }
        return new LotSuggestion(picks, left);
    }

    /// <summary>Cảnh báo lô đã hết hạn tại ngày hạch toán trên phiếu xuất, chuyển kho (kể cả lô tự chọn). Chỉ cảnh báo, không chặn ghi sổ.</summary>
    public async Task<IReadOnlyList<LotWarning>> LotWarningsAsync(SessionContext ctx, StockDocumentInput input)
    {
        ctx.RequireAny(Permissions.StockDocument, Permissions.VoucherView);
        if (input.Type == StockDocumentType.Receipt) return [];
        var ids = input.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var result = new List<LotWarning>();
        foreach (var (line, n) in input.Lines.Select((l, i) => (l, i + 1)))
        {
            if (!items.TryGetValue(line.ItemId, out var item) || !Tracked(item)) continue;
            var codes = line.Lots is { Count: > 0 } given ? given.Select(l => l.Code.Trim()).ToList()
                : (await SuggestCoreAsync(ctx.CompanyId, input.WarehouseId, item.Id, line.Quantity, input.PostingDate)).Lots.Select(l => l.Code).ToList();
            foreach (var code in codes)
                if (await FindLotAsync(ctx.CompanyId, item.Id, code) is { ExpiryDate: { } exp } lot && exp < input.PostingDate)
                    result.Add(new LotWarning(n, item.Code, lot.Code, exp, $"Dòng {n}: lô {lot.Code} của {item.Code} đã hết hạn ngày {exp.Vn()}. Phiếu vẫn ghi sổ được; kiểm tra lại nếu không phải xuất hủy hoặc trả nhà cung cấp."));
        }
        return result;
    }

    /// <summary>Tồn theo lô, số sê-ri tại một ngày, kèm hạn dùng. <paramref name="nearDays"/>: số ngày coi là sắp hết hạn, người xem chọn.</summary>
    public async Task<IReadOnlyList<LotStockRow>> LotStockAsync(SessionContext ctx, DateOnly asOf, Guid? warehouseId = null, Guid? itemId = null, int nearDays = 30, bool onlyNearExpiry = false)
    {
        ctx.RequireAny(Permissions.StockDocument, Permissions.VoucherView);
        if (nearDays is < 0 or > 3650) throw new DomainException(ErrorCodes.ValidationFailed, "Số ngày sắp hết hạn từ 0 đến 3650.");
        var showValue = ctx.Permissions.Contains(Permissions.VoucherView);
        var sums = await db.StockLotEntries.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId && e.EntryDate <= asOf && (warehouseId == null || e.WarehouseId == warehouseId) && (itemId == null || e.ItemId == itemId))
            .GroupBy(e => new { e.LotId, e.WarehouseId }).Select(g => new { g.Key.LotId, g.Key.WarehouseId, Qty = g.Sum(e => e.Quantity), Value = g.Sum(e => e.Value ?? 0), Valued = g.Any(e => e.Value != null) }).ToListAsync();
        sums = sums.Where(s => s.Qty != 0).ToList();
        var lotIds = sums.Select(s => s.LotId).Distinct().ToList();
        var lots = await db.StockLots.AsNoTracking().Where(l => lotIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id);
        var itemIds = lots.Values.Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var whIds = sums.Select(s => s.WarehouseId).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code);
        var rows = sums.Select(s =>
        {
            var lot = lots[s.LotId]; var item = items[lot.ItemId];
            int? days = lot.ExpiryDate is { } e ? e.DayNumber - asOf.DayNumber : null;
            return new LotStockRow(lot.Id, s.WarehouseId, whs[s.WarehouseId], item.Id, item.Code, item.Name, item.Unit, lot.Code, lot.IsSerial, lot.ManufacturedDate, lot.ExpiryDate, s.Qty,
                showValue && s.Valued ? s.Value : null, days, days < 0, days is >= 0 && days <= nearDays);
        });
        if (onlyNearExpiry) rows = rows.Where(r => r.Expired || r.NearExpiry);
        return rows.OrderBy(r => r.ItemCode, StringComparer.Ordinal).ThenBy(r => r.ExpiryDate is null).ThenBy(r => r.ExpiryDate).ThenBy(r => r.LotCode, StringComparer.Ordinal).ThenBy(r => r.WarehouseCode, StringComparer.Ordinal).ToList();
    }

    /// <summary>Số dòng tối đa một trang danh sách số sê-ri.</summary>
    public const int MaxSerialPage = 2000;

    /// <summary>
    /// Danh sách số sê-ri và tình trạng hiện thời: còn trong kho (kho nào), đã xuất, đã nhận trả lại về kho.
    /// L5: lọc vật tư, ô tìm và phân trang ở CSDL (theo mã vật tư rồi số sê-ri), chỉ đọc lịch sử của các số trong trang. Ô tìm không phân biệt hoa thường với chữ ASCII.
    /// </summary>
    public async Task<IReadOnlyList<SerialRow>> SerialsAsync(SessionContext ctx, Guid? itemId = null, string? search = null, int skip = 0, int take = 500)
    {
        ctx.RequireAny(Permissions.StockDocument, Permissions.VoucherView);
        if (skip < 0 || take < 1 || take > MaxSerialPage) throw new DomainException(ErrorCodes.ValidationFailed, $"Trang danh sách số sê-ri: bỏ qua từ 0, lấy từ 1 đến {MaxSerialPage} dòng.");
        var q = from l in db.StockLots.AsNoTracking()
                join i in db.Items.AsNoTracking() on l.ItemId equals i.Id
                where l.CompanyId == ctx.CompanyId && l.IsSerial && (itemId == null || l.ItemId == itemId) && db.StockLotEntries.Any(e => e.LotId == l.Id && e.Quantity != 0)
                select new { Lot = l, ItemCode = i.Code };
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            q = q.Where(x => x.Lot.Code.ToUpper().Contains(term));
        }
        var lots = (await q.OrderBy(x => x.ItemCode).ThenBy(x => x.Lot.Code).ThenBy(x => x.Lot.Id).Skip(skip).Take(take).ToListAsync()).Select(x => x.Lot).ToList();
        var ids = lots.Select(l => l.Id).ToList();
        var history = (await HistoryAsync(ctx.CompanyId, ids)).ToLookup(h => h.LotId);
        var itemIds = lots.Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        return lots.Where(l => history[l.Id].Any()).Select(l =>
        {
            var h = history[l.Id].ToList();
            var (status, warehouse) = SerialState(h);
            var last = h[^1];
            return new SerialRow(l.Id, l.ItemId, items[l.ItemId].Code, items[l.ItemId].Name, l.Code, status, warehouse, last.Date, last.DocumentNumber);
        }).OrderBy(r => r.ItemCode, StringComparer.Ordinal).ThenBy(r => r.SerialNumber, StringComparer.Ordinal).ToList();
    }

    /// <summary>Toàn bộ lịch sử của một số sê-ri: nhập, xuất, chuyển kho, trả lại, đảo phiếu.</summary>
    public async Task<IReadOnlyList<SerialHistoryRow>> SerialHistoryAsync(SessionContext ctx, Guid lotId)
    {
        ctx.RequireAny(Permissions.StockDocument, Permissions.VoucherView);
        var lot = await db.StockLots.AsNoTracking().FirstOrDefaultAsync(l => l.Id == lotId && l.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Lô, số sê-ri không tồn tại.");
        return (await HistoryAsync(ctx.CompanyId, [lot.Id])).Select(h => new SerialHistoryRow(h.Date, h.DocumentNumber, h.DocumentId, h.Type, h.WarehouseCode, h.Quantity, h.Partner, h.Reversal)).ToList();
    }

    private sealed record HistoryRow(Guid LotId, long Sequence, DateOnly Date, Guid DocumentId, string DocumentNumber, StockDocumentType Type, Guid WarehouseId, string WarehouseCode, decimal Quantity,
        string? Partner, bool Reversal, Guid MovementId, Guid? ReversesMovementId, bool CustomerReturn);

    private async Task<List<HistoryRow>> HistoryAsync(Guid companyId, IReadOnlyCollection<Guid> lotIds)
    {
        var rows = await (from e in db.StockLotEntries.AsNoTracking() join m in db.StockMovements on e.MovementId equals m.Id join d in db.StockDocuments on m.DocumentId equals d.Id join w in db.Warehouses on e.WarehouseId equals w.Id
                          join p in db.BusinessPartners on d.PartnerId equals (Guid?)p.Id into pj from p in pj.DefaultIfEmpty()
                          join dl in db.StockDocumentLines on new { m.DocumentId, m.LineNo } equals new { dl.DocumentId, dl.LineNo } into lj from dl in lj.DefaultIfEmpty()
                          where e.CompanyId == companyId && lotIds.Contains(e.LotId) && e.Quantity != 0
                          select new HistoryRow(e.LotId, e.Sequence, e.EntryDate, d.Id, d.Number, d.Type, e.WarehouseId, w.Code, e.Quantity, p == null ? null : p.Name, d.ReversesDocumentId != null, m.Id, m.ReversesMovementId,
                              dl != null && dl.SourceInvoiceId != null)).ToListAsync();
        return rows.OrderBy(r => r.Sequence).ToList();
    }

    /// <summary>Tình trạng số sê-ri theo lịch sử (bỏ cặp phiếu đã đảo): xuất hẳn khỏi kho là đã xuất; nhập lại sau khi đã xuất là đã trả lại; chuyển kho không đổi tình trạng.</summary>
    private static (SerialStatus Status, string? Warehouse) SerialState(IReadOnlyList<HistoryRow> history)
    {
        var ids = history.Select(h => h.MovementId).ToHashSet();
        var undone = history.Where(h => h.ReversesMovementId is { } o && ids.Contains(o)).SelectMany(h => new[] { h.MovementId, h.ReversesMovementId!.Value }).ToHashSet();
        var live = history.Where(h => !undone.Contains(h.MovementId)).ToList();
        var status = SerialStatus.InStock;
        var issued = false;
        foreach (var h in live.Where(h => h.Type != StockDocumentType.Transfer))
        {
            if (h.Quantity < 0) { status = SerialStatus.Issued; issued = true; }
            else status = issued ? SerialStatus.Returned : SerialStatus.InStock;
        }
        var where = live.GroupBy(h => h.WarehouseCode).Where(g => g.Sum(h => h.Quantity) > 0).Select(g => g.Key).FirstOrDefault();
        return (where is null && status != SerialStatus.Issued ? SerialStatus.Issued : status, where);
    }
}
