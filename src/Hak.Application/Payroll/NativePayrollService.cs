using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Management;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Application.Tax;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Payroll;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Payroll;

public sealed record PayrollPolicyInput(DateOnly EffectiveFrom, decimal EmployeeSocialPercent, decimal EmployeeHealthPercent, decimal EmployeeUnemploymentPercent, decimal EmployerSocialPercent, decimal EmployerHealthPercent,
    decimal EmployerUnemploymentPercent, decimal EmployerUnionPercent, decimal SocialHealthCap, decimal UnemploymentCap, decimal FlatTaxPercent, decimal FlatTaxThreshold, decimal NonResidentTaxPercent, decimal HoursPerDay,
    decimal OvertimeWeekdayPercent, decimal OvertimeWeekendPercent, decimal OvertimeHolidayPercent, decimal NightExtraPercent, decimal OvertimeMonthlyLimit, decimal OvertimeYearlyLimit, OvertimeExemption OvertimeExemption,
    string LegalBasis, string OvertimeBasis);

public sealed record CompensationInput(Guid EmployeeId, DateOnly EffectiveFrom, DateOnly? EffectiveTo, decimal AgreedSalary, decimal InsuranceSalary, decimal TaxableAllowance, decimal ExemptAllowance, string? ExemptBasis,
    bool AllowanceByDays, bool JoinsSocialHealth, bool JoinsUnemployment, PayrollExpenseGroup ExpenseGroup, Guid? CostObjectId = null, Guid? ConstructionProjectId = null, Guid? CostCenterId = null);
public sealed record CompensationView(Guid Id, string EmployeeCode, string EmployeeName, CompensationInput Values, string? VoidReason);

/// <summary>Phần nhập của một dòng. Nhóm chi phí, đối tượng, công trình bỏ trống thì lấy theo hồ sơ lương; bộ phận bỏ trống cũng lấy theo hồ sơ lương.</summary>
public sealed record PayrollRunLineInput(Guid EmployeeId, decimal ActualDays, decimal OvertimeWeekdayHours = 0, decimal OvertimeWeekendHours = 0, decimal OvertimeHolidayHours = 0, decimal NightHours = 0, decimal Bonus = 0,
    decimal ExemptOther = 0, string? ExemptOtherBasis = null, decimal Deduction = 0, Guid? SettleJournalLineId = null, decimal? InsuranceBaseOverride = null, decimal? TaxOverride = null, string? AdjustReason = null,
    PayrollExpenseGroup? ExpenseGroup = null, Guid? CostObjectId = null, Guid? ConstructionProjectId = null, Guid? CostCenterId = null);
public sealed record PayrollRunInput(DateOnly PeriodFrom, DateOnly PeriodTo, DateOnly PostingDate, DateOnly PayDate, string Description, decimal StandardDays, IReadOnlyList<PayrollRunLineInput> Lines, long RowVersion = 0);

public sealed record PayrollRunRow(Guid Id, string Number, int Version, DateOnly PeriodFrom, DateOnly PeriodTo, DateOnly PostingDate, DateOnly PayDate, string Description, string Status, Guid? SheetId, Guid? VoucherId, string? VoucherNumber,
    string? VoucherStatus, bool CanReopen, int Employees, decimal Gross, decimal Net, long RowVersion);
public sealed record PayrollRunLineView(string EmployeeCode, string EmployeeName, InternalPayrollLine Line, IReadOnlyList<PayrollProblem> Problems);
/// <param name="Stale">Hồ sơ lương, hồ sơ thuế hoặc tham số đã đổi sau lần lưu cuối: số đang hiện là số tính lại, phải lưu rồi mới xác nhận được.</param>
public sealed record PayrollRunView(PayrollRunRow Run, decimal StandardDays, string? CancelReason, IReadOnlyList<PayrollRunLineView> Lines, IReadOnlyList<string> Problems, bool Stale);
public sealed record PayrollCandidate(Guid EmployeeId, string Code, string Name, string ExpenseGroup, IReadOnlyList<PayrollAdvance> Advances);
public sealed record PayrollAdvance(Guid JournalLineId, string VoucherNumber, DateOnly Date, decimal Open, string? Description);

/// <summary>
/// Lập và tính bảng lương trên HAK: tham số theo ngày hiệu lực, hồ sơ lương, công và giờ làm thêm của tháng. Kế toán xem lại, điều chỉnh rồi xác nhận; lúc đó mới sinh bảng lương và chứng từ nháp,
/// đi cùng đường với gói lương JSON (duyệt, ghi sổ, hàng chờ trả lương, thuế TNCN theo ngày trả). Mọi số liệu từng người cần quyền sensitive.view.
/// </summary>
public sealed class NativePayrollService(HakDbContext db, PayrollService payroll, AuditService audit, IClock clock)
{
    public const string Source = "HAK.PAYROLL";
    public const string NumberKey = "BLNB";

    private static DomainException Invalid(string message) => new(ErrorCodes.ValidationFailed, message);
    private static void RequireEdit(SessionContext ctx) { ctx.Require(Permissions.VoucherCreate); ctx.Require(Permissions.SensitiveView); }

    // ------------------------------------------------------------------ tham số

    public async Task<IReadOnlyList<PayrollInsurancePolicy>> PoliciesAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.ConfigManage);
        return await db.PayrollInsurancePolicies.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.CreatedAt).ToListAsync();
    }

    public async Task<Guid> AddPolicyAsync(SessionContext ctx, PayrollPolicyInput i)
    {
        ctx.Require(Permissions.ConfigManage);
        decimal[] shares = [i.EmployeeSocialPercent, i.EmployeeHealthPercent, i.EmployeeUnemploymentPercent, i.EmployerSocialPercent, i.EmployerHealthPercent, i.EmployerUnemploymentPercent, i.EmployerUnionPercent, i.FlatTaxPercent, i.NonResidentTaxPercent];
        if (shares.Any(v => v is < 0 or > 100)) throw Invalid("Tỷ lệ phải từ 0 đến 100%.");
        if (i.SocialHealthCap <= 0 || i.UnemploymentCap <= 0) throw Invalid("Khai mức trần tiền lương đóng BHXH, BHYT và mức trần đóng BHTN.");
        if (i.FlatTaxThreshold < 0) throw Invalid("Mức trả từng lần phải khấu trừ thuế không được âm.");
        if (i.HoursPerDay is <= 0 or > 24) throw Invalid("Số giờ làm việc một ngày phải lớn hơn 0 và không quá 24.");
        if (new[] { i.OvertimeWeekdayPercent, i.OvertimeWeekendPercent, i.OvertimeHolidayPercent }.Any(v => v is < 100 or > 1000)) throw Invalid("Mức trả làm thêm giờ tính theo % lương giờ bình thường, từ 100 đến 1000.");
        if (i.NightExtraPercent is < 0 or > 1000) throw Invalid("Phần trả thêm giờ làm đêm không hợp lệ.");
        if (i.OvertimeMonthlyLimit < 0 || i.OvertimeYearlyLimit < 0) throw Invalid("Mức giờ làm thêm tối đa không được âm.");
        if (!Enum.IsDefined(i.OvertimeExemption)) throw Invalid("Chọn phần tiền làm thêm giờ được miễn thuế TNCN.");
        var p = new PayrollInsurancePolicy
        {
            Id = Ids.New(), CompanyId = ctx.CompanyId, EffectiveFrom = i.EffectiveFrom, EmployeeSocialPercent = i.EmployeeSocialPercent, EmployeeHealthPercent = i.EmployeeHealthPercent, EmployeeUnemploymentPercent = i.EmployeeUnemploymentPercent,
            EmployerSocialPercent = i.EmployerSocialPercent, EmployerHealthPercent = i.EmployerHealthPercent, EmployerUnemploymentPercent = i.EmployerUnemploymentPercent, EmployerUnionPercent = i.EmployerUnionPercent,
            SocialHealthCap = i.SocialHealthCap, UnemploymentCap = i.UnemploymentCap, FlatTaxPercent = i.FlatTaxPercent, FlatTaxThreshold = i.FlatTaxThreshold, NonResidentTaxPercent = i.NonResidentTaxPercent, HoursPerDay = i.HoursPerDay,
            OvertimeWeekdayPercent = i.OvertimeWeekdayPercent, OvertimeWeekendPercent = i.OvertimeWeekendPercent, OvertimeHolidayPercent = i.OvertimeHolidayPercent, NightExtraPercent = i.NightExtraPercent,
            OvertimeMonthlyLimit = i.OvertimeMonthlyLimit, OvertimeYearlyLimit = i.OvertimeYearlyLimit, OvertimeExemption = i.OvertimeExemption,
            LegalBasis = TaxText.Required(i.LegalBasis, "căn cứ pháp lý của tỷ lệ, mức trần", 500), OvertimeBasis = TaxText.Required(i.OvertimeBasis, "căn cứ miễn thuế tiền làm thêm giờ", 500), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
        };
        await db.InTransactionAsync(async () =>
        {
            if (await db.PayrollInsurancePolicies.AnyAsync(x => x.CompanyId == ctx.CompanyId && x.VoidedAt == null && x.EffectiveFrom == i.EffectiveFrom))
                throw new DomainException(ErrorCodes.DuplicateCode, $"Đã có tham số hiệu lực từ {i.EffectiveFrom.Vn()}; khai sai thì hủy dòng cũ trước.");
            db.PayrollInsurancePolicies.Add(p);
            await audit.AppendAsync(ctx.CompanyId, ctx, "payroll.policy.add", "payroll_policy", p.Id.ToString(), i);
            await db.SaveChangesAsync();
        });
        return p.Id;
    }

    public async Task VoidPolicyAsync(SessionContext ctx, Guid id, string? reason)
    {
        ctx.Require(Permissions.ConfigManage);
        var why = TaxText.Required(reason, "lý do hủy", 500);
        await db.InTransactionAsync(async () =>
        {
            var p = await db.PayrollInsurancePolicies.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw new DomainException(ErrorCodes.NotFound, "Tham số không tồn tại hoặc đã hủy.");
            (p.VoidedAt, p.VoidedBy, p.VoidReason) = (clock.UtcNow, ctx.UserId, why);
            await audit.AppendAsync(ctx.CompanyId, ctx, "payroll.policy.void", "payroll_policy", id.ToString(), new { p.EffectiveFrom, reason = why });
            await db.SaveChangesAsync();
        });
    }

    public Task<bool> DeductionPerEmployeeAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.ConfigManage);
        return db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.PayrollDeductionPerEmployee).FirstAsync();
    }

    /// <summary>Tài khoản khấu trừ không theo dõi đối tượng: ghi gộp một dòng hay tách từng người. Tài khoản theo dõi đối tượng thì luôn tách.</summary>
    public async Task SetDeductionPerEmployeeAsync(SessionContext ctx, bool perEmployee)
    {
        ctx.Require(Permissions.ConfigManage);
        await db.InTransactionAsync(async () =>
        {
            var company = await db.Companies.FirstAsync(c => c.Id == ctx.CompanyId);
            if (company.PayrollDeductionPerEmployee == perEmployee) return;
            company.PayrollDeductionPerEmployee = perEmployee;
            await audit.AppendAsync(ctx.CompanyId, ctx, "company.payroll_deduction", "company", company.Id.ToString(), new { perEmployee });
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------------ hồ sơ lương

    public async Task<IReadOnlyList<CompensationView>> CompensationsAsync(SessionContext ctx, bool includeVoided = false)
    {
        ctx.Require(Permissions.SensitiveView);
        var rows = await (from c in db.EmployeeCompensations join p in db.BusinessPartners on c.EmployeeId equals p.Id where c.CompanyId == ctx.CompanyId && (includeVoided || c.VoidedAt == null) select new { c, p.Code, p.Name }).AsNoTracking().ToListAsync();
        return rows.OrderBy(r => r.Code, StringComparer.Ordinal).ThenByDescending(r => r.c.EffectiveFrom).Select(r => new CompensationView(r.c.Id, r.Code, r.Name, new CompensationInput(r.c.EmployeeId, r.c.EffectiveFrom, r.c.EffectiveTo, r.c.AgreedSalary,
            r.c.InsuranceSalary, r.c.TaxableAllowance, r.c.ExemptAllowance, r.c.ExemptBasis, r.c.AllowanceByDays, r.c.JoinsSocialHealth, r.c.JoinsUnemployment, r.c.ExpenseGroup, r.c.CostObjectId, r.c.ConstructionProjectId, r.c.CostCenterId), r.c.VoidReason)).ToList();
    }

    /// <summary>Khai mức lương mới cho một hoặc nhiều người. Mức đang mở của người đó tự đóng vào ngày trước; chồng thời gian khác thì từ chối cả lần khai.</summary>
    public async Task<int> AddCompensationsAsync(SessionContext ctx, IReadOnlyList<CompensationInput> inputs)
    {
        RequireEdit(ctx);
        if (inputs.Count is 0 or > 5000) throw Invalid("Mỗi lần khai từ 1 đến 5.000 người.");
        if (inputs.GroupBy(i => i.EmployeeId).Any(g => g.Count() > 1)) throw Invalid("Một người chỉ khai một mức lương trong mỗi lần.");
        await db.InTransactionAsync(async () =>
        {
            var ids = inputs.Select(i => i.EmployeeId).ToList();
            var people = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            var existing = (await db.EmployeeCompensations.Where(c => c.CompanyId == ctx.CompanyId && ids.Contains(c.EmployeeId) && c.VoidedAt == null).ToListAsync()).ToLookup(c => c.EmployeeId);
            var added = new List<EmployeeCompensation>();
            foreach (var i in inputs)
            {
                if (!people.TryGetValue(i.EmployeeId, out var person) || !person.Roles.HasFlag(PartnerRoles.Employee) || !person.IsActive) throw Invalid("Có người không phải nhân viên đang hoạt động trong danh mục.");
                PitCalculator.RequireRange(i.EffectiveFrom, i.EffectiveTo);
                TaxText.Money(i.AgreedSalary, "Lương thỏa thuận"); TaxText.Money(i.InsuranceSalary, "Lương đóng bảo hiểm", true); TaxText.Money(i.TaxableAllowance, "Phụ cấp chịu thuế", true); TaxText.Money(i.ExemptAllowance, "Phụ cấp miễn thuế", true);
                foreach (var o in existing[i.EmployeeId].Where(o => o.EffectiveTo is null && o.EffectiveFrom < i.EffectiveFrom)) o.EffectiveTo = i.EffectiveFrom.AddDays(-1);
                if (existing[i.EmployeeId].FirstOrDefault(o => PitCalculator.Overlaps(o.EffectiveFrom, o.EffectiveTo, i.EffectiveFrom, i.EffectiveTo)) is { } clash)
                    throw Invalid($"{person.Code}: trùng thời gian với mức lương hiệu lực từ {clash.EffectiveFrom.Vn()}.");
                added.Add(new EmployeeCompensation
                {
                    Id = Ids.New(), CompanyId = ctx.CompanyId, EmployeeId = i.EmployeeId, EffectiveFrom = i.EffectiveFrom, EffectiveTo = i.EffectiveTo, AgreedSalary = i.AgreedSalary, InsuranceSalary = i.InsuranceSalary,
                    TaxableAllowance = i.TaxableAllowance, ExemptAllowance = i.ExemptAllowance, ExemptBasis = i.ExemptAllowance > 0 ? TaxText.Required(i.ExemptBasis, "căn cứ miễn thuế của phụ cấp", 500) : null, AllowanceByDays = i.AllowanceByDays,
                    JoinsSocialHealth = i.JoinsSocialHealth, JoinsUnemployment = i.JoinsUnemployment, ExpenseGroup = i.ExpenseGroup, CostObjectId = i.CostObjectId, ConstructionProjectId = i.ConstructionProjectId, CostCenterId = i.CostCenterId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
                });
            }
            await RequireReferencesAsync(ctx, added.Select((c, n) => (n + 1, c.ExpenseGroup, c.CostObjectId, c.ConstructionProjectId)));
            await CostCenterService.RequireActiveAsync(db, ctx.CompanyId, added.Select(c => c.CostCenterId));
            db.EmployeeCompensations.AddRange(added);
            // Nhật ký chung không ghi tên và mức lương của từng người.
            await audit.AppendAsync(ctx.CompanyId, ctx, "payroll.compensation.add", "employee_compensation", added[0].Id.ToString(), new { count = added.Count });
            await db.SaveChangesAsync();
        });
        return inputs.Count;
    }

    public async Task EndCompensationAsync(SessionContext ctx, Guid id, DateOnly? effectiveTo, string? voidReason)
    {
        RequireEdit(ctx);
        if ((effectiveTo is null) == string.IsNullOrWhiteSpace(voidReason)) throw Invalid("Chọn ghi ngày hết hiệu lực hoặc hủy có lý do.");
        await db.InTransactionAsync(async () =>
        {
            var c = await db.EmployeeCompensations.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw new DomainException(ErrorCodes.NotFound, "Mức lương không tồn tại hoặc đã hủy.");
            if (effectiveTo is { } day)
            {
                if (c.EffectiveTo is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, "Mức lương này đã có ngày hết hiệu lực.");
                PitCalculator.RequireRange(c.EffectiveFrom, day);
                c.EffectiveTo = day;
            }
            else (c.VoidedAt, c.VoidedBy, c.VoidReason) = (clock.UtcNow, ctx.UserId, TaxText.Required(voidReason, "lý do hủy", 500));
            await audit.AppendAsync(ctx.CompanyId, ctx, effectiveTo is null ? "payroll.compensation.void" : "payroll.compensation.end", "employee_compensation", id.ToString(), new { });
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------------ bảng tính lương

    public async Task<IReadOnlyList<PayrollRunRow>> RunsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var runs = await db.InternalPayrollRuns.AsNoTracking().Include(r => r.Lines).Where(r => r.CompanyId == ctx.CompanyId).ToListAsync();
        var vouchers = await VouchersAsync(runs);
        return runs.OrderByDescending(r => r.PeriodFrom).ThenByDescending(r => r.Number, StringComparer.Ordinal).Select(r => Row(r, vouchers)).ToList();
    }

    /// <summary>Nhân viên có mức lương trong kỳ, kèm các khoản tạm ứng đang mở có thể trừ vào lương.</summary>
    public async Task<IReadOnlyList<PayrollCandidate>> CandidatesAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.SensitiveView);
        var pay = await CompensationAtAsync(ctx.CompanyId, from, to, null);
        var ids = pay.Keys.ToList();
        var people = await db.BusinessPartners.AsNoTracking().Where(p => ids.Contains(p.Id) && p.IsActive).ToListAsync();
        var account = await (from m in db.AccountRoleMappings join a in db.Accounts on m.AccountId equals a.Id where m.CompanyId == ctx.CompanyId && m.RoleCode == "PAYROLL_OTHER_DEDUCTION" && a.OpenItemNature != OpenItemNature.None select (Guid?)a.Id).FirstOrDefaultAsync();
        var open = account is { } acc ? (await new SettlementService(db, audit, clock).OpenItemsAsync(ctx, acc, null, to)).Where(o => o.Side == Side.Debit && o.Open > 0).ToLookup(o => o.PartnerId) : null;
        return people.OrderBy(p => p.Code, StringComparer.Ordinal).Select(p => new PayrollCandidate(p.Id, p.Code, p.Name, pay[p.Id].ExpenseGroup.ToString(),
            open?[p.Id].OrderBy(o => o.PostingDate).Select(o => new PayrollAdvance(o.JournalLineId, o.VoucherNumber, o.PostingDate, o.Open, o.Description)).ToList() ?? [])).ToList();
    }

    public async Task<PayrollRunView> GetAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.ReportView); ctx.Require(Permissions.SensitiveView);
        var run = await db.InternalPayrollRuns.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == ctx.CompanyId) ?? throw Missing();
        var names = await NamesAsync(run);
        var (problems, general, stale) = (new Dictionary<Guid, List<PayrollProblem>>(), new List<string>(), false);
        if (run.Status == PayrollRunStatus.Draft)
        {
            var before = run.Lines.ToDictionary(l => l.Id, Figures);
            (problems, general) = await ComputeAsync(run);
            stale = run.Lines.Any(l => !before[l.Id].SequenceEqual(Figures(l)));
        }
        return new PayrollRunView(Row(run, await VouchersAsync([run])), run.StandardDays, run.CancelReason, run.Lines.OrderBy(l => l.LineNo).Select(l => new PayrollRunLineView(names[l.EmployeeId].Code, names[l.EmployeeId].Name, l, problems.GetValueOrDefault(l.Id) ?? [])).ToList(), general, stale);
    }

    /// <summary>Lưu bảng lương nháp và tính lại toàn bộ. Có vấn đề vẫn lưu được; chỉ xác nhận mới đòi xử lý hết.</summary>
    public async Task<Guid> SaveAsync(SessionContext ctx, Guid? id, PayrollRunInput input)
    {
        RequireEdit(ctx);
        if (input.PeriodTo < input.PeriodFrom || input.PeriodFrom.Year != input.PeriodTo.Year || input.PeriodFrom.Month != input.PeriodTo.Month) throw Invalid("Kỳ lương phải nằm trong một tháng.");
        if (input.PayDate < input.PeriodFrom) throw Invalid("Ngày trả lương không được trước kỳ lương.");
        if (input.StandardDays is <= 0 or > 31) throw Invalid("Số ngày công chuẩn phải lớn hơn 0 và không quá 31.");
        if (input.Lines.Count is 0 or > 5000) throw Invalid("Bảng lương phải có từ 1 đến 5.000 người.");
        if (input.Lines.GroupBy(l => l.EmployeeId).Any(g => g.Count() > 1)) throw Invalid("Một người chỉ có một dòng trên bảng lương.");
        var description = TaxText.Required(input.Description, "nội dung", 400);
        return await db.InTransactionAsync(async () =>
        {
            InternalPayrollRun run;
            if (id is { } known)
            {
                run = await LoadAsync(ctx, known, input.RowVersion);
                if (run.Status != PayrollRunStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Bảng lương {run.Number} đã {(run.Status == PayrollRunStatus.Confirmed ? "xác nhận" : "hủy")}, không sửa được.");
                run.RowVersion++;
            }
            else
            {
                db.InternalPayrollRuns.Add(run = new InternalPayrollRun { Id = Ids.New(), CompanyId = ctx.CompanyId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
                run.Number = await Numbering.NextAsync(db, ctx.CompanyId, input.PostingDate, NumberKey);
            }
            (run.PeriodFrom, run.PeriodTo, run.PostingDate, run.PayDate, run.Description, run.StandardDays) = (input.PeriodFrom, input.PeriodTo, input.PostingDate, input.PayDate, description, input.StandardDays);
            var ids = input.Lines.Select(l => l.EmployeeId).ToList();
            var pay = await CompensationAtAsync(ctx.CompanyId, run.PeriodFrom, run.PeriodTo, ids);
            var old = run.Lines.ToDictionary(l => l.EmployeeId);
            foreach (var gone in old.Values.Where(l => !ids.Contains(l.EmployeeId)).ToList()) { run.Lines.Remove(gone); db.InternalPayrollLines.Remove(gone); }
            var decimals = await DecimalsAsync(ctx.CompanyId);
            foreach (var (l, n) in input.Lines.Select((l, i) => (l, i + 1)))
            {
                Check(l, n, input.StandardDays, decimals);
                if (!old.TryGetValue(l.EmployeeId, out var line))
                {
                    line = new InternalPayrollLine { Id = Ids.New(), RunId = run.Id, CompanyId = ctx.CompanyId, EmployeeId = l.EmployeeId };
                    db.InternalPayrollLines.Add(line);
                    if (!run.Lines.Contains(line)) run.Lines.Add(line);
                }
                var profile = pay.GetValueOrDefault(l.EmployeeId);
                (line.LineNo, line.ActualDays, line.OvertimeWeekdayHours, line.OvertimeWeekendHours, line.OvertimeHolidayHours, line.NightHours, line.Bonus) = (n, l.ActualDays, l.OvertimeWeekdayHours, l.OvertimeWeekendHours, l.OvertimeHolidayHours, l.NightHours, l.Bonus);
                (line.ExemptOther, line.ExemptOtherBasis) = (l.ExemptOther, l.ExemptOther > 0 ? TaxText.Required(l.ExemptOtherBasis, $"căn cứ miễn thuế ở dòng {n}", 500) : null);
                (line.Deduction, line.SettleJournalLineId) = (l.Deduction, l.Deduction > 0 ? l.SettleJournalLineId : null);
                (line.InsuranceBaseOverride, line.TaxOverride) = (l.InsuranceBaseOverride, l.TaxOverride);
                line.AdjustReason = l.InsuranceBaseOverride is null && l.TaxOverride is null ? null : TaxText.Required(l.AdjustReason, $"lý do điều chỉnh ở dòng {n}", 500);
                (line.ExpenseGroup, line.CostObjectId, line.ConstructionProjectId) = l.ExpenseGroup is { } g ? (g, l.CostObjectId, l.ConstructionProjectId)
                    : (profile?.ExpenseGroup ?? PayrollExpenseGroup.General, profile?.CostObjectId, profile?.ConstructionProjectId);
                line.CostCenterId = l.CostCenterId ?? profile?.CostCenterId;
            }
            if (await db.BusinessPartners.CountAsync(p => p.CompanyId == ctx.CompanyId && ids.Contains(p.Id)) != ids.Count) throw Invalid("Có người không thuộc danh mục của công ty này.");
            await RequireReferencesAsync(ctx, run.Lines.Select(l => (l.LineNo, l.ExpenseGroup, l.CostObjectId, l.ConstructionProjectId)));
            await CostCenterService.RequireActiveAsync(db, ctx.CompanyId, run.Lines.Select(l => l.CostCenterId));
            await ComputeAsync(run);
            await audit.AppendAsync(ctx.CompanyId, ctx, id is null ? "payroll.run.create" : "payroll.run.update", "payroll_run", run.Id.ToString(), new { run.Number, run.Version, employees = run.Lines.Count }, run.RowVersion);
            await db.SaveChangesAsync();
            return run.Id;
        });
    }

    /// <summary>Xác nhận: tính lại, so với số đã lưu, rồi sinh bảng lương, chứng từ nháp và các khoản miễn thuế trong cùng một giao dịch.</summary>
    public async Task<Voucher> ConfirmAsync(SessionContext ctx, Guid id, long rowVersion)
    {
        RequireEdit(ctx);
        return await db.InTransactionAsync(async () =>
        {
            var run = await LoadAsync(ctx, id, rowVersion);
            if (run.Status != PayrollRunStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Bảng lương {run.Number} không còn là bản nháp.");
            var before = run.Lines.ToDictionary(l => l.Id, Figures);
            var (problems, general) = await ComputeAsync(run);
            if (run.Lines.Any(l => !before[l.Id].SequenceEqual(Figures(l)))) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Hồ sơ lương, hồ sơ thuế hoặc tham số đã đổi sau lần tính cuối. Lưu lại bảng lương để xem số mới rồi xác nhận.");
            var names = await NamesAsync(run);
            var blocking = general.Concat(run.Lines.OrderBy(l => l.LineNo).SelectMany(l => (problems.GetValueOrDefault(l.Id) ?? []).Where(p => p.Blocking).Select(p => $"{names[l.EmployeeId].Code}: {p.Message}"))).ToList();
            if (blocking.Count > 0) throw Invalid(string.Join(" ", blocking.Take(5)) + (blocking.Count > 5 ? $" Còn {blocking.Count - 5} vấn đề khác." : ""));

            var version = run.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var sheet = new PayrollSheet
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, SourceSystem = Source, SourceId = run.Number, SourceVersion = version, PackageId = $"{run.Number}@{version}", PeriodFrom = run.PeriodFrom, PeriodTo = run.PeriodTo,
                PostingDate = run.PostingDate, Description = run.Description, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            sheet.Lines = run.Lines.OrderBy(l => l.LineNo).Select(l => new PayrollSheetLine
            {
                Id = Ids.New(), SheetId = sheet.Id, CompanyId = ctx.CompanyId, LineNo = l.LineNo, EmployeeId = l.EmployeeId, ExpenseGroup = l.ExpenseGroup, CostObjectId = l.CostObjectId, ConstructionProjectId = l.ConstructionProjectId, CostCenterId = l.CostCenterId,
                Gross = l.Gross, SocialInsurance = l.SocialInsurance, HealthInsurance = l.HealthInsurance, UnemploymentInsurance = l.UnemploymentInsurance, PersonalIncomeTax = l.PersonalIncomeTax, OtherDeduction = l.Deduction, Net = l.Net,
                EmployerSocialInsurance = l.EmployerSocialInsurance, EmployerHealthInsurance = l.EmployerHealthInsurance, EmployerUnemploymentInsurance = l.EmployerUnemploymentInsurance, EmployerUnionFee = l.EmployerUnionFee,
                SettleJournalLineId = l.SettleJournalLineId,
            }).ToList();
            if (await payroll.ReferenceProblemsAsync(ctx.CompanyId, sheet) is { Count: > 0 } wrong) throw Invalid($"Dòng {wrong[0].LineNo}: {wrong[0].Message}");
            var v = await payroll.BookAsync(ctx, sheet, await payroll.VoucherLinesAsync(ctx.CompanyId, sheet));

            var pay = await CompensationAtAsync(ctx.CompanyId, run.PeriodFrom, run.PeriodTo, run.Lines.Select(l => l.EmployeeId).ToList());
            var policy = (await PolicyAtAsync(ctx.CompanyId, run.PeriodTo))!;
            foreach (var l in run.Lines)
                foreach (var (amount, text, basis) in new[] { (l.OvertimeExempt, "Tiền làm thêm giờ, làm đêm được miễn thuế", policy.OvertimeBasis), (l.ExemptAllowance, "Phụ cấp miễn thuế", pay[l.EmployeeId].ExemptBasis), (l.ExemptOther, "Khoản miễn thuế khác", l.ExemptOtherBasis) })
                    if (amount > 0)
                        db.PitIncomeItems.Add(new PitIncomeItem { Id = Ids.New(), CompanyId = ctx.CompanyId, EmployeeId = l.EmployeeId, Kind = PitIncomeKind.ExemptInSheet, PaidDate = run.PayDate, SheetId = sheet.Id, Amount = amount,
                            Description = $"{text}, bảng lương {run.Number}", LegalBasis = basis, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
            (run.Status, run.SheetId, run.ConfirmedAt, run.ConfirmedBy) = (PayrollRunStatus.Confirmed, sheet.Id, clock.UtcNow, ctx.UserId);
            run.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "payroll.run.confirm", "payroll_run", run.Id.ToString(), new { run.Number, run.Version, voucher = v.Number, totals = PayrollService.Totals(sheet.Lines) }, run.RowVersion);
            await db.SaveChangesAsync();
            return v;
        });
    }

    /// <summary>Mở lại bảng lương đã xác nhận sau khi chứng từ lương bị hủy hoặc đảo, thành phiên bản kế tiếp.</summary>
    public Task ReopenAsync(SessionContext ctx, Guid id, long rowVersion) => ChangeAsync(ctx, id, rowVersion, "payroll.run.reopen", async run =>
    {
        if (run.Status != PayrollRunStatus.Confirmed) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Bảng lương {run.Number} chưa xác nhận.");
        await RequireDeadVoucherAsync(run);
        run.Version++;
        (run.Status, run.SheetId, run.ConfirmedAt, run.ConfirmedBy) = (PayrollRunStatus.Draft, null, null, null);
    });

    public Task CancelAsync(SessionContext ctx, Guid id, long rowVersion, string? reason) => ChangeAsync(ctx, id, rowVersion, "payroll.run.cancel", async run =>
    {
        if (run.Status == PayrollRunStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Bảng lương {run.Number} đã hủy.");
        if (run.Status == PayrollRunStatus.Confirmed) await RequireDeadVoucherAsync(run);
        (run.Status, run.CancelReason) = (PayrollRunStatus.Cancelled, TaxText.Required(reason, "lý do hủy", 500));
    });

    private async Task ChangeAsync(SessionContext ctx, Guid id, long rowVersion, string action, Func<InternalPayrollRun, Task> change)
    {
        RequireEdit(ctx);
        await db.InTransactionAsync(async () =>
        {
            var run = await LoadAsync(ctx, id, rowVersion);
            await change(run);
            run.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, action, "payroll_run", run.Id.ToString(), new { run.Number, run.Version, run.CancelReason }, run.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------------ tính

    /// <summary>Tính lại mọi dòng. Trả về vấn đề theo từng dòng và vấn đề chung của bảng.</summary>
    private async Task<(Dictionary<Guid, List<PayrollProblem>> Lines, List<string> General)> ComputeAsync(InternalPayrollRun run)
    {
        if (await PolicyAtAsync(run.CompanyId, run.PeriodTo) is not { } policy) return ([], [$"Chưa khai tham số bảo hiểm có hiệu lực tại {run.PeriodTo.Vn()}."]);
        var ids = run.Lines.Select(l => l.EmployeeId).ToList();
        var pay = await CompensationAtAsync(run.CompanyId, run.PeriodFrom, run.PeriodTo, ids);
        var decimals = await DecimalsAsync(run.CompanyId);
        var (first, last) = (new DateOnly(run.PayDate.Year, run.PayDate.Month, 1), new DateOnly(run.PayDate.Year, run.PayDate.Month, 1).AddMonths(1).AddDays(-1));
        var profiles = (await db.PitProfiles.AsNoTracking().Where(p => p.CompanyId == run.CompanyId && ids.Contains(p.EmployeeId) && p.VoidedAt == null && p.EffectiveFrom <= last).ToListAsync()).ToLookup(p => p.EmployeeId);
        var dependants = (await db.PitDependants.AsNoTracking().Where(d => d.CompanyId == run.CompanyId && ids.Contains(d.EmployeeId) && d.VoidedAt == null && d.EffectiveFrom <= last && (d.EffectiveTo == null || d.EffectiveTo >= first)).ToListAsync()).ToLookup(d => d.EmployeeId);
        var reliefs = (await db.PitIncomeItems.AsNoTracking().Where(i => i.CompanyId == run.CompanyId && ids.Contains(i.EmployeeId) && i.VoidedAt == null && (i.Kind == PitIncomeKind.Charity || i.Kind == PitIncomeKind.VoluntaryPension)
            && i.PaidDate >= first && i.PaidDate <= last).ToListAsync()).ToLookup(i => i.EmployeeId);
        var parameters = TaxFormCatalog.PitFor(run.PayDate.Year);

        // Bảng lương khác còn hiệu lực: chứng từ chưa hủy, chưa đảo.
        var yearStart = new DateOnly(run.PeriodTo.Year, 1, 1);
        var others = await (from l in db.InternalPayrollLines join r in db.InternalPayrollRuns on l.RunId equals r.Id
                            join s in db.PayrollSheets on r.SheetId equals (Guid?)s.Id into ss from s in ss.DefaultIfEmpty() join v in db.Vouchers on s.VoucherId equals v.Id into vs from v in vs.DefaultIfEmpty()
                            where r.CompanyId == run.CompanyId && r.Id != run.Id && ids.Contains(l.EmployeeId) && r.PeriodFrom >= yearStart && r.PeriodFrom <= run.PeriodTo && r.Status != PayrollRunStatus.Cancelled
                                  && (v == null || (v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed))
                            select new { l.EmployeeId, r.Number, r.Status, r.PeriodFrom, r.PeriodTo, l.OvertimeWeekdayHours, l.OvertimeWeekendHours, l.OvertimeHolidayHours }).AsNoTracking().ToListAsync();
        var received = (await (from l in db.PayrollSheetLines join s in db.PayrollSheets on l.SheetId equals s.Id join v in db.Vouchers on s.VoucherId equals v.Id
                               where s.CompanyId == run.CompanyId && s.SourceSystem != Source && ids.Contains(l.EmployeeId) && s.PeriodFrom <= run.PeriodTo && s.PeriodTo >= run.PeriodFrom && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed
                               select new { l.EmployeeId, s.SourceId }).AsNoTracking().ToListAsync()).ToLookup(x => x.EmployeeId, x => x.SourceId);

        var result = new Dictionary<Guid, List<PayrollProblem>>();
        foreach (var l in run.Lines)
        {
            if (!pay.TryGetValue(l.EmployeeId, out var c)) { result[l.Id] = [new("Chưa khai mức lương có hiệu lực trong kỳ.")]; continue; }
            var profile = profiles[l.EmployeeId].Where(p => p.EffectiveTo is null || p.EffectiveTo >= first).OrderByDescending(p => p.EffectiveFrom).FirstOrDefault();
            var relief = parameters is null ? 0m : PitService.Relief(parameters, reliefs[l.EmployeeId]) is var (charity, pension) ? charity + pension : 0m;
            var used = others.Where(o => o.EmployeeId == l.EmployeeId && o.Status == PayrollRunStatus.Confirmed).Sum(o => o.OvertimeWeekdayHours + o.OvertimeWeekendHours + o.OvertimeHolidayHours);
            var problems = PayrollCalculator.Run(l, c, policy, new PayrollTaxFacts(profile?.Resident, profile?.HasContract ?? false, dependants[l.EmployeeId].Count(), relief, parameters), run.StandardDays, used, decimals);
            if (others.FirstOrDefault(o => o.EmployeeId == l.EmployeeId && o.PeriodFrom <= run.PeriodTo && o.PeriodTo >= run.PeriodFrom) is { } twice) problems.Add(new($"Đã có trên bảng lương {twice.Number} cùng kỳ."));
            if (received[l.EmployeeId].FirstOrDefault() is { } sheet) problems.Add(new($"Đã có trên bảng lương {sheet} nhập từ phần mềm khác cùng kỳ; thuế và bảo hiểm tháng có thể bị trừ hai lần.", false));
            result[l.Id] = problems;
        }
        return (result, []);
    }

    /// <summary>Các số phần mềm tính của một dòng, để biết lần tính sau có khác lần lưu không.</summary>
    private static List<decimal> Figures(InternalPayrollLine l) => [l.Salary, l.Allowance, l.ExemptAllowance, l.OvertimePay, l.OvertimeExempt, l.Gross, l.InsuranceBase, l.SocialInsurance, l.HealthInsurance, l.UnemploymentInsurance,
        l.EmployerSocialInsurance, l.EmployerHealthInsurance, l.EmployerUnemploymentInsurance, l.EmployerUnionFee, l.Dependants, l.TaxableIncome, (int)l.TaxMethod, l.PersonalIncomeTax, l.Net];

    private static void Check(PayrollRunLineInput l, int n, decimal standardDays, int decimals)
    {
        if (l.ActualDays < 0 || l.ActualDays > standardDays) throw Invalid($"Dòng {n}: ngày công thực tế phải từ 0 đến {standardDays.Vn()}; công làm thêm ghi ở cột giờ làm thêm.");
        decimal[] hours = [l.OvertimeWeekdayHours, l.OvertimeWeekendHours, l.OvertimeHolidayHours, l.NightHours];
        if (hours.Any(h => h is < 0 or > 744)) throw Invalid($"Dòng {n}: số giờ không hợp lệ.");
        if (hours.Append(l.ActualDays).Any(h => !MoneyMath.HasAtMostDecimals(h, 2))) throw Invalid($"Dòng {n}: ngày công, số giờ tối đa 2 chữ số thập phân.");
        decimal[] money = [l.Bonus, l.ExemptOther, l.Deduction, l.InsuranceBaseOverride ?? 0, l.TaxOverride ?? 0];
        if (money.Any(m => m < 0 || !MoneyMath.HasAtMostDecimals(m, decimals))) throw Invalid($"Dòng {n}: số tiền không được âm và tối đa {decimals} chữ số thập phân.");
    }

    // ------------------------------------------------------------------ đọc

    private static DomainException Missing() => new(ErrorCodes.NotFound, "Bảng lương không tồn tại.");

    private async Task<InternalPayrollRun> LoadAsync(SessionContext ctx, Guid id, long rowVersion)
    {
        var run = await db.InternalPayrollRuns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == ctx.CompanyId) ?? throw Missing();
        TaxText.Version(run.RowVersion, rowVersion);
        return run;
    }

    private Task<PayrollInsurancePolicy?> PolicyAtAsync(Guid companyId, DateOnly at)
        => db.PayrollInsurancePolicies.AsNoTracking().Where(p => p.CompanyId == companyId && p.VoidedAt == null && p.EffectiveFrom <= at).OrderByDescending(p => p.EffectiveFrom).FirstOrDefaultAsync();

    /// <summary>Mức lương của từng người trong kỳ: mức có hiệu lực muộn nhất, tính cả người nghỉ giữa kỳ.</summary>
    private async Task<Dictionary<Guid, EmployeeCompensation>> CompensationAtAsync(Guid companyId, DateOnly from, DateOnly to, List<Guid>? employees)
        => (await db.EmployeeCompensations.AsNoTracking().Where(c => c.CompanyId == companyId && c.VoidedAt == null && c.EffectiveFrom <= to && (c.EffectiveTo == null || c.EffectiveTo >= from) && (employees == null || employees.Contains(c.EmployeeId))).ToListAsync())
            .GroupBy(c => c.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.EffectiveFrom).First());

    private async Task RequireReferencesAsync(SessionContext ctx, IEnumerable<(int LineNo, PayrollExpenseGroup Group, Guid? CostObject, Guid? Project)> rows)
    {
        var probe = new PayrollSheet { Lines = rows.Select(r => new PayrollSheetLine { LineNo = r.LineNo, ExpenseGroup = r.Group, CostObjectId = r.CostObject, ConstructionProjectId = r.Project }).ToList() };
        if (probe.Lines.FirstOrDefault(l => !Enum.IsDefined(l.ExpenseGroup)) is { } odd) throw Invalid($"Dòng {odd.LineNo}: nhóm chi phí không hợp lệ.");
        if (await payroll.ReferenceProblemsAsync(ctx.CompanyId, probe) is { Count: > 0 } wrong) throw Invalid($"Dòng {wrong[0].LineNo}: {wrong[0].Message}");
    }

    private async Task RequireDeadVoucherAsync(InternalPayrollRun run)
    {
        var v = await (from s in db.PayrollSheets join x in db.Vouchers on s.VoucherId equals x.Id where s.Id == run.SheetId select new { x.Number, x.Status }).AsNoTracking().FirstAsync();
        if (v.Status is not (VoucherStatus.Cancelled or VoucherStatus.Reversed)) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ lương {v.Number} còn hiệu lực; hủy hoặc đảo chứng từ đó trước.");
    }

    private async Task<int> DecimalsAsync(Guid companyId)
        => await (from c in db.Companies join x in db.Currencies on c.FunctionalCurrency equals x.Code where c.Id == companyId select x.DecimalPlaces).FirstAsync();

    private async Task<Dictionary<Guid, (string Code, string Name)>> NamesAsync(InternalPayrollRun run)
    {
        var ids = run.Lines.Select(l => l.EmployeeId).ToList();
        return await db.BusinessPartners.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => (p.Code, p.Name));
    }

    private sealed record VoucherInfo(Guid Id, string Number, VoucherStatus Status);

    private async Task<Dictionary<Guid, VoucherInfo>> VouchersAsync(IReadOnlyList<InternalPayrollRun> runs)
    {
        var ids = runs.Where(r => r.SheetId is not null).Select(r => r.SheetId!.Value).ToList();
        return await (from s in db.PayrollSheets join v in db.Vouchers on s.VoucherId equals v.Id where ids.Contains(s.Id) select new { s.Id, V = new VoucherInfo(v.Id, v.Number, v.Status) }).AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.V);
    }

    private static PayrollRunRow Row(InternalPayrollRun r, Dictionary<Guid, VoucherInfo> vouchers)
    {
        var v = r.SheetId is { } s ? vouchers.GetValueOrDefault(s) : null;
        return new PayrollRunRow(r.Id, r.Number, r.Version, r.PeriodFrom, r.PeriodTo, r.PostingDate, r.PayDate, r.Description, r.Status.ToString(), r.SheetId, v?.Id, v?.Number, v?.Status.ToString(),
            r.Status == PayrollRunStatus.Confirmed && v?.Status is VoucherStatus.Cancelled or VoucherStatus.Reversed, r.Lines.Count, r.Lines.Sum(l => l.Gross), r.Lines.Sum(l => l.Net), r.RowVersion);
    }
}
