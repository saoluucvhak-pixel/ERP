using Microsoft.EntityFrameworkCore;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Trade;

namespace Hak.Integration.Tests;

/// <summary>Hợp đồng mua bán: dự thảo → duyệt → đơn kế thừa trừ lùi → phụ lục → mốc thanh toán → báo cáo, cảnh báo.</summary>
public class ContractTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    [Fact]
    public async Task Contract_Lifecycle_CallOff_Amendment_Milestones_Reports()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var dam = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "INV")).Id;
        var gio = (await s.Stock.CreateItemAsync(h.Admin, "GIO", "Giấy vụn", "tấn", "INV")).Id;
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        var orders = new OrderService(s.Db, s.Audit, h.Clock);
        h.Clock.UtcNow = new DateTime(2026, 3, 15, 8, 0, 0, DateTimeKind.Utc);

        // Dự thảo: đối tác đúng vai trò; hợp đồng khung số lượng, 10% chiết khấu.
        var input = new ContractInput(InvoiceKind.Sales, "Hợp đồng dăm gỗ 2026", ContractCategory.Quantity, h.Partner["KH01"], new(2026, 3, 1), new(2026, 6, 30),
            [new(dam, 1000, 2_000_000, 10, 8)], PaymentTerms: "Thanh toán 30 ngày",
            Milestones: [new("Tạm ứng", 30, 540_000_000, new(2026, 3, 10)), new("Nghiệm thu", 70, 1_260_000_000, new(2026, 7, 10))]);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => contracts.CreateAsync(h.Preparer, input with { PartnerId = h.Partner["NCC01"] })));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => contracts.CreateAsync(h.Preparer, input with { ExpirationDate = new(2026, 2, 1) })));
        var c = await contracts.CreateAsync(h.Preparer, input);
        Assert.Equal("HDKB2026-000001", c.Code);
        Assert.Equal(1_800_000_000m, c.TotalAmount);                       // 1000 × 2.000.000 × 90%
        Assert.Equal(1, (await contracts.CreateAsync(h.Preparer, input with { Kind = InvoiceKind.Sales, Name = "HĐ thứ hai" })).Version);

        // Chưa hiệu lực thì không kế thừa được; duyệt cần người khác, từ chối cần lý do.
        var line = new OrderLineInput(dam, 400, 1_800_000);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => orders.CreateAsync(h.Preparer, Call(h, c.Id, line))));
        await contracts.SubmitAsync(h.Preparer, c.Id);
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => contracts.DecideAsync(h.Approver, c.Id, false, " ")));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => contracts.UpdateAsync(h.Preparer, c.Id, input)));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => contracts.DecideAsync(h.Approver, c.Id, true, null, c.Version + 1)));   // duyệt bản chưa từng xem / đã cũ
        Assert.Equal(ContractStatus.Active, (await contracts.DecideAsync(h.Approver, c.Id, true, null, c.Version)).Status);

        // Đơn kế thừa: sai đối tác / ngoài hiệu lực / vật tư ngoài hợp đồng / vượt cam kết đều bị chặn.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.CreateAsync(h.Preparer, Call(h, c.Id, line) with { PartnerId = h.Partner["KH02"] })));
        Assert.Equal(ErrorCodes.ContractExpired, await CodeOf(() => orders.CreateAsync(h.Preparer, Call(h, c.Id, line) with { OrderDate = new(2026, 7, 1) })));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.CreateAsync(h.Preparer, Call(h, c.Id, new OrderLineInput(gio, 1, 1)))));
        var o1 = await orders.CreateAsync(h.Preparer, Call(h, c.Id, line));
        Assert.Equal((c.Id, c.Code), (o1.ContractId, o1.ContractNo));
        Assert.Equal(ErrorCodes.ContractLimitExceeded, await CodeOf(() => orders.CreateAsync(h.Preparer, Call(h, c.Id, new OrderLineInput(dam, 700, 1_800_000)))));
        var o2 = await orders.CreateAsync(h.Preparer, Call(h, c.Id, new OrderLineInput(dam, 600, 1_900_000)));      // đúng 1000 tấn

        // Hủy đơn trả lại số lượng; hợp đồng đã có đơn thì không hủy được.
        await orders.CancelAsync(h.Preparer, o2.Id, "Khách đổi kế hoạch");
        var v = await contracts.GetAsync(h.Auditor, c.Id);
        var l1 = Assert.Single(v.Lines);
        Assert.Equal((400m, 600m, 40m), (l1.OrderedQty, l1.RemainingQty, l1.PercentDone));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => contracts.CancelAsync(h.Preparer, c.Id, "x")));

        // Phụ lục: đổi số lượng cam kết theo dòng + gia hạn; mã A01.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => contracts.AmendAsync(h.Preparer, c.Id, new(2026, 4, 1), "Giảm", 0, null, [new(dam, -700)])));  // dưới số đã đặt
        var a = await contracts.AmendAsync(h.Preparer, c.Id, new(2026, 4, 1), "Tăng 200 tấn, gia hạn đến 30/9", 0, new(2026, 9, 30), [new(dam, 200)]);
        Assert.Equal("HDKB2026-000001-A01", a.Code);
        v = await contracts.GetAsync(h.Auditor, c.Id);
        Assert.Equal((1200m, 2_160_000_000m, new DateOnly(2026, 9, 30)), (v.Lines[0].CommittedQty, v.Header.TotalAmount, v.Header.ExpirationDate));
        await orders.CreateAsync(h.Preparer, Call(h, c.Id, new OrderLineInput(dam, 700, 1_800_000)));                  // trước đây bị chặn, nay đủ chỗ

        // Mốc thanh toán: ghi nhận cộng dồn, không vượt số phải thu; quá hạn được đánh dấu.
        var m1 = v.Milestones[0];
        Assert.Equal("OVERDUE", m1.PaymentStatus);                                                                      // hạn 10/3, hôm nay 15/3
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => contracts.RecordPaymentAsync(h.Preparer, c.Id, m1.Id, 600_000_000, new(2026, 3, 12))));
        await contracts.RecordPaymentAsync(h.Preparer, c.Id, m1.Id, 200_000_000, new(2026, 3, 12));
        Assert.Equal(340_000_000m, (await contracts.MilestoneScheduleAsync(h.Auditor)).First(x => x.MilestoneId == m1.Id).Remaining);

        // Báo cáo: chênh lệch giá (đơn 1.800.000 = giá cam kết sau chiết khấu → 0%), cảnh báo mốc quá hạn, hạn mức.
        var pv = Assert.Single(await contracts.PriceVarianceAsync(h.Auditor, c.Id));
        Assert.Equal((1_800_000m, 0m), (pv.ContractPrice, pv.VariancePercent));
        var alerts = await contracts.AlertsAsync(h.Auditor);
        Assert.Contains(alerts, x => x.Kind == "milestone_overdue");
        Assert.Contains(alerts, x => x.Kind == "limit" && x.ContractCode == c.Code);     // 1100/1200 ≈ 91,67%
        // Hợp đồng mua và bán là hai chu trình: báo cáo / cảnh báo lọc theo chiều, hợp đồng bán không lọt sang phía mua.
        Assert.Contains(await contracts.AlertsAsync(h.Auditor, InvoiceKind.Sales), x => x.ContractCode == c.Code);
        Assert.DoesNotContain(await contracts.AlertsAsync(h.Auditor, InvoiceKind.Purchase), x => x.ContractCode == c.Code);
        Assert.Single(await contracts.PriceVarianceAsync(h.Auditor, null, InvoiceKind.Sales), x => x.ContractCode == c.Code);
        Assert.Empty(await contracts.PriceVarianceAsync(h.Auditor, null, InvoiceKind.Purchase));

        // Tài liệu đính kèm và thanh lý.
        await contracts.AddDocumentAsync(h.Preparer, c.Id, "HD-da-ky.pdf", @"\\server\hopdong\2026\HD-da-ky.pdf", "pdf");
        Assert.Single((await contracts.GetAsync(h.Auditor, c.Id)).Documents);
        // Mục 41: còn đơn nháp và mốc chưa thanh toán nên thanh lý cần lý do và quyền duyệt; bảng tồn đọng ghi vào nhật ký.
        var check = await contracts.CloseCheckAsync(h.Auditor, c.Id);
        Assert.Equal(2, check.Items.Count(i => i.Kind == "OPEN_ORDER"));
        Assert.Equal(2, check.Items.Count(i => i.Kind == "MILESTONE_UNPAID"));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => contracts.CompleteAsync(h.Preparer, c.Id, " ")));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => contracts.CompleteAsync(h.Preparer, c.Id, "Khách dừng mua")));
        Assert.Equal(ContractStatus.Completed, (await contracts.CompleteAsync(h.Approver, c.Id, "Khách dừng mua, phần còn lại không giao")).Status);
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(a => a.Action == "contract.complete_outstanding"));
        Assert.Equal(OrderStatus.Draft, (await s.Db.TradeOrders.AsNoTracking().SingleAsync(o => o.Id == o1.Id)).Status);   // thanh lý không đóng đơn
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => orders.CreateAsync(h.Preparer, Call(h, c.Id, line))));
    }

    [Fact]
    public async Task ValueContract_LimitsByAmount_PurchaseContract_NeedsSupplier()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var dam = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "INV")).Id;
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        var orders = new OrderService(s.Db, s.Audit, h.Clock);
        h.Clock.UtcNow = new DateTime(2026, 3, 15, 8, 0, 0, DateTimeKind.Utc);
        var c = await contracts.CreateAsync(h.Preparer, new ContractInput(InvoiceKind.Purchase, "HĐ khung giá trị mua dăm", ContractCategory.Value, h.Partner["NCC01"], new(2026, 1, 1), new(2026, 12, 31), [], TotalAmount: 500_000_000));
        Assert.Equal("HDKM2026-000001", c.Code);
        await contracts.SubmitAsync(h.Preparer, c.Id); await contracts.DecideAsync(h.Approver, c.Id, true, null);
        OrderInput Buy(decimal qty, decimal price) => new(InvoiceKind.Purchase, h.Partner["NCC01"], new(2026, 3, 15), "Mua theo HĐ khung", [new(dam, qty, price)], ContractId: c.Id);
        await orders.CreateAsync(h.Preparer, Buy(100, 3_000_000));                                                    // 300 triệu
        Assert.Equal(ErrorCodes.ContractLimitExceeded, await CodeOf(() => orders.CreateAsync(h.Preparer, Buy(100, 2_500_000))));   // 550 triệu > 500
        await orders.CreateAsync(h.Preparer, Buy(70, 2_800_000));                                                     // 496 triệu
        Assert.Equal(99.2m, (await contracts.ListAsync(h.Auditor, InvoiceKind.Purchase)).Single().PercentDone);
    }

    /// <summary>
    /// Sửa dự thảo hợp đồng USD tỷ giá 25.000, có ngày ký và tiền thuế: gửi lại chỉ đổi tên (bỏ trống các trường khác như màn hình cũ) thì bốn trường vẫn giữ,
    /// với cả hợp đồng mua và bán; người khác lưu trước thì bản sửa cũ bị từ chối. Số liệu giả.
    /// </summary>
    [Theory]
    [InlineData(InvoiceKind.Sales, "KH01")]
    [InlineData(InvoiceKind.Purchase, "NCC01")]
    public async Task DraftEdit_KeepsCurrencyRateSignedDateAndTax_WhenOnlyTheNameChanges(InvoiceKind kind, string partner)
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var dam = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "INV")).Id;
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        h.Clock.UtcNow = new DateTime(2026, 3, 15, 8, 0, 0, DateTimeKind.Utc);
        var full = new ContractInput(kind, "HĐ USD", ContractCategory.Quantity, h.Partner[partner], new(2026, 3, 1), new(2026, 12, 31), [new(dam, 400, 100, 10, 8, "loại 1")],
            SignedDate: new(2026, 2, 20), Currency: "USD", ExchangeRate: 25_000, TaxAmount: 2_880, Milestones: [new("Tạm ứng", 30, 11_664, new(2026, 3, 10))]);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => contracts.CreateAsync(h.Preparer, full with { ExchangeRate = null })));   // USD mà chưa có tỷ giá
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => contracts.CreateAsync(h.Preparer, full with { Currency = "VND" })));      // VND mà tỷ giá 25.000
        var c = await contracts.CreateAsync(h.Preparer, full);

        // Màn hình cũ chỉ gửi tên, đối tác, ngày, dòng: bốn trường bỏ trống là giữ nguyên.
        var nameOnly = full with { Name = "HĐ USD (sửa tên)", SignedDate = null, Currency = null, ExchangeRate = null, TaxAmount = null };
        using (var s1 = h.NewScope()) await new ContractService(s1.Db, s1.Audit, h.Clock).UpdateAsync(h.Preparer, c.Id, nameOnly, 1);
        using var sr = h.NewScope();
        var v = await new ContractService(sr.Db, sr.Audit, h.Clock).GetAsync(h.Auditor, c.Id);
        Assert.Equal(("HĐ USD (sửa tên)", "USD", 25_000m, (DateOnly?)new DateOnly(2026, 2, 20), 2_880m), (v.Header.Name, v.Header.Currency, v.ExchangeRate, v.SignedDate, v.TaxAmount));
        Assert.Equal(("loại 1", (decimal?)30m), (Assert.Single(v.Lines).Notes, Assert.Single(v.Milestones).Percentage));
        Assert.Equal(2, v.Header.Version);

        // Hai người cùng mở phiên bản 1: người lưu sau bị từ chối, không ghi đè.
        using (var s3 = h.NewScope())
            Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => new ContractService(s3.Db, s3.Audit, h.Clock).UpdateAsync(h.Preparer, c.Id, nameOnly with { Name = "Bản cũ" }, 1)));
        // Gửi đủ: đổi được, kể cả xóa ngày ký và đưa tiền thuế về 0 (0 khác bỏ trống).
        using var s2 = h.NewScope();   // mỗi yêu cầu là một phạm vi mới, như trên máy chủ
        await new ContractService(s2.Db, s2.Audit, h.Clock).UpdateAsync(h.Preparer, c.Id, full with { SignedDate = null, ClearSignedDate = true, TaxAmount = 0, ExchangeRate = 25_400 }, 2);
        using var sr2 = h.NewScope();
        v = await new ContractService(sr2.Db, sr2.Audit, h.Clock).GetAsync(h.Auditor, c.Id);
        Assert.Equal(("USD", 25_400m, (DateOnly?)null, 0m), (v.Header.Currency, v.ExchangeRate, v.SignedDate, v.TaxAmount));
    }

    /// <summary>Đơn kế thừa hợp đồng USD: khác loại tiền bị chặn; giá hợp đồng đã trừ chiết khấu thì đơn không giảm thêm; đơn không theo hợp đồng giữ đủ ngày giao, loại tiền, chiết khấu.</summary>
    [Fact]
    public async Task CallOff_MustUseTheContractCurrency_AndNotDiscountTwice()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var dam = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "INV")).Id;
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        var orders = new OrderService(s.Db, s.Audit, h.Clock);
        h.Clock.UtcNow = new DateTime(2026, 3, 15, 8, 0, 0, DateTimeKind.Utc);
        var c = await contracts.CreateAsync(h.Preparer, new ContractInput(InvoiceKind.Sales, "HĐ USD", ContractCategory.Quantity, h.Partner["KH01"], new(2026, 3, 1), new(2026, 6, 30),
            [new(dam, 100, 100, 10, 0)], Currency: "USD", ExchangeRate: 25_000));
        await contracts.SubmitAsync(h.Preparer, c.Id);
        await contracts.DecideAsync(h.Approver, c.Id, true, null);

        var net = new OrderLineInput(dam, 4, 90);   // giá thuần của hợp đồng: 100 giảm 10%
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.CreateAsync(h.Preparer, Call(h, c.Id, net))));                                  // đơn VND
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.CreateAsync(h.Preparer, Call(h, c.Id, net) with { Currency = "EUR" })));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => orders.CreateAsync(h.Preparer, Call(h, c.Id, net with { DiscountPercent = 10 }) with { Currency = "USD" })));
        var o = await orders.CreateAsync(h.Preparer, Call(h, c.Id, net) with { Currency = "USD" });
        Assert.Equal(360m, o.Lines.Sum(l => l.Quantity * l.UnitPrice * (100 - (l.DiscountPercent ?? 0)) / 100));   // 4 × 90, không giảm lần hai

        // Đơn không theo hợp đồng: 4 × 100 giảm 10% = 360 trước thuế; đọc lại đủ ngày giao, loại tiền, chiết khấu.
        var free = await orders.CreateAsync(h.Preparer, new OrderInput(InvoiceKind.Sales, h.Partner["KH01"], new(2026, 3, 15), "Đơn lẻ", [new(dam, 4, 100, DiscountPercent: 10)],
            ExpectedDate: new(2026, 3, 30), Currency: "USD"));
        var back = await s.Db.TradeOrders.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.Id == free.Id);
        Assert.Equal(((DateOnly?)new DateOnly(2026, 3, 30), "USD", (decimal?)10m), (back.ExpectedDate, back.Currency, Assert.Single(back.Lines).DiscountPercent));
        var l = back.Lines[0];
        Assert.Equal(360m, l.Quantity * l.UnitPrice * (100 - l.DiscountPercent!.Value) / 100);
    }

    /// <summary>
    /// Lỗi 1, 2 (28/12/2026): giá trị đơn trừ vào hợp đồng là sau chiết khấu, trước thuế, làm tròn như hóa đơn (chị duyệt). Trước đây hợp đồng 100 triệu chặn đơn 105 triệu
    /// chiết khấu 10% (thực chỉ 94,5 triệu), và báo cáo chênh lệch giá so giá đơn chưa chiết khấu với giá hợp đồng đã chiết khấu.
    /// </summary>
    [Fact]
    public async Task CallOff_IsMeasuredAfterDiscount_BeforeTax_LikeTheInvoice()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var dam = (await s.Stock.CreateItemAsync(h.Admin, "DAM", "Dăm gỗ", "tấn", "INV")).Id;
        var contracts = new ContractService(s.Db, s.Audit, h.Clock);
        var orders = new OrderService(s.Db, s.Audit, h.Clock);
        h.Clock.UtcNow = new DateTime(2026, 3, 15, 8, 0, 0, DateTimeKind.Utc);

        // Hợp đồng giá trị 100 triệu: đơn 105 triệu chiết khấu 10%, thuế 8% = 94,5 triệu trước thuế → được nhận.
        var value = await contracts.CreateAsync(h.Preparer, new ContractInput(InvoiceKind.Sales, "HĐ khung giá trị", ContractCategory.Value, h.Partner["KH01"], new(2026, 1, 1), new(2026, 12, 31), [], TotalAmount: 100_000_000));
        await contracts.SubmitAsync(h.Preparer, value.Id); await contracts.DecideAsync(h.Approver, value.Id, true, null);
        OrderInput Sell(Guid contract, decimal qty, decimal price, decimal? discount) =>
            new(InvoiceKind.Sales, h.Partner["KH01"], new(2026, 3, 15), "Đơn theo hợp đồng", [new(dam, qty, price, VatRate: 8, DiscountPercent: discount)], ContractId: contract);
        var o1 = await orders.CreateAsync(h.Preparer, Sell(value.Id, 105, 1_000_000, 10));
        var row = (await contracts.ListAsync(h.Auditor, InvoiceKind.Sales)).Single(r => r.Id == value.Id);
        Assert.Equal((94_500_000m, 94.5m), (row.OrderedAmount, row.PercentDone));
        Assert.Equal(94_500_000m, Assert.Single((await contracts.GetAsync(h.Auditor, value.Id)).Orders).Amount);
        // Còn 5,5 triệu: đơn 6 triệu chiết khấu 10% (5,4 triệu) vừa đủ, thêm 1 đồng sau chiết khấu thì vượt.
        Assert.Equal(ErrorCodes.ContractLimitExceeded, await CodeOf(() => orders.CreateAsync(h.Preparer, Sell(value.Id, 1, 6_112_223, 10))));   // 5.500.001
        await orders.CreateAsync(h.Preparer, Sell(value.Id, 1, 6_111_111, 10));                                                          // 6.111.111 − 611.111 = 5.500.000
        Assert.Equal(100m, (await contracts.ListAsync(h.Auditor, InvoiceKind.Sales)).Single(r => r.Id == value.Id).PercentDone);
        // Sửa đơn đang có thì không tính chính nó hai lần.
        await orders.UpdateDraftAsync(h.Preparer, o1.Id, o1.RowVersion, Sell(value.Id, 105, 1_000_000, 10));

        // Làm tròn như hóa đơn: tròn tiền hàng, tròn chiết khấu rồi lấy hiệu. 3 × 333.333,5 = 1.000.000,5 → 1.000.001; chiết khấu 10% = 100.000,1 → 100.000; còn 900.001.
        var round = await contracts.CreateAsync(h.Preparer, new ContractInput(InvoiceKind.Sales, "HĐ làm tròn", ContractCategory.Value, h.Partner["KH01"], new(2026, 1, 1), new(2026, 12, 31), [], TotalAmount: 900_001));
        await contracts.SubmitAsync(h.Preparer, round.Id); await contracts.DecideAsync(h.Approver, round.Id, true, null);
        await orders.CreateAsync(h.Preparer, Sell(round.Id, 3, 333_333.5m, 10));
        Assert.Equal(900_001m, (await contracts.ListAsync(h.Auditor, InvoiceKind.Sales)).Single(r => r.Id == round.Id).OrderedAmount);

        // Hợp đồng số lượng giá 2.000.000, không chiết khấu: đơn 2.000.000 chiết khấu 10% thực bán 1.800.000, báo cáo chênh lệch giá phải ra −10% (cách cũ so giá chưa chiết khấu, ra 0%);
        // số tiền đã đặt cũng sau chiết khấu. (Vật tư có chiết khấu trong hợp đồng thì đơn không được giảm thêm, xem CallOff_MustUseTheContractCurrency_AndNotDiscountTwice.)
        var qty = await contracts.CreateAsync(h.Preparer, new ContractInput(InvoiceKind.Sales, "HĐ số lượng", ContractCategory.Quantity, h.Partner["KH01"], new(2026, 1, 1), new(2026, 12, 31), [new(dam, 1000, 2_000_000, 0, 8)]));
        await contracts.SubmitAsync(h.Preparer, qty.Id); await contracts.DecideAsync(h.Approver, qty.Id, true, null);
        await orders.CreateAsync(h.Preparer, Sell(qty.Id, 100, 2_000_000, 10));
        var pv = Assert.Single(await contracts.PriceVarianceAsync(h.Auditor, qty.Id));
        Assert.Equal((2_000_000m, 1_800_000m, -10m), (pv.ContractPrice, pv.AveragePrice, pv.VariancePercent));
        var line = Assert.Single((await contracts.GetAsync(h.Auditor, qty.Id)).Lines);
        Assert.Equal((100m, 180_000_000m), (line.OrderedQty, line.OrderedAmount));
    }

    private static OrderInput Call(TestHost h, Guid contractId, OrderLineInput line)
        => new(InvoiceKind.Sales, h.Partner["KH01"], new(2026, 3, 15), "Đơn kế thừa hợp đồng", [line], ContractId: contractId);
}
