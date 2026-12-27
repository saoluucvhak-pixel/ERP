using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Backup;
using Hak.Application.Banking;
using Hak.Application.Exchange;
using Hak.Application.Fx;
using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Reports;
using Hak.Application.Rules;
using Hak.Application.Security;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Diễn tập đưa vào vận hành: trọn một năm tài chính trên hệ thống tài khoản và mẫu TT99 đi kèm. Số dư đầu kỳ → mua, bán, kho, BDMT, ngoại tệ, tài sản, lương, sản xuất → đối chiếu ngân hàng
/// → kết chuyển, khóa sổ → phát hành báo cáo, tờ khai → sao lưu mã hóa, khôi phục sang máy khác kèm secret.key → mở năm sau trên bản đã khôi phục.
/// Mọi số là số minh họa, thuế suất và tỷ lệ bảo hiểm không phải số pháp định.
/// </summary>
public class GoLiveYearTests
{
    private const decimal M = 1_000_000;
    private const string Pass = "dien-tap-van-hanh-2026";
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static readonly DateOnly From = new(2026, 1, 1), To = new(2026, 12, 31);
    private static string N(decimal v) => v.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task OneFullYear_FromOpeningBalancesToTheNextYear_OnARestoredBackup()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Clock.UtcNow = new(2027, 1, 25, 3, 0, 0, DateTimeKind.Utc);
        var work = Path.Combine(TestHost.Root, $"golive-{Guid.NewGuid():N}");
        try
        {
            // ---- Thiết lập: chế độ TT99, hệ thống tài khoản, vai trò, mẫu báo cáo, bộ quy tắc kết chuyển ----
            var dir = RegimeSample.LegalDir("TT99-2025");
            var regime = (await s.Setup.CreateRegimeVersionAsync(h.AdminId, "TT99", "Chế độ kế toán doanh nghiệp", "2025", From, null, [new LegalSourceInput("FINANCIAL_STATEMENTS", "99/2025/TT-BTC", null, null, null)])).Id;
            await h.UseBareCompanyAsync("GOLIVE", regime, From);
            var chief = (await s.Setup.CreateUserAsync(h.AdminId, "ktt2", "Người chốt báo cáo", TestHost.Password)).Id;       // người chốt và người phát hành là hai người
            await s.Setup.GrantRoleAsync(h.AdminId, chief, h.CompanyId, "CHIEF_ACCOUNTANT");
            var closer = await s.Auth.ResolveContextAsync(chief, h.CompanyId);
            Assert.True((await s.CatalogImport.ImportAccountsAsync(h.Admin, RegimeSample.ChartRows(dir), commit: true)).Committed);
            Assert.True((await s.CatalogImport.ImportPartnersAsync(h.Admin, [new(2, "KH", "Khách trong nước", "KH", null), new(3, "KHX", "Khách xuất khẩu", "KH", null), new(4, "NCC", "Nhà cung cấp dăm", "NCC", null), new(5, "NV01", "Nhân viên 1", "NV", null)], commit: true)) is { Committed: true });
            foreach (var (parent, code, name) in new[] { ("112", "1121", "Tiền gửi VND"), ("112", "1122", "Tiền gửi ngoại tệ"), ("331", "3311", "Phải trả người bán"), ("331", "3319", "Hàng về chưa có hóa đơn") })
                await s.Setup.AddChildAccountAsync(h.Admin, await s.Db.Accounts.Where(x => x.CompanyId == h.CompanyId && x.Code == parent).Select(x => x.Id).SingleAsync(), code, name);
            var a = await s.Db.Accounts.AsNoTracking().Where(x => x.CompanyId == h.CompanyId).ToDictionaryAsync(x => x.Code, x => x.Id);
            var p = await s.Db.BusinessPartners.AsNoTracking().Where(x => x.CompanyId == h.CompanyId).ToDictionaryAsync(x => x.Code, x => x.Id);
            foreach (var (role, code) in new[] { ("AR_TRADE", "131"), ("AP_TRADE", "3311"), ("VAT_INPUT", "1331"), ("VAT_OUTPUT", "33311"), ("SALES_REVENUE", "511"), ("COGS", "632"), ("GRNI", "3319"), (FxService.RevaluationRole, "413"), ("FX_REALIZED_GAIN", "515"), ("FX_REALIZED_LOSS", "635"), ("CIT_PAYABLE", "3334"),
                         ("PAYROLL_EXPENSE_GENERAL", "6421"), ("PAYROLL_EXPENSE_PRODUCTION", "154"), ("PAYROLL_PAYABLE", "334"), ("PAYROLL_SI_PAYABLE", "3383"), ("PAYROLL_HI_PAYABLE", "3384"), ("PAYROLL_UI_PAYABLE", "3386"), ("PAYROLL_PIT_PAYABLE", "3335"), ("PAYROLL_UNION_PAYABLE", "3382") })
                await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
            var forms = new List<Guid>();
            foreach (var name in new[] { "B01-DN", "B02-DN", "B03-DN" }.Concat(Directory.GetFiles(dir, "mau-B09-DN-*.json").Select(f => Path.GetFileNameWithoutExtension(f)[4..])))
                forms.Add((await s.Reports.SaveDraftAsync(h.Preparer, JsonSerializer.Deserialize<ReportDefinitionInput>(File.ReadAllText(Path.Combine(dir, $"mau-{name}.json")), ReportService.Json)!)).Id);
            foreach (var id in forms) await s.Reports.VerifyAsync(h.Approver, id, "Đối chiếu trong ca diễn tập");
            await s.Closing.ActivateRuleSetAsync(h.Admin, (await s.Closing.CreateRuleSetAsync(h.Admin, "KC", From, null,
                [new("Chênh lệch tỷ giá", "413", "515", "635"), new("Doanh thu", "511,515,711", "911"), new("Chi phí", "632,635,641,642,811,821", "911"), new("Lãi, lỗ", "911", "4212")])).Id);

            async Task Post(Guid id) { await s.Engine.SubmitAsync(h.Preparer, id); await s.Engine.ApproveAsync(h.Approver, id); await s.Engine.PostAsync(h.Approver, id); }
            VoucherLineInput Dr(string c, decimal v, Guid? partner = null, string? cf = null) => new(a[c], Side.Debit, v, partner, CashFlowCode: cf);
            VoucherLineInput Cr(string c, decimal v, Guid? partner = null, string? cf = null) => new(a[c], Side.Credit, v, partner, CashFlowCode: cf);
            async Task<Voucher> Entry(DateOnly d, string text, params VoucherLineInput[] lines) { var v = await s.Engine.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, d, d, text, lines)); await Post(v.Id); return v; }
            Task<decimal> Balance(string code, DateOnly? at = null) => s.Ledger.AccountBalanceAsync(h.Auditor, a[code], at ?? To);
            var periods = await s.Db.AccountingPeriods.Where(x => x.CompanyId == h.CompanyId).OrderBy(x => x.PeriodNo).Select(x => x.Id).ToListAsync();

            // ---- Số dư đầu kỳ và tồn kho đầu kỳ ----
            var open = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, From, null, [new(2, "1121", Debit: N(5_000 * M)), new(3, "131", "KH", Debit: N(200 * M)), new(4, "3311", "NCC", Credit: N(100 * M)), new(5, "41111", Credit: N(5_100 * M))], commit: true);
            Assert.True(open.Committed); await Post(open.VoucherId!.Value);
            var yard = (await s.Stock.CreateWarehouseAsync(h.Admin, "BAI", "Bãi dăm")).Id; var store = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO", "Kho sản xuất")).Id;
            foreach (var w in new[] { yard, store }) await s.Stock.SetCostingPolicyAsync(h.Admin, w, CostingMethod.MovingAverage, From, "Quyết định thử");
            var chip = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "156")).Id; var raw = (await s.Stock.CreateItemAsync(h.Admin, "VL", "Vật liệu", "kg", "152")).Id; var product = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm", "cái", "155")).Id;
            await s.Dryness.SetItemTracksDrynessAsync(h.Admin, chip, true);
            await s.Dryness.CreateMethodAsync(h.Admin, "DO-KHO", "BDMT = MT × độ khô %", 2, 3, From, "Quyết định thử");
            var stock = await s.CatalogImport.ImportOpeningStockAsync(h.Preparer, From, "41111", null, [new(2, "KHO", "VL", "100", N(100 * M))], commit: true);
            Assert.True(stock.Committed, string.Join("; ", stock.Issues.Select(i => i.Message)));
            foreach (var id in await s.Db.StockDocuments.Where(x => x.CompanyId == h.CompanyId).Select(x => x.Id).ToListAsync()) await s.Stock.PostDocumentAsync(h.Approver, id);

            // ---- Mua dăm theo BDMT, thuế 8%, trả qua ngân hàng; mua tài sản ----
            var inv = new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
            async Task<StockDocument> Move(StockDocumentType type, Guid wh, Guid item, decimal qty, decimal? value, DateOnly d, string counter, string? partner = null) =>
                await s.Stock.PostDocumentAsync(h.Approver, (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(type, wh, d, d, type.ToString(), [new StockLineInput(item, qty, value, a[counter])], PartnerId: partner is null ? null : p[partner]))).Id);
            async Task Invoice(InvoiceKind kind, string partner, string no, DateOnly d, InvoiceLineInput line, decimal? rate = null) => await inv.PostAsync(h.Approver,
                (await inv.CreateAsync(h.Preparer, new InvoiceInput(kind, p[partner], "1C26TAA", no, d, d, "Hóa đơn " + no, [line], DueDate: d.AddDays(30), Currency: rate is null ? null : "USD", ExchangeRate: rate))).Id);
            var receipt = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, yard, D(2, 3), D(2, 3), "Nhập dăm", [new StockLineInput(chip, 200, 290 * M, a["3319"])], PartnerId: p["NCC"]));
            await s.Dryness.RecordAsync(h.Preparer, new MeasurementInput(receipt.Id, 1, 50, EvidenceType.InternalReport, "PĐ-1", D(2, 3)));
            await Invoice(InvoiceKind.Purchase, "NCC", "0000001", D(2, 4), new InvoiceLineInput(3 * M, receipt.Id, 1, Basis: PricingBasis.Bdmt, VatRate: 8));
            if (await s.Db.StockDocuments.AnyAsync(x => x.Id == receipt.Id && x.Status == StockDocumentStatus.Draft)) await s.Stock.PostDocumentAsync(h.Approver, receipt.Id);
            Assert.Equal((300 * M, 24 * M, -424 * M), (await Balance("156", D(2, 28)), await Balance("1331", D(2, 28)), await Balance("3311", D(2, 28))));
            await Entry(D(2, 20), "Trả nhà cung cấp", Dr("3311", 324 * M, p["NCC"]), Cr("1121", 324 * M, cf: "02"));
            var bought = await Entry(D(1, 5), "Mua máy", Dr("211", 600 * M), Cr("1121", 600 * M, cf: "21"));
            var assetLine = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == bought.Id && l.AccountId == a["211"] select l.Id).SingleAsync();
            var card = await s.Assets.CreateAsync(h.Preparer, new AssetInput("MAY", "Máy sản xuất", AssetClass.FixedAsset, a["211"], a["2141"], a["154"], ProrationPolicy.FullMonth, 0, 60, D(1, 5), [new(assetLine, 600 * M)]));
            await s.Assets.SetExpenseSplitsAsync(h.Preparer, card.Id, [new(a["154"], "Xưởng", 60), new(a["6424"], "Văn phòng", 40)]);
            await s.Assets.ActivateAsync(h.Approver, card.Id);

            // ---- Lương tháng 6 từ gói có chữ ký, sản xuất tháng 6 ----
            var secret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            var (keyFile, exchangeId) = (Path.Combine(work, "may-cu", "secret.key"), Guid.NewGuid());
            var master = SecretProtector.LoadOrCreateKey(null, keyFile);
            s.Db.ExchangePartnerKeys.Add(new() { Id = exchangeId, CompanyId = h.CompanyId, SourceSystem = "PAYROLL01", KeyId = "k1", SecretBase64 = Convert.ToBase64String(secret) });
            await s.Db.SaveChangesAsync();
            var sheet = await s.Payroll.ProcessAsync(closer, Payroll(secret), commit: true);
            Assert.True(sheet.VoucherId is not null, string.Join("; ", sheet.Errors.Select(i => i.Message)));
            await Post(sheet.VoucherId!.Value);
            await Entry(D(7, 5), "Trả lương", Dr("334", 17 * M, p["NV01"]), Cr("1121", 17 * M, cf: "03"));
            await Move(StockDocumentType.Issue, store, raw, 50, null, D(6, 2), "154");
            await Move(StockDocumentType.Receipt, store, product, 10, 100 * M, D(6, 20), "154");
            foreach (var id in periods.Take(6)) await s.Assets.RunAsync(h.Approver, id);
            var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
            var made = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", product, a["154"], 10 * M))).Id;
            var wip = await Balance("154", D(6, 30)) + 100 * M;                     // vật liệu 50 + khấu hao 6 × 6 + lương 23,4
            Assert.Equal(50 * M + 36 * M + 23.4m * M, wip);
            var seen = await costing.PreviewAsync(h.Auditor, made, periods[5], 9.4m * M);
            var run = await costing.RunAsync(h.Approver, made, periods[5], 9.4m * M, "Kiểm kê dở dang", seen.Fingerprint);
            Assert.Equal((100 * M, 10 * M), (run.ActualCost, run.UnitCost));

            // ---- Bán trong nước, bán xuất khẩu theo BDMT đo ở tàu, thu ngoại tệ một phần ----
            var sold = await Move(StockDocumentType.Issue, store, product, 6, null, D(8, 10), "632", "KH");
            await Invoice(InvoiceKind.Sales, "KH", "0000101", D(8, 10), new InvoiceLineInput(25 * M, sold.Id, 1, VatRate: 8));
            await Entry(D(9, 1), "Khách trả tiền", Dr("1121", 200 * M, cf: "01"), Cr("131", 200 * M, p["KH"]));
            var shipped = await Move(StockDocumentType.Issue, yard, chip, 100, null, D(10, 5), "632", "KHX");
            await s.Dryness.RecordAsync(h.Preparer, new MeasurementInput(shipped.Id, 1, 52, EvidenceType.Certificate, "CT-01", D(10, 5), "Đơn vị giám định thử", 99));
            await Invoice(InvoiceKind.Sales, "KHX", "0000102", D(10, 6), new InvoiceLineInput(200, shipped.Id, 1, Basis: PricingBasis.Bdmt, VatRate: 0), 25_000);
            var exported = (await s.Db.CommercialInvoices.Include(x => x.Lines).SingleAsync(x => x.InvoiceNo == "0000102")).Lines.Single();
            Assert.Equal(51.48m, exported.BasisQuantity);                                       // 99 MT chứng thư × 52%
            var debt = await (from l in s.Db.JournalLines where l.CompanyId == h.CompanyId && l.AccountId == a["131"] && l.PartnerId == p["KHX"] && l.Side == Side.Debit select l.Id).SingleAsync();
            var usd = 51.48m * 200;                                                      // 10.296 USD
            await Post((await s.FxPayments.CreateDraftAsync(h.Preparer, new FxPaymentInput(D(11, 10), a["1122"], 25_400, "Thu tiền hàng xuất khẩu", [new FxSettleItem(debt, 5_000)]))).Id);
            Assert.Equal(-2 * M, await Balance("515", D(11, 30)));                       // 5.000 × 400

            // ---- Cuối năm: khấu hao, đánh giá lại, khấu trừ thuế, thuế TNDN, kết chuyển ----
            foreach (var id in periods.Skip(6)) await s.Assets.RunAsync(h.Approver, id);
            await s.Fx.RevalueAsync(h.Approver, To, [new FxRate("USD", 25_500, 25_500)], "Ngân hàng thử");
            Assert.Equal(-(5_000 * 100 + (usd - 5_000) * 500), await Balance("515") + 2 * M);   // ghi thẳng doanh thu tài chính, không qua 413
            Assert.Equal(0m, await Balance("413"));
            await Post((await new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock).GenerateAsync(h.Preparer, periods[11], [a["1331"]], [a["33311"]])).Id);
            Assert.Equal((12 * M, 0m), (await Balance("1331"), await Balance("33311")));   // đầu ra 12, đầu vào 24: còn khấu trừ kỳ sau 12
            await Entry(D(12, 31), "Thuế TNDN tạm tính", Dr("82111", 10 * M), Cr("3334", 10 * M));
            var closing = await s.Closing.GenerateAsync(h.Preparer, periods[11]); await Post(closing.Id);
            foreach (var code in new[] { "413", "511", "515", "632", "635", "82111", "911" }) Assert.Equal(0m, await Balance(code));
            var profit = -await Balance("4212");
            var expected = 150 * M + usd * 25_000 - 60 * M - 150 * M                      // doanh thu trừ giá vốn hai lô
                - 12 * 4 * M - 0m + 2 * M + 5_000 * 100 + (usd - 5_000) * 500 - 10 * M;  // khấu hao văn phòng, tỷ giá đã và chưa thực hiện, thuế
            Assert.Equal(expected, profit);

            // ---- Đối chiếu ngân hàng cả năm: từng dòng có số chứng từ làm mã giao dịch ----
            var bank = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where l.AccountId == a["1121"] && e.VoucherType != VoucherTypes.OpeningBalance orderby l.PostingDate, e.VoucherNumber select new { l.PostingDate, l.Side, l.Amount, e.VoucherNumber }).ToListAsync();
            var statement = await s.BankRecon.ImportAsync(h.Approver, new StatementInput(a["1121"], From, To, 5_000 * M, await Balance("1121"), "Sao kê 2026", "sao-ke-2026", bank.Select(l => new StatementLineInput(l.PostingDate, l.Side == Side.Debit ? l.Amount : -l.Amount, l.VoucherNumber, "Giao dịch " + l.VoucherNumber)).ToList()));
            var matched = await s.BankRecon.AutoMatchAsync(h.Approver, statement.Id);
            Assert.Equal((bank.Count, 0, 0), (matched.Matched, matched.Pending, matched.Unmatched));

            // ---- Khóa sổ qua bảng kiểm; mục còn mở phải có lý do, không có mục nào chặn ----
            var check = new PeriodCloseChecklistService(s.Db, s.Stock, s.Settlement, s.Assets, s.Loans, inv, s.Setup, new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock), s.Audit);
            foreach (var id in periods)
            {
                var list = await check.ForPeriodAsync(h.Approver, id);
                Assert.DoesNotContain(list.Items, i => i.Severity == "Blocking");
                await check.LockCheckedAsync(h.Approver, id, list.Items.Where(i => i.Severity == "Confirm").Select(i => new CloseConfirmation(i.Code, "Diễn tập: kết chuyển và khấu trừ một lần cuối năm")).ToList(), list.Fingerprint);
            }
            Assert.NotEmpty((await Assert.ThrowsAsync<DomainException>(() => Entry(D(12, 30), "Ghi sau khóa sổ", Dr("6427", 1), Cr("1121", 1)))).Code);
            s.Db.ChangeTracker.Clear();

            // ---- Báo cáo tài chính: cân đối, chốt nội bộ, người khác phát hành ----
            var balance = await Report(s, h, "B01-DN"); var income = await Report(s, h, "B02-DN"); var cash = await Report(s, h, "B03-DN");
            Assert.Equal(balance["280"], balance["440"]); Assert.Equal(profit, income["60"]);
            Assert.Equal((balance["110"], await Balance("1121") + await Balance("1122")), (cash["70"], balance["110"]));
            var notes = new ReportNarrativeService(s.Db, s.Audit, h.Clock);
            await notes.SaveAsync(h.Preparer, new NarrativeInput(From, To, "I", "Đặc điểm hoạt động", "Lời thuyết minh thử"), null);
            var note = (await notes.ListAsync(h.Preparer, From, To)).Single(); await notes.ApproveAsync(h.Approver, note.Id, note.RowVersion);
            var items = new List<PackageItem>();
            foreach (var id in forms) items.Add(new(id, ReportService.ResultHash(await s.Reports.RunAsync(closer, id, From, To))));
            var pack = (await s.Reports.SnapshotPackageAsync(closer, items, From, To, null, null, "Bộ năm 2026", new PackageOptions(ToTaxOffice: false)))[0].PackageId!.Value;
            var review = await s.Reports.ReviewIssueAsync(h.Approver, pack);
            Assert.True(review.Blocking.Count == 0, string.Join(" | ", review.Blocking));
            var issue = await s.Reports.IssuePackageAsync(h.Approver, pack, review.Fingerprint, null, "Năm đầu dùng phần mềm, số năm trước theo báo cáo giấy");
            Assert.Equal(1, issue.IssueNo);

            // ---- Tờ khai quyết toán TNDN: lập, soát, duyệt (khóa phụ lục), ghi nhận nộp ----
            SessionContext With(Guid user, params string[] rights) => new(user, h.CompanyId, rights.ToHashSet());
            var (maker, reviewer, boss) = (With(h.PreparerId, Permissions.ReportView, Permissions.TaxPrepare), With(h.AuditorId, Permissions.ReportView, Permissions.TaxReview, Permissions.TaxResult), With(h.ApproverId, Permissions.ReportView, Permissions.TaxApprove));
            var pit = new PitService(s.Db, s.Audit, h.Clock); var cit = new CitService(s.Db, s.Audit, h.Clock, s.Reports, new TaxObligationService(s.Db, s.Audit, h.Clock));
            var tax = new TaxDossierService(s.Db, s.Audit, h.Clock, new VatService(s.Db, s.Audit, h.Clock), pit, cit); var appendix = new TaxAppendixService(s.Db, h.Clock, tax, pit, cit);
            await cit.AddUnitAsync(maker, new(2026, Domain.Tax.CitUnitKind.HeadOffice, "Đà Nẵng", 100 * M)); await cit.AddUnitAsync(maker, new(2026, Domain.Tax.CitUnitKind.Dependent, "Nhà máy khác tỉnh", 300 * M));
            var form = await tax.CreateAsync(maker, new("03/TNDN@TT89", From, To));
            Assert.Equal(income["50"], form.Lines.Single(l => l.Code == "A1").Amount);     // lấy đúng lợi nhuận của B02 đã phát hành
            form = await tax.SaveAsync(maker, form.Head.Id, form.Head.RowVersion, [new("C7a", 20, "Thuế suất thử")], null);
            var citDue = form.Lines.Single(l => l.Code == "E1").Amount!.Value;
            Assert.Equal(Math.Round(income["50"] * 0.2m, 0, MidpointRounding.AwayFromZero), Math.Round(citDue, 0, MidpointRounding.AwayFromZero));
            form = await tax.ReviewAsync(reviewer, form.Head.Id, form.Head.RowVersion); form = await tax.ApproveAsync(boss, form.Head.Id, form.Head.RowVersion);
            form = await tax.SubmitAsync(reviewer, form.Head.Id, form.Head.RowVersion, "GIAO-DICH-THU", new(2027, 1, 25, 9, 0, 0, TimeSpan.FromHours(7)), null);
            var split = await appendix.GetAsync(maker, form.Head.Id, "03-8/TNDN@TT89");
            Assert.NotNull(split.Lock); Assert.Equal(citDue, split.Sections[1].Rows.Sum(r => (decimal)r["TAX"]!));
            await LedgerInvariants.AssertAsync(s.Db);

            // ---- Sao lưu mã hóa, khôi phục như trên máy mới, chép kèm secret.key ----
            await SecretProtector.UpgradeStoredKeysAsync(s.Db, new MasterKey(master));
            s.Db.ChangeTracker.Clear();
            Assert.StartsWith("enc1:", await s.Db.ExchangePartnerKeys.Where(k => k.Id == exchangeId).Select(k => k.SecretBase64).SingleAsync());
            var backups = new BackupService(s.Db, s.Audit, h.Clock, new BackupOptions { Directory = Path.Combine(work, "sao-luu"), Iterations = 1_000 });
            var before = await TotalsAsync(s.Db);
            var file = await backups.CreateAsync(h.AdminId, Pass, "Cuối năm 2026");
            await Assert.ThrowsAsync<DomainException>(() => backups.VerifyAsync(h.AdminId, file.FileName, "sai-mat-khau-khong-mo-duoc"));
            var verified = await backups.VerifyAsync(h.AdminId, file.FileName, Pass, restore: true);
            Assert.True(verified.IsValid);
            var newKeyFile = Path.Combine(work, "may-moi", "secret.key"); Directory.CreateDirectory(Path.GetDirectoryName(newKeyFile)!); File.Copy(keyFile, newKeyFile);
            using var copy = h.OpenRestored(verified);
            Assert.Equal(before, await TotalsAsync(copy.Db));
            var sealedSecret = await copy.Db.ExchangePartnerKeys.Where(k => k.Id == exchangeId).Select(k => k.SecretBase64).SingleAsync();
            Assert.Equal(secret, Convert.FromBase64String(SecretProtector.Reveal(sealedSecret, SecretProtector.LoadOrCreateKey(null, newKeyFile))));
            Assert.Throws<InvalidOperationException>(() => SecretProtector.Reveal(sealedSecret, SecretProtector.LoadOrCreateKey(null, Path.Combine(work, "may-quen-khoa", "secret.key"))));   // quên chép khóa thì không mở được

            // ---- Năm 2027 trên bản đã khôi phục: số dư nối tiếp, lợi nhuận chuyển sang năm trước, năm 2026 vẫn khóa ----
            var audit2 = new Hak.Application.Audit.AuditService(copy.Db, h.Clock); var setup2 = new SetupService(copy.Db, audit2, h.Clock, h.Options); var engine2 = new AccountingEngine(copy.Db, audit2, h.Clock, h.Options);
            var (ledger2, reports2) = (new LedgerQueryService(copy.Db), new ReportService(copy.Db, audit2, h.Clock));
            await setup2.CreateFiscalYearAsync(h.Admin, "FY202701", new(2027, 1, 1), new(2027, 12, 31));
            async Task Entry2(DateOnly d, params VoucherLineInput[] lines)
            {
                var v = await engine2.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, d, d, "Năm sau", lines));
                await engine2.SubmitAsync(h.Preparer, v.Id); await engine2.ApproveAsync(h.Approver, v.Id); await engine2.PostAsync(h.Approver, v.Id);
            }
            var opening = await ledger2.TrialBalanceAsync(h.Auditor, new(2027, 1, 1), new(2027, 1, 31));
            Assert.Equal(before.Count(x => x.Value != 0), opening.Rows.Count(r => r.OpeningDebit != r.OpeningCredit));
            Assert.All(opening.Rows, r => Assert.Equal(before.GetValueOrDefault(r.AccountCode), r.OpeningDebit - r.OpeningCredit));
            await Entry2(new(2027, 1, 2), Dr("4212", profit), Cr("4211", profit));
            await Entry2(new(2027, 1, 10), Dr("1121", 30 * M, cf: "01"), Cr("511", 30 * M));
            Assert.Equal((0m, -profit), (await ledger2.AccountBalanceAsync(h.Auditor, a["4212"], new(2027, 1, 31)), await ledger2.AccountBalanceAsync(h.Auditor, a["4211"], new(2027, 1, 31))));
            Assert.NotEmpty((await Assert.ThrowsAsync<DomainException>(() => Entry2(new(2026, 12, 31), Dr("1121", 1), Cr("511", 1)))).Code);
            copy.Db.ChangeTracker.Clear();
            var next = await reports2.RunAsync(h.Auditor, (await reports2.CurrentTemplateAsync(h.Auditor, "B01-DN"))!.Id, new(2027, 1, 1), new(2027, 12, 31));
            Assert.Equal(balance["280"] + 30 * M, next.Lines.Single(l => l.Code == "280").Value);
            Assert.Equal(issue.Id, (await reports2.PackagesAsync(h.Auditor)).Single(x => x.Id == pack).Issue!.Id);   // bản phát hành đi theo bản sao lưu
            await LedgerInvariants.AssertAsync(copy.Db);

            // ---- Doanh nghiệp lớn lên: chuyển trọn dữ liệu sang loại cơ sở dữ liệu còn lại rồi chuyển về, số liệu không đổi ----
            using var pg = TestHost.PostgresServer is null ? null : ScratchPostgresDatabase.Create();
            await using var file1 = new HakDbContext(HakDb.SqliteOptions(Path.Combine(work, "chuyen-1.db")));
            await using var second = new HakDbContext(pg is null ? HakDb.SqliteOptions(Path.Combine(work, "chuyen-2.db")) : HakDb.PostgresOptions(pg.ConnectionString));
            var (all, b01) = (await TotalsAsync(copy.Db), next.Lines.Select(l => (l.Code, l.Value)).ToList());
            await using (var move = await DatabaseMove.StartAsync(copy.Db, audit2, h.AdminId)) await move.CopyToAsync(file1);
            await using (var move = await DatabaseMove.StartAsync(file1, audit2.ForDatabase(file1), h.AdminId)) await move.CopyToAsync(second);
            Assert.Equal(all, await TotalsAsync(second));
            await LedgerInvariants.AssertAsync(second);
            var reports3 = new ReportService(second, audit2.ForDatabase(second), h.Clock);
            Assert.Equal(b01, (await reports3.RunAsync(h.Auditor, (await reports3.CurrentTemplateAsync(h.Auditor, "B01-DN"))!.Id, new(2027, 1, 1), new(2027, 12, 31))).Lines.Select(l => (l.Code, l.Value)));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(work)) Directory.Delete(work, true); }
    }

    private static async Task<Dictionary<string, decimal>> Report(Scope s, TestHost h, string code)
    {
        var run = await s.Reports.RunAsync(h.Auditor, (await s.Reports.CurrentTemplateAsync(h.Auditor, code))!.Id, From, To);
        Assert.All(run.Lines, l => Assert.True(l.Error is null, $"{run.Code} {l.Code}: {l.Error}"));
        return run.Lines.Where(l => l.Value is not null).ToDictionary(l => l.Code, l => l.Value!.Value);
    }

    /// <summary>Số dư từng tài khoản: Nợ dương, Có âm.</summary>
    private static async Task<Dictionary<string, decimal>> TotalsAsync(HakDbContext db)
    {
        var lines = await (from l in db.JournalLines join a in db.Accounts on l.AccountId equals a.Id select new { a.Code, l.Side, l.Amount }).AsNoTracking().ToListAsync();
        return lines.GroupBy(l => l.Code).ToDictionary(g => g.Key, g => g.Sum(l => l.Side == Side.Debit ? l.Amount : -l.Amount));
    }

    private static string Payroll(byte[] secret)
    {
        var pack = new JsonObject
        {
            ["schema_version"] = "1.0", ["package_id"] = "luong-06", ["event_id"] = "evt-luong-06", ["source_system"] = "PAYROLL01", ["company_code"] = "GOLIVE", ["created_at"] = "2026-07-01T09:00:00+07:00", ["document_type"] = "payroll", ["source_id"] = "BL-2026-06", ["source_version"] = "1",
            ["payload"] = new JsonObject
            {
                ["period_from"] = "2026-06-01", ["period_to"] = "2026-06-30", ["posting_date"] = "2026-06-30", ["description"] = "Bảng lương tháng 6",
                ["employees"] = new JsonArray(new JsonObject
                {
                    ["employee_code"] = "NV01", ["expense_group"] = "PRODUCTION", ["gross"] = "20000000", ["net"] = "17000000",
                    ["deductions"] = new JsonObject { ["social_insurance"] = "1600000", ["health_insurance"] = "300000", ["unemployment_insurance"] = "200000", ["personal_income_tax"] = "900000" },
                    ["employer"] = new JsonObject { ["social_insurance"] = "2400000", ["health_insurance"] = "400000", ["unemployment_insurance"] = "200000", ["union_fee"] = "400000" },
                }),
            },
        };
        PackageCrypto.Seal(pack, "k1", secret);
        return pack.ToJsonString();
    }
}
