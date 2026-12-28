using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP-10 đợt E: mỗi lần thu / chi của mốc lưu riêng; ngày trả gần nhất là ngày lớn nhất; hủy một lần ghi nhầm thì tính lại.</summary>
public class ContractPaymentTests
{
    private static async Task<(TestHost H, Scope S, ContractService C, Guid Contract, Guid Milestone)> SetupAsync()
    {
        var h = await TestHost.CreateAsync();
        var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var dam = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "INV")).Id;
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        h.Clock.UtcNow = new DateTime(2026, 3, 15, 8, 0, 0, DateTimeKind.Utc);
        var c = await contracts.CreateAsync(h.Preparer, new ContractInput(InvoiceKind.Sales, "HĐ dăm gỗ", ContractCategory.Quantity, h.Partner["KH01"], new(2026, 3, 1), new(2026, 6, 30),
            [new(dam, 1000, 2_000_000, 10, 8)], Milestones: [new("Tạm ứng", 30, 540_000_000, new(2026, 3, 10)), new("Nghiệm thu", 70, 1_260_000_000, new(2026, 7, 10))]));
        await contracts.SubmitAsync(h.Preparer, c.Id);
        await contracts.DecideAsync(h.Approver, c.Id, true, null, c.Version);
        var m = (await contracts.GetAsync(h.Auditor, c.Id)).Milestones[0].Id;
        return (h, s, contracts, c.Id, m);
    }

    [Fact]
    public async Task Erp10_BackfilledPayment_DoesNotMoveLastPaidDateBack_AndCancelRecomputes()
    {
        var (h, s, contracts, cid, mid) = await SetupAsync();
        using var _h = h; using var _s = s;
        await contracts.RecordPaymentAsync(h.Preparer, cid, mid, 200_000_000, new(2026, 3, 12));
        await contracts.RecordPaymentAsync(h.Preparer, cid, mid, 100_000_000, new(2026, 3, 5), "Nhập bù phiếu thu đầu tháng");
        var m = (await contracts.GetAsync(h.Auditor, cid)).Milestones.Single(x => x.Id == mid);
        Assert.Equal((300_000_000m, new DateOnly(2026, 3, 12), 2), (m.PaidAmount, m.LastPaidDate, m.Payments!.Count));

        // Hủy lần 12/03 (ghi nhầm): còn 100 triệu, ngày gần nhất 05/03; lần đã hủy vẫn hiện, kèm lý do.
        var wrong = m.Payments.Single(p => p.PaidDate == new DateOnly(2026, 3, 12));
        Assert.Equal(ErrorCodes.ReasonRequired, (await Assert.ThrowsAsync<DomainException>(() => contracts.CancelPaymentAsync(h.Preparer, cid, wrong.Id, " "))).Code);
        await contracts.CancelPaymentAsync(h.Preparer, cid, wrong.Id, "Ghi nhầm số tiền");
        m = (await contracts.GetAsync(h.Auditor, cid)).Milestones.Single(x => x.Id == mid);
        Assert.Equal((100_000_000m, new DateOnly(2026, 3, 5)), (m.PaidAmount, m.LastPaidDate));
        Assert.Equal("Ghi nhầm số tiền", m.Payments!.Single(p => p.Id == wrong.Id).CancelReason);
        Assert.Equal(ErrorCodes.InvalidStateTransition, (await Assert.ThrowsAsync<DomainException>(() => contracts.CancelPaymentAsync(h.Preparer, cid, wrong.Id, "Lần nữa"))).Code);
        Assert.Equal(440_000_000m, (await contracts.MilestoneScheduleAsync(h.Auditor)).Single(x => x.MilestoneId == mid).Remaining);

        // Hủy nốt lần còn lại: mốc về chưa trả, không còn ngày trả.
        await contracts.CancelPaymentAsync(h.Preparer, cid, m.Payments!.Single(p => p.CancelledAt == null).Id, "Trả lại tiền");
        m = (await contracts.GetAsync(h.Auditor, cid)).Milestones.Single(x => x.Id == mid);
        Assert.Equal((0m, (DateOnly?)null), (m.PaidAmount, m.LastPaidDate));
    }

    [Fact]
    public async Task Erp10_OldCumulativeAmount_IsKeptAsOneLegacyPayment_BeforeTheNextOne()
    {
        var (h, s, contracts, cid, mid) = await SetupAsync();
        using var _h = h; using var _s = s;
        // Dữ liệu trước khi có bảng từng lần: chỉ có số cộng dồn trên mốc.
        await s.Db.ContractMilestones.Where(x => x.Id == mid).ExecuteUpdateAsync(u => u.SetProperty(x => x.PaidAmount, 150_000_000m).SetProperty(x => x.LastPaidDate, new DateOnly(2026, 3, 8)));
        s.Db.ChangeTracker.Clear();
        await contracts.RecordPaymentAsync(h.Preparer, cid, mid, 50_000_000, new(2026, 3, 6));
        var m = (await contracts.GetAsync(h.Auditor, cid)).Milestones.Single(x => x.Id == mid);
        Assert.Equal((200_000_000m, new DateOnly(2026, 3, 8)), (m.PaidAmount, m.LastPaidDate));
        var legacy = Assert.Single(m.Payments!, p => p.Legacy);
        Assert.Equal((150_000_000m, new DateOnly(2026, 3, 8)), (legacy.Amount, legacy.PaidDate));
        Assert.Equal(ErrorCodes.ValidationFailed, (await Assert.ThrowsAsync<DomainException>(() => contracts.RecordPaymentAsync(h.Preparer, cid, mid, 400_000_000, new(2026, 3, 14)))).Code);
    }
}
