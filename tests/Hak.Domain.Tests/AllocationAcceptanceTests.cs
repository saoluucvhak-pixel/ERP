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

    /// <summary>V13.5 SO01–SO03. Chính sách phần dư của phần mềm: chia nhiều nơi cùng tỷ lệ thì dòng có tỷ lệ lớn nhất nhận phần lệch; chia theo kỳ thì làm tròn số lũy kế nên phần lệch nằm ở kỳ mà số lũy kế làm tròn lên (333, 334, 333), hết hạn vẫn đủ tổng.</summary>
    [Fact]
    public void SmallFigures_KeepTheTotal_AndTheRemainderHasAFixedOwner()
    {
        Assert.Equal([34m, 33m, 33m], ExpenseSplitter.Split(100, [33.3333m, 33.3333m, 33.3334m], 0).Select(x => x.Amount).OrderDescending());
        Assert.Equal(100m, ExpenseSplitter.Split(100, [33.3333m, 33.3333m, 33.3334m], 0).Sum(x => x.Amount));
        Assert.Equal(34m, ExpenseSplitter.Split(100, [33.3333m, 33.3333m, 33.3334m], 0)[2].Amount);   // dòng tỷ lệ lớn nhất, ở đây là dòng cuối

        decimal Prepaid(int month) => DepreciationCalculator.CumulativeTarget(1_000, 3, new(2026, 1, 1), new(2026, month, DateTime.DaysInMonth(2026, month)), ProrationPolicy.FullMonth, 0);
        Assert.Equal((333m, 1_000m), (Prepaid(1), Prepaid(3)));
        Assert.Equal(1_000m, Prepaid(1) + (Prepaid(2) - Prepaid(1)) + (Prepaid(3) - Prepaid(2)));
        Assert.Equal((667m, 333m), (Prepaid(2), Prepaid(3) - Prepaid(2)));

        decimal Asset(int month) => DepreciationCalculator.CumulativeTarget(120_000, 12, new(2026, 1, 1), new(2026, month, DateTime.DaysInMonth(2026, month)), ProrationPolicy.FullMonth, 0);
        Assert.Equal((10_000m, 30_000m, 120_000m), (Asset(1), Asset(3), Asset(12)));
    }
}
