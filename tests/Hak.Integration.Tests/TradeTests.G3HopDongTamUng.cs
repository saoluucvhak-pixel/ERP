using Hak.Application.Accounting;
using Hak.Application.Cycles;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Đợt rà 30/12/2026, nhóm hợp đồng: thanh lý hợp đồng có hàng trả lại (T7), mốc trả bằng chứng từ đã đảo (T8), chi phí trực tiếp chỉ trên tài khoản chi phí (L1),
/// hủy đơn đã có nghiệm thu, lệnh bán hàng (L3), thanh lý không cần quyền xem báo cáo (L4), thành tiền dự kiến của đề nghị mua hàng theo đồng tiền hạch toán (L11). Số liệu giả.
/// </summary>
public partial class TradeTests
{
    /// <summary>T7: phiếu trả hàng không gắn đơn nên số đã nhận không trừ hàng trả; phần chưa lập hóa đơn là đã nhận − đã lập hóa đơn, không trừ hàng trả lại lần nữa.</summary>
    [Fact]
    public async Task ContractClose_WithGoodsReturned_DoesNotCountTheReturnAsNotInvoiced()
    {
        using var fx = await SetupAsync();
        var orders = OrdersOf(fx);
        var contracts = new ContractService(fx.S.Db, fx.S.Audit, fx.H.Clock);
        var c = await ActivePurchaseContractAsync(fx, "HĐ phụ gia", (fx.Add, 100, 100));
        var o = await orders.CreateAsync(fx.H.Preparer, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 10, 100)) with { ContractId = c.Id });
        o = await orders.ConfirmAsync(fx.H.Approver, o.Id);
        var r1 = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, ReceiptFor(fx, o, (1, 6)));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, r1.Id);
        var r2 = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, ReceiptFor(fx, o, (1, 4)));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, r2.Id);
        InvoiceInput Bill(string no, Guid receipt) => new(InvoiceKind.Purchase, fx.H.Partner["NCC01"], "1C26TAA", no, D(3, 3), D(3, 3), "Mua phụ gia",
            [new InvoiceLineInput(100, receipt, 1, VatRate: 10, OrderId: o.Id, OrderLineNo: 1)]);
        var bill = await fx.Inv.CreateAsync(fx.H.Preparer, Bill("0000071", r1.Id));
        await fx.Inv.PostAsync(fx.H.Approver, bill.Id);

        // Trả nhà cung cấp 2 kg của hóa đơn 6 kg.
        var back = await fx.Inv.CreatePurchaseReturnIssueAsync(fx.H.Preparer, bill.Id, 1, 2, D(3, 10));
        var credit = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, new AdjustmentInput(bill.Id, InvoicePurpose.Return, "1C26TAA", "0000072", D(3, 10), D(3, 10),
            "Trả 2 kg", [new AdjustmentLineInput(1, back.Id, 1)]));
        await fx.Inv.PostAsync(fx.H.Approver, credit.Id);
        var line = (await orders.FulfilmentAsync(fx.H.Auditor, o.Id)).Lines.Single();
        Assert.Equal((10m, 6m, 2m), (line.StockPosted, line.Invoiced, line.ReturnedQty));

        // Đã nhận 10, lập hóa đơn 6: còn 4 chưa lập hóa đơn (trước đây báo 10 − (6 − 2) = 6).
        var check = await contracts.CloseCheckAsync(fx.H.Auditor, c.Id);
        var notInvoiced = Assert.Single(check.Items, i => i.Kind == "NOT_INVOICED");
        Assert.Contains("đã nhận 4 kg chưa lập hóa đơn", notInvoiced.Message);

        // Lập hóa đơn nốt 4 kg: không còn dòng chưa lập hóa đơn dù có hàng trả lại (trước đây còn báo 2).
        var bill2 = await fx.Inv.CreateAsync(fx.H.Preparer, Bill("0000073", r2.Id));
        await fx.Inv.PostAsync(fx.H.Approver, bill2.Id);
        Assert.DoesNotContain((await contracts.CloseCheckAsync(fx.H.Auditor, c.Id)).Items, i => i.Kind == "NOT_INVOICED");
    }

    /// <summary>T8: mốc ghi nhận từ phiếu thu đã bị đảo không còn là đã thanh toán ở bảng tồn đọng, như màn xem hợp đồng; thanh lý cần duyệt và lý do.</summary>
    [Fact]
    public async Task ContractClose_MilestonePaidByAReversedReceipt_IsStillOutstanding()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Clock.UtcNow = new DateTime(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        var svc = await s.Stock.CreateServiceItemAsync(h.Admin, "DV", "Bốc xếp", "tấn", "SALESREV", null);
        var id = await ActiveSalesContractAsync(fx, "HĐ dịch vụ", svc.Id, 100_000_000, new ContractMilestoneInput("Tạm ứng", 50, 50_000_000, D(3, 10)));
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        var m = Assert.Single((await contracts.GetAsync(h.Auditor, id)).Milestones);
        Receipt(fx, D(3, 9), 50_000_000, out var input);
        var v = await h.PostedAsync(s, input);
        await contracts.RecordPaymentFromVoucherAsync(h.Preparer, id, m.Id, v.Number);
        Assert.True((await contracts.CloseCheckAsync(h.Auditor, id)).Clean);

        await s.Engine.ReverseAsync(h.Approver, v.Id, D(3, 12), "Thu nhầm khách");
        Assert.Equal(0m, Assert.Single((await contracts.GetAsync(h.Auditor, id)).Milestones).PaidAmount);
        var item = Assert.Single((await contracts.CloseCheckAsync(h.Auditor, id)).Items);
        Assert.Equal(("MILESTONE_UNPAID", (decimal?)50_000_000m), (item.Kind, item.Amount));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => contracts.CompleteAsync(h.Preparer, id, null)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => contracts.CompleteAsync(h.Preparer, id, "Khách không trả")));
        Assert.Equal(ContractStatus.Completed, (await contracts.CompleteAsync(h.Approver, id, "Khách không trả, chuyển thu hồi nợ")).Status);
    }

    /// <summary>L1: chi phí trực tiếp của hợp đồng bán chỉ gắn vào tài khoản chi phí, giá vốn (loại 6, 8); dở dang 154, trả trước 242 bị chặn ở máy chủ.</summary>
    [Fact]
    public async Task ContractDirectCost_IsOnlyAcceptedOnExpenseAccounts()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Clock.UtcNow = new DateTime(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        var svc = await s.Stock.CreateServiceItemAsync(h.Admin, "DV", "Bốc xếp", "tấn", "SALESREV", null);
        var a = await ActiveSalesContractAsync(fx, "HĐ A", svc.Id, 500_000_000);
        foreach (var (code, name) in new[] { ("154", "Chi phí SXKD dở dang (thử)"), ("242", "Chi phí trả trước (thử)"), ("632", "Giá vốn hàng bán (thử)") })
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, name)).Id;
        VoucherInput Tagged(string account) => new(VoucherTypes.General, D(3, 10), D(3, 10), "Chi phí HĐ A",
            [new(fx.A(account), Side.Debit, 1_000_000, SalesContractId: a), new(fx.A("AP"), Side.Credit, 1_000_000, h.Partner["NCC01"])]);

        foreach (var code in new[] { "154", "242" })
        {
            var e = await Assert.ThrowsAsync<DomainException>(() => h.PostedAsync(s, Tagged(code)));
            Assert.Equal(ErrorCodes.ValidationFailed, e.Code);
            Assert.Contains("loại 6, 8", e.Message);
        }
        await h.PostedAsync(s, Tagged("632"));
        Assert.True(ContractControl.IsDirectCostAccount("811"));
        Assert.False(ContractControl.IsDirectCostAccount("5111"));
    }

    /// <summary>L3: hủy đơn dùng cùng tiêu chí "đã phát sinh" với khóa sửa đơn: nghiệm thu dịch vụ chưa từ chối, lệnh bán hàng chưa hủy thì phải đóng đơn; hủy chúng rồi thì hủy được.</summary>
    [Fact]
    public async Task OrderCancel_IsRefused_WhileAServiceAcceptanceOrASalesDispatchIsLive()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var orders = OrdersOf(fx);
        var acceptances = new ServiceAcceptanceService(s.Db, s.Audit, h.Clock);
        var svc = await s.Stock.CreateServiceItemAsync(h.Admin, "DV", "Bốc xếp", "tấn", "SALESREV", null);
        var service = await orders.CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], D(3, 2), "Dịch vụ bốc xếp", [new OrderLineInput(svc.Id, 1, 10_000_000)]));
        service = await orders.ConfirmAsync(h.Approver, service.Id);
        var accepted = await acceptances.CreateAsync(h.Preparer, new ServiceAcceptanceInput(service.Id, D(3, 5), [new ServiceAcceptanceLineInput(1, 1)]));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => orders.CancelAsync(h.Preparer, service.Id, "Khách hủy")));
        await acceptances.CancelAsync(h.Preparer, accepted.Id, "Lập nhầm");
        Assert.Equal(OrderStatus.Cancelled, (await orders.CancelAsync(h.Preparer, service.Id, "Khách hủy")).Status);

        var dispatches = new SalesDispatchService(s.Db, s.Stock, fx.Inv, s.Audit, h.Clock);
        var goods = await orders.CreateAsync(h.Preparer, OrderOf(fx, InvoiceKind.Sales, (fx.Add, 10, 100)));
        goods = await orders.ConfirmAsync(h.Approver, goods.Id);
        var lbh = await dispatches.CreateDispatchAsync(h.Preparer, new DispatchInput(goods.Id, fx.Wh, D(3, 6), null, null, [new DispatchLineInput(1, 5)]));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => orders.CancelAsync(h.Preparer, goods.Id, "Khách hủy")));
        await dispatches.CancelDispatchAsync(h.Preparer, lbh.Id, "Khách hoãn");
        Assert.Equal(OrderStatus.Cancelled, (await orders.CancelAsync(h.Preparer, goods.Id, "Khách hủy")).Status);
    }

    /// <summary>L4: người có quyền đơn hàng và quyền duyệt thanh lý được hợp đồng còn việc dở mà không cần quyền xem báo cáo; xem trước bảng tồn đọng vẫn cần quyền xem.</summary>
    [Fact]
    public async Task ContractComplete_DoesNotNeedReportView()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        await s.Setup.CreateRoleAsync(h.AdminId, "THANHLYHD", "Thanh lý hợp đồng", [Permissions.InvoiceDocument, Permissions.VoucherApprove]);
        var uid = (await s.Setup.CreateUserAsync(h.AdminId, "thanhly", "Người thanh lý hợp đồng", "Tam-" + TestHost.Password)).Id;
        await s.Setup.GrantRoleAsync(h.AdminId, uid, h.CompanyId, "THANHLYHD");
        var closer = await s.Auth.ResolveContextAsync(uid, h.CompanyId);
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        var c = await ActivePurchaseContractAsync(fx, "HĐ phụ gia", (fx.Add, 100, 100));
        var o = await OrdersOf(fx).CreateAsync(h.Preparer, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 10, 100)) with { ContractId = c.Id });
        await OrdersOf(fx).ConfirmAsync(h.Approver, o.Id);

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => contracts.CloseCheckAsync(closer, c.Id)));
        var done = await contracts.CompleteAsync(closer, c.Id, "Nhà cung cấp ngừng giao");
        Assert.Equal(ContractStatus.Completed, done.Status);
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(x => x.Action == "contract.complete_outstanding"));
    }

    /// <summary>L11: thành tiền dự kiến của đề nghị mua hàng làm tròn từng dòng theo số lẻ của đồng tiền hạch toán, như phiếu in DNMH (trước làm tròn 0 số lẻ).</summary>
    [Fact]
    public async Task PurchaseRequest_EstimatedTotal_RoundsLikeThePrintedForm()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var vt = (await s.Stock.CreateItemAsync(h.Admin, "VTBT", "Vòng bi băng tải", "cái", "INV")).Id;
        PurchaseRequestInput Input() => new(D(3, 1), D(3, 20), "Vật tư nhập khẩu", [new PurchaseRequestLineInput(fx.Add, 2, 10.2525m), new PurchaseRequestLineInput(vt, 1, 3.3333m)]);
        // VND: 20,505 → 21; 3,3333 → 3.
        Assert.Equal(24m, (await RequestsOf(fx).CreateAsync(h.Preparer, Input())).EstimatedTotal);

        // Hạch toán bằng USD (2 số lẻ): 20,51 + 3,33.
        await s.Db.Companies.Where(x => x.Id == h.CompanyId).ExecuteUpdateAsync(x => x.SetProperty(c => c.FunctionalCurrency, "USD"));
        var r = await RequestsOf(fx).CreateAsync(h.Preparer, Input());
        Assert.Equal(23.84m, r.EstimatedTotal);
        Assert.Equal(23.84m, (await RequestsOf(fx).GetAsync(h.Auditor, r.Id)).EstimatedTotal);
    }
}
