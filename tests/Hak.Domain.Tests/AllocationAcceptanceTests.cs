using Hak.Domain.Assets;

namespace Hak.Domain.Tests;

/// <summary>Các số mẫu nghiệm thu khấu hao, phân bổ của prompt V13 (mục 11.3, 11.4).</summary>
public class AllocationAcceptanceTests
{
    [Fact]
    public void StraightLine_NewTakenOverAndMidMonth()
    {
        Assert.Equal(2_000_000m, DepreciationCalculator.CumulativeTarget(120_000_000, 60, new(2026, 1, 1), new(2026, 1, 31), ProrationPolicy.FullMonth, 0));
        // Chuyển từ hệ thống cũ: chỉ phần còn lại chia cho số tháng còn lại.
        Assert.Equal(2_000_000m, DepreciationCalculator.CumulativeTarget(96_000_000, 48, new(2026, 1, 1), new(2026, 1, 31), ProrationPolicy.FullMonth, 0));
        // Bắt đầu 16/04 theo ngày: 15/30 của 2.000.000.
        Assert.Equal(1_000_000m, DepreciationCalculator.CumulativeTarget(120_000_000, 60, new(2026, 4, 16), new(2026, 4, 30), ProrationPolicy.Daily, 0));
    }

    [Fact]
    public void Units_And_PrepaidByDays_UseExactElapsedParts()
    {
        Assert.Equal(5_000_000m, DepreciationCalculator.CumulativeTargetByUnits(100_000_000, 50_000, 2_500, 0));
        decimal Through(int year, int month) => DepreciationCalculator.CumulativeTargetByTime(9_000_000, new(year, 1, 1), new(year, 3, 31), new(year, month, DateTime.DaysInMonth(year, month)), 0);
        Assert.Equal([3_100_000m, 2_800_000m, 3_100_000m], [Through(2025, 1), Through(2025, 2) - Through(2025, 1), Through(2025, 3) - Through(2025, 2)]);
        // Năm nhuận: quý I có 91 ngày; tổng vẫn đúng 9.000.000.
        Assert.Equal(3_065_934m, Through(2028, 1));
        Assert.Equal(5_934_066m, Through(2028, 2));
        Assert.Equal(9_000_000m, Through(2028, 3));
    }
}
