using Hak.Application.Trade;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>Quyết định 2 (29/12/2026): giá trị cam kết của dòng hợp đồng làm tròn theo số lẻ của loại tiền, đúng thứ tự của hóa đơn (tiền hàng, chiết khấu, lấy hiệu).</summary>
public class ContractRoundingTests
{
    [Fact]
    public async Task CommittedAmount_RoundsLikeInvoice_OnCreate_View_And_Amendment()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var dam = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "INV")).Id;
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        h.Clock.UtcNow = new DateTime(2026, 3, 15, 8, 0, 0, DateTimeKind.Utc);

        // 1 × 10.005, chiết khấu 10%: hóa đơn ghi 10.005 − 1.001 = 9.004 (trước đây hợp đồng lưu 9.004,5).
        var c = await contracts.CreateAsync(h.Preparer, new ContractInput(InvoiceKind.Sales, "HĐ làm tròn", ContractCategory.Quantity, h.Partner["KH01"], new(2026, 3, 1), new(2026, 6, 30),
            [new(dam, 1, 10_005, 10, 10)]));
        Assert.Equal(9_004m, c.TotalAmount);
        var v = await contracts.GetAsync(h.Auditor, c.Id);
        Assert.Equal(9_004m, v.Lines.Single().CommittedAmount);

        // Phụ lục thêm 1 tấn: giá trị tăng đúng phần chênh của tiền dòng đã làm tròn, 2 × 10.005 = 20.010, chiết khấu 2.001, còn 18.009.
        await contracts.SubmitAsync(h.Preparer, c.Id);
        await contracts.DecideAsync(h.Approver, c.Id, true, null, (await contracts.GetAsync(h.Auditor, c.Id)).Header.Version);
        var a = await contracts.AmendAsync(h.Preparer, c.Id, new(2026, 4, 1), "Tăng 1 tấn", 0, null, [new(dam, 1)]);
        Assert.Equal(9_005m, a.ValueChange);
        v = await contracts.GetAsync(h.Auditor, c.Id);
        Assert.Equal(18_009m, v.Header.TotalAmount);
        Assert.Equal(18_009m, v.Lines.Single().CommittedAmount);
    }

    [Fact]
    public async Task CommittedAmount_UsesCurrencyDecimals_ForUsd()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var dam = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "INV")).Id;
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        h.Clock.UtcNow = new DateTime(2026, 3, 15, 8, 0, 0, DateTimeKind.Utc);

        // 3 × 10,005 USD = 30,015 → 30,02; chiết khấu 10% = 3,002 → 3,00; còn 27,02 (2 số lẻ), không phải 27,0135.
        var c = await contracts.CreateAsync(h.Preparer, new ContractInput(InvoiceKind.Sales, "HĐ USD", ContractCategory.Quantity, h.Partner["KH01"], new(2026, 3, 1), new(2026, 6, 30),
            [new(dam, 3, 10.005m, 10, 0)], Currency: "USD", ExchangeRate: 25_000));
        Assert.Equal(27.02m, c.TotalAmount);
    }
}
