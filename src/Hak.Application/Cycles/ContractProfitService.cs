using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

/// <summary>Tiêu thức chia chi phí chung cho hợp đồng. Manual: người dùng nhập trọng số từng hợp đồng (ví dụ giờ công).</summary>
public enum OverheadBasis { NetRevenue = 0, Quantity = 1, Cost = 2, Manual = 3 }

/// <param name="OverheadAccounts">Mã tài khoản chi phí chung cần chia (gồm cả tài khoản con); trống là không chia.</param>
/// <param name="ManualWeights">Trọng số theo hợp đồng khi tiêu thức là Manual.</param>
public sealed record ContractProfitInput(DateOnly From, DateOnly To, IReadOnlyList<string>? OverheadAccounts = null, OverheadBasis Basis = OverheadBasis.NetRevenue,
    IReadOnlyDictionary<Guid, decimal>? ManualWeights = null);

/// <param name="UncostedLines">Dòng hàng qua kho chưa có giá vốn (chờ tính giá).</param>
/// <param name="NoStockLines">Dòng không gắn phiếu kho (dịch vụ, khác): giá vốn 0, cần xem chi phí trực tiếp có nằm ở chi phí chung không.</param>
/// <param name="DirectCost">Chi phí trực tiếp: Nợ − Có của các dòng sổ cái gắn hợp đồng bán này (vận chuyển, thuê ngoài, hoa hồng…), không gồm kết chuyển cuối kỳ.
/// <paramref name="Net"/> = doanh thu − giá vốn − chi phí trực tiếp − chi phí chung.</param>
public sealed record ContractProfitRow(Guid? ContractId, string Code, string Name, string PartnerCode, decimal Revenue, decimal Cost, decimal Gross, decimal Overhead, decimal Net,
    decimal? MarginPercent, decimal Quantity, string? Unit, int UncostedLines, int NoStockLines, decimal DirectCost = 0);

/// <summary>Đơn chỉ có số hợp đồng gõ tay, chưa gắn hợp đồng trong phần mềm: chờ gán tay, không tự gán theo đối tác (quyết định 26).</summary>
public sealed record TypedContractOrder(Guid OrderId, string Number, DateOnly OrderDate, string PartnerCode, string ContractNo);

/// <param name="OverheadPending">Phần chi phí chung chưa chia được (mẫu số bằng 0, khác đơn vị tính…), lý do ở <see cref="PendingReason"/>.</param>
public sealed record ContractProfitReport(DateOnly From, DateOnly To, OverheadBasis Basis, decimal OverheadTotal, decimal OverheadAllocated, decimal OverheadPending, string? PendingReason,
    IReadOnlyList<ContractProfitRow> Rows, ContractProfitRow Unlinked, IReadOnlyList<TypedContractOrder> TypedOnly);

/// <summary>
/// Lãi lỗ theo hợp đồng bán: báo cáo quản trị, không sinh bút toán (quyết định 25). Doanh thu và giá vốn lấy từ dòng hóa đơn bán đã ghi sổ có mã đơn thuộc hợp đồng
/// (cùng cách tính với phân tích tiêu thụ, gồm điều chỉnh giá vốn sau bán), không gán theo tên đối tác. Dòng không có đơn gắn hợp đồng cộng vào dòng "Chưa gắn hợp đồng".
/// Chi phí chung chia theo tiêu thức người dùng chọn; mẫu số bằng 0 thì để chờ.
/// </summary>
public sealed class ContractProfitService(HakDbContext db)
{
    public async Task<ContractProfitReport> RunAsync(SessionContext ctx, ContractProfitInput input)
    {
        ctx.Require(Permissions.ReportView);
        if (input.From > input.To) throw new DomainException(ErrorCodes.ValidationFailed, "Từ ngày phải trước hoặc bằng đến ngày.");
        var functional = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.FunctionalCurrency).FirstAsync();
        var dp = await db.Currencies.AsNoTracking().Where(c => c.Code == functional).Select(c => c.DecimalPlaces).FirstAsync();

        var raw = await (from l in db.CommercialInvoiceLines.AsNoTracking() join i in db.CommercialInvoices.AsNoTracking() on l.InvoiceId equals i.Id
                         where i.CompanyId == ctx.CompanyId && i.Kind == InvoiceKind.Sales && i.Status == InvoiceStatus.Posted && i.PostingDate >= input.From && i.PostingDate <= input.To && !l.IsPassThroughFee
                         select new { InvoiceId = i.Id, LineId = l.Id, i.Purpose, l.ItemId, l.OrderId, l.StockQuantity, l.FunctionalAmount, l.AdvanceDifference, l.StockDocumentId, l.StockLineNo }).ToListAsync();
        var costOf = await SalesReportService.CostLookupAsync(db, ctx.CompanyId, raw.Where(r => r.StockDocumentId != null).Select(r => r.StockDocumentId!.Value).Distinct().ToList());
        var orderIds = raw.Where(r => r.OrderId != null).Select(r => r.OrderId!.Value).Distinct().ToList();
        var orderContract = await db.TradeOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id) && o.ContractId != null).ToDictionaryAsync(o => o.Id, o => o.ContractId!.Value);
        // Chỉ vật tư có trên dòng hóa đơn của kỳ (trước: cả danh mục của công ty); Row chỉ đọc đơn vị tính của các vật tư này.
        var itemIds = raw.Where(r => r.ItemId != null).Select(r => r.ItemId!.Value).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && itemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        Guid? ContractOf(Guid? order) => order is { } o && orderContract.TryGetValue(o, out var c) ? c : null;

        var lines = raw.Select(r =>
        {
            var (cost, uncosted) = costOf(r.LineId, r.StockDocumentId, r.StockLineNo, r.StockQuantity, r.Purpose);
            var sign = SalesReportService.Sign(r.Purpose);
            var qty = r.Purpose is InvoicePurpose.Normal or InvoicePurpose.Return ? sign * (r.StockQuantity ?? 0) : 0;
            return (Contract: ContractOf(r.OrderId), r.InvoiceId, r.ItemId, Rev: sign * (r.FunctionalAmount + (r.AdvanceDifference ?? 0)), Cost: cost, Qty: qty, Uncosted: uncosted, NoStock: r.StockDocumentId is null);
        }).ToList();
        // Điều chỉnh giá vốn sau bán: theo hóa đơn và vật tư của hàng đã bán, gắn vào hợp đồng của dòng hóa đơn đó.
        var byInvoiceItem = lines.GroupBy(l => (l.InvoiceId, l.ItemId)).ToDictionary(g => g.Key, g => g.Select(x => x.Contract).FirstOrDefault(x => x != null));
        foreach (var a in await SalesReportService.CostAdjustmentsAsync(db, ctx.CompanyId, input.From, input.To))
            lines.Add((byInvoiceItem.GetValueOrDefault((a.InvoiceId, (Guid?)a.ItemId)), a.InvoiceId, a.ItemId, 0m, a.Amount, 0m, false, false));

        // Chi phí trực tiếp gắn hợp đồng bán trên dòng chứng từ, hóa đơn mua dịch vụ (quyết định của anh 30/12/2026). Không gồm kết chuyển cuối kỳ và đảo của kết chuyển,
        // như chi phí chung bên dưới, để tháng đã kết chuyển không ra số khác.
        var direct = (await (from l in db.JournalLines
                             join e in db.JournalEntries on l.JournalEntryId equals e.Id
                             join v in db.Vouchers on e.VoucherId equals v.Id
                             join o in db.Vouchers on v.ReversesVoucherId equals (Guid?)o.Id into os
                             from o in os.DefaultIfEmpty()
                             where l.CompanyId == ctx.CompanyId && l.SalesContractId != null && l.PostingDate >= input.From && l.PostingDate <= input.To
                                   && e.VoucherType != VoucherTypes.Closing && (o == null || o.VoucherType != VoucherTypes.Closing)
                             select new { Contract = l.SalesContractId!.Value, l.Side, l.Amount }).AsNoTracking().ToListAsync())
            .GroupBy(x => x.Contract).ToDictionary(g => g.Key, g => g.Sum(x => x.Side == Side.Debit ? x.Amount : -x.Amount));
        var contractIds = lines.Where(l => l.Contract != null).Select(l => l.Contract!.Value).Concat(direct.Keys).Distinct().ToList();
        var contracts = await db.Contracts.AsNoTracking().Where(c => contractIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
        var partnerIds = contracts.Values.Select(c => c.PartnerId).Distinct().ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code);
        ContractProfitRow Row(Guid? id, IEnumerable<(Guid? Contract, Guid InvoiceId, Guid? ItemId, decimal Rev, decimal Cost, decimal Qty, bool Uncosted, bool NoStock)> g, decimal overhead)
        {
            var list = g.ToList();
            var units = list.Where(x => x.Qty != 0 && x.ItemId is { } it && items.ContainsKey(it)).Select(x => items[x.ItemId!.Value].Unit).Distinct().ToList();
            var (rev, cost) = (list.Sum(x => x.Rev), list.Sum(x => x.Cost));
            var dc = id is { } did ? direct.GetValueOrDefault(did) : 0;
            var net = rev - cost - dc - overhead;
            var c = id is { } cid ? contracts[cid] : null;
            return new ContractProfitRow(id, c?.Code ?? "", c?.Name ?? "Chưa gắn hợp đồng", c is null ? "" : partners.GetValueOrDefault(c.PartnerId, ""), rev, cost, rev - cost, overhead, net,
                rev == 0 ? null : MoneyMath.Round(net / rev * 100, 2), units.Count == 1 ? list.Sum(x => x.Qty) : 0, units.Count == 1 ? units[0] : null, list.Count(x => x.Uncosted), list.Count(x => x.NoStock && x.Rev != 0), dc);
        }
        // Hợp đồng chỉ có chi phí trực tiếp trong kỳ (chưa có doanh thu) vẫn có dòng, để lãi lỗ thấy được chi phí đã bỏ ra.
        var empty = new List<(Guid? Contract, Guid InvoiceId, Guid? ItemId, decimal Rev, decimal Cost, decimal Qty, bool Uncosted, bool NoStock)>();
        var withSales = lines.Where(l => l.Contract != null).Select(l => l.Contract!.Value).ToHashSet();
        var groups = lines.Where(l => l.Contract != null).GroupBy(l => l.Contract!.Value).Select(g => (g.Key, Items: g.ToList()))
            .Concat(direct.Keys.Where(k => !withSales.Contains(k)).Select(k => (Key: k, Items: empty)))
            .OrderBy(g => contracts[g.Key].Code, StringComparer.Ordinal).ToList();
        var bare = groups.Select(g => Row(g.Key, g.Items, 0)).ToList();

        // Chi phí chung của kỳ: tổng Nợ − Có trên các tài khoản đã chọn và tài khoản con.
        decimal overheadTotal = 0;
        if (input.OverheadAccounts is { Count: > 0 } codes)
        {
            var all = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).Select(a => new { a.Id, a.Code, a.ParentId }).ToListAsync();
            var picked = all.Where(a => codes.Contains(a.Code, StringComparer.OrdinalIgnoreCase)).Select(a => a.Id).ToHashSet();
            var missing = codes.Where(c => all.All(a => !string.Equals(a.Code, c, StringComparison.OrdinalIgnoreCase))).ToList();
            if (missing.Count > 0) throw new DomainException(ErrorCodes.AccountNotFound, $"Không có tài khoản {string.Join(", ", missing)}.");
            var parentOf = all.ToDictionary(a => a.Id, a => a.ParentId);
            bool Under(Guid? parent) { while (parent is { } p) { if (picked.Contains(p)) return true; parent = parentOf.GetValueOrDefault(p); } return false; }
            var ids = all.Where(a => picked.Contains(a.Id) || Under(a.ParentId)).Select(a => a.Id).ToList();
            // Không gồm kết chuyển cuối kỳ (627 sang 154, 641/642 sang 911) và đảo của kết chuyển, như TaxAppendixBuilder.NetDebitAsync:
            // nếu không, tháng đã kết chuyển có chi phí chung bằng 0 và cùng một tháng ra hai số trước, sau kết chuyển.
            var overheadLines = await (from l in db.JournalLines
                              join e in db.JournalEntries on l.JournalEntryId equals e.Id
                              join v in db.Vouchers on e.VoucherId equals v.Id
                              join o in db.Vouchers on v.ReversesVoucherId equals (Guid?)o.Id into os
                              from o in os.DefaultIfEmpty()
                              where l.CompanyId == ctx.CompanyId && ids.Contains(l.AccountId) && l.PostingDate >= input.From && l.PostingDate <= input.To && l.SalesContractId == null
                                    && e.VoucherType != VoucherTypes.Closing && (o == null || o.VoucherType != VoucherTypes.Closing)
                              select new { l.Side, l.Amount }).AsNoTracking().ToListAsync();
            overheadTotal = overheadLines.Sum(r => r.Side == Side.Debit ? r.Amount : -r.Amount);
        }

        // Trọng số theo tiêu thức; mẫu số bằng 0 hoặc không cùng đơn vị tính thì để chờ, không chia đại.
        string? pending = null;
        decimal[] weights = input.Basis switch
        {
            OverheadBasis.NetRevenue => bare.Select(r => Math.Max(r.Revenue, 0)).ToArray(),
            OverheadBasis.Cost => bare.Select(r => Math.Max(r.Cost, 0)).ToArray(),
            OverheadBasis.Quantity => bare.Select(r => r.Unit is null ? 0 : Math.Max(r.Quantity, 0)).ToArray(),
            _ => bare.Select(r => Math.Max(input.ManualWeights?.GetValueOrDefault(r.ContractId!.Value) ?? 0, 0)).ToArray(),
        };
        if (input.Basis == OverheadBasis.Quantity && bare.Select(r => r.Unit).Where(u => u != null).Distinct().Count() > 1) { pending = "Các hợp đồng khác đơn vị tính, không chia theo sản lượng được."; weights = new decimal[bare.Count]; }
        if (input.Basis == OverheadBasis.Quantity && bare.Any(r => r.Unit is null && r.Revenue != 0)) pending ??= "Có hợp đồng bán nhiều đơn vị tính hoặc không qua kho, không chia theo sản lượng được.";
        decimal[] shares = new decimal[bare.Count];
        if (overheadTotal != 0 && pending is null)
        {
            if (weights.Sum() <= 0) pending = "Mẫu số của tiêu thức bằng 0: để chờ, chưa chia.";
            else shares = Hak.Application.Production.ProductionCostService.Spread(MoneyMath.Round(overheadTotal, dp), weights, dp);
        }
        if (pending is not null) shares = new decimal[bare.Count];
        var rows = groups.Select((g, i) => Row(g.Key, g.Items, shares[i])).ToList();
        var unlinked = Row(null, lines.Where(l => l.Contract == null), 0);

        var typed = await (from o in db.TradeOrders.AsNoTracking() join p in db.BusinessPartners.AsNoTracking() on o.PartnerId equals p.Id
                           where o.CompanyId == ctx.CompanyId && o.Kind == InvoiceKind.Sales && o.ContractId == null && o.ContractNo != null && o.ContractNo != ""
                           orderby o.OrderDate, o.Number select new TypedContractOrder(o.Id, o.Number, o.OrderDate, p.Code, o.ContractNo!)).ToListAsync();
        var allocated = shares.Sum();
        return new ContractProfitReport(input.From, input.To, input.Basis, overheadTotal, allocated, overheadTotal - allocated, overheadTotal == 0 ? null : pending, rows, unlinked, typed);
    }
}
