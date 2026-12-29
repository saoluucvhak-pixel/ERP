using System.Text.Json;
using Hak.Application.Reconciliation;
using Hak.Application.Reports;
using Hak.Domain.Catalog;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

public partial class ClosingChain137Tests
{
    /// <summary>Mục báo cáo tài chính trên hệ thống tài khoản và mẫu đi kèm của hai chế độ: chưa kết chuyển là việc còn dở, kết chuyển xong thì mọi đẳng thức khớp, dòng tiền thiếu mã thì lệch đúng số.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reconcile_Statements_PendingBeforeClosing_CleanAfter_AndCatchCashWithoutFlowCode(bool tt99)
    {
        using var b = await StartAsync(tt99); var (h, s) = (b.H, b.S);
        await b.PostAsync(new(2026, 1, 5), b.D(b.Vnd, 500 * M, cf: "31"), b.C(b.Capital, 500 * M));
        await b.PostAsync(new(2026, 3, 5), b.D(b.Vnd, 60 * M, cf: "01"), b.C(b.Revenue, 60 * M));
        await b.PostAsync(new(2026, 3, 6), b.D(b.Admin, 15 * M), b.C(b.Vnd, 15 * M, cf: "02"));
        if (tt99) await s.Reports.SaveDraftAsync(h.Preparer, JsonSerializer.Deserialize<ReportDefinitionInput>(File.ReadAllText(Path.Combine(RegimeSample.LegalDir("TT99-2025"), "mau-B09-DN-V27-von-chu-so-huu.json")), ReportService.Json)!);
        var march = await b.PeriodAsync(3);
        async Task<ReconcileReport> Run() => await s.Reconciliation.RunAsync(h.Auditor, march, null, null);
        static string Dump(ReconcileItem i) => string.Join("\n", i.Lines.Select(l => $"{l.Status} {l.Check} | {l.Reference} | {l.Left} {l.Right} | {l.Note}"));

        var open = (await Run()).Items.Single(i => i.Code == "STATEMENTS");
        Assert.True(open.Status == ReconcileStatus.CarryOver, Dump(open));
        var profit = Assert.Single(open.Lines, l => l.Check == "Lãi sau thuế trên B02 và lãi đã kết chuyển");
        Assert.Equal((45 * M, 0m, "periods"), (profit.Left, profit.Right, profit.Target.Screen));

        await b.CloseAsync(3);
        var clean = await Run();
        Assert.All(clean.Items.Where(i => i.Code != "CASH"), i => Assert.True(i.Status == ReconcileStatus.Matched, i.Code + "\n" + Dump(i)));
        // Tiền gửi có phát sinh mà chưa nhập sao kê: không kiểm tra được nên là Cảnh báo, không phải Khớp (quyết định 7, 29/12/2026).
        var cashItem = clean.Items.Single(i => i.Code == "CASH");
        Assert.True(cashItem.Status == ReconcileStatus.Warning && cashItem.Lines.All(l => l.Check == "Thiếu sao kê"), Dump(cashItem));
        Assert.Equal((14, 0, 1, 0), (clean.Matched, clean.CarryOver, clean.Warnings, clean.Differences));

        // Tài khoản tiền gửi mất Loại tiền (phần mềm không cho đổi khi đã có chứng từ, nên sửa thẳng cơ sở dữ liệu thử): B03 không còn thấy dòng tiền nào, các tài khoản tiền trên sổ cũng thiếu nó.
        var account = b.A[b.Vnd];
        Task<int> Kind(CashKind kind) => s.Db.Accounts.Where(a => a.Id == account).ExecuteUpdateAsync(x => x.SetProperty(a => a.CashKind, kind));
        await Kind(CashKind.None);
        var bad = (await Run()).Items.Single(i => i.Code == "STATEMENTS");
        foreach (var (check, diff) in new[] { ("Tiền cuối kỳ trên B03 và B01", -545 * M), ("Tiền trên B01 và các tài khoản tiền", 545 * M) })
        {
            var cash = Assert.Single(bad.Lines, l => l.Check == check);
            Assert.Equal((ReconcileStatus.Difference, diff, "reports"), (cash.Status, cash.Difference, cash.Target.Screen));
        }
        await Kind(CashKind.Bank);

        // Chứng từ nhiều Nợ, nhiều Có không ghi mã luồng tiền: một dòng cảnh báo mở thẳng chứng từ đó, không phải mỗi chỉ tiêu một dòng.
        var mixed = await b.PostAsync(new(2026, 3, 20), b.D(b.Vnd, 7 * M), b.D(b.Admin, 1 * M), b.C(b.Capital, 6 * M), b.C("331", 2 * M, b.Supplier));
        var unknown = Assert.Single((await Run()).Items.Single(i => i.Code == "STATEMENTS").Lines, l => l.Check == "Chỉ tiêu chưa tính được");
        Assert.Equal((ReconcileStatus.Warning, mixed.Id), (unknown.Status, unknown.Target.OpenId));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task Reconcile_PriorYearResultNotTransferred_IsAWarning_UntilMoved()
    {
        using var b = await StartAsync(true); var (h, s) = (b.H, b.S);
        await b.PostAsync(new(2026, 1, 5), b.D(b.Vnd, 500 * M, cf: "31"), b.C(b.Capital, 500 * M));
        await b.PostAsync(new(2026, 12, 5), b.D(b.Vnd, 60 * M, cf: "01"), b.C(b.Revenue, 60 * M));
        await b.CloseAsync(12);
        await s.Setup.CreateFiscalYearAsync(h.Admin, "FY2027", new(2027, 1, 1), new(2027, 12, 31));
        async Task<ReconcileItem> January() => await s.Reconciliation.ItemAsync(h.Auditor, "STATEMENTS", null, new(2027, 1, 1), new(2027, 1, 31));
        var line = Assert.Single((await January()).Lines, l => l.Check == "Lãi, lỗ năm trước");
        Assert.Equal((ReconcileStatus.Warning, 60 * M), (line.Status, Math.Abs(line.Difference!.Value)));
        await b.PostAsync(new(2027, 1, 1), b.D("4212", 60 * M), b.C("4211", 60 * M));
        var after = await January();
        Assert.True(after.Status == ReconcileStatus.Matched, string.Join("\n", after.Lines.Select(l => l.Check + ": " + l.Note)));
    }
}
