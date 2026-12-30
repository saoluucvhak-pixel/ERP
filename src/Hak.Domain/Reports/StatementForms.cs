namespace Hak.Domain.Reports;

public enum StatementKind { Position, Income, CashFlow, Notes, TrialBalance }

/// <summary>Mức bắt buộc của một mẫu trong bộ báo cáo năm.</summary>
public enum StatementDuty { Required, Encouraged, WhenRequested }

/// <summary>Một mẫu của bộ báo cáo. <paramref name="Prefix"/>: phần đầu mã mẫu trong phần mềm (B09 gồm nhiều mẫu số liệu). <paramref name="Choice"/>: các mẫu cùng nhóm chọn, chỉ dùng một.</summary>
public sealed record StatementForm(string Prefix, string Name, StatementKind Kind, StatementDuty Duty, string? Choice = null);

/// <summary>
/// Loại bộ báo cáo tài chính, chọn trước khi xét đủ mẫu (V13.3 mục 15.1, 15.4). Giữa niên độ chỉ có ở TT99; bộ không hoạt động liên tục của hai chế độ khác nhau.
/// </summary>
public enum StatementPackageType { Annual, InterimFull, InterimCondensed, NotGoingConcern }

/// <summary>Chỉ tiêu dùng chung cho màn tổng quan, chỉ số tài chính và thuế TNDN; mỗi chế độ có mã số riêng.</summary>
public enum Indicator
{
    TotalAssets, Liabilities, Equity, NonCurrentLiabilities, CurrentAssets, CurrentLiabilities, Inventory, Cash, Receivables,
    NetSales, CostOfSales, GrossProfit, Interest, ProfitBeforeTax, ProfitAfterTax,
    Sales, SalesDeductions, InvestmentProperty, FinancialIncome, FinancialCost, SellingCost, AdminCost, OtherIncome, OtherCost,
    /// <summary>Tiền và tương đương tiền cuối kỳ trên báo cáo lưu chuyển tiền tệ.</summary>
    ClosingCash,
    /// <summary>Lợi nhuận thuần từ hoạt động kinh doanh (mã 30 của B02-DN và B02-DNN): chưa gồm thu nhập khác, chi phí khác.</summary>
    OperatingProfit,
}

/// <summary>
/// Bộ mẫu báo cáo của một chế độ và ý nghĩa mã số của từng mẫu. Cùng một mã số mang nghĩa khác nhau giữa hai chế độ (ví dụ mã 21, 24, 200, 300 của B02/B01),
/// nên màn hình không được dùng thẳng mã số của TT99 cho sổ TT133.
/// </summary>
public sealed record StatementSet(string Family, string Suffix, IReadOnlyList<StatementForm> GoingConcern, IReadOnlyList<StatementForm> NotGoingConcern,
    IReadOnlyList<string> PositionForms, string IncomeForm, IReadOnlyList<string> RevenueCodes, IReadOnlyList<(string Name, string[] Codes)> CostCodes)
{
    /// <summary>Bộ giữa niên độ dạng đầy đủ và dạng tóm lược; trống khi chế độ không quy định.</summary>
    public IReadOnlyList<StatementForm> InterimFull { get; init; } = [];
    public IReadOnlyList<StatementForm> InterimCondensed { get; init; } = [];

    /// <summary>Các mẫu của một loại bộ; rỗng khi chế độ không có loại bộ đó.</summary>
    public IReadOnlyList<StatementForm> FormsOf(StatementPackageType type) => type switch
    {
        StatementPackageType.InterimFull => InterimFull, StatementPackageType.InterimCondensed => InterimCondensed, StatementPackageType.NotGoingConcern => NotGoingConcern, _ => GoingConcern,
    };

    public static string NameOf(StatementPackageType type) => type switch
    {
        StatementPackageType.InterimFull => "Bộ báo cáo giữa niên độ dạng đầy đủ", StatementPackageType.InterimCondensed => "Bộ báo cáo giữa niên độ dạng tóm lược",
        StatementPackageType.NotGoingConcern => "Bộ báo cáo không đáp ứng hoạt động liên tục", _ => "Bộ báo cáo năm",
    };

    private static readonly IReadOnlyDictionary<Indicator, string> DnIncome = new Dictionary<Indicator, string>
    {
        [Indicator.NetSales] = "10", [Indicator.CostOfSales] = "11", [Indicator.GrossProfit] = "20", [Indicator.Interest] = "24", [Indicator.OperatingProfit] = "30", [Indicator.ProfitBeforeTax] = "50", [Indicator.ProfitAfterTax] = "60",
        [Indicator.Sales] = "01", [Indicator.SalesDeductions] = "02", [Indicator.InvestmentProperty] = "21", [Indicator.FinancialIncome] = "22", [Indicator.FinancialCost] = "23", [Indicator.SellingCost] = "25", [Indicator.AdminCost] = "26",
        [Indicator.OtherIncome] = "31", [Indicator.OtherCost] = "32",
    };

    private static readonly IReadOnlyDictionary<Indicator, string> CashFlowCodes = new Dictionary<Indicator, string> { [Indicator.ClosingCash] = "70" };

    /// <summary>Bảng biến động vốn chủ sở hữu có dòng lãi, lỗ trong năm (cột cuối là cột cộng); null khi mẫu của chế độ không có dòng đó.</summary>
    public (string Form, string Gain, string Loss)? EquityProfit { get; init; }

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<Indicator, string>> Codes = new Dictionary<string, IReadOnlyDictionary<Indicator, string>>(StringComparer.Ordinal)
    {
        ["B01-DN"] = new Dictionary<Indicator, string>
        {
            [Indicator.TotalAssets] = "280", [Indicator.Liabilities] = "300", [Indicator.Equity] = "400", [Indicator.NonCurrentLiabilities] = "330", [Indicator.CurrentAssets] = "100",
            [Indicator.CurrentLiabilities] = "310", [Indicator.Inventory] = "140", [Indicator.Cash] = "110", [Indicator.Receivables] = "130",
        },
        ["B02-DN"] = DnIncome,
        ["B03-DN"] = CashFlowCodes, ["B03-DN-GT"] = CashFlowCodes, ["B03-DNN"] = CashFlowCodes, ["B03-DNN-GT"] = CashFlowCodes,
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
            [Indicator.NetSales] = "10", [Indicator.CostOfSales] = "11", [Indicator.GrossProfit] = "20", [Indicator.Interest] = "23", [Indicator.OperatingProfit] = "30", [Indicator.ProfitBeforeTax] = "50", [Indicator.ProfitAfterTax] = "60",
            // Mẫu gộp chi phí bán hàng và quản lý doanh nghiệp vào "Chi phí quản lý kinh doanh" nên không có SellingCost.
            [Indicator.Sales] = "01", [Indicator.SalesDeductions] = "02", [Indicator.FinancialIncome] = "21", [Indicator.FinancialCost] = "22", [Indicator.AdminCost] = "24", [Indicator.OtherIncome] = "31", [Indicator.OtherCost] = "32",
        },
    };

    /// <summary>Mã số của chỉ tiêu trên mẫu; null khi mẫu không có chỉ tiêu đó.</summary>
    public static string? Code(string form, Indicator indicator) => Codes.GetValueOrDefault(form)?.GetValueOrDefault(indicator);

    public static readonly StatementSet Dn = new("TT99", "DN",
        [new("B01-DN", "Báo cáo tình hình tài chính", StatementKind.Position, StatementDuty.Required), new("B02-DN", "Báo cáo kết quả hoạt động kinh doanh", StatementKind.Income, StatementDuty.Required),
         new("B03-DN", "Báo cáo lưu chuyển tiền tệ", StatementKind.CashFlow, StatementDuty.Required), new("B09-DN", "Bản thuyết minh Báo cáo tài chính", StatementKind.Notes, StatementDuty.Required)],
        Four("DNKLT", "", "", " (không đáp ứng hoạt động liên tục)"), ["B01-DN"], "B02-DN", ["10", "21", "22", "31"],
        [("Giá vốn hàng bán", ["11"]), ("Chi phí bán hàng", ["25"]), ("Chi phí quản lý doanh nghiệp", ["26"]), ("Chi phí tài chính", ["23"]), ("Chi phí khác", ["32"]), ("Thuế thu nhập doanh nghiệp", ["51", "52"])])
    {
        EquityProfit = ("B09-DN-V27", "V27A.2", "V27A.5"),
        InterimFull = Four("DN", "A", "A", " giữa niên độ (dạng đầy đủ)"), InterimCondensed = Four("DN", "B", "A", " giữa niên độ (dạng tóm lược)"),   // cả hai dạng dùng chung B09a-DN
    };

    /// <summary>Bốn mẫu bắt buộc của TT99 cho một loại bộ.</summary>
    private static IReadOnlyList<StatementForm> Four(string suffix, string letter, string notes, string label) =>
        [new($"B01{letter}-{suffix}", "Báo cáo tình hình tài chính" + label, StatementKind.Position, StatementDuty.Required), new($"B02{letter}-{suffix}", "Báo cáo kết quả hoạt động kinh doanh" + label, StatementKind.Income, StatementDuty.Required),
         new($"B03{letter}-{suffix}", "Báo cáo lưu chuyển tiền tệ" + label, StatementKind.CashFlow, StatementDuty.Required), new($"B09{notes}-{suffix}", "Bản thuyết minh Báo cáo tài chính" + label, StatementKind.Notes, StatementDuty.Required)];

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

    /// <summary>Hậu tố của mẫu báo cáo tài chính theo mã mẫu ("DN" gồm cả DNKLT, "DNN" gồm cả DNNKLT); null khi mã không thuộc bộ mẫu nào (mẫu quản trị do công ty tự soạn).</summary>
    public static string? SuffixOf(string formCode)
    {
        var code = formCode.ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^(B0[1239][AB]?|F01)-")) return null;
        var tail = code[(code.IndexOf('-') + 1)..];
        return tail.StartsWith("DNN", StringComparison.Ordinal) ? "DNN" : tail is "DN" or "DNKLT" || tail.StartsWith("DN-", StringComparison.Ordinal) || tail.StartsWith("DNKLT-", StringComparison.Ordinal) ? "DN" : null;
    }

    /// <summary>Mã mẫu thuộc một mẫu của bộ: đúng mã, hoặc mã kèm phần sau dấu gạch (B09-DNN-V-so-du, B03-DNN-GT).</summary>
    public static bool Belongs(string formCode, StatementForm form) =>
        formCode.Equals(form.Prefix, StringComparison.OrdinalIgnoreCase) || formCode.StartsWith(form.Prefix + "-", StringComparison.OrdinalIgnoreCase);

    /// <summary>Loại bộ suy từ mã mẫu, chỉ để gợi ý khi người dùng chưa chọn loại bộ.</summary>
    public StatementPackageType Detect(IReadOnlyCollection<string> codes)
    {
        bool Any(string pattern) => codes.Any(c => SuffixOf(c) == Suffix && System.Text.RegularExpressions.Regex.IsMatch(c, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        if (NotGoingConcern.Count > 0 && Any("KLT")) return StatementPackageType.NotGoingConcern;
        if (InterimCondensed.Count > 0 && Any("^B0[123]B-DN(-|$)")) return StatementPackageType.InterimCondensed;
        return InterimFull.Count > 0 && Any("^B0[1239]A-DN(-|$)") ? StatementPackageType.InterimFull : StatementPackageType.Annual;
    }

    /// <summary>Mẫu của loại bộ mà mã này thuộc về; null khi không thuộc.</summary>
    public StatementForm? FormOf(StatementPackageType type, string code) => FormsOf(type).FirstOrDefault(f => Belongs(code, f));

    /// <summary>
    /// Kiểm tra thành phần một bộ báo cáo: <c>Blocking</c> là lẫn mẫu hoặc chọn hai mẫu loại trừ nhau, <c>Missing</c> là mẫu bắt buộc chưa chọn (nơi nhận là cơ quan thuế thì gồm cả mẫu nộp kèm),
    /// <c>Hints</c> là mẫu khuyến khích hoặc nộp kèm. Đủ thành phần ở đây chưa phải đủ hồ sơ.
    /// </summary>
    /// <param name="type">Loại bộ người lập đã xác nhận; null thì suy từ mã mẫu.</param>
    public (IReadOnlyList<string> Blocking, IReadOnlyList<string> Missing, IReadOnlyList<string> Hints) CheckPackage(IReadOnlyCollection<string> codes, StatementPackageType? type = null, bool toTaxOffice = false)
    {
        var kind = type ?? Detect(codes);
        var forms = FormsOf(kind);
        var blocking = new List<string>();
        foreach (var c in codes) if (SuffixOf(c) is { } s && s != Suffix) blocking.Add($"Mẫu {c} không thuộc bộ mẫu {Family}.");
        if (forms.Count == 0) { blocking.Add($"{Family} không có {char.ToLowerInvariant(NameOf(kind)[0])}{NameOf(kind)[1..]}."); return (blocking, [], []); }
        var own = codes.Where(c => SuffixOf(c) == Suffix).ToList();
        if (own.Where(c => !forms.Any(f => Belongs(c, f))).ToList() is { Count: > 0 } mixed) blocking.Add($"{NameOf(kind)} không dùng mẫu {string.Join(", ", mixed)}.");
        foreach (var g in forms.Where(f => f.Choice is not null).GroupBy(f => f.Choice))
            if (g.Count(f => codes.Any(c => Belongs(c, f))) > 1) blocking.Add($"Chỉ chọn một trong các mẫu {string.Join(", ", g.Select(f => f.Prefix))}.");
        // Trực tiếp và gián tiếp là hai phương pháp của cùng một báo cáo, không phải hai báo cáo (BC04).
        foreach (var f in forms.Where(f => f.Kind == StatementKind.CashFlow))
            if (codes.Where(c => Belongs(c, f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 1 } both) blocking.Add($"Chỉ chọn một phương pháp lập {f.Prefix}: đang có {string.Join(", ", both)}.");
        var missing = new List<string>(); var hints = new List<string>();
        foreach (var g in forms.GroupBy(f => f.Choice ?? f.Prefix).Where(g => !g.Any(f => codes.Any(c => Belongs(c, f)))))
        {
            var label = string.Join(" hoặc ", g.Select(f => f.Prefix));
            var duty = g.First().Duty;
            if (duty == StatementDuty.Required) missing.Add(label);
            else if (duty == StatementDuty.WhenRequested && toTaxOffice) missing.Add($"{label} (nộp kèm khi gửi cơ quan thuế)");
            else hints.Add(duty == StatementDuty.Encouraged ? $"{label} (khuyến khích, không bắt buộc)" : $"{label} (nộp kèm khi gửi cơ quan thuế)");
        }
        return (blocking, missing, hints);
    }
}
