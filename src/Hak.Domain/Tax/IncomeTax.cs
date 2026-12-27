using Hak.Domain.Common;

namespace Hak.Domain.Tax;

/// <summary>Khoản điều chỉnh từ lợi nhuận kế toán sang thu nhập chịu thuế (TNDN) của một năm, gắn với một chỉ tiêu nguồn CIT.ADJ.*. Bắt buộc có căn cứ.</summary>
public sealed class CitAdjustment
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int Year { get; set; }
    /// <summary>Mã chỉ tiêu nhận số: B2 đến B7, B9 đến B12, C2.</summary>
    public string Indicator { get; set; } = "";
    public decimal Amount { get; set; }
    public string Description { get; set; } = "";
    public string LegalBasis { get; set; } = "";
    public string? Evidence { get; set; }
    public Guid? VoucherId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

/// <summary>Số lỗ tính thuế của một năm được chuyển sang các năm sau, và phần đã chuyển ở từng năm.</summary>
public sealed class CitLoss
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int LossYear { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Chứng cứ: tờ khai quyết toán đã nộp, biên bản thanh tra…</summary>
    public string Reference { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

public sealed class CitLossUse
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LossId { get; set; }
    public int Year { get; set; }
    public decimal Amount { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

/// <summary>
/// Một hoạt động, dự án được hưởng ưu đãi thuế TNDN trong một năm (dòng của phụ lục 03-3A). Mức thuế suất, thời gian và điều kiện do người lập khai theo căn cứ pháp lý; phần mềm chỉ tính các ô có công thức.
/// Sửa bằng cách hủy có lý do rồi khai lại.
/// </summary>
public sealed class CitIncentive
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int Year { get; set; }
    public string Kind { get; set; } = "";
    public string UnitName { get; set; } = "";
    public string? UnitTaxCode { get; set; }
    public string? TaxAuthority { get; set; }
    /// <summary>Đơn vị phụ thuộc, địa điểm kinh doanh khác tỉnh: phải khai thêm mục B của phụ lục.</summary>
    public bool OtherProvince { get; set; }
    /// <summary>Điều kiện hưởng ưu đãi và căn cứ pháp lý.</summary>
    public string Condition { get; set; } = "";
    public string? ProjectName { get; set; }
    public string? ProjectCode { get; set; }
    public string? Field { get; set; }
    public string? ExpansionCriteria { get; set; }
    public int? RateYears { get; set; }
    public int? RateFrom { get; set; }
    public int? ReliefYears { get; set; }
    public int? ReliefFrom { get; set; }
    public decimal Revenue { get; set; }
    public decimal Cost { get; set; }
    public decimal ExemptIncome { get; set; }
    public decimal LossOffset { get; set; }
    public decimal StandardRate { get; set; }
    public decimal IncentiveRate { get; set; }
    /// <summary>Phần trăm thuế được miễn, giảm trên số thuế tính theo thuế suất ưu đãi: 0 = không, 100 = miễn, còn lại là giảm.</summary>
    public decimal ReliefPercent { get; set; }
    public decimal PriorOverpaid { get; set; }
    public decimal PaidInYear { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }

    /// <summary>Doanh thu trừ chi phí, thu nhập miễn thuế và lỗ được chuyển, bù trừ.</summary>
    public decimal TaxableIncome => Math.Max(0m, Revenue - Cost - ExemptIncome - LossOffset);
    public decimal StandardTax => Round(TaxableIncome * StandardRate / 100m);
    public decimal IncentiveTax => Round(TaxableIncome * IncentiveRate / 100m);
    public decimal RateSaving => StandardTax - IncentiveTax;
    public decimal Exempted => ReliefPercent == 100m ? IncentiveTax : 0m;
    public decimal Reduced => ReliefPercent is > 0 and < 100 ? Round(IncentiveTax * ReliefPercent / 100m) : 0m;
    public decimal TotalSaving => RateSaving + Exempted + Reduced;
    public decimal Payable => StandardTax - TotalSaving;
    private static decimal Round(decimal v) => Math.Round(v, 0, MidpointRounding.AwayFromZero);
}

public enum CitUnitKind { HeadOffice = 1, Dependent = 2, Hydropower = 3 }

/// <summary>Trụ sở hoặc đơn vị phụ thuộc, địa điểm kinh doanh khác tỉnh được phân bổ thuế TNDN trong một năm (dòng của phụ lục 03-8). Chi phí không gồm chi phí của hoạt động được ưu đãi.</summary>
public sealed class CitAllocationUnit
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int Year { get; set; }
    public CitUnitKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string? TaxCode { get; set; }
    public string? Ward { get; set; }
    public string? Province { get; set; }
    public string? TaxAuthority { get; set; }
    public decimal Cost { get; set; }
    public decimal PriorOverpaid { get; set; }
    public decimal PaidInYear { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

public static class CitRules
{
    /// <summary>Lỗ được chuyển toàn bộ và liên tục không quá 5 năm kể từ năm tiếp theo năm phát sinh lỗ (Điều 16 Luật 67/2025/QH15, Điều 7 Nghị định 320/2025/NĐ-CP).</summary>
    public const int LossCarryYears = 5;
    /// <summary>Hạn nộp hồ sơ quyết toán của năm dương lịch: 31/3 năm sau. Thuế nộp sau ngày này không tính là đã tạm nộp trên 03/TNDN.</summary>
    public static DateOnly FinalizationDue(int year) => new(year + 1, 3, 31);

    /// <summary>Tổng số tạm nộp bốn quý không thấp hơn 80% số phải nộp theo quyết toán (khoản 2 Điều 24 Nghị định 252/2026).</summary>
    public const decimal ProvisionalRatio = 0.80m;
    public static readonly string[] AdjustmentIndicators = ["B2", "B3", "B4", "B5", "B6", "B7", "B9", "B10", "B11", "B12", "C2"];

    public static int LastUseYear(int lossYear) => lossYear + LossCarryYears;
    public static bool CanUse(int lossYear, int year) => year > lossYear && year <= LastUseYear(lossYear);

    /// <summary>Đề xuất chuyển lỗ: năm cũ trước, không quá thu nhập còn lại, bỏ qua lỗ đã hết hạn.</summary>
    public static IReadOnlyList<(Guid LossId, decimal Amount)> SuggestUse(IEnumerable<(Guid Id, int LossYear, decimal Remaining)> losses, int year, decimal income)
    {
        var result = new List<(Guid, decimal)>();
        foreach (var l in losses.Where(l => l.Remaining > 0 && CanUse(l.LossYear, year)).OrderBy(l => l.LossYear))
        {
            var take = Math.Min(l.Remaining, income);
            if (take <= 0) break;
            result.Add((l.Id, take)); income -= take;
        }
        return result;
    }

    /// <summary>Số còn thiếu so với mức tạm nộp tối thiểu.</summary>
    public static decimal ProvisionalShortfall(decimal finalTax, decimal paidInTime) => Math.Max(0m, Math.Round(finalTax * ProvisionalRatio, 0, MidpointRounding.AwayFromZero) - paidInTime);
}

/// <summary>Hồ sơ thuế TNCN của một người theo thời gian hiệu lực.</summary>
public sealed class PitProfile
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool Resident { get; set; } = true;
    public bool HasContract { get; set; } = true;
    public bool AuthorizesSettlement { get; set; }
    public string? TaxCode { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

/// <summary>Người phụ thuộc đăng ký giảm trừ, tính theo tháng có hiệu lực.</summary>
public sealed class PitDependant
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public string FullName { get; set; } = "";
    public string? TaxCode { get; set; }
    public string Relationship { get; set; } = "";
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public string? Evidence { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

public enum PitIncomeKind
{
    /// <summary>Thu nhập từ tiền lương, tiền công trả ngoài bảng lương (thù lao, thưởng trả riêng).</summary>
    Other = 1,
    /// <summary>Phần miễn thuế, không chịu thuế nằm trong một bảng lương: trừ khỏi thu nhập chịu thuế của bảng lương đó.</summary>
    ExemptInSheet = 2,
    /// <summary>Thu nhập và thuế đã khấu trừ ở tổ chức cũ của người được điều chuyển; chỉ vào quyết toán năm.</summary>
    PriorOrganisation = 3,
    /// <summary>Đóng góp từ thiện, nhân đạo, khuyến học có chứng từ: trừ vào thu nhập tính thuế của năm đóng góp, không chuyển sang năm sau.</summary>
    Charity = 4,
    /// <summary>Đóng quỹ hưu trí tự nguyện, bảo hiểm hưu trí: trừ vào thu nhập tính thuế, không quá mức mỗi tháng của <see cref="PitParameters.PensionMonthlyCap"/>.</summary>
    VoluntaryPension = 5,
}

public sealed class PitIncomeItem
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public PitIncomeKind Kind { get; set; }
    /// <summary>Ngày trả thu nhập (với <see cref="PitIncomeKind.ExemptInSheet"/> chỉ để tham khảo: tính theo bảng lương).</summary>
    public DateOnly PaidDate { get; set; }
    public Guid? SheetId { get; set; }
    public decimal Amount { get; set; }
    public decimal Insurance { get; set; }
    public decimal TaxWithheld { get; set; }
    public string Description { get; set; } = "";
    public string? LegalBasis { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
}

public sealed record PitBracket(decimal? UpTo, decimal Rate);
public sealed record PitParameters(string Key, int FromYear, int? ToYear, decimal SelfDeduction, decimal DependantDeduction, decimal SmallExemption, IReadOnlyList<PitBracket> Brackets, string Basis, IReadOnlyList<string> Sources, string? Note = null,
    decimal PensionMonthlyCap = 0, string? ReliefBasis = null, IReadOnlyList<string>? ReliefSources = null);

public static class PitCalculator
{
    /// <summary>
    /// Phần của một bảng lương thuộc kỳ [từ, đến] theo TIỀN THỰC TRẢ: lũy kế đến cuối kỳ trừ lũy kế trước kỳ. Một bảng lương trả nhiều đợt cộng lại đúng bằng số của bảng lương,
    /// đợt trả hết nhận phần dư làm tròn; chưa trả thì chưa tính.
    /// </summary>
    public static decimal Portion(decimal whole, decimal net, decimal paidBefore, decimal paidThrough) => Cumulative(whole, net, paidThrough) - Cumulative(whole, net, paidBefore);

    private static decimal Cumulative(decimal whole, decimal net, decimal paid)
        => paid <= 0 ? 0m : paid >= net ? whole : Math.Round(whole * paid / net, 0, MidpointRounding.AwayFromZero);

    /// <summary>Thuế năm theo biểu lũy tiến từng phần.</summary>
    public static decimal AnnualTax(PitParameters p, decimal taxable)
    {
        decimal tax = 0, floor = 0;
        foreach (var b in p.Brackets)
        {
            if (taxable <= floor) break;
            var top = Math.Min(taxable, b.UpTo ?? taxable);
            tax += (top - floor) * b.Rate / 100m;
            floor = b.UpTo ?? taxable;
        }
        return Math.Round(tax, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>Thuế khấu trừ của một tháng: biểu năm chia 12.</summary>
    public static decimal MonthlyTax(PitParameters p, decimal taxable) => AnnualTax(p with { Brackets = p.Brackets.Select(b => b with { UpTo = b.UpTo / 12m }).ToList() }, taxable);

    /// <summary>Hưu trí tự nguyện được trừ: cộng theo từng tháng đóng, mỗi tháng không quá mức trần.</summary>
    public static decimal PensionRelief(PitParameters p, IEnumerable<(DateOnly Date, decimal Amount)> contributions)
        => contributions.GroupBy(c => (c.Date.Year, c.Date.Month)).Sum(g => Math.Min(g.Sum(c => c.Amount), p.PensionMonthlyCap));

    /// <summary>Số tháng trong năm có ít nhất một ngày hiệu lực.</summary>
    public static int MonthsInYear(int year, DateOnly from, DateOnly? to)
    {
        var a = from.Year < year ? 1 : from.Year > year ? 13 : from.Month;
        var b = to is not { } t || t.Year > year ? 12 : t.Year < year ? 0 : t.Month;
        return Math.Max(0, b - a + 1);
    }

    public static bool Overlaps(DateOnly aFrom, DateOnly? aTo, DateOnly bFrom, DateOnly? bTo) => aFrom <= (bTo ?? DateOnly.MaxValue) && bFrom <= (aTo ?? DateOnly.MaxValue);
    public static void RequireRange(DateOnly from, DateOnly? to) { if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày hết hiệu lực phải từ ngày bắt đầu trở đi."); }
}
