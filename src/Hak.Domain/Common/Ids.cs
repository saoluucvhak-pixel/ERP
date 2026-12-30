namespace Hak.Domain.Common;

public static class Ids
{
    /// <summary>Time-ordered GUID (v7) so primary-key indexes stay append-mostly.</summary>
    public static Guid New() => Guid.CreateVersion7();
}

public interface IClock
{
    DateTime UtcNow { get; }
}

/// <summary>Ngày nghiệp vụ theo giờ Việt Nam (UTC+7). Lấy thẳng ngày UTC thì trước 7 giờ sáng ra ngày hôm trước, đầu tháng rơi sang kỳ cũ (LT27).</summary>
public static class BusinessClock
{
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);
    public static DateOnly Today(this IClock clock) => BusinessDate(clock.UtcNow);
    public static DateOnly BusinessDate(this DateTime utc) => DateOnly.FromDateTime(utc + Vietnam);
    /// <summary>Thời điểm UTC của 0 giờ ngày nghiệp vụ (giờ Việt Nam), để so với cột thời điểm lưu UTC: "đến hết ngày D" là &lt; (D + 1).StartUtc().</summary>
    public static DateTime StartUtc(this DateOnly day) => DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue) - Vietnam, DateTimeKind.Utc);
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}
