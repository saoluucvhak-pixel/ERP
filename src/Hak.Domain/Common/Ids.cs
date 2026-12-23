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
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}
