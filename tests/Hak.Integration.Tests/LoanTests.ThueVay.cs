using Hak.Application.Accounting;
using Hak.Application.Books;
using Hak.Domain.Books;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// T10 (sửa lỗi 31/12/2026): công trình đã bàn giao hết thành tài sản thì trích lãi không vốn hóa thêm vào 241 sau ngày bàn giao; còn ngày đủ điều kiện trước ngày bàn giao mà công trình
/// đã bàn giao thì chặn, nêu cách xử lý. Cách xét "bàn giao hết" cùng cách tính chi phí còn lại của công trình như khi kiểm bàn giao (RequireCoveredAsync).
/// </summary>
public partial class LoanTests
{
    /// <summary>Công trình NX: xây lắp 100 triệu ngày 10/01 trên TK 2412; khế ước 2 tỷ, 10%/năm từ 01/01 vốn hóa 100% vào NX; trích lãi tháng 1: 16.986.301 vào 2412.</summary>
    private static async Task<(Guid Project, Guid Loan)> BuildingAsync(TestHost h, Scope s)
    {
        h.Acc["241"] = (await s.Setup.CreateAccountAsync(h.Admin, "241", "Xây dựng cơ bản dở dang (thử)", null, false)).Id;
        h.Acc["2412"] = (await s.Setup.CreateAccountAsync(h.Admin, "2412", "Xây dựng cơ bản (thử)", "241")).Id;
        h.Acc["2111"] = (await s.Setup.CreateAccountAsync(h.Admin, "2111", "Nhà cửa, vật kiến trúc (thử)", null, true)).Id;
        var project = await s.Construction.SaveProjectAsync(h.Preparer, null, new ConstructionProjectInput("NX", "Nhà xưởng"));
        var d = new DateOnly(2026, 1, 10);
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, d, d, "Chi phí xây lắp", [new(h.Acc["2412"], Side.Debit, 100_000_000), new(h.Acc["BANK"], Side.Credit, 100_000_000)]));
        var cost = (await s.Construction.CostLinesAsync(h.Auditor, d, d, true)).Single(l => l.Amount == 100_000_000);
        await s.Construction.ClassifyAsync(h.Preparer, cost.JournalLineId, [new ConstructionPart(project, ConstructionCostKind.Building, 100_000_000)]);
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 1, 1), 2_000_000_000, drawdown: true)]);
        await s.Loans.SetTermsAsync(h.Preparer, loan.Id, false, new(project, h.Acc["2412"], 100));
        await s.Loans.AccrueAsync(h.Preparer, await PeriodAsync(h, s, 1));
        Assert.Equal(116_986_301m, await BalanceAsync(s, h.Acc["2412"]));
        return (project, loan.Id);
    }

    /// <summary>Lập và ghi sổ biên bản bàn giao một tài sản từ các phần chi phí đã nêu.</summary>
    private static async Task HandOverAsync(TestHost h, Scope s, Guid project, DateOnly date, params HandoverPart[] parts)
    {
        var input = new HandoverInput(date, "Toàn bộ", null, [new HandoverAssetInput("Nhà xưởng", h.Acc["2111"], parts)]);
        var preview = await s.Handovers.PreviewAsync(h.Preparer, project, input);
        Assert.Empty(preview.Problems);
        var made = await s.Handovers.GenerateAsync(h.Preparer, project, input with { Fingerprint = preview.Fingerprint });
        await s.Engine.SubmitAsync(h.Preparer, made.VoucherId); await s.Engine.ApproveAsync(h.Approver, made.VoucherId); await s.Engine.PostAsync(h.Approver, made.VoucherId);
    }

    [Fact]
    public async Task Capitalization_StopsAfterTheProjectIsFullyHandedOver()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var (project, _) = await BuildingAsync(h, s);
        await HandOverAsync(h, s, project, new(2026, 1, 31), new(ConstructionCostKind.Building, 100_000_000), new(ConstructionCostKind.Other, 16_986_301));
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["2412"]));

        // Tháng 2 sau ngày bàn giao hết: lãi 15.342.466 vào chi phí, 241 không còn dư.
        var feb = await s.Loans.AccrueAsync(h.Preparer, await PeriodAsync(h, s, 2));
        var entry = await s.Db.LoanInterestEntries.SingleAsync(e => e.RunId == feb.Id);
        Assert.Equal((15_342_466m, 0m), (entry.Amount, entry.CapitalizedAmount));
        Assert.Equal((0m, 15_342_466m), (await BalanceAsync(s, h.Acc["2412"]), await BalanceAsync(s, h.Acc["INT_EXP"])));
        Assert.Equal(0m, (await s.Construction.BookAsync(h.Auditor, project, new(2026, 2, 1), new(2026, 2, 28))).Period.Total);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task Capitalization_IsBlocked_WhenDaysBeforeAFullHandoverAreAccruedAfterIt_AndContinuesForAPartialHandover()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var (project, loan) = await BuildingAsync(h, s);

        // Bàn giao một phần (chỉ phần xây lắp): công trình còn dở dang, tháng 2 vẫn vốn hóa trọn tháng.
        await HandOverAsync(h, s, project, new(2026, 2, 5), new HandoverPart(ConstructionCostKind.Building, 100_000_000));
        var feb = await s.Loans.AccrueAsync(h.Preparer, await PeriodAsync(h, s, 2));
        Assert.Equal(15_342_466m, (await s.Db.LoanInterestEntries.SingleAsync(e => e.RunId == feb.Id)).CapitalizedAmount);

        // Bàn giao nốt ngày 14/03 trước khi trích lãi tháng 3: 01–14/03 còn đủ điều kiện mà công trình đã thành tài sản thì chặn, không ghi treo vào 241.
        await HandOverAsync(h, s, project, new(2026, 3, 14), new HandoverPart(ConstructionCostKind.Other, 16_986_301 + 15_342_466));
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["2412"]));
        var march = await PeriodAsync(h, s, 3);
        var ex = await Assert.ThrowsAsync<DomainException>(() => s.Loans.AccrueAsync(h.Preparer, march));
        Assert.Equal(ErrorCodes.InvalidStateTransition, ex.Code);
        Assert.Contains("đã bàn giao hết", ex.Message);
        s.Db.ChangeTracker.Clear();

        // Người dùng chọn đưa phần lãi này vào chi phí: khai vốn hóa đến 28/02 rồi trích lại.
        var terms = await s.Loans.TermsAsync(h.Auditor, loan);
        await s.Loans.SetTermsAsync(h.Preparer, loan, false, new(project, h.Acc["2412"], 100, To: new(2026, 2, 28)), terms.RowVersion);
        var run = await s.Loans.AccrueAsync(h.Preparer, march);
        Assert.Equal(0m, (await s.Db.LoanInterestEntries.SingleAsync(e => e.RunId == run.Id)).CapitalizedAmount);
        Assert.Equal(0m, await BalanceAsync(s, h.Acc["2412"]));
        await LedgerInvariants.AssertAsync(s.Db);
    }
}
