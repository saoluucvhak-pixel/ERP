using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Reconciliation;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

public partial class PayrollTests
{
    /// <summary>Chứng từ lương chờ ghi sổ, rồi khớp, rồi chi lương không ghép khoản; kết quả chỉ nêu tổng, không lộ tên hay số của từng người cho người chỉ có quyền xem báo cáo.</summary>
    [Fact]
    public async Task Reconcile_PayrollVoucherAndQueue_ShowTotalsOnly()
    {
        using var h = await HostAsync(); using var s = h.NewScope();
        DateOnly day = new(2026, 3, 31);
        async Task<ReconcileItem> Check() => await s.Reconciliation.ItemAsync(h.Auditor, "PAYROLL", null, new(2026, 3, 1), day);
        var r = await s.Payroll.ProcessAsync(h.Preparer, Package(h, "PKG-DOI-CHIEU", "1", March()), commit: true);
        var voucher = r.VoucherId!.Value;
        var waiting = Assert.Single((await Check()).Lines);
        Assert.Equal((ReconcileStatus.CarryOver, 25_650_000m, voucher), (waiting.Status, waiting.Difference, waiting.Target.OpenId!.Value));
        await PostAsync(h, s, voucher);
        Assert.Equal(ReconcileStatus.Matched, (await Check()).Status);
        // Chi 5.000.000 lương mà không ghép vào bảng lương: hàng chờ vẫn còn đủ, sổ cái đã giảm.
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, day, day, "Chi lương", [new(h.Acc["SAL_PAY"], Side.Debit, 5_000_000, h.Partner["NV01"]), new(h.Acc["EQUITY"], Side.Credit, 5_000_000)]));
        var item = await Check();
        var line = Assert.Single(item.Lines);
        Assert.Equal((ReconcileStatus.Difference, 20_650_000m, 25_650_000m, -5_000_000m), (line.Status, line.Left, line.Right, line.Difference));
        var text = JsonSerializer.Serialize(item);
        foreach (var secret in new[] { "NV01", "NV02", "8750000", "16900000" }) Assert.DoesNotContain(secret, text);
    }
}
