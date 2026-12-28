using Hak.Application.Trade;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>Đợt 1 tìm kiếm, bộ lọc, tính toán (28/12/2026): giá trị đơn để kiểm hạn mức tín dụng làm tròn như hóa đơn.</summary>
public partial class TradeTests
{
    /// <summary>
    /// Lỗi 10: hạn mức tín dụng tính giá trị đơn bằng một phép làm tròn cả dòng (9.005 × 90% × 110% = 8.914,95 → 8.915), còn hóa đơn tròn tiền hàng, tròn chiết khấu (900,5 → 901),
    /// lấy hiệu (8.104) rồi mới tính thuế (810,4 → 810) = 8.914. Nay cả hai cùng ra 8.914 (gồm thuế, chị duyệt 28/12/2026).
    /// </summary>
    [Fact]
    public async Task Credit_OrderValue_IsRoundedLikeTheInvoice()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await s.Setup.UpdatePartnerCommercialAsync(h.Admin, h.Partner["KH01"], "12 Lê Duẩn", "0236 111 222", "kh01@example.vn", 8_914, 30);
        var order = await Orders(fx).CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], D(3, 5), "Bán phụ gia",
            [new OrderLineInput(fx.Add, 1, 9_005, VatRate: 10, DiscountPercent: 10)]));
        var check = await CheckAsync(fx, order.Id);
        Assert.Equal((8_914m, 8_914m, false), (check.OrderValue, check.BalanceAfter, check.ExceedsCredit));   // đúng bằng hạn mức thì không vượt

        var invoice = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26TXK", "0000901", D(3, 6), D(3, 6), "Bán phụ gia",
            [new InvoiceLineInput(9_005, Quantity: 1, AccountId: fx.A("SALESREV"), VatRate: 10, Description: "Phụ gia", DiscountPercent: 10)]));
        var line = Assert.Single(invoice.Lines);
        Assert.Equal((901m, 8_104m, 810m), (line.DiscountAmount, line.Amount, line.VatAmount));
        Assert.Equal(check.OrderValue, line.Amount + line.VatAmount);
    }
}
