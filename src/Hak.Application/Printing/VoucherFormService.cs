using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Payroll;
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

public sealed record PayrollFormEmployee(string Code, string Name, decimal Gross, decimal Insurance, decimal PersonalIncomeTax, decimal OtherDeduction, decimal Deductions, decimal Net);
public sealed record PayrollFormGroup(string? AccountCode, string Name, decimal Gross, decimal UnionFee, decimal SocialInsurance, decimal HealthInsurance, decimal UnemploymentInsurance);
/// <summary>01, 07, 08-LĐTL của một bảng lương đã nhận. Withheld: bảo hiểm trừ vào lương người lao động (Nợ phải trả người lao động). Employees = null khi người in không có quyền xem lương từng người.</summary>
public sealed record PayrollForm(string Number, DateOnly PeriodFrom, DateOnly PeriodTo, DateOnly PostingDate, string VoucherStatus, IReadOnlyList<PayrollFormEmployee>? Employees, IReadOnlyList<PayrollFormGroup> Groups,
    PayrollFormGroup Withheld, decimal EmployeeInsurance, decimal EmployerInsurance, decimal UnionFee);

/// <summary>Số liệu của các bảng phân bổ, bảng kê thuộc mẫu chứng từ Phụ lục I Thông tư 99/2025/TT-BTC. Chỉ đọc số đã ghi ở phân hệ, không tính lại.</summary>
public sealed class VoucherFormService(HakDbContext db)
{
    public async Task<MaterialAllocation> MaterialsAsync(SessionContext ctx, DateOnly month)
    {
        ctx.Require(Permissions.ReportView);
        var (from, to) = Month(month);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        // Xuất kho và phần đảo phiếu xuất trong tháng. Xuất trả nhà cung cấp ghi giảm công nợ nên không phải xuất dùng.
        var issues = db.StockDocuments.Where(d => d.CompanyId == ctx.CompanyId && d.Type == StockDocumentType.Issue).Select(d => d.Id);
        var debts = db.Accounts.Where(a => a.CompanyId == ctx.CompanyId && a.RequiresPartner).Select(a => a.Id);
        var moves = await (from m in db.StockMovements join i in db.Items on m.ItemId equals i.Id
                           join o in db.StockMovements on m.ReversesMovementId equals (Guid?)o.Id into origin from o in origin.DefaultIfEmpty()
                           where m.CompanyId == ctx.CompanyId && m.MovementDate >= @from && m.MovementDate <= to && m.CounterAccountId != null && !debts.Contains(m.CounterAccountId!.Value)
                                 && (issues.Contains(m.DocumentId) || (o != null && issues.Contains(o.DocumentId)))
                           select new { m.Id, Account = m.CounterAccountId!.Value, Stock = i.InventoryAccountId }).AsNoTracking().ToListAsync();
        var values = await (from v in db.StockValuations join m in db.StockMovements on v.MovementId equals m.Id
                            where v.CompanyId == ctx.CompanyId && v.VoidedAt == null && m.MovementDate >= @from && m.MovementDate <= to select new { v.MovementId, v.Value }).AsNoTracking().ToListAsync();
        var valued = values.GroupBy(v => v.MovementId).ToDictionary(g => g.Key, g => g.Sum(v => v.Value));
        var parts = moves.Where(m => m.Stock != null && valued.ContainsKey(m.Id)).Select(m => (Debit: m.Account, Credit: m.Stock!.Value, Prepaid: false, Amount: -valued[m.Id])).ToList();
        parts.AddRange((await SplitsAsync(ctx.CompanyId, from, to, AssetClass.Tool)).Select(s => (s.Expense, s.AssetAccount, true, s.Amount)));

        static string Key(Guid id, bool prepaid) => prepaid ? $"p:{id}" : $"s:{id}";
        var columns = parts.GroupBy(p => (p.Credit, p.Prepaid)).Where(g => g.Any(p => p.Amount != 0)).Select(g => new FormAccount(Key(g.Key.Credit, g.Key.Prepaid), labels[g.Key.Credit].Code, labels[g.Key.Credit].Name, g.Key.Prepaid))
            .OrderBy(c => c.Prepaid).ThenBy(c => c.Code, StringComparer.Ordinal).ToList();
        var rows = parts.GroupBy(p => p.Debit).OrderBy(g => labels[g.Key].Code, StringComparer.Ordinal)
            .Select(g => new FormAmountRow(labels[g.Key].Code, labels[g.Key].Name, g.GroupBy(p => Key(p.Credit, p.Prepaid)).ToDictionary(x => x.Key, x => x.Sum(p => p.Amount)))).Where(r => r.Amounts.Values.Any(v => v != 0)).ToList();
        return new MaterialAllocation(from, to, columns, rows, moves.Count(m => !valued.ContainsKey(m.Id)));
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
            Row(curCost.Where(c => !oldCost.ContainsKey(c.Key)).Sum(c => c.Value), diff.Where(d => d.Value > 0)),
            Row(oldCost.Where(c => !curCost.ContainsKey(c.Key)).Sum(c => c.Value), diff.Where(d => d.Value < 0).Select(d => KeyValuePair.Create(d.Key, -d.Value))),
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
        List<PayrollFormEmployee>? people = null;
        if (ctx.Permissions.Contains(Permissions.SensitiveView))
        {
            var ids = sheet.Lines.Select(l => l.EmployeeId).ToList();
            var names = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => (p.Code, p.Name));
            people = sheet.Lines.OrderBy(l => l.LineNo).Select(l => new PayrollFormEmployee(names[l.EmployeeId].Code, names[l.EmployeeId].Name, l.Gross, l.SocialInsurance + l.HealthInsurance + l.UnemploymentInsurance,
                l.PersonalIncomeTax, l.OtherDeduction, l.EmployeeDeductions, l.Net)).ToList();
        }
        return new PayrollForm($"{sheet.SourceId}/{sheet.SourceVersion}", sheet.PeriodFrom, sheet.PeriodTo, sheet.PostingDate, voucher.ToString(), people, groups,
            new PayrollFormGroup(payable is { } pay ? labels[pay].Code : null, payable is { } pn ? labels[pn].Name : "Chưa khai tài khoản phải trả người lao động", 0, 0, sheet.Lines.Sum(l => l.SocialInsurance), sheet.Lines.Sum(l => l.HealthInsurance), sheet.Lines.Sum(l => l.UnemploymentInsurance)),
            sheet.Lines.Sum(l => l.SocialInsurance + l.HealthInsurance + l.UnemploymentInsurance), sheet.Lines.Sum(l => l.EmployerSocialInsurance + l.EmployerHealthInsurance + l.EmployerUnemploymentInsurance),
            sheet.Lines.Sum(l => l.EmployerUnionFee));
    }

    private sealed record Split(Guid AssetId, decimal Cost, Guid AssetAccount, Guid Expense, string? Label, decimal Amount);

    /// <summary>Số khấu hao, phân bổ đã ghi trong khoảng ngày theo từng nơi chịu chi phí; phần cuối của lần ghi giảm tính theo ngày ghi giảm.</summary>
    private async Task<List<Split>> SplitsAsync(Guid companyId, DateOnly from, DateOnly to, AssetClass kind)
        => await (from sp in db.DepreciationEntrySplits join e in db.DepreciationEntries on sp.EntryId equals e.Id join t in db.LongTermAssets on e.AssetId equals t.Id
                  let postedOn = e.IsDisposal && t.DisposalDate != null ? t.DisposalDate.Value : e.PeriodEnd
                  where sp.CompanyId == companyId && t.Class == kind && e.VoidedAt == null && postedOn >= @from && postedOn <= to
                  select new Split(t.Id, t.OriginalCost, t.AssetAccountId, sp.ExpenseAccountId, sp.Label, sp.Amount)).AsNoTracking().ToListAsync();

    private static (DateOnly From, DateOnly To) Month(DateOnly d) { var from = new DateOnly(d.Year, d.Month, 1); return (from, from.AddMonths(1).AddDays(-1)); }
}
