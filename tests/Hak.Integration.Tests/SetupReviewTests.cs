using Hak.Application.Accounting;
using Hak.Application.Reports;
using Hak.Application.Rules;
using Hak.Application.Setup;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Rules;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Chạy thử mẫu báo cáo chưa lưu, sửa và xóa nháp bộ quy tắc kết chuyển, rà nhãn báo cáo, danh sách thiết lập ban đầu.</summary>
public class SetupReviewTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static readonly DateOnly Jan1 = new(2026, 1, 1), Dec31 = new(2026, 12, 31);

    private static ReportDefinitionInput Form(IReadOnlyList<ReportLineInput> lines, IReadOnlyList<ReportCheckInput>? checks = null, IReadOnlyList<string>? columns = null) =>
        new("THU", "Mẫu đang soạn", "Kiểm thử", null, lines, checks, columns);

    // ---------- Chạy thử mẫu chưa lưu ----------

    [Fact]
    public async Task Trial_PointsAtEveryBrokenLineAndRule_AndWritesNothing()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var logs = await s.Db.AuditLogs.CountAsync();
        var bad = Form(
            [new("10", "Tiền", "BAL_D(CASH)"), new("20", "Sai hàm", "BALD(CASH)"), new("30", "Sai tham chiếu", "LINE(99)"), new("30", "Trùng mã", "1"), new("", "Thiếu mã", "1")],
            [new("", "dòng trống"), new("LINE(10) = LINE(98)", "Sai"), new("LINE(10)", "Thiếu dấu bằng")]);
        // Dòng thiếu mã phải sửa trước rồi mới xét được công thức.
        var first = await s.Reports.TryAsync(h.Approver, bad, Jan1, Dec31);
        Assert.False(first.Valid);
        Assert.Equal(("Line", 4), (first.Problems.Single().Area, first.Problems.Single().Index!.Value));

        var r = await s.Reports.TryAsync(h.Approver, bad with { Lines = bad.Lines.Take(4).ToList() }, Jan1, Dec31);
        Assert.Null(r.Run);
        Assert.Equal([1, 2, 3], r.Problems.Where(p => p.Area == "Line").Select(p => p.Index!.Value).Order());
        Assert.Contains("BALD", r.Problems.Single(p => p.Index == 1 && p.Area == "Line").Message);
        Assert.Equal([1, 2], r.Problems.Where(p => p.Area == "Check").Select(p => p.Index!.Value));   // vị trí trong danh sách đã gửi, tính cả quy tắc để trống

        // Lưu nháp từ chối đúng những lỗi đó.
        var refused = await Assert.ThrowsAsync<DomainException>(() => s.Reports.SaveDraftAsync(h.Approver, bad with { Lines = bad.Lines.Take(4).ToList() }));
        Assert.Equal(string.Join(" | ", r.Problems.Select(p => p.Message)), refused.Message);
        Assert.Equal((0, logs), (await s.Db.ReportDefinitions.CountAsync(), await s.Db.AuditLogs.CountAsync()));
    }

    [Fact]
    public async Task Trial_ComputesTheSameFiguresAsTheSavedForm_IncludingYearToDateAndCounterErrors()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        VoucherInput V(int month, params VoucherLineInput[] lines) => new(VoucherTypes.General, new(2026, month, 5), new(2026, month, 5), "Thử", lines);
        await h.PostedAsync(s, V(1, new(h.Acc["CASH"], Side.Debit, 100), new(h.Acc["REV"], Side.Credit, 100)));
        await h.PostedAsync(s, V(2, new(h.Acc["CASH"], Side.Debit, 30), new(h.Acc["REV"], Side.Credit, 30)));
        await h.PostedAsync(s, V(2, new(h.Acc["CASH"], Side.Debit, 5), new(h.Acc["EXP"], Side.Debit, 7), new(h.Acc["REV"], Side.Credit, 8), new(h.Acc["EQUITY"], Side.Credit, 4)));
        var form = Form([new("10", "Trong kỳ", "PS_C(REV)"), new("20", "Lũy kế", "YTD(PS_C(REV))"), new("30", "Đối ứng", "MOV_C(REV ; CASH)"), new("40", "Tiêu đề")], [new("LINE(10) = LINE(20)", "Tháng bằng lũy kế")]);
        DateOnly from = new(2026, 2, 1), to = new(2026, 2, 28);

        var trial = await s.Reports.TryAsync(h.Approver, form, from, to);
        Assert.True(trial.Valid);
        Assert.Equal([38m, 138m], trial.Run!.Lines.Take(2).Select(l => l.Value!.Value));
        Assert.NotNull(trial.Run.Lines[2].Error);          // chứng từ nhiều Nợ, nhiều Có: báo ngay lúc soạn
        Assert.False(trial.Run.Checks.Single().Passed);
        Assert.False(trial.Run.Verified);
        Assert.Empty(await s.Db.ReportDefinitions.ToListAsync());

        var saved = await s.Reports.RunAsync(h.Approver, (await s.Reports.SaveDraftAsync(h.Approver, form)).Id, from, to);
        Assert.Equal(saved.Lines.Select(l => (l.Code, l.Value, l.Error)), trial.Run.Lines.Select(l => (l.Code, l.Value, l.Error)));

        var columns = await s.Reports.TryAsync(h.Approver, Form([new("10", "Hai cột", "OPEN_D(CASH) | BAL_D(CASH)"), new("20", "Thiếu phần", "1 | 2 | 3")], columns: ["Đầu kỳ", "Cuối kỳ"]), from, to);
        Assert.Equal(1, columns.Problems.Single().Index);
        columns = await s.Reports.TryAsync(h.Approver, Form([new("10", "Hai cột", "OPEN_D(CASH) | BAL_D(CASH)")], columns: ["Đầu kỳ", "Cuối kỳ"]), from, to);
        Assert.Equal([100m, 135m], columns.Run!.Lines.Single().Values!.Select(v => v!.Value));
    }

    [Fact]
    public async Task Trial_NeedsTheRightToEditForms_AndAWholePeriod()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var form = Form([new("10", "Một", "1")]);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Reports.TryAsync(h.Auditor, form)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Reports.TryAsync(h.Approver, form, Jan1)));
        // Quản trị sửa được mẫu nhưng không xem báo cáo: kiểm tra công thức được, chạy ra số liệu thì không.
        Assert.True((await s.Reports.TryAsync(h.Admin, form)).Valid);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Reports.TryAsync(h.Admin, form, Jan1, Dec31)));
        var unnamed = await s.Reports.TryAsync(h.Approver, form with { Code = "", Name = " " }, Jan1, Dec31);
        Assert.False(unnamed.Valid);
        Assert.All(unnamed.Problems, p => Assert.Equal("Header", p.Area));
        Assert.Equal(1m, unnamed.Run!.Lines.Single().Value);   // chưa đặt mã, tên vẫn xem thử được số
    }

    // ---------- Bộ quy tắc kết chuyển ----------

    private static async Task<ClosingRuleSetInfo> SetAsync(TestHost h, Scope s, Guid id) => (await s.Closing.ListRuleSetsAsync(h.Approver)).Single(x => x.Id == id);

    [Fact]
    public async Task ClosingDraft_CanBeEditedAndDiscarded_ButAnActiveSetCannot()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var id = (await s.Closing.CreateRuleSetAsync(h.Admin, "KC", Jan1, null, [new("Doanh thu", "REV", "RESULT")])).Id;
        var seen = await SetAsync(h, s, id);

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Closing.UpdateDraftAsync(h.Preparer, id, seen.Fingerprint, Jan1, null, [new("Chi phí", "EXP", "RESULT")])));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Closing.DiscardDraftAsync(h.Preparer, id, seen.Fingerprint)));
        // Kiểm tra các bước như lúc lập mới; hỏng một bước thì bản nháp giữ nguyên.
        Assert.Equal(ErrorCodes.RuleInvalid, await CodeOf(() => s.Closing.UpdateDraftAsync(h.Admin, id, seen.Fingerprint, Jan1, null, [new("Trùng", "REV", "RESULT"), new("Trùng nữa", "REV", "RESULT")])));
        Assert.Equal(ErrorCodes.RuleInvalid, await CodeOf(() => s.Closing.UpdateDraftAsync(h.Admin, id, seen.Fingerprint, Jan1, null, [])));
        s.Db.ChangeTracker.Clear();
        Assert.Equal(seen.Fingerprint, (await SetAsync(h, s, id)).Fingerprint);

        await s.Closing.UpdateDraftAsync(h.Admin, id, seen.Fingerprint, new(2026, 2, 1), null, [new("Doanh thu", "REV", "RESULT"), new("Chi phí", "EXP", "RESULT")], "Thêm chi phí");
        var edited = await SetAsync(h, s, id);
        Assert.Equal(("KC", 1, "Draft", new DateOnly(2026, 2, 1), "Thêm chi phí"), (edited.Code, edited.Version, edited.Status, edited.EffectiveFrom, edited.Description));
        Assert.Equal(["REV", "EXP"], edited.Steps.Select(x => x.SourcePrefixes));
        Assert.Equal(2, await s.Db.ClosingSteps.CountAsync());
        // Người đang xem bản cũ không sửa, xóa hay kích hoạt đè lên nội dung mới.
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Closing.UpdateDraftAsync(h.Admin, id, seen.Fingerprint, Jan1, null, [new("Doanh thu", "REV", "RESULT")])));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Closing.DiscardDraftAsync(h.Admin, id, seen.Fingerprint)));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Closing.ActivateRuleSetAsync(h.Admin, id, seen.Fingerprint)));

        await s.Closing.ActivateRuleSetAsync(h.Admin, id, edited.Fingerprint);
        var active = await SetAsync(h, s, id);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Closing.UpdateDraftAsync(h.Admin, id, active.Fingerprint, Jan1, null, [new("Doanh thu", "REV", "RESULT")])));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Closing.DiscardDraftAsync(h.Admin, id, active.Fingerprint)));

        // Nhân bản: lập phiên bản tiếp theo từ các bước của bộ đang hiệu lực, rồi bỏ đi được khi chưa kích hoạt.
        var copy = await s.Closing.CreateRuleSetAsync(h.Admin, active.Code, active.EffectiveFrom, null, active.Steps.Select(x => new ClosingStepInput(x.Description, x.SourcePrefixes, x.TargetAccountCode, x.DebitTargetAccountCode)).ToList());
        Assert.Equal(2, copy.Version);
        await s.Closing.DiscardDraftAsync(h.Admin, copy.Id, (await SetAsync(h, s, copy.Id)).Fingerprint);
        Assert.Equal(id, (await s.Closing.ListRuleSetsAsync(h.Approver)).Single().Id);
        Assert.Equal(2, await s.Db.ClosingSteps.CountAsync());
        Assert.Equal(["closing.ruleset.update", "closing.ruleset.discard"], await s.Db.AuditLogs.Where(a => a.Action == "closing.ruleset.update" || a.Action == "closing.ruleset.discard").OrderBy(a => a.Seq).Select(a => a.Action).ToListAsync());
    }

    [Fact]
    public async Task ActiveClosingSet_IsProtectedBelowTheService()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var id = (await s.Closing.CreateRuleSetAsync(h.Admin, "KC", Jan1, null, [new("Doanh thu", "REV", "RESULT")])).Id;
        await s.Closing.ActivateRuleSetAsync(h.Admin, id);
        async Task Refused(Action<ClosingRuleSet> change)
        {
            s.Db.ChangeTracker.Clear();
            change(await s.Db.ClosingRuleSets.Include(x => x.Steps).SingleAsync(x => x.Id == id));
            Assert.Equal(ErrorCodes.LedgerImmutable, await CodeOf(() => s.Db.SaveChangesAsync()));
        }
        await Refused(x => x.EffectiveFrom = new(2025, 1, 1));
        await Refused(x => x.Steps[0].SourcePrefixes = "EXP");
        await Refused(x => s.Db.Remove(x.Steps[0]));
        await Refused(x => { s.Db.RemoveRange(x.Steps); s.Db.Remove(x); });
        await Refused(x => s.Db.Add(new ClosingStep { Id = Ids.New(), RuleSetId = x.Id, Sequence = 2, Description = "Thêm", SourcePrefixes = "EXP", TargetAccountId = h.Acc["RESULT"] }));
        s.Db.ChangeTracker.Clear();
        Assert.Equal("REV", (await SetAsync(h, s, id)).Steps.Single().SourcePrefixes);
    }

    // ---------- Rà nhãn báo cáo ----------

    [Theory]
    [InlineData("TT99-2025", "TT99")]
    [InlineData("TT133-2016", "TT133")]
    public async Task TagReview_ReadsTheTagsFromTheFormsOfTheRegime(string directory, string regime)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var version = await s.Setup.CreateRegimeVersionAsync(h.AdminId, regime, $"Chế độ {regime}", "THU", new(2020, 1, 1), null, [new LegalSourceInput("TEST", "TEST", null, null, null)]);
        await h.UseBareCompanyAsync("C" + regime, version.Id, Jan1);
        await new RegimeSample(h, s, RegimeSample.LegalDir(directory), RegimeSample.Tt99).ImportChartAsync();
        var review = await new ReportTagReviewService(s.Db, h.Clock).ReviewAsync(h.Approver);
        Assert.Equal(regime, review.Regime);
        Assert.NotEmpty(review.Forms);
        AccountTagReview? Of(string prefix) => review.Accounts.FirstOrDefault(a => a.Code.StartsWith(prefix, StringComparison.Ordinal));
        string[] heads = regime == "TT99" ? ["128", "131", "136", "138", "242", "244", "331", "335", "336", "338", "341", "344", "511", "515", "632", "635", "711", "811"]
            : ["128", "131", "136", "138", "242", "331", "335", "336", "338", "341", "515", "635", "711", "811"];
        Assert.All(heads, p => Assert.True(Of(p) is { Options.Count: > 0 }, $"{p} không thấy nhãn nào"));
        Assert.Contains("DH", Of("131")!.Options);
        Assert.Contains("TLTS", Of("711")!.Options);
        Assert.All(review.Accounts.Where(a => a.Code.StartsWith("111", StringComparison.Ordinal)), a => Assert.False(a.Untagged));   // tài khoản tiền chỉ gắn khi bị hạn chế

        var plain = review.Accounts.First(a => a.Untagged && a.Options.Contains("DH"));
        await s.Setup.SetAccountTagsAsync(h.Admin, plain.AccountId, "DH");
        Assert.False((await new ReportTagReviewService(s.Db, h.Clock).ReviewAsync(h.Approver)).Accounts.Single(a => a.AccountId == plain.AccountId).Untagged);
        // Nhãn không liên quan thì vẫn coi là chưa gắn.
        await s.Setup.SetAccountTagsAsync(h.Admin, plain.AccountId, "CF05");
        Assert.True((await new ReportTagReviewService(s.Db, h.Clock).ReviewAsync(h.Approver)).Accounts.Single(a => a.AccountId == plain.AccountId).Untagged);
    }

    [Fact]
    public async Task TagReview_AlsoReadsTheCompanysOwnForms()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var service = new ReportTagReviewService(s.Db, h.Clock);
        await s.Reports.SaveDraftAsync(h.Admin, Form([new("10", "Cũ", "BAL_D(EXP[CU])")]));
        Assert.Equal(["CU"], (await service.ReviewAsync(h.Approver)).Accounts.Single(a => a.Code == "EXP").Options);
        await s.Reports.SaveDraftAsync(h.Admin, Form([new("10", "Hai cột", "BAL_D(REV[!NB]) | YTD(MAX0(BAL_C(REV[BB])))")], columns: ["A", "B"]));
        var rows = (await service.ReviewAsync(h.Approver)).Accounts;
        Assert.Equal(("REV", "BB,NB", true), (rows.Single().Code, string.Join(",", rows.Single().Options), rows.Single().Untagged));
    }

    // ---------- Danh sách thiết lập ban đầu ----------

    [Fact]
    public async Task Checklist_FollowsTheBusinessOrder_AndTurnsDoneAsEachPartIsSetUp()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var service = new SetupChecklistService(s.Db, h.Clock);
        async Task<SetupStep> Step(string key) => (await service.GetAsync(h.Approver)).Steps.Single(x => x.Key == key);
        Assert.Equal(["regime", "accounts", "roles", "stock", "vat", "closing", "approval", "operation", "opening"], (await service.GetAsync(h.Approver)).Steps.Select(x => x.Key));
        Assert.True((await Step("accounts")).Done);

        Assert.False((await Step("roles")).Done);
        foreach (var r in AccountRoles.Known.Where(r => !r.Optional)) await s.Rules.SetRoleMappingAsync(h.Admin, r.Code, "CASH");
        Assert.True((await Step("roles")).Done);

        Assert.False((await Step("stock")).Done);
        var warehouse = await s.Stock.CreateWarehouseAsync(h.Admin, "KHO9", "Kho thử");
        Assert.Contains("KHO9", (await Step("stock")).Detail);
        await s.Stock.SetCostingPolicyAsync(h.Admin, warehouse.Id, CostingMethod.Fifo, Jan1, "Chọn lần đầu");
        Assert.True((await Step("stock")).Done);

        Assert.False((await Step("vat")).Done);
        await s.Setup.SetVatQuarterlyAsync(h.Admin, true);
        Assert.Equal((true, "Theo quý."), ((await Step("vat")).Done, (await Step("vat")).Detail));
        Assert.True((await service.GetAsync(h.Approver)).VatQuarterly);

        Assert.False((await Step("closing")).Done);
        var set = await s.Closing.CreateRuleSetAsync(h.Admin, "KC", Jan1, null, [new("Doanh thu", "REV", "RESULT")]);
        Assert.Contains("bản nháp", (await Step("closing")).Detail);
        await s.Closing.ActivateRuleSetAsync(h.Admin, set.Id);
        Assert.True((await Step("closing")).Done);

        Assert.True((await Step("approval")).Done);
        Assert.False((await Step("opening")).Done);
        var opening = await s.Engine.CreateDraftAsync(h.Preparer, new(VoucherTypes.OpeningBalance, Jan1, Jan1, "Số dư đầu kỳ", [new(h.Acc["CASH"], Side.Debit, 10), new(h.Acc["EQUITY"], Side.Credit, 10)]));
        Assert.Contains(opening.Number, (await Step("opening")).Detail);
        Assert.False((await Step("opening")).Done);
    }

    [Fact]
    public async Task Checklist_ApprovalNeedsTwoPeople_WhenTheCompanyRequiresIt()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var service = new SetupChecklistService(s.Db, h.Clock);
        async Task<bool> Done() => (await service.GetAsync(h.Approver)).Steps.Single(x => x.Key == "approval").Done;
        var approve = Domain.Security.Permissions.VoucherApprove;
        var create = Domain.Security.Permissions.VoucherCreate;
        var role = new Domain.Security.Role { Id = Ids.New(), Code = "MOT", Name = "Một người", Permissions = [new() { Permission = approve }, new() { Permission = create }] };
        role.Permissions.ForEach(p => p.RoleId = role.Id);
        s.Db.Add(role);
        await s.Db.UserCompanyRoles.Where(g => g.CompanyId == h.CompanyId).ExecuteDeleteAsync();
        s.Db.Add(new Domain.Security.UserCompanyRole { UserId = h.PreparerId, CompanyId = h.CompanyId, RoleId = role.Id });
        await s.Db.SaveChangesAsync();
        Assert.False(await Done());
        await s.Setup.SetRequireDistinctApproverAsync(h.Admin, false);
        Assert.True(await Done());
        await s.Setup.SetRequireDistinctApproverAsync(h.Admin, true);
        s.Db.Add(new Domain.Security.UserCompanyRole { UserId = h.ApproverId, CompanyId = h.CompanyId, RoleId = role.Id });
        await s.Db.SaveChangesAsync();
        Assert.True(await Done());
    }
}
