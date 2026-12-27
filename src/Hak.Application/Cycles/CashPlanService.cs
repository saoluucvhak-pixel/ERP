using System.Globalization;
using Hak.Application.Fx;
using Hak.Application.Loans;
using Hak.Application.Accounting;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Cycles;

/// <summary>Một khoảng thời gian của kế hoạch tiền: thu dự kiến (hóa đơn bán đến hạn), chi dự kiến (hóa đơn mua đến hạn) và số dư tiền lũy kế.</summary>
public sealed record CashPlanBucket(string Label, DateOnly? From, DateOnly? To, decimal Inflow, int InflowDocs, decimal Outflow, decimal OutflowAccepted, int OutflowDocs, decimal Net, decimal ClosingCash,
    IReadOnlyList<CashPlanCurrency> Foreign);
/// <summary>Phần nguyên tệ nằm trong số thu, chi của một khoảng (số tiền hạch toán của khoảng đã gồm phần này quy đổi).</summary>
public sealed record CashPlanCurrency(string Currency, decimal Inflow, decimal Outflow);
/// <param name="Rates">Tỷ giá đã dùng để quy đổi các khoản ngoại tệ, kèm ngày và nguồn.</param>
/// <param name="Notes">Khoản chưa tính được vào kế hoạch và lý do; rỗng là đã tính đủ.</param>
public sealed record CashPlan(DateOnly AsOf, decimal OpeningCash, IReadOnlyList<CashPlanBucket> Buckets, decimal TotalInflow, decimal TotalOutflow, decimal EndingCash, IReadOnlyList<string> Notes, IReadOnlyList<CurrentRate> Rates);

/// <summary>
/// Kế hoạch tiền theo ngày đáo hạn (tệp phân tích ERP, mục V.2.2.3: "cung cấp thông tin để lập kế hoạch ngân sách phục vụ chuẩn bị tiền thanh toán
/// tại từng thời điểm"). Số dư tiền đầu kỳ là số dư đã ghi sổ của các tài khoản quỹ và ngân hàng; thu và chi dự kiến lấy từ hóa đơn bán và mua
/// còn nợ và lịch trả nợ vay, xếp theo ngày đáo hạn (quá hạn và đến hạn trong ngày vào cột "Quá hạn / đến hạn", không có hạn vào cột "Chưa có hạn").
/// Phần nguyên tệ còn nợ của hóa đơn và nợ vay quy đổi theo tỷ giá hiện hành (<see cref="CurrentRates"/>, hoặc tỷ giá người xem nhập), không theo giá trị ghi sổ;
/// phần thuế bằng tiền hạch toán giữ nguyên. Nợ vay của loại tiền chưa có tỷ giá hiện hành theo tỷ giá ở <see cref="LoanScheduleService.UpcomingAsync"/>; không có nữa thì nêu ở Notes, không cộng 0.
/// Đây là dự báo từ hạn thanh toán, không phải cam kết; chi đã chấp nhận thanh toán được tách riêng.
/// </summary>
public sealed class CashPlanService(HakDbContext db, LedgerQueryService ledger, SalesReportService sales, PaymentAcceptanceService payables, LoanScheduleService loans)
{
    /// <summary>"USD:26000,EUR:28500.5" (dấu chấm thập phân, tối đa 6 số lẻ).</summary>
    public static IReadOnlyDictionary<string, decimal> ParseRates(string? text)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (part.Split(':') is not [{ Length: > 0 } code, var value] || !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) || rate <= 0 || rate > 1_000_000_000 || rate.Scale > MoneyMath.RateScale
                || !result.TryAdd(code.ToUpperInvariant(), rate))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Tỷ giá '{part}' không hợp lệ; ghi dạng USD:26000, mỗi loại tiền một lần.");
        return result;
    }

    public async Task<CashPlan> PlanAsync(SessionContext ctx, DateOnly asOf, int weeks = 8, IReadOnlyDictionary<string, decimal>? typed = null)
    {
        ctx.Require(Permissions.ReportView);
        if (weeks is < 1 or > 52) throw new DomainException(ErrorCodes.ValidationFailed, "Số tuần từ 1 đến 52.");
        var cashAccounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.CashKind != CashKind.None && a.IsPostable).Select(a => a.Id).ToListAsync();
        decimal opening = 0;
        foreach (var id in cashAccounts) opening += await ledger.AccountBalanceAsync(ctx, id, asOf);

        var rates = await CurrentRates.AtAsync(db, ctx.CompanyId, asOf);
        foreach (var (code, rate) in typed ?? new Dictionary<string, decimal>()) rates[code] = new(code, rate, rate, null, "người xem nhập");
        var dp = await db.Currencies.Where(c => db.Companies.Any(x => x.Id == ctx.CompanyId && x.FunctionalCurrency == c.Code)).Select(c => c.DecimalPlaces).FirstAsync();
        var used = new SortedDictionary<string, CurrentRate>(StringComparer.Ordinal);
        // Có tỷ giá hiện hành thì quy đổi phần nguyên tệ còn nợ; hóa đơn nào cũng có tỷ giá của chính nó nên luôn tìm được ít nhất một tỷ giá.
        decimal Convert(string? currency, decimal foreign, decimal functionalPart, decimal book, bool receivable)
        {
            if (currency is null || !rates.TryGetValue(currency, out var r)) return book;
            used[currency] = r;
            return MoneyMath.Convert(foreign, receivable ? r.ReceivableRate : r.PayableRate, dp) + functionalPart;
        }
        // Công ty mới chưa chọn tài khoản phải thu, phải trả thì chưa có hóa đơn nào đã ghi sổ: vẫn lập kế hoạch từ tiền hiện có và nợ vay, kèm lời nhắc.
        var missing = new List<string>();
        async Task<IReadOnlyList<T>> Queue<T>(Func<Task<IReadOnlyList<T>>> load, string what)
        {
            try { return await load(); }
            catch (DomainException e) when (e.Code == ErrorCodes.RuleRoleUnmapped) { missing.Add($"Chưa tính {what}: chọn tài khoản ở Thiết lập, tab Vai trò tài khoản."); return []; }
        }
        var inflow = (await Queue(async () => await sales.ReceivableQueueAsync(ctx, asOf), "tiền phải thu của khách hàng")).Select(r => (Due: r.DueDate, Open: Convert(r.Currency, r.OpenForeign ?? 0, r.OpenFunctionalPart, r.Open, true), r.Currency, Foreign: r.OpenForeign ?? 0)).ToList();
        var outflow = (await Queue(async () => await payables.PayableQueueAsync(ctx, asOf), "tiền phải trả nhà cung cấp")).Select(r => (Row: r, Open: Convert(r.Currency, r.OpenForeign ?? 0, r.OpenFunctionalPart, r.Open, false)))
            .Select(x => (Due: x.Row.DueDate, x.Open, x.Row.Currency, Foreign: x.Row.OpenForeign ?? 0,
                Accepted: x.Row.Stage == PaymentAcceptanceService.Stages.NotAccepted ? 0 : x.Row.Currency is null ? Math.Min(x.Row.AcceptedAmount ?? x.Open, x.Open) : x.Open)).ToList();
        // Lịch trả nợ vay (gốc còn phải trả + lãi kỳ) là chi dự kiến đã có hạn cố định, coi như đã cam kết.
        var repayments = (await loans.UpcomingAsync(ctx, asOf))
            .Select(r => r.Currency is not null && rates.ContainsKey(r.Currency) ? r with { Functional = Convert(r.Currency, r.Total, 0, 0, false) } : r).ToList();
        outflow.AddRange(repayments.Where(r => r.Functional is not null).Select(r => (Due: (DateOnly?)r.DueDate, Open: r.Functional!.Value, r.Currency, Foreign: r.Currency is null ? 0 : r.Total, Accepted: r.Functional!.Value)));
        var notes = repayments.Where(r => r.Functional is null).GroupBy(r => (r.LoanCode, r.Currency)).OrderBy(g => g.Key.LoanCode, StringComparer.Ordinal)
            .Select(g => $"Khế ước {g.Key.LoanCode}: {g.Sum(r => r.Total).Vn(2)} {g.Key.Currency} chưa tính vào chi dự kiến vì chưa giải ngân và chưa có tỷ giá đánh giá lại.").Concat(missing).ToList();

        // Buckets: [<= asOf] then consecutive 7-day weeks, then later, then no due date.
        var defs = new List<(string Label, DateOnly? From, DateOnly? To)> { ("Quá hạn / đến hạn hôm nay", null, asOf) };
        for (var w = 0; w < weeks; w++)
        {
            var from = asOf.AddDays(1 + 7 * w); var to = from.AddDays(6);
            defs.Add(($"Tuần {w + 1} ({from:dd/MM}–{to:dd/MM})", from, to));
        }
        var last = asOf.AddDays(7 * weeks);
        defs.Add(("Sau đó", last.AddDays(1), null));
        defs.Add(("Chưa có hạn thanh toán", null, null));

        static bool In((DateOnly? From, DateOnly? To) d, DateOnly? due, int index, int count)
            => index == count - 1 ? due is null                    // last bucket: no due date
             : due is null ? false
             : (d.From is null || due >= d.From) && (d.To is null || due <= d.To);

        var buckets = new List<CashPlanBucket>();
        var cash = opening;
        for (var i = 0; i < defs.Count; i++)
        {
            var d = defs[i];
            var inn = inflow.Where(x => In((d.From, d.To), x.Due, i, defs.Count)).ToList();
            var outt = outflow.Where(x => In((d.From, d.To), x.Due, i, defs.Count)).ToList();
            var inSum = inn.Sum(x => x.Open); var outSum = outt.Sum(x => x.Open);
            cash += inSum - outSum;
            buckets.Add(new CashPlanBucket(d.Label, d.From, d.To, inSum, inn.Count, outSum, outt.Sum(x => x.Accepted), outt.Count, inSum - outSum, cash,
                inn.Select(x => (x.Currency, In: x.Foreign, Out: 0m)).Concat(outt.Select(x => (x.Currency, In: 0m, Out: x.Foreign))).Where(x => x.Currency is not null && x.In + x.Out != 0)
                    .GroupBy(x => x.Currency!).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new CashPlanCurrency(g.Key, g.Sum(x => x.In), g.Sum(x => x.Out))).ToList()));
        }
        return new CashPlan(asOf, opening, buckets, inflow.Sum(x => x.Open), outflow.Sum(x => x.Open), cash, notes, used.Values.ToList());
    }
}
