using Hak.Domain.Ledger;
using Hak.Domain.Vouchers;

namespace Hak.Domain.Tests;

public class SpecialJournalTests
{
    private static readonly Guid Cash = Guid.NewGuid(), Bank = Guid.NewGuid(), Inv = Guid.NewGuid(), Rev = Guid.NewGuid(), Ar = Guid.NewGuid(), Adv = Guid.NewGuid(), Exp = Guid.NewGuid(), Ap = Guid.NewGuid(), Bank2 = Guid.NewGuid();
    private static readonly SpecialJournalContext Ctx = new(new HashSet<Guid> { Cash }, new HashSet<Guid> { Bank, Bank2 }, new HashSet<Guid> { Inv }, new HashSet<Guid> { Rev }, new HashSet<Guid> { Ap, Adv });

    private static IReadOnlyList<SpecialJournal> Touch(string type, params (Guid, Side)[] lines) => SpecialJournals.Touched(type, lines, Ctx);

    [Fact]
    public void CashWithdrawal_IsBothReceiptAndPayment_RecordedOnceInReceipts()
    {
        var t = Touch(VoucherTypes.General, (Cash, Side.Debit), (Bank, Side.Credit));   // rút tiền gửi nhập quỹ
        Assert.Equal([SpecialJournal.CashReceipts, SpecialJournal.CashPayments], t);
        Assert.Equal(SpecialJournal.CashReceipts, SpecialJournals.Main(t));
    }

    [Fact]
    public void CashPrecedesBank_DirectionOfCashAccountDecidesMainJournal()
    {
        var deposit = Touch(VoucherTypes.General, (Bank, Side.Debit), (Cash, Side.Credit));            // nộp tiền mặt vào ngân hàng: Có tiền mặt → chi tiền
        Assert.Equal([SpecialJournal.CashPayments, SpecialJournal.CashReceipts], deposit);
        Assert.Equal(SpecialJournal.CashPayments, SpecialJournals.Main(deposit));
        var bankOnly = Touch(VoucherTypes.General, (Bank, Side.Debit), (Bank2, Side.Credit));         // chuyển giữa hai TK ngân hàng: không có tiền mặt, thu trước chi
        Assert.Equal(SpecialJournal.CashReceipts, SpecialJournals.Main(bankOnly));
        Assert.Equal([SpecialJournal.CashPayments], Touch(VoucherTypes.General, (Exp, Side.Debit), (Bank, Side.Credit)));
    }

    [Fact]
    public void AdvanceSettlementForMaterials_WithCashRefund_IsReceiptAndPurchase_MainIsCashReceipts()
    {
        var t = Touch(VoucherTypes.General, (Inv, Side.Debit), (Cash, Side.Debit), (Adv, Side.Credit));   // hoàn ứng mua vật tư kèm hoàn tiền thừa
        Assert.Equal([SpecialJournal.CashReceipts, SpecialJournal.Purchases], t);
        Assert.Equal(SpecialJournal.CashReceipts, SpecialJournals.Main(t));      // ưu tiên tiền mặt
    }

    [Fact]
    public void ReturnsAndReversals_StayInTheBookOfTheOriginal()
    {
        Assert.Equal([SpecialJournal.Purchases], Touch(VoucherTypes.General, (Ap, Side.Debit), (Inv, Side.Credit)));   // xuất trả người bán, đảo phiếu nhập
        IReadOnlyList<SpecialJournal> Undo(string original, params (Guid, Side)[] lines) => SpecialJournals.Touched(VoucherTypes.Reversal, lines, Ctx, original);
        Assert.Equal([SpecialJournal.Sales], Undo(VoucherTypes.SalesInvoice, (Rev, Side.Debit), (Ar, Side.Credit)));
        Assert.Equal([SpecialJournal.Sales], Undo(VoucherTypes.General, (Rev, Side.Debit), (Ar, Side.Credit)));
        Assert.Equal([SpecialJournal.Purchases], Undo(VoucherTypes.PurchaseInvoice, (Ap, Side.Debit), (Exp, Side.Credit)));
        Assert.Empty(Undo(VoucherTypes.Closing, (Exp, Side.Debit), (Rev, Side.Credit)));                                // đảo kết chuyển không phải bán hàng
        Assert.Equal([SpecialJournal.CashPayments], Undo(VoucherTypes.General, (Ar, Side.Debit), (Cash, Side.Credit)));  // đảo phiếu thu: tiền ra, ghi ở chi tiền
    }

    [Fact]
    public void MoneyBook_RecordsOnlyWhatWasReceived()
    {
        Dictionary<Guid, decimal> Net(params (Guid, decimal)[] x) => x.ToDictionary(p => p.Item1, p => p.Item2);
        Assert.Equal(Net((Ar, 90)), SpecialJournals.AgainstMoney(90, Net((Ar, 100), (Exp, -10))));                 // khách trả 90, phí 10 hạch toán riêng
        Assert.Equal(Net((Rev, 100), (Ap, 10)), SpecialJournals.AgainstMoney(110, Net((Rev, 100), (Ap, 10))));      // không có dòng ngược chiều: giữ nguyên
        var many = SpecialJournals.AgainstMoney(100, Net((Rev, 100), (Ap, 50), (Ar, 50), (Exp, -100)));             // nhiều tài khoản: chia theo tỷ lệ
        Assert.Equal(Net((Rev, 50), (Ap, 25), (Ar, 25)), many);
        var odd = SpecialJournals.AgainstMoney(100, Net((Rev, 50), (Ap, 50), (Ar, 50), (Exp, -50)));
        Assert.Equal(100, odd.Values.Sum()); Assert.All(odd.Values, v => Assert.Equal(v, decimal.Truncate(v)));     // tiền đồng: không sinh số lẻ
    }

    [Fact]
    public void SinglePurposeEntries_AreNotDuplicates()
    {
        Assert.Equal([SpecialJournal.CashReceipts], Touch(VoucherTypes.General, (Cash, Side.Debit), (Ar, Side.Credit)));
        Assert.Equal([SpecialJournal.CashPayments], Touch(VoucherTypes.General, (Exp, Side.Debit), (Cash, Side.Credit)));
        Assert.Equal([SpecialJournal.Sales], Touch(VoucherTypes.General, (Ar, Side.Debit), (Rev, Side.Credit)));
        Assert.Equal([SpecialJournal.Purchases], Touch(VoucherTypes.General, (Inv, Side.Debit), (Ap, Side.Credit)));
        Assert.Equal([SpecialJournal.Purchases], Touch(VoucherTypes.PurchaseInvoice, (Exp, Side.Debit), (Ap, Side.Credit)));   // hóa đơn mua dịch vụ
        Assert.Empty(Touch(VoucherTypes.General, (Exp, Side.Debit), (Ap, Side.Credit)));
        Assert.Equal(SpecialJournal.General, SpecialJournals.Main([]));
    }

    [Fact]
    public void ProductionReceipt_AndOpeningAndClosing_AreNotPurchases()
    {
        Assert.Empty(Touch(VoucherTypes.General, (Inv, Side.Debit), (Exp, Side.Credit)));                 // nhập thành phẩm: đối ứng chi phí, không phải công nợ / tiền
        Assert.Empty(Touch(VoucherTypes.OpeningBalance, (Cash, Side.Debit), (Rev, Side.Credit)));
        Assert.Empty(Touch(VoucherTypes.Closing, (Rev, Side.Debit), (Cash, Side.Credit)));
    }
}
