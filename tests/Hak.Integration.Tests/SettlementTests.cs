using Hak.Application.Accounting;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;
using static Hak.Integration.Tests.Phase2Fixture;

namespace Hak.Integration.Tests;

public class SettlementTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static readonly DateOnly Mar10 = new(2026, 3, 10);
    private static readonly DateOnly Mar31 = new(2026, 3, 31);

    private static async Task<(TestHost, Scope)> SetupAsync()
    {
        var h = await TestHost.CreateAsync();
        var s = h.NewScope();
        await ConfigureAsync(h, s);
        return (h, s);
    }

    private static VoucherInput Invoice(TestHost h, decimal amount, DateOnly date, DateOnly? due = null, string partner = "KH01")
        => new(VoucherTypes.General, date, date, "Hóa đơn bán hàng",
        [
            new VoucherLineInput(h.Acc["AR"], Side.Debit, amount, h.Partner[partner], DueDate: due),
            new VoucherLineInput(h.Acc["REV"], Side.Credit, amount),
        ]);

    [Fact]
    public async Task TwoReceiptsForTheSameInvoice_PostedAtTheSameTime_NeverSettleMoreThanTheInvoice()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var inv = await h.PostedAsync(s, Invoice(h, 10_000_000, new(2026, 3, 1), due: new(2026, 3, 15)));
        var invLine = LineOf(s, inv.Id, h.Acc["AR"]);

        // Hai phiếu thu 6 triệu cho hóa đơn 10 triệu: mỗi phiếu riêng lẻ đều hợp lệ, cả hai thì vượt.
        var ids = new List<Guid>();
        for (var i = 0; i < 2; i++)
        {
            var v = await s.Documents.CreateAsync(h.Preparer, Receipt(h, 6_000_000, Mar10, invLine));
            await s.Engine.SubmitAsync(h.Preparer, v.Id);
            await s.Engine.ApproveAsync(h.Approver, v.Id);
            ids.Add(v.Id);
        }
        using var s1 = h.NewScope();
        using var s2 = h.NewScope();
        var (ok, failed) = await ConcurrencyTests.RaceAsync(() => s1.Engine.PostAsync(h.Approver, ids[0]), () => s2.Engine.PostAsync(h.Approver, ids[1]));

        Assert.Equal(1, ok);
        Assert.All(failed, f => Assert.IsType<DomainException>(f));
        using var check = h.NewScope();
        var open = await check.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], Mar31);
        Assert.Equal(4_000_000m, Assert.Single(open).Open);              // đúng một phiếu 6 triệu đã phân bổ
        Assert.True((await check.Settlement.ReconcileAsync(h.Auditor, Mar31)).IsReconciled);
    }

    [Fact]
    public async Task PartialPayment_ThenOverpaymentRefused_ThenRemainderPlusAdvance()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var inv = await h.PostedAsync(s, Invoice(h, 10_000_000, new(2026, 3, 1), due: new(2026, 3, 15)));
        var invLine = LineOf(s, inv.Id, h.Acc["AR"]);

        await PostDocAsync(h, s, Receipt(h, 6_000_000, Mar10, invLine));
        var open = await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], Mar31);
        Assert.Equal(4_000_000m, Assert.Single(open).Open);

        var over = await s.Documents.CreateAsync(h.Preparer, Receipt(h, 5_000_000, Mar10, invLine));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.Engine.SubmitAsync(h.Preparer, over.Id)));

        // Remainder settles the invoice; the extra 1,000,000 is a separate, unallocated advance line.
        var doc = Receipt(h, 4_000_000, new(2026, 3, 20), invLine) with
        {
            Lines = [new(4_000_000, SettleJournalLineId: invLine), new(1_000_000, Description: "Ứng trước")],
        };
        await PostDocAsync(h, s, doc);

        var items = await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], Mar31);
        var advance = Assert.Single(items);
        Assert.Equal((Side.Credit, 1_000_000m), (advance.Side, advance.Open));

        var aging = await s.Settlement.AgingAsync(h.Auditor, h.Acc["AR"], Mar31);
        var row = Assert.Single(aging.Rows);
        Assert.Equal((0m, 1_000_000m, -1_000_000m), (row.OpenObligations, row.UnappliedCredits, row.Net));
        Assert.Equal(-1_000_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["AR"], Mar31, h.Partner["KH01"]));
        Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, Mar31)).IsReconciled);
    }

    [Fact]
    public async Task OnePayment_SettlesSeveralInvoices()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var a = LineOf(s, (await h.PostedAsync(s, Invoice(h, 3_000_000, new(2026, 3, 1)))).Id, h.Acc["AR"]);
        var b = LineOf(s, (await h.PostedAsync(s, Invoice(h, 2_000_000, new(2026, 3, 2)))).Id, h.Acc["AR"]);
        await PostDocAsync(h, s, Receipt(h, 0, Mar10) with { Lines = [new(3_000_000, SettleJournalLineId: a), new(2_000_000, SettleJournalLineId: b)] });
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], null, Mar31));
        Assert.Equal(2, await s.Db.SettlementAllocations.CountAsync());
    }

    [Fact]
    public async Task ReversingPaymentInALaterPeriod_DoesNotChangeTheEarlierPeriodReports()
    {
        // ERP-P2.5: đảo chứng từ ở kỳ sau không được làm đổi báo cáo công nợ của kỳ trước (kể cả kỳ đã khóa): hủy phân bổ có hiệu lực từ ngày đảo.
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var invLine = LineOf(s, (await h.PostedAsync(s, Invoice(h, 5_000_000, new(2026, 3, 1)))).Id, h.Acc["AR"]);
        var pay = await PostDocAsync(h, s, Receipt(h, 5_000_000, Mar10, invLine));
        var march = await s.Db.AccountingPeriods.SingleAsync(p => p.PeriodNo == 3);
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], null, Mar31));
        await s.Setup.LockPeriodAsync(h.Approver, march.Id);

        await s.Engine.ReverseAsync(h.Approver, pay.Id, new(2026, 4, 5), "Séc bị trả lại sau khi khóa tháng 3");
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], null, Mar31));           // báo cáo tháng 3 giữ nguyên
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], null, new(2026, 4, 4)));   // trước ngày đảo vẫn đã thanh toán
        var open = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], null, new(2026, 4, 30)));
        Assert.Equal((invLine, 5_000_000m), (open.JournalLineId, open.Open));                             // từ ngày đảo: mở lại
        Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, Mar31)).IsReconciled);
        Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, new(2026, 4, 30))).IsReconciled);
    }

    [Fact]
    public async Task ReversingPayment_ReopensInvoice_AndKeepsSubledgerReconciled()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var invLine = LineOf(s, (await h.PostedAsync(s, Invoice(h, 5_000_000, new(2026, 3, 1)))).Id, h.Acc["AR"]);
        var pay = await PostDocAsync(h, s, Receipt(h, 5_000_000, Mar10, invLine));
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], null, Mar31));

        await s.Engine.ReverseAsync(h.Approver, pay.Id, new(2026, 3, 12), "Séc bị trả lại");
        var open = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], null, Mar31));
        Assert.Equal((invLine, 5_000_000m), (open.JournalLineId, open.Open));
        Assert.Equal(1, await s.Db.SettlementAllocations.CountAsync(x => x.VoidedAt != null));
        Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, Mar31)).IsReconciled);
    }

    [Fact]
    public async Task ReversingInvoice_LeavesPaymentAsAdvance()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var inv = await h.PostedAsync(s, Invoice(h, 5_000_000, new(2026, 3, 1)));
        await PostDocAsync(h, s, Receipt(h, 5_000_000, Mar10, LineOf(s, inv.Id, h.Acc["AR"])));
        await s.Engine.ReverseAsync(h.Approver, inv.Id, new(2026, 3, 15), "Hóa đơn lập sai");
        var open = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], null, Mar31));
        Assert.Equal((Side.Credit, 5_000_000m, VoucherTypes.CashReceipt), (open.Side, open.Open, open.VoucherType));
        Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, Mar31)).IsReconciled);
    }

    [Fact]
    public async Task AutoFifo_ManualVoid_AndGuards()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        await h.PostedAsync(s, Invoice(h, 1_000_000, new(2026, 2, 10)));
        await h.PostedAsync(s, Invoice(h, 2_000_000, new(2026, 3, 1)));
        await PostDocAsync(h, s, Receipt(h, 2_500_000, Mar10)); // unallocated receipt

        var created = await s.Settlement.AutoAllocateAsync(h.Approver, h.Acc["AR"], h.Partner["KH01"], Mar31);
        Assert.Equal([1_000_000m, 1_500_000m], created.Select(a => a.Amount).ToArray());
        var remaining = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], null, Mar31));
        Assert.Equal((new DateOnly(2026, 3, 1), 500_000m), (remaining.PostingDate, remaining.Open));

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Settlement.VoidAsync(h.Auditor, created[0].Id, "x")));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => s.Settlement.VoidAsync(h.Approver, created[0].Id, "")));
        await s.Settlement.VoidAsync(h.Approver, created[0].Id, "Ghép nhầm");
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Settlement.VoidAsync(h.Approver, created[0].Id, "lần 2")));
        Assert.Equal(2, (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], null, Mar31)).Count(i => i.Side == Side.Debit));

        var listed = await s.Settlement.AllocationsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"]);
        Assert.Equal(2, listed.Count);
        var voided = Assert.Single(listed, x => !x.IsActive);
        Assert.Equal((created[0].Id, 1_000_000m, "Ghép nhầm"), (voided.Id, voided.Amount, voided.VoidReason));
        Assert.All(listed, x => Assert.False(string.IsNullOrEmpty(x.DebitVoucherNumber) || string.IsNullOrEmpty(x.CreditVoucherNumber)));
        Assert.Empty(await s.Settlement.AllocationsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH02"]));

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("DELETE FROM settlement_allocations"));
        Assert.Contains("LEDGER_IMMUTABLE", ex.Message);
        var ex2 = await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("UPDATE settlement_allocations SET amount = 1"));
        Assert.Contains("LEDGER_IMMUTABLE", ex2.Message);
        Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, Mar31)).IsReconciled);
    }

    /// <summary>CN03: phân bổ cũ bị hủy do đảo ở tháng 4 vẫn còn hiệu lực trong tháng 3, nên không được phân bổ lùi ngày vào tháng 3 làm số mở âm.</summary>
    [Fact]
    public async Task BackDatedAllocation_NeverMakesAnEarlierDateNegative()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var inv = LineOf(s, (await h.PostedAsync(s, Invoice(h, 5_000_000, new(2026, 3, 1)))).Id, h.Acc["AR"]);
        var bounced = await PostDocAsync(h, s, Receipt(h, 5_000_000, Mar10, inv));
        var advance = LineOf(s, (await PostDocAsync(h, s, Receipt(h, 5_000_000, new(2026, 3, 12)))).Id, h.Acc["AR"]);
        await s.Engine.ReverseAsync(h.Approver, bounced.Id, new(2026, 4, 5), "Séc bị trả lại");

        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.Settlement.AllocateAsync(h.Approver, inv, advance, 5_000_000, Mar31)));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.Settlement.AllocateManyAsync(h.Approver, advance, [(inv, 5_000_000m)], Mar31)));
        await s.Settlement.AllocateAsync(h.Approver, inv, advance, 5_000_000, new(2026, 4, 5));
        for (var d = new DateOnly(2026, 3, 1); d <= new DateOnly(2026, 4, 30); d = d.AddDays(1))
            Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, d)).IsReconciled, d.ToString());
    }

    /// <summary>CN01, CN03: ghép tự động xem trước được, đúng thứ tự hạn nợ, dữ liệu đổi thì từ chối; phân bổ sau ngày xem không làm hỏng cả lượt.</summary>
    [Fact]
    public async Task AutoAllocation_PreviewMatchesPosting_AndRefusesStaleData()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var a = LineOf(s, (await h.PostedAsync(s, Invoice(h, 1_000_000, new(2026, 3, 1), new(2026, 5, 1)))).Id, h.Acc["AR"]);
        var b = LineOf(s, (await h.PostedAsync(s, Invoice(h, 1_000_000, new(2026, 3, 2), new(2026, 4, 1)))).Id, h.Acc["AR"]);
        var pay = LineOf(s, (await PostDocAsync(h, s, Receipt(h, 1_500_000, Mar10))).Id, h.Acc["AR"]);
        var plan = await s.Settlement.PreviewAutoAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], Mar31);
        Assert.Equal([(b, 1_000_000m), (a, 500_000m)], plan.Pairs.Select(p => (p.DebitLineId, p.Amount)));   // đến hạn trước dùng trước
        Assert.Equal((a, 500_000m), (Assert.Single(plan.Rest).JournalLineId, plan.Rest[0].After));
        var seen = plan.Pairs.Select(p => new Hak.Application.Settlement.AutoAllocationExpected(p.DebitLineId, p.CreditLineId, p.Amount)).ToList();

        // Máy khác phân bổ 300.000 vào tháng 4: danh sách đã xem không còn đúng.
        await s.Settlement.AllocateAsync(h.Approver, a, pay, 300_000, new(2026, 4, 2));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Settlement.AutoAllocateAsync(h.Approver, h.Acc["AR"], h.Partner["KH01"], Mar31, seen)));
        var made = await s.Settlement.AutoAllocateAsync(h.Approver, h.Acc["AR"], h.Partner["KH01"], Mar31);       // chỉ dùng phần còn được phép: 1.200.000
        Assert.Equal(1_200_000m, made.Sum(x => x.Amount));
        Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, Mar31)).IsReconciled);

        var page = await s.Settlement.AllocationPageAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], null, Mar31, 1, 1);
        Assert.Equal((2, 1), (page.Total, page.Rows.Count));
    }

    /// <summary>CN04: đối tác phải thu 120, phải trả 80, bù 70 → còn 50 và 10; tiền, doanh thu, chi phí không đổi; đảo thì trở lại 120 và 80.</summary>
    [Fact]
    public async Task OffsettingReceivableAgainstPayable_TouchesOnlyTheTwoDebts_AndReverses()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var kh = h.Partner["KH01"];
        var ar = LineOf(s, (await h.PostedAsync(s, Invoice(h, 120_000_000, new(2026, 3, 1)))).Id, h.Acc["AR"]);
        var ap = LineOf(s, (await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, new(2026, 3, 2), new(2026, 3, 2), "Mua hàng của KH01",
            [new(h.Acc["EXP"], Side.Debit, 80_000_000), new(h.Acc["AP"], Side.Credit, 80_000_000, kh)]))).Id, h.Acc["AP"]);
        async Task<(decimal Ar, decimal Ap)> OpenAsync() => (
            (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], kh, Mar31)).Sum(i => (int)i.Side * i.Open), -(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], kh, Mar31)).Sum(i => (int)i.Side * i.Open));
        async Task<decimal> OthersAsync() => (await s.Db.JournalLines.AsNoTracking().Where(l => l.AccountId != h.Acc["AR"] && l.AccountId != h.Acc["AP"]).Select(l => l.Amount).ToListAsync()).Sum();
        var others = await OthersAsync();
        Hak.Application.Settlement.DebtOffsetInput In(decimal a, decimal b, string evidence = "BB 01/2026") => new(Mar10, kh, [new(ar, a)], [new(ap, b)], evidence);

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.DebtOffset.CreateDraftAsync(h.Preparer, In(70_000_000, 60_000_000))));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.DebtOffset.CreateDraftAsync(h.Preparer, In(90_000_000, 90_000_000))));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => s.DebtOffset.CreateDraftAsync(h.Preparer, In(70_000_000, 70_000_000, " "))));
        var draft = await s.DebtOffset.CreateDraftAsync(h.Preparer, In(70_000_000, 70_000_000));
        Assert.Equal(draft.Id, (await Hak.Application.Accounting.VoucherSearch.MadeBy(s.Db, s.Db.Vouchers.AsNoTracking(), "offset").SingleAsync()).Id);
        Assert.Equal((120_000_000m, 80_000_000m), await OpenAsync());                        // chưa duyệt: vẫn trình bày riêng
        await s.Engine.SubmitAsync(h.Preparer, draft.Id); await s.Engine.ApproveAsync(h.Approver, draft.Id); await s.Engine.PostAsync(h.Approver, draft.Id);
        Assert.Equal((50_000_000m, 10_000_000m), await OpenAsync());
        Assert.Equal(others, await OthersAsync());
        var alloc = Assert.Single(await s.Settlement.AllocationsAsync(h.Auditor, h.Acc["AP"], kh));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Settlement.VoidAsync(h.Approver, alloc.Id, "hủy một vế")));

        await s.Engine.ReverseAsync(h.Approver, draft.Id, new(2026, 3, 20), "Đối tác không đồng ý");
        Assert.Equal((120_000_000m, 80_000_000m), await OpenAsync());
        Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, Mar31)).IsReconciled);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>CN02: phân bổ do chứng từ hệ thống sở hữu (đảo, đánh giá lại, chiết khấu…) phải hủy ở nghiệp vụ nguồn; phân bổ của phiếu thu thường vẫn hủy được.</summary>
    [Fact]
    public async Task VoidingASystemOwnedAllocation_IsRefused()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var inv = await h.PostedAsync(s, Invoice(h, 5_000_000, new(2026, 3, 1)));
        await s.Engine.ReverseAsync(h.Approver, inv.Id, new(2026, 3, 15), "Lập sai");
        var mirror = Assert.Single(await s.Settlement.AllocationsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"]));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Settlement.VoidAsync(h.Approver, mirror.Id, "thử")));

        var inv2 = LineOf(s, (await h.PostedAsync(s, Invoice(h, 1_000_000, new(2026, 3, 1)))).Id, h.Acc["AR"]);
        await PostDocAsync(h, s, Receipt(h, 1_000_000, Mar10, inv2));
        var paid = (await s.Settlement.AllocationsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"])).Single(a => a.Amount == 1_000_000m);
        await s.Settlement.VoidAsync(h.Approver, paid.Id, "Ghép nhầm hóa đơn");
        Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, Mar31)).IsReconciled);
    }

    [Fact]
    public async Task Allocation_MustMatchAccountPartnerAndSides_AndNotExceedOpen()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var kh1 = LineOf(s, (await h.PostedAsync(s, Invoice(h, 1_000, new(2026, 3, 1)))).Id, h.Acc["AR"]);
        var kh1b = LineOf(s, (await h.PostedAsync(s, Invoice(h, 1_000, new(2026, 3, 1)))).Id, h.Acc["AR"]);
        var kh2Pay = LineOf(s, (await PostDocAsync(h, s, Receipt(h, 1_000, Mar10, partner: "KH02"))).Id, h.Acc["AR"]);
        var kh1Pay = LineOf(s, (await PostDocAsync(h, s, Receipt(h, 500, Mar10))).Id, h.Acc["AR"]);

        Assert.Equal(ErrorCodes.SettlementMismatch, await CodeOf(() => s.Settlement.AllocateAsync(h.Approver, kh1, kh2Pay, 100)));
        Assert.Equal(ErrorCodes.SettlementMismatch, await CodeOf(() => s.Settlement.AllocateAsync(h.Approver, kh1, kh1b, 100)));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.Settlement.AllocateAsync(h.Approver, kh1, kh1Pay, 600)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Settlement.AllocateAsync(h.Auditor, kh1, kh1Pay, 100)));
        await s.Settlement.AllocateAsync(h.Approver, kh1Pay, kh1, 500); // argument order does not matter
        Assert.Equal(500m, (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], Mar31)).Single(i => i.JournalLineId == kh1).Open);
    }

    [Fact]
    public async Task Aging_BucketsByDaysPastDue()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        await h.PostedAsync(s, Invoice(h, 100, new(2026, 1, 5), due: new(2026, 1, 5)));   // 85 days overdue at 31/03
        await h.PostedAsync(s, Invoice(h, 200, new(2026, 3, 1), due: new(2026, 3, 16)));  // 15 days
        await h.PostedAsync(s, Invoice(h, 400, new(2026, 3, 20), due: new(2026, 4, 19))); // not due
        var r = Assert.Single((await s.Settlement.AgingAsync(h.Auditor, h.Acc["AR"], Mar31)).Rows);
        Assert.Equal(400m, r.NotDue);
        Assert.Equal([200m, 0m, 100m, 0m], r.Buckets.ToArray());
        Assert.Equal(700m, r.OpenObligations);
    }

    /// <summary>UX17: 0, 1, 30, 31, 60, 61, 90, 91 ngày và chưa có hạn, mỗi khoản đúng một nhóm, tổng khớp khoản mở.</summary>
    [Fact]
    public async Task Aging_BoundaryDays_AndMissingDueDate_EachFallInExactlyOneGroup()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        var amount = 1m;
        foreach (var days in new[] { -1, 0, 1, 30, 31, 60, 61, 90 })
        {
            await h.PostedAsync(s, Invoice(h, amount, new(2026, 1, 1), due: Mar31.AddDays(-days)));
            amount *= 2;
        }
        await h.PostedAsync(s, Invoice(h, 256, new(2026, 1, 2), due: Mar31.AddDays(-91)));
        await h.PostedAsync(s, Invoice(h, 512, new(2026, 1, 2)));
        var r = Assert.Single((await s.Settlement.AgingAsync(h.Auditor, h.Acc["AR"], Mar31)).Rows);
        Assert.Equal((1m, 2m, 512m), (r.NotDue, r.DueToday, r.NoDueDate));
        Assert.Equal([4m + 8, 16m + 32, 64m + 128, 256m], r.Buckets.ToArray());
        Assert.Equal(1023m, r.NotDue + r.DueToday + r.NoDueDate + r.Buckets.Sum());
        Assert.Equal(1023m, r.OpenObligations);
    }

    [Fact]
    public async Task AllocateMany_SplitsOneReceiptAcrossInvoices_Atomically_WithoutNewMoneyOrJournal()
    {
        var (h, s) = await SetupAsync();
        using var _h = h; using var _s = s;
        await h.PostedAsync(s, Invoice(h, 1_000_000, new(2026, 2, 10)));
        await h.PostedAsync(s, Invoice(h, 2_000_000, new(2026, 3, 1)));
        await h.PostedAsync(s, Invoice(h, 3_000_000, new(2026, 3, 5)));
        await PostDocAsync(h, s, Receipt(h, 4_500_000, Mar10));                    // one receipt, not tied to any invoice
        var open = await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], Mar31);
        var receipt = Assert.Single(open, o => o.Side == Side.Credit);
        var invoices = open.Where(o => o.Side == Side.Debit).OrderBy(o => o.PostingDate).ToList();
        var journals = await s.Db.JournalEntries.CountAsync();

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Settlement.AllocateManyAsync(h.Auditor, receipt.JournalLineId, [(invoices[0].JournalLineId, null)])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Settlement.AllocateManyAsync(h.Approver, receipt.JournalLineId, [])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Settlement.AllocateManyAsync(h.Approver, receipt.JournalLineId,
            [(invoices[0].JournalLineId, null), (invoices[0].JournalLineId, null)])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Settlement.AllocateManyAsync(h.Approver, invoices[0].JournalLineId, [(invoices[1].JournalLineId, null)])));   // same side
        // The second explicit amount exceeds what that invoice has open: nothing at all is allocated.
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.Settlement.AllocateManyAsync(h.Approver, receipt.JournalLineId,
            [(invoices[0].JournalLineId, 1_000_000m), (invoices[1].JournalLineId, 2_500_000m)])));
        Assert.Empty(await s.Settlement.AllocationsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"]));

        var created = await s.Settlement.AllocateManyAsync(h.Approver, receipt.JournalLineId, invoices.Select(i => (i.JournalLineId, (decimal?)null)).ToList());
        Assert.Equal([1_000_000m, 2_000_000m, 1_500_000m], created.Select(a => a.Amount).ToArray());   // oldest first until the receipt is used up
        var after = await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], Mar31);
        Assert.Equal((1_500_000m, 1), (Assert.Single(after).Open, after.Count));                         // only the last invoice remains open, 1.5m
        Assert.Equal(journals, await s.Db.JournalEntries.CountAsync());                                   // allocating books nothing
        Assert.Contains(s.Db.AuditLogs.AsNoTracking().Select(a => a.Action).ToList(), a => a == "settlement.allocate_many");
        Assert.True((await s.Settlement.ReconcileAsync(h.Auditor, Mar31)).IsReconciled);
    }
}
