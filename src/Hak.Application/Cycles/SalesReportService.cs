using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

/// <summary>
/// Hóa đơn bán còn phải thu trong hàng chờ thu tiền theo ngày đáo hạn. Total và Open là tiền hạch toán của cả hóa đơn. Hóa đơn ngoại tệ có hai khoản:
/// nguyên tệ (SettleJournalLineId, còn OpenForeign, thu ở màn Ngoại tệ) và thuế GTGT bằng tiền hạch toán (FunctionalLineId, còn OpenFunctionalPart, thu bằng phiếu thu).
/// </summary>
public sealed record ReceivableQueueRow(Guid InvoiceId, string Number, string InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, DateOnly? DueDate, int DaysOverdue,
    Guid PartnerId, string PartnerCode, string PartnerName, decimal Total, decimal Open, Guid SettleJournalLineId,
    string? Currency = null, decimal? ForeignTotal = null, decimal? OpenForeign = null, decimal OpenFunctionalPart = 0, Guid? FunctionalLineId = null, Guid? ReceivableAccountId = null);

public sealed record OverdueInvoice(Guid InvoiceId, string Number, string InvoiceSeries, string InvoiceNo, DateOnly InvoiceDate, DateOnly DueDate, int DaysOverdue, decimal Total, decimal Open,
    string? Currency = null, decimal? OpenForeign = null, decimal OpenFunctionalPart = 0);
public sealed record OverdueNotice(Guid PartnerId, string PartnerCode, string PartnerName, string? Address, string? Phone, string? Email, decimal TotalOpen, int MaxDaysOverdue, IReadOnlyList<OverdueInvoice> Invoices);

public sealed record SalesAnalysisRow(string Key, string Name, decimal Quantity, decimal Revenue, decimal Vat, int Invoices, decimal Cost = 0, int UncostedLines = 0);
public sealed record SalesAnalysis(DateOnly FromDate, DateOnly ToDate, IReadOnlyList<SalesAnalysisRow> ByItem, IReadOnlyList<SalesAnalysisRow> ByPartner, IReadOnlyList<SalesAnalysisRow> ByMonth,
    decimal TotalRevenue, decimal TotalVat, decimal TotalCost = 0, int UncostedLines = 0, IReadOnlyList<SalesAnalysisRow>? ByType = null);

public sealed record CollectionRow(string PartnerCode, string PartnerName, decimal Collected, int Receipts);
public sealed record CollectionReport(DateOnly FromDate, DateOnly ToDate, IReadOnlyList<CollectionRow> ByPartner, decimal Total);

/// <summary>
/// Báo cáo chu trình doanh thu (tệp phân tích ERP, mục V.1.2.3): hàng chờ thu tiền theo ngày đáo hạn, phân tích tiêu thụ (doanh thu, số lượng theo
/// mặt hàng, khách hàng, tháng) và báo cáo thu tiền bán hàng. Tính từ hóa đơn và sổ đã ghi sổ; hàng trả lại và giảm giá ghi âm.
/// </summary>
public sealed class SalesReportService(HakDbContext db, SettlementService settlement)
{
    public async Task<IReadOnlyList<ReceivableQueueRow>> ReceivableQueueAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var ar = (await db.AccountRoleMappings.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "AR_TRADE"))?.AccountId
                 ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa ánh xạ vai trò tài khoản AR_TRADE.");
        var invoices = await db.CommercialInvoices.AsNoTracking()
            .Where(i => i.CompanyId == ctx.CompanyId && i.Kind == InvoiceKind.Sales && i.Purpose == InvoicePurpose.Normal && i.Status == InvoiceStatus.Posted
                        && i.VoucherId != null && i.PostingDate <= asOf).ToListAsync();
        var voucherIds = invoices.Select(i => i.VoucherId!.Value).ToList();
        var lines = await (from e in db.JournalEntries.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId && voucherIds.Contains(e.VoucherId))
                           join l in db.JournalLines.AsNoTracking().Where(l => l.AccountId == ar && l.Side == Side.Debit) on e.Id equals l.JournalEntryId
                           select new { e.VoucherId, l.Id, l.PartnerId, l.LineNo, l.Amount, l.ForeignCurrency, l.ForeignAmount }).ToListAsync();
        var open = SettlementService.ByOriginalLine(await settlement.OpenItemsAsync(ctx, ar, null, asOf));
        var byVoucher = lines.ToLookup(l => l.VoucherId);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id);
        var rows = new List<ReceivableQueueRow>();
        foreach (var inv in invoices)
        {
            var own = byVoucher[inv.VoucherId!.Value].Where(l => l.PartnerId == inv.PartnerId).OrderBy(l => l.LineNo).ToList();
            var line = own.FirstOrDefault(l => l.ForeignCurrency is not null) ?? own.FirstOrDefault();
            if (line is null) continue;
            var tax = line.ForeignCurrency is null ? null : own.FirstOrDefault(l => l.ForeignCurrency is null);
            var item = open.GetValueOrDefault(line.Id);
            var taxOpen = tax is null ? 0 : open.GetValueOrDefault(tax.Id)?.Open ?? 0;
            var foreign = line.ForeignCurrency is null ? (decimal?)null : item?.OpenForeign ?? 0;
            var left = (item?.Open ?? 0) + taxOpen;
            if (left <= 0 && foreign is not > 0) continue;
            var p = partners[inv.PartnerId];
            rows.Add(new ReceivableQueueRow(inv.Id, inv.Number, inv.InvoiceSeries, inv.InvoiceNo, inv.InvoiceDate, inv.DueDate,
                inv.DueDate is { } d && d < asOf ? asOf.DayNumber - d.DayNumber : 0, inv.PartnerId, p.Code, p.Name, line.Amount + (tax?.Amount ?? 0), left, item?.JournalLineId ?? line.Id,
                line.ForeignCurrency, line.ForeignAmount, foreign, taxOpen, tax?.Id, ar));
        }
        return rows.OrderBy(r => r.DueDate ?? DateOnly.MaxValue).ThenBy(r => r.InvoiceDate).ThenBy(r => r.Number, StringComparer.Ordinal).ToList();
    }

    /// <summary>Nợ quá hạn theo khách hàng (tệp mục V.1.1.2.9: thông báo cho khách về khoản nợ quá hạn); khách nợ lâu nhất trước.</summary>
    public async Task<IReadOnlyList<OverdueNotice>> OverdueNoticesAsync(SessionContext ctx, DateOnly asOf)
    {
        var overdue = (await ReceivableQueueAsync(ctx, asOf)).Where(r => r.DaysOverdue > 0).ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id);
        return overdue.GroupBy(r => r.PartnerId).Select(g =>
        {
            var p = partners[g.Key];
            return new OverdueNotice(p.Id, p.Code, p.Name, p.Address, p.Phone, p.Email, g.Sum(x => x.Open), g.Max(x => x.DaysOverdue),
                g.OrderBy(x => x.DueDate).Select(x => new OverdueInvoice(x.InvoiceId, x.Number, x.InvoiceSeries, x.InvoiceNo, x.InvoiceDate, x.DueDate!.Value, x.DaysOverdue, x.Total, x.Open, x.Currency, x.OpenForeign, x.OpenFunctionalPart)).ToList());
        }).OrderByDescending(n => n.MaxDaysOverdue).ThenByDescending(n => n.TotalOpen).ToList();
    }

    /// <summary>Hàng trả lại, giảm giá làm giảm doanh thu; điều chỉnh tăng cộng vào.</summary>
    internal static int Sign(InvoicePurpose p) => p is InvoicePurpose.Return or InvoicePurpose.Discount ? -1 : 1;

    /// <summary>
    /// Hàm tra giá vốn của một dòng hóa đơn bán, dùng chung cho phân tích tiêu thụ và sổ chi tiết bán hàng. Nhận khóa dòng hóa đơn để chia đúng phần.
    /// Một dòng phiếu xuất chia cho nhiều hóa đơn: phần của từng hóa đơn tính theo số lượng cộng dồn (theo ngày hạch toán, số hóa đơn, số dòng) rồi lấy hiệu,
    /// nên tổng các phần bằng đúng giá trị dòng phiếu khi đã lập hóa đơn hết, phần lẻ dồn vào hóa đơn cuối (lỗi 13, 28/12/2026; chị duyệt: chỉ đổi báo cáo, không đổi sổ).
    /// </summary>
    internal static async Task<Func<Guid, Guid?, int?, decimal?, InvoicePurpose, (decimal Cost, bool Uncosted)>> CostLookupAsync(HakDbContext db, Guid companyId, IReadOnlyList<Guid> docIds)
    {
        // Giá vốn của dòng hóa đơn = giá trị đã tính của dòng phiếu kho liên kết × phần số lượng hóa đơn đó bao phủ (hàng trả lại trừ ngược). Chưa tính giá (bình quân cuối tháng chưa chạy) thì đếm riêng.
        var movs = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && docIds.Contains(m.DocumentId)).ToListAsync();
        var movIds = movs.Select(m => m.Id).ToList();
        var vals = (await db.StockValuations.AsNoTracking().Where(v => v.CompanyId == companyId && v.VoidedAt == null && movIds.Contains(v.MovementId)).ToListAsync())
            .GroupBy(v => v.MovementId).ToDictionary(g => g.Key, g => g.Sum(v => v.Value));
        var movByLine = movs.GroupBy(m => (m.DocumentId, m.LineNo)).ToDictionary(g => g.Key, g => g.ToList());
        // Các dòng hóa đơn bán đang ghi sổ cùng lấy một dòng phiếu kho, theo thứ tự lập hóa đơn: số lượng cộng dồn trước và sau từng dòng.
        var covers = await (from l in db.CommercialInvoiceLines.AsNoTracking()
                            join i in db.CommercialInvoices.AsNoTracking() on l.InvoiceId equals i.Id
                            where i.CompanyId == companyId && i.Kind == InvoiceKind.Sales && i.Status == InvoiceStatus.Posted && l.StockDocumentId != null && docIds.Contains(l.StockDocumentId.Value)
                                  && (i.Purpose == InvoicePurpose.Normal || i.Purpose == InvoicePurpose.Return)
                            select new { l.Id, Doc = l.StockDocumentId!.Value, l.StockLineNo, l.StockQuantity, i.Purpose, i.PostingDate, i.Number, l.LineNo }).ToListAsync();
        var span = new Dictionary<Guid, (decimal Before, decimal After)>();
        foreach (var g in covers.Where(c => c.StockLineNo != null && c.StockQuantity is > 0).GroupBy(c => (c.Doc, c.StockLineNo, c.Purpose)))
        {
            var sum = 0m;
            foreach (var c in g.OrderBy(c => c.PostingDate).ThenBy(c => c.Number, StringComparer.Ordinal).ThenBy(c => c.LineNo)) { span[c.Id] = (sum, sum + c.StockQuantity!.Value); sum += c.StockQuantity!.Value; }
        }
        (decimal Cost, bool Uncosted) CostOf(Guid invoiceLine, Guid? doc, int? lineNo, decimal? qty, InvoicePurpose p)
        {
            if (p is not (InvoicePurpose.Normal or InvoicePurpose.Return) || doc is null || lineNo is null || qty is null or 0) return (0, false);
            if (!movByLine.TryGetValue((doc.Value, lineNo.Value), out var ms)) return (0, true);
            var total = ms.Sum(m => Math.Abs(m.Quantity));
            if (total == 0 || ms.Any(m => !vals.ContainsKey(m.Id))) return (0, true);
            var value = ms.Sum(m => Math.Abs(vals[m.Id]));
            decimal Part(decimal q) => q >= total ? value : MoneyMath.Round(value * q / total, 0);
            // Hóa đơn đã đảo, hủy không còn trong phần cộng dồn: tính riêng theo số lượng của nó như trước.
            var cost = span.TryGetValue(invoiceLine, out var at) ? Part(at.After) - Part(at.Before) : MoneyMath.Round(value * qty.Value / total, 0);
            return (Sign(p) * cost, false);
        }
        return CostOf;
    }

    /// <summary>Một phần điều chỉnh giá vốn sau khi bán, đã gắn vào hóa đơn bán: ghi theo ngày của chứng từ điều chỉnh (quyết định 19, 28/12/2026).</summary>
    internal sealed record CostAdjustmentShare(Guid InvoiceId, Guid PartnerId, Guid ItemId, DateOnly Date, decimal Amount);

    /// <summary>
    /// Điều chỉnh giá vốn của hàng đã bán trong khoảng ngày (chi phí mua phân bổ, chênh giá hóa đơn mua, chiết khấu mua ghi sau khi hàng đã xuất), theo bảng
    /// <c>issue_cost_adjustments</c>. Phần của một dòng phiếu xuất chia cho các hóa đơn bán thường đang ghi sổ theo lượng hóa đơn; phần lượng chưa lập hóa đơn không tính.
    /// Chỉ đọc, không đổi bút toán: dòng gốc giữ giá vốn ban đầu, khoản này là dòng điều chỉnh riêng.
    /// </summary>
    internal static async Task<List<CostAdjustmentShare>> CostAdjustmentsAsync(HakDbContext db, Guid companyId, DateOnly from, DateOnly to, Guid? itemId = null)
    {
        var adj = await db.IssueCostAdjustments.AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.AdjustmentDate >= from && a.AdjustmentDate <= to && (itemId == null || a.ItemId == itemId)).ToListAsync();
        if (adj.Count == 0) return [];
        var docIds = adj.Select(a => a.IssueDocumentId).Distinct().ToList();
        var issueQty = (await db.StockDocumentLines.AsNoTracking().Where(l => docIds.Contains(l.DocumentId)).Select(l => new { l.DocumentId, l.LineNo, l.Quantity }).ToListAsync())
            .ToDictionary(l => (l.DocumentId, l.LineNo), l => l.Quantity);
        var sold = await (from l in db.CommercialInvoiceLines.AsNoTracking()
                          join i in db.CommercialInvoices.AsNoTracking() on l.InvoiceId equals i.Id
                          where i.CompanyId == companyId && i.Kind == InvoiceKind.Sales && i.Purpose == InvoicePurpose.Normal && i.Status == InvoiceStatus.Posted
                                && l.StockDocumentId != null && docIds.Contains(l.StockDocumentId.Value) && l.StockQuantity > 0
                          select new { i.Id, i.PartnerId, Doc = l.StockDocumentId!.Value, l.StockLineNo, Qty = l.StockQuantity!.Value, i.PostingDate, i.Number, l.LineNo }).ToListAsync();
        var dp = await (from c in db.Companies join x in db.Currencies on c.FunctionalCurrency equals x.Code where c.Id == companyId select x.DecimalPlaces).FirstAsync();
        var result = new List<CostAdjustmentShare>();
        foreach (var g in adj.GroupBy(a => (a.IssueDocumentId, a.IssueLineNo, a.ItemId, a.AdjustmentDate, a.SourceId)))
        {
            var amount = g.Sum(a => a.Amount);
            if (amount == 0) continue;
            var cover = sold.Where(x => x.Doc == g.Key.IssueDocumentId && x.StockLineNo == g.Key.IssueLineNo)
                .OrderBy(x => x.PostingDate).ThenBy(x => x.Number, StringComparer.Ordinal).ThenBy(x => x.LineNo).ToList();
            if (cover.Count == 0) continue;
            var weights = cover.Select(x => x.Qty).ToList();
            var rest = issueQty.GetValueOrDefault((g.Key.IssueDocumentId, g.Key.IssueLineNo)) - weights.Sum();
            if (rest > 0) weights.Add(rest);                                    // phần lượng chưa lập hóa đơn giữ phần của nó, không dồn vào hóa đơn đã lập
            var parts = Production.ProductionCostService.Spread(amount, weights, MoneyMath.HasAtMostDecimals(amount, dp) ? dp : MoneyMath.StorageScale);
            for (var i = 0; i < cover.Count; i++)
                if (parts[i] != 0) result.Add(new(cover[i].Id, cover[i].PartnerId, g.Key.ItemId, g.Key.AdjustmentDate, parts[i]));
        }
        return result;
    }

    public async Task<SalesAnalysis> AnalyseAsync(SessionContext ctx, DateOnly fromDate, DateOnly toDate)
    {
        ctx.Require(Permissions.ReportView);
        var raw = await (from l in db.CommercialInvoiceLines.AsNoTracking()
                         join i in db.CommercialInvoices.AsNoTracking() on l.InvoiceId equals i.Id
                         where i.CompanyId == ctx.CompanyId && i.Kind == InvoiceKind.Sales && i.Status == InvoiceStatus.Posted && i.PostingDate >= fromDate && i.PostingDate <= toDate && !l.IsPassThroughFee
                         select new { i.Id, LineId = l.Id, i.PartnerId, i.PostingDate, i.Purpose, l.ItemId, l.StockQuantity, l.BasisQuantity, l.FunctionalAmount, l.AdvanceDifference, l.VatAmount, l.StockDocumentId, l.StockLineNo }).ToListAsync();
        var CostOf = await CostLookupAsync(db, ctx.CompanyId, raw.Where(r => r.StockDocumentId != null).Select(r => r.StockDocumentId!.Value).Distinct().ToList());
        var items = await db.Items.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId).ToDictionaryAsync(x => x.Id);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id);
        var lines = raw.Select(r => { var (c, u) = CostOf(r.LineId, r.StockDocumentId, r.StockLineNo, r.StockQuantity, r.Purpose);
            return (r.Id, r.PartnerId, r.PostingDate, r.ItemId, Qty: Sign(r.Purpose) * (r.Purpose is InvoicePurpose.Normal or InvoicePurpose.Return ? r.StockQuantity ?? (r.StockDocumentId is null && r.ItemId is { } sid && items.TryGetValue(sid, out var si) && si.IsService ? r.BasisQuantity : 0) : 0),
            Rev: Sign(r.Purpose) * (r.FunctionalAmount + (r.AdvanceDifference ?? 0)), Vat: Sign(r.Purpose) * r.VatAmount, Cost: c, Uncosted: u); }).ToList();
        // Điều chỉnh giá vốn sau khi bán: dòng riêng theo ngày của chứng từ điều chỉnh, gắn vào hóa đơn, đối tượng, vật tư của hàng đã bán.
        lines.AddRange((await CostAdjustmentsAsync(db, ctx.CompanyId, fromDate, toDate)).Select(a => (Id: a.InvoiceId, PartnerId: a.PartnerId, PostingDate: a.Date, ItemId: (Guid?)a.ItemId,
            Qty: 0m, Rev: 0m, Vat: 0m, Cost: a.Amount, Uncosted: false)));

        static SalesAnalysisRow Row(string key, string name, IEnumerable<(Guid Id, Guid PartnerId, DateOnly PostingDate, Guid? ItemId, decimal Qty, decimal Rev, decimal Vat, decimal Cost, bool Uncosted)> g)
        {
            var list = g.ToList();
            return new SalesAnalysisRow(key, name, list.Sum(x => x.Qty), list.Sum(x => x.Rev), list.Sum(x => x.Vat), list.Select(x => x.Id).Distinct().Count(), list.Sum(x => x.Cost), list.Count(x => x.Uncosted));
        }
        var byItem = lines.GroupBy(l => l.ItemId).Select(g => Row(g.Key is { } id ? items[id].Code : "", g.Key is { } i2 ? items[i2].Name : "(không theo vật tư)", g)).OrderByDescending(r => r.Revenue).ToList();
        var byPartner = lines.GroupBy(l => l.PartnerId).Select(g => Row(partners[g.Key].Code, partners[g.Key].Name, g)).OrderByDescending(r => r.Revenue).ToList();
        var byMonth = lines.GroupBy(l => $"{l.PostingDate.Year:D4}-{l.PostingDate.Month:D2}").Select(g => Row(g.Key, g.Key, g)).OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
        // Theo loại: hàng hóa (vật tư qua kho), dịch vụ (vật tư dịch vụ), khác (dòng không gắn vật tư).
        string TypeOf(Guid? id) => id is { } x && items.TryGetValue(x, out var it) ? (it.IsService ? "SERVICE" : "GOODS") : "OTHER";
        var typeNames = new Dictionary<string, string> { ["GOODS"] = "Hàng hóa", ["SERVICE"] = "Dịch vụ", ["OTHER"] = "Khác (không gắn vật tư)" };
        var byType = lines.GroupBy(l => TypeOf(l.ItemId)).Select(g => Row(g.Key, typeNames[g.Key], g)).OrderBy(r => r.Key == "GOODS" ? 0 : r.Key == "SERVICE" ? 1 : 2).ToList();
        return new SalesAnalysis(fromDate, toDate, byItem, byPartner, byMonth, lines.Sum(l => l.Rev), lines.Sum(l => l.Vat), lines.Sum(l => l.Cost), lines.Count(l => l.Uncosted), byType);
    }

    /// <summary>
    /// Báo cáo thu tiền bán hàng: tiền khách đã trả (phiếu thu tiền mặt, báo có ngân hàng, thu ngoại tệ theo hóa đơn ở màn Ngoại tệ, ghi bên Có của TK phải thu) theo khách hàng.
    /// Phiếu bị đảo: bút toán đảo (loại REV) trừ lại đúng số đó vào ngày đảo, nên đảo trong kỳ thì phiếu không còn tính. Thu ngoại tệ có chiết khấu thanh toán: phần chiết khấu không phải tiền thu.
    /// </summary>
    public async Task<CollectionReport> CollectionsAsync(SessionContext ctx, DateOnly fromDate, DateOnly toDate)
    {
        ctx.Require(Permissions.ReportView);
        var ar = (await db.AccountRoleMappings.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "AR_TRADE"))?.AccountId
                 ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa ánh xạ vai trò tài khoản AR_TRADE.");
        // Chiết khấu thanh toán cho khách (bên bán): vai trò PAYMENT_DISCOUNT_EXPENSE, như FxPaymentService và DiscountReportService.
        var discount = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "PAYMENT_DISCOUNT_EXPENSE").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        var (fxPay, payDisc) = (Fx.FxPaymentService.Source, Trade.PaymentDiscountService.Source);
        var raw = await (from v in db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId)
                         join o in db.Vouchers.AsNoTracking() on v.ReversesVoucherId equals (Guid?)o.Id into os
                         from o in os.DefaultIfEmpty()
                         join e in db.JournalEntries.AsNoTracking() on v.Id equals e.VoucherId
                         join l in db.JournalLines.AsNoTracking().Where(l => (l.AccountId == ar || l.AccountId == discount) && l.PostingDate >= fromDate && l.PostingDate <= toDate) on e.Id equals l.JournalEntryId
                         where v.VoucherType == VoucherTypes.CashReceipt || v.VoucherType == VoucherTypes.BankReceipt || v.SourceSystem == fxPay || v.SourceSystem == payDisc || o != null
                         select new
                         {
                             l.PartnerId, l.AccountId, l.Side, l.Amount, v.VoucherType, v.SourceSystem, v.SourceId, VoucherId = v.Id,
                             Original = (Guid?)o.Id, OriginalType = o.VoucherType, OriginalSource = o.SourceSystem, OriginalSourceId = o.SourceId,
                         }).ToListAsync();
        // Thu ngoại tệ theo hóa đơn: nguồn HAK.FXPAY, hoặc HAK.PAYDISC có mã "FX:" khi có chiết khấu (chứng từ chiết khấu VND riêng không phải tiền thu).
        static bool Collection(string? type, string? source, string? sourceId)
            => type == VoucherTypes.CashReceipt || type == VoucherTypes.BankReceipt || source == Fx.FxPaymentService.Source
               || source == Trade.PaymentDiscountService.Source && sourceId != null && sourceId.StartsWith("FX:", StringComparison.Ordinal);
        var counted = new List<(Guid Receipt, Guid? PartnerId, decimal Amount)>();
        foreach (var r in raw)
        {
            var reversal = r.Original is not null;
            var (type, source, sourceId) = reversal ? (r.OriginalType, r.OriginalSource, r.OriginalSourceId) : (r.VoucherType, r.SourceSystem, r.SourceId);
            if (!Collection(type, source, sourceId)) continue;
            var fx = type != VoucherTypes.CashReceipt && type != VoucherTypes.BankReceipt;
            // Gốc: Có TK phải thu cộng; thu ngoại tệ có chiết khấu thì Nợ TK chiết khấu trừ ra. Bút toán đảo đổi chiều mọi dòng nên xét chiều ngược lại, dấu ngược lại.
            if (r.AccountId != ar && !fx) continue;
            var (want, sign) = r.AccountId == ar ? (Side.Credit, 1m) : (Side.Debit, -1m);
            if (reversal) (want, sign) = (want == Side.Debit ? Side.Credit : Side.Debit, -sign);
            if (r.Side == want) counted.Add((r.Original ?? r.VoucherId, r.PartnerId, sign * r.Amount));
        }
        // Dòng chiết khấu không ghi đối tượng: lấy khách hàng của dòng phải thu cùng chứng từ (chứng từ thu ngoại tệ chỉ một khách hàng); dòng phải thu giữ đối tượng của chính nó.
        var partnerOf = counted.Where(c => c.PartnerId != null).GroupBy(c => c.Receipt).ToDictionary(g => g.Key, g => g.First().PartnerId!.Value);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id);
        var by = counted.Select(c => (c.Receipt, Partner: c.PartnerId ?? partnerOf.GetValueOrDefault(c.Receipt), c.Amount)).Where(c => c.Partner != Guid.Empty).GroupBy(c => c.Partner)
            .Select(g => new CollectionRow(partners[g.Key].Code, partners[g.Key].Name, g.Sum(x => x.Amount),
                g.GroupBy(x => x.Receipt).Count(r => r.Sum(x => x.Amount) > 0)))
            .Where(r => r.Collected != 0 || r.Receipts != 0)
            .OrderByDescending(r => r.Collected).ToList();
        return new CollectionReport(fromDate, toDate, by, by.Sum(r => r.Collected));
    }
}
