using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Settlement;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

public sealed record PitProfileInput(Guid EmployeeId, DateOnly EffectiveFrom, DateOnly? EffectiveTo, bool Resident, bool HasContract, bool AuthorizesSettlement, string? TaxCode = null, string? Note = null);
public sealed record PitDependantInput(Guid EmployeeId, string FullName, string Relationship, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? TaxCode = null, string? Evidence = null);
public sealed record PitIncomeInput(Guid EmployeeId, PitIncomeKind Kind, DateOnly PaidDate, decimal Amount, decimal Insurance, decimal TaxWithheld, string Description, string? LegalBasis = null, Guid? SheetId = null);
/// <summary>Số của một người trong kỳ, theo tiền thực trả. <see cref="Base"/> null khi chưa có bảng tham số của năm.</summary>
public sealed record PitPersonRow(Guid EmployeeId, string Code, string Name, bool? Resident, bool HasContract, decimal Income, decimal Exempt, decimal Insurance, decimal TaxWithheld, decimal? Base, decimal UnpaidIncome, decimal Charity = 0, decimal Pension = 0);
public sealed record PitYearRow(Guid EmployeeId, string Code, string Name, decimal Income, decimal PriorIncome, decimal Insurance, int SelfMonths, int DependantMonths, decimal Deduction, decimal TaxableIncome, decimal TaxDue,
    decimal Withheld, decimal PriorWithheld, decimal Difference, bool SmallExempt, decimal Charity = 0, decimal Pension = 0);
public sealed record PitPeriod(DateOnly From, DateOnly To, IReadOnlyList<PitPersonRow> People, IReadOnlyList<string> Issues);
/// <summary>Một người trên bảng kê quyết toán năm. <see cref="Income"/>, <see cref="Insurance"/>, <see cref="Withheld"/> gồm cả số ở tổ chức cũ; ba số quyết toán null khi người đó tự quyết toán.</summary>
public sealed record PitListPerson(string Code, string Name, string? TaxCode, bool Resident, bool Progressive, bool Authorizes, decimal Income, decimal PriorIncome, decimal Exempt, int Dependants, decimal Deduction,
    decimal Insurance, decimal PriorInsurance, decimal Taxable, decimal Withheld, decimal PriorTax, decimal? Due, decimal? Difference, bool Small, decimal Charity = 0, decimal Pension = 0);
public sealed record PitListDependant(string Name, string? TaxCode, string Dependant, string? DependantTaxCode, string Relationship, DateOnly From, DateOnly To);
public sealed record PitLists(IReadOnlyList<PitListPerson> People, IReadOnlyList<PitListDependant> Dependants, IReadOnlyList<string> WithoutProfile, bool HasParameters, IReadOnlyList<string> Issues);
public sealed record PitYear(int Year, string? ParametersKey, IReadOnlyList<PitYearRow> People, IReadOnlyList<string> Issues);

/// <summary>
/// Thuế TNCN tiền lương, tiền công theo ngày TRẢ thu nhập: lấy bảng lương đã ghi sổ, phần đã trả của từng người theo phân bổ thanh toán, và các khoản trả ngoài bảng lương.
/// Một bảng lương trả nhiều đợt không khấu trừ hai lần; lương chưa trả chưa vào kỳ. Xem theo từng người cần quyền sensitive.view.
/// </summary>
public sealed class PitService(HakDbContext db, AuditService audit, IClock clock)
{
    private sealed record Chunk(Guid EmployeeId, DateOnly Month, decimal Income, decimal Exempt, decimal Insurance, decimal Tax);
    private sealed record Raw(List<Chunk> Chunks, Dictionary<Guid, decimal> Unpaid, List<PitProfile> Profiles, List<PitDependant> Dependants, List<PitIncomeItem> Prior, List<PitIncomeItem> Reliefs, Dictionary<Guid, (string Code, string Name)> Names, List<string> Issues);

    public async Task<PitPeriod> PeriodAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.SensitiveView);
        var raw = await LoadAsync(ctx, from, to);
        return new PitPeriod(from, to, People(raw, to), raw.Issues);
    }

    public async Task<PitYear> YearAsync(SessionContext ctx, int year)
    {
        ctx.Require(Permissions.SensitiveView);
        TaxText.Year(year);
        var raw = await LoadAsync(ctx, new(year, 1, 1), new(year, 12, 31));
        var p = TaxFormCatalog.PitFor(year);
        if (p is null) raw.Issues.Add($"Chưa có biểu thuế và mức giảm trừ của năm {year}.");
        return new PitYear(year, p?.Key, p is null ? [] : Settle(raw, p, year), raw.Issues);
    }

    /// <summary>Số của từng người cho các bảng kê 05-1, 05-2, 05-3. Người cư trú có hợp đồng (hoặc đã ủy quyền) theo biểu lũy tiến, còn lại theo thuế suất toàn phần.</summary>
    public async Task<PitLists> ListsAsync(SessionContext ctx, int year)
    {
        ctx.Require(Permissions.SensitiveView);
        return await ListsForAppendixAsync(ctx, year);
    }

    /// <summary>Không kiểm quyền xem từng người: dùng khi chụp phụ lục lúc duyệt hồ sơ (người duyệt không thấy nội dung) hoặc sau khi nơi gọi đã kiểm.</summary>
    internal async Task<PitLists> ListsForAppendixAsync(SessionContext ctx, int year)
    {
        TaxText.Year(year);
        var (first, end) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var raw = await LoadAsync(ctx, first, end);
        var p = TaxFormCatalog.PitFor(year);
        var settled = p is null ? [] : Settle(raw, p, year).ToDictionary(r => r.EmployeeId);
        var (people, dependants, missing) = (new List<PitListPerson>(), new List<PitListDependant>(), new List<string>());
        foreach (var r in People(raw, end))
        {
            if (ProfileAt(raw, r.EmployeeId, end) is not { } profile) { missing.Add(r.Code); continue; }
            var s = settled.GetValueOrDefault(r.EmployeeId);
            var progressive = profile.Resident && (profile.HasContract || s is not null);
            var own = raw.Dependants.Where(d => d.EmployeeId == r.EmployeeId).ToList();
            if (!progressive || p is null) { people.Add(new(r.Code, r.Name, profile.TaxCode, profile.Resident, progressive, s is not null, r.Income, 0, r.Exempt, 0, 0, r.Insurance, 0, 0, r.TaxWithheld, 0, null, null, false)); continue; }
            var prior = s is null ? [] : raw.Prior.Where(i => i.EmployeeId == r.EmployeeId).ToList();
            // Tự quyết toán: đơn vị chỉ biết phần giảm trừ đã tính ở các tháng có trả thu nhập.
            var months = raw.Chunks.Where(c => c.EmployeeId == r.EmployeeId && c.Income != 0).Select(c => c.Month).Distinct().ToList();
            var deduction = s?.Deduction ?? months.Sum(m => p.SelfDeduction + own.Count(d => d.EffectiveFrom <= m.AddMonths(1).AddDays(-1) && (d.EffectiveTo is null || d.EffectiveTo >= m)) * p.DependantDeduction);
            var (income, insurance) = (r.Income + prior.Sum(i => i.Amount), r.Insurance + prior.Sum(i => i.Insurance));
            var (charity, pension) = Relief(raw, p, r.EmployeeId, first, end);
            people.Add(new(r.Code, r.Name, profile.TaxCode, true, true, s is not null, income, prior.Sum(i => i.Amount), r.Exempt, own.Select(d => d.TaxCode ?? d.FullName).Distinct().Count(), deduction, insurance, prior.Sum(i => i.Insurance),
                Math.Max(0m, income - insurance - deduction - charity - pension), r.TaxWithheld + prior.Sum(i => i.TaxWithheld), prior.Sum(i => i.TaxWithheld), s?.TaxDue, s?.Difference, s?.SmallExempt ?? false, charity, pension));
            dependants.AddRange(own.OrderBy(d => d.EffectiveFrom).ThenBy(d => d.FullName, StringComparer.Ordinal)
                .Select(d => new PitListDependant(r.Name, profile.TaxCode, d.FullName, d.TaxCode, d.Relationship, d.EffectiveFrom < first ? first : d.EffectiveFrom, d.EffectiveTo is { } to && to < end ? to : end)));
        }
        return new(people, dependants, missing, p is not null, raw.Issues);
    }

    /// <summary>Số tổng cho tờ khai (không có tên người). Thiếu hồ sơ cư trú của ai đó thì các chỉ tiêu tách cư trú để trống.</summary>
    public async Task<Dictionary<string, TaxSourceValue>> SourcesAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var raw = await LoadAsync(ctx, from, to);
        var people = People(raw, to);
        var d = new Dictionary<string, TaxSourceValue>();
        var unknown = people.Count(p => p.Resident is null);
        var unpaid = raw.Unpaid.Count(u => u.Value > 0);
        var basis = "Theo tiền thực trả trong kỳ." + (unpaid > 0 ? $" Còn lương chưa trả của {unpaid} người, chưa vào kỳ này." : "") + (raw.Issues.Count > 0 ? " " + string.Join(" ", raw.Issues) : "");
        d["PIT.PEOPLE"] = new(people.Count, basis);
        d["PIT.EXEMPT"] = new(people.Sum(p => p.Exempt), "Phần miễn thuế đã khai cho từng bảng lương.");
        d["PIT.CHARITY"] = new(people.Sum(p => p.Charity), "Đóng góp từ thiện, nhân đạo, khuyến học của cá nhân cư trú có hợp đồng, theo ngày đóng góp trong kỳ.");
        d["PIT.PENSION"] = new(people.Sum(p => p.Pension), "Hưu trí tự nguyện được trừ, đã áp mức tối đa mỗi tháng.");
        void Split(string key, Func<PitPersonRow, bool> resident, Func<IEnumerable<PitPersonRow>, decimal?> value)
            => d[key] = unknown > 0 ? new(null, $"{unknown} người chưa có hồ sơ thuế (cư trú, hợp đồng) nên chưa chia được.") : new(value(people.Where(resident)), basis);
        Split("PIT.PEOPLE.CONTRACT", p => p is { Resident: true, HasContract: true }, x => x.Count());
        foreach (var (suffix, want) in new[] { ("R", true), ("N", false) })
        {
            Split("PIT.WITHHELD.PEOPLE." + suffix, p => p.Resident == want, x => x.Count(p => p.TaxWithheld > 0));
            Split("PIT.INCOME." + suffix, p => p.Resident == want, x => x.Sum(p => p.Income));
            Split("PIT.SUBJECT." + suffix, p => p.Resident == want, x => x.Where(p => p.TaxWithheld > 0).Sum(p => p.Income));
            Split("PIT.TAX." + suffix, p => p.Resident == want, x => x.Sum(p => p.TaxWithheld));
            Split("PIT.BASE." + suffix, p => p.Resident == want, x => { var s = x.Where(p => p.TaxWithheld > 0).ToList(); return s.Any(p => p.Base is null) ? null : s.Sum(p => p.Base!.Value); });
        }
        if (from.AddYears(1).AddDays(-1) != to) return d;
        var parameters = TaxFormCatalog.PitFor(from.Year);
        var settled = parameters is null ? null : Settle(raw, parameters, from.Year);
        void Auth(string key, Func<IReadOnlyList<PitYearRow>, decimal> value) => d[key] = settled is null ? new(null, $"Chưa có biểu thuế của năm {from.Year}.") : new(value(settled), "Cá nhân cư trú ủy quyền quyết toán; giảm trừ bản thân đủ 12 tháng.");
        Auth("PIT.AUTH.PEOPLE", s => s.Count);
        Auth("PIT.AUTH.WITHHELD", s => s.Sum(r => r.Withheld + r.PriorWithheld));
        Auth("PIT.AUTH.PRIOR", s => s.Sum(r => r.PriorWithheld));
        Auth("PIT.AUTH.DUE", s => s.Sum(r => r.TaxDue));
        Auth("PIT.AUTH.CHARITY", s => s.Sum(r => r.Charity));
        Auth("PIT.AUTH.PENSION", s => s.Sum(r => r.Pension));
        Auth("PIT.AUTH.SMALL", s => s.Where(r => r.SmallExempt).Sum(r => r.Difference));
        return d;
    }

    // ---------------- Tính toán ----------------

    private async Task<Raw> LoadAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ không hợp lệ.");
        var lines = await (from l in db.PayrollSheetLines join s in db.PayrollSheets on l.SheetId equals s.Id join v in db.Vouchers on s.VoucherId equals v.Id
                           where s.CompanyId == ctx.CompanyId && v.Status == VoucherStatus.Posted && s.PostingDate <= to select new { Line = l, s.VoucherId, s.PostingDate }).AsNoTracking().ToListAsync();
        var vouchers = lines.Select(l => l.VoucherId).Distinct().ToList();
        // Dòng thực lĩnh đứng trước mọi dòng Có khác của cùng người (khấu trừ tạm ứng cũng ghi theo người nhưng không phải tiền đã trả lương).
        var payable = (await (from j in db.JournalLines join e in db.JournalEntries on j.JournalEntryId equals e.Id
                              where j.CompanyId == ctx.CompanyId && vouchers.Contains(e.VoucherId) && j.PartnerId != null && j.Side == Side.Credit select new { j.Id, j.LineNo, e.VoucherId, Partner = j.PartnerId!.Value }).AsNoTracking().ToListAsync())
            .GroupBy(x => (x.VoucherId, x.Partner)).Select(g => g.MinBy(x => x.LineNo)!).ToLookup(x => (x.VoucherId, x.Partner), x => x.Id);
        var lineIds = payable.SelectMany(g => g).ToList();
        var allocations = (await db.SettlementAllocations.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && lineIds.Contains(a.CreditLineId) && a.Origin != SettlementOrigins.Reversal && a.Origin != SettlementOrigins.Payroll && a.AllocationDate <= to)
            .Select(a => new { a.CreditLineId, a.Amount, a.AllocationDate, a.VoidedAt, a.VoidEffectiveDate }).ToListAsync()).ToLookup(a => a.CreditLineId);
        var items = await db.PitIncomeItems.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && i.VoidedAt == null).ToListAsync();
        var exempt = items.Where(i => i.Kind == PitIncomeKind.ExemptInSheet && i.SheetId != null).ToLookup(i => (i.SheetId!.Value, i.EmployeeId));
        var chunks = new List<Chunk>();
        var unpaid = new Dictionary<Guid, decimal>();
        var months = Enumerable.Range(0, (to.Year - from.Year) * 12 + to.Month - from.Month + 1).Select(i => new DateOnly(from.Year, from.Month, 1).AddMonths(i)).ToList();
        foreach (var x in lines)
        {
            var l = x.Line;
            var free = Math.Min(l.Gross, exempt[(l.SheetId, l.EmployeeId)].Sum(i => i.Amount));
            var taxable = l.Gross - free;
            var insurance = l.SocialInsurance + l.HealthInsurance + l.UnemploymentInsurance;
            var paid = payable[(x.VoucherId, l.EmployeeId)].SelectMany(id => allocations[id]).ToList();
            // Thực lĩnh bằng 0 (khấu trừ hết): coi là đã trả tại ngày ghi sổ bảng lương.
            decimal PaidThrough(DateOnly day) => l.Net <= 0 ? (x.PostingDate <= day ? 1m : 0m)
                : Math.Min(l.Net, paid.Where(a => a.AllocationDate <= day && (a.VoidedAt is null || a.VoidEffectiveDate > day)).Sum(a => a.Amount));
            foreach (var m in months)
            {
                var (first, last) = (m < from ? from : m, m.AddMonths(1).AddDays(-1) > to ? to : m.AddMonths(1).AddDays(-1));
                var (before, through) = (PaidThrough(first.AddDays(-1)), PaidThrough(last));
                if (before == through) continue;
                decimal P(decimal whole) => PitCalculator.Portion(whole, Math.Max(l.Net, 1m), before, through);
                chunks.Add(new(l.EmployeeId, m, P(taxable), P(free), P(insurance), P(l.PersonalIncomeTax)));
            }
            var rest = taxable - PitCalculator.Portion(taxable, Math.Max(l.Net, 1m), 0, PaidThrough(to));
            if (rest > 0) unpaid[l.EmployeeId] = unpaid.GetValueOrDefault(l.EmployeeId) + rest;
        }
        chunks.AddRange(items.Where(i => i.Kind == PitIncomeKind.Other && i.PaidDate >= from && i.PaidDate <= to).Select(i => new Chunk(i.EmployeeId, new DateOnly(i.PaidDate.Year, i.PaidDate.Month, 1), i.Amount, 0, i.Insurance, i.TaxWithheld)));
        var ids = chunks.Select(c => c.EmployeeId).Concat(unpaid.Keys).Distinct().ToList();
        var names = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => (p.Code, p.Name));
        var profiles = await db.PitProfiles.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.VoidedAt == null && p.EffectiveFrom <= to && (p.EffectiveTo == null || p.EffectiveTo >= from)).ToListAsync();
        var dependants = await db.PitDependants.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.VoidedAt == null && p.EffectiveFrom <= to && (p.EffectiveTo == null || p.EffectiveTo >= from)).ToListAsync();
        return new Raw(chunks, unpaid, profiles, dependants, items.Where(i => i.Kind == PitIncomeKind.PriorOrganisation && i.PaidDate >= from && i.PaidDate <= to).ToList(),
            items.Where(i => IsRelief(i.Kind) && i.PaidDate >= from && i.PaidDate <= to).ToList(), names, []);
    }

    public static bool IsRelief(PitIncomeKind kind) => kind is PitIncomeKind.Charity or PitIncomeKind.VoluntaryPension;

    /// <summary>Từ thiện và hưu trí tự nguyện được trừ của một người trong khoảng ngày; hưu trí áp mức tối đa của từng tháng.</summary>
    private static (decimal Charity, decimal Pension) Relief(Raw raw, PitParameters p, Guid employee, DateOnly from, DateOnly to) => Relief(p, raw.Reliefs.Where(i => i.EmployeeId == employee && i.PaidDate >= from && i.PaidDate <= to));

    internal static (decimal Charity, decimal Pension) Relief(PitParameters p, IEnumerable<PitIncomeItem> items)
    {
        var list = items.ToList();
        return (list.Where(i => i.Kind == PitIncomeKind.Charity).Sum(i => i.Amount), PitCalculator.PensionRelief(p, list.Where(i => i.Kind == PitIncomeKind.VoluntaryPension).Select(i => (i.PaidDate, i.Amount))));
    }

    /// <summary>Hồ sơ có hiệu lực muộn nhất trong kỳ (người nghỉ giữa kỳ vẫn lấy được hồ sơ cũ).</summary>
    private static PitProfile? ProfileAt(Raw raw, Guid employee, DateOnly to) => raw.Profiles.Where(p => p.EmployeeId == employee && p.EffectiveFrom <= to).OrderByDescending(p => p.EffectiveFrom).FirstOrDefault();

    private static List<PitPersonRow> People(Raw raw, DateOnly to)
    {
        var rows = new List<PitPersonRow>();
        foreach (var g in raw.Chunks.GroupBy(c => c.EmployeeId).Where(g => g.Any(c => c.Income != 0 || c.Exempt != 0 || c.Tax != 0)))
        {
            var profile = ProfileAt(raw, g.Key, to);
            var (charity, pension) = (0m, 0m);
            // Từng tháng: chỉ người cư trú có hợp đồng mới được giảm trừ; tháng không trả thu nhập vẫn tính vào quyết toán năm.
            foreach (var m in raw.Reliefs.Where(i => i.EmployeeId == g.Key).Select(i => new DateOnly(i.PaidDate.Year, i.PaidDate.Month, 1)).Distinct())
                if (ProfileAt(raw, g.Key, m.AddMonths(1).AddDays(-1)) is { Resident: true, HasContract: true } && TaxFormCatalog.PitFor(m.Year) is { } y)
                {
                    var (c, h) = Relief(raw, y, g.Key, m, m.AddMonths(1).AddDays(-1));
                    charity += c; pension += h;
                }
            decimal? Base()
            {
                if (profile is null) return null;
                decimal sum = 0;
                foreach (var m in g.GroupBy(c => c.Month))
                {
                    var income = m.Sum(c => c.Income);
                    var end = m.Key.AddMonths(1).AddDays(-1);
                    if (ProfileAt(raw, g.Key, end) is not { Resident: true, HasContract: true }) { sum += income; continue; }
                    if (TaxFormCatalog.PitFor(m.Key.Year) is not { } p) return null;
                    var dependants = raw.Dependants.Count(d => d.EmployeeId == g.Key && d.EffectiveFrom <= end && (d.EffectiveTo is null || d.EffectiveTo >= m.Key));
                    var (given, saved) = Relief(raw, p, g.Key, m.Key, end);
                    sum += Math.Max(0m, income - m.Sum(c => c.Insurance) - p.SelfDeduction - dependants * p.DependantDeduction - given - saved);
                }
                return sum;
            }
            var (code, name) = raw.Names.GetValueOrDefault(g.Key, ("", ""));
            rows.Add(new(g.Key, code, name, profile?.Resident, profile?.HasContract ?? false, g.Sum(c => c.Income), g.Sum(c => c.Exempt), g.Sum(c => c.Insurance), g.Sum(c => c.Tax), Base(), raw.Unpaid.GetValueOrDefault(g.Key), charity, pension));
        }
        return rows.OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
    }

    private static List<PitYearRow> Settle(Raw raw, PitParameters p, int year)
    {
        var end = new DateOnly(year, 12, 31);
        var rows = new List<PitYearRow>();
        foreach (var r in People(raw, end))
        {
            if (ProfileAt(raw, r.EmployeeId, end) is not { Resident: true, AuthorizesSettlement: true } profile || profile.EffectiveTo < end) continue;   // đã nghỉ trước cuối năm thì không ủy quyền tại đây
            var prior = raw.Prior.Where(i => i.EmployeeId == r.EmployeeId).ToList();
            var months = raw.Dependants.Where(d => d.EmployeeId == r.EmployeeId).Sum(d => PitCalculator.MonthsInYear(year, d.EffectiveFrom, d.EffectiveTo));
            var deduction = 12 * p.SelfDeduction + months * p.DependantDeduction;
            var (income, insurance) = (r.Income + prior.Sum(i => i.Amount), r.Insurance + prior.Sum(i => i.Insurance));
            var (charity, pension) = Relief(raw, p, r.EmployeeId, new(year, 1, 1), end);
            var taxable = Math.Max(0m, income - insurance - deduction - charity - pension);
            var due = PitCalculator.AnnualTax(p, taxable);
            var difference = due - r.TaxWithheld - prior.Sum(i => i.TaxWithheld);
            rows.Add(new(r.EmployeeId, r.Code, r.Name, r.Income, prior.Sum(i => i.Amount), insurance, 12, months, deduction, taxable, due, r.TaxWithheld, prior.Sum(i => i.TaxWithheld), difference, difference > 0 && difference <= p.SmallExemption, charity, pension));
        }
        return rows;
    }

    // ---------------- Hồ sơ người lao động ----------------

    public async Task<object> RecordsAsync(SessionContext ctx, bool includeVoided = false)
    {
        ctx.Require(Permissions.SensitiveView);
        var names = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id, p => new { p.Code, p.Name });
        var profiles = await db.PitProfiles.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && (includeVoided || p.VoidedAt == null)).ToListAsync();
        var dependants = await db.PitDependants.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && (includeVoided || p.VoidedAt == null)).ToListAsync();
        var items = await db.PitIncomeItems.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && (includeVoided || p.VoidedAt == null)).ToListAsync();
        return new
        {
            Profiles = profiles.OrderBy(p => names[p.EmployeeId].Code, StringComparer.Ordinal).ThenBy(p => p.EffectiveFrom).Select(p => new { p.Id, p.EmployeeId, names[p.EmployeeId].Code, names[p.EmployeeId].Name, p.EffectiveFrom, p.EffectiveTo, p.Resident, p.HasContract, p.AuthorizesSettlement, p.TaxCode, p.Note, p.VoidReason }).ToList(),
            Dependants = dependants.OrderBy(p => names[p.EmployeeId].Code, StringComparer.Ordinal).ThenBy(p => p.EffectiveFrom).Select(p => new { p.Id, p.EmployeeId, names[p.EmployeeId].Code, names[p.EmployeeId].Name, p.FullName, p.Relationship, p.TaxCode, p.EffectiveFrom, p.EffectiveTo, p.Evidence, p.VoidReason }).ToList(),
            Items = items.OrderByDescending(p => p.PaidDate).Select(p => new { p.Id, p.EmployeeId, names[p.EmployeeId].Code, names[p.EmployeeId].Name, Kind = p.Kind.ToString(), p.PaidDate, p.SheetId, p.Amount, p.Insurance, p.TaxWithheld, p.Description, p.LegalBasis, p.VoidReason }).ToList(),
        };
    }

    public Task<Guid> AddProfileAsync(SessionContext ctx, PitProfileInput i)
    {
        PitCalculator.RequireRange(i.EffectiveFrom, i.EffectiveTo);
        var p = new PitProfile { Id = Ids.New(), CompanyId = ctx.CompanyId, EmployeeId = i.EmployeeId, EffectiveFrom = i.EffectiveFrom, EffectiveTo = i.EffectiveTo, Resident = i.Resident, HasContract = i.HasContract,
            AuthorizesSettlement = i.AuthorizesSettlement, TaxCode = TaxText.Optional(i.TaxCode, 20), Note = TaxText.Optional(i.Note, 500), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        return AddAsync(ctx, i.EmployeeId, "pit_profile", p.Id, async () =>
        {
            var old = await db.PitProfiles.Where(x => x.CompanyId == ctx.CompanyId && x.EmployeeId == i.EmployeeId && x.VoidedAt == null).ToListAsync();
            // Hồ sơ đang mở được đóng vào ngày trước khi hồ sơ mới có hiệu lực; chồng chéo khác thì từ chối.
            foreach (var o in old.Where(o => o.EffectiveTo is null && o.EffectiveFrom < i.EffectiveFrom)) o.EffectiveTo = i.EffectiveFrom.AddDays(-1);
            if (old.FirstOrDefault(o => PitCalculator.Overlaps(o.EffectiveFrom, o.EffectiveTo, i.EffectiveFrom, i.EffectiveTo)) is { } clash)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Trùng thời gian với hồ sơ hiệu lực từ {clash.EffectiveFrom.Vn()}.");
            db.PitProfiles.Add(p);
        });
    }

    public Task<Guid> AddDependantAsync(SessionContext ctx, PitDependantInput i)
    {
        PitCalculator.RequireRange(i.EffectiveFrom, i.EffectiveTo);
        var p = new PitDependant { Id = Ids.New(), CompanyId = ctx.CompanyId, EmployeeId = i.EmployeeId, FullName = TaxText.Required(i.FullName, "họ tên người phụ thuộc", 200), Relationship = TaxText.Required(i.Relationship, "quan hệ", 100),
            EffectiveFrom = i.EffectiveFrom, EffectiveTo = i.EffectiveTo, TaxCode = TaxText.Optional(i.TaxCode, 20), Evidence = TaxText.Optional(i.Evidence, 500), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        return AddAsync(ctx, i.EmployeeId, "pit_dependant", p.Id, async () =>
        {
            // Một người phụ thuộc chỉ được giảm trừ một lần vào một người trong cùng thời gian.
            var same = await db.PitDependants.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.VoidedAt == null && ((p.TaxCode != null && x.TaxCode == p.TaxCode) || (x.EmployeeId == p.EmployeeId && x.FullName == p.FullName))).ToListAsync();
            if (same.Any(o => PitCalculator.Overlaps(o.EffectiveFrom, o.EffectiveTo, i.EffectiveFrom, i.EffectiveTo)))
                throw new DomainException(ErrorCodes.DuplicateSource, "Người phụ thuộc này đã được đăng ký giảm trừ trong cùng thời gian.");
            db.PitDependants.Add(p);
        });
    }

    public Task<Guid> AddIncomeAsync(SessionContext ctx, PitIncomeInput i)
    {
        TaxText.Money(i.Amount, "Số thu nhập"); TaxText.Money(i.Insurance, "Bảo hiểm", true); TaxText.Money(i.TaxWithheld, "Thuế đã khấu trừ", true);
        if (!Enum.IsDefined(i.Kind)) throw new DomainException(ErrorCodes.ValidationFailed, "Loại thu nhập không hợp lệ.");
        if (i.Insurance + i.TaxWithheld > i.Amount) throw new DomainException(ErrorCodes.ValidationFailed, "Bảo hiểm và thuế đã khấu trừ không được lớn hơn thu nhập.");
        if (i.Kind == PitIncomeKind.ExemptInSheet && (i.SheetId is null || i.Insurance != 0 || i.TaxWithheld != 0)) throw new DomainException(ErrorCodes.ValidationFailed, "Phần miễn thuế phải gắn với một bảng lương và không kèm bảo hiểm, thuế.");
        if (IsRelief(i.Kind) && (i.Insurance != 0 || i.TaxWithheld != 0)) throw new DomainException(ErrorCodes.ValidationFailed, "Khoản giảm trừ từ thiện, hưu trí tự nguyện chỉ ghi số tiền đóng góp, không kèm bảo hiểm, thuế.");
        if (i.Kind != PitIncomeKind.ExemptInSheet && i.SheetId is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ phần miễn thuế mới gắn với bảng lương.");
        var basis = i.Kind == PitIncomeKind.ExemptInSheet ? TaxText.Required(i.LegalBasis, "căn cứ miễn thuế", 500) : IsRelief(i.Kind) ? TaxText.Required(i.LegalBasis, "căn cứ, số chứng từ chứng minh", 500) : TaxText.Optional(i.LegalBasis, 500);
        var p = new PitIncomeItem { Id = Ids.New(), CompanyId = ctx.CompanyId, EmployeeId = i.EmployeeId, Kind = i.Kind, PaidDate = i.PaidDate, SheetId = i.SheetId, Amount = i.Amount, Insurance = i.Insurance, TaxWithheld = i.TaxWithheld,
            Description = TaxText.Required(i.Description, "nội dung", 500), LegalBasis = basis, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        return AddAsync(ctx, i.EmployeeId, "pit_income", p.Id, async () =>
        {
            if (i.SheetId is { } sheet)
            {
                var line = await db.PayrollSheetLines.AsNoTracking().FirstOrDefaultAsync(l => l.SheetId == sheet && l.CompanyId == ctx.CompanyId && l.EmployeeId == i.EmployeeId) ?? throw new DomainException(ErrorCodes.NotFound, "Người này không có trên bảng lương đã chọn.");
                var had = (await db.PitIncomeItems.AsNoTracking().Where(x => x.SheetId == sheet && x.EmployeeId == i.EmployeeId && x.VoidedAt == null).Select(x => x.Amount).ToListAsync()).Sum();
                if (had + i.Amount > line.Gross) throw new DomainException(ErrorCodes.ValidationFailed, "Phần miễn thuế lớn hơn tổng thu nhập trên bảng lương.");
            }
            db.PitIncomeItems.Add(p);
        });
    }

    private async Task<Guid> AddAsync(SessionContext ctx, Guid employee, string entity, Guid id, Func<Task> add)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        ctx.Require(Permissions.SensitiveView);
        await db.InTransactionAsync(async () =>
        {
            if (!await db.BusinessPartners.AnyAsync(p => p.Id == employee && p.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Người lao động không có trong danh mục của công ty này.");
            await add();
            // Nhật ký chung không ghi tên, mã số thuế hay số tiền của từng người.
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.pit.add", entity, id.ToString(), new { });
            await db.SaveChangesAsync();
        });
        return id;
    }

    /// <summary>Ghi ngày hết hiệu lực (nghỉ việc, thôi phụ thuộc) hoặc hủy dòng nhập sai.</summary>
    public async Task EndAsync(SessionContext ctx, string kind, Guid id, DateOnly? effectiveTo, string? voidReason)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        ctx.Require(Permissions.SensitiveView);
        if ((effectiveTo is null) == string.IsNullOrWhiteSpace(voidReason)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ghi ngày hết hiệu lực hoặc hủy có lý do.");
        await db.InTransactionAsync(async () =>
        {
            object row = kind switch
            {
                "profile" => await db.PitProfiles.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw Missing(),
                "dependant" => await db.PitDependants.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw Missing(),
                "income" when effectiveTo is null => await db.PitIncomeItems.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw Missing(),
                _ => throw new DomainException(ErrorCodes.ValidationFailed, "Loại dòng không hợp lệ."),
            };
            var e = db.Entry(row);
            if (effectiveTo is { } day)
            {
                if (e.Property("EffectiveTo").CurrentValue is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, "Dòng này đã có ngày hết hiệu lực.");
                PitCalculator.RequireRange((DateOnly)e.Property("EffectiveFrom").CurrentValue!, day);
                e.Property("EffectiveTo").CurrentValue = day;
            }
            else
            {
                e.Property("VoidedAt").CurrentValue = clock.UtcNow; e.Property("VoidedBy").CurrentValue = ctx.UserId; e.Property("VoidReason").CurrentValue = TaxText.Required(voidReason, "lý do hủy", 500);
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, effectiveTo is null ? "tax.pit.void" : "tax.pit.end", "pit_" + kind, id.ToString(), new { });
            await db.SaveChangesAsync();
        });
        static DomainException Missing() => new(ErrorCodes.NotFound, "Dòng này không tồn tại hoặc đã hủy.");
    }
}
