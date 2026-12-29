using Hak.Application.Accounting;
using Hak.Application.Reconciliation;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Rà soát nhập liệu giai đoạn 3, kiểm thử xuyên suốt: mua đến trả tiền, trả hàng mua một phần, bán hai hóa đơn rồi thu một lần, chi phí đến muộn, khóa và mở kỳ.
/// Sau từng bước: số dư đúng, công nợ chi tiết, kho khớp sổ cái, sổ cân; ghi vào kỳ khóa không để lại bút toán dở. Số liệu giả.
/// </summary>
public partial class TradeTests
{
    [Fact]
    public async Task EndToEnd_PurchasePayReturn_SaleCollectTwo_LateCost_LockReopen_TiesOutAfterEachStep()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        async Task Tie(string step)
        {
            foreach (var code in new[] { "LEDGER", "SUBLEDGER", "INVENTORY" })
            {
                var item = await s.Reconciliation.ItemAsync(h.Auditor, code, null, null, null, asOf: D(3, 31));
                Assert.True(item.Status != ReconcileStatus.Difference, $"{step}: {code} lệch: {string.Join(" | ", item.Lines.Where(l => l.Status == ReconcileStatus.Difference).Select(l => l.Note))}");
            }
            await LedgerInvariants.AssertAsync(s.Db);
        }
        async Task<Guid> ArLine(Guid voucher, string account, Guid partner) => await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id
                                                                                      where e.VoucherId == voucher && l.AccountId == fx.A(account) && l.PartnerId == partner select l.Id).SingleAsync();
        var (ncc, kh) = (h.Partner["NCC01"], h.Partner["KH01"]);

        // 1. Mua 100 kg phụ gia 50.000/kg, thuế 10%: phải trả 5,5 triệu.
        var purchase = await PostedPurchaseOfAdditiveAsync(fx);
        Assert.Equal((-5_500_000m, 5_000_000m), (await fx.Bal("AP", ncc), await fx.Bal("INV")));
        await Tie("mua");

        // 2. Trả lại 20 kg: phải trả còn 4,4 triệu, kho còn 80 kg.
        var back = await fx.Inv.CreatePurchaseReturnIssueAsync(h.Preparer, purchase.Id, 1, 20, D(3, 10));
        var credit = await fx.Inv.CreateAdjustmentAsync(h.Preparer, new AdjustmentInput(purchase.Id, InvoicePurpose.Return, "1C26TAA", "0000301", D(3, 10), D(3, 10), "Trả 20 kg", [new AdjustmentLineInput(1, back.Id, 1)]));
        await fx.Inv.PostAsync(h.Approver, credit.Id);
        Assert.Equal((-4_400_000m, 4_000_000m), (await fx.Bal("AP", ncc), await fx.Bal("INV")));
        await Tie("trả hàng mua một phần");

        // 3. Trả tiền nhà cung cấp phần còn lại và cấn với hóa đơn.
        var pay = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 11), D(3, 11), "Trả tiền phụ gia",
            [new VoucherLineInput(fx.A("AP"), Side.Debit, 4_400_000, ncc), new VoucherLineInput(fx.A("BANK"), Side.Credit, 4_400_000)]));
        await s.Settlement.AutoAllocateAsync(h.Approver, fx.A("AP"), ncc, D(3, 11));
        Assert.Equal(0m, await fx.Bal("AP", ncc));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, fx.A("AP"), ncc, D(3, 31)));
        await Tie("trả tiền nhà cung cấp");

        // 4. Bán hai hóa đơn: 30 kg và 40 kg giá 80.000/kg, thuế 10%.
        async Task<CommercialInvoice> Sell(decimal kg, string no)
        {
            var issue = await PostedIssueAsync(fx, kg, D(3, 12), fx.Add);
            var inv = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, kh, "1C26TXK", no, D(3, 12), D(3, 12), "Bán phụ gia",
                [new InvoiceLineInput(80_000, issue.Id, 1, VatRate: 10)], DueDate: D(4, 11)));
            return await fx.Inv.PostAsync(h.Approver, inv.Id);
        }
        var sale1 = await Sell(30, "0000501"); var sale2 = await Sell(40, "0000502");
        Assert.Equal((6_160_000m, 500_000m), (await fx.Bal("AR", kh), await fx.Bal("INV")));   // 80 kg còn 10 kg × 50.000
        await Tie("bán");

        // 5. Khách trả một lần cho cả hai hóa đơn.
        var receipt = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 15), D(3, 15), "Thu tiền hai hóa đơn",
            [new VoucherLineInput(fx.A("BANK"), Side.Debit, 6_160_000), new VoucherLineInput(fx.A("AR"), Side.Credit, 6_160_000, kh)]));
        await s.Settlement.AllocateManyAsync(h.Approver, await ArLine(receipt.Id, "AR", kh), [(await ArLine(sale1.VoucherId!.Value, "AR", kh), null), (await ArLine(sale2.VoucherId!.Value, "AR", kh), null)], D(3, 15));
        Assert.Equal(0m, await fx.Bal("AR", kh));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, fx.A("AR"), kh, D(3, 31)));
        await Tie("thu một lần nhiều hóa đơn");

        // 6. Chi phí đến muộn: hóa đơn dịch vụ ghi vào chi phí sau khi đã bán.
        var lateCost = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Purchase, ncc, "1C26TAA", "0000320", D(3, 20), D(3, 20), "Vận chuyển tháng 3",
            [new InvoiceLineInput(1_000_000, Quantity: 1, AccountId: fx.A("EXP"), VatRate: 10)], DueDate: D(4, 19)));
        await fx.Inv.PostAsync(h.Approver, lateCost.Id);
        Assert.Equal((-1_100_000m, 1_000_000m), (await fx.Bal("AP", ncc), await fx.Bal("EXP")));
        await Tie("chi phí đến muộn");

        // 7. Khóa kỳ 3: còn chứng từ đã duyệt chưa ghi sổ thì không khóa được; khóa rồi thì ghi sổ vào kỳ bị từ chối, không có bút toán dở; mở lại có lý do rồi ghi được.
        var march = await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.PeriodNo == 3).Select(p => p.Id).SingleAsync();
        VoucherInput Extra(int day, decimal amount) => new(VoucherTypes.General, D(3, day), D(3, day), "Bổ sung chi phí",
            [new VoucherLineInput(fx.A("EXP"), Side.Debit, amount), new VoucherLineInput(fx.A("BANK"), Side.Credit, amount)]);
        var pending = await s.Engine.CreateDraftAsync(h.Preparer, Extra(28, 200_000));
        await s.Engine.SubmitAsync(h.Preparer, pending.Id); await s.Engine.ApproveAsync(h.Approver, pending.Id);
        await Assert.ThrowsAsync<DomainException>(() => s.Setup.LockPeriodAsync(h.Approver, march));
        s.Db.ChangeTracker.Clear();
        Assert.Equal(Hak.Domain.Organization.PeriodStatus.Open, await s.Db.AccountingPeriods.Where(p => p.Id == march).Select(p => p.Status).SingleAsync());
        await s.Engine.PostAsync(h.Approver, pending.Id);
        await s.Setup.LockPeriodAsync(h.Approver, march);
        var journals = await s.Db.JournalEntries.CountAsync();
        Assert.Equal(ErrorCodes.PeriodLocked, await CodeOf(() => h.PostedAsync(s, Extra(29, 50_000))));
        s.Db.ChangeTracker.Clear();
        Assert.Equal(journals, await s.Db.JournalEntries.CountAsync());
        Assert.Equal(1_200_000m, await fx.Bal("EXP"));
        await s.Setup.ReopenPeriodAsync(h.Approver, march, "Bổ sung chứng từ chi phí (thử)");
        await h.PostedAsync(s, Extra(29, 50_000));
        Assert.Equal(1_250_000m, await fx.Bal("EXP"));
        await Tie("mở lại kỳ và ghi sổ");
    }
}
