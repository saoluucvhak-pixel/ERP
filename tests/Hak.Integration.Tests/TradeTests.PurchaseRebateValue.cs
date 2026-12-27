using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Chiết khấu thương mại mua hàng ghi bằng chứng từ: chia hàng còn tồn và hàng đã xuất (sửa 27/12/2026).</summary>
public partial class TradeTests
{
    private static async Task<(DiscountAgreementService Service, DiscountAgreement Agreement)> PurchaseRebateAsync(Fx fx, string code)
    {
        await PostedPurchaseOfAdditiveAsync(fx);                                   // 100 kg × 50.000
        await PostedIssueAsync(fx, 40, D(3, 5), fx.Add);
        var service = await RebateService27Async(fx, true);
        return (service, await service.CreateAsync(fx.H.Approver, new AgreementInput(InvoiceKind.Purchase, fx.H.Partner["NCC01"], code, "CKTM mua", D(3, 1), D(3, 31), [new(0, 2)])));
    }

    /// <summary>Hàng xuất thêm sau khi lập nháp thì tỷ lệ chia không còn đúng: chứng từ không ghi sổ được, hủy rồi lập lại thì được.</summary>
    [Fact]
    public async Task PurchaseRebateVoucher_IsRefused_WhenStockMovedAfterTheDraft_ThenRedone()
    {
        using var fx = await SetupAsync();
        var (service, a) = await PurchaseRebateAsync(fx, "CK-DOI");
        var run = await service.SettleByVoucherAsync(fx.H.Preparer, a.Id, a.RowVersion, D(4, 1));
        await PostedIssueAsync(fx, 30, D(4, 1), fx.Add);
        await Assert.ThrowsAsync<DomainException>(() => PostVoucherAsync(fx, run.VoucherId!.Value));
        fx.S.Db.ChangeTracker.Clear();
        await service.VoidRunAsync(fx.H.Approver, a.Id, "Tồn kho đã đổi", run.Id);

        var again = await service.SettleByVoucherAsync(fx.H.Preparer, a.Id, (await fx.S.Db.DiscountAgreements.AsNoTracking().SingleAsync(x => x.Id == a.Id)).RowVersion, D(4, 1));
        await PostVoucherAsync(fx, again.VoucherId!.Value);
        Assert.Equal((1_470_000m, -70_000m), (await fx.Bal("INV"), await fx.Bal("PURDISC")));      // còn 30 kg: 30.000 vào tồn kho, 70.000 vào giá vốn
        Assert.Equal(0m, Assert.Single(await fx.S.Stock.ReconcileAsync(fx.H.Auditor, D(12, 31))).Difference);
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Đảo sau khi đã xuất thêm hàng: sổ kho và sổ cái vẫn khớp, phần chiết khấu đã theo hàng xuất ra trở lại giá vốn.</summary>
    [Fact]
    public async Task PurchaseRebateVoucher_Reversed_AfterMoreGoodsLeft_KeepsStockAndLedgerEqual()
    {
        using var fx = await SetupAsync();
        var (service, a) = await PurchaseRebateAsync(fx, "CK-DAO");
        var run = await service.SettleByVoucherAsync(fx.H.Preparer, a.Id, a.RowVersion, D(4, 1));
        await PostVoucherAsync(fx, run.VoucherId!.Value);
        Assert.Equal((2_940_000m, -40_000m), (await fx.Bal("INV"), await fx.Bal("PURDISC")));
        await PostedIssueAsync(fx, 30, D(4, 2), fx.Add);                                           // 30 kg theo giá 49.000
        Assert.Equal((1_470_000m, 3_470_000m), (await fx.Bal("INV"), await fx.Bal("COGS")));

        await fx.S.Engine.ReverseAsync(fx.H.Approver, run.VoucherId!.Value, D(4, 3), "Nhà cung cấp hủy chiết khấu");
        // Tồn 30 kg về 1.500.000; giá vốn thật của 70 kg là 3.500.000 = COGS 3.470.000 + PURDISC 30.000.
        Assert.Equal((1_500_000m, 3_470_000m, 30_000m), (await fx.Bal("INV"), await fx.Bal("COGS"), await fx.Bal("PURDISC")));
        Assert.Equal(-5_500_000m, await fx.Bal("AP", fx.H.Partner["NCC01"]));
        Assert.Equal(0m, Assert.Single(await fx.S.Stock.ReconcileAsync(fx.H.Auditor, D(12, 31))).Difference);
        await service.VoidRunAsync(fx.H.Approver, a.Id, "Đã đảo", run.Id);
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Thu hồi một phần chiết khấu bằng chứng từ: chia tồn kho, giá vốn như lần gốc.</summary>
    [Fact]
    public async Task PurchaseRebateVoucher_Clawback_SplitsLikeTheOriginal()
    {
        using var fx = await SetupAsync();
        var (service, a) = await PurchaseRebateAsync(fx, "CK-THU");
        await PostVoucherAsync(fx, (await service.SettleByVoucherAsync(fx.H.Preparer, a.Id, a.RowVersion, D(4, 1))).VoucherId!.Value);
        var original = await fx.S.Db.CommercialInvoices.AsNoTracking().SingleAsync(i => i.Purpose == InvoicePurpose.Normal);
        var allowance = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, new(original.Id, InvoicePurpose.Discount, "T28", "GG", D(4, 1), D(4, 1), "Giảm giá hàng mua", [new(1, Amount: 500_000)]));
        await fx.Inv.PostAsync(fx.H.Approver, allowance.Id);
        var (inv, disc) = (await fx.Bal("INV"), await fx.Bal("PURDISC"));
        var p = await service.AmendmentPreviewAsync(fx.H.Auditor, a.Id, byVoucher: true);
        Assert.Equal(-10_000m, p.Difference);                                                      // 2% × (4.500.000 − 5.000.000)
        var child = await service.AmendByVoucherAsync(fx.H.Preparer, a.Id, p.RowVersion, p.PreviousRunId, p.SourceHash, "Doanh số giảm", D(4, 2));
        await PostVoucherAsync(fx, child.VoucherId!.Value);
        Assert.Equal((inv + 6_000m, disc + 4_000m), (await fx.Bal("INV"), await fx.Bal("PURDISC")));
        Assert.Equal(0m, Assert.Single(await fx.S.Stock.ReconcileAsync(fx.H.Auditor, D(12, 31))).Difference);
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }
}
