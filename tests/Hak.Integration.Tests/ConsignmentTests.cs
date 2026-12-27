using Hak.Application.Backup;
using Hak.Application.Forms;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Catalog;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Hạch toán bảng 01-BH: bên có hàng (157, doanh thu, giá vốn, hoa hồng) và bên nhận bán (331, hoa hồng). Phần mềm chỉ lập nháp; số chỉ đổi khi ghi sổ và trở lại khi hủy.</summary>
public class ConsignmentTests
{
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static async Task<DomainException> Fails(Func<Task> act) => await Assert.ThrowsAsync<DomainException>(act);
    private static Dictionary<string, string?> V(params (string, string?)[] v) => v.ToDictionary(x => x.Item1, x => x.Item2);

    private sealed record Env(TestHost H, Scope S, ConsignmentService C, InvoiceService Inv, Guid Average, Guid Monthly, Guid Item) : IDisposable
    {
        public SessionContext Boss => H.Admin with { Permissions = new HashSet<string>([.. H.Admin.Permissions, .. H.Preparer.Permissions, .. H.Approver.Permissions, Permissions.InvoiceDocument, Permissions.ReportView, Permissions.StockDocument]) };
        public SessionContext Clerk => H.Preparer with { Permissions = new HashSet<string>([.. H.Preparer.Permissions, Permissions.InvoiceDocument, Permissions.ReportView, Permissions.StockDocument]) };
        public void Dispose() { S.Dispose(); H.Dispose(); }

        public async Task<StockDocument> MoveAsync(StockDocumentType type, Guid warehouse, DateOnly date, decimal quantity, decimal? amount, string account, string partner)
        {
            var d = await S.Stock.CreateDocumentAsync(Clerk, new StockDocumentInput(type, warehouse, date, date, "Phiếu thử", [new StockLineInput(Item, quantity, amount, H.Acc[account])], PartnerId: H.Partner[partner]));
            var posted = await S.Stock.PostDocumentAsync(H.Approver, d.Id);
            S.Db.ChangeTracker.Clear();
            return posted;
        }

        public async Task<FormRecordRow> SheetAsync(string side, DateOnly from, DateOnly to, string partner, params Dictionary<string, string?>[] lines)
        {
            var row = await S.Forms.SaveAsync(Clerk, null, new FormRecordInput("01-BH", to, from, to, null, H.Partner[partner], null, null, V(("side", side), ("contractNo", "01/ĐL"), ("contractDate", "2026-01-01"), ("commissionRate", "5")), [.. lines]));
            return await S.Forms.ConfirmAsync(Clerk, row.Id, row.RowVersion);
        }
        public Dictionary<string, string?> Line(string received, string sold, string price, bool listed = true) => V(("item", listed ? Item.ToString() : null), ("name", "Ván ép"), ("received", received), ("sold", sold), ("price", price));

        public async Task<ConsignmentDocument> DraftAsync(FormRecordRow r, ConsignmentInput input)
        {
            var seen = await C.PreviewAsync(Clerk, r.Id, input);
            Assert.Empty(seen.Problems);
            var made = await C.GenerateAsync(Clerk, r.Id, r.RowVersion, input with { Fingerprint = seen.Fingerprint });
            S.Db.ChangeTracker.Clear();
            return made;
        }
        public async Task PostAsync(ConsignmentDocument d)
        {
            if (d.Type == "invoice") await Inv.PostAsync(H.Approver, d.Id);
            else { await S.Engine.SubmitAsync(H.Preparer, d.Id); await S.Engine.ApproveAsync(H.Approver, d.Id); await S.Engine.PostAsync(H.Approver, d.Id); }
            S.Db.ChangeTracker.Clear();
        }
        public async Task<string> BalancesAsync(params string[] accounts)
        {
            var lines = await S.Db.JournalLines.AsNoTracking().Select(l => new { l.AccountId, l.Side, l.Amount }).ToListAsync();
            return string.Join(" ", accounts.Select(a => $"{a}={FormCalculator.Text(lines.Where(l => l.AccountId == H.Acc[a]).Sum(l => (int)l.Side * l.Amount))}"));
        }
    }

    private static async Task<Env> SetupAsync()
    {
        var h = await TestHost.CreateAsync();
        var s = h.NewScope();
        foreach (var code in new[] { "INV", "GOODSOUT", "COGS", "COMMEXP", "COMMREV", "VATIN", "VATOUT", "GRNI" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code + " (thử)")).Id;
        foreach (var (role, code) in new[] { ("AR_TRADE", "AR"), ("AP_TRADE", "AP"), ("SALES_REVENUE", "REV"), ("VAT_INPUT", "VATIN"), ("VAT_OUTPUT", "VATOUT"), ("COGS", "COGS"), ("GRNI", "GRNI"),
                     (ConsignmentService.GoodsRole, "GOODSOUT"), (ConsignmentService.CommissionRole, "COMMEXP"), (ConsignmentService.IncomeRole, "COMMREV") }) await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        h.Partner["DL01"] = (await s.Setup.CreatePartnerAsync(h.Admin, "DL01", "Đại lý 1", PartnerRoles.Customer | PartnerRoles.Supplier)).Id;
        var average = (await s.Stock.CreateWarehouseAsync(h.Admin, "K-AVG", "Kho bình quân")).Id; var monthly = (await s.Stock.CreateWarehouseAsync(h.Admin, "K-MON", "Kho bình quân tháng")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, average, CostingMethod.MovingAverage, D(1, 1), "thử"); await s.Stock.SetCostingPolicyAsync(h.Admin, monthly, CostingMethod.MonthlyAverage, D(1, 1), "thử");
        var item = (await s.Stock.CreateItemAsync(h.Admin, "HH01", "Ván ép", "tấm", "INV")).Id;
        var inv = new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        return new(h, s, new ConsignmentService(s.Db, s.Engine, inv, s.Audit, h.Clock), inv, average, monthly, item);
    }

    [Fact]
    public async Task Owner_GoodsRevenueCostCommission_DraftFirst_AverageOverWhatIsStillOut_AndUndo()
    {
        using var x = await SetupAsync();
        await x.MoveAsync(StockDocumentType.Receipt, x.Average, D(1, 5), 100, 10_000_000, "AP", "NCC01");
        await x.MoveAsync(StockDocumentType.Issue, x.Average, D(1, 10), 30, null, "GOODSOUT", "DL01");          // 30 tấm, 3 triệu
        Assert.Equal("INV=7000000 GOODSOUT=3000000", await x.BalancesAsync("INV", "GOODSOUT"));
        var sheet = await x.SheetAsync("owner", D(1, 1), D(1, 31), "DL01", x.Line("30", "20", "150000"));
        Assert.Equal([ConsignmentStep.Sale, ConsignmentStep.CostOfSale, ConsignmentStep.Commission], (await x.C.StepsAsync(x.Clerk, sheet.Id)).Select(r => r.Step));

        // Giá vốn: 20 trong 30 tấm đang gửi. Nháp chưa đổi sổ, chưa đổi hàng đang gửi.
        var cost = await x.DraftAsync(sheet, new(ConsignmentStep.CostOfSale));
        Assert.Equal("COGS=0", await x.BalancesAsync("COGS"));
        Assert.Contains(cost.Number, (await Fails(() => x.C.PreviewAsync(x.Clerk, sheet.Id, new(ConsignmentStep.CostOfSale)))).Message);
        Assert.Contains(cost.Number, (await Fails(() => x.S.Forms.VoidAsync(x.Clerk, sheet.Id, sheet.RowVersion, "Sai"))).Message);
        await x.PostAsync(cost);
        Assert.Equal("GOODSOUT=1000000 COGS=2000000", await x.BalancesAsync("GOODSOUT", "COGS"));

        var half = await ConsignmentService.HalfPostedAsync(x.S.Db, x.H.CompanyId, D(1, 31));
        Assert.Equal((1, (sheet.Number, false)), (half.Total, Assert.Single(half.Half)));            // mới có giá vốn, chưa có doanh thu

        // Doanh thu: hóa đơn bán nháp có thuế, đơn giá trên bảng đã gồm thuế 10%.
        Assert.Contains("ký hiệu và số hóa đơn", Assert.Single((await x.C.PreviewAsync(x.Clerk, sheet.Id, new(ConsignmentStep.Sale))).Problems));
        var sale = await x.DraftAsync(sheet, new(ConsignmentStep.Sale, VatRate: 10, VatIncluded: true, InvoiceSeries: "1C26THH", InvoiceNo: "11"));
        await x.PostAsync(sale);
        var ar = await x.BalancesAsync("AR", "REV", "VATOUT");
        Assert.StartsWith("AR=30000", ar);
        half = await ConsignmentService.HalfPostedAsync(x.S.Db, x.H.CompanyId, D(1, 31));
        Assert.Equal((1, 0), (half.Total, half.Half.Count));
        // Hoa hồng 5% của 3 triệu: hóa đơn mua nháp của đại lý, chi phí bán hàng và thuế đầu vào.
        await x.PostAsync(await x.DraftAsync(sheet, new(ConsignmentStep.Commission, VatRate: 10, InvoiceSeries: "1C26TDL", InvoiceNo: "5")));
        Assert.Equal("COMMEXP=150000 VATIN=15000", await x.BalancesAsync("COMMEXP", "VATIN"));
        Assert.All(await x.C.StepsAsync(x.Clerk, sheet.Id), r => Assert.Equal("Posted", r.Document!.Status));

        // Kỳ sau gửi thêm 10 tấm giá khác, đại lý trả lại 5 tấm: bán hết phần còn lại thì hết giá trị, không sót đồng nào.
        await x.MoveAsync(StockDocumentType.Receipt, x.Average, D(2, 1), 30, 4_000_000, "AP", "NCC01");
        await x.MoveAsync(StockDocumentType.Issue, x.Average, D(2, 2), 10, null, "GOODSOUT", "DL01");            // 11 triệu / 100 tấm
        await x.MoveAsync(StockDocumentType.Receipt, x.Average, D(2, 3), 5, 500_000, "GOODSOUT", "DL01");
        var out1 = Assert.Single((await x.C.GoodsAsync(x.Clerk, D(2, 28))).Rows);
        Assert.Equal((40m, 5m, 20m, 15m, 1_600_000m), (out1.Sent, out1.Returned, out1.Sold, out1.Quantity, out1.Value));
        var february = await x.SheetAsync("owner", D(2, 1), D(2, 28), "DL01", x.Line("15", "15", "150000"));
        var second = await x.DraftAsync(february, new(ConsignmentStep.CostOfSale));
        await x.PostAsync(second);
        var goods = await x.C.GoodsAsync(x.Clerk, D(2, 28));
        Assert.Equal((0m, (decimal?)0m, 0m, (decimal?)0m), (goods.Rows[0].Quantity, goods.Rows[0].Value, goods.LedgerBalance, goods.Difference));

        // Hủy phải theo thứ tự ngược; phiếu gửi hàng đã vào giá vốn thì không đảo được.
        Assert.Contains(second.Number, (await Fails(() => x.C.UndoAsync(x.Boss, sheet.Id, ConsignmentStep.CostOfSale, "Sai"))).Message);
        Assert.Equal(ErrorCodes.InvalidStateTransition, (await Fails(() => x.S.Engine.ReverseAsync(x.Boss, second.Id, D(2, 28), "Sai"))).Code);
        var back = await x.S.Db.StockDocuments.Where(d => d.PostingDate == D(2, 3)).Select(d => d.Id).SingleAsync();
        Assert.Contains(second.Number, (await Fails(() => x.S.Stock.ReverseDocumentAsync(x.H.Approver, back, D(2, 28), "Sai"))).Message);
        x.S.Db.ChangeTracker.Clear();
        await x.C.UndoAsync(x.Boss, february.Id, ConsignmentStep.CostOfSale, "Sai số lượng");
        x.S.Db.ChangeTracker.Clear();
        Assert.Equal("GOODSOUT=1600000 COGS=2000000", await x.BalancesAsync("GOODSOUT", "COGS"));
        await x.S.Stock.ReverseDocumentAsync(x.H.Approver, back, D(2, 28), "Đại lý không trả");
        x.S.Db.ChangeTracker.Clear();
        out1 = Assert.Single((await x.C.GoodsAsync(x.Clerk, D(2, 28))).Rows);
        Assert.Equal((40m, 0m, 20m, 2_100_000m), (out1.Sent, out1.Returned, out1.Quantity, out1.Value));
        Assert.Contains("Hóa đơn hủy", (await Fails(() => x.C.UndoAsync(x.Boss, sheet.Id, ConsignmentStep.Sale, "Sai"))).Message);
        await x.PostAsync(await x.DraftAsync(february, new(ConsignmentStep.CostOfSale)));   // 15 trong 20 tấm
        Assert.Equal("GOODSOUT=525000", await x.BalancesAsync("GOODSOUT"));
    }

    [Fact]
    public async Task Agent_CollectionOwedToTheOwner_AndCommissionIncome_NoStockNoGoodsRevenue()
    {
        using var x = await SetupAsync();
        var sheet = await x.SheetAsync("agent", D(1, 1), D(1, 31), "DL01", x.Line("30", "20", "150000", listed: false));
        Assert.Equal([ConsignmentStep.Collection, ConsignmentStep.CommissionIncome], (await x.C.StepsAsync(x.Clerk, sheet.Id)).Select(r => r.Step));
        Assert.Contains("bên nhận bán", (await Fails(() => x.C.PreviewAsync(x.Clerk, sheet.Id, new(ConsignmentStep.Sale)))).Message);
        Assert.Contains("Chọn tài khoản nhận tiền", Assert.Single((await x.C.PreviewAsync(x.Clerk, sheet.Id, new(ConsignmentStep.Collection))).Problems));
        Assert.Contains("chọn khách hàng", Assert.Single((await x.C.PreviewAsync(x.Clerk, sheet.Id, new(ConsignmentStep.Collection, AccountId: x.H.Acc["AR"]))).Problems));
        var collected = await x.DraftAsync(sheet, new(ConsignmentStep.Collection, AccountId: x.H.Acc["CASH"]));
        await x.PostAsync(collected);
        await x.PostAsync(await x.DraftAsync(sheet, new(ConsignmentStep.CommissionIncome, VatRate: 10, InvoiceSeries: "1C26TNB", InvoiceNo: "7")));
        Assert.Equal("CASH=3000000 AP=-3000000 REV=0 COMMREV=-150000 VATOUT=-15000 AR=165000 INV=0", await x.BalancesAsync("CASH", "AP", "REV", "COMMREV", "VATOUT", "AR", "INV"));

        // Trừ hoa hồng vào tiền phải trả bên giao bằng bù trừ công nợ sẵn có.
        async Task<Guid> OpenAsync(string account) => await x.S.Db.JournalLines.Where(l => l.AccountId == x.H.Acc[account]).Select(l => l.Id).SingleAsync();
        var offset = await x.S.DebtOffset.CreateDraftAsync(x.Clerk, new(D(1, 31), x.H.Partner["DL01"], [new(await OpenAsync("AR"), 165_000)], [new(await OpenAsync("AP"), 165_000)], "Bảng thanh toán đại lý"));
        await x.PostAsync(new("voucher", offset.Id, offset.Number, ""));
        Assert.Equal("AP=-2835000 AR=0", await x.BalancesAsync("AP", "AR"));
    }

    [Fact]
    public async Task Refusals_MissingGoodsUncostedIssuesStaleDraftsAndPermissions()
    {
        using var x = await SetupAsync();
        async Task<string> ProblemAsync(FormRecordRow r) => Assert.Single((await x.C.PreviewAsync(x.Clerk, r.Id, new(ConsignmentStep.CostOfSale))).Problems);
        var sheet = await x.SheetAsync("owner", D(1, 1), D(1, 31), "DL01", x.Line("30", "20", "150000"));
        Assert.Contains("chỉ còn 0 đang gửi", await ProblemAsync(sheet));
        Assert.Contains("chưa chọn hàng trong danh mục", await ProblemAsync(await x.SheetAsync("owner", D(1, 1), D(1, 31), "KH01", x.Line("30", "20", "150000", listed: false))));

        // Kho bình quân tháng: phải tính giá xuất trước; tính xong rồi ghi giá vốn thì không hủy lần tính giá được.
        await x.MoveAsync(StockDocumentType.Receipt, x.Monthly, D(1, 5), 100, 10_000_000, "AP", "NCC01");
        await x.MoveAsync(StockDocumentType.Issue, x.Monthly, D(1, 10), 30, null, "GOODSOUT", "DL01");
        Assert.Contains("chưa tính giá bình quân tháng", await ProblemAsync(sheet));
        Assert.Null((await x.C.GoodsAsync(x.Clerk, D(1, 31))).Difference);
        var period = await x.S.Db.AccountingPeriods.Where(p => p.CompanyId == x.H.CompanyId && p.StartDate == D(1, 1)).Select(p => p.Id).SingleAsync();
        var run = await x.S.Stock.RunMonthlyCostingAsync(x.H.Approver, x.Monthly, period);
        x.S.Db.ChangeTracker.Clear();
        var draft = await x.DraftAsync(sheet, new(ConsignmentStep.CostOfSale));

        // Hàng đang gửi đổi sau khi lập nháp: gửi thêm hàng giá khác thì chứng từ không ghi sổ được, phải lập lại.
        await x.MoveAsync(StockDocumentType.Receipt, x.Average, D(1, 20), 10, 2_000_000, "AP", "NCC01");
        await x.MoveAsync(StockDocumentType.Issue, x.Average, D(1, 21), 10, null, "GOODSOUT", "DL01");
        await Assert.ThrowsAnyAsync<DomainException>(() => x.PostAsync(draft));
        x.S.Db.ChangeTracker.Clear();
        await x.C.UndoAsync(x.Boss, sheet.Id, ConsignmentStep.CostOfSale, "Lập lại");
        x.S.Db.ChangeTracker.Clear();
        var again = await x.DraftAsync(sheet, new(ConsignmentStep.CostOfSale));
        await x.PostAsync(again);
        Assert.Equal("COGS=2500000 GOODSOUT=2500000", await x.BalancesAsync("COGS", "GOODSOUT"));   // 20 trong 40 tấm, 5 triệu
        Assert.Contains(again.Number, (await Fails(() => x.S.Stock.ReverseCostingRunAsync(x.H.Approver, run.Id, "Sai"))).Message);

        Assert.Equal(ErrorCodes.Forbidden, (await Fails(() => x.C.PreviewAsync(x.Clerk with { Permissions = new HashSet<string>([Permissions.ReportView]) }, sheet.Id, new(ConsignmentStep.Sale)))).Code);
        await x.S.Db.AccountRoleMappings.Where(m => m.RoleCode == ConsignmentService.CommissionRole).ExecuteDeleteAsync();
        Assert.Equal(ErrorCodes.RuleRoleUnmapped, (await Fails(() => x.C.PreviewAsync(x.Clerk, sheet.Id, new(ConsignmentStep.Commission)))).Code);
    }

    [Fact]
    public async Task CancelledInvoiceFreesTheStep_RowsAreAppendOnly_CopyAndMigrationRoundTrip()
    {
        using var x = await SetupAsync();
        await x.MoveAsync(StockDocumentType.Receipt, x.Average, D(1, 5), 100, 10_000_000, "AP", "NCC01");
        await x.MoveAsync(StockDocumentType.Issue, x.Average, D(1, 10), 30, null, "GOODSOUT", "DL01");
        var sheet = await x.SheetAsync("owner", D(1, 1), D(1, 31), "DL01", x.Line("30", "20", "150000"));
        var input = new ConsignmentInput(ConsignmentStep.Sale, VatRate: 8, InvoiceSeries: "1C26THH", InvoiceNo: "11");
        var first = await x.DraftAsync(sheet, input);
        Assert.Contains(first.Number, (await Fails(() => x.DraftAsync(sheet, input))).Message);
        await x.Inv.CancelAsync(x.Clerk, first.Id, "Nhập sai số");
        x.S.Db.ChangeTracker.Clear();
        await x.DraftAsync(sheet, input with { InvoiceNo = "", InvoiceSeries = "", AwaitIssue = true });
        await x.PostAsync(await x.DraftAsync(sheet, new(ConsignmentStep.CostOfSale)));
        foreach (var sql in new[] { "UPDATE consignment_costs SET value = 1", "DELETE FROM consignment_costs", "DELETE FROM consignment_invoices" })
            Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => x.S.Db.Database.ExecuteSqlRawAsync(sql))).ToString());
        var file = Path.Combine(TestHost.Root, $"{Guid.NewGuid():N}-consign.db");
        try
        {
            await using var target = new HakDbContext(HakDb.SqliteOptions(file));
            await using (var move = await DatabaseMove.StartAsync(x.S.Db, x.S.Audit, x.H.AdminId)) await move.CopyToAsync(target);
            Assert.Equal((20m, 2_000_000m), await target.ConsignmentCosts.Select(r => new { r.Quantity, r.Value }).AsAsyncEnumerable().Select(r => (r.Quantity, r.Value)).SingleAsync());
            Assert.Equal(2, await target.ConsignmentInvoices.CountAsync());
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); foreach (var f in new[] { file, file + "-wal", file + "-shm" }) if (File.Exists(f)) File.Delete(f); }
        var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(x.S.Db);
        await migrator.MigrateAsync(x.S.Db.Database.GetMigrations().Single(m => m.EndsWith("_Phase53AssetRevaluation", StringComparison.Ordinal)));
        Assert.Equal(1, await x.S.Db.FormRecords.CountAsync());
        HakDb.Migrate(x.S.Db);
        Assert.Empty(await x.S.Db.Database.GetPendingMigrationsAsync());
        Assert.Equal(0, await x.S.Db.ConsignmentCosts.CountAsync());
    }
}
