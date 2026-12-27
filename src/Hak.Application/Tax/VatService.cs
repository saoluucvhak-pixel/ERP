using System.Security.Cryptography;
using System.Text;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Advances;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

public sealed record EInvoiceRateInput(decimal? VatRate, decimal AmountBeforeVat, decimal VatAmount);

public sealed record EInvoiceInput(TaxDirection Direction, string SellerTaxCode, string SellerName, string Series, string Number, DateOnly IssueDate,
    decimal AmountBeforeVat, decimal VatAmount, decimal TotalPayment, EInvoiceStatus Status, IReadOnlyList<EInvoiceRateInput> Rates,
    string? BuyerTaxCode = null, string? BuyerName = null, string? Currency = null, decimal? ExchangeRate = null,
    string? RelatedSeries = null, string? RelatedNumber = null, string? LookupCode = null,
    EInvoiceAmountConvention AmountConvention = EInvoiceAmountConvention.Signed, EInvoiceAdjustNature AdjustmentNature = EInvoiceAdjustNature.None,
    /// <summary>Phí thu hộ ghi riêng trên hóa đơn, nằm trong tổng thanh toán nhưng không nằm trong tiền hàng trước thuế.</summary>
    decimal FeeAmount = 0);

public sealed record EInvoiceImportResult(Guid BatchId, int Imported, int Duplicates, int StatusChanges, IReadOnlyList<string> Rejected);

/// <summary>One invoice as recorded in the books (source 2), signed: returns/discounts are negative.</summary>
public sealed record LedgerVatInvoice(Guid InvoiceId, string Number, TaxDirection Direction, string? CounterpartyTaxCode, string CounterpartyName,
    string Series, string InvoiceNo, DateOnly InvoiceDate, DateOnly PostingDate, InvoicePurpose Purpose,
    decimal AmountBeforeVat, decimal VatAmount, IReadOnlyDictionary<string, (decimal Amount, decimal Vat)> ByRate, DateOnly? ReceivedDate = null,
    /// <summary>Phí thu hộ trên hóa đơn bán: không nằm trong <see cref="AmountBeforeVat"/> và <see cref="ByRate"/>.</summary>
    decimal PassThroughFee = 0)
{
    /// <summary>Hóa đơn mua vào kê trên bảng kê hoàn ứng (không phải hóa đơn mua hàng): mã khoản tạm ứng, để mở đúng nơi xử lý.</summary>
    public Guid? AdvanceId { get; init; }
}

public enum TaxDiffType
{
    MissingInBooks = 1,
    MissingEInvoice = 2,
    AmountDifference = 3,
    VatDifference = 4,
    PeriodDifference = 5,
    CancelledButRecorded = 6,
    PartnerTaxCodeMissing = 7,
    DeclarationDifference = 8,
    /// <summary>Only a classified invoice-error correction affecting VAT in a filed original period; rebates/returns/price changes are excluded.</summary>
    SupplementalFilingNeeded = 9,
    TaxTreatmentReviewNeeded = 10,
    AdjustmentSignReviewNeeded = 11,
}

public sealed record TaxDifference(TaxDiffType Type, TaxDirection? Direction, string Key, decimal? EInvoiceAmount, decimal? BooksAmount,
    decimal? EInvoiceVat, decimal? BooksVat, decimal Difference, string Suggestion, Guid? InvoiceId = null, Guid? EInvoiceId = null);

public sealed record VatReconciliation(DateOnly From, DateOnly To, int Matched, IReadOnlyList<TaxDifference> Differences)
{
    public bool IsClean => Differences.Count == 0;
}

public sealed record DeclarationLineInput(string IndicatorCode, string Label, decimal DeclaredAmount, TaxMeasure Measure = TaxMeasure.None, decimal? VatRate = null);

public sealed record VatPayableSummary(DateOnly From, DateOnly To, decimal? OutputVat, decimal? InputVat, decimal? NetPayable, string Note)
{
    /// <summary>Vai trò tài khoản chưa khai báo: số tương ứng là null (chưa đủ dữ liệu), không phải bằng 0.</summary>
    public IReadOnlyList<string> MissingRoles { get; init; } = [];
}

/// <summary>Một số tính sẵn từ hóa đơn đã ghi sổ của kỳ, để điền vào dự thảo tờ khai (mã chỉ tiêu do người lập chọn theo mẫu đang dùng).</summary>
public sealed record DeclarationSuggestion(TaxMeasure Measure, decimal? VatRate, bool NotTaxed, decimal Amount);

/// <summary>
/// VAT (master prompt §20): e-invoice registry (source 1), VAT listings from the books (source 2), declared figures
/// (source 3) and the 3-way reconciliation that lists every discrepancy with a suggested action. Nothing here files a
/// return: declarations are records of what the company filed elsewhere.
/// </summary>
public sealed class VatService(HakDbContext db, AuditService audit, IClock clock)
{
    public async Task<EInvoiceImportResult> ImportEInvoicesAsync(SessionContext ctx, string sourceName, string sourceContent, IReadOnlyList<EInvoiceInput> invoices)
    {
        ctx.Require(Permissions.DataImport);
        var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sourceContent)));
        return await db.InTransactionAsync(async () =>
        {
            if (await db.EInvoiceImportBatches.AnyAsync(b => b.CompanyId == ctx.CompanyId && b.SourceSha256 == sha))
                throw new DomainException(ErrorCodes.PackageReplayed, "File hóa đơn điện tử này đã được nhập.");
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            var own = Norm(company.TaxCode);
            if (own.Length == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Công ty chưa khai báo mã số thuế; không đối chiếu được hóa đơn điện tử.");

            var batch = new EInvoiceImportBatch { Id = Ids.New(), CompanyId = ctx.CompanyId, SourceName = sourceName, SourceSha256 = sha, ImportedAt = clock.UtcNow, ImportedBy = ctx.UserId };
            db.EInvoiceImportBatches.Add(batch);
            var rejected = new List<string>();
            int statusChanges = 0;
            // Tải trước hóa đơn đã có của các người bán trong lô (một truy vấn) thay vì kiểm tra trùng từng hóa đơn.
            var sellerCodes = invoices.Select(i => Norm(i.SellerTaxCode)).Where(c => c.Length > 0).Distinct().ToList();
            var known = (await db.EInvoiceRecords.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && sellerCodes.Contains(r.SellerTaxCode)).ToListAsync())
                .GroupBy(r => (r.Direction, r.SellerTaxCode, r.Series, r.Number)).ToDictionary(g => g.Key, g => g.First());
            var latestStatus = await LatestStatusesAsync(ctx.CompanyId, sellerCodes);
            foreach (var x in invoices)
            {
                var key = $"{x.Direction}/{x.SellerTaxCode}/{x.Series}/{x.Number}";
                string? problem = null;
                if (string.IsNullOrWhiteSpace(x.Series) || string.IsNullOrWhiteSpace(x.Number) || string.IsNullOrWhiteSpace(x.SellerTaxCode)) problem = "thiếu MST người bán, ký hiệu hoặc số";
                else if (x.AmountBeforeVat + x.VatAmount + x.FeeAmount != x.TotalPayment) problem = "tiền hàng + thuế + phí thu hộ ≠ tổng thanh toán";
                else if (x.Rates.Count > 0 && (x.Rates.Sum(r => r.AmountBeforeVat) != x.AmountBeforeVat || x.Rates.Sum(r => r.VatAmount) != x.VatAmount)) problem = "chi tiết theo thuế suất không khớp tổng";
                else if (x.Direction == TaxDirection.Output && Norm(x.SellerTaxCode) != own) problem = "hóa đơn đầu ra nhưng người bán không phải công ty";
                else if (x.Direction == TaxDirection.Input && x.BuyerTaxCode is { } b && Norm(b) != own) problem = "hóa đơn đầu vào nhưng người mua không phải công ty";
                if (problem is null && (!Enum.IsDefined(x.AmountConvention) || !Enum.IsDefined(x.AdjustmentNature)
                    || x.AmountConvention == EInvoiceAmountConvention.Unknown)) problem = "phải xác định quy ước dấu của dữ liệu nhập";
                if (problem is null && x.AmountConvention == EInvoiceAmountConvention.MagnitudeWithNature
                    && (x.Status != EInvoiceStatus.Adjustment || x.AdjustmentNature is not (EInvoiceAdjustNature.Decrease or EInvoiceAdjustNature.Increase)
                        || x.AmountBeforeVat < 0 || x.VatAmount < 0 || x.Rates.Any(r => r.AmountBeforeVat < 0 || r.VatAmount < 0))) problem = "số dương phải kèm bản chất tăng/giảm hợp lệ";
                if (problem is null && x.AmountConvention == EInvoiceAmountConvention.Signed && x.Status == EInvoiceStatus.Adjustment
                    && ((x.AdjustmentNature == EInvoiceAdjustNature.Decrease && (x.AmountBeforeVat > 0 || x.VatAmount > 0))
                        || (x.AdjustmentNature == EInvoiceAdjustNature.Increase && (x.AmountBeforeVat < 0 || x.VatAmount < 0)))) problem = "dấu số tiền không khớp bản chất điều chỉnh";
                if (problem is null && x.ExchangeRate is { } fx && !MoneyMath.HasAtMostDecimals(fx, MoneyMath.RateScale)) problem = $"tỷ giá có quá {MoneyMath.RateScale} chữ số lẻ";
                if (problem is null && x.Rates.Any(r => r.VatRate is { } v && !MoneyMath.HasAtMostDecimals(v, MoneyMath.StorageScale))) problem = $"thuế suất có quá {MoneyMath.StorageScale} chữ số lẻ";
                if (problem is not null) { rejected.Add($"{key}: {problem}"); continue; }

                var seller = Norm(x.SellerTaxCode);
                var existing = known.GetValueOrDefault((x.Direction, seller, x.Series.Trim(), x.Number.Trim()))
                    ?? db.EInvoiceRecords.Local.FirstOrDefault(r => r.Direction == x.Direction && r.SellerTaxCode == seller && r.Series == x.Series.Trim() && r.Number == x.Number.Trim());
                if (existing is not null)
                {
                    if (CurrentStatus(existing, latestStatus) != x.Status)
                    {
                        db.EInvoiceStatusChanges.Add(new EInvoiceStatusChange { Id = Ids.New(), EInvoiceId = existing.Id, NewStatus = x.Status, ImportBatchId = batch.Id, At = clock.UtcNow });
                        statusChanges++;
                    }
                    else batch.Duplicates++;
                    continue;
                }
                var rec = new EInvoiceRecord
                {
                    Id = Ids.New(), CompanyId = ctx.CompanyId, Direction = x.Direction, SellerTaxCode = seller, SellerName = x.SellerName, BuyerTaxCode = x.BuyerTaxCode is null ? null : Norm(x.BuyerTaxCode),
                    BuyerName = x.BuyerName, Series = x.Series.Trim(), Number = x.Number.Trim(), IssueDate = x.IssueDate, Currency = x.Currency, ExchangeRate = x.ExchangeRate,
                    AmountConvention = x.AmountConvention, AdjustmentNature = x.AdjustmentNature,
                    AmountBeforeVat = x.AmountBeforeVat, VatAmount = x.VatAmount, TotalPayment = x.TotalPayment, FeeAmount = x.FeeAmount, Status = x.Status, RelatedSeries = x.RelatedSeries,
                    RelatedNumber = x.RelatedNumber, LookupCode = x.LookupCode, ImportBatchId = batch.Id, ImportedAt = clock.UtcNow, ImportedBy = ctx.UserId,
                };
                rec.RateLines = (x.Rates.Count > 0 ? x.Rates : [new EInvoiceRateInput(null, x.AmountBeforeVat, x.VatAmount)])
                    .Select(r => new EInvoiceRateLine { Id = Ids.New(), EInvoiceId = rec.Id, VatRate = r.VatRate, AmountBeforeVat = r.AmountBeforeVat, VatAmount = r.VatAmount }).ToList();
                db.EInvoiceRecords.Add(rec);
                batch.Imported++;
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "einvoice.import", "einvoice_batch", batch.Id.ToString(),
                new { sourceName, sha, batch.Imported, batch.Duplicates, statusChanges, rejected = rejected.Count });
            await db.SaveChangesAsync();
            return new EInvoiceImportResult(batch.Id, batch.Imported, batch.Duplicates, statusChanges, rejected);
        });
    }

    /// <summary>VAT listing from posted invoices whose posting date falls in the period (bảng kê từ sổ).</summary>
    public async Task<IReadOnlyList<LedgerVatInvoice>> LedgerListingAsync(SessionContext ctx, TaxDirection direction, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        return (await LedgerInvoicesAsync(ctx.CompanyId, from, to)).Where(x => x.Direction == direction).ToList();
    }

    /// <summary>
    /// 3-way reconciliation for a period: e-invoices issued in the period ↔ invoices posted in the books (matched on seller tax
    /// code + series + number) ↔ the declaration covering exactly this period, if recorded.
    /// </summary>
    public async Task<VatReconciliation> ReconcileAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
        var own = Norm(company.TaxCode);
        var einvoices = await db.EInvoiceRecords.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId).ToListAsync();
        var latest = await LatestStatusesAsync(ctx.CompanyId, null);
        var statuses = einvoices.ToDictionary(e => e.Id, e => latest.TryGetValue(e.Id, out var st) ? st : e.Status);

        // Books: everything posted up to "to" so an invoice booked in a later/earlier period is reported as a period difference, not as missing.
        var books = await LedgerInvoicesAsync(ctx.CompanyId, DateOnly.MinValue, DateOnly.MaxValue);
        string Key(TaxDirection d, string? seller, string series, string no) => $"{d}|{Norm(seller)}|{series.Trim()}|{no.Trim()}";
        var bookByKey = books.GroupBy(b => Key(b.Direction, b.Direction == TaxDirection.Output ? own : b.CounterpartyTaxCode, b.Series, b.InvoiceNo))
            .ToDictionary(g => g.Key, g => g.ToList());

        var receipts = await (from l in db.DiscountSettlementInvoiceLinks.AsNoTracking() join i in db.CommercialInvoices.AsNoTracking() on l.AdjustmentInvoiceId equals i.Id
                              join p in db.BusinessPartners.AsNoTracking() on i.PartnerId equals p.Id
                              where l.CompanyId == ctx.CompanyId && i.Kind == InvoiceKind.Purchase && l.ReceivedDate != null
                              select new { p.TaxCode, i.InvoiceSeries, i.InvoiceNo, Date = l.ReceivedDate!.Value, l.CreatedAt }).ToListAsync();
        var receiptByKey = receipts.GroupBy(r => Key(TaxDirection.Input, r.TaxCode, r.InvoiceSeries, r.InvoiceNo))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.CreatedAt).First().Date);
        DateOnly EvidenceTaxDate(EInvoiceRecord e) => e.Direction == TaxDirection.Input && receiptByKey.TryGetValue(Key(e.Direction, e.SellerTaxCode, e.Series, e.Number), out var received) ? received : e.IssueDate;
        var diffs = new List<TaxDifference>();
        var matched = 0;
        var seenBookIds = new HashSet<Guid>();
        foreach (var e in einvoices.Where(e => EvidenceTaxDate(e) >= from && EvidenceTaxDate(e) <= to))
        {
            var key = Key(e.Direction, e.SellerTaxCode, e.Series, e.Number);
            var label = $"{(e.Direction == TaxDirection.Input ? "Đầu vào" : "Đầu ra")} {e.SellerTaxCode} {e.Series}/{e.Number}";
            var st = statuses[e.Id];
            bookByKey.TryGetValue(key, out var recs);
            var normal = recs?.Where(r => r.Purpose == InvoicePurpose.Normal).ToList() ?? [];
            foreach (var r in normal) seenBookIds.Add(r.InvoiceId);

            if (st is EInvoiceStatus.Cancelled or EInvoiceStatus.Replaced)
            {
                // Every posted invoice carrying this number is affected, adjustments included (their amounts are signed).
                if (recs is { Count: > 0 })
                {
                    foreach (var r in recs) seenBookIds.Add(r.InvoiceId);
                    var what = normal.Count > 0 ? "Hóa đơn" : "Hóa đơn điều chỉnh";
                    diffs.Add(new(TaxDiffType.CancelledButRecorded, e.Direction, label, e.AmountBeforeVat, recs.Sum(n => n.AmountBeforeVat), e.VatAmount, recs.Sum(n => n.VatAmount),
                        recs.Sum(n => n.VatAmount), $"{what} đã {(st == EInvoiceStatus.Cancelled ? "bị hủy" : "bị thay thế")} trên hệ thống HĐĐT nhưng vẫn ghi sổ: đảo hóa đơn trong sổ và ghi nhận hóa đơn thay thế (nếu có).",
                        recs[0].InvoiceId, e.Id));
                }
                continue;
            }
            if (st == EInvoiceStatus.Adjustment)
            {
                // Compare signed economic changes; positive magnitudes require an explicit provider nature.
                var adjs = recs?.Where(r => r.Purpose != InvoicePurpose.Normal).ToList() ?? [];
                foreach (var r in adjs) seenBookIds.Add(r.InvoiceId);
                if (adjs.Count == 0)
                {
                    diffs.Add(new(TaxDiffType.MissingInBooks, e.Direction, label, e.AmountBeforeVat, null, e.VatAmount, null, e.VatAmount,
                        "Có hóa đơn điều chỉnh trên hệ thống HĐĐT nhưng chưa ghi sổ điều chỉnh tương ứng: lập và ghi sổ hóa đơn điều chỉnh (trả hàng, giảm giá, điều chỉnh tăng).", EInvoiceId: e.Id));
                    continue;
                }
                var a = adjs[0];
                matched++;
                var (aAmount, aVat) = (a.AmountBeforeVat, a.VatAmount);
                var legacyNature = e.AmountConvention == EInvoiceAmountConvention.Unknown
                    ? await db.EInvoiceDocuments.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && d.InvoiceId == a.InvoiceId
                        && d.Series == e.Series && d.Number == e.Number && d.Relation == EInvoiceRelation.Adjustment
                        && d.Status == EInvoiceDocStatus.Issued).Select(d => d.Nature).FirstOrDefaultAsync()
                    : EInvoiceAdjustNature.None;
                var signed = EInvoiceAmounts.SignedAdjustment(e, legacyNature);
                if (signed is null)
                {
                    diffs.Add(new(TaxDiffType.AdjustmentSignReviewNeeded, e.Direction, label, e.AmountBeforeVat, aAmount, e.VatAmount, aVat, 0,
                        "Dữ liệu HĐĐT cũ chưa xác định quy ước dấu/bản chất tăng giảm; đối chiếu chứng từ gốc trước khi kết luận khớp.", a.InvoiceId, e.Id));
                    continue;
                }
                var (eAmount, eVat) = signed.Value;
                if (aAmount != eAmount)
                    diffs.Add(new(TaxDiffType.AmountDifference, e.Direction, label, e.AmountBeforeVat, aAmount, e.VatAmount, aVat, aAmount - eAmount,
                        "Tiền hàng của hóa đơn điều chỉnh trong sổ khác HĐĐT: kiểm tra số tiền điều chỉnh từng dòng.", a.InvoiceId, e.Id));
                if (aVat != eVat)
                    diffs.Add(new(TaxDiffType.VatDifference, e.Direction, label, e.AmountBeforeVat, aAmount, e.VatAmount, aVat, aVat - eVat, "Thuế GTGT của hóa đơn điều chỉnh trong sổ khác HĐĐT.", a.InvoiceId, e.Id));
                if (BookTaxDate(a) < from || BookTaxDate(a) > to)
                    diffs.Add(new(TaxDiffType.PeriodDifference, e.Direction, label, e.AmountBeforeVat, aAmount, e.VatAmount, aVat, 0,
                        $"Hóa đơn điều chỉnh lập ngày {e.IssueDate.Vn()} nhưng hạch toán ngày {a.PostingDate.Vn()}: xác định đúng kỳ kê khai [CẦN XÁC MINH quy định kê khai bổ sung].", a.InvoiceId, e.Id));
                continue;
            }
            if (normal.Count == 0)
            {
                diffs.Add(new(TaxDiffType.MissingInBooks, e.Direction, label, e.AmountBeforeVat, null, e.VatAmount, null, e.VatAmount,
                    e.Direction == TaxDirection.Input ? "Có HĐĐT đầu vào nhưng chưa ghi sổ: kiểm tra hàng/dịch vụ đã nhận, ghi nhận nếu hợp lệ hoặc liên hệ người bán nếu không đúng."
                                                      : "Có HĐĐT đầu ra nhưng chưa ghi doanh thu: ghi nhận hóa đơn bán hoặc kiểm tra hóa đơn xuất nhầm.", EInvoiceId: e.Id));
                continue;
            }
            var b = normal[0];
            matched++;
            if (b.AmountBeforeVat != e.AmountBeforeVat)
                diffs.Add(new(TaxDiffType.AmountDifference, e.Direction, label, e.AmountBeforeVat, b.AmountBeforeVat, e.VatAmount, b.VatAmount, b.AmountBeforeVat - e.AmountBeforeVat,
                    "Tiền hàng trong sổ khác HĐĐT: kiểm tra đơn giá/số lượng/tỷ giá; điều chỉnh sổ hoặc yêu cầu hóa đơn điều chỉnh.", b.InvoiceId, e.Id));
            if (b.VatAmount != e.VatAmount)
                diffs.Add(new(TaxDiffType.VatDifference, e.Direction, label, e.AmountBeforeVat, b.AmountBeforeVat, e.VatAmount, b.VatAmount, b.VatAmount - e.VatAmount,
                    "Thuế GTGT trong sổ khác HĐĐT: kiểm tra thuế suất từng dòng.", b.InvoiceId, e.Id));
            if (BookTaxDate(b) < from || BookTaxDate(b) > to)
                diffs.Add(new(TaxDiffType.PeriodDifference, e.Direction, label, e.AmountBeforeVat, b.AmountBeforeVat, e.VatAmount, b.VatAmount, 0,
                    $"Hóa đơn lập ngày {e.IssueDate.Vn()} nhưng hạch toán ngày {b.PostingDate.Vn()}: xác định đúng kỳ kê khai [CẦN XÁC MINH quy định kê khai bổ sung].", b.InvoiceId, e.Id));
        }

        var einvoiceKeys = einvoices.Select(e => Key(e.Direction, e.SellerTaxCode, e.Series, e.Number)).ToHashSet();
        // Hóa đơn điều chỉnh cũng phải có HĐĐT riêng (kế toán trưởng chốt 22/12/2026); ngày xét là ngày kê khai (ngày nhận hóa đơn nếu có chứng cứ).
        foreach (var b in books.Where(b => BookTaxDate(b) >= from && BookTaxDate(b) <= to && !seenBookIds.Contains(b.InvoiceId)))
        {
            var adjustment = b.Purpose != InvoicePurpose.Normal;
            var label = $"{(b.Direction == TaxDirection.Input ? "Đầu vào" : "Đầu ra")}{(adjustment ? " (điều chỉnh)" : "")} {b.Number} {b.Series}/{b.InvoiceNo}";
            if (b.Direction == TaxDirection.Input && string.IsNullOrWhiteSpace(b.CounterpartyTaxCode))
            {
                diffs.Add(new(TaxDiffType.PartnerTaxCodeMissing, b.Direction, label, null, b.AmountBeforeVat, null, b.VatAmount, b.VatAmount,
                    $"Nhà cung cấp {b.CounterpartyName} chưa có mã số thuế trong danh mục: bổ sung để đối chiếu.", b.InvoiceId));
                continue;
            }
            var key = Key(b.Direction, b.Direction == TaxDirection.Output ? own : b.CounterpartyTaxCode, b.Series, b.InvoiceNo);
            if (einvoiceKeys.Contains(key)) continue; // issued in another period: reported above as period difference
            diffs.Add(new(TaxDiffType.MissingEInvoice, b.Direction, label, null, b.AmountBeforeVat, null, b.VatAmount, b.VatAmount,
                adjustment ? (b.Direction == TaxDirection.Input
                        ? "Sổ có hóa đơn điều chỉnh đầu vào nhưng không có trong dữ liệu HĐĐT: yêu cầu người bán lập hóa đơn điều chỉnh hoặc nhập bổ sung dữ liệu HĐĐT."
                        : "Sổ có hóa đơn điều chỉnh đầu ra nhưng không có HĐĐT tương ứng: phát hành hóa đơn điều chỉnh hoặc nhập bổ sung dữ liệu HĐĐT.")
                : b.Direction == TaxDirection.Input ? "Sổ có hóa đơn đầu vào nhưng không có trong dữ liệu HĐĐT: tra cứu hóa đơn trên hệ thống; không khấu trừ khi chưa xác thực."
                                                  : "Sổ có doanh thu nhưng không có HĐĐT tương ứng: kiểm tra việc xuất hóa đơn.", b.InvoiceId));
        }

        // TT91/2026 Điều 10(5), (6)(d): commercial rebates/returns/price changes are not invoice-error corrections. Unknown legacy reasons require review.
        // "Kỳ đã nộp" = có tờ khai GTGT trạng thái Đã nộp chứa ngày ghi sổ hóa đơn gốc và kết thúc trước ngày ghi sổ hóa đơn điều chỉnh.
        var adjustmentCutover = new DateOnly(2026, 7, 1);
        var filed = (await db.TaxDeclarations.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && d.TaxType == "GTGT" && d.Status == DeclarationStatus.Filed).Select(d => new { d.PeriodFrom, d.PeriodTo }).ToListAsync())
            .Concat(await db.TaxDossiers.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && d.TaxType == "GTGT"
                && (d.Status == TaxDossierStatus.Submitted || d.Status == TaxDossierStatus.Received || d.Status == TaxDossierStatus.Accepted)).Select(d => new { d.PeriodFrom, d.PeriodTo }).ToListAsync()).ToList();
        foreach (var b in books.Where(b => b.Purpose != InvoicePurpose.Normal && b.PostingDate >= from && b.PostingDate <= to && b.PostingDate >= adjustmentCutover && b.VatAmount != 0))
        {
            var adjustment = await db.CommercialInvoices.AsNoTracking().FirstAsync(i => i.Id == b.InvoiceId && i.CompanyId == ctx.CompanyId);
            var reason = adjustment.AdjustmentReason;
            if (reason == InvoiceAdjustmentReason.Unspecified && adjustment.Purpose == InvoicePurpose.Discount && adjustment.DiscountKind == DiscountKind.Trade)
                reason = InvoiceAdjustmentReason.CommercialRebate;
            if (reason is InvoiceAdjustmentReason.CommercialRebate or InvoiceAdjustmentReason.GoodsReturn or InvoiceAdjustmentReason.PriceChange) continue;
            var originalDate = await db.CommercialInvoices.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && i.Id == adjustment.AdjustsInvoiceId)
                .Select(i => (DateOnly?)i.PostingDate).FirstOrDefaultAsync();
            if (originalDate is not { } od) continue;
            if (reason == InvoiceAdjustmentReason.Unspecified)
            {
                diffs.Add(new(TaxDiffType.TaxTreatmentReviewNeeded, b.Direction, $"{b.Series}/{b.InvoiceNo}", null, b.AmountBeforeVat, null, b.VatAmount, 0,
                    "Chưa xác định lý do điều chỉnh: phân biệt sửa sai hóa đơn với CKTM/trả hàng/thay đổi giá trước khi chọn kỳ kê khai.", b.InvoiceId));
                continue;
            }
            var d = filed.FirstOrDefault(x => x.PeriodFrom <= od && od <= x.PeriodTo && x.PeriodTo < b.PostingDate);
            if (d is not null)
                diffs.Add(new(TaxDiffType.SupplementalFilingNeeded, b.Direction, $"{b.Series}/{b.InvoiceNo}", null, b.AmountBeforeVat, null, b.VatAmount, b.VatAmount,
                    $"Hóa đơn điều chỉnh ngày {b.PostingDate.Vn()} làm đổi thuế GTGT của kỳ {d.PeriodFrom.Vn()} – {d.PeriodTo.Vn()} đã nộp tờ khai: kiểm tra hồ sơ sửa sai và tờ khai bổ sung của kỳ gốc (không áp dụng cho CKTM theo doanh số/trả hàng/thay đổi giá).", b.InvoiceId));
        }

        var declaration = await db.TaxDeclarations.AsNoTracking().Include(d => d.Lines)
            .FirstOrDefaultAsync(d => d.CompanyId == ctx.CompanyId && d.TaxType == "GTGT" && d.PeriodFrom == from && d.PeriodTo == to);
        if (declaration is not null)
        {
            var inPeriod = books.Where(b => BookTaxDate(b) >= from && BookTaxDate(b) <= to).ToList();
            foreach (var l in declaration.Lines.Where(l => l.Measure != TaxMeasure.None))
            {
                var computed = Measure(inPeriod, l.Measure, l.VatRate);
                if (computed != l.DeclaredAmount)
                    diffs.Add(new(TaxDiffType.DeclarationDifference, null, $"Chỉ tiêu {l.IndicatorCode} – {l.Label}", null, computed, null, null, computed - l.DeclaredAmount,
                        "Số đã kê khai khác số trên sổ: kiểm tra kỳ kê khai, hóa đơn bổ sung; lập tờ khai bổ sung nếu cần [CẦN XÁC MINH]."));
            }
        }
        return new VatReconciliation(from, to, matched, diffs.OrderBy(d => d.Type).ThenBy(d => d.Key, StringComparer.Ordinal).ToList());
    }

    public async Task<TaxDeclaration> SaveDeclarationAsync(SessionContext ctx, DateOnly from, DateOnly to, IReadOnlyList<DeclarationLineInput> lines, long? expectedVersion = null)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        lines = lines.Select(l => l with { IndicatorCode = NormIndicator(l.IndicatorCode), Label = l.Label?.Trim() ?? "" }).ToList();
        if (lines.Any(l => l.IndicatorCode.Length == 0)) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi chỉ tiêu phải có mã.");
        if (lines.FirstOrDefault(l => l.Measure == TaxMeasure.None && l.VatRate != null) is { } noMeasure)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Chỉ tiêu {noMeasure.IndicatorCode} có thuế suất nhưng chưa chọn số để so với sổ.");
        if (to < from || lines.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ hoặc chỉ tiêu tờ khai không hợp lệ.");
        if (lines.GroupBy(l => l.IndicatorCode).FirstOrDefault(g => g.Count() > 1) is { } dup) throw new DomainException(ErrorCodes.ValidationFailed, $"Mã chỉ tiêu {dup.Key} bị trùng.");
        return await db.InTransactionAsync(async () =>
        {
            var d = await db.TaxDeclarations.Include(x => x.Lines).FirstOrDefaultAsync(x => x.CompanyId == ctx.CompanyId && x.TaxType == "GTGT" && x.PeriodFrom == from && x.PeriodTo == to);
            if (d is null)
            {
                d = new TaxDeclaration { Id = Ids.New(), CompanyId = ctx.CompanyId, PeriodFrom = from, PeriodTo = to, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
                db.TaxDeclarations.Add(d);
            }
            else if (d.Status == DeclarationStatus.Filed) throw new DomainException(ErrorCodes.LedgerImmutable, "Tờ khai đã đánh dấu đã nộp; không sửa.");
            // Hai người cùng lập tờ khai một kỳ: người lưu sau phải mở bản nháp hiện có, không ghi đè số của người trước.
            else if (expectedVersion != d.RowVersion)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, expectedVersion is null
                    ? "Kỳ này đã có bản nháp. Mở bản nháp đó để sửa, không lập đè." : "Bản nháp đã được người khác sửa. Tải lại danh sách rồi mở lại bản nháp.");
            else db.TaxDeclarationLines.RemoveRange(d.Lines);
            d.Lines = lines.Select(l => new TaxDeclarationLine { Id = Ids.New(), DeclarationId = d.Id, IndicatorCode = l.IndicatorCode, Label = l.Label, DeclaredAmount = l.DeclaredAmount, Measure = l.Measure, VatRate = l.VatRate }).ToList();
            db.TaxDeclarationLines.AddRange(d.Lines);
            d.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax_declaration.save", "tax_declaration", d.Id.ToString(), new { from, to, lines });
            await db.SaveChangesAsync();
            return d;
        });
    }

    /// <summary>Mã chỉ tiêu so trùng không phân biệt ngoặc vuông, khoảng trắng và chữ hoa/thường: "[23]", " 23 " và "23" là một.</summary>
    private static string NormIndicator(string? code) => TaxCodes.Normalize(code);

    /// <summary>Số tính sẵn từ hóa đơn đã ghi sổ của kỳ, theo chiều và thuế suất; dùng cùng cách tính với bước đối chiếu tờ khai nên số chưa sửa tay thì khớp.</summary>
    public async Task<IReadOnlyList<DeclarationSuggestion>> SuggestDeclarationAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ không hợp lệ.");
        var books = (await LedgerInvoicesAsync(ctx.CompanyId, from, to)).Where(b => BookTaxDate(b) >= from && BookTaxDate(b) <= to).ToList();
        var result = new List<DeclarationSuggestion>();
        foreach (var (dir, amount, vat) in new[] { (TaxDirection.Input, TaxMeasure.InputAmountBeforeVat, TaxMeasure.InputVat), (TaxDirection.Output, TaxMeasure.OutputAmountBeforeVat, TaxMeasure.OutputVat) })
        {
            foreach (var g in books.Where(b => b.Direction == dir).SelectMany(b => b.ByRate).GroupBy(kv => kv.Key).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var rate = decimal.TryParse(g.Key, System.Globalization.CultureInfo.InvariantCulture, out var r) ? r : (decimal?)null;
                result.Add(new(amount, rate, rate is null, g.Sum(x => x.Value.Amount)));
                if (rate is not null) result.Add(new(vat, rate, false, g.Sum(x => x.Value.Vat)));
            }
        }
        return result;
    }

    /// <summary>Records that the declaration was filed (outside this system) and freezes it.</summary>
    public async Task MarkFiledAsync(SessionContext ctx, Guid declarationId, string filingReference, DateOnly filedDate, long? expectedVersion = null)
    {
        ctx.RequireAny(Permissions.TaxResult, Permissions.ConfigManage);
        if (string.IsNullOrWhiteSpace(filingReference)) throw new DomainException(ErrorCodes.ValidationFailed, "Phải nhập mã giao dịch/số tham chiếu nộp tờ khai.");
        await db.InTransactionAsync(async () =>
        {
            var d = await db.TaxDeclarations.FirstOrDefaultAsync(x => x.Id == declarationId && x.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Tờ khai không tồn tại.");
            if (d.Status == DeclarationStatus.Filed) throw new DomainException(ErrorCodes.InvalidStateTransition, "Tờ khai đã đánh dấu đã nộp.");
            if (expectedVersion is { } seen && seen != d.RowVersion) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Bản nháp đã được sửa sau khi mở. Tải lại và xem số mới trước khi đánh dấu đã nộp.");
            d.Status = DeclarationStatus.Filed;
            d.FilingReference = filingReference;
            d.FiledDate = filedDate;
            d.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax_declaration.filed", "tax_declaration", d.Id.ToString(), new { filingReference, filedDate });
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Draft VAT position from the VAT accounts in the books (not an official computation).</summary>
    public async Task<VatPayableSummary> PayableSummaryAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var roles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && (m.RoleCode == "VAT_INPUT" || m.RoleCode == "VAT_OUTPUT"))
            .ToDictionaryAsync(m => m.RoleCode, m => m.AccountId);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToListAsync();
        var offsets = db.Vouchers.Where(v => v.CompanyId == ctx.CompanyId && v.SourceSystem == VatOffsetService.SourceSystem);
        async Task<decimal?> Movement(string role, Domain.Vouchers.Side side)
        {
            if (!roles.TryGetValue(role, out var acc)) return null;
            var ids = VatOffsetService.Subtree(accounts, acc).Select(a => a.Id).ToList();
            // Bút toán khấu trừ cuối kỳ (và bút toán đảo nó) chỉ bù trừ hai TK thuế với nhau, không phải thuế phát sinh.
            var sums = await (from l in db.JournalLines
                              join e in db.JournalEntries on l.JournalEntryId equals e.Id
                              where l.CompanyId == ctx.CompanyId && ids.Contains(l.AccountId) && l.PostingDate >= @from && l.PostingDate <= to
                                    && !offsets.Any(v => v.Id == e.VoucherId) && !db.Vouchers.Any(r => r.Id == e.VoucherId && offsets.Any(v => v.Id == r.ReversesVoucherId))
                              group l by l.Side into g select new { g.Key, T = g.Sum(x => x.Amount) }).ToListAsync();
            return sums.Where(s => s.Key == side).Sum(s => s.T) - sums.Where(s => s.Key != side).Sum(s => s.T);
        }
        var output = await Movement("VAT_OUTPUT", Domain.Vouchers.Side.Credit);
        var input = await Movement("VAT_INPUT", Domain.Vouchers.Side.Debit);
        string[] missing = [.. new[] { "VAT_OUTPUT", "VAT_INPUT" }.Where(r => !roles.ContainsKey(r))];
        if (missing.Length > 0)
            return new VatPayableSummary(from, to, output, input, null, $"Chưa đủ dữ liệu: chưa khai tài khoản cho vai trò {string.Join(", ", missing)} (Thiết lập → Vai trò tài khoản).") { MissingRoles = missing };
        return new VatPayableSummary(from, to, output, input, output - input,
            "Số liệu dự thảo từ sổ (phát sinh TK thuế GTGT trong kỳ); chưa tính số thuế còn được khấu trừ kỳ trước và các điều chỉnh. Không phải tờ khai chính thức.");
    }

    // ------------------------------------------------------------------

    private static DateOnly BookTaxDate(LedgerVatInvoice invoice)
        => invoice.Direction == TaxDirection.Input && invoice.ReceivedDate is { } received ? received : invoice.PostingDate;

    private async Task<List<LedgerVatInvoice>> LedgerInvoicesAsync(Guid companyId, DateOnly fromDate, DateOnly toDate)
    {
        var rows = await (from i in db.CommercialInvoices
                          join p in db.BusinessPartners on i.PartnerId equals p.Id
                          join receipt in db.DiscountSettlementInvoiceLinks on i.Id equals receipt.AdjustmentInvoiceId into receiptLinks
                          from receipt in receiptLinks.DefaultIfEmpty()
                          let taxDate = i.Kind == InvoiceKind.Purchase && receipt != null && receipt.ReceivedDate != null ? receipt.ReceivedDate.Value : i.PostingDate
                          where i.CompanyId == companyId && i.Status == InvoiceStatus.Posted && taxDate >= fromDate && taxDate <= toDate
                          select new { i, p.TaxCode, p.Name, ReceivedDate = i.Kind == InvoiceKind.Purchase && receipt != null ? receipt.ReceivedDate : null }).AsNoTracking().ToListAsync();
        var ids = rows.Select(r => r.i.Id).ToList();
        var lines = (await db.CommercialInvoiceLines.AsNoTracking().Where(l => ids.Contains(l.InvoiceId)).ToListAsync()).ToLookup(l => l.InvoiceId);
        var result = rows.Select(r =>
        {
            var sign = r.i.Purpose is InvoicePurpose.Return or InvoicePurpose.Discount ? -1 : 1;
            var fee = lines[r.i.Id].Where(l => l.IsPassThroughFee).Sum(l => l.FunctionalAmount);
            var ls = lines[r.i.Id].Where(l => !l.IsPassThroughFee).ToList();   // phí thu hộ không phải doanh thu tính thuế GTGT
            var byRate = ls.GroupBy(l => l.VatRate is { } v ? v.ToString("0.####") : "KCT")
                .ToDictionary(g => g.Key, g => (sign * g.Sum(x => x.FunctionalAmount), sign * g.Sum(x => x.VatAmount)));
            return new LedgerVatInvoice(r.i.Id, r.i.Number, r.i.Kind == InvoiceKind.Purchase ? TaxDirection.Input : TaxDirection.Output,
                r.TaxCode is null ? null : Norm(r.TaxCode), r.Name, r.i.InvoiceSeries, r.i.InvoiceNo, r.i.InvoiceDate, r.i.PostingDate, r.i.Purpose,
                sign * ls.Sum(x => x.FunctionalAmount), sign * ls.Sum(x => x.VatAmount), byRate, r.ReceivedDate, sign * fee);
        }).ToList();
        result.AddRange(await AdvanceInvoicesAsync(companyId, fromDate, toDate));
        return result.OrderBy(x => x.PostingDate).ThenBy(x => x.Number).ToList();
    }

    /// <summary>
    /// Hóa đơn GTGT mua vào kê trên bảng kê hoàn ứng, khi chứng từ quyết toán của đợt đã ghi sổ (ngày kê khai là ngày ghi sổ chứng từ quyết toán). Các dòng cùng người bán,
    /// ký hiệu, số hóa đơn gộp thành một hóa đơn; khóa là dòng bảng kê đầu tiên.
    /// </summary>
    private async Task<List<LedgerVatInvoice>> AdvanceInvoicesAsync(Guid companyId, DateOnly fromDate, DateOnly toDate)
    {
        var rows = await (from l in db.AdvanceSettlementLines.AsNoTracking()
                          join r in db.AdvanceSettlements.AsNoTracking() on l.SettlementId equals (Guid?)r.Id
                          join v in db.Vouchers.AsNoTracking() on r.VoucherId equals (Guid?)v.Id
                          join a in db.AdvanceRequests.AsNoTracking() on l.AdvanceId equals a.Id
                          where a.CompanyId == companyId && v.CompanyId == companyId && v.Status == Domain.Vouchers.VoucherStatus.Posted && v.PostingDate >= fromDate && v.PostingDate <= toDate
                                && l.InvoiceSeries != null && l.DocumentNo != null && l.DocumentDate != null
                          select new { l, v.PostingDate, Advance = a.Number, a.Id }).ToListAsync();
        if (rows.Count == 0) return [];
        var pids = rows.Where(x => x.l.PartnerId != null).Select(x => x.l.PartnerId!.Value).Distinct().ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => (p.TaxCode, p.Name));
        string? Tax(AdvanceSettlementLine l) => l.SellerTaxCode ?? (l.PartnerId is { } p && partners.TryGetValue(p, out var x) ? x.TaxCode : null);
        string Name(AdvanceSettlementLine l) => l.SellerName ?? (l.PartnerId is { } p && partners.TryGetValue(p, out var x) ? x.Name : "") ;
        return rows.GroupBy(x => (Tax: Norm(Tax(x.l)), Series: x.l.InvoiceSeries!.Trim(), No: x.l.DocumentNo!.Trim(), x.Id)).Select(g =>
        {
            var first = g.OrderBy(x => x.l.LineNo).First();
            var byRate = g.GroupBy(x => x.l.VatRate is { } v ? v.ToString("0.####") : "KCT").ToDictionary(k => k.Key, k => (k.Sum(x => x.l.Amount), k.Sum(x => x.l.VatAmount)));
            var tax = Tax(first.l);
            return new LedgerVatInvoice(first.l.Id, first.Advance, TaxDirection.Input, string.IsNullOrWhiteSpace(tax) ? null : Norm(tax), Name(first.l), g.Key.Series, g.Key.No,
                first.l.DocumentDate!.Value, g.Max(x => x.PostingDate), InvoicePurpose.Normal, g.Sum(x => x.l.Amount), g.Sum(x => x.l.VatAmount), byRate) { AdvanceId = first.Id };
        }).ToList();
    }

    private static decimal Measure(IEnumerable<LedgerVatInvoice> books, TaxMeasure m, decimal? rate)
    {
        var dir = m is TaxMeasure.InputAmountBeforeVat or TaxMeasure.InputVat ? TaxDirection.Input : TaxDirection.Output;
        var key = rate is { } r ? r.ToString("0.####") : null;
        decimal total = 0;
        foreach (var b in books.Where(b => b.Direction == dir))
            foreach (var (k, v) in b.ByRate.Where(kv => key is null || kv.Key == key))
                total += m is TaxMeasure.InputVat or TaxMeasure.OutputVat ? v.Vat : v.Amount;
        return total;
    }

    /// <summary>Trạng thái mới nhất đã lưu của các hóa đơn điện tử (một truy vấn); null sellerCodes = mọi hóa đơn của công ty.</summary>
    private async Task<Dictionary<Guid, EInvoiceStatus>> LatestStatusesAsync(Guid companyId, IReadOnlyCollection<string>? sellerCodes)
    {
        var records = db.EInvoiceRecords.Where(r => r.CompanyId == companyId);
        if (sellerCodes is not null)
        {
            var codes = sellerCodes.ToList();
            records = records.Where(r => codes.Contains(r.SellerTaxCode));
        }
        var rows = await (from s in db.EInvoiceStatusChanges
                          join r in records on s.EInvoiceId equals r.Id
                          select new { s.EInvoiceId, s.NewStatus, s.At }).AsNoTracking().ToListAsync();
        return rows.GroupBy(x => x.EInvoiceId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.At).First().NewStatus);
    }

    /// <summary>Đã lưu → thay đổi chưa lưu trong lô đang nhập → trạng thái gốc của hóa đơn.</summary>
    private EInvoiceStatus CurrentStatus(EInvoiceRecord e, Dictionary<Guid, EInvoiceStatus> saved)
        => saved.TryGetValue(e.Id, out var s) ? s
           : db.EInvoiceStatusChanges.Local.Where(c => c.EInvoiceId == e.Id).OrderByDescending(c => c.At).Select(c => (EInvoiceStatus?)c.NewStatus).FirstOrDefault()
             ?? e.Status;

    private static string Norm(string? taxCode) => (taxCode ?? "").Replace(" ", "").Trim();
}
