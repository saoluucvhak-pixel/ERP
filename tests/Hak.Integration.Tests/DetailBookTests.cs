using Hak.Application.Accounting;
using Hak.Application.Books;
using Hak.Domain.Books;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Sổ chi tiết theo mẫu S36, S51, S52, S61, S62, S63 của Phụ lục III Thông tư 99/2025.</summary>
public class DetailBookTests
{
    private static DateOnly D(int month, int day) => new(2026, month, day);
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    private static async Task AccountAsync(TestHost h, Scope s, string code, string? parent = null, bool group = false) => h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, "Tài khoản " + code, parent, !group)).Id;

    /// <summary>Dòng viết gọn: "+MÃ" ghi Nợ, "-MÃ" ghi Có.</summary>
    private static Task<Voucher> PostAsync(TestHost h, Scope s, DateOnly date, params (string Account, decimal Amount)[] lines) => h.PostedAsync(s, new VoucherInput(VoucherTypes.General, date, date, $"Chứng từ {date:dd/MM}",
        lines.Select(l => new VoucherLineInput(h.Acc[l.Account[1..]], l.Account[0] == '+' ? Side.Debit : Side.Credit, l.Amount, l.Account[1..] is "AR" ? h.Partner["KH01"] : l.Account[1..] is "AP" ? h.Partner["NCC01"] : null)).ToList()));

    // ---------------------------------------------------------------- S36

    [Fact]
    public async Task CostBook_ByCounterAccount_SplitsEachDebit_AndClosesLikeTheTrialBalance()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope(); await AccountAsync(h, s, "642");
        await PostAsync(h, s, D(2, 1), ("+642", 50), ("-BANK2", 50));
        await PostAsync(h, s, D(3, 5), ("+642", 100), ("-BANK2", 70), ("-AP", 30));
        await PostAsync(h, s, D(3, 6), ("+642", 10), ("+EXP", 20), ("-BANK2", 20), ("-AP", 10));    // 10 chia theo tỷ lệ 2/3 và 1/3
        await PostAsync(h, s, D(3, 20), ("-642", 40), ("+RESULT", 40));

        var b = await new DetailBookService(s.Db).CostAsync(h.Auditor, h.Acc["642"], D(3, 1), D(3, 31), CostSplit.Auto, []);
        Assert.Equal((CostSplit.Counter, false), (b.Split, b.HasOther));
        Assert.Equal(["AP", "BANK2"], b.Columns.Select(c => c.Code));
        Assert.Equal((50m, 110m, 40m, 120m), (b.Opening.Total, b.TotalDebit.Total, b.TotalCredit.Total, b.Closing.Total));
        Assert.Null(b.Opening.Amounts); Assert.Null(b.TotalCredit.Amounts);
        Assert.Equal([30m, 70m], b.Rows[0].Amounts.Select(a => a!.Value));
        Assert.All(b.Rows, r => Assert.Equal(r.Total, r.Amounts.Sum(a => a ?? 0) + (r.Other ?? 0)));
        Assert.Equal(b.TotalDebit.Total, b.TotalDebit.Amounts!.Sum());
        var tb = (await s.Ledger.TrialBalanceAsync(h.Auditor, D(3, 1), D(3, 31))).Rows.Single(r => r.AccountCode == "642");
        Assert.Equal((tb.OpeningDebit, tb.PeriodDebit, tb.PeriodCredit, tb.ClosingDebit), (b.Opening.Total, b.TotalDebit.Total, b.TotalCredit.Total, b.Closing.Total));
    }

    [Fact]
    public async Task CostBook_ByChildAccount_KeepsBalancesPerColumn_AndMergesBeyondSeven()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope(); await AccountAsync(h, s, "627", group: true);
        for (var i = 1; i <= 8; i++) await AccountAsync(h, s, $"627{i}", "627");
        for (var i = 1; i <= 7; i++) await PostAsync(h, s, D(3, i), ($"+627{i}", i * 100), ("-BANK2", i * 100));
        var svc = new DetailBookService(s.Db);
        Task<CostBook> Book(params Guid[] columns) => svc.CostAsync(h.Auditor, h.Acc["627"], D(3, 1), D(3, 31), CostSplit.Auto, columns);
        var seven = await Book();
        Assert.Equal((CostSplit.Child, 7, false), (seven.Split, seven.Columns.Count, seven.HasOther));
        Assert.Equal([100m, 200m, 300m, 400m, 500m, 600m, 700m], seven.Closing.Amounts!);

        await PostAsync(h, s, D(3, 8), ("+6278", 50), ("-BANK2", 50));
        var eight = await Book();
        Assert.Equal((6, true, 150m), (eight.Columns.Count, eight.HasOther, eight.Closing.Other!.Value));      // 6271 và 6278 nhỏ nhất
        Assert.Equal(2_850m, eight.Closing.Total); Assert.Equal(eight.Closing.Total, eight.Closing.Amounts!.Sum() + eight.Closing.Other);
        var picked = await Book(h.Acc["6278"], h.Acc["6271"]);
        Assert.Equal(["6278", "6271"], picked.Columns.Select(c => c.Code)); Assert.Equal(2_700m, picked.Closing.Other);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CostAsync(h.Auditor, h.Acc["627"], new(2025, 12, 1), D(3, 31), CostSplit.Auto, [])));   // qua hai năm
    }

    // ---------------------------------------------------------------- S51

    [Fact]
    public async Task CapitalBook_PutsEachKindOfCapitalInItsColumn_AndKeepsARunningBalance()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        Assert.Equal(ErrorCodes.RuleRoleUnmapped, await CodeOf(() => new DetailBookService(s.Db).CapitalAsync(h.Auditor, D(3, 1), D(3, 31))));
        await AccountAsync(h, s, "411", group: true); foreach (var c in new[] { "4111", "4112", "4113", "4118" }) await AccountAsync(h, s, c, "411", c == "4111");
        await AccountAsync(h, s, "41111", "4111");
        await PostAsync(h, s, D(1, 5), ("+BANK2", 1_000), ("-41111", 1_000));
        await PostAsync(h, s, D(3, 5), ("+BANK2", 700), ("-41111", 500), ("-4112", 200));
        await PostAsync(h, s, D(3, 9), ("+4112", 50), ("-4118", 50));

        var b = await new DetailBookService(s.Db).CapitalAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal([1_000m, 0, 0, 0], b.Opening);
        Assert.Equal(4, b.Rows.Count);
        Assert.Equal([1_500m, 150m, 0, 50m], b.Closing); Assert.Equal(b.Closing, b.Rows[^1].Balance);
        Assert.Equal([0, 50m, 0, 0], b.TotalDecrease); Assert.Equal([500m, 200m, 0, 50m], b.TotalIncrease);
        Assert.Equal("411", Assert.Single(b.Accounts).Code);
    }

    // ---------------------------------------------------------------- S61

    [Fact]
    public async Task VatPayableBook_SeparatesPaymentsFromEverythingElse_AndClosesLikeTheLedger()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope(); await AccountAsync(h, s, "33311"); await AccountAsync(h, s, "SALES");
        await s.Rules.SetRoleMappingAsync(h.Admin, "VAT_OUTPUT", "33311"); await s.Rules.SetRoleMappingAsync(h.Admin, "SALES_REVENUE", "SALES");
        await PostAsync(h, s, D(2, 1), ("+BANK2", 110), ("-SALES", 100), ("-33311", 10));
        await PostAsync(h, s, D(3, 1), ("+BANK2", 550), ("-SALES", 500), ("-33311", 50));           // bán thu tiền ngay: phải nộp, không phải "đã nộp" âm
        await PostAsync(h, s, D(3, 2), ("+SALES", 100), ("+33311", 10), ("-BANK2", 110));           // trả lại tiền hàng: giảm số phải nộp
        var pay = await PostAsync(h, s, D(3, 20), ("+33311", 45), ("-BANK2", 45));
        await PostAsync(h, s, D(3, 25), ("+33311", 3), ("-REV", 3));                                 // được miễn
        await s.Engine.ReverseAsync(h.Approver, pay.Id, D(3, 28), "Nộp nhầm số"); await PostAsync(h, s, D(3, 28), ("+33311", 40), ("-BANK2", 40));

        var b = await new DetailBookService(s.Db).VatPayableAsync(h.Auditor, null, D(3, 1), D(3, 31));
        Assert.Equal((10m, 40m, 37m, 7m), (b.Opening, b.TotalPaid, b.TotalPayable, b.Closing));
        Assert.Equal([(0m, 50m), (0m, -10m), (45m, 0m), (0m, -3m)], b.Rows.Take(4).Select(r => (r.Paid, r.Payable)));
        Assert.Contains(b.Rows, r => (r.Paid, r.Payable) == (-45m, 0m));
        Assert.Equal(b.Opening + b.TotalPayable - b.TotalPaid, b.Closing);
        Assert.Equal(-await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["33311"], D(3, 31)), b.Closing);
    }

    // ---------------------------------------------------------------- S52

    [Fact]
    public async Task ConstructionBook_SplitsLedgerLinesByProject_AndNeverTouchesTheLedger()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope(); var svc = new ConstructionService(s.Db, s.Audit, h.Clock);
        await AccountAsync(h, s, "241", group: true); await AccountAsync(h, s, "2412", "241"); await AccountAsync(h, s, "211");
        var a = await svc.SaveProjectAsync(h.Preparer, null, new("NX", "Nhà xưởng", "Móng, khung", D(1, 10), null, 5_000));
        var c = await svc.SaveProjectAsync(h.Preparer, null, new("KHO", "Nhà kho"));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.SaveProjectAsync(h.Preparer, null, new("NX", "Trùng mã"))));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => svc.SaveProjectAsync(h.Auditor, null, new("Z", "Không có quyền"))));

        await PostAsync(h, s, D(2, 1), ("+2412", 300), ("-BANK2", 300));
        await PostAsync(h, s, D(4, 5), ("+2412", 1_000), ("-BANK2", 600), ("-AP", 400));
        var wrong = await PostAsync(h, s, D(5, 3), ("+2412", 80), ("-BANK2", 80));
        await PostAsync(h, s, D(5, 20), ("+211", 500), ("-2412", 500));
        var lines = await svc.CostLinesAsync(h.Auditor, D(1, 1), D(12, 31), true); Assert.Equal(4, lines.Count);
        var before = await s.Db.JournalLines.CountAsync();
        Task Set(int i, params ConstructionPart[] parts) => svc.ClassifyAsync(h.Preparer, lines[i].JournalLineId, parts);
        await Set(0, new ConstructionPart(a, ConstructionCostKind.Building, 300));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => Set(1, new ConstructionPart(a, ConstructionCostKind.Building, 999))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => Set(1, new ConstructionPart(a, ConstructionCostKind.Handover, 1_000))));
        await Set(1, new(a, ConstructionCostKind.Building, 500), new(a, ConstructionCostKind.EquipmentToInstall, 200), new(a, ConstructionCostKind.Tools, 100), new(c, ConstructionCostKind.Other, 200));
        await Set(2, new ConstructionPart(a, ConstructionCostKind.Other, 80));
        await Set(3, new ConstructionPart(a, ConstructionCostKind.Handover, 500));
        await s.Engine.ReverseAsync(h.Approver, wrong.Id, D(5, 25), "Ghi nhầm");                       // chứng từ đảo theo phân loại của chứng từ gốc
        Assert.Equal(before + 2, await s.Db.JournalLines.CountAsync());

        var b = await svc.BookAsync(h.Auditor, a, D(5, 1), D(5, 31));
        Assert.Equal((800m, 300m, 1_100m, 0m), (b.OpeningCost.Building, b.OpeningCost.Total - b.OpeningCost.Building, b.OpeningCost.Total, b.OpeningHandedOver));
        Assert.Equal([(80m, 0m), (0m, 500m), (-80m, 0m)], b.Rows.Select(r => (r.Cost.Total, r.HandedOver)));
        Assert.Equal((0m, 500m), (b.Period.Total, b.PeriodHandedOver));
        Assert.Equal((D(4, 1), 800m, 1_100m, 1_100m, 500m, 0), (b.QuarterStart, b.Quarter.Total, b.Year.Total, b.SinceStart.Total, b.SinceStartHandedOver, b.Unassigned));
        var projects = await svc.ProjectsAsync(h.Auditor);
        Assert.Equal([("KHO", 200m, 0m), ("NX", 1_100m, 500m)], projects.Select(p => (p.Code, p.Spent, p.HandedOver)));
        // Dư của mọi công trình bằng số dư tài khoản 241 khi mọi dòng đã phân loại.
        Assert.Equal(await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["2412"], D(12, 31)), projects.Sum(p => p.Spent - p.HandedOver));

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.DeleteProjectAsync(h.Preparer, c, projects[0].RowVersion)));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => svc.SaveProjectAsync(h.Preparer, c, new("KHO", "Nhà kho 2", RowVersion: 9))));
        await Set(1); Assert.Equal(1, (await svc.BookAsync(h.Auditor, a, D(5, 1), D(5, 31))).Unassigned);
    }

    // ---------------------------------------------------------------- S62, S63

    [Fact]
    public async Task VatRelief_TracksGrantedAndSettled_NeverMoreSettledThanGranted_AndComparesWithTheLedger()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope(); var svc = new VatReliefService(s.Db, s.Audit, h.Clock);
        await AccountAsync(h, s, "133"); await s.Rules.SetRoleMappingAsync(h.Admin, "VAT_INPUT", "133");
        VatReliefInput In(bool settled, decimal amount, DateOnly date) => new(VatReliefKind.Refund, settled, amount, date, "QĐ-1", date, settled ? "Nhận tiền hoàn" : "Quyết định hoàn thuế");
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => svc.AddAsync(h.Auditor, In(false, 100, D(2, 1)))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.AddAsync(h.Admin, In(true, 100, D(2, 1)))));
        var granted = await svc.AddAsync(h.Admin, In(false, 100, D(2, 1)));
        var paid = await svc.AddAsync(h.Admin, In(true, 60, D(3, 10)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.AddAsync(h.Admin, In(true, 41, D(3, 11)))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.AddAsync(h.Admin, In(true, 10, D(1, 5)))));     // trước ngày có quyết định
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.VoidAsync(h.Admin, granted, "Hủy quyết định đã nhận tiền")));

        await PostAsync(h, s, D(3, 1), ("+EXP", 500), ("+133", 50), ("-BANK2", 550));          // mua hàng có thuế: không phải tiền hoàn
        await PostAsync(h, s, D(3, 10), ("+BANK2", 60), ("-133", 60));
        var b = await svc.BookAsync(h.Auditor, VatReliefKind.Refund, D(3, 1), D(3, 31));
        Assert.Equal((100m, 0m, 60m, 40m, 60m), (b.Opening, b.TotalGranted, b.TotalSettled, b.Closing, b.LedgerRefund!.Value));
        Assert.Empty((await svc.BookAsync(h.Auditor, VatReliefKind.Exemption, D(1, 1), D(12, 31))).Rows);

        await svc.VoidAsync(h.Admin, paid, "Ghi nhầm ngày");
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.VoidAsync(h.Admin, paid, "Hủy lần hai")));
        Assert.Equal((100m, 0), ((await svc.BookAsync(h.Auditor, VatReliefKind.Refund, D(3, 1), D(3, 31))) is var after ? after.Closing : 0, after.Rows.Count));
        // Tầng cơ sở dữ liệu: không sửa số, không xóa.
        await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => s.Db.Database.ExecuteSqlRawAsync("UPDATE vat_relief_entries SET amount = 1"));
        await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => s.Db.Database.ExecuteSqlRawAsync("DELETE FROM vat_relief_entries"));
    }
}
