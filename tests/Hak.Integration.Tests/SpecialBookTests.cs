using Hak.Application.Accounting;
using Hak.Domain.Common;
using Hak.Domain.Ledger;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Sổ nhật ký thu tiền, chi tiền, mua hàng, bán hàng (S03a1 đến S03a4) theo Phụ lục III Thông tư 99/2025.</summary>
public class SpecialBookTests
{
    private static DateOnly D(int month, int day) => new(2026, month, day);

    private static async Task<(TestHost H, Scope S, SpecialJournalService Books)> SetupAsync()
    {
        var h = await TestHost.CreateAsync();
        var s = h.NewScope();
        foreach (var code in new[] { "INV", "INV2", "GRNI", "VATIN", "VATOUT", "S1", "S2", "S3", "S4", "FEE" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, "Tên " + code)).Id;
        foreach (var (role, code) in new[] { ("AP_TRADE", "AP"), ("GRNI", "GRNI"), ("SALES_REVENUE", "S1") }) await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        await s.Stock.CreateItemAsync(h.Admin, "HH", "Hàng hóa", "cái", "INV"); await s.Stock.CreateItemAsync(h.Admin, "VL", "Vật liệu", "cái", "INV2");
        return (h, s, new SpecialJournalService(s.Db));
    }

    /// <summary>Số dương ghi Nợ, số âm ghi Có.</summary>
    private static Task<Voucher> Post(TestHost h, Scope s, DateOnly date, string description, params (string Account, decimal Amount)[] lines)
        => h.PostedAsync(s, new VoucherInput(VoucherTypes.General, date, date, description, lines.Select(l => new VoucherLineInput(h.Acc[l.Account], l.Amount > 0 ? Side.Debit : Side.Credit, Math.Abs(l.Amount),
            l.Account == "AR" ? h.Partner["KH01"] : l.Account == "AP" ? h.Partner["NCC01"] : null)).ToList()));

    private static void CrossFoots(SpecialJournalForm f)
    {
        foreach (var sum in new[] { f.Carried, f.Total }) Assert.Equal(sum.Main, sum.Amounts.Sum() + sum.Other);
        Assert.Equal((f.Total.Main, f.Total.Other), (f.Rows.Sum(r => r.Main ?? 0), f.Rows.Sum(r => r.Other ?? 0)));
        for (var i = 0; i < f.Columns.Count; i++) Assert.Equal(f.Total.Amounts[i], f.Rows.Sum(r => r.Amounts[i] ?? 0));
    }

    [Fact]
    public async Task Receipts_SpreadCounterAccounts_CarryTheYear_AndLeaveOutEntriesOfAnotherBook()
    {
        var (h, s, books) = await SetupAsync(); using var _ = h; using var __ = s;
        await Post(h, s, D(2, 3), "Thu nợ", ("CASH", 100), ("AR", -100));
        await Post(h, s, D(3, 1), "Thu nợ, khách trừ phí", ("CASH", 90), ("FEE", 10), ("AR", -100));
        await Post(h, s, D(3, 2), "Bán lẻ", ("CASH", 110), ("S1", -100), ("VATOUT", -10));
        await Post(h, s, D(3, 3), "Nộp tiền vào ngân hàng", ("BANK", 40), ("CASH", -40));   // sổ chính: chi tiền

        var f = await books.FormAsync(h.Auditor, SpecialJournal.CashReceipts, D(3, 1), D(3, 31), null, [h.Acc["AR"], h.Acc["S1"]]);
        Assert.Equal(["AR", "S1"], f.Columns.Select(c => c.Code));
        Assert.Equal((100m, 100m, 0m), (f.Carried.Main, f.Carried.Amounts[0], f.Carried.Other));
        Assert.Equal([(90m, 90m, null, null, null), (110m, null, 100m, 10m, "VATOUT")], f.Rows.Select(r => (r.Main!.Value, r.Amounts[0], r.Amounts[1], r.Other, r.OtherAccount)));
        Assert.Equal((200m, 1, 40m), (f.Total.Main, f.LeftOutCount, f.LeftOutAmount));
        Assert.Equal(10m, f.NotMoney);   // phí 10 không ghi ở sổ thu tiền
        CrossFoots(f);

        // Mở riêng cho tiền gửi: khoản nộp tiền vẫn chỉ ghi ở sổ chi tiền.
        var bank = await books.FormAsync(h.Auditor, SpecialJournal.CashReceipts, D(3, 1), D(3, 31), h.Acc["BANK"], []);
        Assert.Empty(bank.Rows); Assert.Equal((1, 40m), (bank.LeftOutCount, bank.LeftOutAmount));
        var paid = await books.FormAsync(h.Auditor, SpecialJournal.CashPayments, D(3, 1), D(3, 31), h.Acc["CASH"], []);
        Assert.Equal((40m, "BANK", 40m), (paid.Total.Main, paid.Columns.Single().Code, paid.Total.Amounts[0])); CrossFoots(paid);
    }

    [Fact]
    public async Task MoreCounterAccountsThanColumns_GoToOther_OneRowEach()
    {
        var (h, s, books) = await SetupAsync(); using var _ = h; using var __ = s;
        await Post(h, s, D(1, 5), "Thu vốn", ("CASH", 100), ("REV", -100));
        await Post(h, s, D(3, 1), "Chi nhiều khoản", ("INV", 1), ("INV2", 2), ("VATIN", 3), ("FEE", 4), ("S2", 5), ("S3", 6), ("CASH", -21));
        await Post(h, s, D(3, 2), "Chi", ("S2", 5), ("S3", 6), ("CASH", -11));
        var f = await books.FormAsync(h.Auditor, SpecialJournal.CashPayments, D(3, 1), D(3, 31), null, []);
        Assert.Equal(["FEE", "INV", "S2", "S3"], f.Columns.Select(c => c.Code));   // dùng nhiều nhất trước, bằng nhau thì theo số hiệu
        Assert.Equal([(21m, 2m, "INV2"), (null, 3m, "VATIN"), (11m, null, null)], f.Rows.Select(r => (r.Main, r.Other, r.OtherAccount)));
        Assert.All(f.Rows[1].Amounts, Assert.Null);
        CrossFoots(f);
    }

    [Fact]
    public async Task Form_StaysInOneFiscalYear_AndTakesOnlyMoneyAccounts()
    {
        var (h, s, books) = await SetupAsync(); using var _ = h; using var __ = s;
        async Task<string> Code(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
        Assert.Equal(ErrorCodes.ValidationFailed, await Code(() => books.FormAsync(h.Auditor, SpecialJournal.CashReceipts, new(2025, 12, 1), D(1, 31), null, [])));
        Assert.Equal(ErrorCodes.ValidationFailed, await Code(() => books.FormAsync(h.Auditor, SpecialJournal.CashReceipts, D(1, 1), D(1, 31), h.Acc["AR"], [])));
        Assert.Equal(ErrorCodes.ValidationFailed, await Code(() => books.FormAsync(h.Auditor, SpecialJournal.General, D(1, 1), D(1, 31), null, [])));
    }
}
