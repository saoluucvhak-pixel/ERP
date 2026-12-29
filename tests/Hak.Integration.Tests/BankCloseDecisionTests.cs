using Hak.Application.Accounting;
using Hak.Application.Banking;
using Hak.Application.Reconciliation;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Quyết định 7 đến 10 (29/12/2026): thiếu sao kê là Cảnh báo và khóa kỳ chỉ cần lý do; gợi ý không cộng vào số lệch; đổi chứng từ thì phải xác nhận lại. Số liệu thử.</summary>
public class BankCloseDecisionTests
{
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static PeriodCloseChecklistService Check(Scope s, TestHost h) => new(s.Db, s.Stock, s.Settlement, s.Assets, s.Loans,
        new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock), s.Setup, new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock), s.Audit);
    private static Task<Guid> March(Scope s) => s.Db.AccountingPeriods.Where(p => p.PeriodNo == 3).Select(p => p.Id).SingleAsync();

    [Fact]
    public async Task StatementEndingMidPeriod_LeavesLaterPostingsAsWarning_AndChecklistAsksForAReason()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Vốn", [new(h.Acc["BANK"], Side.Debit, 9_000_000), new(h.Acc["EQUITY"], Side.Credit, 9_000_000)]));
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(3, 20), D(3, 20), "Chi sau ngày sao kê", [new(h.Acc["EXP"], Side.Debit, 400_000), new(h.Acc["BANK"], Side.Credit, 400_000)]));
        await s.BankRecon.ImportAsync(h.Approver, new StatementInput(h.Acc["BANK"], D(3, 1), D(3, 15), 0, 9_000_000, "sk.csv", "sk", [new StatementLineInput(D(3, 1), 9_000_000, "VON01", "Gop von")]));

        var cash = (await s.Reconciliation.RunAsync(h.Auditor, null, D(3, 1), D(3, 31))).Items.Single(i => i.Code == "CASH");
        var gap = Assert.Single(cash.Lines, l => l.Check == "Thiếu sao kê");
        Assert.Equal((ReconcileStatus.Warning, -400_000m), (gap.Status, gap.Right));
        Assert.Contains("15/03/2026", gap.Note);
        Assert.Equal(ReconcileStatus.Warning, cash.Status);
        Assert.Equal(0, cash.WrongCount);

        var check = Check(s, h);
        var march = await March(s);
        var list = await check.ForPeriodAsync(h.Approver, march);
        var missing = list.Items.Single(i => i.Code == "BANK_STATEMENT_MISSING");
        Assert.Equal(("Confirm", 1), (missing.Severity, missing.Count));
        Assert.Contains("TK BANK (sao kê đến 15/03/2026)", missing.Detail);
        Assert.True(list.CanLock);                                                       // không chặn
        var others = list.Items.Where(i => i.Severity == "Confirm" && i.Code != "BANK_STATEMENT_MISSING").Select(i => new CloseConfirmation(i.Code, "Đã xem")).ToList();
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => check.LockCheckedAsync(h.Approver, march, others, list.Fingerprint)));
        await check.LockCheckedAsync(h.Approver, march, [.. others, new CloseConfirmation("BANK_STATEMENT_MISSING", "Sao kê tháng 3 ngân hàng gửi sau")], list.Fingerprint);
    }

    [Fact]
    public async Task ReplacingOneDraftWithAnother_ChangesTheFingerprint_SoTheReasonMustBeGivenAgain()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var march = await March(s);
        var check = Check(s, h);
        var a = await s.Engine.CreateDraftAsync(h.Preparer, h.Sale(100, D(3, 5)));
        var before = await check.ForPeriodAsync(h.Approver, march);
        Assert.Equal(1, before.Items.Single(i => i.Code == "VOUCHERS_DRAFT").Count);
        await s.Engine.CancelAsync(h.Preparer, a.Id, "Lập nhầm");
        await s.Engine.CreateDraftAsync(h.Preparer, h.Sale(100, D(3, 5)));
        var after = await check.ForPeriodAsync(h.Approver, march);
        Assert.Equal(1, after.Items.Single(i => i.Code == "VOUCHERS_DRAFT").Count);       // cùng số lượng, cùng mô tả
        Assert.NotEqual(before.Fingerprint, after.Fingerprint);
        var confirm = before.Items.Where(i => i.Severity == "Confirm").Select(i => new CloseConfirmation(i.Code, "Đã xem")).ToList();
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => check.LockCheckedAsync(h.Approver, march, confirm, before.Fingerprint)));
    }
}
