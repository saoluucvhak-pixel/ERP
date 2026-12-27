using Hak.Application.Accounting;
using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Hóa đơn ngoại tệ có ứng trước: phần đã ứng ghi theo tỷ giá ngày ứng, phần còn lại theo tỷ giá hóa đơn; thuế GTGT vẫn theo tỷ giá hóa đơn.</summary>
public partial class TradeTests
{
    private static async Task<Guid> AdvanceAsync(Fx fx, bool sales, decimal usd, decimal rate, DateOnly day)
    {
        if (!sales)   // chi quá số dư nguyên tệ bị chặn: nạp đủ tiền trước
            await fx.H.PostedAsync(fx.S, new(VoucherTypes.General, day, day, "Nạp USD", [new(fx.A("BANKUSD"), Side.Debit, usd * rate, ForeignCurrency: "USD", ForeignAmount: usd, ExchangeRate: rate), new(fx.A("EQUITY"), Side.Credit, usd * rate)]));
        var bank = new VoucherLineInput(fx.A("BANKUSD"), sales ? Side.Debit : Side.Credit, usd * rate, ForeignCurrency: "USD", ForeignAmount: usd, ExchangeRate: rate);
        var partner = new VoucherLineInput(fx.A(sales ? "AR" : "AP"), sales ? Side.Credit : Side.Debit, usd * rate, fx.H.Partner[sales ? "KH01" : "NCC01"], "USD", usd, rate);
        var v = await fx.H.PostedAsync(fx.S, new(VoucherTypes.General, day, day, "Ứng trước", [bank, partner]));
        return await (from l in fx.S.Db.JournalLines join e in fx.S.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == v.Id && l.PartnerId != null select l.Id).SingleAsync();
    }

    private static Task<CommercialInvoice> UsdInvoiceAsync(Fx fx, bool sales, decimal usd = 1_000, bool await_ = false) => fx.Inv.CreateAsync(fx.H.Preparer,
        new(sales ? InvoiceKind.Sales : InvoiceKind.Purchase, fx.H.Partner[sales ? "KH01" : "NCC01"], await_ ? "" : "T55", await_ ? "" : "ADV", D(3, 10), D(3, 10), "Hóa đơn USD",
            [new(usd * 0.7m, Quantity: 1, AccountId: fx.A(sales ? "SALESREV" : "COGS"), VatRate: 10), new(usd * 0.3m, Quantity: 1, AccountId: fx.A(sales ? "SALESREV" : "COGS"), VatRate: 10)],
            Currency: "USD", ExchangeRate: 25_500, AwaitIssue: await_));

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task ForeignInvoice_PaidInAdvance_UsesAdvanceRateForThatPart(bool sales)
    {
        using var fx = await SetupAsync(); await ConfigureFx28Async(fx);
        var first = await AdvanceAsync(fx, sales, 300, 25_000, D(3, 1));
        var second = await AdvanceAsync(fx, sales, 500, 25_200, D(3, 5));
        await AdvanceAsync(fx, sales, 50, 26_000, D(3, 20));                                  // sau ngày hóa đơn: không được xét
        var (party, value, vat) = sales ? ("AR", "SALESREV", "VATOUT") : ("AP", "COGS", "VATIN");
        var sign = sales ? 1 : -1;
        var inv = await UsdInvoiceAsync(fx, sales);

        Assert.Equal(ErrorCodes.AdvanceChoice, await CodeOf(() => fx.Inv.PostAsync(fx.H.Approver, inv.Id)));
        var options = await fx.Inv.AdvancesAsync(fx.H.Auditor, inv.Id);
        Assert.Equal([(first, 300m, 7_500_000m, 300m), (second, 500m, 12_600_000m, 500m)], options.Select(o => (o.LineId, o.OpenForeign, o.OpenAmount, o.Suggested)));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => fx.Inv.PostAsync(fx.H.Approver, inv.Id, advances: [new(first, 301)])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Inv.PostAsync(fx.H.Approver, inv.Id, advances: [new(first, 100), new(first, 100)])));
        Assert.Equal(ErrorCodes.SettlementMismatch, await CodeOf(() => fx.Inv.PostAsync(fx.H.Approver, inv.Id, advances: [new(Guid.NewGuid(), 1)])));

        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, advances: [new(first, 300), new(second, 100)]);
        // 300 × 25.000 + 100 × 25.200 + 600 × 25.500 = 25.320.000; thuế 10% trên 25.500.000.
        Assert.Equal((-sign * 25_320_000m, -sign * 2_550_000m), (await fx.Bal(value), await fx.Bal(vat)));
        var open = (await fx.S.Settlement.OpenItemsAsync(fx.H.Auditor, fx.A(party), null, D(3, 10))).ToList();
        Assert.Equal((600m, 15_300_000m), open.Where(o => o.ForeignCurrency == "USD" && o.Side == (sales ? Side.Debit : Side.Credit)).Select(o => (o.OpenForeign!.Value, o.Open)).Single());
        Assert.Equal((400m, 10_080_000m), open.Where(o => o.ForeignCurrency == "USD" && o.Side == (sales ? Side.Credit : Side.Debit)).Select(o => (o.OpenForeign!.Value, o.Open)).Single());
        var posted = await fx.S.Db.CommercialInvoices.AsNoTracking().Include(i => i.Lines).SingleAsync(i => i.Id == inv.Id);
        Assert.Equal((25_500_000m, 25_320_000m), (posted.Lines.Sum(l => l.FunctionalAmount), posted.Lines.Sum(l => l.BookAmount)));
        await LedgerInvariants.AssertAsync(fx.S.Db);

        await fx.Inv.ReverseAsync(fx.H.Approver, inv.Id, D(3, 11), "Lập nhầm");
        Assert.Equal((0m, 0m), (await fx.Bal(value), await fx.Bal(vat)));
        Assert.Equal([300m, 500m], (await fx.S.Settlement.OpenItemsAsync(fx.H.Auditor, fx.A(party), null, D(3, 11))).Where(o => o.ForeignCurrency == "USD").Select(o => o.OpenForeign!.Value).Order());
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Người ghi sổ đã xem và nói khoản ứng không thuộc hóa đơn này: cả hóa đơn theo tỷ giá hóa đơn.</summary>
    [Fact]
    public async Task ForeignInvoice_AdvanceDeclined_StaysAtInvoiceRate()
    {
        using var fx = await SetupAsync(); await ConfigureFx28Async(fx);
        await AdvanceAsync(fx, true, 300, 25_000, D(3, 1));
        var inv = await UsdInvoiceAsync(fx, true);
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, advances: []);
        Assert.Equal(-25_500_000m, await fx.Bal("SALESREV"));
        Assert.All((await fx.S.Db.CommercialInvoiceLines.AsNoTracking().Where(l => l.InvoiceId == inv.Id).ToListAsync()), l => Assert.Null(l.AdvanceDifference));
    }

    /// <summary>Hàng nhập kho: giá trị kho theo số ghi sổ đã tính tỷ giá ngày ứng, cả khi phiếu nhập còn nháp và khi đã ghi sổ trước hóa đơn.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task PurchasePaidInAdvance_StockCarriesTheBookValue(bool receiptPosted)
    {
        using var fx = await SetupAsync(); await ConfigureFx28Async(fx);
        var advance = await AdvanceAsync(fx, false, 1_000, 25_000, D(3, 1));
        var receipt = receiptPosted ? await PostedReceiptAsync(fx, 100, 25_500_000, D(3, 3), fx.Add) : await DraftReceiptAsync(fx, 100, D(3, 3), fx.Add);
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, new(InvoiceKind.Purchase, fx.H.Partner["NCC01"], "T55", "NK", D(3, 10), D(3, 10), "Hàng nhập khẩu", [new(10, receipt.Id, 1, VatRate: 10)], Currency: "USD", ExchangeRate: 25_500));
        IReadOnlyList<InvoiceAdvance> use = [new(advance, 1_000)];
        var warnings = await fx.Inv.PriceDifferencesAsync(fx.H.Preparer, inv.Id, use);
        Assert.Equal(receiptPosted ? [-500_000m] : [], warnings.Select(w => w.Difference));
        await fx.Inv.PostAsync(fx.H.Approver, inv.Id, receiptPosted, advances: use);
        Assert.Equal((25_000_000m, 0m, 0m), (await fx.Bal("INV"), await fx.Bal("GRNI"), await fx.Bal("COGS")));
        Assert.All(await fx.S.Stock.ReconcileAsync(fx.H.Auditor, D(12, 31)), r => Assert.Equal(0m, r.Difference));
        Assert.DoesNotContain(await fx.S.Settlement.OpenItemsAsync(fx.H.Auditor, fx.A("AP"), null, D(12, 31)), o => o.ForeignCurrency == "USD");
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    /// <summary>Hóa đơn điện tử đã có số thì không dừng lại để hỏi: dùng khoản ứng cũ nhất. Hóa đơn thay thế giữ đúng khoản ứng của hóa đơn gốc.</summary>
    [Fact]
    public async Task IssuedInvoice_UsesOldestAdvance_AndReplacementKeepsIt()
    {
        var (fx, _, svc, _) = await EInvoiceSetupAsync(); using var _fx = fx;
        await ConfigureFx28Async(fx);
        await AdvanceAsync(fx, true, 400, 25_000, D(3, 1));
        await AdvanceAsync(fx, true, 900, 25_300, D(3, 2));
        var inv = await UsdInvoiceAsync(fx, true, await_: true);
        Assert.Null((await svc.IssueAsync(fx.H.Approver, inv.Id)).PostError);
        Assert.Equal(-(400 * 25_000m + 600 * 25_300m), await fx.Bal("SALESREV"));
        var draft = await svc.CreateReplacementDraftAsync(fx.H.Preparer, inv.Id, "Sai giá", [new(1, UnitPrice: 600)]);
        Assert.Null((await svc.IssueAsync(fx.H.Approver, draft.Id)).PostError);
        Assert.Equal(-(400 * 25_000m + 500 * 25_300m), await fx.Bal("SALESREV"));
        Assert.Equal((400m, 10_120_000m), (await fx.S.Settlement.OpenItemsAsync(fx.H.Auditor, fx.A("AR"), null, D(12, 31))).Where(o => o.ForeignCurrency == "USD").Select(o => (o.OpenForeign!.Value, o.Open)).Single());
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }
}
