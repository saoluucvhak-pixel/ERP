using Hak.Application.Accounting;
using Hak.Application.Fx;
using Hak.Application.Inventory;
using Hak.Application.Trade;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;

namespace Hak.Integration.Tests;

/// <summary>Xóa nợ ngoại tệ, sổ theo dõi nợ đã xử lý, dự phòng nợ phải thu và dự phòng giảm giá hàng tồn kho.</summary>
public class AllowanceTests
{
    private static async Task<DomainException> Fails(Func<Task> act) => await Assert.ThrowsAsync<DomainException>(act);
    private static DateOnly D(int m, int d, int y = 2026) => new(y, m, d);

    private static async Task RolesAsync(TestHost h, Scope s)
    {
        foreach (var (code, name) in new[] { ("PROV", "Dự phòng phải thu"), ("BDEXP", "Chi phí nợ khó đòi"), ("INCOME", "Thu nhập khác"), ("STOCK", "Hàng tồn kho"), ("STPROV", "Dự phòng giảm giá"), ("COGSX", "Giá vốn") })
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, name + " (thử)")).Id;
        foreach (var (role, acc) in new[] { ("AR_TRADE", "AR"), ("BAD_DEBT_PROVISION", "PROV"), ("BAD_DEBT_EXPENSE", "BDEXP"), ("BAD_DEBT_RECOVERY", "INCOME"), ("INVENTORY_PROVISION", "STPROV"), ("COGS", "COGSX") })
            await s.Rules.SetRoleMappingAsync(h.Admin, role, acc);
        h.Clock.UtcNow = new DateTime(2026, 12, 31, 8, 0, 0, DateTimeKind.Utc);
    }

    private static async Task PostAsync(TestHost h, Scope s, Guid id) { await s.Engine.SubmitAsync(h.Preparer, id); await s.Engine.ApproveAsync(h.Approver, id); await s.Engine.PostAsync(h.Approver, id); }
    private static Task<decimal> Bal(TestHost h, Scope s, string account) => s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc[account], D(12, 31));

    private static async Task<Guid> SaleAsync(TestHost h, Scope s, string partner, decimal amount, DateOnly date, DateOnly? due)
    {
        var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, date, date, "Bán hàng", [new(h.Acc["AR"], Side.Debit, amount, h.Partner[partner], DueDate: due), new(h.Acc["REV"], Side.Credit, amount)]));
        return (await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner[partner], D(12, 31))).Single(o => o.VoucherId == v.Id).JournalLineId;
    }

    [Fact]
    public async Task ForeignDebt_IsWrittenOff_InItsCurrency_AtBookValue_ThenTracked_AndRecovered()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await RolesAsync(h, s);
        var appr = new SalesApprovalService(s.Db, s.Engine, s.Audit, h.Clock);
        // 1.234,56 USD × 25.437 = 31.403.502,72 → 31.403.503: tỷ giá lẻ, chia phần cũng lẻ.
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(1, 10), D(1, 10), "Bán hàng USD",
            [new(h.Acc["AR"], Side.Debit, 31_403_503, h.Partner["KH01"], "USD", 1_234.56m, 25_437, DueDate: D(2, 10)), new(h.Acc["REV"], Side.Credit, 31_403_503)]));
        var c = Assert.Single(await appr.CandidatesAsync(h.Auditor, h.Partner["KH01"], D(12, 31)));
        Assert.Equal(("USD", 1_234.56m, 31_403_503m), (c.Currency, c.OpenForeign, c.Open));
        WriteOffInput Ask(decimal? usd, decimal provision = 0, decimal amount = 0) => new(h.Partner["KH01"], "Khách phá sản", "QĐ 05/2026", [new(c.JournalLineId, amount, provision, usd)], 10);
        Assert.Equal(ErrorCodes.AmountNotPositive, (await Fails(() => appr.RequestWriteOffAsync(h.Preparer, Ask(null, 0, 1_000_000)))).Code);     // thiếu số nguyên tệ
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, (await Fails(() => appr.RequestWriteOffAsync(h.Preparer, Ask(1_234.57m)))).Code);
        var w = await appr.RequestWriteOffAsync(h.Preparer, Ask(1_000.01m, 5_000_000));
        Assert.Equal(234.55m, Assert.Single(await appr.CandidatesAsync(h.Auditor, h.Partner["KH01"], D(12, 31))).OpenForeign);
        await appr.DecideWriteOffAsync(h.Approver, w.Id, true, null);
        var v = await appr.CreateWriteOffVoucherAsync(h.Preparer, w.Id, D(12, 1));
        await PostAsync(h, s, v.Id);
        // 31.403.503 × 1.000,01 / 1.234,56 = 25.437.254,6 → 25.437.255
        Assert.Equal((5_000_000m, 20_437_255m), (await Bal(h, s, "PROV"), await Bal(h, s, "BDEXP")));
        var left = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, h.Acc["AR"], h.Partner["KH01"], D(12, 31)));
        Assert.Equal((234.55m, 5_966_248m), (left.OpenForeign, left.Open));

        var row = Assert.Single(await appr.RegisterAsync(h.Auditor, D(12, 31)));
        Assert.Equal(("USD", 1_000.01m, 25_437_255m, 1_000.01m, (DateOnly?)D(12, 1, 2036)), (row.Currency, row.ForeignAmount, row.Amount, row.Remaining, row.TrackUntil));
        Assert.Empty(await appr.RegisterAsync(h.Auditor, D(11, 30)));

        // Thu lại một phần bằng USD, một phần khách trả bằng VND; không thu quá số đã xóa.
        RecoveryInput Back(decimal usd, bool functional = false) => new(D(12, 20), h.Acc[functional ? "CASH" : "BANK2"], 0, "USD", usd, 26_000, functional);
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, (await Fails(() => appr.RecordRecoveryAsync(h.Preparer, w.Id, Back(1_000.02m)))).Code);
        Assert.Equal(ErrorCodes.ValidationFailed, (await Fails(() => appr.RecordRecoveryAsync(h.Preparer, w.Id, Back(1) with { Date = D(11, 30) }))).Code);
        var r1 = await appr.RecordRecoveryAsync(h.Preparer, w.Id, Back(400));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, (await Fails(() => appr.RecordRecoveryAsync(h.Preparer, w.Id, Back(600.02m)))).Code);        // phần đang chờ ghi sổ cũng giữ chỗ
        await PostAsync(h, s, r1.Id);
        await PostAsync(h, s, (await appr.RecordRecoveryAsync(h.Preparer, w.Id, Back(100, true))).Id);
        row = Assert.Single(await appr.RegisterAsync(h.Auditor, D(12, 31)));
        Assert.Equal((13_000_000m, 500m, 500.01m), (row.Recovered, row.RecoveredForeign, row.Remaining));
        Assert.Equal(-13_000_000m, await Bal(h, s, "INCOME"));
        Assert.Equal(2_600_000m, await Bal(h, s, "CASH"));
        // Xóa nợ bị đảo thì không còn trong sổ theo dõi.
        await s.Engine.ReverseAsync(h.Approver, v.Id, D(12, 31), "Sai khách");
        Assert.Empty(await appr.RegisterAsync(h.Auditor, D(12, 31)));
    }

    [Fact]
    public async Task ReceivableAllowance_FollowsTheBrackets_TopsUp_ThenReverses()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await RolesAsync(h, s);
        var svc = new AllowanceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var a = await SaleAsync(h, s, "KH01", 100_000_000, D(1, 5), D(6, 30));      // quá hạn đúng 6 tháng tại 31/12
        await SaleAsync(h, s, "KH01", 10_000_001, D(1, 5), D(7, 1));                 // 5 tháng: chưa trích
        var gone = await SaleAsync(h, s, "KH02", 20_000_000, D(3, 5), D(12, 31));    // chưa quá hạn, nhưng khách bỏ trốn
        var input = new AllowanceInput(AllowanceKind.Receivable, D(12, 31));
        Assert.Contains(await Problems(svc, h, input), p => p.Contains("Chưa khai bậc trích"));
        Assert.Equal(ErrorCodes.ValidationFailed, (await Fails(() => svc.AddPolicyAsync(h.Preparer, new(D(1, 1), [new(6, 50), new(12, 30)], "QC 01")))).Code);
        Assert.Equal(ErrorCodes.ValidationFailed, (await Fails(() => svc.AddPolicyAsync(h.Preparer, new(D(1, 1), [new(6, 30)], " ")))).Code);
        await svc.AddPolicyAsync(h.Preparer, new(D(1, 1), [new(12, 50), new(6, 30), new(24, 70), new(36, 100)], "Quy chế công ty"));

        Assert.Equal(ErrorCodes.ReasonRequired, (await Fails(() => svc.PreviewAsync(h.Preparer, input with { Overrides = [new(gone, 100, "")] }))).Code);
        input = input with { Overrides = [new(gone, 100, "Khách bỏ trốn, xác nhận của công an phường")] };
        var p = await svc.PreviewAsync(h.Preparer, input);
        Assert.Equal((50_000_000m, 0m), (p.Required, p.Existing));
        Assert.Equal(30_000_000m, p.Lines.Single(l => l.JournalLineId == a).Required);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, (await Fails(() => svc.CreateVoucherAsync(h.Preparer, input with { Fingerprint = "khac" }))).Code);
        var v = await svc.CreateVoucherAsync(h.Preparer, input with { Fingerprint = p.Fingerprint });
        Assert.Contains(await Problems(svc, h, input), x => x.Contains(v.Number));                      // còn chứng từ chờ thì không lập chồng
        await PostAsync(h, s, v.Id);
        Assert.Equal((-50_000_000m, 50_000_000m), (await Bal(h, s, "PROV"), await Bal(h, s, "BDEXP")));
        Assert.Equal(ErrorCodes.InvalidStateTransition, (await Fails(() => svc.CreateVoucherAsync(h.Preparer, input))).Code);   // chạy lại: không có chênh lệch
        Assert.Contains(await Problems(svc, h, input with { AsOf = D(11, 30), Overrides = null }), x => x.Contains("Đã có lần trích"));

        // Khách trả hết khoản quá hạn: phần đã trích được hoàn nhập.
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(12, 31), D(12, 31), "Thu nợ", [new(h.Acc["CASH"], Side.Debit, 100_000_000), new(h.Acc["AR"], Side.Credit, 100_000_000, h.Partner["KH01"], SettleJournalLineId: a)]));
        var back = await svc.PreviewAsync(h.Preparer, input);
        Assert.Equal((20_000_000m, 50_000_000m, -30_000_000m), (back.Required, back.Existing, back.Difference));
        var rv = await svc.CreateVoucherAsync(h.Preparer, input with { Fingerprint = back.Fingerprint });
        // Dự phòng đổi sau khi lập nháp thì chứng từ cũ không gửi duyệt được.
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(12, 31), D(12, 31), "Trích tay", [new(h.Acc["BDEXP"], Side.Debit, 1), new(h.Acc["PROV"], Side.Credit, 1)]));
        await Fails(() => s.Engine.SubmitAsync(h.Preparer, rv.Id));
        await s.Engine.CancelAsync(h.Preparer, rv.Id, "Lập lại");
        await PostAsync(h, s, (await svc.CreateVoucherAsync(h.Preparer, input)).Id);
        Assert.Equal((-20_000_000m, 20_000_000m), (await Bal(h, s, "PROV"), await Bal(h, s, "BDEXP")));
        Assert.Equal(3, (await svc.RunsAsync(h.Auditor)).Count);
        await Assert.ThrowsAnyAsync<Exception>(async () => { (await s.Db.AllowanceRuns.FindAsync((await svc.RunsAsync(h.Auditor))[0].Id))!.Required = 1; await s.Db.SaveChangesAsync(); });
    }

    [Theory]
    [InlineData("2026-08-31", "2027-02-27", 5)]
    [InlineData("2026-08-31", "2027-02-28", 6)]
    [InlineData("2026-06-30", "2026-12-29", 5)]
    [InlineData("2026-06-30", "2026-12-30", 6)]
    [InlineData("2026-06-30", "2026-06-30", 0)]
    public void OverdueMonths_CountsWholeMonths(string due, string asOf, int months) => Assert.Equal(months, AllowanceService.OverdueMonths(DateOnly.Parse(due), DateOnly.Parse(asOf)));

    [Fact]
    public async Task InventoryAllowance_ComparesCostWithNetRealizableValue_AndNeedsEvidence()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await RolesAsync(h, s);
        var svc = new AllowanceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var wh = await s.Stock.CreateWarehouseAsync(h.Admin, "K1", "Kho 1");
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh.Id, CostingMethod.Fifo, D(1, 1), "QĐ 1");
        var goods = await s.Stock.CreateItemAsync(h.Admin, "HH1", "Hàng 1", "kg", "STOCK");
        var other = await s.Stock.CreateItemAsync(h.Admin, "HH2", "Hàng 2", "kg", "STOCK");
        foreach (var (item, qty, value) in new[] { (goods, 30m, 1_000_000m), (other, 10m, 500_000m) })
            await s.Stock.PostDocumentAsync(h.Approver, (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh.Id, D(3, 1), D(3, 1), "Nhập", [new StockLineInput(item.Id, qty, value, h.Acc["EQUITY"])]))).Id);

        NetRealizableInput Nrv(decimal unit, string evidence = "Báo giá 28/12") => new(goods.Id, unit, evidence);
        var input = new AllowanceInput(AllowanceKind.Inventory, D(12, 31), NetRealizable: [Nrv(30_000.5m)]);
        Assert.Equal(ErrorCodes.ValidationFailed, (await Fails(() => svc.PreviewAsync(h.Preparer, input with { NetRealizable = [Nrv(1, " ")] }))).Code);
        var p = await svc.PreviewAsync(h.Preparer, input);
        Assert.Equal((900_015m, 99_985m), (p.Lines.Single(l => l.ItemId == goods.Id).NetRealizable, p.Required));
        Assert.Equal("COGSX", p.ExpenseAccountCode);                                                     // chưa khai tài khoản riêng thì vào giá vốn
        await PostAsync(h, s, (await svc.CreateVoucherAsync(h.Preparer, input with { Fingerprint = p.Fingerprint })).Id);
        Assert.Equal((-99_985m, 99_985m), (await Bal(h, s, "STPROV"), await Bal(h, s, "COGSX")));
        Assert.Contains(await Problems(svc, h, input with { NetRealizable = [] }), x => x.Contains("HH1"));   // mặt hàng đã trích phải nhập lại giá trị thuần
        // Giá thị trường lên trên giá gốc: hoàn nhập hết, không trích âm.
        await PostAsync(h, s, (await svc.CreateVoucherAsync(h.Preparer, input with { NetRealizable = [Nrv(50_000)] })).Id);
        Assert.Equal((0m, 0m), (await Bal(h, s, "STPROV"), await Bal(h, s, "COGSX")));
        Assert.Equal(1_500_000m, await Bal(h, s, "STOCK"));                                             // giá gốc hàng tồn không đổi
    }

    private static async Task<IReadOnlyList<string>> Problems(AllowanceService svc, TestHost h, AllowanceInput input) => (await svc.PreviewAsync(h.Preparer, input)).Problems;
}
