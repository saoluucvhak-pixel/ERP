using Hak.Application.Accounting;
using Hak.Application.Banking;
using Hak.Application.Common;
using Hak.Application.Equity;
using Hak.Application.Inventory;
using Hak.Application.Rules;
using Hak.Application.Trade;
using Hak.Domain.Banking;
using Hak.Domain.Common;
using Hak.Domain.Equity;
using Hak.Domain.Catalog;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Prompt V13, mục 7.3 và 7.5: LT21, LT22, LT31, LT32, LT33 và phần kiểm lại số còn nợ của LT04.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task V13_Lt21_DividendBasis_UsesPostedCapitalOnly_AndALaterReversalKeepsTheOldResolution()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["VON"] = (await s.Setup.CreateAccountAsync(h.Admin, "VON", "Vốn góp (thử)")).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "CAPITAL_CONTRIBUTED", "VON");
        var eq = new EquityService(s.Db, s.Engine, s.Audit, h.Clock);
        async Task<Shareholder> Holder(string code) => await eq.AddShareholderAsync(h.Admin, new((await s.Setup.CreatePartnerAsync(h.Admin, code, code, PartnerRoles.Other)).Id, 100_000_000, false));
        var (a, b) = (await Holder("CDA"), await Holder("CDB"));
        async Task Post(Guid id) { await s.Engine.SubmitAsync(h.Preparer, id); await s.Engine.ApproveAsync(h.Approver, id); await s.Engine.PostAsync(h.Approver, id); }
        CapitalInput Cap(Shareholder x, CapitalMovementKind k, decimal amount) => new(x.Id, k, D(1, 5), amount, h.Acc["CASH"]);
        await Post((await eq.RecordMovementAsync(h.Preparer, Cap(a, CapitalMovementKind.Contribution, 60_000_000))).Id);
        var vb = await eq.RecordMovementAsync(h.Preparer, Cap(b, CapitalMovementKind.Contribution, 40_000_000));   // còn nháp

        async Task<(decimal, decimal)> Split(Guid id) { var v = await eq.DividendAsync(h.Auditor, id); return (v.Lines.Where(l => l.PartnerCode == "CDA").Sum(l => l.Gross), v.Lines.Where(l => l.PartnerCode == "CDB").Sum(l => l.Gross)); }
        var d1 = await eq.CreateDividendAsync(h.Preparer, new(D(3, 10), "NQ 1", 10_000_000, 0));
        Assert.Equal((10_000_000m, 0m), await Split(d1.Id));
        var row = (await eq.ShareholdersAsync(h.Auditor, D(3, 10))).Single(r => r.PartnerCode == "CDB");
        Assert.Equal((0m, 40_000_000m), (row.Contributed, row.Pending));
        // Vốn còn nháp thì chưa rút được.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Cap(b, CapitalMovementKind.Withdrawal, 1))));

        await Post(vb.Id);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => eq.DecideDividendAsync(h.Approver, d1.Id, true, null)));   // cơ sở đã đổi: không duyệt tỷ lệ cũ
        var d2 = await eq.CreateDividendAsync(h.Preparer, new(D(3, 10), "NQ 2", 10_000_000, 0));
        Assert.Equal((6_000_000m, 4_000_000m), await Split(d2.Id));
        await eq.DecideDividendAsync(h.Approver, d2.Id, true, null);

        // Đảo ở kỳ sau: cơ sở tại ngày chốt không đổi, cơ sở từ ngày đảo thì đổi.
        await s.Engine.ReverseAsync(h.Approver, vb.Id, D(4, 2), "Trả lại vốn góp");
        Assert.Equal(40_000_000m, (await eq.ShareholdersAsync(h.Auditor, D(3, 31))).Single(r => r.PartnerCode == "CDB").Contributed);
        Assert.Equal(0m, (await eq.ShareholdersAsync(h.Auditor, D(4, 2))).Single(r => r.PartnerCode == "CDB").Contributed);
        Assert.Equal((6_000_000m, 4_000_000m), await Split(d2.Id));

        // Hai phiếu rút nháp không được cộng quá số đã góp; phiếu rút bị kiểm lại khi ghi sổ.
        var w = await eq.RecordMovementAsync(h.Preparer, Cap(a, CapitalMovementKind.Withdrawal, 50_000_000));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Cap(a, CapitalMovementKind.Withdrawal, 10_000_001))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Cap(b, CapitalMovementKind.Withdrawal, 1))));   // ngày 5/1 còn 40 nhưng nay đã đảo hết
        await Post(w.Id);
        // Người còn vốn mà bị tắt theo dõi: không lặng lẽ chia phần của họ cho người khác.
        await eq.UpdateShareholderAsync(h.Admin, a.Id, 100_000_000, false, false, null);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => eq.CreateDividendAsync(h.Preparer, new(D(4, 10), "NQ 3", 1_000_000, 0))));
    }

    [Fact]
    public async Task V13_Lt22_TransferFile_TakesOnlyApprovedUnchangedOrders_AndMarksCopies()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var banks = new BankAccountService(s.Db, s.Audit, h.Clock);
        await banks.AddPartnerAccountAsync(h.Admin, h.Partner["NCC01"], new("Vietcombank", null, "0011001234567", "CÔNG TY NCC MỘT"));
        async Task<PaymentOrder> Order(decimal amount, bool approve = true, string? no = null)
        {
            var o = await s.PaymentOrders.CreateAsync(h.Preparer, new PaymentOrderInput(h.Acc["BANK"], h.Partner["NCC01"], amount, D(3, 10), "Trả tiền; đợt 1", no, no is null ? null : "ACB"));
            return approve ? await s.PaymentOrders.ApproveAsync(h.Approver, o.Id) : o;
        }
        static TransferFileItem It(PaymentOrder o) => new(o.Id, o.RowVersion);
        var (o1, o2, draft) = (await Order(3_000_000), await Order(5_000_000), await Order(1, approve: false));
        Assert.Equal("CÔNG TY NCC MỘT", o1.BeneficiaryName);

        var file = await s.PaymentOrders.TransferFileAsync(h.Preparer, [It(o1), It(o2)]);
        Assert.Equal((2, 8_000_000m, false), (file.Rows.Count, file.Total, file.Copy));
        Assert.Equal(("0011001234567", "Vietcombank", "CÔNG TY NCC MỘT"), (file.Rows[0].BeneficiaryAccountNo, file.Rows[0].BeneficiaryBank, file.Rows[0].BeneficiaryName));
        Assert.Equal(PaymentOrderStatus.Approved, (await s.Db.PaymentOrders.AsNoTracking().SingleAsync(o => o.Id == o1.Id)).Status);   // xuất tệp không phải là đã gửi
        // Tên trong danh mục đổi sau khi duyệt không đổi lệnh đã duyệt.
        var acc = await s.Db.PartnerBankAccounts.SingleAsync(); acc.AccountName = "TÊN KHÁC"; await s.Db.SaveChangesAsync();
        var again = await s.PaymentOrders.TransferFileAsync(h.Preparer, [It(o1)]);
        Assert.Equal((true, 2, "CÔNG TY NCC MỘT"), (again.Copy, again.Rows[0].ExportNo, again.Rows[0].BeneficiaryName));

        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.PaymentOrders.TransferFileAsync(h.Preparer, [It(o1), It(draft)])));
        // Phiên khác hủy một lệnh trong lúc màn hình còn bản cũ: cả lô bị chặn, không xuất lô thiếu.
        await s.PaymentOrders.CancelAsync(h.Preparer, o2.Id, "Sai nội dung");
        var logs = await s.Db.AuditLogs.CountAsync(a => a.Action == "payment_order.transfer_file");
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.PaymentOrders.TransferFileAsync(h.Preparer, [It(o1), It(o2)])));
        Assert.Equal(logs, await s.Db.AuditLogs.CountAsync(a => a.Action == "payment_order.transfer_file"));
        // Số tài khoản nhập tay không có trong danh mục: phải xác nhận tên, không lấy tên đối tượng thay.
        var hand = await Order(2_000_000, no: "555666777");
        Assert.Null(hand.BeneficiaryName);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.PaymentOrders.TransferFileAsync(h.Preparer, [It(hand)])));
        hand = await s.PaymentOrders.ConfirmBeneficiaryAsync(h.Preparer, hand.Id, "Nguyễn Văn Thử", hand.RowVersion);
        Assert.Equal("Nguyễn Văn Thử", (await s.PaymentOrders.TransferFileAsync(h.Preparer, [It(hand)])).Rows.Single().BeneficiaryName);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.PaymentOrders.ConfirmBeneficiaryAsync(h.Preparer, hand.Id, "Người khác")));
        // Nhiều tài khoản mà không có mặc định: không tự chọn cái đầu tiên.
        s.Db.PartnerBankAccounts.Add(new PartnerBankAccount { Id = Ids.New(), CompanyId = h.CompanyId, PartnerId = h.Partner["NCC01"], BankName = "BIDV", AccountNo = "999888777", AccountName = "X" });
        foreach (var x in await s.Db.PartnerBankAccounts.ToListAsync()) x.IsDefault = false;
        await s.Db.SaveChangesAsync();
        Assert.Null((await Order(1_000, approve: false)).BeneficiaryAccountNo);
    }

    [Fact]
    public async Task V13_Lt04_OrdersNeverExceedWhatIsStillOwed_AtCreateApproveSend_AndOtherVouchersRespectMoneyAtTheBank()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await Phase2Fixture.ConfigureAsync(h, s);
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Góp vốn", [new(h.Acc["BANK"], Side.Debit, 20_000_000), new(h.Acc["CASH"], Side.Debit, 20_000_000), new(h.Acc["EQUITY"], Side.Credit, 40_000_000)]));
        var inv = await PostedPurchaseOfAdditiveAsync(fx);   // còn phải trả 5.500.000
        var line = Phase2Fixture.LineOf(s, inv.VoucherId!.Value, fx.A("AP"));
        PaymentOrderInput In(decimal amount) => new(h.Acc["BANK"], h.Partner["NCC01"], amount, D(3, 10), "Trả tiền hàng", SettleJournalLineId: line);
        VoucherInput Cash(decimal amount) => new(VoucherTypes.General, D(3, 11), D(3, 11), "Trả tiền mặt", [new(h.Acc["AP"], Side.Debit, amount, h.Partner["NCC01"], SettleJournalLineId: line), new(h.Acc["CASH"], Side.Credit, amount)]);

        var full = await s.PaymentOrders.CreateAsync(h.Preparer, In(5_500_000));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.PaymentOrders.CreateAsync(h.Preparer, In(1))));      // hai lệnh cùng khoản
        await h.PostedAsync(s, Cash(4_000_000));                                                                                 // trả hợp lệ ở màn khác
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.PaymentOrders.ApproveAsync(h.Approver, full.Id)));
        await s.PaymentOrders.CancelAsync(h.Preparer, full.Id, "Đã trả một phần");
        var rest = await s.PaymentOrders.ApproveAsync(h.Approver, (await s.PaymentOrders.CreateAsync(h.Preparer, In(1_500_000))).Id);
        var early = await s.Engine.CreateDraftAsync(h.Preparer, Cash(500_000));
        await s.PaymentOrders.MarkSentAsync(h.Preparer, rest.Id);
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => s.Engine.SubmitAsync(h.Preparer, early.Id)));          // tiền đang ở ngân hàng
        var (_, v) = await s.PaymentOrders.MarkExecutedAsync(h.Preparer, rest.Id, D(3, 12), "FT9");
        await PostVoucherAsync(fx, v.Id);                                                                                        // chứng từ của chính lệnh thì ghi được
        Assert.Equal(0m, await fx.Bal("AP", h.Partner["NCC01"]));
    }

    [Fact]
    public async Task V13_Lt31_IssueFromAnotherWarehouse_NeverEatsTheHoldOfThisOne()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var b = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHOB", "Kho B")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, b, CostingMethod.MovingAverage, D(1, 1), "QĐ test");
        async Task Receive(Guid wh, decimal qty) => await s.Stock.PostDocumentAsync(h.Approver, (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh, D(3, 1), D(3, 1), "Nhập",
            [new StockLineInput(fx.Add, qty, qty * 1_000, fx.A("GRNI"))], PartnerId: h.Partner["NCC01"]))).Id);
        await Receive(fx.Wh, 6);
        var order = await Orders(fx).CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], D(3, 2), "Bán", [new OrderLineInput(fx.Add, 10, 5_000)]));
        await Orders(fx).ConfirmAsync(h.Approver, order.Id);                       // giữ 6 ở kho A, chờ 4
        await Receive(b, 20);
        Task<StockDocument> Issue(Guid wh, decimal qty) => s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Issue, wh, D(3, 3), D(3, 3), "Giao",
            [new StockLineInput(fx.Add, qty, CounterAccountId: fx.A("COGS"), OrderId: order.Id, OrderLineNo: 1)], PartnerId: h.Partner["KH01"]));
        async Task<decimal> Held() => (await s.Reservations.ListAsync(h.Approver, order.Id)).Sum(r => r.Remaining);
        Assert.Equal(6m, await Held());

        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => Issue(b, 5)));   // chỉ 4 chưa giữ được lấy từ kho B
        var fromB = await Issue(b, 4);
        await s.Stock.PostDocumentAsync(h.Approver, fromB.Id);
        Assert.Equal(6m, await Held());                                            // trước đây kho A bị trừ ngầm còn 2
        await s.Stock.PostDocumentAsync(h.Approver, (await Issue(fx.Wh, 4)).Id);
        Assert.Equal(2m, await Held());
        Assert.Equal((2m, 16m), ((await s.Reservations.AvailabilityAsync(h.Approver, fx.Add, fx.Wh)).OnHand, (await s.Reservations.AvailabilityAsync(h.Approver, fx.Add, b)).OnHand));
        // Phần còn giao 2 đang giữ hết ở A: B chỉ xuất được sau khi nhả.
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => Issue(b, 2)));
        await s.Reservations.ReleaseAsync(h.Preparer, (await s.Reservations.ListAsync(h.Approver, order.Id)).Single().Id, "Đổi sang kho B");
        await s.Stock.PostDocumentAsync(h.Approver, (await Issue(b, 2)).Id);
    }

    [Fact]
    public async Task V13_Lt32_ClosingATimesheet_RequiresTheSameHoursThatWereReviewed()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var acc = new ServiceAcceptanceService(s.Db, s.Audit, h.Clock);
        var prog = new ServiceProgressService(s.Db, acc, s.Audit, h.Clock);
        var svc = await s.Stock.CreateServiceItemAsync(h.Admin, "CONG", "Công", "ca", "SALESREV", null);
        var order = await Orders(fx).CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], D(3, 1), "Dịch vụ", [new OrderLineInput(svc.Id, 100, 200_000)]));
        await Orders(fx).ConfirmAsync(h.Approver, order.Id);
        await prog.AddTimeAsync(h.Preparer, order.Id, 1, D(3, 3), "An", 3, null);
        var five = await prog.AddTimeAsync(h.Preparer, order.Id, 1, D(3, 3), "Bình", 5, null);
        var seen = await prog.PreviewTimesheetAsync(h.Preparer, order.Id, 1, D(3, 5), 2);
        Assert.Equal((8m, 4m, 2), (seen.Hours, seen.Quantity, seen.Lines.Count));
        await prog.AddTimeAsync(h.Preparer, order.Id, 1, D(3, 3), "Chi", 2, null);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => prog.CloseTimesheetAsync(h.Preparer, order.Id, 1, D(3, 5), 2, D(3, 5), seen.Fingerprint)));
        // Thay một dòng bằng dòng khác cùng số giờ cũng phải xem lại.
        var now = await prog.PreviewTimesheetAsync(h.Preparer, order.Id, 1, D(3, 5), 2);
        await prog.DeleteTimeAsync(h.Preparer, five.Id); await prog.AddTimeAsync(h.Preparer, order.Id, 1, D(3, 3), "Dũng", 5, null);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => prog.CloseTimesheetAsync(h.Preparer, order.Id, 1, D(3, 5), 2, D(3, 5), now.Fingerprint)));
        now = await prog.PreviewTimesheetAsync(h.Preparer, order.Id, 1, D(3, 5), 2);
        var a = await prog.CloseTimesheetAsync(h.Preparer, order.Id, 1, D(3, 5), 2, D(3, 5), now.Fingerprint);
        Assert.Equal((5m, now.Quantity), (a.Lines.Single().Quantity, 5m));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => prog.CloseTimesheetAsync(h.Preparer, order.Id, 1, D(3, 5), 2, D(3, 5), now.Fingerprint)));   // phiên thứ hai
        await acc.DecideAsync(h.Approver, a.Id, true, null);
        await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26T", "DV9", D(3, 6), D(3, 6), "Đợt 1", [new InvoiceLineInput(200_000, Quantity: 3, OrderId: order.Id, OrderLineNo: 1)]));
        Assert.Equal(2m, Assert.Single(await acc.InvoiceCandidatesAsync(h.Auditor, InvoiceKind.Sales, h.Partner["KH01"])).Remaining);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task V13_Lt33_WriteOff_IsCheckedAgainstWhatIsStillOwed(bool paidMeanwhile)
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        foreach (var (code, role) in new[] { ("PROV", "BAD_DEBT_PROVISION"), ("BDEXP", "BAD_DEBT_EXPENSE") }) { h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code)).Id; await s.Rules.SetRoleMappingAsync(h.Admin, role, code); }
        var sale = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Phải thu", [new(h.Acc["AR"], Side.Debit, 10_000_000, h.Partner["KH01"]), new(h.Acc["SALESREV"], Side.Credit, 10_000_000)]));
        var line = Phase2Fixture.LineOf(s, sale.Id, h.Acc["AR"]);
        var appr = new SalesApprovalService(s.Db, s.Engine, s.Audit, h.Clock);
        WriteOffInput Ask(decimal amount, decimal provision = 0) => new(h.Partner["KH01"], "Khó đòi", "QĐ 1", [new(line, amount, provision)]);
        var w = await appr.RequestWriteOffAsync(h.Preparer, Ask(6_000_000, 2_000_000));
        await appr.DecideWriteOffAsync(h.Approver, w.Id, true, null);
        if (paidMeanwhile)
        {
            await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 5), D(3, 5), "Khách trả", [new(h.Acc["CASH"], Side.Debit, 5_000_000), new(h.Acc["AR"], Side.Credit, 5_000_000, h.Partner["KH01"], SettleJournalLineId: line)]));
            Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => appr.CreateWriteOffVoucherAsync(h.Preparer, w.Id, D(3, 10))));
            Assert.Equal(5_000_000m, await fx.Bal("AR"));
            await appr.CancelWriteOffAsync(h.Preparer, w.Id, "Khách đã trả một phần");
            Assert.Equal(5_000_000m, Assert.Single(await appr.CandidatesAsync(h.Auditor, h.Partner["KH01"], D(3, 15))).Open);
            return;
        }
        var v = await appr.CreateWriteOffVoucherAsync(h.Preparer, w.Id, D(3, 10));
        await s.Engine.CancelAsync(h.Preparer, v.Id, "Nhập sai ngày");
        Assert.Equal(4_000_000m, Assert.Single(await appr.CandidatesAsync(h.Auditor, h.Partner["KH01"], D(3, 15))).Open);   // phiếu vẫn được duyệt nên vẫn giữ chỗ
        await PostVoucherAsync(fx, (await appr.CreateWriteOffVoucherAsync(h.Preparer, w.Id, D(3, 10))).Id);
        Assert.Equal((4_000_000m, 2_000_000m, 4_000_000m), (await fx.Bal("AR"), await fx.Bal("PROV"), await fx.Bal("BDEXP")));
        Assert.Equal(4_000_000m, Assert.Single(await appr.CandidatesAsync(h.Auditor, h.Partner["KH01"], D(3, 15))).Open);   // trước đây trừ hai lần, khoản còn nợ biến mất
        await appr.RequestWriteOffAsync(h.Preparer, Ask(4_000_000));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => appr.RequestWriteOffAsync(h.Preparer, Ask(1))));
    }

    [Fact]
    public void V13_Lt27_BusinessDay_FollowsVietnamTime()
    {
        var clock = new FakeClock { UtcNow = new DateTime(2026, 3, 31, 17, 15, 0, DateTimeKind.Utc) };   // 00:15 ngày 01/04 tại Việt Nam
        Assert.Equal(D(4, 1), clock.Today());
        clock.UtcNow = new DateTime(2026, 3, 31, 16, 59, 0, DateTimeKind.Utc);
        Assert.Equal(D(3, 31), clock.Today());
    }

    [Fact]
    public async Task V13_Lt26_PurchaseReturn_PairsTheRightOriginalLineWithItsOwnIssue_EvenForTheSameItem()
    {
        using var fx = await SetupAsync();
        var (r1, r2) = (await DraftReceiptAsync(fx, 100, D(3, 2), fx.Add), await DraftReceiptAsync(fx, 50, D(3, 2), fx.Add));
        var inv = await fx.Inv.PostAsync(fx.H.Approver, (await fx.Inv.CreateAsync(fx.H.Preparer, Purchase(fx, "0000326",
            new InvoiceLineInput(50_000, r1.Id, 1, VatRate: 10), new InvoiceLineInput(60_000, r2.Id, 1, VatRate: 10)))).Id);
        var issue = await fx.Inv.CreatePurchaseReturnIssueAsync(fx.H.Preparer, inv.Id, 2, 20, D(3, 10));

        var options = await fx.Inv.ReturnOptionsAsync(fx.H.Auditor, inv.Id);
        Assert.Equal([(1, 100m, 100m), (2, 50m, 30m)], options.Select(o => (o.LineNo, o.Quantity!.Value, o.Remaining)));
        Assert.Empty(options[0].StockLines);                                                 // phiếu lập từ dòng 2 không mời cho dòng 1 dù cùng mã hàng
        Assert.Equal((issue.Id, 1, 20m, true), Assert.Single(options[1].StockLines) is var o2 ? (o2.DocumentId, o2.LineNo, o2.Quantity, o2.ForThisLine) : default);

        AdjustmentInput Credit(int line, int stockLine = 1) => new(inv.Id, InvoicePurpose.Return, "1C26TAA", "0000327", D(3, 10), D(3, 10), "Trả 20 kg", [new AdjustmentLineInput(line, issue.Id, stockLine)]);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, Credit(1))));      // gọi thẳng API với cặp sai
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, Credit(2, 9))));           // dòng phiếu không có
        var credit = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, Credit(2));
        Assert.Equal(1_200_000m, credit.Lines[0].FunctionalAmount);                          // giá của dòng 2, không phải dòng 1
        Assert.Empty((await fx.Inv.ReturnOptionsAsync(fx.H.Auditor, inv.Id))[1].StockLines); // phiếu đã nằm trên hóa đơn trả hàng
        await fx.Inv.PostAsync(fx.H.Approver, credit.Id);
        var after = (await fx.Inv.ReturnOptionsAsync(fx.H.Auditor, inv.Id))[1];
        Assert.Equal((20m, 0m, 30m), (after.Returned, after.Pending, after.Remaining));
        await LedgerInvariants.AssertAsync(fx.S.Db);
    }
}
