namespace Hak.Domain.Organization;

/// <summary>Cột cũ, từ 27/12/2026 không còn tác dụng: chiết khấu thương mại mua hàng luôn chia hàng còn tồn (giảm tồn kho) và hàng đã xuất (giảm giá vốn). Giữ để đọc được dữ liệu cũ.</summary>
public enum PurchaseRebatePolicy { RevalueInventory = 0, ReduceCogs = 1 }

public sealed class Company
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? TaxCode { get; set; }
    /// <summary>Địa chỉ trụ sở, in ở đầu chứng từ.</summary>
    public string? Address { get; set; }
    /// <summary>ISO 4217 functional (accounting) currency.</summary>
    public string FunctionalCurrency { get; set; } = "VND";
    public Guid RegimeVersionId { get; set; }
    /// <summary>Segregation of duties: approver must differ from creator.</summary>
    public bool RequireDistinctApprover { get; set; } = true;
    /// <summary>Nhà cung cấp mới tạo ở trạng thái chờ duyệt, chưa được đặt hàng cho tới khi người có thẩm quyền duyệt.</summary>
    public bool RequireSupplierApproval { get; set; }
    /// <summary>Nhận hàng bán trả lại và lập hóa đơn giảm giá bán chỉ được trong phạm vi yêu cầu đã duyệt (người có thẩm quyền).</summary>
    public bool RequireSalesAdjustmentApproval { get; set; }
    /// <summary>Cách hạch toán chiết khấu thương mại được hưởng (chiều mua) bằng hóa đơn điều chỉnh: định giá lại hàng còn tồn / giá vốn hàng đã xuất, hoặc ghi giảm giá vốn ngay.</summary>
    public PurchaseRebatePolicy PurchaseRebatePolicy { get; set; }
    /// <summary>Công ty khấu trừ, kê khai GTGT theo quý. Null = chưa khai báo (bảng kiểm coi như theo tháng và nhắc khai báo).</summary>
    public bool? VatQuarterly { get; set; }
    /// <summary>Khấu trừ khác trên bảng lương ghi Có riêng từng người, kể cả khi tài khoản không theo dõi đối tượng. Tài khoản theo dõi đối tượng thì luôn tách.</summary>
    public bool PayrollDeductionPerEmployee { get; set; }
    /// <summary>Chứng từ làm chi phí vượt ngân sách đã duyệt: nhắc (mặc định), chặn hoặc không kiểm tra.</summary>
    public Hak.Domain.Management.BudgetControl BudgetControl { get; set; }
    /// <summary>Ngân hàng mặc định để lấy tỷ giá trong bảng tỷ giá khi đánh giá lại ngoại tệ và dự báo (trùng tên nguồn trong bảng). Trống = chưa chọn.</summary>
    public string? FxQuoteBank { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; }
}

public sealed class Branch
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? ParentId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public long RowVersion { get; set; }
}

public sealed class Currency
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int DecimalPlaces { get; set; }
}

public sealed class FiscalYear
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    /// <summary>Chế độ kế toán của năm này. Null = chế độ hiện hành của công ty (dữ liệu trước khi có trường này).</summary>
    public Guid? RegimeVersionId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public List<AccountingPeriod> Periods { get; set; } = [];

    public bool Contains(DateOnly d) => d >= StartDate && d <= EndDate;
    public bool Overlaps(DateOnly start, DateOnly end) => start <= EndDate && end >= StartDate;
}

public enum PeriodStatus { Open = 1, Locked = 2 }

public sealed class AccountingPeriod
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid FiscalYearId { get; set; }
    public int PeriodNo { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public PeriodStatus Status { get; set; } = PeriodStatus.Open;
    public DateTime? LockedAt { get; set; }
    public Guid? LockedBy { get; set; }
    public long RowVersion { get; set; }

    public bool Contains(DateOnly d) => d >= StartDate && d <= EndDate;

    /// <summary>Calendar-month periods covering [start, end]; first/last may be partial.</summary>
    public static List<AccountingPeriod> MonthlyFor(FiscalYear fy)
    {
        var list = new List<AccountingPeriod>();
        var cursor = fy.StartDate;
        var no = 1;
        while (cursor <= fy.EndDate)
        {
            var monthEnd = new DateOnly(cursor.Year, cursor.Month, DateTime.DaysInMonth(cursor.Year, cursor.Month));
            var end = monthEnd < fy.EndDate ? monthEnd : fy.EndDate;
            list.Add(new AccountingPeriod
            {
                Id = Common.Ids.New(), CompanyId = fy.CompanyId, FiscalYearId = fy.Id,
                PeriodNo = no++, StartDate = cursor, EndDate = end,
            });
            cursor = end.AddDays(1);
        }
        return list;
    }
}
