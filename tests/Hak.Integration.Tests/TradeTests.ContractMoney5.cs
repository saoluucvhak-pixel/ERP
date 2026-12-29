using Hak.Application.Accounting;
using Hak.Application.Cycles;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Quyết định 24 đến 26 (29/12/2026): mốc hợp đồng lấy số từ chứng từ thu chi thật; lãi lỗ theo hợp đồng chia chi phí chung theo tiêu thức người dùng chọn. Số liệu thử.</summary>
public partial class TradeTests
{
    private static async Task<Guid> ActiveSalesContractAsync(Fx fx, string name, Guid item, decimal amount, params ContractMilestoneInput[] milestones)
    {
        var (h, s) = (fx.H, fx.S);
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        var c = await contracts.CreateAsync(h.Preparer, new ContractInput(InvoiceKind.Sales, name, ContractCategory.Value, h.Partner["KH01"], D(3, 1), D(12, 31), [], TotalAmount: amount, Milestones: milestones));
        await contracts.SubmitAsync(h.Preparer, c.Id);
        await contracts.DecideAsync(h.Approver, c.Id, true, null, (await contracts.GetAsync(h.Auditor, c.Id)).Header.Version);
        return c.Id;
    }

    [Fact]
    public async Task Milestone_FromPostedReceipt_IsVerified_SplitsAcrossMilestones_AndAReversedReceiptStopsCounting()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        fx.H.Clock.UtcNow = new DateTime(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        var svc = await s.Stock.CreateServiceItemAsync(h.Admin, "DV", "Bốc xếp", "tấn", "SALESREV", null);
        var id = await ActiveSalesContractAsync(fx, "HĐ dịch vụ", svc.Id, 100_000_000, new("Tạm ứng", 50, 50_000_000, D(3, 10)), new("Quyết toán", 50, 50_000_000, D(4, 10)));
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        var ms = (await contracts.GetAsync(h.Auditor, id)).Milestones;
        Receipt(fx, D(3, 14), 70_000_000, out var r14); var v14 = await h.PostedAsync(s, r14);
        Receipt(fx, D(3, 12), 20_000_000, out var r12); var v12 = await h.PostedAsync(s, r12);
        var draft = await s.Engine.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, D(3, 15), D(3, 15), "Chưa ghi sổ", [new(fx.A("CASH"), Side.Debit, 1_000_000), new(fx.A("AR"), Side.Credit, 1_000_000, h.Partner["KH01"])]));

        Assert.Equal(ErrorCodes.InvalidStateTransition, (await Assert.ThrowsAsync<DomainException>(() => contracts.RecordPaymentFromVoucherAsync(h.Preparer, id, ms[0].Id, draft.Number))).Code);
        // Phiếu 70 triệu chia hai mốc: 50 triệu vào mốc 1 (lấy phần còn lại), 20 triệu còn lại vào mốc 2; gắn tiếp thì chứng từ đã hết.
        await contracts.RecordPaymentFromVoucherAsync(h.Preparer, id, ms[0].Id, v14.Number);
        await contracts.RecordPaymentFromVoucherAsync(h.Preparer, id, ms[1].Id, v14.Number);
        Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<DomainException>(() => contracts.RecordPaymentFromVoucherAsync(h.Preparer, id, ms[1].Id, v14.Number))).Code);
        // Phiếu ngày 12/03 nhập sau phiếu 14/03: ngày trả gần nhất vẫn là 14/03.
        await contracts.RecordPaymentFromVoucherAsync(h.Preparer, id, ms[1].Id, v12.Number);
        var view = await contracts.GetAsync(h.Auditor, id);
        var second = view.Milestones.Single(m => m.Id == ms[1].Id);
        Assert.Equal((40_000_000m, D(3, 14)), (second.PaidAmount, second.LastPaidDate));
        Assert.All(second.Payments!, p => Assert.True(p.Verified));

        // Đảo phiếu 14/03: hai lần gắn với nó không còn tính; mốc 2 còn 20 triệu ngày 12/03.
        await s.Engine.ReverseAsync(h.Approver, v14.Id, D(3, 20), "Thu nhầm");
        view = await contracts.GetAsync(h.Auditor, id);
        second = view.Milestones.Single(m => m.Id == ms[1].Id);
        Assert.Equal((20_000_000m, D(3, 12)), (second.PaidAmount, second.LastPaidDate));
        Assert.Equal(0m, view.Milestones.Single(m => m.Id == ms[0].Id).PaidAmount);
        Assert.Contains(second.Payments!, p => p.VoucherReversed && !p.Verified);

        // Đợt rà mã 29/12/2026: chứng từ có Có phải thu của khách nhưng không phải thu tiền (giảm trừ không qua tiền, chứng từ đảo một khoản ghi Nợ phải thu) thì từ chối.
        var allowance = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 16), D(3, 16), "Giảm trừ công nợ", [new(fx.A("EXP"), Side.Debit, 3_000_000), new(fx.A("AR"), Side.Credit, 3_000_000, h.Partner["KH01"])]));
        var billed = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 16), D(3, 16), "Ghi nợ khách", [new(fx.A("AR"), Side.Debit, 4_000_000, h.Partner["KH01"]), new(fx.A("REV"), Side.Credit, 4_000_000)]));
        var undo = await s.Engine.ReverseAsync(h.Approver, billed.Id, D(3, 17), "Ghi nhầm");
        foreach (var no in new[] { allowance.Number, undo.Number })
            Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<DomainException>(() => contracts.RecordPaymentFromVoucherAsync(h.Preparer, id, ms[0].Id, no))).Code);

        // Số nhập tay vẫn được, nhưng là chưa xác minh.
        await contracts.RecordPaymentAsync(h.Preparer, id, ms[0].Id, 5_000_000, D(3, 21), "Khách báo đã chuyển");
        Assert.Contains((await contracts.GetAsync(h.Auditor, id)).Milestones.Single(m => m.Id == ms[0].Id).Payments!, p => !p.Verified && p.VoucherId is null);
    }

    private static void Receipt(Fx fx, DateOnly d, decimal amount, out VoucherInput input)
        => input = new VoucherInput(VoucherTypes.General, d, d, "Khách trả tiền", [new(fx.A("BANK"), Side.Debit, amount), new(fx.A("AR"), Side.Credit, amount, fx.H.Partner["KH01"])]);

    [Fact]
    public async Task ContractProfit_SplitsOverheadByChosenBasis_KeepsUnlinkedApart_AndListsTypedOnlyOrders()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        h.Clock.UtcNow = new DateTime(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        var svc = await s.Stock.CreateServiceItemAsync(h.Admin, "DV", "Bốc xếp", "tấn", "SALESREV", null);
        var a = await ActiveSalesContractAsync(fx, "HĐ A", svc.Id, 500_000_000);
        var b = await ActiveSalesContractAsync(fx, "HĐ B", svc.Id, 500_000_000);
        var orders = Orders(fx); var acc = new ServiceAcceptanceService(s.Db, s.Audit, h.Clock);
        async Task SellAsync(Guid? contract, string no, decimal amount, string? typed = null)
        {
            var o = await orders.CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], D(3, 2), "Dịch vụ", [new OrderLineInput(svc.Id, 1, amount)], ContractId: contract, ContractNo: typed));
            await orders.ConfirmAsync(h.Approver, o.Id);
            await acc.DecideAsync(h.Approver, (await acc.CreateAsync(h.Preparer, new(o.Id, D(3, 5), [new(1, 1)]))).Id, true, null);
            await fx.Inv.PostAsync(h.Approver, (await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KH01"], "1C26T", no, D(3, 6), D(3, 6), "Bán", [new InvoiceLineInput(amount, Quantity: 1, OrderId: o.Id, OrderLineNo: 1)]))).Id);
        }
        await SellAsync(a, "A1", 120_000_000);
        await SellAsync(b, "B1", 30_000_000);
        await SellAsync(null, "X1", 10_000_000, typed: "HĐ-GÕ-TAY-01");
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 20), D(3, 20), "Chi phí chung", [new(fx.A("EXP"), Side.Debit, 15_000_000), new(fx.A("AP"), Side.Credit, 15_000_000, fx.H.Partner["NCC01"])]));

        var profit = new ContractProfitService(s.Db);
        var r = await profit.RunAsync(h.Auditor, new ContractProfitInput(D(3, 1), D(3, 31), ["EXP"]));
        Assert.Equal([(a, 120_000_000m, 12_000_000m, 108_000_000m), (b, 30_000_000m, 3_000_000m, 27_000_000m)], r.Rows.Select(x => (x.ContractId!.Value, x.Revenue, x.Overhead, x.Net)));
        Assert.Equal((15_000_000m, 15_000_000m, 0m), (r.OverheadTotal, r.OverheadAllocated, r.OverheadPending));
        Assert.Equal(10_000_000m, r.Unlinked.Revenue);                                     // không gán theo đối tác
        Assert.Equal("HĐ-GÕ-TAY-01", Assert.Single(r.TypedOnly).ContractNo);

        // Theo giá vốn: dịch vụ không có giá vốn nên mẫu số bằng 0, chi phí chung để chờ.
        var byCost = await profit.RunAsync(h.Auditor, new ContractProfitInput(D(3, 1), D(3, 31), ["EXP"], OverheadBasis.Cost));
        Assert.Equal((0m, 15_000_000m), (byCost.OverheadAllocated, byCost.OverheadPending));
        Assert.NotNull(byCost.PendingReason);

        // Nhập trọng số (ví dụ giờ công) 1 : 2.
        var manual = await profit.RunAsync(h.Auditor, new ContractProfitInput(D(3, 1), D(3, 31), ["EXP"], OverheadBasis.Manual, new Dictionary<Guid, decimal> { [a] = 1, [b] = 2 }));
        Assert.Equal([5_000_000m, 10_000_000m], manual.Rows.Select(x => x.Overhead));

        // Kết chuyển cuối tháng ghi Có EXP: chi phí chung của tháng vẫn là 15 triệu (không về 0), đảo kết chuyển cũng không làm đổi số.
        var cls = await h.PostedAsync(s, new VoucherInput(VoucherTypes.Closing, D(3, 31), D(3, 31), "Kết chuyển chi phí", [new(fx.A("RESULT"), Side.Debit, 15_000_000), new(fx.A("EXP"), Side.Credit, 15_000_000)]));
        var closed = await profit.RunAsync(h.Auditor, new ContractProfitInput(D(3, 1), D(3, 31), ["EXP"]));
        Assert.Equal((15_000_000m, 15_000_000m), (closed.OverheadTotal, closed.OverheadAllocated));
        Assert.Equal([12_000_000m, 3_000_000m], closed.Rows.Select(x => x.Overhead));
        await s.Engine.ReverseAsync(h.Approver, cls.Id, D(3, 31), "Kết chuyển lại");
        Assert.Equal(15_000_000m, (await profit.RunAsync(h.Auditor, new ContractProfitInput(D(3, 1), D(3, 31), ["EXP"]))).OverheadTotal);
    }
}
