using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Books;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Assets;
using Hak.Domain.Books;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Bàn giao công trình xây dựng cơ bản sang tài sản cố định: chứng từ, sổ S52, thẻ tài sản và đối chiếu sổ cái cùng một số.</summary>
public class ConstructionHandoverTests
{
    private static DateOnly D(int month, int day) => new(2026, month, day);
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    /// <summary>Công trình NX: xây lắp 900, thiết bị cần lắp 300, chi khác 100 (triệu), trên hai tài khoản xây dựng cơ bản.</summary>
    private static async Task<(TestHost H, Scope S, Guid Project)> SetupAsync()
    {
        var h = await TestHost.CreateAsync(); var s = h.NewScope();
        foreach (var (code, parent, post) in new (string, string?, bool)[] { ("241", null, false), ("2411", "241", true), ("2412", "241", true), ("2111", null, true), ("2112", null, true), ("214", null, true) })
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, "TK " + code, parent, post)).Id;
        var project = await s.Construction.SaveProjectAsync(h.Preparer, null, new("NX", "Nhà xưởng", StartedOn: D(1, 10)));
        await CostAsync(h, s, project, D(2, 1), "2412", (ConstructionCostKind.Building, 900_000_000));
        await CostAsync(h, s, project, D(2, 10), "2411", (ConstructionCostKind.EquipmentToInstall, 300_000_000), (ConstructionCostKind.Other, 100_000_000));
        return (h, s, project);
    }

    private static async Task<Guid> CostAsync(TestHost h, Scope s, Guid project, DateOnly date, string account, params (ConstructionCostKind Kind, decimal Amount)[] parts)
    {
        var total = parts.Sum(p => p.Amount);
        var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, date, date, "Chi phí công trình", [new(h.Acc[account], Side.Debit, total), new(h.Acc["BANK2"], Side.Credit, total)]));
        var line = (await s.Construction.CostLinesAsync(h.Auditor, date, date, true)).Single(l => l.Amount == total);
        await s.Construction.ClassifyAsync(h.Preparer, line.JournalLineId, parts.Select(p => new ConstructionPart(project, p.Kind, p.Amount)).ToList());
        return v.Id;
    }

    private static HandoverInput Input(TestHost h, DateOnly date, params (string Name, string Account, HandoverPart[] Parts)[] assets)
        => new(date, "Toàn bộ", null, assets.Select(a => new HandoverAssetInput(a.Name, h.Acc[a.Account], a.Parts)).ToList());

    private static async Task<ConstructionHandover> MakeAsync(TestHost h, Scope s, Guid project, HandoverInput input)
    {
        var p = await s.Handovers.PreviewAsync(h.Preparer, project, input);
        Assert.Empty(p.Problems);
        return await s.Handovers.GenerateAsync(h.Preparer, project, input with { Fingerprint = p.Fingerprint });
    }

    private static async Task PostAsync(TestHost h, Scope s, Guid voucher)
    {
        await s.Engine.SubmitAsync(h.Preparer, voucher); await s.Engine.ApproveAsync(h.Approver, voucher); await s.Engine.PostAsync(h.Approver, voucher);
    }

    private static AssetInput Card(TestHost h, string code, DateOnly date) => new(code, "", AssetClass.FixedAsset, Guid.Empty, h.Acc["214"], h.Acc["EXP"], ProrationPolicy.FullMonth, 0, 120, date, []);

    [Fact]
    public async Task Handover_PostsIntoS52_MakesCards_AndRegisterBookAndLedgerAgree()
    {
        var (h, s, project) = await SetupAsync(); using var _ = h; using var __ = s;
        var p = Assert.Single(await s.Construction.ProjectsAsync(h.Auditor));
        Assert.Equal((900_000_000m, 300_000_000m, 100_000_000m, 1_300_000_000m), (p.Remaining.Building, p.Remaining.ToInstall, p.Remaining.Other, p.Remaining.Total));

        // Bàn giao từng phần: nhà 600 triệu phần xây lắp cùng toàn bộ chi khác, máy 300 triệu.
        var input = Input(h, D(3, 5), ("Nhà xưởng số 1", "2111", [new(ConstructionCostKind.Building, 600_000_000), new(ConstructionCostKind.Other, 100_000_000)]), ("Dây chuyền", "2112", [new(ConstructionCostKind.EquipmentToInstall, 300_000_000)]));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Handovers.PreviewAsync(h.Auditor, project, input)));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Handovers.GenerateAsync(h.Preparer, project, input)));
        var made = await MakeAsync(h, s, project, input);
        Assert.StartsWith("BBNT", made.Number);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Handovers.CreateCardAsync(h.Preparer, made.Id, 1, Card(h, "NX01", D(3, 5)))));   // chưa ghi sổ
        s.Db.ChangeTracker.Clear();
        Assert.Contains((await s.Handovers.PreviewAsync(h.Preparer, project, input)).Problems, x => x.Contains("vượt chi phí chưa bàn giao"));                 // bản nháp đã giữ chỗ
        await PostAsync(h, s, made.VoucherId);

        p = Assert.Single(await s.Construction.ProjectsAsync(h.Auditor));
        Assert.Equal((1_300_000_000m, 1_000_000_000m, 300_000_000m, 300_000_000m, 0m), (p.Spent, p.HandedOver, p.Remaining.Total, p.Remaining.Building, p.HandedOverUnsplit));
        var book = await s.Construction.BookAsync(h.Auditor, project, D(3, 1), D(3, 31));
        Assert.Equal((1_300_000_000m, 1_000_000_000m, 0), (book.OpeningCost.Total, book.PeriodHandedOver, book.Unassigned));
        Assert.Equal(300_000_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["2412"], D(3, 31)) + await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["2411"], D(3, 31)));

        // Chưa có thẻ thì bảng kiểm đóng kỳ báo lệch; tạo đủ thẻ thì khớp.
        var check = new PeriodCloseChecklistService(s.Db, s.Stock, s.Settlement, s.Assets, s.Loans, new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock), s.Setup, new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock), s.Audit);
        var period = await s.Db.AccountingPeriods.Where(x => x.StartDate == D(3, 1)).Select(x => x.Id).SingleAsync();
        async Task<string> AssetGl() => (await check.ForPeriodAsync(h.Auditor, period)).Items.Single(i => i.Code == "ASSET_GL").Severity;
        var house = await s.Handovers.CreateCardAsync(h.Preparer, made.Id, 1, Card(h, "NX01", D(3, 5)));
        Assert.Equal(("Nhà xưởng số 1", h.Acc["2111"], 700_000_000m, made.Number, D(3, 5)), (house.Name, house.AssetAccountId, house.OriginalCost, house.HandoverNo, house.HandoverDate!.Value));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => s.Handovers.CreateCardAsync(h.Preparer, made.Id, 1, Card(h, "NX02", D(3, 5)))));
        await s.Assets.ActivateAsync(h.Approver, house.Id);
        Assert.Equal("Blocking", await AssetGl());
        var machine = await s.Handovers.CreateCardAsync(h.Preparer, made.Id, 2, Card(h, "DC01", D(3, 6)) with { Name = "Dây chuyền xẻ" });
        await s.Assets.ActivateAsync(h.Approver, machine.Id);
        Assert.Equal("Ok", await AssetGl());
        Assert.All(await s.Assets.ReconcileAsync(h.Auditor, D(3, 31)), r => Assert.Equal(0m, r.Difference));
        var view = Assert.Single(await s.Handovers.ListAsync(h.Auditor, project));
        Assert.Equal([("NX01", 700_000_000m), ("DC01", 300_000_000m)], view.Assets.Select(a => (a.CardCode!, a.Amount)));

        // Thẻ đã ghi tăng giữ chứng từ bàn giao; chứng từ bàn giao giữ chi phí đã bàn giao.
        await Assert.ThrowsAsync<DomainException>(() => s.Handovers.UndoAsync(h.Approver, made.Id, "Thử hủy"));
        s.Db.ChangeTracker.Clear();
        await Assert.ThrowsAsync<DomainException>(() => s.Engine.ReverseAsync(h.Approver, made.VoucherId, D(3, 5), "Đảo thẳng"));
        s.Db.ChangeTracker.Clear();
        // Phần còn lại bàn giao tiếp được, đúng số còn.
        var rest = await MakeAsync(h, s, project, Input(h, D(3, 20), ("Nhà xưởng số 2", "2111", [new(ConstructionCostKind.Building, 300_000_000)])));
        await PostAsync(h, s, rest.VoucherId);
        Assert.Equal(0m, Assert.Single(await s.Construction.ProjectsAsync(h.Auditor)).Remaining.Total);
    }

    [Fact]
    public async Task CostsUnderAHandover_CannotBeMovedOrReversed_UntilItIsUndone()
    {
        var (h, s, project) = await SetupAsync(); using var _ = h; using var __ = s;
        var made = await MakeAsync(h, s, project, Input(h, D(3, 5), ("Nhà xưởng", "2111", [new(ConstructionCostKind.Building, 900_000_000)])));
        await PostAsync(h, s, made.VoucherId);
        var cost = await s.Db.Vouchers.Where(v => v.PostingDate == D(2, 1)).Select(v => v.Id).SingleAsync();
        var line = (await s.Construction.CostLinesAsync(h.Auditor, D(2, 1), D(2, 1), false)).Single().JournalLineId;
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Construction.ClassifyAsync(h.Preparer, line, [])));
        s.Db.ChangeTracker.Clear();
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Engine.ReverseAsync(h.Approver, cost, D(3, 6), "Sai hóa đơn")));
        s.Db.ChangeTracker.Clear();

        await s.Handovers.UndoAsync(h.Approver, made.Id, "Nghiệm thu lại");
        var p = Assert.Single(await s.Construction.ProjectsAsync(h.Auditor));
        Assert.Equal((0m, 900_000_000m), (p.HandedOver, p.Remaining.Building));
        Assert.Equal(0m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["2111"], D(3, 31)));
        await s.Engine.ReverseAsync(h.Approver, cost, D(3, 6), "Sai hóa đơn");
        Assert.Equal(400_000_000m, Assert.Single(await s.Construction.ProjectsAsync(h.Auditor)).Remaining.Total);
    }

    [Fact]
    public async Task Preview_RefusesLaterCosts_WrongAccounts_AndTablesAreImmutable()
    {
        var (h, s, project) = await SetupAsync(); using var _ = h; using var __ = s;
        async Task<IReadOnlyList<string>> Problems(DateOnly date, string account, ConstructionCostKind kind, decimal amount) => (await s.Handovers.PreviewAsync(h.Preparer, project, Input(h, date, ("Tài sản", account, [new(kind, amount)])))).Problems;
        Assert.NotEmpty(await Problems(D(2, 5), "2112", ConstructionCostKind.EquipmentToInstall, 1));     // chi phí phát sinh sau ngày bàn giao
        Assert.NotEmpty(await Problems(D(3, 5), "2412", ConstructionCostKind.Building, 1));               // tài khoản nhận lại là tài khoản xây dựng cơ bản
        Assert.NotEmpty(await Problems(D(3, 5), "AR", ConstructionCostKind.Building, 1));
        Assert.Empty(await Problems(D(3, 5), "2111", ConstructionCostKind.Building, 1));
        var made = await MakeAsync(h, s, project, Input(h, D(3, 5), ("Nhà", "2111", [new(ConstructionCostKind.Building, 1_000_000)])));
        foreach (var sql in new[] { "UPDATE construction_handovers SET work_item = 'x'", "DELETE FROM construction_handover_lines" })
            Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync(sql))).ToString());
        await s.Handovers.UndoAsync(h.Preparer, made.Id, "Lập nhầm");
        Assert.Equal("Cancelled", Assert.Single(await s.Handovers.ListAsync(h.Auditor, project)).VoucherStatus);
        Assert.Equal(1_300_000_000m, Assert.Single(await s.Construction.ProjectsAsync(h.Auditor)).Remaining.Total);
    }

    /// <summary>Hạ về trước đợt này rồi nâng lại: dữ liệu cũ còn nguyên, trên cả SQLite và PostgreSQL.</summary>
    [Fact]
    public async Task Migration_DownAndUpAgain_KeepsOldData()
    {
        var (h, s, _) = await SetupAsync(); using var _h = h; using var _s = s;
        var lines = await s.Db.JournalLines.CountAsync();
        var all = s.Db.Database.GetMigrations().ToList();
        var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(s.Db);
        await migrator.MigrateAsync(all[all.FindIndex(m => m.EndsWith("_Phase55NativePayroll", StringComparison.Ordinal)) - 1]);
        Assert.Equal((lines, 3), (await s.Db.JournalLines.CountAsync(), await s.Db.ConstructionCosts.CountAsync()));
        await Assert.ThrowsAnyAsync<Exception>(() => s.Db.ConstructionHandovers.CountAsync());
        Hak.Data.HakDb.Migrate(s.Db);
        Assert.Empty(await s.Db.Database.GetPendingMigrationsAsync());
        Assert.Equal((0, 0), (await s.Db.ConstructionHandovers.CountAsync(), await s.Db.InternalPayrollRuns.CountAsync()));
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("DELETE FROM journal_lines"))).ToString());
    }
}
