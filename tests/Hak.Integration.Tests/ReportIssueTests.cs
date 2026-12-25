using Hak.Application.Reports;
using Hak.Application.Setup;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Phát hành bộ báo cáo chính thức: tách khỏi bản chốt nội bộ, chỉ mở khi đủ điều kiện, bất biến, sửa bằng bản thay thế.</summary>
public class ReportIssueTests
{
    private static readonly DateOnly From = new(2026, 1, 1), To = new(2026, 12, 31);
    private static async Task<DomainException> Refused(Func<Task> act) => await Assert.ThrowsAsync<DomainException>(act);

    private static async Task<Guid> BareAsync(TestHost h, Scope s)
    {
        var tt99 = (await s.Setup.CreateRegimeVersionAsync(h.AdminId, "TT99", "Chế độ kế toán doanh nghiệp", "2025", From, null, [new LegalSourceInput("FINANCIAL_STATEMENTS", "99/2025/TT-BTC", null, null, null)])).Id;
        await h.UseBareCompanyAsync("LON", tt99, From);
        return tt99;
    }

    /// <summary>Bốn mẫu của bộ năm; B09 mang đủ mã các bảng đi kèm để không còn điểm giải trình về bảng.</summary>
    private static async Task<List<Guid>> FormsAsync(TestHost h, Scope s, bool verify = true, params string[] codes)
    {
        var ids = new List<Guid>();
        foreach (var c in codes.Length > 0 ? codes : ["B01-DN", "B02-DN", "B03-DN", "B09-DN"])
        {
            var id = (await s.Reports.SaveDraftAsync(h.Preparer, new ReportDefinitionInput(c, "Mẫu " + c, "Kiểm thử", null, [new("10", "Số", "BAL_D(1*)")], []))).Id;
            if (verify) await s.Reports.VerifyAsync(h.Approver, id, "Đã đối chiếu");
            ids.Add(id);
        }
        return ids;
    }

    private static async Task LockAsync(TestHost h, Scope s)
    {
        foreach (var p in await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId).OrderBy(p => p.StartDate).Select(p => p.Id).ToListAsync()) await s.Setup.LockPeriodAsync(h.Approver, p);
    }

    private static async Task<Guid> SnapshotAsync(TestHost h, Scope s, IEnumerable<Guid> ids, bool toTax = false)
    {
        var items = new List<PackageItem>();
        foreach (var id in ids) items.Add(new(id, ReportService.ResultHash(await s.Reports.RunAsync(h.Approver, id, From, To))));
        return (await s.Reports.SnapshotPackageAsync(h.Approver, items, From, To, null, null, "Bộ năm", new PackageOptions(ToTaxOffice: toTax)))[0].PackageId!.Value;
    }

    private static async Task ApproveNotesAsync(TestHost h, Scope s, string text = "Lời thuyết minh")
    {
        var notes = new ReportNarrativeService(s.Db, s.Audit, h.Clock);
        await notes.SaveAsync(h.Preparer, new NarrativeInput(From, To, "I", "Đặc điểm hoạt động", text), null);
        var row = (await notes.ListAsync(h.Preparer, From, To)).Single(n => n.Status == nameof(ReportNarrativeStatus.Draft));
        await notes.ApproveAsync(h.Approver, row.Id, row.RowVersion);
    }

    private static async Task SingleApproverAsync(TestHost h, Scope s) => await s.Db.Companies.Where(c => c.Id == h.CompanyId).ExecuteUpdateAsync(c => c.SetProperty(x => x.RequireDistinctApprover, false));

    [Fact]
    public async Task Issue_ListsEveryMissingCondition_AndRefuses()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await BareAsync(h, s);
        var pack = await SnapshotAsync(h, s, await FormsAsync(h, s, verify: false, "B01-DN", "B02-DN"));
        var review = await s.Reports.ReviewIssueAsync(h.Approver, pack);
        foreach (var part in new[] { "Thiếu mẫu B03-DN", "Thiếu mẫu B09-DN", "chưa xác minh", "chưa khóa", "phần lời", "người chốt" }) Assert.Contains(review.Blocking, b => b.Contains(part, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(ErrorCodes.ValidationFailed, (await Refused(() => s.Reports.IssuePackageAsync(h.Approver, pack, review.Fingerprint, null, "x"))).Code);
        Assert.Equal(ErrorCodes.Forbidden, (await Refused(() => s.Reports.IssuePackageAsync(h.Preparer, pack, review.Fingerprint, null, "x"))).Code);
        Assert.Empty(await s.Db.ReportIssues.ToListAsync());
    }

    [Fact]
    public async Task Issue_ThenReplace_KeepsTheOldIssue_AndRecordsWhy()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await BareAsync(h, s);
        var cash = (await s.Setup.CreateAccountAsync(h.Approver, "111", "Tiền mặt (thử)")).Id;
        var equity = (await s.Setup.CreateAccountAsync(h.Approver, "411", "Vốn (thử)")).Id;
        async Task Post(decimal amount)
        {
            var v = await s.Engine.CreateDraftAsync(h.Preparer, new Hak.Application.Accounting.VoucherInput(VoucherTypes.General, new(2026, 6, 1), new(2026, 6, 1), "Góp vốn",
                [new(cash, Side.Debit, amount, null), new(equity, Side.Credit, amount, null)]));
            v = await s.Engine.SubmitAsync(h.Preparer, v.Id, v.RowVersion); v = await s.Engine.ApproveAsync(h.Approver, v.Id, v.RowVersion);
            await s.Engine.PostAsync(h.Approver, v.Id, v.RowVersion);
        }
        await Post(100);
        await SingleApproverAsync(h, s);
        await ApproveNotesAsync(h, s);
        var forms = await FormsAsync(h, s);
        await LockAsync(h, s);
        var first = await SnapshotAsync(h, s, forms);
        var review = await s.Reports.ReviewIssueAsync(h.Approver, first);
        Assert.Empty(review.Blocking);
        Assert.Contains(review.Points, p => p.Contains("so sánh"));   // năm đầu dùng phần mềm: phải giải trình, không chặn
        Assert.Equal(ErrorCodes.ReasonRequired, (await Refused(() => s.Reports.IssuePackageAsync(h.Approver, first, review.Fingerprint, null, " "))).Code);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, (await Refused(() => s.Reports.IssuePackageAsync(h.Approver, first, "khác", null, "Năm đầu"))).Code);
        s.Db.ChangeTracker.Clear();
        var issue = await s.Reports.IssuePackageAsync(h.Approver, first, review.Fingerprint, null, "Năm đầu dùng phần mềm, số năm trước theo báo cáo giấy");
        Assert.Equal((1, null), (issue.IssueNo, issue.ReplacesIssueId));
        Assert.Contains((await s.Reports.ReviewIssueAsync(h.Approver, first)).Blocking, b => b.Contains("đã phát hành"));

        // Bất biến ở CSDL; đính chính ngầm bằng cách mở kỳ phải xác nhận.
        await Assert.ThrowsAnyAsync<Exception>(() => s.Db.ReportIssues.ExecuteUpdateAsync(p => p.SetProperty(x => x.Explanation, "sửa")));
        await Assert.ThrowsAnyAsync<Exception>(() => s.Db.ReportIssues.ExecuteDeleteAsync());
        var june = await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.PeriodNo == 6).Select(p => p.Id).SingleAsync();
        Assert.Equal(ErrorCodes.StatementsIssued, (await Refused(() => s.Setup.ReopenPeriodAsync(h.Approver, june, "Sót chứng từ"))).Code);
        s.Db.ChangeTracker.Clear();
        await s.Setup.ReopenPeriodAsync(h.Approver, june, "Sót chứng từ", acknowledgeIssued: true);
        Assert.True((await s.Reports.PackagesAsync(h.Auditor)).Single(p => p.Id == first).Issue!.BooksChanged);

        await Post(50);
        var stale = await SnapshotAsync(h, s, forms);
        Assert.Contains((await s.Reports.ReviewIssueAsync(h.Approver, stale)).Blocking, b => b.Contains("chưa khóa"));
        await s.Setup.LockPeriodAsync(h.Approver, june);
        var second = await SnapshotAsync(h, s, forms);
        var again = await s.Reports.ReviewIssueAsync(h.Approver, second);
        Assert.Empty(again.Blocking); Assert.Equal(1, again.Replaces!.IssueNo);
        Assert.Equal(ErrorCodes.ReasonRequired, (await Refused(() => s.Reports.IssuePackageAsync(h.Approver, second, again.Fingerprint, null, "Năm đầu"))).Code);
        s.Db.ChangeTracker.Clear();
        var replaced = await s.Reports.IssuePackageAsync(h.Approver, second, again.Fingerprint, "Bổ sung chứng từ góp vốn tháng 6", "Năm đầu");
        Assert.Equal((2, issue.Id), (replaced.IssueNo, replaced.ReplacesIssueId));
        var packs = await s.Reports.PackagesAsync(h.Auditor);
        Assert.False(packs.Single(p => p.Id == first).Issue!.InForce); Assert.True(packs.Single(p => p.Id == second).Issue!.InForce);
        Assert.Contains((await s.Reports.ReviewIssueAsync(h.Approver, stale)).Blocking, b => b.Contains("chưa khóa"));
        Assert.Equal(2, await s.Db.AuditLogs.CountAsync(a => a.CompanyId == h.CompanyId && a.Action == "report.issue"));
    }

    [Fact]
    public async Task Issue_IsRefused_WhenBooksOrNotesMovedAfterTheSnapshot_OrTheSamePersonFinalisedIt()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await BareAsync(h, s);
        await ApproveNotesAsync(h, s);
        var forms = await FormsAsync(h, s);
        await LockAsync(h, s);
        var pack = await SnapshotAsync(h, s, forms);
        Assert.Equal(ErrorCodes.SodViolation, (await Refused(async () => await s.Reports.IssuePackageAsync(h.Approver, pack, (await s.Reports.ReviewIssueAsync(h.Approver, pack)).Fingerprint, null, "Năm đầu"))).Code);
        s.Db.ChangeTracker.Clear();
        await SingleApproverAsync(h, s);
        Assert.Empty((await s.Reports.ReviewIssueAsync(h.Approver, pack)).Blocking);
        await ApproveNotesAsync(h, s, "Lời mới duyệt sau khi chốt");
        Assert.Contains((await s.Reports.ReviewIssueAsync(h.Approver, pack)).Blocking, b => b.Contains("Phần lời"));
        // Tên công ty in trên báo cáo đổi sau khi chốt: số tính lại không còn đúng mã của bản chốt.
        pack = await SnapshotAsync(h, s, forms);
        Assert.Empty((await s.Reports.ReviewIssueAsync(h.Approver, pack)).Blocking);
        await s.Db.Companies.Where(c => c.Id == h.CompanyId).ExecuteUpdateAsync(c => c.SetProperty(x => x.Name, "Tên mới"));
        Assert.Contains((await s.Reports.ReviewIssueAsync(h.Approver, pack)).Blocking, b => b.Contains("tính lại"));
    }

    /// <summary>Hai người cùng phát hành một bộ, rồi một người phát hành trong lúc người kia mở lại kỳ: luôn chỉ một thao tác thành công, không có báo cáo phát hành trên kỳ đang mở.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Issue_AgainstAnotherPerson_OnlyOneSucceeds(bool againstReopen)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await BareAsync(h, s);
        await SingleApproverAsync(h, s);
        await ApproveNotesAsync(h, s);
        var forms = await FormsAsync(h, s);
        await LockAsync(h, s);
        var pack = await SnapshotAsync(h, s, forms);
        var seen = (await s.Reports.ReviewIssueAsync(h.Approver, pack)).Fingerprint;
        var june = await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.PeriodNo == 6).Select(p => p.Id).SingleAsync();
        using var s1 = h.NewScope(); using var s2 = h.NewScope();
        Task Issue(Scope x) => x.Reports.IssuePackageAsync(h.Approver, pack, seen, null, "Năm đầu");
        var (ok, failed) = await ConcurrencyTests.RaceAsync(() => Issue(s1), () => againstReopen ? s2.Setup.ReopenPeriodAsync(h.Approver, june, "Sót chứng từ") : Issue(s2));
        Assert.Equal(1, ok); Assert.All(failed, f => Assert.IsType<DomainException>(f));
        using var check = h.NewScope();
        var (issues, open) = (await check.Db.ReportIssues.CountAsync(), await check.Db.AccountingPeriods.CountAsync(p => p.Id == june && p.Status == Hak.Domain.Organization.PeriodStatus.Open));
        Assert.Equal(1, issues + open);
        if (!againstReopen) Assert.Equal(1, issues);
        await LedgerInvariants.AssertAsync(check.Db);
    }

    /// <summary>Bộ giữa niên độ TT99, cả đầy đủ và tóm lược: nạp mẫu đi kèm là đủ thành phần, không còn báo thiếu mẫu.</summary>
    [Theory]
    [InlineData("A", StatementPackageType.InterimFull)]
    [InlineData("B", StatementPackageType.InterimCondensed)]
    public async Task InterimPackage_FromTheLibrary_IsComplete(string letter, StatementPackageType type)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await BareAsync(h, s);
        var library = new ReportLibraryService(s.Db, s.Reports);
        var codes = (await library.ListAsync(h.Auditor, new(2026, 6, 30))).Forms.Select(f => f.Code)
            .Where(c => c is not "B03A-DN-GT" && !c.Contains("GIAN") && (c.StartsWith($"B01{letter}-DN") || c.StartsWith($"B02{letter}-DN") || c == $"B03{letter}-DN" || c.StartsWith("B09A-DN"))).ToList();
        await library.LoadAsync(h.Admin, new(2026, 6, 30), codes);
        var ids = await s.Db.ReportDefinitions.Where(d => d.CompanyId == h.CompanyId).Select(d => d.Id).ToListAsync();
        var plan = await s.Reports.PlanPackageAsync(h.Auditor, ids, new(2026, 4, 1), new(2026, 6, 30), null, false);
        Assert.Equal(type, plan.Type); Assert.Empty(plan.Blocking);
        Assert.DoesNotContain(plan.Gaps, g => g.StartsWith("Thiếu mẫu") || g.StartsWith("Thuyết minh chưa chọn"));
    }
}
