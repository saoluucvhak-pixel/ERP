using Hak.Application.Accounting;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Production;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Production;

/// <summary>
/// Thẻ tính giá thành sản phẩm, dịch vụ (S37) của một đối tượng tính giá thành. Mọi số lấy từ dòng sổ cái của tài khoản dở dang: Cost = Opening + Incurred − Closing.
/// IncurredParts chia theo tài khoản đối ứng. Sổ không theo dõi dở dang và giá thành theo từng khoản mục nên ba dòng còn lại chỉ có tổng số.
/// </summary>
public sealed record CostCard(string Code, string Name, string ItemCode, string ItemName, string Unit, string AccountCode, DateOnly From, DateOnly To, IReadOnlyList<BookColumn> Columns,
    decimal Opening, decimal Incurred, IReadOnlyList<decimal> IncurredParts, decimal Cost, decimal Closing, decimal IdleOverhead, decimal? OutputQuantity, bool Costed);

public sealed partial class ProductionCostService
{
    public async Task<CostCard> CostCardAsync(SessionContext ctx, Guid costObjectId, DateOnly from, DateOnly to)
    {
        ctx.Require(Hak.Domain.Security.Permissions.ReportView);
        var obj = await db.CostObjects.AsNoTracking().FirstOrDefaultAsync(o => o.Id == costObjectId && o.CompanyId == ctx.CompanyId)
                  ?? throw new DomainException(ErrorCodes.NotFound, "Đối tượng tính giá thành không tồn tại.");
        var item = await db.Items.AsNoTracking().FirstAsync(i => i.Id == obj.ItemId);
        var f = await new LedgerQueryService(db).FamilyAsync(ctx, labels => LedgerQueryService.Under(labels, obj.WipAccountId), from, to);

        // Chứng từ ghi giá thành: phiếu nhập thành phẩm và chứng từ điều chỉnh về giá thành thực tế, kể cả bút toán đảo của chúng (xét theo chứng từ gốc).
        var ids = f.Lines.Select(l => l.VoucherId).Distinct().ToList();
        var origins = await (from v in db.Vouchers.AsNoTracking() join o in db.Vouchers.AsNoTracking() on v.ReversesVoucherId ?? v.Id equals o.Id
                             where v.CompanyId == ctx.CompanyId && ids.Contains(v.Id) select new { v.Id, Origin = o.Id, o.SourceSystem, o.SourceId, o.VoucherType }).ToListAsync();
        var originIds = origins.Where(o => o.VoucherType == VoucherTypes.InventoryReceipt && o.SourceSystem == StockService.StockSource).Select(o => o.Origin).Distinct().ToList();
        var outputs = (await (from d in db.StockDocuments join m in db.StockMovements on d.Id equals m.DocumentId
                              where d.CompanyId == ctx.CompanyId && d.VoucherId != null && originIds.Contains(d.VoucherId.Value) && m.ItemId == obj.ItemId && m.CounterAccountId == obj.WipAccountId
                              select d.VoucherId!.Value).Distinct().ToListAsync()).ToHashSet();
        var product = origins.Where(o => outputs.Contains(o.Origin) || o.SourceSystem == ProductionSource || (o.SourceSystem == ProductionOrderService.AllocationSource && o.SourceId!.EndsWith(":outputs", StringComparison.Ordinal)))
            .Select(o => o.Id).ToHashSet();

        // Chi phí chung cố định không phân bổ nằm trong chứng từ giá thành nhưng vào thẳng giá vốn: giảm chi phí phát sinh, không phải giá thành sản phẩm.
        var runs = await db.ProductionCostRuns.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && r.CostObjectId == obj.Id && r.Status == ProductionRunStatus.Active && r.PeriodEnd >= from && r.PeriodEnd <= to).ToListAsync();
        var idle = runs.Sum(r => r.UnabsorbedOverhead);
        var costs = f.Lines.Where(l => !product.Contains(l.VoucherId)).ToList();
        var columns = LedgerQueryService.ColumnsOf(costs.Select(l => (l.CounterId, l.Amount)), f.Labels, idle == 0 ? 8 : 7);
        var parts = new decimal[columns.Count + (idle == 0 ? 0 : 1)];
        foreach (var l in costs) parts[LedgerQueryService.ColumnOf(columns, l.CounterId)] += (int)l.Side * l.Amount;
        if (idle != 0) { columns.Add(new BookColumn(null, "", "Chi phí chung cố định không phân bổ")); parts[^1] = -idle; }

        var opening = f.Balances.Sum(b => b.OpeningDebit - b.OpeningCredit);
        var closing = f.Balances.Sum(b => b.ClosingDebit - b.ClosingCredit);
        var periods = await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.EndDate >= from && p.StartDate <= to).Select(p => new { p.StartDate, p.EndDate }).ToListAsync();
        var costed = periods.All(p => p.EndDate <= to && runs.Any(r => r.PeriodEnd == p.EndDate));
        var receipts = await ReceiptsAsync(db, ctx.CompanyId, obj, from, to);
        return new CostCard(obj.Code, obj.Name, item.Code, item.Name, item.Unit, f.Labels[obj.WipAccountId].Code, from, to, columns, opening, parts.Sum(), parts,
            -f.Lines.Where(l => product.Contains(l.VoucherId)).Sum(l => (int)l.Side * l.Amount) - idle, closing, idle, receipts.Sum(r => r.Quantity), costed);
    }
}
