using Hak.Application.Loans;
using Hak.Application.Setup;
using Hak.Application.Tax;
using Hak.Application.Trade;

namespace Hak.Integration.Tests;

/// <summary>Rà soát ERP 26, nhóm 3: khoản vay trình bày cùng một cách ở trung tâm đối chiếu và bảng kiểm đóng kỳ (gốc, điều chỉnh tỷ giá, sau điều chỉnh, sổ cái, chênh).</summary>
public partial class LoanTests
{
    [Fact]
    public void Review26_LoanDescription_PrincipalPlusRevaluation_AgainstTheLedger_Difference3Not8()
    {
        var row = new LoanReconcileRow(Guid.Empty, "341", Guid.Empty, "VCB", 108, 100, 5, 108 - 100 - 5);
        Assert.Equal(105m, row.AdjustedRegister);
        Assert.Equal("TK 341, VCB: dư nợ gốc trên khế ước 100, điều chỉnh tỷ giá 5, sau điều chỉnh 105, sổ cái 108, chênh 3", row.Describe());
        Assert.Equal("TK 341, VCB: dư nợ gốc trên khế ước 100, sổ cái 108, chênh 8", (row with { RevaluationAdjustments = 0, Difference = 8 }).Describe());
    }

    [Fact]
    public async Task Review26_UnlinkedDrawdown_SameWordsAndAmount_InTheCenterAndThePeriodCloseChecklist()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var loan = await s.Loans.CreateAsync(h.Preparer, Vnd(h));
        await s.Loans.ActivateAsync(h.Approver, loan.Id);
        await s.Loans.LinkAsync(h.Preparer, loan.Id, [await MoveAsync(h, s, new(2026, 2, 10), 300_000_000, drawdown: true)]);
        await MoveAsync(h, s, new(2026, 2, 20), 100_000_000, drawdown: true);                      // chưa gắn khế ước: sổ cái cao hơn khế ước 100 triệu

        var row = Assert.Single(await s.Loans.ReconcileAsync(h.Auditor, new(2026, 2, 28)));
        var line = Assert.Single((await s.Reconciliation.RunAsync(h.Auditor, null, new(2026, 2, 1), new(2026, 2, 28))).Items.Single(i => i.Code == "LOANS").Lines,
            l => l.Check == "Khế ước vay và sổ cái");
        Assert.Equal((300_000_000m, 400_000_000m, -100_000_000m), (line.Left, line.Right, line.Difference));
        Assert.StartsWith(row.Describe(), line.Note);

        var check = new PeriodCloseChecklistService(s.Db, s.Stock, s.Settlement, s.Assets, s.Loans, new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock), s.Setup, new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock), s.Audit);
        var gl = (await check.ForPeriodAsync(h.Approver, await PeriodAsync(h, s, 2))).Items.Single(i => i.Code == "LOAN_GL");
        Assert.Equal(("Blocking", 100_000_000m), (gl.Severity, gl.Amount));
        Assert.Equal(row.Describe(), gl.Detail);
    }
}
