using Hak.Application.Inventory;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

public partial class InventoryTests
{
    private static readonly CountMember[] Committee = [new("Nguyễn Văn A", "Trưởng phòng", "Trưởng ban"), new("Trần Thị B", "Thủ kho", "Ủy viên")];
    private static InventoryCountService Counts(Inv x) => new(x.S.Db, x.S.Stock, x.S.Audit, x.H.Clock);

    [Fact]
    public async Task InventoryCount_Confirm_FreezesTheBook_AndNeedsAnotherPerson()
    {
        using var x = await SetupAsync(); var svc = Counts(x);
        await ReceiveAsync(x, x.Avg, D(3, 1), 10, 1_000_000);
        InventoryCountInput Input(decimal counted, decimal damaged = 0, IReadOnlyList<CountMember>? members = null) => new(x.Avg, D(3, 31), [new(x.Dam, counted, damaged, "Hao hụt")], members ?? Committee);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateAsync(x.H.Preparer, Input(5, 6))));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => svc.CreateAsync(x.H.Auditor, Input(5))));
        var c = await svc.CreateAsync(x.H.Preparer, Input(9, 0, []));
        Assert.StartsWith("KKVT", c.Number);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.ConfirmAsync(x.H.Approver, c.Id, c.RowVersion)));   // chưa có ban kiểm kê
        c = await svc.UpdateAsync(x.H.Preparer, c.Id, c.RowVersion, Input(8.5m, 1));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => svc.ConfirmAsync(x.H.Approver, c.Id, 1)));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => svc.AdjustAsync(x.H.Preparer, c.Id, c.RowVersion, new())));
        var own = await svc.CreateAsync(x.H.Approver, Input(10));
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => svc.ConfirmAsync(x.H.Approver, own.Id, own.RowVersion)));
        await svc.ConfirmAsync(x.H.Approver, c.Id, c.RowVersion);

        // Phiếu ghi lùi ngày sau khi xác nhận không làm đổi số đã chốt; bản đã xác nhận không sửa được.
        await ReceiveAsync(x, x.Avg, D(3, 20), 5, 500_000);
        var line = Assert.Single((await svc.GetAsync(x.H.Auditor, c.Id)).Lines);
        Assert.Equal((10m, 1_000_000m, 8.5m, -1.5m, 1m, -150_000m), (line.BookQuantity, line.BookValue, line.CountedQuantity, line.Difference, line.DamagedQuantity, line.DifferenceValue));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => svc.UpdateAsync(x.H.Preparer, c.Id, 3, Input(10))));
        using var other = x.H.NewScope();
        (await other.Db.InventoryCountLines.SingleAsync(l => l.CountId == c.Id)).CountedQuantity = 10;
        await Assert.ThrowsAnyAsync<Exception>(() => other.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task InventoryCount_Adjust_MakesBothDocumentsOrNone_AndCanBeRedoneAfterCancelling()
    {
        using var x = await SetupAsync(); var svc = Counts(x);
        var more = (await x.S.Stock.CreateItemAsync(x.H.Admin, "VO", "Vỏ cây", "tấn", "INV")).Id;
        var fresh = (await x.S.Stock.CreateItemAsync(x.H.Admin, "MUN", "Mùn cưa", "tấn", "INV")).Id;
        await ReceiveAsync(x, x.Avg, D(3, 1), 10, 1_000_000);
        var r = await x.S.Stock.CreateDocumentAsync(x.H.Preparer, new StockDocumentInput(StockDocumentType.Receipt, x.Avg, D(3, 1), D(3, 1), "Nhập", [new StockLineInput(more, 3, 100_000, x.H.Acc["EXP"])]));
        await x.S.Stock.PostDocumentAsync(x.H.Approver, r.Id);
        var c = await svc.CreateAsync(x.H.Preparer, new(x.Avg, D(3, 31), [new(x.Dam, 9), new(more, 4), new(fresh, 1)], Committee));
        c = await svc.ConfirmAsync(x.H.Approver, c.Id, c.RowVersion);
        var before = await x.S.Db.StockDocuments.CountAsync();
        // Thiếu vai trò tài khoản, thiếu giá trị của mặt hàng chưa từng có trên sổ: không lập phiếu nào.
        Assert.Equal(ErrorCodes.RuleRoleUnmapped, await CodeOf(() => svc.AdjustAsync(x.H.Preparer, c.Id, c.RowVersion, new())));
        await x.S.Rules.SetRoleMappingAsync(x.H.Admin, InventoryCountService.ShortageRole, "EXP");
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.AdjustAsync(x.H.Preparer, c.Id, c.RowVersion, new(SurplusAccountId: x.H.Acc["REV"]))));
        Assert.Equal(before, await x.S.Db.StockDocuments.CountAsync());

        var input = new InventoryCountAdjustInput(SurplusAccountId: x.H.Acc["REV"], Lines: [new(fresh, 50_000)]);
        var docs = await svc.AdjustAsync(x.H.Preparer, c.Id, c.RowVersion, input);
        Assert.Equal([StockDocumentType.Receipt, StockDocumentType.Issue], docs.Select(d => d.Type));
        Assert.All(docs, d => Assert.Equal((StockDocumentStatus.Draft, (Guid?)c.Id), (d.Status, d.InventoryCountId)));
        var row = Assert.Single(await svc.ListAsync(x.H.Auditor));
        Assert.Equal((InventoryCountStatus.Adjusted, 2, 1, 2), (row.Status, row.Surplus, row.Shortage, row.Documents.Count));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => svc.AdjustAsync(x.H.Preparer, c.Id, row.RowVersion, input)));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => svc.CancelAsync(x.H.Preparer, c.Id, row.RowVersion, "Nhầm")));
        // Số lượng trên phiếu là kết quả kiểm kê nên không sửa riêng trên phiếu.
        Assert.Contains("biên bản kiểm kê", (await Assert.ThrowsAsync<DomainException>(() => x.S.Stock.UpdateDraftAsync(x.H.Preparer, docs[1].Id, docs[1].RowVersion, new StockDocumentInput(StockDocumentType.Issue, x.Avg, D(3, 31), D(3, 31), "x", [new StockLineInput(x.Dam, 2, CounterAccountId: x.H.Acc["EXP"])])))).Message);

        foreach (var d in docs) await x.S.Stock.CancelDocumentAsync(x.H.Preparer, d.Id, "Đổi tài khoản");
        docs = await svc.AdjustAsync(x.H.Preparer, c.Id, row.RowVersion, input);
        foreach (var d in docs) await x.S.Stock.PostDocumentAsync(x.H.Approver, d.Id);
        var stock = (await x.S.Stock.SummaryAsync(x.H.Auditor, D(3, 31), D(3, 31))).ToDictionary(s => s.ItemCode, s => (s.ClosingQty, s.ClosingValue));
        Assert.Equal((9m, 900_000m), stock["DAM"]);
        Assert.Equal((4m, 133_333m), stock["VO"]);      // hàng thừa theo đơn giá bình quân trên sổ: 100.000 / 3
        Assert.Equal((1m, 50_000m), stock["MUN"]);
        Assert.Equal(-83_333m, await Balance(x, "REV", D(3, 31)));
    }

    /// <summary>Hai biên bản cùng thấy một khoản thiếu, hoặc sổ đổi sau khi xác nhận: không được điều chỉnh hai lần hay theo số cũ.</summary>
    [Fact]
    public async Task InventoryCount_DoesNotAdjustTheSameDifferenceTwice_OrAgainstAChangedBook()
    {
        using var x = await SetupAsync(); var svc = Counts(x);
        await ReceiveAsync(x, x.Avg, D(3, 1), 10, 1_000_000);
        async Task<InventoryCount> Confirmed(DateOnly date, decimal counted)
        {
            var n = await svc.CreateAsync(x.H.Preparer, new(x.Avg, date, [new(x.Dam, counted)], Committee));
            return await svc.ConfirmAsync(x.H.Approver, n.Id, n.RowVersion);
        }
        var input = new InventoryCountAdjustInput(ShortageAccountId: x.H.Acc["EXP"]);
        async Task<decimal> Qty() => (await x.S.Stock.SummaryAsync(x.H.Auditor, D(3, 31), D(3, 31))).Single(s => s.ItemCode == "DAM").ClosingQty;
        var a = await Confirmed(D(3, 20), 9); var b = await Confirmed(D(3, 20), 9);
        var doc = Assert.Single(await svc.AdjustAsync(x.H.Preparer, a.Id, a.RowVersion, input));
        Assert.Contains(doc.Number, (await Assert.ThrowsAsync<DomainException>(() => svc.AdjustAsync(x.H.Preparer, b.Id, b.RowVersion, input))).Message);
        await x.S.Stock.PostDocumentAsync(x.H.Approver, doc.Id);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => svc.AdjustAsync(x.H.Preparer, b.Id, b.RowVersion, input)));
        await svc.CancelAsync(x.H.Preparer, b.Id, b.RowVersion, "Trùng biên bản");
        Assert.Equal(9m, await Qty());

        // Phiếu điều chỉnh ghi ngày sau ngày kiểm kê: biên bản khác của cùng khoảng vẫn không điều chỉnh lại.
        var c = await Confirmed(D(3, 21), 8); var d = await Confirmed(D(3, 22), 8);
        doc = Assert.Single(await svc.AdjustAsync(x.H.Preparer, c.Id, c.RowVersion, input with { Date = D(3, 25) }));
        await x.S.Stock.PostDocumentAsync(x.H.Approver, doc.Id);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => svc.AdjustAsync(x.H.Preparer, d.Id, d.RowVersion, input)));
        Assert.Equal(8m, await Qty());

        // Nhập ghi lùi ngày sau khi đã lập phiếu điều chỉnh nháp: phiếu nháp không còn đúng.
        var e = await Confirmed(D(3, 28), 7);
        doc = Assert.Single(await svc.AdjustAsync(x.H.Preparer, e.Id, e.RowVersion, input));
        await ReceiveAsync(x, x.Avg, D(3, 27), 5, 500_000);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => x.S.Stock.PostDocumentAsync(x.H.Approver, doc.Id)));
    }

    /// <summary>Hai biên bản cùng thấy một khoản thừa: điều chỉnh đúng một lần, tồn cuối 12 tấn, 1.200.000 đồng (theo đơn giá sổ 100.000).</summary>
    [Fact]
    public async Task InventoryCount_SurplusSeenByTwoCounts_IsAdjustedOnce()
    {
        using var x = await SetupAsync(); var svc = Counts(x);
        await ReceiveAsync(x, x.Avg, D(3, 1), 10, 1_000_000);
        async Task<InventoryCount> Confirmed(decimal counted)
        {
            var n = await svc.CreateAsync(x.H.Preparer, new(x.Avg, D(3, 20), [new(x.Dam, counted)], Committee));
            return await svc.ConfirmAsync(x.H.Approver, n.Id, n.RowVersion);
        }
        var input = new InventoryCountAdjustInput(SurplusAccountId: x.H.Acc["REV"]);
        var a = await Confirmed(12); var b = await Confirmed(12);
        var doc = Assert.Single(await svc.AdjustAsync(x.H.Preparer, a.Id, a.RowVersion, input));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => svc.AdjustAsync(x.H.Preparer, b.Id, b.RowVersion, input)));
        await x.S.Stock.PostDocumentAsync(x.H.Approver, doc.Id);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => svc.AdjustAsync(x.H.Preparer, b.Id, b.RowVersion, input)));
        var row = (await x.S.Stock.SummaryAsync(x.H.Auditor, D(3, 31), D(3, 31))).Single(s => s.ItemCode == "DAM");
        Assert.Equal((12m, 1_200_000m), (row.ClosingQty, row.ClosingValue));
        Assert.Equal(-200_000m, await Balance(x, "REV", D(3, 31)));
    }

    /// <summary>Số lượng sổ giữ nguyên nhưng giá trị sổ đổi sau khi xác nhận (đảo phiếu nhập rồi nhập lại giá khác): không định giá hàng thừa theo đơn giá cũ.</summary>
    [Fact]
    public async Task InventoryCount_BookValueChangedWithSameQuantity_DoesNotValueTheSurplusAtTheOldPrice()
    {
        using var x = await SetupAsync(); var svc = Counts(x);
        var r = await ReceiveAsync(x, x.Avg, D(3, 1), 10, 1_000_000);
        var c = await svc.CreateAsync(x.H.Preparer, new(x.Avg, D(3, 31), [new(x.Dam, 12)], Committee));
        c = await svc.ConfirmAsync(x.H.Approver, c.Id, c.RowVersion);
        await x.S.Stock.ReverseDocumentAsync(x.H.Approver, r.Id, D(3, 2), "Sai giá");
        await ReceiveAsync(x, x.Avg, D(3, 2), 10, 1_500_000);
        var input = new InventoryCountAdjustInput(SurplusAccountId: x.H.Acc["REV"]);
        var ex = await Assert.ThrowsAsync<DomainException>(() => svc.AdjustAsync(x.H.Preparer, c.Id, c.RowVersion, input));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, ex.Code);
        Assert.Contains("1.500.000", ex.Message);
        Assert.Equal(0, await x.S.Db.StockDocuments.CountAsync(d => d.InventoryCountId == c.Id));

        // Người dùng nhập giá trị hàng thừa thì lập được, theo đúng số đã nhập.
        var doc = Assert.Single(await svc.AdjustAsync(x.H.Preparer, c.Id, c.RowVersion, input with { Lines = [new(x.Dam, 300_000)] }));
        await x.S.Stock.PostDocumentAsync(x.H.Approver, doc.Id);
        var row = (await x.S.Stock.SummaryAsync(x.H.Auditor, D(3, 31), D(3, 31))).Single(s => s.ItemCode == "DAM");
        Assert.Equal((12m, 1_800_000m), (row.ClosingQty, row.ClosingValue));
    }

    /// <summary>Hai người lập phiếu điều chỉnh của hai biên bản cùng một khoản thiếu cùng lúc (hai kết nối): chỉ một người lập được.</summary>
    [Fact]
    public async Task InventoryCount_TwoSessionsAdjustingTheSameShortage_OnlyOneSucceeds()
    {
        using var x = await SetupAsync(); var svc = Counts(x);
        await ReceiveAsync(x, x.Avg, D(3, 1), 10, 1_000_000);
        var counts = new List<InventoryCount>();
        for (var i = 0; i < 2; i++)
        {
            var n = await svc.CreateAsync(x.H.Preparer, new(x.Avg, D(3, 20), [new(x.Dam, 9)], Committee));
            counts.Add(await svc.ConfirmAsync(x.H.Approver, n.Id, n.RowVersion));
        }
        var input = new InventoryCountAdjustInput(ShortageAccountId: x.H.Acc["EXP"]);
        using var s1 = x.H.NewScope();
        using var s2 = x.H.NewScope();
        InventoryCountService In(Scope s) => new(s.Db, s.Stock, s.Audit, x.H.Clock);
        var (ok, failed) = await ConcurrencyTests.RaceAsync(() => In(s1).AdjustAsync(x.H.Preparer, counts[0].Id, counts[0].RowVersion, input), () => In(s2).AdjustAsync(x.H.Preparer, counts[1].Id, counts[1].RowVersion, input));
        Assert.Equal(1, ok);
        Assert.IsType<DomainException>(Assert.Single(failed));
        using var check = x.H.NewScope();
        var doc = await check.Db.StockDocuments.AsNoTracking().SingleAsync(d => d.InventoryCountId != null);
        await check.Stock.PostDocumentAsync(x.H.Approver, doc.Id);
        Assert.Equal(9m, (await check.Stock.SummaryAsync(x.H.Auditor, D(3, 31), D(3, 31))).Single(s => s.ItemCode == "DAM").ClosingQty);
    }

    [Fact]
    public async Task InventoryCount_MatchingTheBook_NeedsNoDocuments()
    {
        using var x = await SetupAsync(); var svc = Counts(x);
        await ReceiveAsync(x, x.Avg, D(3, 1), 10, 1_000_000);
        var c = await svc.CreateAsync(x.H.Preparer, new(x.Avg, D(3, 31), [new(x.Dam, 10)], Committee));
        c = await svc.ConfirmAsync(x.H.Approver, c.Id, c.RowVersion);
        Assert.Equal(ErrorCodes.VoucherNoLines, await CodeOf(() => svc.AdjustAsync(x.H.Preparer, c.Id, c.RowVersion, new())));
        await svc.CancelAsync(x.H.Preparer, c.Id, c.RowVersion, "Đếm lại");
        Assert.Equal(InventoryCountStatus.Cancelled, Assert.Single(await svc.ListAsync(x.H.Auditor)).Status);
    }

    /// <summary>R14: số đếm 12 → 14 → 10 trên tồn 10. Giá trị thừa gửi kèm dòng khớp sổ (màn cũ) không hiện, không in, không lập phiếu; dòng thừa thật lập phiếu nhập đúng giá trị đã nhập.</summary>
    [Fact]
    public async Task InventoryCount_SurplusValueOnALineThatIsNotOver_IsIgnored_AndARealSurplusUsesTheTypedValue()
    {
        using var x = await SetupAsync(); var svc = Counts(x);
        await ReceiveAsync(x, x.Avg, D(3, 1), 10, 1_000_000);
        var c = await svc.CreateAsync(x.H.Preparer, new(x.Avg, D(3, 31), [new(x.Dam, 10, SurplusValue: 200_000)], Committee));
        Assert.Null(Assert.Single((await svc.GetAsync(x.H.Auditor, c.Id)).Lines).SurplusValue);
        c = await svc.ConfirmAsync(x.H.Approver, c.Id, c.RowVersion);
        var line = Assert.Single((await svc.GetAsync(x.H.Auditor, c.Id)).Lines);
        Assert.Equal((0m, (decimal?)0m, (decimal?)null), (line.Difference, line.DifferenceValue, line.SurplusValue));
        Assert.Equal(ErrorCodes.VoucherNoLines, await CodeOf(() => svc.AdjustAsync(x.H.Preparer, c.Id, c.RowVersion, new())));
        await svc.CancelAsync(x.H.Preparer, c.Id, c.RowVersion, "Đếm lại");

        await x.S.Rules.SetRoleMappingAsync(x.H.Admin, InventoryCountService.SurplusRole, "REV");
        var over = await svc.CreateAsync(x.H.Preparer, new(x.Avg, D(3, 31), [new(x.Dam, 14, SurplusValue: 400_000)], Committee));
        over = await svc.ConfirmAsync(x.H.Approver, over.Id, over.RowVersion);
        Assert.Equal((4m, (decimal?)400_000m), (Assert.Single((await svc.GetAsync(x.H.Auditor, over.Id)).Lines).Difference, Assert.Single((await svc.GetAsync(x.H.Auditor, over.Id)).Lines).SurplusValue));
        var doc = Assert.Single(await svc.AdjustAsync(x.H.Preparer, over.Id, over.RowVersion, new()));
        await x.S.Stock.PostDocumentAsync(x.H.Approver, doc.Id);
        var stock = (await x.S.Stock.SummaryAsync(x.H.Auditor, D(3, 31), D(3, 31))).Single(s => s.ItemCode == "DAM");
        Assert.Equal((14m, 1_400_000m), (stock.ClosingQty, stock.ClosingValue));
        Assert.Equal(-400_000m, await Balance(x, "REV", D(3, 31)));
    }
}
