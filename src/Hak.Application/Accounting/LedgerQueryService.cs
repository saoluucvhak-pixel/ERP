using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Banking;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Ledger;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Accounting;

/// <summary>Level = depth in the chart (0 = top). IsGroup rows are parent (summary) accounts: each column is the sum of its descendants.</summary>
public sealed record TrialBalanceRow(
    Guid AccountId, string AccountCode, string AccountName,
    decimal OpeningDebit, decimal OpeningCredit, decimal PeriodDebit, decimal PeriodCredit,
    decimal ClosingDebit, decimal ClosingCredit, int Level = 0, bool IsGroup = false);

/// <summary>Rows = detail accounts (the totals and the balance check use these only); Groups = parent accounts when rolled up.</summary>
public sealed record TrialBalance(DateOnly From, DateOnly To, IReadOnlyList<TrialBalanceRow> Rows)
{
    public IReadOnlyList<TrialBalanceRow> Groups { get; init; } = [];

    public decimal TotalOpeningDebit => Rows.Sum(r => r.OpeningDebit);
    public decimal TotalOpeningCredit => Rows.Sum(r => r.OpeningCredit);
    public decimal TotalPeriodDebit => Rows.Sum(r => r.PeriodDebit);
    public decimal TotalPeriodCredit => Rows.Sum(r => r.PeriodCredit);
    public decimal TotalClosingDebit => Rows.Sum(r => r.ClosingDebit);
    public decimal TotalClosingCredit => Rows.Sum(r => r.ClosingCredit);

    /// <summary>INV-09: every column pair balances.</summary>
    public bool IsBalanced => TotalOpeningDebit == TotalOpeningCredit && TotalPeriodDebit == TotalPeriodCredit && TotalClosingDebit == TotalClosingCredit;
}

public sealed record JournalBookRow(DateOnly PostingDate, string VoucherType, string VoucherNumber, Guid VoucherId, int LineNo,
    string AccountCode, string? PartnerCode, decimal Debit, decimal Credit, string? Description);

public sealed record AccountLedgerRow(DateOnly PostingDate, string VoucherType, string VoucherNumber, Guid VoucherId, string? Description,
    string CounterAccounts, decimal Debit, decimal Credit, decimal RunningBalance, DateOnly DocumentDate, DateOnly? DiscountUntil = null,
    decimal? ForeignAmount = null, decimal? ExchangeRate = null, decimal? RunningForeign = null);

public sealed record AccountLedger(Guid AccountId, string AccountCode, string AccountName, DateOnly From, DateOnly To,
    decimal OpeningBalance, IReadOnlyList<AccountLedgerRow> Rows, decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance)
{
    /// <summary>Số nguyên tệ, chỉ có khi sổ mở theo một loại ngoại tệ (S32, S33).</summary>
    public decimal? OpeningForeign { get; init; }
    public decimal? TotalForeignDebit { get; init; }
    public decimal? TotalForeignCredit { get; init; }
    public decimal? ClosingForeign { get; init; }
}

/// <summary>Số dư, phát sinh của một đối tượng trên một tài khoản. PartnerId null: các dòng không ghi đối tượng.</summary>
public sealed record PartnerBalanceRow(Guid? PartnerId, string? PartnerCode, string? PartnerName, decimal OpeningDebit, decimal OpeningCredit, decimal PeriodDebit, decimal PeriodCredit, decimal ClosingDebit, decimal ClosingCredit);
public sealed record PartnerBalances(string AccountCode, string AccountName, DateOnly From, DateOnly To, IReadOnlyList<PartnerBalanceRow> Rows);

/// <summary>Phần đầu của sổ: chế độ của năm chứa ngày cuối kỳ (quyết định ký hiệu mẫu sổ), nơi mở tài khoản tiền gửi, các loại ngoại tệ đã ghi trên tài khoản.</summary>
public sealed record BookHead(string? Regime, string? BankPlace, string? BankAccountNo, IReadOnlyList<string> Currencies);

/// <summary>CalculateTrialBalance / CalculateAccountBalance / general journal (docs/03 §3).</summary>
public sealed class LedgerQueryService(HakDbContext db)
{
    /// <summary>Signed balance (debit positive) of an account up to and including <paramref name="asOf"/>.</summary>
    public async Task<decimal> AccountBalanceAsync(SessionContext ctx, Guid accountId, DateOnly asOf, Guid? partnerId = null)
    {
        ctx.Require(Permissions.ReportView);
        var q = db.JournalLines.Where(l => l.CompanyId == ctx.CompanyId && l.AccountId == accountId && l.PostingDate <= asOf);
        if (partnerId is not null) q = q.Where(l => l.PartnerId == partnerId);
        var sums = await SumBySideAsync(q);
        return sums.Sum(s => (int)s.Side * s.Total);
    }

    public async Task<TrialBalance> TrialBalanceAsync(SessionContext ctx, DateOnly from, DateOnly to, bool rollup = false)
    {
        var tb = await TrialBalanceCoreAsync(ctx, from, to);
        var accounts = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        int Depth(Regime.AccountLabel a) { var d = 0; for (var p = a.ParentId; p is { } id && accounts.TryGetValue(id, out var parent); p = parent.ParentId) d++; return d; }
        var rows = tb.Rows.Select(r => r with { Level = Depth(accounts[r.AccountId]) }).ToList();
        if (!rollup) return tb with { Rows = rows };

        // Cộng dồn: every column of a parent account is the sum of the same column of its descendants (no netting).
        var sums = new Dictionary<Guid, decimal[]>();
        foreach (var r in rows)
            for (var p = accounts[r.AccountId].ParentId; p is { } id && accounts.TryGetValue(id, out var parent); p = parent.ParentId)
            {
                if (!sums.TryGetValue(id, out var s)) sums[id] = s = new decimal[6];
                s[0] += r.OpeningDebit; s[1] += r.OpeningCredit; s[2] += r.PeriodDebit; s[3] += r.PeriodCredit; s[4] += r.ClosingDebit; s[5] += r.ClosingCredit;
            }
        var groups = sums.Select(kv =>
        {
            var a = accounts[kv.Key];
            var s = kv.Value;
            return new TrialBalanceRow(kv.Key, a.Code, a.Name, s[0], s[1], s[2], s[3], s[4], s[5], Depth(a), IsGroup: true);
        }).OrderBy(g => g.AccountCode, StringComparer.Ordinal).ToList();
        return tb with { Rows = rows, Groups = groups };
    }

    private async Task<TrialBalance> TrialBalanceCoreAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");

        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id);
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        // Opening-balance vouchers (OPB) are "số dư đầu kỳ chuyển sang": always in the opening columns, never a movement.
        var baseQ = db.JournalLines.Where(l => l.CompanyId == ctx.CompanyId && l.PostingDate <= to);
        var reversed = await OpeningEntries.ReversalIdsAsync(db, ctx.CompanyId);
        var opening = await SumBySideAsync(OpeningPart(baseQ, from, reversed));
        var period = await SumBySideAsync(PeriodPart(baseQ, from, reversed));

        var rows = new List<TrialBalanceRow>();
        foreach (var accId in opening.Select(s => s.AccountId).Concat(period.Select(s => s.AccountId)).Distinct())
        {
            var acc = accounts[accId];
            var partnerKeys = opening.Where(s => s.AccountId == accId).Select(s => s.PartnerId)
                .Concat(period.Where(s => s.AccountId == accId).Select(s => s.PartnerId)).Distinct().ToList();

            decimal od = 0, oc = 0, pd = 0, pc = 0, cd = 0, cc = 0, netOpening = 0, netClosing = 0;
            foreach (var pk in partnerKeys)
            {
                var o = Signed(opening, accId, pk);
                var d = Sum(period, accId, pk, Side.Debit);
                var c = Sum(period, accId, pk, Side.Credit);
                var close = BalanceMath.Closing(o, d, c);
                pd += d; pc += c;
                netOpening += o; netClosing += close;
                if (acc.BalanceDisplay == BalanceDisplay.GrossByPartner)
                {
                    var (a, b) = BalanceMath.ToColumns(o); od += a; oc += b;
                    var (x, y) = BalanceMath.ToColumns(close); cd += x; cc += y;
                }
            }
            if (acc.BalanceDisplay == BalanceDisplay.Net)
            {
                (od, oc) = BalanceMath.ToColumns(netOpening);
                (cd, cc) = BalanceMath.ToColumns(netClosing);
            }
            rows.Add(new TrialBalanceRow(acc.Id, labels[acc.Id].Code, labels[acc.Id].Name, od, oc, pd, pc, cd, cc));
        }
        return new TrialBalance(from, to, rows.OrderBy(r => r.AccountCode, StringComparer.Ordinal).ToList());
    }

    public async Task<IReadOnlyList<JournalBookRow>> GeneralJournalAsync(SessionContext ctx, DateOnly fromDate, DateOnly toDate)
    {
        ctx.Require(Permissions.ReportView);
        var rows = await (from l in db.JournalLines
                          join e in db.JournalEntries on l.JournalEntryId equals e.Id
                          join a in db.Accounts on l.AccountId equals a.Id
                          join p in db.BusinessPartners on l.PartnerId equals (Guid?)p.Id into pj
                          from p in pj.DefaultIfEmpty()
                          where l.CompanyId == ctx.CompanyId && l.PostingDate >= fromDate && l.PostingDate <= toDate
                          orderby l.PostingDate, e.VoucherNumber, l.LineNo
                          select new { l.PostingDate, e.VoucherType, e.VoucherNumber, e.VoucherId, l.LineNo, l.AccountId, PartnerCode = p == null ? null : p.Code, l.Side, l.Amount, l.Description })
            .AsNoTracking().ToListAsync();
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, toDate);
        return rows.Select(r => new JournalBookRow(r.PostingDate, r.VoucherType, r.VoucherNumber, r.VoucherId, r.LineNo, labels[r.AccountId].Code, r.PartnerCode,
            r.Side == Side.Debit ? r.Amount : 0, r.Side == Side.Credit ? r.Amount : 0, r.Description)).ToList();
    }

    /// <summary>
    /// Account ledger (sổ chi tiết tài khoản; for a cash account it is the cash book): opening balance,
    /// each posted line with its counter-accounts and running balance, totals and closing balance.
    /// Có <paramref name="currency"/>: chỉ các dòng của loại ngoại tệ đó, kèm số nguyên tệ; dòng đánh giá lại chỉ đổi số quy đổi.
    /// </summary>
    public async Task<AccountLedger> AccountLedgerAsync(SessionContext ctx, Guid accountId, DateOnly fromDate, DateOnly toDate, Guid? partnerId = null, string? currency = null)
    {
        ctx.Require(Permissions.ReportView);
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản không tồn tại.");
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, toDate);
        currency = string.IsNullOrWhiteSpace(currency) ? null : currency.Trim();
        var lineSet = db.JournalLines.Where(l => l.CompanyId == ctx.CompanyId && l.AccountId == accountId && l.PostingDate <= toDate);
        if (partnerId is not null) lineSet = lineSet.Where(l => l.PartnerId == partnerId);
        if (currency is not null) lineSet = lineSet.Where(l => l.ForeignCurrency == currency);
        var opening = (await SumBySideAsync(lineSet.Where(l => l.PostingDate < fromDate))).Sum(x => (int)x.Side * x.Total);
        // Cộng nguyên tệ ở máy chủ ứng dụng: trường có thể trống (dòng đánh giá lại).
        var openingForeign = currency is null ? 0 : (await lineSet.Where(l => l.PostingDate < fromDate && l.ForeignAmount != null).Select(l => new { l.Side, l.ForeignAmount }).ToListAsync()).Sum(x => (int)x.Side * x.ForeignAmount!.Value);
        var reversed = await OpeningEntries.ReversalIdsAsync(db, ctx.CompanyId);
        bool IsOpening(string type, JournalLine l) => type == VoucherTypes.OpeningBalance || (type == VoucherTypes.RegimeConversion && l.PostingDate == fromDate) || reversed.Contains(l.JournalEntryId);

        var mine = lineSet.Where(l => l.PostingDate >= fromDate);
        var q = from l in mine
                join e in db.JournalEntries on l.JournalEntryId equals e.Id
                join v in db.Vouchers on e.VoucherId equals v.Id
                select new { l, e.VoucherId, e.VoucherNumber, e.VoucherType, v.VoucherDate };
        var all = await q.AsNoTracking().ToListAsync();
        // Opening-balance vouchers inside the range are part of the opening balance, not rows of the book.
        opening += all.Where(x => IsOpening(x.VoucherType, x.l)).Sum(x => (int)x.l.Side * x.l.Amount);
        if (currency is not null) openingForeign += all.Where(x => IsOpening(x.VoucherType, x.l)).Sum(x => (int)x.l.Side * (x.l.ForeignAmount ?? 0));
        var lines = all.Where(x => !IsOpening(x.VoucherType, x.l)).ToList();

        // Lines of the same entries, found by joining on the same filter (a large IN list of entry ids plans badly on SQLite).
        var siblings = await (from m in mine.Select(m => m.JournalEntryId).Distinct()
                              join l in db.JournalLines on m equals l.JournalEntryId
                              select new { l.JournalEntryId, l.Side, l.AccountId }).AsNoTracking().ToListAsync();
        // Counter-accounts per (entry, side): one pass instead of scanning every sibling for every row.
        var counterCodes = siblings.GroupBy(s => (s.JournalEntryId, s.Side))
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(s => labels[s.AccountId].Code).Distinct().OrderBy(c => c, StringComparer.Ordinal)));

        // Hạn hưởng chiết khấu thanh toán ghi trên hóa đơn sinh ra khoản nợ (bậc cuối cùng, gồm ngày dung sai).
        var discountUntil = (await db.CommercialInvoices.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId && i.VoucherId != null && i.PaymentDiscountPercent != null && i.PostingDate >= fromDate && i.PostingDate <= toDate)
                .Select(i => new { i.VoucherId, i.InvoiceDate, i.PaymentDiscountPercent, i.PaymentDiscountDays, i.PaymentDiscountOptions }).ToListAsync()).DistinctBy(i => i.VoucherId)
            .ToDictionary(i => i.VoucherId!.Value, i => PaymentTerms.From(i.PaymentDiscountPercent, i.PaymentDiscountDays, i.PaymentDiscountOptions).Last(i.InvoiceDate).Deadline);

        var running = opening; var foreign = openingForeign;
        var rows = new List<AccountLedgerRow>();
        foreach (var x in lines.OrderBy(x => x.l.PostingDate).ThenBy(x => x.VoucherNumber).ThenBy(x => x.l.LineNo))
        {
            running += (int)x.l.Side * x.l.Amount;
            foreign += (int)x.l.Side * (x.l.ForeignAmount ?? 0);
            var counters = counterCodes.GetValueOrDefault((x.l.JournalEntryId, x.l.Side == Side.Debit ? Side.Credit : Side.Debit), "");
            rows.Add(new AccountLedgerRow(x.l.PostingDate, x.VoucherType, x.VoucherNumber, x.VoucherId, x.l.Description, counters,
                x.l.Side == Side.Debit ? x.l.Amount : 0, x.l.Side == Side.Credit ? x.l.Amount : 0, running, x.VoucherDate, x.l.PartnerId is not null && discountUntil.TryGetValue(x.VoucherId, out var until) ? until : null,
                currency is null ? null : x.l.ForeignAmount, currency is null ? null : x.l.ExchangeRate, currency is null ? null : foreign));
        }
        return new AccountLedger(account.Id, labels[account.Id].Code, labels[account.Id].Name, fromDate, toDate, opening, rows,
            rows.Sum(r => r.Debit), rows.Sum(r => r.Credit), running)
        {
            OpeningForeign = currency is null ? null : openingForeign, ClosingForeign = currency is null ? null : foreign,
            TotalForeignDebit = currency is null ? null : rows.Where(r => r.Debit != 0).Sum(r => r.ForeignAmount ?? 0), TotalForeignCredit = currency is null ? null : rows.Where(r => r.Credit != 0).Sum(r => r.ForeignAmount ?? 0),
        };
    }

    /// <summary>Tổng hợp công nợ theo từng đối tượng: đầu kỳ, phát sinh, cuối kỳ. Không bù trừ giữa các đối tượng. Chứng từ số dư đầu kỳ nằm ở cột đầu kỳ như bảng cân đối.</summary>
    public async Task<PartnerBalances> PartnerBalancesAsync(SessionContext ctx, Guid accountId, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        if (!labels.TryGetValue(accountId, out var account)) throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản không tồn tại.");
        var reversed = await OpeningEntries.ReversalIdsAsync(db, ctx.CompanyId);
        var lines = db.JournalLines.Where(l => l.CompanyId == ctx.CompanyId && l.AccountId == accountId && l.PostingDate <= to);
        var opening = await SumBySideAsync(OpeningPart(lines, from, reversed));
        var period = await SumBySideAsync(PeriodPart(lines, from, reversed));
        var ids = opening.Concat(period).Select(s => s.PartnerId).Distinct().ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).Select(p => new { p.Id, p.Code, p.Name }).ToDictionaryAsync(p => p.Id);
        var rows = ids.Select(id =>
        {
            var o = Signed(opening, accountId, id); var d = Sum(period, accountId, id, Side.Debit); var c = Sum(period, accountId, id, Side.Credit);
            var (od, oc) = BalanceMath.ToColumns(o); var (cd, cc) = BalanceMath.ToColumns(BalanceMath.Closing(o, d, c));
            var p = id is { } pid ? partners[pid] : null;
            return new PartnerBalanceRow(id, p?.Code, p?.Name, od, oc, d, c, cd, cc);
        }).Where(r => r.OpeningDebit != 0 || r.OpeningCredit != 0 || r.PeriodDebit != 0 || r.PeriodCredit != 0)
          .OrderBy(r => r.PartnerCode is null).ThenBy(r => r.PartnerCode, StringComparer.Ordinal).ToList();
        return new PartnerBalances(account.Code, account.Name, from, to, rows);
    }

    public async Task<BookHead> BookHeadAsync(SessionContext ctx, DateOnly asOf, Guid? accountId = null)
    {
        ctx.Require(Permissions.ReportView);
        var regime = await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, asOf);
        var banks = accountId is null ? [] : await db.CompanyBankAccounts.AsNoTracking().Where(b => b.CompanyId == ctx.CompanyId && b.AccountId == accountId).OrderBy(b => b.CreatedAt).ToListAsync();
        string? Join(Func<CompanyBankAccount, string> f) => banks.Count == 0 ? null : string.Join("; ", banks.Select(f));
        var currencies = accountId is null ? [] : await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && l.AccountId == accountId && l.PostingDate <= asOf && l.ForeignCurrency != null)
            .Select(l => l.ForeignCurrency!).Distinct().ToListAsync();
        return new BookHead(regime.Statements?.Family, Join(b => string.IsNullOrWhiteSpace(b.Branch) ? b.BankName : $"{b.BankName}, {b.Branch}"), Join(b => b.AccountNo), currencies.Order(StringComparer.Ordinal).ToList());
    }

    private IQueryable<JournalLine> OpeningPart(IQueryable<JournalLine> lines, DateOnly from, IReadOnlyCollection<Guid> reversed)
        => lines.Where(l => l.PostingDate < from || reversed.Contains(l.JournalEntryId) || db.JournalEntries.Any(e => e.Id == l.JournalEntryId && (e.VoucherType == VoucherTypes.OpeningBalance || (e.VoucherType == VoucherTypes.RegimeConversion && l.PostingDate == from))));
    private IQueryable<JournalLine> PeriodPart(IQueryable<JournalLine> lines, DateOnly from, IReadOnlyCollection<Guid> reversed)
        => lines.Where(l => l.PostingDate >= from && !reversed.Contains(l.JournalEntryId) && !db.JournalEntries.Any(e => e.Id == l.JournalEntryId && (e.VoucherType == VoucherTypes.OpeningBalance || (e.VoucherType == VoucherTypes.RegimeConversion && l.PostingDate == from))));

    private sealed record SideSum(Guid AccountId, Guid? PartnerId, Side Side, decimal Total);

    /// <summary>
    /// Aggregates in the database: SUM over the stored column (INTEGER ×10⁴ on SQLite), so no
    /// floating point is involved. Each group's total comes back through the money converter.
    /// </summary>
    private static async Task<List<SideSum>> SumBySideAsync(IQueryable<JournalLine> q)
        => await q.GroupBy(k => new { k.AccountId, k.PartnerId, k.Side })
            .Select(g => new SideSum(g.Key.AccountId, g.Key.PartnerId, g.Key.Side, g.Sum(x => x.Amount)))
            .ToListAsync();

    private static decimal Sum(List<SideSum> sums, Guid acc, Guid? partner, Side side)
        => sums.Where(s => s.AccountId == acc && s.PartnerId == partner && s.Side == side).Sum(s => s.Total);

    private static decimal Signed(List<SideSum> sums, Guid acc, Guid? partner)
        => Sum(sums, acc, partner, Side.Debit) - Sum(sums, acc, partner, Side.Credit);
}
