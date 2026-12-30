using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>Mục 38 của khảo sát: đơn đã phát sinh chứng từ không đổi, không bỏ hợp đồng; đơn chưa phát sinh và đơn cũ chưa gắn hợp đồng thì vẫn sửa, gán được. Số liệu giả.</summary>
public partial class TradeTests
{
    private static async Task<Contract> ActivePurchaseContractAsync(Fx fx, string name, params (Guid Item, decimal Qty, decimal Price)[] lines)
    {
        var contracts = new ContractService(fx.S.Db, fx.S.Audit, fx.H.Clock);
        var c = await contracts.CreateAsync(fx.H.Preparer, new ContractInput(InvoiceKind.Purchase, name, ContractCategory.Quantity, fx.H.Partner["NCC01"], D(1, 1), D(12, 31),
            lines.Select(l => new ContractLineInput(l.Item, l.Qty, l.Price)).ToList()));
        await contracts.SubmitAsync(fx.H.Preparer, c.Id);
        return await contracts.DecideAsync(fx.H.Approver, c.Id, true, null);
    }

    [Fact]
    public async Task Order_WithPostedReceipt_CannotMoveToAnotherContract_OrDropIt()
    {
        using var fx = await SetupAsync();
        var orders = OrdersOf(fx);
        var a = await ActivePurchaseContractAsync(fx, "HĐ A", (fx.Add, 100, 100));
        var b = await ActivePurchaseContractAsync(fx, "HĐ B", (fx.Add, 100, 100));
        var input = OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 10, 100)) with { ContractId = a.Id };

        // Chưa phát sinh: đổi hợp đồng khi còn nháp vẫn được.
        var draft = await orders.CreateAsync(fx.H.Preparer, input);
        draft = await orders.UpdateDraftAsync(fx.H.Preparer, draft.Id, draft.RowVersion, input with { ContractId = b.Id });
        Assert.Equal((b.Id, b.Code), (draft.ContractId, draft.ContractNo));

        // Đã nhận một phần rồi thu hồi xác nhận: không đổi sang hợp đồng khác, không bỏ hợp đồng; sửa phần chưa thực hiện vẫn được.
        var o = await orders.CreateAsync(fx.H.Preparer, input);
        o = await orders.ConfirmAsync(fx.H.Approver, o.Id);
        var r = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, ReceiptFor(fx, o, (1, 4)));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, r.Id);
        o = await orders.RecallAsync(fx.H.Preparer, o.Id, "Sửa số lượng", o.RowVersion);
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => orders.UpdateDraftAsync(fx.H.Preparer, o.Id, o.RowVersion, input with { ContractId = b.Id })));
        Assert.Equal(ErrorCodes.OrderMismatch, await CodeOf(() => orders.UpdateDraftAsync(fx.H.Preparer, o.Id, o.RowVersion, input with { ContractId = null })));
        var kept = await orders.UpdateDraftAsync(fx.H.Preparer, o.Id, o.RowVersion, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 8, 100)) with { ContractId = a.Id });
        Assert.Equal((a.Id, 8m), (kept.ContractId, kept.Lines[0].Quantity));
        Assert.Equal(8m, (await new ContractService(fx.S.Db, fx.S.Audit, fx.H.Clock).GetAsync(fx.H.Auditor, a.Id)).Lines[0].OrderedQty);
    }

    [Fact]
    public async Task LegacyOrder_WithReceipt_CanStillBeLinkedToAContract_WithinItsLimit()
    {
        using var fx = await SetupAsync();
        var orders = OrdersOf(fx);
        var a = await ActivePurchaseContractAsync(fx, "HĐ A", (fx.Add, 5, 100));
        var o = await ConfirmedOrderAsync(fx, InvoiceKind.Purchase, (fx.Add, 10, 100));   // đơn cũ, chỉ có số hợp đồng gõ tay (hoặc không có)
        var r = await fx.S.Stock.CreateDocumentAsync(fx.H.Preparer, ReceiptFor(fx, o, (1, 4)));
        await fx.S.Stock.PostDocumentAsync(fx.H.Approver, r.Id);
        o = await orders.RecallAsync(fx.H.Preparer, o.Id, "Gán hợp đồng", o.RowVersion);

        // Gán vào hợp đồng vẫn qua kiểm soát cam kết: 10 vượt 5; giảm còn 5 (đã nhận 4) thì gán được.
        Assert.Equal(ErrorCodes.ContractLimitExceeded, await CodeOf(() => orders.UpdateDraftAsync(fx.H.Preparer, o.Id, o.RowVersion, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 10, 100)) with { ContractId = a.Id })));
        var linked = await orders.UpdateDraftAsync(fx.H.Preparer, o.Id, o.RowVersion, OrderOf(fx, InvoiceKind.Purchase, (fx.Add, 5, 100)) with { ContractId = a.Id });
        Assert.Equal(a.Id, linked.ContractId);
    }
}
