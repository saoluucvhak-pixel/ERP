using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Mục 41 của khảo sát: thanh lý hợp đồng xem bảng tồn đọng: đơn mở, phiếu kho nháp, hàng chưa nhận, đã nhận chưa lập hóa đơn, hóa đơn còn nợ. Còn việc dở thì cần quyền duyệt
/// và lý do; xong hết thì người lập thanh lý được như trước. Thanh lý không đụng công nợ. Số liệu giả.
/// </summary>
public partial class TradeTests
{
    [Fact]
    public async Task ContractClose_ListsWhatIsLeft_AndNeedsApproverAndReason_UntilDone()
    {
        using var fx = await SetupAsync();
        var orders = OrdersOf(fx);
        var contracts = new ContractService(fx.S.Db, fx.S.Audit, fx.H.Clock);
        var c = await ActivePurchaseContractAsync(fx, "HĐ phụ gia", (fx.Add, 100, 100));
        var o = await orders.CreateAsync(fx.H.Preparer, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 10, 100)) with { ContractId = c.Id });
        o = await orders.ConfirmAsync(fx.H.Approver, o.Id);
        var r = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, ReceiptFor(fx, o, (1, 6)));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, r.Id);

        // Đơn còn mở, còn 4 chưa nhận, 6 đã nhận chưa có hóa đơn.
        var check = await contracts.CloseCheckAsync(fx.H.Auditor, c.Id);
        Assert.Equal(["OPEN_ORDER", "NOT_DELIVERED", "NOT_INVOICED"], check.Items.Select(i => i.Kind).ToArray());
        Assert.Contains("chưa nhận 4", check.Items[1].Message);

        // Có hóa đơn nhưng chưa trả tiền: còn công nợ phải trả.
        var bill = await fx.Inv.CreateAsync(fx.H.Preparer, new InvoiceInput(InvoiceKind.Purchase, fx.H.Partner["NCC01"], "1C26TAA", "0000041", D(3, 3), D(3, 3), "Mua phụ gia",
            [new InvoiceLineInput(100, r.Id, 1, VatRate: 10, OrderId: o.Id, OrderLineNo: 1)]));
        await fx.Inv.PostAsync(fx.H.Approver, bill.Id);
        await orders.CloseAsync(fx.H.Preparer, o.Id, "Nhà cung cấp hết hàng", o.RowVersion);
        check = await contracts.CloseCheckAsync(fx.H.Auditor, c.Id);
        var open = Assert.Single(check.Items);
        Assert.Equal(("OPEN_INVOICE", 660m), (open.Kind, open.Amount));                                  // 600 + 10% thuế

        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => contracts.CompleteAsync(fx.H.Approver, c.Id, null)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => contracts.CompleteAsync(fx.H.Preparer, c.Id, "Đóng sớm")));
        var done = await contracts.CompleteAsync(fx.H.Approver, c.Id, "Đóng sớm, còn trả tiền hóa đơn sau");
        Assert.Equal(ContractStatus.Completed, done.Status);
        // Thanh lý không xóa công nợ: hóa đơn vẫn còn phải trả.
        var stillOpen = (await orders.FulfilmentAsync(fx.H.Auditor, o.Id)).Invoices.Single();
        Assert.Equal(660m, stillOpen.Open);
    }

    [Fact]
    public async Task ContractClose_WithNothingLeft_NeedsNoReasonOrApprover()
    {
        using var fx = await SetupAsync();
        var contracts = new ContractService(fx.S.Db, fx.S.Audit, fx.H.Clock);
        var c = await ActivePurchaseContractAsync(fx, "HĐ chưa dùng", (fx.Add, 100, 100));
        Assert.True((await contracts.CloseCheckAsync(fx.H.Auditor, c.Id)).Clean);
        Assert.Equal(ContractStatus.Completed, (await contracts.CompleteAsync(fx.H.Preparer, c.Id, null)).Status);
        Assert.Equal(0, await fx.S.Db.AuditLogs.CountAsync(a => a.Action == "contract.complete_outstanding"));
    }
}
