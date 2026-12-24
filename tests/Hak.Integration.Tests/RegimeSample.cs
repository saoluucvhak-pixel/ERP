using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Reports;
using Hak.Application.Setup;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Bộ số liệu mẫu dùng chung cho hai chế độ (prompt V13 mục 16.1): cùng nghiệp vụ, hai công ty thử, mỗi công ty một hệ thống tài khoản. Đơn vị: triệu đồng.
/// </summary>
internal sealed class RegimeSample(TestHost h, Scope s, string directory, IReadOnlyDictionary<string, string> codes)
{
    /// <summary>Vai trò trong bộ số liệu → mã tài khoản theo TT133.</summary>
    public static readonly IReadOnlyDictionary<string, string> Tt133 = new Dictionary<string, string>
    {
        ["bank"] = "1121", ["capital"] = "4111", ["goods"] = "156", ["vatIn"] = "1331", ["vatOut"] = "33311", ["revenue"] = "5111", ["cogs"] = "632",
        ["selling"] = "6421", ["admin"] = "6422", ["cit"] = "821", ["citPayable"] = "3334", ["result"] = "911", ["profit"] = "4212", ["profitPrior"] = "4211",
    };

    /// <summary>Vai trò trong bộ số liệu → mã tài khoản theo TT99.</summary>
    public static readonly IReadOnlyDictionary<string, string> Tt99 = new Dictionary<string, string>
    {
        ["bank"] = "112", ["capital"] = "41111", ["goods"] = "156", ["vatIn"] = "1331", ["vatOut"] = "33311", ["revenue"] = "511", ["cogs"] = "632",
        ["selling"] = "6411", ["admin"] = "6421", ["cit"] = "82111", ["citPayable"] = "3334", ["result"] = "911", ["profit"] = "4212", ["profitPrior"] = "4211",
    };

    public Dictionary<string, Guid> Accounts { get; private set; } = [];

    public static string LegalDir(string regime) => Path.Combine(Path.GetDirectoryName(ReportEngineTests.LegalDir())!, regime);

    public static List<AccountImportRow> ChartRows(string directory) =>
        File.ReadAllLines(Path.Combine(directory, "nhap-he-thong-tk-de-xuat.csv")).Skip(1).Select(l => l.Split(';'))
            .Select((c, i) => new AccountImportRow(i + 2, c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], c[8])).ToList();

    public async Task ImportChartAsync()
    {
        var result = await s.CatalogImport.ImportAccountsAsync(h.Admin, ChartRows(directory), commit: true);
        Assert.True(result.Committed);
        Accounts = await s.Db.Accounts.AsNoTracking().Where(a => a.CompanyId == h.CompanyId).ToDictionaryAsync(a => a.Code, a => a.Id);
    }

    public VoucherLineInput D(string role, decimal amount) => new(Accounts[codes.GetValueOrDefault(role, role)], Side.Debit, amount);
    public VoucherLineInput C(string role, decimal amount) => new(Accounts[codes.GetValueOrDefault(role, role)], Side.Credit, amount);

    public Task<Voucher> PostAsync(DateOnly date, string type, params VoucherLineInput[] lines) =>
        h.PostedAsync(s, new VoucherInput(type, date, date, "Nghiệp vụ mẫu", lines));

    /// <summary>Tiền gửi 1.000 và vốn 1.000 đầu kỳ; mua, bán, chi phí, thuế trong kỳ; kết chuyển cuối kỳ.</summary>
    public async Task PostYearAsync(DateOnly start)
    {
        DateOnly M(int month) => start.AddMonths(month).AddDays(9);
        await PostAsync(start, VoucherTypes.OpeningBalance, D("bank", 1_000), C("capital", 1_000));
        await PostAsync(M(1), VoucherTypes.General, D("goods", 700), D("vatIn", 70), C("bank", 770));
        await PostAsync(M(2), VoucherTypes.General, D("bank", 1_320), C("revenue", 1_200), C("vatOut", 120));
        await PostAsync(M(2), VoucherTypes.General, D("cogs", 700), C("goods", 700));
        await PostAsync(M(3), VoucherTypes.General, D("selling", 80), D("admin", 120), C("bank", 200));
        await PostAsync(M(4), VoucherTypes.General, D("citPayable", 40), C("bank", 40));
        var last = start.AddYears(1).AddDays(-1);
        await PostAsync(last, VoucherTypes.General, D("cit", 66), C("citPayable", 66));
        await PostAsync(last, VoucherTypes.General, D("vatOut", 70), C("vatIn", 70));
        await PostAsync(last, VoucherTypes.Closing, D("revenue", 1_200), C("result", 1_200), D("result", 966), C("cogs", 700), C("selling", 80), C("admin", 120), C("cit", 66),
            D("result", 234), C("profit", 234));
    }

    public async Task<ReportRun> RunAsync(string file, DateOnly from, DateOnly to)
    {
        var input = JsonSerializer.Deserialize<ReportDefinitionInput>(File.ReadAllText(Path.Combine(directory, file)), ReportService.Json)!;
        var def = await s.Reports.SaveDraftAsync(h.Preparer, input);
        var run = await s.Reports.RunAsync(h.Auditor, def.Id, from, to);
        Assert.All(run.Lines, l => Assert.True(l.Error is null, $"{file} {l.Code}: {l.Error}"));
        return run;
    }

    public static decimal? V(ReportRun run, string code) => run.Lines.Single(l => l.Code == code).Value;
}
