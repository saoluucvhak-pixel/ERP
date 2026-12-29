using Hak.Application.Accounting;
using Hak.Application.Reconciliation;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Quyết định 11 đến 14 (29/12/2026): bút toán kho, vay, nguyên giá thiếu chứng từ gốc là Cảnh báo cần xác minh, không cộng thành tiền lệch, khóa kỳ chỉ cần lý do. Số liệu thử.</summary>
public partial class TradeTests
{
    [Fact]
    public async Task K1_DirectInventoryPostingsThatNetToZero_AreWarnings_NotMatched_AndChecklistAsksForAReason()
    {
        using var fx = await SetupAsync();
        await fx.H.PostedAsync(fx.S, new VoucherInput(VoucherTypes.General, D(3, 5), D(3, 5), "Ghi tăng kho", [new(fx.A("INV"), Side.Debit, 50_000_000), new(fx.A("EQUITY"), Side.Credit, 50_000_000)]));
        await fx.H.PostedAsync(fx.S, new VoucherInput(VoucherTypes.General, D(3, 6), D(3, 6), "Ghi giảm kho", [new(fx.A("EQUITY"), Side.Debit, 50_000_000), new(fx.A("INV"), Side.Credit, 50_000_000)]));

        var inv = Of(await ReconcileMarchAsync(fx), "INVENTORY");
        var direct = inv.Lines.Where(l => l.Check == "Bút toán vào TK kho không có phiếu kho").ToList();
        Assert.Equal(2, direct.Count);
        Assert.All(direct, l => Assert.Equal(ReconcileStatus.Warning, l.Status));
        Assert.Equal((ReconcileStatus.Warning, 0, 0m), (inv.Status, inv.WrongCount, inv.Amount));         // không thành 100 triệu lệch

        var check = new PeriodCloseChecklistService(fx.S.Db, fx.S.Stock, fx.S.Settlement, fx.S.Assets, fx.S.Loans,
            new InvoiceService(fx.S.Db, fx.S.Engine, fx.S.Stock, fx.S.Audit, fx.H.Clock), fx.S.Setup, new VatOffsetService(fx.S.Db, fx.S.Engine, fx.S.Audit, fx.H.Clock), fx.S.Audit);
        var march = await fx.S.Db.AccountingPeriods.Where(p => p.PeriodNo == 3).Select(p => p.Id).SingleAsync();
        var list = await check.ForPeriodAsync(fx.H.Approver, march);
        var item = list.Items.Single(i => i.Code == "INVENTORY_DIRECT");
        Assert.Equal(("Confirm", 2, 100_000_000m), (item.Severity, item.Count, item.Amount));
        Assert.Equal("Ok", list.Items.Single(i => i.Code == "INVENTORY_GL").Severity);
    }

    [Fact]
    public async Task T1_CostAccountWithBalanceButNoCard_IsAWarning_AndDoesNotBlockClosing()
    {
        using var fx = await SetupAsync();
        await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "NG211", "Nguyên giá TSCĐ (thử)");
        await fx.S.Rules.SetRoleMappingAsync(fx.H.Admin, "ASSET_COST_DEFAULT", "NG211");
        var ng = await fx.S.Db.Accounts.Where(a => a.Code == "NG211").Select(a => a.Id).SingleAsync();
        await fx.H.PostedAsync(fx.S, new VoucherInput(VoucherTypes.General, D(3, 5), D(3, 5), "Mua tài sản chưa lập thẻ", [new(ng, Side.Debit, 80_000_000), new(fx.A("EQUITY"), Side.Credit, 80_000_000)]));

        var assets = Of(await ReconcileMarchAsync(fx), "ASSETS");
        var line = Assert.Single(assets.Lines, l => l.Check == "Tài khoản tài sản chưa gắn thẻ");
        Assert.Equal((ReconcileStatus.Warning, 80_000_000m), (line.Status, line.Right));
        Assert.Equal(0, assets.WrongCount);

        var check = new PeriodCloseChecklistService(fx.S.Db, fx.S.Stock, fx.S.Settlement, fx.S.Assets, fx.S.Loans,
            new InvoiceService(fx.S.Db, fx.S.Engine, fx.S.Stock, fx.S.Audit, fx.H.Clock), fx.S.Setup, new VatOffsetService(fx.S.Db, fx.S.Engine, fx.S.Audit, fx.H.Clock), fx.S.Audit);
        var list = await check.ForPeriodAsync(fx.H.Approver, await fx.S.Db.AccountingPeriods.Where(p => p.PeriodNo == 3).Select(p => p.Id).SingleAsync());
        Assert.Equal("Ok", list.Items.Single(i => i.Code == "ASSET_GL").Severity);
        Assert.Equal(("Confirm", 1), (list.Items.Single(i => i.Code == "ASSET_NO_CARD").Severity, list.Items.Single(i => i.Code == "ASSET_NO_CARD").Count));
    }
}

public partial class LoanTests
{
    [Fact]
    public async Task V1_LoanAccountLinesOutsideAnyContract_AreWarnings_ByPartner_AndWithoutPartner()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        var d = new DateOnly(2026, 3, 5);
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, d, d, "Vay khách chưa có khế ước", [new(h.Acc["BANK"], Side.Debit, 7_000_000), new(h.Acc["LOAN"], Side.Credit, 7_000_000, h.Partner["KH01"])]));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, d, d, "Vay không ghi đối tượng", [new(h.Acc["BANK"], Side.Debit, 3_000_000), new(h.Acc["LOAN"], Side.Credit, 3_000_000)]));

        var outside = await s.Loans.OutsideContractsAsync(h.Auditor, new DateOnly(2026, 3, 31));
        Assert.Equal([(h.Partner["KH01"], 7_000_000m), ((Guid?)null, 3_000_000m)], outside.Select(o => (o.PartnerId, o.Balance)).OrderByDescending(o => o.Balance));

        var r = (await s.Reconciliation.RunAsync(h.Auditor, null, new(2026, 3, 1), new(2026, 3, 31))).Items.Single(i => i.Code == "LOANS");
        var lines = r.Lines.Where(l => l.Check == "Tài khoản vay chưa gắn khế ước").ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal(ReconcileStatus.Warning, l.Status));
        Assert.Equal(0, r.WrongCount);                                                                       // khế ước KU-01 vẫn khớp
    }
}
