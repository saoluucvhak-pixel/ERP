using Hak.Application.Rules;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Đầu năm mới chuyển lãi, lỗ năm trước 4212 sang 4211. Số minh họa, đơn vị đồng.</summary>
public class YearResultTransferTests
{
    private const decimal M = 1_000_000m;
    private static readonly DateOnly Last = new(2026, 12, 31), First = new(2027, 1, 1);

    private sealed class Books : IDisposable
    {
        public TestHost H { get; private init; } = null!;
        public Scope S { get; private init; } = null!;
        public RegimeSample X { get; private init; } = null!;
        public YearResultTransferService Transfer { get; private init; } = null!;
        public Guid Year { get; private set; }

        /// <summary>Năm 2026 lãi (hoặc lỗ khi số âm) đã kết chuyển vào 4212; năm 2027 đã mở.</summary>
        public static async Task<Books> CreateAsync(decimal profit, string regime = "TT99-2025", bool nextYear = true)
        {
            var h = await TestHost.CreateAsync();
            var s = h.NewScope();
            var b = new Books { H = h, S = s, X = new RegimeSample(h, s, RegimeSample.LegalDir(regime), regime.StartsWith("TT99", StringComparison.Ordinal) ? RegimeSample.Tt99 : RegimeSample.Tt133), Transfer = new YearResultTransferService(s.Db, s.Engine) };
            await b.X.ImportChartAsync();
            await b.X.PostAsync(new(2026, 1, 1), VoucherTypes.OpeningBalance, b.X.D("bank", 1_000 * M), b.X.C("capital", 950 * M), b.X.C("profitPrior", 50 * M));
            if (profit > 0) await b.X.PostAsync(Last, VoucherTypes.General, b.X.D("bank", profit), b.X.C("profit", profit));
            if (profit < 0) await b.X.PostAsync(Last, VoucherTypes.General, b.X.D("profit", -profit), b.X.C("bank", -profit));
            if (nextYear) b.Year = (await s.Setup.CreateFiscalYearAsync(h.Admin, "FY2027", First, new(2027, 12, 31))).Id;
            return b;
        }

        public async Task LockAsync(int year = 2026)
        {
            foreach (var id in await S.Db.AccountingPeriods.Where(p => p.CompanyId == H.CompanyId && p.StartDate.Year == year).OrderBy(p => p.StartDate).Select(p => p.Id).ToListAsync())
                await S.Setup.LockPeriodAsync(H.Approver, id);
        }

        public async Task<YearResultTransfer> SeeAsync() => (await Transfer.ListAsync(H.Auditor)).Single(x => x.FiscalYearId == Year);
        public async Task<Voucher> DraftAsync() => await Transfer.GenerateAsync(H.Preparer, Year, (await SeeAsync()).Fingerprint);
        public async Task PostAsync(Voucher v) { await S.Engine.SubmitAsync(H.Preparer, v.Id); await S.Engine.ApproveAsync(H.Approver, v.Id); await S.Engine.PostAsync(H.Approver, v.Id); }
        public Task<decimal> BalanceAsync(string code, DateOnly at) => S.Ledger.AccountBalanceAsync(H.Auditor, X.Accounts[code], at);
        /// <summary>Mục chuyển lãi, lỗ năm trước trên bảng kiểm của tháng thứ <paramref name="month"/>; null = không có mục này.</summary>
        public async Task<CloseCheckItem?> CheckAsync(int month, int year = 2027)
        {
            var id = await S.Db.AccountingPeriods.Where(p => p.CompanyId == H.CompanyId && p.StartDate == new DateOnly(year, month, 1)).Select(p => p.Id).SingleAsync();
            return (await Checklist.ForPeriodAsync(H.Approver, id)).Items.SingleOrDefault(i => i.Code == "YEAR_RESULT");
        }
        public PeriodCloseChecklistService Checklist => new(S.Db, S.Stock, S.Settlement, S.Assets, S.Loans, new Hak.Application.Trade.InvoiceService(S.Db, S.Engine, S.Stock, S.Audit, H.Clock), S.Setup, new VatOffsetService(S.Db, S.Engine, S.Audit, H.Clock), S.Audit);
        public void Dispose() { S.Dispose(); H.Dispose(); }
    }

    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    [Theory]
    [InlineData("TT99-2025", 120)]
    [InlineData("TT133-2016", 120)]
    [InlineData("TT99-2025", -30)]
    [InlineData("TT133-2016", -30)]
    public async Task LockedYear_MovesItsResult_OnTheFirstDayOfTheNewYear_Once(string regime, int millions)
    {
        using var b = await Books.CreateAsync(millions * M, regime);
        await b.LockAsync();
        var seen = await b.SeeAsync();
        Assert.Equal(("Ready", millions * M, false), (seen.State, seen.Balance, seen.FromOpeningEntry));
        Assert.Equal([("4212", millions > 0 ? "D" : "C", Math.Abs(millions) * M), ("4211", millions > 0 ? "C" : "D", Math.Abs(millions) * M)], seen.Lines.Select(l => (l.AccountCode, l.Side, l.Amount)));

        var v = await b.DraftAsync();
        Assert.Equal((VoucherStatus.Draft, First, YearResultTransferService.SourceSystem), (v.Status, v.PostingDate, v.SourceSystem));
        Assert.Equal(-millions * M, await b.BalanceAsync("4212", First));                              // nháp chưa vào sổ
        Assert.Equal("Pending", (await b.SeeAsync()).State);
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => b.DraftAsync()));

        await b.PostAsync(v);
        Assert.Equal((0m, -(50 + millions) * M), (await b.BalanceAsync("4212", First), await b.BalanceAsync("4211", First)));
        Assert.Equal((-millions * M, -50 * M), (await b.BalanceAsync("4212", Last), await b.BalanceAsync("4211", Last)));   // số cuối năm trước không đổi
        var done = await b.SeeAsync();
        Assert.Equal(("Done", v.Number), (done.State, Assert.Single(done.Vouchers).Number));
        Assert.Equal(ErrorCodes.AlreadyClosed, await CodeOf(() => b.DraftAsync()));
        await LedgerInvariants.AssertAsync(b.S.Db);
    }

    [Fact]
    public async Task OpenPeriodInTheOldYear_BlocksTheTransfer()
    {
        using var b = await Books.CreateAsync(120 * M);
        var seen = await b.SeeAsync();
        Assert.Equal("WaitingForLock", seen.State);
        Assert.Empty(seen.Lines);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => b.DraftAsync()));
    }

    [Fact]
    public async Task ManualTransfer_CountsAsDone_AndADifferentAmountIsReported()
    {
        using var b = await Books.CreateAsync(120 * M);
        await b.LockAsync();
        var draft = await b.DraftAsync();
        // Kế toán lập tay đúng bút toán đó trong lúc bản nháp còn chờ: bản nháp không ghi sổ được nữa.
        await b.X.PostAsync(new(2027, 1, 5), VoucherTypes.General, b.X.D("profit", 100 * M), b.X.C("profitPrior", 100 * M));
        Assert.Equal(ErrorCodes.ClosingOutOfDate, await CodeOf(() => b.S.Engine.SubmitAsync(b.H.Preparer, draft.Id)));
        await b.S.Engine.CancelAsync(b.H.Preparer, draft.Id, "Đã lập tay");
        var seen = await b.SeeAsync();
        Assert.Equal("Mismatch", seen.State);
        Assert.Contains("20.000.000", seen.Message);
        await b.X.PostAsync(new(2027, 1, 6), VoucherTypes.General, b.X.D("profit", 20 * M), b.X.C("profitPrior", 20 * M));
        Assert.Equal("Done", (await b.SeeAsync()).State);
        Assert.Equal(ErrorCodes.AlreadyClosed, await CodeOf(() => b.DraftAsync()));
    }

    [Fact]
    public async Task ReopenedYear_StopsTheDraft_AndReversedTransferCanBeMadeAgain()
    {
        using var b = await Books.CreateAsync(120 * M);
        await b.LockAsync();
        var stale = (await b.SeeAsync()).Fingerprint;
        var draft = await b.DraftAsync();
        await b.S.Engine.SubmitAsync(b.H.Preparer, draft.Id);
        await b.S.Engine.ApproveAsync(b.H.Approver, draft.Id);
        var december = await b.S.Db.AccountingPeriods.Where(p => p.CompanyId == b.H.CompanyId && p.EndDate == Last).Select(p => p.Id).SingleAsync();
        await b.S.Setup.ReopenPeriodAsync(b.H.Approver, december, "Bổ sung chi phí");
        Assert.Equal(ErrorCodes.ClosingOutOfDate, await CodeOf(() => b.S.Engine.PostAsync(b.H.Approver, draft.Id)));
        await b.X.PostAsync(Last, VoucherTypes.General, b.X.D("profit", 15 * M), b.X.C("bank", 15 * M));
        await b.S.Setup.LockPeriodAsync(b.H.Approver, december);
        Assert.Equal(ErrorCodes.ClosingOutOfDate, await CodeOf(() => b.S.Engine.PostAsync(b.H.Approver, draft.Id)));       // khóa lại nhưng số đã đổi
        await b.S.Engine.RejectAsync(b.H.Approver, draft.Id, "Số cuối năm đã đổi");
        await b.S.Engine.CancelAsync(b.H.Preparer, draft.Id, "Số cuối năm đã đổi");
        Assert.Equal(ErrorCodes.ClosingOutOfDate, await CodeOf(() => b.Transfer.GenerateAsync(b.H.Preparer, b.Year, stale)));
        var second = await b.DraftAsync();
        Assert.Equal(105 * M, second.Lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount));
        await b.PostAsync(second);
        await b.S.Engine.ReverseAsync(b.H.Approver, second.Id, new(2027, 1, 20), "Lập lại");
        Assert.Equal("Ready", (await b.SeeAsync()).State);
        await b.PostAsync(await b.DraftAsync());
        Assert.Equal((0m, -155 * M), (await b.BalanceAsync("4212", new(2027, 1, 31)), await b.BalanceAsync("4211", new(2027, 1, 31))));
        await LedgerInvariants.AssertAsync(b.S.Db);
    }

    [Fact]
    public async Task FirstYearInTheSoftware_UsesTheOpeningEntry_AndIgnoresThisYearsResult()
    {
        using var b = await Books.CreateAsync(0, nextYear: false);
        var year = await b.S.Db.FiscalYears.Where(y => y.CompanyId == b.H.CompanyId).Select(y => y.Id).SingleAsync();
        async Task<YearResultTransfer> See() => (await b.Transfer.ListAsync(b.H.Auditor)).Single();
        Assert.Equal("Nothing", (await See()).State);
        await b.X.PostAsync(new(2026, 1, 1), VoucherTypes.OpeningBalance, b.X.D("bank", 40 * M), b.X.C("profit", 40 * M));
        await b.X.PostAsync(new(2026, 1, 31), VoucherTypes.Closing, b.X.D("result", 7 * M), b.X.C("profit", 7 * M));   // lãi tháng 1 của năm nay
        var seen = await See();
        Assert.Equal(("Ready", 40 * M, true), (seen.State, seen.Balance, seen.FromOpeningEntry));
        var v = await b.Transfer.GenerateAsync(b.H.Preparer, year, seen.Fingerprint);
        await b.PostAsync(v);
        Assert.Equal((-7 * M, -90 * M), (await b.BalanceAsync("4212", new(2026, 1, 31)), await b.BalanceAsync("4211", new(2026, 1, 31))));
    }

    /// <summary>
    /// B09, bảng biến động vốn chủ sở hữu: cả TK 421 nằm trong một khoản mục (TT99 mã số 420), nên bước chuyển 4212 sang 4211 theo quy định của TK 421 không phải là tăng hay giảm.
    /// Chuyển, đảo rồi chuyển lại cũng vậy; chia lãi thì vẫn là giảm.
    /// </summary>
    [Theory]
    [InlineData("TT99-2025", 120, "mau-B09-DN-V27-von-chu-so-huu.json", "V27A.3", "V27A.6", 6)]
    [InlineData("TT99-2025", -30, "mau-B09-DN-V27-von-chu-so-huu.json", "V27A.3", "V27A.6", 6)]
    [InlineData("TT99-2025", 120, "mau-B09-DNKLT-V27-von-chu-so-huu.json", "V27A.3", "V27A.6", 6)]
    [InlineData("TT99-2025", 120, "mau-B09a-DN-VI3-von-chu-so-huu.json", "VI3.3", "VI3.6", 6)]
    [InlineData("TT133-2016", 120, "mau-B09-DNN-V13-von-chu-so-huu.json", "V13.2", "V13.3", 5)]
    [InlineData("TT133-2016", -30, "mau-B09-DNNKLT-V10-von-chu-so-huu.json", "V10.2", "V10.3", 5)]
    public async Task EquityNote_LeavesTheTransferOutOfIncreasesAndDecreases(string regime, int millions, string form, string increase, string decrease, int column)
    {
        using var b = await Books.CreateAsync(millions * M, regime);
        await b.LockAsync();
        var first = await b.DraftAsync();
        await b.PostAsync(first);
        await b.X.PostAsync(new(2027, 1, 10), VoucherTypes.General, b.X.D("profitPrior", 10 * M), b.X.C("bank", 10 * M));   // chia lãi

        async Task CheckAsync()
        {
            var run = await b.X.RunAsync(form, First, new(2027, 12, 31));
            decimal?[] Row(string code) => [.. run.Lines.Single(l => l.Code == code).Values!];
            Assert.All(run.Lines, l => Assert.Null(l.Error));
            Assert.Equal((0m, 10 * M), (Row(increase)[column], Row(decrease)[column]));
            Assert.Equal((0m, 10 * M), (Row(increase)[^1], Row(decrease)[^1]));
            Assert.True(run.ChecksPassed);
        }
        await CheckAsync();
        await b.S.Engine.ReverseAsync(b.H.Approver, first.Id, new(2027, 1, 20), "Lập lại");
        await CheckAsync();
        await b.PostAsync(await b.DraftAsync());
        await CheckAsync();
    }

    [Fact]
    public async Task Roles_ChooseTheAccounts_AndALockedFirstPeriodOrMissingRightIsRefused()
    {
        using var b = await Books.CreateAsync(120 * M);
        await b.LockAsync();
        await b.S.Rules.SetRoleMappingAsync(b.H.Admin, YearResultTransferService.PriorRole, "4212");
        Assert.Equal("NotConfigured", (await b.SeeAsync()).State);
        await b.S.Rules.SetRoleMappingAsync(b.H.Admin, YearResultTransferService.PriorRole, "41111");
        Assert.Equal(["4212", "41111"], (await b.SeeAsync()).Lines.Select(l => l.AccountCode));
        var fingerprint = (await b.SeeAsync()).Fingerprint;
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => b.Transfer.GenerateAsync(b.H.Auditor, b.Year, fingerprint)));
        await b.S.Setup.LockPeriodAsync(b.H.Approver, await b.S.Db.AccountingPeriods.Where(p => p.CompanyId == b.H.CompanyId && p.StartDate == First).Select(p => p.Id).SingleAsync());
        Assert.Equal("FirstPeriodLocked", (await b.SeeAsync()).State);
        Assert.Equal(ErrorCodes.PeriodLocked, await CodeOf(() => b.DraftAsync()));
    }

    [Fact]
    public async Task Checklist_AsksForTheTransfer_WhenClosingTheFirstAndTheLastPeriodOfTheYear()
    {
        using var b = await Books.CreateAsync(120 * M);
        Assert.Equal("Confirm", (await b.CheckAsync(1))!.Severity);                       // năm trước chưa khóa hết
        await b.LockAsync();
        var item = (await b.CheckAsync(1))!;
        Assert.Equal(("Confirm", 1, (decimal?)(120 * M), "periods"), (item.Severity, item.Count, item.Amount, item.Screen));
        Assert.Contains("Chưa lập chứng từ chuyển", item.Detail);
        Assert.Null(await b.CheckAsync(2));                                                // giữa năm không nhắc lại
        Assert.Equal("Confirm", (await b.CheckAsync(12))!.Severity);

        var january = await b.S.Db.AccountingPeriods.Where(p => p.CompanyId == b.H.CompanyId && p.StartDate == First).Select(p => p.Id).SingleAsync();
        var others = (await b.Checklist.ForPeriodAsync(b.H.Approver, january)).Items.Where(i => i.Severity == "Confirm" && i.Code != "YEAR_RESULT").Select(i => new CloseConfirmation(i.Code, "Thử")).ToList();
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => b.Checklist.LockCheckedAsync(b.H.Approver, january, others)));

        var draft = await b.DraftAsync();
        Assert.Contains(draft.Number, (await b.CheckAsync(1))!.Detail);
        Assert.Equal("Confirm", (await b.CheckAsync(1))!.Severity);
        await b.PostAsync(draft);
        item = (await b.CheckAsync(1))!;
        Assert.Equal(("Ok", 0), (item.Severity, item.Count));
        Assert.Equal("Ok", (await b.CheckAsync(12))!.Severity);
        await b.Checklist.LockCheckedAsync(b.H.Approver, january, others);
    }

    [Fact]
    public async Task Checklist_AfterTheFirstPeriodWasLockedWithoutTheTransfer_StillAsksAtTheYearEnd()
    {
        using var b = await Books.CreateAsync(-30 * M);
        await b.LockAsync();
        var january = await b.S.Db.AccountingPeriods.Where(p => p.CompanyId == b.H.CompanyId && p.StartDate == First).Select(p => p.Id).SingleAsync();
        await b.S.Setup.LockPeriodAsync(b.H.Approver, january);
        var item = (await b.CheckAsync(12))!;
        Assert.Equal(("Confirm", (decimal?)(-30 * M)), (item.Severity, item.Amount));
        Assert.Contains("Mở lại kỳ", item.Detail);
    }

    [Fact]
    public async Task Checklist_WithNothingToTransfer_HasNoSuchItem()
    {
        using var b = await Books.CreateAsync(0);
        Assert.Null(await b.CheckAsync(1));
        Assert.Null(await b.CheckAsync(12));
        Assert.Null(await b.CheckAsync(1, 2026));
    }
}
