using Hak.Application.Accounting;
using Hak.Application.Reconciliation;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Rà soát ERP 26, nhóm 1: đối chiếu chứng từ với sổ cái theo từng tài khoản, đối tượng và bên Nợ, Có; số tiền lệch đúng từng bên, một chứng từ là một sự cố.
/// Dữ liệu hỏng tạo bằng cách sửa thẳng bảng chứng từ của cơ sở dữ liệu THỬ (<see cref="TamperAsync"/>), không nới ràng buộc ghi sổ.
/// </summary>
public partial class TradeTests
{
    private static async Task<VoucherLine> LargestMarchLineAsync(Fx fx, Side? side = null)
        => await (from a in fx.S.Db.VoucherLines join v in fx.S.Db.Vouchers on a.VoucherId equals v.Id
                  where v.CompanyId == fx.H.CompanyId && v.PostingDate >= D(3, 1) && v.PostingDate <= D(3, 31) && v.Status == VoucherStatus.Posted && (side == null || a.Side == side)
                  orderby a.Amount descending, a.Id select a).AsNoTracking().FirstAsync();

    [Fact]
    public async Task Review26_Ledger_AccountChangedOnASourceLine_IsOneIncidentWithBothAccounts_NotDoubled()
    {
        var (fx, _, svc, _) = await EInvoiceSetupAsync(); using var _fx = fx; var db = fx.S.Db;
        await PostedPurchaseOfAdditiveAsync(fx); await IssuedSaleAsync(fx, svc);
        var l = await LargestMarchLineAsync(fx);
        var other = await db.VoucherLines.Where(a => a.VoucherId == l.VoucherId && a.AccountId != l.AccountId).Select(a => a.AccountId).FirstAsync();
        Assert.Equal(ReconcileStatus.Matched, Of(await ReconcileMarchAsync(fx), "LEDGER").Status);

        await TamperAsync(fx.S, "voucher_lines", () => db.VoucherLines.Where(a => a.Id == l.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.AccountId, other)));
        var r = await ReconcileMarchAsync(fx);
        var item = Of(r, "LEDGER");
        Assert.True(item.Status == ReconcileStatus.Difference, Dump(r));
        var money = item.Lines.Where(x => x.Status == ReconcileStatus.Difference && x.Unit is null).ToList();
        // Tài khoản thiếu trên sổ cái và tài khoản thừa đều hiện, cùng mở một chứng từ.
        Assert.Contains(money, x => x.Target.OpenId == l.VoucherId && x.Difference == -l.Amount);
        Assert.Contains(money, x => x.Target.OpenId == l.VoucherId && x.Difference == l.Amount);
        Assert.All(money, x => Assert.Equal(l.VoucherId, x.Target.OpenId));
        // Một sự cố nguồn: 25 triệu, không cộng thành 50 triệu; chênh ròng bằng 0.
        Assert.Equal((1, l.Amount, 0m), (item.WrongCount, item.Amount, item.NetAmount));
        Assert.Equal(1, r.Differences);

        // Tăng thêm 100 trên chính dòng đó: sự cố vẫn là một chứng từ, chênh ròng 100 đúng bên của dòng.
        await db.VoucherLines.Where(a => a.Id == l.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.Amount, l.Amount + 100));
        item = Of(await ReconcileMarchAsync(fx), "LEDGER");
        Assert.Equal((1, l.Amount + 100, 100m), (item.WrongCount, item.Amount, item.NetAmount));
    }

    [Fact]
    public async Task Review26_Ledger_OnlyTheCreditSideIsWrongBy100_ShowsExactly100()
    {
        var (fx, _, svc, _) = await EInvoiceSetupAsync(); using var _fx = fx; var db = fx.S.Db;
        await PostedPurchaseOfAdditiveAsync(fx); await IssuedSaleAsync(fx, svc);
        var l = await LargestMarchLineAsync(fx, Side.Credit);
        await TamperAsync(fx.S, "voucher_lines", () => db.VoucherLines.Where(a => a.Id == l.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.Amount, l.Amount + 100)));
        var r = await ReconcileMarchAsync(fx);
        var item = Of(r, "LEDGER");
        var line = Assert.Single(item.Lines, x => x.Status == ReconcileStatus.Difference);
        Assert.Equal((l.Amount + 100, l.Amount, 100m, l.VoucherId), (line.Left, line.Right, line.Difference, line.Target.OpenId));
        Assert.Contains("bên Có", line.Check);
        Assert.Contains("chênh bên Nợ 0, bên Có 100", line.Note);
        Assert.Equal((1, 100m, 100m), (item.WrongCount, item.Amount, item.NetAmount));
    }

    [Fact]
    public async Task Review26_Ledger_PartnerSwap_AndForeignAmount_AreDifferences_CleanReversalIsNot()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S); var db = s.Db;
        await Phase2Fixture.ConfigureAsync(h, s);
        var sale = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 5), D(3, 5), "Bán chịu", [new(fx.A("AR"), Side.Debit, 700_000, h.Partner["KH01"]), new(fx.A("SALESREV"), Side.Credit, 700_000)]));
        // Chứng từ và bút toán đảo cùng kỳ: nguồn và sổ cùng có, không báo.
        var undone = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 6), D(3, 6), "Ghi nhầm", [new(fx.A("EXP"), Side.Debit, 40_000), new(fx.A("EQUITY"), Side.Credit, 40_000)]));
        await s.Engine.ReverseAsync(h.Approver, undone.Id, D(3, 7), "Ghi nhầm");
        var clean = await ReconcileMarchAsync(fx);
        Assert.True(Of(clean, "LEDGER").Lines.All(x => x.Status != ReconcileStatus.Difference), Dump(clean));

        // Đổi đối tượng A sang B trên chứng từ, giữ nguyên tài khoản và số tiền: tổng hai bên bằng nhau nhưng vẫn là sai lệch.
        var ar = await db.VoucherLines.AsNoTracking().SingleAsync(a => a.VoucherId == sale.Id && a.Side == Side.Debit);
        await TamperAsync(s, "voucher_lines", () => db.VoucherLines.Where(a => a.Id == ar.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.PartnerId, h.Partner["KH02"])));
        var item = Of(await ReconcileMarchAsync(fx), "LEDGER");
        var swapped = item.Lines.Where(x => x.Status == ReconcileStatus.Difference && x.Target.OpenId == sale.Id).ToList();
        Assert.Equal(2, swapped.Count);
        Assert.Contains(swapped, x => x.Reference.Contains("KH01") && x.Difference == -700_000m);
        Assert.Contains(swapped, x => x.Reference.Contains("KH02") && x.Difference == 700_000m);
        Assert.Equal((1, 700_000m, 0m), (item.WrongCount, item.Amount, item.NetAmount));
        await db.VoucherLines.Where(a => a.Id == ar.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.PartnerId, h.Partner["KH01"]));

        // Nguyên tệ khác, tiền hạch toán giữ nguyên: dòng lệch theo đơn vị nguyên tệ, không cộng vào tiền.
        await db.VoucherLines.Where(a => a.Id == ar.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.ForeignCurrency, "USD").SetProperty(a => a.ForeignAmount, 28m));
        item = Of(await ReconcileMarchAsync(fx), "LEDGER");
        var fx1 = Assert.Single(item.Lines, x => x.Status == ReconcileStatus.Difference);
        Assert.Equal(("USD", 28m, 0m, sale.Id), (fx1.Unit, fx1.Left, fx1.Right, fx1.Target.OpenId));
        Assert.Equal(0m, item.Amount);
        await db.VoucherLines.Where(a => a.Id == ar.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.ForeignCurrency, (string?)null).SetProperty(a => a.ForeignAmount, (decimal?)null));

        // Một chứng từ có hai bút toán không tạo được: cơ sở dữ liệu có chỉ mục duy nhất (công ty, chứng từ) trên bút toán; dòng "Chứng từ ghi sổ nhiều lần" chỉ là lớp phòng thủ.
        Assert.Equal(ReconcileStatus.Matched, Of(await ReconcileMarchAsync(fx), "LEDGER").Status);
    }

    [Fact]
    public async Task Review26_Subledger_OverAllocation_HasItsAmount_AndMissingOpenItemAccounts_IsNotMatched()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S); var db = s.Db;
        await Phase2Fixture.ConfigureAsync(h, s);
        var sale = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 5), D(3, 5), "Bán chịu", [new(fx.A("AR"), Side.Debit, 700_000, h.Partner["KH01"]), new(fx.A("SALESREV"), Side.Credit, 700_000)]));
        var paid = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 9), D(3, 9), "Thu tiền", [new(fx.A("CASH"), Side.Debit, 1_000_000), new(fx.A("AR"), Side.Credit, 1_000_000, h.Partner["KH01"])]));
        var debitLine = await db.JournalLines.Where(l => l.AccountId == fx.A("AR") && l.Side == Side.Debit && db.JournalEntries.Any(e => e.Id == l.JournalEntryId && e.VoucherId == sale.Id)).Select(l => l.Id).SingleAsync();
        var creditLine = await db.JournalLines.Where(l => l.AccountId == fx.A("AR") && l.Side == Side.Credit && db.JournalEntries.Any(e => e.Id == l.JournalEntryId && e.VoucherId == paid.Id)).Select(l => l.Id).SingleAsync();
        var alloc = await s.Settlement.AllocateAsync(h.Approver, debitLine, creditLine, 700_000, D(3, 9));
        // Khách trả dư 300.000: chỉ là cảnh báo dư ngược chiều (nhận trước hợp lệ), không phải chênh lệch.
        var before = Of(await ReconcileMarchAsync(fx), "SUBLEDGER");
        Assert.Equal((ReconcileStatus.Warning, 0, "Số dư ngược chiều"), (before.Status, before.WrongCount, Assert.Single(before.Lines).Check));

        await TamperAsync(s, "settlement_allocations", () => db.SettlementAllocations.Where(a => a.Id == alloc.Id).ExecuteUpdateAsync(x => x.SetProperty(a => a.Amount, 700_500m)));
        var item = Of(await ReconcileMarchAsync(fx), "SUBLEDGER");
        var over = Assert.Single(item.Lines, x => x.Status == ReconcileStatus.Difference);
        Assert.Equal((700_000m, 700_500m, 500m), (over.Left, over.Right, over.Difference));
        Assert.Contains("phân bổ vượt 500", over.Note);
        Assert.Equal((1, 500m), (item.WrongCount, item.Amount));

        // Bỏ khai báo theo dõi công nợ theo khoản mà sổ vẫn có số dư theo đối tượng: chưa cấu hình, không phải Khớp.
        await db.Accounts.Where(a => a.CompanyId == h.CompanyId && a.OpenItemNature != Hak.Domain.Catalog.OpenItemNature.None)
            .ExecuteUpdateAsync(x => x.SetProperty(a => a.OpenItemNature, Hak.Domain.Catalog.OpenItemNature.None));
        item = Of(await ReconcileMarchAsync(fx), "SUBLEDGER");
        var setup = Assert.Single(item.Lines);
        Assert.Equal((ReconcileStatus.Warning, "Chưa cấu hình"), (item.Status, setup.Check));

        // Công ty không có đối tượng nào trên sổ và không khai tài khoản theo dõi theo khoản: không áp dụng, vẫn là Khớp và ghi rõ.
        await h.UseNewCompanyAsync("R26B");
        await db.Accounts.Where(a => a.CompanyId == h.CompanyId).ExecuteUpdateAsync(x => x.SetProperty(a => a.OpenItemNature, Hak.Domain.Catalog.OpenItemNature.None));
        item = Of(await s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 31)), "SUBLEDGER");
        Assert.Equal(ReconcileStatus.Matched, item.Status);
        Assert.Contains("Không áp dụng", item.Detail);
    }
}

/// <summary>Rà soát ERP 26, nhóm 2: cờ còn dữ liệu ở ngưỡng xem nhanh và dấu phiên bản dữ liệu cho xem thêm, xuất.</summary>
public partial class TradeTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task Review26_SuspectsAtThePreviewLimit_FlagMoreOnlyWhenThereIsMore(int beyond, bool truncated)
    {
        using var fx = await SetupAsync();
        var count = ReconciliationCenterService.SuspectPreviewLimit + beyond;
        var lines = Enumerable.Range(0, count).Select(_ => new VoucherLineInput(fx.A("INV"), Side.Debit, 1_000)).ToList();
        lines.Add(new(fx.A("EQUITY"), Side.Credit, 1_000m * count));
        await fx.H.PostedAsync(fx.S, new VoucherInput(VoucherTypes.General, D(3, 5), D(3, 5), "Ghi thẳng tồn kho nhiều dòng", lines));
        var run = Of(await ReconcileMarchAsync(fx), "INVENTORY");
        Assert.Equal(truncated, run.Truncated);
        var item = await fx.S.Reconciliation.ItemAsync(fx.H.Auditor, "INVENTORY", null, D(3, 1), D(3, 31));
        Assert.False(item.Truncated);                                                                   // xem đủ: dưới giới hạn an toàn 5.000 nên liệt kê hết
        Assert.Equal(count, item.Lines.Count(l => l.Check == "Bút toán không qua phân hệ"));
    }

    [Fact]
    public async Task Review26_DataVersion_IsTheSameForTheRunAndItsItems_AndChangesWhenTheBooksChange()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        await PostedReceiptAsync(fx, 100, 5_000_000, D(3, 2), fx.Add);
        var run = await ReconcileMarchAsync(fx);
        Assert.False(string.IsNullOrEmpty(run.DataVersion));
        Assert.Equal(run.DataVersion, (await s.Reconciliation.ItemAsync(h.Auditor, "PURCHASE", null, D(3, 1), D(3, 31))).DataVersion);
        Assert.Equal(run.DataVersion, (await ReconcileMarchAsync(fx)).DataVersion);                   // chỉ đọc: chạy lại không đổi dấu
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 6), D(3, 6), "Vốn", [new(fx.A("CASH"), Side.Debit, 1_000), new(fx.A("EQUITY"), Side.Credit, 1_000)]));
        Assert.NotEqual(run.DataVersion, (await s.Reconciliation.ItemAsync(h.Auditor, "PURCHASE", null, D(3, 1), D(3, 31))).DataVersion);
        await h.UseNewCompanyAsync("R26V");
        Assert.NotEqual(run.DataVersion, (await s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 31))).DataVersion);
    }
}
