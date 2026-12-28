using Hak.Domain.Common;

namespace Hak.Domain.Tests;

/// <summary>Đợt 6 (28/12/2026): tổng của kết quả lọc; nguyên tệ khác loại tiền không cộng chung.</summary>
public class ListSumTests
{
    private sealed record Row(Guid Id, string? Currency, decimal Functional, decimal Foreign);

    [Fact]
    public void Of_KeepsEachCurrencySeparate_AndFunctionalAlwaysHasOneLine()
    {
        var (a, b, c, d) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Row[] rows = [new(a, null, 100, 100), new(b, "USD", 2_500_000, 100), new(c, "EUR", 2_700_000, 100), new(d, "USD", 1_250_000, 50)];
        ListSum.Part<Row>[] parts = [new("goods", r => r.Functional), new("foreign", r => r.Currency is null ? null : r.Foreign, r => r.Currency)];

        Assert.Equal([new ListSum("goods", null, 6_450_100), new ListSum("foreign", "EUR", 100), new ListSum("foreign", "USD", 150)], ListSum.Of(rows, parts));
        Assert.Equal([new ListSum("goods", null, 0)], ListSum.Of(Array.Empty<Row>(), parts));          // danh sách rỗng: tiền ghi sổ ra 0, không có dòng nguyên tệ
        Assert.Equal([new ListSum("goods", null, 1_250_100)], ListSum.Of(ListSum.Matching(rows, [a, d], r => r.Id), parts).Take(1));
        Assert.Equal(4, ListSum.Matching(rows, null, r => r.Id).Count);                                   // không tìm: giữ hết
        Assert.Equal([new ListSum("amount", null, 100), new ListSum("amount", "EUR", 100), new ListSum("amount", "USD", 150)],
            ListSum.Of(rows, [new("amount", r => r.Foreign, r => r.Currency)]));                          // tiền ghi sổ (null) trước, rồi theo mã loại tiền
    }
}
