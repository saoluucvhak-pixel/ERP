using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Production;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

public sealed record InvoiceLineInput(decimal UnitPrice, Guid? StockDocumentId = null, int? StockLineNo = null, decimal? StockQuantity = null,
    PricingBasis Basis = PricingBasis.Quantity, decimal? Quantity = null, Guid? AccountId = null, decimal? VatRate = null, string? Description = null,
    Guid? OrderId = null, int? OrderLineNo = null,
    /// <summary>Chiết khấu thương mại ghi trên hóa đơn: tỷ lệ % trên tiền hàng, HOẶC số tiền (không nhập cả hai). Để trống thì lấy tỷ lệ của dòng đơn hàng gắn với dòng này (nếu có).</summary>
    decimal? DiscountPercent = null, decimal? DiscountAmount = null,
    /// <summary>Dịch vụ hoặc khoản thu hộ không gắn đơn hàng: tài khoản và loại dòng lấy theo mặt hàng.</summary>
    Guid? ItemId = null,
    /// <summary>Dòng thu hộ, phí nhà nước (chỉ hóa đơn bán): không chịu thuế GTGT, ghi Có tài khoản phải trả thu hộ.</summary>
    bool IsPassThroughFee = false, Guid? CostCenterId = null,
    /// <summary>Hóa đơn mua: dòng dịch vụ (không qua kho) là chi phí trực tiếp của hợp đồng bán này (vận chuyển, thuê ngoài, hoa hồng).</summary>
    Guid? SalesContractId = null);

public sealed record InvoiceInput(InvoiceKind Kind, Guid PartnerId, string InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, DateOnly PostingDate,
    string Description, IReadOnlyList<InvoiceLineInput> Lines, DateOnly? DueDate = null, string? Currency = null, decimal? ExchangeRate = null,
    decimal? PaymentDiscountPercent = null, int? PaymentDiscountDays = null,
    /// <summary>Lý do cố ý lập hóa đơn từ phiếu kho của đối tượng khác; chỉ có tác dụng với người có quyền invoice.partner_override và được ghi nhật ký.</summary>
    string? PartnerOverrideReason = null,
    /// <summary>Hóa đơn sẽ lấy ký hiệu và số từ nhà cung cấp hóa đơn điện tử khi phát hành (không nhập tay): lưu số tạm cho tới lúc phát hành.</summary>
    bool AwaitIssue = false,
    /// <summary>Hóa đơn thay thế: hóa đơn bán gốc đã ghi sổ bị thay. Khi hóa đơn này ghi sổ, hóa đơn gốc được đảo trong cùng giao dịch; số lượng nguồn của hóa đơn gốc không bị tính hai lần.</summary>
    Guid? ReplacesInvoiceId = null,
    /// <summary>Phần mở rộng điều khoản chiết khấu thanh toán (cơ sở tính, dung sai ngày, bậc phụ); để trống thì kế thừa đối tượng khi cũng kế thừa tỷ lệ/số ngày.</summary>
    string? PaymentDiscountOptions = null);

/// <summary>Phần chênh của hàng đã xuất ghi vào một tài khoản (nơi nhận hàng, hoặc giá vốn kèm lý do).</summary>
public sealed record PriceDifferenceIssued(string AccountCode, decimal Amount, string? Note);

public sealed record PriceDifferenceWarning(int LineNo, string ReceiptNumber, decimal ReceiptValue, decimal InvoiceValue, decimal Difference,
    decimal ReceiptQuantity, decimal QuantityInStock, decimal InventoryPart, decimal CogsPart, string Method, decimal IssuedAfterDate = 0,
    IReadOnlyList<IssueDestination>? Destinations = null, string Kind = PriceDifferenceWarning.Price, string? ItemCode = null,
    IReadOnlyList<PriceDifferenceStock>? Warehouses = null, IReadOnlyList<PriceDifferenceIssued>? IssuedTo = null)
{
    /// <summary>Hóa đơn lệch với phần giá trị phiếu nhập đã ghi sổ mà nó đối trừ.</summary>
    public const string Price = "Price";
    /// <summary>Dòng của phiếu nhập nháp không có trong hóa đơn nhưng sẽ vào sổ cùng phiếu, theo giá tạm trên phiếu (LineNo là số dòng của PHIẾU).</summary>
    public const string UninvoicedLine = "UninvoicedLine";
}

/// <summary>
/// Dòng phiếu kho chưa lập đủ hóa đơn TẠI NGÀY báo cáo. <c>InvoicedQuantity</c> / <c>RemainingQuantity</c>: theo hóa đơn đã ghi sổ và còn hiệu lực tại ngày đó.
/// <c>AvailableNow</c>: lượng còn lập được hóa đơn hôm nay (trừ cả hóa đơn ghi sau ngày báo cáo và hóa đơn nháp <c>DraftQuantity</c>). <c>RemainingValue</c>: chỉ chiều mua, phần hàng về chưa có hóa đơn còn treo tại ngày đó.
/// <c>HistoryIncomplete</c>: có hóa đơn đã đảo nhưng không tìm thấy bút toán đảo, nên chưa kết luận được số tại ngày.
/// </summary>
public sealed record UninvoicedLine(Guid StockDocumentId, string StockDocumentNumber, DateOnly PostingDate, int LineNo, Guid ItemId, string ItemCode,
    decimal Quantity, decimal InvoicedQuantity, decimal? Bdmt, Guid? PartnerId, decimal RemainingQuantity,
    string ItemName, string Unit, decimal? RemainingValue, decimal DraftQuantity, decimal AvailableNow, bool HistoryIncomplete);

/// <summary>
/// Purchase and sales invoices (master prompt §12–13). Account roles used (company configuration, never hard-coded):
/// AP_TRADE, AR_TRADE, GRNI (goods received not invoiced), VAT_INPUT, VAT_OUTPUT, SALES_REVENUE.
/// Purchase: stock receipts are carried on GRNI; the invoice moves GRNI to AP (+ input VAT). A Draft receipt is valued
/// from the invoice (BDMT × price) and posted with it. Sales: the issue already booked cost of goods; the invoice books
/// AR / revenue / output VAT. A stock line can never be invoiced beyond its quantity (no double revenue).
/// </summary>
public sealed partial class InvoiceService(HakDbContext db, AccountingEngine engine, StockService stock, AuditService audit, IClock clock)
{
    internal StockService Stock => stock;

    public const string Source = "HAK.INVOICE";
    /// <summary>Tài khoản phải trả các khoản thu hộ trên hóa đơn bán.</summary>
    public const string PassThroughRole = "PASSTHROUGH_FEE_PAYABLE";
    /// <summary>Ký hiệu tạm của hóa đơn chờ phát hành điện tử; được thay bằng ký hiệu và số thật của nhà cung cấp khi phát hành.</summary>
    public const string AwaitingSeries = "CHO-PHAT-HANH";

    public async Task<CommercialInvoice> CreateAsync(SessionContext ctx, InvoiceInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            if (input.ReplacesInvoiceId is { } replaced)
            {
                var orig = await db.CommercialInvoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == replaced && i.CompanyId == ctx.CompanyId)
                           ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn bị thay thế không tồn tại.");
                if (orig.Kind != input.Kind || orig.Purpose != InvoicePurpose.Normal || orig.Status != InvoiceStatus.Posted)
                    throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ thay thế hóa đơn thường cùng chiều đã ghi sổ.");
                if (await db.CommercialInvoices.AnyAsync(i => i.ReplacesInvoiceId == replaced && i.Status == InvoiceStatus.Draft))
                    throw new DomainException(ErrorCodes.DuplicateSource, $"Hóa đơn {orig.Number} đã có hóa đơn thay thế đang chờ; hủy bản đó trước.");
            }
            var (inv, fy, overrides) = await BuildAsync(ctx, input, null);
            inv.Number = await NextNumberAsync(ctx.CompanyId, fy, input.Kind == InvoiceKind.Purchase ? "HDM" : "HDB");
            db.CommercialInvoices.Add(inv);
            await audit.AppendAsync(ctx.CompanyId, ctx, "invoice.create", "invoice", inv.Id.ToString(),
                new { inv.Number, inv.Kind, inv.InvoiceSeries, inv.InvoiceNo, total = inv.Lines.Sum(x => x.FunctionalAmount + x.VatAmount) });
            await AuditOverridesAsync(ctx, inv, overrides);
            await db.SaveChangesAsync();
            return inv;
        });
    }

    /// <summary>
    /// Hóa đơn nghi trùng với nội dung sắp lưu: cùng chiều, đối tượng, loại tiền và tổng thanh toán, ngày hạch toán cách nhau không quá <see cref="VoucherSuspects.Days"/> ngày. Chỉ để nhắc, không chặn.
    /// Bỏ qua chính hóa đơn đang sửa, hóa đơn gốc đang được thay, hóa đơn điều chỉnh, đã hủy hoặc đã đảo.
    /// </summary>
    public async Task<IReadOnlyList<DocumentSuspect>> SuspectsAsync(SessionContext ctx, InvoiceInput input, Guid? excludeId = null)
    {
        ctx.Require(Permissions.InvoiceDocument);
        var editing = excludeId is null ? null : await db.CommercialInvoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == excludeId && i.CompanyId == ctx.CompanyId);
        if (editing?.ReplacesInvoiceId is { } replaced) input = input with { ReplacesInvoiceId = replaced };
        var draft = (await BuildAsync(ctx, input, editing)).Invoice;   // cùng cách tính tiền với lúc lưu, nên hai số so được với nhau
        var total = draft.Lines.Sum(l => l.Amount + l.VatAmount);
        if (total == 0) return [];
        var (from, to) = (input.PostingDate.AddDays(-VoucherSuspects.Days), input.PostingDate.AddDays(VoucherSuspects.Days));
        var near = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines)
            .Where(i => i.CompanyId == ctx.CompanyId && i.Kind == draft.Kind && i.PartnerId == draft.PartnerId && i.Currency == draft.Currency && i.Purpose == InvoicePurpose.Normal
                && i.PostingDate >= from && i.PostingDate <= to && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted) && i.Id != excludeId && i.Id != draft.ReplacesInvoiceId)
            .ToListAsync();
        return near.Where(i => i.Lines.Sum(l => l.Amount + l.VatAmount) == total)
            .OrderBy(i => Math.Abs(i.PostingDate.DayNumber - input.PostingDate.DayNumber)).ThenBy(i => i.Number).Take(VoucherSuspects.Max)
            .Select(i => new DocumentSuspect(i.Id, i.InvoiceSeries == AwaitingSeries ? i.Number : $"{i.Number} (HĐ {i.InvoiceSeries}/{i.InvoiceNo})", i.PostingDate, i.Description, i.Status.ToString(), total)).ToList();
    }

    /// <summary>
    /// Sửa hóa đơn nháp đúng ID và số nội bộ: tính lại toàn bộ tiền, thuế; phần còn lập được của nguồn loại chính hóa đơn này ra. Hóa đơn đang phát hành điện tử, điều chỉnh, thay thế không sửa ở đây.
    /// Người sửa thành người lập để kiểm soát hai người không bị lách.
    /// </summary>
    public async Task<CommercialInvoice> UpdateDraftAsync(SessionContext ctx, Guid invoiceId, long expectedRowVersion, InvoiceInput input)
    {
        ctx.Require(Permissions.InvoiceDocument);
        return await db.InTransactionAsync(async () =>
        {
            var inv = await db.CommercialInvoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn không tồn tại.");
            RowVersionCheck.Require(expectedRowVersion, inv.RowVersion, $"Hóa đơn {inv.Number}");
            if (inv.Status != InvoiceStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number} không còn là nháp; hóa đơn đã ghi sổ thì điều chỉnh, thay thế hoặc đảo.");
            if (inv.Purpose != InvoicePurpose.Normal)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number} là hóa đơn điều chỉnh hoặc trả hàng; sửa ở form điều chỉnh của hóa đơn gốc.");
            if (input.Kind != inv.Kind || input.ReplacesInvoiceId is { } other && other != inv.ReplacesInvoiceId) throw new DomainException(ErrorCodes.ValidationFailed, "Không đổi được chiều mua / bán hay loại của hóa đơn; hãy hủy và lập hóa đơn mới.");
            if (inv.ReplacesInvoiceId is { } originalId)
            {
                // Hóa đơn thay thế giữ liên kết với hóa đơn gốc; lượng nguồn tính chung một lần với hóa đơn gốc (SourceHolds) nên sửa nháp không giải phóng cũng không giữ thêm.
                input = input with { ReplacesInvoiceId = originalId };
                var original = await db.CommercialInvoices.AsNoTracking().FirstAsync(i => i.Id == originalId);
                if (original.Status != InvoiceStatus.Posted) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn gốc {original.Number} không còn ở trạng thái đã ghi sổ; hủy bản nháp thay thế này.");
                if (input.PostingDate < original.PostingDate || input.InvoiceDate < original.InvoiceDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày lập và ngày hạch toán hóa đơn thay thế không được trước hóa đơn gốc.");
            }
            var issued = await EditableEInvoicesAsync(inv);
            var (next, fy, overrides) = await BuildAsync(ctx, input, inv);
            if (inv.PostingDate < fy.StartDate || inv.PostingDate > fy.EndDate)
                throw new DomainException(ErrorCodes.ValidationFailed, "Không chuyển hóa đơn sang năm tài chính khác (số chứng từ theo năm).");
            var before = Snapshot(inv);
            db.CommercialInvoiceLines.RemoveRange(inv.Lines);
            db.Entry(inv).CurrentValues.SetValues(next);
            inv.Lines = next.Lines;
            db.CommercialInvoiceLines.AddRange(inv.Lines);
            foreach (var d in issued) d.IssueDate = inv.InvoiceDate;   // lần phát hành bị từ chối sẽ gửi lại theo nội dung đã sửa
            await audit.AppendAsync(ctx.CompanyId, ctx, "invoice.update", "invoice", inv.Id.ToString(), new { inv.Number, before, after = Snapshot(inv) }, inv.RowVersion);
            await AuditOverridesAsync(ctx, inv, overrides);
            await db.SaveChangesAsync();
            return inv;
        });
    }

    /// <summary>Các lần phát hành điện tử của hóa đơn nháp; chỉ sửa được khi mọi lần đều bị từ chối.</summary>
    private async Task<List<Hak.Domain.Tax.EInvoiceDocument>> EditableEInvoicesAsync(CommercialInvoice inv)
    {
        var issued = await db.EInvoiceDocuments.Where(d => d.InvoiceId == inv.Id && d.CompanyId == inv.CompanyId).ToListAsync();
        return issued.All(d => d.Status == Hak.Domain.Tax.EInvoiceDocStatus.Rejected) ? issued
            : throw new DomainException(ErrorCodes.InvalidStateTransition, "Hóa đơn đang phát hành hoặc đã phát hành điện tử; đối soát kết quả trước, nội dung đã gửi không được sửa.");
    }

    private static object Snapshot(CommercialInvoice i) => new
    {
        i.PartnerId, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, i.PostingDate, i.DueDate, i.Currency, i.ExchangeRate, i.Description, i.PaymentDiscountPercent, i.PaymentDiscountDays, i.DiscountKind, i.AdjustmentReason,
        lines = i.Lines.OrderBy(l => l.LineNo).Select(l => new { l.LineNo, l.AdjustsLineNo, l.StockDocumentId, l.StockLineNo, l.StockQuantity, l.BasisQuantity, l.UnitPrice, l.Amount, l.VatRate, l.VatAmount, l.AccountId, l.IsPassThroughFee, l.CostCenterId }).ToList(),
    };

    private async Task AuditOverridesAsync(SessionContext ctx, CommercialInvoice inv, List<string> documents)
    {
        if (documents.Count > 0)
            await audit.AppendAsync(ctx.CompanyId, ctx, "invoice.partner_override", "invoice", inv.Id.ToString(), new { inv.Number, reason = inv.PartnerOverrideReason, documents });
    }

    /// <summary>Kiểm tra đầu vào và dựng hóa đơn (chưa gắn vào DbContext). <paramref name="existing"/>: hóa đơn nháp đang sửa, giữ ID, số nội bộ và số tạm chờ phát hành.</summary>
    private async Task<(CommercialInvoice Invoice, FiscalYear Year, List<string> Overrides)> BuildAsync(SessionContext ctx, InvoiceInput input, CommercialInvoice? existing)
    {
        if (input.Lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Hóa đơn chưa có dòng.");
        if (!input.AwaitIssue && (string.IsNullOrWhiteSpace(input.InvoiceNo) || string.IsNullOrWhiteSpace(input.InvoiceSeries)))
            throw new DomainException(ErrorCodes.ValidationFailed, "Phải nhập ký hiệu và số hóa đơn.");
        if (string.IsNullOrWhiteSpace(input.Description)) throw new DomainException(ErrorCodes.ValidationFailed, "Diễn giải bắt buộc.");
        if (input.AwaitIssue && input.Kind != InvoiceKind.Sales) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ hóa đơn bán do công ty phát hành; hóa đơn mua nhận từ nhà cung cấp.");
        if (!await db.BusinessPartners.AnyAsync(p => p.Id == input.PartnerId && p.CompanyId == ctx.CompanyId))
            throw new DomainException(ErrorCodes.PartnerWrongCompany, "Đối tượng không thuộc công ty.");
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
        var (currency, rate, curDp, funcDp) = await CurrencyAsync(company, input.Currency, input.ExchangeRate);
        if (!input.AwaitIssue) await CheckDuplicateAsync(ctx.CompanyId, input.Kind, input.PartnerId, input.InvoiceSeries.Trim(), input.InvoiceNo.Trim(), existing?.Id);

        var fy = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate <= input.PostingDate && f.EndDate >= input.PostingDate)
                 ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa ngày {input.PostingDate.Vn()}.");
        // Chiết khấu thanh toán: lấy điều khoản nhập tay, nếu để trống thì điền sẵn theo đối tượng.
        var partnerTerms = await db.BusinessPartners.AsNoTracking().Where(p => p.Id == input.PartnerId).Select(p => new { p.PaymentDiscountPercent, p.PaymentDiscountDays, p.PaymentDiscountOptions }).FirstAsync();
        var inheritsTerms = input.PaymentDiscountPercent is null && input.PaymentDiscountDays is null;
        var discPct = input.PaymentDiscountPercent ?? (input.PaymentDiscountDays is null ? partnerTerms.PaymentDiscountPercent : null);
        var discDays = input.PaymentDiscountDays ?? (input.PaymentDiscountPercent is null ? partnerTerms.PaymentDiscountDays : null);
        // Sửa nháp mà không đổi tỷ lệ, số ngày thì giữ phần mở rộng (bậc, cơ sở, dung sai) đã chụp khi lập.
        var sameTerms = existing is not null && !inheritsTerms && (discPct, discDays) == (existing.PaymentDiscountPercent, existing.PaymentDiscountDays);
        var discOptions = !string.IsNullOrWhiteSpace(input.PaymentDiscountOptions) ? input.PaymentDiscountOptions.Trim() : inheritsTerms ? partnerTerms.PaymentDiscountOptions : sameTerms ? existing!.PaymentDiscountOptions : null;
        if ((discPct is null) != (discDays is null)) throw new DomainException(ErrorCodes.ValidationFailed, "Chiết khấu thanh toán phải nhập đủ cả tỷ lệ % và số ngày.");
        if (discPct is { } dp0 && (dp0 <= 0 || dp0 > 100 || discDays is < 1 or > 365)) throw new DomainException(ErrorCodes.ValidationFailed, "Chiết khấu thanh toán: tỷ lệ lớn hơn 0 đến 100%, số ngày từ 1 đến 365.");
        _ = PaymentTerms.From(discPct, discDays, discOptions);   // kiểm tra hợp lệ (bậc, cơ sở, dung sai)
        var keepsTemp = existing?.InvoiceSeries == AwaitingSeries;
        var inv = new CommercialInvoice
        {
            PaymentDiscountPercent = discPct, PaymentDiscountDays = discDays, PaymentDiscountOptions = discOptions, ReplacesInvoiceId = input.ReplacesInvoiceId,
            Id = existing?.Id ?? Ids.New(), CompanyId = ctx.CompanyId, Kind = input.Kind, Number = existing?.Number ?? "",
            InvoiceSeries = input.AwaitIssue ? AwaitingSeries : input.InvoiceSeries.Trim(),
            InvoiceNo = !input.AwaitIssue ? input.InvoiceNo.Trim() : keepsTemp ? existing!.InvoiceNo : "CHO-" + Ids.New().ToString("N")[..12],
            InvoiceDate = input.InvoiceDate, PostingDate = input.PostingDate, DueDate = input.DueDate, PartnerId = input.PartnerId,
            Currency = currency, ExchangeRate = rate, Description = input.Description.Trim(), CreatedAt = existing?.CreatedAt ?? clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = (existing?.RowVersion ?? 0) + 1,
        };
        var overrides = new List<string>();
        foreach (var l in input.Lines)
            inv.Lines.Add(await BuildLineAsync(ctx, inv, l, inv.Lines.Count + 1, curDp, funcDp, input.PartnerOverrideReason, overrides));
        await CheckTotalsAgainstSourcesAsync(ctx.CompanyId, inv);
        if (overrides.Count > 0) inv.PartnerOverrideReason = input.PartnerOverrideReason!.Trim();
        return (inv, fy, overrides);
    }

    /// <summary>
    /// Posts the invoice (and, for purchases, any Draft receipt it values) in one transaction. Re-checks quantities
    /// and BDMT against the current measurements so a superseded certificate cannot be invoiced at a stale value.
    /// </summary>
    /// <summary>
    /// Price differences the posting would book (purchase invoices against receipts already posted at another value):
    /// the part still in stock adjusts inventory, the part already issued goes to cost of goods sold (role COGS).
    /// Shown to the user before posting; posting requires explicit acknowledgement when this list is not empty.
    /// </summary>
    public async Task<IReadOnlyList<PriceDifferenceWarning>> PriceDifferencesAsync(SessionContext ctx, Guid invoiceId, IReadOnlyList<InvoiceAdvance>? advances = null)
    {
        ctx.Require(Permissions.VoucherView);
        var inv = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId)
                  ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn không tồn tại.");
        if (inv.Status == InvoiceStatus.Draft) await ApplyAdvancesAsync(inv, advances ?? [], false);
        return await PriceDifferencesAsync(ctx, inv);
    }

    private async Task<IReadOnlyList<PriceDifferenceWarning>> PriceDifferencesAsync(SessionContext ctx, CommercialInvoice inv)
    {
        var result = new List<PriceDifferenceWarning>();
        if (inv.Kind != InvoiceKind.Purchase || inv.Purpose != InvoicePurpose.Normal) return result;
        var shares = await ReceiptSharesAsync(inv);
        var cogs = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "COGS").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        var dp = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Join(db.Currencies, c => c.FunctionalCurrency, x => x.Code, (c, x) => x.DecimalPlaces).FirstAsync();
        foreach (var l in inv.Lines.Where(x => x.StockDocumentId is not null).OrderBy(x => x.LineNo))
        {
            if (!shares.TryGetValue(l.Id, out var share)) continue;                         // phiếu còn nháp: hóa đơn đặt giá, không có chênh lệch
            var (receipt, rl, value) = share;
            var diff = l.BookAmount - value;
            if (diff == 0) continue;
            var split = await stock.PriceDifferenceSplitAsync(ctx.CompanyId, receipt.Id, rl.LineNo, diff, inv.PostingDate);
            result.Add(new PriceDifferenceWarning(l.LineNo, receipt.Number, value, l.BookAmount, diff, split.ReceiptQuantity, split.QuantityInStock,
                split.InStockPart, split.IssuedPart, split.Method.ToString(),
                split.IssuedPart == 0 ? 0 : await stock.IssuedAfterAsync(ctx.CompanyId, split.ReceiptMovementId, inv.PostingDate),
                split.IssuedPart == 0 ? [] : await stock.IssueDestinationsAsync(ctx.CompanyId, split.ReceiptMovementId, inv.PostingDate),
                Warehouses: split.Stock,
                IssuedTo: split.IssuedPart == 0 || cogs is null ? null : (await stock.IssuedSharesAsync(ctx.CompanyId, split, inv.PostingDate, cogs.Value, dp)).Parts.Select(p => new PriceDifferenceIssued(p.AccountCode, p.Amount, p.Note)).ToList()));
        }
        // Phiếu nhập nháp được ghi sổ CẢ PHIẾU cùng hóa đơn: dòng nào không có trong hóa đơn sẽ vào kho theo giá tạm (có thể là 0), người ghi sổ phải thấy trước.
        var docIds = inv.Lines.Select(l => l.StockDocumentId).OfType<Guid>().Distinct().ToList();
        var outside = (await (from d in db.StockDocuments
                              join rl in db.StockDocumentLines on d.Id equals rl.DocumentId
                              join i in db.Items on rl.ItemId equals i.Id
                              where docIds.Contains(d.Id) && d.Status == StockDocumentStatus.Draft
                              select new { d.Id, d.Number, rl.LineNo, rl.Quantity, rl.Amount, i.Code }).AsNoTracking().ToListAsync())
            .Where(x => !inv.Lines.Any(l => l.StockDocumentId == x.Id && l.StockLineNo == x.LineNo)).OrderBy(x => x.Number, StringComparer.Ordinal).ThenBy(x => x.LineNo);
        result.AddRange(outside.Select(x => new PriceDifferenceWarning(x.LineNo, x.Number, x.Amount ?? 0, 0, 0, x.Quantity, 0, 0, 0, "", Kind: PriceDifferenceWarning.UninvoicedLine, ItemCode: x.Code)));
        return result;
    }

    private sealed record ReceiptShare(StockDocument Receipt, StockDocumentLine Line, decimal Value);

    /// <summary>
    /// Phần giá trị của dòng phiếu nhập ĐÃ GHI SỔ mà mỗi dòng hóa đơn đối trừ khỏi hàng về chưa có hóa đơn: theo tỷ lệ số lượng, riêng dòng lấy hết số còn lại nhận toàn bộ giá trị còn lại
    /// nên không có số lẻ treo lại. Chỉ tính hóa đơn khác đang còn ghi sổ; hóa đơn nháp đã giữ số lượng nhưng chưa đối trừ giá trị.
    /// </summary>
    private async Task<Dictionary<Guid, ReceiptShare>> ReceiptSharesAsync(CommercialInvoice inv)
    {
        var docIds = inv.Lines.Select(l => l.StockDocumentId).OfType<Guid>().Distinct().ToList();
        var receipts = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).Where(d => docIds.Contains(d.Id) && d.Status == StockDocumentStatus.Posted).ToDictionaryAsync(d => d.Id);
        var posted = await (from l in db.CommercialInvoiceLines
                            join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                            where i.CompanyId == inv.CompanyId && i.Kind == InvoiceKind.Purchase && i.Purpose == InvoicePurpose.Normal && i.Status == InvoiceStatus.Posted
                                  && i.Id != inv.Id && i.Id != inv.ReplacesInvoiceId && l.StockDocumentId != null && docIds.Contains(l.StockDocumentId.Value)
                            select new { Doc = l.StockDocumentId!.Value, l.StockLineNo, l.StockQuantity, l.ReceiptValue }).AsNoTracking().ToListAsync();
        var dp = await (from x in db.Companies join c in db.Currencies on x.FunctionalCurrency equals c.Code where x.Id == inv.CompanyId select c.DecimalPlaces).FirstAsync();
        var result = new Dictionary<Guid, ReceiptShare>();
        foreach (var g in inv.Lines.Where(l => l.StockDocumentId is { } d && receipts.ContainsKey(d)).GroupBy(l => (Doc: l.StockDocumentId!.Value, l.StockLineNo)))
        {
            var receipt = receipts[g.Key.Doc];
            var rl = receipt.Lines.Single(x => x.LineNo == g.Key.StockLineNo);
            var total = rl.Amount ?? 0;
            var others = posted.Where(x => x.Doc == g.Key.Doc && x.StockLineNo == g.Key.StockLineNo).ToList();
            var quantity = others.Sum(x => x.StockQuantity ?? 0);
            var left = total - others.Sum(x => x.ReceiptValue ?? total);
            foreach (var l in g.OrderBy(x => x.LineNo))
            {
                quantity += l.StockQuantity ?? 0;
                var value = quantity >= rl.Quantity ? left : Math.Min(left, MoneyMath.Round(total * (l.StockQuantity ?? 0) / rl.Quantity, dp));
                left -= value;
                result[l.Id] = new ReceiptShare(receipt, rl, value);
            }
        }
        return result;
    }

    public async Task<CommercialInvoice> PostAsync(SessionContext ctx, Guid invoiceId, bool acknowledgePriceDifferences = false, long? expectedRowVersion = null,
        IReadOnlyList<InvoiceAdvance>? advances = null, bool oldestAdvancesFirst = false)
    {
        ctx.Require(Permissions.VoucherPost);
        return await db.InTransactionAsync(async () =>
        {
            var inv = await db.CommercialInvoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn không tồn tại.");
            if (expectedRowVersion is { } rv && inv.RowVersion != rv)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Hóa đơn {inv.Number} đã được thay đổi (phiên bản {inv.RowVersion}, bạn đang xem phiên bản {rv}). Vui lòng tải lại.");
            if (inv.Status != InvoiceStatus.Draft)
                throw new DomainException(inv.Status == InvoiceStatus.Posted ? ErrorCodes.AlreadyPosted : ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number} ở trạng thái {inv.Status}.");
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            if (company.RequireDistinctApprover && inv.CreatedBy == ctx.UserId)
                throw new DomainException(ErrorCodes.SodViolation, "Người ghi sổ hóa đơn không được trùng người lập.");
            if (inv.InvoiceSeries == AwaitingSeries)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Hóa đơn {inv.Number} đang chờ phát hành điện tử: ký hiệu và số do nhà cung cấp cấp khi phát hành. Dùng Phát hành hóa đơn điện tử, không ghi sổ với số tạm.");
            await CheckDuplicateAsync(ctx.CompanyId, inv.Kind, inv.PartnerId, inv.InvoiceSeries, inv.InvoiceNo, inv.Id);
            if (inv.Purpose != InvoicePurpose.Normal) return await PostAdjustmentCoreAsync(ctx, inv);
            var priorAllocations = await CaptureReplacementAllocationsAsync(ctx, inv);
            if (inv.ReplacesInvoiceId is not null) advances = await AppliedAdvancesAsync(inv);   // giữ khoản ứng trước của hóa đơn bị thay
            if (inv.ReplacesInvoiceId is { } replaced)
            {
                // Thay thế: đảo hóa đơn gốc ngay trước khi ghi sổ hóa đơn mới, cùng một giao dịch. Nếu bước nào lỗi (kỳ khóa, còn điều chỉnh…) thì cả hai đều không đổi.
                await ReverseAsync(ctx, replaced, inv.PostingDate, $"Thay thế bằng hóa đơn {inv.InvoiceSeries}/{inv.InvoiceNo}");
            }
            var applied = await ApplyAdvancesAsync(inv, advances, oldestAdvancesFirst);
            var warnings = await PriceDifferencesAsync(ctx, inv);
            if (warnings.Count > 0 && !acknowledgePriceDifferences)
            {
                var prices = warnings.Where(w => w.Kind == PriceDifferenceWarning.Price).ToList();
                var outside = warnings.Count - prices.Count;
                throw new DomainException(ErrorCodes.PriceDifference,
                    (prices.Count == 0 ? "" : $"Hóa đơn lệch giá với {prices.Count} dòng phiếu nhập đã ghi sổ (tổng {prices.Sum(w => w.Difference)}): " +
                    $"điều chỉnh tồn kho {prices.Sum(w => w.InventoryPart)}, điều chỉnh giá vốn {prices.Sum(w => w.CogsPart)}. ") +
                    (outside == 0 ? "" : $"Phiếu nhập nháp còn {outside} dòng không có trong hóa đơn, sẽ vào sổ kho theo giá tạm. ") + "Xác nhận để ghi sổ.",
                    warnings.Select(w => new ValidationError(ErrorCodes.PriceDifference, w.Kind == PriceDifferenceWarning.UninvoicedLine
                        ? $"Phiếu {w.ReceiptNumber} dòng {w.LineNo} ({w.ItemCode}): {w.ReceiptQuantity} chưa có hóa đơn, vào kho theo giá tạm {w.ReceiptValue}"
                        : $"Phiếu {w.ReceiptNumber}: nhập kho {w.ReceiptValue}, hóa đơn {w.InvoiceValue}, chênh {w.Difference} → tồn kho {w.InventoryPart} (còn {w.QuantityInStock}/{w.ReceiptQuantity}{string.Concat((w.Warehouses ?? []).Where(x => x.Moved).Select(x => $", kho {x.WarehouseCode} nhận {x.Amount}"))}), giá vốn {w.CogsPart}", w.LineNo)).ToList());
            }
            var itemAccounts = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).Where(i => i.InventoryAccountId != null).ToDictionaryAsync(i => i.Id, i => i.InventoryAccountId!.Value);

            var roles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId).ToDictionaryAsync(m => m.RoleCode, m => m.AccountId);
            Guid Role(string code) => roles.TryGetValue(code, out var id) ? id
                : throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {code}.");

            await CheckTotalsAgainstSourcesAsync(ctx.CompanyId, inv);
            var gl = new List<VoucherLineInput>();
            var inherited = new List<Guid?>();   // L2: bộ phận đã ghi trên dòng xuất (phần chuyển giá vốn) là kế thừa, đã ngừng dùng vẫn ghi được
            var runShifts = new Dictionary<Guid, List<VoucherLineInput>>();   // T5: giá do lần tính giá cuối tháng cho thì phần chuyển là chứng từ riêng của lần tính đó
            foreach (var l in inv.Lines.OrderBy(x => x.LineNo)) await RecheckLineAsync(ctx, inv, l);
            if (inv.Kind == InvoiceKind.Purchase) await PostDraftReceiptsAsync(ctx, inv, () => Role("GRNI"));
            var shares = inv.Kind == InvoiceKind.Purchase ? await ReceiptSharesAsync(inv) : [];
            foreach (var l in inv.Lines.OrderBy(x => x.LineNo))
            {
                if (inv.Kind == InvoiceKind.Purchase)
                {
                    var debit = l.StockDocumentId is null ? l.AccountId!.Value : Role("GRNI");
                    if (l.StockDocumentId is not null)
                    {
                        var (receipt, rl, receiptValue) = shares[l.Id];
                        l.ReceiptValue = receiptValue;
                        if (rl.CounterAccountId != Role("GRNI"))
                            throw new DomainException(ErrorCodes.PriceDifference,
                                $"Dòng {l.LineNo}: phiếu {receipt.Number} không ghi vào TK hàng về chưa có hóa đơn; không đối trừ tự động được.");
                        var diff = l.BookAmount - receiptValue;
                        if (diff != 0)
                        {
                            // Hàng còn tồn: giá trị tồn kho. Hàng đã xuất: theo nơi nhận hàng (anh duyệt 30/12/2026, thay quyết định 15/10/2026 cho phần đã xuất vào sản xuất, sửa chữa).
                            var split = await AdjustReceiptToIssuedAsync(ctx, receipt.Id, rl.LineNo, diff, inv.PostingDate, inv.Id, $"Chênh lệch giá HĐ {inv.InvoiceSeries}/{inv.InvoiceNo}", Role("COGS"));
                            gl.Add(new VoucherLineInput(Role("GRNI"), Side.Debit, receiptValue, inv.PartnerId, Description: l.Description));
                            if (split.Split.InStockPart != 0)
                                gl.Add(new VoucherLineInput(itemAccounts[rl.ItemId], split.Split.InStockPart > 0 ? Side.Debit : Side.Credit, Math.Abs(split.Split.InStockPart),
                                    Description: $"Điều chỉnh giá trị tồn kho theo HĐ {inv.InvoiceNo}"));
                            gl.AddRange(IssuedLines(split.Parts, $"hàng đã xuất theo HĐ {inv.InvoiceNo}"));
                            continue;
                        }
                    }
                    // GRNI is followed per supplier (company decision 16/10/2026: a 331 detail account), as the receipt posted it.
                    gl.Add(new VoucherLineInput(debit, Side.Debit, l.BookAmount, l.StockDocumentId is null ? null : inv.PartnerId, Description: l.Description, CostCenterId: l.StockDocumentId is null ? l.CostCenterId : null,
                        SalesContractId: l.StockDocumentId is null ? l.SalesContractId : null));
                }
                else
                {
                    var revenue = l.AccountId ?? Role("SALES_REVENUE");
                    gl.Add(new VoucherLineInput(revenue, Side.Credit, l.BookAmount, Description: l.Description, CostCenterId: l.CostCenterId));
                    // Giá vốn theo bộ phận của dòng hóa đơn bán (anh duyệt 30/12/2026): chuyển phần giá vốn đã ghi theo bộ phận của phiếu xuất sang bộ phận của dòng này.
                    if (l.StockDocumentId is { } issueId && l.StockLineNo is { } issueLine)
                    {
                        var shift = await stock.CogsCenterShiftAsync(ctx.CompanyId, issueId, issueLine, l.StockQuantity ?? l.BasisQuantity, l.CostCenterId, $"Giá vốn theo bộ phận của HĐ {inv.InvoiceNo}");
                        if (shift.CostingRunId is { } run)
                        {
                            if (!runShifts.TryGetValue(run, out var moves)) runShifts[run] = moves = [];
                            moves.AddRange(shift.Lines);
                        }
                        else
                        {
                            gl.AddRange(shift.Lines);
                            if (shift.Lines.Count == 2) inherited.Add(shift.Lines[1].CostCenterId);
                        }
                    }
                }
            }
            var vat = inv.Lines.Sum(x => x.VatAmount);
            var total = inv.Lines.Sum(x => x.FunctionalAmount) + vat;
            if (inv.Kind == InvoiceKind.Purchase)
            {
                if (vat > 0) gl.Add(new VoucherLineInput(Role("VAT_INPUT"), Side.Debit, vat, Description: "Thuế GTGT đầu vào"));
                gl.AddRange(await PartnerLinesAsync(ctx.CompanyId, inv, Role("AP_TRADE"), Side.Credit, $"HĐ {inv.InvoiceSeries}/{inv.InvoiceNo}", inv.DueDate, null, advances: applied));
            }
            else
            {
                gl.InsertRange(0, await PartnerLinesAsync(ctx.CompanyId, inv, Role("AR_TRADE"), Side.Debit, $"HĐ {inv.InvoiceSeries}/{inv.InvoiceNo}", inv.DueDate, null, advances: applied));
                if (vat > 0) gl.Add(new VoucherLineInput(Role("VAT_OUTPUT"), Side.Credit, vat, Description: "Thuế GTGT đầu ra"));
            }
            gl.RemoveAll(x => x.Amount == 0);

            var v = await engine.WithInheritedCentersAsync(inherited, () => engine.PostSystemVoucherAsync(ctx, new VoucherInput(inv.Kind == InvoiceKind.Purchase ? VoucherTypes.PurchaseInvoice : VoucherTypes.SalesInvoice,
                inv.InvoiceDate, inv.PostingDate, $"{inv.Description} (HĐ {inv.InvoiceSeries}/{inv.InvoiceNo})", gl, SourceSystem: Source, SourceId: inv.Id.ToString())));
            inv.VoucherId = v.Id;
            foreach (var (run, moves) in runShifts.Where(x => x.Value.Count > 0)) await stock.PostRunCenterShiftAsync(ctx, run, inv, moves);
            await ReallocateReplacementAsync(ctx, inv, priorAllocations);
            inv.Status = InvoiceStatus.Posted;
            inv.PostedBy = ctx.UserId;
            inv.PostedAt = clock.UtcNow;
            inv.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "invoice.post", "invoice", inv.Id.ToString(),
                new { inv.Number, voucher = v.Number, total, priceDifferencesAcknowledged = warnings, advances = applied.Select(a => new { a.Line.Id, a.Foreign, a.Book }) }, inv.RowVersion);
            await db.SaveChangesAsync();
            return inv;
        });
    }

    /// <summary>
    /// Phiếu nhập còn nháp mà hóa đơn gắn vào: đặt giá mọi dòng có trong hóa đơn rồi mới ghi sổ phiếu MỘT lần. Dòng phiếu chỉ có một giá nhập kho nên hóa đơn phải bao trọn dòng;
    /// muốn lập từng phần thì ghi sổ phiếu trước.
    /// </summary>
    private async Task PostDraftReceiptsAsync(SessionContext ctx, CommercialInvoice inv, Func<Guid> grni)
    {
        foreach (var g in inv.Lines.Where(l => l.StockDocumentId is not null).OrderBy(l => l.LineNo).GroupBy(l => l.StockDocumentId!.Value))
        {
            var receipt = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstAsync(d => d.Id == g.Key);
            if (receipt.Status != StockDocumentStatus.Draft) continue;
            foreach (var l in g)
            {
                if (l.StockQuantity != receipt.Lines.Single(x => x.LineNo == l.StockLineNo).Quantity)
                    throw new DomainException(ErrorCodes.ValidationFailed,
                        $"Dòng {l.LineNo}: phiếu {receipt.Number} còn nháp nên hóa đơn phải bao trọn số lượng dòng phiếu. Muốn lập hóa đơn từng phần thì ghi sổ phiếu nhập trước.");
                await stock.SetDraftReceiptValueAsync(ctx.CompanyId, receipt.Id, l.StockLineNo!.Value, l.BookAmount, grni());
            }
            await stock.PostDocumentAsync(ctx, receipt.Id);
        }
    }

    /// <summary>
    /// Ghi phần chênh của một dòng phiếu nhập: phần hàng còn tồn vào giá trị lô, phần hàng đã xuất theo nơi nhận hàng (<see cref="StockService.IssuedSharesAsync"/>).
    /// Trả về các phần đã xuất để bút toán ghi đúng từng tài khoản, khớp với sổ kho.
    /// </summary>
    internal async Task<(StockService.PriceDifferenceSplit Split, IReadOnlyList<StockService.IssuedShare> Parts)> AdjustReceiptToIssuedAsync(SessionContext ctx, Guid receiptId, int lineNo,
        decimal change, DateOnly date, Guid sourceId, string reason, Guid cogs)
    {
        var dp = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Join(db.Currencies, c => c.FunctionalCurrency, x => x.Code, (c, x) => x.DecimalPlaces).FirstAsync();
        var preview = await stock.PriceDifferenceSplitAsync(ctx.CompanyId, receiptId, lineNo, change, date);
        var (accountOf, parts) = await stock.IssuedSharesAsync(ctx.CompanyId, preview, date, cogs, dp);
        var split = await stock.AdjustReceiptValueAsync(ctx, receiptId, lineNo, change, date, sourceId, reason, accountOf, StockService.TotalsByAccount(parts));
        if (split.IssuedPart != preview.IssuedPart) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Tồn kho đã đổi trong lúc ghi sổ; thử lại.");
        return (split, parts);
    }

    /// <summary>Dòng bút toán cho phần đã xuất: mỗi nơi nhận một dòng, dương ghi Nợ, âm ghi Có.</summary>
    internal static IEnumerable<VoucherLineInput> IssuedLines(IReadOnlyList<StockService.IssuedShare> parts, string what)
        => parts.Where(p => p.Amount != 0).Select(p => new VoucherLineInput(p.AccountId, p.Amount > 0 ? Side.Debit : Side.Credit, Math.Abs(p.Amount), p.PartnerId,
            Description: $"Điều chỉnh {what}{(p.Note is null ? "" : $" ({p.Note})")}"));

    /// <summary>Reverses the invoice voucher (settlements released by the engine). Receipts stay on GRNI awaiting a new invoice.</summary>
    public async Task<CommercialInvoice> ReverseAsync(SessionContext ctx, Guid invoiceId, DateOnly reversalDate, string reason, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.VoucherReverse);
        return await db.InTransactionAsync(async () =>
        {
            var inv = await db.CommercialInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn không tồn tại.");
            if (expectedRowVersion is { } rv && inv.RowVersion != rv)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Hóa đơn {inv.Number} đã được thay đổi (phiên bản {inv.RowVersion}, bạn đang xem phiên bản {rv}). Vui lòng tải lại.");
            if (inv.Status != InvoiceStatus.Posted) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number} chưa ghi sổ hoặc đã đảo.");
            await EnsureReversalDependenciesAsync(ctx, inv);
            await stock.RequireNoLockedWipAsync(ctx.CompanyId, inv.Id, $"Hóa đơn {inv.Number}");
            // Tính lại đơn giá khi đảo: phần giá trị hóa đơn đã nằm trong hàng xuất được chuyển từ tồn kho sang giá vốn TRƯỚC khi ghi bút toán đảo,
            // để tài khoản tồn kho (có thể chặn số dư âm) không âm giữa chừng. Sổ kho: chỉ gỡ phần còn thuộc hàng tồn (adjustments bất biến, không xóa).
            var shifts = await stock.ReverseValueAdjustmentsAsync(ctx, inv.Id, reversalDate, $"Đảo hóa đơn {inv.InvoiceSeries}/{inv.InvoiceNo}");
            if (shifts.Count > 0) await PostRepriceShiftAsync(ctx, inv, shifts, reversalDate);
            await engine.ReverseCoreAsync(ctx, inv.VoucherId!.Value, reversalDate, $"Đảo hóa đơn {inv.InvoiceSeries}/{inv.InvoiceNo}: {reason}", allowModuleOwned: true);
            // T5: phần giá vốn lần tính giá cuối tháng đã chuyển sang bộ phận của hóa đơn này không nằm trong bút toán hóa đơn: trả về bộ phận của dòng xuất.
            await stock.RestoreCogsCentersAsync(ctx, inv, reversalDate, $"Đảo hóa đơn {inv.InvoiceSeries}/{inv.InvoiceNo}: {reason}");
            inv.Status = InvoiceStatus.Reversed;
            inv.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "invoice.reverse", "invoice", inv.Id.ToString(), new { inv.Number, reason }, inv.RowVersion);
            await db.SaveChangesAsync();
            return inv;
        });
    }

    private async Task EnsureReversalDependenciesAsync(SessionContext ctx, CommercialInvoice inv)
    {
        // Hóa đơn gốc còn điều chỉnh (trả hàng / giảm giá / điều chỉnh tăng) đã ghi sổ: phải đảo chứng từ phụ thuộc trước, nếu không điều chỉnh mồ côi
        // (giảm công nợ / giá trị kho trên một hóa đơn không còn). Kiểm trước mọi thao tác ghi nên thất bại không để lại gì dở dang.
        await DiscountAgreementService.CheckInvoiceIsNotARebateSourceAsync(db, ctx.CompanyId, inv);
        var dependents = await db.CommercialInvoices.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && d.AdjustsInvoiceId == inv.Id && d.Status == InvoiceStatus.Posted)
            .OrderBy(d => d.Number).Select(d => d.Number).ToListAsync();
        if (dependents.Count > 0)
            throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number} còn hóa đơn điều chỉnh đã ghi sổ ({string.Join(", ", dependents)}). Đảo các hóa đơn điều chỉnh trước.");
        // Chốt của chị 24/10/2026: hóa đơn gắn phiếu xuất NVL hoặc phiếu nhập thành phẩm của lệnh sản xuất đã hoàn thành (Completed/Closed) thì CHẶN đảo —
        // giá thành của lệnh đã chốt trên giá kho hiện tại, đảo (tính lại đơn giá kho) sẽ làm giá thành lệch. Không có chức năng mở lại lệnh: sửa bằng hóa đơn điều chỉnh, chứng từ điều chỉnh.
        var stockDocIds = await db.CommercialInvoiceLines.AsNoTracking().Where(l => l.InvoiceId == inv.Id && l.StockDocumentId != null).Select(l => l.StockDocumentId!.Value).Distinct().ToListAsync();
        if (inv is { Kind: InvoiceKind.Purchase, Purpose: InvoicePurpose.Normal }) await LandedCostService.CheckReceiptsAsync(db, stockDocIds, $"Hàng trên hóa đơn {inv.Number}");
        if (stockDocIds.Count > 0)
        {
            var done = new[] { ProductionOrderStatus.Completed, ProductionOrderStatus.Closed };
            var finished = await db.ProductionOrders.AsNoTracking()
                .Where(o => o.CompanyId == ctx.CompanyId && done.Contains(o.Status)
                            && (db.ProductionOrderIssues.Any(i => i.OrderId == o.Id && stockDocIds.Contains(i.StockDocumentId)) || (o.ReceiptDocumentId != null && stockDocIds.Contains(o.ReceiptDocumentId.Value))))
                .OrderBy(o => o.Number).Select(o => o.Number).ToListAsync();
            if (finished.Count > 0)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number} gắn phiếu kho của lệnh sản xuất đã hoàn thành ({string.Join(", ", finished)}); không đảo được khi giá thành đã chốt.");
        }
        // Hóa đơn MUA: đảo tính lại đơn giá kho (phần đã xuất chuyển sang giá vốn). Nếu vật tư đó đã xuất cho lệnh sản xuất ĐÃ HOÀN THÀNH từ ngày nhập trở đi thì giá thành đã chốt
        // sẽ lệch → chặn (quy tắc thận trọng: không truy vết theo lô vì kho tính giá bình quân / FIFO theo kho; có thể chặn dư — không có chức năng mở lại lệnh, sửa bằng chứng từ điều chỉnh).
        if (inv.Kind == InvoiceKind.Purchase && stockDocIds.Count > 0)
        {
            var receipts = await db.StockDocuments.AsNoTracking().Where(d => stockDocIds.Contains(d.Id)).Select(d => new { d.PostingDate }).ToListAsync();
            var firstReceipt = receipts.Min(r => r.PostingDate);
            var itemIds = await db.StockDocumentLines.AsNoTracking().Where(l => stockDocIds.Contains(l.DocumentId)).Select(l => l.ItemId).Distinct().ToListAsync();
            var finishedStatuses = new[] { ProductionOrderStatus.Completed, ProductionOrderStatus.Closed };
            var consumed = await (from i in db.ProductionOrderIssues.AsNoTracking()
                                  join o in db.ProductionOrders.AsNoTracking() on i.OrderId equals o.Id
                                  join d in db.StockDocuments.AsNoTracking() on i.StockDocumentId equals d.Id
                                  join l in db.StockDocumentLines.AsNoTracking() on d.Id equals l.DocumentId
                                  where i.Kind == ProductionDocumentKind.MaterialIssue && o.CompanyId == ctx.CompanyId && finishedStatuses.Contains(o.Status) && d.Status == StockDocumentStatus.Posted
                                        && d.PostingDate >= firstReceipt && itemIds.Contains(l.ItemId)
                                  select o.Number).Distinct().OrderBy(n => n).ToListAsync();
            if (consumed.Count > 0)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number}: vật tư đã xuất cho lệnh sản xuất đã hoàn thành ({string.Join(", ", consumed)}); đảo hóa đơn mua sẽ làm lệch giá thành đã chốt.");
        }
    }

    /// <summary>Read-only checks before the first external issue request. Issued invoices still use the recoverable PostError path if a race happens later.</summary>
    public async Task PreflightIssueAsync(SessionContext ctx, Guid invoiceId)
    {
        ctx.Require(Permissions.VoucherPost);
        var inv = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).FirstAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId);
        // Chỉ hóa đơn nháp được gửi nhà cung cấp: hóa đơn đã hủy / đã ghi sổ mà vẫn phát hành sẽ tạo hóa đơn pháp lý không có bút toán.
        if (inv.Status != InvoiceStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Hóa đơn {inv.Number} ở trạng thái {inv.Status}; chỉ phát hành hóa đơn nháp.");
        var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == ctx.CompanyId && p.StartDate <= inv.PostingDate && p.EndDate >= inv.PostingDate)
            ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Không có kỳ kế toán chứa ngày ghi sổ hóa đơn.");
        if (period.Status != PeriodStatus.Open) throw new DomainException(ErrorCodes.PeriodLocked, "Kỳ ghi sổ hóa đơn đã khóa; xử lý trước khi phát hành.");
        if (inv.Purpose != InvoicePurpose.Normal) await DiscountAgreementService.InvoiceOffsetAsync(db, stock, inv);
        if (inv.ReplacesInvoiceId is not { } originalId) return;
        await CaptureReplacementAllocationsAsync(ctx, inv);
        ctx.Require(Permissions.VoucherReverse);
        var original = await db.CommercialInvoices.AsNoTracking().FirstAsync(i => i.Id == originalId && i.CompanyId == ctx.CompanyId);
        if (original.Status != InvoiceStatus.Posted) throw new DomainException(ErrorCodes.InvalidStateTransition, "Hóa đơn gốc không còn ở trạng thái đã ghi sổ.");
        if (inv.PostingDate < original.PostingDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày thay thế không được trước ngày hạch toán hóa đơn gốc.");
        await EnsureReversalDependenciesAsync(ctx, original);
        var oldLineIds = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == original.VoucherId select l.Id).ToListAsync();
        if (await db.ReconciliationMatches.AnyAsync(m => oldLineIds.Contains(m.JournalLineId) && m.VoidedAt == null))
            throw new DomainException(ErrorCodes.InvalidStateTransition, "Hóa đơn gốc đã khớp sao kê; hủy kết quả đối chiếu trước khi phát hành thay thế.");

    }

    /// <summary>
    /// The mirror reversal credits inventory for the whole inventory part booked at posting. If some of that stock has since been issued
    /// (its cost already went to COGS inside the issues), the over-credit on inventory is moved to COGS: Dr inventory / Cr COGS.
    /// </summary>
    private async Task PostRepriceShiftAsync(SessionContext ctx, CommercialInvoice inv, IReadOnlyList<StockService.RepriceShift> shifts, DateOnly date)
    {
        var cogs = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "COGS").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
                   ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa ánh xạ vai trò tài khoản COGS.");
        var itemIds = shifts.Select(x => x.ItemId).Distinct().ToList();
        var accounts = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.InventoryAccountId);
        var lines = new List<VoucherLineInput>();
        foreach (var g in shifts.GroupBy(x => x.ItemId))
        {
            var amount = g.Sum(x => x.Amount);
            if (amount == 0) continue;
            var inventory = accounts[g.Key] ?? throw new DomainException(ErrorCodes.ValidationFailed, "Vật tư chưa có tài khoản tồn kho.");
            var text = $"Tính lại giá khi đảo HĐ {inv.InvoiceNo}: phần hàng đã xuất chuyển từ tồn kho sang giá vốn";
            lines.Add(new VoucherLineInput(inventory, amount > 0 ? Side.Debit : Side.Credit, Math.Abs(amount), Description: text));
            lines.Add(new VoucherLineInput(cogs, amount > 0 ? Side.Credit : Side.Debit, Math.Abs(amount), Description: text));
        }
        if (lines.Count == 0) return;
        await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.General, date, date, $"Tính lại giá vốn khi đảo hóa đơn {inv.InvoiceSeries}/{inv.InvoiceNo}", lines,
            SourceSystem: "HAK.INVOICE", SourceId: inv.Id + ":reprice"));
    }

    public async Task<CommercialInvoice> CancelAsync(SessionContext ctx, Guid invoiceId, string reason, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.InvoiceDocument);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy.");
        return await db.InTransactionAsync(async () =>
        {
            var inv = await db.CommercialInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Hóa đơn không tồn tại.");
            RowVersionCheck.Require(expectedRowVersion, inv.RowVersion, $"Hóa đơn {inv.Number}");
            if (inv.Status != InvoiceStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ hủy được hóa đơn nháp.");
            if (await db.EInvoiceDocuments.AnyAsync(d => d.InvoiceId == inv.Id && d.CompanyId == ctx.CompanyId && d.Status != Hak.Domain.Tax.EInvoiceDocStatus.Rejected))
                throw new DomainException(ErrorCodes.InvalidStateTransition, "Hóa đơn đang phát hành hoặc đã phát hành điện tử; đối soát kết quả và dùng quy trình điều chỉnh/thay thế, không hủy nháp ERP.");
            inv.Status = InvoiceStatus.Cancelled;
            inv.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "invoice.cancel", "invoice", inv.Id.ToString(), new { inv.Number, reason }, inv.RowVersion);
            await db.SaveChangesAsync();
            return inv;
        });
    }

    // ------------------------------------------------------------------ helpers

    private async Task<CommercialInvoiceLine> BuildLineAsync(SessionContext ctx, CommercialInvoice inv, InvoiceLineInput l, int lineNo, int curDp, int funcDp,
        string? partnerOverrideReason = null, List<string>? partnerOverrides = null)
    {
        if (l.UnitPrice < 0 || !MoneyMath.HasAtMostDecimals(l.UnitPrice, MoneyMath.StorageScale))
            throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: đơn giá không hợp lệ (≥ 0, tối đa 4 chữ số thập phân).");
        if (l.VatRate is { } vr && (vr < 0 || vr > 100))
            throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: thuế suất không hợp lệ.");
        var line = new CommercialInvoiceLine
        {
            Id = Ids.New(), InvoiceId = inv.Id, CompanyId = ctx.CompanyId, LineNo = lineNo, Basis = l.Basis, UnitPrice = l.UnitPrice,
            VatRate = l.VatRate, AccountId = l.AccountId, Description = l.Description, CostCenterId = l.CostCenterId, SalesContractId = l.SalesContractId,
        };
        await Management.CostCenterService.RequireAsync(db, ctx.CompanyId, l.CostCenterId, $"Dòng {lineNo}");
        if (l.SalesContractId is { } scId)
        {
            // Hàng qua kho đã có giá vốn khi bán, gắn nữa là tính hai lần: chỉ dòng dịch vụ của hóa đơn mua.
            if (inv.Kind != InvoiceKind.Purchase || l.StockDocumentId is not null)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: chỉ gắn hợp đồng bán cho dòng dịch vụ (không qua kho) của hóa đơn mua.");
            var sc = await db.Contracts.AsNoTracking().FirstOrDefaultAsync(c => c.Id == scId && c.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.NotFound, $"Dòng {lineNo}: hợp đồng bán không tồn tại.");
            if (sc.Kind != InvoiceKind.Sales || sc.Status is not (ContractStatus.Active or ContractStatus.Completed))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: {sc.Code} không phải hợp đồng bán đã duyệt.");
        }

        if (l.StockDocumentId is { } sd)
        {
            var doc = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == sd && d.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, $"Dòng {lineNo}: phiếu kho không tồn tại.");
            var expected = inv.Kind == InvoiceKind.Purchase ? StockDocumentType.Receipt : StockDocumentType.Issue;
            if (doc.Type != expected || doc.ReversesDocumentId is not null)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: hóa đơn {(inv.Kind == InvoiceKind.Purchase ? "mua phải gắn phiếu nhập" : "bán phải gắn phiếu xuất")}.");
            var okStatus = inv.Kind == InvoiceKind.Purchase ? doc.Status is StockDocumentStatus.Draft or StockDocumentStatus.Posted : doc.Status == StockDocumentStatus.Posted;
            if (!okStatus) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Dòng {lineNo}: phiếu {doc.Number} ở trạng thái {doc.Status}.");
            var sl = doc.Lines.FirstOrDefault(x => x.LineNo == l.StockLineNo) ?? throw new DomainException(ErrorCodes.NotFound, $"Dòng {lineNo}: phiếu {doc.Number} không có dòng {l.StockLineNo}.");
            line.StockDocumentId = doc.Id;
            line.StockLineNo = sl.LineNo;
            line.ItemId = sl.ItemId;
            line.OrderId = sl.OrderId;
            line.OrderLineNo = sl.OrderLineNo;
            if (sl.OrderId is { } so && (await db.TradeOrders.AsNoTracking().FirstAsync(o => o.Id == so)).PartnerId != inv.PartnerId)
                throw new DomainException(ErrorCodes.OrderMismatch, $"Dòng {lineNo}: đối tượng hóa đơn khác đối tượng của đơn hàng gắn với phiếu {doc.Number}.");
            // Phiếu kho (kể cả phiếu không có đơn) phải cùng đối tượng với hóa đơn; phiếu không ghi đối tượng thì không có gì để so.
            if (doc.PartnerId is { } docPartner && docPartner != inv.PartnerId)
            {
                // Ngoại lệ: người có quyền invoice.partner_override ghi lý do thì được lập; mọi trường hợp khác bị chặn. Ngoại lệ được ghi nhật ký khi lưu.
                if (string.IsNullOrWhiteSpace(partnerOverrideReason) || partnerOverrides is null)
                    throw new DomainException(ErrorCodes.PartnerMismatch, $"Dòng {lineNo}: phiếu {doc.Number} thuộc đối tượng khác với đối tượng của hóa đơn.");
                ctx.Require(Permissions.InvoicePartnerOverride);
                partnerOverrides.Add(doc.Number);
            }
            line.StockQuantity = l.StockQuantity ?? sl.Quantity - await InvoicedQuantityAsync(ctx.CompanyId, doc.Id, sl.LineNo, inv.Id, inv.ReplacesInvoiceId);
            if (line.StockQuantity <= 0) throw new DomainException(ErrorCodes.OverInvoiced, $"Dòng {lineNo}: phiếu {doc.Number} dòng {sl.LineNo} đã lập hóa đơn đủ.");
            await CheckRemainingAsync(ctx.CompanyId, doc.Id, doc.Number, sl.LineNo, sl.Quantity, line.StockQuantity.Value, inv.Id, inv.ReplacesInvoiceId);

            if (l.Basis == PricingBasis.Bdmt)
            {
                var item = await db.Items.AsNoTracking().FirstAsync(i => i.Id == sl.ItemId);
                if (!item.TracksDryness) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: vật tư {item.Code} không theo dõi BDMT.");
                if (line.StockQuantity != sl.Quantity)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: tính giá theo BDMT phải lập hóa đơn cho trọn dòng phiếu (BDMT đo cho cả dòng).");
                line.BasisQuantity = await ActiveBdmtAsync(ctx.CompanyId, doc.Id, doc.Number, sl.LineNo);
            }
            else line.BasisQuantity = line.StockQuantity.Value;
        }
        else
        {
            if (l.Basis == PricingBasis.Bdmt) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: giá theo BDMT phải gắn phiếu kho có kết quả đo.");
            // Dòng dịch vụ gắn đơn hàng: vật tư của dòng đơn là dịch vụ → tài khoản mặc định theo dịch vụ, số lượng không vượt phần đã nghiệm thu xác nhận.
            Item? service = null;
            TradeOrder? svcOrder = null;
            if (l.OrderId is { } sid && l.OrderLineNo is { } sln)
            {
                svcOrder = await db.TradeOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == sid && o.CompanyId == ctx.CompanyId);
                var sol = svcOrder?.Lines.FirstOrDefault(x => x.LineNo == sln);
                if (sol is not null) service = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == sol.ItemId && i.IsService);
            }
            else if (l.ItemId is { } direct)
                service = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == direct && i.CompanyId == ctx.CompanyId && i.IsService)
                          ?? throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: chỉ dịch vụ và khoản thu hộ lập được dòng không gắn phiếu kho.");
            line.IsPassThroughFee = l.IsPassThroughFee || service is { IsPassThroughFee: true };
            if (line.IsPassThroughFee)
            {
                // Khoản thu hộ không phải doanh thu của công ty: chỉ có trên hóa đơn bán, không thuế GTGT, không chiết khấu.
                if (inv.Kind != InvoiceKind.Sales) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: khoản thu hộ chỉ dùng trên hóa đơn bán.");
                if (l.VatRate is not null) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: khoản thu hộ không chịu thuế GTGT; bỏ trống thuế suất.");
                if (l.DiscountPercent is > 0 || l.DiscountAmount is > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: khoản thu hộ không có chiết khấu thương mại.");
            }
            var accountId = l.AccountId ?? (line.IsPassThroughFee ? service?.LiabilityAccountId ?? await PassThroughAccountAsync(ctx.CompanyId, lineNo) : service is null ? null : inv.Kind == InvoiceKind.Sales ? service.RevenueAccountId : service.ExpenseAccountId);
            if (accountId is null || l.Quantity is not { } q || q <= 0)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: dòng không gắn phiếu kho phải có tài khoản hạch toán và số lượng > 0.");
            if (!await db.Accounts.AnyAsync(a => a.Id == accountId && a.CompanyId == ctx.CompanyId && a.IsPostable && a.IsActive))
                throw new DomainException(ErrorCodes.AccountNotFound, $"Dòng {lineNo}: tài khoản không hợp lệ.");
            line.AccountId = accountId;
            line.BasisQuantity = q;
            if (service is not null)
            {
                line.ItemId = service.Id;
                if (svcOrder is not null) await ServiceAcceptanceService.CheckInvoiceAgainstAcceptanceAsync(db, svcOrder.Id, l.OrderLineNo!.Value, svcOrder.Number, q, inv.Id, inv.ReplacesInvoiceId);
            }
            if (l.OrderId is { } oid)
            {
                var order = await db.TradeOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == oid && o.CompanyId == ctx.CompanyId)
                            ?? throw new DomainException(ErrorCodes.NotFound, $"Dòng {lineNo}: đơn hàng không tồn tại.");
                if (order.Kind != inv.Kind || order.PartnerId != inv.PartnerId || order.Status != OrderStatus.Confirmed || order.Lines.All(x => x.LineNo != l.OrderLineNo))
                    throw new DomainException(ErrorCodes.OrderMismatch, $"Dòng {lineNo}: đơn {order.Number} không khớp loại/đối tượng/trạng thái/dòng.");
                line.OrderId = oid;
                line.OrderLineNo = l.OrderLineNo;
            }
        }
        // Chiết khấu thương mại ghi trên hóa đơn: nhập tay (% hoặc số tiền) hoặc lấy tỷ lệ đã thỏa thuận trên dòng đơn hàng.
        if (l.DiscountPercent is not null && l.DiscountAmount is not null)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: chiết khấu nhập theo % hoặc theo số tiền, không nhập cả hai.");
        var pct = l.DiscountPercent;
        if (pct is null && l.DiscountAmount is null && line.OrderId is { } discOrder && line.OrderLineNo is { } discLine)
            pct = await db.TradeOrderLines.AsNoTracking().Where(x => x.OrderId == discOrder && x.LineNo == discLine).Select(x => x.DiscountPercent).FirstOrDefaultAsync();
        if (pct is { } pp && (pp < 0 || pp > 100 || !MoneyMath.HasAtMostDecimals(pp, 4)))
            throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: tỷ lệ chiết khấu từ 0 đến 100%, tối đa 4 chữ số thập phân.");
        line.DiscountPercent = pct is > 0 ? pct : null;
        if (l.DiscountAmount is { } da)
        {
            var gross = MoneyMath.Round(line.BasisQuantity * line.UnitPrice, curDp);
            if (da < 0 || !MoneyMath.HasAtMostDecimals(da, curDp)) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: số tiền chiết khấu không hợp lệ (≥ 0, tối đa {curDp} chữ số thập phân).");
            if (da > gross) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {lineNo}: chiết khấu {da} vượt tiền hàng {gross}.");
            line.DiscountAmount = da;
        }
        Price(line, inv.ExchangeRate, curDp, funcDp);
        return line;
    }

    private async Task<Guid> PassThroughAccountAsync(Guid companyId, int lineNo)
        => await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == PassThroughRole).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
           ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Dòng {lineNo}: chưa ánh xạ vai trò tài khoản {PassThroughRole}.");

    /// <summary>
    /// Tiền hàng = BasisQuantity × UnitPrice, trừ chiết khấu thương mại ghi trên hóa đơn (% thì tính trên tiền hàng, làm tròn theo tiền hóa đơn).
    /// <see cref="CommercialInvoiceLine.Amount"/> là số SAU chiết khấu: doanh thu, thuế GTGT, công nợ và giá nhập kho đều tính trên số này.
    /// </summary>
    private static void Price(CommercialInvoiceLine line, decimal? rate, int curDp, int funcDp)
    {
        var gross = LineMoney.Gross(line.BasisQuantity, line.UnitPrice, curDp);
        var discount = line.DiscountPercent is { } p ? LineMoney.Discount(gross, p, curDp) : line.DiscountAmount;
        line.DiscountAmount = discount;
        line.Amount = gross - discount;
        line.FunctionalAmount = rate is { } r ? MoneyMath.Convert(line.Amount, r, funcDp) : line.Amount;
        line.FunctionalDiscountAmount = discount == 0 ? 0 : rate is { } r2 ? MoneyMath.Convert(discount, r2, funcDp) : discount;
        line.VatAmount = LineMoney.Tax(line.FunctionalAmount, line.VatRate, funcDp);
    }

    /// <summary>
    /// Tổng theo nguồn: nhiều dòng của MỘT hóa đơn cùng chỉ vào một dòng đơn dịch vụ hoặc một dòng phiếu kho phải được cộng lại rồi so với phần còn lại.
    /// Kiểm tra từng dòng riêng (BuildLineAsync lúc lập, RecheckLineAsync lúc ghi sổ — cả hai bỏ chính hóa đơn này ra) bỏ sót trường hợp 6 + 6 &gt; 10.
    /// Chạy trong cùng giao dịch ghi (một người ghi tại một thời điểm) nên không bị hai người dùng lách nhau.
    /// </summary>
    private async Task CheckTotalsAgainstSourcesAsync(Guid companyId, CommercialInvoice inv)
    {
        foreach (var g in inv.Lines.Where(x => x.StockDocumentId is null && x.ItemId is not null && x.OrderId is not null && x.OrderLineNo is not null)
                     .GroupBy(x => (OrderId: x.OrderId!.Value, LineNo: x.OrderLineNo!.Value)).Where(g => g.Count() > 1))
        {
            var itemId = g.First().ItemId!.Value;
            if (!await db.Items.AnyAsync(i => i.Id == itemId && i.IsService)) continue;
            var number = await db.TradeOrders.AsNoTracking().Where(o => o.Id == g.Key.OrderId).Select(o => o.Number).FirstAsync();
            await ServiceAcceptanceService.CheckInvoiceAgainstAcceptanceAsync(db, g.Key.OrderId, g.Key.LineNo, number, g.Sum(x => x.BasisQuantity), inv.Id, inv.ReplacesInvoiceId);
        }
        foreach (var g in inv.Lines.Where(x => x.StockDocumentId is not null && x.StockLineNo is not null)
                     .GroupBy(x => (Doc: x.StockDocumentId!.Value, LineNo: x.StockLineNo!.Value)).Where(g => g.Count() > 1))
        {
            var doc = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstAsync(d => d.Id == g.Key.Doc);
            var sl = doc.Lines.Single(x => x.LineNo == g.Key.LineNo);
            await CheckRemainingAsync(companyId, doc.Id, doc.Number, sl.LineNo, sl.Quantity, g.Sum(x => x.StockQuantity ?? 0), inv.Id, inv.ReplacesInvoiceId);
        }
    }

    /// <summary>At posting: quantities still available and the BDMT basis still equal to the active measurement.</summary>
    private async Task RecheckLineAsync(SessionContext ctx, CommercialInvoice inv, CommercialInvoiceLine l)
    {
        if (l.StockDocumentId is null && l.ItemId is { } svcItem && l.OrderId is { } svcOrder && l.OrderLineNo is { } svcLine && await db.Items.AnyAsync(i => i.Id == svcItem && i.IsService))
        {
            var number = await db.TradeOrders.AsNoTracking().Where(o => o.Id == svcOrder).Select(o => o.Number).FirstAsync();
            await ServiceAcceptanceService.CheckInvoiceAgainstAcceptanceAsync(db, svcOrder, svcLine, number, l.BasisQuantity, inv.Id);
            return;
        }
        if (l.StockDocumentId is not { } sd) return;
        var doc = await db.StockDocuments.AsNoTracking().Include(d => d.Lines).FirstAsync(d => d.Id == sd);
        if (inv.Kind == InvoiceKind.Sales && doc.Status != StockDocumentStatus.Posted || doc.Status is StockDocumentStatus.Reversed or StockDocumentStatus.Cancelled)
            throw new DomainException(ErrorCodes.InvalidStateTransition, $"Dòng {l.LineNo}: phiếu {doc.Number} ở trạng thái {doc.Status}.");
        var sl = doc.Lines.Single(x => x.LineNo == l.StockLineNo);
        // Đối tượng của phiếu có thể bị sửa (phiếu nhập nháp) sau khi lập hóa đơn: lệch đối tượng chỉ qua được khi hóa đơn đã được lập với ngoại lệ có lý do.
        if (doc.PartnerId is { } docPartner && docPartner != inv.PartnerId && string.IsNullOrWhiteSpace(inv.PartnerOverrideReason))
            throw new DomainException(ErrorCodes.PartnerMismatch, $"Dòng {l.LineNo}: phiếu {doc.Number} thuộc đối tượng khác với đối tượng của hóa đơn.");
        await CheckRemainingAsync(ctx.CompanyId, doc.Id, doc.Number, sl.LineNo, sl.Quantity, l.StockQuantity!.Value, inv.Id);
        if (l.Basis == PricingBasis.Bdmt && await ActiveBdmtAsync(ctx.CompanyId, doc.Id, doc.Number, sl.LineNo) != l.BasisQuantity)
            throw new DomainException(ErrorCodes.MeasurementPending,
                $"Dòng {l.LineNo}: BDMT của phiếu {doc.Number} đã thay đổi so với lúc lập hóa đơn (kết quả đo/chứng thư mới); hủy hóa đơn nháp và lập lại.");
        _ = ctx;
    }

    private async Task CheckRemainingAsync(Guid companyId, Guid docId, string docNumber, int lineNo, decimal lineQty, decimal wanted, Guid? excludeInvoice, Guid? alsoExclude = null)
    {
        var used = await InvoicedQuantityAsync(companyId, docId, lineNo, excludeInvoice, alsoExclude);
        if (used + wanted > lineQty)
            throw new DomainException(ErrorCodes.OverInvoiced, $"Phiếu {docNumber} dòng {lineNo}: đã lập hóa đơn {used}, thêm {wanted} vượt số lượng {lineQty}.");
    }

    private sealed class HoldRow { public Guid Doc; public int LineNo; public Guid InvoiceId; public Guid Root; public decimal? Quantity; public bool Draft; }

    /// <summary>Dòng hóa đơn đang giữ số lượng nguồn: hóa đơn nháp và đã ghi sổ. Cộng bằng <see cref="SourceHolds.Held"/> để nháp thay thế và hóa đơn gốc không bị tính hai lần. Một định nghĩa dùng chung cho kiểm soát lẫn màn chọn nguồn.</summary>
    private IQueryable<HoldRow> LiveInvoiceLines(Guid companyId, Guid? excludeInvoice = null, Guid? alsoExclude = null)
        => from l in db.CommercialInvoiceLines
           join i in db.CommercialInvoices on l.InvoiceId equals i.Id
           where l.CompanyId == companyId && l.StockDocumentId != null && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Posted) && i.Id != excludeInvoice && i.Id != alsoExclude
           select new HoldRow { Doc = l.StockDocumentId!.Value, LineNo = l.StockLineNo ?? 0, InvoiceId = i.Id, Quantity = l.StockQuantity, Draft = i.Status == InvoiceStatus.Draft,
               Root = i.Status == InvoiceStatus.Draft && i.ReplacesInvoiceId != null ? i.ReplacesInvoiceId.Value : i.Id };

    private static decimal Held(IEnumerable<HoldRow> rows) => SourceHolds.Held(rows.Select(x => new SourceHold(x.InvoiceId, x.Root, x.Quantity ?? 0)));

    /// <summary>Quantity of a stock line already on Draft or Posted invoices (cancelled/reversed invoices release it).</summary>
    private async Task<decimal> InvoicedQuantityAsync(Guid companyId, Guid docId, int lineNo, Guid? excludeInvoice, Guid? alsoExclude = null)
    {
        var rows = await LiveInvoiceLines(companyId, excludeInvoice, alsoExclude).Where(l => l.Doc == docId && l.LineNo == lineNo).ToListAsync();
        var pending = db.CommercialInvoiceLines.Local.Where(l => l.StockDocumentId == docId && l.StockLineNo == lineNo && db.Entry(l).State == EntityState.Added && l.InvoiceId != excludeInvoice)
            .Sum(l => l.StockQuantity ?? 0);
        return Held(rows) + pending;
    }

    private async Task<decimal> ActiveBdmtAsync(Guid companyId, Guid docId, string docNumber, int lineNo)
        => await db.StockMeasurements.AsNoTracking().Where(m => m.CompanyId == companyId && m.DocumentId == docId && m.LineNo == lineNo && m.SupersededAt == null)
               .Select(m => (decimal?)m.Bdmt).FirstOrDefaultAsync()
           ?? throw new DomainException(ErrorCodes.MeasurementPending, $"Phiếu {docNumber} dòng {lineNo} chưa có kết quả đo độ khô / chứng thư; chưa tính được BDMT để lập hóa đơn.");

    private async Task CheckDuplicateAsync(Guid companyId, InvoiceKind kind, Guid partnerId, string series, string no, Guid? self)
    {
        var q = db.CommercialInvoices.Where(i => i.CompanyId == companyId && i.Kind == kind && i.InvoiceSeries == series && i.InvoiceNo == no
                                                 && i.Id != self && i.Status != InvoiceStatus.Cancelled && i.Status != InvoiceStatus.Reversed);
        if (kind == InvoiceKind.Purchase) q = q.Where(i => i.PartnerId == partnerId); // supplier invoice identity includes the seller
        if (await q.AnyAsync())
            throw new DomainException(ErrorCodes.DuplicateInvoice, $"Hóa đơn {series}/{no} đã được ghi nhận.");
    }

    private async Task<(string? Currency, decimal? Rate, int CurrencyDp, int FunctionalDp)> CurrencyAsync(Company company, string? currency, decimal? rate)
    {
        var funcDp = await db.Currencies.Where(c => c.Code == company.FunctionalCurrency).Select(c => c.DecimalPlaces).FirstAsync();
        if (currency is null || currency == company.FunctionalCurrency) return (null, null, funcDp, funcDp);
        var dp = await db.Currencies.Where(c => c.Code == currency).Select(c => (int?)c.DecimalPlaces).FirstOrDefaultAsync()
                 ?? throw new DomainException(ErrorCodes.ValidationFailed, $"Đồng tiền {currency} chưa khai báo.");
        if (rate is not { } r || r <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Hóa đơn ngoại tệ phải có tỷ giá > 0.");
        if (!MoneyMath.HasAtMostDecimals(r, MoneyMath.RateScale)) throw new DomainException(ErrorCodes.AmountPrecision, "Tỷ giá tối đa 6 chữ số thập phân.");
        return (currency, r, dp, funcDp);
    }

    private Task<string> NextNumberAsync(Guid companyId, FiscalYear fy, string prefix) => Numbering.NextAsync(db, companyId, fy, "INV-" + prefix);
}
