using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Hak.Application.Common;
using Hak.Application.Reports;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

/// <summary><see cref="CanOpen"/> false: bảng kê theo từng người cần quyền xem thông tin nhạy cảm.</summary>
public sealed record TaxAppendixRow(string Key, string Code, string Title, bool People, bool CanOpen, bool Verified);
public sealed record TaxAppendixLine(string Code, string Label, decimal? Amount, string? Note);
/// <summary>Ô null = chưa có số (khác với 0). Dòng tra theo mã cột.</summary>
public sealed record TaxAppendixSection(string Title, string? Blank, IReadOnlyList<TaxAppendixColumn> Columns, IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, IReadOnlyDictionary<string, decimal?> Totals, IReadOnlyList<TaxAppendixLine> Lines);
public sealed record TaxAppendixReconcile(string Label, string FormCodes, decimal? Appendix, decimal? Form, decimal? Difference, bool Matched);
public sealed record TaxAppendixView(string Key, string Code, string Title, string Circular, string? Note, bool People, bool Verified, string UseLabel, IReadOnlyList<TaxAppendixSection> Sections, IReadOnlyList<TaxAppendixReconcile> Reconcile,
    IReadOnlyList<string> Issues, string Hash);
public sealed record TaxAppendixXmlLine(string Row, string Code, string Label, decimal? Draft, decimal? File, decimal Difference);
public sealed record TaxAppendixXmlCompare(string Code, string FileName, int DraftRows, int FileRows, IReadOnlyList<TaxAppendixXmlLine> Differences, IReadOnlyList<string> Warnings);
public sealed record TaxFullXmlCompare(TaxXmlCompare Main, IReadOnlyList<TaxAppendixXmlCompare> Appendices);
public sealed record TaxDraftXml(string FileName, string Xml);

/// <summary>
/// Phụ lục của hồ sơ quyết toán: 03-1A, 03-2 của 03/TNDN; bảng kê 05-1, 05-2, 05-3 của 05/QTT-TNCN. Số luôn tính lại từ sổ và hồ sơ người lao động lúc mở, rồi so với số ĐANG LƯU của tờ khai;
/// mỗi lần xuất ghi dấu vân tay để biết phụ lục đã xuất còn đúng với số hiện nay không.
/// </summary>
public sealed partial class TaxAppendixService(HakDbContext db, IClock clock, TaxDossierService dossiers, PitService pit, CitService cit)
{
    private sealed record Data(IReadOnlyDictionary<string, IReadOnlyList<Dictionary<string, object?>>> Rows, IReadOnlyDictionary<string, TaxSourceValue> Lines, IReadOnlyDictionary<string, decimal?> Measures, List<string> Issues);

    public async Task<IReadOnlyList<TaxAppendixRow>> ListAsync(SessionContext ctx, Guid dossierId)
    {
        var d = await dossiers.GetAsync(ctx, dossierId);
        var all = TaxAppendixCatalog.Of(d.Head.FormKey);
        var verified = await dossiers.VerifiedAsync(ctx.CompanyId, all.Select(a => a.Key).ToList());
        return all.Select(a => new TaxAppendixRow(a.Key, a.Code, a.Title, a.People, !a.People || ctx.Permissions.Contains(Permissions.SensitiveView), verified.Contains(a.Key))).ToList();
    }

    public async Task<TaxAppendixView> GetAsync(SessionContext ctx, Guid dossierId, string key) => await BuildAsync(ctx, await dossiers.GetAsync(ctx, dossierId), key);

    /// <summary>Xuất ra ngoài: ghi mã phụ lục và dấu vân tay vào nhật ký hồ sơ, không ghi tên hay số của từng người.</summary>
    public async Task<TaxAppendixView> ExportAsync(SessionContext ctx, Guid dossierId, string key)
    {
        var v = await GetAsync(ctx, dossierId, key);
        await dossiers.LogAppendixAsync(ctx, dossierId, v.Code, v.Hash);
        return v;
    }

    private async Task<TaxAppendixView> BuildAsync(SessionContext ctx, TaxDossierView d, string key)
    {
        var a = TaxAppendixCatalog.Of(d.Head.FormKey).FirstOrDefault(x => x.Key == key) ?? throw new DomainException(ErrorCodes.NotFound, $"Mẫu {d.Head.FormCode} của {d.Head.Circular} không có phụ lục này.");
        if (a.People) ctx.Require(Permissions.SensitiveView);
        if (d.Head.UnitScope != "") throw new DomainException(ErrorCodes.ValidationFailed, $"Sổ chưa tách số liệu của đơn vị {d.Head.UnitScope} nên chưa lập được phụ lục riêng.");
        var year = d.Head.PeriodFrom.Year;
        var data = a.People ? await PeopleAsync(ctx, a, year) : a.Sections.Any(s => s.Indicators is not null) ? await ResultAsync(ctx, a, year) : await LossAsync(ctx, year);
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
        var verified = (await dossiers.VerifiedAsync(ctx.CompanyId, [a.Key])).Count > 0;
        return new(a.Key, a.Code, a.Title, a.Circular, a.Note, a.People, verified, verified ? "Mẫu phụ lục đã được kế toán trưởng đối chiếu. Phần mềm không ký, không gửi hồ sơ." : TaxDossierService.DraftLabel, sections, reconcile, data.Issues, hash);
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
        var x = await pit.ListsAsync(ctx, year);
        var issues = new List<string>(x.Issues);
        if (!x.HasParameters) issues.Add($"Chưa có biểu thuế và mức giảm trừ của năm {year}.");
        if (x.WithoutProfile.Count > 0) issues.Add($"Chưa có hồ sơ thuế (cư trú, hợp đồng) nên chưa xếp được vào bảng nào: {string.Join(", ", x.WithoutProfile)}.");
        Dictionary<string, object?> Row(PitListPerson p) => new()
        {
            ["NAME"] = p.Name, ["TAX_CODE"] = p.TaxCode, ["AUTHORIZES"] = p.Authorizes, ["NON_RESIDENT"] = !p.Resident, ["INCOME"] = p.Income, ["PRIOR_INCOME"] = p.PriorIncome, ["EXEMPT"] = p.Exempt, ["DEPENDANTS"] = p.Dependants,
            ["DEDUCTION"] = p.Deduction, ["INSURANCE"] = p.Insurance, ["PRIOR_INSURANCE"] = p.PriorInsurance, ["TAXABLE"] = p.Taxable, ["WITHHELD"] = p.Withheld, ["PRIOR_TAX"] = p.PriorTax, ["DUE"] = p.Due,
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

    // ---------------- XML ----------------

    [GeneratedRegex(@"(\d{2})[_-](\d)([A-Z]?)(?![A-Z0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex AppendixCode();

    /// <summary>"PL03_2A_TNDN" trong tệp ứng với phụ lục 03-2/TNDN: HTKK thêm chữ A mà mẫu in không có.</summary>
    private static bool Same(string code, string tag)
    {
        var (a, b) = (AppendixCode().Match(code), AppendixCode().Match(tag));
        return a.Success && b.Success && a.Groups[1].Value == b.Groups[1].Value && a.Groups[2].Value == b.Groups[2].Value && (a.Groups[3].Length == 0 || a.Groups[3].Value.Equals(b.Groups[3].Value, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>So tờ khai chính và từng phụ lục với tệp XML. Bảng kê theo người chỉ so khi có quyền xem thông tin nhạy cảm.</summary>
    public async Task<TaxFullXmlCompare> CompareXmlAsync(SessionContext ctx, Guid dossierId, string xml)
    {
        var main = await dossiers.CompareXmlAsync(ctx, dossierId, xml);
        var file = TaxXmlReader.Read(xml);
        if (file.Appendices.Count == 0) return new(main, []);
        var d = await dossiers.GetAsync(ctx, dossierId);
        var warnings = new List<string>(main.Warnings);
        var result = new List<TaxAppendixXmlCompare>();
        foreach (var x in file.Appendices)
        {
            if (TaxAppendixCatalog.Of(d.Head.FormKey).FirstOrDefault(a => Same(a.Code, x.Name)) is not { } a) warnings.Add($"Phụ lục {x.Name} trong tệp chưa so được: phần mềm không có mẫu này.");
            else if (d.Head.UnitScope != "") warnings.Add($"Phụ lục {a.Code} trong tệp chưa so: hồ sơ của đơn vị khai riêng không có phụ lục tính từ sổ.");
            else if (a.People && !ctx.Permissions.Contains(Permissions.SensitiveView)) warnings.Add($"Phụ lục {a.Code} trong tệp chưa so: cần quyền xem thông tin của từng người.");
            else result.Add(Compare(a, await BuildAsync(ctx, d, a.Key), x));
        }
        return new(main with { Warnings = warnings }, result);
    }

    private static string RowKey(TaxAppendixDefinition a, TaxAppendixSection s, Func<string, string?> cell)
    {
        string? By(string source) => s.Columns.FirstOrDefault(c => c.Source == source) is { } c ? cell(c.Code) is { Length: > 0 } v ? v.Trim() : null : null;
        return string.Join(" / ", new[] { By("YEAR") ?? By("TAX_CODE") ?? By("NAME"), By("DEPENDANT_TAX_CODE") ?? By("DEPENDANT") }.Where(x => x is not null));
    }

    private static TaxAppendixXmlCompare Compare(TaxAppendixDefinition a, TaxAppendixView v, TaxXmlAppendix x)
    {
        var differences = new List<TaxAppendixXmlLine>();
        var warnings = new List<string>();
        void Check(string row, string code, string label, decimal? draft, decimal? file) { if ((draft ?? 0) != (file ?? 0)) differences.Add(new(row, code, label, draft, file, (file ?? 0) - (draft ?? 0))); }
        foreach (var l in v.Sections.SelectMany(s => s.Lines)) Check("", l.Code, l.Label, l.Amount, x.Values.TryGetValue(l.Code, out var f) ? f : null);
        foreach (var s in v.Sections)
            foreach (var c in s.Columns.Where(c => c.Total is not null))
                if (x.Values.TryGetValue(c.Total!, out var f)) Check("Tổng", c.Total!, c.Label, s.Totals[c.Total!], f);
        var pending = x.Rows.ToList();
        foreach (var s in v.Sections.Where(s => s.Columns.Count > 0))
        {
            var codes = s.Columns.Select(c => TaxCodes.Normalize(c.Code)).ToHashSet(StringComparer.Ordinal);
            // Mỗi phần của bảng kê dùng bộ mã cột riêng; riêng 03-2 hai phần cùng cột thì tệp không cho biết dòng thuộc phần nào nên so với phần đầu.
            var mine = pending.Where(r => r.Keys.Count(codes.Contains) * 2 > r.Count).ToList();
            pending.RemoveAll(mine.Contains);
            var theirs = mine.GroupBy(r => RowKey(a, s, c => r.GetValueOrDefault(TaxCodes.Normalize(c)))).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            foreach (var g in s.Rows.GroupBy(r => RowKey(a, s, c => r[c]?.ToString())))
            {
                if (!theirs.Remove(g.Key, out var match)) { warnings.Add($"Tệp không có dòng {g.Key}."); continue; }
                if (match.Count != 1 || g.Count() != 1) { warnings.Add($"Dòng {g.Key} xuất hiện nhiều lần nên không so từng ô."); continue; }
                foreach (var c in s.Columns.Where(c => c is { Kind: "money" } or { Kind: "count", Source: not "NO" }))
                {
                    var text = match[0].GetValueOrDefault(TaxCodes.Normalize(c.Code));
                    decimal? file = text is not null && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : null;
                    Check(g.Key, c.Code, c.Label, g.First()[c.Code] is { } own ? Convert.ToDecimal(own, CultureInfo.InvariantCulture) : null, file);
                }
            }
            foreach (var k in theirs.Keys) warnings.Add($"Dòng {(k == "" ? "không có mã số thuế và tên" : k)} chỉ có trong tệp.");
        }
        if (pending.Count > 0) warnings.Add($"{pending.Count} dòng trong tệp dùng tên thẻ khác mã cột của mẫu nên chưa so được.");
        var draftRows = v.Sections.Sum(s => s.Rows.Count);
        if (x.Rows.Count == 0 && draftRows > 0) warnings.Add("Không nhận ra dòng bảng kê nào trong tệp.");
        return new(a.Code, x.Name, draftRows, x.Rows.Count, differences, warnings);
    }

    /// <summary>
    /// Bản nháp XML để lưu và đối chiếu lại bằng chính phần mềm. KHÔNG theo lược đồ của cơ quan thuế (chưa có lược đồ chính thức) nên cổng thuế không nhận;
    /// thẻ gốc và lời ghi chú nói rõ không dùng để nộp. Người không có quyền xem thông tin nhạy cảm nhận tệp không có bảng kê theo người.
    /// </summary>
    public async Task<TaxDraftXml> ExportXmlAsync(SessionContext ctx, Guid dossierId)
    {
        ctx.RequireAny(Permissions.TaxExport, Permissions.ConfigManage);
        ctx.Require(Permissions.DataExport);
        var d = await dossiers.GetAsync(ctx, dossierId);
        var taxCode = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.TaxCode).FirstAsync();
        static string? Text(object? v) => v switch { null => null, bool b => b ? "true" : "false", decimal m => m.ToString("0.####", CultureInfo.InvariantCulture), _ => Convert.ToString(v, CultureInfo.InvariantCulture) };
        XElement? Cell(string code, object? v) => Text(v) is { } t ? new XElement("ct" + code, t) : null;
        var attached = new XElement("PLuc");
        if (d.Head.UnitScope == "")
            foreach (var a in TaxAppendixCatalog.Of(d.Head.FormKey).Where(a => !a.People || ctx.Permissions.Contains(Permissions.SensitiveView)))
            {
                var v = await BuildAsync(ctx, d, a.Key);
                attached.Add(new XElement("PL" + Regex.Replace(a.Code, "[^A-Za-z0-9]+", "_"),
                    v.Sections.Where(s => s.Rows.Count > 0).Select(s => new XElement("BangKe", s.Rows.Select(r => new XElement("Dong", r.Select(c => Cell(c.Key, c.Value)))))),
                    v.Sections.SelectMany(s => s.Totals).Select(t => Cell(t.Key, t.Value)), v.Sections.SelectMany(s => s.Lines).Select(l => Cell(l.Code, l.Amount))));
            }
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), new XComment($" {TaxDossierService.DraftLabel}. Tệp do phần mềm kế toán tạo để đối chiếu, không dùng để nộp; không theo lược đồ của cơ quan thuế. "),
            new XElement("BanNhapDoiChieu", new XAttribute("mau", d.Head.FormKey), new XAttribute("lapLuc", clock.UtcNow.AddHours(7).ToString("yyyy-MM-ddTHH:mm:ss+07:00", CultureInfo.InvariantCulture)),
                new XElement("mst", taxCode ?? ""), new XElement("kyKKhai", $"{d.Head.PeriodFrom:yyyy-MM-dd}/{d.Head.PeriodTo:yyyy-MM-dd}"), new XElement("CTieuTKhaiChinh", d.Lines.Select(l => Cell(l.Code, l.Amount))), attached));
        await dossiers.LogAppendixAsync(ctx, dossierId, "XML nháp", TaxFormCatalog.Sha(doc.ToString()));
        return new($"Nhap_doi_chieu_{Regex.Replace(d.Head.FormCode, "[^A-Za-z0-9]+", "_")}_{d.Head.PeriodFrom:yyyyMMdd}.xml", doc.Declaration + "\n" + doc);
    }
}
