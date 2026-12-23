namespace Hak.Domain.Reports;

public enum StatementKind { Position, Income, CashFlow, Notes, TrialBalance }

/// <summary>Mức bắt buộc của một mẫu trong bộ báo cáo năm.</summary>
public enum StatementDuty { Required, Encouraged, WhenRequested }

/// <summary>Một mẫu của bộ báo cáo. <paramref name="Prefix"/>: phần đầu mã mẫu trong phần mềm (B09 gồm nhiều mẫu số liệu). <paramref name="Choice"/>: các mẫu cùng nhóm chọn, chỉ dùng một.</summary>
public sealed record StatementForm(string Prefix, string Name, StatementKind Kind, StatementDuty Duty, string? Choice = null);

/// <summary>Chỉ tiêu dùng chung cho màn tổng quan, chỉ số tài chính và thuế TNDN; mỗi chế độ có mã số riêng.</summary>
public enum Indicator
{
    TotalAssets, Liabilities, Equity, NonCurrentLiabilities, CurrentAssets, CurrentLiabilities, Inventory, Cash, Receivables,
    NetSales, CostOfSales, GrossProfit, Interest, ProfitBeforeTax, ProfitAfterTax,
}

/// <summary>
/// Bộ mẫu báo cáo của một chế độ và ý nghĩa mã số của từng mẫu. Cùng một mã số mang nghĩa khác nhau giữa hai chế độ (ví dụ mã 21, 24, 200, 300 của B02/B01),
/// nên màn hình không được dùng thẳng mã số của TT99 cho sổ TT133.
/// </summary>
public sealed record StatementSet(string Family, string Suffix, IReadOnlyList<StatementForm> GoingConcern, IReadOnlyList<StatementForm> NotGoingConcern,
    IReadOnlyList<string> PositionForms, string IncomeForm, IReadOnlyList<string> RevenueCodes, IReadOnlyList<(string Name, string[] Codes)> CostCodes)
{
    private static readonly IReadOnlyDictionary<Indicator, string> DnIncome = new Dictionary<Indicator, string>
    {
        [Indicator.NetSales] = "10", [Indicator.CostOfSales] = "11", [Indicator.GrossProfit] = "20", [Indicator.Interest] = "24", [Indicator.ProfitBeforeTax] = "50", [Indicator.ProfitAfterTax] = "60",
    };

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<Indicator, string>> Codes = new Dictionary<string, IReadOnlyDictionary<Indicator, string>>(StringComparer.Ordinal)
    {
        ["B01-DN"] = new Dictionary<Indicator, string>
        {
            [Indicator.TotalAssets] = "280", [Indicator.Liabilities] = "300", [Indicator.Equity] = "400", [Indicator.NonCurrentLiabilities] = "330", [Indicator.CurrentAssets] = "100",
            [Indicator.CurrentLiabilities] = "310", [Indicator.Inventory] = "140", [Indicator.Cash] = "110", [Indicator.Receivables] = "130",
        },
        ["B02-DN"] = DnIncome,
        // Mẫu B01b phân loại ngắn hạn, dài hạn; mẫu B01a theo tính thanh khoản giảm dần nên không có tài sản ngắn hạn, nợ ngắn hạn, nợ dài hạn.
        ["B01B-DNN"] = new Dictionary<Indicator, string>
        {
            [Indicator.TotalAssets] = "300", [Indicator.Liabilities] = "400", [Indicator.Equity] = "500", [Indicator.NonCurrentLiabilities] = "420", [Indicator.CurrentAssets] = "100",
            [Indicator.CurrentLiabilities] = "410", [Indicator.Inventory] = "140", [Indicator.Cash] = "110", [Indicator.Receivables] = "130",
        },
        ["B01A-DNN"] = new Dictionary<Indicator, string>
        {
            [Indicator.TotalAssets] = "200", [Indicator.Liabilities] = "300", [Indicator.Equity] = "400", [Indicator.Inventory] = "140", [Indicator.Cash] = "110", [Indicator.Receivables] = "130",
        },
        ["B02-DNN"] = new Dictionary<Indicator, string>
        {
            [Indicator.NetSales] = "10", [Indicator.CostOfSales] = "11", [Indicator.GrossProfit] = "20", [Indicator.Interest] = "23", [Indicator.ProfitBeforeTax] = "50", [Indicator.ProfitAfterTax] = "60",
        },
    };

    /// <summary>Mã số của chỉ tiêu trên mẫu; null khi mẫu không có chỉ tiêu đó.</summary>
    public static string? Code(string form, Indicator indicator) => Codes.GetValueOrDefault(form)?.GetValueOrDefault(indicator);

    public static readonly StatementSet Dn = new("TT99", "DN",
        [new("B01-DN", "Báo cáo tình hình tài chính", StatementKind.Position, StatementDuty.Required), new("B02-DN", "Báo cáo kết quả hoạt động kinh doanh", StatementKind.Income, StatementDuty.Required),
         new("B03-DN", "Báo cáo lưu chuyển tiền tệ", StatementKind.CashFlow, StatementDuty.Required), new("B09-DN", "Bản thuyết minh Báo cáo tài chính", StatementKind.Notes, StatementDuty.Required)],
        [], ["B01-DN"], "B02-DN", ["10", "21", "22", "31"],
        [("Giá vốn hàng bán", ["11"]), ("Chi phí bán hàng", ["25"]), ("Chi phí quản lý doanh nghiệp", ["26"]), ("Chi phí tài chính", ["23"]), ("Chi phí khác", ["32"]), ("Thuế thu nhập doanh nghiệp", ["51", "52"])]);

    /// <summary>Điều 71 TT133: doanh nghiệp hoạt động liên tục lập B01a-DNN hoặc B01b-DNN, B02-DNN, B09-DNN; gửi cơ quan thuế kèm F01-DNN; B03-DNN khuyến khích.</summary>
    public static readonly StatementSet Dnn = new("TT133", "DNN",
        [new("B01A-DNN", "Báo cáo tình hình tài chính (B01a-DNN)", StatementKind.Position, StatementDuty.Required, "B01"), new("B01B-DNN", "Báo cáo tình hình tài chính (B01b-DNN)", StatementKind.Position, StatementDuty.Required, "B01"),
         new("B02-DNN", "Báo cáo kết quả hoạt động kinh doanh", StatementKind.Income, StatementDuty.Required), new("B09-DNN", "Bản thuyết minh Báo cáo tài chính", StatementKind.Notes, StatementDuty.Required),
         new("F01-DNN", "Bảng cân đối tài khoản", StatementKind.TrialBalance, StatementDuty.WhenRequested), new("B03-DNN", "Báo cáo lưu chuyển tiền tệ", StatementKind.CashFlow, StatementDuty.Encouraged)],
        [new("B01-DNNKLT", "Báo cáo tình hình tài chính (không đáp ứng hoạt động liên tục)", StatementKind.Position, StatementDuty.Required), new("B02-DNN", "Báo cáo kết quả hoạt động kinh doanh", StatementKind.Income, StatementDuty.Required),
         new("B09-DNNKLT", "Bản thuyết minh Báo cáo tài chính (không đáp ứng hoạt động liên tục)", StatementKind.Notes, StatementDuty.Required),
         new("F01-DNN", "Bảng cân đối tài khoản", StatementKind.TrialBalance, StatementDuty.WhenRequested), new("B03-DNN", "Báo cáo lưu chuyển tiền tệ", StatementKind.CashFlow, StatementDuty.Encouraged)],
        ["B01B-DNN", "B01A-DNN"], "B02-DNN", ["10", "21", "31"],
        [("Giá vốn hàng bán", ["11"]), ("Chi phí quản lý kinh doanh", ["24"]), ("Chi phí tài chính", ["22"]), ("Chi phí khác", ["32"]), ("Thuế thu nhập doanh nghiệp", ["51"])]);

    /// <summary>
    /// Bộ mẫu của một mã chế độ. TT133 dùng mẫu DNN. Chế độ siêu nhỏ (TT132/2018, TT58/2026) là chế độ riêng, phần mềm chưa có bộ mẫu nên trả null, không gán nhãn TT133.
    /// Mã khác dùng bộ DN như trước.
    /// </summary>
    public static StatementSet? For(string regimeCode)
    {
        var digits = new string(regimeCode.SkipWhile(c => !char.IsAsciiDigit(c)).TakeWhile(char.IsAsciiDigit).ToArray());
        return digits switch { "133" => Dnn, "132" or "58" => null, _ => Dn };
    }

    /// <summary>Hậu tố của mẫu báo cáo tài chính theo mã mẫu ("DN", "DNN"); null khi mã không thuộc bộ mẫu nào (mẫu quản trị do công ty tự soạn).</summary>
    public static string? SuffixOf(string formCode)
    {
        var code = formCode.ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^(B0[1239][AB]?|F01)-")) return null;
        var tail = code[(code.IndexOf('-') + 1)..];
        return tail.StartsWith("DNN", StringComparison.Ordinal) ? "DNN" : tail == "DN" || tail.StartsWith("DN-", StringComparison.Ordinal) ? "DN" : null;
    }

    /// <summary>Mã mẫu thuộc một mẫu của bộ: đúng mã, hoặc mã kèm phần sau dấu gạch (B09-DNN-V-so-du, B03-DNN-GT).</summary>
    public static bool Belongs(string formCode, StatementForm form) =>
        formCode.Equals(form.Prefix, StringComparison.OrdinalIgnoreCase) || formCode.StartsWith(form.Prefix + "-", StringComparison.OrdinalIgnoreCase);

    /// <summary>Kiểm tra một bộ báo cáo: <c>Blocking</c> là lẫn mẫu, <c>Missing</c> là mẫu bắt buộc chưa chọn, <c>Hints</c> là mẫu khuyến khích hoặc nộp kèm khi gửi cơ quan thuế.</summary>
    public (IReadOnlyList<string> Blocking, IReadOnlyList<string> Missing, IReadOnlyList<string> Hints) CheckPackage(IReadOnlyCollection<string> codes)
    {
        var blocking = new List<string>();
        foreach (var c in codes) if (SuffixOf(c) is { } s && s != Suffix) blocking.Add($"Mẫu {c} không thuộc bộ mẫu {Family}.");
        var klt = NotGoingConcern.Count > 0 && codes.Any(c => c.Contains("DNNKLT", StringComparison.OrdinalIgnoreCase));
        var forms = klt ? NotGoingConcern : GoingConcern;
        if (klt && codes.FirstOrDefault(c => SuffixOf(c) == Suffix && !forms.Any(f => Belongs(c, f))) is { } mixed)
            blocking.Add($"Bộ báo cáo không đáp ứng hoạt động liên tục không dùng mẫu {mixed}.");
        foreach (var g in forms.Where(f => f.Choice is not null).GroupBy(f => f.Choice))
            if (g.Count(f => codes.Any(c => Belongs(c, f))) > 1) blocking.Add($"Chỉ chọn một trong các mẫu {string.Join(", ", g.Select(f => f.Prefix))}.");
        var missing = new List<string>(); var hints = new List<string>();
        foreach (var g in forms.GroupBy(f => f.Choice ?? f.Prefix).Where(g => !g.Any(f => codes.Any(c => Belongs(c, f)))))
        {
            var label = string.Join(" hoặc ", g.Select(f => f.Prefix));
            if (g.First().Duty == StatementDuty.Required) missing.Add(label);
            else hints.Add(g.First().Duty == StatementDuty.Encouraged ? $"{label} (khuyến khích, không bắt buộc)" : $"{label} (nộp kèm khi gửi cơ quan thuế)");
        }
        return (blocking, missing, hints);
    }
}
