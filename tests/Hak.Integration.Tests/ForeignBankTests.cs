using Hak.Application.Accounting;
using Hak.Application.Advances;
using Hak.Application.Banking;
using Hak.Domain.Banking;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;
using static Hak.Integration.Tests.Phase2Fixture;

namespace Hak.Integration.Tests;

/// <summary>Sao kê, lệnh chi, kiểm kê quỹ bằng ngoại tệ và khớp nhiều dòng với nhiều dòng.</summary>
public class ForeignBankTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static async Task PostAsync(TestHost h, Scope s, Guid id) { await s.Engine.SubmitAsync(h.Preparer, id); await s.Engine.ApproveAsync(h.Approver, id); await s.Engine.PostAsync(h.Approver, id); }

    private static async Task<(TestHost, Scope)> SetupAsync()
    {
        var h = await TestHost.CreateAsync(); var s = h.NewScope();
        await ConfigureAsync(h, s);
        h.Acc["GAIN"] = (await s.Setup.CreateAccountAsync(h.Admin, "GAIN", "Lãi tỷ giá (thử)")).Id;
        h.Acc["LOSS"] = (await s.Setup.CreateAccountAsync(h.Admin, "LOSS", "Lỗ tỷ giá (thử)")).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "FX_REALIZED_GAIN", "GAIN"); await s.Rules.SetRoleMappingAsync(h.Admin, "FX_REALIZED_LOSS", "LOSS");
        return (h, s);
    }

    /// <summary>Tiền vào tài khoản USD với một tỷ giá.</summary>
    private static async Task<Guid> InAsync(TestHost h, Scope s, string cash, decimal usd, decimal rate, DateOnly date, string text = "Vốn góp USD")
    {
        var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, date, date, text, [new(h.Acc[cash], Side.Debit, usd * rate, null, "USD", usd, rate, text), new(h.Acc["EQUITY"], Side.Credit, usd * rate)]));
        return LineOf(s, v.Id, h.Acc[cash]);
    }
    private static StatementInput Usd(TestHost h, decimal opening, string source, params StatementLineInput[] lines) => new(h.Acc["BANK2"], D(3, 1), D(3, 31), opening, opening + lines.Sum(l => l.Amount), "usd.csv", source, lines, "usd");

    [Fact]
    public async Task UsdStatement_MatchesForeignAmounts_AndReportsInUsd()
    {
        var (h, s) = await SetupAsync(); using var _h = h; using var _s = s;
        await InAsync(h, s, "BANK2", 1_000.5m, 25_000, D(3, 2), "Tiền về REF001");
        await InAsync(h, s, "BANK2", 200, 26_000, D(3, 5));
        Assert.Equal(ErrorCodes.AmountPrecision, await CodeOf(() => s.BankRecon.ImportAsync(h.Approver, Usd(h, 0, "x", new StatementLineInput(D(3, 2), 1.001m, "A", "a")))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.BankRecon.ImportAsync(h.Approver, Usd(h, 0, "x", new StatementLineInput(D(3, 2), 1, "A", "a")) with { Currency = "XXX" })));
        var st = await s.BankRecon.ImportAsync(h.Approver, Usd(h, 0, "f1", new(D(3, 2), 1_000.5m, "REF001", "KH chuyen"), new(D(3, 5), 200, "REF002", "KH chuyen"), new(D(3, 9), -15, "REF003", "phi dich vu")));
        Assert.Equal("USD", st.Currency);
        var auto = await s.BankRecon.AutoMatchAsync(h.Approver, st.Id);
        Assert.Equal((1, 1, 1), (auto.Matched, auto.Pending, auto.Unmatched));

        var r = await s.BankRecon.ReportAsync(h.Auditor, h.Acc["BANK2"], D(3, 31));
        Assert.Equal(("USD", 1_200.5m, 30_212_500m, 1_185.5m, 0m), (r.Currency, r.BookBalance, r.FunctionalBookBalance, r.StatementBalance, r.UnexplainedDifference));
        Assert.Equal(200m, Assert.Single(r.StatementOnly, l => l.Status == StatementLineStatus.PendingConfirmation).Candidates[0].Amount);

        // Phí ngân hàng: tiền ra ghi theo bình quân 30.212.500 / 1.200,5; tiền vào phải nhập tỷ giá.
        var vouchers = new StatementVoucherService(s.Db, s.Engine, s.Audit);
        var both = h.Preparer with { Permissions = h.Approver.Permissions.Concat(h.Preparer.Permissions).ToHashSet() };
        var fee = await vouchers.CreateDraftAsync(both, st.Lines.Single(l => l.Amount == -15).Id, h.Acc["EXP"], null, null);
        var bank = fee.Lines.Single(l => l.AccountId == h.Acc["BANK2"]);
        Assert.Equal((Side.Credit, 377_499m, "USD", 15m), (bank.Side, bank.Amount, bank.ForeignCurrency, bank.ForeignAmount));
        await PostAsync(h, s, fee.Id);
        Assert.Equal((2, 0), (await s.BankRecon.AutoMatchAsync(h.Approver, st.Id)) is var again ? (again.Matched + again.Pending, again.Unmatched) : default);
        var st2 = await s.BankRecon.ImportAsync(h.Approver, Usd(h, 1_185.5m, "f2", new StatementLineInput(D(4, 2), 10, "REF010", "lai")) with { FromDate = D(4, 1), ToDate = D(4, 30) });
        Assert.Equal(ErrorCodes.AmountNotPositive, await CodeOf(() => vouchers.CreateDraftAsync(both, st2.Lines[0].Id, h.Acc["REV"], null, null)));
        var income = await vouchers.CreateDraftAsync(both, st2.Lines[0].Id, h.Acc["REV"], null, null, 25_500);
        Assert.Equal(255_000m, income.Lines.Single(l => l.AccountId == h.Acc["REV"]).Amount);
    }

    [Fact]
    public async Task ManualMatch_GroupsOneToMany_AndManyToOne_AndUndoesTheWholeGroup()
    {
        var (h, s) = await SetupAsync(); using var _h = h; using var _s = s;
        await PostDocAsync(h, s, Receipt(h, 50_000_000, D(3, 1), main: "BANK"));
        // Hai lệnh chi, ngân hàng gộp thành một dòng sao kê.
        var books = new List<Guid>();
        foreach (var amount in new[] { 3_000_000m, 4_000_000m })
        {
            var po = await s.PaymentOrders.CreateAsync(h.Preparer, new(h.Acc["BANK"], h.Partner["NCC01"], amount, D(3, 5), "Trả trước", "1", "NH A"));
            await s.PaymentOrders.ApproveAsync(h.Approver, po.Id); await s.PaymentOrders.MarkSentAsync(h.Preparer, po.Id);
            var (_, v) = await s.PaymentOrders.MarkExecutedAsync(h.Preparer, po.Id, D(3, 6), "LO" + amount);
            await PostAsync(h, s, v.Id);
            books.Add(LineOf(s, v.Id, h.Acc["BANK"]));
        }
        var receipt = await s.Db.JournalLines.Where(l => l.AccountId == h.Acc["BANK"] && l.Side == Side.Debit).Select(l => l.Id).SingleAsync();
        var st = await s.BankRecon.ImportAsync(h.Approver, new StatementInput(h.Acc["BANK"], D(3, 1), D(3, 31), 0, 43_000_000, "a.csv", "g",
            [new(D(3, 1), 20_000_000, "A1", "dot 1"), new(D(3, 7), 30_000_000, "A2", "dot 2"), new(D(3, 6), -7_000_000, "A3", "chi lo")]));
        Guid L(string r) => st.Lines.Single(l => l.BankReference == r).Id;
        Assert.Equal(ErrorCodes.MatchInvalid, await CodeOf(() => s.BankRecon.ConfirmAsync(h.Approver, [L("A3")], [books[0]])));
        Assert.Equal(ErrorCodes.MatchInvalid, await CodeOf(() => s.BankRecon.ConfirmAsync(h.Approver, [L("A3")], [books[0], receipt])));
        var one = await s.BankRecon.ConfirmAsync(h.Approver, [L("A3")], books);
        Assert.Equal(2, one.Count);
        Assert.NotNull(one[0].MatchGroupId);
        Assert.All(await s.Db.PaymentOrders.AsNoTracking().ToListAsync(), p => Assert.Equal(PaymentOrderStatus.Reconciled, p.Status));
        Assert.Equal(ErrorCodes.MatchInvalid, await CodeOf(() => s.BankRecon.ConfirmAsync(h.Approver, [L("A3")], books)));
        await s.BankRecon.ConfirmAsync(h.Approver, [L("A1"), L("A2")], [receipt]);

        var full = await s.BankRecon.ReportAsync(h.Auditor, h.Acc["BANK"], D(3, 31));
        Assert.Equal((0, 0, 0m), (full.StatementOnly.Count, full.BookOnly.Count, full.UnexplainedDifference));
        // Tại 05/03 đợt 2 chưa về: cả nhóm chưa được coi là khớp, và số dư vẫn giải thích được.
        var early = await s.BankRecon.ReportAsync(h.Auditor, h.Acc["BANK"], D(3, 5));
        Assert.Equal((1, 1, 0m), (early.StatementOnly.Count, early.BookOnly.Count, early.UnexplainedDifference));

        await s.BankRecon.UnmatchAsync(h.Approver, one[1].Id, "Ghép nhầm");
        Assert.All(await s.Db.PaymentOrders.AsNoTracking().ToListAsync(), p => Assert.Equal(PaymentOrderStatus.Posted, p.Status));
        Assert.Equal(2, await s.Db.ReconciliationMatches.CountAsync(m => m.VoidedAt == null));
        await s.BankRecon.ConfirmAsync(h.Approver, [L("A3")], books);   // khớp lại được
    }

    [Fact]
    public async Task UsdPaymentOrder_SettlesTheInvoice_AtBookValue_AfterRevaluation()
    {
        var (h, s) = await SetupAsync(); using var _h = h; using var _s = s;
        await InAsync(h, s, "BANK2", 1_000, 25_000, D(3, 1));
        var inv = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 2), D(3, 2), "Mua dịch vụ", [new(h.Acc["EXP"], Side.Debit, 15_300_000), new(h.Acc["AP"], Side.Credit, 15_300_000, h.Partner["NCC01"], "USD", 600, 25_500)]));
        var debt = LineOf(s, inv.Id, h.Acc["AP"]);
        PaymentOrderInput Order(decimal amount, string? currency) => new(h.Acc["BANK2"], h.Partner["NCC01"], amount, D(3, 5), "Trả NCC", "1", "NH A", debt, Currency: currency);
        Assert.Equal(ErrorCodes.SettlementMismatch, await CodeOf(() => s.PaymentOrders.CreateAsync(h.Preparer, Order(600, null))));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.PaymentOrders.CreateAsync(h.Preparer, Order(600.01m, "USD"))));
        Assert.Equal(ErrorCodes.AmountPrecision, await CodeOf(() => s.PaymentOrders.CreateAsync(h.Preparer, Order(1.001m, "USD"))));
        // Đánh giá lại cuối tháng mở khoản nợ ở dòng mới; lệnh lập theo dòng gốc hay dòng mới đều tính chung một khoản nợ.
        h.Acc["FXDIFF"] = (await s.Setup.CreateAccountAsync(h.Admin, "FXDIFF", "Chênh lệch đánh giá lại (thử)")).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "FX_REVALUATION", "FXDIFF");
        await s.Fx.RevalueAsync(h.Approver, D(3, 31), [new("USD", 25_000, 25_800)], "NH thử");
        var now = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], null, D(3, 31))).JournalLineId;
        Assert.NotEqual(debt, now);
        var po = await s.PaymentOrders.CreateAsync(h.Preparer, Order(400, "USD") with { SettleJournalLineId = now });
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.PaymentOrders.CreateAsync(h.Preparer, Order(201, "USD"))));   // lệnh trước đang giữ 400
        await s.PaymentOrders.ApproveAsync(h.Approver, po.Id); await s.PaymentOrders.MarkSentAsync(h.Preparer, po.Id);
        var (_, v) = await s.PaymentOrders.MarkExecutedAsync(h.Preparer, po.Id, D(4, 6), "FT1");
        Assert.Equal((10_320_000m, 10_000_000m), (v.Lines.Single(l => l.AccountId == h.Acc["AP"]).Amount, v.Lines.Single(l => l.AccountId == h.Acc["BANK2"]).Amount));
        await PostAsync(h, s, v.Id);
        Assert.Equal(-320_000m, await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["GAIN"], D(4, 30)));
        var left = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], null, D(4, 30)));
        Assert.Equal((200m, 5_160_000m), (left.OpenForeign, left.Open));
        Assert.Equal(PaymentOrderStatus.Posted, (await s.Db.PaymentOrders.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task UsdCashCount_ComparesUsd_ShortageAtAverageRate_SurplusAtEnteredRate()
    {
        var (h, s) = await SetupAsync(); using var _h = h; using var _s = s;
        foreach (var (role, acc) in new[] { (CashCountService.ShortageRole, "EXP"), (CashCountService.SurplusRole, "REV") }) await s.Rules.SetRoleMappingAsync(h.Admin, role, acc);
        await InAsync(h, s, "CASH", 100, 25_000, D(3, 1)); await InAsync(h, s, "CASH", 200, 25_100, D(3, 2));
        await PostDocAsync(h, s, Receipt(h, 7_000_000, D(3, 3)));                                        // quỹ có cả tiền đồng
        var counts = new CashCountService(s.Db, s.Engine, s.Ledger, s.Audit, h.Clock);
        var c = await counts.CreateAsync(h.Preparer, new(h.Acc["CASH"], D(3, 31), [new(100, 2), new(50, 1), new(0.5m, 4)], Currency: "USD"));
        c = await counts.ConfirmAsync(h.Approver, c.Id);
        Assert.Equal(("USD", 252m, 300m, 7_520_000m, -48m), (c.Currency, c.CountedTotal, c.BookBalance, c.BookValue, c.Difference));
        var v = await counts.CreateAdjustmentVoucherAsync(h.Preparer, c.Id, D(3, 31));
        var cash = v.Lines.Single(l => l.AccountId == h.Acc["CASH"]);
        Assert.Equal((Side.Credit, 1_203_200m, 48m), (cash.Side, cash.Amount, cash.ForeignAmount));       // 7.520.000 × 48 / 300
        await PostAsync(h, s, v.Id);
        var d = await counts.CreateAsync(h.Preparer, new(h.Acc["CASH"], D(3, 31), [new(100_000, 70)]));
        Assert.Equal((7_000_000m, 0m), await counts.ConfirmAsync(h.Approver, d.Id) is var vnd ? (vnd.BookBalance, vnd.Difference) : default);
        var over = await counts.ConfirmAsync(h.Approver, (await counts.CreateAsync(h.Preparer, new(h.Acc["CASH"], D(3, 31), [new(1, 260)], Currency: "USD"))).Id);
        Assert.Equal(ErrorCodes.AmountNotPositive, await CodeOf(() => counts.CreateAdjustmentVoucherAsync(h.Preparer, over.Id, D(3, 31))));
        Assert.Equal(204_000m, (await counts.CreateAdjustmentVoucherAsync(h.Preparer, over.Id, D(3, 31), 25_500)).Lines.Single(l => l.AccountId == h.Acc["CASH"]).Amount);
    }

    /// <summary>Hạ rồi nâng lại phiên bản dữ liệu: khớp nhóm được bỏ (bản cũ không có), khớp lại được sau khi nâng; bảng mới bất biến ở cả hai loại cơ sở dữ liệu.</summary>
    [Fact]
    public async Task StockControls_Migration_DownAndUp_KeepsOldData_AndTriggersHold()
    {
        var (h, s) = await SetupAsync(); using var _h = h; using var _s = s;
        await PostDocAsync(h, s, Receipt(h, 50_000_000, D(3, 1), main: "BANK"));
        var receipt = await s.Db.JournalLines.Where(l => l.AccountId == h.Acc["BANK"] && l.Side == Side.Debit).Select(l => l.Id).SingleAsync();
        var st = await s.BankRecon.ImportAsync(h.Approver, new StatementInput(h.Acc["BANK"], D(3, 1), D(3, 31), 0, 50_000_000, "a.csv", "g",
            [new(D(3, 1), 20_000_000, "A1", "dot 1"), new(D(3, 7), 30_000_000, "A2", "dot 2")]));
        var ids = st.Lines.Select(l => l.Id).ToList();
        await s.BankRecon.ConfirmAsync(h.Approver, ids, [receipt]);
        await new Hak.Application.Trade.AllowanceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).AddPolicyAsync(h.Preparer, new(D(1, 1), [new(6, 30)], "QC"));
        var wh = await s.Stock.CreateWarehouseAsync(h.Admin, "KM", "Kho hạ bản");
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh.Id, Hak.Domain.Inventory.CostingMethod.Fifo, D(1, 1), "QĐ");
        var item = await s.Stock.CreateItemAsync(h.Admin, "HM", "Hàng", "kg", "EXP");
        var counts = new Hak.Application.Inventory.InventoryCountService(s.Db, s.Stock, s.Audit, h.Clock);
        var count = await counts.CreateAsync(h.Preparer, new(wh.Id, D(3, 31), [new(item.Id, 2)], [new("A", null, "Trưởng ban"), new("B", null, null)]));
        await counts.ConfirmAsync(h.Approver, count.Id, count.RowVersion);
        foreach (var sql in new[] { "UPDATE allowance_policies SET basis = 'x'", "DELETE FROM allowance_policies", "UPDATE inventory_counts SET note = 'x'", "DELETE FROM inventory_counts", "UPDATE inventory_count_lines SET counted_quantity = 1", "DELETE FROM inventory_count_lines", "UPDATE reconciliation_matches SET match_group_id = NULL" })
            Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync(sql))).ToString());

        s.Db.ChangeTracker.Clear();
        var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(s.Db);
        await migrator.MigrateAsync(s.Db.Database.GetMigrations().Single(m => m.EndsWith("_Phase54Consignment", StringComparison.Ordinal)));
        Hak.Data.HakDb.Migrate(s.Db);
        Assert.Empty(await s.Db.Database.GetPendingMigrationsAsync());
        Assert.Equal((0, 0, 2), (await s.Db.AllowancePolicies.CountAsync(), await s.Db.InventoryCounts.CountAsync(), await s.Db.ReconciliationMatches.CountAsync(m => m.VoidedAt != null)));
        Assert.All(await s.Db.BankStatementLines.AsNoTracking().ToListAsync(), l => Assert.Equal(StatementLineStatus.Unmatched, l.Status));
        Assert.Equal(2, (await s.BankRecon.ConfirmAsync(h.Approver, ids, [receipt])).Count);
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("DELETE FROM reconciliation_matches"))).ToString());
    }
}
