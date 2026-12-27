using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Payroll;
using Hak.Domain.Production;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Printing;

/// <summary>Một cột "Ghi Có tài khoản" (07-VT) hoặc một nơi chịu chi phí (06-TSCĐ). Prepaid: chi phí trả trước, CCDC phân bổ trong tháng, không phải xuất kho.</summary>
public sealed record FormAccount(string Key, string Code, string Name, bool Prepaid = false);
public sealed record FormAmountRow(string Code, string Name, IReadOnlyDictionary<string, decimal> Amounts);
/// <summary>07-VT. Pending: số dòng xuất kho trong tháng chưa tính được giá nên chưa có trong bảng.</summary>
public sealed record MaterialAllocation(DateOnly From, DateOnly To, IReadOnlyList<FormAccount> Columns, IReadOnlyList<FormAmountRow> Rows, int Pending);

public sealed record DepreciationFormRow(decimal Cost, decimal Amount, IReadOnlyDictionary<string, decimal> Parts);
/// <summary>06-TSCĐ: Current = Previous + Increase − Decrease ở mọi cột. HasRun = false: tháng chưa chạy khấu hao.</summary>
public sealed record DepreciationForm(DateOnly From, DateOnly To, bool HasRun, IReadOnlyList<FormAccount> Columns, DepreciationFormRow Previous, DepreciationFormRow Increase, DepreciationFormRow Decrease, DepreciationFormRow Current);

public sealed record PayrollFormGroup(string? AccountCode, string Name, decimal Gross, decimal UnionFee, decimal SocialInsurance, decimal HealthInsurance, decimal UnemploymentInsurance);
/// <summary>07-LĐTL, 08-LĐTL của một bảng lương đã nhận: chỉ có số tổng, không có tên hay lương từng người. Withheld: bảo hiểm trừ vào lương người lao động (Nợ phải trả người lao động).</summary>
public sealed record PayrollForm(string Number, DateOnly PeriodFrom, DateOnly PeriodTo, DateOnly PostingDate, string VoucherStatus, IReadOnlyList<PayrollFormGroup> Groups,
    PayrollFormGroup Withheld, decimal EmployeeInsurance, decimal EmployerInsurance, decimal UnionFee);

/// <summary>Số liệu của các bảng phân bổ, bảng kê thuộc mẫu chứng từ Phụ lục I Thông tư 99/2025/TT-BTC. Chỉ đọc số đã ghi ở phân hệ, không tính lại.</summary>
public sealed class VoucherFormService(HakDbContext db)
{
    public async Task<MaterialAllocation> MaterialsAsync(SessionContext ctx, DateOnly month)
    {
        ctx.Require(Permissions.ReportView);
        var (from, to) = Month(month);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        // Xuất kho, vật tư sản xuất trả lại kho và phần đảo của hai loại phiếu này trong tháng. Xuất trả nhà cung cấp ghi giảm công nợ phải trả nên không phải xuất dùng.
        var issues = db.StockDocuments.Where(d => d.CompanyId == ctx.CompanyId && (d.Type == StockDocumentType.Issue || db.ProductionOrderIssues.Any(i => i.StockDocumentId == d.Id && i.Kind == ProductionDocumentKind.MaterialReturn))).Select(d => d.Id);
        var debts = db.Accounts.Where(a => a.CompanyId == ctx.CompanyId && (a.OpenItemNature == OpenItemNature.Payable || (a.RequiresPartner && a.OpenItemNature == OpenItemNature.None))).Select(a => a.Id);
        var moves = await (from m in db.StockMovements join i in db.Items on m.ItemId equals i.Id
                           join o in db.StockMovements on m.ReversesMovementId equals (Guid?)o.Id into origin from o in origin.DefaultIfEmpty()
                           where m.CompanyId == ctx.CompanyId && m.MovementDate >= @from && m.MovementDate <= to && m.CounterAccountId != null && !debts.Contains(m.CounterAccountId!.Value)
                                 && (issues.Contains(m.DocumentId) || (o != null && issues.Contains(o.DocumentId)))
                           select new { m.Id, Document = o == null ? m.DocumentId : o.DocumentId, Account = m.CounterAccountId!.Value, Stock = i.InventoryAccountId }).AsNoTracking().ToListAsync();
        // Vật tư của lệnh sản xuất theo TT99 ghi Nợ 621 rồi mới chuyển sang dở dang: bảng phân bổ in đúng tài khoản ghi Nợ của phiếu xuất.
        var via = await DirectAsync(ctx.CompanyId, moves.Select(m => m.Document).Distinct().ToList());
        var values = await (from v in db.StockValuations join m in db.StockMovements on v.MovementId equals m.Id
                            where v.CompanyId == ctx.CompanyId && v.VoidedAt == null && m.MovementDate >= @from && m.MovementDate <= to select new { v.MovementId, v.Value }).AsNoTracking().ToListAsync();
        var valued = values.GroupBy(v => v.MovementId).ToDictionary(g => g.Key, g => g.Sum(v => v.Value));
        var parts = moves.Where(m => m.Stock != null && valued.ContainsKey(m.Id)).Select(m => (Debit: via.GetValueOrDefault(m.Document, m.Account), Credit: m.Stock!.Value, Prepaid: false, Amount: -valued[m.Id])).ToList();
        parts.AddRange((await SplitsAsync(ctx.CompanyId, from, to, AssetClass.Tool)).Select(s => (s.Expense, s.AssetAccount, true, s.Amount)));

        static string Key(Guid id, bool prepaid) => prepaid ? $"p:{id}" : $"s:{id}";
        var columns = parts.GroupBy(p => (p.Credit, p.Prepaid)).Where(g => g.Any(p => p.Amount != 0)).Select(g => new FormAccount(Key(g.Key.Credit, g.Key.Prepaid), labels[g.Key.Credit].Code, labels[g.Key.Credit].Name, g.Key.Prepaid))
            .OrderBy(c => c.Prepaid).ThenBy(c => c.Code, StringComparer.Ordinal).ToList();
        var rows = parts.GroupBy(p => p.Debit).OrderBy(g => labels[g.Key].Code, StringComparer.Ordinal)
            .Select(g => new FormAmountRow(labels[g.Key].Code, labels[g.Key].Name, g.GroupBy(p => Key(p.Credit, p.Prepaid)).ToDictionary(x => x.Key, x => x.Sum(p => p.Amount)))).Where(r => r.Amounts.Values.Any(v => v != 0)).ToList();
        return new MaterialAllocation(from, to, columns, rows, moves.Count(m => !valued.ContainsKey(m.Id)));
    }

    /// <summary>Tài khoản trung gian (621) đã ghi thật ở chứng từ của phiếu vật tư sản xuất; phiếu ghi thẳng dở dang (TT133, chứng từ cũ) không có trong kết quả.</summary>
    private async Task<Dictionary<Guid, Guid>> DirectAsync(Guid companyId, List<Guid> documents)
    {
        var docs = await (from i in db.ProductionOrderIssues join d in db.StockDocuments on i.StockDocumentId equals d.Id
                          where i.CompanyId == companyId && documents.Contains(d.Id) && i.Kind != ProductionDocumentKind.Output select new { d.Id, d.VoucherId }).AsNoTracking().ToListAsync();
        if (docs.Count == 0) return [];
        var ids = docs.Select(d => d.Id).ToList();
        var runs = await (from m in db.StockMovements join v in db.StockValuations on m.Id equals v.MovementId join r in db.CostingRuns on v.CostingRunId equals r.Id
                          where ids.Contains(m.DocumentId) && v.VoidedAt == null && r.VoucherId != null select new { m.DocumentId, VoucherId = r.VoucherId!.Value }).AsNoTracking().Distinct().ToListAsync();
        var sources = docs.Where(d => d.VoucherId != null).Select(d => (Document: d.Id, Voucher: d.VoucherId!.Value)).Concat(runs.Select(r => (Document: r.DocumentId, Voucher: r.VoucherId))).ToList();
        var vouchers = sources.Select(s => s.Voucher).Distinct().ToList();
        // Tài khoản trung gian là tài khoản vừa ghi Nợ vừa ghi Có trong cùng chứng từ và không phải tài khoản hàng tồn kho.
        var stock = await db.Items.Where(i => i.CompanyId == companyId && i.InventoryAccountId != null).Select(i => i.InventoryAccountId!.Value).Distinct().ToListAsync();
        var lines = await db.VoucherLines.AsNoTracking().Where(l => vouchers.Contains(l.VoucherId) && !stock.Contains(l.AccountId)).Select(l => new { l.VoucherId, l.AccountId, l.Side }).ToListAsync();
        var through = lines.GroupBy(l => (l.VoucherId, l.AccountId)).Where(g => g.Select(l => l.Side).Distinct().Count() == 2).GroupBy(g => g.Key.VoucherId).ToDictionary(g => g.Key, g => g.First().Key.AccountId);
        return sources.Where(s => through.ContainsKey(s.Voucher)).GroupBy(s => s.Document).ToDictionary(g => g.Key, g => through[g.First().Voucher]);
    }

    public async Task<DepreciationForm> DepreciationAsync(SessionContext ctx, DateOnly month)
    {
        ctx.Require(Permissions.ReportView);
        var (from, to) = Month(month);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        var before = await SplitsAsync(ctx.CompanyId, from.AddMonths(-1), from.AddDays(-1), AssetClass.FixedAsset);
        var now = await SplitsAsync(ctx.CompanyId, from, to, AssetClass.FixedAsset);
        static string Key(Split s) => $"{s.Expense}|{s.Label}";
        var columns = before.Concat(now).GroupBy(Key).Select(g => g.First()).Select(s => new FormAccount(Key(s), labels[s.Expense].Code, string.IsNullOrWhiteSpace(s.Label) ? labels[s.Expense].Name : s.Label!))
            .OrderBy(c => c.Code, StringComparer.Ordinal).ThenBy(c => c.Name, StringComparer.Ordinal).ToList();

        var old = before.GroupBy(s => (s.AssetId, Part: Key(s))).ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));
        var cur = now.GroupBy(s => (s.AssetId, Part: Key(s))).ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));
        var diff = old.Keys.Union(cur.Keys).ToDictionary(k => k, k => cur.GetValueOrDefault(k) - old.GetValueOrDefault(k));
        Dictionary<Guid, decimal> Costs(List<Split> list) => list.GroupBy(s => s.AssetId).ToDictionary(g => g.Key, g => g.First().Cost);
        var (oldCost, curCost) = (Costs(before), Costs(now));
        DepreciationFormRow Row(decimal cost, IEnumerable<KeyValuePair<(Guid AssetId, string Part), decimal>> amounts)
        {
            var list = amounts.ToList();
            return new DepreciationFormRow(cost, list.Sum(x => x.Value), list.GroupBy(x => x.Key.Part).ToDictionary(g => g.Key, g => g.Sum(x => x.Value)));
        }
        return new DepreciationForm(from, to, await db.DepreciationRuns.AnyAsync(r => r.CompanyId == ctx.CompanyId && r.Status == DepreciationRunStatus.Active && r.PeriodEnd >= from && r.PeriodEnd <= to), columns,
            Row(oldCost.Values.Sum(), old),
            Row(curCost.Sum(c => Math.Max(0, c.Value - oldCost.GetValueOrDefault(c.Key))), diff.Where(d => d.Value > 0)),
            Row(oldCost.Sum(c => Math.Max(0, c.Value - curCost.GetValueOrDefault(c.Key))), diff.Where(d => d.Value < 0).Select(d => KeyValuePair.Create(d.Key, -d.Value))),
            Row(curCost.Values.Sum(), cur));
    }

    public async Task<PayrollForm> PayrollAsync(SessionContext ctx, Guid sheetId)
    {
        ctx.Require(Permissions.ReportView);
        var sheet = await db.PayrollSheets.AsNoTracking().Include(s => s.Lines).FirstOrDefaultAsync(s => s.Id == sheetId && s.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Bảng lương không tồn tại.");
        var voucher = await db.Vouchers.AsNoTracking().Where(v => v.Id == sheet.VoucherId).Select(v => v.Status).FirstAsync();
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, sheet.PostingDate);
        var roles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && (m.RoleCode.StartsWith("PAYROLL_EXPENSE_") || m.RoleCode == "PAYROLL_PAYABLE")).ToDictionaryAsync(m => m.RoleCode, m => m.AccountId);
        Guid? Expense(PayrollExpenseGroup g) => roles.TryGetValue($"PAYROLL_EXPENSE_{g.ToString().ToUpperInvariant()}", out var id) || roles.TryGetValue("PAYROLL_EXPENSE_GENERAL", out id) ? id : null;
        var groups = sheet.Lines.GroupBy(l => Expense(l.ExpenseGroup)).Select(g => new PayrollFormGroup(g.Key is { } a ? labels[a].Code : null, g.Key is { } n ? labels[n].Name : "Chưa khai tài khoản chi phí lương",
            g.Sum(l => l.Gross), g.Sum(l => l.EmployerUnionFee), g.Sum(l => l.EmployerSocialInsurance), g.Sum(l => l.EmployerHealthInsurance), g.Sum(l => l.EmployerUnemploymentInsurance)))
            .OrderBy(g => g.AccountCode, StringComparer.Ordinal).ToList();
        Guid? payable = roles.TryGetValue("PAYROLL_PAYABLE", out var owed) ? owed : null;
        return new PayrollForm($"{sheet.SourceId}/{sheet.SourceVersion}", sheet.PeriodFrom, sheet.PeriodTo, sheet.PostingDate, voucher.ToString(), groups,
            new PayrollFormGroup(payable is { } pay ? labels[pay].Code : null, payable is { } pn ? labels[pn].Name : "Chưa khai tài khoản phải trả người lao động", 0, 0, sheet.Lines.Sum(l => l.SocialInsurance), sheet.Lines.Sum(l => l.HealthInsurance), sheet.Lines.Sum(l => l.UnemploymentInsurance)),
            sheet.Lines.Sum(l => l.SocialInsurance + l.HealthInsurance + l.UnemploymentInsurance), sheet.Lines.Sum(l => l.EmployerSocialInsurance + l.EmployerHealthInsurance + l.EmployerUnemploymentInsurance),
            sheet.Lines.Sum(l => l.EmployerUnionFee));
    }

    private sealed record Split(Guid AssetId, decimal Cost, Guid AssetAccount, Guid Expense, string? Label, decimal Amount);

    /// <summary>Số khấu hao, phân bổ đã ghi trong khoảng ngày theo từng nơi chịu chi phí; phần cuối của lần ghi giảm tính theo ngày ghi giảm.</summary>
    private async Task<List<Split>> SplitsAsync(Guid companyId, DateOnly from, DateOnly to, AssetClass kind)
    {
        var rows = await (from sp in db.DepreciationEntrySplits join e in db.DepreciationEntries on sp.EntryId equals e.Id join t in db.LongTermAssets on e.AssetId equals t.Id
                  let postedOn = e.IsDisposal && t.DisposalDate != null ? t.DisposalDate.Value : e.PeriodEnd
                  where sp.CompanyId == companyId && t.Class == kind && e.VoidedAt == null && postedOn >= @from && postedOn <= to
                  select new Split(t.Id, t.OriginalCost, t.AssetAccountId, sp.ExpenseAccountId, sp.Label, sp.Amount)).AsNoTracking().ToListAsync();
        var revalued = await Hak.Application.Assets.AssetService.RevaluationsAsync(db, companyId);
        return rows.Select(r => r with { Cost = r.Cost + revalued[r.AssetId].Where(x => x.Date <= to).Sum(x => x.CostChange) }).ToList();
    }

    private static (DateOnly From, DateOnly To) Month(DateOnly d) { var from = new DateOnly(d.Year, d.Month, 1); return (from, from.AddMonths(1).AddDays(-1)); }
}
