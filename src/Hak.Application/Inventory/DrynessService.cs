using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

public sealed record MeasurementInput(Guid DocumentId, int LineNo, decimal DrynessPercent, EvidenceType EvidenceType, string EvidenceNo,
    DateOnly EvidenceDate, string? EvidenceIssuer = null, decimal? MeasuredMt = null, string? Note = null);

public sealed record DrynessSummaryRow(Guid WarehouseId, string WarehouseCode, Guid ItemId, string ItemCode,
    decimal OpeningMt, decimal OpeningBdmt, decimal InMt, decimal InBdmt, decimal OutMt, decimal OutBdmt, decimal ClosingMt, decimal ClosingBdmt,
    decimal UnmeasuredInMt, decimal UnmeasuredOutMt,
    decimal EstimatedInBdmt = 0, decimal EstimatedOutBdmt = 0, decimal EstimatedClosingBdmt = 0, decimal? ClosingDrynessPercent = null);

public sealed record DailyRateView(Guid Id, Guid ItemId, string ItemCode, DateOnly Date, decimal DrynessPercent, string? Note);

public sealed record PendingMeasurement(Guid DocumentId, string DocumentNumber, StockDocumentType Type, DateOnly PostingDate, int LineNo,
    Guid ItemId, string ItemCode, decimal Quantity, MeasurementKind ExpectedKind);

public sealed record MeasurementView(Guid Id, Guid DocumentId, string DocumentNumber, int LineNo, MeasurementKind Kind, decimal MeasuredMt, decimal LineMt,
    decimal DrynessPercent, decimal Bdmt, string MethodCode, EvidenceType EvidenceType, string EvidenceNo, string? EvidenceIssuer, DateOnly EvidenceDate,
    DateTime CreatedAt, DateTime? SupersededAt, string? SupersedeReason);

/// <summary>
/// Wood-chip MT/BDMT tracking (master prompt §15). BDMT = MT × dryness% / 100 under an approved method.
/// Measurements are recorded per stock-document line, may arrive after posting (ship certificates come later),
/// are never edited (superseded with a reason) and have no automatic GL effect: BDMT differences are reported,
/// not booked as exchange differences or gains.
/// </summary>
public sealed class DrynessService(HakDbContext db, AuditService audit, IClock clock)
{
    public async Task<DrynessMethod> CreateMethodAsync(SessionContext ctx, string code, string description, int drynessDecimals, int bdmtDecimals,
        DateOnly effectiveFrom, string approvalNote)
    {
        ctx.Require(Permissions.ConfigManage);
        if (string.IsNullOrWhiteSpace(approvalNote)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi căn cứ phê duyệt phương pháp quy đổi.");
        if (drynessDecimals is < 0 or > 4 || bdmtDecimals is < 0 or > 4) throw new DomainException(ErrorCodes.ValidationFailed, "Số chữ số thập phân từ 0 đến 4.");
        return await db.InTransactionAsync(async () =>
        {
            if (await db.DrynessMethods.AnyAsync(m => m.CompanyId == ctx.CompanyId && m.Code == code))
                throw new DomainException(ErrorCodes.DuplicateCode, $"Phương pháp {code} đã tồn tại.");
            var m = new DrynessMethod
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, Description = description, DrynessDecimals = drynessDecimals, BdmtDecimals = bdmtDecimals,
                EffectiveFrom = effectiveFrom, ApprovalNote = approvalNote, ApprovedBy = ctx.UserId, ApprovedAt = clock.UtcNow,
            };
            db.DrynessMethods.Add(m);
            await audit.AppendAsync(ctx.CompanyId, ctx, "dryness_method.create", "dryness_method", m.Id.ToString(),
                new { code, description, drynessDecimals, bdmtDecimals, effectiveFrom, approvalNote, formula = "BDMT = MT × độ khô% / 100" });
            await db.SaveChangesAsync();
            return m;
        });
    }

    /// <summary>Chọn cách tính BDMT tạm cho phiếu xuất chưa có chứng thư: bình quân độ khô của kho xuất lúc xuất, hoặc độ khô công bố theo ngày (không có số ngày đó thì lùi về bình quân kho).</summary>
    public async Task SetIssueBasisAsync(SessionContext ctx, Guid itemId, IssueDrynessBasis basis)
    {
        ctx.Require(Permissions.CatalogManage);
        await db.InTransactionAsync(async () =>
        {
            var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư không tồn tại.");
            if (!item.TracksDryness) throw new DomainException(ErrorCodes.ValidationFailed, $"Vật tư {item.Code} không theo dõi độ khô/BDMT.");
            item.IssueDrynessBasis = basis;
            await audit.AppendAsync(ctx.CompanyId, ctx, "item.issue_dryness_basis", "item", item.Id.ToString(), new { basis });
            await db.SaveChangesAsync();
        });
    }

    public async Task SetItemTracksDrynessAsync(SessionContext ctx, Guid itemId, bool tracks)
    {
        ctx.Require(Permissions.CatalogManage);
        await db.InTransactionAsync(async () =>
        {
            var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == ctx.CompanyId)
                       ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư không tồn tại.");
            if (tracks && item.AltUnit != null) throw new DomainException(ErrorCodes.ValidationFailed, "Vật tư đã có đơn vị quy đổi cố định; xóa đơn vị đó trước khi chuyển sang theo dõi độ khô (BDMT).");
            if (!tracks && await db.StockMeasurements.AnyAsync(m => m.CompanyId == ctx.CompanyId && m.ItemId == itemId))
                throw new DomainException(ErrorCodes.ValidationFailed, "Vật tư đã có kết quả đo độ khô; không tắt theo dõi BDMT được.");
            item.TracksDryness = tracks;
            await audit.AppendAsync(ctx.CompanyId, ctx, "item.tracks_dryness", "item", item.Id.ToString(), new { tracks });
            await db.SaveChangesAsync();
        });
    }

    /// <summary>
    /// Ghi độ khô công bố của một ngày (đơn vị tính phụ BDMT, dùng như tỷ giá). Ghi lại cùng ngày thì thay số cũ (có nhật ký kiểm toán lưu số cũ).
    /// Chỉ tạm tính BDMT cho dòng nhập chưa đo; không ghi sổ cái.
    /// </summary>
    public async Task<DrynessDailyRate> SetDailyRateAsync(SessionContext ctx, Guid itemId, DateOnly date, decimal drynessPercent, string? note)
    {
        ctx.Require(Permissions.StockDocument);
        if (drynessPercent <= 0 || drynessPercent > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Độ khô phải lớn hơn 0% và không vượt quá 100%.");
        if (!MoneyMath.HasAtMostDecimals(drynessPercent, 4)) throw new DomainException(ErrorCodes.ValidationFailed, "Độ khô tối đa 4 chữ số thập phân.");
        return await db.InTransactionAsync(async () =>
        {
            var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == ctx.CompanyId)
                       ?? throw new DomainException(ErrorCodes.NotFound, "Vật tư không tồn tại.");
            if (!item.TracksDryness) throw new DomainException(ErrorCodes.ValidationFailed, $"Vật tư {item.Code} không theo dõi độ khô/BDMT.");
            var r = await db.DrynessDailyRates.FirstOrDefaultAsync(x => x.CompanyId == ctx.CompanyId && x.ItemId == itemId && x.Date == date);
            var previous = r?.DrynessPercent;
            if (r is null) db.DrynessDailyRates.Add(r = new DrynessDailyRate { Id = Ids.New(), CompanyId = ctx.CompanyId, ItemId = itemId, Date = date });
            r.DrynessPercent = drynessPercent; r.Note = note; r.UpdatedBy = ctx.UserId; r.UpdatedAt = clock.UtcNow;
            await audit.AppendAsync(ctx.CompanyId, ctx, "dryness_rate.set", "dryness_daily_rate", r.Id.ToString(), new { item.Code, date, drynessPercent, previous, note });
            await db.SaveChangesAsync();
            return r;
        });
    }

    public async Task DeleteDailyRateAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.StockDocument);
        await db.InTransactionAsync(async () =>
        {
            var r = await db.DrynessDailyRates.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Không có độ khô ngày này.");
            db.DrynessDailyRates.Remove(r);
            await audit.AppendAsync(ctx.CompanyId, ctx, "dryness_rate.delete", "dryness_daily_rate", id.ToString(), new { r.ItemId, r.Date, r.DrynessPercent });
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<DailyRateView>> DailyRatesAsync(SessionContext ctx, Guid? itemId, DateOnly? fromDate, DateOnly? toDate)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.StockDocument);
        var q = from r in db.DrynessDailyRates join i in db.Items on r.ItemId equals i.Id
                where r.CompanyId == ctx.CompanyId && (itemId == null || r.ItemId == itemId) && (fromDate == null || r.Date >= fromDate) && (toDate == null || r.Date <= toDate)
                select new { r, i.Code };
        var rows = await q.AsNoTracking().ToListAsync();
        return rows.OrderByDescending(x => x.r.Date).ThenBy(x => x.Code, StringComparer.Ordinal).Select(x => new DailyRateView(x.r.Id, x.r.ItemId, x.Code, x.r.Date, x.r.DrynessPercent, x.r.Note)).ToList();
    }

    /// <summary>
    /// Records the dryness of one line. Issue lines are shipments: the evidence must be a certificate (chứng thư).
    /// Allowed on Draft or Posted documents (a certificate usually arrives after loading).
    /// </summary>
    public Task<StockMeasurement> RecordAsync(SessionContext ctx, MeasurementInput input)
        => RecordCoreAsync(ctx, input, supersedeId: null, reason: null);

    /// <summary>Replaces the active measurement of a line (e.g. corrected certificate). The old row stays in history.</summary>
    public Task<StockMeasurement> SupersedeAsync(SessionContext ctx, Guid measurementId, MeasurementInput input, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do thay thế kết quả đo.");
        return RecordCoreAsync(ctx, input, measurementId, reason);
    }

    private async Task<StockMeasurement> RecordCoreAsync(SessionContext ctx, MeasurementInput input, Guid? supersedeId, string? reason)
    {
        ctx.Require(Permissions.StockDocument);
        if (string.IsNullOrWhiteSpace(input.EvidenceNo)) throw new DomainException(ErrorCodes.ValidationFailed, "Phải nhập số chứng thư / phiếu đo.");
        return await db.InTransactionAsync(async () =>
        {
            var doc = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == input.DocumentId && d.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu kho không tồn tại.");
            if (doc.Status is not (StockDocumentStatus.Draft or StockDocumentStatus.Posted) || doc.ReversesDocumentId is not null)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {doc.Number} ở trạng thái {doc.Status}; không ghi nhận kết quả đo.");
            var line = doc.Lines.FirstOrDefault(l => l.LineNo == input.LineNo)
                       ?? throw new DomainException(ErrorCodes.NotFound, $"Phiếu {doc.Number} không có dòng {input.LineNo}.");
            var item = await db.Items.AsNoTracking().FirstAsync(i => i.Id == line.ItemId);
            if (!item.TracksDryness) throw new DomainException(ErrorCodes.ValidationFailed, $"Vật tư {item.Code} không theo dõi độ khô/BDMT.");

            var kind = doc.Type switch { StockDocumentType.Receipt => MeasurementKind.Receipt, StockDocumentType.Issue => MeasurementKind.Shipment, _ => MeasurementKind.Other };
            if (kind == MeasurementKind.Shipment && input.EvidenceType != EvidenceType.Certificate)
                throw new DomainException(ErrorCodes.ValidationFailed, "Độ khô khi xuất hàng lấy theo đo ở tàu: chứng từ phải là chứng thư.");

            var date = doc.PostingDate;
            var method = await db.DrynessMethods.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.EffectiveFrom <= date)
                             .OrderByDescending(m => m.EffectiveFrom).FirstOrDefaultAsync()
                         ?? throw new DomainException(ErrorCodes.CostingPolicyMissing, $"Chưa khai cách quy đổi MT sang BDMT có hiệu lực ngày {date.Vn()}. Khai ở Danh mục, tab Kho, vật tư.");
            var mt = input.MeasuredMt ?? line.Quantity;
            var bdmt = DrynessCalculator.Bdmt(mt, input.DrynessPercent, method);

            var active = await db.StockMeasurements.FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.DocumentId == doc.Id && m.LineNo == line.LineNo && m.SupersededAt == null);
            if (supersedeId is null && active is not null)
                throw new DomainException(ErrorCodes.DuplicateSource, $"Dòng {line.LineNo} của phiếu {doc.Number} đã có kết quả đo; dùng chức năng thay thế có ghi lý do.");
            if (supersedeId is not null)
            {
                if (active is null || active.Id != supersedeId) throw new DomainException(ErrorCodes.NotFound, "Kết quả đo cần thay thế không phải kết quả đang hiệu lực của dòng này.");
                active.SupersededAt = clock.UtcNow;
                active.SupersededBy = ctx.UserId;
                active.SupersedeReason = reason;
                await db.SaveChangesAsync(); // free the "one active per line" slot before inserting the replacement
            }

            var m = new StockMeasurement
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, DocumentId = doc.Id, LineNo = line.LineNo, ItemId = item.Id, Kind = kind, MeasuredMt = mt,
                DrynessPercent = input.DrynessPercent, Bdmt = bdmt, MethodId = method.Id, EvidenceType = input.EvidenceType, EvidenceNo = input.EvidenceNo.Trim(),
                EvidenceIssuer = input.EvidenceIssuer, EvidenceDate = input.EvidenceDate, Note = input.Note, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            db.StockMeasurements.Add(m);
            await audit.AppendAsync(ctx.CompanyId, ctx, supersedeId is null ? "dryness.record" : "dryness.supersede", "stock_measurement", m.Id.ToString(),
                new { doc.Number, line.LineNo, mt, input.DrynessPercent, bdmt, method = method.Code, input.EvidenceType, input.EvidenceNo, replaced = supersedeId, reason });
            await db.SaveChangesAsync();
            return m;
        });
    }

    /// <summary>
    /// MT và BDMT nhập – xuất – tồn theo kho và vật tư. Các cột BDMT chính chỉ tính phần đã có kết quả đo (phiếu nhập đo, chứng thư xuất bán), không đoán.
    /// Phần xuất và chuyển kho CHƯA đo được tính tạm theo <b>bình quân thời điểm</b> của kho lúc xuất (BDMT tồn ÷ MT tồn, theo thứ tự phát sinh; hàng chuyển kho mang
    /// đúng BDMT đó sang kho nhận) và báo riêng ở các cột "tạm tính", để hai đơn vị MT / BDMT luôn theo dõi được. Phần nhập chưa đo chỉ được tạm tính khi đã khai báo độ khô theo ngày (đơn vị phụ như tỷ giá), nếu không thì không đoán. Khi có kết quả đo
    /// thì số đo thay số tạm tính. Không ghi sổ cái.
    /// </summary>
    public Task<IReadOnlyList<DrynessSummaryRow>> SummaryAsync(SessionContext ctx, DateOnly from, DateOnly to, Guid? warehouseId = null)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.StockDocument);   // chỉ có số lượng, không có giá trị
        return SummaryCoreAsync(ctx.CompanyId, from, to, warehouseId);
    }

    /// <summary>Phần tính của <see cref="SummaryAsync"/>, không kiểm quyền: dùng cho các bước nghiệp vụ cần độ khô bình quân thời điểm (ví dụ ước tính giá trị đơn để kiểm tra tín dụng).</summary>
    internal async Task<IReadOnlyList<DrynessSummaryRow>> SummaryCoreAsync(Guid companyId, DateOnly from, DateOnly to, Guid? warehouseId = null)
    {
        var tracked = await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && i.TracksDryness).ToDictionaryAsync(i => i.Id);
        var ids = tracked.Keys.ToList();
        var all = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && ids.Contains(m.ItemId) && m.MovementDate <= to).OrderBy(m => m.Sequence).ToListAsync();
        var bdmt = await BdmtByMovementAsync(companyId, all);
        var rateRows = await db.DrynessDailyRates.AsNoTracking().Where(r => r.CompanyId == companyId && ids.Contains(r.ItemId)).OrderBy(r => r.Date).ToListAsync();
        var rates = rateRows.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.Select(r => (r.Date, r.DrynessPercent)).ToList());
        var dailyForIssue = tracked.Values.Where(i => i.IssueDrynessBasis == IssueDrynessBasis.DailyRate).Select(i => i.Id).ToHashSet();
        var estimate = EstimateAtTime(all, bdmt, rates, dailyForIssue);
        var moves = warehouseId is null ? all : all.Where(m => m.WarehouseId == warehouseId).ToList();
        // Dòng đảo và dòng đã bị đảo không còn chờ đo: không vào cột nhập, xuất chưa đo.
        var reversed = all.Where(m => m.ReversesMovementId != null).Select(m => m.ReversesMovementId!.Value).ToHashSet();
        bool Waiting(StockMovement m) => !bdmt.ContainsKey(m.Id) && m.ReversesMovementId == null && !reversed.Contains(m.Id);
        var whs = await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == companyId).ToDictionaryAsync(w => w.Id);

        return moves.GroupBy(m => (m.WarehouseId, m.ItemId)).Select(g =>
        {
            decimal B(StockMovement m) => bdmt.TryGetValue(m.Id, out var b) ? b : 0;
            decimal E(StockMovement m) => estimate.TryGetValue(m.Id, out var e) ? e : 0;
            var before = g.Where(m => m.MovementDate < from).ToList();
            var ins = g.Where(m => m.MovementDate >= from && m.Quantity > 0).ToList();
            var outs = g.Where(m => m.MovementDate >= from && m.Quantity < 0).ToList();
            var om = before.Sum(m => m.Quantity); var ob = before.Sum(B);
            var im = ins.Sum(m => m.Quantity); var ib = ins.Sum(B);
            var xm = -outs.Sum(m => m.Quantity); var xb = -outs.Sum(B);
            var estIn = ins.Sum(E); var estOut = -outs.Sum(E);
            var estBefore = before.Sum(E);
            var closingMt = om + im - xm; var closingEst = ob + ib - xb + estBefore + estIn - estOut;
            return new DrynessSummaryRow(g.Key.WarehouseId, whs[g.Key.WarehouseId].Code, g.Key.ItemId, tracked[g.Key.ItemId].Code,
                om, ob, im, ib, xm, xb, closingMt, ob + ib - xb,
                g.Where(m => m.Quantity > 0 && Waiting(m)).Sum(m => m.Quantity),
                -g.Where(m => m.Quantity < 0 && Waiting(m)).Sum(m => m.Quantity),
                estIn, estOut, closingEst, closingMt > 0 ? MoneyMath.Round(closingEst / closingMt * 100, 2) : null);
        }).OrderBy(r => r.WarehouseCode, StringComparer.Ordinal).ThenBy(r => r.ItemCode, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// BDMT tạm tính theo bình quân thời điểm cho các dòng xuất / chuyển kho chưa có kết quả đo, duyệt theo thứ tự phát sinh toàn công ty.
    /// Số dư BDMT của kho dùng số đo (nếu có) cộng số tạm tính trước đó; dòng nhập chưa đo không đoán (kho nhận của chuyển kho lấy đúng BDMT kho xuất đã tính).
    /// </summary>
    private static Dictionary<Guid, decimal> EstimateAtTime(IReadOnlyList<StockMovement> ordered, IReadOnlyDictionary<Guid, decimal> measured,
        IReadOnlyDictionary<Guid, List<(DateOnly Date, decimal Percent)>> rates, IReadOnlySet<Guid> dailyForIssue)
    {
        var balance = new Dictionary<(Guid Warehouse, Guid Item), (decimal Mt, decimal Bd)>();
        var carried = new Dictionary<(Guid Document, int Line), decimal>();
        var estimate = new Dictionary<Guid, decimal>();
        foreach (var m in ordered)
        {
            var key = (m.WarehouseId, m.ItemId);
            var (mt, bd) = balance.GetValueOrDefault(key);
            decimal? signed = null;                                   // BDMT có dấu của dòng này
            if (measured.TryGetValue(m.Id, out var meas)) signed = meas;
            else if (m.ReversesMovementId is { } original)
            {   // dòng đảo (mang số phiếu đảo nên không khớp `carried`): trả lại đúng số tạm tính của dòng gốc với dấu ngược, gốc không tạm tính thì đảo cũng không
                if (estimate.TryGetValue(original, out var e)) { signed = -e; estimate[m.Id] = signed.Value; }
            }
            else if (m.Quantity < 0 && dailyForIssue.Contains(m.ItemId) && RateOn(rates, m.ItemId, m.MovementDate) is { } dr)
            {   // vật tư chọn tính xuất theo độ khô công bố trong ngày xuất (như tỷ giá)
                var amount = Math.Round(-m.Quantity * dr / 100m, MoneyMath.StorageScale, MidpointRounding.AwayFromZero);
                signed = -amount; estimate[m.Id] = signed.Value; carried[(m.DocumentId, m.LineNo)] = amount;
            }
            else if (m.Quantity < 0)
            {
                if (mt > 0 && bd > 0)
                {
                    var amount = Math.Round(bd * Math.Min(-m.Quantity, mt) / mt, MoneyMath.StorageScale, MidpointRounding.AwayFromZero);
                    signed = -amount; estimate[m.Id] = signed.Value; carried[(m.DocumentId, m.LineNo)] = amount;
                }
            }
            else if (carried.TryGetValue((m.DocumentId, m.LineNo), out var c)) { signed = c; estimate[m.Id] = c; }
            else if (RateOn(rates, m.ItemId, m.MovementDate) is { } pct)
            {   // nhập chưa đo: quy đổi theo độ khô công bố của ngày (như tỷ giá), ưu tiên sau kết quả đo
                signed = Math.Round(m.Quantity * pct / 100m, MoneyMath.StorageScale, MidpointRounding.AwayFromZero); estimate[m.Id] = signed.Value;
            }
            balance[key] = (mt + m.Quantity, bd + (signed ?? 0));
        }
        return estimate;
    }

    /// <summary>Độ khô công bố của ngày gần nhất không sau <paramref name="date"/> (như tra tỷ giá), null nếu chưa có.</summary>
    private static decimal? RateOn(IReadOnlyDictionary<Guid, List<(DateOnly Date, decimal Percent)>> rates, Guid itemId, DateOnly date)
    {
        if (!rates.TryGetValue(itemId, out var list)) return null;
        decimal? found = null;
        foreach (var (d, p) in list) { if (d > date) break; found = p; }
        return found;
    }

    /// <summary>
    /// Draft or posted lines of dryness-tracked items still waiting for a measurement: receipts measured before posting
    /// (purchases priced per BDMT, customer returns) and shipments awaiting the certificate.
    /// </summary>
    public async Task<IReadOnlyList<PendingMeasurement>> PendingAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.StockDocument);
        var rows = await (from d in db.StockDocuments
                          join l in db.StockDocumentLines on d.Id equals l.DocumentId
                          join i in db.Items on l.ItemId equals i.Id
                          where d.CompanyId == ctx.CompanyId && (d.Status == StockDocumentStatus.Posted || d.Status == StockDocumentStatus.Draft) && d.ReversesDocumentId == null && i.TracksDryness
                                && !db.StockMeasurements.Any(m => m.CompanyId == ctx.CompanyId && m.DocumentId == d.Id && m.LineNo == l.LineNo && m.SupersededAt == null)
                          orderby d.PostingDate, d.Number, l.LineNo
                          select new { DocId = d.Id, d.Number, d.Type, d.PostingDate, l.LineNo, ItemId = i.Id, ItemCode = i.Code, l.Quantity })
            .AsNoTracking().ToListAsync();
        // Dăm trả nhà cung cấp lấy BDMT theo tỷ lệ dòng gốc, không đo lại nên không chờ chứng thư.
        var returns = await SupplierReturnBdmtAsync(ctx.CompanyId, rows.Where(r => r.Type == StockDocumentType.Issue).Select(r => r.DocId).Distinct().ToList());
        return rows.Where(r => !returns.ContainsKey((r.DocId, r.LineNo))).Select(r => new PendingMeasurement(r.DocId, r.Number, r.Type, r.PostingDate, r.LineNo, r.ItemId, r.ItemCode, r.Quantity,
            r.Type switch { StockDocumentType.Receipt => MeasurementKind.Receipt, StockDocumentType.Issue => MeasurementKind.Shipment, _ => MeasurementKind.Other })).ToList();
    }

    /// <summary>All measurements (active and superseded) for audit, newest first.</summary>
    public async Task<IReadOnlyList<MeasurementView>> HistoryAsync(SessionContext ctx, Guid? documentId = null)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.StockDocument);
        var q = from m in db.StockMeasurements
                join d in db.StockDocuments on m.DocumentId equals d.Id
                join l in db.StockDocumentLines on new { m.DocumentId, m.LineNo } equals new { l.DocumentId, l.LineNo }
                join me in db.DrynessMethods on m.MethodId equals me.Id
                where m.CompanyId == ctx.CompanyId
                select new { m, d.Number, LineMt = l.Quantity, MethodCode = me.Code };
        if (documentId is not null) q = q.Where(x => x.m.DocumentId == documentId);
        var rows = await q.AsNoTracking().ToListAsync();
        return rows.OrderByDescending(x => x.m.CreatedAt).Select(x => new MeasurementView(x.m.Id, x.m.DocumentId, x.Number, x.m.LineNo, x.m.Kind, x.m.MeasuredMt, x.LineMt,
            x.m.DrynessPercent, x.m.Bdmt, x.MethodCode, x.m.EvidenceType, x.m.EvidenceNo, x.m.EvidenceIssuer, x.m.EvidenceDate, x.m.CreatedAt, x.m.SupersededAt, x.m.SupersedeReason)).ToList();
    }

    /// <summary>
    /// Signed BDMT per movement from the active measurement of its document line. Transfers carry the same BDMT
    /// out of one warehouse and into the other; reversal movements mirror the original line's measurement.
    /// </summary>
    private async Task<Dictionary<Guid, decimal>> BdmtByMovementAsync(Guid companyId, IReadOnlyList<StockMovement> moves)
    {
        var originals = moves.Where(m => m.ReversesMovementId is not null).Select(m => m.ReversesMovementId!.Value).ToList();
        var originalMoves = await db.StockMovements.AsNoTracking().Where(m => originals.Contains(m.Id)).ToDictionaryAsync(m => m.Id);
        var docIds = moves.Select(m => m.DocumentId).Concat(originalMoves.Values.Select(m => m.DocumentId)).Distinct().ToList();
        var measures = await db.StockMeasurements.AsNoTracking().Where(m => m.CompanyId == companyId && docIds.Contains(m.DocumentId) && m.SupersededAt == null)
            .ToDictionaryAsync(m => (m.DocumentId, m.LineNo), m => m.Bdmt);
        foreach (var (k, v) in await SupplierReturnBdmtAsync(companyId, docIds)) measures.TryAdd(k, v);
        var result = new Dictionary<Guid, decimal>();
        foreach (var mv in moves)
        {
            var key = mv.ReversesMovementId is { } o && originalMoves.TryGetValue(o, out var orig) ? (orig.DocumentId, orig.LineNo) : (mv.DocumentId, mv.LineNo);
            if (measures.TryGetValue(key, out var b)) result[mv.Id] = Math.Sign(mv.Quantity) * b;
        }
        return result;
    }

    /// <summary>
    /// BDMT của các dòng xuất trả nhà cung cấp trong <paramref name="documentIds"/>, theo tỷ lệ dòng hóa đơn mua gốc (BIZ-07, chị chốt 16/10/2026: không đo lại).
    /// Hóa đơn gốc tính theo BDMT thì dùng BDMT của dòng hóa đơn; tính theo số lượng thì dùng kết quả đo của phiếu nhập gốc. Không đủ căn cứ thì bỏ qua, dòng đó tạm tính như phiếu xuất thường.
    /// </summary>
    private async Task<Dictionary<(Guid DocumentId, int LineNo), decimal>> SupplierReturnBdmtAsync(Guid companyId, IReadOnlyCollection<Guid> documentIds)
    {
        var result = new Dictionary<(Guid, int), decimal>();
        if (documentIds.Count == 0) return result;
        var lines = await (from l in db.StockDocumentLines
                           join d in db.StockDocuments on l.DocumentId equals d.Id
                           join i in db.CommercialInvoices on l.SourceInvoiceId equals i.Id
                           join o in db.CommercialInvoiceLines on new { InvoiceId = i.Id, LineNo = l.SourceInvoiceLineNo!.Value } equals new { o.InvoiceId, o.LineNo }
                           where l.CompanyId == companyId && documentIds.Contains(l.DocumentId) && d.Type == StockDocumentType.Issue && i.Kind == InvoiceKind.Purchase
                           select new { l.DocumentId, l.LineNo, l.Quantity, OriginalId = i.Id, OriginalLineNo = o.LineNo, o.Basis, o.BasisQuantity, o.StockQuantity, ReceiptId = o.StockDocumentId, ReceiptLineNo = o.StockLineNo })
            .AsNoTracking().ToListAsync();
        // Phiếu xuất lập tay ở màn Kho rồi mới gắn vào hóa đơn trả hàng thì không có liên kết dòng gốc: lấy đúng BDMT của dòng hóa đơn trả.
        foreach (var x in await (from l in db.CommercialInvoiceLines
                                 join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                                 where l.CompanyId == companyId && l.StockDocumentId != null && l.StockLineNo != null && documentIds.Contains(l.StockDocumentId.Value) && l.Basis == PricingBasis.Bdmt
                                       && i.Kind == InvoiceKind.Purchase && i.Purpose == InvoicePurpose.Return && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted)
                                 select new { DocumentId = l.StockDocumentId!.Value, LineNo = l.StockLineNo!.Value, l.BasisQuantity }).AsNoTracking().ToListAsync())
            result[(x.DocumentId, x.LineNo)] = x.BasisQuantity;
        if (lines.Count == 0) return result;
        // Phiếu chưa gắn hóa đơn trả hàng: BDMT theo lũy kế sau các lần trả đã lập hóa đơn của cùng dòng gốc (DrynessCalculator.ProRataPart),
        // đúng số hóa đơn trả hàng tiếp theo sẽ ghi (InvoiceService.ReturnedBeforeAsync); phiếu đã gắn hóa đơn giữ số của hóa đơn.
        var originals = lines.Where(l => l.Basis == PricingBasis.Bdmt).Select(l => l.OriginalId).Distinct().ToList();
        var returned = (await (from l in db.CommercialInvoiceLines
                               join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                               where l.CompanyId == companyId && i.AdjustsInvoiceId != null && originals.Contains(i.AdjustsInvoiceId.Value) && i.Purpose == InvoicePurpose.Return
                                     && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted) && l.AdjustsLineNo != null
                               select new { OriginalId = i.AdjustsInvoiceId!.Value, LineNo = l.AdjustsLineNo!.Value, l.StockQuantity, l.BasisQuantity }).AsNoTracking().ToListAsync())
            .GroupBy(x => (x.OriginalId, x.LineNo)).ToDictionary(g => g.Key, g => (Mt: g.Sum(x => x.StockQuantity ?? 0), Bdmt: g.Sum(x => x.BasisQuantity)));
        var receiptIds = lines.Where(l => l.Basis != PricingBasis.Bdmt && l.ReceiptId != null).Select(l => l.ReceiptId!.Value).Distinct().ToList();
        var receipts = (await (from m in db.StockMeasurements
                               join r in db.StockDocumentLines on new { m.DocumentId, m.LineNo } equals new { r.DocumentId, r.LineNo }
                               where m.CompanyId == companyId && receiptIds.Contains(m.DocumentId) && m.SupersededAt == null
                               select new { m.DocumentId, m.LineNo, m.Bdmt, r.Quantity }).AsNoTracking().ToListAsync())
            .ToDictionary(r => (r.DocumentId, r.LineNo));
        foreach (var l in lines)
        {
            if (l.Basis == PricingBasis.Bdmt)
            {
                if (l.StockQuantity is > 0 && !result.ContainsKey((l.DocumentId, l.LineNo)))
                {
                    var before = returned.GetValueOrDefault((l.OriginalId, l.OriginalLineNo));
                    result[(l.DocumentId, l.LineNo)] = DrynessCalculator.ProRataPart(l.BasisQuantity, l.StockQuantity.Value, before.Mt, before.Bdmt, l.Quantity);
                }
            }
            else if (l.ReceiptId is { } rid && l.ReceiptLineNo is { } rln && receipts.TryGetValue((rid, rln), out var r) && r.Quantity > 0)
                result[(l.DocumentId, l.LineNo)] = DrynessCalculator.ProRata(r.Bdmt, r.Quantity, l.Quantity);
        }
        return result;
    }
}
