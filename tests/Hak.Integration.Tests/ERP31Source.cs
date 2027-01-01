using Hak.Application.Accounting;
using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Phân bổ chi phí mua (cước, bốc xếp) vào phiếu nhập: phần còn tồn vào giá trị kho, phần đã xuất theo tài khoản đã nhận hàng.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task ERP31_InventoryDebitIsNotFreight()
    {
        using var fx = await SetupAsync();
        var a = await PostedReceiptAsync(fx, 10, 1000000, D(3, 1), fx.Add);
        var options = await Landed(fx).SourceOptionsAsync(fx.H.Preparer, fx.A("INV"), D(3, 1), D(3, 1));
        Assert.Empty(options);
        var account = fx.A("INV");
        var line = await fx.S.Db.JournalLines.SingleAsync(l => l.AccountId == account);
        var ex = await Assert.ThrowsAsync<DomainException>(() => Landed(fx).SaveDraftAsync(fx.H.Preparer,
            new(D(3, 5), LandedCostBasis.Value, "Test", [new(line.Id, 100000)], [new(a.Id, 1)])));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal(0m, (await fx.S.Stock.ReconcileAsync(fx.H.Auditor, D(3, 31))).Single(x => x.AccountCode == "INV").Difference);
    }
}
