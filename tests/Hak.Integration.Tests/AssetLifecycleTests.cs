using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Inventory;
using Hak.Application.Reconciliation;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Đợt TSCĐ 27/12/2026 (Phase62AssetLifecycle): chi phí sửa chữa theo sổ kho và chứng từ gắn kèm, đối chiếu phiếu sửa chữa, bảo hành, bảo hiểm, kiểm định,
/// tạm dừng có và không ngừng trích, nâng cấp tăng nguyên giá, thẻ đại tu 242 của TSCĐ gốc, khấu hao tính thuế TNDN.
/// </summary>
public partial class AssetLifecycleTests
{
    private const decimal M = 1_000_000;
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    private static async Task<TestHost> HostAsync()
    {
        var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        foreach (var code in new[] { "FA", "FA_ACC", "DEP_EXP", "PREPAID", "REPAIR", "INV", "GAIN" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code + " (mã thử)")).Id;
        return h;
    }

    private static SessionContext Boss(TestHost h) => h.Admin with { Permissions = new HashSet<string>([.. h.Admin.Permissions, .. h.Preparer.Permissions, .. h.Approver.Permissions, Permissions.AssetManage, Permissions.ReportView, "stock.document"]) };

    private static async Task<Voucher> PostAsync(TestHost h, Scope s, DateOnly date, string debit, decimal amount, string text = "Nghiệp vụ thử")
        => await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, date, date, text, [new VoucherLineInput(h.Acc[debit], Side.Debit, amount), new VoucherLineInput(h.Acc["AP"], Side.Credit, amount, h.Partner["NCC01"])]));

    private static Task<Guid> DebitLineAsync(Scope s, Guid voucherId) => (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == voucherId && l.Side == Side.Debit select l.Id).SingleAsync();

    private static async Task<LongTermAsset> CardAsync(TestHost h, Scope s, string code, decimal cost, DateOnly date, int months = 60, Func<AssetInput, AssetInput>? with = null)
    {
        var line = await DebitLineAsync(s, (await PostAsync(h, s, date, "FA", cost, "Mua " + code)).Id);
        var input = new AssetInput(code, "Tài sản " + code, AssetClass.FixedAsset, h.Acc["FA"], h.Acc["FA_ACC"], h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, months, date, [new(line, cost)]);
        var a = await s.Assets.CreateAsync(h.Preparer, with is null ? input : with(input));
        return await s.Assets.ActivateAsync(h.Approver, a.Id);
    }

    private static Task<Guid> PeriodAsync(TestHost h, Scope s, int month) => s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.StartDate == D(month, 1)).Select(p => p.Id).SingleAsync();
    private static async Task RunAsync(TestHost h, Scope s, params int[] months) { foreach (var m in months) await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, m)); }
    private static async Task<DepreciationPreviewRow> PlannedAsync(TestHost h, Scope s, int month, Guid asset) => (await s.Assets.PreviewRunAsync(Boss(h), await PeriodAsync(h, s, month))).Rows.Single(r => r.AssetId == asset);
    private static async Task ReconciledAsync(TestHost h, Scope s, DateOnly on) => Assert.All(await s.Assets.ReconcileAsync(Boss(h), on), r => Assert.Equal(0, r.Difference));

    private static async Task<ReconcileItem> RepairsCheckAsync(TestHost h, Scope s, int month)
        => (await s.Reconciliation.RunAsync(h.Auditor, null, D(month, 1), new DateOnly(2026, month, DateTime.DaysInMonth(2026, month)))).Items.Single(i => i.Code == "ASSET_REPAIRS");

    /// <summary>
    /// Hạng mục 1.1: vật tư lấy giá xuất kho FIFO khi phiếu xuất đã ghi sổ (trước đó tạm tính theo dự toán), nhân công lấy theo hóa đơn gắn kèm thay số khai tay;
    /// đảo hóa đơn hoặc phiếu xuất thì chi phí tự bớt và màn Đối chiếu dữ liệu báo chênh lệch mở đúng phiếu. Còn hạn bảo hành thì phiếu cảnh báo.
    /// </summary>
    [Fact]
    public async Task RepairCost_FollowsStockAndInvoice_ReversalsShowInReconciliation_WarrantyWarns()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var repairs = new AssetRepairService(s.Db, s.Stock, s.Audit, h.Clock);
        var asset = await CardAsync(h, s, "TS01", 120 * M, D(1, 10));
        await s.Assets.SetProfileAsync(Boss(h), asset.Id, new AssetProfile(WarrantyUntil: D(2, 28), WarrantyProvider: "Hãng A"));
        Assert.Single(await repairs.WarningsAsync(h.Auditor, asset.Id, D(2, 28)));
        Assert.Empty(await repairs.WarningsAsync(h.Auditor, asset.Id, D(3, 1)));

        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "PT", "Kho phụ tùng")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.Fifo, D(1, 1), "QĐ thử");
        var bearing = (await s.Stock.CreateItemAsync(h.Admin, "BD01", "Bạc đạn", "cái", "INV")).Id;
        foreach (var (d, value) in new[] { (D(1, 5), 2_500_000m), (D(1, 20), 3_500_000m) })
            await s.Stock.PostDocumentAsync(h.Approver, (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh, d, d, "Nhập", [new StockLineInput(bearing, 1, value, h.Acc["AP"])], PartnerId: h.Partner["NCC01"]))).Id);

        var wo = await repairs.CreateAsync(h.Preparer, new(asset.Id, RepairType.Emergency, D(2, 3), "Hỏng bạc đạn", null, null, "Cơ khí A", null, "Mòn bạc đạn", "Thay 2 bạc đạn", 1 * M, [new(bearing, 2, 2_500_000)]));
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Contains("bảo hành", v.WarrantyWarning));
        await repairs.SubmitAsync(h.Preparer, wo.Id); await repairs.DecideAsync(h.Approver, wo.Id, true, null);
        h.Clock.UtcNow = new DateTime(2026, 2, 3, 8, 0, 0, DateTimeKind.Utc); await repairs.StartAsync(h.Preparer, wo.Id);
        var issue = await repairs.IssueMaterialsAsync(Boss(h), wo.Id, wh, h.Acc["REPAIR"], D(2, 4));

        // Phiếu xuất còn nháp: tạm tính theo đơn giá dự toán. Ghi sổ xong: giá xuất FIFO 2,5 + 3,5.
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Equal((0m, 5 * M), (v.BookedCost, v.ProvisionalCost)));
        await s.Stock.PostDocumentAsync(h.Approver, issue.Id);
        h.Clock.UtcNow = new DateTime(2026, 2, 3, 14, 0, 0, DateTimeKind.Utc);
        await repairs.RequestAcceptanceAsync(h.Preparer, wo.Id, 900_000, null);
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Equal((6 * M, 0m, 900_000m, 6_900_000m), (v.BookedCost, v.ProvisionalCost, v.DeclaredCost, v.ActualTotal)));

        // Hóa đơn sửa chữa thuê ngoài 4 triệu gắn vào phiếu thay số khai tay; không gán vượt số của dòng, không gắn dòng tiền, công nợ.
        var invoice = await PostAsync(h, s, D(2, 5), "REPAIR", 4 * M, "Hóa đơn sửa chữa");
        var invoiceLine = await DebitLineAsync(s, invoice.Id);
        var candidates = await repairs.CostCandidatesAsync(h.Auditor, wo.Id, D(2, 1), D(2, 28));
        Assert.Contains(candidates, c => c.JournalLineId == invoiceLine && c.Assigned == 0 && c.Held == 0);
        Assert.DoesNotContain(candidates, c => c.VoucherNumber == s.Db.StockDocuments.AsNoTracking().Single(d => d.Id == issue.Id).Number);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => repairs.SetCostSourcesAsync(Boss(h), wo.Id, [new(invoiceLine, 4 * M + 1)])));
        var rv = s.Db.AssetRepairs.AsNoTracking().Single(r => r.Id == wo.Id).RowVersion;
        await repairs.SetCostSourcesAsync(Boss(h), wo.Id, [new(invoiceLine, 4 * M)], rv);
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Equal((10 * M, 0m, 10 * M), (v.BookedCost, v.DeclaredCost, v.ActualTotal)));
        // Dòng đã gắn trọn cho phiếu này vẫn hiện để bỏ gắn rồi gắn lại; phần phiếu này giữ ghi ở Held.
        Assert.Contains(await repairs.CostCandidatesAsync(h.Auditor, wo.Id, D(2, 1), D(2, 28)), c => c.JournalLineId == invoiceLine && c.Assigned == 4 * M && c.Held == 4 * M);

        await repairs.AcceptAsync(h.Preparer, wo.Id, true, null);
        await repairs.CloseAsync(h.Approver, wo.Id, RepairNature.Expense);
        var clean = await RepairsCheckAsync(h, s, 2);
        Assert.Equal((ReconcileStatus.Matched, 0), (clean.Status, clean.Lines.Count));

        // Đảo hóa đơn: chi phí bớt 4 triệu, đối chiếu báo chênh lệch đúng số tiền, mở đúng phiếu sửa chữa.
        await s.Engine.ReverseAsync(h.Approver, invoice.Id, D(2, 25), "Hóa đơn sai");
        s.Db.ChangeTracker.Clear();
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Equal((6 * M, 6 * M), (v.BookedCost, v.ActualTotal)));
        var dirty = await RepairsCheckAsync(h, s, 2);
        var line = Assert.Single(dirty.Lines);
        Assert.Equal((ReconcileStatus.Difference, 4 * M, "assetRepair", wo.Id), (line.Status, line.Left, line.Target.OpenType, line.Target.OpenId));

        // Đảo phiếu xuất vật tư: vật tư không còn trong chi phí, đối chiếu nêu thêm dòng chênh lệch của phiếu xuất.
        await s.Stock.ReverseDocumentAsync(h.Approver, issue.Id, D(2, 26), "Xuất nhầm");
        s.Db.ChangeTracker.Clear();
        View(await repairs.ListAsync(h.Auditor), wo.Id, v => Assert.Equal((0m, 0m), (v.ActualMaterialCost, v.ActualTotal)));
        Assert.Equal(2, (await RepairsCheckAsync(h, s, 2)).Lines.Count(l => l.Status == ReconcileStatus.Difference));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    private static void View(IReadOnlyList<AssetRepairView> list, Guid id, Action<AssetRepairView> check) => check(list.Single(r => r.Id == id));

    /// <summary>Hạng mục 2: đơn bảo hiểm, giấy kiểm định sắp hết hạn (mặc định 30 ngày) và quá hạn được nhắc; thẻ chưa có đơn hiện "Chưa mua".</summary>
    [Fact]
    public async Task InsuranceAndInspection_AlertBeforeAndAfterExpiry()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var care = new AssetComplianceService(s.Db, s.Audit, h.Clock);   // hôm nay 15/03/2026
        var car = await CardAsync(h, s, "XE01", 900 * M, D(1, 10));
        var boiler = await CardAsync(h, s, "LH01", 300 * M, D(1, 10));
        var bare = await CardAsync(h, s, "MAY01", 100 * M, D(1, 10));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => care.SavePolicyAsync(Boss(h), null, new("BH-1", InsuranceKind.VehicleHull, D(4, 1), D(3, 1), 900 * M, 9 * M, [new(car.Id)], InsurerName: "Bảo hiểm A"))));
        await care.SavePolicyAsync(Boss(h), null, new("BH-1", InsuranceKind.VehicleHull, new(2025, 4, 10), D(4, 9), 900 * M, 9 * M, [new(car.Id)], InsurerName: "Bảo hiểm A"));
        await care.SavePolicyAsync(Boss(h), null, new("BH-2", InsuranceKind.FireCompulsory, new(2025, 3, 1), D(3, 10), 300 * M, 1 * M, [new(boiler.Id)], InsurerName: "Bảo hiểm B"));
        await care.SaveInspectionAsync(Boss(h), null, new(boiler.Id, InspectionKind.PressureEquipment, "KĐ-01", "Trung tâm kiểm định", new(2025, 6, 1), D(12, 31)));
        await care.SaveInspectionAsync(Boss(h), null, new(car.Id, InspectionKind.Vehicle, "ĐK-01", "Đăng kiểm", new(2025, 3, 1), D(3, 20)));

        var alerts = await care.AlertsAsync(h.Auditor);
        Assert.Equal([("insurance", "BH-2", -5), ("inspection", "ĐK-01", 5), ("insurance", "BH-1", 25)], alerts.Select(a => (a.Kind, a.Reference, a.DaysLeft)));
        Assert.DoesNotContain(alerts, a => a.Reference == "KĐ-01");
        Assert.Equal(2, (await care.AlertsAsync(h.Auditor, days: 10)).Count);

        var rows = (await care.CareAsync(h.Auditor)).ToDictionary(r => r.AssetId);
        Assert.Equal((DueState.Expiring, DueState.Expiring), (rows[car.Id].Insurance, rows[car.Id].Inspection));
        Assert.Equal((DueState.Expired, DueState.Valid), (rows[boiler.Id].Insurance, rows[boiler.Id].Inspection));
        Assert.Equal((DueState.None, DueState.None), (rows[bare.Id].Insurance, rows[bare.Id].Inspection));

        // Gia hạn: đơn mới thay đơn cũ trong nhắc việc.
        await care.SavePolicyAsync(Boss(h), null, new("BH-3", InsuranceKind.FireCompulsory, D(3, 11), new(2027, 3, 10), 300 * M, 1 * M, [new(boiler.Id)], InsurerName: "Bảo hiểm B"));
        Assert.DoesNotContain(await care.AlertsAsync(h.Auditor), a => a.Reference is "BH-2" or "BH-3");
        Assert.Equal(DueState.Valid, (await care.CareAsync(h.Auditor, boiler.Id)).Single().Insurance);
    }

    /// <summary>
    /// Hạng mục 3.1: tạm dừng vẫn trích (theo kế hoạch) giữ nguyên mức; tạm dừng ngừng trích bỏ các tháng dừng (tháng bắt đầu dừng không trích, tháng dùng lại trích đủ)
    /// và kéo dài lịch; không ghi mốc lùi vào kỳ đã chạy khấu hao.
    /// </summary>
    [Fact]
    public async Task Suspension_PauseOrNot_AndNoBackdatingIntoDepreciatedPeriods()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var keep = await CardAsync(h, s, "TS10", 60 * M, D(1, 2));
        var stop = await CardAsync(h, s, "TS11", 60 * M, D(1, 2));
        await RunAsync(h, s, 1, 2);
        Assert.Equal(ErrorCodes.PeriodDepreciated, await CodeOf(() => s.Assets.SuspendAsync(Boss(h), stop.Id, new(D(2, 10), true, "Lùi vào kỳ đã chạy"))));
        await s.Assets.SuspendAsync(Boss(h), keep.Id, new(D(3, 10), false, "Bảo dưỡng theo kế hoạch", "QĐ-01"));
        var paused = await s.Assets.SuspendAsync(Boss(h), stop.Id, new(D(3, 10), true, "Ngừng sản xuất", "QĐ-02"));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.SuspendAsync(Boss(h), stop.Id, new(D(4, 1), true, "Chồng lần trước"))));

        Assert.Equal(1 * M, (await PlannedAsync(h, s, 3, keep.Id)).Amount);
        var march = await PlannedAsync(h, s, 3, stop.Id);
        Assert.Equal(0m, march.Amount);
        Assert.Contains("tạm dừng", march.Reason, StringComparison.OrdinalIgnoreCase);
        await RunAsync(h, s, 3, 4);
        await s.Assets.ResumeAsync(Boss(h), paused.Id, D(5, 5));
        // Tháng 5 trích đủ: 58 triệu còn lại chia 58 tháng còn lại sau hai tháng dừng.
        Assert.Equal(1 * M, (await PlannedAsync(h, s, 5, stop.Id)).Amount);
        await RunAsync(h, s, 5);
        var book = (await s.Assets.BookAsync(Boss(h), D(5, 31))).ToDictionary(a => a.Id);
        Assert.Equal((5 * M, 3 * M), (book[keep.Id].Accumulated, book[stop.Id].Accumulated));
        Assert.Equal(new DateOnly(2031, 2, 28), (await s.Assets.DetailAsync(Boss(h), stop.Id)).Schedule[^1].PeriodEnd);
        await ReconciledAsync(h, s, D(5, 31));
        Assert.Equal(ErrorCodes.PeriodDepreciated, await CodeOf(() => s.Assets.CancelSuspensionAsync(Boss(h), paused.Id, "Nhầm")));
    }

    /// <summary>
    /// Hạng mục 1.2 (3): nâng cấp tăng nguyên giá từ dòng Nợ 211 đã ghi sổ: không lập bút toán, khấu hao theo giá mới từ kỳ đầu chưa chạy (tròn tháng), sổ tài sản khớp sổ cái ở mọi ngày;
    /// chứng từ nguồn không đảo được khi lần nâng cấp còn hiệu lực; hủy được khi chưa khấu hao theo giá mới.
    /// </summary>
    [Fact]
    public async Task Improvement_RaisesCostFromNextPeriod_LedgerTiesOut_SourceLockedUntilVoided()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var improve = new AssetImprovementService(s.Db, s.Assets, s.Audit, h.Clock);
        var asset = await CardAsync(h, s, "TS20", 60 * M, D(1, 2));
        await RunAsync(h, s, 1, 2);
        var upgrade = await PostAsync(h, s, D(3, 5), "FA", 12 * M, "Nâng cấp TS20");
        var upgradeLine = await DebitLineAsync(s, upgrade.Id);
        Assert.Contains(await s.Assets.CostCandidatesAsync(Boss(h), h.Acc["FA"]), c => c.VoucherNumber == upgrade.Number);
        var vouchersBefore = await s.Db.Vouchers.CountAsync();

        var input = new ImprovementInput(D(3, 5), [new(upgradeLine, 12 * M)], "Lắp thêm hệ thống lọc bụi", "BB-01", null, 48);
        Assert.Contains("không đủ", (await improve.PreviewAsync(Boss(h), asset.Id, input with { Sources = [new(upgradeLine, 12 * M + 1)] })).Problems.Single());
        var seen = await improve.PreviewAsync(Boss(h), asset.Id, input);
        Assert.Empty(seen.Problems);
        Assert.Equal((60 * M, 72 * M, 2 * M, D(3, 1), 48), (seen.OldCost, seen.NewCost, seen.Accumulated, seen.ScheduleStart!.Value, seen.RemainingMonths!.Value));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => improve.CreateAsync(Boss(h), asset.Id, input with { Remaining = 47 }, seen.Fingerprint)));
        var row = await improve.CreateAsync(Boss(h), asset.Id, input, seen.Fingerprint);
        Assert.Equal(vouchersBefore, await s.Db.Vouchers.CountAsync());
        Assert.DoesNotContain(await s.Assets.CostCandidatesAsync(Boss(h), h.Acc["FA"]), c => c.VoucherNumber == upgrade.Number);

        // Kỳ tháng 3 chưa chạy, khấu hao tròn tháng: giá mới áp dụng ngay tháng 3, (72 − 2) ÷ 48.
        Assert.Equal(1_458_333m, (await PlannedAsync(h, s, 3, asset.Id)).Amount);
        await RunAsync(h, s, 3);
        Assert.Equal((60 * M, 72 * M), ((await s.Assets.BookAsync(Boss(h), D(3, 4))).Single(a => a.Id == asset.Id).OriginalCost, (await s.Assets.BookAsync(Boss(h), D(3, 31))).Single(a => a.Id == asset.Id).OriginalCost));
        foreach (var d in new[] { D(3, 4), D(3, 5), D(3, 31) }) await ReconciledAsync(h, s, d);
        Assert.Equal(1_458_334m, (await PlannedAsync(h, s, 4, asset.Id)).Amount);   // phần lẻ dồn sang kỳ sau, cộng đủ 70 triệu

        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Engine.ReverseAsync(h.Approver, upgrade.Id, D(3, 31), "Sai")));
        s.Db.ChangeTracker.Clear();
        Assert.Equal(ErrorCodes.PeriodDepreciated, await CodeOf(() => improve.VoidAsync(Boss(h), row.Id, "Nhầm")));
        var march = await s.Db.DepreciationRuns.Where(r => r.PeriodId == s.Db.AccountingPeriods.Single(p => p.CompanyId == h.CompanyId && p.StartDate == D(3, 1)).Id && r.Status == DepreciationRunStatus.Active).Select(r => r.Id).SingleAsync();
        await s.Assets.ReverseRunAsync(h.Approver, march, "Làm lại");
        s.Db.ChangeTracker.Clear();
        await improve.VoidAsync(Boss(h), row.Id, "Biên bản nghiệm thu chưa ký");
        s.Db.ChangeTracker.Clear();
        Assert.Equal(1 * M, (await PlannedAsync(h, s, 3, asset.Id)).Amount);
        await s.Engine.ReverseAsync(h.Approver, upgrade.Id, D(3, 31), "Hủy hợp đồng nâng cấp");
        s.Db.ChangeTracker.Clear();
        await ReconciledAsync(h, s, D(3, 31));

        // Bản ghi bất biến ở cả phần mềm và cơ sở dữ liệu.
        var tracked = await s.Db.AssetImprovements.FirstAsync(x => x.Id == row.Id);
        tracked.Description = "Sửa";
        Assert.Equal(ErrorCodes.LedgerImmutable, (await Assert.ThrowsAsync<DomainException>(() => s.Db.SaveChangesAsync())).Code);
        s.Db.ChangeTracker.Clear();
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlAsync($"DELETE FROM asset_improvement_sources WHERE improvement_id = {row.Id}"))).ToString());
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlAsync($"UPDATE asset_improvements SET new_cost = 1 WHERE id = {row.Id}"))).ToString());
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>
    /// Hạng mục 1.2 (2): phiếu đại tu đóng theo hướng phân bổ nhiều kỳ, lập thẻ 242 gắn TSCĐ gốc; hồ sơ 360 độ của TSCĐ gốc cộng cả chi phí đại tu đã, đang phân bổ.
    /// Đối chiếu nhắc khi phiếu chọn phân bổ mà chưa có thẻ.
    /// </summary>
    [Fact]
    public async Task Overhaul_ClosedAsPrepaid_ChildCardShowsOnParent()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var repairs = new AssetRepairService(s.Db, s.Stock, s.Audit, h.Clock);
        var care = new AssetComplianceService(s.Db, s.Audit, h.Clock);
        var asset = await CardAsync(h, s, "TS30", 600 * M, D(1, 2));
        var wo = await repairs.CreateAsync(h.Preparer, new(asset.Id, RepairType.Emergency, D(2, 3), "Đại tu động cơ", SolutionPlan: "Đại tu toàn bộ động cơ", EstimatedLaborCost: 24 * M));
        await repairs.SubmitAsync(h.Preparer, wo.Id); await repairs.DecideAsync(h.Approver, wo.Id, true, null);
        h.Clock.UtcNow = new DateTime(2026, 2, 3, 8, 0, 0, DateTimeKind.Utc); await repairs.StartAsync(h.Preparer, wo.Id);
        var bill = await PostAsync(h, s, D(2, 10), "PREPAID", 24 * M, "Hóa đơn đại tu");
        var billLine = await DebitLineAsync(s, bill.Id);
        h.Clock.UtcNow = new DateTime(2026, 2, 10, 8, 0, 0, DateTimeKind.Utc);
        await repairs.RequestAcceptanceAsync(h.Preparer, wo.Id, 0, null);
        await repairs.AcceptAsync(h.Preparer, wo.Id, true, null);
        await repairs.CloseAsync(h.Approver, wo.Id, RepairNature.Prepaid242);
        Assert.Contains((await RepairsCheckAsync(h, s, 2)).Lines, l => l.Check.Contains("chi phí trả trước") && l.Status == ReconcileStatus.Warning);

        var card = await s.Assets.CreateAsync(h.Preparer, new AssetInput("DT30", "Đại tu TS30", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 24, D(2, 10), [new(billLine, 24 * M)],
            Allocation: new AllocationInfo(AllocationKind.Prepaid, ParentAssetId: asset.Id, SourceRepairId: wo.Id)));
        await s.Assets.ActivateAsync(h.Approver, card.Id);
        Assert.DoesNotContain((await RepairsCheckAsync(h, s, 2)).Lines, l => l.Check.Contains("chi phí trả trước"));
        await RunAsync(h, s, 1, 2, 3);

        var row = Assert.Single(await care.CareAsync(h.Auditor, asset.Id));
        Assert.Equal((1, 0m, 24 * M, 2 * M, 24 * M), (row.RepairCount, row.RepairCost, row.OverhaulCost, row.OverhaulAllocated, row.TotalCare));
        Assert.Equal(4m, row.CarePercent);
        Assert.Contains(View2(await repairs.ListAsync(h.Auditor), wo.Id).Links!, l => l.Kind != "improvement" && l.Amount == 24 * M);
        // Thẻ con chỉ gắn được TSCĐ; phiếu đã gắn thẻ đang dùng thì không gắn thêm thẻ khác.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Assets.CreateAsync(h.Preparer, new AssetInput("DT31", "Sai", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 24, D(2, 10), [],
            Allocation: new AllocationInfo(AllocationKind.Prepaid, ParentAssetId: card.Id)))));
        await ReconciledAsync(h, s, D(3, 31));
    }

    private static AssetRepairView View2(IReadOnlyList<AssetRepairView> list, Guid id) => list.Single(r => r.Id == id);

    /// <summary>Hạng mục 3.2: xe 2,4 tỷ, mức được trừ 1,6 tỷ: khấu hao được trừ bằng 2/3, phần vượt đưa sang [B4]. Thẻ không khai mức thì toàn bộ được trừ.</summary>
    [Fact]
    public async Task TaxDepreciation_CapOnCarCost_SplitsDeductibleAndNot()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var car = await CardAsync(h, s, "XE02", 2_400 * M, D(1, 2), 120);
        var other = await CardAsync(h, s, "MAY02", 120 * M, D(1, 2), 120);
        await s.Assets.SetProfileAsync(Boss(h), car.Id, new AssetProfile(TaxOriginalCostCap: 1_600 * M));
        await RunAsync(h, s, 1, 2, 3);
        var tax = new AssetTaxService(s.Db, new Hak.Application.Tax.CitService(s.Db, s.Audit, h.Clock, s.Reports, new Hak.Application.Tax.TaxObligationService(s.Db, s.Audit, h.Clock)));
        var report = await tax.ReportAsync(h.Auditor, D(1, 1), D(3, 31));
        var rows = report.Rows.ToDictionary(r => r.Code);
        Assert.Equal((60 * M, 40 * M, 20 * M), (rows["XE02"].Booked, rows["XE02"].Deductible, rows["XE02"].NonDeductible));
        Assert.Contains("1.600.000.000", rows["XE02"].Reason);
        Assert.Equal((3 * M, 3 * M, 0m, null), (rows["MAY02"].Booked, rows["MAY02"].Deductible, rows["MAY02"].NonDeductible, rows["MAY02"].Reason));
        Assert.Equal((63 * M, 20 * M), (report.Booked, report.NonDeductible));
    }

    /// <summary>
    /// Dữ liệu của đợt (nâng cấp, tạm dừng, bảo hiểm, kiểm định, chi phí sửa chữa) chuyển sang loại cơ sở dữ liệu kia đủ dòng, khóa bất biến còn ở bản mới;
    /// hạ migration về Phase60 rồi nâng lại: thẻ giữ nguyên, ngày đình chỉ khai trên thẻ lại thành lần tạm dừng, trigger có lại.
    /// </summary>
    [Fact]
    public async Task LifecycleData_MovesToTheOtherDatabase_AndSurvivesMigrationDownAndUp()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var improve = new AssetImprovementService(s.Db, s.Assets, s.Audit, h.Clock);
        var care = new AssetComplianceService(s.Db, s.Audit, h.Clock);
        var asset = await CardAsync(h, s, "TS40", 60 * M, D(1, 2));
        var old = await CardAsync(h, s, "TS41", 30 * M, D(1, 2));
        await s.Assets.SetProfileAsync(Boss(h), old.Id, new AssetProfile(SuspendedOn: D(2, 1), SuspendReason: "Đình chỉ cũ", WarrantyUntil: D(12, 31)));
        var line = await DebitLineAsync(s, (await PostAsync(h, s, D(1, 20), "FA", 6 * M, "Nâng cấp")).Id);
        var input = new ImprovementInput(D(1, 20), [new(line, 6 * M)], "Nâng cấp");
        var row = await improve.CreateAsync(Boss(h), asset.Id, input, (await improve.PreviewAsync(Boss(h), asset.Id, input)).Fingerprint);
        await s.Assets.SuspendAsync(Boss(h), asset.Id, new(D(4, 1), true, "Ngừng sản xuất"));
        await care.SavePolicyAsync(Boss(h), null, new("BH-9", InsuranceKind.Property, D(1, 1), D(12, 31), 60 * M, 1 * M, [new(asset.Id)], InsurerName: "Bảo hiểm C"));
        await care.SaveInspectionAsync(Boss(h), null, new(asset.Id, InspectionKind.FireSafety, "PCCC-1", null, D(1, 5), D(12, 31)));
        s.Db.ChangeTracker.Clear();

        // Chuyển sang loại kia (SQLite sang SQLite mới, hoặc PostgreSQL sang SQLite).
        var file = Path.Combine(TestHost.Root, $"move-{Guid.NewGuid():N}.db");
        try
        {
            var before = await Hak.Application.Backup.DatabaseMove.FingerprintAsync(s.Db);
            await using (var target = new HakDbContext(HakDb.SqliteOptions(file)))
            {
                await using (var move = await Hak.Application.Backup.DatabaseMove.StartAsync(s.Db, s.Audit, h.AdminId)) await move.CopyToAsync(target);
                var after = await Hak.Application.Backup.DatabaseMove.FingerprintAsync(target);
                foreach (var t in new[] { "asset_improvements", "asset_improvement_sources", "asset_suspensions", "asset_insurance_policies", "asset_insurance_items", "asset_inspection_certs" })
                    Assert.Equal(before.Single(x => x.Table == t), after.Single(x => x.Table == t));
                Assert.Equal(before.Where(t => t.Table != "audit_logs"), after.Where(t => t.Table != "audit_logs"));
                Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => target.Database.ExecuteSqlRawAsync("DELETE FROM asset_improvements"))).ToString());
                Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => target.Database.ExecuteSqlRawAsync("DELETE FROM asset_suspensions"))).ToString());
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); foreach (var f in new[] { file, file + "-wal", file + "-shm" }) if (File.Exists(f)) File.Delete(f); }

        // Hạ về migration ngay trước đợt TSCĐ rồi nâng lại.
        var cards = await s.Db.LongTermAssets.AsNoTracking().OrderBy(a => a.Code).Select(a => new { a.Code, a.OriginalCost, a.SuspendedOn, a.Status }).ToListAsync();
        var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(s.Db);
        var migrations = s.Db.Database.GetMigrations().ToList();
        // Tên số thứ tự đổi khi nhánh khác vào main trước (Phase61 hay Phase62), nên tìm theo hậu tố và chỉ đòi đứng sau tạm ứng.
        var lifecycle = migrations.FindIndex(m => m.EndsWith("AssetLifecycle", StringComparison.Ordinal));
        Assert.True(lifecycle > migrations.FindIndex(m => m.EndsWith("_Phase60AdvanceSettlements", StringComparison.Ordinal)));
        await migrator.MigrateAsync(migrations[lifecycle - 1]);
        Assert.Equal(cards.Count, await s.Db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM long_term_assets").SingleAsync());
        HakDb.Migrate(s.Db);
        s.Db.ChangeTracker.Clear();
        Assert.Equal(cards, await s.Db.LongTermAssets.AsNoTracking().OrderBy(a => a.Code).Select(a => new { a.Code, a.OriginalCost, a.SuspendedOn, a.Status }).ToListAsync());
        var back = Assert.Single(await s.Db.AssetSuspensions.AsNoTracking().Where(x => x.AssetId == old.Id).ToListAsync());
        Assert.Equal((old.Id, D(2, 1), false, "Đình chỉ cũ"), (back.AssetId, back.FromDate, back.PauseDepreciation, back.Reason));
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("DELETE FROM asset_suspensions"))).ToString());
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("UPDATE asset_suspensions SET reason = 'Sửa'"))).ToString());
        Assert.Empty(await s.Db.Database.GetPendingMigrationsAsync());
    }
}
