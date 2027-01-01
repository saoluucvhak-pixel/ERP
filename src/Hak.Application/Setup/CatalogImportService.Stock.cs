using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

public sealed record ItemImportRow(int Line, string? Code, string? Name, string? Unit = null, string? InventoryAccount = null);

/// <param name="Lot">Vật tư theo dõi lô, số sê-ri (T11): mã lô hoặc số sê-ri của phần tồn trên dòng; mỗi lô một dòng, mỗi số sê-ri một dòng số lượng 1.</param>
/// <param name="ManufacturedDate">Ngày sản xuất của lô (dd/MM/yyyy hoặc yyyy-MM-dd), tùy chọn.</param>
/// <param name="ExpiryDate">Hạn dùng của lô, tùy chọn.</param>
public sealed record OpeningStockRow(int Line, string? Warehouse, string? Item, string? Quantity, string? Value, string? Description = null,
    string? Lot = null, string? ManufacturedDate = null, string? ExpiryDate = null);

public sealed partial class CatalogImportService
{
    /// <summary>1234567.5 → "1.234.567,5" for messages (the server runs with invariant globalization).</summary>
    internal static string VietnameseNumber(decimal v) =>
        string.Concat(v.ToString("#,0.####", System.Globalization.CultureInfo.InvariantCulture).Select(c => c == ',' ? '.' : c == '.' ? ',' : c));

    /// <summary>Item catalogue (vật tư, hàng hóa): code, name, unit, inventory account. Existing codes are skipped.</summary>
    public async Task<ImportResult> ImportItemsAsync(SessionContext ctx, IReadOnlyList<ItemImportRow> rows, bool commit)
    {
        ctx.Require(Permissions.CatalogManage);
        RequireSize(rows.Count);
        var issues = new List<ImportIssue>();
        var notes = new List<string>();
        var existing = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).ToDictionaryAsync(i => i.Code, i => i.Name, StringComparer.Ordinal);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Code, StringComparer.Ordinal);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var similar = new SimilarNotes(ignoreLegalForms: false);
        foreach (var (code, name) in existing) similar.Add(code, name);
        var valid = new List<(int Line, string Code, string Name, string Unit, string Account)>();
        var skipped = 0;
        foreach (var r in rows)
        {
            var code = Norm(r.Code)?.ToUpperInvariant();
            var name = Norm(r.Name);
            if (code is null) { issues.Add(new(r.Line, "Mã", "Thiếu mã vật tư.")); continue; }
            if (!SetupService.IsValidCode(code)) { issues.Add(new(r.Line, "Mã", $"Mã '{code}' không hợp lệ (chỉ A–Z, 0–9, _ . -; tối đa 30 ký tự).")); continue; }
            if (seen.TryGetValue(code, out var first)) { issues.Add(new(r.Line, "Mã", $"Mã {code} trùng với dòng {first}.")); continue; }
            seen[code] = r.Line;
            if (existing.TryGetValue(code, out var oldName))
            {
                skipped++;
                if (name is not null && name != oldName) notes.Add($"Dòng {r.Line}: vật tư {code} đã có tên '{oldName}' — giữ nguyên, không ghi đè.");
                continue;
            }
            var before = issues.Count;
            if (name is null) issues.Add(new(r.Line, "Tên", "Thiếu tên vật tư."));
            var unit = Norm(r.Unit);
            if (unit is null) issues.Add(new(r.Line, "Đơn vị tính", "Thiếu đơn vị tính."));
            var accCode = Norm(r.InventoryAccount)?.ToUpperInvariant();
            if (accCode is null) issues.Add(new(r.Line, "TK kho", "Thiếu tài khoản hàng tồn kho."));
            else if (!accounts.TryGetValue(accCode, out var acc)) issues.Add(new(r.Line, "TK kho", $"TK {accCode} không tồn tại."));
            else if (!acc.IsPostable || acc.CashKind != CashKind.None || acc.OpenItemNature != OpenItemNature.None || acc.RequiresPartner)
                issues.Add(new(r.Line, "TK kho", $"TK {accCode} không dùng làm TK hàng tồn kho (phải là TK chi tiết, không phải tiền/công nợ)."));
            if (issues.Count != before) continue;
            valid.Add((r.Line, code, name!, unit!, accCode!));
            similar.Check(r.Line, code, name!);
        }
        similar.WriteTo(notes);
        var result = new ImportResult(false, valid.Count, skipped, Sorted(issues), notes);
        if (!commit || issues.Count > 0 || valid.Count == 0) return result;
        await db.InTransactionAsync(async () =>
        {
            foreach (var v in valid) await WithLine(v.Line, () => stock.CreateItemAsync(ctx, v.Code, v.Name, v.Unit, v.Account));
            await audit.AppendAsync(ctx.CompanyId, ctx, "import.items", "company", ctx.CompanyId.ToString(), new { created = valid.Count, skipped });
            await db.SaveChangesAsync();
        });
        return result with { Committed = true };
    }

    /// <summary>
    /// Opening stock: one draft receipt per warehouse, Dr each item's inventory account / Cr <paramref name="counterAccountCode"/>
    /// (an opening clearing account that the opening-balance voucher debits instead of the inventory accounts, so it nets to
    /// zero and inventory is not counted twice). The receipts are posted through the normal stock workflow.
    /// </summary>
    /// <remarks>
    /// <paramref name="batchId"/>: đợt chuyển số (kho phải khai trong đợt, TK đối ứng phải là TK trung gian của đợt; gửi lại đúng cùng nội dung chỉ trả phiếu đã có).
    /// Dòng giống hệt dòng của phiếu nhập tồn đầu kỳ đã có (cùng kho, vật tư, lô, số lượng, giá trị, TK trung gian) thì phải ghi <paramref name="reason"/> mới nhập được.
    /// </remarks>
    public async Task<ImportResult> ImportOpeningStockAsync(SessionContext ctx, DateOnly date, string counterAccountCode, string? description,
        IReadOnlyList<OpeningStockRow> rows, bool commit, Guid? batchId = null, string? reason = null)
    {
        ctx.Require(Permissions.StockDocument);
        RequireSize(rows.Count);
        var issues = new List<ImportIssue>();
        var notes = new List<string>();
        var counterCode = counterAccountCode.Trim().ToUpperInvariant();
        var counter = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.CompanyId == ctx.CompanyId && a.Code == counterCode);
        if (counter is null) issues.Add(new(0, "TK đối ứng", $"TK {counterCode} không tồn tại."));
        else if (!counter.IsPostable || !counter.IsActive || counter.RequiresPartner)
            issues.Add(new(0, "TK đối ứng", $"TK {counterCode} phải là TK chi tiết đang dùng, không theo dõi đối tượng."));
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == ctx.CompanyId).ToDictionaryAsync(w => w.Code, StringComparer.Ordinal);
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).ToDictionaryAsync(i => i.Code, StringComparer.Ordinal);
        var functional = await db.Companies.Where(c => c.Id == ctx.CompanyId).Select(c => c.FunctionalCurrency).FirstAsync();
        var dp = await db.Currencies.Where(c => c.Code == functional).Select(c => c.DecimalPlaces).FirstAsync();
        var seen = new Dictionary<(string, string, string), int>();
        var valid = new List<(int Line, Warehouse Wh, Item Item, decimal Qty, decimal Value, string? Description, LotPick? Lot)>();
        foreach (var r in rows)
        {
            var before = issues.Count;
            var whCode = Norm(r.Warehouse)?.ToUpperInvariant();
            var itemCode = Norm(r.Item)?.ToUpperInvariant();
            Warehouse? wh = null;
            Item? item = null;
            if (whCode is null) issues.Add(new(r.Line, "Kho", "Thiếu mã kho."));
            else if (!warehouses.TryGetValue(whCode, out wh)) issues.Add(new(r.Line, "Kho", $"Kho {whCode} không tồn tại."));
            else if (!wh.IsActive) issues.Add(new(r.Line, "Kho", $"Kho {whCode} đã ngừng sử dụng; lưu sẽ bị từ chối. Dùng kho đang hoạt động hoặc mở lại kho ở Danh mục."));
            if (itemCode is null) issues.Add(new(r.Line, "Vật tư", "Thiếu mã vật tư."));
            else if (!items.TryGetValue(itemCode, out item)) issues.Add(new(r.Line, "Vật tư", $"Vật tư {itemCode} không tồn tại (nhập danh mục vật tư trước)."));
            else if (!item.IsActive) issues.Add(new(r.Line, "Vật tư", $"Vật tư {itemCode} đã ngừng sử dụng."));
            // T11: vật tư theo dõi lô, số sê-ri: mỗi dòng một lô (mỗi số sê-ri một dòng); trùng xét theo kho, vật tư và lô.
            var lotCode = Norm(r.Lot);
            var tracked = item is { } it && (it.TracksLot || it.TracksSerial);
            var what = item?.TracksSerial == true ? "số sê-ri" : "lô";
            if (item is not null && tracked && lotCode is null) issues.Add(new(r.Line, "Lô, số sê-ri", $"{itemCode} theo dõi {what}: ghi {what} của phần tồn trên dòng."));
            if (item is not null && !tracked && (lotCode is not null || Norm(r.ManufacturedDate) is not null || Norm(r.ExpiryDate) is not null))
                issues.Add(new(r.Line, "Lô, số sê-ri", $"{itemCode} không theo dõi lô, số sê-ri; bỏ trống cột lô, ngày sản xuất, hạn dùng."));
            if (lotCode is { Length: > 60 }) issues.Add(new(r.Line, "Lô, số sê-ri", "Mã lô, số sê-ri tối đa 60 ký tự."));
            DateOnly? Day(string? raw, string field)
            {
                if (Norm(raw) is not { } t) return null;
                if (TryDate(t, out var d)) return d;
                issues.Add(new(r.Line, field, $"'{t}' không phải ngày (dd/MM/yyyy hoặc yyyy-MM-dd)."));
                return null;
            }
            var made = Day(r.ManufacturedDate, "Ngày sản xuất");
            var expiry = Day(r.ExpiryDate, "Hạn dùng");
            if (made is { } m0 && expiry is { } e0 && e0 < m0) issues.Add(new(r.Line, "Hạn dùng", "Hạn dùng trước ngày sản xuất."));
            if (whCode is not null && itemCode is not null)
            {
                var key = (whCode, itemCode, lotCode?.ToUpperInvariant() ?? "");
                if (seen.TryGetValue(key, out var first))
                    issues.Add(new(r.Line, "Vật tư", lotCode is null ? $"{itemCode} tại kho {whCode} trùng với dòng {first}; gộp thành một dòng." : $"{itemCode} {what} {lotCode} tại kho {whCode} trùng với dòng {first}; gộp thành một dòng."));
                else seen[key] = r.Line;
            }
            var parseBefore = issues.Count;
            var qty = Amount(r.Quantity, r.Line, "Số lượng", issues);
            var value = Amount(r.Value, r.Line, "Giá trị", issues);
            if (issues.Count == parseBefore)
            {
                if (qty <= 0 || !MoneyMath.HasAtMostDecimals(qty, MoneyMath.StorageScale)) issues.Add(new(r.Line, "Số lượng", "Số lượng phải lớn hơn 0, tối đa 4 chữ số thập phân."));
                else if (item?.TracksSerial == true && qty != 1) issues.Add(new(r.Line, "Số lượng", "Mỗi số sê-ri là một đơn vị: mỗi dòng số lượng 1."));
                if (value < 0 || !MoneyMath.HasAtMostDecimals(value, dp)) issues.Add(new(r.Line, "Giá trị", $"Giá trị ≥ 0, tối đa {dp} chữ số thập phân."));
            }
            if (issues.Count == before) valid.Add((r.Line, wh!, item!, qty, value, Norm(r.Description), tracked ? new LotPick(lotCode!, qty, made, expiry) : null));
        }
        if (valid.Count == 0 && issues.Count == 0) issues.Add(new(0, "Tổng", "Không có dòng tồn kho nào."));
        var whIds = valid.Select(v => v.Wh.Id).Distinct().ToList();
        var busy = await db.StockMovements.Where(m => m.CompanyId == ctx.CompanyId && whIds.Contains(m.WarehouseId)).Select(m => m.WarehouseId).Distinct().ToListAsync();
        foreach (var w in valid.Select(v => v.Wh).DistinctBy(w => w.Id).Where(w => busy.Contains(w.Id)))
            notes.Add($"Kho {w.Code} đã có phát sinh nhập/xuất — kiểm tra để tránh nhập trùng tồn đầu kỳ.");
        // Cùng quy tắc với lúc lưu và ghi sổ: năm tài chính chứa ngày phải mở (bắt buộc để lưu nháp); phương pháp tính giá hiệu lực tại ngày chỉ bắt buộc khi ghi sổ phiếu.
        if (await engine.DraftDateProblemAsync(ctx.CompanyId, date) is { } dateProblem)
            issues.Add(new(0, "Ngày số dư", $"{dateProblem} Mở năm tài chính ở màn Thiết lập rồi kiểm tra lại."));
        foreach (var w in valid.Select(v => v.Wh).DistinctBy(w => w.Id))
        {
            try { await stock.MethodForAsync(ctx.CompanyId, w.Id, date); }
            catch (DomainException ex) when (ex.Code == ErrorCodes.CostingPolicyMissing)
            {
                var next = await db.CostingPolicies.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.WarehouseId == w.Id && p.EffectiveFrom > date)
                    .OrderBy(p => p.EffectiveFrom).Select(p => (DateOnly?)p.EffectiveFrom).FirstOrDefaultAsync();
                notes.Add($"Kho {w.Code} chưa có phương pháp tính giá hiệu lực tại ngày {date:dd/MM/yyyy}" + (next is { } d ? $" (phương pháp đã khai áp dụng từ {d:dd/MM/yyyy})" : "")
                    + ": phiếu nhập lưu nháp được nhưng chưa ghi sổ được. Khai phương pháp có hiệu lực từ ngày số dư trở về trước ở Danh mục, tab Kho, vật tư; không đổi lịch sử tính giá đã có.");
            }
        }
        var total = valid.Sum(v => v.Value);
        notes.Add($"Tổng giá trị tồn đầu kỳ {VietnameseNumber(total)}: chứng từ số dư đầu kỳ (OPB) phải ghi Nợ TK {counterCode} đúng số này thay cho các TK hàng tồn kho.");
        var batch = await ImportBatchAsync(ctx, batchId, date, issues);
        if (batch is not null && !batch.NoOpening)
        {
            if (batch.ClearingAccountId is null || counter is null || counter.Id != batch.ClearingAccountId)
                issues.Add(new(0, "TK đối ứng", $"TK đối ứng phải là TK trung gian khai trong đợt {batch.Code}."));
            var declared = batch.Warehouses.Select(w => w.WarehouseId).ToHashSet();
            foreach (var v in valid.Where(v => !declared.Contains(v.Wh.Id)))
                issues.Add(new(v.Line, "Kho", $"Kho {v.Wh.Code} chưa khai trong đợt {batch.Code}; khai kho vào đợt trước khi nhập tồn."));
        }
        string RowKey((int Line, Warehouse Wh, Item Item, decimal Qty, decimal Value, string? Description, LotPick? Lot) v)
            => FormattableString.Invariant($"{v.Wh.Id}|{v.Item.Id}|{v.Lot?.Code?.ToUpperInvariant()}|{v.Qty:0.####}|{v.Value:0.####}");
        var why = Reason(reason);
        var hash = Hash(valid.Select(RowKey).Append(FormattableString.Invariant($"date|{date:yyyy-MM-dd}|{counter?.Id}")).Append($"reason|{why}"));
        async Task<ImportResult> Check()
        {
            var found = issues.ToList();
            var said = notes.ToList();
            var (live, _) = batch is null || valid.Count == 0 ? ((OpeningBatchEntry?)null, (OpeningBatchEntry?)null) : await ExistingEntryAsync(batch.Id, OpeningBatchEntry.Stock, hash);
            if (live is not null)
            {
                said.Add($"Nội dung này đã nhập vào đợt {batch!.Code} ở lần trước (phiếu {live.Documents}): gửi lại chỉ trả kết quả đã có, không tạo thêm phiếu.");
                return new ImportResult(true, valid.Count, 0, Sorted(found), said, TotalDebit: total, TotalCredit: total, Documents: live.Documents!.Split(", "), VoucherNumber: live.Documents);
            }
            var suspects = new List<string>();
            if (counter is not null && valid.Count > 0)
            {
                // Dòng của phiếu nhập tồn đầu kỳ đã có (còn hiệu lực, cùng TK trung gian) giống hệt dòng sắp nhập.
                var old = await (from l in db.StockDocumentLines.AsNoTracking()
                                 join d in db.StockDocuments.AsNoTracking() on l.DocumentId equals d.Id
                                 where d.CompanyId == ctx.CompanyId && d.Type == StockDocumentType.Receipt && d.Status != StockDocumentStatus.Cancelled && d.Status != StockDocumentStatus.Reversed
                                       && l.CounterAccountId == counter.Id && whIds.Contains(d.WarehouseId)
                                 select new { d.Number, d.WarehouseId, l.ItemId, l.Quantity, l.Amount }).ToListAsync();
                foreach (var v in valid)
                {
                    var hit = old.FirstOrDefault(o => o.WarehouseId == v.Wh.Id && o.ItemId == v.Item.Id && o.Quantity == v.Qty && (o.Amount ?? 0) == v.Value);
                    if (hit is not null) suspects.Add($"Dòng {v.Line}: {v.Item.Code} tại kho {v.Wh.Code}, {VietnameseNumber(v.Qty)} {v.Item.Unit}, {VietnameseNumber(v.Value)} giống hệt dòng của phiếu nhập tồn đầu kỳ {hit.Number}.");
                }
            }
            if (suspects.Count > 0 && why is null)
                found.Add(new(0, "Nghi nhập trùng", $"{suspects.Count} dòng giống hệt phiếu nhập tồn đầu kỳ đã có (xem danh sách nghi trùng). Nếu là cùng số tồn thì không nhập lại; "
                    + "nếu là lô bổ sung hợp lệ thì ghi lý do rồi nhập."));
            return new ImportResult(false, valid.Count, 0, Sorted(found), said, TotalDebit: total, TotalCredit: total, Suspects: suspects.Count > 0 ? suspects : null);
        }
        var result = await Check();
        if (result.Committed || !commit || result.Issues.Count > 0) return result;

        var docs = new List<string>();
        var repeat = await db.InTransactionAsync(async () =>
        {
            // Kiểm lại trong giao dịch ghi (hai phiên cùng gửi).
            var again = await Check();
            if (again.Committed || again.Issues.Count > 0) return again;
            if (batch is not null && (await ExistingEntryAsync(batch.Id, OpeningBatchEntry.Stock, hash)).Stale is { } stale) stale.ReleasedAt = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Utc);
            await WriteAsync();
            return null;
        });
        if (repeat is not null) return repeat;
        return result with { Committed = true, Documents = docs, VoucherNumber = string.Join(", ", docs) };

        async Task WriteAsync()
        {
            docs.Clear();
            foreach (var g in valid.GroupBy(v => v.Wh.Id))
            {
                var wh = g.First().Wh;
                var doc = await stock.CreateDocumentAsync(ctx, new StockDocumentInput(StockDocumentType.Receipt, wh.Id, date, date,
                    Norm(description) ?? $"Tồn kho đầu kỳ {wh.Code} ngày {date:dd/MM/yyyy}",
                    g.Select(v => new StockLineInput(v.Item.Id, v.Qty, v.Value, counter!.Id, v.Description ?? "Tồn đầu kỳ", Lots: v.Lot is { } lot ? new List<LotPick> { lot } : null)).ToList()));
                docs.Add(doc.Number);
            }
            if (batch is not null)
                db.OpeningBatchEntries.Add(new OpeningBatchEntry { Id = Ids.New(), CompanyId = ctx.CompanyId, BatchId = batch.Id, Kind = OpeningBatchEntry.Stock, ContentHash = hash,
                    Documents = string.Join(", ", docs), Reason = result.Suspects is { Count: > 0 } ? why : null, CreatedBy = ctx.UserId,
                    CreatedAt = await db.StockDocuments.Where(d => d.CompanyId == ctx.CompanyId && d.Number == docs[0]).Select(d => d.CreatedAt).FirstAsync() });
            await audit.AppendAsync(ctx.CompanyId, ctx, "import.opening_stock", "company", ctx.CompanyId.ToString(), new { date, counterCode, documents = docs, total, batch = batch?.Code, reason = result.Suspects is { Count: > 0 } ? why : null });
            await db.SaveChangesAsync();
        }
    }
}
