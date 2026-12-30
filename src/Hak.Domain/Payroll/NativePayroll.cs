using Hak.Domain.Common;
using Hak.Domain.Tax;

namespace Hak.Domain.Payroll;

/// <summary>Phần tiền làm thêm giờ, làm đêm được miễn thuế TNCN. Người khai tham số phải chọn, phần mềm không tự chọn.</summary>
public enum OvertimeExemption
{
    /// <summary>Chỉ phần trả cao hơn giờ làm việc bình thường.</summary>
    PremiumOnly = 1,
    /// <summary>Toàn bộ tiền làm thêm giờ, làm đêm trong mức pháp luật lao động cho phép.</summary>
    Whole = 2,
}

/// <summary>Tỷ lệ, mức trần bảo hiểm và tham số tính lương theo ngày hiệu lực, do người dùng khai theo văn bản. Không sửa, không xóa; khai sai thì hủy rồi khai lại.</summary>
public sealed class PayrollInsurancePolicy
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public decimal EmployeeSocialPercent { get; set; }
    public decimal EmployeeHealthPercent { get; set; }
    public decimal EmployeeUnemploymentPercent { get; set; }
    public decimal EmployerSocialPercent { get; set; }
    public decimal EmployerHealthPercent { get; set; }
    public decimal EmployerUnemploymentPercent { get; set; }
    public decimal EmployerUnionPercent { get; set; }
    /// <summary>Mức tiền lương tháng cao nhất để đóng BHXH, BHYT (và kinh phí công đoàn).</summary>
    public decimal SocialHealthCap { get; set; }
    /// <summary>Mức tiền lương tháng cao nhất để đóng BHTN.</summary>
    public decimal UnemploymentCap { get; set; }
    /// <summary>Thuế suất toàn phần của cá nhân cư trú không có hợp đồng từ ba tháng trở lên, áp cho lần trả từ <see cref="FlatTaxThreshold"/>.</summary>
    public decimal FlatTaxPercent { get; set; }
    public decimal FlatTaxThreshold { get; set; }
    public decimal NonResidentTaxPercent { get; set; }
    public decimal HoursPerDay { get; set; }
    /// <summary>Tiền làm thêm so với giờ bình thường (%): ngày thường, ngày nghỉ hằng tuần, ngày lễ tết.</summary>
    public decimal OvertimeWeekdayPercent { get; set; }
    public decimal OvertimeWeekendPercent { get; set; }
    public decimal OvertimeHolidayPercent { get; set; }
    /// <summary>Phần trả thêm cho giờ làm đêm (%), ngoài lương giờ bình thường đã có trong lương tháng.</summary>
    public decimal NightExtraPercent { get; set; }
    public decimal OvertimeMonthlyLimit { get; set; }
    public decimal OvertimeYearlyLimit { get; set; }
    public OvertimeExemption OvertimeExemption { get; set; }
    /// <summary>Văn bản làm căn cứ cho tỷ lệ, mức trần đã khai.</summary>
    public string LegalBasis { get; set; } = "";
    /// <summary>Căn cứ miễn thuế tiền làm thêm giờ, ghi vào từng khoản miễn thuế sinh ra.</summary>
    public string OvertimeBasis { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

/// <summary>Mức lương, phụ cấp của một người theo ngày hiệu lực. Không sửa; thay đổi thì khai mức mới, khai sai thì hủy.</summary>
public sealed class EmployeeCompensation
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    /// <summary>Lương thỏa thuận một tháng đủ công, căn cứ tính lương ngày công và làm thêm giờ.</summary>
    public decimal AgreedSalary { get; set; }
    /// <summary>Tiền lương làm căn cứ đóng bảo hiểm (chưa áp trần).</summary>
    public decimal InsuranceSalary { get; set; }
    public decimal TaxableAllowance { get; set; }
    public decimal ExemptAllowance { get; set; }
    /// <summary>Căn cứ miễn thuế của phụ cấp; bắt buộc khi có <see cref="ExemptAllowance"/>.</summary>
    public string? ExemptBasis { get; set; }
    /// <summary>Phụ cấp tính theo ngày công thực tế; không thì trả đủ tháng.</summary>
    public bool AllowanceByDays { get; set; }
    public bool JoinsSocialHealth { get; set; } = true;
    public bool JoinsUnemployment { get; set; } = true;
    public PayrollExpenseGroup ExpenseGroup { get; set; }
    public Guid? CostObjectId { get; set; }
    public Guid? ConstructionProjectId { get; set; }
    /// <summary>Bộ phận nhận chi phí lương của người này từ ngày hiệu lực (anh duyệt 30/12/2026).</summary>
    public Guid? CostCenterId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

public enum PayrollRunStatus { Draft = 1, Confirmed = 2, Cancelled = 3 }

/// <summary>
/// Bảng tính lương lập trên HAK. Khi xác nhận sinh một <see cref="PayrollSheet"/> và chứng từ nháp; chứng từ đó bị hủy hoặc đảo thì mở lại được với <see cref="Version"/> tăng thêm,
/// vì mỗi phiên bản bảng lương chỉ dùng một lần.
/// </summary>
public sealed class InternalPayrollRun
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public int Version { get; set; } = 1;
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public DateOnly PostingDate { get; set; }
    /// <summary>Ngày dự kiến trả lương: quyết định biểu thuế, người phụ thuộc và khoản giảm trừ của tháng nào.</summary>
    public DateOnly PayDate { get; set; }
    public string Description { get; set; } = "";
    public decimal StandardDays { get; set; }
    public PayrollRunStatus Status { get; set; } = PayrollRunStatus.Draft;
    public Guid? SheetId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public Guid? ConfirmedBy { get; set; }
    public string? CancelReason { get; set; }
    public long RowVersion { get; set; } = 1;
    public List<InternalPayrollLine> Lines { get; set; } = [];
}

/// <summary>Cách tính thuế TNCN đã dùng cho một người.</summary>
public enum PayrollTaxMethod { Unknown = 0, Progressive = 1, Flat = 2, NonResident = 3, BelowThreshold = 4, Adjusted = 5 }

/// <summary>Một người trên bảng tính lương: phần nhập (công, làm thêm, thưởng, trừ tạm ứng, điều chỉnh) và phần phần mềm tính.</summary>
public sealed class InternalPayrollLine
{
    public Guid Id { get; set; }
    public Guid RunId { get; set; }
    public Guid CompanyId { get; set; }
    public int LineNo { get; set; }
    public Guid EmployeeId { get; set; }
    public PayrollExpenseGroup ExpenseGroup { get; set; }
    public Guid? CostObjectId { get; set; }
    public Guid? ConstructionProjectId { get; set; }
    public Guid? CostCenterId { get; set; }

    public decimal ActualDays { get; set; }
    public decimal OvertimeWeekdayHours { get; set; }
    public decimal OvertimeWeekendHours { get; set; }
    public decimal OvertimeHolidayHours { get; set; }
    public decimal NightHours { get; set; }
    public decimal Bonus { get; set; }
    public decimal ExemptOther { get; set; }
    public string? ExemptOtherBasis { get; set; }
    public decimal Deduction { get; set; }
    public Guid? SettleJournalLineId { get; set; }
    /// <summary>Kế toán sửa căn cứ đóng bảo hiểm hoặc số thuế của tháng; phải ghi lý do.</summary>
    public decimal? InsuranceBaseOverride { get; set; }
    public decimal? TaxOverride { get; set; }
    public string? AdjustReason { get; set; }

    public decimal Salary { get; set; }
    public decimal Allowance { get; set; }
    public decimal ExemptAllowance { get; set; }
    public decimal OvertimePay { get; set; }
    public decimal OvertimeExempt { get; set; }
    public decimal Gross { get; set; }
    public decimal InsuranceBase { get; set; }
    public decimal SocialInsurance { get; set; }
    public decimal HealthInsurance { get; set; }
    public decimal UnemploymentInsurance { get; set; }
    public decimal EmployerSocialInsurance { get; set; }
    public decimal EmployerHealthInsurance { get; set; }
    public decimal EmployerUnemploymentInsurance { get; set; }
    public decimal EmployerUnionFee { get; set; }
    public int Dependants { get; set; }
    /// <summary>Thu nhập tính thuế của tháng, sau giảm trừ.</summary>
    public decimal TaxableIncome { get; set; }
    public PayrollTaxMethod TaxMethod { get; set; }
    public decimal PersonalIncomeTax { get; set; }
    public decimal Net { get; set; }

    public decimal Exempt => ExemptAllowance + OvertimeExempt + ExemptOther;
}

/// <summary>Dữ kiện thuế của một người trong tháng trả lương.</summary>
/// <param name="Resident">Null khi chưa có hồ sơ thuế: không tự đoán cách tính.</param>
/// <param name="Relief">Từ thiện, hưu trí tự nguyện được trừ trong tháng (đã áp mức trần).</param>
public sealed record PayrollTaxFacts(bool? Resident, bool HasContract, int Dependants, decimal Relief, PitParameters? Parameters);

/// <param name="Blocking">Phải xử lý trước khi xác nhận bảng lương; false là điều cần biết.</param>
public sealed record PayrollProblem(string Message, bool Blocking = true);

/// <summary>Tính một dòng lương. Mọi tỷ lệ, mức trần lấy từ tham số đã khai và biểu thuế theo năm; ở đây chỉ có công thức.</summary>
public static class PayrollCalculator
{
    /// <summary>Tính lại toàn bộ phần kết quả của dòng. Trả về các vấn đề phải xử lý trước khi xác nhận.</summary>
    /// <param name="overtimeUsed">Số giờ làm thêm của người này đã xác nhận ở các bảng lương trước trong năm.</param>
    public static List<PayrollProblem> Run(InternalPayrollLine l, EmployeeCompensation c, PayrollInsurancePolicy p, PayrollTaxFacts tax, decimal standardDays, decimal overtimeUsed, int decimals)
    {
        var problems = new List<PayrollProblem>();
        decimal Round(decimal v) => Math.Round(v, decimals, MidpointRounding.AwayFromZero);
        decimal Percent(decimal whole, decimal percent) => Round(whole * percent / 100m);
        var byDays = standardDays > 0 ? l.ActualDays / standardDays : 0m;

        l.Salary = Round(c.AgreedSalary * byDays);
        l.Allowance = Round(c.TaxableAllowance * (c.AllowanceByDays ? byDays : 1m));
        l.ExemptAllowance = Round(c.ExemptAllowance * (c.AllowanceByDays ? byDays : 1m));

        var hour = standardDays > 0 && p.HoursPerDay > 0 ? c.AgreedSalary / standardDays / p.HoursPerDay : 0m;
        var overtimeHours = l.OvertimeWeekdayHours + l.OvertimeWeekendHours + l.OvertimeHolidayHours;
        var overtime = hour * (l.OvertimeWeekdayHours * p.OvertimeWeekdayPercent + l.OvertimeWeekendHours * p.OvertimeWeekendPercent + l.OvertimeHolidayHours * p.OvertimeHolidayPercent) / 100m;
        var night = hour * l.NightHours * p.NightExtraPercent / 100m;
        l.OvertimePay = Round(overtime + night);
        // Giờ làm thêm vượt mức pháp luật lao động cho phép không được miễn thuế: chỉ miễn theo tỷ lệ số giờ trong mức.
        var allowed = Math.Max(0m, Math.Min(overtimeHours, Math.Min(p.OvertimeMonthlyLimit, p.OvertimeYearlyLimit - overtimeUsed)));
        var within = overtimeHours > 0 ? allowed / overtimeHours : 0m;
        l.OvertimeExempt = p.OvertimeExemption == OvertimeExemption.Whole
            ? Math.Min(l.OvertimePay + l.Salary, Round(overtime * within + night + hour * l.NightHours))      // giờ đêm: gồm cả lương giờ bình thường đã nằm trong lương tháng
            : Math.Min(l.OvertimePay, Round((overtime - hour * overtimeHours) * within + night));
        l.OvertimeExempt = Math.Max(0m, l.OvertimeExempt);
        if (overtimeHours > allowed) problems.Add(new($"Làm thêm {overtimeHours.Vn()} giờ, vượt mức còn được miễn thuế {allowed.Vn()} giờ; phần vượt tính thuế.", false));

        l.Gross = l.Salary + l.Allowance + l.ExemptAllowance + l.OvertimePay + l.Bonus + l.ExemptOther;

        l.InsuranceBase = l.InsuranceBaseOverride ?? c.InsuranceSalary;
        var (social, unemployment) = (c.JoinsSocialHealth ? Math.Min(l.InsuranceBase, p.SocialHealthCap) : 0m, c.JoinsUnemployment ? Math.Min(l.InsuranceBase, p.UnemploymentCap) : 0m);
        l.SocialInsurance = Percent(social, p.EmployeeSocialPercent); l.HealthInsurance = Percent(social, p.EmployeeHealthPercent); l.UnemploymentInsurance = Percent(unemployment, p.EmployeeUnemploymentPercent);
        l.EmployerSocialInsurance = Percent(social, p.EmployerSocialPercent); l.EmployerHealthInsurance = Percent(social, p.EmployerHealthPercent);
        l.EmployerUnemploymentInsurance = Percent(unemployment, p.EmployerUnemploymentPercent); l.EmployerUnionFee = Percent(social, p.EmployerUnionPercent);

        var insurance = l.SocialInsurance + l.HealthInsurance + l.UnemploymentInsurance;
        var income = Math.Max(0m, l.Gross - l.Exempt);
        l.Dependants = tax.Dependants;
        (l.TaxMethod, l.TaxableIncome, l.PersonalIncomeTax) = (tax.Resident, tax.HasContract, tax.Parameters) switch
        {
            (null, _, _) => (PayrollTaxMethod.Unknown, 0m, 0m),
            (false, _, _) => (PayrollTaxMethod.NonResident, income, Percent(income, p.NonResidentTaxPercent)),
            (true, false, _) => income >= p.FlatTaxThreshold ? (PayrollTaxMethod.Flat, income, Percent(income, p.FlatTaxPercent)) : (PayrollTaxMethod.BelowThreshold, income, 0m),
            (true, true, { } y) => Progressive(y),
            _ => (PayrollTaxMethod.Unknown, 0m, 0m),
        };
        (PayrollTaxMethod, decimal, decimal) Progressive(PitParameters y)
        {
            var taxable = Math.Max(0m, income - insurance - y.SelfDeduction - tax.Dependants * y.DependantDeduction - tax.Relief);
            return (PayrollTaxMethod.Progressive, taxable, PitCalculator.MonthlyTax(y, taxable));
        }
        if (l.TaxOverride is { } fixedTax) (l.TaxMethod, l.PersonalIncomeTax) = (PayrollTaxMethod.Adjusted, fixedTax);
        else if (l.TaxMethod == PayrollTaxMethod.Unknown) problems.Add(new(tax.Resident is null ? "Chưa có hồ sơ thuế TNCN (cư trú, hợp đồng) nên chưa tính được thuế." : "Chưa có biểu thuế của năm trả lương."));

        l.Net = l.Gross - insurance - l.PersonalIncomeTax - l.Deduction;
        if (l.Net < 0) problems.Add(new($"Các khoản trừ lớn hơn thu nhập {(-l.Net).Vn()}."));
        return problems;
    }
}
