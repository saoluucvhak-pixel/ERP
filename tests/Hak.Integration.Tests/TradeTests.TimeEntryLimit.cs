using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>Danh sách chấm giờ: lọc "chưa chốt" phải áp trước giới hạn số dòng (lỗi P1-3). Mã mặt hàng, số giờ là số thử.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task ServiceTime_OpenOnly_FindsOlderOpenEntry_WhenNewestLimitAreLocked()
    {
        using var fx = await SetupAsync();
        var orders = Orders(fx);
        var acc = new ServiceAcceptanceService(fx.S.Db, fx.S.Audit, fx.H.Clock);
        var prog = new ServiceProgressService(fx.S.Db, acc, fx.S.Audit, fx.H.Clock);
        var a = await fx.S.Stock.CreateServiceItemAsync(fx.H.Admin, "GIO-A", "Tư vấn theo giờ A", "gói", "SALESREV", null);
        var b = await fx.S.Stock.CreateServiceItemAsync(fx.H.Admin, "GIO-B", "Tư vấn theo giờ B", "gói", "SALESREV", null);
        var order = await orders.CreateAsync(fx.H.Preparer, new OrderInput(InvoiceKind.Sales, fx.H.Partner["KH01"], D(2, 1), "Tư vấn theo giờ", [new OrderLineInput(a.Id, 20, 1_000_000), new OrderLineInput(b.Id, 20, 1_000_000)]));
        await orders.ConfirmAsync(fx.H.Approver, order.Id);

        // Dòng 1: đúng TimeEntryLimit dòng giờ ngày 20/3 (nạp thẳng để test nhanh), rồi chốt hết. Dòng 2: một dòng ngày 1/3 còn mở.
        fx.S.Db.ServiceTimeEntries.AddRange(Enumerable.Range(0, ServiceProgressService.TimeEntryLimit).Select(i => new ServiceTimeEntry
        {
            Id = Ids.New(), CompanyId = fx.H.Preparer.CompanyId, OrderId = order.Id, OrderLineNo = 1, WorkDate = D(3, 20), Worker = $"NV{i:0000}", Hours = 1,
            CreatedBy = fx.H.Preparer.UserId, CreatedAt = fx.H.Clock.UtcNow,
        }));
        await fx.S.Db.SaveChangesAsync();
        fx.S.Db.ChangeTracker.Clear();
        await prog.CloseTimesheetAsync(fx.H.Preparer, order.Id, 1, D(3, 20), 100, D(3, 21));          // 1.000 giờ ÷ 100 = 10 gói
        var open = await prog.AddTimeAsync(fx.H.Preparer, order.Id, 2, D(3, 1), "An", 3, "Còn mở");

        var rows = await prog.TimeEntriesAsync(fx.H.Auditor, null, true);
        var only = Assert.Single(rows);
        Assert.Equal((open.Id, false, 3m), (only.Id, only.Locked, only.Hours));
        Assert.Equal(open.Id, Assert.Single(await prog.TimeEntriesAsync(fx.H.Auditor, order.Id, true)).Id);

        var all = await prog.TimeEntriesAsync(fx.H.Auditor, null, false);                                 // không lọc: giới hạn vẫn giữ, dòng mới nhất trước
        Assert.Equal(ServiceProgressService.TimeEntryLimit, all.Count);
        Assert.All(all, r => Assert.True(r.Locked));
        Assert.Equal(all.Select(r => r.Id), (await prog.TimeEntriesAsync(fx.H.Auditor, null, false)).Select(r => r.Id));   // thứ tự ổn định khi trùng ngày
    }
}
