using Hak.Application.Accounting;
using Hak.Application.Equity;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Equity;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>ERP 25: chuyển nợ thành vốn chọn khoản công nợ thì máy chủ kiểm lại ngày, chủ sở hữu, chiều và số còn mở lúc lưu.</summary>
public partial class EquityTests
{
    [Fact]
    public async Task Erp25_DebtConversion_RechecksTheChosenItem_DateOwnerAndOpenAmount_OnSave()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var (eq, holder) = await CapitalSetupAsync(h, s);
        var posted = new DateOnly(2026, 4, 2);
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, posted, posted, "Mua của cổ đông", [new(h.Acc["EXP"], Side.Debit, 80_000_000), new(h.Acc["AP"], Side.Credit, 80_000_000, holder.PartnerId)]));
        var debt = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], holder.PartnerId, posted)).JournalLineId;
        CapitalInput Conversion(DateOnly day, decimal amount, CapitalMovementKind kind = CapitalMovementKind.Contribution) =>
            new(holder.Id, kind, day, amount, null, null, CounterAccountId: h.Acc["AP"], Evidence: "HĐ chuyển nợ thành vốn", SettleJournalLineId: debt);

        // Giao diện còn giữ khoản tải ở ngày 02/04 nhưng người dùng đổi ngày góp về 01/04: khoản chưa tồn tại tại ngày đó.
        var early = await Assert.ThrowsAsync<DomainException>(() => eq.RecordMovementAsync(h.Preparer, Conversion(new(2026, 4, 1), 50_000_000)));
        Assert.Equal(ErrorCodes.SettlementMismatch, early.Code);
        Assert.Contains("sau ngày góp vốn", early.Message);
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Conversion(posted, 80_000_001))));
        Assert.Empty(await eq.MovementsAsync(h.Auditor, null, null));

        var ok = await eq.RecordMovementAsync(h.Preparer, Conversion(posted, 50_000_000));
        await PostAsync(h, s, ok.Id);
        Assert.Equal(30_000_000m, Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], holder.PartnerId, posted)).Open);
        // Khoản đã trả bớt: lần chuyển tiếp vượt số còn mở bị từ chối ngay lúc lưu.
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => eq.RecordMovementAsync(h.Preparer, Conversion(posted, 30_000_001))));
    }
}
