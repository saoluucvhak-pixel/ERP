using Hak.Application.Accounting;
using Hak.Application.Cycles;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

/// <summary>Góc nhìn của màn Tổng quan: từ đầu năm dương lịch, hoặc từ ngày bắt đầu thật của niên độ kế toán chứa ngày xem.</summary>
public enum OverviewBasis { Calendar, Fiscal }

/// <summary>Tình trạng số kết quả kinh doanh của một tháng. Tháng thiếu mẫu hoặc thiếu chỉ tiêu vẫn nằm trong danh sách, không bị bỏ qua.</summary>
public enum IncomeMonthState { Complete, Incomplete, NoTemplate }

/// <summary>
/// Kết quả kinh doanh một tháng. Số nào phụ thuộc chỉ tiêu bị thiếu hoặc tính lỗi thì null, không phải 0; tháng không phát sinh mà mẫu tính được thì là 0.
/// <paramref name="MissingLines"/>: mã số chỉ tiêu mẫu không có hoặc tính lỗi.
/// </summary>
public sealed record MonthIncome(int Year, int Month, DateOnly From, DateOnly To, decimal? Revenue, decimal? NetSales, decimal? Cost, decimal? GrossProfit, decimal? Profit,
    IncomeMonthState State, string Form, int? TemplateVersion, bool TemplateVerified, IReadOnlyList<string> MissingLines);
public sealed record MonthCash(int Year, int Month, decimal Inflow, decimal Outflow, decimal Closing);

/// <summary>Số cộng của kỳ. <c>Total</c> chỉ có khi mọi tháng dự kiến đều có số; thiếu tháng nào thì null, <c>Known</c> là tổng tạm của các tháng còn lại và <c>Excluded</c> liệt kê tháng bị loại (MM/yyyy).</summary>
public sealed record PeriodFigure(decimal? Total, decimal Known, IReadOnlyList<string> Excluded)
{
    public static PeriodFigure Of(IReadOnlyList<MonthIncome> months, Func<MonthIncome, decimal?> pick) => Of(months.Select(m => ($"{m.Month:00}/{m.Year}", pick(m))).ToList());
    public static PeriodFigure Of(IReadOnlyList<(string Month, decimal? Value)> months)
    {
        var known = months.Sum(m => m.Value ?? 0); var excluded = months.Where(m => m.Value is null).Select(m => m.Month).ToList();
        return new(months.Count > 0 && excluded.Count == 0 ? known : null, known, excluded);
    }
}
public sealed record IncomeTotals(PeriodFigure Revenue, PeriodFigure NetSales, PeriodFigure Cost, PeriodFigure GrossProfit, PeriodFigure Profit);
public sealed record CostPart(string Name, PeriodFigure Amount);
public sealed record ItemFigure(string Code, string Name, string Unit, decimal Quantity, decimal Value);

/// <summary>
/// Màn hình Tổng quan (kiểu thẻ tổng hợp): tình hình tài chính, doanh thu – chi phí – lợi nhuận theo tháng, dòng tiền theo tháng, hàng tồn kho lớn nhất,
/// mặt hàng bán chạy, cơ cấu chi phí. Mọi số phát sinh lấy trong khoảng <see cref="From"/> – <see cref="AsOf"/> của góc nhìn đang chọn; số dư lấy tại <see cref="AsOf"/>.
/// Doanh thu, chi phí, lợi nhuận lấy từ mẫu B02 của chế độ kế toán (B02-DN hoặc B02-DNN) đã nhập theo mã số chỉ tiêu (không tự phân loại tài khoản).
/// <see cref="HasIncomeTemplate"/>: có ít nhất một tháng có mẫu; đủ hay chưa phải xem <see cref="IncomeComplete"/> và trạng thái từng tháng. Tiền, công nợ, tồn kho lấy thẳng từ sổ đã ghi.
/// </summary>
/// <param name="FiscalStart">Ngày bắt đầu niên độ chứa ngày xem; null khi công ty chưa mở niên độ đó (góc nhìn niên độ khi ấy dùng 01/01).</param>
/// <param name="IncomeDefinitionId">Mẫu dùng cho tháng cuối, để mở đúng báo cáo.</param>
public sealed record DashboardOverview(DateOnly AsOf, int Year, decimal Cash, decimal CashOnHand, decimal Bank, decimal Receivable, decimal Payable, decimal Inventory,
    bool HasIncomeTemplate, bool IncomeTemplateVerified, IReadOnlyList<MonthIncome> Income, IReadOnlyList<MonthCash> CashFlow, IReadOnlyList<CostPart> CostBreakdown,
    IReadOnlyList<ItemFigure> InventoryTop, IReadOnlyList<ItemFigure> BestSellers,
    IReadOnlyList<string> IncomeMissingLines, string IncomeForm, OverviewBasis Basis, DateOnly From, DateOnly? FiscalStart, bool IncomeComplete, IncomeTotals Totals, Guid? IncomeDefinitionId);

public sealed class DashboardOverviewService(HakDbContext db, ReportService reports, LedgerQueryService ledger, StockService stock, SalesReportService sales)
{
    public async Task<DashboardOverview> OverviewAsync(SessionContext ctx, DateOnly asOf, OverviewBasis basis = OverviewBasis.Fiscal)
    {
        ctx.Require(Permissions.ReportView);
        var fiscalStart = await reports.FiscalYearStartAsync(ctx, asOf);
        var start = basis == OverviewBasis.Fiscal && fiscalStart is { } fs ? fs : new DateOnly(asOf.Year, 1, 1);
        // Các tháng của khoảng xem, khóa gồm cả năm: niên độ có thể vắt qua hai năm dương lịch.
        var months = new List<(int Year, int Month, DateOnly From, DateOnly To)>();
        for (var from = start; from <= asOf;)
        {
            var next = new DateOnly(from.Year, from.Month, 1).AddMonths(1);
            months.Add((from.Year, from.Month, from, next.AddDays(-1) < asOf ? next.AddDays(-1) : asOf));
            from = next;
        }
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.IsPostable).ToListAsync();

        // Tiền, công nợ
        decimal cashOnHand = 0, bank = 0, receivable = 0, payable = 0;
        foreach (var a in accounts)
        {
            if (a.CashKind == CashKind.None && a.OpenItemNature is not (OpenItemNature.Receivable or OpenItemNature.Payable)) continue;
            var bal = await ledger.AccountBalanceAsync(ctx, a.Id, asOf);
            if (a.CashKind == CashKind.Cash) cashOnHand += bal; else if (a.CashKind == CashKind.Bank) bank += bal;
            if (a.OpenItemNature == OpenItemNature.Receivable) receivable += bal;
            if (a.OpenItemNature == OpenItemNature.Payable) payable -= bal;
        }

        // Dòng tiền theo tháng của các tài khoản quỹ và ngân hàng
        var cashIds = accounts.Where(a => a.CashKind != CashKind.None).Select(a => a.Id).ToList();
        decimal running = 0;
        foreach (var id in cashIds) running += await ledger.AccountBalanceAsync(ctx, id, start.AddDays(-1));
        var lines = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && cashIds.Contains(l.AccountId) && l.PostingDate >= start && l.PostingDate <= asOf)
            .Select(l => new { l.PostingDate.Year, l.PostingDate.Month, l.Side, l.Amount }).ToListAsync();
        var cashFlow = new List<MonthCash>();
        foreach (var (y, m, _, _) in months)
        {
            var inflow = lines.Where(l => l.Year == y && l.Month == m && l.Side == Side.Debit).Sum(l => l.Amount);
            var outflow = lines.Where(l => l.Year == y && l.Month == m && l.Side == Side.Credit).Sum(l => l.Amount);
            running += inflow - outflow;
            cashFlow.Add(new MonthCash(y, m, inflow, outflow, running));
        }

        // Doanh thu, chi phí, lợi nhuận: chạy báo cáo kết quả kinh doanh từng tháng, mẫu theo chế độ của năm tài chính chứa tháng đó.
        // Mọi tháng dự kiến đều có một dòng: thiếu mẫu hoặc chỉ tiêu lỗi thì số để trống và ghi rõ, không bỏ tháng và không thay bằng 0.
        var income = new List<MonthIncome>(); var costParts = new Dictionary<string, List<(string Month, decimal? Value)>>(); Guid? definitionId = null;
        var missing = new SortedSet<string>(StringComparer.Ordinal); var forms = new SortedSet<string>(StringComparer.Ordinal);
        var partNames = new List<string>();
        foreach (var (y, m, from, to) in months)
        {
            var (set, form, def, _) = await reports.StatementAsync(ctx, StatementKind.Income, to);
            if (form != "") forms.Add(form);
            if (set is null || def is null)
            {
                income.Add(new MonthIncome(y, m, from, to, null, null, null, null, null, IncomeMonthState.NoTemplate, form, null, false, []));
                continue;
            }
            definitionId = def.Id;
            var run = await reports.RunAsync(ctx, def.Id, from, to);
            var absent = new SortedSet<string>(StringComparer.Ordinal);
            decimal? V(string code)
            {
                if (run.Lines.FirstOrDefault(l => l.Code == code && l.Error is null)?.Value is { } value) return value;
                absent.Add(code);
                return null;
            }
            decimal? Sum(IEnumerable<string> codes) { decimal? total = 0; foreach (var c in codes) total += V(c); return total; }   // một số thiếu làm cả tổng thiếu
            var netSales = V(set.RevenueCodes[0]);
            var revenue = Sum(set.RevenueCodes);
            var parts = set.CostCodes.Select(c => (c.Name, Amount: Sum(c.Codes))).ToList();
            decimal? cost = 0; foreach (var part in parts) cost += part.Amount;
            var gross = StatementSet.Code(def.Code, Indicator.CostOfSales) is { } cogs ? netSales - V(cogs) : null;
            income.Add(new MonthIncome(y, m, from, to, revenue, netSales, cost, gross, revenue - cost, absent.Count == 0 ? IncomeMonthState.Complete : IncomeMonthState.Incomplete, form, def.Version,
                def.Status == ReportDefinitionStatus.Verified, absent.ToList()));
            missing.UnionWith(absent);
            foreach (var (name, amount) in parts)
            {
                if (!costParts.TryGetValue(name, out var list)) { costParts[name] = list = []; partNames.Add(name); }
                list.Add(($"{m:00}/{y}", amount));
            }
        }
        var hasTemplate = income.Any(i => i.State != IncomeMonthState.NoTemplate);
        var verified = hasTemplate && income.Where(i => i.State != IncomeMonthState.NoTemplate).All(i => i.TemplateVerified);
        var unread = income.Where(i => i.State == IncomeMonthState.NoTemplate).Select(i => ($"{i.Month:00}/{i.Year}", (decimal?)null)).ToList();
        var breakdown = partNames.Select(n => new CostPart(n, PeriodFigure.Of([.. costParts[n], .. unread]))).Where(p => p.Amount.Known != 0 || p.Amount.Total is null).OrderByDescending(p => p.Amount.Known).ToList();
        var totals = new IncomeTotals(PeriodFigure.Of(income, i => i.Revenue), PeriodFigure.Of(income, i => i.NetSales), PeriodFigure.Of(income, i => i.Cost), PeriodFigure.Of(income, i => i.GrossProfit), PeriodFigure.Of(income, i => i.Profit));

        // Hàng tồn kho lớn nhất; mặt hàng bán chạy
        var summary = await stock.SummaryAsync(ctx, start, asOf);
        var byItem = summary.GroupBy(r => r.ItemId).Select(g => new ItemFigure(g.First().ItemCode, g.First().ItemName, g.First().Unit, g.Sum(r => r.ClosingQty), g.Sum(r => r.ClosingValue)))
            .Where(i => i.Quantity != 0 || i.Value != 0).OrderByDescending(i => i.Value).ToList();
        var analysis = await sales.AnalyseAsync(ctx, start, asOf);
        var best = analysis.ByItem.Where(r => r.Key != "").OrderByDescending(r => r.Revenue).Take(5).Select(r => new ItemFigure(r.Key, r.Name, "", r.Quantity, r.Revenue)).ToList();

        return new DashboardOverview(asOf, asOf.Year, cashOnHand + bank, cashOnHand, bank, receivable, payable, byItem.Sum(i => i.Value), hasTemplate, verified, income, cashFlow,
            breakdown, byItem.Take(5).ToList(), best, missing.ToList(), string.Join(", ", forms), basis, start, fiscalStart,
            income.Count > 0 && income.All(i => i.State == IncomeMonthState.Complete), totals, definitionId);
    }
}
