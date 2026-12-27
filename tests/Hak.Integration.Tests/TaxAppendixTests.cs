using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Reports;
using Hak.Application.Tax;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Phụ lục 03-1A, 03-2 của 03/TNDN và bảng kê 05-1, 05-2, 05-3 của 05/QTT-TNCN; đọc và xuất XML nháp có phụ lục.</summary>
public sealed partial class TaxDossierTests
{
    private const string Cit89 = "03/TNDN@TT89", Qtt89 = "05/QTT-TNCN@TT89", Qtt80 = "05/QTT-TNCN@TT80";
    private static decimal? Money(TaxAppendixView v, int section, int row, string code) => (decimal?)v.Sections[section].Rows[row][code];

    [Fact]
    public async Task Appendices_AreWellFormed_FollowTheirForm_AndNeedTheirOwnVerification()
    {
        Assert.Equal(13, TaxAppendixCatalog.All.Count);
        Assert.Equal(["03-1A/TNDN", "03-2/TNDN", "03-3A/TNDN", "03-8/TNDN"], TaxAppendixCatalog.Of("03/TNDN@TT80").Select(a => a.Code));
        Assert.Equal(["03-2/TNDN", "03-3A/TNDN", "03-8/TNDN"], TaxAppendixCatalog.Of(Cit89).Select(a => a.Code));               // Thông tư 89 bỏ 03-1A
        Assert.Equal(["05-1/BK-QTT-TNCN", "05-2/BK-QTT-TNCN", "05-3/BK-QTT-TNCN"], TaxAppendixCatalog.Of(Qtt89).Select(a => a.Code));
        using var k = await SetupAsync();
        var forms = await k.Tax.FormsAsync(k.Maker);
        foreach (var a in TaxAppendixCatalog.All) Assert.Contains(forms, f => f.Key == a.Key && !f.Verified);
        const string key = "03-2/TNDN@TT89";
        await k.Tax.VerifyFormAsync(k.Boss, key, forms.Single(f => f.Key == key).Hash, "Bản gốc thử");
        var d = await k.Tax.CreateAsync(k.Maker, new(Cit89, D(1, 1), D(12, 31)));
        var list = await k.Apx.ListAsync(k.Maker, d.Head.Id);
        Assert.True(Assert.Single(list).Verified);
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => k.Apx.GetAsync(k.Maker, d.Head.Id, "03-1A/TNDN@TT80")));   // không ghép phụ lục của mẫu khác
    }

    [Fact]
    public async Task LossAppendix_ShowsEachLossYear_AndMatchesTheReturn()
    {
        using var k = await SetupAsync();
        await k.Cit.AddLossAsync(k.Maker, new(2019, 1_000_000, "QT 2019"));                          // hết hạn từ trước: không lên phụ lục
        var expiring = await k.Cit.AddLossAsync(k.Maker, new(2021, 9_000_000, "QT 2021"));
        var loss = await k.Cit.AddLossAsync(k.Maker, new(2023, 25_000_000, "QT 2023"));
        await k.Cit.AddLossAsync(k.Maker, new(2026, 4_000_000, "Lỗ năm nay"));                       // chưa được chuyển trong chính năm lỗ
        await k.Cit.UseLossAsync(k.Maker, new(loss, 2024, 5_000_000));
        await k.Cit.UseLossAsync(k.Maker, new(loss, 2026, 8_000_000));
        await k.Cit.UseLossAsync(k.Maker, new(loss, 2027, 1_000_000));                               // năm sau không được trừ vào số còn lại của năm nay
        await k.Cit.UseLossAsync(k.Maker, new(expiring, 2026, 2_000_000));
        var d = await k.Tax.CreateAsync(k.Maker, new(Cit89, D(1, 1), D(12, 31)));
        var v = await k.Apx.GetAsync(k.Maker, d.Head.Id, "03-2/TNDN@TT89");
        var rows = v.Sections[0].Rows;
        Assert.Equal(["2021", "2023"], rows.Select(r => (string?)r["YEAR"]));
        Assert.Equal((9_000_000m, 0m, 2_000_000m, 0m), (Money(v, 0, 0, "AMOUNT"), Money(v, 0, 0, "BEFORE"), Money(v, 0, 0, "USED"), Money(v, 0, 0, "AFTER")));   // 2026 là năm cuối được chuyển lỗ 2021
        Assert.Equal((25_000_000m, 5_000_000m, 8_000_000m, 12_000_000m), (Money(v, 0, 1, "AMOUNT"), Money(v, 0, 1, "BEFORE"), Money(v, 0, 1, "USED"), Money(v, 0, 1, "AFTER")));
        Assert.Contains(v.Issues, i => i.Contains("2021") && i.Contains("7.000.000"));
        Assert.Equal(10_000_000m, v.Sections[0].Totals["04"]);
        Assert.Empty(v.Sections[1].Rows); Assert.Null(v.Sections[1].Totals["05"]);                   // chưa tách bất động sản: để trống, không ghi 0
        Assert.True(Assert.Single(v.Reconcile) is { Matched: true, Appendix: 10_000_000m, Form: 10_000_000m });

        await k.Cit.UseLossAsync(k.Maker, new(loss, 2026, 1_000_000));                               // đổi sổ sau khi lập tờ khai: phụ lục lệch tờ khai phải báo
        v = await k.Apx.GetAsync(k.Maker, d.Head.Id, "03-2/TNDN@TT89");
        Assert.True(v.Reconcile[0] is { Matched: false, Difference: 1_000_000m });
    }

    [Fact]
    public async Task ResultAppendix_ComesFromTheIncomeStatement_AndLeavesUnknownPartsBlank()
    {
        using var k = await SetupAsync();
        var h = k.H;
        foreach (var (code, name) in new[] { ("CKTM", "Chiết khấu thương mại"), ("TRALAI", "Hàng bán bị trả lại") }) h.Acc[code] = (await k.S.Setup.CreateAccountAsync(h.Admin, code, name + " (thử)")).Id;
        await k.S.Rules.SetRoleMappingAsync(h.Admin, "SALES_TRADE_DISCOUNT", "CKTM");
        await k.S.Rules.SetRoleMappingAsync(h.Admin, "SALES_RETURNS", "TRALAI");
        await h.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Doanh thu", [new(h.Acc["BANK"], Side.Debit, 100_000_000), new(h.Acc["REV"], Side.Credit, 100_000_000)]));
        await h.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, D(3, 2), D(3, 2), "Giảm trừ", [new(h.Acc["CKTM"], Side.Debit, 3_000_000), new(h.Acc["TRALAI"], Side.Debit, 2_000_000), new(h.Acc["BANK"], Side.Credit, 5_000_000)]));
        await h.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, D(4, 1), D(4, 1), "Chi phí", [new(h.Acc["EXP"], Side.Debit, 40_000_000), new(h.Acc["BANK"], Side.Credit, 40_000_000)]));
        var d = await k.Tax.CreateAsync(k.Maker, new(Cit80, D(1, 1), D(12, 31), FormReason: "Mẫu điện tử đang dùng"));
        const string key = "03-1A/TNDN@TT80";
        var v = await k.Apx.GetAsync(k.Maker, d.Head.Id, key);
        TaxAppendixLine L(string code) => v.Sections[0].Lines.Single(l => l.Code == code);
        Assert.Null(L("04").Amount); Assert.Null(L("22").Amount); Assert.NotEmpty(v.Issues);        // chưa có B02: trống, không phải 0

        await k.S.Reports.SaveDraftAsync(h.Preparer, new ReportDefinitionInput("B02-DN", "KQKD thử", "T", null, [
            new("01", "Doanh thu", "PS_C(REV)"), new("02", "Giảm trừ", "PS_D(CKTM) + PS_D(TRALAI)"), new("11", "Giá vốn", "PS_D(EXP)"), new("21", "Lãi bất động sản", "0"), new("22", "DT tài chính", "0"), new("23", "CP tài chính", "0"), new("24", "Lãi vay", "0"),
            new("25", "CP bán hàng", "0"), new("26", "CP quản lý", "0"), new("31", "TN khác", "0"), new("32", "CP khác", "0"), new("50", "Lợi nhuận", "LINE(01) - LINE(02) - LINE(11)")]));
        d = await k.Tax.SaveAsync(k.Maker, d.Head.Id, d.Head.RowVersion, [], null);
        v = await k.Apx.GetAsync(k.Maker, d.Head.Id, key);
        Assert.Equal((100_000_000m, 5_000_000m, 3_000_000m, 2_000_000m), (L("04").Amount, L("06").Amount, L("07").Amount, L("09").Amount));
        Assert.Null(L("08").Amount);                                                                  // chưa ánh xạ tài khoản giảm giá
        Assert.Null(L("05").Amount); Assert.Contains("điền tay", L("05").Note);
        Assert.Equal((40_000_000m, 55_000_000m, 55_000_000m), (L("12").Amount, L("18").Amount, L("22").Amount));
        Assert.True(v.Reconcile[0].Matched);
    }

    /// <summary>NV01 cư trú, có hợp đồng, ủy quyền, từng làm ở tổ chức cũ; NV02 không cư trú; NV03 cư trú không ủy quyền.</summary>
    private static async Task<Kit> PeopleAsync()
    {
        var k = await SetupAsync();
        var h = k.H;
        await PayrollAsync(k);
        h.Partner["NV03"] = (await k.S.Setup.CreatePartnerAsync(h.Admin, "NV03", "Nhân viên 3", Domain.Catalog.PartnerRoles.Employee)).Id;
        foreach (var (who, resident, auth, mst) in new[] { ("NV01", true, true, "8000000011"), ("NV02", false, false, null), ("NV03", true, false, "8000000033") })
            await k.Pit.AddProfileAsync(k.Maker, new(h.Partner[who], D(1, 1), null, resident, resident, auth, mst));
        Task Income(string who, PitIncomeKind kind, decimal amount, decimal insurance, decimal tax) => k.Pit.AddIncomeAsync(k.Maker, new(h.Partner[who], kind, D(5, 10), amount, insurance, tax, "Thu nhập thử"));
        await Income("NV01", PitIncomeKind.Other, 600_000_000, 10_000_000, 60_000_000);
        await Income("NV01", PitIncomeKind.PriorOrganisation, 90_000_000, 5_000_000, 4_000_000);
        await Income("NV02", PitIncomeKind.Other, 20_000_000, 0, 4_000_000);
        await Income("NV03", PitIncomeKind.Other, 50_000_000, 2_000_000, 1_000_000);
        await k.Pit.AddDependantAsync(k.Maker, new(h.Partner["NV01"], "Con thứ nhất", "Con", new(2024, 3, 1), D(6, 15), "8000000101"));
        await k.Pit.AddDependantAsync(k.Maker, new(h.Partner["NV03"], "Mẹ", "Mẹ", D(4, 1), null));
        return k;
    }

    /// <summary>Từ thiện trừ đủ, hưu trí tự nguyện trừ tối đa 3 triệu mỗi tháng: cùng một số ở quyết toán năm, tờ khai và bảng kê 05-1.</summary>
    [Fact]
    public async Task CharityAndPension_ReduceTheYearBase_OnTheReturnAndTheList()
    {
        using var k = await PeopleAsync();
        var h = k.H;
        var before = (await k.Pit.YearAsync(k.Maker, 2026)).People.Single(p => p.Code == "NV01");
        PitIncomeInput Relief(PitIncomeKind kind, int month, decimal amount, string? basis) => new(h.Partner["NV01"], kind, D(month, 12), amount, 0, 0, "Khoản giảm trừ thử", LegalBasis: basis);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Pit.AddIncomeAsync(k.Maker, Relief(PitIncomeKind.Charity, 5, 1, null))));                 // thiếu chứng từ
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Pit.AddIncomeAsync(k.Maker, Relief(PitIncomeKind.Charity, 5, 1, "CT") with { TaxWithheld = 1 })));
        await k.Pit.AddIncomeAsync(k.Maker, Relief(PitIncomeKind.Charity, 5, 20_000_000, "Biên nhận số 01"));
        await k.Pit.AddIncomeAsync(k.Maker, Relief(PitIncomeKind.VoluntaryPension, 5, 5_000_000, "Hợp đồng HT01"));
        await k.Pit.AddIncomeAsync(k.Maker, Relief(PitIncomeKind.VoluntaryPension, 7, 2_000_000, "Hợp đồng HT01"));                                             // tháng không trả thu nhập
        var after = (await k.Pit.YearAsync(k.Maker, 2026)).People.Single(p => p.Code == "NV01");
        Assert.Equal((20_000_000m, 5_000_000m, before.TaxableIncome - 25_000_000m), (after.Charity, after.Pension, after.TaxableIncome));
        Assert.Equal(PitCalculator.AnnualTax(TaxFormCatalog.PitFor(2026)!, after.TaxableIncome), after.TaxDue);
        var may = (await k.Pit.PeriodAsync(k.Maker, D(5, 1), D(5, 31))).People.Single(p => p.Code == "NV01");
        Assert.Equal((20_000_000m, 3_000_000m), (may.Charity, may.Pension));

        var d = await k.Tax.CreateAsync(k.Maker, new(Qtt89, D(1, 1), D(12, 31)));
        var one = await k.Apx.GetAsync(k.Maker, d.Head.Id, "05-1/BK-QTT-TNCN@TT89");
        Assert.Equal((20_000_000m, 5_000_000m, after.TaxableIncome, after.TaxDue), (Money(one, 0, 0, "17"), Money(one, 0, 0, "19"), Money(one, 0, 0, "20"), Money(one, 0, 0, "22")));
        Assert.All(one.Reconcile, r => Assert.True(r.Matched, r.Label));                              // so với số đang lưu trên tờ khai 05/QTT
        await k.Tax.CancelAsync(k.Maker, d.Head.Id, d.Head.RowVersion, "Đổi mẫu");
        var d80 = await k.Tax.CreateAsync(k.Maker, new(Qtt80, D(1, 1), D(12, 31), FormReason: "Mẫu điện tử đang dùng"));
        var one80 = await k.Apx.GetAsync(k.Maker, d80.Head.Id, "05-1/BK-QTT-TNCN@TT80");
        Assert.Equal((20_000_000m, 5_000_000m), (Money(one80, 0, 0, "18"), Money(one80, 0, 0, "20")));
        Assert.All(one80.Reconcile, r => Assert.True(r.Matched, r.Label));
    }

    [Fact]
    public async Task PeopleLists_SplitByTaxMethod_AddUpToTheReturn_AndNeedSensitiveView()
    {
        using var k = await PeopleAsync();
        var p = TaxFormCatalog.PitFor(2026)!;
        var d = await k.Tax.CreateAsync(k.Maker, new(Qtt89, D(1, 1), D(12, 31)));
        var one = await k.Apx.GetAsync(k.Maker, d.Head.Id, "05-1/BK-QTT-TNCN@TT89");
        var rows = one.Sections[0].Rows;
        Assert.Equal(["Nhân viên 1", "Nhân viên 3"], rows.Select(r => (string?)r["07"]));
        var deduction = 12 * p.SelfDeduction + 6 * p.DependantDeduction;
        Assert.Equal(("8000000011", true, 690_000_000m, 1, deduction, 15_000_000m, 675_000_000m - deduction, 64_000_000m), ((string?)rows[0]["08"], (bool?)rows[0]["10"], Money(one, 0, 0, "12"), (int?)rows[0]["15"], Money(one, 0, 0, "16"), Money(one, 0, 0, "18"), Money(one, 0, 0, "20"), Money(one, 0, 0, "21")));
        var due = PitCalculator.AnnualTax(p, 675_000_000m - deduction);
        Assert.Equal((due, Math.Max(0, 64_000_000m - due), Math.Max(0, due - 64_000_000m)), (Money(one, 0, 0, "22"), Money(one, 0, 0, "23"), Money(one, 0, 0, "24")));
        Assert.Equal((false, 50_000_000m, null, null), ((bool?)rows[1]["10"], Money(one, 0, 1, "12"), Money(one, 0, 1, "22"), Money(one, 0, 1, "24")));   // tự quyết toán: không tính thay
        Assert.Equal((p.SelfDeduction + p.DependantDeduction, Math.Max(0m, 48_000_000m - p.SelfDeduction - p.DependantDeduction)), (Money(one, 0, 1, "16"), Money(one, 0, 1, "20")));   // chỉ tháng có thu nhập
        Assert.Equal((740_000_000m, 65_000_000m), (one.Sections[0].Totals["26"], one.Sections[0].Totals["35"]));
        Assert.Equal((0m, 0m), (Money(one, 0, 0, "17"), one.Sections[0].Totals["31"]));                // chưa khai khoản từ thiện nào
        Assert.Equal((90_000_000m, 5_000_000m, 4_000_000m), (Money(one, 1, 0, "44"), Money(one, 1, 0, "48"), Money(one, 1, 0, "50")));
        Assert.Empty(one.Sections[2].Rows);
        Assert.All(one.Reconcile, r => Assert.True(r.Matched, r.Label));

        var two = await k.Apx.GetAsync(k.Maker, d.Head.Id, "05-2/BK-QTT-TNCN@TT89");
        Assert.Equal(("Nhân viên 2", true, 20_000_000m, 4_000_000m), ((string?)Assert.Single(two.Sections[0].Rows)["07"], (bool?)two.Sections[0].Rows[0]["10"], Money(two, 0, 0, "11"), Money(two, 0, 0, "20")));
        Assert.Equal((670_000_000m, 65_000_000m), (two.Reconcile[0].Appendix, two.Reconcile[1].Appendix));
        Assert.All(two.Reconcile, r => Assert.True(r.Matched, r.Label));
        Assert.Contains(two.Issues, i => i.Contains("1 người chưa có mã số thuế"));

        var three = await k.Apx.GetAsync(k.Maker, d.Head.Id, "05-3/BK-QTT-TNCN@TT89");
        Assert.Equal([("Con thứ nhất", "01/2026", "06/2026"), ("Mẹ", "04/2026", "12/2026")], three.Sections[0].Rows.Select(r => ((string)r["09"]!, (string)r["15"]!, (string)r["16"]!)));
        Assert.Contains(three.Issues, i => i.Contains("người phụ thuộc chưa có mã số thuế"));

        // Mẫu cũ: cột tổ chức trước điều chuyển nằm ngay trong bảng, tổng dùng mã khác.
        var old = await k.Tax.CancelAsync(k.Maker, d.Head.Id, d.Head.RowVersion, "Đổi mẫu");
        var d80 = await k.Tax.CreateAsync(k.Maker, new(Qtt80, D(1, 1), D(12, 31), FormReason: "Mẫu điện tử đang dùng"));
        var one80 = await k.Apx.GetAsync(k.Maker, d80.Head.Id, "05-1/BK-QTT-TNCN@TT80");
        Assert.Equal((90_000_000m, 4_000_000m, 740_000_000m), (Money(one80, 0, 0, "13"), Money(one80, 0, 0, "23"), one80.Sections[0].Totals["28"]));
        Assert.All(one80.Reconcile, r => Assert.True(r.Matched, r.Label));

        var viewer = k.With(k.H.AuditorId, Permissions.ReportView);
        Assert.All(await k.Apx.ListAsync(viewer, d80.Head.Id), a => Assert.False(a.CanOpen));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Apx.GetAsync(viewer, d80.Head.Id, "05-1/BK-QTT-TNCN@TT80")));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => k.Apx.ExportAsync(k.With(k.H.PreparerId, Permissions.ReportView, Permissions.SensitiveView, Permissions.TaxExport, Permissions.DataExport), old.Head.Id, "05-1/BK-QTT-TNCN@TT89")));
    }

    [Fact]
    public async Task PersonWithoutProfile_IsReported_NotHidden()
    {
        using var k = await PeopleAsync();
        await k.Pit.EndAsync(k.Maker, "profile", (await ProfileOf(k, "NV02")), null, "Khai nhầm");
        var d = await k.Tax.CreateAsync(k.Maker, new(Qtt89, D(1, 1), D(12, 31)));
        var two = await k.Apx.GetAsync(k.Maker, d.Head.Id, "05-2/BK-QTT-TNCN@TT89");
        Assert.Empty(two.Sections[0].Rows);
        Assert.Contains(two.Issues, i => i.Contains("NV02") && i.Contains("hồ sơ thuế"));
        Assert.All(two.Reconcile, r => Assert.False(r.Matched));                                      // tờ khai cũng chưa có số: chưa so được
    }

    private static Task<Guid> ProfileOf(Kit k, string who)
    {
        var id = k.H.Partner[who];
        return Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(k.S.Db.PitProfiles.Where(x => x.EmployeeId == id && x.VoidedAt == null).Select(x => x.Id));
    }

    [Fact]
    public async Task Export_RemembersWhatWasExported_AndWarnsWhenNumbersMove()
    {
        using var k = await PeopleAsync();
        var maker = k.With(k.H.PreparerId, Permissions.ReportView, Permissions.TaxPrepare, Permissions.SensitiveView, Permissions.TaxExport, Permissions.DataExport);
        const string key = "05-2/BK-QTT-TNCN@TT89";
        var d = await k.Tax.CreateAsync(maker, new(Qtt89, D(1, 1), D(12, 31)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Apx.ExportAsync(k.Maker, d.Head.Id, key)));
        await k.Apx.ExportAsync(maker, d.Head.Id, key);
        Assert.DoesNotContain((await k.Apx.GetAsync(maker, d.Head.Id, key)).Issues, i => i.Contains("lần xuất"));
        await k.Pit.AddIncomeAsync(maker, new(k.H.Partner["NV02"], PitIncomeKind.Other, D(8, 1), 5_000_000, 0, 1_000_000, "Trả thêm"));
        Assert.Contains((await k.Apx.GetAsync(maker, d.Head.Id, key)).Issues, i => i.Contains("lần xuất"));
        var log = JsonSerializer.Serialize(k.S.Db.TaxDossierEvents.Where(e => e.DossierId == d.Head.Id).ToList());
        Assert.DoesNotContain("Nhân viên", log); Assert.DoesNotContain("NV02", log);
    }

    /// <summary>Mã trong phụ lục trùng mã của tờ khai chính ([04], [22]…): không được làm mất hay ghi đè số của tờ khai chính.</summary>
    [Fact]
    public async Task Xml_AppendixCodesDoNotDisturbTheMainForm_AndRowsAreCompared()
    {
        using var k = await PeopleAsync();
        var d = await k.Tax.CreateAsync(k.Maker, new(Qtt89, D(1, 1), D(12, 31)));
        var due = Amount(d, "40")!.Value.ToString("0");
        string Row(string mst, string income, string tax) => $"<CTiet><ct07>Tên</ct07><ct08>{mst}</ct08><ct12>{income}</ct12><ct21>{tax}</ct21></CTiet>";
        var xml = $"<HSoThueDTu><CTieuTKhaiChinh><ct40>{due}</ct40><ct22>670000000</ct22></CTieuTKhaiChinh><PLuc><PL05_1_BK_QTT_TNCN><BKe>{Row("8000000011", "690000000", "64000000")}{Row("8000000033", "49000000", "1000000")}{Row("8000000099", "1", "0")}</BKe><ct22>999</ct22><ct26>740000000</ct26></PL05_1_BK_QTT_TNCN><PL09_KHAC><ct04>5</ct04></PL09_KHAC></PLuc></HSoThueDTu>";
        var r = await k.Apx.CompareXmlAsync(k.Maker, d.Head.Id, xml);
        Assert.DoesNotContain(r.Main.Differences, x => x.Code is "22" or "40");
        Assert.DoesNotContain(r.Main.Warnings, w => w.Contains("Bỏ qua các mã lặp"));
        var a = Assert.Single(r.Appendices);
        Assert.Equal(("05-1/BK-QTT-TNCN", 3, 3), (a.Code, a.FileRows, a.DraftRows));
        Assert.Contains(a.Differences, x => x is { Row: "8000000033", Code: "12", Draft: 50_000_000m, File: 49_000_000m });
        Assert.DoesNotContain(a.Differences, x => x is { Row: "8000000011", Code: "12" or "21" });
        Assert.Contains(a.Differences, x => x is { Row: "8000000011", Code: "18", File: null });      // ô thiếu trong tệp mà phần mềm có số là lệch
        Assert.Contains(a.Warnings, w => w.Contains("8000000099") && w.Contains("chỉ có trong tệp")); Assert.Contains(a.Warnings, w => w.Contains("không có dòng 8000000011"));   // bảng điều chuyển thiếu trong tệp
        Assert.Contains(r.Main.Warnings, w => w.Contains("PL09_KHAC"));
        var viewer = k.With(k.H.AuditorId, Permissions.ReportView);
        var hidden = await k.Apx.CompareXmlAsync(viewer, d.Head.Id, xml);
        Assert.Empty(hidden.Appendices); Assert.Contains(hidden.Main.Warnings, w => w.Contains("quyền xem"));
    }

    [Fact]
    public async Task DraftXml_ReadsBackWithoutDifferences_AndIsMarkedNotForFiling()
    {
        using var k = await PeopleAsync();
        await k.S.Setup.UpdateCompanyProfileAsync(k.H.AdminId, k.H.CompanyId, "Công ty kiểm thử", "0101234567");
        var maker = k.With(k.H.PreparerId, Permissions.ReportView, Permissions.TaxPrepare, Permissions.SensitiveView, Permissions.TaxExport, Permissions.DataExport);
        var d = await k.Tax.CreateAsync(maker, new(Qtt89, D(1, 1), D(12, 31)));
        var xml = (await k.Apx.ExportXmlAsync(maker, d.Head.Id)).Xml;
        Assert.Contains("BanNhapDoiChieu", xml); Assert.Contains("không dùng để nộp", xml); Assert.DoesNotContain("HSoThueDTu", xml);
        var r = await k.Apx.CompareXmlAsync(maker, d.Head.Id, xml);
        Assert.Empty(r.Main.Differences); Assert.Equal(3, r.Appendices.Count);
        Assert.All(r.Appendices, a => { Assert.Empty(a.Differences); Assert.Equal(a.DraftRows, a.FileRows); });
        var noPeople = k.With(k.H.PreparerId, Permissions.ReportView, Permissions.TaxExport, Permissions.DataExport);
        Assert.DoesNotContain("Nhân viên", (await k.Apx.ExportXmlAsync(noPeople, d.Head.Id)).Xml);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Apx.ExportXmlAsync(k.Maker, d.Head.Id)));
    }
}
