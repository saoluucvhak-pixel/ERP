using Hak.Application.Accounting;
using Hak.Application.Banking;
using Hak.Application.Inventory;
using Hak.Application.Printing;
using Hak.Application.Rules;
using Hak.Application.Setup;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Printing;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>V13.6 mục 25, IN01, IN02: số tiền in là tiền thật; chứng từ đã ghi sổ in lại không đổi theo danh mục; mẫu in có phiên bản và ngày áp dụng.</summary>
public class PrintingTests
{
    private static readonly DateOnly Mar10 = new(2026, 3, 10);
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    [Fact]
    public async Task PrintedCash_IsWhatReallyMoved_NotTheVoucherTotal()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var usd = (await s.Setup.CreateAccountAsync(h.Admin, "BANKUSD", "Tiền gửi USD", cashKind: CashKind.Bank)).Id;
        // Khách trả 1.000.000, ngân hàng giữ phí 10.000: tiền thật vào là 990.000, tổng Nợ của bút toán là 1.000.000.
        var net = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, Mar10, Mar10, "Khách trả, trừ phí",
            [new(h.Acc["BANK"], Side.Debit, 990_000), new(h.Acc["EXP"], Side.Debit, 10_000), new(h.Acc["AR"], Side.Credit, 1_000_000, h.Partner["KH01"])]));
        Assert.Equal(1_000_000m, net.TotalDebit);
        var data = await s.PrintData.GetAsync(h.Auditor, "voucher", net.Id);
        Assert.Equal((true, 990_000m, null), (data.Money!.Inward, data.Money.Amount, data.Money.Currency));

        var foreign = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, Mar10, Mar10, "Thu 40 USD",
            [new(usd, Side.Debit, 1_008_000, null, "USD", 40, 25_200), new(h.Acc["AR"], Side.Credit, 1_000_000, h.Partner["KH01"]), new(h.Acc["REV"], Side.Credit, 8_000)]));
        var money = (await s.PrintData.GetAsync(h.Auditor, "voucher", foreign.Id)).Money!;
        Assert.Equal((1_008_000m, "USD", "Đô la Mỹ", 40m, 25_200m), (money.Amount, money.Currency, money.CurrencyName, money.ForeignAmount, money.Rate));

        // Chuyển tiền nội bộ và bút toán không có dòng tiền: không có số tiền thu, chi để ghi.
        var transfer = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, Mar10, Mar10, "Chuyển nội bộ", [new(h.Acc["BANK2"], Side.Debit, 100_000), new(h.Acc["BANK"], Side.Credit, 100_000)]));
        Assert.Null((await s.PrintData.GetAsync(h.Auditor, "voucher", transfer.Id)).Money);
        Assert.Null((await s.PrintData.GetAsync(h.Auditor, "voucher", (await h.PostedAsync(s, h.Sale(1_000)))!.Id)).Money);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.PrintData.GetAsync(h.Auditor with { Permissions = new HashSet<string> { Permissions.ReportView } }, "voucher", net.Id)));
    }

    [Fact]
    public async Task PostedVoucher_ReprintsWithTheNamesOfItsPostingTime()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await Phase2Fixture.ConfigureAsync(h, s);
        await s.Setup.UpdateCompanyProfileAsync(h.AdminId, h.CompanyId, "Công ty Tên Cũ", "0400000001", "Địa chỉ cũ");
        var doc = new BusinessDocument(VoucherTypes.CashReceipt, "CUSTOMER_RECEIPT", Mar10, Mar10, "Khách trả tiền", h.Partner["KH01"], h.Acc["CASH"],
            [new BusinessDocumentLine(500_000)], CounterpartyName: "Nguyễn Văn A", AttachedCount: 2);
        var posted = await Phase2Fixture.PostDocAsync(h, s, doc);
        var draft = await s.Documents.CreateAsync(h.Preparer, doc with { AttachedCount = null });
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Documents.CreateAsync(h.Preparer, doc with { AttachedCount = -1 })));

        await s.Setup.UpdateCompanyProfileAsync(h.AdminId, h.CompanyId, "Công ty Tên Mới", "0400000001", "Địa chỉ mới");
        var kh = await s.Db.BusinessPartners.FirstAsync(p => p.Id == h.Partner["KH01"]);
        (kh.Name, kh.Address) = ("Khách đổi tên", "Địa chỉ khách mới");
        await s.Db.SaveChangesAsync();

        var old = await s.PrintData.GetAsync(h.Auditor, "voucher", posted.Id);
        Assert.True(old.FactsFrozen);
        Assert.Equal(("Công ty Tên Cũ", "Địa chỉ cũ", "Khách hàng 1", 2), (old.Facts.Company.Name, old.Facts.Company.Address, old.Facts.Partners[h.Partner["KH01"]].Name, old.AttachedCount));
        Assert.Equal(500_000m, old.Money!.Amount);
        var now = await s.PrintData.GetAsync(h.Auditor, "voucher", draft.Id);
        Assert.Equal((false, false, "Công ty Tên Mới", "Khách đổi tên", null), (now.FactsFrozen, now.Legacy, now.Facts.Company.Name, now.Facts.Partners[h.Partner["KH01"]].Name, now.AttachedCount));

        // Đảo: bút toán đảo có bản chụp của chính nó; bản gốc giữ nguyên.
        var rev = await s.Engine.ReverseAsync(h.Approver, posted.Id, Mar10, "Nhập nhầm");
        Assert.Equal("Công ty Tên Mới", (await s.PrintData.GetAsync(h.Auditor, "voucher", rev.Id)).Facts.Company.Name);
        Assert.Equal("Công ty Tên Cũ", (await s.PrintData.GetAsync(h.Auditor, "voucher", posted.Id)).Facts.Company.Name);

        // Bản chụp và các ô in trên chứng từ đã ghi sổ không sửa được, kể cả bằng SQL.
        async Task Blocked(FormattableString sql) => Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlAsync(sql))).ToString());
        await Blocked($"UPDATE document_print_facts SET facts_json = '{{}}' WHERE document_id = {posted.Id}");
        await Blocked($"DELETE FROM document_print_facts WHERE document_id = {posted.Id}");
        await Blocked($"UPDATE vouchers SET attached_count = 9 WHERE id = {posted.Id}");
        await Blocked($"UPDATE vouchers SET counterparty_name = 'Người khác' WHERE id = {posted.Id}");
    }

    [Fact]
    public async Task StockAndPaymentOrder_FreezeNames_AndHideValuesFromStockOnlyUsers()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await Phase2Fixture.ConfigureAsync(h, s);
        await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)");
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "K1", "Kho một")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.Fifo, new(2026, 1, 1), "QĐ thử");
        var item = (await s.Stock.CreateItemAsync(h.Admin, "VT", "Vật tư", "cái", "INV")).Id;
        var d = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh, Mar10, Mar10, "Nhập", [new StockLineInput(item, 3, 1_000_000, h.Acc["AP"])], PartnerId: h.Partner["NCC01"]));
        await s.Stock.PostDocumentAsync(h.Approver, d.Id);
        var renamed = await s.Db.Items.FirstAsync(i => i.Id == item); renamed.Name = "Tên khác"; await s.Db.SaveChangesAsync();

        var full = await s.PrintData.GetAsync(h.Auditor, "stock", d.Id);
        var line = Assert.Single(full.StockLines!);
        Assert.Equal(("INV", "AP"), (Assert.Single(full.DebitAccounts), Assert.Single(full.CreditAccounts)));      // đúng tài khoản đã ghi trên sổ cái
        Assert.Equal(("Vật tư", 1_000_000m, 333_333.33m, false), (full.Facts.Items[item].Name, line.Value, line.UnitPrice, full.ValuesHidden));
        var keeper = await s.PrintData.GetAsync(h.Preparer with { Permissions = new HashSet<string> { Permissions.StockDocument } }, "stock", d.Id);
        Assert.True(keeper.ValuesHidden);
        Assert.Equal((null, null), (keeper.StockLines![0].Value, keeper.StockLines[0].UnitPrice));
        Assert.Empty(keeper.Facts.Accounts);
        Assert.Empty(keeper.DebitAccounts.Concat(keeper.CreditAccounts));
        var rev = await s.Stock.ReverseDocumentAsync(h.Approver, d.Id, Mar10, "Nhập nhầm");
        var back = Assert.Single((await s.PrintData.GetAsync(h.Auditor, "stock", rev.Id)).StockLines!);
        Assert.Equal((-3m, -1_000_000m), (back.Quantity, back.Value));
        var draft = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh, Mar10, Mar10, "Nháp", [new StockLineInput(item, 1, 5, h.Acc["AP"])], PartnerId: h.Partner["NCC01"]));
        Assert.Empty((await s.PrintData.GetAsync(h.Auditor, "stock", draft.Id)).DebitAccounts);        // chưa ghi sổ thì chưa có định khoản để in

        s.Db.CompanyBankAccounts.Add(new Hak.Domain.Banking.CompanyBankAccount { Id = Ids.New(), CompanyId = h.CompanyId, AccountId = h.Acc["BANK"], BankName = "NH A", AccountNo = "111", AccountName = "CONG TY CU" });
        await s.Db.SaveChangesAsync();
        var po = await s.PaymentOrders.CreateAsync(h.Preparer, new PaymentOrderInput(h.Acc["BANK"], h.Partner["NCC01"], 2_000_000, Mar10, "Trả tiền", "222", "NH B"));
        await s.PaymentOrders.ApproveAsync(h.Approver, po.Id);
        var bank = await s.Db.CompanyBankAccounts.FirstAsync(); bank.AccountNo = "999"; await s.Db.SaveChangesAsync();
        var order = await s.PrintData.GetAsync(h.Auditor, "payment", po.Id);
        Assert.Equal(("111", true, 2_000_000m), (order.Facts.Payer!.AccountNo, order.FactsFrozen, order.Money!.Amount));
    }

    [Fact]
    public async Task Templates_ApprovedVersionIsFrozen_AndChosenByDocumentDate()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Clock.UtcNow = new DateTime(2026, 3, 9, 18, 0, 0, DateTimeKind.Utc);      // 10/03/2026 01:00 giờ Việt Nam
        var layout = new PrintLayout(Paper: "A5", Footer: "Lưu tại phòng kế toán", Signers: [new("Giám đốc", "(Ký)"), new("Thủ quỹ", "")]);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.PrintTemplates.CreateAsync(h.Auditor, "cash", "Mẫu A5", layout)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.PrintTemplates.CreateAsync(h.Admin, "statements", "Sửa BCTC", layout)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.PrintTemplates.CreateAsync(h.Admin, "cash", "Chữ nhỏ", layout with { FontSize = 6.5m })));
        var t = await s.PrintTemplates.CreateAsync(h.Admin, "cash", "Mẫu A5", layout);
        Assert.Equal(("A4", Hak.Application.Printing.PrintTemplateService.StandardName), await ActiveAsync(Mar10));

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.PrintTemplates.ApproveAsync(h.Approver, t.Id, 1, new(2026, 3, 9))));    // không lùi ngày: đổi bản in cũ
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => s.PrintTemplates.ApproveAsync(h.Admin with { Permissions = h.Approver.Permissions }, t.Id, 1, Mar10)));
        await s.PrintTemplates.ApproveAsync(h.Approver, t.Id, 1, Mar10);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.PrintTemplates.UpdateAsync(h.Admin, t.Id, 2, "Đổi", layout)));
        Assert.Equal("A5", (await ActiveAsync(Mar10)).Paper);
        Assert.Equal("A4", (await ActiveAsync(new(2026, 3, 9))).Paper);
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlAsync($"UPDATE print_templates SET layout_json = '{{}}' WHERE id = {t.Id}"))).ToString());

        h.Clock.UtcNow = new DateTime(2026, 3, 20, 3, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1, await s.PrintTemplates.UseStandardAsync(h.Approver, "cash"));
        Assert.Equal("A4", (await ActiveAsync(new(2026, 3, 20))).Paper);
        Assert.Equal("A5", (await ActiveAsync(new(2026, 3, 19))).Paper);     // chứng từ cũ vẫn in như đã in
        var row = Assert.Single(await s.PrintTemplates.ListAsync(h.Admin));
        Assert.Equal(("Retired", false, 2), (row.Status, row.InUse, row.Layout.Signers!.Count));

        async Task<(string Paper, string Name)> ActiveAsync(DateOnly d) { var (l, n) = await s.PrintTemplates.ActiveAsync(h.CompanyId, "cash", d); return (l.Paper, n); }
    }

    /// <summary>Biểu mẫu không có bản chụp riêng: lấy đúng mẫu công ty của loại đó và chế độ của năm chứa ngày chứng từ; loại lạ bị từ chối.</summary>
    [Theory]
    [InlineData("TT99", "99/2025/TT-BTC", "TT99")]
    [InlineData("TT133", "133/2016/TT-BTC", "TT133")]
    public async Task Forms_CarryTheRegimeOfTheirYear_AndTheirOwnTemplate(string code, string document, string family)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var regime = (await s.Setup.CreateRegimeVersionAsync(h.AdminId, code, "Chế độ thử", "1", new(2026, 1, 1), null, [new LegalSourceInput("FINANCIAL_STATEMENTS", document, null, null, null)])).Id;
        await h.UseBareCompanyAsync("MAUIN", regime, new(2026, 1, 1));
        foreach (var kind in PrintCatalog.Forms.Select(f => f.No))
            Assert.Equal(family, (await s.PrintData.FormAsync(h.Auditor, kind, Mar10)).Regime);
        h.Clock.UtcNow = new DateTime(2026, 3, 9, 18, 0, 0, DateTimeKind.Utc);
        var t = await s.PrintTemplates.CreateAsync(h.Admin, "08a-TT", "Kiểm kê A5", new PrintLayout(Paper: "A5"));
        await s.PrintTemplates.ApproveAsync(h.Approver, t.Id, 1, Mar10);
        Assert.Equal("A5", (await s.PrintData.FormAsync(h.Auditor, "08a-TT", Mar10)).Layout.Paper);
        Assert.Equal("A4", (await s.PrintData.FormAsync(h.Auditor, "08a-TT", Mar10.AddDays(-1))).Layout.Paper);
        Assert.Equal("A4", (await s.PrintData.FormAsync(h.Auditor, "03-TT", Mar10)).Layout.Paper);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.PrintData.FormAsync(h.Auditor, "statements", Mar10)));
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Png2 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9];

    [Fact]
    public async Task Logo_FollowsTheApprovedTemplateOfTheDocumentDate_AndNeverChanges()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Clock.UtcNow = new DateTime(2026, 3, 9, 18, 0, 0, DateTimeKind.Utc);      // 10/03/2026 giờ Việt Nam
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.PrintTemplates.AddLogoAsync(h.Auditor, "Logo", Png)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.PrintTemplates.AddLogoAsync(h.Admin, "Logo", "<svg onload='x'/>"u8.ToArray())));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.PrintTemplates.AddLogoAsync(h.Admin, "Logo", [.. Png, .. new byte[PrintLogo.MaxBytes]])));
        var first = await s.PrintTemplates.AddLogoAsync(h.Admin, "Logo cũ", Png);
        Assert.Equal(first.Id, (await s.PrintTemplates.AddLogoAsync(h.Admin, "Trùng nội dung", Png)).Id);
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => s.PrintTemplates.CreateAsync(h.Admin, "voucher", "Logo lạ", new PrintLayout(LogoId: Guid.NewGuid()))));

        var before = await h.PostedAsync(s, h.Sale(1_000, Mar10.AddDays(-1)));   // ngày trước khi có mẫu
        async Task UseAsync(PrintLogoRow logo, DateOnly from)
        {
            var t = await s.PrintTemplates.CreateAsync(h.Admin, "voucher", logo.Name, new PrintLayout(LogoId: logo.Id));
            await s.PrintTemplates.ApproveAsync(h.Approver, t.Id, 1, from);
        }
        async Task<Voucher> SaleAsync(DateOnly d) => await h.PostedAsync(s, h.Sale(1_000, d));
        await UseAsync(first, Mar10);
        var old = await SaleAsync(Mar10);
        h.Clock.UtcNow = h.Clock.UtcNow.AddDays(1);
        await UseAsync(await s.PrintTemplates.AddLogoAsync(h.Admin, "Logo mới", Png2), Mar10.AddDays(1));
        var later = await SaleAsync(Mar10.AddDays(1));

        async Task<string?> LogoOf(Voucher v) => (await s.PrintData.GetAsync(h.Auditor, "voucher", v.Id)).Logo;
        Assert.True(before.VoucherDate < Mar10);
        Assert.Null(await LogoOf(before));
        Assert.Equal($"data:image/png;base64,{Convert.ToBase64String(Png)}", await LogoOf(old));
        Assert.Equal($"data:image/png;base64,{Convert.ToBase64String(Png2)}", await LogoOf(later));
        Assert.Null((await s.PrintData.TableAsync(h.Auditor)).Logo);
        async Task Blocked(FormattableString sql) => Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlAsync(sql))).ToString());
        await Blocked($"UPDATE print_logos SET name = 'x' WHERE id = {first.Id}");
        await Blocked($"DELETE FROM print_logos WHERE id = {first.Id}");
    }

    [Fact]
    public async Task PersonalChoice_ChangesOnlyTheOwnersPaper_NotTheCompanyTemplateOrOtherPeople()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Clock.UtcNow = new DateTime(2026, 3, 9, 18, 0, 0, DateTimeKind.Utc);
        var t = await s.PrintTemplates.CreateAsync(h.Admin, "voucher", "Mẫu công ty", new PrintLayout(Footer: "Lưu kế toán", Signers: [new("Giám đốc", "")], Copies: 2));
        await s.PrintTemplates.ApproveAsync(h.Approver, t.Id, 1, Mar10);
        var v = await h.PostedAsync(s, h.Sale(1_000, Mar10));

        await s.PrintTemplates.SetPreferenceAsync(h.Preparer, "voucher", new PrintPersonal(Paper: "A5", FontSize: 12, Copies: 1));
        var mine = await s.PrintData.GetAsync(h.Preparer, "voucher", v.Id);
        Assert.Equal(("A5", 12m, 1, "Lưu kế toán", "Giám đốc", true), (mine.Layout.Paper, mine.Layout.FontSize, mine.Layout.Copies, mine.Layout.Footer, mine.Layout.Signers!.Single().Title, mine.Personal));
        var other = await s.PrintData.GetAsync(h.Approver, "voucher", v.Id);
        Assert.Equal(("A4", 10.5m, 2, false), (other.Layout.Paper, other.Layout.FontSize, other.Layout.Copies, other.Personal));
        Assert.Equal("A4", (await s.PrintData.TableAsync(h.Preparer)).Layout.Paper);      // chỉ loại bản in đã chọn
        Assert.Equal(2, (await s.PrintTemplates.ListAsync(h.Admin)).Single().Layout.Copies);

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.PrintTemplates.SetPreferenceAsync(h.Preparer, "voucher", new PrintPersonal(FontSize: 6))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.PrintTemplates.SetPreferenceAsync(h.Preparer, "statements", new PrintPersonal(Paper: "A5"))));
        var row = (await s.PrintTemplates.PreferencesAsync(h.Preparer)).Single(r => r.Kind == "voucher");
        Assert.Equal(("A5", 2), (row.Mine.Paper, row.Company.Copies));
        await s.PrintTemplates.SetPreferenceAsync(h.Preparer, "voucher", new PrintPersonal());
        Assert.Equal(("A4", false), ((await s.PrintData.GetAsync(h.Preparer, "voucher", v.Id)).Layout.Paper, (await s.PrintData.GetAsync(h.Preparer, "voucher", v.Id)).Personal));
        Assert.Equal(0, await s.Db.PrintPreferences.CountAsync());
    }

    /// <summary>Mẫu chứng từ Phụ lục I: chế độ theo năm của ngày lập, mẫu riêng của công ty áp theo đúng số hiệu, loại lạ bị từ chối.</summary>
    [Fact]
    public async Task VoucherForm_KnowsTheRegimeOfItsDate_AndUsesItsOwnTemplate()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var form = await s.PrintData.FormAsync(h.Auditor, "05-TSCĐ", Mar10);
        var regime = (await Hak.Application.Regime.RegimeResolver.AtAsync(s.Db, h.CompanyId, Mar10)).Statements?.Family;
        Assert.Equal((regime, PrintTemplateService.StandardName), (form.Regime, form.LayoutName));
        Assert.False(string.IsNullOrWhiteSpace(form.Facts.Company.Name));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.PrintData.FormAsync(h.Auditor, "99-XX", Mar10)));
        Assert.Equal(29, PrintCatalog.Forms.Count);
        Assert.Equal(PrintCatalog.All.Count, PrintCatalog.All.Select(k => k.Kind).Distinct().Count());
        Assert.All(PrintCatalog.All, k => Assert.True(k.Kind.Length <= 20));
    }
}
