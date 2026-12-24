using Hak.Application.Accounting;
using Hak.Application.Cycles;
using Hak.Application.Reports;
using Hak.Application.Setup;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>V13.3 RS01–RS03 (CK19–CK21): góc nhìn niên độ / năm dương lịch, chỉ tiêu lỗi và tháng thiếu mẫu trên màn Tổng quan.</summary>
public class OverviewBasisTests
{
    private static DashboardOverviewService Overview(Scope s) => new(s.Db, s.Reports, s.Ledger, s.Stock, new SalesReportService(s.Db, s.Settlement));

    /// <summary>Đủ mọi mã số B02 mà Tổng quan cần; chỉ doanh thu và giá vốn có công thức lấy từ sổ.</summary>
    private static ReportDefinitionInput B02(string code, string cost = "NET_D(EXP)") => new(code, "Kết quả (mẫu thử)", "Kiểm thử", null,
    [
        new("10", "Doanh thu thuần", "NET_C(REV)"), new("11", "Giá vốn", cost),
        .. (code == "B02-DN" ? new[] { "21", "22", "23", "25", "26", "31", "32", "51", "52" } : ["21", "22", "24", "31", "32", "51"]).Select(c => new ReportLineInput(c, $"Mã {c}", "0")),
    ], []);

    private static VoucherInput Two(TestHost h, DateOnly date, string debit, string credit, decimal amount)
        => new(VoucherTypes.General, date, date, "Thử", [new VoucherLineInput(h.Acc[debit], Side.Debit, amount), new VoucherLineInput(h.Acc[credit], Side.Credit, amount)]);

    [Fact]
    public async Task FiscalYearFromApril_And_CalendarYear_AreTwoLabelledViews()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await s.Setup.CreateFiscalYearAsync(h.Admin, "FYL", new(2027, 4, 1), new(2028, 3, 31));
        await s.Reports.SaveDraftAsync(h.Preparer, B02("B02-DN"));
        foreach (var (date, amount) in new[] { (new DateOnly(2027, 4, 15), 100m), (new(2028, 1, 10), 20m), (new(2028, 2, 5), 30m) }) await h.PostedAsync(s, Two(h, date, "CASH", "REV", amount));

        var asOf = new DateOnly(2028, 2, 28);
        var fiscal = await Overview(s).OverviewAsync(h.Auditor, asOf);
        Assert.Equal((OverviewBasis.Fiscal, new DateOnly(2027, 4, 1), (decimal?)150m, true), (fiscal.Basis, fiscal.From, fiscal.Totals.NetSales.Total, fiscal.IncomeComplete));
        Assert.Equal(11, fiscal.Income.Count);
        Assert.Equal(((2027, 4), (2028, 2)), ((fiscal.Income[0].Year, fiscal.Income[0].Month), (fiscal.Income[^1].Year, fiscal.Income[^1].Month)));
        Assert.Equal(asOf, fiscal.Income[^1].To);
        Assert.Equal((150m, 150m), (fiscal.CashFlow.Sum(c => c.Inflow), fiscal.CashFlow[^1].Closing));
        Assert.Equal(0m, fiscal.Income[1].NetSales);     // tháng 5 hợp lệ, không phát sinh

        var calendar = await Overview(s).OverviewAsync(h.Auditor, asOf, OverviewBasis.Calendar);
        Assert.Equal((new DateOnly(2028, 1, 1), new DateOnly(2027, 4, 1), (decimal?)50m), (calendar.From, calendar.FiscalStart, calendar.Totals.NetSales.Total));
        Assert.Equal((50m, 150m), (calendar.CashFlow.Sum(c => c.Inflow), calendar.CashFlow[^1].Closing));   // số dư cuối giống nhau
        // Báo cáo B02 mở từ Tổng quan với đúng khoảng ngày cho cùng số.
        foreach (var o in new[] { fiscal, calendar })
            Assert.Equal(o.Totals.NetSales.Total, (await s.Reports.RunAsync(h.Auditor, o.IncomeDefinitionId!.Value, o.From, o.AsOf)).Lines.Single(l => l.Code == "10").Value);
    }

    [Fact]
    public async Task FailedCostLine_LeavesDependentFiguresEmpty_WhileARealZeroIsAZero()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await h.PostedAsync(s, Two(h, new(2026, 1, 10), "CASH", "REV", 100));
        await s.Reports.SaveDraftAsync(h.Preparer, B02("B02-DN"));
        var ok = await Overview(s).OverviewAsync(h.Auditor, new(2026, 1, 31));
        Assert.Equal(((decimal?)100m, (decimal?)0m, (decimal?)100m), (ok.Totals.GrossProfit.Total, ok.Totals.Cost.Total, ok.Totals.Profit.Total));

        // Bút toán nhiều Nợ nhiều Có: MOV_D theo đối ứng không ghép được nên chỉ tiêu giá vốn báo lỗi.
        await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, new(2026, 1, 20), new(2026, 1, 20), "Nhiều Nợ nhiều Có",
        [
            new(h.Acc["EXP"], Side.Debit, 5), new(h.Acc["BANK"], Side.Debit, 5), new(h.Acc["CASH"], Side.Credit, 6), new(h.Acc["EQUITY"], Side.Credit, 4),
        ]));
        await s.Reports.SaveDraftAsync(h.Preparer, B02("B02-DN", "MOV_D(EXP ; CASH)"));
        var bad = await Overview(s).OverviewAsync(h.Auditor, new(2026, 1, 31));
        Assert.Equal((IncomeMonthState.Incomplete, false), (bad.Income[0].State, bad.IncomeComplete));
        Assert.Equal(["11"], bad.IncomeMissingLines);
        Assert.Equal(((decimal?)100m, (decimal?)null, (decimal?)null, (decimal?)null), (bad.Totals.NetSales.Total, bad.Totals.GrossProfit.Total, bad.Totals.Cost.Total, bad.Totals.Profit.Total));
        Assert.Null(bad.CostBreakdown.Single(c => c.Name == "Giá vốn hàng bán").Amount.Total);
    }

    /// <summary>Tháng giữa thuộc chế độ chưa nạp mẫu: ba niên độ một tháng, niên độ giữa gán TT133 trực tiếp trong CSDL thử (công ty thật không có niên độ ngắn như vậy).</summary>
    [Fact]
    public async Task MonthWithoutTemplate_StaysInTheList_AndBlocksTheTotal_UntilTheTemplateIsLoaded()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var v133 = (await s.Setup.CreateRegimeVersionAsync(h.AdminId, "TT133", "Doanh nghiệp nhỏ và vừa", "2016", new(2017, 1, 1), null, [new LegalSourceInput("FINANCIAL_STATEMENTS", "133/2016/TT-BTC", null, null, null)])).Id;
        for (var m = 1; m <= 3; m++) await s.Setup.CreateFiscalYearAsync(h.Admin, $"N{m}", new(2027, m, 1), new DateOnly(2027, m, 1).AddMonths(1).AddDays(-1));
        await s.Db.FiscalYears.Where(f => f.CompanyId == h.CompanyId && f.Code == "N2").ExecuteUpdateAsync(u => u.SetProperty(f => f.RegimeVersionId, v133));
        await s.Reports.SaveDraftAsync(h.Preparer, B02("B02-DN"));
        foreach (var (m, amount) in new[] { (1, 40m), (2, 20m), (3, 60m) }) await h.PostedAsync(s, Two(h, new(2027, m, 10), "CASH", "REV", amount));

        var gap = await Overview(s).OverviewAsync(h.Auditor, new(2027, 3, 31), OverviewBasis.Calendar);
        Assert.Equal([(1, (decimal?)40m), (2, null), (3, 60m)], gap.Income.Select(i => (i.Month, i.NetSales)));
        Assert.Equal((IncomeMonthState.NoTemplate, "B02-DNN"), (gap.Income[1].State, gap.Income[1].Form));
        Assert.Equal((null, 100m), (gap.Totals.NetSales.Total, gap.Totals.NetSales.Known));
        Assert.Equal(["02/2027"], gap.Totals.NetSales.Excluded);
        Assert.True(gap.HasIncomeTemplate);
        Assert.False(gap.IncomeComplete);

        await s.Reports.SaveDraftAsync(h.Preparer, B02("B02-DNN"));
        var full = await Overview(s).OverviewAsync(h.Auditor, new(2027, 3, 31), OverviewBasis.Calendar);
        Assert.Equal(((decimal?)120m, true), (full.Totals.NetSales.Total, full.IncomeComplete));
        Assert.Empty(full.Totals.NetSales.Excluded);
    }

    [Fact]
    public async Task Analysis_ComparesWithPreviousPeriod_SamePeriodLastYear_OrFiscalYearStart()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await s.Setup.CreateFiscalYearAsync(h.Admin, "2027", new(2027, 1, 1), new(2027, 12, 31));
        await s.Reports.SaveDraftAsync(h.Preparer, B02("B02-DN") with { Lines = [.. B02("B02-DN").Lines, new("20", "Lãi gộp", "LINE(10) - LINE(11)")] });
        await s.Reports.SaveDraftAsync(h.Preparer, new("B01-DN", "Tình hình (mẫu thử)", "Kiểm thử", null, [new("280", "Tổng tài sản", "BAL_D(CASH)"), new("300", "Nợ", "0"), new("400", "Vốn", "BAL_C(REV) - BAL_D(EXP)")], []));
        foreach (var (date, sale, cost) in new[] { (new DateOnly(2026, 2, 10), 100m, 20m), (new(2027, 1, 10), 100m, 50m), (new(2027, 2, 10), 100m, 60m) })
        { await h.PostedAsync(s, Two(h, date, "CASH", "REV", sale)); await h.PostedAsync(s, Two(h, date, "EXP", "CASH", cost)); }
        async Task<(FinancialAnalysis A, decimal? Gross, decimal? Debt)> RunAsync(AnalysisCompare c)
        {
            var a = await new FinancialAnalysisService(s.Reports).AnalyseAsync(h.Auditor, new(2027, 2, 1), new(2027, 2, 28), c);
            decimal? P(string name) => a.Ratios.Single(r => r.Name == name).Previous;
            return (a, P("Tỷ suất lợi nhuận gộp trên doanh thu"), P("Hệ số nợ"));
        }
        var previous = await RunAsync(AnalysisCompare.PreviousPeriod);
        Assert.Equal((new DateOnly(2027, 1, 1), (decimal?)50m), (previous.A.PreviousFrom, previous.Gross));
        var last = await RunAsync(AnalysisCompare.SamePeriodLastYear);
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), (decimal?)80m), (last.A.PreviousFrom, last.A.PreviousTo, last.Gross));
        var start = await RunAsync(AnalysisCompare.FiscalYearStart);
        Assert.Equal((new DateOnly(2026, 12, 31), (decimal?)null, (decimal?)0m), (start.A.PreviousTo, start.Gross, start.Debt));   // chỉ so số thời điểm, không bịa số phát sinh
        Assert.Equal((new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28)), FinancialAnalysisService.LastYear(new(2028, 2, 1), new(2028, 2, 29)));
        Assert.Equal((new DateOnly(2028, 2, 1), new DateOnly(2028, 2, 29)), FinancialAnalysisService.LastYear(new(2029, 2, 1), new(2029, 2, 28)));
    }
}
