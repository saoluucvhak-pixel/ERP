using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Production;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

public sealed record LandedCostSourceInput(Guid JournalLineId, decimal Amount);
public sealed record LandedCostTargetInput(Guid StockDocumentId, int StockLineNo);
public sealed record LandedCostInput(DateOnly PostingDate, LandedCostBasis Basis, string Description, IReadOnlyList<LandedCostSourceInput> Sources, IReadOnlyList<LandedCostTargetInput> Targets);

/// <summary>Dòng Nợ đã ghi sổ còn tiền chưa phân bổ.</summary>
public sealed record LandedCostSourceOption(Guid JournalLineId, Guid VoucherId, string VoucherNumber, DateOnly PostingDate, string AccountCode, string? PartnerName, string Description, decimal Amount, decimal Allocated, decimal Remaining);
public sealed record LandedCostReceiptOption(Guid StockDocumentId, string Number, DateOnly PostingDate, int StockLineNo, string ItemCode, string ItemName, string Unit, string WarehouseCode, string? PartnerName, decimal Quantity, decimal Value);

public sealed record LandedCostIssuedPart(Guid AccountId, string AccountCode, Guid? PartnerId, decimal Amount, string? Note);
public sealed record LandedCostTargetPreview(int LineNo, Guid StockDocumentId, string Number, int StockLineNo, string ItemCode, string ItemName, string Unit, string WarehouseCode, decimal Quantity, decimal Value, decimal Amount,
    decimal QuantityInStock, decimal InventoryPart, IReadOnlyList<LandedCostIssuedPart> Issued, IReadOnlyList<PriceDifferenceStock> Stock);
public sealed record LandedCostPreview(Guid Id, string Number, decimal Total, decimal InventoryTotal, decimal IssuedTotal, IReadOnlyList<LandedCostTargetPreview> Targets, string Fingerprint);

/// <summary>Loại dòng báo cáo phần cước theo vật tư trả lại (ERP 22).</summary>
public enum ReturnedFreightKind
{
    /// <summary>Bảng phân bổ chưa đảo: đảo bây giờ thì phần này trừ ở nơi hàng đang nằm.</summary>
    NotReversed,
    /// <summary>Đã đảo theo cách cũ: lệnh bị trừ thừa đúng phần đã theo hàng trả lại (sai lệch đã đối chiếu).</summary>
    Confirmed,
    /// <summary>Không đối chiếu được phần đã rời lệnh với phiếu trả nào: cần kiểm tra chứng từ.</summary>
    Suspect,
}

/// <param name="OnOrder">Số đã ghi vào lệnh (dòng xuất) lúc phân bổ.</param><param name="Moved">Phần đã theo vật tư trả lại ra khỏi lệnh.</param>
/// <param name="ReversedOnOrder">Đã đảo: số đã gỡ ở lệnh (âm). Cách cũ gỡ cả <paramref name="OnOrder"/>, lệnh bị trừ thừa <paramref name="Moved"/>.</param>
/// <param name="Where">Nơi phần đã rời lệnh đang nằm (theo tồn hiện tại).</param>
public sealed record ReturnedFreightRow(Guid LandedCostId, string Number, string Status, DateOnly AllocatedOn, string? Order, string IssueNumber, int IssueLineNo, DateOnly IssueDate, string ItemCode,
    decimal OnOrder, decimal Moved, decimal? ReversedOnOrder, IReadOnlyList<string> Returns, IReadOnlyList<string> Where, ReturnedFreightKind Kind, string? Problem);

public sealed class LandedCostService(HakDbContext db, AccountingEngine engine, StockService stock, AuditService audit, IClock clock)
{
    public const string Source = "HAK.LANDED";

    /// <summary>PostgreSQL trả numeric(19,4) là 100.0000, số vừa lập trong bộ nhớ là 100. Dấu vân tay chỉ được đổi khi giá trị đổi, nên bỏ số 0 thừa ở cuối trước khi băm.</summary>
    private static readonly JsonSerializerOptions PrintJson = new() { Converters = { new PlainDecimal() } };
    private sealed class PlainDecimal : System.Text.Json.Serialization.JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDecimal();
        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) => writer.WriteNumberValue(value / 1.0000000000000000000000000000m);
    }

    // ------------------------------------------------------------------ nguồn và phiếu nhập để chọn

    /// <summary>Số dòng tối đa trả cho màn chọn nguồn chi phí và phiếu nhập. Với nguồn chi phí, đếm trên các dòng còn chọn được, không phải trên mọi dòng.</summary>
    public const int OptionLimit = 500;

    /// <summary>
    /// Các dòng Nợ đã ghi sổ của một tài khoản chi phí còn tiền chưa phân bổ và chưa là nguyên giá tài sản. Hai điều kiện này áp trước giới hạn: đọc theo lô
    /// có thứ tự ổn định đến khi đủ <see cref="OptionLimit"/> dòng chọn được hoặc hết dữ liệu.
    /// </summary>
    public async Task<IReadOnlyList<LandedCostSourceOption>> SourceOptionsAsync(SessionContext ctx, Guid accountId, DateOnly first, DateOnly last)
    {
        ctx.Require(Permissions.VoucherView);
        var query = from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id join a in db.Accounts on l.AccountId equals a.Id
                    where l.CompanyId == ctx.CompanyId && l.AccountId == accountId && l.Side == Side.Debit && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null && v.SourceSystem != Source
                          && v.PostingDate >= first && v.PostingDate <= last && a.CashKind == CashKind.None && a.OpenItemNature == OpenItemNature.None
                    orderby v.PostingDate descending, v.Number descending, l.LineNo, l.Id
                    select new { l.Id, VoucherId = v.Id, v.Number, v.PostingDate, a.Code, l.PartnerId, Text = l.Description ?? v.Description, l.Amount };
        var result = new List<LandedCostSourceOption>();
        const int batch = OptionLimit;
        for (var offset = 0; result.Count < OptionLimit; offset += batch)
        {
            var rows = await query.Skip(offset).Take(batch).ToListAsync();
            if (rows.Count == 0) break;
            var used = await UsedAsync(ctx.CompanyId, rows.Select(r => r.Id).ToList());
            var assets = await AssetLinesAsync(rows.Select(r => r.Id).ToList());
            var open = rows.Where(r => !assets.Contains(r.Id) && r.Amount - used.GetValueOrDefault(r.Id) > 0).ToList();
            var names = await PartnerNamesAsync(open.Select(r => r.PartnerId));
            result.AddRange(open.Select(r => new LandedCostSourceOption(r.Id, r.VoucherId, r.Number, r.PostingDate, r.Code, r.PartnerId is { } p ? names.GetValueOrDefault(p) : null, r.Text, r.Amount,
                used.GetValueOrDefault(r.Id), r.Amount - used.GetValueOrDefault(r.Id))));
            if (rows.Count < batch) break;
        }
        return result.Count > OptionLimit ? result.GetRange(0, OptionLimit) : result;
    }

    /// <summary>Dòng phiếu nhập mua đã ghi sổ. Không đưa vào: phiếu hàng bán trả lại, thành phẩm sản xuất, tồn đầu kỳ (không có nhà cung cấp).</summary>
    public async Task<IReadOnlyList<LandedCostReceiptOption>> ReceiptOptionsAsync(SessionContext ctx, DateOnly first, DateOnly last)
    {
        ctx.Require(Permissions.VoucherView);
        var rows = await PurchaseLines(ctx.CompanyId).Where(x => x.Doc.PostingDate >= first && x.Doc.PostingDate <= last)
            .OrderByDescending(x => x.Doc.PostingDate).ThenByDescending(x => x.Doc.Number).ThenBy(x => x.Line.LineNo).ThenBy(x => x.Line.Id).Take(OptionLimit).ToListAsync();
        var values = await ValuesAsync(ctx.CompanyId, rows);
        var names = await PartnerNamesAsync(rows.Select(r => r.Doc.PartnerId));
        return rows.Select(r => new LandedCostReceiptOption(r.Doc.Id, r.Doc.Number, r.Doc.PostingDate, r.Line.LineNo, r.Item.Code, r.Item.Name, r.Item.Unit, r.Warehouse.Code, r.Doc.PartnerId is { } p ? names.GetValueOrDefault(p) : null, r.Line.Quantity, values[r.Line.Id])).ToList();
    }

    public async Task<IReadOnlyList<LandedCost>> ListAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.VoucherView);
        return await db.LandedCosts.AsNoTracking().Include(x => x.Sources).Include(x => x.Targets).AsSplitQuery().Where(x => x.CompanyId == ctx.CompanyId).OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Number).Take(ListLimits.Rows).ToListAsync();
    }

    // ------------------------------------------------------------------ ERP 22: báo cáo chỉ đọc

    /// <summary>
    /// ERP 22, nhóm 3: bảng phân bổ đã ghi sổ hoặc đã đảo mà phần cước đã vào lệnh (dở dang) rồi theo vật tư lệnh trả lại kho sau lần phân bổ, kể cả khi hàng trả lại không còn tồn.
    /// Đã đảo theo cách cũ (gỡ cả ở lệnh) là sai lệch đã đối chiếu: lệnh bị trừ thừa đúng phần đã theo hàng trả lại, nơi hàng đang nằm còn giữ phần đó. Chưa đảo: đảo bây giờ sẽ chia
    /// theo nơi nhận. Không đối chiếu được phiếu trả thì là nghi vấn, nêu chứng từ cần kiểm tra. Cần quyền xem báo cáo (có giá trị). Không ghi gì.
    /// </summary>
    public async Task<IReadOnlyList<ReturnedFreightRow>> ReturnedAfterAllocationAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var docs = await db.LandedCosts.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && (x.Status == LandedCostStatus.Posted || x.Status == LandedCostStatus.Reversed))
            .OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Number).Take(ListLimits.Rows).ToListAsync();
        var withIssued = await db.IssueCostAdjustments.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).Select(a => a.SourceId).Distinct().ToListAsync();
        var rows = new List<ReturnedFreightRow>();
        foreach (var doc in docs.Where(d => withIssued.Contains(d.Id)))
        {
            foreach (var p in await stock.ReturnedIssueCostReportAsync(ctx.CompanyId, doc.Id, asOf))
            {
                var moved = p.Booked - p.Keep;
                // Đã đảo đúng cách mới (chỉ gỡ phần lệnh còn giữ) thì không còn gì lệch.
                if (p.Problem is null && p.ReversedOnOrder is { } r && r == -p.Keep) continue;
                var kind = p.Problem is not null ? ReturnedFreightKind.Suspect : p.ReversedOnOrder is null ? ReturnedFreightKind.NotReversed : ReturnedFreightKind.Confirmed;
                var issueDoc = await db.StockDocuments.AsNoTracking().Where(d => d.Id == p.First.IssueDocumentId).Select(d => new { d.Number, d.PostingDate }).FirstAsync();
                var item = await db.Items.AsNoTracking().Where(i => i.Id == p.First.ItemId).Select(i => i.Code).FirstAsync();
                var backIds = p.Returns.Select(x => x.Return.DocumentId).Distinct().ToList();
                var backs = await db.StockDocuments.AsNoTracking().Where(d => backIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => $"{d.Number} ({d.PostingDate.Vn()})");
                var issuedIds = p.Returns.SelectMany(x => x.Issued).Select(x => x.Movement.DocumentId).Distinct().ToList();
                var issued = await db.StockDocuments.AsNoTracking().Where(d => issuedIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Number);
                var where = new List<string>();
                var inStock = p.Returns.SelectMany(x => x.Held).Sum(x => x.Value);
                if (inStock != 0) where.Add($"còn trong kho {inStock.Vn()}");
                foreach (var g in p.Returns.SelectMany(x => x.Issued).GroupBy(x => x.Movement.DocumentId)) where.Add($"phiếu xuất {issued[g.Key]} {g.Sum(x => x.Amount).Vn()}");
                var rest = p.Returns.Sum(x => x.Rest);
                if (rest != 0) where.Add($"không theo được tới dòng xuất (giá vốn) {rest.Vn()}");
                rows.Add(new ReturnedFreightRow(doc.Id, doc.Number, doc.Status.ToString(), p.BookedOn, p.FromNote, issueDoc.Number, p.First.IssueLineNo, issueDoc.PostingDate, item,
                    p.Booked, moved, p.ReversedOnOrder, p.Returns.Select(x => backs[x.Return.DocumentId]).Distinct().ToList(), where, kind, p.Problem));
            }
        }
        return rows;
    }

    // ------------------------------------------------------------------ nháp

    public async Task<LandedCost> SaveDraftAsync(SessionContext ctx, LandedCostInput input, Guid? id = null, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            LandedCost doc;
            if (id is { } existing)
            {
                doc = await LoadAsync(ctx, existing);
                RowVersionCheck.Require(expectedRowVersion, doc.RowVersion, $"Bảng phân bổ {doc.Number}");
                RequireStatus(doc, LandedCostStatus.Draft, "Chỉ sửa được bản nháp; bản đã ghi sổ thì đảo rồi lập bản mới.");
                await CheckAsync(ctx.CompanyId, input);
                if (await YearOfAsync(ctx.CompanyId, doc.PostingDate) != await YearOfAsync(ctx.CompanyId, input.PostingDate)) throw new DomainException(ErrorCodes.ValidationFailed, "Không chuyển bảng phân bổ sang năm tài chính khác (số chứng từ theo năm).");
                db.LandedCostSources.RemoveRange(doc.Sources); db.LandedCostTargets.RemoveRange(doc.Targets);
                await db.SaveChangesAsync();
                doc.Sources = []; doc.Targets = [];
                doc.CreatedBy = ctx.UserId;   // người sửa thành người lập: không tự ghi sổ bản mình vừa sửa
                doc.RowVersion++;
            }
            else
            {
                await CheckAsync(ctx.CompanyId, input);
                doc = new LandedCost { Id = Ids.New(), CompanyId = ctx.CompanyId, Number = await Numbering.NextAsync(db, ctx.CompanyId, input.PostingDate, "PBCP"), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1 };
                db.LandedCosts.Add(doc);
            }
            doc.PostingDate = input.PostingDate; doc.Basis = input.Basis; doc.Description = input.Description.Trim();
            db.LandedCostSources.AddRange(input.Sources.Select((s, i) => new LandedCostSource { Id = Ids.New(), CompanyId = ctx.CompanyId, LandedCostId = doc.Id, LineNo = i + 1, JournalLineId = s.JournalLineId, Amount = s.Amount }));
            db.LandedCostTargets.AddRange(input.Targets.Select((t, i) => new LandedCostTarget { Id = Ids.New(), CompanyId = ctx.CompanyId, LandedCostId = doc.Id, LineNo = i + 1, StockDocumentId = t.StockDocumentId, StockLineNo = t.StockLineNo }));
            await audit.AppendAsync(ctx.CompanyId, ctx, id is null ? "landed_cost.create" : "landed_cost.update", "landed_cost", doc.Id.ToString(), new { doc.Number, input }, doc.RowVersion);
            await db.SaveChangesAsync();
            return doc;
        });
    }

    public async Task<LandedCost> CancelAsync(SessionContext ctx, Guid id, string reason, long expectedRowVersion)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy.");
        return await db.InTransactionAsync(async () =>
        {
            var doc = await LoadAsync(ctx, id);
            RowVersionCheck.Require(expectedRowVersion, doc.RowVersion, $"Bảng phân bổ {doc.Number}");
            RequireStatus(doc, LandedCostStatus.Draft, "Chỉ hủy được bản nháp; bản đã ghi sổ thì đảo.");
            doc.Status = LandedCostStatus.Cancelled; doc.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "landed_cost.cancel", "landed_cost", doc.Id.ToString(), new { doc.Number, reason }, doc.RowVersion);
            await db.SaveChangesAsync();
            return doc;
        });
    }

    // ------------------------------------------------------------------ xem trước, ghi sổ, đảo

    public async Task<LandedCostPreview> PreviewAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.VoucherView);
        var doc = await LoadAsync(ctx, id, track: false);
        RequireStatus(doc, LandedCostStatus.Draft, "Chỉ xem trước được bản nháp.");
        return await ComputeAsync(ctx.CompanyId, doc);
    }

    /// <param name="fingerprint">Dấu của bảng đã xem: tồn kho, chi phí nguồn hoặc tài khoản nhận đã đổi thì từ chối để xem lại.</param>
    public async Task<LandedCost> PostAsync(SessionContext ctx, Guid id, string fingerprint, long expectedRowVersion)
    {
        ctx.Require(Permissions.VoucherPost);
        return await db.InTransactionAsync(async () =>
        {
            var doc = await LoadAsync(ctx, id);
            RowVersionCheck.Require(expectedRowVersion, doc.RowVersion, $"Bảng phân bổ {doc.Number}");
            RequireStatus(doc, LandedCostStatus.Draft, $"Bảng phân bổ {doc.Number} không còn là nháp.");
            if (doc.CreatedBy == ctx.UserId && await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.RequireDistinctApprover).FirstAsync())
                throw new DomainException(ErrorCodes.SodViolation, "Người lập bảng phân bổ không được tự ghi sổ.");
            var p = await ComputeAsync(ctx.CompanyId, doc);
            if (p.Fingerprint != fingerprint)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, "Tồn kho, chi phí hoặc tài khoản nhận đã đổi sau khi xem trước; xem lại bảng chia rồi mới ghi sổ.");

            var gl = new List<VoucherLineInput>();
            var (cogs, _) = await CogsAsync(ctx.CompanyId);
            var ids = p.Targets.Select(t => t.StockDocumentId).ToList();
            var inventory = (await (from l in db.StockDocumentLines.AsNoTracking() join i in db.Items on l.ItemId equals i.Id where ids.Contains(l.DocumentId) select new { l.DocumentId, l.LineNo, i.InventoryAccountId }).ToListAsync())
                .ToDictionary(x => (x.DocumentId, x.LineNo), x => x.InventoryAccountId ?? throw new DomainException(ErrorCodes.ValidationFailed, "Vật tư chưa có tài khoản tồn kho."));
            foreach (var t in p.Targets)
            {
                var accountOf = await IssuedAccountsAsync(ctx.CompanyId, t.StockDocumentId, t.StockLineNo, doc.PostingDate, cogs);
                var split = await stock.AdjustReceiptValueAsync(ctx, t.StockDocumentId, t.StockLineNo, t.Amount, doc.PostingDate, doc.Id, $"Phân bổ chi phí mua {doc.Number}",
                    accountOf, t.Issued.GroupBy(x => x.AccountId).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount)));
                if (split.InStockPart != t.InventoryPart) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Tồn kho đã đổi trong lúc ghi sổ; xem lại bảng chia.");
                if (t.InventoryPart != 0) gl.Add(new(inventory[(t.StockDocumentId, t.StockLineNo)], Side.Debit, t.InventoryPart, Description: $"{doc.Number}: {t.ItemCode} còn tồn, phiếu {t.Number}"));
                gl.AddRange(t.Issued.Select(x => new VoucherLineInput(x.AccountId, Side.Debit, x.Amount, x.PartnerId, Description: $"{doc.Number}: {t.ItemCode} đã xuất, phiếu {t.Number}")));
                var row = doc.Targets.Single(x => x.LineNo == t.LineNo);
                (row.Amount, row.InventoryPart, row.QuantityInStock) = (t.Amount, t.InventoryPart, t.QuantityInStock);
            }
            var lineIds = doc.Sources.Select(s => s.JournalLineId).ToList();
            var from = await db.JournalLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id);
            gl.AddRange(doc.Sources.GroupBy(s => (from[s.JournalLineId].AccountId, from[s.JournalLineId].PartnerId))
                .Select(g => new VoucherLineInput(g.Key.AccountId, Side.Credit, g.Sum(x => x.Amount), g.Key.PartnerId, Description: $"{doc.Number}: chi phí mua đã phân bổ")));
            await db.SaveChangesAsync();   // số tiền của từng dòng phải nằm trong CSDL trước khi bảng chuyển sang trạng thái bất biến

            var v = await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.InventoryCosting, doc.PostingDate, doc.PostingDate, $"{doc.Description} ({doc.Number})", gl, SourceSystem: Source, SourceId: doc.Id.ToString()));
            doc.VoucherId = v.Id; doc.Status = LandedCostStatus.Posted; doc.PostedBy = ctx.UserId; doc.PostedAt = clock.UtcNow; doc.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "landed_cost.post", "landed_cost", doc.Id.ToString(), new { doc.Number, voucher = v.Number, p.Total, p.InventoryTotal, p.IssuedTotal, p.Targets }, doc.RowVersion);
            await db.SaveChangesAsync();
            return doc;
        });
    }

    /// <summary>Đảo: bút toán đảo, gỡ phần còn trong tồn kho; phần đã theo hàng xuất sau lần phân bổ chuyển từ tồn kho sang nơi nhận (lệnh đang chạy, phiếu sửa chữa đang mở) hoặc giá vốn (cùng quy tắc với đảo hóa đơn mua).</summary>
    public async Task<LandedCost> ReverseAsync(SessionContext ctx, Guid id, DateOnly reversalDate, string reason, long expectedRowVersion)
    {
        ctx.Require(Permissions.VoucherReverse);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do đảo.");
        return await db.InTransactionAsync(async () =>
        {
            var doc = await LoadAsync(ctx, id);
            RowVersionCheck.Require(expectedRowVersion, doc.RowVersion, $"Bảng phân bổ {doc.Number}");
            RequireStatus(doc, LandedCostStatus.Posted, "Chỉ đảo được bảng phân bổ đã ghi sổ.");
            // Phần đã vào dở dang của lệnh nay đã hoàn thành, đóng, của kỳ giá thành đã chốt, hoặc chi phí của phiếu sửa chữa đã đóng: chặn đảo (chị chọn 30/12/2026, cùng quy tắc PR 221).
            // Không có chức năng mở lại lệnh: muốn sửa thì lập chứng từ điều chỉnh.
            await stock.RequireNoLockedWipAsync(ctx.CompanyId, doc.Id, $"Bảng phân bổ chi phí mua {doc.Number}");
            // L8 (chị chốt 31/12/2026): phần đã theo vật tư xuất cho lệnh đang chạy, phiếu sửa chữa đang mở ghi Có đúng nơi nhận; lệnh đã hoàn thành, phiếu đã đóng, kỳ giá thành đã chốt thì chặn.
            var shifts = await stock.ReverseValueAdjustmentsAsync(ctx, doc.Id, reversalDate, $"Đảo phân bổ chi phí mua {doc.Number}", $"Bảng phân bổ chi phí mua {doc.Number}");
            var lines = shifts.Any(s => s.Amount != 0) ? await stock.RepriceShiftLinesAsync(shifts, (await CogsAsync(ctx.CompanyId)).Id, $"Đảo {doc.Number}") : new List<VoucherLineInput>();
            if (lines.Count > 0)
                await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.InventoryCosting, reversalDate, reversalDate, $"Tính lại giá vốn khi đảo phân bổ {doc.Number}", lines, SourceSystem: Source, SourceId: doc.Id + ":reprice"));
            await engine.ReverseCoreAsync(ctx, doc.VoucherId!.Value, reversalDate, $"Đảo phân bổ chi phí mua {doc.Number}: {reason}", allowModuleOwned: true);
            doc.Status = LandedCostStatus.Reversed; doc.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "landed_cost.reverse", "landed_cost", doc.Id.ToString(), new { doc.Number, reversalDate, reason }, doc.RowVersion);
            await db.SaveChangesAsync();
            return doc;
        });
    }

    // ------------------------------------------------------------------ chặn đảo chứng từ liên quan

    /// <summary>Chứng từ chi phí đã được phân bổ vào giá hàng: đảo thì tồn kho giữ một khoản chi phí không còn trong sổ.</summary>
    internal static async Task CheckNotAllocatedAsync(HakDbContext db, Voucher voucher)
    {
        var numbers = await (from s in db.LandedCostSources join c in db.LandedCosts on s.LandedCostId equals c.Id join l in db.JournalLines on s.JournalLineId equals l.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id
                             where e.VoucherId == voucher.Id && c.Status == LandedCostStatus.Posted select c.Number).Distinct().OrderBy(n => n).ToListAsync();
        if (numbers.Count > 0) throw Blocked($"Chi phí trên chứng từ {voucher.Number} đã phân bổ vào giá hàng", numbers);
    }

    /// <summary>Phiếu nhập (hoặc hóa đơn mua của phiếu) đã nhận chi phí phân bổ.</summary>
    internal static async Task CheckReceiptsAsync(HakDbContext db, IReadOnlyList<Guid> receiptIds, string what)
    {
        var numbers = await (from t in db.LandedCostTargets join c in db.LandedCosts on t.LandedCostId equals c.Id where receiptIds.Contains(t.StockDocumentId) && c.Status == LandedCostStatus.Posted select c.Number).Distinct().OrderBy(n => n).ToListAsync();
        if (numbers.Count > 0) throw Blocked($"{what} đã nhận chi phí mua phân bổ", numbers);
    }

    /// <summary>Phần tiền của từng dòng sổ cái đã đem phân bổ vào giá hàng (bản đã ghi sổ) hoặc vào lịch phân bổ nhiều kỳ.</summary>
    internal static async Task<Dictionary<Guid, decimal>> AllocatedAsync(HakDbContext db, IReadOnlyList<Guid> journalLineIds, Guid? except = null)
    {
        var used = await Hak.Application.Management.DeferredScheduleService.UsedAsync(db, journalLineIds);
        foreach (var g in (await (from s in db.LandedCostSources.AsNoTracking() join c in db.LandedCosts on s.LandedCostId equals c.Id where journalLineIds.Contains(s.JournalLineId) && c.Status == LandedCostStatus.Posted && c.Id != except
                   select new { s.JournalLineId, s.Amount }).ToListAsync()).GroupBy(x => x.JournalLineId)) used[g.Key] = used.GetValueOrDefault(g.Key) + g.Sum(x => x.Amount);
        return used;
    }

    private static DomainException Blocked(string what, List<string> numbers)
        => new(ErrorCodes.InvalidStateTransition, $"{what} ở {string.Join(", ", numbers)}. Đảo bảng phân bổ này trước (Kho, mục Chi phí mua).");

    // ------------------------------------------------------------------ helpers

    private sealed class ReceiptLine
    {
        public required StockDocument Doc { get; init; }
        public required StockDocumentLine Line { get; init; }
        public required Item Item { get; init; }
        public required Warehouse Warehouse { get; init; }
    }

    private IQueryable<ReceiptLine> PurchaseLines(Guid companyId)
        => from l in db.StockDocumentLines.AsNoTracking() join d in db.StockDocuments.AsNoTracking() on l.DocumentId equals d.Id join i in db.Items.AsNoTracking() on l.ItemId equals i.Id join w in db.Warehouses.AsNoTracking() on d.WarehouseId equals w.Id
           where d.CompanyId == companyId && d.Type == StockDocumentType.Receipt && d.Status == StockDocumentStatus.Posted && d.ReversesDocumentId == null && d.PartnerId != null && l.SourceInvoiceId == null
           select new ReceiptLine { Doc = d, Line = l, Item = i, Warehouse = w };

    private async Task<LandedCostPreview> ComputeAsync(Guid companyId, LandedCost doc)
    {
        await CheckAsync(companyId, new LandedCostInput(doc.PostingDate, doc.Basis, doc.Description, doc.Sources.OrderBy(s => s.LineNo).Select(s => new LandedCostSourceInput(s.JournalLineId, s.Amount)).ToList(),
            doc.Targets.OrderBy(t => t.LineNo).Select(t => new LandedCostTargetInput(t.StockDocumentId, t.StockLineNo)).ToList()), doc.Id);
        var docIds = doc.Targets.Select(t => t.StockDocumentId).Distinct().ToList();
        var found = (await PurchaseLines(companyId).Where(x => docIds.Contains(x.Doc.Id)).ToListAsync()).ToDictionary(x => (x.Doc.Id, x.Line.LineNo));
        var rows = doc.Targets.OrderBy(t => t.LineNo).Select(t => (Target: t, Row: found[(t.StockDocumentId, t.StockLineNo)])).ToList();
        var values = await ValuesAsync(companyId, rows.Select(r => r.Row).ToList());
        var dp = await (from c in db.Companies join x in db.Currencies on c.FunctionalCurrency equals x.Code where c.Id == companyId select x.DecimalPlaces).FirstAsync();
        var total = doc.Sources.Sum(s => s.Amount);
        var weights = rows.Select(r => doc.Basis == LandedCostBasis.Quantity ? r.Row.Line.Quantity : values[r.Row.Line.Id]).ToList();
        if (weights.Sum() <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Các dòng phiếu nhập đã chọn không có giá trị để chia; chọn chia theo số lượng.");
        var shares = ProductionCostService.Spread(total, weights, dp);
        var (cogs, _) = await CogsAsync(companyId);
        var result = new List<LandedCostTargetPreview>();
        foreach (var ((t, r), i) in rows.Select((x, i) => (x, i)))
        {
            var split = await stock.PriceDifferenceSplitAsync(companyId, t.StockDocumentId, t.StockLineNo, shares[i], doc.PostingDate);
            var issued = split.IssuedPart == 0 ? [] : await IssuedAsync(companyId, split, doc.PostingDate, dp, cogs);
            result.Add(new(t.LineNo, t.StockDocumentId, r.Doc.Number, t.StockLineNo, r.Item.Code, r.Item.Name, r.Item.Unit, r.Warehouse.Code, r.Line.Quantity, values[r.Line.Id], shares[i], split.QuantityInStock, split.InStockPart, issued, split.Stock));
        }
        var print = JsonSerializer.Serialize(new { doc.RowVersion, doc.PostingDate, doc.Basis, sources = doc.Sources.OrderBy(s => s.LineNo).Select(s => new { s.JournalLineId, s.Amount }), result }, PrintJson);
        return new LandedCostPreview(doc.Id, doc.Number, total, result.Sum(x => x.InventoryPart), result.Sum(x => x.Amount - x.InventoryPart), result, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(print))));
    }

    /// <summary>
    /// Phần thuộc hàng đã xuất đi theo tài khoản đã nhận hàng trên phiếu xuất (giá vốn, chi phí, dở dang). Hàng chuyển kho thì theo tiếp ở kho nhận. Vào giá vốn khi hàng trả lại nhà cung cấp
    /// hoặc đã vào lệnh sản xuất, kỳ giá thành đã chốt: các nơi đó không nhận thêm chi phí được nữa.
    /// </summary>
    private async Task<IReadOnlyList<LandedCostIssuedPart>> IssuedAsync(Guid companyId, StockService.PriceDifferenceSplit split, DateOnly date, int dp, Guid cogs)
    {
        var used = await stock.IssuedFromAsync(companyId, split.ReceiptMovementId, date);
        if (used.Sum(u => u.Quantity) == 0) used = [];
        var to = await DestinationsAsync(companyId, used.Select(u => u.Movement).ToList(), cogs, date);
        var groups = used.GroupBy(u => to[u.Movement.Id]).Select(g => (g.Key, Quantity: g.Sum(x => x.Quantity))).Where(g => g.Quantity > 0).ToList();
        if (groups.Count == 0) groups = [((cogs, null, null), 1)];
        var accountIds = groups.Select(g => g.Key.Account).ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var parts = ProductionCostService.Spread(split.IssuedPart, groups.Select(g => g.Quantity).ToList(), dp);
        return groups.Select((g, i) => new LandedCostIssuedPart(g.Key.Account, accounts[g.Key.Account].Code, accounts[g.Key.Account].RequiresPartner ? g.Key.Partner : null, parts[i], g.Key.Note))
            .Where(x => x.Amount != 0).OrderBy(x => x.AccountCode, StringComparer.Ordinal).ThenBy(x => x.Note, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Nơi nhận phần chi phí của từng dòng xuất: tài khoản đã nhận hàng trên phiếu xuất; giá vốn khi hàng đã trả nhà cung cấp, lệnh sản xuất đã hoàn thành, phiếu sửa chữa đã đóng,
    /// kỳ giá thành đã chốt (theo ngày xuất hoặc ngày bảng phân bổ), hàng gửi đại lý (ghi chú nêu lý do để người ghi sổ biết). Cùng quy tắc với <see cref="StockService.IssueTargetsAsync"/>,
    /// không gồm ngoại lệ tài sản như trước.
    /// </summary>
    private async Task<Dictionary<Guid, (Guid Account, Guid? Partner, string? Note)>> DestinationsAsync(Guid companyId, IReadOnlyList<StockMovement> moves, Guid cogs, DateOnly date)
        => (await stock.IssueTargetsAsync(companyId, moves, cogs, date, assets: false)).ToDictionary(x => x.Key, x => (x.Value.Account, x.Value.Partner, x.Value.Note));

    /// <summary>Tài khoản đã nhận phần chi phí của từng dòng xuất lúc ghi sổ, cùng cách chia với bảng xem trước, để lệnh sản xuất, phiếu sửa chữa cộng đúng phần đã vào tài khoản của mình.</summary>
    private async Task<Func<StockMovement, Guid?>> IssuedAccountsAsync(Guid companyId, Guid receiptDocumentId, int lineNo, DateOnly date, Guid cogs)
    {
        var mv = await db.StockMovements.AsNoTracking().SingleAsync(m => m.CompanyId == companyId && m.DocumentId == receiptDocumentId && m.LineNo == lineNo && m.Quantity > 0);
        var used = await stock.IssuedFromAsync(companyId, mv.Id, date);
        var to = await DestinationsAsync(companyId, used.Select(u => u.Movement).ToList(), cogs, date);
        return m => to.TryGetValue(m.Id, out var d) ? d.Account : cogs;
    }

    /// <summary>Giá trị hàng của dòng phiếu nhập trước chi phí mua: phần đã có hóa đơn theo tiền hàng trên hóa đơn, phần chưa có theo giá phiếu nhập.</summary>
    private async Task<Dictionary<Guid, decimal>> ValuesAsync(Guid companyId, IReadOnlyList<ReceiptLine> rows)
    {
        var ids = rows.Select(r => r.Doc.Id).Distinct().ToList();
        var invoiced = (await (from l in db.CommercialInvoiceLines.AsNoTracking() join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                               where i.CompanyId == companyId && i.Kind == InvoiceKind.Purchase && i.Purpose == InvoicePurpose.Normal && i.Status == InvoiceStatus.Posted && l.StockDocumentId != null && ids.Contains(l.StockDocumentId.Value)
                               select new { l.StockDocumentId, l.StockLineNo, l.ReceiptValue, l.FunctionalAmount, l.AdvanceDifference }).ToListAsync()).ToLookup(x => (x.StockDocumentId!.Value, x.StockLineNo!.Value));
        return rows.ToDictionary(r => r.Line.Id, r => (r.Line.Amount ?? 0) + invoiced[(r.Doc.Id, r.Line.LineNo)].Sum(x => x.FunctionalAmount + (x.AdvanceDifference ?? 0) - (x.ReceiptValue ?? r.Line.Amount ?? 0)));
    }

    private async Task CheckAsync(Guid companyId, LandedCostInput input, Guid? self = null)
    {
        if (!Enum.IsDefined(input.Basis)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn cách chia: theo giá trị hoặc theo số lượng.");
        if (string.IsNullOrWhiteSpace(input.Description) || input.Description.Trim().Length > 500) throw new DomainException(ErrorCodes.ValidationFailed, "Diễn giải bắt buộc, tối đa 500 ký tự.");
        if (input.Sources.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Chưa chọn chi phí để phân bổ.");
        if (input.Targets.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Chưa chọn dòng phiếu nhập nhận chi phí.");
        if (input.Sources.DistinctBy(s => s.JournalLineId).Count() != input.Sources.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Một dòng chi phí chỉ chọn một lần.");
        if (input.Targets.Distinct().Count() != input.Targets.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Một dòng phiếu nhập chỉ chọn một lần.");
        var dp = await (from c in db.Companies join x in db.Currencies on c.FunctionalCurrency equals x.Code where c.Id == companyId select x.DecimalPlaces).FirstAsync();

        var lineIds = input.Sources.Select(s => s.JournalLineId).ToList();
        var lines = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id join a in db.Accounts on l.AccountId equals a.Id
                           where l.CompanyId == companyId && lineIds.Contains(l.Id)
                           select new { l.Id, l.Side, l.Amount, v.Number, v.Status, v.PostingDate, v.ReversesVoucherId, v.SourceSystem, a.Code, a.CashKind, a.OpenItemNature }).ToDictionaryAsync(x => x.Id);
        var used = await UsedAsync(companyId, lineIds, self);
        var assets = await AssetLinesAsync(lineIds);
        foreach (var s in input.Sources)
        {
            if (!lines.TryGetValue(s.JournalLineId, out var l)) throw new DomainException(ErrorCodes.NotFound, "Dòng chi phí không tồn tại.");
            if (l.Status != VoucherStatus.Posted || l.ReversesVoucherId is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {l.Number} chưa ghi sổ hoặc đã đảo.");
            if (l.Side != Side.Debit || l.CashKind != CashKind.None || l.OpenItemNature != OpenItemNature.None || l.SourceSystem == Source) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng tài khoản {l.Code} của {l.Number} không phải chi phí mua (cần dòng ghi Nợ, không phải tiền hay công nợ).");
            if (assets.Contains(l.Id)) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng của {l.Number} đã là nguyên giá của thẻ tài sản.");
            if (l.PostingDate > input.PostingDate) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày phân bổ không được trước ngày của chứng từ chi phí {l.Number} ({l.PostingDate.Vn()}).");
            if (s.Amount <= 0 || !MoneyMath.HasAtMostDecimals(s.Amount, dp)) throw new DomainException(ErrorCodes.AmountNotPositive, $"Số tiền phân bổ của {l.Number} phải lớn hơn 0, tối đa {dp} chữ số lẻ.");
            var left = l.Amount - used.GetValueOrDefault(l.Id);
            if (s.Amount > left) throw new DomainException(ErrorCodes.ValidationFailed, $"{l.Number}: phân bổ {s.Amount.Vn()} vượt số còn lại {left.Vn()}.");
        }

        var docIds = input.Targets.Select(t => t.StockDocumentId).Distinct().ToList();
        var receipts = (await PurchaseLines(companyId).Where(x => docIds.Contains(x.Doc.Id)).ToListAsync()).ToDictionary(x => (x.Doc.Id, x.Line.LineNo));
        foreach (var t in input.Targets)
        {
            if (!receipts.TryGetValue((t.StockDocumentId, t.StockLineNo), out var r)) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ phân bổ vào dòng phiếu nhập mua đã ghi sổ, có nhà cung cấp, chưa đảo.");
            if (r.Doc.PostingDate > input.PostingDate) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày phân bổ không được trước ngày phiếu nhập {r.Doc.Number} ({r.Doc.PostingDate.Vn()}).");
        }
        var units = input.Targets.Select(t => receipts[(t.StockDocumentId, t.StockLineNo)].Item.Unit.Trim().ToUpperInvariant()).Distinct().ToList();
        if (input.Basis == LandedCostBasis.Quantity && units.Count > 1)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Chia theo số lượng cần cùng đơn vị tính; đang có {string.Join(", ", units)}. Chọn chia theo giá trị hoặc tách thành nhiều bảng.");
    }

    private Task<Dictionary<Guid, decimal>> UsedAsync(Guid companyId, IReadOnlyList<Guid> lineIds, Guid? except = null) => AllocatedAsync(db, lineIds, except);

    private async Task<HashSet<Guid>> AssetLinesAsync(IReadOnlyList<Guid> lineIds)
        => (await AssetService.CapitalizedAsync(db, lineIds)).Keys.ToHashSet();

    private async Task<Dictionary<Guid, string>> PartnerNamesAsync(IEnumerable<Guid?> ids)
    {
        var want = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        return await db.BusinessPartners.AsNoTracking().Where(p => want.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => $"{p.Code} – {p.Name}");
    }

    private async Task<(Guid Id, string Code)> CogsAsync(Guid companyId)
    {
        var a = await (from m in db.AccountRoleMappings.AsNoTracking() join x in db.Accounts on m.AccountId equals x.Id where m.CompanyId == companyId && m.RoleCode == "COGS" select new { x.Id, x.Code }).FirstOrDefaultAsync()
                ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa ánh xạ vai trò tài khoản COGS.");
        return (a.Id, a.Code);
    }

    private async Task<Guid> YearOfAsync(Guid companyId, DateOnly date)
        => await db.FiscalYears.AsNoTracking().Where(f => f.CompanyId == companyId && f.StartDate <= date && f.EndDate >= date).Select(f => (Guid?)f.Id).FirstOrDefaultAsync()
           ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa ngày {date.Vn()}.");

    private async Task<LandedCost> LoadAsync(SessionContext ctx, Guid id, bool track = true)
        => await (track ? db.LandedCosts : db.LandedCosts.AsNoTracking()).Include(x => x.Sources).Include(x => x.Targets).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
           ?? throw new DomainException(ErrorCodes.NotFound, "Bảng phân bổ chi phí mua không tồn tại.");

    private static void RequireStatus(LandedCost doc, LandedCostStatus status, string message)
    { if (doc.Status != status) throw new DomainException(ErrorCodes.InvalidStateTransition, message); }
}
