namespace Hak.Domain.Management;

public enum DeferredDirection
{
    /// <summary>Doanh thu nhận trước phân bổ dần vào doanh thu: Nợ tài khoản chờ phân bổ / Có tài khoản doanh thu.</summary>
    Revenue = 1,
    /// <summary>Chi phí trả trước phân bổ dần vào chi phí: Nợ tài khoản chi phí / Có tài khoản chờ phân bổ.</summary>
    Expense = 2,
}

public enum DeferredMethod { Monthly = 1, Daily = 2 }

public enum DeferredScheduleStatus { Active = 1, Cancelled = 2 }

/// <summary>Một khoản phân bổ nhiều kỳ, lấy số tiền từ một dòng sổ cái đã ghi (dòng Có của doanh thu nhận trước, dòng Nợ của chi phí trả trước).</summary>
public sealed class DeferredSchedule
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public DeferredDirection Direction { get; set; }
    public DeferredMethod Method { get; set; }
    public string Description { get; set; } = "";
    public string? ContractRef { get; set; }
    public Guid JournalLineId { get; set; }
    public decimal TotalAmount { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public Guid DeferredAccountId { get; set; }
    public Guid TargetAccountId { get; set; }
    /// <summary>Đối tượng của dòng nguồn khi tài khoản chờ phân bổ theo dõi theo đối tượng.</summary>
    public Guid? PartnerId { get; set; }
    public Guid? CostCenterId { get; set; }
    public DeferredScheduleStatus Status { get; set; } = DeferredScheduleStatus.Active;
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? CancelledAt { get; set; }
    public Guid? CancelledBy { get; set; }
    public string? CancelReason { get; set; }
    public long RowVersion { get; set; }
}

public enum DeferredRunStatus { Active = 1, Reversed = 2 }

/// <summary>Một lần chạy phân bổ của một kỳ kế toán; mỗi kỳ chỉ có một lần chạy còn hiệu lực, hủy từ kỳ gần nhất trở về trước.</summary>
public sealed class DeferredScheduleRun
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PeriodId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public DeferredRunStatus Status { get; set; } = DeferredRunStatus.Active;
    public Guid? VoucherId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? ReversedAt { get; set; }
    public Guid? ReversedBy { get; set; }
    public string? ReverseReason { get; set; }
}

/// <summary>Số phân bổ của một khoản trong một lần chạy. Chỉ thêm, hủy một lần khi hủy lần chạy.</summary>
public sealed class DeferredScheduleEntry
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ScheduleId { get; set; }
    public Guid RunId { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal Amount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? VoidedAt { get; set; }
}

/// <summary>Số lũy kế phải phân bổ đến một ngày. Kỳ cuối nhận phần còn lại nên tổng các kỳ luôn bằng tổng số tiền.</summary>
public static class DeferredCalculator
{
    /// <summary>Số tháng tính tròn: tháng bắt đầu và tháng kết thúc đều là trọn một kỳ.</summary>
    public static int Months(DateOnly start, DateOnly end) => (end.Year - start.Year) * 12 + end.Month - start.Month + 1;

    /// <summary>Ngày kết thúc khi khai số kỳ (tháng): ngày trước cùng ngày của tháng thứ n sau ngày bắt đầu.</summary>
    public static DateOnly EndOf(DateOnly start, int months, DeferredMethod method)
        => method == DeferredMethod.Monthly ? new DateOnly(start.Year, start.Month, 1).AddMonths(months).AddDays(-1) : start.AddMonths(months).AddDays(-1);

    public static decimal Target(DeferredSchedule s, DateOnly asOf, int decimals)
    {
        if (asOf < s.StartDate) return 0;
        if (asOf >= s.EndDate) return s.TotalAmount;
        var (done, all) = s.Method == DeferredMethod.Monthly
            ? (Months(s.StartDate, asOf), Months(s.StartDate, s.EndDate))
            : (asOf.DayNumber - s.StartDate.DayNumber + 1, s.EndDate.DayNumber - s.StartDate.DayNumber + 1);
        return Hak.Domain.Common.MoneyMath.Round(s.TotalAmount * done / all, decimals);
    }
}
