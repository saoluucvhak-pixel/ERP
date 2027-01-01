using Hak.Application.Accounting;
using Hak.Application.Advances;
using Hak.Domain.Advances;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// ERP 25: giao diện có thể còn giữ khoản phải trả, khoản lương tải theo ngày khác hoặc đã bị đợt khác trả hết. Máy chủ kiểm lại lúc lưu:
/// khoản ghi sổ sau ngày quyết toán, khác nhà cung cấp, hết số mở thì từ chối, không lập đợt quyết toán.
/// </summary>
public partial class AdvanceTests
{
    [Fact]
    public async Task Erp25_SupplierItem_PostedAfterTheSettlementDate_OrOfAnotherSupplier_IsRefusedOnSave()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await PaidAsync(h, s, adv, emp, 5_000_000, D(3, 10), D(3, 31));
        // Khoản phải trả ghi sổ 01/04: chưa tồn tại tại ngày quyết toán 31/03.
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(4, 1), D(4, 1), "Mua dịch vụ", [new(h.Acc["EXP"], Side.Debit, 3_000_000), new(h.Acc["AP"], Side.Credit, 3_000_000, h.Partner["NCC01"])]));
        var later = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], h.Partner["NCC01"], D(4, 1))).Single().JournalLineId;
        AdvanceLineInput Pay(Guid line, decimal amount = 3_000_000, string supplier = "NCC01") => new(h.Acc["AP"], amount, "Trả nhà cung cấp", Kind: AdvanceLineKind.SupplierPayment, PartnerId: h.Partner[supplier], SettleJournalLineId: line);

        var early = await Assert.ThrowsAsync<DomainException>(() => adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 31), [Pay(later)], Handling: AdvanceHandling.Keep)));
        Assert.Equal(ErrorCodes.SettlementMismatch, early.Code);
        Assert.Contains("sau ngày quyết toán", early.Message);
        // Khoản của nhà cung cấp khác (dòng chọn NCC02 nhưng khoản thuộc NCC01).
        var other = (await s.Setup.CreatePartnerAsync(h.Admin, "NCC02", "Nhà cung cấp 2", PartnerRoles.Supplier)).Id;
        h.Partner["NCC02"] = other;
        Assert.Equal(ErrorCodes.SettlementMismatch, await CodeOf(() => adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(4, 2), [Pay(later, supplier: "NCC02")], Handling: AdvanceHandling.Keep))));
        // Hai dòng cùng chọn một khoản, cộng vượt số còn mở.
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(4, 2), [Pay(later, 2_000_000), Pay(later, 1_500_000)], Handling: AdvanceHandling.Keep))));
        Assert.Empty(await s.Db.AdvanceSettlements.Where(r => r.AdvanceId == a.Id).ToListAsync());

        // Đúng ngày, đúng nhà cung cấp, đủ số mở: lập được.
        var ok = await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(4, 2), [Pay(later)], Handling: AdvanceHandling.Keep));
        await PostRoundAsync(h, s, ok);
        Assert.Empty(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], h.Partner["NCC01"], D(4, 30)));
    }

    /// <summary>Hai khoản tạm ứng cùng chọn một khoản phải trả: khoản thứ hai không lập được khi khoản đầu đã trả hết; lập nháp song song thì chỉ ghi sổ được một.</summary>
    [Fact]
    public async Task Erp25_TwoSettlements_OnTheSameSupplierItem_OnlyOneCanPay()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await PaidAsync(h, s, adv, emp, 5_000_000, D(3, 10), D(3, 31));
        var b = await PaidAsync(h, s, adv, emp, 5_000_000, D(3, 11), D(3, 31));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 5), D(3, 5), "Mua dịch vụ", [new(h.Acc["EXP"], Side.Debit, 3_000_000), new(h.Acc["AP"], Side.Credit, 3_000_000, h.Partner["NCC01"])]));
        var line = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AP"], h.Partner["NCC01"], D(3, 31))).Single().JournalLineId;
        var pay = new AdvanceLineInput(h.Acc["AP"], 3_000_000, "Trả nhà cung cấp", Kind: AdvanceLineKind.SupplierPayment, PartnerId: h.Partner["NCC01"], SettleJournalLineId: line);

        var first = await adv.SettleAsync(h.Preparer, a.Id, new AdvanceSettleInput(D(3, 20), [pay], Handling: AdvanceHandling.Keep));
        var second = await adv.SettleAsync(h.Preparer, b.Id, new AdvanceSettleInput(D(3, 20), [pay], Handling: AdvanceHandling.Keep));   // cả hai còn nháp
        await PostRoundAsync(h, s, first);
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => PostRoundAsync(h, s, second)));
        // Sau khi khoản đã trả hết, lập đợt mới chọn lại khoản đó bị từ chối ngay lúc lưu.
        var c = await PaidAsync(h, s, adv, emp, 5_000_000, D(3, 12), D(3, 31));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => adv.SettleAsync(h.Preparer, c.Id, new AdvanceSettleInput(D(3, 21), [pay], Handling: AdvanceHandling.Keep))));
    }

    [Fact]
    public async Task Erp25_PayrollItem_PostedAfterTheSettlementDate_IsRefused()
    {
        var (h, s, adv, emp) = await SetupAsync();
        using var _ = h; using var __ = s;
        var a = await PaidAsync(h, s, adv, emp, 2_000_000, D(3, 10), D(3, 31));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(4, 5), D(4, 5), "Lương tháng 3", [new(h.Acc["EXP"], Side.Debit, 8_000_000), new(h.Acc["SALPAY"], Side.Credit, 8_000_000, emp)]));
        var wage = (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["SALPAY"], emp, D(4, 5))).Single().JournalLineId;
        AdvanceSettleInput On(DateOnly day) => new(day, [new(h.Acc["EXP"], 500_000, "Vé xe")], Handling: AdvanceHandling.Payroll, PayrollJournalLineId: wage);
        Assert.Contains("sau ngày quyết toán", (await Assert.ThrowsAsync<DomainException>(() => adv.SettleAsync(h.Preparer, a.Id, On(D(3, 31))))).Message);
        Assert.Empty(await s.Db.AdvanceSettlements.Where(r => r.AdvanceId == a.Id).ToListAsync());
        Assert.Equal(1_500_000m, (await adv.SettleAsync(h.Preparer, a.Id, On(D(4, 5)))).Round.Payroll);
    }
}
