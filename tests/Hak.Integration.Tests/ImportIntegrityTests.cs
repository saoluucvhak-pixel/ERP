using Hak.Application.Setup;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP-10 đợt B: nhập chứng từ không lấy giá trị đầu tiên khi các dòng cùng khóa mâu thuẫn, không bỏ ngầm nguyên tệ; quy tắc nguyên tệ chung với nhập số dư.</summary>
public class ImportIntegrityTests
{
    // Hai cặp dòng cùng mã SAME, cân Nợ Có từng cặp. Mỗi biến thể chỉ đổi đúng một trường so với bản gốc.
    private static VoucherImportRow[] Rows(string secondNumber = "PC02", string? firstForeign = null, string? firstCurrency = null) =>
    [
        new(2, "SAME", "2026-01-05", "PC01", "First", "EXP", Debit: "100000", Currency: firstCurrency, ForeignAmount: firstForeign),
        new(3, "SAME", "2026-01-05", "PC01", null, "EQUITY", Credit: "100000"),
        new(4, "SAME", "2026-01-05", secondNumber, "Second", "EXP", Debit: "200000"),
        new(5, "SAME", "2026-01-05", null, null, "EQUITY", Credit: "200000"),
    ];

    private static string Text(ImportResult r) => string.Join(" | ", r.Issues.Select(i => $"{i.Line} {i.Field}: {i.Message}"));

    [Fact]
    public async Task TwoSourceNumbers_UnderOneKey_StopTheGroup_NamingTheLines()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var r = await s.CatalogImport.ImportVouchersAsync(h.Preparer, Rows(), true);
        Assert.False(r.Committed);
        var issue = Assert.Single(r.Issues);
        Assert.Equal((4, "Số chứng từ gốc"), (issue.Line, issue.Field));
        Assert.Contains("PC01 (dòng 2, 3)", issue.Message); Assert.Contains("PC02 (dòng 4)", issue.Message);
        Assert.Equal(0, await s.Db.Vouchers.CountAsync(v => v.SourceSystem == CatalogImportService.ImportSource));
    }

    [Fact]
    public async Task SameNumber_BlankOnLaterLines_Imports_AndEachLineKeepsItsOwnDescription()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var r = await s.CatalogImport.ImportVouchersAsync(h.Preparer, Rows(secondNumber: "PC01"), true);
        Assert.True(r.Committed, Text(r));
        Assert.Contains(r.Notes, n => n.Contains("SAME") && n.Contains("2 diễn giải"));
        var v = await s.Db.Vouchers.AsNoTracking().Include(x => x.Lines).SingleAsync(x => x.SourceId == "SAME");
        Assert.Equal("[PC01] First", v.Description);
        Assert.Equal([null, null, "Second", null], v.Lines.OrderBy(l => l.LineNo).Select(l => l.Description == v.Description ? null : l.Description));
    }

    [Fact]
    public async Task ForeignAmount_WithoutCurrency_IsAnError_NotDropped()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var r = await s.CatalogImport.ImportVouchersAsync(h.Preparer, Rows(secondNumber: "PC01", firstForeign: "4"), true);
        Assert.False(r.Committed);
        Assert.Equal((2, "Loại tiền", "Có số nguyên tệ nhưng thiếu mã loại tiền."), (r.Issues.Single().Line, r.Issues.Single().Field, r.Issues.Single().Message));
        var functional = await s.CatalogImport.ImportVouchersAsync(h.Preparer, Rows(secondNumber: "PC01", firstForeign: "4", firstCurrency: "VND"), false);
        Assert.Contains("tiền hạch toán", Assert.Single(functional.Issues).Message);
    }

    [Fact]
    public async Task ForeignAmount_WithUsd_IsKept_WithItsExactRate_AndCurrencyDecimalsAreChecked()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var r = await s.CatalogImport.ImportVouchersAsync(h.Preparer, Rows(secondNumber: "PC01", firstForeign: "4", firstCurrency: "USD"), true);
        Assert.True(r.Committed, Text(r));
        var line = (await s.Db.Vouchers.AsNoTracking().Include(x => x.Lines).SingleAsync(x => x.SourceId == "SAME")).Lines.Single(l => l.ForeignAmount != null);
        Assert.Equal(("USD", 4m, 25_000m, 100_000m), (line.ForeignCurrency, line.ForeignAmount!.Value, line.ExchangeRate!.Value, line.Amount));
        var tooFine = await s.CatalogImport.ImportVouchersAsync(h.Preparer, Rows(secondNumber: "PC01", firstForeign: "4.0001", firstCurrency: "USD") is var x ? x.Select(r2 => r2 with { Key = "SAME2" }).ToArray() : [], false);
        Assert.True(tooFine.Issues.Count == 1 && tooFine.Issues[0].Message.Contains("chữ số thập phân"), string.Join(" | ", tooFine.Issues.Select(i => $"{i.Line} {i.Field}: {i.Message}")));
    }

    [Fact]
    public async Task Combined_NumberAndForeignConflicts_AreBothReported_AndNothingIsSaved()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var r = await s.CatalogImport.ImportVouchersAsync(h.Preparer, Rows(firstForeign: "4"), true);
        Assert.False(r.Committed);
        Assert.Equal(["2 Loại tiền", "4 Số chứng từ gốc"], r.Issues.Select(i => $"{i.Line} {i.Field}").Order());
        Assert.Equal(0, await s.Db.Vouchers.CountAsync());
    }

    [Fact]
    public async Task OpeningBalances_UseTheSameForeignRule()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        OpeningImportRow[] rows = [new(2, "BANK", Debit: "100000", ForeignAmount: "4"), new(3, "EQUITY", Credit: "100000")];
        var r = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, new(2026, 1, 1), null, rows, commit: false);
        Assert.Equal("Có số nguyên tệ nhưng thiếu mã loại tiền.", Assert.Single(r.Issues).Message);
        var usd = await s.CatalogImport.ImportOpeningBalancesAsync(h.Preparer, new(2026, 1, 1), null, [rows[0] with { Currency = "USD" }, rows[1]], commit: false);
        Assert.Empty(usd.Issues);
    }

    [Fact]
    public async Task Erp10_CostCenterColumn_GoesOntoTheLine_UnknownOrInactiveCodeIsAnIssue()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var centers = new Hak.Application.Management.CostCenterService(s.Db, s.Audit, h.Clock);
        var x1 = (await centers.SaveAsync(h.Admin, null, new("X1", "Xưởng 1"))).Id;
        VoucherImportRow[] rows(string? code) => [new(2, "BP1", "2026-01-05", "PC01", "Chi xưởng", "EXP", Debit: "100000", CostCenterCode: code), new(3, "BP1", "2026-01-05", null, null, "EQUITY", Credit: "100000")];

        var bad = await s.CatalogImport.ImportVouchersAsync(h.Preparer, rows("X9"), false);
        Assert.Equal((2, "Mã bộ phận"), (Assert.Single(bad.Issues).Line, bad.Issues[0].Field));

        var ok = await s.CatalogImport.ImportVouchersAsync(h.Preparer, rows(" x1 "), true);
        Assert.True(ok.Committed, Text(ok));
        var id = await s.Db.Vouchers.Where(v => v.SourceId == "BP1").Select(v => v.Id).SingleAsync();
        var lines = await s.Db.VoucherLines.AsNoTracking().Where(l => l.VoucherId == id).ToListAsync();
        Assert.Equal([x1, null], lines.OrderBy(l => l.LineNo).Select(l => l.CostCenterId));
    }
}
