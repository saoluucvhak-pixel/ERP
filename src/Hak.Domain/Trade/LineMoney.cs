using Hak.Domain.Common;

namespace Hak.Domain.Trade;

/// <summary>
/// Tiền một dòng mua, bán theo đúng thứ tự của hóa đơn: làm tròn tiền hàng, làm tròn tiền chiết khấu, lấy hiệu, rồi mới tính thuế trên số sau chiết khấu.
/// Nơi nào ước tính giá trị đơn hàng (hợp đồng, hạn mức tín dụng, tìm theo số tiền) dùng chung để không lệch với hóa đơn. Cùng quy tắc với `web/src/linetotals.ts`.
/// </summary>
public static class LineMoney
{
    public static decimal Gross(decimal quantity, decimal unitPrice, int decimals) => MoneyMath.Round(quantity * unitPrice, decimals);

    public static decimal Discount(decimal gross, decimal percent, int decimals) => MoneyMath.Round(gross * percent / 100m, decimals);

    /// <summary>Sau chiết khấu, chưa thuế.</summary>
    public static decimal Net(decimal quantity, decimal unitPrice, decimal? discountPercent, int decimals)
    {
        var gross = Gross(quantity, unitPrice, decimals);
        return discountPercent is { } p ? gross - Discount(gross, p, decimals) : gross;
    }

    public static decimal Tax(decimal net, decimal? vatRate, int decimals) => vatRate is { } v ? MoneyMath.Round(net * v / 100m, decimals) : 0;
}
