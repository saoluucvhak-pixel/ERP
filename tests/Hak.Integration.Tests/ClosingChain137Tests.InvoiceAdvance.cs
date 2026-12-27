using Hak.Application.Trade;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

public partial class ClosingChain137Tests
{
    /// <summary>Bán hàng thu trước bằng ngoại tệ: hai chế độ cùng ghi doanh thu phần đã ứng theo tỷ giá ngày ứng.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task SaleWithForeignAdvance_RecognisesRevenueAtAdvanceRate(bool tt99)
    {
        using var b = await StartAsync(tt99); var (h, s) = (b.H, b.S);
        DateOnly D(int d) => new(2026, 3, d);
        foreach (var (role, code) in new[] { ("AR_TRADE", "131"), ("SALES_REVENUE", b.Revenue) }) await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        var customer = (await s.Setup.CreatePartnerAsync(h.Preparer, "KH", "Khách thử", Hak.Domain.Catalog.PartnerRoles.Customer)).Id;
        await b.PostAsync(D(1), b.Foreign(b.Usd, Side.Debit, 400, 25_000), b.Foreign("131", Side.Credit, 400, 25_000, customer));
        var invoices = new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var inv = await invoices.CreateAsync(h.Preparer, new(InvoiceKind.Sales, customer, "T", "1", D(10), D(10), "Xuất khẩu", [new(1_000, Quantity: 1, AccountId: b.A[b.Revenue])], Currency: "USD", ExchangeRate: 25_500));
        await invoices.PostAsync(h.Approver, inv.Id, advances: (await invoices.AdvancesAsync(h.Auditor, inv.Id)).Select(a => new InvoiceAdvance(a.LineId, a.Suggested)).ToList());
        Assert.Equal((-25_300_000m, 15_300_000m), (await b.BalanceAsync(b.Revenue), await b.BalanceAsync("131")));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
