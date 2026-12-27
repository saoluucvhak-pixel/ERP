using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Regime;
using Hak.Application.Reports;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Regime;
using Hak.Domain.Reports;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;
using static Hak.Integration.Tests.RegimeSample;

namespace Hak.Integration.Tests;

/// <summary>Chế độ kế toán theo năm tài chính, mẫu theo chế độ và chuyển TT133 → TT99 từ đầu năm (prompt V13 mục 12.2, 16.2 CK09, CK11).</summary>
public class RegimeChangeTests
{
    private static async Task<(Guid Tt133, Guid Tt99)> VersionsAsync(TestHost h, Scope s)
    {
        LegalSourceInput[] src(string no) => [new LegalSourceInput("FINANCIAL_STATEMENTS", no, null, null, null)];
        return ((await s.Setup.CreateRegimeVersionAsync(h.AdminId, "TT133", "Chế độ kế toán doanh nghiệp nhỏ và vừa", "2016", new(2017, 1, 1), null, src("133/2016/TT-BTC"))).Id,
            (await s.Setup.CreateRegimeVersionAsync(h.AdminId, "TT99", "Chế độ kế toán doanh nghiệp", "2025", new(2026, 1, 1), null, src("99/2025/TT-BTC"))).Id);
    }

    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    private static async Task LockAllAsync(TestHost h, Scope s, DateOnly before)
    {
        foreach (var p in await s.Db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == h.CompanyId && p.EndDate < before).ToListAsync()) await s.Setup.LockPeriodAsync(h.Approver, p.Id);
    }

    private static RegimeChangeInput Input(RegimeProposal p, Guid to, Guid year, Func<RegimeProposalRow, RegimeMapInput>? map = null) =>
        new(RegimeChangeKind.Conversion, to, year, "Ban giám đốc quyết định áp dụng TT99", "CV-01", new(2025, 12, 20), "Doanh nghiệp chọn áp dụng TT99 từ năm 2026.", p.Chart, p.Rows.Select(map ?? (r => new(r.SourceCode, r.TargetCode))).ToList());

    /// <summary>Công ty TT133, năm 2025 đủ nghiệp vụ mẫu cộng các tài khoản đổi số hiệu giữa hai chế độ, đã khóa sổ; năm 2026 đã mở.</summary>
    private static async Task<(Guid To, Guid Year, Guid InvoiceLine, RegimeSample Sample)> CompanyAsync(TestHost h, Scope s, bool lockYear = true)
    {
        var (v133, v99) = await VersionsAsync(h, s);
        await h.UseBareCompanyAsync("NHO", v133, new(2025, 1, 1));
        var x = new RegimeSample(h, s, LegalDir("TT133-2016"), Tt133);
        await x.ImportChartAsync();
        var kh = (await s.Setup.CreatePartnerAsync(h.Preparer, "KH1", "Khách 1", PartnerRoles.Customer)).Id;
        await x.PostYearAsync(new(2025, 1, 1));
        await x.PostAsync(new(2025, 6, 1), VoucherTypes.General, x.D("2112", 300), x.C("3412", 300));
        await x.PostAsync(new(2025, 6, 2), VoucherTypes.General, x.D("1386", 50), x.C("bank", 50));
        await x.PostAsync(new(2025, 6, 3), VoucherTypes.General, x.D("bank", 30), x.C("3386", 30));
        await x.PostAsync(new(2025, 6, 4), VoucherTypes.General, x.D("3388", 7), x.C("3385", 7));
        var receivable = await x.PostAsync(new(2025, 6, 5), VoucherTypes.General, x.D("131", 90) with { PartnerId = kh, DueDate = new(2026, 2, 28) }, x.C("3387", 90));
        var usd = new VoucherLineInput(x.Accounts["1122"], Side.Debit, 250_000, ForeignCurrency: "USD", ForeignAmount: 10, ExchangeRate: 25_000);
        await x.PostAsync(new(2025, 6, 6), VoucherTypes.General, usd, x.C("4118", 250_000));
        if (lockYear) await LockAllAsync(h, s, new(2026, 1, 1));
        var year = (await s.Setup.CreateFiscalYearAsync(h.Admin, "2026", new(2026, 1, 1), new(2026, 12, 31))).Id;
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == receivable.Id && l.PartnerId == kh select l.Id).SingleAsync();
        return (v99, year, line, x);
    }

    private static async Task<RegimeChange> ConvertAsync(TestHost h, Scope s, RegimeChangeInput input)
    {
        var sim = await s.Regimes.SimulateAsync(h.Admin, input);
        Assert.True(sim.CanApply, string.Join(" | ", sim.Blocking.Concat(sim.Pending)));
        var c = await s.Regimes.SaveAsync(h.Admin, input);
        return await s.Regimes.ApplyAsync(h.Approver, c.Id, c.RowVersion, sim.Fingerprint);
    }

    [Fact]
    public async Task Regime_FollowsTheFiscalYear_NotTheCalendarYear()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (v133, v99) = await VersionsAsync(h, s);

        // Năm 01/10/2025–30/09/2026 ở TT133: qua 01/01/2026 vẫn TT133.
        await h.UseBareCompanyAsync("LECH", v133, new(2025, 10, 1));
        var x = new RegimeSample(h, s, LegalDir("TT133-2016"), Tt133);
        await x.ImportChartAsync();
        foreach (var d in new DateOnly[] { new(2025, 12, 31), new(2026, 1, 1), new(2026, 9, 30) }) await x.PostAsync(d, VoucherTypes.General, x.D("bank", 1), x.C("capital", 1));
        Assert.All(await s.Db.JournalEntries.Where(e => e.CompanyId == h.CompanyId).ToListAsync(), e => Assert.Equal(v133, e.RegimeVersionId));
        Assert.Equal("DNN", (await RegimeResolver.AtAsync(s.Db, h.CompanyId, new(2026, 5, 1))).Statements!.Suffix);

        // Cùng năm lệch đó, TT99 chưa được áp dụng dù ngày hạch toán đã sang 2026; năm bắt đầu 01/10/2026 thì được.
        await h.UseBareCompanyAsync("LON", v99, new(2025, 10, 1));
        var y = new RegimeSample(h, s, LegalDir("TT99-2025"), Tt99);
        await y.ImportChartAsync();
        Assert.Equal(ErrorCodes.RegimeNotEffective, await CodeOf(() => y.PostAsync(new(2026, 1, 5), VoucherTypes.General, y.D("bank", 1), y.C("capital", 1))));
        await s.Setup.CreateFiscalYearAsync(h.Admin, "FY26", new(2026, 10, 1), new(2027, 9, 30));
        await y.PostAsync(new(2026, 10, 1), VoucherTypes.General, y.D("bank", 1), y.C("capital", 1));
    }

    /// <summary>V13.3 mục 15.4: kỳ vắt qua ngày chuyển chế độ xem được nhưng không chốt được mẫu báo cáo tài chính, cả chốt đơn lẫn chốt bộ.</summary>
    [Fact]
    public async Task Statements_AreNotFrozenAcrossTheConversionDate()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (to, year, _, _) = await CompanyAsync(h, s);
        await ConvertAsync(h, s, Input(await s.Regimes.ProposeAsync(h.Admin, to, year), to, year));
        async Task<Guid> Draft(string code) => (await s.Reports.SaveDraftAsync(h.Preparer, new ReportDefinitionInput(code, code, "Kiểm thử", null, [new("10", "Số", "0")], []))).Id;
        var (b01, b02, own) = (await Draft("B01-DN"), await Draft("B02-DN"), await Draft("QUANTRI"));
        DateOnly from = new(2025, 7, 1), end = new(2026, 6, 30);
        async Task<PackageItem> Seen(Guid id) => new(id, ReportService.ResultHash(await s.Reports.RunAsync(h.Approver, id, from, end)));
        PackageItem[] items = [await Seen(b01), await Seen(b02)];
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Reports.SnapshotAsync(h.Approver, b02, from, end, null, null, "x", items[1].ExpectedHash)));
        s.Db.ChangeTracker.Clear();
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Reports.SnapshotPackageAsync(h.Approver, items, from, end, null, null, "x")));
        s.Db.ChangeTracker.Clear();
        Assert.Contains((await s.Reports.PlanPackageAsync(h.Auditor, [b01, b02], from, end, null, false)).Blocking, x => x.Contains("vắt qua ngày chuyển chế độ"));
        await s.Reports.SnapshotAsync(h.Approver, own, from, end, null, null, "mẫu quản trị vẫn chốt được");
    }

    [Fact]
    public async Task Conversion_KeepsOldBooks_CarriesEveryBalance_AndRestatesComparatives()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (to, year, invoiceLine, x) = await CompanyAsync(h, s);
        var (from25, to25) = (new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));
        var oldBook = await s.Ledger.TrialBalanceAsync(h.Auditor, from25, to25, rollup: true);
        var oldB01 = await x.RunAsync("mau-B01b-DNN.json", from25, to25);
        var vouchers = await s.Db.Vouchers.CountAsync();

        var proposal = await s.Regimes.ProposeAsync(h.Admin, to, year);
        Assert.Equal("6418", proposal.Rows.Single(r => r.SourceCode == "6421").TargetCode);
        var change = await ConvertAsync(h, s, Input(proposal, to, year));
        s.Db.ChangeTracker.Clear();

        // Không ghi lại số dư đầu kỳ, không sinh bút toán; dòng công nợ, hạn thanh toán và ngoại tệ vẫn là dòng cũ.
        Assert.Null(change.VoucherId);
        Assert.Equal(vouchers, await s.Db.Vouchers.CountAsync());
        Assert.Equal(new DateOnly(2026, 2, 28), (await s.Db.JournalLines.AsNoTracking().SingleAsync(l => l.Id == invoiceLine)).DueDate);

        // Sổ năm cũ in đúng như trước.
        var again = await s.Ledger.TrialBalanceAsync(h.Auditor, from25, to25, rollup: true);
        Assert.Equal(oldBook.Rows, again.Rows);
        Assert.Equal(oldBook.Groups, again.Groups);
        var sameB01 = await s.Reports.RunAsync(h.Auditor, oldB01.DefinitionId, from25, to25);
        Assert.Equal(oldB01.Lines.Select(l => (l.Code, l.Value)), sameB01.Lines.Select(l => (l.Code, l.Value)));
        Assert.Contains((await s.Ledger.GeneralJournalAsync(h.Auditor, from25, to25)).Rows, r => r.AccountCode == "2112");

        // Số dư đầu năm mới theo số hiệu mới.
        var opening = (await s.Ledger.TrialBalanceAsync(h.Auditor, new(2026, 1, 1), new(2026, 1, 31))).Rows.ToDictionary(r => r.AccountCode, r => r.OpeningDebit - r.OpeningCredit);
        Assert.Equal((300m, 50m, -30m, -7m, -1_000m, 250_000m), (opening["212"], opening["244"], opening["344"], opening["3386"], opening["41111"], opening["1122"]));
        Assert.DoesNotContain("2112", opening.Keys);
        Assert.Equal(oldBook.TotalClosingDebit, (await s.Ledger.TrialBalanceAsync(h.Auditor, new(2026, 1, 1), new(2026, 1, 31))).TotalOpeningDebit);

        // Mã 6421 mới là chi phí nhân viên quản lý, không dính số liệu cũ.
        var accounts = await s.Db.Accounts.AsNoTracking().Where(a => a.CompanyId == h.CompanyId).ToDictionaryAsync(a => a.Code);
        Assert.Equal("Chi phí nhân viên quản lý", accounts["6421"].Name);
        Assert.False(await s.Db.JournalLines.AnyAsync(l => l.AccountId == accounts["6421"].Id));
        Assert.Equal(accounts["641"].Id, accounts["6418"].ParentId);
        Assert.Equal(accounts["8211"].Id, accounts["82111"].ParentId);

        // Báo cáo năm mới dùng bộ DN; số so sánh trình bày lại theo tài khoản TT99.
        var y = new RegimeSample(h, s, LegalDir("TT99-2025"), Tt99);
        async Task<ReportRun> RunDn(string file)
        {
            var def = await s.Reports.SaveDraftAsync(h.Preparer, JsonSerializer.Deserialize<ReportDefinitionInput>(File.ReadAllText(Path.Combine(LegalDir("TT99-2025"), file)), ReportService.Json)!);
            return await s.Reports.RunAsync(h.Auditor, def.Id, new(2026, 1, 1), new(2026, 12, 31), from25, to25);
        }
        var b01 = await RunDn("mau-B01-DN.json");
        Assert.True(b01.ChecksPassed);
        Assert.Equal("TT99", b01.Regime);
        Assert.Contains(b01.RegimeNotes!, n => n.Contains("trình bày lại") && n.Contains("TT133"));
        Assert.All(b01.Lines.Where(l => l.Value is not null), l => Assert.Equal(l.Value, l.CompareValue));   // chưa phát sinh năm mới: đầu năm = cuối năm trước
        Assert.Equal(oldB01.Lines.Single(l => l.Code == "300").Value, b01.Lines.Single(l => l.Code == "280").CompareValue);
        var b02 = await RunDn("mau-B02-DN.json");
        decimal? C(string code) => b02.Lines.Single(l => l.Code == code).CompareValue;
        Assert.Equal((1_200m, 700m, 80m, 120m, 300m, 66m, 234m), (C("10"), C("11"), C("25"), C("26"), C("50"), C("51"), C("60")));

        // Không chốt mẫu của chế độ khác, không mở lại kỳ là căn cứ chuyển.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Reports.SnapshotAsync(h.Approver, oldB01.DefinitionId, new(2026, 1, 1), new(2026, 12, 31), null, null, "")));
        await s.Reports.SnapshotAsync(h.Approver, oldB01.DefinitionId, from25, to25, null, null, "");
        var december = await s.Db.AccountingPeriods.AsNoTracking().SingleAsync(p => p.CompanyId == h.CompanyId && p.StartDate == new DateOnly(2025, 12, 1));
        Assert.Equal(ErrorCodes.PeriodLocked, await CodeOf(() => s.Setup.ReopenPeriodAsync(h.Approver, december.Id, "sửa")));

        // Bút toán năm mới mang chế độ mới; bảng chuyển đổi được lưu kèm mã băm.
        Assert.Equal(to, (await s.Db.JournalEntries.FindAsync((await PostNewAsync()).Id))?.RegimeVersionId ?? to);
        var (_, stored, valid) = await s.Regimes.GetAsync(h.Auditor, change.Id);
        Assert.True(valid);
        Assert.Equal(stored!.TotalDebit, stored.NewTotalDebit);
        await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync($"UPDATE regime_changes SET basis = 'x' WHERE id = {h.SqlGuidLiteral(change.Id)}"));
        await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("DELETE FROM account_code_histories"));

        async Task<Voucher> PostNewAsync()
        {
            var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, new(2026, 1, 5), new(2026, 1, 5), "Năm mới", [new(accounts["6421"].Id, Side.Debit, 5), new(accounts["1121"].Id, Side.Credit, 5)]));
            Assert.Equal(to, (await s.Db.JournalEntries.AsNoTracking().SingleAsync(e => e.VoucherId == v.Id)).RegimeVersionId);
            return v;
        }
    }

    [Fact]
    public async Task Conversion_SplitsOneAccountIntoSeveral_WithOneOpeningVoucher()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (to, year, _, _) = await CompanyAsync(h, s);
        var p = await s.Regimes.ProposeAsync(h.Admin, to, year);
        RegimeChangeInput With(decimal amount) => Input(p, to, year, r => new(r.SourceCode, r.TargetCode, r.SourceCode == "4111" ? [new("41112", amount)] : null));

        Assert.Contains((await s.Regimes.SimulateAsync(h.Admin, With(0))).Pending, m => m.Contains("4111") && m.Contains("chưa có số tiền"));
        Assert.Contains((await s.Regimes.SimulateAsync(h.Admin, With(-1_200))).Pending, m => m.Contains("không nằm trong số dư"));
        var change = await ConvertAsync(h, s, With(-400));
        Assert.NotNull(change.VoucherId);

        // Bút toán tách thuộc số dư đầu kỳ, không phải phát sinh.
        var tb = (await s.Ledger.TrialBalanceAsync(h.Auditor, new(2026, 1, 1), new(2026, 1, 31))).Rows.ToDictionary(r => r.AccountCode);
        Assert.Equal((600m, 0m), (tb["41111"].OpeningCredit, tb["41111"].PeriodDebit));
        Assert.Equal((400m, 0m), (tb["41112"].OpeningCredit, tb["41112"].PeriodCredit));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Engine.ReverseAsync(h.Approver, change.VoucherId!.Value, new(2026, 1, 2), "đảo")));

        // Số so sánh cuối năm trước tách theo đúng số đã xác định.
        var def = await s.Reports.SaveDraftAsync(h.Preparer, new("TACH", "Vốn", "Kiểm thử", null, [new("1", "Phổ thông", "BAL_C(41111*)"), new("2", "Ưu đãi", "BAL_C(41112*)")], []));
        var run = await s.Reports.RunAsync(h.Auditor, def.Id, new(2026, 1, 1), new(2026, 12, 31), new(2025, 1, 1), new(2025, 12, 31));
        Assert.Equal([(600m, 600m), (400m, 400m)], run.Lines.Select(l => (l.Value!.Value, l.CompareValue!.Value)));
    }

    [Fact]
    public async Task Conversion_IsRefused_UntilTheOldYearIsFinal_AndEverythingIsClassified()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (to, year, _, x) = await CompanyAsync(h, s, lockYear: false);
        var p = await s.Regimes.ProposeAsync(h.Admin, to, year);
        Assert.Contains((await s.Regimes.SimulateAsync(h.Admin, Input(p, to, year))).Blocking, m => m.Contains("chưa khóa sổ"));

        // Còn số dư chi phí: phải kết chuyển trước.
        var extra = await x.PostAsync(new(2025, 12, 30), VoucherTypes.General, x.D("admin", 9), x.C("bank", 9));
        await LockAllAsync(h, s, new(2026, 1, 1));
        Assert.Contains((await s.Regimes.SimulateAsync(h.Admin, Input(p, to, year))).Blocking, m => m.Contains("6422"));
        var dec = await s.Db.AccountingPeriods.AsNoTracking().SingleAsync(q => q.CompanyId == h.CompanyId && q.StartDate == new DateOnly(2025, 12, 1));
        await s.Setup.ReopenPeriodAsync(h.Approver, dec.Id, "kết chuyển");
        await x.PostAsync(new(2025, 12, 31), VoucherTypes.Closing, x.D("profit", 9), x.C("admin", 9));
        await s.Setup.LockPeriodAsync(h.Approver, dec.Id);

        // Thiếu ánh xạ, hai tài khoản về một số hiệu, tài khoản tổng hợp: vào danh sách chờ phân loại.
        var missing = await s.Regimes.SimulateAsync(h.Admin, Input(p, to, year) with { Map = Input(p, to, year).Map.Where(m => m.SourceCode != "1386").ToList() });
        Assert.False(missing.CanApply);
        Assert.Contains(missing.Pending, m => m.Contains("1386"));
        Assert.Contains((await s.Regimes.SimulateAsync(h.Admin, Input(p, to, year, r => new(r.SourceCode, r.SourceCode is "3385" or "3386" ? "3386" : r.TargetCode)))).Pending, m => m.Contains("nhận nhiều tài khoản"));
        Assert.Contains((await s.Regimes.SimulateAsync(h.Admin, Input(p, to, year, r => new(r.SourceCode, r.SourceCode == "821" ? "821" : r.TargetCode)))).Pending, m => m.Contains("tổng hợp"));

        // Người lập không tự áp dụng; kết quả mô phỏng cũ không dùng được sau khi hồ sơ đổi.
        var draft = await s.Regimes.SaveAsync(h.Admin, Input(p, to, year));
        var sim = await s.Regimes.SimulateAsync(h.Admin, Input(p, to, year));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Regimes.ApplyAsync(h.Approver, draft.Id, draft.RowVersion, "cu")));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Regimes.ApplyAsync(h.Approver, draft.Id, draft.RowVersion, null)));
        s.Db.ChangeTracker.Clear();
        Assert.Equal("6421", (await s.Db.Accounts.AsNoTracking().SingleAsync(a => a.CompanyId == h.CompanyId && a.Name == "Chi phí bán hàng")).Code);   // lỗi thì không đổi gì

        // Đã có bút toán năm mới thì không chuyển nữa.
        await x.PostAsync(new(2026, 1, 3), VoucherTypes.General, x.D("bank", 1), x.C("capital", 1));
        Assert.Contains((await s.Regimes.SimulateAsync(h.Admin, Input(p, to, year))).Blocking, m => m.Contains("Đã có 1 bút toán"));
        Assert.Equal(sim.TotalDebit, sim.TotalCredit);
        _ = extra;
    }

    [Fact]
    public async Task CompanyMayStayOnTt133_AndRecordTheChoice()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (v133, v99) = await VersionsAsync(h, s);
        await h.UseBareCompanyAsync("GIU", v133, new(2026, 1, 1));
        var input = new RegimeChangeInput(RegimeChangeKind.Election, v133, h.FiscalYearId, "Doanh nghiệp nhỏ, thương mại, dưới 50 lao động", null, null, "", [], []);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Regimes.SaveAsync(h.Admin, input with { ToVersionId = v99 })));
        var c = await s.Regimes.SaveAsync(h.Admin, input);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Regimes.ApplyAsync(h.Admin, c.Id, c.RowVersion, null)));
        await s.Regimes.ApplyAsync(h.Approver, c.Id, c.RowVersion, null);
        Assert.Equal("TT133", (await RegimeResolver.AtAsync(s.Db, h.CompanyId, new(2026, 6, 1))).Code);
        Assert.Equal(("Election", "Applied"), (await s.Regimes.ListAsync(h.Auditor)).Select(r => (r.Kind, r.Status)).Single());
    }

    [Fact]
    public async Task Dashboard_Ratios_AndTaxProfit_UseTheDnnForms()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (v133, _) = await VersionsAsync(h, s);
        await h.UseBareCompanyAsync("NHO", v133, new(2026, 1, 1));
        var x = new RegimeSample(h, s, LegalDir("TT133-2016"), Tt133);
        await x.ImportChartAsync();
        await x.PostYearAsync(new(2026, 1, 1));
        var overview = new DashboardOverviewService(s.Db, s.Reports, s.Ledger, s.Stock, new Hak.Application.Cycles.SalesReportService(s.Db, s.Settlement));
        Assert.Equal((false, "B02-DNN"), ((await overview.OverviewAsync(h.Auditor, new(2026, 12, 31))) is var none ? (none.HasIncomeTemplate, none.IncomeForm) : default));

        await x.RunAsync("mau-B02-DNN.json", new(2026, 1, 1), new(2026, 12, 31));
        await x.RunAsync("mau-B01a-DNN.json", new(2026, 1, 1), new(2026, 12, 31));
        var o = await overview.OverviewAsync(h.Auditor, new(2026, 12, 31));
        Assert.Empty(o.IncomeMissingLines);
        Assert.Equal((1_200m, 966m, 234m), (o.Income.Sum(i => i.Revenue), o.Income.Sum(i => i.Cost), o.Income.Sum(i => i.Profit)));
        Assert.Contains(o.CostBreakdown, c => c is { Name: "Chi phí quản lý kinh doanh", Amount.Total: 200 });

        // B01a không phân loại ngắn hạn: hệ số thanh toán để trống, không lấy nhầm mã số.
        var a = await new FinancialAnalysisService(s.Reports).AnalyseAsync(h.Auditor, new(2026, 1, 1), new(2026, 12, 31));
        var by = a.Ratios.ToDictionary(r => r.Name);
        Assert.Equal(5.8m, by["Hệ số nợ"].Current);     // 76 / 1.310
        Assert.Contains("(200)", by["Hệ số nợ"].Formula);
        Assert.Null(by["Hệ số khả năng thanh toán hiện hành"].Current);
        // Có thêm mẫu B01b thì dùng B01b.
        await x.RunAsync("mau-B01b-DNN.json", new(2026, 1, 1), new(2026, 12, 31));
        var b = (await new FinancialAnalysisService(s.Reports).AnalyseAsync(h.Auditor, new(2026, 1, 1), new(2026, 12, 31)));
        Assert.Equal("B01B-DNN", b.PositionForm);
        Assert.Equal(17.24m, b.Ratios.Single(r => r.Name == "Hệ số khả năng thanh toán hiện hành").Current);
    }

    [Fact]
    public async Task DraftVersion2_DoesNotReplaceVerifiedVersion1()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (v133, _) = await VersionsAsync(h, s);
        await h.UseBareCompanyAsync("NHO", v133, new(2026, 1, 1));
        var t = new ReportDefinitionInput("B02-DNN", "KQKD", "BCTC", null, [new("50", "LNTT", "NET_C(711*)")], []);
        var v1 = await s.Reports.SaveDraftAsync(h.Preparer, t);
        await s.Reports.VerifyAsync(h.Approver, v1.Id, "đối chiếu");
        await s.Reports.SaveDraftAsync(h.Preparer, t with { Name = "KQKD v2" });
        var (_, _, used, _) = await s.Reports.StatementAsync(h.Auditor, StatementKind.Income, new(2026, 6, 30));
        Assert.Equal(v1.Id, used!.Id);
    }

    [Fact]
    public void StatementPackage_ByRegime()
    {
        var full = StatementSet.Dnn.CheckPackage(["B01A-DNN", "B02-DNN", "B09-DNN-V-SO-DU"]);
        Assert.Empty(full.Blocking); Assert.Empty(full.Missing);
        Assert.Contains(full.Hints, x => x.StartsWith("B03-DNN") && x.Contains("khuyến khích"));   // thiếu B03-DNN không phải lỗi
        Assert.Contains(StatementSet.Dnn.CheckPackage(["B01A-DNN", "B01B-DNN"]).Blocking, x => x.Contains("Chỉ chọn một"));
        Assert.Contains(StatementSet.Dnn.CheckPackage(["B01A-DNN", "B02-DN"]).Blocking, x => x.Contains("B02-DN"));
        Assert.Contains(StatementSet.Dnn.CheckPackage(["B01-DNNKLT", "B09-DNN-VI"]).Blocking, x => x.Contains("hoạt động liên tục"));
        Assert.Equal(["B09-DNN"], StatementSet.Dnn.CheckPackage(["B01B-DNN", "B02-DNN"]).Missing);
        Assert.Equal(["B03-DN", "B09-DN"], StatementSet.Dn.CheckPackage(["B01-DN", "B02-DN"]).Missing);
        Assert.Null(StatementSet.For("TT58"));      // siêu nhỏ là chế độ riêng, không gán TT133
        Assert.Same(StatementSet.Dnn, StatementSet.For("TT133/2016"));
        Assert.Null(StatementSet.SuffixOf("QUANTRI-01"));
    }
}
