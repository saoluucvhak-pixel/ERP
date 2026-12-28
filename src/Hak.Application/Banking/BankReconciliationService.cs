using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Banking;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Banking;

public sealed record StatementLineInput(DateOnly TransactionDate, decimal Amount, string BankReference, string Description,
    string? CounterpartyName = null, string? CounterpartyAccount = null);

public sealed record StatementInput(Guid BankAccountId, DateOnly FromDate, DateOnly ToDate, decimal OpeningBalance, decimal ClosingBalance,
    string SourceName, string SourceContent, IReadOnlyList<StatementLineInput> Lines, string? Currency = null);

/// <summary><see cref="ReferenceMatched"/>: the bank reference appears on the voucher or the voucher number on the statement line.</summary>
public sealed record MatchCandidate(Guid JournalLineId, string VoucherNumber, DateOnly PostingDate, decimal Amount, int Score, string? Description,
    bool ReferenceMatched = false);

public sealed record AutoMatchResult(int Matched, int Pending, int Unmatched);

public sealed record UnmatchedStatementLine(Guid Id, DateOnly TransactionDate, decimal Amount, string BankReference, string Description,
    StatementLineStatus Status, IReadOnlyList<MatchCandidate> Candidates);

public sealed record UnmatchedLedgerLine(Guid JournalLineId, string VoucherNumber, DateOnly PostingDate, decimal SignedAmount, string? Description);

/// <summary>
/// Bank balance per statement = book balance + items only on the statement − items only in the books (+ unexplained).
/// Mọi số tiền theo <paramref name="Currency"/> của sao kê (trống là đồng tiền hạch toán); với ngoại tệ, <paramref name="FunctionalBookBalance"/> là giá trị ghi sổ quy đổi để tham khảo.
/// </summary>
public sealed record BankReconciliationReport(Guid BankAccountId, DateOnly AsOf, decimal BookBalance, decimal? StatementBalance,
    IReadOnlyList<UnmatchedStatementLine> StatementOnly, IReadOnlyList<UnmatchedLedgerLine> BookOnly, decimal? UnexplainedDifference,
    string? Currency = null, decimal? FunctionalBookBalance = null);

/// <summary>
/// Bank statement import and matching (master prompt §11). Matching only creates links in
/// reconciliation_matches; it never edits vouchers or journal lines. When several ledger lines fit a
/// statement line equally well, the line goes to the confirmation queue instead of being guessed.
/// </summary>
public sealed class BankReconciliationService(HakDbContext db, AuditService audit, IClock clock)
{
    public const int AutoMatchThreshold = 60;

    /// <summary>Tiền tố mã giao dịch do hệ thống sinh cho dòng sao kê ngân hàng không có mã (quyết định 16/10/2026).</summary>
    public const string AutoReferencePrefix = "AUTO-";
    public static bool IsAutoReference(string reference) => reference.StartsWith(AutoReferencePrefix, StringComparison.Ordinal);

    /// <summary>
    /// Mã giao dịch từng dòng. Dòng có mã thì giữ nguyên; dòng không mã nhận mã băm của (ngày, tiền, nội dung, đối tác) + số lần xuất hiện
    /// trong tệp, nên cùng nội dung ở sao kê chồng kỳ cho cùng mã (bị chặn nhập trùng như dòng có mã) còn hai giao dịch giống hệt nhau
    /// trong một tệp vẫn phân biệt được.
    /// </summary>
    internal static List<string> ResolveReferences(IReadOnlyList<StatementLineInput> lines)
    {
        var seen = new Dictionary<string, int>();
        var result = new List<string>(lines.Count);
        foreach (var l in lines)
        {
            var reference = (l.BankReference ?? "").Trim();
            if (reference.Length == 0)
            {
                var basis = string.Join('|', l.TransactionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), l.Amount.ToString("0.####", CultureInfo.InvariantCulture),
                    (l.Description ?? "").Trim(), (l.CounterpartyName ?? "").Trim(), (l.CounterpartyAccount ?? "").Trim());
                var n = seen[basis] = seen.GetValueOrDefault(basis) + 1;
                reference = AutoReferencePrefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{basis}|{n}")))[..20];
            }
            result.Add(reference);
        }
        return result;
    }

    public async Task<BankStatement> ImportAsync(SessionContext ctx, StatementInput input)
    {
        ctx.Require(Permissions.BankReconcile);
        if (input.Lines.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Sao kê không có giao dịch.");
        if (input.ToDate < input.FromDate) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày sao kê không hợp lệ.");
        var computed = input.OpeningBalance + input.Lines.Sum(l => l.Amount);
        if (computed != input.ClosingBalance)
            throw new DomainException(ErrorCodes.StatementUnbalanced,
                $"Số dư đầu {input.OpeningBalance} + phát sinh {input.Lines.Sum(l => l.Amount)} = {computed}, khác số dư cuối {input.ClosingBalance} trên sao kê.");
        if (input.Lines.Any(l => l.Amount == 0 || l.TransactionDate < input.FromDate || l.TransactionDate > input.ToDate))
            throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi giao dịch phải có số tiền khác 0 và ngày trong kỳ sao kê.");
        var references = ResolveReferences(input.Lines);
        var dupInFile = references.GroupBy(r => r).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dupInFile.Count > 0) throw new DomainException(ErrorCodes.StatementDuplicate, $"Mã giao dịch lặp trong file: {string.Join(", ", dupInFile)}.");

        var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input.SourceContent)));
        return await db.InTransactionAsync(async () =>
        {
            var bank = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.BankAccountId && a.CompanyId == ctx.CompanyId);
            if (bank is null || bank.CashKind != CashKind.Bank) throw new DomainException(ErrorCodes.ValidationFailed, "Tài khoản không phải tài khoản tiền gửi ngân hàng của công ty.");
            if (await db.BankStatements.AnyAsync(s => s.CompanyId == ctx.CompanyId && s.BankAccountId == bank.Id && s.SourceSha256 == sha))
                throw new DomainException(ErrorCodes.StatementDuplicate, "File sao kê này đã được nhập.");
            var currency = await Fx.FxPaymentService.ForeignCodeAsync(db, ctx.CompanyId, input.Currency);
            var code = currency ?? await db.Companies.Where(c => c.Id == ctx.CompanyId).Select(c => c.FunctionalCurrency).FirstAsync();
            var places = await db.Currencies.Where(c => c.Code == code).Select(c => c.DecimalPlaces).FirstAsync();
            if (currency is not null && (!MoneyMath.HasAtMostDecimals(input.OpeningBalance, places) || input.Lines.Any(l => !MoneyMath.HasAtMostDecimals(l.Amount, places))))
                throw new DomainException(ErrorCodes.AmountPrecision, $"Sao kê {code} có số tiền vượt quá {places} chữ số thập phân.");
            var refs = references;
            var existing = await db.BankStatementLines.Where(l => l.CompanyId == ctx.CompanyId && l.BankAccountId == bank.Id && refs.Contains(l.BankReference))
                .Select(l => l.BankReference).ToListAsync();
            if (existing.Count > 0) throw new DomainException(ErrorCodes.StatementDuplicate, $"Giao dịch đã có trong sao kê nhập trước: {string.Join(", ", existing)}.");

            var previous = await db.BankStatements.AsNoTracking().Where(s => s.CompanyId == ctx.CompanyId && s.BankAccountId == bank.Id && s.Currency == currency && s.ToDate < input.FromDate)
                .OrderByDescending(s => s.ToDate).FirstOrDefaultAsync();
            if (previous is not null && previous.ToDate.AddDays(1) == input.FromDate && previous.ClosingBalance != input.OpeningBalance)
                throw new DomainException(ErrorCodes.StatementUnbalanced,
                    $"Số dư đầu {input.OpeningBalance} không khớp số dư cuối {previous.ClosingBalance} của sao kê liền trước.");

            var st = new BankStatement
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, BankAccountId = bank.Id, FromDate = input.FromDate, ToDate = input.ToDate,
                OpeningBalance = input.OpeningBalance, ClosingBalance = input.ClosingBalance, SourceName = input.SourceName, SourceSha256 = sha,
                ImportedAt = clock.UtcNow, ImportedBy = ctx.UserId, Currency = currency,
            };
            st.Lines = input.Lines.Select((l, i) => new BankStatementLine
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, StatementId = st.Id, BankAccountId = bank.Id, LineNo = i + 1,
                TransactionDate = l.TransactionDate, Amount = l.Amount, BankReference = references[i], Description = l.Description,
                CounterpartyName = l.CounterpartyName, CounterpartyAccount = l.CounterpartyAccount,
            }).ToList();
            db.BankStatements.Add(st);
            await audit.AppendAsync(ctx.CompanyId, ctx, "bank_statement.import", "bank_statement", st.Id.ToString(),
                new { bank = bank.Code, currency, input.FromDate, input.ToDate, lines = st.Lines.Count, sha, input.SourceName });
            await db.SaveChangesAsync();
            return st;
        });
    }

    /// <summary>
    /// Scores candidates (same bank account, same amount and direction, posting date within ± tolerance, not yet matched).
    /// A unique top candidate with score ≥ threshold is matched only when a reference ties them together (bank reference on
    /// the voucher, or voucher number in the statement text). Same amount and date alone — even when unique — only go to
    /// PendingConfirmation for a person to confirm (company decision 16/10/2026); ties or weak evidence likewise.
    /// </summary>
    public async Task<AutoMatchResult> AutoMatchAsync(SessionContext ctx, Guid statementId, int toleranceDays = 3)
    {
        ctx.Require(Permissions.BankReconcile);
        return await db.InTransactionAsync(async () =>
        {
            var statement = await db.BankStatements.AsNoTracking().Where(s => s.Id == statementId && s.CompanyId == ctx.CompanyId).Select(s => new { s.Currency }).FirstOrDefaultAsync()
                            ?? throw new DomainException(ErrorCodes.NotFound, "Sao kê không tồn tại trong công ty.");
            var lines = await db.BankStatementLines.Where(l => l.CompanyId == ctx.CompanyId && l.StatementId == statementId && l.Status != StatementLineStatus.Matched)
                .OrderBy(l => l.LineNo).ToListAsync();
            var taken = new HashSet<Guid>();
            // Một truy vấn lấy mọi dòng sổ chưa ghép trong khoảng ngày của sao kê; từng dòng sao kê chấm điểm trong bộ nhớ.
            var pool = lines.Count == 0 ? null
                : await LoadLedgerRowsAsync(ctx.CompanyId, lines[0].BankAccountId, statement.Currency, lines.Min(l => l.TransactionDate).AddDays(-toleranceDays), lines.Max(l => l.TransactionDate).AddDays(toleranceDays));
            int matched = 0, pending = 0, unmatched = 0;
            foreach (var sl in lines)
            {
                var candidates = (await CandidatesAsync(ctx.CompanyId, sl, statement.Currency, toleranceDays, pool)).Where(c => !taken.Contains(c.JournalLineId)).ToList();
                var top = candidates.FirstOrDefault();
                var unique = top is not null && (candidates.Count == 1 || candidates[1].Score < top.Score);
                if (top is not null && unique && top.ReferenceMatched && top.Score >= AutoMatchThreshold)
                {
                    await MatchCoreAsync(ctx, [sl], [top.JournalLineId], MatchOrigin.Auto, top.Score);
                    taken.Add(top.JournalLineId);
                    matched++;
                }
                else if (candidates.Count > 0)
                {
                    sl.Status = StatementLineStatus.PendingConfirmation;
                    sl.CandidatesJson = JsonSerializer.Serialize(candidates.Select(c => c.JournalLineId));
                    pending++;
                }
                else
                {
                    sl.Status = StatementLineStatus.Unmatched;
                    sl.CandidatesJson = null;
                    unmatched++;
                }
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "bank_reconcile.auto", "bank_statement", statementId.ToString(), new { matched, pending, unmatched, toleranceDays });
            await db.SaveChangesAsync();
            return new AutoMatchResult(matched, pending, unmatched);
        });
    }

    public async Task<ReconciliationMatch> ConfirmAsync(SessionContext ctx, Guid statementLineId, Guid journalLineId) => (await ConfirmAsync(ctx, [statementLineId], [journalLineId]))[0];

    /// <summary>
    /// Khớp tay một hoặc nhiều dòng sao kê với một hoặc nhiều dòng sổ (ngân hàng gộp nhiều lệnh thành một dòng, hoặc trả một khoản làm nhiều lần). Tổng có dấu hai bên phải bằng nhau
    /// theo loại tiền của sao kê. Nhóm được ghi bằng các cặp mang chung <see cref="ReconciliationMatch.MatchGroupId"/>, mỗi dòng của hai bên nằm trong ít nhất một cặp.
    /// </summary>
    public async Task<IReadOnlyList<ReconciliationMatch>> ConfirmAsync(SessionContext ctx, IReadOnlyList<Guid> statementLineIds, IReadOnlyList<Guid> journalLineIds)
    {
        ctx.Require(Permissions.BankReconcile);
        if (statementLineIds.Count == 0 || journalLineIds.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ít nhất một dòng sao kê và một dòng sổ.");
        if (statementLineIds.Distinct().Count() != statementLineIds.Count || journalLineIds.Distinct().Count() != journalLineIds.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi dòng chỉ chọn một lần.");
        return await db.InTransactionAsync(async () =>
        {
            var found = await db.BankStatementLines.Where(l => statementLineIds.Contains(l.Id) && l.CompanyId == ctx.CompanyId).ToDictionaryAsync(l => l.Id);
            if (found.Count != statementLineIds.Count) throw new DomainException(ErrorCodes.NotFound, "Dòng sao kê không tồn tại.");
            var list = statementLineIds.Select(id => found[id]).ToList();
            if (list.FirstOrDefault(l => l.Status == StatementLineStatus.Matched) is { } done) throw new DomainException(ErrorCodes.MatchInvalid, $"Dòng sao kê {done.BankReference} đã được đối chiếu.");
            var matches = await MatchCoreAsync(ctx, list, journalLineIds, MatchOrigin.Manual, 0);
            foreach (var sl in list) await audit.AppendAsync(ctx.CompanyId, ctx, "bank_reconcile.confirm", "bank_statement_line", sl.Id.ToString(), new { journalLineIds, group = matches[0].MatchGroupId });
            await db.SaveChangesAsync();
            return matches;
        });
    }

    /// <summary>Hủy đối chiếu. Cặp thuộc một nhóm thì hủy cả nhóm; lệnh chi của mọi dòng sổ trong nhóm trở về Đã ghi sổ.</summary>
    public async Task UnmatchAsync(SessionContext ctx, Guid matchId, string reason)
    {
        ctx.Require(Permissions.BankReconcile);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy đối chiếu.");
        await db.InTransactionAsync(async () =>
        {
            var m = await db.ReconciliationMatches.FirstOrDefaultAsync(x => x.Id == matchId && x.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Kết quả đối chiếu không tồn tại.");
            if (m.VoidedAt is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, "Kết quả đối chiếu đã bị hủy.");
            var all = m.MatchGroupId is { } g ? await db.ReconciliationMatches.Where(x => x.CompanyId == ctx.CompanyId && x.MatchGroupId == g && x.VoidedAt == null).ToListAsync() : [m];
            foreach (var x in all) { x.VoidedAt = clock.UtcNow; x.VoidedBy = ctx.UserId; x.VoidReason = reason; }
            var statementIds = all.Select(x => x.StatementLineId).Distinct().ToList();
            foreach (var sl in await db.BankStatementLines.Where(l => statementIds.Contains(l.Id)).ToListAsync()) sl.Status = StatementLineStatus.Unmatched;
            foreach (var journalLine in all.Select(x => x.JournalLineId).Distinct())
                if (await PaymentOrderForLineAsync(journalLine) is { Status: PaymentOrderStatus.Reconciled } po) { po.UndoReconciliation(); po.RowVersion++; }
            await audit.AppendAsync(ctx.CompanyId, ctx, "bank_reconcile.unmatch", "reconciliation_match", m.Id.ToString(), new { reason, group = m.MatchGroupId, pairs = all.Count });
            await db.SaveChangesAsync();
        });
    }

    /// <param name="currency">Loại tiền cần đối chiếu; trống thì theo sao kê mới nhất của tài khoản.</param>
    public async Task<BankReconciliationReport> ReportAsync(SessionContext ctx, Guid bankAccountId, DateOnly asOf, string? currency = null)
    {
        ctx.Require(Permissions.ReportView);
        var statements = await db.BankStatements.AsNoTracking().Where(s => s.CompanyId == ctx.CompanyId && s.BankAccountId == bankAccountId)
            .Select(s => new { s.Id, s.Currency, s.FromDate, s.ToDate, s.OpeningBalance, s.ClosingBalance }).ToListAsync();
        var code = string.IsNullOrWhiteSpace(currency) ? statements.MaxBy(s => s.ToDate)?.Currency : await Fx.FxPaymentService.ForeignCodeAsync(db, ctx.CompanyId, currency);
        // Tài khoản giữ nhiều loại tiền: loại nào có sao kê riêng thì không tính vào bản đối chiếu đồng tiền hạch toán.
        var others = statements.Where(s => s.Currency != null).Select(s => s.Currency!).ToHashSet();
        var lines = (await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id
                           where l.CompanyId == ctx.CompanyId && l.AccountId == bankAccountId && l.PostingDate <= asOf
                           select new { l.Id, l.Side, l.Amount, l.ForeignCurrency, l.ForeignAmount, l.PostingDate, l.Description, e.VoucherNumber }).AsNoTracking().ToListAsync())
            .Where(l => code is null ? l.ForeignCurrency is null || !others.Contains(l.ForeignCurrency) : l.ForeignCurrency == code)
            .Select(l => new { l.Id, Signed = (int)l.Side * (code is null ? l.Amount : l.ForeignAmount ?? 0), Functional = (int)l.Side * l.Amount, l.PostingDate, l.Description, l.VoucherNumber }).ToList();
        var book = lines.Sum(l => l.Signed);
        // Chỉ coi là đã khớp khi cả HAI phía đều phát sinh đến ngày báo cáo: khoản sổ ghi trước, ngân hàng ghi sau (hoặc ngược lại) vẫn là khoản chênh lệch ở ngày đó. Nhóm thì xét cả nhóm.
        var matches = (await (from m in db.ReconciliationMatches
                             join sl in db.BankStatementLines on m.StatementLineId equals sl.Id
                             join l in db.JournalLines on m.JournalLineId equals l.Id
                             where m.CompanyId == ctx.CompanyId && m.VoidedAt == null && sl.BankAccountId == bankAccountId
                             select new { m.Id, m.MatchGroupId, m.JournalLineId, m.StatementLineId, sl.TransactionDate, l.PostingDate }).AsNoTracking().ToListAsync())
            .GroupBy(m => m.MatchGroupId ?? m.Id).Where(g => g.All(m => m.TransactionDate <= asOf && m.PostingDate <= asOf)).SelectMany(g => g).ToList();
        var matchedLedger = matches.Select(m => m.JournalLineId).ToHashSet();
        var matchedStatement = matches.Select(m => m.StatementLineId).ToHashSet();

        var bookOnly = lines.Where(l => l.Signed != 0 && !matchedLedger.Contains(l.Id))   // dòng đánh giá lại tỷ giá không có nguyên tệ: không phải khoản tiền
            .Select(l => new UnmatchedLedgerLine(l.Id, l.VoucherNumber, l.PostingDate, l.Signed, l.Description))
            .OrderBy(l => l.PostingDate).ToList();

        var own = statements.Where(s => s.Currency == code).ToList();
        var ownIds = own.Select(s => s.Id).ToHashSet();
        var allStatementLines = (await db.BankStatementLines.AsNoTracking()
            .Where(l => l.CompanyId == ctx.CompanyId && l.BankAccountId == bankAccountId && l.TransactionDate <= asOf)
            .OrderBy(l => l.TransactionDate).ThenBy(l => l.LineNo).ToListAsync()).Where(l => ownIds.Contains(l.StatementId)).ToList();
        var statementLines = allStatementLines.Where(l => !matchedStatement.Contains(l.Id)).ToList();
        var statementOnly = new List<UnmatchedStatementLine>();
        var pendingLines = statementLines.Where(l => l.Status == StatementLineStatus.PendingConfirmation).ToList();
        var pool = pendingLines.Count == 0 ? null
            : await LoadLedgerRowsAsync(ctx.CompanyId, bankAccountId, code, pendingLines.Min(l => l.TransactionDate).AddDays(-3), pendingLines.Max(l => l.TransactionDate).AddDays(3));
        foreach (var sl in statementLines)
            statementOnly.Add(new UnmatchedStatementLine(sl.Id, sl.TransactionDate, sl.Amount, sl.BankReference, sl.Description, sl.Status,
                sl.Status == StatementLineStatus.PendingConfirmation ? await CandidatesAsync(ctx.CompanyId, sl, code, 3, pool) : []));

        // Số dư ngân hàng ĐÚNG ngày báo cáo: sao kê còn chạy qua ngày đó thì lấy số dư đầu + giao dịch đến ngày đó, không dùng số dư cuối của sao kê trước.
        var latest = own.Where(s => s.FromDate <= asOf).OrderByDescending(s => s.ToDate).ThenByDescending(s => s.FromDate).FirstOrDefault();
        decimal? bank = latest is null ? null
            : latest.ToDate <= asOf ? latest.ClosingBalance : latest.OpeningBalance + allStatementLines.Where(l => l.StatementId == latest.Id).Sum(l => l.Amount);
        decimal? unexplained = bank is null ? null : bank - (book + statementOnly.Sum(s => s.Amount) - bookOnly.Sum(b => b.SignedAmount));
        return new BankReconciliationReport(bankAccountId, asOf, book, bank, statementOnly, bookOnly, unexplained, code, code is null ? null : lines.Sum(l => l.Functional));
    }

    // ------------------------------------------------------------------

    private async Task<IReadOnlyList<ReconciliationMatch>> MatchCoreAsync(SessionContext ctx, IReadOnlyList<BankStatementLine> statement, IReadOnlyList<Guid> journalLineIds, MatchOrigin origin, int score)
    {
        if (statement.Select(l => l.BankAccountId).Distinct().Count() > 1) throw new DomainException(ErrorCodes.MatchInvalid, "Các dòng sao kê phải cùng một tài khoản ngân hàng.");
        var statementIds = statement.Select(l => l.StatementId).Distinct().ToList();
        var currencies = await db.BankStatements.AsNoTracking().Where(s => statementIds.Contains(s.Id)).Select(s => s.Currency).Distinct().ToListAsync();
        if (currencies.Count != 1) throw new DomainException(ErrorCodes.MatchInvalid, "Các dòng sao kê phải cùng một loại tiền.");
        var currency = currencies[0];
        var found = await db.JournalLines.AsNoTracking().Where(l => journalLineIds.Contains(l.Id) && l.CompanyId == ctx.CompanyId).ToListAsync();
        if (found.Count != journalLineIds.Count) throw new DomainException(ErrorCodes.NotFound, "Dòng sổ cái không tồn tại.");
        if (found.Any(l => l.AccountId != statement[0].BankAccountId)) throw new DomainException(ErrorCodes.MatchInvalid, "Dòng sổ phải cùng tài khoản ngân hàng với dòng sao kê.");
        if (found.Any(l => l.ForeignCurrency != currency || (currency is not null && l.ForeignAmount is null or 0)))
            throw new DomainException(ErrorCodes.MatchInvalid, $"Dòng sổ phải cùng loại tiền với sao kê ({currency ?? "đồng tiền hạch toán"}).");
        var (bank, book) = (statement.Sum(l => l.Amount), found.Sum(l => (int)l.Side * (currency is null ? l.Amount : l.ForeignAmount!.Value)));
        if (bank != book)
            throw new DomainException(ErrorCodes.MatchInvalid, statement.Count == 1 && found.Count == 1
                ? "Dòng sổ phải cùng tài khoản ngân hàng, cùng số tiền và cùng chiều tiền vào/ra với dòng sao kê."
                : $"Tổng các dòng sao kê {bank.Vn(2)} {currency} khác tổng các dòng sổ {book.Vn(2)} {currency}. Chọn lại cho hai bên bằng nhau.");
        if (await db.ReconciliationMatches.AnyAsync(m => journalLineIds.Contains(m.JournalLineId) && m.VoidedAt == null)
            || db.ReconciliationMatches.Local.Any(m => journalLineIds.Contains(m.JournalLineId) && m.VoidedAt == null))
            throw new DomainException(ErrorCodes.MatchInvalid, "Dòng sổ này đã khớp với một giao dịch sao kê khác.");
        var pairs = Math.Max(statement.Count, journalLineIds.Count);
        Guid? group = pairs > 1 ? Ids.New() : null;
        var matches = Enumerable.Range(0, pairs).Select(i => new ReconciliationMatch
        {
            Id = Ids.New(), CompanyId = ctx.CompanyId, StatementLineId = statement[Math.Min(i, statement.Count - 1)].Id, JournalLineId = journalLineIds[Math.Min(i, journalLineIds.Count - 1)],
            MatchGroupId = group, Origin = origin, Score = score, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
        }).ToList();
        db.ReconciliationMatches.AddRange(matches);
        foreach (var sl in statement) { sl.Status = StatementLineStatus.Matched; sl.CandidatesJson = null; }
        foreach (var id in journalLineIds)
            if (await PaymentOrderForLineAsync(id) is { Status: PaymentOrderStatus.Posted } po) { po.MarkReconciled(); po.RowVersion++; }
        return matches;
    }

    private async Task<PaymentOrder?> PaymentOrderForLineAsync(Guid journalLineId)
    {
        var voucherId = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id
                               where l.Id == journalLineId select e.VoucherId).FirstAsync();
        return await db.PaymentOrders.FirstOrDefaultAsync(p => p.VoucherId == voucherId);
    }

    private sealed record LedgerRow(Guid Id, string VoucherNumber, DateOnly PostingDate, decimal Amount, Side Side, string? Description, string VDesc);

    /// <summary>Dòng sổ của TK ngân hàng cùng loại tiền trong khoảng ngày, chưa được ghép với dòng sao kê nào; số tiền theo loại tiền của sao kê.</summary>
    private async Task<List<LedgerRow>> LoadLedgerRowsAsync(Guid companyId, Guid bankAccountId, string? currency, DateOnly fromDate, DateOnly toDate)
        => await (from l in db.JournalLines
                  join e in db.JournalEntries on l.JournalEntryId equals e.Id
                  join v in db.Vouchers on e.VoucherId equals v.Id
                  where l.CompanyId == companyId && l.AccountId == bankAccountId && l.PostingDate >= fromDate && l.PostingDate <= toDate
                        && l.ForeignCurrency == currency && (currency == null || (l.ForeignAmount != null && l.ForeignAmount != 0))
                        && !db.ReconciliationMatches.Any(m => m.JournalLineId == l.Id && m.VoidedAt == null)
                  select new LedgerRow(l.Id, e.VoucherNumber, l.PostingDate, currency == null ? l.Amount : l.ForeignAmount!.Value, l.Side, l.Description, v.Description))
            .AsNoTracking().ToListAsync();

    private async Task<List<MatchCandidate>> CandidatesAsync(Guid companyId, BankStatementLine sl, string? currency, int toleranceDays, List<LedgerRow>? pool = null)
    {
        var side = sl.Amount > 0 ? Side.Debit : Side.Credit;
        var abs = Math.Abs(sl.Amount);
        var fromDate = sl.TransactionDate.AddDays(-toleranceDays);
        var toDate = sl.TransactionDate.AddDays(toleranceDays);
        var rows = (pool ?? await LoadLedgerRowsAsync(companyId, sl.BankAccountId, currency, fromDate, toDate))
            .Where(r => r.Side == side && r.Amount == abs && r.PostingDate >= fromDate && r.PostingDate <= toDate).ToList();

        var reference = IsAutoReference(sl.BankReference) ? "" : sl.BankReference.Trim();   // mã sinh tự động không phải mã ngân hàng thật: không dùng để chấm điểm
        var result = rows.Select(r =>
        {
            var score = 50 - 5 * Math.Abs(r.PostingDate.DayNumber - sl.TransactionDate.DayNumber);
            if (r.PostingDate == sl.TransactionDate) score += 10;
            var byBankRef = reference.Length > 0 && ((r.Description?.Contains(reference, StringComparison.OrdinalIgnoreCase) ?? false)
                                                     || r.VDesc.Contains(reference, StringComparison.OrdinalIgnoreCase));
            var byVoucherNo = r.VoucherNumber.Length > 0 && sl.Description.Contains(r.VoucherNumber, StringComparison.OrdinalIgnoreCase);
            if (byBankRef) score += 40;
            if (byVoucherNo) score += 40;
            return new MatchCandidate(r.Id, r.VoucherNumber, r.PostingDate, (int)side * r.Amount, score, r.Description, byBankRef || byVoucherNo);
        }).OrderByDescending(c => c.Score).ThenBy(c => c.PostingDate).ToList();
        return result;
    }
}
