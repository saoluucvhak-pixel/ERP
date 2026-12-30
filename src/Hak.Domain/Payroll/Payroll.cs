namespace Hak.Domain.Payroll;

/// <summary>
/// A payroll sheet received from the payroll system (JSON package, document_type "payroll"). Append-only evidence: a corrected
/// payroll arrives as a new source_version after the previous voucher was cancelled or reversed. Whether the sheet counts in
/// reports follows the status of its voucher (only Posted counts).
/// </summary>
public sealed class PayrollSheet
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string SourceSystem { get; set; } = "";
    public string SourceId { get; set; } = "";
    public string SourceVersion { get; set; } = "";
    public string PackageId { get; set; } = "";
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public DateOnly PostingDate { get; set; }
    public string Description { get; set; } = "";
    public Guid VoucherId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public List<PayrollSheetLine> Lines { get; set; } = [];
}

/// <summary>
/// Nhóm chi phí lương. Production giữ cho gói cũ chưa tách; DirectLabor là nhân công trực tiếp, FactoryOverhead là nhân viên quản lý phân xưởng, Construction là ban quản lý dự án, công trình đang xây dựng.
/// Vai trò tài khoản của từng nhóm khai ở <see cref="PayrollAccounts"/>.
/// </summary>
public enum PayrollExpenseGroup { General = 1, Production = 2, Selling = 3, Admin = 4, DirectLabor = 5, FactoryOverhead = 6, Construction = 7 }

public static class PayrollAccounts
{
    /// <summary>
    /// Vai trò tài khoản chi phí của một nhóm, theo thứ tự tìm: vai trò riêng trước, chưa khai thì dùng vai trò sau. Nhóm công trình không có vai trò thay thế,
    /// vì ghi chi phí đầu tư xây dựng vào chi phí quản lý là sai mà không ai thấy.
    /// </summary>
    public static IReadOnlyList<string> ExpenseRoles(PayrollExpenseGroup group) => group switch
    {
        PayrollExpenseGroup.Production => ["PAYROLL_EXPENSE_PRODUCTION", "PAYROLL_EXPENSE_GENERAL"],
        PayrollExpenseGroup.DirectLabor => ["PAYROLL_EXPENSE_DIRECT_LABOR", "PAYROLL_EXPENSE_PRODUCTION", "PAYROLL_EXPENSE_GENERAL"],
        PayrollExpenseGroup.FactoryOverhead => ["PAYROLL_EXPENSE_FACTORY_OVERHEAD", "PAYROLL_EXPENSE_PRODUCTION", "PAYROLL_EXPENSE_GENERAL"],
        PayrollExpenseGroup.Selling => ["PAYROLL_EXPENSE_SELLING", "PAYROLL_EXPENSE_GENERAL"],
        PayrollExpenseGroup.Admin => ["PAYROLL_EXPENSE_ADMIN", "PAYROLL_EXPENSE_GENERAL"],
        PayrollExpenseGroup.Construction => ["PAYROLL_EXPENSE_CONSTRUCTION"],
        _ => ["PAYROLL_EXPENSE_GENERAL"],
    };

    /// <summary>Tài khoản chi phí của một nhóm; null khi chưa khai vai trò nào dùng được.</summary>
    public static Guid? Expense(IReadOnlyDictionary<string, Guid> roles, PayrollExpenseGroup group)
        => ExpenseRoles(group).Where(roles.ContainsKey).Select(r => (Guid?)roles[r]).FirstOrDefault();

    /// <summary>Mã nhóm trong gói JSON.</summary>
    public static string Code(PayrollExpenseGroup group) => group switch
    {
        PayrollExpenseGroup.DirectLabor => "DIRECT_LABOR", PayrollExpenseGroup.FactoryOverhead => "FACTORY_OVERHEAD", _ => group.ToString().ToUpperInvariant(),
    };

    public static PayrollExpenseGroup Parse(string code) => Enum.GetValues<PayrollExpenseGroup>().First(g => Code(g) == code);

    public static bool IsProduction(PayrollExpenseGroup group) => group is PayrollExpenseGroup.Production or PayrollExpenseGroup.DirectLabor or PayrollExpenseGroup.FactoryOverhead;
}

/// <summary>One employee on a payroll sheet. Gross − employee deductions = Net (checked on import).</summary>
public sealed class PayrollSheetLine
{
    public Guid Id { get; set; }
    public Guid SheetId { get; set; }
    public Guid CompanyId { get; set; }
    public int LineNo { get; set; }
    public Guid EmployeeId { get; set; }
    public PayrollExpenseGroup ExpenseGroup { get; set; }
    public decimal Gross { get; set; }
    public decimal SocialInsurance { get; set; }
    public decimal HealthInsurance { get; set; }
    public decimal UnemploymentInsurance { get; set; }
    public decimal PersonalIncomeTax { get; set; }
    public decimal OtherDeduction { get; set; }
    public decimal Net { get; set; }
    public decimal EmployerSocialInsurance { get; set; }
    public decimal EmployerHealthInsurance { get; set; }
    public decimal EmployerUnemploymentInsurance { get; set; }
    public decimal EmployerUnionFee { get; set; }
    /// <summary>Đối tượng tính giá thành chịu chi phí của người này (chỉ nhóm sản xuất).</summary>
    public Guid? CostObjectId { get; set; }
    /// <summary>Công trình xây dựng cơ bản chịu chi phí của người này (chỉ nhóm công trình).</summary>
    public Guid? ConstructionProjectId { get; set; }
    /// <summary>Bộ phận nhận chi phí lương, bảo hiểm doanh nghiệp đóng của người này.</summary>
    public Guid? CostCenterId { get; set; }
    /// <summary>Khoản tạm ứng, phải thu đang mở của người này được trừ bằng <see cref="OtherDeduction"/>.</summary>
    public Guid? SettleJournalLineId { get; set; }

    public decimal EmployeeDeductions => SocialInsurance + HealthInsurance + UnemploymentInsurance + PersonalIncomeTax + OtherDeduction;
    public decimal EmployerContributions => EmployerSocialInsurance + EmployerHealthInsurance + EmployerUnemploymentInsurance + EmployerUnionFee;
}
