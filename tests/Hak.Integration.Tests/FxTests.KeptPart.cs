using Hak.Application.Fx;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP 27, nhóm 1: phần nợ đã trích lập dự phòng giữ đúng giá trị ghi sổ gốc qua các lần đánh giá lại.</summary>
public partial class FxTests
{
    private const string Qd01 = "Trích lập dự phòng theo QĐ 01";

    /// <summary>10.000 USD × 25.000, giữ 4.000 USD, đánh giá 31/03: công nợ 251.800.000 (hoặc theo tỷ giá khác).</summary>
    private static async Task<(TestHost, Scope)> KeptAsync(decimal rate = 25_300, decimal kept = 4_000)
    {
        var (h, s, line) = await ReceivableAsync(10_000, 25_000);
        await RunFxAsync(h, s, Mar31, rate, new FxExclusion(line, Qd01, kept));
        return (h, s);
    }

    private static async Task<FxRevaluationRun> RunFxAsync(TestHost h, Scope s, DateOnly date, decimal rate, params FxExclusion[] exclusions)
    {
        h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(1);
        FxRate[] rates = [UsdRate(rate, rate)];
        var plan = await s.Fx.PreviewAsync(h.Approver, date, rates, exclusions);
        return await s.Fx.RevalueAsync(h.Approver, date, rates, "NH", exclusions, plan.Fingerprint);
    }

    private static Task<FxRevaluationPlan> PlanOf(TestHost h, Scope s, DateOnly date, decimal rate, params FxExclusion[] exclusions) => s.Fx.PreviewAsync(h.Approver, date, [UsdRate(rate, rate)], exclusions);

    [Theory]
    [InlineData(25_300, 251_800_000, -1_800_000)]
    [InlineData(24_700, 248_200_000, 1_800_000)]
    public async Task Kept_SameBasisSameRate_LeavesNothingToRevalue_HoweverOftenItIsRun(decimal rate, decimal open, decimal diff)
    {
        var (h, s) = await KeptAsync(rate); using var _ = h; using var __ = s;
        for (var i = 0; i < 3; i++)
        {
            using var again = h.NewScope();                                            // như tải lại màn
            var id = (await InvoiceItemAsync(h, again, Mar31)).JournalLineId;
            foreach (var x in new FxExclusion[][] { [], [new(id, Qd01, 4_000)] })       // quên chọn lại, rồi chọn lại đúng căn cứ trên mã dòng mới
            {
                var plan = await PlanOf(h, again, Mar31, rate, x);
                Assert.Equal((0m, 0m), (plan.Gains, plan.Losses));
                Assert.Equal((open, 4_000m), (plan.Rows.Single().Target, plan.Rows.Single().ExcludedForeign));
                Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => RunFxAsync(h, again, Mar31, rate, x)));
            }
            var stale = (await again.Fx.StalenessAsync(h.Auditor, Mar31))!;
            Assert.Equal((0m, false), (stale.Pending, stale.Stale));
        }
        Assert.Equal((open, diff), ((await InvoiceItemAsync(h, s, Mar31)).Open, await BalanceAsync(s, h.Acc["FXDIFF"])));
    }

    [Fact]
    public async Task Kept_NewInvoice_SupplementaryRunBooksOnlyTheNewPart()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        await PostAsync(h, s, new(2026, 3, 30), "Bán thêm, cùng khách", Usd(h.Acc["AR"], Side.Debit, 100, 25_000, h.Partner["KH01"]), new(h.Acc["REV"], Side.Credit, 2_500_000));
        Assert.Equal(30_000m, (await s.Fx.StalenessAsync(h.Auditor, Mar31))!.Pending);
        await RunFxAsync(h, s, Mar31, 25_300);
        Assert.Equal(-1_830_000m, await BalanceAsync(s, h.Acc["FXDIFF"]));
        Assert.False((await s.Fx.StalenessAsync(h.Auditor, Mar31))!.Stale);
        var kept = Assert.Single((await s.FxExplanation.GetAsync(h.Auditor, Mar1, Mar31)).Excluded);   // chạy bổ sung không nhân đôi phần giữ nguyên
        Assert.Equal((4_000m, 100_000_000m, Qd01), (kept.Foreign, kept.Book, kept.Reason));
    }

    [Fact]
    public async Task Kept_NextPeriod_KeepsTheOriginalBookValue()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        await RunFxAsync(h, s, new(2026, 4, 30), 25_500);
        Assert.Equal(253_000_000m, (await InvoiceItemAsync(h, s, new(2026, 4, 30))).Open);   // 100.000.000 + 6.000 × 25.500
        Assert.Equal(-3_000_000m, await BalanceAsync(s, h.Acc["FXDIFF"]));
        Assert.Equal(100_000_000m, Assert.Single((await s.FxExplanation.GetAsync(h.Auditor, new(2026, 4, 1), new(2026, 4, 30))).Excluded).Book);
    }

    private static readonly DateOnly Apr30 = new(2026, 4, 30), May31 = new(2026, 5, 31);

    private static async Task<Voucher> CollectAsync(TestHost h, Scope s, DateOnly date, decimal usd, decimal rate = 25_300)
    {
        var v = await s.FxPayments.CreateDraftAsync(h.Preparer, new FxPaymentInput(date, h.Acc["BANKUSD"], rate, "Thu một phần", [new FxSettleItem((await InvoiceItemAsync(h, s, date)).JournalLineId, usd)]));
        await PostDraftAsync(h, s, v);
        return v;
    }

    private static async Task<Guid> LineAsync(TestHost h, Scope s, DateOnly date) => (await InvoiceItemAsync(h, s, date)).JournalLineId;

    /// <summary>Thu 5.000 USD trên khoản 251.800.000: còn 5.000 USD, 125.900.000. Mặc định trừ theo tỷ lệ (chị quyết 01/01/2027); kế toán đổi được sang cách khác cho từng khoản.</summary>
    [Theory]
    [InlineData(FxKeptAllocation.Proportional, 2_000, 50_000_000, 0)]                       // 50.000.000 + 3.000 × 25.300 = 125.900.000
    [InlineData(FxKeptAllocation.UnprovisionedFirst, 4_000, 100_000_000, -600_000)]         // 100.000.000 + 1.000 × 25.300 = 125.300.000
    [InlineData(FxKeptAllocation.ProvisionedFirst, 0, 0, 600_000)]                          // 5.000 × 25.300 = 126.500.000
    public async Task Kept_PartialReceipt_DefaultsToProportional_AndCanBeChanged(FxKeptAllocation how, decimal foreign, decimal book, decimal change)
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        await CollectAsync(h, s, new(2026, 4, 10), 5_000);
        var row = (await PlanOf(h, s, Apr30, 25_300)).Rows.Single(r => r.AccountCode == "AR");
        Assert.Equal((false, FxKeptIssue.None, 0m, 2_000m, 50_000_000m, Qd01), (row.Unresolved, row.KeptIssue, row.Adjustment, row.ExcludedForeign, row.KeptBook, row.KeptReason));
        Assert.Contains("mặc định trừ theo tỷ lệ", row.Note);
        Assert.Contains(new FxKeptOption(how, foreign, book), row.KeptOptions!);

        var line = await LineAsync(h, s, Apr30);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PlanOf(h, s, Apr30, 25_300, new FxExclusion(line, Qd01, 4_000))));   // số cũ 4.000 không còn đúng
        await RunFxAsync(h, s, Apr30, 25_300, new FxExclusion(line, "QĐ 05: cách trừ tiền thu", Allocation: how));
        Assert.Equal(125_900_000m + change, (await InvoiceItemAsync(h, s, Apr30)).Open);
        Assert.False((await s.Fx.StalenessAsync(h.Auditor, Apr30))!.Stale);
        var next = (await PlanOf(h, s, May31, 25_300)).Rows.Single(r => r.AccountCode == "AR");   // lựa chọn đã lưu, kỳ sau không hỏi lại
        Assert.Equal((0m, foreign, book), (next.Adjustment, next.ExcludedForeign, next.KeptBook));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task Kept_PartialReceiptWithoutAChoice_IsNotStale_AndRevaluesOnTheProportionalBasis()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        await CollectAsync(h, s, Mar31, 5_000);
        var stale = (await s.Fx.StalenessAsync(h.Auditor, Mar31))!;
        Assert.Equal((0m, null, false), (stale.Pending, stale.Problem, stale.Stale));      // đúng giá trị 125.900.000, không có gì phải ghi
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => RunFxAsync(h, s, Mar31, 25_300)));

        await RunFxAsync(h, s, Apr30, 25_500);                                             // 50.000.000 + 3.000 × 25.500
        Assert.Equal(126_500_000m, (await InvoiceItemAsync(h, s, Apr30)).Open);
        await CollectAsync(h, s, new(2026, 5, 10), 2_500);                                 // thu lần hai: còn giữ 1.000 USD = 25.000.000
        var row = (await PlanOf(h, s, May31, 25_500)).Rows.Single(r => r.AccountCode == "AR");
        Assert.Equal((0m, 1_000m, 25_000_000m), (row.Adjustment, row.ExcludedForeign, row.KeptBook));
    }

    [Fact]
    public async Task Kept_FullReceipt_LeavesNothingBehind()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        await CollectAsync(h, s, new(2026, 4, 10), 10_000);
        Assert.DoesNotContain((await PlanOf(h, s, Apr30, 25_300)).Rows, r => r.AccountCode == "AR");
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["AR"]));
        Assert.Equal(-1_200_000m, await BalanceAsync(s, h.Acc["FXGAIN"]));                 // 253.000.000 − 251.800.000
    }

    [Fact]
    public async Task Kept_ReversedReceipt_RestoresTheOriginalBasis()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        var v = await CollectAsync(h, s, new(2026, 4, 10), 5_000);
        await s.Engine.ReverseAsync(h.Approver, v.Id, new(2026, 4, 12), "Thu nhầm");
        var row = (await PlanOf(h, s, Apr30, 25_300)).Rows.Single(r => r.AccountCode == "AR");
        Assert.Equal((0m, 4_000m, 100_000_000m), (row.Adjustment, row.ExcludedForeign, row.KeptBook));
    }

    [Fact]
    public async Task Kept_ReceiptReversedAfterALaterRun_AsksToVerify()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        var v = await CollectAsync(h, s, new(2026, 4, 10), 5_000);
        await RunFxAsync(h, s, Apr30, 25_400, new FxExclusion(await LineAsync(h, s, Apr30), "QĐ 05", Allocation: FxKeptAllocation.UnprovisionedFirst));
        await s.Engine.ReverseAsync(h.Approver, v.Id, new(2026, 5, 5), "Thu nhầm");
        var rows = (await PlanOf(h, s, May31, 25_400)).Rows.Where(r => r.AccountCode == "AR").ToList();
        Assert.Equal(2, rows.Count);
        var reopened = Assert.Single(rows, r => r.KeptIssue == FxKeptIssue.Verify);        // phần mở lại do đảo; phần đã đánh giá vẫn giữ 4.000
        Assert.Equal(100_000_000m, rows.Single(r => r != reopened).KeptBook);
        await RunFxAsync(h, s, May31, 25_400, new FxExclusion(reopened.JournalLineId!.Value, "Phần này chưa dự phòng", 0, Change: true));
        Assert.Equal(100_000_000m + 6_000 * 25_400m, await BalanceAsync(s, h.Acc["AR"]));
    }

    [Fact]
    public async Task Kept_ChangingTheProvision_NeedsADecision_AndReversingTheRunRestoresThePreviousBasis()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        var line = await LineAsync(h, s, Apr30);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PlanOf(h, s, Apr30, 25_300, new FxExclusion(line, "QĐ 02", 1_000))));       // đổi số mà không nói là đổi
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PlanOf(h, s, Apr30, 25_300, new FxExclusion(line, "QĐ 02", 1_000, Change: true, KeptBook: 1))));
        // Hoàn nhập một nửa: còn giữ 2.000 USD = 50.000.000, 2.000 USD trở lại đánh giá theo 25.300. Bỏ hẳn: 10.000 × 25.300. Tăng lên 7.000: thêm 3.000 USD theo giá trị ghi sổ 25.300 đang mang.
        foreach (var (to, book, target) in new[] { (2_000m, 50_000_000m, 252_400_000m), (0m, 0m, 253_000_000m), (7_000m, 175_900_000m, 251_800_000m), (10_000m, 251_800_000m, 251_800_000m) })
        {
            var run = await RunFxAsync(h, s, Apr30, 25_300, new FxExclusion(line, "QĐ 02", to, Change: true));
            var row = (await PlanOf(h, s, Apr30, 25_300)).Rows.Single();
            Assert.Equal((target, to, book, 0m), (row.BookBalance, row.ExcludedForeign, row.KeptBook, row.Adjustment ?? 0));
            Assert.Equal((2, "QĐ 02"), (row.KeptRevision, row.KeptReason));
            await s.Fx.ReverseAsync(h.Approver, run.Id, "Nhập nhầm quyết định");
            var back = (await PlanOf(h, s, Apr30, 25_300)).Rows.Single();
            Assert.Equal((line, 4_000m, 100_000_000m, 0m, 1, Qd01), (back.JournalLineId!.Value, back.ExcludedForeign, back.KeptBook, back.Adjustment, back.KeptRevision, back.KeptReason));
        }
    }

    [Fact]
    public async Task Kept_WholeReceivable_StaysOutOfEveryRun()
    {
        var (h, s) = await KeptAsync(kept: 10_000); using var _ = h; using var __ = s;
        Assert.False((await s.Fx.StalenessAsync(h.Auditor, Mar31))!.Stale);
        var row = (await PlanOf(h, s, Apr30, 26_000)).Rows.Single();
        Assert.Equal((true, 250_000_000m), (row.Excluded, row.KeptBook));
    }

    [Fact]
    public async Task Kept_TwoInvoicesOfOneCustomer_AreTrackedSeparately()
    {
        var (h, s, line) = await ReceivableAsync(10_000, 25_000); using var _ = h; using var __ = s;
        await PostAsync(h, s, new(2026, 3, 2), "Bán USD 2", Usd(h.Acc["AR"], Side.Debit, 1_000, 24_000, h.Partner["KH01"]), new(h.Acc["REV"], Side.Credit, 24_000_000));
        var second = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], Mar31)).Single(i => i.JournalLineId != line).JournalLineId;
        await RunFxAsync(h, s, Mar31, 25_300, new FxExclusion(line, Qd01, 4_000), new FxExclusion(second, "QĐ 03", 500));
        var rows = (await PlanOf(h, s, Mar31, 25_300)).Rows;
        Assert.Equal([12_000_000m, 100_000_000m], rows.Select(r => r.KeptBook).Order());
        Assert.All(rows, r => Assert.Equal(0m, r.Adjustment));
        Assert.Equal(251_800_000m + 12_000_000m + 12_650_000m, await BalanceAsync(s, h.Acc["AR"]));
    }

    /// <summary>Đưa kết quả về dạng lưu trước đợt này: không có giá trị ghi sổ của phần giữ nguyên.</summary>
    private static async Task MakeLegacyAsync(Scope s, Guid runId)
    {
        var run = await s.Db.FxRevaluationRuns.SingleAsync(r => r.Id == runId);
        var rows = System.Text.Json.JsonSerializer.Deserialize<List<FxRunRow>>(run.ResultJson)!;
        run.ResultJson = System.Text.Json.JsonSerializer.Serialize(rows.Select(r => r with { KeptBook = null, KeptSince = null, KeptRevision = 0 }));
        await s.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Kept_OldFirstRun_IsReadCorrectly_ButAnOldRepeatedRunMustBeVerified()
    {
        var (h, s) = await KeptAsync(); using var _ = h; using var __ = s;
        await MakeLegacyAsync(s, (await s.Fx.RunsAsync(h.Auditor)).Single().Id);
        var row = (await PlanOf(h, s, Mar31, 25_300)).Rows.Single();                        // lần đầu còn đủ cơ sở
        Assert.Equal((0m, 100_000_000m, Qd01), (row.Adjustment, row.KeptBook, row.KeptReason));

        await MakeLegacyAsync(s, (await RunFxAsync(h, s, Apr30, 25_500)).Id);               // bản cũ tính lại 40% của giá trị đã đánh giá
        row = (await PlanOf(h, s, May31, 25_500)).Rows.Single();
        Assert.Equal((FxKeptIssue.Verify, true), (row.KeptIssue, row.Unresolved));
        Assert.Contains("100.000.000", row.Note); Assert.Contains("100.720.000", row.Note);
        Assert.Contains("xác minh", (await s.Fx.StalenessAsync(h.Auditor, Apr30))!.Problem);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => RunFxAsync(h, s, May31, 25_500)));
        var line = row.JournalLineId!.Value;
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => PlanOf(h, s, May31, 25_500, new FxExclusion(line, "Đối chiếu hồ sơ", 4_000, Change: true))));
        await RunFxAsync(h, s, May31, 25_500, new FxExclusion(line, "Đối chiếu hồ sơ", 4_000, Change: true, KeptBook: 100_000_000));
        Assert.Equal(253_000_000m, (await InvoiceItemAsync(h, s, May31)).Open);
        Assert.False((await s.Fx.StalenessAsync(h.Auditor, May31))!.Stale);
    }

    /// <summary>Khoản khách trả trước phải hoàn bằng tiền vẫn nhận ra được sau khi lần chạy đã mở dòng mới cho nó.</summary>
    [Fact]
    public async Task Staleness_RefundableAdvance_IsNotReportedAsLost()
    {
        using var h = await HostWithRealisedAsync(); using var s = h.NewScope();
        await PostAsync(h, s, new(2026, 3, 5), "Khách trả trước", Usd(h.Acc["BANKUSD"], Side.Debit, 100, 25_000), Usd(h.Acc["AR"], Side.Credit, 100, 25_000, h.Partner["KH01"]));
        var line = (await InvoiceItemAsync(h, s, Mar31)).JournalLineId;
        await s.Fx.RevalueAsync(h.Approver, Mar31, [UsdRate(25_300, 25_300)], "NH", refundable: [new(line, "Hủy đơn, phải hoàn")]);
        var stale = (await s.Fx.StalenessAsync(h.Auditor, Mar31))!;
        Assert.Equal((null, 0m, false), (stale.Problem, stale.Pending, stale.Stale));
    }
}
