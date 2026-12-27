using System.Text.Json;
using System.Text.Json.Nodes;
using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Backup;
using Hak.Application.Exchange;
using Hak.Application.Forms;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Forms;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Chứng từ ghi nhận số liệu theo mẫu Phụ lục I: lập, chốt, hủy, số lấy từ sổ, quyền xem lương; không tạo bút toán.</summary>
public class FormRecordTests
{
    private static async Task<DomainException> Fails(Func<Task> act) => await Assert.ThrowsAsync<DomainException>(act);
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static Dictionary<string, string?> V(params (string, string?)[] values) => values.ToDictionary(v => v.Item1, v => v.Item2);
    private static FormRecordInput In(string form, DateOnly date, Dictionary<string, string?>? values = null, List<Dictionary<string, string?>>? lines = null, DateOnly? from = null, DateOnly? to = null, string? department = null, Guid? partner = null, Guid? sheet = null, string? voucher = null, long? version = null)
        => new(form, date, from, to, department, partner, sheet, voucher, values ?? [], lines ?? [], version);

    /// <summary>Người có đủ quyền của các mẫu, để thử nghiệp vụ; quyền từng mẫu thử riêng.</summary>
    private static SessionContext With(SessionContext ctx, params string[] permissions) => ctx with { Permissions = permissions.ToHashSet() };
    private static SessionContext All(TestHost h) => With(h.Preparer, Permissions.SensitiveView, Permissions.DataImport, Permissions.ReportView, Permissions.StockDocument, Permissions.CashDocument, Permissions.InvoiceDocument, Permissions.AssetManage);

    private static async Task<TestHost> HostAsync()
    {
        var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        foreach (var code in new[] { "NV01", "NV02" }) h.Partner[code] = (await s.Setup.CreatePartnerAsync(h.Admin, code, "Nhân viên " + code, PartnerRoles.Employee)).Id;
        return h;
    }

    private static async Task<FormRecordView> ConfirmedAsync(Scope s, SessionContext ctx, FormRecordInput input)
    {
        var row = await s.Forms.SaveAsync(ctx, null, input);
        await s.Forms.ConfirmAsync(ctx, row.Id, row.RowVersion);
        return await s.Forms.GetAsync(ctx, row.Id);
    }

    [Fact]
    public async Task Bonus_DraftEditedConfirmedVoided_LockedAfterwards_AndNoVoucherIsMade()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var ctx = All(h);
        var row = await s.Forms.SaveAsync(ctx, null, In("02-LĐTL", D(3, 31), null, [V(("employee", h.Partner["NV01"].ToString()), ("rating", "A"), ("amount", "1500000"))], D(1, 1), D(3, 31), " Phân xưởng 1 "));
        Assert.Equal(("BTTH2026-000001", 1_500_000m, FormRecordStatus.Draft, "Phân xưởng 1"), (row.Number, row.Total, row.Status, row.Department));

        // Sửa nháp: đủ phiên bản, thay cả dòng.
        Assert.Equal(ErrorCodes.ConcurrencyConflict, (await Fails(() => s.Forms.SaveAsync(ctx, row.Id, In("02-LĐTL", D(3, 31), from: D(1, 1), to: D(3, 31), version: 9)))).Code);
        var two = new List<Dictionary<string, string?>> { V(("employee", h.Partner["NV01"].ToString()), ("amount", "1500000")), V(("employee", h.Partner["NV02"].ToString()), ("note", "Chờ duyệt")) };
        row = await s.Forms.SaveAsync(ctx, row.Id, In("02-LĐTL", D(3, 31), null, two, D(1, 1), D(3, 31), version: row.RowVersion));
        Assert.Contains("Dòng 2: thiếu Số tiền", (await Fails(() => s.Forms.ConfirmAsync(ctx, row.Id, row.RowVersion))).Message);
        two[1]["amount"] = "2000000.5";
        Assert.Equal(ErrorCodes.AmountPrecision, (await Fails(() => s.Forms.SaveAsync(ctx, row.Id, In("02-LĐTL", D(3, 31), null, two, D(1, 1), D(3, 31), version: row.RowVersion)))).Code);
        s.Db.ChangeTracker.Clear();
        two[1]["amount"] = "2000000";
        row = await s.Forms.SaveAsync(ctx, row.Id, In("02-LĐTL", D(3, 31), null, two, D(1, 1), D(3, 31), version: row.RowVersion));
        row = await s.Forms.ConfirmAsync(ctx, row.Id, row.RowVersion);
        Assert.Equal((FormRecordStatus.Confirmed, 3_500_000m), (row.Status, row.Total));
        var view = await s.Forms.GetAsync(ctx, row.Id);
        Assert.Equal(("NV02", "Nhân viên NV02"), (view.Refs[h.Partner["NV02"]].Code, view.Refs[h.Partner["NV02"]].Name));
        Assert.Equal("Chờ duyệt", view.Lines[1]["note"]);

        // Đã chốt: phần mềm và cơ sở dữ liệu đều chặn sửa, xóa.
        Assert.Equal(ErrorCodes.InvalidStateTransition, (await Fails(() => s.Forms.SaveAsync(ctx, row.Id, In("02-LĐTL", D(3, 31), null, two, D(1, 1), D(3, 31), version: row.RowVersion)))).Code);
        async Task Blocked(FormattableString sql) => Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlAsync(sql))).ToString());
        await Blocked($"UPDATE form_records SET values_json = 'x' WHERE id = {row.Id}");
        await Blocked($"UPDATE form_records SET status = 1 WHERE id = {row.Id}");
        await Blocked($"UPDATE form_record_lines SET values_json = 'x' WHERE record_id = {row.Id}");
        await Blocked($"DELETE FROM form_record_lines WHERE record_id = {row.Id}");
        await Blocked($"DELETE FROM form_records WHERE id = {row.Id}");
        s.Db.ChangeTracker.Clear();
        (await s.Db.FormRecordLines.FirstAsync(l => l.RecordId == row.Id)).ValuesJson = "{}";
        await Assert.ThrowsAnyAsync<Exception>(() => s.Db.SaveChangesAsync());
        s.Db.ChangeTracker.Clear();

        Assert.Equal(ErrorCodes.ReasonRequired, (await Fails(() => s.Forms.VoidAsync(ctx, row.Id, row.RowVersion, " "))).Code);
        await s.Forms.VoidAsync(ctx, row.Id, row.RowVersion, "Sai kỳ");
        Assert.Equal((FormRecordStatus.Voided, "Sai kỳ"), (await s.Forms.ListAsync(ctx, "payroll", D(1, 1), D(12, 31))).Select(r => (r.Status, r.VoidReason!)).Single());
        await Blocked($"UPDATE form_records SET void_reason = 'x' WHERE id = {row.Id}");

        Assert.Equal(0, await s.Db.Vouchers.CountAsync());
        Assert.DoesNotContain("Nhân viên", string.Concat(await s.Db.AuditLogs.Where(a => a.EntityType == "form_record").Select(a => a.DataJson).ToListAsync()));
    }

    [Fact]
    public async Task Permissions_PayrollFormsNeedSensitiveView_OthersFollowTheirModule()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var bonus = In("02-LĐTL", D(3, 31), null, [V(("employee", h.Partner["NV01"].ToString()), ("amount", "1"))], D(1, 1), D(3, 31));
        var id = (await s.Forms.SaveAsync(All(h), null, bonus)).Id;
        var noSalary = With(h.Preparer, Permissions.ReportView, Permissions.DataImport, Permissions.StockDocument);
        foreach (var act in new Func<Task>[] { () => s.Forms.GetAsync(noSalary, id), () => s.Forms.SaveAsync(noSalary, null, bonus), () => s.Forms.ConfirmAsync(noSalary, id, 1), () => s.Forms.VoidAsync(noSalary, id, 1, "x"), () => s.Forms.ListAsync(noSalary, "payroll", D(1, 1), D(12, 31)), () => s.Forms.ForSheetAsync(noSalary, Guid.NewGuid()) })
        {
            Assert.Equal(ErrorCodes.Forbidden, (await Fails(act)).Code);
            s.Db.ChangeTracker.Clear();
        }
        Assert.Equal(ErrorCodes.Forbidden, (await Fails(() => s.Forms.SaveAsync(With(h.Preparer, Permissions.SensitiveView), null, bonus))).Code);
        Assert.Empty(await s.Forms.ListAsync(noSalary, "stock", D(1, 1), D(12, 31)));
        Assert.Equal(ErrorCodes.Forbidden, (await Fails(() => s.Forms.SaveAsync(With(h.Preparer, Permissions.ReportView), null, In("07-TT", D(3, 1))))).Code);

        // Công ty khác không thấy và không dùng được danh mục của công ty này.
        var employee = h.Partner["NV01"];
        await h.UseNewCompanyAsync("TEST02");
        Assert.Equal(ErrorCodes.NotFound, (await Fails(() => s.Forms.GetAsync(All(h), id))).Code);
        Assert.Equal(ErrorCodes.PartnerWrongCompany, (await Fails(() => s.Forms.SaveAsync(All(h), null, In("02-LĐTL", D(3, 31), null, [V(("employee", employee.ToString()))], D(1, 1), D(3, 31))))).Code);
    }

    [Fact]
    public async Task Catalog_GivesOnlyWhatTheFormsOfThatAreaNeed_AndOnlyToTheirReaders()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho");
        await s.Stock.CreateItemAsync(h.Admin, "VT01", "Keo dán", "kg", "INV");

        var stock = await s.Forms.SetupAsync(With(h.Preparer, Permissions.StockDocument), "stock");
        Assert.Equal(["04-VT", "06-VT"], stock.Forms.Select(f => f.No).Order());
        Assert.Equal(("VT01", "kg"), stock.Items.Select(i => (i.Code, i.Unit!)).Single());
        Assert.Empty(stock.Employees); Assert.Empty(stock.Partners); Assert.Empty(stock.Assets); Assert.Empty(stock.CashAccounts);

        var payroll = await s.Forms.SetupAsync(With(h.Preparer, Permissions.SensitiveView), "payroll");
        Assert.Equal(5, payroll.Forms.Count);
        Assert.Contains(payroll.Employees, e => e.Code == "NV01");
        Assert.DoesNotContain(payroll.Employees, e => e.Id == h.Partner["KH01"]);
        Assert.Empty(payroll.Items);

        var money = await s.Forms.SetupAsync(With(h.Preparer, Permissions.CashDocument), "money");
        Assert.DoesNotContain("VND", money.Currencies);
        Assert.Contains(money.CashAccounts, a => a.Code == "CASH");

        Assert.Equal(ErrorCodes.Forbidden, (await Fails(() => s.Forms.SetupAsync(With(h.Preparer, Permissions.ReportView), "payroll"))).Code);
        Assert.Equal(ErrorCodes.NotFound, (await Fails(() => s.Forms.SetupAsync(All(h), "khong-co"))).Code);
    }

    [Fact]
    public async Task Input_IsChecked_UnknownKeysTypesNegativesDuplicatesAndPeriod()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var ctx = All(h);
        async Task Bad(string text, FormRecordInput input) { Assert.Contains(text, (await Fails(() => s.Forms.SaveAsync(ctx, null, input))).Message); s.Db.ChangeTracker.Clear(); }
        await Bad("không có trong mẫu", In("07-TT", D(3, 1), null, [V(("salary", "1"))]));
        await Bad("không phải số", In("07-TT", D(3, 1), null, [V(("quantity", "1,5"))]));
        await Bad("không nhận số âm", In("07-TT", D(3, 1), null, [V(("quantity", "-1"))]));
        await Bad("tối đa 4 chữ số", In("07-TT", D(3, 1), null, [V(("quantity", "1.00001"))]));
        await Bad("ngày không hợp lệ", In("06-LĐTL", D(3, 1), V(("contractDate", "31/03/2026"))));
        await Bad("Nhập kỳ", In("03-LĐTL", D(3, 1)));
        await Bad("không phải nhân viên", In("03-LĐTL", D(3, 1), null, [V(("employee", h.Partner["KH01"].ToString()))], D(3, 1), D(3, 31)));
        await Bad("Không tìm thấy chứng từ", In("07-TT", D(3, 1), voucher: "PC-KHONG-CO"));
        await Bad("mẫu 08a-TT", In("08b-TT", D(3, 1), V(("currency", "VND"))));
        await Bad("tài khoản tiền mặt", In("08b-TT", D(3, 1), V(("account", h.Acc["BANK"].ToString()))));

        var nv = h.Partner["NV01"].ToString();
        var row = await s.Forms.SaveAsync(ctx, null, In("03-LĐTL", D(3, 31), null, [V(("employee", nv), ("weekdayAmount", "10")), V(("employee", nv), ("weekdayAmount", "10"), ("timeOffAmount", "20"))], D(3, 1), D(3, 31)));
        var error = (await Fails(() => s.Forms.ConfirmAsync(ctx, row.Id, row.RowVersion))).Message;
        Assert.Contains("Nhân viên ở dòng 1, 2 bị trùng", error);
        Assert.Contains("Dòng 2: Thực được thanh toán bị âm", error);
    }

    [Fact]
    public async Task ForeignCashCount_TakesTheBookBalanceFromTheLedger_AndFreezesItWhenConfirmed()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var ctx = All(h);
        VoucherInput Usd(DateOnly d, decimal usd, decimal vnd, Side side) => new(VoucherTypes.General, d, d, "Ngoại tệ quỹ",
            [new VoucherLineInput(h.Acc["CASH"], side, vnd, null, "USD", usd, vnd / usd), new VoucherLineInput(h.Acc["EQUITY"], (Side)(-(int)side), vnd)]);
        await h.PostedAsync(s, Usd(D(3, 1), 1000, 25_000_000, Side.Debit));
        await h.PostedAsync(s, Usd(D(3, 5), 100, 2_500_000, Side.Credit));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 2), D(3, 2), "Góp vốn", [new VoucherLineInput(h.Acc["CASH"], Side.Debit, 9_000_000), new VoucherLineInput(h.Acc["EQUITY"], Side.Credit, 9_000_000)]));

        var input = In("08b-TT", D(3, 10), V(("account", h.Acc["CASH"].ToString()), ("currency", "USD")), [V(("name", "Tờ 100"), ("quantity", "8"), ("price", "100")), V(("name", "Tờ 50"), ("quantity", "1"), ("price", "50"))]);
        var source = await s.Forms.SourceAsync(ctx, input);
        Assert.Equal(("900", "22500000"), (source.Values["bookQty"], source.Values["bookAmount"]));
        var row = await s.Forms.SaveAsync(ctx, null, input);
        Assert.Contains("Nhập tỷ giá", (await Fails(() => s.Forms.ConfirmAsync(ctx, row.Id, row.RowVersion))).Message);
        input.Values["rate"] = "25500";
        row = await s.Forms.SaveAsync(ctx, row.Id, input with { RowVersion = row.RowVersion });

        // Phát sinh ghi thêm trước ngày kiểm kê: lúc chốt lấy lại số sổ; sau khi chốt thì giữ nguyên.
        await h.PostedAsync(s, Usd(D(3, 9), 100, 2_550_000, Side.Debit));
        await s.Forms.ConfirmAsync(ctx, row.Id, row.RowVersion);
        await h.PostedAsync(s, Usd(D(3, 9), 100, 2_550_000, Side.Debit));
        var view = await s.Forms.GetAsync(ctx, row.Id);
        Assert.Equal(("1000", "25050000", "850", "21675000", "150", "3375000"), (view.Values["bookQty"], view.Values["bookAmount"], view.Values["countedQty"], view.Values["countedAmount"], view.Values["diffQty"], view.Values["diffAmount"]));
        Assert.Equal("CASH", view.Refs[h.Acc["CASH"]].Code);

        // Vàng tiền tệ: không có loại tiền, số dư cả tài khoản.
        source = await s.Forms.SourceAsync(ctx, In("08b-TT", D(3, 2), V(("account", h.Acc["CASH"].ToString()))));
        Assert.Equal("34000000", source.Values["bookAmount"]);
        Assert.False(source.Values.ContainsKey("bookQty"));
    }

    [Fact]
    public async Task AssetRevaluation_TakesBookValuesFromTheCard_AndLeavesTheCardAlone()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var ctx = All(h);
        foreach (var code in new[] { "FA", "FA_ACC", "DEP_EXP" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code)).Id;
        var bought = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(1, 2), D(1, 2), "Mua máy", [new VoucherLineInput(h.Acc["FA"], Side.Debit, 60_000_000), new VoucherLineInput(h.Acc["AP"], Side.Credit, 60_000_000, h.Partner["NCC01"])]));
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == bought.Id && l.AccountId == h.Acc["FA"] select l.Id).SingleAsync();
        var card = await s.Assets.CreateAsync(h.Preparer, new AssetInput("TS01", "Máy băm", AssetClass.FixedAsset, h.Acc["FA"], h.Acc["FA_ACC"], h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 60, D(1, 2), [new AssetCostSourceInput(line, 60_000_000)]));
        await s.Assets.ActivateAsync(h.Approver, card.Id);

        var values = V(("decisionNo", "12/QĐ"), ("decisionDate", "2026-03-01"), ("decisionOf", "Giám đốc"), ("chairName", "Người A"));
        var early = In("04-TSCĐ", D(1, 1), values, [V(("asset", card.Id.ToString()), ("newCost", "55000000"))]);
        var draft = await s.Forms.SaveAsync(ctx, null, early);
        Assert.Contains("không có trên sổ", (await Fails(() => s.Forms.ConfirmAsync(ctx, draft.Id, draft.RowVersion))).Message);
        s.Db.ChangeTracker.Clear();

        var view = await ConfirmedAsync(s, ctx, In("04-TSCĐ", D(3, 1), values, [V(("asset", card.Id.ToString()), ("bookCost", "1"), ("newCost", "55000000"))], voucher: bought.Number));
        Assert.Equal(("60000000", "0", "-5000000"), (view.Lines[0]["bookCost"], view.Lines[0]["bookWear"], view.Lines[0]["diffCost"]));
        Assert.False(view.Lines[0].ContainsKey("diffWear"));
        Assert.Equal((bought.Number, "FA", "AP"), (view.Voucher!.Number, view.Voucher.DebitAccounts.Single(), view.Voucher.CreditAccounts.Single()));
        s.Db.ChangeTracker.Clear();
        Assert.Equal(60_000_000m, (await s.Assets.BookAsync(ctx, D(3, 1))).Single(a => a.Id == card.Id).OriginalCost);
        Assert.Equal(1, await s.Db.Vouchers.CountAsync());
    }

    [Fact]
    public async Task AgencyStatement_AndCounterCard_CarryForwardFromTheLastConfirmedOne()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var ctx = All(h);
        await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho");
        var item = (await s.Stock.CreateItemAsync(h.Admin, "HH01", "Ván ép", "tấm", "INV")).Id.ToString();
        var values = V(("side", "owner"), ("contractNo", "01/ĐL"), ("contractDate", "2026-01-01"), ("commissionRate", "5"), ("cash", "1000000"));
        var march = await ConfirmedAsync(s, ctx, In("01-BH", D(3, 31), values, [V(("item", item), ("received", "30"), ("sold", "25"), ("price", "100000")), V(("name", "Hàng bán hết"), ("received", "5"), ("sold", "5"), ("price", "10000"))], D(3, 1), D(3, 31), partner: h.Partner["KH01"]));
        Assert.Equal(("Ván ép", "tấm"), (march.Lines[0]["name"], march.Lines[0]["unit"]));
        Assert.Equal("1422500", march.Values["remaining"]);

        var april = In("01-BH", D(4, 30), V(("side", "owner")), null, D(4, 1), D(4, 30), partner: h.Partner["KH01"]);
        var source = await s.Forms.SourceAsync(ctx, april);
        Assert.Equal("1422500", source.Values["prior"]);
        var left = Assert.Single(source.Lines);
        Assert.Equal((item, "5", "100000"), (left["item"], left["opening"], left["price"]));
        Assert.Contains(march.Row.Number, source.Note);
        Assert.Empty((await s.Forms.SourceAsync(ctx, april with { PartnerId = h.Partner["KH02"] })).Lines);
        Assert.Empty((await s.Forms.SourceAsync(ctx, april with { Values = V(("side", "agent")) })).Lines);

        var card = V(("item", item), ("price", "120000"), ("counter", "Quầy 1"));
        await ConfirmedAsync(s, ctx, In("02-BH", D(3, 31), card, [V(("date", "2026-03-01"), ("opening", "10"), ("sold", "4")), V(("date", "2026-03-02"), ("fromStock", "7"), ("sold", "3"))], D(3, 1), D(3, 31)));
        Assert.Equal("10", (await s.Forms.SourceAsync(ctx, In("02-BH", D(4, 30), V(("item", item), ("counter", "Quầy 1")), null, D(4, 1), D(4, 30)))).Lines[0]["opening"]);
        var outside = await s.Forms.SaveAsync(ctx, null, In("02-BH", D(3, 31), card, [V(("date", "2026-04-01"), ("opening", "1"))], D(3, 1), D(3, 31)));
        Assert.Contains("ngày ngoài kỳ", (await Fails(() => s.Forms.ConfirmAsync(ctx, outside.Id, outside.RowVersion))).Message);
        Assert.Equal(0, await s.Db.Vouchers.CountAsync() + await s.Db.StockDocuments.CountAsync());
    }

    [Fact]
    public async Task OtherForms_SaveAndConfirm()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var ctx = All(h);
        await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho");
        var item = (await s.Stock.CreateItemAsync(h.Admin, "VT01", "Keo dán", "kg", "INV")).Id.ToString();
        async Task Check(string total, string prefix, FormRecordInput input)
        {
            var v = await ConfirmedAsync(s, ctx, input);
            Assert.StartsWith(prefix + "2026-", v.Row.Number);
            Assert.Equal(total, v.Row.Total is { } t ? FormCalculator.Text(t) : "");
        }
        await Check("4375000", "BTTN", In("04-LĐTL", D(3, 31), V(("hirer", "Người B"), ("taxRate", "10")), [V(("name", "Người C"), ("work", "Bốc xếp"), ("quantity", "12.5"), ("price", "350000"))], D(3, 1), D(3, 31)));
        await Check("9000000", "HDGK", In("05-LĐTL", D(3, 1), V(("giverName", "A"), ("takerName", "B"), ("method", "Khoán gọn"), ("duration", "1 tháng"), ("work", "Sơn nhà"), ("value", "9000000"))));
        await Check("8000000", "BBTL", In("06-LĐTL", D(3, 31), V(("contractNo", "HDGK2026-000001"), ("contractDate", "2026-03-01"), ("giverName", "A"), ("takerName", "B"), ("done", "Xong 8 phần"), ("value", "8000000"))));
        await Check("", "BKVT", In("04-VT", D(3, 31), null, [V(("item", item), ("keep", "2.5"), ("back", "1"))], department: "Xưởng 1"));
        await Check("200000", "BKMH", In("06-VT", D(3, 31), V(("buyer", "Người D")), [V(("item", item), ("quantity", "4"), ("price", "50000"))]));
        await Check("75000000", "BKTT", In("07-TT", D(3, 31), null, [V(("name", "Vàng SJC"), ("unit", "chỉ"), ("quantity", "10"), ("price", "7500000"))]));
        Assert.Contains("Nhập bộ phận sử dụng", (await Fails(() => ConfirmedAsync(s, ctx, In("04-VT", D(3, 31), null, [V(("item", item), ("keep", "1"))])))).Message);
    }

    [Fact]
    public async Task Migration_DownAndUpAgain_AndMoveToAnotherDatabase()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        await ConfirmedAsync(s, All(h), In("02-LĐTL", D(3, 31), null, [V(("employee", h.Partner["NV01"].ToString()), ("amount", "1500000"))], D(1, 1), D(3, 31)));
        s.Db.ChangeTracker.Clear();

        var file = Path.Combine(TestHost.Root, $"{Guid.NewGuid():N}-forms.db");
        try
        {
            await using (var target = new HakDbContext(HakDb.SqliteOptions(file)))   // khi chạy trên PostgreSQL thì đây là chiều sang SQLite
            {
                await using (var move = await DatabaseMove.StartAsync(s.Db, s.Audit, h.AdminId)) await move.CopyToAsync(target);
                Assert.Equal("{\"amount\":\"1500000\"}", await target.FormRecordLines.Select(l => l.ValuesJson).SingleAsync());
                Assert.Equal((FormRecordStatus.Confirmed, 1_500_000m), await target.FormRecords.Select(r => new { r.Status, r.Total }).AsAsyncEnumerable().Select(r => (r.Status, r.Total!.Value)).SingleAsync());
                await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => target.Database.ExecuteSqlRawAsync("DELETE FROM form_record_lines"));
                await using var there = await DatabaseMove.StartAsync(target, s.Audit.ForDatabase(target), h.AdminId);
                if (h.IsPostgres)
                {
                    using var pg = ScratchPostgresDatabase.Create();
                    await using var back = new HakDbContext(HakDb.PostgresOptions(pg.ConnectionString));
                    await there.CopyToAsync(back);
                    Assert.Equal(1, await back.FormRecordLines.CountAsync());
                }
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); foreach (var f in new[] { file, file + "-wal", file + "-shm" }) if (File.Exists(f)) File.Delete(f); }

        var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(s.Db);
        var migrations = s.Db.Database.GetMigrations().ToList();
        var previous = migrations[migrations.FindIndex(m => m.EndsWith("_Phase52FormRecords", StringComparison.Ordinal)) - 1];
        await migrator.MigrateAsync(previous);
        Assert.Equal(1, await s.Db.BusinessPartners.CountAsync(p => p.Code == "NV01"));
        HakDb.Migrate(s.Db);
        Assert.Empty(await s.Db.Database.GetPendingMigrationsAsync());
        Assert.Equal(0, await s.Db.FormRecords.CountAsync());
        await ConfirmedAsync(s, All(h), In("07-TT", D(3, 31), null, [V(("name", "Vàng"), ("unit", "chỉ"), ("quantity", "1"), ("price", "7500000"))]));
    }
}
