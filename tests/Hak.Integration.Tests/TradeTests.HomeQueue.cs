using Hak.Application.Cycles;
using Hak.Application.Trade;
using Hak.Domain.Tax;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>Số việc chờ của các màn nằm trong "Nghiệp vụ khác": phê duyệt bán hàng, hóa đơn điện tử, chiết khấu thương mại.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task HomeWorkQueue_CountsApprovalsEInvoicesAndExpiredAgreements()
    {
        using var fx = await SetupAsync();
        var (h, s) = (fx.H, fx.S);
        var home = new HomeService(s.Db, s.PaymentAcceptances, new SalesReportService(s.Db, s.Settlement),
            new PayrollPaymentService(s.Db, s.Settlement, s.PaymentOrders, s.Audit), new ReorderService(s.Db), new Hak.Application.Loans.LoanScheduleService(s.Db, s.Audit, h.Clock), h.Clock);
        async Task<Dictionary<string, WorkItem>> Queue() => (await home.WorkQueueAsync(h.Auditor)).ToDictionary(w => w.Kind is null ? w.Screen : $"{w.Screen}:{w.Kind}");

        var (inv, _) = await PostedBdmtSaleAsync(fx);
        h.Clock.UtcNow = new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc);
        Assert.DoesNotContain((await Queue()).Keys, k => k.StartsWith("salesapproval") || k.StartsWith("einvoice") || k.StartsWith("discounts"));

        // Yêu cầu trả hàng chờ duyệt; duyệt xong thì hết việc.
        var approvals = new SalesApprovalService(s.Db, s.Engine, s.Audit, h.Clock);
        var request = await approvals.RequestAsync(h.Preparer, new(inv.Id, AdjustmentKind.Return, "Hàng không đạt", [new(1, 10, null)]));
        Assert.Equal((1, "1 yêu cầu trả hàng, giảm giá chờ duyệt"), ((await Queue())["salesapproval"].Count, (await Queue())["salesapproval"].Hint));
        await approvals.DecideAsync(h.Approver, request.Id, true, null);
        Assert.DoesNotContain("salesapproval", (await Queue()).Keys);

        // Phiếu xóa nợ: chờ duyệt, rồi chờ lập chứng từ.
        var open = Assert.Single(await approvals.CandidatesAsync(h.Auditor, h.Partner["KH01"], D(9, 1)));
        var writeOff = await approvals.RequestWriteOffAsync(h.Preparer, new(h.Partner["KH01"], "Khách giải thể", "QĐ 12", [new(open.JournalLineId, 100)]));
        Assert.Contains("phiếu xóa nợ chờ duyệt", (await Queue())["salesapproval"].Hint);
        await approvals.DecideWriteOffAsync(h.Approver, writeOff.Id, true, null);
        Assert.Equal((1, "1 phiếu xóa nợ đã duyệt chưa lập chứng từ"), ((await Queue())["salesapproval"].Count, (await Queue())["salesapproval"].Hint));

        // Thỏa thuận chiết khấu: còn hạn thì chưa tính, hết hạn chưa quyết toán thì tính đúng chiều, ngừng áp dụng thì thôi.
        var agreements = new DiscountAgreementService(s.Db, fx.Inv, s.Audit, h.Clock);
        AgreementTierInput[] tiers = [new(1_000, 2)];
        await agreements.CreateAsync(h.Approver, new AgreementInput(InvoiceKind.Sales, h.Partner["KH01"], "CK-CON-HAN", "Còn hạn", D(3, 1), D(9, 30), tiers));
        var expired = await agreements.CreateAsync(h.Approver, new AgreementInput(InvoiceKind.Purchase, h.Partner["NCC01"], "CK-HET-HAN", "Hết hạn", D(3, 1), D(8, 31), tiers));
        var queue = await Queue();
        Assert.Equal(1, queue["discounts:Purchase"].Count);
        Assert.DoesNotContain("discounts:Sales", queue.Keys);
        await agreements.SetActiveAsync(h.Approver, expired.Id, expired.RowVersion, false);
        Assert.DoesNotContain("discounts:Purchase", (await Queue()).Keys);

        // Hóa đơn điện tử bị từ chối: việc của phân hệ Bán hàng.
        s.Db.EInvoiceDocuments.Add(new EInvoiceDocument { Id = Guid.NewGuid(), CompanyId = h.CompanyId, InvoiceId = inv.Id, Provider = "Simulated", TemplateCode = "1", Series = "1C26T", IssueDate = D(9, 1), Status = EInvoiceDocStatus.Rejected, RequestedBy = h.Preparer.UserId, RequestedAt = h.Clock.UtcNow });
        await s.Db.SaveChangesAsync();
        Assert.Equal(1, (await Queue())["einvoice:Sales"].Count);
        Assert.Empty(await home.WorkQueueAsync(h.Admin));   // không có quyền xem thì không thấy số nào
    }
}
