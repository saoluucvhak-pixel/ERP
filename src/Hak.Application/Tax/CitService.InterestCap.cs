using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Loans;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

public sealed record InterestCapRuleInput(DateOnly EffectiveFrom, decimal CapPercent, int CarryForwardYears, string LegalBasis);
public sealed record InterestCapRuleView(Guid Id, DateOnly EffectiveFrom, decimal CapPercent, int CarryForwardYears, string LegalBasis);
/// <summary>Lời khai năm tính thuế của công ty có giao dịch liên kết hay không, kèm căn cứ (các bên liên kết, loại giao dịch).</summary>
public sealed record RelatedPartyYearInput(int Year, bool HasRelatedParty, string Basis);
public sealed record RelatedPartyYearView(Guid Id, int Year, bool HasRelatedParty, string Basis, DateTime CreatedAt);

/// <summary>Phần chi phí lãi vay vượt trần của một năm đã đưa vào B4, phần đã chuyển trừ ở các năm sau (B11), phần còn lại, năm cuối còn được chuyển và số gợi ý chuyển vào năm đang xem.</summary>
public sealed record InterestCarryRow(int FromYear, decimal Excess, decimal Used, decimal Remaining, int LastYear, decimal SuggestedUse, decimal UsedThisYear);

/// <summary>
/// Bảng tính trần chi phí lãi vay được trừ của một năm (khoản 3 Điều 16 Nghị định 132/2020, sửa đổi bởi Nghị định 20/2025).
/// EBITDA = lợi nhuận thuần từ hoạt động kinh doanh (mã 30 của B02) + chi phí lãi vay thuần + khấu hao; không gồm thu nhập khác, chi phí khác. Trần = EBITDA × tỷ lệ đã khai (không âm).
/// Vượt trần = lãi vay thuần − trần; dưới trần thì phần còn trống (Room) dùng để chuyển trừ phần vượt trần chưa hết hạn của các năm trước, cũ trước.
/// <c>Applies</c> theo lời khai năm đó có giao dịch liên kết (<c>RelatedParty</c>, null khi chưa khai). Null ở EBITDA, trần khi chưa có lợi nhuận thuần từ hoạt động kinh doanh.
/// </summary>
public sealed record InterestCapSheet(int Year, bool Applies, bool? RelatedParty, string? RelatedPartyBasis, decimal? CapPercent, int? CarryForwardYears, string? LegalBasis, decimal? OperatingProfit, string ProfitNote,
    decimal InterestExpense, decimal InterestIncome, decimal NetInterest, decimal Depreciation, decimal? Ebitda, decimal? Cap, decimal? Excess, decimal? Room,
    IReadOnlyList<InterestCarryRow> Carried, IReadOnlyList<string> Notes);

/// <summary>
/// Trần chi phí lãi vay của doanh nghiệp có giao dịch liên kết. Có giao dịch liên kết hay không do người dùng khai theo từng năm; có thì trần áp cho toàn bộ chi phí lãi vay thuần
/// của năm, kể cả vay ngân hàng (cờ vay bên liên kết trên khế ước chỉ để tham khảo). Tỷ lệ trần và số năm chuyển tiếp do người dùng khai theo thời kỳ, kèm căn cứ pháp lý; phần mềm không đặt sẵn số nào.
/// Chỉ gợi ý: số vượt trần vào B4, phần chuyển trừ vào B11 (chi phí lãi tiền vay không được trừ kỳ trước chuyển sang); kế toán nhận từng khoản.
/// Phần vượt trần và phần đã chuyển theo dõi bằng chính các khoản đã nhận trong bảng điều chỉnh.
/// </summary>
public sealed partial class CitService
{
    public const string InterestExpenseRole = "CIT_INTEREST_EXPENSE";
    public const string InterestIncomeRole = "CIT_INTEREST_INCOME";
    private const string ExcessIndicator = "B4", CarryIndicator = "B11";
    /// <summary>Bản trước 31/12/2026 gợi ý chuyển phần vượt trần vào B12: khoản đã nhận vào B12 với chứng cứ chuyển lãi vay vẫn tính là đã chuyển để không gợi ý trùng.</summary>
    private const string LegacyCarryIndicator = "B12";
    private const string LegacyCarryNote = "Khoản chuyển lãi vay vượt trần";

    private static string ExcessEvidence(int year) => $"{EvidenceMark}lãi vay vượt trần năm {year}";
    private const string CarryPrefix = EvidenceMark + "chuyển lãi vay vượt trần năm ";
    private static string CarryFrom(int from) => $"{CarryPrefix}{from} sang năm ";
    private static bool IsCarry(CitAdjustment a) => a.Indicator is CarryIndicator or LegacyCarryIndicator && a.Evidence is { } e && e.StartsWith(CarryPrefix, StringComparison.Ordinal);

    public async Task<IReadOnlyList<InterestCapRuleView>> InterestCapRulesAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.ConfigManage);
        return await db.InterestCapRules.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && r.VoidedAt == null).OrderByDescending(r => r.EffectiveFrom)
            .Select(r => new InterestCapRuleView(r.Id, r.EffectiveFrom, r.CapPercent, r.CarryForwardYears, r.LegalBasis)).ToListAsync();
    }

    public async Task<Guid> AddInterestCapRuleAsync(SessionContext ctx, InterestCapRuleInput input)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        if (input.CapPercent <= 0 || input.CapPercent > 100 || !MoneyMath.HasAtMostDecimals(input.CapPercent, MoneyMath.StorageScale))
            throw new DomainException(ErrorCodes.ValidationFailed, "Tỷ lệ trần lãi vay trên EBITDA lớn hơn 0 và không quá 100% (tối đa 4 chữ số lẻ).");
        if (input.CarryForwardYears is < 0 or > 20) throw new DomainException(ErrorCodes.ValidationFailed, "Số năm được chuyển phần vượt trần từ 0 đến 20.");
        var r = new InterestCapRule { Id = Ids.New(), CompanyId = ctx.CompanyId, EffectiveFrom = input.EffectiveFrom, CapPercent = input.CapPercent, CarryForwardYears = input.CarryForwardYears,
            LegalBasis = TaxText.Required(input.LegalBasis, "căn cứ pháp lý của trần lãi vay", 500), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        return await db.InTransactionAsync(async () =>
        {
            if (await db.InterestCapRules.AnyAsync(x => x.CompanyId == ctx.CompanyId && x.EffectiveFrom == r.EffectiveFrom && x.VoidedAt == null))
                throw new DomainException(ErrorCodes.DuplicateSource, $"Đã có trần lãi vay áp dụng từ {r.EffectiveFrom.Vn()}; hủy dòng đó trước khi khai lại.");
            db.InterestCapRules.Add(r);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.interest_cap", "interest_cap_rule", r.Id.ToString(), new { r.EffectiveFrom, r.CapPercent, r.CarryForwardYears, r.LegalBasis });
            await db.SaveChangesAsync();
            return r.Id;
        });
    }

    public async Task VoidInterestCapRuleAsync(SessionContext ctx, Guid id, string reason)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        reason = TaxText.Required(reason, "lý do hủy", 500);
        await db.InTransactionAsync(async () =>
        {
            var r = await db.InterestCapRules.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw new DomainException(ErrorCodes.NotFound, "Dòng trần lãi vay này không tồn tại hoặc đã hủy.");
            (r.VoidedAt, r.VoidedBy, r.VoidReason) = (clock.UtcNow, ctx.UserId, reason);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.interest_cap_void", "interest_cap_rule", r.Id.ToString(), new { r.EffectiveFrom, reason });
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------------ khai có giao dịch liên kết theo năm

    public async Task<IReadOnlyList<RelatedPartyYearView>> RelatedPartyYearsAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.ConfigManage);
        return await db.CitRelatedPartyYears.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && r.VoidedAt == null).OrderByDescending(r => r.Year)
            .Select(r => new RelatedPartyYearView(r.Id, r.Year, r.HasRelatedParty, r.Basis, r.CreatedAt)).ToListAsync();
    }

    /// <summary>Khai năm có hay không có giao dịch liên kết. Mỗi năm một dòng còn hiệu lực; muốn đổi thì hủy dòng cũ kèm lý do rồi khai lại.</summary>
    public async Task<Guid> AddRelatedPartyYearAsync(SessionContext ctx, RelatedPartyYearInput input)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        TaxText.Year(input.Year);
        var r = new CitRelatedPartyYear { Id = Ids.New(), CompanyId = ctx.CompanyId, Year = input.Year, HasRelatedParty = input.HasRelatedParty,
            Basis = TaxText.Required(input.Basis, "căn cứ (các bên liên kết, loại giao dịch)", 500), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        return await db.InTransactionAsync(async () =>
        {
            if (await db.CitRelatedPartyYears.AnyAsync(x => x.CompanyId == ctx.CompanyId && x.Year == r.Year && x.VoidedAt == null))
                throw new DomainException(ErrorCodes.DuplicateSource, $"Năm {r.Year} đã khai giao dịch liên kết; hủy dòng đó trước khi khai lại.");
            db.CitRelatedPartyYears.Add(r);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.related_party", "cit_related_party_year", r.Id.ToString(), new { r.Year, r.HasRelatedParty, r.Basis });
            await db.SaveChangesAsync();
            return r.Id;
        });
    }

    public async Task VoidRelatedPartyYearAsync(SessionContext ctx, Guid id, string reason)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        reason = TaxText.Required(reason, "lý do hủy", 500);
        await db.InTransactionAsync(async () =>
        {
            var r = await db.CitRelatedPartyYears.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.VoidedAt == null) ?? throw new DomainException(ErrorCodes.NotFound, "Dòng khai giao dịch liên kết này không tồn tại hoặc đã hủy.");
            (r.VoidedAt, r.VoidedBy, r.VoidReason) = (clock.UtcNow, ctx.UserId, reason);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.cit.related_party_void", "cit_related_party_year", r.Id.ToString(), new { r.Year, r.HasRelatedParty, reason });
            await db.SaveChangesAsync();
        });
    }

    private Task<CitRelatedPartyYear?> RelatedPartyYearAsync(Guid companyId, int year)
        => db.CitRelatedPartyYears.AsNoTracking().FirstOrDefaultAsync(r => r.CompanyId == companyId && r.Year == year && r.VoidedAt == null);

    /// <summary>Có khế ước vay đánh dấu bên liên kết còn hiệu lực trong năm: chỉ dùng để nhắc khai, không quyết định áp trần.</summary>
    private Task<bool> HasRelatedLoanAsync(Guid companyId, int year)
    {
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        return db.LoanContracts.AsNoTracking().AnyAsync(l => l.CompanyId == companyId && l.IsRelatedParty && l.Status != LoanStatus.Draft && l.Status != LoanStatus.Cancelled && l.StartDate <= to && l.MaturityDate >= from);
    }

    /// <param name="profitOverride">Lợi nhuận thuần từ hoạt động kinh doanh người dùng nhập khi báo cáo kết quả kinh doanh của năm chưa tính được; có báo cáo thì dùng số của báo cáo.</param>
    public async Task<InterestCapSheet> InterestCapAsync(SessionContext ctx, int year, decimal? profitOverride = null)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare);
        TaxText.Year(year);
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var notes = new List<string>();
        var rules = await db.InterestCapRules.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && r.VoidedAt == null).OrderBy(r => r.EffectiveFrom).ToListAsync();
        var rule = rules.LastOrDefault(r => r.EffectiveFrom <= to);
        // Trần áp theo doanh nghiệp có giao dịch liên kết trong năm, trên toàn bộ chi phí lãi vay thuần (gồm vay ngân hàng), không theo từng khế ước.
        var declared = await RelatedPartyYearAsync(ctx.CompanyId, year);
        var applies = declared?.HasRelatedParty == true;
        var relatedLoan = await HasRelatedLoanAsync(ctx.CompanyId, year);
        if (declared is null)
            notes.Add($"Chưa khai năm {year} công ty có giao dịch liên kết hay không nên chưa áp trần lãi vay. Có giao dịch liên kết (kể cả mua bán, vay mượn trong nhóm công ty) thì trần áp cho toàn bộ chi phí lãi vay thuần của năm, kể cả vay ngân hàng."
                + (relatedLoan ? " Năm này có khế ước vay đánh dấu là vay bên liên kết." : ""));
        else if (!declared.HasRelatedParty)
            notes.Add($"Đã khai năm {year} không có giao dịch liên kết nên không áp trần lãi vay ({declared.Basis})."
                + (relatedLoan ? " Lưu ý: năm này có khế ước vay đánh dấu là vay bên liên kết, khác với lời khai." : ""));
        if (rule is null) notes.Add("Chưa khai tỷ lệ trần lãi vay trên EBITDA áp dụng cho năm này (kèm căn cứ pháp lý) nên chưa tính được trần.");

        const string What = "lợi nhuận thuần từ hoạt động kinh doanh";
        var (profit, profitNote) = await IncomeLineAsync(ctx, year, Domain.Reports.Indicator.OperatingProfit, What);
        if (profit is null && profitOverride is { } typed) (profit, profitNote) = (typed, "Lợi nhuận thuần từ hoạt động kinh doanh do người dùng nhập vì báo cáo kết quả kinh doanh chưa tính được: " + profitNote);
        var expenseAccounts = await TaxAccrual.AccountsAsync(db, ctx.CompanyId, InterestExpenseRole);
        decimal expense;
        if (expenseAccounts.Count > 0) expense = -(await LedgerFlowAsync(ctx.CompanyId, expenseAccounts, from, to));
        else
        {
            expense = (await (from e in db.LoanInterestEntries.AsNoTracking() join r in db.LoanInterestRuns on e.RunId equals r.Id
                              where e.CompanyId == ctx.CompanyId && e.VoidedAt == null && r.Status == LoanRunStatus.Active && e.PeriodEnd >= @from && e.PeriodEnd <= to
                              select new { e.Amount, e.CapitalizedAmount }).ToListAsync()).Sum(e => e.Amount - e.CapitalizedAmount);
            notes.Add($"Chưa khai vai trò {InterestExpenseRole} nên chi phí lãi vay lấy từ các lần trích lãi của phân hệ Vay (phần không vốn hóa); lãi vay ghi ngoài phân hệ Vay chưa tính.");
        }
        var incomeAccounts = await TaxAccrual.AccountsAsync(db, ctx.CompanyId, InterestIncomeRole);
        var income = incomeAccounts.Count == 0 ? 0 : await LedgerFlowAsync(ctx.CompanyId, incomeAccounts, from, to);
        if (incomeAccounts.Count == 0) notes.Add($"Chưa khai vai trò {InterestIncomeRole} nên chưa trừ lãi tiền gửi, lãi cho vay khi tính lãi vay thuần.");
        var depreciation = (await db.DepreciationEntries.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && d.VoidedAt == null && d.PeriodEnd >= from && d.PeriodEnd <= to)
            .Select(d => d.Amount).ToListAsync()).Sum();
        var net = expense - income;
        var dp = await Management.ManagementLedger.DecimalsAsync(db, ctx.CompanyId);
        // Mã 30 đã trừ chi phí lãi vay (trong chi phí tài chính) và đã cộng lãi tiền gửi, lãi cho vay (trong doanh thu tài chính), nên cộng lại lãi vay thuần.
        decimal? ebitda = profit is { } p ? p + net + depreciation : null;
        decimal? cap = ebitda is { } e2 && rule is not null ? Math.Max(0, MoneyMath.Round(e2 * rule.CapPercent / 100m, dp)) : null;
        decimal? excess = cap is { } c && applies ? Math.Max(0, net - c) : null;
        decimal? room = cap is { } c2 && applies ? Math.Max(0, c2 - Math.Max(0, net)) : null;

        // Phần vượt trần các năm trước theo các khoản đã nhận vào B4, phần đã chuyển theo các khoản đã nhận vào B11 (và B12 của bản trước); số năm được chuyển theo trần áp dụng cho năm phát sinh.
        var accepted = await db.CitAdjustments.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.VoidedAt == null && a.Evidence != null && a.Evidence.StartsWith(EvidenceMark)).ToListAsync();
        var carries = accepted.Where(IsCarry).ToList();
        foreach (var old in carries.Where(a => a.Indicator == LegacyCarryIndicator && a.Year == year))
            notes.Add($"{LegacyCarryNote} {old.Amount.Vn()} đã nhận vào chỉ tiêu B12 ở bản trước; đúng chỉ tiêu là B11 (chi phí lãi tiền vay không được trừ kỳ trước chuyển sang). Hủy khoản đó rồi đưa lại vào B11; số thuế không đổi.");
        var carried = new List<InterestCarryRow>();
        var left = (room ?? 0) - carries.Where(a => a.Year == year).Sum(a => a.Amount);
        foreach (var origin in accepted.Where(a => a.Indicator == ExcessIndicator && a.Year < year && a.Evidence!.StartsWith(ExcessEvidence(a.Year) + ",", StringComparison.Ordinal)).GroupBy(a => a.Year).OrderBy(g => g.Key))
        {
            var years = rules.LastOrDefault(r => r.EffectiveFrom <= new DateOnly(origin.Key, 12, 31))?.CarryForwardYears ?? 0;
            var amount = origin.Sum(a => a.Amount);
            var uses = carries.Where(a => a.Evidence!.StartsWith(CarryFrom(origin.Key), StringComparison.Ordinal)).ToList();
            var usedHere = uses.Where(a => a.Year == year).Sum(a => a.Amount);
            var remaining = amount - uses.Sum(a => a.Amount);
            var last = origin.Key + years;
            var suggest = year <= last && remaining > 0 && left > 0 ? Math.Min(remaining, left) : 0;
            left -= suggest;
            carried.Add(new InterestCarryRow(origin.Key, amount, amount - remaining, remaining, last, suggest, usedHere));
        }
        return new InterestCapSheet(year, applies, declared?.HasRelatedParty, declared?.Basis, rule?.CapPercent, rule?.CarryForwardYears, rule?.LegalBasis, profit, profitNote, expense, income, net, depreciation,
            ebitda, cap, excess, room, carried, notes);
    }

    /// <summary>Phát sinh Có trừ Nợ của nhóm tài khoản trong năm, bỏ số dư đầu kỳ, chuyển chế độ và kết chuyển cuối kỳ.</summary>
    private async Task<decimal> LedgerFlowAsync(Guid companyId, IReadOnlyCollection<Guid> accounts, DateOnly from, DateOnly to)
    {
        var sums = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                          where l.CompanyId == companyId && accounts.Contains(l.AccountId) && l.PostingDate >= @from && l.PostingDate <= to
                                && v.VoucherType != VoucherTypes.OpeningBalance && v.VoucherType != VoucherTypes.RegimeConversion && v.VoucherType != VoucherTypes.Closing
                                && (v.SourceSystem == null || !v.SourceSystem.StartsWith("HAK.CLOSING"))
                          group l by l.Side into g select new { g.Key, T = g.Sum(x => x.Amount) }).ToListAsync();
        return sums.Where(s => s.Key == Side.Credit).Sum(s => s.T) - sums.Where(s => s.Key == Side.Debit).Sum(s => s.T);
    }

    /// <summary>Gợi ý của trần lãi vay: phần vượt trần của năm vào B4, phần vượt trần còn hạn của năm trước chuyển trừ vào B11. Gắn với chứng từ trích lãi cuối cùng của năm làm chứng từ dẫn.</summary>
    private async Task InterestCapSuggestionsAsync(SessionContext ctx, int year, Action<string, string, Guid, string, DateOnly, string, decimal, string, string> add, List<string> notes)
    {
        // Chỉ năm đã khai có giao dịch liên kết mới tính trần; chưa khai mà có khế ước vay bên liên kết thì nhắc khai.
        var declared = await RelatedPartyYearAsync(ctx.CompanyId, year);
        if (declared?.HasRelatedParty != true)
        {
            if (declared is null && await HasRelatedLoanAsync(ctx.CompanyId, year))
                notes.Add($"Năm {year} có khế ước vay bên liên kết nhưng chưa khai công ty có giao dịch liên kết hay không nên chưa gợi ý trần lãi vay (khai ở phần Trần chi phí lãi vay).");
            return;
        }
        var sheet = await InterestCapAsync(ctx, year);
        notes.AddRange(sheet.Notes.Where(n => n.StartsWith(LegacyCarryNote, StringComparison.Ordinal)));
        if (sheet.Cap is null) { notes.AddRange(sheet.Notes.Where(n => !n.StartsWith(LegacyCarryNote, StringComparison.Ordinal) && (n.Contains("trần", StringComparison.Ordinal) || n.Contains("lợi nhuận", StringComparison.Ordinal)))); if (sheet.OperatingProfit is null) notes.Add("Chưa có lợi nhuận thuần từ hoạt động kinh doanh nên chưa tính được trần lãi vay: " + sheet.ProfitNote); return; }
        var anchor = await (from r in db.LoanInterestRuns.AsNoTracking() join v in db.Vouchers on r.VoucherId equals v.Id
                            where r.CompanyId == ctx.CompanyId && r.Status == LoanRunStatus.Active && r.PeriodEnd >= new DateOnly(year, 1, 1) && r.PeriodEnd <= new DateOnly(year, 12, 31)
                            orderby r.PeriodEnd descending select new { v.Id, v.Number, r.PeriodEnd }).FirstOrDefaultAsync();
        if (anchor is null) { notes.Add("Năm này chưa có lần trích lãi vay nào nên chưa gợi ý trần lãi vay."); return; }
        var basis = $"Lãi vay thuần {sheet.NetInterest.Vn()}, EBITDA {sheet.Ebitda!.Value.Vn()}, trần {sheet.CapPercent!.Value.Vn()}% là {sheet.Cap.Value.Vn()} ({sheet.LegalBasis})";
        if (sheet.Excess is > 0 and var excess)
            add(ExcessIndicator, "InterestCap", anchor.Id, anchor.Number, anchor.PeriodEnd, $"Chi phí lãi vay vượt trần năm {year}", excess, basis, $"lãi vay vượt trần năm {year}");
        foreach (var c in sheet.Carried)
        {
            // Đã nhận ở năm này thì hiện dòng đã đưa; còn dư địa thì gợi ý phần chuyển tiếp.
            var amount = c.UsedThisYear > 0 ? c.UsedThisYear : c.SuggestedUse;
            if (amount <= 0) continue;
            add(CarryIndicator, "InterestCarry", anchor.Id, anchor.Number, anchor.PeriodEnd, $"Chuyển lãi vay vượt trần năm {c.FromYear} (còn {c.Remaining.Vn()}, được chuyển đến hết năm {c.LastYear})", amount,
                $"{basis}; còn dưới trần {sheet.Room!.Value.Vn()}", $"chuyển lãi vay vượt trần năm {c.FromYear} sang năm {year}");
        }
    }
}
