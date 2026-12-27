using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Backup;
using Hak.Application.Forms;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Hạch toán biên bản 04-TSCĐ: chọn lý do, lập chứng từ nháp; thẻ, khấu hao, sổ tài sản chỉ đổi khi chứng từ đã ghi sổ và trở lại như cũ khi hủy hạch toán.</summary>
public class AssetRevaluationTests
{
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static async Task<DomainException> Fails(Func<Task> act) => await Assert.ThrowsAsync<DomainException>(act);

    private static async Task<TestHost> HostAsync()
    {
        var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        foreach (var code in new[] { "FA", "FA_ACC", "DEP_EXP", "REVAL", "GAIN", "LOSS", "INVEST" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code)).Id;
        foreach (var (role, code) in new[] { (AssetRevaluationService.EquityRole, "REVAL"), (AssetRevaluationService.GainRole, "GAIN"), (AssetRevaluationService.LossRole, "LOSS") })
            await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        return h;
    }

    private static SessionContext Boss(TestHost h) => h.Admin with { Permissions = new HashSet<string>([.. h.Admin.Permissions, .. h.Preparer.Permissions, .. h.Approver.Permissions, Permissions.AssetManage, Permissions.ReportView]) };

    private static async Task<LongTermAsset> CardAsync(TestHost h, Scope s, string code, decimal cost = 60_000_000, Func<AssetInput, AssetInput>? with = null)
    {
        var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(1, 2), D(1, 2), "Mua " + code, [new VoucherLineInput(h.Acc["FA"], Side.Debit, cost), new VoucherLineInput(h.Acc["AP"], Side.Credit, cost, h.Partner["NCC01"])]));
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == v.Id && l.Side == Side.Debit select l.Id).SingleAsync();
        var input = new AssetInput(code, "Máy " + code, AssetClass.FixedAsset, h.Acc["FA"], h.Acc["FA_ACC"], h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 60, D(1, 2), [new AssetCostSourceInput(line, cost)]);
        var a = await s.Assets.CreateAsync(h.Preparer, with is null ? input : with(input));
        return await s.Assets.ActivateAsync(h.Approver, a.Id);
    }

    private static Task<Guid> PeriodAsync(TestHost h, Scope s, int month) => s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.StartDate == D(month, 1)).Select(p => p.Id).SingleAsync();
    private static async Task RunAsync(TestHost h, Scope s, params int[] months) { foreach (var m in months) await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, m)); }
    private static async Task<DepreciationPreviewRow> PlannedAsync(TestHost h, Scope s, int month, Guid asset) => (await s.Assets.PreviewRunAsync(Boss(h), await PeriodAsync(h, s, month))).Rows.Single(r => r.AssetId == asset);

    private static async Task<FormRecordRow> RecordAsync(TestHost h, Scope s, DateOnly date, params (Guid Asset, string Cost, string? Wear)[] lines)
    {
        var ctx = h.Preparer with { Permissions = new HashSet<string>([.. h.Preparer.Permissions, Permissions.AssetManage, Permissions.ReportView]) };
        var values = new Dictionary<string, string?> { ["decisionNo"] = "12/QĐ", ["decisionDate"] = "2026-02-01", ["decisionOf"] = "Cơ quan A", ["chairName"] = "Người B" };
        var row = await s.Forms.SaveAsync(ctx, null, new FormRecordInput("04-TSCĐ", date, null, null, null, null, null, null, values,
            lines.Select(l => new Dictionary<string, string?> { ["asset"] = l.Asset.ToString(), ["newCost"] = l.Cost, ["newWear"] = l.Wear }).ToList()));
        return await s.Forms.ConfirmAsync(ctx, row.Id, row.RowVersion);
    }

    private static async Task<Voucher> DraftAsync(TestHost h, Scope s, FormRecordRow record, RevaluationReason reason, Dictionary<Guid, decimal>? remaining = null)
    {
        var seen = await s.Revaluation.PreviewAsync(h.Preparer, record.Id, new(reason, remaining));
        Assert.Empty(seen.Problems);
        return await s.Revaluation.GenerateAsync(h.Preparer, record.Id, record.RowVersion, new(reason, remaining, seen.Fingerprint));
    }

    private static async Task PostAsync(TestHost h, Scope s, Voucher v)
    {
        await s.Engine.SubmitAsync(h.Preparer, v.Id); await s.Engine.ApproveAsync(h.Approver, v.Id); await s.Engine.PostAsync(h.Approver, v.Id);
        s.Db.ChangeTracker.Clear();
    }

    private static async Task<Dictionary<string, decimal>> BalancesAsync(TestHost h, Scope s)
    {
        var lines = await s.Db.JournalLines.AsNoTracking().Select(l => new { l.AccountId, l.Side, l.Amount }).ToListAsync();
        return h.Acc.ToDictionary(a => a.Key, a => lines.Where(l => l.AccountId == a.Value).Sum(l => (int)l.Side * l.Amount));
    }

    private static async Task ReconciledAsync(TestHost h, Scope s, DateOnly on) => Assert.All(await s.Assets.ReconcileAsync(Boss(h), on), r => Assert.Equal(0, r.Difference));

    [Fact]
    public async Task StateDecision_DraftFirst_ThenCardAndDepreciationFollow_AndUndoRestoresEverything()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var card = await CardAsync(h, s, "TS01");
        await RunAsync(h, s, 1, 2);
        var record = await RecordAsync(h, s, D(3, 1), (card.Id, "90000000", "3000000"));

        var seen = await s.Revaluation.PreviewAsync(h.Preparer, record.Id, new(RevaluationReason.StateDecision));
        Assert.Equal([("FA", "D", 30_000_000m), ("FA_ACC", "C", 1_000_000m), ("REVAL", "C", 29_000_000m)], seen.Lines.Select(l => (l.AccountCode, l.Side, l.Amount)));
        Assert.Equal((58, D(3, 1), 29_000_000m), (seen.Rows[0].RemainingMonths, seen.Rows[0].ScheduleStart, seen.Rows[0].NetChange));
        Assert.Contains(seen.Notes, n => n.Contains("chưa chạy khấu hao"));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, (await Fails(() => s.Revaluation.GenerateAsync(h.Preparer, record.Id, record.RowVersion, new(RevaluationReason.Restructuring, null, seen.Fingerprint)))).Code);

        // Bản nháp chưa đổi gì trên thẻ, nhưng giữ lại lần chạy khấu hao và việc ghi giảm.
        var v = await DraftAsync(h, s, record, RevaluationReason.StateDecision);
        Assert.Equal((VoucherStatus.Draft, D(3, 1)), (v.Status, v.PostingDate));
        Assert.Equal((60_000_000m, 2_000_000m), (await s.Assets.BookAsync(Boss(h), D(3, 1))).Select(a => (a.OriginalCost, a.Accumulated)).Single());
        Assert.Equal(ErrorCodes.DepreciationPending, (await Fails(async () => await RunAsync(h, s, 3))).Code);
        Assert.Contains(v.Number, (await Fails(() => s.Assets.DisposeAsync(h.Approver, card.Id, D(3, 5), h.Acc["LOSS"], "Bán"))).Message);
        Assert.Contains(v.Number, (await Fails(() => s.Revaluation.PreviewAsync(h.Preparer, record.Id, new(RevaluationReason.StateDecision)))).Message);
        s.Db.ChangeTracker.Clear();
        await PostAsync(h, s, v);

        Assert.Equal((90_000_000m, 3_000_000m), (await s.Assets.BookAsync(Boss(h), D(3, 1))).Select(a => (a.OriginalCost, a.Accumulated)).Single());
        Assert.Equal((60_000_000m, 2_000_000m), (await s.Assets.BookAsync(Boss(h), D(2, 28))).Select(a => (a.OriginalCost, a.Accumulated)).Single());
        Assert.Equal(90_000_000m, (await s.Assets.RegisterAsync(Boss(h), D(3, 1))).Single().OriginalCost);
        await ReconciledAsync(h, s, D(3, 1));
        // 87 triệu chia 58 tháng còn lại.
        Assert.Equal((90_000_000m, 87_000_000m, 1_500_000m), await PlannedAsync(h, s, 3, card.Id) is var p ? (p.OriginalCost, p.ScheduleBase, p.Amount) : default);
        Assert.DoesNotContain(await s.Assets.CostCandidatesAsync(Boss(h), h.Acc["FA"]), c => c.VoucherNumber == v.Number);
        await RunAsync(h, s, 3);
        await ReconciledAsync(h, s, D(3, 31));

        // Sổ, thẻ, mẫu 06-TSCĐ và biên bản in ra cùng một bộ số.
        var books = new AssetBookService(s.Db);
        Assert.Equal((90_000_000m, 18_000_000m), (await books.FixedAssetsAsync(Boss(h), D(3, 31))).Rows.Select(r => (r.Cost, r.YearlyAmount!.Value)).Single());
        var s23 = await books.CardAsync(Boss(h), card.Id, D(3, 31));
        Assert.Equal((2, 90_000_000m, 4_500_000m), (s23.Costs.Count, s23.Costs.Sum(c => c.Amount), s23.Wear[^1].Cumulative));
        var detail = await s.Assets.DetailAsync(Boss(h), card.Id);
        Assert.Equal((v.Number, 60, 1_000_000m, 1_500_000m), (detail.Revaluations.Single().VoucherNumber, detail.Schedule.Count, detail.Schedule[1].Planned, detail.Schedule[2].Planned));
        var view = await s.Forms.GetAsync(Boss(h), record.Id);
        Assert.Equal((v.Number, "FA", "FA_ACC,REVAL"), (view.Voucher!.Number, view.Voucher.DebitAccounts.Single(), string.Join(",", view.Voucher.CreditAccounts)));
        Assert.Equal((v.Number, VoucherStatus.Posted), (view.Row.Booking!.Number, view.Row.Booking.Status));

        // Không đảo tắt qua màn Chứng từ, không hủy biên bản khi còn chứng từ, không hủy hạch toán khi đã khấu hao theo giá mới.
        Assert.Equal(ErrorCodes.InvalidStateTransition, (await Fails(() => s.Engine.ReverseAsync(h.Approver, v.Id, D(3, 31), "Sai"))).Code);
        Assert.Contains(v.Number, (await Fails(() => s.Forms.VoidAsync(Boss(h), record.Id, record.RowVersion, "Sai"))).Message);
        s.Db.ChangeTracker.Clear();
        Assert.Equal(ErrorCodes.PeriodDepreciated, (await Fails(() => s.Revaluation.UndoAsync(Boss(h), record.Id, "Sai"))).Code);
        async Task ReverseRunAsync(int month) { var period = await PeriodAsync(h, s, month); await s.Assets.ReverseRunAsync(h.Approver, await s.Db.DepreciationRuns.Where(r => r.PeriodId == period && r.Status == DepreciationRunStatus.Active).Select(r => r.Id).SingleAsync(), "Làm lại"); }
        await ReverseRunAsync(3);
        Assert.Contains("đánh giá lại", (await Fails(() => ReverseRunAsync(2))).Message);
        s.Db.ChangeTracker.Clear();
        await s.Revaluation.UndoAsync(Boss(h), record.Id, "Quyết định bị thu hồi");
        s.Db.ChangeTracker.Clear();
        Assert.Equal((60_000_000m, 2_000_000m), (await s.Assets.BookAsync(Boss(h), D(3, 31))).Select(a => (a.OriginalCost, a.Accumulated)).Single());
        Assert.Equal(1_000_000m, (await PlannedAsync(h, s, 3, card.Id)).Amount);
        Assert.Equal(0, (await BalancesAsync(h, s))["REVAL"]);
        await ReconciledAsync(h, s, D(3, 31));
        // Lập lại được sau khi đảo, rồi hủy bản nháp và hủy cả biên bản.
        await DraftAsync(h, s, record, RevaluationReason.OtherByLaw);
        await s.Revaluation.UndoAsync(Boss(h), record.Id, "Lập nhầm");
        s.Db.ChangeTracker.Clear();
        await s.Forms.VoidAsync(Boss(h), record.Id, record.RowVersion, "Lập nhầm");
        await RunAsync(h, s, 3);
    }

    [Fact]
    public async Task Restructuring_AtPeriodEnd_GainAndLossPerAsset_ThenDisposalUsesTheNewValues()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var (up, down) = (await CardAsync(h, s, "TS01"), await CardAsync(h, s, "TS02"));
        await RunAsync(h, s, 1, 2);
        // Để trống hao mòn: chỉ nguyên giá đổi, hao mòn giữ 2 triệu.
        var record = await RecordAsync(h, s, D(2, 28), (up.Id, "72000000", null), (down.Id, "50000000", "5000000"));
        var v = await DraftAsync(h, s, record, RevaluationReason.Restructuring, new() { [down.Id] = 30 });
        await PostAsync(h, s, v);
        var b = await BalancesAsync(h, s);
        Assert.Equal((122_000_000m, -7_000_000m, -12_000_000m, 13_000_000m), (b["FA"], b["FA_ACC"], b["GAIN"], b["LOSS"]));
        // Kỳ 2 đã chạy nên giá mới áp từ kỳ 3: 70 triệu / 58 tháng và 45 triệu / 30 tháng.
        Assert.Equal((1_206_897m, 1_500_000m), ((await PlannedAsync(h, s, 3, up.Id)).Amount, (await PlannedAsync(h, s, 3, down.Id)).Amount));
        await RunAsync(h, s, 3);
        await s.Assets.DisposeAsync(h.Approver, down.Id, D(4, 10), h.Acc["INVEST"], "Góp vốn");
        s.Db.ChangeTracker.Clear();
        Assert.Equal(43_500_000m, (await BalancesAsync(h, s))["INVEST"]);
        await ReconciledAsync(h, s, D(4, 10));
        await Fails(() => s.Revaluation.UndoAsync(Boss(h), record.Id, "x"));
    }

    [Fact]
    public async Task StaleOrIncompleteRecords_AreRefusedWithTheReason()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var card = await CardAsync(h, s, "TS01");
        await RunAsync(h, s, 1);
        async Task<IReadOnlyList<string>> ProblemsAsync(FormRecordRow r, Dictionary<Guid, decimal>? remaining = null) => (await s.Revaluation.PreviewAsync(h.Preparer, r.Id, new(RevaluationReason.StateDecision, remaining))).Problems;

        var middle = await RecordAsync(h, s, D(1, 15), (card.Id, "70000000", null));
        Assert.Contains("ngày cuối kỳ 31/01/2026", Assert.Single(await ProblemsAsync(middle)));
        var ahead = await RecordAsync(h, s, D(4, 1), (card.Id, "70000000", null));
        Assert.Contains("chưa chạy khấu hao đến hết ngày 31/03/2026", Assert.Single(await ProblemsAsync(ahead)));
        var same = await RecordAsync(h, s, D(1, 31), (card.Id, "60000000", null));
        Assert.Equal(ErrorCodes.VoucherNoLines, (await Fails(() => DraftAsync(h, s, same, RevaluationReason.StateDecision))).Code);
        var record = await RecordAsync(h, s, D(2, 10), (card.Id, "70000000", null));
        Assert.Contains("số nguyên", Assert.Single(await ProblemsAsync(record, new() { [card.Id] = 1.5m })));

        // Chạy thêm khấu hao sau khi lập nháp thì chứng từ không ghi sổ được nữa (lần chạy bị chặn, nên giả lập bằng cách hủy lần chạy cũ).
        var v = await DraftAsync(h, s, record, RevaluationReason.StateDecision);
        await s.Assets.ReverseRunAsync(h.Approver, await s.Db.DepreciationRuns.Select(r => r.Id).SingleAsync(), "Làm lại");
        await Assert.ThrowsAnyAsync<DomainException>(async () => await PostAsync(h, s, v));
        s.Db.ChangeTracker.Clear();
        await s.Revaluation.UndoAsync(Boss(h), record.Id, "Sai");
        await RunAsync(h, s, 1);

        // Chưa khai tài khoản nhận chênh lệch; người không có quyền tài sản.
        await s.Db.AccountRoleMappings.Where(m => m.RoleCode == AssetRevaluationService.EquityRole).ExecuteDeleteAsync();
        Assert.Equal(ErrorCodes.RuleRoleUnmapped, (await Fails(() => ProblemsAsync(record))).Code);
        Assert.Equal(ErrorCodes.Forbidden, (await Fails(() => s.Revaluation.PreviewAsync(h.Preparer with { Permissions = new HashSet<string>([Permissions.ReportView]) }, record.Id, new(RevaluationReason.StateDecision)))).Code);
    }

    [Fact]
    public async Task OtherMethods_ContinueOnTheirOwnBasis_AndEndExactlyAtZero()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var units = await CardAsync(h, s, "SL", 10_000_000, i => i with { Method = DepreciationMethod.UnitsOfProduction, TotalUnits = 1000, UnitName = "tấn", UsefulLifeMonths = 1 });
        var time = await CardAsync(h, s, "TG", 12_000_000, i => i with { Method = DepreciationMethod.TimeBased, ScheduleEndDate = D(4, 30), InServiceDate = D(1, 1), UsefulLifeMonths = 1 });
        var fast = await CardAsync(h, s, "GD", 48_000_000, i => i with { Method = DepreciationMethod.DecliningBalance, UsefulLifeMonths = 48 });
        var spent = await CardAsync(h, s, "HET", 2_000_000, i => i with { UsefulLifeMonths = 2 });
        async Task Usage(int month, decimal q) => await s.Assets.RecordUsageAsync(Boss(h), units.Id, await PeriodAsync(h, s, month), q);
        await Usage(1, 100); await RunAsync(h, s, 1); await Usage(2, 100); await RunAsync(h, s, 2);

        var record = await RecordAsync(h, s, D(2, 28), (units.Id, "18000000", "2000000"), (time.Id, "20000000", "9000000"), (fast.Id, "60000000", "3000000"), (spent.Id, "3000000", "2000000"));
        Assert.Contains("HET: thẻ đã hết thời gian", Assert.Single((await s.Revaluation.PreviewAsync(h.Preparer, record.Id, new(RevaluationReason.StateDecision))).Problems));
        await PostAsync(h, s, await DraftAsync(h, s, record, RevaluationReason.StateDecision, new() { [spent.Id] = 2 }));

        // Còn 800 tấn cho 16 triệu; tháng 3 làm 200 tấn. Không nhận sản lượng vượt phần còn lại.
        Assert.Equal(ErrorCodes.ValidationFailed, (await Fails(() => Usage(3, 801))).Code);
        await Usage(3, 200);
        Assert.Equal((4_000_000m, 500_000m), ((await PlannedAsync(h, s, 3, units.Id)).Amount, (await PlannedAsync(h, s, 3, spent.Id)).Amount));
        Assert.Equal(MoneyMath.Round(11_000_000m * 31 / 61, 0), (await PlannedAsync(h, s, 3, time.Id)).Amount);
        Assert.Equal(600m, (await s.Assets.UsageAsync(Boss(h), units.Id))[^1].Remaining);
        await RunAsync(h, s, 3);
        await Usage(4, 600); await RunAsync(h, s, 4);
        var left = (await s.Assets.BookAsync(Boss(h), D(4, 30))).ToDictionary(a => a.Id, a => a.NetBookValue);
        Assert.Equal((0m, 0m, 0m), (left[units.Id], left[time.Id], left[spent.Id]));
        await ReconciledAsync(h, s, D(4, 30));
        var schedule = (await s.Assets.DetailAsync(Boss(h), fast.Id)).Schedule;
        Assert.Equal((48, 57_000_000m), (schedule.Count, schedule.Skip(2).Sum(x => x.Planned)));
    }

    [Fact]
    public async Task Rows_CannotBeChanged_CopyToAnotherDatabase_AndMigrationGoesDownAndUp()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var card = await CardAsync(h, s, "TS01");
        await RunAsync(h, s, 1);
        await PostAsync(h, s, await DraftAsync(h, s, await RecordAsync(h, s, D(1, 31), (card.Id, "70000000", null)), RevaluationReason.CapitalContribution));
        foreach (var sql in new[] { "UPDATE asset_revaluations SET reason = 1", "DELETE FROM asset_revaluations" })
            Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync(sql))).ToString());
        var file = Path.Combine(TestHost.Root, $"{Guid.NewGuid():N}-reval.db");
        try
        {
            await using var target = new HakDbContext(HakDb.SqliteOptions(file));
            await using (var move = await DatabaseMove.StartAsync(s.Db, s.Audit, h.AdminId)) await move.CopyToAsync(target);
            Assert.Equal((70_000_000m, 59), await target.AssetRevaluations.Select(r => new { r.NewCost, r.RemainingMonths }).AsAsyncEnumerable().Select(r => (r.NewCost, r.RemainingMonths!.Value)).SingleAsync());
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); foreach (var f in new[] { file, file + "-wal", file + "-shm" }) if (File.Exists(f)) File.Delete(f); }
        var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(s.Db);
        await migrator.MigrateAsync(s.Db.Database.GetMigrations().Single(m => m.EndsWith("_Phase52FormRecords", StringComparison.Ordinal)));
        Assert.Equal(1, await s.Db.FormRecords.CountAsync());
        HakDb.Migrate(s.Db);
        Assert.Empty(await s.Db.Database.GetPendingMigrationsAsync());
        Assert.Equal(0, await s.Db.AssetRevaluations.CountAsync());
    }
}
