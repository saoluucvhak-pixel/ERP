using Hak.Application.Accounting;
using Hak.Application.Advances;
using Hak.Application.Banking;
using Hak.Application.Inventory;
using Hak.Application.Reconciliation;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Đối chiếu dữ liệu liên phân hệ: mỗi ca cố ý gây lệch giữa hai màn, kiểm đúng mục, đúng số tiền, đúng nơi mở; dữ liệu sạch thì không báo lệch.</summary>
public partial class TradeTests
{
    private static Task<ReconcileReport> ReconcileMarchAsync(Fx fx, int overdue = 30) => fx.S.Reconciliation.RunAsync(fx.H.Auditor, null, D(3, 1), D(3, 31), overdue);
    private static ReconcileItem Of(ReconcileReport r, string code) => r.Items.Single(i => i.Code == code);
    private static string Dump(ReconcileReport r) => string.Join("\n", r.Items.SelectMany(i => i.Lines.Select(l => $"{i.Code} {l.Status} {l.Check} | {l.Reference} | {l.Left} {l.Right} {l.Difference} | {l.Note}")));
    private static void NoDifference(ReconcileReport r, params string[] except)
        => Assert.True(r.Items.Where(i => !except.Contains(i.Code)).All(i => i.Status != ReconcileStatus.Difference), Dump(r));

    [Fact]
    public async Task Reconcile_CleanMonth_ReportsNoDifference_AndChangesNothing()
    {
        var (fx, _, svc, _) = await EInvoiceSetupAsync(); using var _fx = fx;
        await PostedPurchaseOfAdditiveAsync(fx);
        await IssuedSaleAsync(fx, svc);
        var before = (await fx.S.Db.JournalLines.CountAsync(), await fx.S.Db.Vouchers.CountAsync(), await fx.S.Db.AuditLogs.CountAsync());

        var r = await ReconcileMarchAsync(fx);
        Assert.Equal(15, r.Items.Count);
        NoDifference(r);
        foreach (var code in new[] { "LEDGER", "INVENTORY", "SUBLEDGER", "ASSETS", "LOANS", "CASH", "EINVOICE", "PRODUCTION", "PAYROLL", "SALES" })
            Assert.True(Of(r, code).Status == ReconcileStatus.Matched, Dump(r));
        Assert.Equal((r.Matched, r.CarryOver, r.Warnings, r.Differences), (r.Items.Count(i => i.Status == ReconcileStatus.Matched), r.Items.Count(i => i.Status == ReconcileStatus.CarryOver), r.Items.Count(i => i.Status == ReconcileStatus.Warning), 0));
        // Phiếu nhập 500 kg của bộ dữ liệu chưa có hóa đơn: hàng về chuyển kỳ, không phải lệch.
        var grni = Assert.Single(Of(r, "PURCHASE").Lines);
        Assert.Equal((ReconcileStatus.CarryOver, 25_000_000m, "stockDocument"), (grni.Status, grni.Difference, grni.Target.OpenType));
        // Chỉ đọc: không thêm bút toán, chứng từ hay nhật ký.
        Assert.False(fx.S.Db.ChangeTracker.HasChanges());
        Assert.Equal(before, (await fx.S.Db.JournalLines.CountAsync(), await fx.S.Db.Vouchers.CountAsync(), await fx.S.Db.AuditLogs.CountAsync()));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }

    [Fact]
    public async Task Reconcile_GoodsWithoutInvoice_AreCarriedOver_ThenOverdue_AndInvoicesWithoutStock_AreDifferences()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var receipt = await PostedReceiptAsync(fx, 100, 5_000_000, D(3, 2), fx.Add);
        var issue = await PostedIssueAsync(fx, 20, D(3, 20), fx.Add);
        var r = await ReconcileMarchAsync(fx, overdue: 20);
        NoDifference(r);
        // Nhập 02/03 đến 31/03 là 29 ngày, quá 20 ngày; xuất 20/03 mới 11 ngày.
        var late = Assert.Single(Of(r, "PURCHASE").Lines);
        Assert.Equal((ReconcileStatus.Warning, 5_000_000m, receipt.Id), (late.Status, late.Difference, late.Target.OpenId));
        Assert.Contains("29 ngày", late.Note);
        var fresh = Assert.Single(Of(r, "SALES").Lines);
        Assert.Equal((ReconcileStatus.CarryOver, 20m, "kg", issue.Id), (fresh.Status, fresh.Difference, fresh.Unit, fresh.Target.OpenId));
        Assert.Equal(0m, Of(r, "SALES").PendingAmount);                                     // số lượng không cộng vào tiền
        Assert.Equal(ReconcileStatus.CarryOver, Of(await ReconcileMarchAsync(fx), "PURCHASE").Status);

        // Hóa đơn mua ghi thẳng vào tài khoản tồn kho, hóa đơn bán ghi doanh thu hàng hóa, đều không gắn phiếu kho.
        var bought = await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, Purchase(fx, "0000501", new InvoiceLineInput(3_000_000, Quantity: 1, AccountId: fx.A("INV"), VatRate: 10)))).Id);
        var sold = await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26TSM", "0000601", D(3, 21), D(3, 21), "Bán hàng",
            [new InvoiceLineInput(2_000_000, Quantity: 1, AccountId: fx.A("SALESREV"), VatRate: 10)]))).Id);
        r = await ReconcileMarchAsync(fx);
        var bad = Assert.Single(Of(r, "PURCHASE").Lines, l => l.Status == ReconcileStatus.Difference);
        Assert.Equal((3_000_000m, 3_000_000m, bought.Id, "Purchase"), (bad.Difference, Of(r, "PURCHASE").Amount, bad.Target.OpenId, bad.Target.Kind));
        var unsure = Assert.Single(Of(r, "SALES").Lines, l => l.Target.OpenId == sold.Id);
        Assert.Equal((ReconcileStatus.Warning, 2_000_000m), (unsure.Status, unsure.Difference));     // chỉ biết tài khoản nên là cảnh báo, không kết luận
        // Cùng lỗi đó làm sổ kho thấp hơn sổ cái đúng 3.000.000.
        var inv = Assert.Single(Of(r, "INVENTORY").Lines, l => l.Check == "Sổ kho và sổ cái");
        Assert.Equal((-3_000_000m, fx.A("INV")), (inv.Difference, inv.Target.AccountId));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task Reconcile_ThreeWay_OrderReceiptInvoice_PriceAndAcceptedQuantity_ApprovalLowersTheStatus()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var orders = Orders(fx);
        var order = await orders.CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Purchase, h.Partner["NCC01"], D(3, 3), "Mua phụ gia", [new OrderLineInput(fx.Add, 10, 40_000)]));
        await orders.ConfirmAsync(h.Approver, order.Id);
        var receipt = await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, fx.Wh, D(3, 4), D(3, 4), "Nhập", [new StockLineInput(fx.Add, 10, 0, fx.A("GRNI"), OrderId: order.Id, OrderLineNo: 1)], PartnerId: h.Partner["NCC01"]));
        var inv = await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, Purchase(fx, "0000401", new InvoiceLineInput(50_000, receipt.Id, 1, VatRate: 10)))).Id);
        var price = Assert.Single(Of(await ReconcileMarchAsync(fx), "PURCHASE").Lines);
        Assert.Equal((ReconcileStatus.Difference, 500_000m, 400_000m, 100_000m, inv.Id), (price.Status, price.Left, price.Right, price.Difference, price.Target.OpenId));

        await new Hak.Application.Cycles.GoodsInspectionService(s.Db, s.Audit, h.Clock).CreateAsync(h.Preparer, new(receipt.Id, D(3, 4), "Ban kiểm nghiệm", null, [new(1, 8, "2 kg ẩm")]));
        var item = Of(await ReconcileMarchAsync(fx), "PURCHASE");
        var qty = Assert.Single(item.Lines, l => l.Unit is not null);
        Assert.Equal((10m, 8m, 2m, 100_000m), (qty.Left, qty.Right, qty.Difference, item.Amount));
        Assert.Equal((2, 1), (item.Count, item.WrongCount));   // một hóa đơn lệch cả giá và lượng: hai dòng, một chứng từ

        await new Hak.Application.Cycles.PurchaseVarianceService(s.Db, s.Audit, h.Clock).ApproveAsync(h.Approver, inv.Id, "Đã thỏa thuận với nhà cung cấp");
        item = Of(await ReconcileMarchAsync(fx), "PURCHASE");
        Assert.Equal((ReconcileStatus.CarryOver, 2, 0, 0m), (item.Status, item.Count, item.WrongCount, item.Amount));
        Assert.All(item.Lines, l => Assert.Contains("đã được duyệt", l.Note));
    }

    [Fact]
    public async Task Reconcile_EInvoice_FindsWaiting_NotBooked_AndSignedXmlThatDiffersFromTheBooks()
    {
        var (fx, sim, svc, _) = await EInvoiceSetupAsync(); using var _fx = fx; var (h, s) = (fx.H, fx.S);
        var issued = await IssuedSaleAsync(fx, svc);
        Assert.Equal(ReconcileStatus.Matched, Of(await ReconcileMarchAsync(fx), "EINVOICE").Status);

        // Hóa đơn ghi sổ bằng số tự nhập, không qua phát hành.
        var issue = await PostedIssueAsync(fx, 5, D(3, 5), fx.Add);
        var manual = await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "C26TSM", "0009999", D(3, 5), D(3, 5), "Bán", [new InvoiceLineInput(100_000, issue.Id, 1, VatRate: 10)]))).Id);
        var line = Assert.Single(Of(await ReconcileMarchAsync(fx), "EINVOICE").Lines);
        Assert.Equal((ReconcileStatus.Difference, 550_000m, manual.Id), (line.Status, line.Difference, line.Target.OpenId));

        // Đang treo ở nhà cung cấp: chờ xử lý lâu là cảnh báo.
        sim.FailTransientCalls = 1;
        var third = await PostedIssueAsync(fx, 3, D(3, 6), fx.Add);
        var waiting = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "", "", D(3, 6), D(3, 6), "Bán phụ gia", [new InvoiceLineInput(100_000, third.Id, 1, VatRate: 10)], AwaitIssue: true));
        await svc.IssueAsync(h.Approver, waiting.Id, waiting.RowVersion);
        Assert.Contains(Of(await ReconcileMarchAsync(fx), "EINVOICE").Lines, l => l.Target.Screen == "einvoice" && l.Difference == 330_000m && l.Status is ReconcileStatus.Warning or ReconcileStatus.CarryOver);

        // Bản XML đã ký ghi 1.200.000 tiền hàng trong khi sổ ghi 1.000.000 (mô phỏng dữ liệu hỏng: bỏ trigger bất biến của cơ sở dữ liệu thử).
        var doc = await s.Db.EInvoiceDocuments.AsNoTracking().SingleAsync(d => d.Id == issued.Id);
        await TamperAsync(s, "e_invoice_documents", () => s.Db.EInvoiceDocuments.Where(d => d.Id == issued.Id).ExecuteUpdateAsync(x => x.SetProperty(d => d.XmlContent, doc.XmlContent!.Replace("<TgTCThue>1000000", "<TgTCThue>1200000"))));
        var xml = Assert.Single(Of(await ReconcileMarchAsync(fx), "EINVOICE").Lines, l => l.Check == "Tiền hàng trên sổ và bản XML đã ký");
        Assert.Equal((1_000_000m, 1_200_000m, -200_000m, issued.InvoiceId), (xml.Left, xml.Right, xml.Difference, xml.Target.OpenId));
    }

    /// <summary>Sửa thẳng một bảng bất biến của cơ sở dữ liệu THỬ để tạo dữ liệu hỏng mà giao diện và dịch vụ không cho phép tạo.</summary>
    private static async Task TamperAsync(Scope s, string table, Func<Task> act)
    {
        if (s.Db.Database.IsNpgsql()) await s.Db.Database.ExecuteSqlRawAsync("ALTER TABLE \"" + table + "\" DISABLE TRIGGER USER");
        else
            foreach (var t in await s.Db.Database.SqlQueryRaw<string>("SELECT name AS \"Value\" FROM sqlite_master WHERE type='trigger' AND tbl_name={0}", table).ToListAsync()) await s.Db.Database.ExecuteSqlRawAsync("DROP TRIGGER \"" + t + "\"");
        await act();
    }

    [Fact]
    public async Task Reconcile_EInvoiceReplacement_NotBooked_IsADifference()
    {
        var (fx, sim, svc, _) = await EInvoiceSetupAsync(); using var _fx = fx; var h = fx.H;
        var original = await IssuedSaleAsync(fx, svc);
        var draft = await svc.CreateReplacementDraftAsync(h.Preparer, original.InvoiceId!.Value, "Sai đơn giá", [new Hak.Application.EInvoice.ReplacementLineChange(1, UnitPrice: 90_000)]);
        sim.FailTransientCalls = 1;
        var pending = await svc.IssueAsync(h.Approver, draft.Id);
        var adj = await fx.Inv.CreateAdjustmentAsync(h.Preparer, new AdjustmentInput(original.InvoiceId.Value, InvoicePurpose.Discount, "TAM", "TAM1", D(3, 20), D(3, 20), "Giảm giá", [new AdjustmentLineInput(1, Amount: 100_000)]));
        await fx.Inv.PostAsync(h.Approver, adj.Id);
        Assert.NotNull((await svc.RetryAsync(h.Approver, pending.Id)).PostError);
        var r = await ReconcileMarchAsync(fx);
        var line = Assert.Single(Of(r, "EINVOICE").Lines, l => l.Check == "Hóa đơn điện tử và sổ");
        Assert.Equal((ReconcileStatus.Difference, -990_000m, "einvoice"), (line.Status, line.Difference, line.Target.Screen));
    }

    [Fact]
    public async Task Reconcile_VatOnLedgerWithoutInvoice_IsPinnedToItsVoucher_PaymentsAndOffsetsAreNot()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        await PostedPurchaseOfAdditiveAsync(fx);                                                   // thuế đầu vào 500.000
        Assert.DoesNotContain(Of(await ReconcileMarchAsync(fx), "TAX").Lines, l => l.Check.Contains("sổ cái và bảng kê"));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Vốn", [new(fx.A("CASH"), Side.Debit, 1_000_000), new(fx.A("EQUITY"), Side.Credit, 1_000_000)]));
        var stray = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 15), D(3, 15), "Ghi thuế không có hóa đơn", [new(fx.A("VATIN"), Side.Debit, 70_000), new(fx.A("CASH"), Side.Credit, 70_000)]));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 18), D(3, 18), "Nộp thuế GTGT", [new(fx.A("VATOUT"), Side.Debit, 90_000), new(fx.A("CASH"), Side.Credit, 90_000)]));
        // Chứng từ và bút toán đảo cùng kỳ tự hết, không báo.
        var undone = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 19), D(3, 19), "Ghi nhầm", [new(fx.A("VATIN"), Side.Debit, 11_000), new(fx.A("CASH"), Side.Credit, 11_000)]));
        await s.Engine.ReverseAsync(h.Approver, undone.Id, D(3, 20), "Ghi nhầm");
        var item = Of(await ReconcileMarchAsync(fx), "TAX");
        var line = Assert.Single(item.Lines, l => l.Status == ReconcileStatus.Difference);
        Assert.Equal((70_000m, 0m, 70_000m, stray.Id, 70_000m), (line.Left, line.Right, line.Difference, line.Target.OpenId, item.Amount));
        Assert.Contains("nộp thuế 90.000", item.Detail);
        // Tổng các dòng lệch bằng đúng chênh lệch hai tổng nêu ở phần tóm tắt.
        Assert.Contains("đầu vào: sổ cái 570.000, bảng kê 500.000", item.Detail);
    }

    [Fact]
    public async Task Reconcile_InvoiceReversedInTheNextPeriod_IsATimingDifference()
    {
        using var fx = await SetupAsync();
        var inv = await PostedPurchaseOfAdditiveAsync(fx);
        await fx.Inv.ReverseAsync(fx.H.Approver, inv.Id, D(4, 5), "Hóa đơn sai");
        var tax = Assert.Single(Of(await ReconcileMarchAsync(fx), "TAX").Lines, l => l.Target.OpenId == inv.Id);
        Assert.Equal((ReconcileStatus.CarryOver, 500_000m), (tax.Status, tax.Difference));
    }

    [Fact]
    public async Task Reconcile_LedgerSubledgerCash_FindEachPlantedProblem()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        await Phase2Fixture.ConfigureAsync(h, s);
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Vốn", [new(fx.A("CASH"), Side.Debit, 5_000_000), new(fx.A("BANK"), Side.Debit, 9_000_000), new(fx.A("EQUITY"), Side.Credit, 14_000_000)]));
        var clean = await ReconcileMarchAsync(fx);
        Assert.Equal((ReconcileStatus.Matched, ReconcileStatus.Matched), (Of(clean, "LEDGER").Status, Of(clean, "SUBLEDGER").Status));
        // TK tiền gửi có phát sinh mà chưa có sao kê: không kiểm tra được thì là Cảnh báo, không phải Khớp (quyết định 7).
        var noStatement = Assert.Single(Of(clean, "CASH").Lines);
        Assert.Equal((ReconcileStatus.Warning, ReconcileStatus.Warning, "Thiếu sao kê", 9_000_000m), (Of(clean, "CASH").Status, noStatement.Status, noStatement.Check, noStatement.Right));

        // Chứng từ đã duyệt chưa ghi sổ.
        var waiting = await s.Engine.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, D(3, 10), D(3, 10), "Chờ ghi sổ", [new(fx.A("EXP"), Side.Debit, 200_000), new(fx.A("CASH"), Side.Credit, 200_000)]));
        await s.Engine.SubmitAsync(h.Preparer, waiting.Id); await s.Engine.ApproveAsync(h.Approver, waiting.Id);
        // Khách trả trước: số dư ngược chiều.
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 11), D(3, 11), "Khách ứng trước", [new(fx.A("CASH"), Side.Debit, 300_000), new(fx.A("AR"), Side.Credit, 300_000, h.Partner["KH01"])]));
        // Kiểm quỹ thiếu 50.000 và chưa xử lý; sao kê có phí 22.000 chưa hạch toán.
        await s.Setup.CreateAccountAsync(h.Admin, "SHORT", "Thiếu quỹ (thử)");
        var counts = new CashCountService(s.Db, s.Engine, s.Ledger, s.Audit, h.Clock);
        var count = await counts.CreateAsync(h.Preparer, new(fx.A("CASH"), D(3, 31), [new(50_000, 105)], null));
        Assert.Equal(ReconcileStatus.CarryOver, Assert.Single(Of(await ReconcileMarchAsync(fx), "CASH").Lines, l => l.Check == "Kiểm kê quỹ và sổ quỹ").Status);
        await s.Rules.SetRoleMappingAsync(h.Admin, CashCountService.ShortageRole, "SHORT");
        await counts.ConfirmAsync(h.Approver, count.Id);
        await s.BankRecon.ImportAsync(h.Approver, new StatementInput(fx.A("BANK"), D(3, 1), D(3, 31), 0, 8_978_000, "sk.csv", "sk", [new StatementLineInput(D(3, 1), 9_000_000, "VON01", "Gop von"), new StatementLineInput(D(3, 30), -22_000, "PHI01", "Phi dich vu")]));

        var r = await ReconcileMarchAsync(fx);
        var approved = Assert.Single(Of(r, "LEDGER").Lines);
        Assert.Equal((ReconcileStatus.CarryOver, 200_000m, waiting.Id), (approved.Status, approved.Difference, approved.Target.OpenId));
        var reverse = Assert.Single(Of(r, "SUBLEDGER").Lines);
        Assert.Equal((ReconcileStatus.Warning, -300_000m, "Sales"), (reverse.Status, reverse.Left, reverse.Target.Kind));
        var cash = Of(r, "CASH").Lines;
        Assert.Contains(cash, l => l.Check == "Kiểm kê quỹ và sổ quỹ" && l.Difference == -50_000m && l.Status == ReconcileStatus.Difference && l.Target.Screen == "cashcount");
        Assert.Contains(cash, l => l.Check == "Sao kê và sổ tiền gửi" && l.Difference == -22_000m && l.Reference.Contains("PHI01") && l.Target.Tab == "recon");
        Assert.DoesNotContain(cash, l => l.Check == "Số dư sao kê và số dư sổ");
        Assert.DoesNotContain(cash, l => l.Check == "Thiếu sao kê");                       // sao kê đã phủ cả kỳ
        // Lập chứng từ xử lý: chờ ghi sổ, ghi sổ rồi thì hết.
        var fix = await counts.CreateAdjustmentVoucherAsync(h.Preparer, count.Id, D(3, 31));
        Assert.Contains(Of(await ReconcileMarchAsync(fx), "CASH").Lines, l => l.Status == ReconcileStatus.CarryOver && l.Target.OpenId == fix.Id);
        await s.Engine.SubmitAsync(h.Preparer, fix.Id); await s.Engine.ApproveAsync(h.Approver, fix.Id); await s.Engine.PostAsync(h.Approver, fix.Id);
        Assert.DoesNotContain(Of(await ReconcileMarchAsync(fx), "CASH").Lines, l => l.Check == "Kiểm kê quỹ và sổ quỹ");
    }

    [Fact]
    public async Task Reconcile_MonthlyCostingNotRun_IsPendingInsideTheMonth_AndAWarningAfterwards()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "THANG", "Kho bình quân tháng")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.MonthlyAverage, D(1, 1), "QĐ thử");
        var fifo = (await s.Stock.CreateWarehouseAsync(h.Admin, "FIFO", "Kho nhập trước")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, fifo, CostingMethod.Fifo, D(1, 1), "QĐ thử");
        async Task Move(StockDocumentType type, Guid w, decimal qty, decimal? value, int day) => await s.Stock.PostDocumentAsync(h.Approver, (await s.Stock.CreateDocumentAsync(h.Preparer,
            new StockDocumentInput(type, w, D(3, day), D(3, day), "x", [new StockLineInput(fx.Add, qty, value, fx.A(type == StockDocumentType.Receipt ? "EQUITY" : "COGS"))]))).Id);
        foreach (var w in new[] { wh, fifo }) { await Move(StockDocumentType.Receipt, w, 10, 1_000_000, 2); await Move(StockDocumentType.Receipt, w, 10, 1_400_000, 3); await Move(StockDocumentType.Issue, w, 12, null, 10); }
        var end = Assert.Single(Of(await ReconcileMarchAsync(fx), "INVENTORY").Lines);        // kho nhập trước xuất trước dựng lại đúng nên không có dòng nào khác
        Assert.Equal((ReconcileStatus.Warning, 12m, "costing"), (end.Status, end.Difference, end.Target.Tab));
        Assert.Equal(ReconcileStatus.CarryOver, Of(await s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 15)), "INVENTORY").Status);
    }

    [Fact]
    public async Task Reconcile_AsOfADay_StartsAtItsPeriod_AndIgnoresWhatComesLater()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        await PostedReceiptAsync(fx, 100, 5_000_000, D(3, 2), fx.Add);
        await PostedReceiptAsync(fx, 40, 2_000_000, D(3, 20), fx.Add);
        var r = await s.Reconciliation.RunAsync(h.Auditor, null, null, null, asOf: D(3, 10));
        Assert.Equal((D(3, 1), D(3, 10), (int?)null), (r.From, r.To, r.PeriodNo));
        var early = Of(r, "PURCHASE").Lines;
        Assert.Contains(early, l => l.Difference == 5_000_000m); Assert.DoesNotContain(early, l => l.Date > D(3, 10));
        Assert.Equal(early, (await s.Reconciliation.ItemAsync(h.Auditor, "PURCHASE", null, null, null, asOf: D(3, 10))).Lines);
        Assert.Contains(Of(await s.Reconciliation.RunAsync(h.Auditor, null, null, null, asOf: D(3, 20)), "PURCHASE").Lines, l => l.Date == D(3, 20));
        var noPeriod = await s.Reconciliation.RunAsync(h.Auditor, null, null, null, asOf: new DateOnly(1999, 5, 9));
        Assert.Equal((new DateOnly(1999, 5, 1), new DateOnly(1999, 5, 9)), (noPeriod.From, noPeriod.To));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 31), asOf: D(3, 10))));
    }

    [Fact]
    public async Task Reconcile_Scope_IsValidated_NeedsReportView_AndStaysInsideTheCompany()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        await PostedReceiptAsync(fx, 100, 5_000_000, D(3, 2), fx.Add);
        var march = await s.Db.AccountingPeriods.SingleAsync(p => p.CompanyId == h.CompanyId && p.StartDate == D(3, 1));
        var byPeriod = await s.Reconciliation.RunAsync(h.Auditor, march.Id, null, null);
        Assert.Equal((D(3, 1), D(3, 31), march.PeriodNo), (byPeriod.From, byPeriod.To, byPeriod.PeriodNo!.Value));
        var one = await s.Reconciliation.ItemAsync(h.Auditor, "PURCHASE", march.Id, null, null);
        Assert.Equal(Of(byPeriod, "PURCHASE").Lines, one.Lines);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), null)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Reconciliation.RunAsync(h.Auditor, null, D(3, 2), D(3, 1))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 2), -1)));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => s.Reconciliation.ItemAsync(h.Auditor, "LA", march.Id, null, null)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Reconciliation.RunAsync(h.Auditor with { Permissions = new HashSet<string>() }, march.Id, null, null)));
        await h.UseNewCompanyAsync("DC02");
        Assert.Equal(ErrorCodes.PeriodNotFound, await CodeOf(() => s.Reconciliation.RunAsync(h.Auditor, march.Id, null, null)));
        Assert.Empty((await s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 31))).Items.Single(i => i.Code == "PURCHASE").Lines);
    }
}
