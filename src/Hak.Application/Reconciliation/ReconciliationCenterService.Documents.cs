using System.Globalization;
using System.Xml.Linq;
using Hak.Application.Common;
using Hak.Application.Rules;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Cycles;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reconciliation;

/// <summary>Nhóm 2: mua hàng, bán hàng, hóa đơn điện tử, sản xuất.</summary>
public sealed partial class ReconciliationCenterService
{
    /// <summary>Hàng đã nhận hoặc đã giao mà chưa có hóa đơn đến ngày cuối kỳ: chuyển kỳ hợp lệ, quá số ngày quy ước thì thành cảnh báo.</summary>
    private async Task UninvoicedAsync(Scope s, Sheet sheet, InvoiceKind kind)
    {
        var purchase = kind == InvoiceKind.Purchase;
        var rows = await invoices.UninvoicedAsync(s.Ctx, kind, s.To);
        foreach (var r in rows)
        {
            var overdue = s.Overdue(r.PostingDate);
            var note = purchase ? "Hàng đã nhập kho, chưa có hóa đơn của nhà cung cấp." : "Hàng đã xuất giao, chưa lập hóa đơn bán.";
            if (overdue) note += $" Đã {s.To.DayNumber - r.PostingDate.DayNumber} ngày, quá {s.OverdueDays} ngày.";
            if (purchase && r.RemainingValue is { } value) note += $" Còn {r.RemainingQuantity.Vn()} {r.Unit} chưa có hóa đơn.";
            sheet.Add(overdue ? ReconcileStatus.Warning : ReconcileStatus.CarryOver, purchase ? "Phiếu nhập và hóa đơn mua" : "Phiếu xuất và hóa đơn bán", $"{r.StockDocumentNumber}, {r.ItemCode}", r.PostingDate,
                purchase && r.RemainingValue is not null ? r.RemainingValue : r.RemainingQuantity, 0, note, ReconcileTarget.Stock(r.StockDocumentId), unit: purchase && r.RemainingValue is not null ? null : r.Unit);
        }
        sheet.Notes.Add(purchase ? $"{rows.Count} dòng hàng về chưa có hóa đơn, giá trị {rows.Sum(r => r.RemainingValue ?? 0).Vn()}." : $"{rows.Count} dòng hàng đã giao chưa có hóa đơn.");
    }

    /// <summary>Hóa đơn hàng hóa đã ghi sổ mà không gắn phiếu kho, và lượng trên hóa đơn vượt lượng trên phiếu kho.</summary>
    private async Task InvoiceWithoutStockAsync(Scope s, Sheet sheet, InvoiceKind kind)
    {
        var purchase = kind == InvoiceKind.Purchase;
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == s.Company).ToDictionaryAsync(i => i.Id);
        var goodsAccounts = purchase ? items.Values.Where(i => !i.IsService && i.InventoryAccountId != null).Select(i => i.InventoryAccountId!.Value).ToHashSet() : [];
        // Tài khoản doanh thu hàng hóa có thể dùng chung cho dịch vụ, nên dòng chỉ nhận ra qua tài khoản là cảnh báo, không kết luận.
        var revenue = purchase ? [] : items.Values.Where(i => !i.IsService && i.RevenueAccountId != null).Select(i => i.RevenueAccountId!.Value).Concat((await RolesAsync(s.Company, "SALES_REVENUE")).Values)
            .Except(items.Values.Where(i => i.IsService && i.RevenueAccountId != null).Select(i => i.RevenueAccountId!.Value)).ToHashSet();
        var posted = db.CommercialInvoices.Where(i => i.CompanyId == s.Company && i.Kind == kind && i.Status == InvoiceStatus.Posted && i.Purpose == InvoicePurpose.Normal && i.PostingDate >= s.From && i.PostingDate <= s.To);
        var bare = await (from l in db.CommercialInvoiceLines join i in posted on l.InvoiceId equals i.Id where l.StockDocumentId == null && !l.IsPassThroughFee
                          select new { i.Id, i.Number, i.PostingDate, l.LineNo, l.ItemId, l.AccountId, l.FunctionalAmount, l.AdvanceDifference, l.OrderId, l.OrderLineNo }).AsNoTracking().ToListAsync();
        var orderIds = bare.Where(l => l.OrderId != null).Select(l => l.OrderId!.Value).Distinct().ToList();
        var ordered = await db.TradeOrderLines.AsNoTracking().Where(l => orderIds.Contains(l.OrderId)).ToDictionaryAsync(l => (l.OrderId, l.LineNo), l => l.ItemId);
        foreach (var l in bare)
        {
            var item = l.ItemId ?? (l.OrderId is { } o && ordered.TryGetValue((o, l.OrderLineNo ?? 0), out var it) ? it : null);
            var known = item is { } x && items.TryGetValue(x, out var found) ? found : null;
            if (known is { IsService: true }) continue;
            var sure = known is not null || (l.AccountId is { } a && goodsAccounts.Contains(a));
            if (!sure && !(l.AccountId is { } acc && revenue.Contains(acc))) continue;
            sheet.Add(sure ? ReconcileStatus.Difference : ReconcileStatus.Warning, purchase ? "Hóa đơn mua và phiếu nhập" : "Hóa đơn bán và phiếu xuất", $"{l.Number}, dòng {l.LineNo}{(known is null ? "" : $", {known.Code}")}", l.PostingDate, l.FunctionalAmount + (l.AdvanceDifference ?? 0), 0,
                purchase ? "Hóa đơn hàng hóa đã ghi sổ nhưng không gắn phiếu nhập kho: sổ cái có hàng mà sổ kho không có."
                : sure ? "Hóa đơn bán hàng hóa đã ghi sổ nhưng không gắn phiếu xuất kho: đã ghi doanh thu, chưa ghi giá vốn."
                : "Dòng ghi vào tài khoản doanh thu hàng hóa nhưng không gắn phiếu xuất kho. Bỏ qua nếu là dịch vụ; nếu là hàng hóa thì chưa ghi giá vốn.", ReconcileTarget.Invoice(l.Id, !purchase));
        }

        // Lũy kế mọi hóa đơn còn hiệu lực trên các dòng phiếu kho mà hóa đơn của kỳ dùng tới.
        var usedDocs = db.CommercialInvoiceLines.Where(l => l.StockDocumentId != null && posted.Any(i => i.Id == l.InvoiceId)).Select(l => l.StockDocumentId!.Value);
        var usage = await (from l in db.CommercialInvoiceLines join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                           where i.CompanyId == s.Company && i.Status == InvoiceStatus.Posted && i.Purpose == InvoicePurpose.Normal && i.PostingDate <= s.To && l.StockDocumentId != null && usedDocs.Contains(l.StockDocumentId.Value)
                           select new { i.Id, i.Number, i.PostingDate, Doc = l.StockDocumentId!.Value, Line = l.StockLineNo ?? 0, l.StockQuantity }).AsNoTracking().ToListAsync();
        var stockLines = await (from l in db.StockDocumentLines join d in db.StockDocuments on l.DocumentId equals d.Id where d.CompanyId == s.Company && usedDocs.Contains(d.Id)
                                select new { d.Id, d.Number, d.Status, l.LineNo, l.ItemId, l.Quantity }).AsNoTracking().ToDictionaryAsync(x => (x.Id, x.LineNo));
        foreach (var g in usage.GroupBy(u => (u.Doc, u.Line)))
        {
            var last = g.MaxBy(u => u.PostingDate)!;
            var check = purchase ? "Lượng hóa đơn mua và phiếu nhập" : "Lượng hóa đơn bán và phiếu xuất";
            if (!stockLines.TryGetValue(g.Key, out var sl) || sl.Status != StockDocumentStatus.Posted)
                sheet.Add(ReconcileStatus.Difference, check, last.Number, last.PostingDate, g.Sum(u => u.StockQuantity ?? 0), 0, $"Hóa đơn đã ghi sổ nhưng phiếu kho {(sl is null ? "" : sl.Number + " ")}không còn hiệu lực trên sổ kho.", ReconcileTarget.Invoice(last.Id, !purchase), unit: sl is null ? "" : items[sl.ItemId].Unit);
            else if (g.Sum(u => u.StockQuantity ?? 0) is var q && q > sl.Quantity)
                sheet.Add(ReconcileStatus.Difference, check, $"{last.Number}, {items[sl.ItemId].Code}", last.PostingDate, q, sl.Quantity, $"Lượng trên các hóa đơn vượt lượng của phiếu {sl.Number}.", ReconcileTarget.Invoice(last.Id, !purchase), unit: items[sl.ItemId].Unit);
        }
    }

    private async Task PurchaseAsync(Scope s, Sheet sheet)
    {
        await UninvoicedAsync(s, sheet, InvoiceKind.Purchase);
        await InvoiceWithoutStockAsync(s, sheet, InvoiceKind.Purchase);

        // Ba bên: chỉ hóa đơn có đơn đặt hàng hoặc biên bản kiểm nghiệm mới có vế để so. Quy tắc và dung sai lấy đúng của bước chấp nhận thanh toán.
        var orderDocs = db.StockDocumentLines.Where(l => l.CompanyId == s.Company && l.OrderId != null).Select(l => l.DocumentId);
        var inspected = db.GoodsInspections.Where(g => !g.IsCancelled).Select(g => g.StockDocumentId);
        var candidates = await db.CommercialInvoices.AsNoTracking().Where(i => i.CompanyId == s.Company && i.Kind == InvoiceKind.Purchase && i.Status == InvoiceStatus.Posted && i.Purpose == InvoicePurpose.Normal
                && i.PostingDate >= s.From && i.PostingDate <= s.To && i.Lines.Any(l => l.OrderId != null || l.StockDocumentId != null && (orderDocs.Contains(l.StockDocumentId.Value) || inspected.Contains(l.StockDocumentId.Value))))
            .Select(i => new { i.Id, i.Number, i.PostingDate, i.Currency }).ToListAsync();
        var ids = candidates.Select(c => c.Id).ToList();
        var approved = (await db.PurchaseVarianceApprovals.AsNoTracking().Where(a => a.CompanyId == s.Company && ids.Contains(a.InvoiceId) && a.Status == VarianceApprovalStatus.Active).ToListAsync()).ToLookup(a => a.InvoiceId, a => a.SnapshotHash);
        var results = await matches.MatchManyAsync(s.Ctx, ids);
        foreach (var c in candidates)
        {
            var m = results[c.Id];
            var accepted = approved[c.Id].Contains(m.SnapshotHash);
            foreach (var (l, f) in m.Lines.SelectMany(l => l.Flags.Where(f => f.Blocking).Select(f => (l, f))))
            {
                var status = accepted ? ReconcileStatus.CarryOver : ReconcileStatus.Difference;
                var note = f.Message + (accepted ? " Sai lệch đã được duyệt." : "");
                var reference = $"{c.Number}, dòng {l.LineNo}{(l.ItemCode is null ? "" : $", {l.ItemCode}")}";
                // Đơn giá: quy ra tiền khi hóa đơn là tiền hạch toán; hóa đơn ngoại tệ chỉ nêu hai đơn giá.
                if (f.Code == "PRICE_DIFF")
                {
                    if (c.Currency is null && l.InvoicedQty is { } q && l.OrderPrice is { } op) sheet.Add(status, "Giá hóa đơn mua và đơn đặt hàng", reference, c.PostingDate, l.UnitPrice * q, op * q, note, ReconcileTarget.Invoice(c.Id, false));
                    else sheet.Add(status, "Giá hóa đơn mua và đơn đặt hàng", reference, c.PostingDate, l.UnitPrice, l.OrderPrice, note, ReconcileTarget.Invoice(c.Id, false), unit: $"{c.Currency}/đơn vị");
                }
                else if (f.Code == "OVER_ORDER") sheet.Add(status, "Lượng hóa đơn mua và đơn đặt hàng", reference, c.PostingDate, l.CumulativeInvoicedOnOrder, l.OrderedQty, note, ReconcileTarget.Invoice(c.Id, false), unit: "đơn vị");
                else sheet.Add(status, "Lượng hóa đơn mua và lượng nhận đạt", reference, c.PostingDate, l.CumulativeInvoicedOnReceipt ?? l.InvoicedQty, l.AcceptedQty, note, ReconcileTarget.Invoice(c.Id, false), unit: "đơn vị");
            }
        }
    }

    private async Task SalesAsync(Scope s, Sheet sheet)
    {
        await UninvoicedAsync(s, sheet, InvoiceKind.Sales);
        await InvoiceWithoutStockAsync(s, sheet, InvoiceKind.Sales);
    }

    private async Task EInvoiceAsync(Scope s, Sheet sheet)
    {
        var docs = await db.EInvoiceDocuments.AsNoTracking().Where(d => d.CompanyId == s.Company && d.IssueDate >= s.From && d.IssueDate <= s.To).ToListAsync();
        var invoiceIds = docs.Where(d => d.InvoiceId != null).Select(d => d.InvoiceId!.Value).Distinct().ToList();
        var relatedIds = docs.Where(d => d.RelatedDocumentId != null).Select(d => d.RelatedDocumentId!.Value).Distinct().ToList();
        var related = await db.EInvoiceDocuments.AsNoTracking().Where(d => relatedIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id);
        var allInvoices = invoiceIds.Concat(related.Values.Where(d => d.InvoiceId != null).Select(d => d.InvoiceId!.Value)).Distinct().ToList();
        var erp = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).Where(i => allInvoices.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        static decimal Total(CommercialInvoice i) => i.Lines.Sum(l => l.FunctionalAmount + l.VatAmount);
        var reported = new HashSet<Guid>();
        foreach (var d in docs)
        {
            if (d.InvoiceId is not { } iid || !erp.TryGetValue(iid, out var inv)) continue;   // điều chỉnh thông tin: không có số tiền để so
            var target = ReconcileTarget.Invoice(iid, true);
            var no = $"{inv.Number}{(d.Number is null ? "" : $", {d.Series}/{d.Number}")}";
            if (d.Status == EInvoiceDocStatus.Issuing)
            {
                reported.Add(iid);
                sheet.Add(s.To.DayNumber - d.IssueDate.DayNumber > 1 ? ReconcileStatus.Warning : ReconcileStatus.CarryOver, "Hóa đơn bán và hóa đơn điện tử", no, d.IssueDate, Total(inv), 0, $"Đang chờ kết quả của nhà cung cấp hóa đơn điện tử.{(d.LastError is null ? "" : $" Lỗi gần nhất: {d.LastError}")}", new("einvoice"));
            }
            else if (d.Status == EInvoiceDocStatus.Rejected)
            {
                if (inv.Status == InvoiceStatus.Cancelled || docs.Any(x => x.InvoiceId == iid && (x.RequestedAt > d.RequestedAt || x.Status is EInvoiceDocStatus.Issued or EInvoiceDocStatus.Issuing))) continue;
                reported.Add(iid);
                sheet.Add(ReconcileStatus.Warning, "Hóa đơn bán và hóa đơn điện tử", no, d.IssueDate, Total(inv), 0, $"Hóa đơn điện tử bị từ chối{(d.LastError is null ? "" : $": {d.LastError}")}. Sửa rồi phát hành lại.", new("einvoice"));
            }
            else if (d.Status == EInvoiceDocStatus.Issued)
            {
                reported.Add(iid);
                if (inv.Status != InvoiceStatus.Posted)
                {
                    sheet.Add(ReconcileStatus.Difference, "Hóa đơn điện tử và sổ", no, d.IssueDate, 0, Total(inv), $"Đã phát hành hóa đơn điện tử nhưng hóa đơn trong phần mềm chưa ghi sổ{(d.PostError is null ? "" : $": {d.PostError}")}.", d.PostError is null ? target : new("einvoice"));
                    continue;
                }
                if (inv.InvoiceSeries != d.Series || inv.InvoiceNo != d.Number)
                    sheet.Add(ReconcileStatus.Difference, "Ký hiệu, số hóa đơn", no, d.IssueDate, null, null, $"Phần mềm ghi {inv.InvoiceSeries}/{inv.InvoiceNo}, hóa đơn điện tử là {d.Series}/{d.Number}.", target);
                CompareXml(sheet, d, inv, no, target);
            }
            if (d.Status == EInvoiceDocStatus.Issued && d.Relation != EInvoiceRelation.Original)
            {
                var origin = d.RelatedDocumentId is { } rid ? related.GetValueOrDefault(rid) : null;
                var book = origin?.InvoiceId is { } oid ? erp.GetValueOrDefault(oid) : null;
                if (origin is null) sheet.Add(ReconcileStatus.Difference, "Hóa đơn điều chỉnh, thay thế và hóa đơn gốc", no, d.IssueDate, null, null, "Không tìm thấy hóa đơn điện tử gốc.", new("einvoice"));
                else if (d.Relation == EInvoiceRelation.Replacement && (origin.Status != EInvoiceDocStatus.Replaced || book is { Status: InvoiceStatus.Posted }))
                    sheet.Add(ReconcileStatus.Difference, "Hóa đơn điều chỉnh, thay thế và hóa đơn gốc", no, d.IssueDate, Total(inv), book is { Status: InvoiceStatus.Posted } ? Total(book) : null, $"Hóa đơn gốc {origin.Series}/{origin.Number} đã có bản thay thế nhưng vẫn còn hiệu lực trên sổ.", target);
                else if (d.Relation == EInvoiceRelation.Adjustment && inv.AdjustsInvoiceId != origin.InvoiceId)
                    sheet.Add(ReconcileStatus.Difference, "Hóa đơn điều chỉnh, thay thế và hóa đơn gốc", no, d.IssueDate, null, null, $"Hóa đơn điện tử điều chỉnh cho {origin.Series}/{origin.Number} nhưng hóa đơn trên sổ gắn với hóa đơn khác.", target);
            }
        }

        // Dữ liệu hóa đơn điện tử đầu ra đã nhập hoặc nhận về: dùng đúng phép đối chiếu của màn Thuế GTGT.
        var hasData = docs.Count > 0 || await db.EInvoiceRecords.AnyAsync(r => r.CompanyId == s.Company && r.Direction == TaxDirection.Output);
        var differences = (await vat.ReconcileAsync(s.Ctx, s.From, s.To)).Differences.Where(x => x.Direction == TaxDirection.Output).ToList();
        foreach (var x in differences)
        {
            if (x.InvoiceId is { } id && reported.Contains(id)) continue;
            AddVatDifference(sheet, x, hasData);
        }
        if (!hasData) sheet.Notes.Add("Phần mềm chưa có dữ liệu hóa đơn điện tử đầu ra nào." + (differences.Count > 0 ? " Các hóa đơn bán bên dưới chỉ là chưa đối chiếu được, chưa kết luận là lệch." : ""));
        else sheet.Notes.Add($"{docs.Count(d => d.Status == EInvoiceDocStatus.Issued)} hóa đơn điện tử đã phát hành trong kỳ.");
    }

    /// <summary>So bản XML đã ký với hóa đơn trong phần mềm. Hóa đơn điều chỉnh giảm có nơi ghi số âm, có nơi ghi số dương kèm tính chất, nên so độ lớn.</summary>
    private static void CompareXml(Sheet sheet, EInvoiceDocument d, CommercialInvoice inv, string reference, ReconcileTarget target)
    {
        XDocument? xml = null;
        try { if (!string.IsNullOrWhiteSpace(d.XmlContent)) xml = XDocument.Parse(d.XmlContent); } catch (System.Xml.XmlException) { /* báo ở dưới */ }
        decimal? Number(string tag) => decimal.TryParse(xml?.Descendants().FirstOrDefault(e => e.Name.LocalName == tag)?.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? Math.Abs(v) : null;
        if (Number("TgTCThue") is not { } before || Number("TgTThue") is not { } tax)
        {
            sheet.Add(ReconcileStatus.Warning, "Hóa đơn và bản XML đã ký", reference, d.IssueDate, null, null, "Không có hoặc không đọc được tổng tiền trong bản XML nên chưa so được.", new("einvoice"));
            return;
        }
        // Phí thu hộ nằm ở phần các loại phí của hóa đơn điện tử, không thuộc tổng tiền chưa thuế.
        var (own, ownTax) = (Math.Abs(inv.Lines.Where(l => !l.IsPassThroughFee).Sum(l => l.FunctionalAmount)), Math.Abs(inv.Lines.Sum(l => l.VatAmount)));
        if (own != before) sheet.Add(ReconcileStatus.Difference, "Tiền hàng trên sổ và bản XML đã ký", reference, d.IssueDate, own, before, "Tiền hàng trên sổ khác hóa đơn điện tử đã ký.", target);
        if (ownTax != tax) sheet.Add(ReconcileStatus.Difference, "Tiền thuế trên sổ và bản XML đã ký", reference, d.IssueDate, ownTax, tax, "Thuế GTGT trên sổ khác hóa đơn điện tử đã ký.", target);
        foreach (var (tag, mine) in new[] { ("KyHieu", inv.InvoiceSeries), ("SoHoaDon", inv.InvoiceNo) })
            if (xml!.Descendants().FirstOrDefault(e => e.Name.LocalName == tag)?.Value is { Length: > 0 } signed && signed != mine)
                sheet.Add(ReconcileStatus.Difference, "Ký hiệu, số hóa đơn", reference, d.IssueDate, null, null, $"Phần mềm ghi {mine}, bản XML đã ký ghi {signed}.", target);
    }

    private static void AddVatDifference(Sheet sheet, TaxDifference x, bool hasData)
    {
        var sales = x.Direction == TaxDirection.Output;
        var target = x.InvoiceId is { } id ? ReconcileTarget.Invoice(id, sales) : new ReconcileTarget("vat", Tab: "rec");
        decimal? eTotal = x.EInvoiceAmount + x.EInvoiceVat, bookTotal = x.BooksAmount + x.BooksVat;
        var (status, check, left, right) = x.Type switch
        {
            TaxDiffType.MissingEInvoice => (sales && hasData ? ReconcileStatus.Difference : ReconcileStatus.Warning, "Hóa đơn trên sổ và hóa đơn điện tử", bookTotal, (decimal?)0),
            TaxDiffType.MissingInBooks => (sales ? ReconcileStatus.Difference : ReconcileStatus.CarryOver, "Hóa đơn trên sổ và hóa đơn điện tử", 0, eTotal),
            TaxDiffType.AmountDifference => (ReconcileStatus.Difference, "Tiền hàng trên sổ và hóa đơn điện tử", x.BooksAmount, x.EInvoiceAmount),
            TaxDiffType.VatDifference => (ReconcileStatus.Difference, "Tiền thuế trên sổ và hóa đơn điện tử", x.BooksVat, x.EInvoiceVat),
            TaxDiffType.CancelledButRecorded => (ReconcileStatus.Difference, "Hóa đơn trên sổ và hóa đơn điện tử", bookTotal, 0),
            TaxDiffType.PeriodDifference => (ReconcileStatus.CarryOver, "Kỳ hạch toán và kỳ của hóa đơn điện tử", null, null),
            _ => (ReconcileStatus.Warning, "Hóa đơn trên sổ và hóa đơn điện tử", bookTotal, null),
        };
        sheet.Add(status, check, x.Key, null, left, right, x.Suggestion, target, difference: x.Type is TaxDiffType.AmountDifference ? x.Difference : null);
    }

    private async Task ProductionAsync(Scope s, Sheet sheet)
    {
        var objects = await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == s.Company).ToListAsync();
        if (objects.Count == 0) { sheet.Notes.Add("Công ty chưa khai đối tượng tính giá thành."); return; }
        var orders = await db.ProductionOrders.AsNoTracking().Where(o => o.CompanyId == s.Company && o.Status != ProductionOrderStatus.Draft && o.Status != ProductionOrderStatus.Cancelled).ToListAsync();
        // Giá trị thực của từng phiếu kho gắn lệnh: xuất là chi phí vào (dương), trả lại, phế liệu thu hồi và nhập thành phẩm là ra khỏi dở dang (âm).
        var moves = await (from pi in db.ProductionOrderIssues join d in db.StockDocuments on pi.StockDocumentId equals d.Id join m in db.StockMovements on d.Id equals m.DocumentId join v in db.StockValuations on m.Id equals v.MovementId
                           where pi.CompanyId == s.Company && d.Status == StockDocumentStatus.Posted && d.PostingDate <= s.To && v.VoidedAt == null
                           select new { pi.OrderId, pi.Kind, MovementId = m.Id, m.CounterAccountId, v.Value }).ToListAsync();
        // Chi phí ghi sau khi xuất (cước phân bổ, chênh giá hóa đơn) vào đúng dở dang của dòng xuất: thuộc chi phí vật tư của lệnh như thẻ giá thành (Đợt 1, PR 221).
        var later = await Production.ProductionOrderService.IssueAdjustmentsAsync(db,
            moves.Where(m => m.Kind == ProductionDocumentKind.MaterialIssue).Select(m => (Id: m.MovementId, m.CounterAccountId)).ToList(), s.To);
        // Chi phí vật tư chỉ gồm phiếu xuất, phiếu trả vật tư; phế liệu thu hồi tính riêng (Đợt 2), không trừ vào chi phí vật tư của lệnh.
        var materialKinds = new[] { ProductionDocumentKind.MaterialIssue, ProductionDocumentKind.MaterialReturn };
        decimal Cost(Guid order, bool materialOnly) => -moves.Where(m => m.OrderId == order && (!materialOnly || materialKinds.Contains(m.Kind))).Sum(m => m.Value)
                                                       + moves.Where(m => m.OrderId == order && m.Kind == ProductionDocumentKind.MaterialIssue).Sum(m => later.GetValueOrDefault(m.MovementId));
        var receiptIds = orders.Where(o => o.ReceiptDocumentId != null).Select(o => o.ReceiptDocumentId!.Value).ToList();
        var receipts = await db.StockDocuments.AsNoTracking().Where(d => receiptIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => new { d.Number, d.Status, d.PostingDate });
        var explained = objects.Select(o => o.WipAccountId).Distinct().ToDictionary(a => a, _ => 0m);
        foreach (var o in orders)
        {
            var wip = objects.FirstOrDefault(x => x.Id == o.CostObjectId)?.WipAccountId ?? Guid.Empty;
            var target = new ReconcileTarget("production", OpenType: "productionOrder", OpenId: o.Id);
            var done = o.CompletedDate is { } c && c <= s.To;
            if (!done)
            {
                var net = Cost(o.Id, false);
                if (net == 0) continue;
                explained[wip] = explained.GetValueOrDefault(wip) + net;
                sheet.Add(ReconcileStatus.CarryOver, "Vật tư của lệnh và giá thành", o.Number, o.PlannedStart, net, 0, "Vật tư đã xuất cho lệnh chưa hoàn thành, chưa tính giá thành: nằm ở chi phí dở dang.", target);
                continue;
            }
            if (Cost(o.Id, true) is var actual && actual != o.MaterialCost && o.CompletedDate >= s.From)
                sheet.Add(ReconcileStatus.Difference, "Phiếu kho và giá thành của lệnh", o.Number, o.CompletedDate, actual, o.MaterialCost, "Giá trị vật tư xuất trừ trả lại theo sổ kho khác chi phí vật tư đã tính vào giá thành của lệnh.", target);
            if (o.ReceiptDocumentId is { } rid && receipts.TryGetValue(rid, out var r) && !(r.Status == StockDocumentStatus.Posted && r.PostingDate <= s.To))
            {
                var left = o.TotalCost + moves.Where(m => m.OrderId == o.Id && m.Kind == ProductionDocumentKind.Output).Sum(m => -m.Value);
                explained[wip] = explained.GetValueOrDefault(wip) + left;
                if (r.Status != StockDocumentStatus.Cancelled)
                    sheet.Add(s.Overdue(o.CompletedDate!.Value) ? ReconcileStatus.Warning : ReconcileStatus.CarryOver, "Giá thành của lệnh và phiếu nhập thành phẩm", $"{o.Number}, {r.Number}", o.CompletedDate, left, 0, "Lệnh đã hoàn thành nhưng phiếu nhập thành phẩm chưa ghi sổ.", ReconcileTarget.Stock(rid));
            }
        }

        if (s.EndedPeriods.LastOrDefault() is not { } p) { sheet.Notes.Add("Khoảng ngày chưa hết kỳ kế toán nào nên chưa xét chuyển chi phí và tính giá thành của kỳ."); return; }
        var balances = await BalancesAsync(s.Company, explained.Keys, p.EndDate);
        var codes = await db.Accounts.AsNoTracking().Where(a => explained.Keys.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code);
        var runs = await db.ProductionCostRuns.AsNoTracking().Where(r => r.CompanyId == s.Company && r.Status == ProductionRunStatus.Active && r.PeriodId == p.Id).ToListAsync();
        var runVouchers = runs.Where(r => r.VoucherId != null).Select(r => r.VoucherId!.Value).ToList();
        var unposted = await db.Vouchers.AsNoTracking().Where(v => runVouchers.Contains(v.Id) && v.Status != VoucherStatus.Posted).ToDictionaryAsync(v => v.Id, v => v.Number);
        foreach (var (account, code) in codes.OrderBy(c => c.Value, StringComparer.Ordinal))
        {
            var (_, pending) = await ClosingService.ProductionSourcesAsync(db, s.Company, account, p);
            foreach (var (source, amount) in pending)
                sheet.Add(ReconcileStatus.Warning, "Chi phí sản xuất và tài khoản dở dang", $"TK {source} sang {code}", p.EndDate, amount, 0, $"Kỳ {p.PeriodNo} có chi phí ở TK {source} chưa chuyển sang TK {code}.", new("periods", PeriodId: p.Id));

            var mine = objects.Where(o => o.WipAccountId == account).ToList();
            var own = runs.Where(r => mine.Any(o => o.Id == r.CostObjectId)).ToList();
            var balance = balances.GetValueOrDefault(account);
            foreach (var r in own.Where(r => r.VoucherId is { } v && unposted.ContainsKey(v)))
                sheet.Add(ReconcileStatus.CarryOver, "Kỳ tính giá thành và sổ cái", $"{mine.First(o => o.Id == r.CostObjectId).Code}, {unposted[r.VoucherId!.Value]}", p.EndDate, r.Difference, 0, "Đã tính giá thành nhưng chứng từ giá thành chưa ghi sổ.", ReconcileTarget.Voucher(r.VoucherId!.Value));
            if (own.Count == mine.Count && own.All(r => r.VoucherId is not { } v || !unposted.ContainsKey(v)))
            {
                if (own.Sum(r => r.ClosingWip) is var closing && closing != balance)
                    sheet.Add(ReconcileStatus.Difference, "Dở dang cuối kỳ của giá thành và sổ cái", $"TK {code}", p.EndDate, closing, balance, $"Giá thành kỳ {p.PeriodNo} chốt dở dang khác số dư tài khoản: có bút toán ghi vào TK {code} sau khi tính giá thành.", ReconcileTarget.Ledger(account));
            }
            else if (own.Count < mine.Count && p.EndDate == s.To && explained[account] is var known && balance != known)
                sheet.Add(ReconcileStatus.Warning, "Tài khoản dở dang và lệnh sản xuất", $"TK {code}", p.EndDate, balance, known, $"Kỳ {p.PeriodNo} chưa chạy tính giá thành cho {string.Join(", ", mine.Where(o => own.All(r => r.CostObjectId != o.Id)).Select(o => o.Code))} và số dư TK {code} không giải thích hết bằng các lệnh đang làm.", new("production", PeriodId: p.Id));
        }
        sheet.Notes.Add($"Dở dang đến {p.EndDate.Vn()}: {balances.Values.Sum().Vn()}.");
    }
}
