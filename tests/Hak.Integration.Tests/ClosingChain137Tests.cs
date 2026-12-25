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
public class ClosingChain137Tests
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
            await s.Rules.SetRoleMappingAsync(h.Admin, "COGS", "632");
            foreach (var no in new[] { "01", "02", "03" })
                await s.Reports.SaveDraftAsync(h.Preparer, JsonSerializer.Deserialize<ReportDefinitionInput>(File.ReadAllText(Path.Combine(Dir, $"mau-{Form(no)}.json")), ReportService.Json)!);
            await s.Closing.ActivateRuleSetAsync(h.Admin, (await s.Closing.CreateRuleSetAsync(h.Admin, "KC", new(2026, 1, 1), null,
                [new("Chênh lệch tỷ giá", "413", "515", "635"), new("Doanh thu", "511,515,711", "911"), new("Chi phí", "632,635,641,642,811,821", "911"), new("Lãi, lỗ", "911", "4212")])).Id);
        }

        public VoucherLineInput D(string account, decimal amount, Guid? partner = null, string? cf = null) => new(A[account], Side.Debit, amount, partner, CashFlowCode: cf);
        public VoucherLineInput C(string account, decimal amount, Guid? partner = null, string? cf = null) => new(A[account], Side.Credit, amount, partner, CashFlowCode: cf);
        public VoucherLineInput Foreign(string account, Side side, decimal usd, decimal rate, Guid? partner = null) => new(A[account], side, usd * rate, partner, "USD", usd, rate);
        public Task<Voucher> PostAsync(DateOnly d, params VoucherLineInput[] lines) => h.PostedAsync(s, new VoucherInput(VoucherTypes.General, d, d, "Nghiệp vụ mẫu", lines));
        public Task<Guid> PeriodAsync(int no) => s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.PeriodNo == no).Select(p => p.Id).SingleAsync();
        public Task<decimal> BalanceAsync(string account) => s.Ledger.AccountBalanceAsync(h.Auditor, A[account], Mar31);

        public async Task<Voucher> CloseAsync(int no)
        {
            var v = await s.Closing.GenerateAsync(h.Preparer, await PeriodAsync(no));
            await s.Engine.SubmitAsync(h.Preparer, v.Id); await s.Engine.ApproveAsync(h.Approver, v.Id); await s.Engine.PostAsync(h.Approver, v.Id);
            return v;
        }

        public async Task<Dictionary<string, decimal>> ReportAsync(string no)
        {
            var run = await s.Reports.RunAsync(h.Auditor, (await s.Reports.CurrentTemplateAsync(h.Auditor, Form(no).ToUpperInvariant()))!.Id, Mar1, Mar31);
            Assert.All(run.Lines, l => Assert.True(l.Error is null, $"{run.Code} {l.Code}: {l.Error}"));
            return run.Lines.Where(l => l.Value is not null).ToDictionary(l => l.Code, l => l.Value!.Value);
        }

        public PeriodCloseChecklistService Check() => new(s.Db, s.Stock, s.Settlement, s.Assets, s.Loans, new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock), s.Setup, new VatOffsetService(s.Db, s.Engine), s.Audit);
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
        Assert.Equal(-net * M, await b.BalanceAsync("413"));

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
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task FullChain_ThenMoreMaterial_SplitsTheChangeBetweenSoldAndStock(bool tt99)
    {
        using var b = await StartAsync(tt99); var (h, s) = (b.H, b.S);
        DateOnly D(int m, int d) => new(2026, m, d);
        // Trước tháng 3: vốn 2.000, dở dang 10, tài sản 600 trong 60 tháng, vật liệu 100 chưa trả tiền, 10.000 USD giá 25.000.
        await b.PostAsync(D(2, 1), b.D(b.Vnd, 1_390 * M, cf: "31"), b.D("154", 10 * M), b.C(b.Capital, 1_400 * M));
        await b.PostAsync(D(2, 1), b.Foreign(b.Usd, Side.Debit, 10_000, 25_000), b.C(b.Capital, 250 * M));
        var asset = b.A.ContainsKey("2111") ? "2111" : b.A.Keys.Where(k => k.StartsWith("211")).Order().Last();
        var bought = await b.PostAsync(D(2, 5), b.D(asset, 600 * M), b.C(b.Vnd, 600 * M, cf: "21"));
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == bought.Id && l.AccountId == b.A[asset] select l.Id).SingleAsync();
        var card = await s.Assets.CreateAsync(h.Preparer, new AssetInput("MAY", "Máy sản xuất", AssetClass.FixedAsset, b.A[asset], b.A["2141"], b.A["154"], ProrationPolicy.FullMonth, 0, 60, Mar1, [new(line, 600 * M)]));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, card.Id, [new(b.A["154"], "Xưởng", 60), new(b.A[b.Admin], "Văn phòng", 40)]);
        await s.Assets.ActivateAsync(h.Approver, card.Id);

        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO", "Kho thử")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.MovingAverage, new(2026, 1, 1), "QĐ thử");
        var raw = (await s.Stock.CreateItemAsync(h.Admin, "VL", "Vật liệu", "kg", "152")).Id;
        var product = (await s.Stock.CreateItemAsync(h.Admin, "TP", "Thành phẩm", "cái", "155")).Id;
        async Task<StockDocument> Move(StockDocumentType type, Guid item, decimal qty, decimal? value, DateOnly d, string counter, Guid? partner = null) => await s.Stock.PostDocumentAsync(h.Approver,
            (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(type, wh, d, d, type.ToString(), [new StockLineInput(item, qty, value, b.A[counter])], PartnerId: partner))).Id);
        await Move(StockDocumentType.Receipt, raw, 100, 100 * M, D(2, 6), "331", b.Supplier);

        // Tháng 3.
        await Move(StockDocumentType.Issue, raw, 50, null, D(3, 2), "154");                          // vật liệu 50
        await b.PostAsync(D(3, 5), b.D("154", 20 * M), b.C("334", 20 * M, b.Supplier));              // lương 20
        await b.PostAsync(D(3, 6), b.D("154", 4 * M), b.C("331", 4 * M, b.Supplier));                // chi phí sản xuất khác 4
        await Move(StockDocumentType.Receipt, product, 12, 60 * M, D(3, 10), "154");                 // 12 thành phẩm, giá tạm 5
        await Move(StockDocumentType.Issue, product, 5, null, D(3, 20), "632");
        await b.PostAsync(D(3, 20), b.D(b.Vnd, 60 * M, cf: "01"), b.C(b.Revenue, 60 * M));
        var march = await b.PeriodAsync(3);
        await s.Assets.RunAsync(h.Approver, march);                                                  // khấu hao 6 vào dở dang, 4 ngoài sản xuất
        await s.Fx.RevalueAsync(h.Approver, Mar31, [new FxRate("USD", 25_200, 25_200)], "NH thử");   // lãi 2
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var obj = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("SX", "Sản xuất", product, b.A["154"], 5 * M))).Id;

        async Task<(ProductionCostRun Run, Voucher Closing)> Finish(decimal material, decimal cost, decimal cogs, decimal stock, decimal profit)
        {
            var seen = await costing.PreviewAsync(h.Auditor, obj, march, 18 * M);
            Assert.Equal((10 * M, material, 6 * M), (Sum(seen, CostSourceKind.Opening), Sum(seen, CostSourceKind.Material), Sum(seen, CostSourceKind.Depreciation)));
            var run = await costing.RunAsync(h.Approver, obj, march, 18 * M, "Kiểm kê dở dang", seen.Fingerprint);
            Assert.Equal((cost, cost / 12), (run.ActualCost, run.UnitCost));
            Assert.NotEmpty(await CodeOf(() => costing.RunAsync(h.Approver, obj, march, 18 * M, "Chạy lại")));      // tính lại cùng đầu vào không ghi thêm
            Assert.Equal((cogs, stock, 18 * M, 4 * M, -10 * M), (await b.BalanceAsync("632"), await b.BalanceAsync("155"), await b.BalanceAsync("154"), await b.BalanceAsync(b.Admin), await b.BalanceAsync("2141")));

            var before = await b.ReportAsync("02");
            var closing = await b.CloseAsync(3);
            var (balance, income, cash) = (await b.ReportAsync("01"), await b.ReportAsync("02"), await b.ReportAsync("03"));
            Assert.Equal(before["11"], income["11"]);
            Assert.Equal((60 * M, cogs, 2 * M, 0m, profit), (income["10"], income["11"], income[b.FxLines.Gain], income[b.FxLines.Loss], income["50"]));
            Assert.Equal(100 * M - material + 18 * M + stock, balance["140"]);
            Assert.Equal(tt99 ? balance["280"] : balance["200"], tt99 ? balance["440"] : balance["500"]);
            Assert.Equal(-profit, await b.BalanceAsync("4212"));
            Assert.Equal((60 * M, 2 * M, balance["110"]), (cash["01"], cash["61"], cash["70"]));      // vật liệu tăng không phải là chi tiền
            Assert.All(await s.Stock.ReconcileAsync(h.Auditor, Mar31), r => Assert.Equal(0m, r.Difference));
            Assert.All(await s.Assets.ReconcileAsync(h.Auditor, Mar31), r => Assert.Equal(0m, r.Difference));
            await LedgerInvariants.AssertAsync(s.Db);
            return (run, closing);
        }
        static decimal Sum(ProductionCostPreview p, CostSourceKind kind) => p.Sources.Where(x => x.Kind == kind).Sum(x => x.Amount);

        var first = await Finish(50 * M, 72 * M, 30 * M, 42 * M, 28 * M);

        // Sửa trước khóa sổ: hoàn tác ngược thứ tự phụ thuộc, thêm vật liệu 12, chạy lại theo thứ tự thuận.
        await s.Engine.ReverseAsync(h.Approver, first.Closing.Id, Mar31, "Bổ sung vật liệu");
        await costing.ReverseAsync(h.Approver, first.Run.Id, "Bổ sung vật liệu");
        await Move(StockDocumentType.Issue, raw, 12, null, D(3, 2), "154");
        await Finish(62 * M, 84 * M, 35 * M, 49 * M, 23 * M);

        // Đã khóa kỳ thì không hoàn tác lùi được.
        await s.Setup.LockPeriodAsync(h.Approver, await b.PeriodAsync(1)); await s.Setup.LockPeriodAsync(h.Approver, await b.PeriodAsync(2)); await s.Setup.LockPeriodAsync(h.Approver, march);
        var last = await s.Db.ProductionCostRuns.AsNoTracking().OrderByDescending(r => r.CreatedAt).FirstAsync();
        Assert.NotEmpty(await CodeOf(() => costing.ReverseAsync(h.Approver, last.Id, "x")));
        Assert.NotEmpty(await CodeOf(() => Move(StockDocumentType.Issue, raw, 1, null, D(3, 2), "154")));
    }
}
