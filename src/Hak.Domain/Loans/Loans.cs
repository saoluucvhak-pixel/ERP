using Hak.Domain.Common;

namespace Hak.Domain.Loans;

public enum LoanStatus { Draft = 1, Active = 2, Closed = 3, Cancelled = 9 }

/// <summary>Days in the year used to turn an annual rate into a daily one. Which one applies is set by each contract [CẦN XÁC MINH].</summary>
public enum DayCountBasis { Actual365 = 1, Actual360 = 2 }

/// <summary>
/// Khế ước vay. Drawdowns and repayments are not booked by this module: they are posted journal lines on the principal
/// account for the lender (<see cref="LoanLink"/>), so the loan register reconciles to the ledger by construction.
/// Interest accrues from <see cref="InterestFrom"/> (the start date, or the go-live date for loans taken over with their
/// interest already accrued in the old system).
/// </summary>
public sealed class LoanContract
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public Guid LenderId { get; set; }
    public Guid PrincipalAccountId { get; set; }
    public Guid InterestExpenseAccountId { get; set; }
    public Guid AccruedInterestAccountId { get; set; }
    /// <summary>Loan currency; null = functional currency.</summary>
    public string? Currency { get; set; }
    public decimal ContractAmount { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly MaturityDate { get; set; }
    public DateOnly InterestFrom { get; set; }
    public DayCountBasis DayCount { get; set; } = DayCountBasis.Actual365;
    public LoanStatus Status { get; set; } = LoanStatus.Draft;
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? ActivatedAt { get; set; }
    public Guid? ActivatedBy { get; set; }
    public long RowVersion { get; set; }
    public List<LoanRate> Rates { get; set; } = [];

    /// <summary>Khoản vay từ bên có quan hệ liên kết: chỉ là thông tin (nhắc khai). Trần chi phí lãi vay áp theo lời khai năm có giao dịch liên kết (CitRelatedPartyYear), trên toàn bộ lãi vay. Sửa được cả khi khế ước đã hiệu lực.</summary>
    public bool IsRelatedParty { get; set; }
    /// <summary>
    /// Vốn hóa chi phí đi vay vào công trình xây dựng cơ bản dở dang: công trình nhận, tài khoản ghi Nợ (thuộc nhóm xây dựng cơ bản dở dang), tỷ lệ % lãi được vốn hóa
    /// và khoảng ngày đủ điều kiện. Ngày công trình hoàn thành chặn vốn hóa từ ngày sau đó. Sửa được cả khi khế ước đã hiệu lực; chỉ áp dụng cho các lần trích lãi sau.
    /// </summary>
    public Guid? ConstructionProjectId { get; set; }
    public Guid? CapitalizationAccountId { get; set; }
    public decimal? CapitalizationPercent { get; set; }
    public DateOnly? CapitalizeFrom { get; set; }
    public DateOnly? CapitalizeTo { get; set; }
}

/// <summary>Annual interest rate (percent) applying from a date until the next one. Append-only.</summary>
public sealed class LoanRate
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LoanId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public decimal AnnualRatePercent { get; set; }
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

/// <summary>A posted line on the principal account belonging to the loan: credit = drawdown, debit = repayment.</summary>
public sealed class LoanLink
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LoanId { get; set; }
    public Guid JournalLineId { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

public enum LoanRunStatus { Active = 1, Reversed = 2 }

/// <summary>Interest accrual of all active loans for one accounting period, with its GL voucher.</summary>
public sealed class LoanInterestRun
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PeriodId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public LoanRunStatus Status { get; set; } = LoanRunStatus.Active;
    public Guid? VoucherId { get; set; }
    public string RatesJson { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? ReversedAt { get; set; }
    public Guid? ReversedBy { get; set; }
}

/// <summary>Interest accrued for one loan in one run (functional amount; loan-currency amount for foreign loans). Void-once.</summary>
public sealed class LoanInterestEntry
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LoanId { get; set; }
    public Guid RunId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal Amount { get; set; }
    public decimal? ForeignAmount { get; set; }
    /// <summary>Phần của <see cref="Amount"/> ghi Nợ tài khoản xây dựng cơ bản dở dang (vốn hóa), không vào chi phí tài chính. 0 khi không vốn hóa.</summary>
    public decimal CapitalizedAmount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? VoidedAt { get; set; }
}

/// <summary>
/// Simple daily interest: Σ over each day of principal(day) × rate(day) ÷ 100 ÷ basis days, rounded once for the whole range
/// (MidpointRounding.AwayFromZero). principal(day) includes every movement dated on or before that day, so the drawdown day
/// bears interest and the repayment day does not [CẦN XÁC MINH theo hợp đồng].
/// </summary>
public static class InterestCalculator
{
    public static decimal Accrue(IReadOnlyList<(DateOnly Date, decimal Delta)> principalMoves, IReadOnlyList<(DateOnly From, decimal AnnualPercent)> rates,
        DateOnly from, DateOnly to, DayCountBasis basis, int decimals)
    {
        if (to < from) return 0;
        var moves = principalMoves.OrderBy(m => m.Date).ToList();
        var schedule = rates.OrderBy(r => r.From).ToList();
        decimal principal = moves.Where(m => m.Date < from).Sum(m => m.Delta);
        var mi = moves.FindIndex(m => m.Date >= from);
        if (mi < 0) mi = moves.Count;
        decimal numerator = 0;   // Σ principal × percent (exact)
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            while (mi < moves.Count && moves[mi].Date == d) principal += moves[mi++].Delta;
            if (principal == 0) continue;
            var rate = schedule.LastOrDefault(r => r.From <= d);
            if (rate == default) throw new DomainException(ErrorCodes.ValidationFailed, $"Chưa có lãi suất hiệu lực tại ngày {d:dd/MM/yyyy}.");
            numerator += principal * rate.AnnualPercent;
        }
        var days = basis == DayCountBasis.Actual360 ? 360m : 365m;
        return MoneyMath.Round(numerator / (100m * days), decimals);
    }
}

/// <summary>Một kỳ trả nợ theo lịch của khế ước (bảng debt_schedules): nợ gốc và lãi phải trả ngày đến hạn. Trạng thái Đã trả / Quá hạn suy ra từ số đã trả gốc, không lưu.</summary>
public sealed class LoanScheduleItem
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LoanId { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal PrincipalDue { get; set; }
    public decimal InterestDue { get; set; }
    public string? Note { get; set; }
}

public sealed record ScheduleDraftItem(DateOnly DueDate, decimal PrincipalDue, decimal InterestDue);

/// <summary>Cách trả nợ: gốc đều (lãi theo dư nợ giảm dần), hoặc niên kim (gốc + lãi bằng nhau mỗi kỳ).</summary>
public enum RepaymentMethod { EqualPrincipal = 1, Annuity = 2 }

/// <param name="Installments">Số kỳ trả gốc, sau các kỳ ân hạn.</param>
/// <param name="GracePeriods">Số kỳ đầu chỉ trả lãi, chưa trả gốc.</param>
/// <param name="PeriodMonths">Độ dài một kỳ trả gốc (tháng).</param>
/// <param name="InterestMonths">Kỳ trả lãi riêng (tháng); null là trả lãi cùng kỳ gốc. Niên kim chỉ trả lãi cùng kỳ gốc.</param>
public sealed record ScheduleOptions(RepaymentMethod Method, int Installments, DateOnly FirstDue, decimal? AnnualRatePercent = null, int GracePeriods = 0, int PeriodMonths = 1, int? InterestMonths = null);

/// <summary>
/// Sinh lịch trả nợ. Lãi kỳ = dư nợ từng ngày × lãi suất năm ÷ cơ sở ngày (365 hoặc 360), làm tròn từng kỳ. Gốc đều: mỗi kỳ trả gốc bằng nhau, kỳ cuối trả hết phần còn lại.
/// Niên kim: số trả mỗi kỳ (gốc + lãi) tính theo lãi suất danh nghĩa của kỳ = lãi suất năm × số tháng của kỳ ÷ 12; lãi theo ngày thực tế, gốc là phần còn lại, kỳ cuối trả hết gốc.
/// Ân hạn: các kỳ đầu chỉ trả lãi.
/// </summary>
public static class LoanScheduleCalculator
{
    public static IReadOnlyList<ScheduleDraftItem> EqualPrincipal(decimal principal, int installments, DateOnly drawdown, DateOnly firstDue, decimal annualRatePercent, DayCountBasis basis, int decimals)
        => Generate(principal, drawdown, new ScheduleOptions(RepaymentMethod.EqualPrincipal, installments, firstDue), annualRatePercent, basis, decimals);

    public static IReadOnlyList<ScheduleDraftItem> Generate(decimal principal, DateOnly drawdown, ScheduleOptions o, decimal annualRatePercent, DayCountBasis basis, int decimals)
    {
        if (principal <= 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền vay phải lớn hơn 0.");
        if (o.Installments < 1 || o.GracePeriods < 0 || o.Installments + o.GracePeriods > 600) throw new DomainException(ErrorCodes.ValidationFailed, "Số kỳ trả gốc từ 1, số kỳ ân hạn không âm, tổng tối đa 600 kỳ.");
        if (o.PeriodMonths is < 1 or > 12 || o.InterestMonths is < 1 or > 12) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ trả gốc, kỳ trả lãi từ 1 đến 12 tháng.");
        if (!Enum.IsDefined(o.Method)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn cách trả nợ: gốc đều hoặc niên kim.");
        if (o.Method == RepaymentMethod.Annuity && o.InterestMonths is { } im && im != o.PeriodMonths) throw new DomainException(ErrorCodes.ValidationFailed, "Niên kim trả lãi cùng kỳ với gốc.");
        if (annualRatePercent < 0) throw new DomainException(ErrorCodes.ValidationFailed, "Lãi suất không được âm.");
        if (o.FirstDue <= drawdown) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày trả đầu tiên phải sau ngày giải ngân.");
        var days = basis == DayCountBasis.Actual360 ? 360m : 365m;
        decimal Round(decimal v) => Math.Round(v, decimals, MidpointRounding.AwayFromZero);
        var periods = o.GracePeriods + o.Installments;
        var principalDates = Enumerable.Range(0, periods).Select(k => o.FirstDue.AddMonths(k * o.PeriodMonths)).ToList();
        var last = principalDates[^1];
        var interestEvery = o.InterestMonths ?? o.PeriodMonths;
        var interestDates = Enumerable.Range(0, 10_000).Select(k => o.FirstDue.AddMonths(k * interestEvery)).TakeWhile(d => d < last).Append(last).ToHashSet();
        var dates = principalDates.Concat(interestDates).Distinct().Order().ToList();
        decimal? payment = null;
        if (o.Method == RepaymentMethod.Annuity)
        {
            var r = annualRatePercent / 100m * o.PeriodMonths / 12m;
            if (r == 0) payment = principal / o.Installments;
            else
            {
                decimal growth = 1; for (var i = 0; i < o.Installments; i++) growth *= 1 + r;
                payment = principal * r * growth / (growth - 1);
            }
            payment = Round(payment.Value);
        }
        var each = Round(principal / o.Installments);
        var rows = new List<ScheduleDraftItem>();
        var balance = principal; var previous = drawdown; decimal accrued = 0;
        var principalIndex = principalDates.Select((d, i) => (d, i)).ToDictionary(x => x.d, x => x.i);
        foreach (var due in dates)
        {
            accrued += balance * annualRatePercent / 100m * (due.DayNumber - previous.DayNumber) / days;
            previous = due;
            decimal part = 0;
            var interest = interestDates.Contains(due) ? Round(accrued) : 0;
            if (principalIndex.TryGetValue(due, out var k) && k >= o.GracePeriods)
                part = k == periods - 1 ? balance
                    : o.Method == RepaymentMethod.Annuity ? Math.Min(balance, Math.Max(0, payment!.Value - interest))
                    : Math.Min(each, balance);
            if (interestDates.Contains(due)) accrued = 0;
            if (part == 0 && interest == 0) continue;
            rows.Add(new ScheduleDraftItem(due, part, interest));
            balance -= part;
        }
        return rows;
    }
}
