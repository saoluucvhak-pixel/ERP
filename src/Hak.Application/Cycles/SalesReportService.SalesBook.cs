using Hak.Application.Accounting;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

/// <summary>Một dòng Sổ chi tiết bán hàng. Dòng doanh thu có số lượng, đơn giá, thành tiền; dòng giảm trừ chỉ có Deduction. Dòng của hóa đơn đã đảo mang số âm ở ngày đảo.</summary>
public sealed record SalesBookRow(DateOnly PostingDate, DateOnly DocumentDate, string VoucherNumber, Guid VoucherId, string Description, string CounterAccounts, decimal? Quantity, string? Unit, decimal? UnitPrice, decimal? Revenue, decimal? Deduction);
public sealed record SalesBookItem(Guid ItemId, string Code, string Name);

/// <summary>
/// Sổ chi tiết bán hàng (S35). Doanh thu và khoản trừ là số đã ghi sổ của các hóa đơn; OutsideRevenue, OutsideDeduction là số trên cùng các tài khoản đó do chứng từ khác ghi, không gắn được với mặt hàng. Unmatched: hóa đơn ghi vào tài khoản khác với vai trò hiện nay, số của chúng nằm ở phần ngoài hóa đơn.
/// Doanh thu, khoản trừ của cả sổ cộng hai số ngoài hóa đơn bằng phát sinh thuần của tài khoản doanh thu và giảm trừ trên bảng cân đối (trước kết chuyển).
/// </summary>
public sealed record SalesBook(Guid? ItemId, DateOnly From, DateOnly To, IReadOnlyList<SalesBookItem> Items, IReadOnlyList<SalesBookRow> Rows, decimal Revenue, decimal Deduction, decimal NetRevenue, decimal Cost, decimal GrossProfit,
    int UncostedLines, decimal OutsideRevenue, decimal OutsideDeduction, IReadOnlyList<string> RevenueAccounts, IReadOnlyList<string> DeductionAccounts, IReadOnlyList<string> Unmatched);

public sealed partial class SalesReportService
{
    /// <summary>Giá vốn của một dòng hóa đơn bán: giá trị đã tính của dòng phiếu kho liên kết nhân phần số lượng hóa đơn đó bao phủ; hàng trả lại là số âm. Uncosted: phiếu chưa tính giá xuất.</summary>
    private sealed class LineCosts(IReadOnlyDictionary<(Guid, int), List<Domain.Inventory.StockMovement>> moves, IReadOnlyDictionary<Guid, decimal> values)
    {
        public (decimal Cost, bool Uncosted) Of(Guid? doc, int? lineNo, decimal? qty, InvoicePurpose p)
        {
            if (p is not (InvoicePurpose.Normal or InvoicePurpose.Return) || doc is null || lineNo is null || qty is null or 0) return (0, false);
            if (!moves.TryGetValue((doc.Value, lineNo.Value), out var ms)) return (0, true);
            var total = ms.Sum(m => Math.Abs(m.Quantity));
            if (total == 0 || ms.Any(m => !values.ContainsKey(m.Id))) return (0, true);
            return (Sign(p) * Math.Round(ms.Sum(m => Math.Abs(values[m.Id])) * qty.Value / total, 0, MidpointRounding.AwayFromZero), false);
        }
    }

    // Returns and discounts reduce revenue; increases add to it.
    private static int Sign(InvoicePurpose p) => p is InvoicePurpose.Return or InvoicePurpose.Discount ? -1 : 1;

    private async Task<LineCosts> LineCostsAsync(Guid companyId, IEnumerable<Guid?> documents)
    {
        var docIds = documents.Where(d => d != null).Select(d => d!.Value).Distinct().ToList();
        var movs = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && docIds.Contains(m.DocumentId)).ToListAsync();
        var movIds = movs.Select(m => m.Id).ToList();
        var values = (await db.StockValuations.AsNoTracking().Where(v => v.CompanyId == companyId && v.VoidedAt == null && movIds.Contains(v.MovementId)).ToListAsync()).GroupBy(v => v.MovementId).ToDictionary(g => g.Key, g => g.Sum(v => v.Value));
        return new LineCosts(movs.GroupBy(m => (m.DocumentId, m.LineNo)).ToDictionary(g => g.Key, g => g.ToList()), values);
    }

    public async Task<SalesBook> SalesBookAsync(SessionContext ctx, Guid? itemId, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).ToDictionaryAsync(i => i.Id);
        if (itemId is { } wanted && !items.ContainsKey(wanted)) throw new DomainException(ErrorCodes.NotFound, "Vật tư, hàng hóa không tồn tại.");
        var roles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId).ToDictionaryAsync(m => m.RoleCode, m => m.AccountId);
        HashSet<Guid> Mapped(params string[] codes) => codes.Where(roles.ContainsKey).Select(c => roles[c]).ToHashSet();

        // Hóa đơn bán đã ghi sổ, gồm cả hóa đơn đã đảo: sổ cái vẫn giữ cả bút toán gốc lẫn bút toán đảo, mỗi bút toán ở ngày của nó.
        var invoices = await db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).Where(i => i.CompanyId == ctx.CompanyId && i.Kind == InvoiceKind.Sales && i.VoucherId != null
            && (i.Status == InvoiceStatus.Posted || i.Status == InvoiceStatus.Reversed) && i.PostingDate <= to).ToListAsync();
        var byVoucher = invoices.ToDictionary(i => i.VoucherId!.Value);
        var revenueAccounts = Mapped("SALES_REVENUE");
        foreach (var i in invoices.Where(i => Sign(i.Purpose) > 0 && i.AdjustmentReason != InvoiceAdjustmentReason.CommercialRebate)) revenueAccounts.UnionWith(i.Lines.Where(l => l.AccountId != null).Select(l => l.AccountId!.Value));
        var deductionAccounts = Mapped("SALES_RETURNS", "SALES_DISCOUNT", "SALES_TRADE_DISCOUNT").Except(revenueAccounts).ToHashSet();
        var f = await new LedgerQueryService(db).FamilyAsync(ctx, _ => revenueAccounts.Concat(deductionAccounts).ToHashSet(), from, to);

        var touched = f.Lines.Select(l => l.VoucherId).Distinct().ToList();
        var origins = await (from v in db.Vouchers.AsNoTracking() join o in db.Vouchers.AsNoTracking() on v.ReversesVoucherId ?? v.Id equals o.Id
                             where v.CompanyId == ctx.CompanyId && touched.Contains(v.Id) select new { v.Id, Origin = o.Id, o.VoucherType }).ToDictionaryAsync(v => v.Id);
        var used = origins.Values.Where(o => byVoucher.ContainsKey(o.Origin)).Select(o => byVoucher[o.Origin]).DistinctBy(i => i.Id).ToList();
        var costs = await LineCostsAsync(ctx.CompanyId, used.SelectMany(i => i.Lines).Select(l => l.StockDocumentId));

        var rows = new List<SalesBookRow>();
        var sold = new HashSet<Guid>();
        var unmatched = new List<string>();
        decimal cost = 0, outsideRevenue = 0, outsideDeduction = 0; var uncosted = 0;
        foreach (var g in f.Lines.GroupBy(l => l.VoucherId).OrderBy(g => g.First().PostingDate).ThenBy(g => g.First().VoucherNumber, StringComparer.Ordinal))
        {
            var (first, origin) = (g.First(), origins[g.Key]);
            if (origin.VoucherType == VoucherTypes.Closing) continue;   // kết chuyển cuối kỳ không phải bán hàng hay giảm trừ
            var booked = -g.Sum(l => (int)l.Side * l.Amount);
            var turn = g.Key == origin.Origin ? 1 : -1;
            var inv = byVoucher.GetValueOrDefault(origin.Origin);
            var sign = inv is null ? 0 : Sign(inv.Purpose) * turn;
            // Vai trò tài khoản đổi sau khi ghi sổ thì hóa đơn cũ có thể nằm ngoài các tài khoản đang xét: nêu tên, không đoán.
            var matches = inv is not null && booked == sign * inv.Lines.Sum(l => l.FunctionalAmount);
            if (inv is not null && !matches) unmatched.Add(inv.Number);
            if (inv is null || !matches)
            {
                outsideRevenue -= g.Where(l => revenueAccounts.Contains(l.AccountId)).Sum(l => (int)l.Side * l.Amount);
                outsideDeduction += g.Where(l => deductionAccounts.Contains(l.AccountId)).Sum(l => (int)l.Side * l.Amount);
                continue;
            }
            // Thu hồi chiết khấu đã ghi giảm trước đó: giảm khoản trừ, không phải doanh thu mới.
            var recovered = inv.Purpose == InvoicePurpose.Increase && inv.AdjustmentReason == InvoiceAdjustmentReason.CommercialRebate;
            var isRevenue = Sign(inv.Purpose) > 0 && !recovered;
            foreach (var l in inv.Lines.OrderBy(l => l.LineNo))
            {
                if (l.ItemId is { } any) sold.Add(any);
                if (itemId is { } only && l.ItemId != only) continue;
                var item = l.ItemId is { } id ? items.GetValueOrDefault(id) : null;
                var goods = inv.Purpose == InvoicePurpose.Normal;
                var plain = inv.Currency is null && l.DiscountAmount == 0;
                rows.Add(new SalesBookRow(first.PostingDate, first.DocumentDate, first.VoucherNumber, first.VoucherId,
                    $"{(turn < 0 ? "Đảo: " : "")}{(string.IsNullOrWhiteSpace(l.Description) ? item?.Name ?? inv.Description : l.Description)} (HĐ {inv.InvoiceSeries}/{inv.InvoiceNo})", first.Counters,
                    goods ? turn * l.BasisQuantity : null, goods ? l.Basis == PricingBasis.Bdmt ? "BDMT" : item?.Unit : null,
                    goods && l.BasisQuantity != 0 ? plain ? l.UnitPrice : Math.Round(l.FunctionalAmount / l.BasisQuantity, 4, MidpointRounding.AwayFromZero) : null,
                    isRevenue ? turn * l.FunctionalAmount : null, isRevenue ? null : -sign * l.FunctionalAmount));
                var (value, waiting) = costs.Of(l.StockDocumentId, l.StockLineNo, l.StockQuantity, inv.Purpose);
                cost += turn * value;
                if (waiting) uncosted++;
            }
        }
        decimal revenue = rows.Sum(r => r.Revenue ?? 0), deduction = rows.Sum(r => r.Deduction ?? 0);
        string[] Codes(HashSet<Guid> ids) => ids.Select(i => f.Labels[i].Code).Order(StringComparer.Ordinal).ToArray();
        return new SalesBook(itemId, from, to, sold.Select(i => new SalesBookItem(i, items[i].Code, items[i].Name)).OrderBy(i => i.Code, StringComparer.Ordinal).ToList(),
            rows, revenue, deduction, revenue - deduction, cost, revenue - deduction - cost, uncosted, outsideRevenue, outsideDeduction, Codes(revenueAccounts), Codes(deductionAccounts), unmatched);
    }
}
