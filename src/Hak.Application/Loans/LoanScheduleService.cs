using System.Text.Json;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Loans;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Loans;

public enum ScheduleStatus { Pending, Paid, Overdue }

public sealed record ScheduleRow(Guid Id, DateOnly DueDate, decimal PrincipalDue, decimal InterestDue, decimal PrincipalOpen, ScheduleStatus Status, string? Note);

/// <param name="Currency">Loại tiền của khế ước (null là tiền hạch toán); gốc, lãi và Total theo loại tiền này.</param>
/// <param name="Rate">Tỷ giá quy đổi; null khi khế ước ngoại tệ chưa giải ngân và chưa có tỷ giá đánh giá lại.</param>
/// <param name="Functional">Total quy đổi ra tiền hạch toán; null khi chưa có tỷ giá.</param>
public sealed record UpcomingRepayment(Guid LoanId, string LoanCode, DateOnly DueDate, decimal PrincipalOpen, decimal InterestDue, ScheduleStatus Status,
    string? Currency = null, decimal? Rate = 1, decimal? Functional = null)
{
    public decimal Total => PrincipalOpen + InterestDue;
}

/// <summary>
/// Lịch trả nợ gốc và lãi của khế ước (tài liệu thiết kế chu trình tài chính, bảng debt_schedules): kế toán nhập hoặc sinh lịch trả gốc đều, sửa được (có nhật ký kiểm toán).
/// Không ghi Nhật ký. Trạng thái suy ra từ số gốc đã trả đến ngày xem (các dòng nợ đã ghi sổ gắn với khế ước, trừ phần bị đảo) phân bổ theo thứ tự ngày đến hạn: Đã trả, Chờ trả, Quá hạn.
/// Lãi kỳ có gốc được coi là đã trả cùng kỳ gốc; kỳ chỉ trả lãi xét theo tiền đã trả lãi cho bên cho vay. Lãi thực tế vẫn do trích lãi hằng kỳ ghi sổ.
/// </summary>
public sealed class LoanScheduleService(HakDbContext db, AuditService audit, IClock clock)
{
    public async Task<IReadOnlyList<ScheduleDraftItem>> PreviewEqualPrincipalAsync(SessionContext ctx, Guid loanId, int installments, DateOnly firstDue, decimal? annualRatePercent)
    {
        ctx.Require(Permissions.ReportView);
        var loan = await LoadAsync(ctx, loanId);
        var rate = annualRatePercent ?? loan.Rates.Where(r => r.EffectiveFrom <= loan.StartDate).OrderBy(r => r.EffectiveFrom).LastOrDefault()?.AnnualRatePercent
                   ?? throw new DomainException(ErrorCodes.ValidationFailed, "Khế ước chưa có lãi suất; nhập lãi suất để sinh lịch.");
        return LoanScheduleCalculator.EqualPrincipal(loan.ContractAmount, installments, loan.StartDate, firstDue, rate, loan.DayCount, await DecimalsAsync(ctx.CompanyId, loan));
    }

    /// <summary>Xem trước lịch theo cách trả nợ (gốc đều, niên kim), số kỳ ân hạn gốc và kỳ trả lãi riêng; lưu bằng <see cref="SaveAsync"/>.</summary>
    public async Task<IReadOnlyList<ScheduleDraftItem>> PreviewAsync(SessionContext ctx, Guid loanId, ScheduleOptions options)
    {
        ctx.Require(Permissions.ReportView);
        var loan = await LoadAsync(ctx, loanId);
        var rate = options.AnnualRatePercent ?? loan.Rates.Where(r => r.EffectiveFrom <= loan.StartDate).OrderBy(r => r.EffectiveFrom).LastOrDefault()?.AnnualRatePercent
                   ?? throw new DomainException(ErrorCodes.ValidationFailed, "Khế ước chưa có lãi suất; nhập lãi suất để sinh lịch.");
        return LoanScheduleCalculator.Generate(loan.ContractAmount, loan.StartDate, options, rate, loan.DayCount, await DecimalsAsync(ctx.CompanyId, loan));
    }

    public async Task<IReadOnlyList<ScheduleRow>> SaveAsync(SessionContext ctx, Guid loanId, IReadOnlyList<ScheduleDraftItem> items)
    {
        ctx.Require(Permissions.LoanManage);
        if (items.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Lịch trả nợ chưa có kỳ nào.");
        if (items.Any(i => i.PrincipalDue < 0 || i.InterestDue < 0 || i.PrincipalDue + i.InterestDue == 0)) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi kỳ phải có gốc hoặc lãi, không âm.");
        if (items.Select(i => i.DueDate).Distinct().Count() != items.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi ngày đến hạn chỉ một kỳ.");
        return await db.InTransactionAsync(async () =>
        {
            var loan = await LoadAsync(ctx, loanId);
            if (loan.Status is LoanStatus.Cancelled or LoanStatus.Closed) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khế ước {loan.Code} đã tất toán hoặc hủy.");
            var dp = await DecimalsAsync(ctx.CompanyId, loan);
            if (items.Any(i => !MoneyMath.HasAtMostDecimals(i.PrincipalDue, dp) || !MoneyMath.HasAtMostDecimals(i.InterestDue, dp)))
                throw new DomainException(ErrorCodes.AmountPrecision, $"Số tiền tối đa {dp} chữ số thập phân.");
            if (items.Sum(i => i.PrincipalDue) > loan.ContractAmount)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Tổng nợ gốc theo lịch vượt số tiền khế ước {loan.ContractAmount.Vn(0)}.");
            db.LoanScheduleItems.RemoveRange(await db.LoanScheduleItems.Where(s => s.LoanId == loanId).ToListAsync());
            foreach (var i in items.OrderBy(i => i.DueDate))
                db.LoanScheduleItems.Add(new LoanScheduleItem { Id = Ids.New(), CompanyId = ctx.CompanyId, LoanId = loanId, DueDate = i.DueDate, PrincipalDue = i.PrincipalDue, InterestDue = i.InterestDue });
            await audit.AppendAsync(ctx.CompanyId, ctx, "loan.schedule_save", "loan", loanId.ToString(), new { loan.Code, periods = items.Count, principal = items.Sum(i => i.PrincipalDue), interest = items.Sum(i => i.InterestDue) });
            await db.SaveChangesAsync();
            return await ListCoreAsync(loan, clock.Today());
        });
    }

    public async Task<IReadOnlyList<ScheduleRow>> ListAsync(SessionContext ctx, Guid loanId, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        return await ListCoreAsync(await LoadAsync(ctx, loanId), asOf);
    }

    /// <summary>
    /// Các kỳ trả nợ chưa trả của khế ước đang hiệu lực (cho kế hoạch tiền): gốc còn phải trả và lãi kỳ, kể cả quá hạn. Khế ước ngoại tệ quy đổi theo tỷ giá dư Có của
    /// lần đánh giá lại gần nhất đến <paramref name="asOf"/>; chưa đánh giá lại thì theo tỷ giá nhận nợ bình quân của các lần giải ngân.
    /// </summary>
    public async Task<IReadOnlyList<UpcomingRepayment>> UpcomingAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var loans = await db.LoanContracts.AsNoTracking().Include(l => l.Rates).Where(l => l.CompanyId == ctx.CompanyId && l.Status == LoanStatus.Active).ToListAsync();
        var dp = await db.Currencies.Where(c => db.Companies.Any(x => x.Id == ctx.CompanyId && x.FunctionalCurrency == c.Code)).Select(c => c.DecimalPlaces).FirstAsync();
        var closing = loans.Any(l => l.Currency is not null) ? await ClosingRatesAsync(ctx.CompanyId, asOf) : [];
        var result = new List<UpcomingRepayment>();
        foreach (var l in loans)
        {
            var rate = l.Currency is null ? 1 : closing.TryGetValue(l.Currency, out var c) ? c : await DrawdownRateAsync(l, asOf);
            foreach (var r in await ListCoreAsync(l, asOf))
                if (r.Status != ScheduleStatus.Paid)
                    result.Add(new UpcomingRepayment(l.Id, l.Code, r.DueDate, r.PrincipalOpen, r.InterestDue, r.Status, l.Currency, rate,
                        rate is { } x ? MoneyMath.Convert(r.PrincipalOpen + r.InterestDue, x, dp) : null));
        }
        return result.OrderBy(r => r.DueDate).ToList();
    }

    /// <summary>Tỷ giá dư Có theo loại tiền của lần đánh giá lại gần nhất còn hiệu lực đến ngày xem.</summary>
    private async Task<Dictionary<string, decimal>> ClosingRatesAsync(Guid companyId, DateOnly asOf)
    {
        var runs = await db.FxRevaluationRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == FxRunStatus.Active && r.RevaluationDate <= asOf)
            .OrderByDescending(r => r.RevaluationDate).Select(r => r.RatesJson).ToListAsync();
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var rate in runs.SelectMany(json => JsonSerializer.Deserialize<List<FxRate>>(json) ?? []).Where(r => r.AccountId is null)) result.TryAdd(rate.Currency, rate.CreditBalanceRate);
        return result;
    }

    private async Task<decimal?> DrawdownRateAsync(LoanContract loan, DateOnly asOf)
    {
        var drawn = await (from k in db.LoanLinks join l in db.JournalLines on k.JournalLineId equals l.Id
                           join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                           where k.LoanId == loan.Id && v.Status == VoucherStatus.Posted && l.Side == Side.Credit && l.PostingDate <= asOf select new { l.Amount, l.ForeignAmount }).ToListAsync();
        var foreign = drawn.Sum(d => d.ForeignAmount ?? 0);
        return foreign == 0 ? null : drawn.Sum(d => d.Amount) / foreign;
    }

    private async Task<IReadOnlyList<ScheduleRow>> ListCoreAsync(LoanContract loan, DateOnly asOf)
    {
        var items = await db.LoanScheduleItems.AsNoTracking().Where(s => s.LoanId == loan.Id).OrderBy(s => s.DueDate).ToListAsync();
        // Gốc đã trả đến ngày xem: dòng trả nợ đã gắn, trừ phần bị đảo đến ngày đó (chung cách tính với dư nợ khế ước, LoanService.MovesAsync).
        // Lịch của khế ước ngoại tệ tính bằng nguyên tệ nên so với số nguyên tệ đã trả, không so với số quy đổi.
        var moves = await LoanService.MovesAsync(db, [loan.Id], asOf);
        var left = -moves.Where(m => !m.Drawdown).Sum(m => loan.Currency is null ? m.Amount : m.Foreign ?? 0);   // phân bổ dần cho các kỳ theo thứ tự đến hạn
        var interestPaid = await InterestCoveredAsync(loan, asOf);
        var rows = new List<ScheduleRow>();
        foreach (var s in items)
        {
            var paid = Math.Min(Math.Max(left, 0), s.PrincipalDue); left -= paid;
            var open = s.PrincipalDue - paid;
            // Kỳ có gốc: đã trả khi trả đủ gốc (lãi coi như trả cùng gốc). Kỳ chỉ trả lãi (ân hạn gốc): đã trả khi tiền trả lãi cho bên cho vay đã phủ đến kỳ đó.
            var settled = s.PrincipalDue > 0 ? open == 0 : interestPaid.Contains(s.Id);
            var status = settled ? ScheduleStatus.Paid : s.DueDate < asOf ? ScheduleStatus.Overdue : ScheduleStatus.Pending;
            rows.Add(new ScheduleRow(s.Id, s.DueDate, s.PrincipalDue, s.InterestDue, open, status, s.Note));
        }
        return rows;
    }

    /// <summary>
    /// Các kỳ đã được phủ tiền lãi: số đã trả lãi (dòng Nợ TK lãi vay phải trả của bên cho vay, cùng loại tiền, đã ghi sổ đến ngày xem, trừ phần bị đảo đến ngày đó)
    /// chia dần cho tiền lãi của các kỳ theo thứ tự đến hạn. Các khế ước cùng bên cho vay, cùng TK lãi phải trả và loại tiền dùng chung một số đã trả nên xếp chung một hàng.
    /// </summary>
    private async Task<HashSet<Guid>> InterestCoveredAsync(LoanContract loan, DateOnly asOf)
    {
        var siblings = await db.LoanContracts.AsNoTracking()
            .Where(l => l.CompanyId == loan.CompanyId && l.LenderId == loan.LenderId && l.AccruedInterestAccountId == loan.AccruedInterestAccountId && l.Currency == loan.Currency && l.Status != LoanStatus.Cancelled)
            .Select(l => new { l.Id, l.Code }).ToListAsync();
        var codes = siblings.ToDictionary(l => l.Id, l => l.Code);
        var ids = codes.Keys.ToList();
        var schedule = (await db.LoanScheduleItems.AsNoTracking().Where(s => ids.Contains(s.LoanId) && s.InterestDue > 0).Select(s => new { s.Id, s.LoanId, s.DueDate, s.InterestDue }).ToListAsync())
            .OrderBy(s => s.DueDate).ThenBy(s => codes[s.LoanId], StringComparer.Ordinal).ToList();
        var covered = new HashSet<Guid>();
        if (schedule.Count == 0) return covered;
        var paid = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                          where l.CompanyId == loan.CompanyId && l.AccountId == loan.AccruedInterestAccountId && l.PartnerId == loan.LenderId && l.ForeignCurrency == loan.Currency
                                && l.Side == Side.Debit && l.PostingDate <= asOf && v.ReversesVoucherId == null && (v.Status == VoucherStatus.Posted || v.Status == VoucherStatus.Reversed)
                          select new { v.Id, l.Amount, l.ForeignAmount }).ToListAsync();
        var vouchers = paid.Select(p => (Guid?)p.Id).Distinct().ToList();
        var reversedBy = (await (from r in db.Vouchers join re in db.JournalEntries on r.Id equals re.VoucherId
                                 where vouchers.Contains(r.ReversesVoucherId) && re.PostingDate <= asOf select r.ReversesVoucherId).ToListAsync()).ToHashSet();
        var left = paid.Where(p => !reversedBy.Contains(p.Id)).Sum(p => loan.Currency is null ? p.Amount : p.ForeignAmount ?? 0);
        foreach (var s in schedule)
        {
            if (left < s.InterestDue) break;
            left -= s.InterestDue;
            covered.Add(s.Id);
        }
        return covered;
    }

    private async Task<LoanContract> LoadAsync(SessionContext ctx, Guid loanId)
        => await db.LoanContracts.AsNoTracking().Include(l => l.Rates).FirstOrDefaultAsync(l => l.Id == loanId && l.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Khế ước không tồn tại.");

    private async Task<int> DecimalsAsync(Guid companyId, LoanContract loan)
    {
        var code = loan.Currency ?? (await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId)).FunctionalCurrency;
        return await db.Currencies.Where(c => c.Code == code).Select(c => c.DecimalPlaces).FirstAsync();
    }
}
