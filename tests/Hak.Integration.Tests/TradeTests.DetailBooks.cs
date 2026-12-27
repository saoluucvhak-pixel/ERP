using Hak.Application.Books;
using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>Sổ chi tiết bán hàng (S35) lập từ hóa đơn thật.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task SalesBook_ShowsNetRevenueCostAndGrossProfit_LikeTheLedger()
    {
        using var fx = await SetupAsync(); var svc = new DetailBookService(fx.S.Db);
        await PostedReceiptAsync(fx, 200, 10_000_000, D(3, 1), fx.Add);                                   // 50.000 một kg
        await PostedSaleAsync(fx, "0000001", 10, D(3, 5));                                                 // 1.000.000
        var sold = await PostedSaleAsync(fx, "0000002", 20, D(3, 6), pct: 10);                             // 1.800.000 sau chiết khấu trên hóa đơn
        var ret = await fx.Inv.CreateReturnReceiptAsync(fx.H.Preparer, sold.Id, 1, 5, D(3, 8));
        var credit = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, new AdjustmentInput(sold.Id, InvoicePurpose.Return, "1C26TBB", "0000003", D(3, 8), D(3, 8), "Khách trả 5 kg", [new AdjustmentLineInput(1, ret.Id, 1)]));
        await fx.Inv.PostAsync(fx.H.Approver, credit.Id);

        var b = await svc.SalesAsync(fx.H.Auditor, fx.Add, D(3, 1), D(3, 31));
        Assert.Equal(("PHU", "kg", 3), (b.ItemCode, b.Unit, b.Rows.Count));
        Assert.Equal([(10m, 100_000m, 1_000_000m), (20m, 90_000m, 1_800_000m)], b.Rows.Take(2).Select(r => (r.Quantity!.Value, r.UnitPrice!.Value, r.Amount!.Value)));
        Assert.Equal((null, null, 450_000m), (b.Rows[2].Quantity, b.Rows[2].Amount, b.Rows[2].Deduction));
        Assert.Equal((2_800_000m, 450_000m, 2_350_000m, 1_250_000m, 1_100_000m), (b.TotalAmount, b.TotalDeduction, b.NetRevenue, b.Cost, b.GrossProfit));
        Assert.Equal(await fx.Bal("COGS"), b.Cost); Assert.Equal(-(await fx.Bal("SALESREV") + await fx.Bal("SALESRET")), b.NetRevenue);

        // Đảo hóa đơn ở tháng sau: sổ tháng 3 không đổi, tháng 4 có dòng âm.
        var first = fx.S.Db.CommercialInvoices.Single(i => i.InvoiceNo == "0000001");
        await fx.Inv.ReverseAsync(fx.H.Approver, first.Id, D(4, 2), "Lập nhầm");
        Assert.Equal(2_350_000m, (await svc.SalesAsync(fx.H.Auditor, fx.Add, D(3, 1), D(3, 31))).NetRevenue);
        var april = await svc.SalesAsync(fx.H.Auditor, fx.Add, D(4, 1), D(4, 30));
        Assert.Equal((-10m, -1_000_000m), (Assert.Single(april.Rows).Quantity, april.NetRevenue));
    }

    [Fact]
    public async Task SalesBook_OfWoodChipsUsesBdmt_AndAServiceHasNoCost()
    {
        using var fx = await SetupAsync(); var svc = new DetailBookService(fx.S.Db);
        await PostedBdmtSaleAsync(fx);
        var b = await svc.SalesAsync(fx.H.Auditor, fx.Dam, D(3, 1), D(3, 31));
        Assert.Equal((33.3m, 4_000_000m, 133_200_000m, 90_000_000m, 1), (b.Rows[0].Quantity, b.Rows[0].UnitPrice, b.NetRevenue, b.Cost, b.BdmtRows));
        var order = await AcceptedServiceOrderAsync(fx, InvoiceKind.Sales, 2, 2);
        var service = fx.S.Db.Items.Single(i => i.Code == "VANCHUYEN").Id;
        foreach (var (no, line) in new[] { ("0000009", new InvoiceLineInput(500_000, Quantity: 2, VatRate: 8, OrderId: order, OrderLineNo: 1)), ("0000010", new InvoiceLineInput(70_000, Quantity: 1, AccountId: fx.A("SALESREV"), VatRate: 8)) })
            await fx.Inv.PostAsync(fx.H.Approver, (await fx.Inv.CreateAsync(fx.H.Preparer, ServiceInvoice(fx, InvoiceKind.Sales, no, line))).Id);
        var v = await svc.SalesAsync(fx.H.Auditor, service, D(3, 1), D(3, 31));
        Assert.Equal((1_000_000m, null, null), (v.NetRevenue, v.Cost, v.GrossProfit)); Assert.NotNull(v.WhyNoCost);
        Assert.Equal(70_000m, v.NoItemRevenue);   // dòng không gắn vật tư, dịch vụ: không nằm ở sổ nào nên phải nêu ra
    }
}
