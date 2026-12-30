using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Hak.Application.Accounting;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Inventory;

/// <summary>
/// Bộ phận của giá vốn hàng bán (anh duyệt 30/12/2026): theo bộ phận của dòng hóa đơn bán. Phiếu xuất ghi sổ trước hóa đơn thì giá vốn ghi theo bộ phận của dòng xuất (hoặc kho),
/// đến khi ghi sổ hóa đơn thì chuyển phần giá vốn đó sang bộ phận của dòng hóa đơn; kho bình quân cuối tháng chưa có giá thì lúc tính giá ghi thẳng theo bộ phận của hóa đơn.
/// </summary>
public sealed partial class StockService
{
    /// <summary>Dòng xuất đã có hóa đơn bán ghi sổ gắn bộ phận: bộ phận đó, khi các dòng hóa đơn của dòng xuất cùng một bộ phận.</summary>
    internal async Task<Dictionary<Guid, Guid?>> SalesInvoiceCentersAsync(Guid companyId, IReadOnlyList<StockMovement> issues)
    {
        if (issues.Count == 0) return [];
        var docs = issues.Select(m => m.DocumentId).Distinct().ToList();
        var rows = new List<(Guid Doc, int Line, Guid? Center)>();
        foreach (var chunk in docs.Chunk(500))
            rows.AddRange((await (from l in db.CommercialInvoiceLines.AsNoTracking() join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                                  where i.CompanyId == companyId && i.Kind == InvoiceKind.Sales && i.Status == InvoiceStatus.Posted && l.StockDocumentId != null && chunk.Contains(l.StockDocumentId.Value)
                                  select new { Doc = l.StockDocumentId!.Value, Line = l.StockLineNo!.Value, l.CostCenterId }).ToListAsync()).Select(x => (x.Doc, x.Line, x.CostCenterId)));
        var byLine = rows.GroupBy(r => (r.Doc, r.Line)).Where(g => g.Select(r => r.Center).Distinct().Count() == 1 && g.First().Center is not null).ToDictionary(g => g.Key, g => g.First().Center);
        return issues.Where(m => byLine.ContainsKey((m.DocumentId, m.LineNo))).ToDictionary(m => m.Id, m => byLine[(m.DocumentId, m.LineNo)]);
    }

    /// <summary>
    /// Dòng bút toán chuyển giá vốn đã ghi của một dòng xuất sang bộ phận của dòng hóa đơn bán: Nợ, Có cùng tài khoản đối ứng của dòng xuất, khác bộ phận.
    /// Dòng xuất chưa có giá (kho bình quân cuối tháng) thì không có gì để chuyển: lúc tính giá sẽ ghi thẳng theo bộ phận của hóa đơn.
    /// </summary>
    internal async Task<IReadOnlyList<VoucherLineInput>> CogsCenterShiftAsync(Guid companyId, Guid issueDocumentId, int lineNo, decimal invoicedQuantity, Guid? invoiceCenter, string description)
    {
        if (invoiceCenter is null) return [];
        var mv = await db.StockMovements.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == companyId && m.DocumentId == issueDocumentId && m.LineNo == lineNo && m.Quantity < 0 && m.ReversesMovementId == null);
        if (mv is null || mv.CounterAccountId is not { } counter || mv.CostCenterId == invoiceCenter) return [];
        var value = await db.StockValuations.AsNoTracking().Where(v => v.MovementId == mv.Id && v.VoidedAt == null).Select(v => (decimal?)v.Value).FirstOrDefaultAsync();
        if (value is not { } v || v == 0) return [];
        var dp = await DecimalsAsync(await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId));
        var amount = invoicedQuantity >= -mv.Quantity ? -v : MoneyMath.Round(-v * invoicedQuantity / -mv.Quantity, dp);
        if (amount == 0) return [];
        var side = amount > 0;
        return
        [
            new VoucherLineInput(counter, side ? Side.Debit : Side.Credit, Math.Abs(amount), mv.PartnerId, Description: description, CostCenterId: invoiceCenter),
            new VoucherLineInput(counter, side ? Side.Credit : Side.Debit, Math.Abs(amount), mv.PartnerId, Description: description, CostCenterId: mv.CostCenterId),
        ];
    }
}
