using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Cycles;
using Hak.Application.Fx;
using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Reports;
using Hak.Application.Rules;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Inventory;
using Hak.Domain.Production;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Prompt V13.7 mục 22.3, 22.4 và FX-E: một dây chuyền từ kho, khấu hao, giá thành, tỷ giá tới kết chuyển và báo cáo, trên hệ thống tài khoản và mẫu đi kèm của TT99 và TT133.
/// Mọi số là số minh họa. Đơn vị trong bình luận: triệu đồng.
/// </summary>
public partial class ClosingChain137Tests
{
    private const decimal M = 1_000_000;
    private static readonly DateOnly Mar1 = new(2026, 3, 1), Mar31 = new(2026, 3, 31);
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    private sealed class Books(TestHost h, Scope s, bool tt99) : IDisposable
    {
        public TestHost H => h;
        public Scope S => s;
        public Dictionary<string, Guid> A { get; private set; } = [];
        public Guid Supplier { get; private set; }
        public string Usd => tt99 ? "112" : "1122";
        public string Vnd => tt99 ? "112" : "1121";
        public string Capital => tt99 ? "41111" : "4111";
        public string Revenue => tt99 ? "511" : "5111";
        public string Admin => tt99 ? "6424" : "6422";
        public (string Gain, string Loss) FxLines => tt99 ? ("22", "23") : ("21", "22");
        private string Dir => RegimeSample.LegalDir(tt99 ? "TT99-2025" : "TT133-2016");
        public string Form(string no) => tt99 ? $"B{no}-DN" : no == "01" ? "B01a-DNN" : $"B{no}-DNN";

        public async Task StartAsync()
        {
            var regime = (await s.Setup.CreateRegimeVersionAsync(h.AdminId, tt99 ? "TT99" : "TT133", "Chế độ thử", tt99 ? "2025" : "2016", tt99 ? new(2026, 1, 1) : new(2017, 1, 1), null,
                [new LegalSourceInput("FINANCIAL_STATEMENTS", tt99 ? "99/2025/TT-BTC" : "133/2016/TT-BTC", null, null, null)])).Id;
            await h.UseBareCompanyAsync("CHUOI", regime, new(2026, 1, 1));
            Assert.True((await s.CatalogImport.ImportAccountsAsync(h.Admin, RegimeSample.ChartRows(Dir), commit: true)).Committed);
            A = await s.Db.Accounts.AsNoTracking().Where(a => a.CompanyId == h.CompanyId).ToDictionaryAsync(a => a.Code, a => a.Id);
            Supplier = (await s.Setup.CreatePartnerAsync(h.Preparer, "NCC", "Nhà cung cấp thử", PartnerRoles.Supplier)).Id;
            await s.Rules.SetRoleMappingAsync(h.Admin, FxService.RevaluationRole, "413");
            if (tt99) foreach (var (role, code) in new[] { (FxService.UnrealizedGainRole, "515"), (FxService.UnrealizedLossRole, "635") }) await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
            await s.Rules.SetRoleMappingAsync(h.Admin, "COGS", "632");
            foreach (var no in new[] { "01", "02", "03" })
                await s.Reports.SaveDraftAsync(h.Preparer, JsonSerializer.Deserialize<ReportDefinitionInput>(File.ReadAllText(Path.Combine(Dir, $"mau-{Form(no)}.json")), ReportService.Json)!);
            await RulesAsync();
        }

        /// <summary>Bộ quy tắc của công ty tập hợp chi phí ở 621, 622, 627: thêm bước chuyển sang 154 vào trước các bước kết quả.</summary>
        public Task CollectCostsAsync() => RulesAsync(new ClosingStepInput("Chi phí sản xuất", "621,622,627", "154"));

        private async Task RulesAsync(params ClosingStepInput[] first)
        {
            await s.Closing.ActivateRuleSetAsync(h.Admin, (await s.Closing.CreateRuleSetAsync(h.Admin, "KC", new(2026, 1, 1), null,
                [.. first, new("Chênh lệch tỷ giá", "413", "515", "635"), new("Doanh thu", "511,515,711", "911"), new("Chi phí", "632,635,641,642,811,821", "911"), new("Lãi, lỗ", "911", "4212")])).Id);
        }

        public VoucherLineInput D(string account, decimal amount, Guid? partner = null, string? cf = null) => new(A[account], Side.Debit, amount, partner, CashFlowCode: cf);
        public VoucherLineInput C(string account, decimal amount, Guid? partner = null, string? cf = null) => new(A[account], Side.Credit, amount, partner, CashFlowCode: cf);
        public VoucherLineInput Foreign(string account, Side side, decimal usd, decimal rate, Guid? partner = null) => new(A[account], side, usd * rate, partner, "USD", usd, rate);
        public Task<Voucher> PostAsync(DateOnly d, params VoucherLineInput[] lines) => h.PostedAsync(s, new VoucherInput(VoucherTypes.General, d, d, "Nghiệp vụ mẫu", lines));
        public Task<Guid> PeriodAsync(int no) => s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.PeriodNo == no).Select(p => p.Id).SingleAsync();
        public Task<decimal> BalanceAsync(string account) => s.Ledger.AccountBalanceAsync(h.Auditor, A[account], Mar31);

        public async Task<Voucher> CloseAsync(int no, bool production = false)
        {
            var v = await s.Closing.GenerateAsync(h.Preparer, await PeriodAsync(no), production);
            await s.Engine.SubmitAsync(h.Preparer, v.Id); await s.Engine.ApproveAsync(h.Approver, v.Id); await s.Engine.PostAsync(h.Approver, v.Id);
            return v;
        }

        public async Task<Dictionary<string, decimal>> ReportAsync(string no)
        {
            var run = await s.Reports.RunAsync(h.Auditor, (await s.Reports.CurrentTemplateAsync(h.Auditor, Form(no).ToUpperInvariant()))!.Id, Mar1, Mar31);
            Assert.All(run.Lines, l => Assert.True(l.Error is null, $"{run.Code} {l.Code}: {l.Error}"));
            return run.Lines.Where(l => l.Value is not null).ToDictionary(l => l.Code, l => l.Value!.Value);
        }

        /// <summary>
        /// Đoạn cuối của chuỗi: đủ bộ báo cáo năm gồm các bảng B09, chốt, người khác phát hành, rồi mở năm sau. Số trên B09 lấy từ cùng sổ nên phải khớp B01;
        /// bản phát hành không đổi khi năm sau đã có phát sinh.
        /// </summary>
        public async Task IssueYearAndOpenNextAsync(decimal profit, decimal wip, decimal? elements)
        {
            DateOnly from = new(2026, 1, 1), to = new(2026, 12, 31);
            foreach (var file in Directory.GetFiles(Dir, $"mau-B09-{(tt99 ? "DN" : "DNN")}-*.json"))
                await s.Reports.SaveDraftAsync(h.Preparer, JsonSerializer.Deserialize<ReportDefinitionInput>(File.ReadAllText(file), ReportService.Json)!);
            var forms = await s.Db.ReportDefinitions.Where(d => d.CompanyId == h.CompanyId).OrderBy(d => d.Code).Select(d => new { d.Id, d.Code }).ToListAsync();
            foreach (var f in forms) await s.Reports.VerifyAsync(h.Approver, f.Id, "Đối chiếu trong ca thử");
            var notes = new ReportNarrativeService(s.Db, s.Audit, h.Clock);
            await notes.SaveAsync(h.Preparer, new NarrativeInput(from, to, "I", "Đặc điểm hoạt động", "Lời thuyết minh thử"), null);
            var note = (await notes.ListAsync(h.Preparer, from, to)).Single();
            await notes.ApproveAsync(h.Approver, note.Id, note.RowVersion);

            var chief = (await s.Setup.CreateUserAsync(h.AdminId, "chot-" + h.CompanyId.ToString("N")[..6], "Người chốt báo cáo", TestHost.Password)).Id;
            await s.Setup.GrantRoleAsync(h.AdminId, chief, h.CompanyId, "CHIEF_ACCOUNTANT");
            var closer = await s.Auth.ResolveContextAsync(chief, h.CompanyId);
            var runs = new Dictionary<string, ReportRun>();
            foreach (var f in forms)
            {
                runs[f.Code] = await s.Reports.RunAsync(closer, f.Id, from, to);
                Assert.All(runs[f.Code].Lines, l => Assert.True(l.Error is null, $"{f.Code} {l.Code}: {l.Error}"));
            }
            decimal Cell(string form, string code) => runs[form].Lines.Single(l => l.Code == code) is var l && l.Value is { } v ? v : l.Values?[0] ?? 0;      // mẫu nhiều cột: cột đầu là số cuối năm
            decimal Of(string no, string code) => Cell(no == "09" ? tt99 ? "B09-DN-V" : "B09-DNN-V" : Form(no).ToUpperInvariant(), code);
            var assets = Of("01", tt99 ? "280" : "200");
            Assert.Equal(assets, Of("01", tt99 ? "440" : "500"));
            Assert.Equal((profit, wip), (Of("02", "50"), await s.Ledger.AccountBalanceAsync(h.Auditor, A["154"], to)));
            Assert.Equal(Of("01", "110"), Of("03", "70"));
            // B09: phần chi tiết của tiền và hàng tồn kho cộng lại đúng chỉ tiêu tương ứng của B01.
            Assert.Equal((Of("01", "110"), Of("01", "140")), (Of("09", "V1.9"), Of("09", tt99 ? "V7.9" : "V4.9")));
            // Chi phí theo yếu tố lấy từ 621, 622, 627: vật liệu 62, nhân công 20, khấu hao cả năm 100, khác 4. Bút toán chuyển sang 154 và lần đảo nó không được tính thêm.
            if (elements is { } e) Assert.Equal(e, Cell("B09-DN-VII", "VII10.9"));

            var pack = (await s.Reports.SnapshotPackageAsync(closer, forms.Select(f => new PackageItem(f.Id, ReportService.ResultHash(runs[f.Code]))).ToList(), from, to, null, null, "Bộ năm 2026", new PackageOptions(ToTaxOffice: false)))[0].PackageId!.Value;
            var review = await s.Reports.ReviewIssueAsync(h.Approver, pack);
            Assert.True(review.Blocking.Count == 0, string.Join(" | ", review.Blocking));
            var issue = await s.Reports.IssuePackageAsync(h.Approver, pack, review.Fingerprint, null, "Năm đầu dùng phần mềm, số năm trước theo báo cáo giấy");

            // Năm sau: số dư nối tiếp, lỗ chuyển sang lợi nhuận năm trước, bản phát hành còn nguyên.
            await s.Setup.CreateFiscalYearAsync(h.Admin, "FY2027", new(2027, 1, 1), new(2027, 12, 31));
            await PostAsync(new(2027, 1, 2), D("4211", -profit), C("4212", -profit));
            await PostAsync(new(2027, 1, 10), D(Vnd, 30 * M, cf: "01"), C(Revenue, 30 * M));
            Assert.Equal((0m, -profit), (await s.Ledger.AccountBalanceAsync(h.Auditor, A["4212"], new(2027, 1, 31)), await s.Ledger.AccountBalanceAsync(h.Auditor, A["4211"], new(2027, 1, 31))));
            var next = await s.Reports.RunAsync(h.Auditor, forms.Single(f => f.Code == Form("01").ToUpperInvariant()).Id, new(2027, 1, 1), new(2027, 12, 31));
            Assert.Equal(assets + 30 * M, next.Lines.Single(l => l.Code == (tt99 ? "280" : "200")).Value);
            var issued = (await s.Reports.PackagesAsync(h.Auditor)).Single(p => p.Id == pack).Issue!;
            Assert.Equal((issue.Id, true, false), (issued.Id, issued.InForce, issued.BooksChanged));
            await LedgerInvariants.AssertAsync(s.Db);
        }

        public PeriodCloseChecklistService Check() => new(s.Db, s.Stock, s.Settlement, s.Assets, s.Loans, new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock), s.Setup, new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock), s.Audit);
        public void Dispose() { s.Dispose(); h.Dispose(); }
    }

    private static async Task<Books> StartAsync(bool tt99)
    {
        var h = await TestHost.CreateAsync(); var b = new Books(h, h.NewScope(), tt99);
        await b.StartAsync();
        return b;
    }

    /// <summary>KC-A, FX-E: tiền USD tăng (lãi) và nợ USD tăng (lỗ) trong cùng một lần đánh giá. Chỉ số thuần vào B02, đúng bên; dòng tiền chỉ chịu phần của tiền.</summary>
    [Theory]
    [InlineData(true, 30, 12)] [InlineData(true, 12, 30)] [InlineData(true, 12, 12)]
    [InlineData(false, 30, 12)] [InlineData(false, 12, 30)] [InlineData(false, 12, 12)]
    public async Task RevaluationAccount_ClosesItsNetBalance_ToIncomeOrExpense(bool tt99, int gain, int loss)
    {
        using var b = await StartAsync(tt99);
        await b.PostAsync(new(2026, 2, 2), b.Foreign(b.Usd, Side.Debit, gain * 1_000, 25_000), b.C(b.Capital, gain * 25 * M));
        await b.PostAsync(new(2026, 2, 3), b.D("156", loss * 25 * M), b.Foreign("331", Side.Credit, loss * 1_000, 25_000, b.Supplier));
        await b.S.Fx.RevalueAsync(b.H.Approver, Mar31, [new FxRate("USD", 26_000, 26_000)], "NH thử");
        var net = gain - loss;
        // TT99 ghi thẳng số thuần vào 515 hoặc 635; TT133 qua 413 rồi mới kết chuyển.
        Assert.Equal(tt99 ? (0m, Math.Min(-net, 0) * M, Math.Max(-net, 0) * M) : (-net * M, 0m, 0m), (await b.BalanceAsync("413"), await b.BalanceAsync("515"), await b.BalanceAsync("635")));

        if (net != 0) await b.CloseAsync(3);
        else Assert.Empty((await b.S.Closing.PreviewInfoAsync(b.H.Auditor, await b.PeriodAsync(3))).Lines);
        Assert.Equal((0m, 0m, 0m, -net * M), (await b.BalanceAsync("413"), await b.BalanceAsync("515"), await b.BalanceAsync("635"), await b.BalanceAsync("4212")));
        var income = await b.ReportAsync("02");
        Assert.Equal((Math.Max(net, 0) * M, Math.Max(-net, 0) * M, net * M), (income[b.FxLines.Gain], income[b.FxLines.Loss], income["50"]));

        var cash = await b.ReportAsync("03");
        Assert.Equal((0m, gain * M), (cash["20"], cash["61"]));        // đánh giá lại công nợ không tạo dòng tiền
        Assert.Equal((await b.ReportAsync("01"))["110"], cash["70"]);
    }

    /// <summary>KC-A: hai tài khoản đích được kiểm như nhau khi lập quy tắc.</summary>
    [Fact]
    public async Task LossTarget_IsValidatedLikeTheMainTarget()
    {
        using var b = await StartAsync(true);
        Task Make(params ClosingStepInput[] steps) => b.S.Closing.CreateRuleSetAsync(b.H.Admin, "THU", new(2026, 1, 1), null, steps);
        Assert.Equal(ErrorCodes.AccountNotFound, await CodeOf(() => Make(new ClosingStepInput("x", "413", "515", "KHONG-CO"))));
        Assert.Equal(ErrorCodes.RuleInvalid, await CodeOf(() => Make(new ClosingStepInput("x", "413,635", "515", "635"))));
        Assert.Equal(ErrorCodes.RuleInvalid, await CodeOf(() => Make(new("Chi phí", "635", "911"), new("Tỷ giá", "413", "515", "635"))));      // 635 đã tất toán ở bước trước
        Assert.Equal("635", (await b.S.Closing.ListRuleSetsAsync(b.H.Auditor)).Single().Steps[0].DebitTargetAccountCode);
    }

    /// <summary>KC-B: kỳ trước chưa kết chuyển thì nói rõ số sẽ dồn sang; ghi thêm sau kết chuyển thì bảng kiểm báo cũ; B02 của kỳ không tính số của kỳ khác.</summary>
    /// <summary>Kết chuyển tính lũy kế: tháng 3 đã kết chuyển cả phần của tháng 2 thì lập bù tháng 2 là tính lãi hai lần. Đảo riêng tháng 2 rồi lập lại thì vẫn được.</summary>
    [Fact]
    public async Task ClosingAnEarlierPeriodLate_DoesNotCountItsResultTwice()
    {
        using var b = await StartAsync(true);
        await b.PostAsync(new(2026, 2, 10), b.D(b.Vnd, 5 * M, cf: "01"), b.C(b.Revenue, 5 * M));
        await b.PostAsync(new(2026, 3, 10), b.D(b.Vnd, 60 * M, cf: "01"), b.C(b.Revenue, 60 * M));
        var feb = await b.PeriodAsync(2);

        // Nháp hai tháng cùng chờ: ghi sổ tháng 3 trước thì nháp tháng 2 không còn đúng.
        var early = await b.S.Closing.GenerateAsync(b.H.Preparer, feb);
        var late = await b.CloseAsync(3);
        Assert.Equal(0m, await b.BalanceAsync(b.Revenue));
        Assert.Equal(ErrorCodes.ClosingOutOfDate, await CodeOf(() => b.S.Engine.SubmitAsync(b.H.Preparer, early.Id)));
        await b.S.Engine.CancelAsync(b.H.Preparer, early.Id, "Lập lại");
        Assert.Equal(ErrorCodes.ClosingOutOfDate, await CodeOf(async () => await b.S.Closing.GenerateAsync(b.H.Preparer, feb)));

        await b.S.Engine.ReverseAsync(b.H.Approver, late.Id, new(2026, 3, 31), "Lập lại theo thứ tự");
        var first = await b.CloseAsync(2);
        await b.CloseAsync(3);
        await b.S.Engine.ReverseAsync(b.H.Approver, first.Id, new(2026, 2, 28), "Kiểm tra lại tháng 2");
        await b.CloseAsync(2);   // tháng 3 không gồm phần của tháng 2 nên lập lại được
        Assert.Equal(0m, await b.BalanceAsync(b.Revenue));
        await LedgerInvariants.AssertAsync(b.S.Db);
    }

    /// <summary>
    /// Tháng 3 đã kết chuyển cả phần tháng 2, rồi ghi thêm doanh thu ngày 31/3: số dư cuối tháng 3 lại đủ nhưng phần tháng 2 đã chuyển rồi, lập bù tháng 2 vẫn bị chặn.
    /// Đảo riêng tháng 2 (sau khi tháng 3 đã lập) thì phần đó ghi sổ sau chứng từ tháng 3 nên lập lại được.
    /// </summary>
    [Fact]
    public async Task ClosingAnEarlierPeriodLate_IsRefused_EvenWhenEntriesBookedAfterTheLaterClosingRefillTheAccount()
    {
        using var b = await StartAsync(true);
        void Tick() => b.H.Clock.UtcNow = b.H.Clock.UtcNow.AddMinutes(1);   // mỗi việc ở một thời điểm sau việc trước, như ngoài thực tế
        await b.PostAsync(new(2026, 2, 10), b.D(b.Vnd, 5 * M, cf: "01"), b.C(b.Revenue, 5 * M)); Tick();
        await b.PostAsync(new(2026, 3, 10), b.D(b.Vnd, 60 * M, cf: "01"), b.C(b.Revenue, 60 * M)); Tick();
        var feb = await b.PeriodAsync(2);
        var late = await b.CloseAsync(3); Tick();
        await b.PostAsync(new(2026, 3, 31), b.D(b.Vnd, 100 * M, cf: "01"), b.C(b.Revenue, 100 * M)); Tick();
        Assert.Equal(ErrorCodes.ClosingOutOfDate, await CodeOf(async () => await b.S.Closing.GenerateAsync(b.H.Preparer, feb)));

        await b.S.Engine.ReverseAsync(b.H.Approver, late.Id, new(2026, 3, 31), "Lập lại theo thứ tự"); Tick();
        var first = await b.CloseAsync(2); Tick();
        await b.CloseAsync(3); Tick();
        Assert.Equal(0m, await b.BalanceAsync(b.Revenue));
        await b.S.Engine.ReverseAsync(b.H.Approver, first.Id, new(2026, 2, 28), "Kiểm tra lại tháng 2"); Tick();
        await b.CloseAsync(2);
        Assert.Equal(0m, await b.BalanceAsync(b.Revenue));
        await LedgerInvariants.AssertAsync(b.S.Db);
    }

    /// <summary>Kỳ sau nữa chỉ mới chuyển chi phí sản xuất: chứng từ đó không chạm doanh thu, nên phần tháng 2 đã nằm trong kết chuyển tháng 3 vẫn được nhận ra.</summary>
    [Fact]
    public async Task ClosingAnEarlierPeriodLate_IsRefused_WhenTheNewestLaterVoucherOnlyMovesProductionCosts()
    {
        using var b = await StartAsync(true); var (h, s) = (b.H, b.S);
        await b.CollectCostsAsync();
        var product = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm", "cái", "155")).Id;
        await new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock).CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", product, b.A["154"], 5 * M));
        void Tick() => h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(1);
        await b.PostAsync(new(2026, 2, 10), b.D(b.Vnd, 5 * M, cf: "01"), b.C(b.Revenue, 5 * M)); Tick();
        await b.PostAsync(new(2026, 3, 10), b.D(b.Vnd, 60 * M, cf: "01"), b.C(b.Revenue, 60 * M)); Tick();
        await b.CloseAsync(3); Tick();
        await b.PostAsync(new(2026, 4, 15), b.D(b.Vnd, 10 * M, cf: "01"), b.C(b.Revenue, 10 * M)); Tick();
        await b.PostAsync(new(2026, 4, 15), b.D("622", 3 * M), b.C("334", 3 * M, b.Supplier)); Tick();
        await b.CloseAsync(4, production: true); Tick();
        Assert.Equal(ErrorCodes.ClosingOutOfDate, await CodeOf(async () => await b.S.Closing.GenerateAsync(b.H.Preparer, await b.PeriodAsync(2))));
    }

    [Fact]
    public async Task PriorBalances_AreShownBeforeClosing_AndLateEntriesMarkTheClosingAsStale()
    {
        using var b = await StartAsync(true);
        Task Sale(DateOnly d, decimal amount) => b.PostAsync(d, b.D(b.Vnd, amount, cf: "01"), b.C(b.Revenue, amount));
        async Task<ClosingPreview> Preview() => await b.S.Closing.PreviewInfoAsync(b.H.Auditor, await b.PeriodAsync(3));
        await Sale(new(2026, 2, 10), 5 * M); await Sale(new(2026, 3, 10), 60 * M);
        var warned = await Preview();
        Assert.Contains("511 dư Có 5.000.000", warned.Warning);
        await b.CloseAsync(2);
        Assert.Null((await Preview()).Warning);
        await b.CloseAsync(3);
        Assert.Empty((await Preview()).Lines);
        Assert.Equal(ErrorCodes.AlreadyClosed, await CodeOf(async () => await b.S.Closing.GenerateAsync(b.H.Preparer, await b.PeriodAsync(3))));
        Assert.Equal(60 * M, (await b.ReportAsync("02"))["01"]);

        // Ghi lùi vào tháng 2 sau khi cả hai tháng đã kết chuyển: cả hai bảng kiểm báo số còn lại, và bản xem trước tháng 3 nêu nguồn.
        await Sale(new(2026, 2, 20), 1 * M);
        foreach (var no in new[] { 2, 3 })
        {
            var item = (await b.Check().ForPeriodAsync(b.H.Auditor, await b.PeriodAsync(no))).Items.Single(i => i.Code == "CLOSING_VOUCHER");
            Assert.Equal(("Confirm", 2 * M), (item.Severity, item.Amount));                 // 511 → 911 → 4212
        }
        Assert.Contains("511 dư Có 1.000.000", (await Preview()).Warning);
        Assert.Equal(60 * M, (await b.ReportAsync("02"))["01"]);
    }

    /// <summary>KC-C, KC-D, KC-E: cùng một dữ liệu, trước và sau khi vật liệu tăng 12. Chênh 12 chia đúng 5 cho hàng đã bán và 7 cho hàng tồn; mọi sổ khớp nhau.</summary>
    /// <remarks><paramref name="collected"/>: chi phí ghi ở 621, 622, 6274, 6277 rồi mới chuyển sang 154 (TT99); mọi số cuối cùng phải bằng đúng khi ghi thẳng vào 154.</remarks>
    [Theory]
    [InlineData(true, false)] [InlineData(false, false)] [InlineData(true, true)]
    public async Task FullChain_ThenMoreMaterial_SplitsTheChangeBetweenSoldAndStock(bool tt99, bool collected)
    {
        using var b = await StartAsync(tt99); var (h, s) = (b.H, b.S);
        var (material, wage, machine, other) = collected ? ("621", "622", "6274", "6277") : ("154", "154", "154", "154");
        if (collected) await b.CollectCostsAsync();
        DateOnly D(int m, int d) => new(2026, m, d);
        // Trước tháng 3: vốn 2.000, dở dang 10, tài sản 600 trong 60 tháng, vật liệu 100 chưa trả tiền, 10.000 USD giá 25.000.
        await b.PostAsync(D(2, 1), b.D(b.Vnd, 1_390 * M, cf: "31"), b.D("154", 10 * M), b.C(b.Capital, 1_400 * M));
        await b.PostAsync(D(2, 1), b.Foreign(b.Usd, Side.Debit, 10_000, 25_000), b.C(b.Capital, 250 * M));
        var asset = b.A.ContainsKey("2111") ? "2111" : b.A.Keys.Where(k => k.StartsWith("211")).Order().Last();
        var bought = await b.PostAsync(D(2, 5), b.D(asset, 600 * M), b.C(b.Vnd, 600 * M, cf: "21"));
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == bought.Id && l.AccountId == b.A[asset] select l.Id).SingleAsync();
        var card = await s.Assets.CreateAsync(h.Preparer, new AssetInput("MAY", "Máy sản xuất", AssetClass.FixedAsset, b.A[asset], b.A["2141"], b.A["154"], ProrationPolicy.FullMonth, 0, 60, Mar1, [new(line, 600 * M)]));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, card.Id, [new(b.A[machine], "Xưởng", 60), new(b.A[b.Admin], "Văn phòng", 40)]);
        await s.Assets.ActivateAsync(h.Approver, card.Id);

        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO", "Kho thử")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.MovingAverage, new(2026, 1, 1), "QĐ thử");
        var raw = (await s.Stock.CreateItemAsync(h.Admin, "VL", "Vật liệu", "kg", "152")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm", "cái", "155")).Id;
        async Task<StockDocument> Move(StockDocumentType type, Guid item, decimal qty, decimal? value, DateOnly d, string counter, Guid? partner = null) => await s.Stock.PostDocumentAsync(h.Approver,
            (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(type, wh, d, d, type.ToString(), [new StockLineInput(item, qty, value, b.A[counter])], PartnerId: partner))).Id);
        await Move(StockDocumentType.Receipt, raw, 100, 100 * M, D(2, 6), "331", b.Supplier);

        // Tháng 3.
        await Move(StockDocumentType.Issue, raw, 50, null, D(3, 2), material);                        // vật liệu 50
        await b.PostAsync(D(3, 5), b.D(wage, 20 * M), b.C("334", 20 * M, b.Supplier));              // lương 20
        await b.PostAsync(D(3, 6), b.D(other, 4 * M), b.C("331", 4 * M, b.Supplier));                // chi phí sản xuất khác 4
        await Move(StockDocumentType.Receipt, product, 12, 60 * M, D(3, 10), "154");                 // 12 thành phẩm, giá tạm 5
        await Move(StockDocumentType.Issue, product, 5, null, D(3, 20), "632");
        await b.PostAsync(D(3, 20), b.D(b.Vnd, 60 * M, cf: "01"), b.C(b.Revenue, 60 * M));
        var march = await b.PeriodAsync(3);
        await s.Assets.RunAsync(h.Approver, march);                                                  // khấu hao 6 vào dở dang, 4 ngoài sản xuất
        await s.Fx.RevalueAsync(h.Approver, Mar31, [new FxRate("USD", 25_200, 25_200)], "NH thử");   // lãi 2
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var obj = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", product, b.A["154"], 5 * M))).Id;

        async Task<(ProductionCostRun Run, Voucher Closing, Voucher? Transfer)> Finish(decimal used, decimal cost, decimal cogs, decimal stock, decimal profit)
        {
            Voucher? transfer = null;
            if (collected)
            {
                // Chưa chuyển thì giá thành thiếu: xem trước nói rõ, ghi sổ bị từ chối.
                Assert.Contains("621 " + used.Vn(), (await costing.PreviewAsync(h.Auditor, obj, march, 0)).Warnings.Single(w => w.Contains("chưa chuyển")));
                Assert.Equal(ErrorCodes.CostingPending, await CodeOf(() => costing.RunAsync(h.Approver, obj, march, 0, "Chưa chuyển")));
                Assert.True((await s.Closing.PreviewInfoAsync(h.Auditor, march)).ProductionPending);
                transfer = await b.CloseAsync(3, production: true);
                Assert.False((await s.Closing.PreviewInfoAsync(h.Auditor, march)).ProductionPending);
                foreach (var a in new[] { "621", "622", "6274", "6277" }) Assert.Equal(0m, await b.BalanceAsync(a));
            }
            var seen = await costing.PreviewAsync(h.Auditor, obj, march, 18 * M);
            Assert.Equal(10 * M, Sum(seen, CostSourceKind.Opening));
            if (collected) Assert.Equal([used, 20 * M, 6 * M, 4 * M], seen.Sources.Where(x => x.VoucherId == transfer!.Id && x.Kind == CostSourceKind.Transfer).Select(x => x.Amount));
            else Assert.Equal((used, 6 * M), (Sum(seen, CostSourceKind.Material), Sum(seen, CostSourceKind.Depreciation)));
            var run = await costing.RunAsync(h.Approver, obj, march, 18 * M, "Kiểm kê dở dang", seen.Fingerprint);
            Assert.Equal((cost, cost / 12), (run.ActualCost, run.UnitCost));
            Assert.NotEmpty(await CodeOf(() => costing.RunAsync(h.Approver, obj, march, 18 * M, "Chạy lại")));      // tính lại cùng đầu vào không ghi thêm
            Assert.Equal((cogs, stock, 18 * M, 4 * M, -10 * M), (await b.BalanceAsync("632"), await b.BalanceAsync("155"), await b.BalanceAsync("154"), await b.BalanceAsync(b.Admin), await b.BalanceAsync("2141")));

            var before = await b.ReportAsync("02");
            var closing = await b.CloseAsync(3);
            var (balance, income, cash) = (await b.ReportAsync("01"), await b.ReportAsync("02"), await b.ReportAsync("03"));
            Assert.Equal(before["11"], income["11"]);
            Assert.Equal((60 * M, cogs, 2 * M, 0m, profit), (income["10"], income["11"], income[b.FxLines.Gain], income[b.FxLines.Loss], income["50"]));
            Assert.Equal(100 * M - used + 18 * M + stock, balance["140"]);
            Assert.Equal(tt99 ? balance["280"] : balance["200"], tt99 ? balance["440"] : balance["500"]);
            Assert.Equal(-profit, await b.BalanceAsync("4212"));
            Assert.Equal((60 * M, 2 * M, balance["110"]), (cash["01"], cash["61"], cash["70"]));      // vật liệu tăng không phải là chi tiền
            Assert.All(await s.Stock.ReconcileAsync(h.Auditor, Mar31), r => Assert.Equal(0m, r.Difference));
            Assert.All(await s.Assets.ReconcileAsync(h.Auditor, Mar31), r => Assert.Equal(0m, r.Difference));
            await LedgerInvariants.AssertAsync(s.Db);
            return (run, closing, transfer);
        }
        static decimal Sum(ProductionCostPreview p, CostSourceKind kind) => p.Sources.Where(x => x.Kind == kind).Sum(x => x.Amount);

        var first = await Finish(50 * M, 72 * M, 30 * M, 42 * M, 28 * M);

        // Sửa trước khóa sổ: hoàn tác ngược thứ tự phụ thuộc, thêm vật liệu 12, chạy lại theo thứ tự thuận.
        await s.Engine.ReverseAsync(h.Approver, first.Closing.Id, Mar31, "Bổ sung vật liệu");
        if (first.Transfer is { } moved) Assert.Equal(ErrorCodes.PeriodCosted, await CodeOf(() => s.Engine.ReverseAsync(h.Approver, moved.Id, Mar31, "Giá thành còn hiệu lực")));
        await costing.ReverseAsync(h.Approver, first.Run.Id, "Bổ sung vật liệu");
        if (first.Transfer is { } old) await s.Engine.ReverseAsync(h.Approver, old.Id, Mar31, "Bổ sung vật liệu");
        await Move(StockDocumentType.Issue, raw, 12, null, D(3, 2), material);
        await Finish(62 * M, 84 * M, 35 * M, 49 * M, 23 * M);

        // Đã khóa kỳ thì không hoàn tác lùi được.
        await s.Setup.LockPeriodAsync(h.Approver, await b.PeriodAsync(1)); await s.Setup.LockPeriodAsync(h.Approver, await b.PeriodAsync(2)); await s.Setup.LockPeriodAsync(h.Approver, march);
        var last = await s.Db.ProductionCostRuns.AsNoTracking().OrderByDescending(r => r.CreatedAt).FirstAsync();
        Assert.NotEmpty(await CodeOf(() => costing.ReverseAsync(h.Approver, last.Id, "x")));
        Assert.NotEmpty(await CodeOf(() => Move(StockDocumentType.Issue, raw, 1, null, D(3, 2), "154")));
        s.Db.ChangeTracker.Clear();

        // Hết năm: khấu hao chín tháng còn lại (54 sản xuất nằm ở dở dang, 36 văn phòng), kết chuyển, khóa sổ.
        var periods = await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId).OrderBy(p => p.PeriodNo).Select(p => p.Id).ToListAsync();
        foreach (var id in periods.Skip(3)) await s.Assets.RunAsync(h.Approver, id);
        if (collected) await b.CloseAsync(12, production: true);
        await b.CloseAsync(12);
        foreach (var id in periods.Skip(3)) await s.Setup.LockPeriodAsync(h.Approver, id);
        await b.IssueYearAndOpenNextAsync(profit: 23 * M - 36 * M, wip: 18 * M + 54 * M, elements: collected ? 186 * M : null);
    }

    /// <summary>Chuyển 621, 622, 627 bằng chính bút toán kết chuyển cả kỳ rồi tính giá thành: đảo bút toán đó khi giá thành còn hiệu lực sẽ làm 154 âm, nên phải hủy lần tính trước.</summary>
    [Fact]
    public async Task ReversingTheFullClosing_IsRefused_WhileItsProductionCostIsCosted()
    {
        using var b = await StartAsync(true); var (h, s) = (b.H, b.S);
        var march = await b.PeriodAsync(3);
        await b.CollectCostsAsync();
        var finished = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO-TP", "Kho")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, finished, CostingMethod.MovingAverage, new(2026, 1, 1), "QĐ thử");
        var product = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm", "cái", "155")).Id;
        await b.PostAsync(new(2026, 3, 5), b.D("622", 60 * M), b.C("334", 60 * M, b.Supplier));
        await s.Stock.PostDocumentAsync(h.Approver, (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, finished, new(2026, 3, 10), new(2026, 3, 10), "x", [new StockLineInput(product, 10, 50 * M, b.A["154"])]))).Id);
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var obj = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", product, b.A["154"], 5 * M))).Id;
        var cls = await b.CloseAsync(3);
        var run = await costing.RunAsync(h.Approver, obj, march, 0, "x");
        Assert.Equal(0m, await b.BalanceAsync("154"));
        Assert.Equal(ErrorCodes.PeriodCosted, await CodeOf(() => s.Engine.ReverseAsync(h.Approver, cls.Id, Mar31, "x")));
        s.Db.ChangeTracker.Clear();
        await costing.ReverseAsync(h.Approver, run.Id, "x");
        await s.Engine.ReverseAsync(h.Approver, cls.Id, Mar31, "x");
        Assert.Equal((-50 * M, 60 * M), (await b.BalanceAsync("154"), await b.BalanceAsync("622")));
        await b.CloseAsync(3, production: true);
        await costing.RunAsync(h.Approver, obj, march, 0, "x");
        Assert.Equal((0m, 0m, 60 * M), (await b.BalanceAsync("154"), await b.BalanceAsync("622"), await b.BalanceAsync("155")));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    /// <summary>Chi phí ghi thêm sau khi đã tính giá thành không được lặng lẽ vào dở dang; vật tư chưa có giá không được chuyển như giá 0.</summary>
    [Fact]
    public async Task ProductionTransfer_IsRefused_WhenIssuesAreUnpriced_OrThePeriodIsAlreadyCosted()
    {
        using var b = await StartAsync(true); var (h, s) = (b.H, b.S);
        var march = await b.PeriodAsync(3);
        // Chưa có đối tượng tính giá thành: 154 chưa phải tài khoản dở dang của ai, không có gì để chuyển riêng.
        await b.CollectCostsAsync();
        Assert.Equal(ErrorCodes.RuleMissing, await CodeOf(() => s.Closing.GenerateAsync(h.Preparer, march, production: true)));

        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO", "Kho thử")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.MonthlyAverage, new(2026, 1, 1), "QĐ thử");
        var finished = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO-TP", "Kho thành phẩm")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, finished, CostingMethod.MovingAverage, new(2026, 1, 1), "QĐ thử");
        var raw = (await s.Stock.CreateItemAsync(h.Admin, "VL", "Vật liệu", "kg", "152")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm", "cái", "155")).Id;
        async Task Move(StockDocumentType type, Guid item, decimal qty, decimal? value, int day, string counter, Guid? partner = null) => await s.Stock.PostDocumentAsync(h.Approver,
            (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(type, item == raw ? wh : finished, new(2026, 3, day), new(2026, 3, day), type.ToString(), [new StockLineInput(item, qty, value, b.A[counter])], PartnerId: partner))).Id);
        await Move(StockDocumentType.Receipt, raw, 100, 100 * M, 2, "331", b.Supplier);
        await Move(StockDocumentType.Issue, raw, 40, null, 3, "621");
        await Move(StockDocumentType.Receipt, product, 10, 50 * M, 10, "154");
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var obj = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", product, b.A["154"], 5 * M))).Id;

        Assert.Equal(ErrorCodes.CostingPending, await CodeOf(() => s.Closing.GenerateAsync(h.Preparer, march, production: true)));
        Assert.Equal(ErrorCodes.CostingPending, await CodeOf(() => costing.PreviewAsync(h.Auditor, obj, march, 0)));
        await s.Stock.RunMonthlyCostingAsync(h.Approver, wh, march);
        // Nháp chuyển lập trước, chi phí ghi thêm sau: nháp cũ không ghi sổ được.
        var stale = await s.Closing.GenerateAsync(h.Preparer, march, production: true);
        await b.PostAsync(new(2026, 3, 20), b.D("622", 20 * M), b.C("334", 20 * M, b.Supplier));
        Assert.Equal(ErrorCodes.ClosingOutOfDate, await CodeOf(() => s.Engine.SubmitAsync(h.Preparer, stale.Id)));
        await s.Engine.CancelAsync(h.Preparer, stale.Id, "Lập lại");
        await b.CloseAsync(3, production: true);
        Assert.Equal(6 * M, (await costing.RunAsync(h.Approver, obj, march, 0, "Không còn dở dang")).UnitCost);

        // Chi phí chung ghi muộn: cả hai đường chuyển đều dừng và bảng kiểm báo, cho tới khi hủy lần tính giá thành.
        await b.PostAsync(new(2026, 3, 25), b.D("6277", 10 * M), b.C("331", 10 * M, b.Supplier));
        Assert.Equal(ErrorCodes.PeriodCosted, await CodeOf(() => s.Closing.GenerateAsync(h.Preparer, march)));
        Assert.Contains("hủy lần tính giá thành", (await b.Check().ForPeriodAsync(h.Auditor, march)).Items.Single(i => i.Code == "CLOSING_VOUCHER").Detail);
        await costing.ReverseAsync(h.Approver, (await costing.RunsAsync(h.Auditor))[0].Id, "Bổ sung chi phí chung");
        await s.Engine.ReverseAsync(h.Approver, (await s.Db.Vouchers.SingleAsync(v => v.SourceSystem == ClosingService.ProductionSourceSystem && v.Status == VoucherStatus.Posted)).Id, Mar31, "Chuyển lại đủ chi phí");
        await b.CloseAsync(3, production: true);
        Assert.Equal(7 * M, (await costing.RunAsync(h.Approver, obj, march, 0, "Tính lại")).UnitCost);
        Assert.Empty((await s.Closing.PreviewInfoAsync(h.Auditor, march)).Lines);      // chưa bán gì nên không còn gì để kết chuyển
        Assert.Equal((0m, 0m, 0m, 0m, 70 * M), (await b.BalanceAsync("621"), await b.BalanceAsync("622"), await b.BalanceAsync("6277"), await b.BalanceAsync("154"), await b.BalanceAsync("155")));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
