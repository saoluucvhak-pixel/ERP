using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Fx;
using Hak.Application.Reports;
using Hak.Application.Rules;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>V13.6: từ bảng giải trình tỷ giá tới chỉ tiêu B01, B02, B03, trên hệ thống tài khoản và mẫu TT99 đi kèm phần mềm.</summary>
public partial class FxTests
{
    private static async Task<(TestHost, Scope, Dictionary<string, Guid>)> Tt99FxAsync()
    {
        var h = await TestHost.CreateAsync(); var s = h.NewScope();
        Assert.True((await s.CatalogImport.ImportAccountsAsync(h.Admin, RegimeSample.ChartRows(ReportEngineTests.LegalDir()), commit: true)).Committed);
        var a = await s.Db.Accounts.AsNoTracking().Where(x => x.CompanyId == h.CompanyId).ToDictionaryAsync(x => x.Code, x => x.Id);
        foreach (var (role, code) in new[] { (FxService.RevaluationRole, "413"), (FxPaymentService.GainRole, "515"), (FxPaymentService.LossRole, "635") }) await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        foreach (var f in new[] { "mau-B01-DN", "mau-B02-DN", "mau-B03-DN", "mau-B03-DN-gian-tiep" })
            await s.Reports.SaveDraftAsync(h.Preparer, JsonSerializer.Deserialize<ReportDefinitionInput>(File.ReadAllText(Path.Combine(ReportEngineTests.LegalDir(), f + ".json")), ReportService.Json)!);
        // Bán 100 USD giá 25.000; thu 40 giá 25.200 (lãi 8.000); cuối tháng 25.300: phải thu 60 tăng 18.000, tiền 40 tăng 4.000.
        await PostAsync(h, s, new(2026, 3, 2), "Bán USD", Usd(a["131"], Side.Debit, 100, 25_000, h.Partner["KH01"]), new(a["511"], Side.Credit, 2_500_000));
        var line = Assert.Single(await s.Settlement.OpenItemsAsync(h.Auditor, a["131"], h.Partner["KH01"], Mar31)).JournalLineId;
        await PostDraftAsync(h, s, await s.FxPayments.CreateDraftAsync(h.Preparer, new FxPaymentInput(new(2026, 3, 10), a["112"], 25_200, "Thu", [new FxSettleItem(line, 40)])));
        await s.Fx.RevalueAsync(h.Approver, Mar31, [UsdRate(25_300, 25_300)], "NH thử");
        return (h, s, a);
    }

    private static FxStatementLine? On(FxStatementLinks x, string form, string code) => x.Forms.Single(f => f.Form == form).Lines.SingleOrDefault(l => l.Code == code);
    private static (decimal, decimal)? Fx(FxStatementLinks x, string form, string code) => On(x, form, code) is { } l ? (l.Realized, l.Unrealized) : null;

    [Fact]
    public async Task StatementLinks_ShowWhereTheDifferenceIsReported_BeforeAndAfterClosing()
    {
        var (h, s, a) = await Tt99FxAsync(); using var _ = h; using var __ = s;
        Task<FxStatementLinks> Read() => s.FxStatementLinks.GetAsync(h.Auditor, Mar1, Mar31);

        var open = await Read();
        Assert.Equal((30_000m, 8_000m, "B02-DN"), (open.Net, open.Reported, open.IncomeForm));
        Assert.Equal((8_000m, 0m), Fx(open, "B02-DN", "22"));
        Assert.Equal((0m, 18_000m), Fx(open, "B01-DN", "131"));
        Assert.Equal((0m, 22_000m), Fx(open, "B01-DN", "417"));            // còn trên 413
        Assert.Equal((0m, 22_000m), Fx(open, "B01-DN", "280"));
        Assert.Equal((0m, 4_000m), Fx(open, "B03-DN", "61"));
        Assert.Equal(1_518_000m, On(open, "B01-DN", "131")!.Value);
        Assert.Equal((22_000m, true), (Assert.Single(open.Gaps).Amount, open.Gaps[0].Reason.StartsWith("Còn trên tài khoản 413", StringComparison.Ordinal)));
        Assert.Contains(open.Forms, f => f.Form == "B09-DN" && f.DefinitionId is null);    // chưa nạp mẫu thì nói rõ, không bỏ qua
        Assert.Empty(open.Unresolved);

        // Kết chuyển trong một bộ quy tắc: 413 → 515 → 911 → 4212. Chênh lệch tới 421 trên B01 nhưng B02 không tính bút toán kết chuyển.
        var set = await s.Closing.CreateRuleSetAsync(h.Admin, "KC", new(2026, 1, 1), null, [new("Tỷ giá", "413", "515"), new("Doanh thu", "511,515", "911"), new("Lãi", "911", "4212")]);
        await s.Closing.ActivateRuleSetAsync(h.Admin, set.Id);
        var march = await s.Db.AccountingPeriods.Where(p => p.StartDate == Mar1).Select(p => p.Id).SingleAsync();
        var closing = await s.Closing.GenerateAsync(h.Preparer, march);
        await PostDraftAsync(h, s, closing);
        var closed = await Read();
        Assert.Null(On(closed, "B01-DN", "417"));
        Assert.Equal((8_000m, 22_000m), Fx(closed, "B01-DN", "420B"));
        Assert.Equal((8_000m, 0m), Fx(closed, "B02-DN", "22"));
        Assert.Equal((8_000m, 22_000m), (closed.Reported, Assert.Single(closed.Gaps).Amount));
        Assert.Contains("không tính bút toán kết chuyển", closed.Gaps[0].Reason);

        // Đảo kết chuyển thì về như cũ.
        await s.Engine.ReverseAsync(h.Approver, closing.Id, Mar31, "Làm lại");
        var back = await Read();
        Assert.Equal((0m, 22_000m), Fx(back, "B01-DN", "417"));
        Assert.Equal((22_000m, 0), (Assert.Single(back.Gaps).Amount, back.Unresolved.Count));

        // Chuyển 413 sang 515 bằng chứng từ thường: B02 có đủ.
        await PostAsync(h, s, Mar31, "Lãi tỷ giá cuối kỳ", new(a["413"], Side.Debit, 22_000), new(a["515"], Side.Credit, 22_000));
        var moved = await Read();
        Assert.Equal((8_000m, 22_000m), Fx(moved, "B02-DN", "22"));
        Assert.Equal((30_000m, 0), (moved.Reported, moved.Gaps.Count));
    }

    [Fact]
    public async Task StatementLinks_SayWhenAnEntryCannotBeSplit_AndChangeNothing()
    {
        var (h, s, a) = await Tt99FxAsync(); using var _ = h; using var __ = s;
        var v = await PostAsync(h, s, Mar31, "Chuyển một phần", new(a["413"], Side.Debit, 10_000), new(a["515"], Side.Credit, 10_000));
        var entries = await s.Db.JournalEntries.CountAsync();
        var x = await s.FxStatementLinks.GetAsync(h.Auditor, Mar1, Mar31);
        Assert.Equal([v.Number], x.Unresolved);
        Assert.Equal(x.Net - x.Reported, x.Gaps.Sum(g => g.Amount));
        Assert.Equal(entries, await s.Db.JournalEntries.CountAsync());

        // Kỳ sau không có phát sinh tỷ giá: không chỉ tiêu nào được gắn, dù số dư vẫn mang phần của kỳ trước.
        var april = await s.FxStatementLinks.GetAsync(h.Auditor, new(2026, 4, 1), new(2026, 4, 30));
        Assert.All(april.Forms, f => Assert.Empty(f.Lines));
        Assert.Equal((0m, 0m, 0), (april.Net, april.Reported, april.Gaps.Count));
    }
}
