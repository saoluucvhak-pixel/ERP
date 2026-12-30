using Hak.Application.Accounting;
using Hak.Application.Cycles;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>
/// Chi phí trực tiếp theo hợp đồng bán (anh duyệt 30/12/2026): gắn hợp đồng bán trên dòng chi phí của chứng từ và dòng dịch vụ của hóa đơn mua; lãi lỗ theo hợp đồng trừ phần này,
/// chi phí chung không tính lại phần đã gắn; không gắn vào dòng tiền, công nợ hay hàng qua kho; đảo chứng từ thì phần đó về 0. Số liệu giả.
/// </summary>
public partial class TradeTests
{
    [Fact]
    public async Task ContractProfit_SubtractsDirectCosts_TaggedOnVoucherAndServiceBillLines()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Clock.UtcNow = new DateTime(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        // Chi phí trực tiếp chỉ gắn vào tài khoản chi phí, giá vốn loại 6, 8 (L1, rà 30/12/2026): dùng TK 6421 thay cho TK "EXP" của bộ số liệu thử.
        h.Acc["6421"] = (await s.Setup.CreateAccountAsync(h.Admin, "6421", "Chi phí bán hàng (thử)")).Id;
        var svc = await s.Stock.CreateServiceItemAsync(h.Admin, "DV", "Bốc xếp", "tấn", "SALESREV", null);
        var freight = await s.Stock.CreateServiceItemAsync(h.Admin, "VC", "Vận chuyển thuê ngoài", "chuyến", null, "6421");
        var a = await ActiveSalesContractAsync(fx, "HĐ A", svc.Id, 500_000_000);
        var b = await ActiveSalesContractAsync(fx, "HĐ B", svc.Id, 500_000_000);
        var orders = Orders(fx); var acc = new ServiceAcceptanceService(s.Db, s.Audit, h.Clock);
        var o = await orders.CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], D(3, 2), "Dịch vụ", [new OrderLineInput(svc.Id, 1, 120_000_000)], ContractId: a));
        await orders.ConfirmAsync(h.Approver, o.Id);
        await acc.DecideAsync(h.Approver, (await acc.CreateAsync(h.Preparer, new(o.Id, D(3, 5), [new(1, 1)]))).Id, true, null);
        await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26T", "A1", D(3, 6), D(3, 6), "Bán",
            [new InvoiceLineInput(120_000_000, Quantity: 1, OrderId: o.Id, OrderLineNo: 1)]))).Id);

        // Chứng từ chi phí: dòng Nợ chi phí gắn hợp đồng A, 5 triệu; hợp đồng B chỉ có 1 triệu chi phí, chưa có doanh thu.
        VoucherInput Cost(string what, decimal amount, Guid contract, bool tagPayable = false) => new(VoucherTypes.General, D(3, 10), D(3, 10), what,
            [new(fx.A("6421"), Side.Debit, amount, SalesContractId: tagPayable ? null : contract), new(fx.A("AP"), Side.Credit, amount, h.Partner["NCC01"], SalesContractId: tagPayable ? contract : null)]);
        var commission = await h.PostedAsync(s, Cost("Hoa hồng môi giới HĐ A", 5_000_000, a));
        await h.PostedAsync(s, Cost("Khảo sát HĐ B", 1_000_000, b));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 20), D(3, 20), "Chi phí chung", [new(fx.A("6421"), Side.Debit, 15_000_000), new(fx.A("AP"), Side.Credit, 15_000_000, h.Partner["NCC01"])]));
        // Không gắn vào dòng công nợ (sẽ tính hai lần).
        await Assert.ThrowsAsync<DomainException>(() => h.PostedAsync(s, Cost("Gắn nhầm dòng công nợ", 1_000_000, a, tagPayable: true)));

        // Hóa đơn mua dịch vụ vận chuyển 2 triệu gắn hợp đồng A; hóa đơn bán không gắn được.
        var bill = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Purchase, h.Partner["NCC01"], "1C26TVC", "0000077", D(3, 12), D(3, 12), "Cước vận chuyển HĐ A",
            [new InvoiceLineInput(2_000_000, Quantity: 1, ItemId: freight.Id, VatRate: 10, SalesContractId: a)]));
        await fx.Inv.PostAsync(h.Approver, bill.Id);
        Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<DomainException>(() => fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26T", "A2", D(3, 6), D(3, 6), "Bán",
            [new InvoiceLineInput(1, Quantity: 1, OrderId: o.Id, OrderLineNo: 1, SalesContractId: a)])))).Code);

        var profit = new ContractProfitService(s.Db);
        var r = await profit.RunAsync(h.Auditor, new ContractProfitInput(D(3, 1), D(3, 31), ["6421"]));
        var ra = r.Rows.Single(x => x.ContractId == a);
        // Chi phí chung chỉ là 15 triệu chưa gắn (không tính lại 5 + 1 + 2 triệu đã gắn); cả 15 triệu chia theo doanh thu cho A.
        Assert.Equal((120_000_000m, 7_000_000m, 15_000_000m, 98_000_000m), (ra.Revenue, ra.DirectCost, ra.Overhead, ra.Net));
        Assert.Equal(15_000_000m, r.OverheadTotal);
        var rb = r.Rows.Single(x => x.ContractId == b);
        Assert.Equal((0m, 1_000_000m, -1_000_000m), (rb.Revenue, rb.DirectCost, rb.Net));

        // Đảo chứng từ hoa hồng: chứng từ đảo ghi lại đúng dòng gốc nên chi phí trực tiếp của A còn 2 triệu.
        await s.Engine.ReverseAsync(h.Approver, commission.Id, D(3, 25), "Không phải chi phí của HĐ A");
        Assert.Equal(2_000_000m, (await profit.RunAsync(h.Auditor, new ContractProfitInput(D(3, 1), D(3, 31), ["6421"]))).Rows.Single(x => x.ContractId == a).DirectCost);
    }
}
