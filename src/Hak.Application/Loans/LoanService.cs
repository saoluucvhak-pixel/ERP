using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Books;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Loans;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Loans;

public sealed record LoanInput(string Code, string Description, Guid LenderId, Guid PrincipalAccountId, Guid InterestExpenseAccountId,
    Guid AccruedInterestAccountId, decimal ContractAmount, DateOnly StartDate, DateOnly MaturityDate, decimal AnnualRatePercent,
    DayCountBasis DayCount = DayCountBasis.Actual365, string? Currency = null, DateOnly? InterestFrom = null, bool IsRelatedParty = false);

/// <summary>Vốn hóa lãi vay vào công trình xây dựng cơ bản dở dang: công trình, tài khoản ghi Nợ, tỷ lệ % lãi được vốn hóa, khoảng ngày đủ điều kiện (trống là không giới hạn đầu, cuối).</summary>
/// <param name="Capitalized">Tổng lãi đã vốn hóa của các lần trích lãi còn hiệu lực.</param>
public sealed record LoanTermsView(Guid Id, string Code, long RowVersion, bool IsRelatedParty, Guid? ConstructionProjectId, Guid? CapitalizationAccountId, decimal? CapitalizationPercent,
    DateOnly? CapitalizeFrom, DateOnly? CapitalizeTo, decimal Capitalized);

public sealed record CapitalizationInput(Guid ConstructionProjectId, Guid AccountId, decimal Percent, DateOnly? From = null, DateOnly? To = null);

public sealed record LoanRegisterRow(Guid Id, string Code, string Description, string LenderCode, string AccountCode, string? Currency, LoanStatus Status,
    decimal ContractAmount, decimal Drawn, decimal Repaid, decimal Outstanding, decimal? OutstandingForeign, decimal? CurrentRatePercent,
    DateOnly MaturityDate, bool DueWithin12Months, decimal InterestAccrued);

/// <summary>Sổ chi tiết tiền vay của một khế ước (S34). Số dư có dấu: dương là dư Nợ, âm là dư Có. DueDate chỉ có ở dòng nhận vay.</summary>
public sealed record LoanBookRow(DateOnly PostingDate, DateOnly DocumentDate, string VoucherNumber, Guid VoucherId, string? Description, string CounterAccounts, DateOnly? DueDate, decimal Debit, decimal Credit);
public sealed record LoanBook(string Code, string Description, string AccountCode, string AccountName, string LenderCode, string LenderName, string? Currency, DateOnly StartDate, DateOnly MaturityDate, decimal? AnnualRatePercent,
    decimal OpeningBalance, IReadOnlyList<LoanBookRow> Rows, decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance);

public sealed record LoanCandidate(Guid JournalLineId, string VoucherNumber, DateOnly PostingDate, string Side, decimal Amount, decimal? ForeignAmount, string? Description);

/// <summary>Phần trên tài khoản vay chưa gắn khế ước: đối tượng không có khế ước trên tài khoản đó, hoặc dòng không có đối tượng (PartnerId null).</summary>
public sealed record LoanOutsideRow(Guid AccountId, string AccountCode, Guid? PartnerId, string? PartnerCode, decimal Balance, int Lines);
/// <param name="Difference">Sổ cái trừ dư nợ gốc sau điều chỉnh tỷ giá (<see cref="AdjustedRegister"/>).</param>
public sealed record LoanReconcileRow(Guid AccountId, string AccountCode, Guid LenderId, string LenderCode, decimal LedgerBalance, decimal RegisterBalance,
    decimal RevaluationAdjustments, decimal Difference)
{
    /// <summary>Dư nợ gốc trên khế ước cộng điều chỉnh do đánh giá lại tỷ giá: số phải bằng sổ cái.</summary>
    public decimal AdjustedRegister => RegisterBalance + RevaluationAdjustments;

    /// <summary>
    /// Một câu mô tả dùng chung cho trung tâm đối chiếu và bảng kiểm đóng kỳ: gốc, điều chỉnh tỷ giá, số sau điều chỉnh, sổ cái, chênh lệch.
    /// Ví dụ gốc 100, điều chỉnh 5, sổ 108: chênh 3 (không phải 8).
    /// </summary>
    public string Describe() => RevaluationAdjustments == 0
        ? $"TK {AccountCode}, {LenderCode}: dư nợ gốc trên khế ước {RegisterBalance.Vn()}, sổ cái {LedgerBalance.Vn()}, chênh {Difference.Vn()}"
        : $"TK {AccountCode}, {LenderCode}: dư nợ gốc trên khế ước {RegisterBalance.Vn()}, điều chỉnh tỷ giá {RevaluationAdjustments.Vn()}, sau điều chỉnh {AdjustedRegister.Vn()}, sổ cái {LedgerBalance.Vn()}, chênh {Difference.Vn()}";
}

/// <summary>
/// Loans (master prompt: LOAN). Drawdowns and repayments are posted vouchers linked to the contract, never booked twice. The
/// principal account must not be an open-item account (loans are tracked per contract here). Interest is accrued by a
/// company-wide run per period, in period order: daily principal × rate of the day ÷ basis, rounded once per period. Foreign
/// loans accrue interest in the loan currency, converted at the rate entered for the run; the accrued interest line carries
/// the foreign amount so it is revalued and paid like any foreign item.
/// </summary>
public sealed class LoanService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string LoanSource = "HAK.LOAN";

    // ------------------------------------------------------------------ contracts

    public async Task<LoanContract> CreateAsync(SessionContext ctx, LoanInput input)
    {
        ctx.Require(Permissions.LoanManage);
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Description))
            throw new DomainException(ErrorCodes.ValidationFailed, "Số khế ước và nội dung bắt buộc.");
        if (input.ContractAmount <= 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Hạn mức / số tiền vay phải lớn hơn 0.");
        if (input.MaturityDate < input.StartDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày đáo hạn không được trước ngày bắt đầu.");
        var interestFrom = input.InterestFrom ?? input.StartDate;
        if (interestFrom < input.StartDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày bắt đầu tính lãi không được trước ngày bắt đầu khế ước.");
        if (input.AnnualRatePercent is < 0 or > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Lãi suất năm phải từ 0 đến 100%.");
        return await db.InTransactionAsync(async () =>
        {
            var code = input.Code.Trim();
            if (await db.LoanContracts.AnyAsync(l => l.CompanyId == ctx.CompanyId && l.Code == code))
                throw new DomainException(ErrorCodes.DuplicateCode, $"Khế ước {code} đã tồn tại.");
            if (!await db.BusinessPartners.AnyAsync(p => p.Id == input.LenderId && p.CompanyId == ctx.CompanyId))
                throw new DomainException(ErrorCodes.PartnerWrongCompany, "Bên cho vay không tồn tại.");
            var principal = await PostableAccountAsync(ctx, input.PrincipalAccountId);
            if (principal.OpenItemNature != OpenItemNature.None || principal.CashKind != CashKind.None)
                throw new DomainException(ErrorCodes.ValidationFailed, $"TK {principal.Code} không dùng làm TK gốc vay (không phải tiền, không theo dõi công nợ theo chứng từ — khoản vay được theo dõi theo khế ước).");
            await PostableAccountAsync(ctx, input.InterestExpenseAccountId);
            await PostableAccountAsync(ctx, input.AccruedInterestAccountId);
            var functional = await db.Companies.Where(c => c.Id == ctx.CompanyId).Select(c => c.FunctionalCurrency).FirstAsync();
            var currency = string.IsNullOrWhiteSpace(input.Currency) || input.Currency.Trim().ToUpperInvariant() == functional ? null : input.Currency.Trim().ToUpperInvariant();
            if (currency is not null && !await db.Currencies.AnyAsync(c => c.Code == currency))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Loại tiền {currency} chưa có trong danh mục.");

            var loan = new LoanContract
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, Description = input.Description.Trim(), LenderId = input.LenderId,
                PrincipalAccountId = principal.Id, InterestExpenseAccountId = input.InterestExpenseAccountId, AccruedInterestAccountId = input.AccruedInterestAccountId,
                Currency = currency, ContractAmount = input.ContractAmount, StartDate = input.StartDate, MaturityDate = input.MaturityDate,
                InterestFrom = interestFrom, DayCount = input.DayCount, IsRelatedParty = input.IsRelatedParty, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1,
            };
            loan.Rates.Add(new LoanRate
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, LoanId = loan.Id, EffectiveFrom = input.StartDate, AnnualRatePercent = input.AnnualRatePercent,
                Note = "Lãi suất ban đầu theo khế ước", CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            });
            db.LoanContracts.Add(loan);
            await audit.AppendAsync(ctx.CompanyId, ctx, "loan.create", "loan", loan.Id.ToString(), input, loan.RowVersion);
            await db.SaveChangesAsync();
            return loan;
        });
    }

    /// <summary>
    /// Khai khoản vay liên kết và vốn hóa lãi vay của khế ước (null là không vốn hóa). Làm được cả khi khế ước đã hiệu lực: chỉ áp dụng cho các lần trích lãi sau,
    /// lần đã trích giữ phần đã vốn hóa của nó. Tài khoản nhận phải thuộc nhóm xây dựng cơ bản dở dang để sổ chi tiết công trình (S52) thấy được.
    /// </summary>
    public async Task<LoanContract> SetTermsAsync(SessionContext ctx, Guid loanId, bool isRelatedParty, CapitalizationInput? capitalization, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.LoanManage);
        return await db.InTransactionAsync(async () =>
        {
            var loan = await LoadAsync(ctx, loanId, true);
            RowVersionCheck.Require(expectedRowVersion, loan.RowVersion, $"Khế ước {loan.Code}");
            if (loan.Status is LoanStatus.Cancelled or LoanStatus.Closed) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khế ước {loan.Code} đã tất toán hoặc hủy.");
            if (capitalization is { } c)
            {
                if (c.Percent <= 0 || c.Percent > 100 || !MoneyMath.HasAtMostDecimals(c.Percent, MoneyMath.StorageScale))
                    throw new DomainException(ErrorCodes.ValidationFailed, "Tỷ lệ lãi vay được vốn hóa lớn hơn 0 và không quá 100% (tối đa 4 chữ số lẻ).");
                if (c.From is { } f && c.To is { } t && t < f) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày kết thúc vốn hóa không được trước ngày bắt đầu.");
                var project = await db.ConstructionProjects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == c.ConstructionProjectId && p.CompanyId == ctx.CompanyId)
                              ?? throw new DomainException(ErrorCodes.NotFound, "Công trình không tồn tại.");
                if (project.CompletedOn is { } done && c.From is { } start && start > done)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Công trình {project.Code} đã hoàn thành ngày {done.Vn()}; không vốn hóa lãi vay sau ngày đó.");
                var account = await PostableAccountAsync(ctx, c.AccountId);
                if (!(await Books.ConstructionService.FamilyAsync(db, clock, ctx.CompanyId, clock.Today())).Contains(account.Id))
                    throw new DomainException(ErrorCodes.ValidationFailed, $"TK {account.Code} không thuộc nhóm xây dựng cơ bản dở dang; chọn tài khoản chi phí xây dựng của công trình.");
            }
            loan.IsRelatedParty = isRelatedParty;
            (loan.ConstructionProjectId, loan.CapitalizationAccountId, loan.CapitalizationPercent, loan.CapitalizeFrom, loan.CapitalizeTo) =
                capitalization is { } x ? (x.ConstructionProjectId, x.AccountId, x.Percent, x.From, x.To) : ((Guid?)null, (Guid?)null, (decimal?)null, (DateOnly?)null, (DateOnly?)null);
            loan.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "loan.terms", "loan", loan.Id.ToString(), new { loan.Code, isRelatedParty, capitalization }, loan.RowVersion);
            await db.SaveChangesAsync();
            return loan;
        });
    }

    public async Task<LoanTermsView> TermsAsync(SessionContext ctx, Guid loanId)
    {
        ctx.Require(Permissions.ReportView);
        var l = await LoadAsync(ctx, loanId, false);
        var entries = await db.LoanInterestEntries.AsNoTracking().Where(e => e.LoanId == loanId && e.VoidedAt == null).Select(e => e.CapitalizedAmount).ToListAsync();
        return new LoanTermsView(l.Id, l.Code, l.RowVersion, l.IsRelatedParty, l.ConstructionProjectId, l.CapitalizationAccountId, l.CapitalizationPercent, l.CapitalizeFrom, l.CapitalizeTo, entries.Sum());
    }

    public async Task<LoanContract> ActivateAsync(SessionContext ctx, Guid loanId)
    {
        ctx.Require(Permissions.LoanManage);
        return await db.InTransactionAsync(async () =>
        {
            var loan = await LoadAsync(ctx, loanId, tracking: true);
            if (loan.Status != LoanStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khế ước đang ở trạng thái {loan.Status}.");
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            if (company.RequireDistinctApprover && loan.CreatedBy == ctx.UserId)
                throw new DomainException(ErrorCodes.SodViolation, "Người duyệt khế ước phải khác người lập.");
            var last = await LastActiveRunAsync(ctx.CompanyId);
            if (last is not null && loan.InterestFrom <= last.PeriodEnd)
                throw new DomainException(ErrorCodes.PeriodAccrued,
                    $"Đã trích lãi đến {last.PeriodEnd:dd/MM/yyyy}; ngày bắt đầu tính lãi phải sau ngày đó, hoặc hủy các lần trích lãi từ kỳ của khế ước.");
            loan.Status = LoanStatus.Active;
            loan.ActivatedAt = clock.UtcNow;
            loan.ActivatedBy = ctx.UserId;
            loan.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "loan.activate", "loan", loan.Id.ToString(), null, loan.RowVersion);
            await db.SaveChangesAsync();
            return loan;
        });
    }

    public async Task CancelDraftAsync(SessionContext ctx, Guid loanId, string reason)
    {
        ctx.Require(Permissions.LoanManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy khế ước.");
        await db.InTransactionAsync(async () =>
        {
            var loan = await LoadAsync(ctx, loanId, tracking: true);
            if (loan.Status != LoanStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ hủy được khế ước nháp.");
            loan.Status = LoanStatus.Cancelled;
            loan.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "loan.cancel", "loan", loan.Id.ToString(), new { reason }, loan.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Rate change from a date (floating rate, renegotiation). Only after the last accrued period, so booked interest never changes.</summary>
    public async Task<LoanRate> AddRateAsync(SessionContext ctx, Guid loanId, DateOnly effectiveFrom, decimal annualRatePercent, string note)
    {
        ctx.Require(Permissions.LoanManage);
        if (string.IsNullOrWhiteSpace(note)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi căn cứ thay đổi lãi suất (phụ lục, thông báo của bên cho vay…).");
        if (annualRatePercent is < 0 or > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Lãi suất năm phải từ 0 đến 100%.");
        return await db.InTransactionAsync(async () =>
        {
            var loan = await LoadAsync(ctx, loanId, tracking: false);
            if (loan.Status is not (LoanStatus.Draft or LoanStatus.Active)) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khế ước đang ở trạng thái {loan.Status}.");
            if (effectiveFrom < loan.StartDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày hiệu lực không được trước ngày bắt đầu khế ước.");
            if (loan.Rates.Any(r => r.EffectiveFrom == effectiveFrom)) throw new DomainException(ErrorCodes.DuplicateCode, "Đã có lãi suất hiệu lực từ ngày này.");
            var accruedTo = await AccruedToAsync(loan.Id);
            if (accruedTo is { } end && effectiveFrom <= end)
                throw new DomainException(ErrorCodes.PeriodAccrued, $"Đã trích lãi khế ước này đến {end:dd/MM/yyyy}; lãi suất mới phải hiệu lực sau ngày đó (hoặc hủy các lần trích lãi trước).");
            var rate = new LoanRate
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, LoanId = loan.Id, EffectiveFrom = effectiveFrom, AnnualRatePercent = annualRatePercent,
                Note = note.Trim(), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            db.LoanRates.Add(rate);
            await audit.AppendAsync(ctx.CompanyId, ctx, "loan.rate", "loan", loan.Id.ToString(), new { effectiveFrom, annualRatePercent, note });
            await db.SaveChangesAsync();
            return rate;
        });
    }

    /// <summary>Links posted drawdowns (credits) / repayments (debits) on the principal account for the lender to the contract.</summary>
    public async Task LinkAsync(SessionContext ctx, Guid loanId, IReadOnlyList<Guid> journalLineIds)
    {
        ctx.Require(Permissions.LoanManage);
        if (journalLineIds.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ít nhất một bút toán giải ngân / trả nợ.");
        await db.InTransactionAsync(async () =>
        {
            var loan = await LoadAsync(ctx, loanId, tracking: false);
            if (loan.Status != LoanStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ gắn giải ngân / trả nợ cho khế ước đang hiệu lực.");
            var lines = await (from l in db.JournalLines
                               join e in db.JournalEntries on l.JournalEntryId equals e.Id
                               join v in db.Vouchers on e.VoucherId equals v.Id
                               where journalLineIds.Contains(l.Id) && l.CompanyId == ctx.CompanyId
                               select new { l.Id, l.AccountId, l.PartnerId, l.ForeignCurrency, l.ForeignAmount, l.Amount, l.Side, l.PostingDate, v.Status, v.Number, v.ReversesVoucherId }).AsNoTracking().ToListAsync();
            if (lines.Count != journalLineIds.Distinct().Count()) throw new DomainException(ErrorCodes.NotFound, "Có bút toán không tồn tại.");
            var accruedTo = (await LastActiveRunAsync(ctx.CompanyId))?.PeriodEnd;
            foreach (var l in lines)
            {
                if (l.ReversesVoucherId is not null)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ {l.Number} là bút toán đảo, không phải giải ngân / trả nợ.");
                if (l.Status != VoucherStatus.Posted)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ {l.Number} không còn hiệu lực (đã đảo).");
                if (l.AccountId != loan.PrincipalAccountId || l.PartnerId != loan.LenderId)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng của chứng từ {l.Number} không phải TK gốc vay của bên cho vay trong khế ước.");
                if (l.ForeignCurrency != loan.Currency || (loan.Currency is not null && l.ForeignAmount is null))
                    throw new DomainException(ErrorCodes.CurrencyMismatch, $"Dòng của chứng từ {l.Number} không cùng loại tiền với khế ước.");
                if (l.PostingDate < loan.StartDate)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ {l.Number} trước ngày bắt đầu khế ước.");
                if (accruedTo is { } end && l.PostingDate <= end && loan.InterestFrom <= end)
                    throw new DomainException(ErrorCodes.PeriodAccrued, $"Chứng từ {l.Number} thuộc kỳ đã trích lãi (đến {end:dd/MM/yyyy}); hủy lần trích lãi đó trước để tính lại lãi.");
            }
            if (await db.LoanLinks.AnyAsync(k => journalLineIds.Contains(k.JournalLineId)))
                throw new DomainException(ErrorCodes.DuplicateSource, "Có bút toán đã gắn vào khế ước khác.");
            // Dư nợ gốc không được vượt số tiền khế ước ở bất kỳ ngày nào (khế ước ngoại tệ so bằng nguyên tệ). Chỉ chặn khi lần gắn này làm dư nợ cao nhất tăng lên quá
            // hạn mức, để dữ liệu cũ đã vượt vẫn gắn được khoản trả nợ.
            var existing = (await MovesAsync([loan.Id], DateOnly.MaxValue)).Select(m => (m.Date, Amount: loan.Currency is null ? m.Amount : m.Foreign ?? 0)).ToList();
            var added = lines.DistinctBy(l => l.Id).Select(l => (Date: l.PostingDate, Amount: (l.Side == Side.Credit ? 1 : -1) * (loan.Currency is null ? l.Amount : l.ForeignAmount ?? 0))).ToList();
            var (peakBefore, _) = PeakOutstanding(existing);
            var (peakAfter, peakDate) = PeakOutstanding([.. existing, .. added]);
            if (peakAfter > loan.ContractAmount && peakAfter > peakBefore)
                throw new DomainException(ErrorCodes.ValidationFailed,
                    $"Gắn các bút toán này thì dư nợ gốc ngày {peakDate:dd/MM/yyyy} là {peakAfter.Vn(loan.Currency is null ? 0 : 2)}{(loan.Currency is null ? "" : " " + loan.Currency)}, vượt số tiền khế ước {loan.ContractAmount.Vn(loan.Currency is null ? 0 : 2)}. Kiểm tra lại bút toán giải ngân, hoặc ký phụ lục tăng hạn mức rồi lập khế ước mới cho phần vượt.");
            foreach (var id in journalLineIds.Distinct())
                db.LoanLinks.Add(new LoanLink { Id = Ids.New(), CompanyId = ctx.CompanyId, LoanId = loan.Id, JournalLineId = id, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
            await audit.AppendAsync(ctx.CompanyId, ctx, "loan.link", "loan", loan.Id.ToString(), new { journalLineIds });
            await db.SaveChangesAsync();
        });
    }

    public async Task<LoanContract> CloseAsync(SessionContext ctx, Guid loanId)
    {
        ctx.Require(Permissions.LoanManage);
        return await db.InTransactionAsync(async () =>
        {
            var loan = await LoadAsync(ctx, loanId, tracking: true);
            if (loan.Status != LoanStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Khế ước đang ở trạng thái {loan.Status}.");
            var moves = await MovesAsync([loan.Id], DateOnly.MaxValue);
            var outstanding = moves.Where(m => m.LoanId == loan.Id).Sum(m => loan.Currency is null ? m.Amount : m.Foreign ?? 0);
            if (outstanding != 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Khế ước còn dư nợ gốc {outstanding}; không tất toán được.");
            // Bắt buộc trích lãi đến kỳ chứa ngày trả gốc cuối trước khi tất toán (chị chốt 21/10/2026): đóng sớm sẽ mất lãi các ngày cuối.
            var lastMove = moves.Where(m => m.LoanId == loan.Id).Select(m => (DateOnly?)m.Date).Max();
            if (lastMove is { } lastRepayment)
            {
                // Lấy lần trích lãi gần nhất của công ty, không lấy dòng lãi của khế ước: kỳ có lãi bằng 0 (trả gốc ngay ngày đầu kỳ) vẫn là kỳ đã trích.
                var accruedTo = (await LastActiveRunAsync(ctx.CompanyId))?.PeriodEnd;
                if (accruedTo is null || accruedTo < lastRepayment)
                    throw new DomainException(ErrorCodes.InterestPending,
                        $"Chưa trích lãi đến kỳ chứa ngày trả gốc cuối {lastRepayment:dd/MM/yyyy} (đã trích đến {(accruedTo is { } d ? d.ToString("dd/MM/yyyy") : "chưa trích")}); trích lãi kỳ đó rồi mới tất toán khế ước.");
            }
            loan.Status = LoanStatus.Closed;
            loan.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "loan.close", "loan", loan.Id.ToString(), null, loan.RowVersion);
            await db.SaveChangesAsync();
            return loan;
        });
    }

    public async Task<IReadOnlyList<LoanCandidate>> CandidatesAsync(SessionContext ctx, Guid loanId)
    {
        ctx.Require(Permissions.ReportView);
        var loan = await LoadAsync(ctx, loanId, tracking: false);
        var linked = db.LoanLinks.Select(k => k.JournalLineId);
        var rows = await (from l in db.JournalLines
                          join e in db.JournalEntries on l.JournalEntryId equals e.Id
                          join v in db.Vouchers on e.VoucherId equals v.Id
                          where l.CompanyId == ctx.CompanyId && l.AccountId == loan.PrincipalAccountId && l.PartnerId == loan.LenderId
                                && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null && l.ForeignCurrency == loan.Currency && !linked.Contains(l.Id) && l.PostingDate >= loan.StartDate
                          orderby l.PostingDate, e.VoucherNumber
                          select new { l.Id, e.VoucherNumber, l.PostingDate, l.Side, l.Amount, l.ForeignAmount, l.Description }).AsNoTracking().ToListAsync();
        return rows.Where(r => loan.Currency is null || r.ForeignAmount is not null)
            .Select(r => new LoanCandidate(r.Id, r.VoucherNumber, r.PostingDate, r.Side == Side.Credit ? "Giải ngân" : "Trả gốc", r.Amount, r.ForeignAmount, r.Description)).ToList();
    }

    // ------------------------------------------------------------------ interest runs

    public async Task<LoanInterestRun> AccrueAsync(SessionContext ctx, Guid periodId, IReadOnlyList<FxRate>? rates = null)
    {
        ctx.Require(Permissions.VoucherPost);
        rates ??= [];
        return await db.InTransactionAsync(async () =>
        {
            var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
                         ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
            if (period.Status == PeriodStatus.Locked) throw new DomainException(ErrorCodes.PeriodLocked, $"Kỳ {period.StartDate:MM/yyyy} đã khóa sổ.");
            var last = await LastActiveRunAsync(ctx.CompanyId);
            if (last is not null && last.PeriodStart >= period.StartDate)
                throw new DomainException(ErrorCodes.PeriodAccrued, $"Đã trích lãi đến {last.PeriodEnd:dd/MM/yyyy}; hủy từ kỳ gần nhất nếu cần trích lại.");
            if (last is not null && last.PeriodEnd.AddDays(1) != period.StartDate)
                throw new DomainException(ErrorCodes.InterestPending, $"Chưa trích lãi kỳ trước (đã trích đến {last.PeriodEnd:dd/MM/yyyy}); trích theo thứ tự kỳ.");

            var loans = await db.LoanContracts.AsNoTracking().Include(l => l.Rates)
                .Where(l => l.CompanyId == ctx.CompanyId && l.Status == LoanStatus.Active && l.InterestFrom <= period.EndDate).OrderBy(l => l.Code).ToListAsync();
            var moves = await MovesAsync(loans.Select(l => l.Id).ToList(), period.EndDate);
            if (last is null && loans.FirstOrDefault(l => l.InterestFrom < period.StartDate && HadBalanceBefore(moves.Where(m => m.LoanId == l.Id).Select(m => (m.Date, m.Amount)), period.StartDate)) is { } early)
                throw new DomainException(ErrorCodes.InterestPending,
                    $"Khế ước {early.Code} có dư nợ tính lãi từ {early.InterestFrom:dd/MM/yyyy}; lần trích lãi đầu tiên phải từ kỳ chứa ngày đó.");

            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            var decimals = await db.Currencies.AsNoTracking().ToDictionaryAsync(c => c.Code, c => c.DecimalPlaces);
            var funcDp = decimals[company.FunctionalCurrency];
            var byCurrency = rates.ToDictionary(r => r.Currency.ToUpperInvariant());
            var run = new LoanInterestRun
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, PeriodId = period.Id, PeriodStart = period.StartDate, PeriodEnd = period.EndDate,
                RatesJson = JsonSerializer.Serialize(rates), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            db.LoanInterestRuns.Add(run);
            var gl = new List<VoucherLineInput>();
            var result = new List<object>();
            var dues = await InterestDueDatesAsync(loans, period.EndDate);
            var projectIds = loans.Where(l => l.ConstructionProjectId is not null).Select(l => l.ConstructionProjectId!.Value).Distinct().ToList();
            var projects = await db.ConstructionProjects.AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            // Công trình đã bàn giao hết thành tài sản thì không vốn hóa thêm sau ngày bàn giao: phần đó không còn tài sản dở dang để nhận, sẽ nằm treo trên 241.
            var handedOver = new Dictionary<Guid, DateOnly?>();
            foreach (var built in projectIds) handedOver[built] = await Books.ConstructionHandoverService.HandedOverOnAsync(db, clock, ctx.CompanyId, built);
            var capitalized = new List<(LoanContract Loan, string Label, decimal Amount)>();
            foreach (var loan in loans)
            {
                var from = loan.InterestFrom > period.StartDate ? loan.InterestFrom : period.StartDate;
                var due = dues.GetValueOrDefault(loan.Id, loan.MaturityDate);
                var own = moves.Where(m => m.LoanId == loan.Id).Select(m => (m.Date, loan.Currency is null ? m.Amount : m.Foreign ?? 0)).ToList();
                var interest = InterestCalculator.Accrue(own, loan.Rates.Select(r => (r.EffectiveFrom, r.AnnualRatePercent)).ToList(), from, period.EndDate, loan.DayCount,
                    loan.Currency is null ? funcDp : decimals[loan.Currency]);
                if (interest <= 0) continue;
                decimal amount = interest;
                decimal? foreign = null;
                var label = $"Lãi vay {loan.Code} {from:dd/MM}–{period.EndDate:dd/MM/yyyy}";
                var loanDp = loan.Currency is null ? funcDp : decimals[loan.Currency];
                // Phần lãi của những ngày đủ điều kiện vốn hóa (trong khoảng đã khai, không sau ngày công trình hoàn thành hoặc đã bàn giao hết) nhân tỷ lệ vốn hóa, tính bằng loại tiền của khế ước.
                var capitalizedLoan = 0m;
                ConstructionProject? project = null;
                if (loan is { ConstructionProjectId: { } pid, CapitalizationAccountId: not null, CapitalizationPercent: { } pct } && projects.TryGetValue(pid, out project))
                {
                    var start = loan.CapitalizeFrom is { } cf && cf > from ? cf : from;
                    if (project.StartedOn is { } ps && ps > start) start = ps;
                    var handed = handedOver.GetValueOrDefault(pid);
                    var end = new[] { period.EndDate, loan.CapitalizeTo ?? period.EndDate, project.CompletedOn ?? period.EndDate, handed ?? period.EndDate }.Min();
                    if (start <= end)
                    {
                        // Còn ngày đủ điều kiện trước ngày bàn giao nhưng công trình đã thành tài sản: ghi vào 241 sẽ treo, ghi chi phí thì thiếu nguyên giá. Người dùng chọn cách xử lý.
                        if (handed is { } handedOn)
                            throw new DomainException(ErrorCodes.InvalidStateTransition, $"Công trình {project.Code} đã bàn giao hết thành tài sản ngày {handedOn:dd/MM/yyyy}; lãi vay khế ước {loan.Code} từ {start:dd/MM/yyyy} đến {end:dd/MM/yyyy} không còn chi phí dở dang để vốn hóa vào. "
                                + $"Hủy bàn giao, trích lãi rồi lập lại biên bản; hoặc khai lại điều khoản vốn hóa của khế ước đến trước ngày {start:dd/MM/yyyy} để phần lãi này vào chi phí.");
                        var eligible = start == from && end == period.EndDate ? interest
                            : InterestCalculator.Accrue(own, loan.Rates.Select(r => (r.EffectiveFrom, r.AnnualRatePercent)).ToList(), start, end, loan.DayCount, loanDp);
                        capitalizedLoan = Math.Min(interest, MoneyMath.Round(eligible * pct / 100m, loanDp));
                    }
                }
                decimal? rate = null;
                if (loan.Currency is { } cur)
                {
                    if (!byCurrency.TryGetValue(cur, out var r)) throw new DomainException(ErrorCodes.ValidationFailed, $"Thiếu tỷ giá {cur} để quy đổi lãi vay khế ước {loan.Code}.");
                    foreign = interest;
                    rate = r.CreditBalanceRate;
                    amount = MoneyMath.Convert(interest, r.CreditBalanceRate, funcDp);
                }
                var capital = capitalizedLoan == 0 ? 0 : capitalizedLoan == interest ? amount : Math.Min(amount, rate is { } x ? MoneyMath.Convert(capitalizedLoan, x, funcDp) : capitalizedLoan);
                var capitalLabel = $"Vốn hóa lãi vay {loan.Code} {from:dd/MM}–{period.EndDate:dd/MM/yyyy} vào công trình {project?.Code}";
                if (capital > 0) gl.Add(new VoucherLineInput(loan.CapitalizationAccountId!.Value, Side.Debit, capital, Description: capitalLabel));
                if (amount - capital > 0) gl.Add(new VoucherLineInput(loan.InterestExpenseAccountId, Side.Debit, amount - capital, Description: label));
                gl.Add(loan.Currency is { } code
                    ? new VoucherLineInput(loan.AccruedInterestAccountId, Side.Credit, amount, loan.LenderId, code, interest, rate, label, due)
                    : new VoucherLineInput(loan.AccruedInterestAccountId, Side.Credit, amount, loan.LenderId, Description: label, DueDate: due));
                if (capital > 0) capitalized.Add((loan, capitalLabel, capital));
                db.LoanInterestEntries.Add(new LoanInterestEntry
                {
                    Id = Ids.New(), CompanyId = ctx.CompanyId, LoanId = loan.Id, RunId = run.Id, PeriodStart = from, PeriodEnd = period.EndDate,
                    Amount = amount, ForeignAmount = foreign, CapitalizedAmount = capital, CreatedAt = clock.UtcNow,
                });
                result.Add(new { loan = loan.Code, from, to = period.EndDate, interest, amount, capitalized = capital });
            }
            if (gl.Count > 0)
            {
                var v = await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.LoanInterest, period.EndDate, period.EndDate,
                    $"Trích lãi vay kỳ {period.StartDate:MM/yyyy}", gl, SourceSystem: LoanSource, SourceId: run.Id.ToString()));
                run.VoucherId = v.Id;
                // Phần vốn hóa phân loại ngay vào công trình (nội dung chi khác) để sổ chi tiết công trình khớp sổ cái; hủy lần trích thì chứng từ đảo theo phân loại này.
                if (capitalized.Count > 0)
                {
                    var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == v.Id && l.Side == Side.Debit select l).AsNoTracking().ToListAsync();
                    foreach (var (loan, text, capital) in capitalized)
                    {
                        var line = lines.First(l => l.AccountId == loan.CapitalizationAccountId && l.Description == text && l.Amount == capital);
                        db.ConstructionCosts.Add(new ConstructionCost { Id = Ids.New(), CompanyId = ctx.CompanyId, JournalLineId = line.Id, ProjectId = loan.ConstructionProjectId!.Value,
                            Kind = ConstructionCostKind.Other, Amount = capital, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
                    }
                }
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "loan.accrue", "loan_interest_run", run.Id.ToString(), new { period = period.StartDate, rates, result });
            await db.SaveChangesAsync();
            return run;
        });
    }

    public async Task ReverseRunAsync(SessionContext ctx, Guid runId, string reason)
    {
        ctx.Require(Permissions.VoucherReverse);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy lần trích lãi.");
        await db.InTransactionAsync(async () =>
        {
            var run = await db.LoanInterestRuns.FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Lần trích lãi không tồn tại.");
            if (run.Status != LoanRunStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, "Lần trích lãi đã bị hủy.");
            if (await db.LoanInterestRuns.AnyAsync(r => r.CompanyId == ctx.CompanyId && r.Status == LoanRunStatus.Active && r.PeriodStart > run.PeriodStart))
                throw new DomainException(ErrorCodes.PeriodAccrued, "Các kỳ sau đã trích lãi; hủy từ kỳ gần nhất trở về trước.");
            var entries = await db.LoanInterestEntries.Where(e => e.RunId == run.Id && e.VoidedAt == null).ToListAsync();
            foreach (var e in entries) e.VoidedAt = clock.UtcNow;
            // Khế ước chỉ được tất toán khi đã trích đủ lãi; hủy lãi thì điều kiện đó mất nên mở lại, nếu không lần trích lại sẽ bỏ sót khế ước này.
            var loanIds = entries.Select(e => e.LoanId).Distinct().ToList();
            foreach (var loan in await db.LoanContracts.Where(l => loanIds.Contains(l.Id) && l.Status == LoanStatus.Closed).ToListAsync())
            {
                loan.Status = LoanStatus.Active;
                loan.RowVersion++;
                await audit.AppendAsync(ctx.CompanyId, ctx, "loan.reopen", "loan", loan.Id.ToString(), new { run = run.Id, reason }, loan.RowVersion);
            }
            if (run.VoucherId is { } vid) await engine.ReverseCoreAsync(ctx, vid, run.PeriodEnd, $"Hủy trích lãi vay: {reason}", allowModuleOwned: true);
            run.Status = LoanRunStatus.Reversed;
            run.ReversedAt = clock.UtcNow;
            run.ReversedBy = ctx.UserId;
            await audit.AppendAsync(ctx.CompanyId, ctx, "loan.accrue_reverse", "loan_interest_run", run.Id.ToString(), new { reason });
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<LoanInterestRun>> RunsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        return await db.LoanInterestRuns.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId)
            .OrderByDescending(r => r.PeriodStart).ThenByDescending(r => r.CreatedAt).ToListAsync();
    }

    // ------------------------------------------------------------------ reports

    public async Task<IReadOnlyList<LoanRegisterRow>> RegisterAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var loans = await db.LoanContracts.AsNoTracking().Include(l => l.Rates)
            .Where(l => l.CompanyId == ctx.CompanyId && l.Status != LoanStatus.Cancelled).OrderBy(l => l.Code).ToListAsync();
        var moves = await MovesAsync(loans.Select(l => l.Id).ToList(), asOf);
        var entries = await db.LoanInterestEntries.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId && e.VoidedAt == null && e.PeriodEnd <= asOf).ToListAsync();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id, p => p.Code);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id, a => a.Code);
        return loans.Select(l =>
        {
            var own = moves.Where(m => m.LoanId == l.Id).ToList();
            var drawn = own.Where(m => m.Drawdown).Sum(m => m.Amount);
            var repaid = -own.Where(m => !m.Drawdown).Sum(m => m.Amount);
            return new LoanRegisterRow(l.Id, l.Code, l.Description, partners[l.LenderId], accounts[l.PrincipalAccountId], l.Currency, l.Status, l.ContractAmount,
                drawn, repaid, drawn - repaid, l.Currency is null ? null : own.Sum(m => m.Foreign ?? 0),
                l.Rates.Where(r => r.EffectiveFrom <= asOf).OrderBy(r => r.EffectiveFrom).LastOrDefault()?.AnnualRatePercent,
                l.MaturityDate, l.Status == LoanStatus.Active && l.MaturityDate <= asOf.AddMonths(12), entries.Where(e => e.LoanId == l.Id).Sum(e => e.Amount));
        }).ToList();
    }

    /// <summary>
    /// Sổ của một khế ước: các bút toán gốc đã gắn, kể cả lần đảo của chúng, theo ngày ghi sổ. Chứng từ số dư đầu kỳ nằm ở số dư đầu kỳ như sổ chi tiết tài khoản.
    /// Số dư cuối kỳ bằng dư nợ ở <see cref="RegisterAsync"/>; chênh lệch đánh giá lại của khoản vay ngoại tệ không gắn với khế ước nên không có ở đây.
    /// </summary>
    public async Task<LoanBook> BookAsync(SessionContext ctx, Guid loanId, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var loan = await db.LoanContracts.AsNoTracking().Include(l => l.Rates).FirstOrDefaultAsync(l => l.Id == loanId && l.CompanyId == ctx.CompanyId)
                   ?? throw new DomainException(ErrorCodes.NotFound, "Khế ước không tồn tại.");
        var linked = await (from k in db.LoanLinks
                            join l in db.JournalLines on k.JournalLineId equals l.Id
                            join e in db.JournalEntries on l.JournalEntryId equals e.Id
                            join v in db.Vouchers on e.VoucherId equals v.Id
                            where k.LoanId == loanId && (v.Status == VoucherStatus.Posted || v.Status == VoucherStatus.Reversed)
                            select new { l.JournalEntryId, l.Side, l.Amount, l.Description, l.DueDate, l.PostingDate, v.Id, v.VoucherDate, v.VoucherType, e.VoucherNumber, Whole = v.Description }).AsNoTracking().ToListAsync();
        var voucherIds = linked.Select(x => (Guid?)x.Id).ToList();
        var reversals = await (from r in db.Vouchers join e in db.JournalEntries on r.Id equals e.VoucherId
                               where voucherIds.Contains(r.ReversesVoucherId)
                               select new { r.ReversesVoucherId, EntryId = e.Id, r.Id, r.VoucherDate, e.PostingDate, e.VoucherNumber, r.Description }).AsNoTracking().ToListAsync();
        var openings = await OpeningEntries.ReversalIdsAsync(db, ctx.CompanyId);
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        var entryIds = linked.Select(x => x.JournalEntryId).Distinct().ToList();
        var siblings = (await db.JournalLines.AsNoTracking().Where(l => entryIds.Contains(l.JournalEntryId)).Select(l => new { l.JournalEntryId, l.Side, l.AccountId }).ToListAsync()).ToLookup(l => (l.JournalEntryId, l.Side), l => labels[l.AccountId].Code);
        string Counter(Guid entry, Side side) => string.Join(", ", siblings[(entry, side == Side.Debit ? Side.Credit : Side.Debit)].Distinct().Order(StringComparer.Ordinal));
        LoanBookRow Row(DateOnly posted, DateOnly document, string number, Guid voucher, string? text, string counters, DateOnly? due, Side side, decimal amount)
            => new(posted, document, number, voucher, text, counters, due, side == Side.Debit ? amount : 0, side == Side.Credit ? amount : 0);
        var all = linked.Select(x => (Opening: x.VoucherType == VoucherTypes.OpeningBalance || (x.VoucherType == VoucherTypes.RegimeConversion && x.PostingDate == from),
                Row: Row(x.PostingDate, x.VoucherDate, x.VoucherNumber, x.Id, string.IsNullOrWhiteSpace(x.Description) ? x.Whole : x.Description, Counter(x.JournalEntryId, x.Side), x.Side == Side.Credit ? x.DueDate ?? loan.MaturityDate : null, x.Side, x.Amount)))
            .Concat(from r in reversals from x in linked where x.Id == r.ReversesVoucherId
                    select (Opening: openings.Contains(r.EntryId), Row: Row(r.PostingDate, r.VoucherDate, r.VoucherNumber, r.Id, r.Description, Counter(x.JournalEntryId, x.Side), null, x.Side == Side.Debit ? Side.Credit : Side.Debit, x.Amount)))
            .Where(x => x.Row.PostingDate <= to).ToList();
        var opening = all.Where(x => x.Opening || x.Row.PostingDate < from).Sum(x => x.Row.Debit - x.Row.Credit);
        var rows = all.Where(x => !x.Opening && x.Row.PostingDate >= from).Select(x => x.Row).OrderBy(x => x.PostingDate).ThenBy(x => x.VoucherNumber, StringComparer.Ordinal).ToList();
        var lender = await db.BusinessPartners.AsNoTracking().Where(p => p.Id == loan.LenderId).Select(p => new { p.Code, p.Name }).SingleAsync();
        var account = labels[loan.PrincipalAccountId];
        decimal debit = rows.Sum(r => r.Debit), credit = rows.Sum(r => r.Credit);
        return new LoanBook(loan.Code, loan.Description, account.Code, account.Name, lender.Code, lender.Name, loan.Currency, loan.StartDate, loan.MaturityDate,
            loan.Rates.Where(r => r.EffectiveFrom <= to).OrderBy(r => r.EffectiveFrom).LastOrDefault()?.AnnualRatePercent, opening, rows, debit, credit, opening + debit - credit);
    }

    /// <summary>
    /// Principal account balance per lender (credit positive) against the contracts' linked lines. Revaluation lines of foreign
    /// loans are shown separately; any other difference is a posting on the loan account not linked to a contract.
    /// </summary>
    /// <summary>
    /// Số dư trên tài khoản vay (Có dương) của đối tượng không có khế ước nào trên tài khoản đó, hoặc của dòng không ghi đối tượng. Tài khoản xét là tài khoản gốc của các khế ước đã lập.
    /// Đây là phần chưa phân loại: Cảnh báo, không gộp vào chênh lệch của khế ước (quyết định 12).
    /// </summary>
    public async Task<IReadOnlyList<LoanOutsideRow>> OutsideContractsAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var groups = await db.LoanContracts.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && (l.Status == LoanStatus.Active || l.Status == LoanStatus.Closed))
            .Select(l => new { l.PrincipalAccountId, l.LenderId }).Distinct().ToListAsync();
        var accountIds = groups.Select(g => g.PrincipalAccountId).Distinct().ToList();
        if (accountIds.Count == 0) return [];
        var sums = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && accountIds.Contains(l.AccountId) && l.PostingDate <= asOf)
            .GroupBy(l => new { l.AccountId, l.PartnerId }).Select(g => new { g.Key.AccountId, g.Key.PartnerId, Balance = g.Sum(x => x.Side == Side.Credit ? x.Amount : -x.Amount), Lines = g.Count() }).ToListAsync();
        var known = groups.Select(g => (g.PrincipalAccountId, (Guid?)g.LenderId)).ToHashSet();
        var outside = sums.Where(x => x.Balance != 0 && !known.Contains((x.AccountId, x.PartnerId))).ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code);
        var partnerIds = outside.Where(x => x.PartnerId != null).Select(x => x.PartnerId!.Value).ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code);
        return outside.Select(x => new LoanOutsideRow(x.AccountId, accounts[x.AccountId], x.PartnerId, x.PartnerId is { } p ? partners[p] : null, x.Balance, x.Lines))
            .OrderBy(r => r.AccountCode, StringComparer.Ordinal).ThenBy(r => r.PartnerCode ?? "", StringComparer.Ordinal).ToList();
    }

    public async Task<IReadOnlyList<LoanReconcileRow>> ReconcileAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var loans = await db.LoanContracts.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && (l.Status == LoanStatus.Active || l.Status == LoanStatus.Closed)).ToListAsync();
        var moves = await MovesAsync(loans.Select(l => l.Id).ToList(), asOf);
        var groups = loans.Select(l => (l.PrincipalAccountId, l.LenderId)).Distinct().ToList();
        var accountIds = groups.Select(g => g.PrincipalAccountId).Distinct().ToList();
        var lines = await db.JournalLines.AsNoTracking()
            .Where(l => l.CompanyId == ctx.CompanyId && accountIds.Contains(l.AccountId) && l.PostingDate <= asOf)
            .Select(l => new { l.AccountId, l.PartnerId, l.Side, l.Amount, l.ForeignCurrency, l.ForeignAmount }).ToListAsync();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id, p => p.Code);
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code);
        return groups.Select(g =>
        {
            var own = lines.Where(l => l.AccountId == g.PrincipalAccountId && l.PartnerId == g.LenderId).ToList();
            var ledger = own.Sum(l => l.Side == Side.Credit ? l.Amount : -l.Amount);
            var revaluation = own.Where(l => l.ForeignCurrency != null && l.ForeignAmount == null).Sum(l => l.Side == Side.Credit ? l.Amount : -l.Amount);
            var register = moves.Where(m => loans.Any(l => l.Id == m.LoanId && l.PrincipalAccountId == g.PrincipalAccountId && l.LenderId == g.LenderId)).Sum(m => m.Amount);
            return new LoanReconcileRow(g.PrincipalAccountId, accounts[g.PrincipalAccountId], g.LenderId, partners[g.LenderId], ledger, register, revaluation, ledger - register - revaluation);
        }).OrderBy(r => r.AccountCode, StringComparer.Ordinal).ThenBy(r => r.LenderCode, StringComparer.Ordinal).ToList();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Principal movements of linked lines: + drawdown (credit), − repayment (debit). A reversed voucher still counts from its own posting date and is
    /// offset by its reversal on the reversal date, so the balance on any past day equals the ledger of that day (LT23). <c>Drawdown</c> is the kind of
    /// the original line: the reversal of a repayment reduces "repaid", it is not a new drawdown.
    /// </summary>
    private Task<List<(Guid LoanId, DateOnly Date, decimal Amount, decimal? Foreign, bool Drawdown)>> MovesAsync(List<Guid> loanIds, DateOnly asOf) => MovesAsync(db, loanIds, asOf);

    internal static async Task<List<(Guid LoanId, DateOnly Date, decimal Amount, decimal? Foreign, bool Drawdown)>> MovesAsync(HakDbContext db, List<Guid> loanIds, DateOnly asOf)
    {
        var rows = await (from k in db.LoanLinks
                          join l in db.JournalLines on k.JournalLineId equals l.Id
                          join e in db.JournalEntries on l.JournalEntryId equals e.Id
                          join v in db.Vouchers on e.VoucherId equals v.Id
                          where loanIds.Contains(k.LoanId) && (v.Status == VoucherStatus.Posted || v.Status == VoucherStatus.Reversed) && l.PostingDate <= asOf
                          select new { k.LoanId, l.PostingDate, l.Side, l.Amount, l.ForeignAmount }).AsNoTracking().ToListAsync();
        var reversals = await (from k in db.LoanLinks
                               join l in db.JournalLines on k.JournalLineId equals l.Id
                               join e in db.JournalEntries on l.JournalEntryId equals e.Id
                               join r in db.Vouchers on (Guid?)e.VoucherId equals r.ReversesVoucherId
                               join re in db.JournalEntries on r.Id equals re.VoucherId
                               where loanIds.Contains(k.LoanId) && re.PostingDate <= asOf
                               select new { k.LoanId, re.PostingDate, l.Side, l.Amount, l.ForeignAmount }).AsNoTracking().ToListAsync();
        static decimal Signed(Side side, decimal amount) => side == Side.Credit ? amount : -amount;
        return rows.Select(r => (r.LoanId, r.PostingDate, Signed(r.Side, r.Amount), r.ForeignAmount is { } f ? (decimal?)Signed(r.Side, f) : null, r.Side == Side.Credit))
            .Concat(reversals.Select(r => (r.LoanId, r.PostingDate, -Signed(r.Side, r.Amount), r.ForeignAmount is { } f ? (decimal?)-Signed(r.Side, f) : null, r.Side == Side.Credit)))
            .ToList();
    }

    /// <summary>
    /// Hạn trả của lãi trích kỳ đến <paramref name="periodEnd"/>: kỳ trả lãi đầu tiên trong lịch trả nợ từ ngày cuối kỳ trở đi (kỳ có lãi; không có thì kỳ bất kỳ),
    /// không quá ngày đáo hạn. Khế ước chưa lập lịch thì không có trong kết quả, nơi gọi lấy ngày đáo hạn như trước.
    /// </summary>
    private async Task<Dictionary<Guid, DateOnly>> InterestDueDatesAsync(IReadOnlyList<LoanContract> loans, DateOnly periodEnd)
    {
        var ids = loans.Select(l => l.Id).ToList();
        var rows = await db.LoanScheduleItems.AsNoTracking().Where(s => ids.Contains(s.LoanId) && s.DueDate >= periodEnd)
            .Select(s => new { s.LoanId, s.DueDate, s.InterestDue }).ToListAsync();
        var result = new Dictionary<Guid, DateOnly>();
        foreach (var loan in loans)
        {
            var mine = rows.Where(r => r.LoanId == loan.Id).OrderBy(r => r.DueDate).ToList();
            if ((mine.FirstOrDefault(r => r.InterestDue > 0) ?? mine.FirstOrDefault()) is { } next)
                result[loan.Id] = next.DueDate < loan.MaturityDate ? next.DueDate : loan.MaturityDate;
        }
        return result;
    }

    /// <summary>Dư nợ gốc cuối ngày cao nhất (+ giải ngân, − trả nợ) và ngày đạt mức đó.</summary>
    internal static (decimal Peak, DateOnly Date) PeakOutstanding(IEnumerable<(DateOnly Date, decimal Amount)> moves)
    {
        decimal balance = 0, peak = 0; var date = DateOnly.MinValue;
        foreach (var day in moves.GroupBy(m => m.Date).OrderBy(g => g.Key))
        {
            balance += day.Sum(m => m.Amount);
            if (balance > peak) (peak, date) = (balance, day.Key);
        }
        return (peak, date);
    }

    /// <summary>Có ngày nào trước <paramref name="before"/> khế ước còn dư gốc cuối ngày hay không (giải ngân nhầm đã đảo ngay trong ngày thì không).</summary>
    private static bool HadBalanceBefore(IEnumerable<(DateOnly Date, decimal Amount)> moves, DateOnly before)
    {
        decimal balance = 0;
        foreach (var day in moves.Where(m => m.Date < before).GroupBy(m => m.Date).OrderBy(g => g.Key))
        {
            balance += day.Sum(m => m.Amount);
            if (balance != 0) return true;
        }
        return false;
    }

    /// <summary>
    /// AccountingEngine gọi trong giao dịch đảo chứng từ. Chứng từ giải ngân / trả nợ đã gắn khế ước là gốc tính lãi: đảo nó trong kỳ đã trích thì lãi đã ghi sổ sai,
    /// nên phải hủy lần trích lãi trước. Ngoài kỳ đã trích thì cho đảo; khế ước đã tất toán được mở lại vì dư nợ gốc thay đổi.
    /// </summary>
    internal static async Task OnVoucherReversedAsync(HakDbContext db, Voucher original)
    {
        var loanIds = await (from k in db.LoanLinks join l in db.JournalLines on k.JournalLineId equals l.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id
                             where e.VoucherId == original.Id select k.LoanId).Distinct().ToListAsync();
        if (loanIds.Count == 0) return;
        var accruedTo = await db.LoanInterestRuns.Where(r => r.CompanyId == original.CompanyId && r.Status == LoanRunStatus.Active)
            .OrderByDescending(r => r.PeriodEnd).Select(r => (DateOnly?)r.PeriodEnd).FirstOrDefaultAsync();
        foreach (var loan in await db.LoanContracts.Where(l => loanIds.Contains(l.Id)).ToListAsync())
        {
            if (accruedTo is { } end && loan.InterestFrom <= end && original.PostingDate <= end)
                throw new DomainException(ErrorCodes.PeriodAccrued,
                    $"Chứng từ {original.Number} là giải ngân / trả nợ của khế ước {loan.Code} đã trích lãi đến {end:dd/MM/yyyy}; hủy lần trích lãi của kỳ đó trước khi đảo, rồi trích lại.");
            if (loan.Status != LoanStatus.Closed) continue;
            loan.Status = LoanStatus.Active;
            loan.RowVersion++;
        }
    }

    private async Task<DateOnly?> AccruedToAsync(Guid loanId)
        => await db.LoanInterestEntries.AsNoTracking().Where(e => e.LoanId == loanId && e.VoidedAt == null)
            .OrderByDescending(e => e.PeriodEnd).Select(e => (DateOnly?)e.PeriodEnd).FirstOrDefaultAsync();

    private Task<LoanInterestRun?> LastActiveRunAsync(Guid companyId)
        => db.LoanInterestRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == LoanRunStatus.Active)
            .OrderByDescending(r => r.PeriodStart).FirstOrDefaultAsync();

    private async Task<LoanContract> LoadAsync(SessionContext ctx, Guid id, bool tracking)
    {
        var q = db.LoanContracts.Include(l => l.Rates).Where(l => l.Id == id && l.CompanyId == ctx.CompanyId);
        if (!tracking) q = q.AsNoTracking();
        return await q.FirstOrDefaultAsync() ?? throw new DomainException(ErrorCodes.NotFound, "Khế ước vay không tồn tại.");
    }

    private async Task<Account> PostableAccountAsync(SessionContext ctx, Guid id)
    {
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id)
                  ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản không tồn tại.");
        if (acc.CompanyId != ctx.CompanyId) throw new DomainException(ErrorCodes.AccountWrongCompany, $"Tài khoản {acc.Code} không thuộc công ty.");
        if (!acc.IsPostable) throw new DomainException(ErrorCodes.AccountNotPostable, $"Tài khoản {acc.Code} không phải tài khoản chi tiết.");
        if (!acc.IsActive) throw new DomainException(ErrorCodes.AccountInactive, $"Tài khoản {acc.Code} đã ngừng sử dụng.");
        return acc;
    }
}
