namespace Hak.Application.Trade;

/// <summary>Lượng một hóa đơn đang giữ trên một dòng nguồn. <c>Root</c>: hóa đơn gốc nếu đây là bản nháp thay thế, ngược lại là chính nó.</summary>
internal readonly record struct SourceHold(Guid InvoiceId, Guid Root, decimal Quantity);

/// <summary>
/// RS05: nháp thay thế KHÔNG giải phóng lượng của hóa đơn gốc, vì gốc còn hiệu lực cho tới khi bản thay thế ghi sổ. Trên cùng một dòng nguồn, gốc và bản thay thế chỉ giữ một lần phần
/// chồng nhau, tức là số lớn hơn trong hai; hủy bản thay thế thì gốc vẫn đủ lượng, ghi sổ xong thì chỉ còn lượng của bản mới.
/// </summary>
internal static class SourceHolds
{
    public static decimal Held(IEnumerable<SourceHold> sameSourceLine)
        => sameSourceLine.GroupBy(x => x.Root).Sum(chain => chain.GroupBy(x => x.InvoiceId).Max(invoice => invoice.Sum(x => x.Quantity)));
}
