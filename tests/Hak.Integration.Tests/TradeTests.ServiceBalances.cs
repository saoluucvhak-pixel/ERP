using Hak.Application.Trade;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

public partial class TradeTests
{
    [Theory]
    [InlineData(InvoiceKind.Sales, "KH01")]
    [InlineData(InvoiceKind.Purchase, "NCC01")]
    public async Task ServiceBalances_SeparateCurrenciesAndCurrentAvailability(InvoiceKind kind, string partner)
    {
        using var fx = await SetupAsync();
        var orders = Orders(fx);
        var acc = new ServiceAcceptanceService(fx.S.Db, fx.S.Audit, fx.H.Clock);
        fx.H.Acc["TRANSPORT"] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "TRANSPORT", "Chi phí vận chuyển thuê")).Id;
        var haul = await fx.S.Stock.CreateServiceItemAsync(fx.H.Admin, "VANCHUYEN", "Vận chuyển thuê", "chuyến", "SALESREV", "TRANSPORT");
        foreach (var cur in new string?[] { null, "USD" })
        {
            var order = await orders.CreateAsync(fx.H.Preparer, new OrderInput(kind, fx.H.Partner[partner], D(3, 2),
                "Test " + (cur ?? "VND"), [new OrderLineInput(haul.Id, 10, cur == null ? 2000000 : 100, VatRate: 8, DiscountPercent: 10)], Currency: cur));
            await orders.ConfirmAsync(fx.H.Approver, order.Id);
            var nt = await acc.CreateAsync(fx.H.Preparer, new(order.Id, D(3, 15), [new(1, 4)]));
            await acc.DecideAsync(fx.H.Approver, nt.Id, true, null);
        }
        var svc = new ServiceReportService(fx.S.Db, acc);
        var report = await svc.ReportAsync(fx.H.Auditor, kind, D(2, 1), D(2, 28));
        Assert.Empty(report.ByMonth);
        Assert.Null(report.BacklogAmount);
        Assert.Equal(2, report.Balances.Count);
        Assert.Equal(7200000m, report.Balances.Single(x => x.Currency == "VND").Amount);
        Assert.Equal(360m, report.Balances.Single(x => x.Currency == "USD").Amount);
    }
}
