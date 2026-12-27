using Hak.Application.Accounting;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Sổ Nhật ký chung (S03a) và Sổ Cái (S03b) theo Phụ lục III Thông tư 99/2025.</summary>
public class MainBookTests
{
    private static DateOnly D(int month, int day) => new(2026, month, day);

    private static VoucherInput Gl(TestHost h, DateOnly date, string debit, string credit, decimal amount, string? partner = null, DateOnly? document = null)
        => new(VoucherTypes.General, document ?? date, date, $"{debit}/{credit}", [
            new VoucherLineInput(h.Acc[credit], Side.Credit, amount, credit is "AR" or "AP" ? h.Partner[partner!] : null),   // dòng Có nhập trước
            new VoucherLineInput(h.Acc[debit], Side.Debit, amount, debit is "AR" or "AP" ? h.Partner[partner!] : null)]);

    [Fact]
    public async Task Journal_NumbersLinesFromTheYearStart_DebitFirst_AndCarriesTheEarlierTotal()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, Gl(h, D(1, 1), "CASH", "REV", 9_999) with { VoucherType = VoucherTypes.OpeningBalance });   // số dư đầu kỳ: không phải nghiệp vụ
        await h.PostedAsync(s, Gl(h, D(2, 10), "CASH", "REV", 500));
        await h.PostedAsync(s, Gl(h, D(3, 9), "CASH", "AR", 300, "KH01"));
        await h.PostedAsync(s, Gl(h, D(3, 5), "AR", "REV", 1_000, "KH01", D(3, 4)));   // lập sau nhưng ngày trước

        var b = await s.Ledger.GeneralJournalAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal([(3, "AR", 1_000m, 0m), (4, "REV", 0m, 1_000m), (5, "CASH", 300m, 0m), (6, "AR", 0m, 300m)], b.Rows.Select(r => (r.RowNo, r.AccountCode, r.Debit, r.Credit)));
        Assert.Equal((D(3, 4), D(3, 5), "KH01"), (b.Rows[0].DocumentDate, b.Rows[0].PostingDate, b.Rows[0].PartnerCode));
        Assert.Equal((D(1, 1), 500m, 500m, 1_300m, 1_300m), (b.YearStart, b.CarriedDebit, b.CarriedCredit, b.TotalDebit, b.TotalCredit));
        // Tổng phát sinh trên sổ bằng tổng phát sinh của bảng cân đối cùng kỳ.
        var tb = await s.Ledger.TrialBalanceAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal((tb.TotalPeriodDebit, tb.TotalPeriodCredit), (b.TotalDebit, b.TotalCredit));
    }

    [Fact]
    public async Task MainLedger_PointsToTheJournalLine_AndAccumulatesFromTheQuarterStart()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, Gl(h, D(1, 1), "CASH", "REV", 100) with { VoucherType = VoucherTypes.OpeningBalance });
        await h.PostedAsync(s, Gl(h, D(3, 20), "CASH", "REV", 10));     // quý I
        await h.PostedAsync(s, Gl(h, D(4, 5), "CASH", "REV", 200));     // quý II, trước kỳ xem
        await h.PostedAsync(s, Gl(h, D(5, 5), "AR", "REV", 1_000, "KH01"));
        await h.PostedAsync(s, Gl(h, D(5, 6), "CASH", "AR", 400, "KH01"));

        var b = await s.Ledger.MainLedgerAsync(h.Auditor, h.Acc["CASH"], D(5, 1), D(5, 31));
        var row = Assert.Single(b.Rows);
        var journal = await s.Ledger.GeneralJournalAsync(h.Auditor, D(5, 1), D(5, 31));
        Assert.Equal((7, "AR", 400m, 0m), (row.RowNo, row.CounterAccounts, row.Debit, row.Credit));
        Assert.Equal("CASH", journal.Rows.Single(r => r.RowNo == row.RowNo).AccountCode);
        Assert.Equal((310m, 0m, 400m, 0m, 710m, 0m), (b.OpeningDebit, b.OpeningCredit, b.TotalDebit, b.TotalCredit, b.ClosingDebit, b.ClosingCredit));
        Assert.Equal((D(4, 1), 600m, 0m), (b.QuarterStart, b.QuarterDebit, b.QuarterCredit));
    }

    [Fact]
    public async Task MainLedger_OfAParentAccount_AddsItsChildren_AndAgreesWithTheTrialBalance()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var parent = (await s.Db.Accounts.FindAsync(h.Acc["AR"]))!;
        var main = new Hak.Domain.Catalog.Account { Id = Guid.CreateVersion7(), CompanyId = parent.CompanyId, Code = "TH", Name = "Tổng hợp", IsPostable = false, IsActive = true, RegimeVersionId = parent.RegimeVersionId, CreatedAt = parent.CreatedAt, CreatedBy = parent.CreatedBy };
        s.Db.Accounts.Add(main); await s.Db.SaveChangesAsync();
        parent.ParentId = main.Id; (await s.Db.Accounts.FindAsync(h.Acc["CASH"]))!.ParentId = main.Id; await s.Db.SaveChangesAsync();
        await h.PostedAsync(s, Gl(h, D(3, 5), "AR", "REV", 1_000, "KH01"));
        await h.PostedAsync(s, Gl(h, D(3, 6), "CASH", "AR", 1_200, "KH01"));   // trả thừa: đối tượng dư Có, không bù trừ với tiền
        var b = await s.Ledger.MainLedgerAsync(h.Auditor, main.Id, D(3, 1), D(3, 31));
        Assert.Equal([(1_000m, 0m), (1_200m, 0m), (0m, 1_200m)], b.Rows.Select(r => (r.Debit, r.Credit)));
        var tb = (await s.Ledger.TrialBalanceAsync(h.Auditor, D(3, 1), D(3, 31), rollup: true)).Groups.Single(g => g.AccountId == main.Id);
        Assert.Equal((tb.PeriodDebit, tb.PeriodCredit, tb.ClosingDebit, tb.ClosingCredit), (b.TotalDebit, b.TotalCredit, b.ClosingDebit, b.ClosingCredit));
        Assert.Equal((1_200m, 200m), (b.ClosingDebit, b.ClosingCredit));
    }

    [Fact]
    public async Task MainBooks_StayInsideOneFiscalYear_AndNeedTheReportRight()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        async Task<string> Code(Func<Task> f) => (await Assert.ThrowsAsync<DomainException>(f)).Code;
        Assert.Equal(ErrorCodes.ValidationFailed, await Code(() => s.Ledger.GeneralJournalAsync(h.Auditor, new(2025, 12, 1), D(1, 31))));
        Assert.Equal(ErrorCodes.ValidationFailed, await Code(() => s.Ledger.MainLedgerAsync(h.Auditor, h.Acc["CASH"], D(3, 31), D(3, 1))));
        Assert.Equal(ErrorCodes.AccountNotFound, await Code(() => s.Ledger.MainLedgerAsync(h.Auditor, Guid.NewGuid(), D(3, 1), D(3, 31))));
        Assert.Equal(ErrorCodes.Forbidden, await Code(() => s.Ledger.MainLedgerAsync(h.Preparer with { Permissions = new HashSet<string>() }, h.Acc["CASH"], D(3, 1), D(3, 31))));
    }
}
