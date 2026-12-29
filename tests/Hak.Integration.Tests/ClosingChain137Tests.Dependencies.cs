using Hak.Application.Assets;
using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Rules;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Assets;
using Hak.Domain.Inventory;
using Hak.Domain.Organization;
using Hak.Domain.Production;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Rà soát nhập liệu giai đoạn 3: máy khấu hao 2 triệu một tháng, chia 80% sản xuất (6274) và 20% quản lý; phần sản xuất chia 3/1 cho hai sản phẩm thành 1,2 và 0,4 triệu.
/// Khớp sổ, kết chuyển không nhân đôi; ghi thêm chi phí sau khi chạy thì bảng phụ thuộc chỉ cảnh báo và chỉ ra các bước phải chạy lại, không tự hạch toán; kỳ khóa có lý do.
/// </summary>
public partial class ClosingChain137Tests
{
    [Fact]
    public async Task Depreciation2M_Split8020_Then31_MatchesTheLedger_ClosesOnce_AndTheBoardShowsWhatToRerun()
    {
        using var b = await StartAsync(true); var (h, s) = (b.H, b.S);
        foreach (var (code, name) in new[] { ("1541", "Dở dang sản phẩm A"), ("1542", "Dở dang sản phẩm B") })
            b.A[code] = (await s.Setup.AddChildAccountAsync(h.Admin, b.A["154"], code, name)).Id;
        await s.Closing.ActivateRuleSetAsync(h.Admin, (await s.Closing.CreateRuleSetAsync(h.Admin, "KC", new(2026, 1, 1), null,
            [new("Chi phí sản xuất chung", "627", "1541"), new("Doanh thu", "511,515,711", "911"), new("Chi phí", "632,635,641,642,811,821", "911"), new("Lãi, lỗ", "911", "4212")])).Id);
        var checklist = new PeriodCloseChecklistService(s.Db, s.Stock, s.Settlement, s.Assets, s.Loans, new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock), s.Setup, new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock), s.Audit);
        var deps = new PeriodDependencyService(s.Db, checklist);
        var march = await b.PeriodAsync(3);
        void Tick() => h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(1);   // mỗi việc làm ở một thời điểm sau việc trước, như ngoài thực tế
        async Task<Dictionary<string, DependencyStep>> Board() => (await deps.BoardAsync(h.Auditor, march)).Steps.ToDictionary(x => x.Code);

        // Máy 120 triệu, 60 tháng: 2 triệu mỗi tháng; 80% vào 6274 (sản xuất), 20% vào chi phí quản lý.
        var buy = await b.PostAsync(Mar1, b.D("211", 120 * M), b.C("331", 120 * M, b.Supplier));
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == buy.Id && l.Side == Side.Debit select l.Id).SingleAsync();
        var machine = await s.Assets.CreateAsync(h.Preparer, new AssetInput("MAY", "Máy dùng chung", AssetClass.FixedAsset, b.A["211"], b.A["2141"], b.A["6274"], ProrationPolicy.FullMonth, 0, 60, Mar1, [new(line, 120 * M)]));
        await s.Assets.SetExpenseSplitsAsync(h.Preparer, machine.Id, [new(b.A["6274"], "Sản xuất", 80), new(b.A[b.Admin], "Quản lý", 20)]);
        await s.Assets.ActivateAsync(h.Approver, machine.Id);

        var wh = (await s.Stock.CreateWarehouseAsync(h.Admin, "KHO", "Kho thử")).Id;
        await s.Stock.SetCostingPolicyAsync(h.Admin, wh, CostingMethod.MovingAverage, new(2026, 1, 1), "QĐ thử");
        var itemA = (await s.Stock.CreateItemAsync(h.Admin, "TPA", "Sản phẩm A", "cái", "155")).Id;
        var itemB = (await s.Stock.CreateItemAsync(h.Admin, "TPB", "Sản phẩm B", "cái", "155")).Id;
        async Task Receive(Guid item, decimal qty, string wip) => await s.Stock.PostDocumentAsync(h.Approver,
            (await s.Stock.CreateDocumentAsync(h.Preparer, new StockDocumentInput(StockDocumentType.Receipt, wh, new(2026, 3, 10), new(2026, 3, 10), "Nhập thành phẩm", [new StockLineInput(item, qty, 1 * M, b.A[wip])]))).Id);
        await Receive(itemA, 3, "1541");            // 3 sản phẩm A, giá tạm 1 triệu
        await Receive(itemB, 1, "1542");            // 1 sản phẩm B, giá tạm 1 triệu
        var costing = new ProductionCostService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        var objA = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("A", "Sản phẩm A", itemA, b.A["1541"], 0))).Id;
        var objB = (await costing.CreateCostObjectAsync(h.Admin, new CostObjectInput("B", "Sản phẩm B", itemB, b.A["1542"], 0))).Id;

        Assert.Equal("NotRun", (await Board())["DEPRECIATION"].Status);
        Tick(); await s.Assets.RunAsync(h.Approver, march);
        Assert.Equal((1_600_000m, 400_000m), (await b.BalanceAsync("6274"), await b.BalanceAsync(b.Admin)));
        var afterDep = await Board();
        Assert.Equal(("Ok", 2_000_000m), (afterDep["DEPRECIATION"].Status, afterDep["DEPRECIATION"].Amount!.Value));

        // Phần sản xuất 1,6 triệu chia 3/1 theo sản lượng: 1,2 và 0,4 triệu.
        var options = await s.Closing.OverheadOptionsAsync(h.Auditor, march);
        var input = new OverheadAllocationInput(OverheadBasis.OutputQuantity, [options.Accounts.Single(a => a.Code == "6274").Id], [new(objA), new(objB)]);
        var seen = await s.Closing.PreviewOverheadAsync(h.Auditor, march, input);
        Assert.Equal((1_600_000m, 1_200_000m, 400_000m), (seen.Total, seen.Objects[0].Amount, seen.Objects[1].Amount));
        Tick(); var transfer = await s.Closing.AllocateOverheadAsync(h.Preparer, march, input, seen.Fingerprint);
        await s.Engine.SubmitAsync(h.Preparer, transfer.Id); await s.Engine.ApproveAsync(h.Approver, transfer.Id); await s.Engine.PostAsync(h.Approver, transfer.Id);
        var mid = await Board();
        Assert.Equal(("Ok", "NotRun"), (mid["OVERHEAD"].Status, mid["PRODUCTION"].Status));

        Tick(); var runA = await costing.RunAsync(h.Approver, objA, march, 0, "Giá thành A", (await costing.PreviewAsync(h.Auditor, objA, march, 0)).Fingerprint);
        s.Db.ChangeTracker.Clear();
        var runB = await costing.RunAsync(h.Approver, objB, march, 0, "Giá thành B", (await costing.PreviewAsync(h.Auditor, objB, march, 0)).Fingerprint);
        Assert.Equal((1_200_000m, 400_000m), (runA.ActualCost, runB.ActualCost));
        Assert.Equal((0m, 0m, 0m, 1_600_000m), (await b.BalanceAsync("6274"), await b.BalanceAsync("1541"), await b.BalanceAsync("1542"), await b.BalanceAsync("155")));

        // Kết chuyển: chỉ phần quản lý 0,4 triệu vào kết quả; 627 đã chuyển hết nên không bị chuyển lần hai.
        Tick(); var close = await b.CloseAsync(3);
        var closeLines = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == close.Id select new { l.AccountId, l.Side, l.Amount }).ToListAsync();
        Assert.DoesNotContain(closeLines, l => l.AccountId == b.A["6274"] || l.AccountId == b.A["1541"]);
        Assert.Equal(400_000m, closeLines.Where(l => l.AccountId == b.A[b.Admin] && l.Side == Side.Credit).Sum(l => l.Amount));
        Assert.Equal((0m, 1_600_000m), (await b.BalanceAsync(b.Admin), await b.BalanceAsync("155")));
        Assert.All(await s.Assets.ReconcileAsync(h.Auditor, Mar31), r => Assert.Equal(0m, r.Difference));
        await LedgerInvariants.AssertAsync(s.Db);
        var done = await Board();
        Assert.All(new[] { "DEPRECIATION", "OVERHEAD", "PRODUCTION", "CLOSING", "REPORTS" }, c => Assert.Equal("Ok", done[c].Status));

        // Ghi thêm chi phí sản xuất chung sau khi đã chạy: bảng chỉ cảnh báo và chỉ ra bước phải chạy lại, không lập chứng từ nào.
        var vouchersBefore = await s.Db.Vouchers.CountAsync();
        Tick(); var late = await b.PostAsync(new(2026, 3, 20), b.D("6274", 100_000), b.C("331", 100_000, b.Supplier));
        var stale = await Board();
        Assert.Equal(("Stale", 1, late.Number), (stale["OVERHEAD"].Status, stale["OVERHEAD"].ChangedAfter, stale["OVERHEAD"].ChangedExample));
        Assert.Equal("Rerun", stale["PRODUCTION"].Status);
        Assert.Contains(stale["OVERHEAD"].Title, stale["PRODUCTION"].RerunBecause);
        Assert.Equal("Rerun", stale["REPORTS"].Status);
        Assert.NotEqual("Ok", stale["CLOSING"].Status);
        Assert.Equal("Ok", stale["DEPRECIATION"].Status);
        Assert.Equal(vouchersBefore + 1, await s.Db.Vouchers.CountAsync());

        // Khóa kỳ vẫn theo bảng kiểm: mục còn mở phải ghi lý do, khóa xong bảng phụ thuộc vẫn xem được và ghi kỳ đã khóa.
        var check = await checklist.ForPeriodAsync(h.Approver, march);
        await checklist.LockCheckedAsync(h.Approver, march, check.Items.Where(i => i.Severity == "Confirm").Select(i => new CloseConfirmation(i.Code, "Chạy lại ở kỳ sau theo quyết định thử")).ToList(), check.Fingerprint);
        var locked = await deps.BoardAsync(h.Auditor, march);
        Assert.Equal(PeriodStatus.Locked.ToString(), locked.PeriodStatus);
        Assert.Equal("Stale", locked.Steps.Single(x => x.Code == "OVERHEAD").Status);
    }
}
