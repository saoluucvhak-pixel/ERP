using Hak.Application.Accounting;
using Hak.Application.Advances;
using Hak.Application.Payroll;
using Hak.Application.Production;
using Hak.Application.Rules;
using Hak.Application.Security;
using Hak.Application.Tax;
using Hak.Domain.Advances;
using Hak.Domain.Books;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Payroll;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Khấu trừ theo từng người, tách chi phí lương sản xuất, và bảng lương lập trên HAK. Tỷ lệ, mức trần là số thử.</summary>
public partial class PayrollTests
{
    private static DateOnly M(int m, int d) => new(2026, m, d);

    private static async Task AccountsAsync(TestHost h, Scope s, params (string Code, string? Role)[] list)
    {
        foreach (var (code, role) in list)
        {
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, "TK " + code)).Id;
            if (role is not null) await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        }
    }

    /// <summary>Tài khoản tạm ứng theo từng người, dùng làm tài khoản khấu trừ lương.</summary>
    private static async Task AdvanceAccountAsync(TestHost h, Scope s)
    {
        h.Acc["ADV"] = (await s.Setup.CreateAccountAsync(h.Admin, "ADV", "Tạm ứng (thử)", null, true, true, BalanceDisplay.GrossByPartner, OpenItemNature.Receivable)).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "ADVANCE", "ADV");
        await s.Rules.SetRoleMappingAsync(h.Admin, "PAYROLL_OTHER_DEDUCTION", "ADV");
        await s.Rules.EnableCashDefaultsAsync(h.Admin);   // chi tạm ứng là phiếu chi theo định khoản mặc định
    }

    private static async Task<(AdvanceService Service, Guid Id, string Number)> PaidAdvanceAsync(TestHost h, Scope s, string who, decimal amount)
    {
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, M(3, 1), M(3, 1), "Góp vốn", [new(h.Acc["CASH"], Side.Debit, 100_000_000), new(h.Acc["EQUITY"], Side.Credit, 100_000_000)]));
        var adv = s.Advances;
        var a = await adv.CreateAsync(h.Preparer, new(h.Partner[who], "Công tác", amount, M(3, 5), M(3, 20)));
        await adv.DecideAsync(h.Approver, a.Id, true, null);
        await PostAsync(h, s, (await adv.CreatePaymentVoucherAsync(h.Preparer, a.Id, h.Acc["CASH"], M(3, 6))).Id);
        return (adv, a.Id, a.Number);
    }

    private static System.Text.Json.Nodes.JsonObject With(System.Text.Json.Nodes.JsonObject e, string net, string other, string? advance = null)
    {
        e["net"] = net; var d = e["deductions"]!.AsObject(); d["other"] = other;
        if (advance is not null) d["advance_number"] = advance;
        return e;
    }

    // ------------------------------------------------------------------ 1. khấu trừ, tách chi phí

    [Fact]
    public async Task OtherDeduction_OnAnAdvanceAccount_IsCreditedPerEmployee_AndClearsTheAdvance()
    {
        using var h = await HostAsync(); using var s = h.NewScope();
        await AdvanceAccountAsync(h, s);
        var (adv, id, number) = await PaidAdvanceAsync(h, s, "NV01", 3_000_000);
        var e = March(); With(e[0], "5250000", "3500000", number); With(e[1], "16400000", "500000");
        var r = await s.Payroll.ProcessAsync(h.Preparer, Package(h, "PKG-ADV-0001", "1", e), commit: true);
        Assert.Equal("CREATED", r.Outcome);
        await PostAsync(h, s, r.VoucherId!.Value);                                                     // trước đây bị chặn vì dòng gộp không có đối tượng

        var credits = await (from l in s.Db.JournalLines join x in s.Db.JournalEntries on l.JournalEntryId equals x.Id where x.VoucherId == r.VoucherId && l.AccountId == h.Acc["ADV"] orderby l.LineNo select new { l.PartnerId, l.Side, l.Amount }).ToListAsync();
        Assert.Equal([(h.Partner["NV01"], 3_000_000m), (h.Partner["NV01"], 500_000m), (h.Partner["NV02"], 500_000m)], credits.Select(c => (c.PartnerId!.Value, c.Amount)));
        Assert.All(credits, c => Assert.Equal(Side.Credit, c.Side));
        Assert.Equal(-1_000_000m, await BalanceAsync(s, h.Acc["ADV"]));                                 // phần trừ vượt tạm ứng còn đứng tên từng người
        Assert.DoesNotContain(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["ADV"], null, M(3, 31)), o => o.Side == Side.Debit && o.Open > 0);
        var view = (await adv.ListAsync(h.Auditor, M(3, 31))).Single(a => a.Id == id);
        Assert.Equal((AdvanceStatus.Settled, 0m), (view.Status, view.Outstanding));

        // Khoản của người khác hoặc đã trừ hết thì từ chối, không ghi gì.
        await s.Engine.ReverseAsync(h.Approver, r.VoucherId.Value, M(3, 31), "Lập lại");
        Assert.Equal((AdvanceStatus.Paid, 3_000_000m), (await adv.ListAsync(h.Auditor, M(3, 31))).Where(a => a.Id == id).Select(a => (a.Status, a.Outstanding)).Single());   // đảo lương thì tạm ứng mở lại
        var again = March(); With(again[1], "16400000", "500000", number);
        var bad = await s.Payroll.ProcessAsync(h.Preparer, Package(h, "PKG-ADV-0002", "2", again), commit: true);
        Assert.NotEqual("CREATED", bad.Outcome); Assert.Contains(bad.Errors, x => x.Message.Contains(number));
    }

    [Fact]
    public async Task OtherDeduction_OnAPlainAccount_StaysOneLine_UnlessTheCompanyChoosesPerEmployee()
    {
        using var h = await HostAsync(); using var s = h.NewScope();
        await AccountsAsync(h, s, ("DED", "PAYROLL_OTHER_DEDUCTION"));
        var e = March(); With(e[0], "8650000", "100000"); With(e[1], "16700000", "200000");
        var body = Package(h, "PKG-DED-0001", "1", e);
        async Task<List<decimal>> Lines() => (await s.Payroll.ProcessAsync(h.Preparer, body, commit: false)).PreviewLines.Where(l => l.AccountId == h.Acc["DED"]).Select(l => l.Amount).ToList();
        Assert.Equal([300_000m], await Lines());
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.NativePayroll.SetDeductionPerEmployeeAsync(h.Preparer, true)));
        await s.NativePayroll.SetDeductionPerEmployeeAsync(h.Admin, true);
        Assert.Equal([100_000m, 200_000m], await Lines());
    }

    [Fact]
    public async Task ProductionWages_SplitIntoDirectOverheadAndConstruction_AndOldPackagesKeepWorking()
    {
        using var h = await HostAsync(); using var s = h.NewScope();
        await AccountsAsync(h, s, ("622", "PAYROLL_EXPENSE_DIRECT_LABOR"), ("6271", "PAYROLL_EXPENSE_FACTORY_OVERHEAD"), ("154", null));
        h.Acc["241"] = (await s.Setup.CreateAccountAsync(h.Admin, "241", "XDCB", isPostable: false)).Id;
        h.Acc["2412"] = (await s.Setup.CreateAccountAsync(h.Admin, "2412", "XDCB dở dang", "241")).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "PAYROLL_EXPENSE_CONSTRUCTION", "2412");
        foreach (var n in new[] { "NV03", "NV04" }) h.Partner[n] = (await s.Setup.CreatePartnerAsync(h.Admin, n, "Nhân viên " + n, PartnerRoles.Employee)).Id;
        var project = await s.Construction.SaveProjectAsync(h.Preparer, null, new("NX", "Nhà xưởng"));
        System.Text.Json.Nodes.JsonObject E(string code, string group) => Employee(code, group, "10000000", "800000", "150000", "100000", "200000", "8750000", "1750000", "300000", "100000", "200000");
        var site = E("NV04", "CONSTRUCTION"); site["construction_project_code"] = "NX";
        var r = await s.Payroll.ProcessAsync(h.Preparer, Package(h, "PKG-GRP-0001", "1", E("NV01", "PRODUCTION"), E("NV02", "DIRECT_LABOR"), E("NV03", "FACTORY_OVERHEAD"), site), commit: true);
        Assert.Equal("CREATED", r.Outcome);
        await PostAsync(h, s, r.VoucherId!.Value);
        foreach (var a in new[] { "SAL_PROD", "622", "6271", "2412" }) Assert.Equal(12_350_000m, await BalanceAsync(s, h.Acc[a]));
        // Lương ban quản lý công trình vào sổ S52 của đúng công trình ngay khi ghi sổ.
        var p = Assert.Single(await s.Construction.ProjectsAsync(h.Auditor));
        Assert.Equal((project, 12_350_000m, 12_350_000m), (p.Id, p.Spent, p.Remaining.Other));
        Assert.Empty(await s.Construction.CostLinesAsync(h.Auditor, M(1, 1), M(12, 31), true));

        var wrong = E("NV01", "ADMIN"); wrong["construction_project_code"] = "NX";
        Assert.NotEqual("VALID", (await s.Payroll.ProcessAsync(h.Preparer, Package(h, "PKG-GRP-0002", "2", wrong), commit: false)).Outcome);
    }

    [Fact]
    public async Task CostObjectOnALine_BooksToItsWorkInProgress_OrThroughTheMappedCollectionAccount()
    {
        using var h = await HostAsync(); using var s = h.NewScope();
        await AccountsAsync(h, s, ("622", "PAYROLL_EXPENSE_DIRECT_LABOR"), ("6271", "PAYROLL_EXPENSE_FACTORY_OVERHEAD"), ("154", null), ("155", null));
        var item = await s.Stock.CreateItemAsync(h.Preparer, "TP", "Thành phẩm", "cái", "155");
        var o = await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Preparer, new("DT1", "Đối tượng 1", item.Id, h.Acc["154"], 0));
        var line = Employee("NV01", "DIRECT_LABOR", "10000000", "0", "0", "0", "0", "10000000", "0", "0", "0", "0"); line["cost_object_code"] = "DT1";
        async Task<Guid> Debit() => (await s.Payroll.ProcessAsync(h.Preparer, Package(h, "PKG-OBJ-0001", "1", line.DeepClone().AsObject()), commit: false)).PreviewLines.Single(l => l.Side == Side.Debit).AccountId;
        Assert.Equal(h.Acc["154"], await Debit());                                                       // không có bước chuyển chi phí: ghi thẳng dở dang của đối tượng
        await s.Closing.ActivateRuleSetAsync(h.Admin, (await s.Closing.CreateRuleSetAsync(h.Admin, "KC", M(1, 1), null, [new("Nhân công", "622", "154")])).Id);
        Assert.Equal(h.Acc["622"], await Debit());                                                       // có bước chuyển 622 sang 154: giữ 622
        line["expense_group"] = "FACTORY_OVERHEAD";                                                      // 6271 không chuyển vào 154 của đối tượng này
        var refused = await s.Payroll.ProcessAsync(h.Preparer, Package(h, "PKG-OBJ-0002", "1", line.DeepClone().AsObject()), commit: false);
        Assert.Contains(refused.Errors, e => e.Message.Contains("DT1"));
    }

    // ------------------------------------------------------------------ 2. bảng lương lập trên HAK

    private static SessionContext Wages(TestHost h) => new(h.PreparerId, h.CompanyId, h.Preparer.Permissions.Append(Permissions.SensitiveView).ToHashSet());

    private static readonly PayrollPolicyInput Rates = new(new(2026, 1, 1), 8, 1.5m, 1, 17.5m, 3, 1, 2, 46_800_000, 99_200_000, 10, 5_000_000, 20, 8, 150, 200, 300, 30, 40, 200, OvertimeExemption.Whole, "Căn cứ thử", "Căn cứ miễn thuế làm thêm giờ");

    /// <summary>NV01 lương 60 triệu, một người phụ thuộc; NV02 lương 20,8 triệu (100.000 đồng một giờ), có ăn ca miễn thuế.</summary>
    private static async Task<(TestHost H, Scope S, SessionContext Maker, PitService Pit)> NativeAsync()
    {
        var h = await HostAsync(); var s = h.NewScope();
        await AdvanceAccountAsync(h, s);
        var maker = Wages(h);
        await s.NativePayroll.AddPolicyAsync(h.Admin, Rates);
        await s.NativePayroll.AddCompensationsAsync(maker, [new(h.Partner["NV01"], M(1, 1), null, 60_000_000, 60_000_000, 0, 0, null, false, true, true, PayrollExpenseGroup.Admin),
            new(h.Partner["NV02"], M(1, 1), null, 20_800_000, 10_000_000, 0, 700_000, "Ăn giữa ca trong mức", false, true, true, PayrollExpenseGroup.Production)]);
        var pit = new PitService(s.Db, s.Audit, h.Clock);
        var tax = new SessionContext(h.PreparerId, h.CompanyId, maker.Permissions.Append(Permissions.TaxPrepare).ToHashSet());
        foreach (var who in new[] { "NV01", "NV02" }) await pit.AddProfileAsync(tax, new(h.Partner[who], M(1, 1), null, true, true, true));
        await pit.AddDependantAsync(tax, new(h.Partner["NV01"], "Người phụ thuộc thử", "Con", M(1, 1), null));
        return (h, s, maker, pit);
    }

    private static PayrollRunInput Run(TestHost h, long version, params PayrollRunLineInput[] lines) => new(M(3, 1), M(3, 31), M(3, 31), M(4, 5), "Lương tháng 3", 26, lines, version);

    [Fact]
    public async Task NativeRun_CalculatesConfirmsAndFlowsIntoTheSheetVoucherAndTaxRecords()
    {
        var (h, s, maker, pit) = await NativeAsync(); using var _ = h; using var __ = s;
        var (_, _, number) = await PaidAdvanceAsync(h, s, "NV02", 2_000_000);
        var candidates = await s.NativePayroll.CandidatesAsync(maker, M(3, 1), M(3, 31));
        var advance = Assert.Single(candidates.Single(c => c.Code == "NV02").Advances); Assert.Equal(2_000_000m, advance.Open);
        PayrollRunLineInput[] lines = [new(h.Partner["NV01"], 26), new(h.Partner["NV02"], 26, OvertimeWeekdayHours: 10, Deduction: 2_000_000, SettleJournalLineId: advance.JournalLineId)];

        foreach (var ctx in new[] { h.Preparer, h.Auditor }) Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.NativePayroll.SaveAsync(ctx, null, Run(h, 0, lines))));
        var id = await s.NativePayroll.SaveAsync(maker, null, Run(h, 0, lines));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.NativePayroll.GetAsync(h.Auditor, id)));
        var v = await s.NativePayroll.GetAsync(maker, id);
        Assert.False(v.Stale); Assert.All(v.Lines, l => Assert.Empty(l.Problems));
        var (a, b) = (v.Lines[0].Line, v.Lines[1].Line);
        Assert.Equal((3_744_000m, 600_000m, 1, 33_254_000m, 3_150_800m, 51_803_200m), (a.SocialInsurance, a.UnemploymentInsurance, a.Dependants, a.TaxableIncome, a.PersonalIncomeTax, a.Net));
        // 20,8 + 0,7 + 1,5 = 23 triệu; chịu thuế 20,8 − 1,05 − 15,5 = 4,25 triệu × 5%.
        Assert.Equal((23_000_000m, 1_500_000m, 1_050_000m, 4_250_000m, 212_500m, 19_737_500m), (b.Gross, b.OvertimeExempt, b.SocialInsurance + b.HealthInsurance + b.UnemploymentInsurance, b.TaxableIncome, b.PersonalIncomeTax, b.Net));

        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.NativePayroll.ConfirmAsync(maker, id, 99)));
        var voucher = await s.NativePayroll.ConfirmAsync(maker, id, v.Run.RowVersion);
        Assert.Equal(VoucherStatus.Draft, voucher.Status);
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(async () => { await s.Engine.SubmitAsync(maker, voucher.Id); await s.Engine.ApproveAsync(new(h.PreparerId, h.CompanyId, h.Approver.Permissions), voucher.Id); }));
        await s.Engine.ApproveAsync(h.Approver, voucher.Id); await s.Engine.PostAsync(h.Approver, voucher.Id);
        Assert.Equal(-(a.Net + b.Net), await BalanceAsync(s, h.Acc["SAL_PAY"]));
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["ADV"]));                                             // tạm ứng đã trừ hết vào lương
        Assert.Equal(2, (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["SAL_PAY"], null, M(3, 31))).Count);

        // Khoản miễn thuế tự tạo, có căn cứ, để kỳ thuế không tính vào thu nhập chịu thuế.
        var exempt = await s.Db.PitIncomeItems.OrderBy(i => i.Amount).ToListAsync();
        Assert.Equal([(700_000m, "Ăn giữa ca trong mức"), (1_500_000m, "Căn cứ miễn thuế làm thêm giờ")], exempt.Select(i => (i.Amount, i.LegalBasis!)));
        Assert.All(exempt, i => Assert.Equal((PitIncomeKind.ExemptInSheet, h.Partner["NV02"]), (i.Kind, i.EmployeeId)));
        var open = await s.Db.JournalLines.Where(l => l.AccountId == h.Acc["SAL_PAY"] && l.PartnerId == h.Partner["NV02"] && l.Side == Side.Credit).Select(l => l.Id).SingleAsync();   // bên Có là toàn bộ lương; phần khấu trừ nằm bên Nợ
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, M(4, 5), M(4, 5), "Trả lương", [new(h.Acc["SAL_PAY"], Side.Debit, b.Net, h.Partner["NV02"], SettleJournalLineId: open), new(h.Acc["BANK2"], Side.Credit, b.Net)]));
        var paid = Assert.Single((await pit.PeriodAsync(maker, M(4, 1), M(4, 30))).People);
        Assert.Equal((23_000_000m - 2_200_000m, 212_500m, 4_250_000m), (paid.Income, paid.TaxWithheld, paid.Base));
        Assert.Equal((a.Gross + b.Gross, "Posted"), ((await s.NativePayroll.RunsAsync(h.Auditor)).Single().Gross, (await s.NativePayroll.RunsAsync(h.Auditor)).Single().VoucherStatus));
        Assert.DoesNotContain(await s.Db.AuditLogs.Where(x => x.Action.StartsWith("payroll.run")).ToListAsync(), x => System.Text.Json.JsonSerializer.Serialize(x).Contains("NV0"));
        Assert.NotEqual("", number);
    }

    [Fact]
    public async Task NativeRun_BlocksStaleOrIncompleteData_AndReopensOnlyAfterTheVoucherIsDead()
    {
        var (h, s, maker, _) = await NativeAsync(); using var _h = h; using var _s = s;
        h.Partner["NV03"] = (await s.Setup.CreatePartnerAsync(h.Admin, "NV03", "Nhân viên 3", PartnerRoles.Employee)).Id;
        await s.NativePayroll.AddCompensationsAsync(maker, [new(h.Partner["NV03"], M(3, 1), null, 8_000_000, 0, 0, 0, null, false, false, false, PayrollExpenseGroup.General)]);
        var id = await s.NativePayroll.SaveAsync(maker, null, Run(h, 0, new PayrollRunLineInput(h.Partner["NV03"], 26)));
        async Task<long> Version() => (await s.NativePayroll.GetAsync(maker, id)).Run.RowVersion;
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(async () => await s.NativePayroll.ConfirmAsync(maker, id, await Version())));      // chưa có hồ sơ thuế
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(async () => await s.NativePayroll.SaveAsync(maker, id, Run(h, await Version(), new PayrollRunLineInput(h.Partner["NV03"], 26, TaxOverride: 800_000)))));   // thiếu lý do
        await s.NativePayroll.SaveAsync(maker, id, Run(h, await Version(), new PayrollRunLineInput(h.Partner["NV03"], 26, TaxOverride: 800_000, AdjustReason: "Tính tay"), new PayrollRunLineInput(h.Partner["NV01"], 26)));

        // Mức lương đổi sau khi lưu: phải lưu lại mới xác nhận được.
        await s.NativePayroll.AddCompensationsAsync(maker, [new(h.Partner["NV01"], M(3, 1), null, 50_000_000, 50_000_000, 0, 0, null, false, true, true, PayrollExpenseGroup.Admin)]);
        Assert.True((await s.NativePayroll.GetAsync(maker, id)).Stale);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(async () => await s.NativePayroll.ConfirmAsync(maker, id, await Version())));
        s.Db.ChangeTracker.Clear();
        await s.NativePayroll.SaveAsync(maker, id, Run(h, await Version(), new PayrollRunLineInput(h.Partner["NV03"], 26, TaxOverride: 800_000, AdjustReason: "Tính tay"), new PayrollRunLineInput(h.Partner["NV01"], 26)));
        var v = await s.NativePayroll.ConfirmAsync(maker, id, await Version());
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(async () => await s.NativePayroll.SaveAsync(maker, id, Run(h, await Version(), new PayrollRunLineInput(h.Partner["NV01"], 26)))));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(async () => await s.NativePayroll.ReopenAsync(maker, id, await Version())));

        // Cùng kỳ, cùng người ở bảng khác thì chặn lúc xác nhận.
        var twin = await s.NativePayroll.SaveAsync(maker, null, Run(h, 0, new PayrollRunLineInput(h.Partner["NV01"], 26)));
        var t = await s.NativePayroll.GetAsync(maker, twin); Assert.Contains(t.Lines[0].Problems, p => p.Blocking && p.Message.Contains("cùng kỳ"));
        await s.NativePayroll.CancelAsync(maker, twin, t.Run.RowVersion, "Lập trùng");

        // Dữ liệu đã xác nhận không sửa được ngay cả bằng SQL.
        foreach (var sql in new[] { "UPDATE internal_payroll_lines SET bonus = 1", "DELETE FROM internal_payroll_lines", "UPDATE payroll_insurance_policies SET social_health_cap = 1", "UPDATE employee_compensations SET agreed_salary = 1" })
            Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync(sql))).ToString());

        await PostAsync(h, s, v.Id);
        await s.Engine.ReverseAsync(h.Approver, v.Id, M(3, 31), "Tính sai");
        await s.NativePayroll.ReopenAsync(maker, id, await Version());
        var again = await s.NativePayroll.GetAsync(maker, id);
        Assert.Equal(("Draft", 2), (again.Run.Status, again.Run.Version));
        var v2 = await s.NativePayroll.ConfirmAsync(maker, id, again.Run.RowVersion); Assert.NotEqual(v.Id, v2.Id);
        await PostAsync(h, s, v2.Id);
        Assert.Equal(-again.Lines.Sum(l => l.Line.Net), await BalanceAsync(s, h.Acc["SAL_PAY"]));
    }

    [Fact]
    public async Task PoliciesAndPay_AreDatedRecords_ThatRejectOverlapsAndMissingBasis()
    {
        var (h, s, maker, _) = await NativeAsync(); using var _h = h; using var _s = s;
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.NativePayroll.AddPolicyAsync(maker, Rates)));
        Assert.Equal(ErrorCodes.DuplicateCode, await CodeOf(() => s.NativePayroll.AddPolicyAsync(h.Admin, Rates)));
        foreach (var bad in new[] { Rates with { SocialHealthCap = 0 }, Rates with { LegalBasis = " " }, Rates with { OvertimeExemption = 0 }, Rates with { EmployeeSocialPercent = 101 } })
            Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.NativePayroll.AddPolicyAsync(h.Admin, bad with { EffectiveFrom = M(7, 1) })));
        // Mức trần mới từ tháng 3 áp cho bảng lương tháng 3, không áp cho tháng 2.
        await s.NativePayroll.AddPolicyAsync(h.Admin, Rates with { EffectiveFrom = M(3, 1), SocialHealthCap = 50_000_000 });
        var feb = await s.NativePayroll.SaveAsync(maker, null, new(M(2, 1), M(2, 28), M(2, 28), M(3, 5), "Lương tháng 2", 24, [new(h.Partner["NV01"], 24)]));
        var mar = await s.NativePayroll.SaveAsync(maker, null, Run(h, 0, new PayrollRunLineInput(h.Partner["NV01"], 26)));
        Assert.Equal((3_744_000m, 4_000_000m), ((await s.NativePayroll.GetAsync(maker, feb)).Lines[0].Line.SocialInsurance, (await s.NativePayroll.GetAsync(maker, mar)).Lines[0].Line.SocialInsurance));

        CompensationInput Pay(DateOnly from, DateOnly? to) => new(h.Partner["NV01"], from, to, 70_000_000, 60_000_000, 0, 0, null, false, true, true, PayrollExpenseGroup.Admin);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.NativePayroll.AddCompensationsAsync(maker, [Pay(M(1, 1), null)])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.NativePayroll.AddCompensationsAsync(maker, [Pay(M(6, 1), null) with { ExemptAllowance = 1 }])));
        s.Db.ChangeTracker.Clear();
        await s.NativePayroll.AddCompensationsAsync(maker, [Pay(M(6, 1), null)]);
        Assert.Equal([(M(6, 1), null), (M(1, 1), M(5, 31))], (await s.NativePayroll.CompensationsAsync(maker)).Where(c => c.EmployeeCode == "NV01").Select(c => (c.Values.EffectiveFrom, c.Values.EffectiveTo)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.NativePayroll.CompensationsAsync(h.Preparer)));
    }

    /// <summary>Anh duyệt 30/12/2026: chi phí lương ghi theo bộ phận trên hồ sơ lương có hiệu lực; mỗi bộ phận một dòng chi phí, hai người cùng nhóm khác bộ phận không gộp.</summary>
    [Fact]
    public async Task NativeRun_SplitsWageCostByTheCostCenterOnEachCompensationProfile()
    {
        var (h, s, maker, _) = await NativeAsync(); using var _h = h; using var _s = s;
        var centers = new Hak.Application.Management.CostCenterService(s.Db, s.Audit, h.Clock);
        var office = (await centers.SaveAsync(h.Admin, null, new("VP", "Văn phòng"))).Id;
        var plant = (await centers.SaveAsync(h.Admin, null, new("XUONG", "Phân xưởng"))).Id;
        await s.NativePayroll.AddCompensationsAsync(maker, [new(h.Partner["NV01"], M(3, 1), null, 60_000_000, 60_000_000, 0, 0, null, false, true, true, PayrollExpenseGroup.Admin, CostCenterId: office),
            new(h.Partner["NV02"], M(3, 1), null, 20_800_000, 10_000_000, 0, 700_000, "Ăn giữa ca trong mức", false, true, true, PayrollExpenseGroup.Production, CostCenterId: plant)]);
        var id = await s.NativePayroll.SaveAsync(maker, null, Run(h, 0, new(h.Partner["NV01"], 26), new(h.Partner["NV02"], 26)));
        var v = await s.NativePayroll.GetAsync(maker, id);
        var voucher = await s.NativePayroll.ConfirmAsync(maker, id, v.Run.RowVersion);
        var lines = await s.Db.VoucherLines.AsNoTracking().Where(l => l.VoucherId == voucher.Id && l.Side == Side.Debit && l.CostCenterId != null).ToListAsync();
        Assert.Equal((v.Lines[0].Line.Gross + v.Lines[0].Line.EmployerSocialInsurance + v.Lines[0].Line.EmployerHealthInsurance + v.Lines[0].Line.EmployerUnemploymentInsurance + v.Lines[0].Line.EmployerUnionFee),
            lines.Where(l => l.CostCenterId == office).Sum(l => l.Amount));
        Assert.Equal(v.Lines[1].Line.Gross + v.Lines[1].Line.EmployerSocialInsurance + v.Lines[1].Line.EmployerHealthInsurance + v.Lines[1].Line.EmployerUnemploymentInsurance + v.Lines[1].Line.EmployerUnionFee,
            lines.Where(l => l.CostCenterId == plant).Sum(l => l.Amount));
        Assert.All(await s.Db.InternalPayrollLines.AsNoTracking().Where(l => l.RunId == id).ToListAsync(), l => Assert.NotNull(l.CostCenterId));
    }
}
