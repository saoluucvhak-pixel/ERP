namespace Hak.Domain.Reports;

public sealed record RatioRow(string Group, string Name, string Unit, decimal? Previous, decimal? Current, string Formula);

/// <summary>
/// Các chỉ số phân tích tài chính tính từ số liệu của Bảng cân đối kế toán (B01) và Báo cáo kết quả kinh doanh (B02) theo mã số chỉ tiêu của mẫu
/// đã nhập (không tự lấy tài khoản). Mã số theo mẫu đang dùng (B01-DN, B02-DN hoặc B01a/B01b-DNN, B02-DNN) [CẦN XÁC MINH khi chị xác minh mẫu]. Chỉ số nào mẫu số bằng 0
/// hoặc thiếu số liệu thì để trống, không báo 0. Không có cột "tiêu chuẩn": ngưỡng tham chiếu do doanh nghiệp tự quyết định.
/// </summary>
public static class FinancialRatios
{
    /// <summary>b01: số liệu cuối kỳ theo mã số của B01; b02: số phát sinh kỳ theo mã số của B02; days: số ngày của kỳ (cho vòng quay).</summary>
    public static IReadOnlyList<RatioRow> Compute(Func<string, decimal?> b01Prev, Func<string, decimal?> b01Cur, Func<string, decimal?> b02Prev, Func<string, decimal?> b02Cur, int daysPrev, int daysCur,
        string positionForm = "B01-DN", string incomeForm = "B02-DN")
    {
        static decimal? Div(decimal? a, decimal? b, decimal scale = 1) => a is null || b is null or 0 ? null : Math.Round(a.Value / b.Value * scale, 2, MidpointRounding.AwayFromZero);
        decimal? Sum(params decimal?[] v) => v.Any(x => x is null) ? null : v.Sum(x => x!.Value);
        RatioRow Row(string group, string name, string unit, string formula, Func<Func<Indicator, decimal?>, Func<Indicator, decimal?>, int, decimal?> f)
            => new(group, name, unit, f(By(b01Prev, positionForm), By(b02Prev, incomeForm), daysPrev), f(By(b01Cur, positionForm), By(b02Cur, incomeForm), daysCur), formula);
        static Func<Indicator, decimal?> By(Func<string, decimal?> values, string form) => x => StatementSet.Code(form, x) is { } code ? values(code) : null;

        const string G1 = "Cơ cấu tài chính và cơ cấu tài sản", G2 = "Hệ số thanh toán", G3 = "Khả năng hoạt động", G4 = "Khả năng sinh lời";
        // Mã số hiện trong công thức là mã của đúng mẫu đang dùng; mẫu không có chỉ tiêu thì chỉ số để trống và ghi rõ.
        string N(Indicator x) => StatementSet.Code(positionForm, x) ?? StatementSet.Code(incomeForm, x) ?? $"{positionForm} không có";
        return
        [
            Row(G1, "Hệ số nợ", "%", $"Nợ phải trả ({N(Indicator.Liabilities)}) ÷ Tổng tài sản ({N(Indicator.TotalAssets)})", (b, _, _) => Div(b(Indicator.Liabilities), b(Indicator.TotalAssets), 100)),
            Row(G1, "Hệ số vốn tự có", "%", $"Vốn chủ sở hữu ({N(Indicator.Equity)}) ÷ Tổng tài sản ({N(Indicator.TotalAssets)})", (b, _, _) => Div(b(Indicator.Equity), b(Indicator.TotalAssets), 100)),
            Row(G1, "Hệ số nợ trên vốn chủ sở hữu", "%", $"Nợ phải trả ({N(Indicator.Liabilities)}) ÷ Vốn chủ sở hữu ({N(Indicator.Equity)})", (b, _, _) => Div(b(Indicator.Liabilities), b(Indicator.Equity), 100)),
            Row(G1, "Hệ số nợ dài hạn trên tổng tài sản", "%", $"Nợ dài hạn ({N(Indicator.NonCurrentLiabilities)}) ÷ Tổng tài sản ({N(Indicator.TotalAssets)})", (b, _, _) => Div(b(Indicator.NonCurrentLiabilities), b(Indicator.TotalAssets), 100)),
            Row(G2, "Hệ số khả năng thanh toán hiện hành", "Lần", $"Tài sản ngắn hạn ({N(Indicator.CurrentAssets)}) ÷ Nợ ngắn hạn ({N(Indicator.CurrentLiabilities)})", (b, _, _) => Div(b(Indicator.CurrentAssets), b(Indicator.CurrentLiabilities))),
            Row(G2, "Hệ số khả năng thanh toán nhanh", "Lần", $"(Tài sản ngắn hạn ({N(Indicator.CurrentAssets)}) − Hàng tồn kho ({N(Indicator.Inventory)})) ÷ Nợ ngắn hạn ({N(Indicator.CurrentLiabilities)})", (b, _, _) => Div(b(Indicator.CurrentAssets) - b(Indicator.Inventory), b(Indicator.CurrentLiabilities))),
            Row(G2, "Hệ số khả năng thanh toán tức thời", "Lần", $"Tiền và tương đương tiền ({N(Indicator.Cash)}) ÷ Nợ ngắn hạn ({N(Indicator.CurrentLiabilities)})", (b, _, _) => Div(b(Indicator.Cash), b(Indicator.CurrentLiabilities))),
            Row(G2, "Hệ số khả năng thanh toán lãi vay", "Lần", $"(Lợi nhuận trước thuế ({N(Indicator.ProfitBeforeTax)}) + Chi phí đi vay ({N(Indicator.Interest)})) ÷ Chi phí đi vay ({N(Indicator.Interest)})", (_, p, _) => Div(Sum(p(Indicator.ProfitBeforeTax), p(Indicator.Interest)), p(Indicator.Interest))),
            Row(G3, "Vòng quay hàng tồn kho", "Vòng", $"Giá vốn hàng bán ({N(Indicator.CostOfSales)}) ÷ Hàng tồn kho cuối kỳ ({N(Indicator.Inventory)}), theo kỳ đã chọn", (b, p, _) => Div(p(Indicator.CostOfSales), b(Indicator.Inventory))),
            Row(G3, "Số ngày lưu kho", "Ngày", $"Số ngày của kỳ ÷ Vòng quay hàng tồn kho", (b, p, d) => Div(d, Div(p(Indicator.CostOfSales), b(Indicator.Inventory)))),
            Row(G3, "Vòng quay khoản phải thu", "Vòng", $"Doanh thu thuần ({N(Indicator.NetSales)}) ÷ Phải thu ngắn hạn ({N(Indicator.Receivables)}), theo kỳ đã chọn", (b, p, _) => Div(p(Indicator.NetSales), b(Indicator.Receivables))),
            Row(G3, "Kỳ thu tiền bình quân", "Ngày", $"Số ngày của kỳ ÷ Vòng quay khoản phải thu", (b, p, d) => Div(d, Div(p(Indicator.NetSales), b(Indicator.Receivables)))),
            Row(G4, "Tỷ suất lợi nhuận gộp trên doanh thu", "%", $"Lợi nhuận gộp ({N(Indicator.GrossProfit)}) ÷ Doanh thu thuần ({N(Indicator.NetSales)})", (_, p, _) => Div(p(Indicator.GrossProfit), p(Indicator.NetSales), 100)),
            Row(G4, "Tỷ suất lợi nhuận sau thuế trên doanh thu (ROS)", "%", $"Lợi nhuận sau thuế ({N(Indicator.ProfitAfterTax)}) ÷ Doanh thu thuần ({N(Indicator.NetSales)})", (_, p, _) => Div(p(Indicator.ProfitAfterTax), p(Indicator.NetSales), 100)),
            Row(G4, "Tỷ suất lợi nhuận sau thuế trên tổng tài sản (ROA)", "%", $"Lợi nhuận sau thuế ({N(Indicator.ProfitAfterTax)}) ÷ Tổng tài sản cuối kỳ ({N(Indicator.TotalAssets)})", (b, p, _) => Div(p(Indicator.ProfitAfterTax), b(Indicator.TotalAssets), 100)),
            Row(G4, "Tỷ suất lợi nhuận sau thuế trên vốn chủ sở hữu (ROE)", "%", $"Lợi nhuận sau thuế ({N(Indicator.ProfitAfterTax)}) ÷ Vốn chủ sở hữu cuối kỳ ({N(Indicator.Equity)})", (b, p, _) => Div(p(Indicator.ProfitAfterTax), b(Indicator.Equity), 100)),
        ];
    }
}
