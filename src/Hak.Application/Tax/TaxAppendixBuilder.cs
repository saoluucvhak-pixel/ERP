using System.Globalization;
using System.Text.Json;
using Hak.Application.Common;
using Hak.Application.Production;
using Hak.Application.Reports;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

/// <summary>Tính một phụ lục từ sổ, hồ sơ người lao động và dữ liệu thuế đã khai. Không kiểm quyền xem từng người: nơi gọi phải kiểm trước khi trả ra ngoài.</summary>
internal sealed class TaxAppendixBuilder(HakDbContext db, PitService pit, CitService cit)
{
    internal static string UseLabel(bool verified) => verified ? "Mẫu phụ lục đã được kế toán trưởng đối chiếu. Phần mềm không ký, không gửi hồ sơ." : TaxDossierService.DraftLabel;

    /// <summary>Phụ lục áp dụng cho năm: 03-3, 03-8 chỉ có khi đã khai ưu đãi hoặc đơn vị phân bổ.</summary>
    public async Task<IReadOnlyList<TaxAppendixDefinition>> ApplicableAsync(Guid companyId, string formKey, int year)
    {
        var incentive = await db.CitIncentives.AnyAsync(x => x.CompanyId == companyId && x.Year == year && x.VoidedAt == null);
        var allocation = await db.CitAllocationUnits.AnyAsync(x => x.CompanyId == companyId && x.Year == year && x.VoidedAt == null);
        return TaxAppendixCatalog.Of(formKey).Where(a => a.Needs switch { "INCENTIVE" => incentive, "ALLOCATION" => allocation, _ => true }).ToList();
    }

    private sealed record Data(IReadOnlyDictionary<string, IReadOnlyList<Dictionary<string, object?>>> Rows, IReadOnlyDictionary<string, TaxSourceValue> Lines, IReadOnlyDictionary<string, decimal?> Measures, List<string> Issues);

    public async Task<TaxAppendixView> BuildAsync(SessionContext ctx, TaxDossierView d, string key, IReadOnlySet<string> verifiedKeys)
    {
        var a = TaxAppendixCatalog.Of(d.Head.FormKey).FirstOrDefault(x => x.Key == key) ?? throw new DomainException(ErrorCodes.NotFound, $"Mẫu {d.Head.FormCode} của {d.Head.Circular} không có phụ lục này.");
        if (d.Head.UnitScope != "") throw new DomainException(ErrorCodes.ValidationFailed, $"Sổ chưa tách số liệu của đơn vị {d.Head.UnitScope} nên chưa lập được phụ lục riêng.");
        var year = d.Head.PeriodFrom.Year;
        var data = a.Needs == "INCENTIVE" ? await IncentiveAsync(ctx, year) : a.Needs == "ALLOCATION" ? await AllocationAsync(ctx, d, year) : a.People ? await PeopleAsync(ctx, a, year) : a.Sections.Any(s => s.Indicators is not null) ? await ResultAsync(ctx, a, year) : await LossAsync(ctx, year);
        var sections = a.Sections.Select(s => Section(a, s, data)).ToList();

        var measures = new Dictionary<string, decimal?>(data.Measures, StringComparer.Ordinal);
        foreach (var s in sections)
        {
            foreach (var t in s.Totals) measures.TryAdd(t.Key, t.Value);
            foreach (var l in s.Lines) measures.TryAdd(l.Code, l.Amount);
        }
        var lines = d.Lines.ToDictionary(l => TaxCodes.Normalize(l.Code), StringComparer.Ordinal);
        var reconcile = a.Reconcile.Select(r =>
        {
            var parts = r.Form.Split('+').Select(c => lines[TaxCodes.Normalize(c)]).ToList();
            decimal? form = parts.Any(p => p.Error is not null) || parts.All(p => p.Amount is null) ? null : parts.Sum(p => p.Amount ?? 0);
            var mine = measures.GetValueOrDefault(r.Measure);
            return new TaxAppendixReconcile(r.Label, string.Join("+", r.Form.Split('+').Select(c => $"[{c}]")), mine, form, mine - form, mine is not null && mine == form);
        }).ToList();
        if (reconcile.Any(r => r is { Matched: false, Difference: not null })) data.Issues.Add("Phụ lục lệch với tờ khai đang lưu: tính lại tờ khai từ sổ, hoặc xem số đã sửa tay.");

        var hash = TaxFormCatalog.Sha(TaxAppendixCatalog.HashOf(a.Key) + "|" + JsonSerializer.Serialize(sections.Select(s => new { s.Rows, s.Totals, Lines = s.Lines.Select(l => new { l.Code, l.Amount }) })));
        var last = await db.TaxDossierEvents.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId && e.DossierId == d.Head.Id && e.Action == "Exported" && e.Reference == a.Code).OrderByDescending(e => e.At).FirstOrDefaultAsync();
        if (last is not null && last.Note != hash) data.Issues.Add($"Số của phụ lục đã khác lần xuất gần nhất ({last.At.AddHours(7).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture)}).");
        var verified = verifiedKeys.Contains(a.Key);
        return new(a.Key, a.Code, a.Title, a.Circular, a.Note, a.People, verified, UseLabel(verified), sections, reconcile, data.Issues, hash);
    }

    private static TaxAppendixSection Section(TaxAppendixDefinition a, TaxAppendixPart s, Data data)
    {
        if (s.Indicators is not null)
        {
            var (values, _) = TaxFormEvaluator.Evaluate(TaxAppendixCatalog.AsForm(a, s), data.Lines.ToDictionary(x => x.Key, x => x.Value.Value ?? (x.Value.Note.StartsWith(Merged, StringComparison.Ordinal) ? 0m : null)), new Dictionary<string, decimal>());
            return new(s.Title, null, [], [], new Dictionary<string, decimal?>(), s.Indicators.Select((i, n) =>
            {
                var source = i.Source is null ? null : data.Lines.GetValueOrDefault(i.Source);
                var blank = i.Source is not null && source?.Value is null;
                return new TaxAppendixLine(i.Code, i.Label, blank ? null : values[n].Amount, string.Join(" ", new[] { i.Note, source?.Note, blank ? null : values[n].Error }.Where(x => x is not null)) is { Length: > 0 } note ? note : null);
            }).ToList());
        }
        var rows = s.Source is null ? [] : data.Rows[s.Source].Select(r => (IReadOnlyDictionary<string, object?>)s.Columns!.ToDictionary(c => c.Code, c => c.Source is null ? null : r.GetValueOrDefault(c.Source))).ToList();
        // Cột chưa có nguồn thì tổng cũng để trống; bảng không có dòng nào vì chưa theo dõi thì không ghi tổng bằng 0.
        var totals = s.Columns!.Where(c => c.Total is not null).ToDictionary(c => c.Total!, c => c.Source is null || s.Source is null ? null : (decimal?)rows.Sum(r => r[c.Code] is { } v ? Convert.ToDecimal(v, CultureInfo.InvariantCulture) : 0m));
        return new(s.Title, s.Blank, s.Columns!, rows, totals, []);
    }

    private static List<Dictionary<string, object?>> Numbered(IEnumerable<Dictionary<string, object?>> rows) => rows.Select((r, i) => { r["NO"] = i + 1; return r; }).ToList();

    // ---------------- 03-2: chuyển lỗ ----------------

    private async Task<Data> LossAsync(SessionContext ctx, int year)
    {
        var issues = new List<string>();
        var rows = new List<Dictionary<string, object?>>();
        foreach (var l in (await cit.WorksheetAsync(ctx, year)).Losses.OrderBy(l => l.LossYear))
        {
            var (before, used) = (l.Uses.Where(u => u.Year < year).Sum(u => u.Amount), l.Uses.Where(u => u.Year == year).Sum(u => u.Amount));
            if (!CitRules.CanUse(l.LossYear, year) || (l.Amount == before && used == 0)) continue;
            var left = l.Amount - before - used;
            var expires = CitRules.LastUseYear(l.LossYear) == year;
            if (expires && left > 0) issues.Add($"Lỗ năm {l.LossYear} còn {left.Vn()} đồng nhưng năm {year} là năm cuối được chuyển, nên không còn chuyển sang kỳ sau.");
            rows.Add(new() { ["YEAR"] = l.LossYear.ToString(CultureInfo.InvariantCulture), ["AMOUNT"] = l.Amount, ["BEFORE"] = before, ["USED"] = used, ["AFTER"] = expires ? 0m : left });
        }
        return new(new Dictionary<string, IReadOnlyList<Dictionary<string, object?>>> { ["LOSS"] = Numbered(rows) }, new Dictionary<string, TaxSourceValue>(), new Dictionary<string, decimal?>(), issues);
    }

    // ---------------- 03-1A: kết quả kinh doanh ----------------

    /// <summary>Mẫu gộp hai khoản vào một dòng: dòng còn lại để trống nhưng không chặn các dòng tổng.</summary>
    private const string Merged = "Mẫu báo cáo gộp";

    private async Task<Data> ResultAsync(SessionContext ctx, TaxAppendixDefinition a, int year)
    {
        var issues = new List<string>();
        var sources = new Dictionary<string, TaxSourceValue>(StringComparer.Ordinal);
        var (run, set, why) = await cit.IncomeStatementAsync(ctx, year);
        if (run is null) issues.Add(why);
        TaxSourceValue From(Indicator indicator)
        {
            if (run is null) return new(null, why);
            if (StatementSet.Code(set!.IncomeForm, indicator) is not { } code) return new(null, indicator == Indicator.SellingCost ? $"{Merged} chi phí bán hàng vào chi phí quản lý kinh doanh ở [15]; tách tay." : $"Mẫu {set.IncomeForm} không có dòng này.");
            var line = run.Lines.FirstOrDefault(l => l.Code == code);
            return line is { Value: { } v, Error: null } ? new(v, $"Mã số {code}, {why}.") : new(null, $"Chưa tính được mã số {code} của {why}{(line?.Error is { } e ? $": {e}" : "")}.");
        }
        foreach (var (key, indicator) in new[] { ("SALES", Indicator.Sales), ("DEDUCTIONS", Indicator.SalesDeductions), ("FINANCIAL_INCOME", Indicator.FinancialIncome), ("COST_OF_SALES", Indicator.CostOfSales), ("SELLING", Indicator.SellingCost),
                     ("ADMIN", Indicator.AdminCost), ("FINANCIAL_COST", Indicator.FinancialCost), ("INTEREST", Indicator.Interest), ("OTHER_INCOME", Indicator.OtherIncome), ("OTHER_COST", Indicator.OtherCost) })
            sources["B02." + key] = From(indicator);
        if (run is not null && StatementSet.Code(set!.IncomeForm, Indicator.InvestmentProperty) is not null && From(Indicator.InvestmentProperty).Value is { } property && property != 0)
            issues.Add($"Báo cáo có {property.Vn()} đồng lãi, lỗ bất động sản đầu tư; phụ lục 03-1A không có dòng riêng nên [22] sẽ lệch [A1] đúng số này, phải phân bổ tay.");

        string[] roles = ["SALES_TRADE_DISCOUNT", "SALES_DISCOUNT", "SALES_RETURNS"];
        var mapped = await db.AccountRoleMappings.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && (roles.Contains(r.RoleCode) || r.RoleCode == "SALES_REVENUE")).ToDictionaryAsync(r => r.RoleCode, r => r.AccountId);
        foreach (var role in roles)
        {
            if (!mapped.TryGetValue(role, out var account)) { sources["ROLE." + role] = new(null, "Chưa khai tài khoản ở Hạch toán tự động; điền tay."); continue; }
            if (mapped.Any(m => m.Key != role && m.Value == account)) { sources["ROLE." + role] = new(null, "Dùng chung tài khoản với khoản khác nên không tách được; điền tay."); continue; }
            sources["ROLE." + role] = new(await NetDebitAsync(ctx.CompanyId, account, year), "Phát sinh trong năm của tài khoản đã khai ở Hạch toán tự động, không gồm kết chuyển.");
        }
        var parts = roles.Select(r => sources["ROLE." + r].Value).ToList();
        if (sources["B02.DEDUCTIONS"].Value is { } total && parts.Sum(p => p ?? 0) != total) issues.Add($"Ba dòng chi tiết giảm trừ doanh thu cộng được {parts.Sum(p => p ?? 0).Vn()} đồng, khác [06] là {total.Vn()} đồng.");
        return new(new Dictionary<string, IReadOnlyList<Dictionary<string, object?>>>(), sources, new Dictionary<string, decimal?>(), issues);
    }

    private async Task<decimal> NetDebitAsync(Guid companyId, Guid account, int year)
    {
        var (first, last) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        // Đảo của bút toán kết chuyển cũng là kết chuyển, như ở báo cáo tài chính.
        var rows = await (from l in db.JournalLines
                          join e in db.JournalEntries on l.JournalEntryId equals e.Id
                          join v in db.Vouchers on e.VoucherId equals v.Id
                          join o in db.Vouchers on v.ReversesVoucherId equals (Guid?)o.Id into os
                          from o in os.DefaultIfEmpty()
                          where l.CompanyId == companyId && l.AccountId == account && l.PostingDate >= first && l.PostingDate <= last && e.VoucherType != VoucherTypes.Closing && (o == null || o.VoucherType != VoucherTypes.Closing)
                          select new { l.Side, l.Amount }).AsNoTracking().ToListAsync();
        return rows.Sum(r => r.Side == Side.Debit ? r.Amount : -r.Amount);
    }

    // ---------------- 05-1, 05-2, 05-3: từng người ----------------

    private async Task<Data> PeopleAsync(SessionContext ctx, TaxAppendixDefinition a, int year)
    {
        var x = await pit.ListsForAppendixAsync(ctx, year);
        var issues = new List<string>(x.Issues);
        if (!x.HasParameters) issues.Add($"Chưa có biểu thuế và mức giảm trừ của năm {year}.");
        if (x.WithoutProfile.Count > 0) issues.Add($"Chưa có hồ sơ thuế (cư trú, hợp đồng) nên chưa xếp được vào bảng nào: {string.Join(", ", x.WithoutProfile)}.");
        Dictionary<string, object?> Row(PitListPerson p) => new()
        {
            ["NAME"] = p.Name, ["TAX_CODE"] = p.TaxCode, ["AUTHORIZES"] = p.Authorizes, ["NON_RESIDENT"] = !p.Resident, ["INCOME"] = p.Income, ["PRIOR_INCOME"] = p.PriorIncome, ["EXEMPT"] = p.Exempt, ["DEPENDANTS"] = p.Dependants,
            ["DEDUCTION"] = p.Deduction, ["INSURANCE"] = p.Insurance, ["PRIOR_INSURANCE"] = p.PriorInsurance, ["CHARITY"] = p.Charity, ["PENSION"] = p.Pension, ["TAXABLE"] = p.Taxable, ["WITHHELD"] = p.Withheld, ["PRIOR_TAX"] = p.PriorTax, ["DUE"] = p.Due,
            ["OVER"] = p.Difference is { } over ? Math.Max(0m, -over) : null, ["UNDER"] = p.Difference is { } under ? Math.Max(0m, under) : null, ["SMALL"] = p.Small,
        };
        List<Dictionary<string, object?>> Rows(Func<PitListPerson, bool> which) => Numbered(x.People.Where(which).Select(Row));
        var rows = new Dictionary<string, IReadOnlyList<Dictionary<string, object?>>>(StringComparer.Ordinal)
        {
            ["PROGRESSIVE"] = Rows(p => p.Progressive), ["FLAT"] = Rows(p => !p.Progressive), ["TRANSFERRED"] = Rows(p => p.Progressive && (p.PriorIncome != 0 || p.PriorTax != 0)), ["EXEMPTED"] = Rows(p => p.Progressive && p.Exempt != 0),
            ["DEPENDANTS"] = Numbered(x.Dependants.Select(d => new Dictionary<string, object?>
            {
                ["NAME"] = d.Name, ["TAX_CODE"] = d.TaxCode, ["DEPENDANT"] = d.Dependant, ["DEPENDANT_TAX_CODE"] = d.DependantTaxCode, ["RELATIONSHIP"] = d.Relationship,
                ["FROM_MONTH"] = d.From.ToString("MM/yyyy", CultureInfo.InvariantCulture), ["TO_MONTH"] = d.To.ToString("MM/yyyy", CultureInfo.InvariantCulture),
            })),
        };
        var used = a.Sections.Select(s => s.Source!).ToList();
        if (used.SelectMany(s => rows[s]).Where(r => r["TAX_CODE"] is null).Select(r => r["NAME"]).Distinct().Count() is var noCode and > 0) issues.Add($"{noCode} người chưa có mã số thuế: phải điền số giấy tờ.");
        if (used.Contains("DEPENDANTS") && x.Dependants.Count(d => d.DependantTaxCode is null) is var child and > 0) issues.Add($"{child} người phụ thuộc chưa có mã số thuế: phải điền loại và số giấy tờ.");
        var blank = a.Sections.SelectMany(s => s.Columns!).Where(c => c is { Source: null, Kind: "money" }).Select(c => $"[{c.Code}]").ToList();
        if (blank.Count > 0) issues.Add($"Phần mềm chưa theo dõi {string.Join(", ", blank)} nên để trống và tính như không phát sinh; có thì điền tay và tính lại thuế.");
        var auth = x.People.Where(p => p.Authorizes).ToList();
        var measures = new Dictionary<string, decimal?>(StringComparer.Ordinal);
        if (x.WithoutProfile.Count == 0 && x.HasParameters)
        {
            measures["AUTH.PEOPLE"] = auth.Count; measures["AUTH.WITHHELD"] = auth.Sum(p => p.Withheld); measures["AUTH.PRIOR"] = auth.Sum(p => p.PriorTax); measures["AUTH.DUE"] = auth.Sum(p => p.Due ?? 0);
            measures["AUTH.SMALL"] = auth.Where(p => p.Small).Sum(p => p.Difference ?? 0);
            measures["ALL.INCOME"] = x.People.Sum(p => p.Income - p.PriorIncome); measures["ALL.WITHHELD"] = x.People.Sum(p => p.Withheld - p.PriorTax);
        }
        return new(rows, new Dictionary<string, TaxSourceValue>(), measures, issues);
    }

    // ---------------- 03-3A: ưu đãi; 03-8: phân bổ ----------------

    private async Task<Data> IncentiveAsync(SessionContext ctx, int year)
    {
        var all = await db.CitIncentives.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Year == year && x.VoidedAt == null).OrderBy(x => x.CreatedAt).ToListAsync();
        var issues = new List<string>();
        foreach (var x in all.Where(x => x.Revenue - x.Cost - x.ExemptIncome - x.LossOffset < 0)) issues.Add($"{x.UnitName}: chi phí, thu nhập miễn thuế và lỗ lớn hơn doanh thu nên thu nhập được ưu đãi tính bằng 0.");
        var rows = all.Select(x => new Dictionary<string, object?>
        {
            ["KIND"] = x.Kind, ["UNIT"] = x.UnitName, ["TAX_CODE"] = x.UnitTaxCode, ["AUTHORITY"] = x.TaxAuthority, ["CONDITION"] = x.Condition, ["PROJECT"] = x.ProjectName, ["PROJECT_CODE"] = x.ProjectCode, ["FIELD"] = x.Field, ["EXPANSION"] = x.ExpansionCriteria,
            ["RATE_YEARS"] = x.RateYears, ["RATE_FROM"] = x.RateFrom, ["RELIEF_YEARS"] = x.ReliefYears, ["RELIEF_FROM"] = x.ReliefFrom, ["REVENUE"] = x.Revenue, ["COST"] = x.Cost, ["EXEMPT_INCOME"] = x.ExemptIncome, ["LOSS"] = x.LossOffset,
            ["INCOME"] = x.TaxableIncome, ["RATE"] = x.IncentiveRate, ["STANDARD_TAX"] = x.StandardTax, ["INCENTIVE_TAX"] = x.IncentiveTax, ["SAVING"] = x.RateSaving, ["RELIEF"] = x.ReliefPercent is > 0 and < 100 ? x.ReliefPercent : null,
            ["EXEMPTED"] = x.Exempted, ["REDUCED"] = x.Reduced, ["TOTAL"] = x.TotalSaving,
        });
        var units = all.Where(x => x.OtherProvince).Select(x => new Dictionary<string, object?>
        {
            ["UNIT"] = x.UnitName, ["TAX_CODE"] = x.UnitTaxCode, ["PAYABLE"] = x.Payable, ["PRIOR"] = x.PriorOverpaid, ["PAID"] = x.PaidInYear, ["DIFFERENCE"] = x.Payable - x.PaidInYear, ["LEFT"] = x.Payable - x.PriorOverpaid - x.PaidInYear,
        });
        return new(new Dictionary<string, IReadOnlyList<Dictionary<string, object?>>> { ["INCENTIVE"] = Numbered(rows), ["INCENTIVE_UNIT"] = Numbered(units) }, new Dictionary<string, TaxSourceValue>(), new Dictionary<string, decimal?>(), issues);
    }

    /// <summary>Thuế của hoạt động sản xuất kinh doanh trừ phần của hoạt động được ưu đãi (khai riêng ở 03-3), chia theo tỷ lệ chi phí; phần lẻ do làm tròn dồn đủ vào tổng.</summary>
    private async Task<Data> AllocationAsync(SessionContext ctx, TaxDossierView d, int year)
    {
        var units = await db.CitAllocationUnits.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Year == year && x.VoidedAt == null).OrderBy(x => x.Kind).ThenBy(x => x.CreatedAt).ToListAsync();
        var special = (await db.CitIncentives.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.Year == year && x.VoidedAt == null).ToListAsync()).Sum(x => x.Payable);
        var issues = new List<string>();
        var tax = d.Lines.FirstOrDefault(l => l.Code == "E1") is { Error: null, Amount: { } e1 } ? e1 - special : (decimal?)null;
        var cost = units.Sum(u => u.Cost);
        if (tax is null) issues.Add("Chưa có [E1] của tờ khai nên chưa phân bổ được.");
        else if (tax < 0) { issues.Add($"Thuế của hoạt động được ưu đãi ({special.Vn()}) lớn hơn [E1]; kiểm tra lại dữ liệu ưu đãi."); tax = null; }
        if (cost == 0) { issues.Add("Tổng chi phí của các đơn vị bằng 0 nên chưa có tỷ lệ phân bổ."); tax = null; }
        if (units.Count(u => u.Kind == CitUnitKind.HeadOffice) != 1) issues.Add("Bảng phân bổ cần đúng một dòng cho tỉnh nơi đóng trụ sở chính.");
        if (special != 0) issues.Add($"Đã trừ {special.Vn()} đồng thuế của hoạt động được ưu đãi khỏi số phân bổ; chi phí khai ở đây cũng không được gồm chi phí của hoạt động đó.");
        var shares = tax is { } t ? ProductionCostService.Spread(t, units.Select(u => u.Cost).ToList(), 0) : null;
        var rows = units.Select((u, i) => new Dictionary<string, object?>
        {
            ["UNIT"] = u.Kind == CitUnitKind.HeadOffice ? $"Tỉnh nơi đóng trụ sở chính: {u.Name}" : u.Kind == CitUnitKind.Hydropower ? $"{u.Name} (nhà máy thủy điện nằm trên nhiều tỉnh)" : u.Name,
            ["TAX_CODE"] = u.TaxCode, ["WARD"] = u.Ward, ["PROVINCE"] = u.Province, ["AUTHORITY"] = u.TaxAuthority, ["COST"] = u.Cost, ["RATIO"] = cost == 0 ? null : Math.Round(u.Cost * 100m / cost, 4, MidpointRounding.AwayFromZero), ["TAX"] = shares?[i], ["PRIOR"] = u.PriorOverpaid, ["PAID"] = u.PaidInYear,
            ["DIFFERENCE"] = shares is null ? null : shares[i] - u.PaidInYear, ["LEFT"] = shares is null ? null : shares[i] - u.PriorOverpaid - u.PaidInYear,
        });
        if (units.Any(u => u.Kind == CitUnitKind.Hydropower)) issues.Add("Nhà máy thủy điện nằm trên nhiều tỉnh phải khai thêm phụ lục 03-8B; phần mềm chưa lập phụ lục này.");
        return new(new Dictionary<string, IReadOnlyList<Dictionary<string, object?>>> { ["ALLOCATION"] = Numbered(rows) }, new Dictionary<string, TaxSourceValue> { ["ALLOC.TAX"] = new(tax, "[E1] trừ thuế của hoạt động được ưu đãi."), ["ALLOC.COST"] = new(units.Count == 0 ? null : cost, "Cộng chi phí các đơn vị đã khai.") },
            new Dictionary<string, decimal?>(), issues);
    }
}
