using Hak.Application.Reports;
using Hak.Application.Setup;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Bộ báo cáo theo V13.3 mục 15.1, 15.4 và ca CK22, CK23.</summary>
public class ReportPackageTests
{
    private static readonly DateOnly From = new(2026, 1, 1), To = new(2026, 12, 31);
    private static async Task<DomainException> Refused(Func<Task> act) => await Assert.ThrowsAsync<DomainException>(act);

    private static async Task<Dictionary<string, Guid>> CompanyAsync(TestHost h, Scope s, params string[] codes)
    {
        var tt99 = (await s.Setup.CreateRegimeVersionAsync(h.AdminId, "TT99", "Chế độ kế toán doanh nghiệp", "2025", From, null, [new LegalSourceInput("FINANCIAL_STATEMENTS", "99/2025/TT-BTC", null, null, null)])).Id;
        await h.UseBareCompanyAsync("LON", tt99, From);
        var ids = new Dictionary<string, Guid>();
        foreach (var c in codes) ids[c] = (await s.Reports.SaveDraftAsync(h.Preparer, new ReportDefinitionInput(c, "Mẫu " + c, "Kiểm thử", null, [new("10", "Số", "0")], []))).Id;
        return ids;
    }

    private static async Task<PackageItem> Seen(TestHost h, Scope s, Guid id) => new(id, ReportService.ResultHash(await s.Reports.RunAsync(h.Approver, id, From, To)));

    [Theory]
    [InlineData("B01-DN,B02-DN,B03-DN,B09-DN", StatementPackageType.Annual)]
    [InlineData("B01A-DN,B02A-DN,B03A-DN,B09A-DN", StatementPackageType.InterimFull)]
    [InlineData("B01B-DN,B02B-DN,B03B-DN,B09A-DN", StatementPackageType.InterimCondensed)]
    [InlineData("B01-DNKLT,B02-DNKLT,B03-DNKLT,B09-DNKLT", StatementPackageType.NotGoingConcern)]
    public void Tt99_EachPackageType_HasItsOwnFourForms(string list, StatementPackageType type)
    {
        var codes = list.Split(',');
        Assert.Equal(type, StatementSet.Dn.Detect(codes));
        var (blocking, missing, _) = StatementSet.Dn.CheckPackage(codes, type);
        Assert.Empty(blocking); Assert.Empty(missing);
        foreach (var other in Enum.GetValues<StatementPackageType>().Where(t => t != type)) Assert.NotEmpty(StatementSet.Dn.CheckPackage(codes, other).Blocking);
    }

    [Fact]
    public void Package_RefusesTwoCashFlowMethods_AndForeignForms_AndAsksForTheTrialBalanceOnlyWhenFilingTax()
    {
        Assert.Contains(StatementSet.Dn.CheckPackage(["B01-DN", "B02-DN", "B03-DN", "B03-DN-GT", "B09-DN"]).Blocking, x => x.Contains("một phương pháp"));
        Assert.Contains(StatementSet.Dnn.CheckPackage(["B01A-DNN", "B02-DNN", "B09-DNN"], StatementPackageType.InterimFull).Blocking, x => x.Contains("không có"));
        string[] small = ["B01A-DNN", "B02-DNN", "B09-DNN"];
        Assert.Empty(StatementSet.Dnn.CheckPackage(small).Missing);
        Assert.Contains(StatementSet.Dnn.CheckPackage(small, toTaxOffice: true).Missing, x => x.Contains("F01-DNN"));
    }

    /// <summary>CK22, CK23: bộ mang theo đúng phần lời đang xem; sửa phần lời giữa lúc xem và chốt thì từ chối; bản đã chốt không đổi theo.</summary>
    [Fact]
    public async Task Package_CarriesTheNarratives_AndIsRefusedWhenTheyChangeAfterViewing()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var ids = await CompanyAsync(h, s, "B01-DN", "B02-DN", "B03-DN", "B03-DN-GT", "B02A-DN");
        var notes = new ReportNarrativeService(s.Db, s.Audit, h.Clock);
        var draft = await notes.SaveAsync(h.Preparer, new NarrativeInput(From, To, "I", "Đặc điểm hoạt động", "Bản thứ nhất"), null);
        Guid[] pick = [ids["B01-DN"], ids["B02-DN"], ids["B03-DN"]];
        var plan = await s.Reports.PlanPackageAsync(h.Auditor, pick, From, To, null, false);
        Assert.Equal(("TT99", StatementPackageType.Annual, true), (plan.Regime, plan.Type, plan.Official));
        Assert.Empty(plan.Blocking);
        Assert.Contains(plan.Gaps, g => g.Contains("B09-DN"));
        Assert.Contains(plan.Gaps, g => g.StartsWith("Phần lời chưa duyệt"));
        Assert.Contains(plan.Gaps, g => g.StartsWith("Chưa có số so sánh"));
        Assert.All(plan.Items, i => Assert.Null(i.CompareTo));   // chưa có năm 2025: để trống, không coi là 0
        Assert.NotEmpty((await s.Reports.PlanPackageAsync(h.Auditor, [.. pick, ids["B03-DN-GT"]], From, To, null, false)).Blocking);
        Assert.NotEmpty((await s.Reports.PlanPackageAsync(h.Auditor, [.. pick, ids["B02A-DN"]], From, To, StatementPackageType.Annual, false)).Blocking);

        var seen = new List<PackageItem>();
        foreach (var id in pick) seen.Add(await Seen(h, s, id));
        var both = await Refused(async () => await s.Reports.SnapshotPackageAsync(h.Approver, [.. seen, await Seen(h, s, ids["B03-DN-GT"])], From, To, null, null, "x"));
        Assert.Contains("một phương pháp", both.Message);
        s.Db.ChangeTracker.Clear();

        await notes.SaveAsync(h.Preparer, new NarrativeInput(From, To, "I", "Đặc điểm hoạt động", "Bản thứ hai"), draft.RowVersion);
        var changed = await Refused(() => s.Reports.SnapshotPackageAsync(h.Approver, seen, From, To, null, null, "x", new PackageOptions(ExpectedNarrativesHash: plan.NarrativesHash)));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, changed.Code);
        s.Db.ChangeTracker.Clear();
        Assert.Empty(await s.Reports.SnapshotsAsync(h.Auditor)); Assert.Empty(await s.Reports.PackagesAsync(h.Auditor));

        var fresh = await s.Reports.PlanPackageAsync(h.Auditor, pick, From, To, null, false);
        var saved = await s.Reports.SnapshotPackageAsync(h.Approver, seen, From, To, null, null, "Bản nội bộ", new PackageOptions(ExpectedNarrativesHash: fresh.NarrativesHash));
        var pack = Assert.Single(await s.Reports.PackagesAsync(h.Auditor));
        Assert.Equal((saved[0].PackageId, "Annual", true, false), (pack.Id, pack.PackageType, pack.NarrativesIntact, pack.NarrativesChanged));
        Assert.Equal("Bản thứ hai", Assert.Single(pack.Narratives).Content);
        Assert.Contains(pack.Gaps, g => g.Contains("B09-DN"));

        var row = (await notes.ListAsync(h.Preparer, From, To)).Single();
        await notes.SaveAsync(h.Preparer, new NarrativeInput(From, To, "I", "Đặc điểm hoạt động", "Bản thứ ba"), row.RowVersion);
        pack = Assert.Single(await s.Reports.PackagesAsync(h.Auditor));
        Assert.True(pack.NarrativesChanged); Assert.Equal("Bản thứ hai", pack.Narratives[0].Content);

        await Assert.ThrowsAnyAsync<Exception>(() => s.Db.ReportPackages.ExecuteUpdateAsync(p => p.SetProperty(x => x.NarrativesJson, "[]")));
        await Assert.ThrowsAnyAsync<Exception>(() => s.Db.ReportPackages.ExecuteDeleteAsync());
    }

    /// <summary>Mỗi mẫu một kỳ so sánh: giữa niên độ, B01 so cuối năm trước còn B02 so cùng kỳ năm trước. Bộ không hoạt động liên tục phải ghi cơ sở.</summary>
    [Fact]
    public async Task Package_ComparesEachFormWithItsOwnPeriod()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var ids = await CompanyAsync(h, s, "B01A-DN", "B02A-DN", "B01-DNKLT", "B02-DNKLT");
        await s.Setup.CreateFiscalYearAsync(h.Admin, "2027", new(2027, 1, 1), new(2027, 12, 31));
        DateOnly from = new(2027, 1, 1), to = new(2027, 6, 30);
        var plan = await s.Reports.PlanPackageAsync(h.Auditor, [ids["B01A-DN"], ids["B02A-DN"]], from, to, null, false);
        Assert.Equal(StatementPackageType.InterimFull, plan.Type);
        Assert.Equal([(From, To), (From, new DateOnly(2026, 6, 30))], plan.Items.Select(i => (i.CompareFrom!.Value, i.CompareTo!.Value)));
        var items = new List<PackageItem>();
        foreach (var i in plan.Items) items.Add(new(i.DefinitionId, ReportService.ResultHash(await s.Reports.RunAsync(h.Approver, i.DefinitionId, from, to, i.CompareFrom, i.CompareTo)), i.CompareFrom, i.CompareTo, true));
        await s.Reports.SnapshotPackageAsync(h.Approver, items, from, to, null, null, "6 tháng", new PackageOptions(plan.Type, ExpectedNarrativesHash: plan.NarrativesHash));
        Assert.Equal(2, (await s.Reports.SnapshotsAsync(h.Auditor)).Count);

        PackageItem[] stop = [await Seen(h, s, ids["B01-DNKLT"]), await Seen(h, s, ids["B02-DNKLT"])];
        Assert.Equal(ErrorCodes.ReasonRequired, (await Refused(() => s.Reports.SnapshotPackageAsync(h.Approver, stop, From, To, null, null, " "))).Code);
    }
}
