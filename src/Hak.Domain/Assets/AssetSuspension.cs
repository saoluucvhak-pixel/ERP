namespace Hak.Domain.Assets;

/// <summary>
/// Một lần tạm dừng sử dụng TSCĐ. <see cref="PauseDepreciation"/> = false: chỉ ghi lịch sử, khấu hao vẫn trích (ví dụ dừng để sửa chữa theo kế hoạch);
/// true: ngừng trích từ <see cref="FromDate"/> đến trước <see cref="ResumedDate"/>, lịch lùi tương ứng. Không xóa: ghi sai thì hủy kèm lý do.
/// </summary>
public sealed class AssetSuspension
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; set; }
    public DateOnly FromDate { get; set; }
    /// <summary>Ngày đưa lại vào sử dụng (ngày đầu tiên dùng lại); trống là còn đang dừng.</summary>
    public DateOnly? ResumedDate { get; set; }
    public bool PauseDepreciation { get; set; }
    public string? DocumentNo { get; set; }
    public string Reason { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? CancelledAt { get; set; }
    public Guid? CancelledBy { get; set; }
    public string? CancelReason { get; set; }
}

/// <summary>Khoảng ngừng trích khấu hao: từ <paramref name="From"/> đến trước <paramref name="Resumed"/>; Resumed trống là chưa dùng lại.</summary>
public sealed record DepreciationPause(DateOnly From, DateOnly? Resumed)
{
    public bool Covers(DateOnly day) => From <= day && (Resumed is null || day < Resumed);

    /// <summary>Số ngày dừng trong khoảng [<paramref name="start"/>, <paramref name="end"/>]. Các khoảng của một thẻ không chồng nhau (AssetSuspensionService kiểm tra).</summary>
    public static long Days(IReadOnlyList<DepreciationPause>? pauses, DateOnly start, DateOnly end)
    {
        long days = 0;
        foreach (var p in pauses ?? [])
        {
            var from = p.From > start ? p.From : start;
            var last = p.Resumed is { } r && r <= end ? r.AddDays(-1) : end;
            if (last >= from) days += last.DayNumber - from.DayNumber + 1;
        }
        return days;
    }

    /// <summary>Số tháng dừng trọn theo cách tròn tháng: tháng dừng không trích, tháng dùng lại trích đủ (cùng quy ước với tháng ghi giảm và tháng ghi tăng).</summary>
    public static int WholeMonths(IReadOnlyList<DepreciationPause>? pauses, DateOnly start, DateOnly end)
    {
        static int Index(DateOnly d) => d.Year * 12 + d.Month;
        var months = new HashSet<int>();
        foreach (var p in pauses ?? [])
            for (var m = Math.Max(Index(p.From), Index(start)); m <= Index(end) && (p.Resumed is null || m < Index(p.Resumed.Value)); m++) months.Add(m);
        return months.Count;
    }
}
