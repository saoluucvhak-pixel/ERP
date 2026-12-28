using Hak.Application.Accounting;
using Hak.Application.Cycles;
using Hak.Application.Reports;
using Hak.Application.Rules;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Kết chuyển, bảng kiểm đóng kỳ, khóa sổ (prompt V13 mục 13, KC01–KC07) và số liệu báo cáo sau kết chuyển (BC02, BC03).</summary>
public class PeriodCloseTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static readonly DateOnly MarchEnd = new(2026, 3, 31);

    private static PeriodCloseChecklistService Check(Scope s, TestHost h) => new(s.Db, s.Stock, s.Settlement, s.Assets, s.Loans,
        new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock), s.Setup, new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock), s.Audit);

    private static Task<Guid> PeriodAsync(Scope s, int no) => s.Db.AccountingPeriods.Where(p => p.PeriodNo == no).Select(p => p.Id).SingleAsync();

    private static async Task RulesAsync(TestHost h, Scope s, string code = "KC", DateOnly? from = null, string prefix = "REV")
        => await s.Closing.ActivateRuleSetAsync(h.Admin, (await s.Closing.CreateRuleSetAsync(h.Admin, code, from ?? new(2026, 1, 1), null, [new ClosingStepInput("DT", prefix, "RESULT")])).Id);

    private static async Task PostAsync(TestHost h, Scope s, Guid id)
    {
        await s.Engine.SubmitAsync(h.Preparer, id);
        await s.Engine.ApproveAsync(h.Approver, id);
        await s.Engine.PostAsync(h.Approver, id);
    }

    /// <summary>KC06, KC07, BC03: doanh thu trên báo cáo không đổi trước/sau kết chuyển, sau khi đảo và kết chuyển lại; bút toán đảo doanh thu thật vẫn được tính.</summary>
    [Fact]
    public async Task IncomeReport_IsTheSame_BeforeAndAfterClosing_ReversalAndReclosing()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await RulesAsync(h, s);
        await h.PostedAsync(s, h.Sale(1_000));
        var def = await s.Reports.SaveDraftAsync(h.Preparer, new("KQ", "Kết quả (mẫu thử)", "Kiểm thử", null, [new("01", "Doanh thu", "NET_C(REV)"), new("02", "Giảm", "NET_D(REV)")], []));
        async Task<(decimal?, decimal?)> Net() { var r = await s.Reports.RunAsync(h.Auditor, def.Id, new(2026, 3, 1), MarchEnd); return (r.Lines[0].Value, r.Lines[1].Value); }
        var before = await Net();
        var march = await PeriodAsync(s, 3);
        var cls = await s.Closing.GenerateAsync(h.Preparer, march);
        await PostAsync(h, s, cls.Id);
        Assert.Equal(before, await Net());
        await s.Engine.ReverseAsync(h.Approver, cls.Id, MarchEnd, "Kết chuyển sớm");
        Assert.Equal(before, await Net());
        await PostAsync(h, s, (await s.Closing.GenerateAsync(h.Preparer, march)).Id);
        Assert.Equal(before, await Net());
        Assert.Equal(0m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["REV"], MarchEnd));
    }

    /// <summary>Phát sinh trong kỳ (PS_) và phát sinh theo loại chứng từ (VT_) không đếm phần đảo kết chuyển như phát sinh mới: thuyết minh giữ nguyên sau khi đảo và kết chuyển lại.</summary>
    [Fact]
    public async Task NotesMovements_AreTheSame_AfterReversingAndRepeatingTheClosing()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await RulesAsync(h, s);
        await h.PostedAsync(s, h.Sale(1_000));
        var def = await s.Reports.SaveDraftAsync(h.Preparer, new("TM", "Thuyết minh (mẫu thử)", "Kiểm thử", null, [new("01", "Tăng doanh thu", "PS_C(REV)"), new("02", "Giảm trừ", "PS_D(REV) - VT_D(REV ; CLS)"),
            new("03", "Đã kết chuyển", "VT_D(REV ; CLS)"), new("04", "Lãi tăng trong kỳ", "PS_C(RESULT)"), new("05", "Lãi giảm trong kỳ", "PS_D(RESULT)")], []));
        async Task<decimal[]> Notes() => [.. (await s.Reports.RunAsync(h.Auditor, def.Id, new(2026, 3, 1), MarchEnd)).Lines.Select(l => l.Value!.Value)];
        var march = await PeriodAsync(s, 3);
        var cls = await s.Closing.GenerateAsync(h.Preparer, march);
        await PostAsync(h, s, cls.Id);
        var closed = await Notes();
        Assert.Equal([closed[0], 0, closed[0], closed[0], 0], closed);
        await s.Engine.ReverseAsync(h.Approver, cls.Id, MarchEnd, "Kết chuyển sớm");
        Assert.Equal([closed[0], 0, 0, 0, 0], await Notes());
        await PostAsync(h, s, (await s.Closing.GenerateAsync(h.Preparer, march)).Id);
        Assert.Equal(closed, await Notes());
    }

    /// <summary>KC01, KC06: nháp không phải là đã kết chuyển; phát sinh sau khi kết chuyển làm bảng kiểm báo lại; kỳ không phát sinh báo rõ.</summary>
    [Fact]
    public async Task Checklist_DistinguishesDraft_Posted_Stale_AndNothingToClose()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var march = await PeriodAsync(s, 3);
        async Task<CloseCheckItem> Item(string code = "CLOSING_VOUCHER") => (await Check(s, h).ForPeriodAsync(h.Auditor, march)).Items.Single(i => i.Code == code);
        Assert.Equal("Confirm", (await Item()).Severity);                                   // chưa có bộ quy tắc: vẫn hiện, không biến mất
        await RulesAsync(h, s);
        Assert.Equal("Ok", (await Item()).Severity);
        Assert.Contains("không phát sinh", (await Item()).Detail);
        await h.PostedAsync(s, h.Sale(1_000));
        Assert.Contains("chưa có", (await Item()).Detail);
        var cls = await s.Closing.GenerateAsync(h.Preparer, march);
        var draft = await Item();
        Assert.Equal("Confirm", draft.Severity);
        Assert.Contains(cls.Number, draft.Detail);
        await PostAsync(h, s, cls.Id);
        Assert.Equal("Ok", (await Item()).Severity);
        await h.PostedAsync(s, h.Sale(250));
        var stale = await Item();
        Assert.Equal(("Confirm", 250m), (stale.Severity, stale.Amount!.Value));
    }

    /// <summary>13.2: mục "cần xác nhận" phải được xác nhận kèm lý do; danh sách đổi sau khi xem thì phải xem lại; ảnh chụp bảng kiểm nằm trong nhật ký.</summary>
    [Fact]
    public async Task Lock_NeedsAReasonForEveryOpenItem_AndTheListStillBeingTheSame()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await RulesAsync(h, s);
        await h.PostedAsync(s, h.Sale(1_000));
        var march = await PeriodAsync(s, 3);
        var check = Check(s, h);
        var list = await check.ForPeriodAsync(h.Approver, march);
        var open = list.Items.Where(i => i.Severity == "Confirm").ToList();
        Assert.NotEmpty(open);
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => check.LockCheckedAsync(h.Approver, march)));
        var confirm = open.Select(i => new CloseConfirmation(i.Code, "Kết chuyển theo năm")).ToList();
        await h.PostedAsync(s, h.Sale(5));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => check.LockCheckedAsync(h.Approver, march, confirm, list.Fingerprint)));
        list = await check.ForPeriodAsync(h.Approver, march);
        await check.LockCheckedAsync(h.Approver, march, confirm, list.Fingerprint);
        Assert.Equal(PeriodStatus.Locked, (await s.Db.AccountingPeriods.AsNoTracking().SingleAsync(p => p.Id == march)).Status);
        var log = await s.Db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "period.lock_checklist");
        Assert.Contains("Kết chuyển theo năm", System.Text.RegularExpressions.Regex.Unescape(log.DataJson!));
    }

    /// <summary>KC03: bản quy tắc năm sau không làm mất bản của năm trước; hai bước lấy trùng nguồn hoặc quay vòng bị từ chối.</summary>
    [Fact]
    public async Task RuleSet_NextYearVersion_KeepsThisYearReproducible_AndBadStepsAreRefused()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await RulesAsync(h, s);
        await RulesAsync(h, s, from: new(2027, 1, 1), prefix: "REV,EXP");
        await h.PostedAsync(s, h.Sale(1_000));
        var (set, lines) = await s.Closing.PreviewAsync(h.Auditor, await PeriodAsync(s, 3));
        Assert.Equal((1, 2), (set.Version, lines.Count));
        var info = await s.Closing.PreviewInfoAsync(h.Auditor, await PeriodAsync(s, 3));
        Assert.Equal((1_000m, 2, null), (info.Total, info.Lines.Count, info.VoucherNumber));
        Assert.EndsWith("v1", info.RuleSet);
        var draft = await s.Closing.GenerateAsync(h.Preparer, await PeriodAsync(s, 3));
        Assert.Equal((draft.Id, "Draft"), ((await s.Closing.PreviewInfoAsync(h.Auditor, await PeriodAsync(s, 3))) is var after ? (after.VoucherId!.Value, after.VoucherStatus) : default));
        var all = await s.Closing.ListRuleSetsAsync(h.Auditor);
        Assert.Equal([("Active", null), ("Active", new DateOnly(2026, 12, 31))], all.Select(x => (x.Status, x.EffectiveTo)));

        Task Create(params ClosingStepInput[] steps) => s.Closing.CreateRuleSetAsync(h.Admin, "SAI", new(2026, 1, 1), null, steps);
        Assert.Equal(ErrorCodes.RuleInvalid, await CodeOf(() => Create(new("a", "REV", "RESULT"), new("b", "REV", "RETAINED"))));       // lấy trùng nguồn
        Assert.Equal(ErrorCodes.RuleInvalid, await CodeOf(() => Create(new("a", "REV", "RESULT"), new("b", "RESULT", "REV"))));         // quay vòng
        Assert.Equal(ErrorCodes.RuleInvalid, await CodeOf(() => Create(new ClosingStepInput("a", "REV", "AR"))));                        // đích bắt buộc đối tượng
        await Create(new("a", "REV", "RESULT"), new("b", "EXP", "RESULT"), new("c", "RESULT", "RETAINED"));                              // chuỗi hợp lệ
    }

    /// <summary>13.2: khấu trừ GTGT theo quý chỉ nhắc ở tháng cuối quý; nháp chưa tính là đã khấu trừ.</summary>
    [Fact]
    public async Task VatOffsetItem_FollowsTheCompanyFrequency_AndTheVoucherState()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        foreach (var c in new[] { "VIN", "VOUT" }) h.Acc[c] = (await s.Setup.CreateAccountAsync(h.Admin, c, c)).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "VAT_INPUT", "VIN");
        await s.Rules.SetRoleMappingAsync(h.Admin, "VAT_OUTPUT", "VOUT");
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, new(2026, 2, 5), new(2026, 2, 5), "Thuế",
            [new(h.Acc["VIN"], Side.Debit, 100), new(h.Acc["CASH"], Side.Debit, 200), new(h.Acc["VOUT"], Side.Credit, 300)]));
        async Task<CloseCheckItem> Item(int no) => (await Check(s, h).ForPeriodAsync(h.Auditor, await PeriodAsync(s, no))).Items.Single(i => i.Code == "VAT_OFFSET");
        Assert.Equal("Confirm", (await Item(2)).Severity);
        await s.Setup.SetVatQuarterlyAsync(h.Admin, true);
        Assert.Equal("Ok", (await Item(2)).Severity);
        Assert.Contains("quý", (await Item(2)).Detail);
        Assert.Equal("Confirm", (await Item(3)).Severity);
        var v = await new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock).GenerateAsync(h.Preparer, await PeriodAsync(s, 3), quarterly: true);
        Assert.Equal("Confirm", (await Item(3)).Severity);
        await PostAsync(h, s, v.Id);
        Assert.Equal("Ok", (await Item(3)).Severity);
    }

    /// <summary>BC02: bản nháp mới của mẫu B02-DN không thay bản đã xác minh; chỉ tiêu lỗi hoặc thiếu không hiện thành 0.</summary>
    [Fact]
    public async Task Dashboard_PrefersTheVerifiedTemplate_AndReportsMissingLines()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, h.Sale(1_000));
        ReportDefinitionInput Input(string formula) => new("B02-DN", "Kết quả (mẫu thử)", "Kiểm thử", null, [new("10", "Doanh thu thuần", formula), new("11", "Giá vốn", "NET_D(EXP)")], []);
        var v1 = await s.Reports.SaveDraftAsync(h.Preparer, Input("NET_C(REV)"));
        await s.Reports.VerifyAsync(h.Approver, v1.Id, "Kiểm thử");
        await s.Reports.SaveDraftAsync(h.Preparer, Input("NET_C(EXP)"));
        var o = await new DashboardOverviewService(s.Db, s.Reports, s.Ledger, s.Stock, new SalesReportService(s.Db, s.Settlement)).OverviewAsync(h.Auditor, MarchEnd);
        Assert.True(o.IncomeTemplateVerified);
        Assert.Equal((1_000m, null), (o.Income[^1].NetSales, o.Income[^1].Revenue));   // tổng doanh thu cần mã 21, mẫu không có nên để trống
        Assert.Contains("21", o.IncomeMissingLines);
    }
}
