using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

public sealed record TaxObligationInput(string TaxType, string Authority, DateOnly PeriodFrom, DateOnly PeriodTo, string? Code = null, string? UnitScope = null, DateOnly? DueDate = null, string? Note = null);
public sealed record TaxEntryView(Guid Id, string Kind, decimal Amount, decimal Effect, DateOnly EntryDate, string? VoucherNumber, Guid? VoucherId, Guid? DossierId, Guid? ReversesEntryId, string? Reference, string? Note, bool Counts, string? WhyNot);
public sealed record TaxObligationRow(Guid Id, string TaxType, string Authority, string UnitScope, DateOnly PeriodFrom, DateOnly PeriodTo, string Code, DateOnly? DueDate, string? Note,
    decimal Principal, decimal Adjustment, decimal Paid, decimal Offset, decimal Refund, decimal Remaining, decimal Overpaid, bool Overdue, IReadOnlyList<TaxEntryView> Entries);
public sealed record TaxPaymentCandidate(Guid JournalLineId, Guid VoucherId, string VoucherNumber, DateOnly PostingDate, string AccountCode, string? Description, decimal Amount, decimal Available, bool OnBankStatement);
public sealed record TaxPaymentItem(Guid ObligationId, decimal Amount);
public sealed record TaxLedgerCompare(string TaxType, decimal ObligationRemaining, decimal? LedgerBalance, decimal? Difference, string Note);

/// <summary>
/// Sổ nghĩa vụ thuế: phải nộp, điều chỉnh, đã nộp, bù trừ, hoàn theo sắc thuế, cơ quan, đơn vị, kỳ, mã. Đây là sổ theo dõi: không tạo bút toán, chỉ nối tới chứng từ nộp thuế đã ghi sổ,
/// nên nhập sao kê hay đối chiếu ngân hàng không làm khoản nộp bị ghi hai lần.
/// </summary>
public sealed class TaxObligationService(HakDbContext db, AuditService audit, IClock clock)
{
    public static readonly string[] TaxTypes = ["GTGT", "TNDN", "TNCN", "Nhà thầu", "TTĐB", "Tài nguyên", "Phí BVMT", "XNK", "Khác"];
    private static readonly Dictionary<string, string[]> LedgerRoles = new() { ["GTGT"] = ["VAT_OUTPUT"], ["TNCN"] = ["PAYROLL_PIT_PAYABLE", "DIVIDEND_PIT_PAYABLE"], ["TNDN"] = ["CIT_PAYABLE"],
        ["Nhà thầu"] = ["FCT_VAT_PAYABLE", "FCT_CIT_PAYABLE"], ["Tài nguyên"] = ["RESOURCE_TAX_PAYABLE"], ["Phí BVMT"] = ["PASSTHROUGH_FEE_PAYABLE"] };

    private sealed record Loaded(TaxObligationEntry Entry, string? VoucherNumber, Guid? VoucherId, string? WhyNot) { public bool Counts => WhyNot is null; }

    /// <summary>Dòng của sổ kèm tình trạng tính vào số dư tại ngày: hồ sơ bị từ chối, chứng từ nộp đã bị đảo thì không tính.</summary>
    private async Task<List<Loaded>> EntriesAsync(Guid companyId, DateOnly asOf)
    {
        var rows = await (from e in db.TaxObligationEntries.AsNoTracking()
                          where e.CompanyId == companyId
                          join d in db.TaxDossiers.AsNoTracking() on e.DossierId equals (Guid?)d.Id into ds from d in ds.DefaultIfEmpty()
                          join l in db.JournalLines.AsNoTracking() on e.JournalLineId equals (Guid?)l.Id into ls from l in ls.DefaultIfEmpty()
                          join j in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals j.Id into js from j in js.DefaultIfEmpty()
                          select new { Entry = e, Rejected = d != null && d.Status == TaxDossierStatus.Rejected, VoucherId = (Guid?)j.VoucherId, VoucherNumber = (string?)j.VoucherNumber }).ToListAsync();
        var vouchers = rows.Where(r => r.VoucherId != null).Select(r => r.VoucherId!.Value).Distinct().ToList();
        var reversed = (await ReversedOnAsync(vouchers)).Where(x => x.Value <= asOf).ToDictionary(x => x.Key, x => x.Value);
        return rows.Select(r => new Loaded(r.Entry, r.VoucherNumber, r.VoucherId, r.Entry.EntryDate > asOf ? $"Sau ngày {asOf.Vn()}" : r.Rejected ? "Hồ sơ không được chấp nhận"
            : r.VoucherId is { } v && reversed.TryGetValue(v, out var day) ? $"Chứng từ đã đảo ngày {day.Vn()}" : null)).ToList();
    }

    private async Task<Dictionary<Guid, DateOnly>> ReversedOnAsync(IReadOnlyCollection<Guid> vouchers)
        => await db.Vouchers.AsNoTracking().Where(v => v.ReversesVoucherId != null && vouchers.Contains(v.ReversesVoucherId.Value) && v.Status == VoucherStatus.Posted)
            .GroupBy(v => v.ReversesVoucherId!.Value).Select(g => new { g.Key, Day = g.Min(v => v.PostingDate) }).ToDictionaryAsync(x => x.Key, x => x.Day);

    public async Task<IReadOnlyList<TaxObligationRow>> ListAsync(SessionContext ctx, DateOnly asOf, string? taxType = null)
    {
        ctx.Require(Permissions.ReportView);
        var obligations = await db.TaxObligations.AsNoTracking().Where(o => o.CompanyId == ctx.CompanyId && (taxType == null || o.TaxType == taxType)).ToListAsync();
        var entries = (await EntriesAsync(ctx.CompanyId, asOf)).ToLookup(e => e.Entry.ObligationId);
        return obligations.OrderByDescending(o => o.PeriodFrom).ThenBy(o => o.TaxType, StringComparer.Ordinal).ThenBy(o => o.Code, StringComparer.Ordinal).Select(o =>
        {
            var own = entries[o.Id].OrderBy(e => e.Entry.EntryDate).ThenBy(e => e.Entry.CreatedAt).ToList();
            decimal Sum(TaxObligationEntryKind k) => own.Where(e => e.Counts && e.Entry.Kind == k).Sum(e => e.Entry.Amount);
            var remaining = own.Where(e => e.Counts).Sum(e => e.Entry.Effect);
            return new TaxObligationRow(o.Id, o.TaxType, o.Authority, o.UnitScope, o.PeriodFrom, o.PeriodTo, o.Code, o.DueDate, o.Note, Sum(TaxObligationEntryKind.Declared), Sum(TaxObligationEntryKind.Adjustment),
                Sum(TaxObligationEntryKind.Payment), Sum(TaxObligationEntryKind.Offset), Sum(TaxObligationEntryKind.Refund), Math.Max(0, remaining), Math.Max(0, -remaining), remaining > 0 && o.DueDate < asOf,
                own.Select(e => new TaxEntryView(e.Entry.Id, e.Entry.Kind.ToString(), e.Entry.Amount, e.Entry.Effect, e.Entry.EntryDate, e.VoucherNumber, e.VoucherId, e.Entry.DossierId, e.Entry.ReversesEntryId, e.Entry.Reference, e.Entry.Note, e.Counts, e.WhyNot)).ToList());
        }).ToList();
    }

    /// <summary>Các khoản đã nộp còn hiệu lực của những nghĩa vụ có kỳ nằm trong khoảng đã cho (dòng ngược là số âm).</summary>
    public async Task<IReadOnlyList<(DateOnly Date, decimal Amount)>> PaymentsAsync(SessionContext ctx, string taxType, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var ids = (await db.TaxObligations.AsNoTracking().Where(o => o.CompanyId == ctx.CompanyId && o.TaxType == taxType && o.PeriodFrom >= from && o.PeriodTo <= to).Select(o => o.Id).ToListAsync()).ToHashSet();
        return (await EntriesAsync(ctx.CompanyId, DateOnly.MaxValue)).Where(e => e.Counts && e.Entry.Kind == TaxObligationEntryKind.Payment && ids.Contains(e.Entry.ObligationId)).Select(e => (e.Entry.EntryDate, e.Entry.Amount)).ToList();
    }

    public async Task<Guid> CreateAsync(SessionContext ctx, TaxObligationInput input)
    {
        Require(ctx);
        return await db.InTransactionAsync(async () => { var o = await FindOrCreateAsync(ctx, input, mustBeNew: true); await db.SaveChangesAsync(); return o.Id; });
    }

    private async Task<TaxObligation> FindOrCreateAsync(SessionContext ctx, TaxObligationInput i, bool mustBeNew)
    {
        if (!TaxTypes.Contains(i.TaxType)) throw new DomainException(ErrorCodes.ValidationFailed, $"Sắc thuế phải là một trong: {string.Join(", ", TaxTypes)}.");
        if (i.PeriodTo < i.PeriodFrom) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ không hợp lệ.");
        var authority = TaxText.Required(i.Authority, "cơ quan thuế quản lý", 200);
        var (unit, code) = (TaxText.Optional(i.UnitScope, 50) ?? "", TaxText.Optional(i.Code, 50) ?? "");
        var o = await db.TaxObligations.FirstOrDefaultAsync(x => x.CompanyId == ctx.CompanyId && x.TaxType == i.TaxType && x.Authority == authority && x.UnitScope == unit && x.PeriodFrom == i.PeriodFrom && x.PeriodTo == i.PeriodTo && x.Code == code);
        if (o is not null) return mustBeNew ? throw new DomainException(ErrorCodes.DuplicateSource, "Nghĩa vụ này đã có trong sổ.") : o;
        o = new TaxObligation { Id = Ids.New(), CompanyId = ctx.CompanyId, TaxType = i.TaxType, Authority = authority, UnitScope = unit, PeriodFrom = i.PeriodFrom, PeriodTo = i.PeriodTo, Code = code, DueDate = i.DueDate,
            Note = TaxText.Optional(i.Note, 500), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        db.TaxObligations.Add(o);
        await audit.AppendAsync(ctx.CompanyId, ctx, "tax.obligation.create", "tax_obligation", o.Id.ToString(), new { o.TaxType, o.PeriodFrom, o.PeriodTo, o.Code });
        return o;
    }

    /// <summary>
    /// Đưa số phải nộp của hồ sơ đã nộp vào sổ. Tờ khai lần đầu ghi toàn bộ; tờ khai bổ sung chỉ ghi phần chênh so với hồ sơ trước, vào đúng nghĩa vụ của hồ sơ trước. Mỗi hồ sơ ghi một lần.
    /// </summary>
    public async Task<Guid> FromDossierAsync(SessionContext ctx, Guid dossierId, string authority, string? code, DateOnly? dueDate)
    {
        Require(ctx);
        return await db.InTransactionAsync(async () =>
        {
            var d = await db.TaxDossiers.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == dossierId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Hồ sơ thuế không tồn tại.");
            if (!d.IsFiled) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ đưa vào sổ nghĩa vụ hồ sơ đã ghi nhận là đã nộp.");
            var entries = await db.TaxObligationEntries.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId && e.DossierId != null).ToListAsync();
            var reversed = entries.Where(e => e.ReversesEntryId is not null).Select(e => e.ReversesEntryId!.Value).ToHashSet();
            var live = entries.Where(e => e.ReversesEntryId is null && !reversed.Contains(e.Id)).ToList();
            if (live.Any(e => e.DossierId == d.Id)) throw new DomainException(ErrorCodes.DuplicateSource, "Hồ sơ này đã được đưa vào sổ nghĩa vụ.");
            var amount = Payable(d);
            TaxObligation o;
            if (d.Kind == TaxDossierKind.Supplementary)
            {
                var previous = await db.TaxDossiers.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.Id == d.PreviousId);
                var before = live.FirstOrDefault(e => e.DossierId == previous.Id) ?? throw new DomainException(ErrorCodes.InvalidStateTransition, "Đưa hồ sơ trước đó vào sổ nghĩa vụ trước, rồi mới ghi phần chênh của hồ sơ bổ sung.");
                o = await db.TaxObligations.FirstAsync(x => x.Id == before.ObligationId);
                amount -= Payable(previous);
            }
            else o = await FindOrCreateAsync(ctx, new(d.TaxType, authority, d.PeriodFrom, d.PeriodTo, code, d.UnitScope, dueDate), mustBeNew: false);
            await AddAsync(ctx, o, new TaxObligationEntry { Kind = d.Kind == TaxDossierKind.Original ? TaxObligationEntryKind.Declared : TaxObligationEntryKind.Adjustment, Amount = amount,
                EntryDate = DateOnly.FromDateTime(d.SubmittedAt!.Value.AddHours(7)), DossierId = d.Id, Reference = d.SubmissionReference, Note = d.Kind == TaxDossierKind.Original ? $"Tờ khai {d.FormCode}" : $"Khai bổ sung lần {d.SupplementNo} {d.FormCode}" });
            return o.Id;
        });
    }

    /// <summary>Đầu ghi chú của dòng lấy từ bảng kê, để lần khai sau chỉ ghi phần chênh với chính các dòng này, không lẫn số ấn định hay tiền chậm nộp nhập tay.</summary>
    private const string ListingNote = "Số từ bảng kê";

    /// <summary>
    /// Ghi số phải nộp của một bảng kê (01/TAIN, 01/NTNN, 06/TNCN, phí thu hộ) vào nghĩa vụ của kỳ. Lần đầu ghi toàn bộ; khai lại sau khi số liệu đổi thì chỉ ghi phần chênh; số không đổi thì từ chối.
    /// </summary>
    internal async Task<Guid> DeclareAsync(SessionContext ctx, TaxObligationInput input, decimal amount, DateOnly date, string reference)
    {
        Require(ctx);
        if (amount != Math.Truncate(amount)) throw new DomainException(ErrorCodes.ValidationFailed, "Số thuế phải nộp tính bằng đồng, không có số lẻ.");
        reference = TaxText.Required(reference, "mã giao dịch hoặc số tờ khai", 200);
        return await db.InTransactionAsync(async () =>
        {
            var o = await FindOrCreateAsync(ctx, input, mustBeNew: false);
            await db.SaveChangesAsync();
            var own = await db.TaxObligationEntries.AsNoTracking().Where(e => e.ObligationId == o.Id).ToListAsync();
            var undone = own.Where(e => e.ReversesEntryId is not null).Select(e => e.ReversesEntryId!.Value).ToHashSet();
            var live = own.Where(e => e.ReversesEntryId is null && !undone.Contains(e.Id) && e.Note?.StartsWith(ListingNote, StringComparison.Ordinal) == true).ToList();
            var delta = amount - live.Sum(e => e.Amount);
            if (delta == 0) throw new DomainException(ErrorCodes.DuplicateSource, live.Count > 0 ? "Số của kỳ này đã nằm đủ trong sổ nghĩa vụ thuế." : "Kỳ này không có số phải nộp để đưa vào sổ nghĩa vụ.");
            var first = live.Count == 0 && delta > 0;
            await AddAsync(ctx, o, new TaxObligationEntry { Kind = first ? TaxObligationEntryKind.Declared : TaxObligationEntryKind.Adjustment, Amount = delta, EntryDate = date, Reference = reference, Note = $"{ListingNote} {input.Code ?? input.TaxType}{(first ? "" : ", phần chênh")}" });
            return o.Id;
        });
    }

    /// <summary>Số phải nộp và điều chỉnh đã ghi của các nghĩa vụ có kỳ nằm trong khoảng.</summary>
    internal async Task<decimal> DeclaredAsync(Guid companyId, string taxType, DateOnly from, DateOnly to, string exceptCode)
    {
        var ids = (await db.TaxObligations.AsNoTracking().Where(o => o.CompanyId == companyId && o.TaxType == taxType && o.PeriodFrom >= from && o.PeriodTo <= to && o.Code != exceptCode).Select(o => o.Id).ToListAsync()).ToHashSet();
        return (await EntriesAsync(companyId, DateOnly.MaxValue)).Where(e => e.Counts && ids.Contains(e.Entry.ObligationId) && (e.Entry.Kind is TaxObligationEntryKind.Declared or TaxObligationEntryKind.Adjustment)).Sum(e => e.Entry.Amount);
    }

    private static decimal Payable(TaxDossier d)
    {
        var values = d.Lines.ToDictionary(l => TaxCodes.Normalize(l.Code), l => l.Amount ?? 0m, StringComparer.Ordinal);
        return TaxExpression.Evaluate(TaxFormCatalog.Get(d.FormKey).Payable, c => values[c]);
    }

    /// <summary>Điều chỉnh (ấn định, tiền chậm nộp, miễn giảm) hoặc tiền hoàn đã nhận, theo văn bản của cơ quan thuế.</summary>
    public async Task<Guid> RecordAsync(SessionContext ctx, Guid obligationId, TaxObligationEntryKind kind, decimal amount, DateOnly date, string reference, string? note)
    {
        Require(ctx);
        if (kind is not (TaxObligationEntryKind.Declared or TaxObligationEntryKind.Adjustment or TaxObligationEntryKind.Refund)) throw new DomainException(ErrorCodes.ValidationFailed, "Tiền nộp phải nối với chứng từ; bù trừ dùng chức năng bù trừ.");
        TaxText.Money(kind == TaxObligationEntryKind.Adjustment ? Math.Abs(amount) : amount, "Số tiền");
        reference = TaxText.Required(reference, "số văn bản hoặc căn cứ", 200);
        return await db.InTransactionAsync(async () =>
        {
            var o = await FindAsync(ctx, obligationId);
            if (kind == TaxObligationEntryKind.Refund && await RemainingAsync(ctx, o.Id) is var r && -r < amount) throw new DomainException(ErrorCodes.ValidationFailed, $"Tiền hoàn lớn hơn số nộp thừa {Math.Max(0, -r).Vn()} đồng.");
            return (await AddAsync(ctx, o, new TaxObligationEntry { Kind = kind, Amount = amount, EntryDate = date, Reference = reference, Note = TaxText.Optional(note, 500) })).Id;
        });
    }

    /// <summary>Số dòng tối đa trả cho màn chọn chứng từ nộp thuế: tính trên các dòng còn tiền chưa nối, không phải trên mọi dòng.</summary>
    public const int CandidateLimit = 500;

    /// <summary>
    /// Dòng Nợ tài khoản thuế trên chứng từ chi tiền đã ghi sổ, còn phần chưa phân bổ. Điều kiện "còn tiền" áp trước giới hạn: đọc theo lô có thứ tự ổn định
    /// (ngày, số chứng từ, Id) đến khi đủ <see cref="CandidateLimit"/> dòng còn tiền hoặc hết dữ liệu, để dòng cũ còn tiền không bị 500 dòng mới đã nối hết che mất.
    /// </summary>
    public async Task<IReadOnlyList<TaxPaymentCandidate>> CandidatesAsync(SessionContext ctx, string taxType, Guid? accountId, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var accounts = await AccountsAsync(ctx, taxType, accountId);
        if (accounts.Count == 0) throw new DomainException(ErrorCodes.RuleRoleUnmapped, "Chưa khai tài khoản thuế cho sắc thuế này (Thiết lập → Vai trò tài khoản); chọn tài khoản thuế rồi tìm lại.");
        var query = from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.Id join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                    where l.CompanyId == ctx.CompanyId && accounts.Contains(l.AccountId) && l.Side == Side.Debit && l.PostingDate >= @from && l.PostingDate <= to && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null
                          && db.JournalLines.Any(c => c.JournalEntryId == e.Id && c.Side == Side.Credit && db.Accounts.Any(x => x.Id == c.AccountId && x.CashKind != CashKind.None))
                    orderby l.PostingDate descending, e.VoucherNumber descending, l.Id
                    select new { l.Id, l.Amount, l.PostingDate, l.Description, e.VoucherId, e.VoucherNumber, a.Code, EntryId = e.Id };
        var result = new List<TaxPaymentCandidate>();
        const int batch = CandidateLimit;
        for (var offset = 0; result.Count < CandidateLimit; offset += batch)
        {
            var lines = await query.Skip(offset).Take(batch).ToListAsync();
            if (lines.Count == 0) break;
            var ids = lines.Select(l => (Guid?)l.Id).ToList();
            var used = (await db.TaxObligationEntries.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && ids.Contains(x.JournalLineId)).Select(x => new { x.JournalLineId, x.Amount }).ToListAsync()).GroupBy(x => x.JournalLineId!.Value).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
            var open = lines.Where(l => l.Amount - used.GetValueOrDefault(l.Id) > 0).ToList();
            var entryIds = open.Select(l => l.EntryId).ToList();
            var matched = (await (from m in db.ReconciliationMatches.AsNoTracking() join l in db.JournalLines.AsNoTracking() on m.JournalLineId equals l.Id where m.VoidedAt == null && entryIds.Contains(l.JournalEntryId) select l.JournalEntryId).ToListAsync()).ToHashSet();
            result.AddRange(open.Select(l => new TaxPaymentCandidate(l.Id, l.VoucherId, l.VoucherNumber, l.PostingDate, l.Code, l.Description, l.Amount, l.Amount - used.GetValueOrDefault(l.Id), matched.Contains(l.EntryId))));
            if (lines.Count < batch) break;
        }
        return result.Count > CandidateLimit ? result.GetRange(0, CandidateLimit) : result;
    }

    /// <summary>Nối một dòng nộp thuế đã ghi sổ với một hay nhiều nghĩa vụ. Tổng nối không vượt số tiền của dòng; không tạo bút toán.</summary>
    public async Task<int> PayAsync(SessionContext ctx, Guid journalLineId, IReadOnlyList<TaxPaymentItem> items, string? reference)
    {
        Require(ctx);
        if (items.Count is 0 or > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ít nhất một nghĩa vụ được nộp.");
        if (items.GroupBy(i => i.ObligationId).Any(g => g.Count() > 1)) throw new DomainException(ErrorCodes.ValidationFailed, "Một nghĩa vụ chỉ được chọn một lần trên cùng giấy nộp tiền.");
        foreach (var i in items) TaxText.Money(i.Amount, "Số tiền nộp");
        return await db.InTransactionAsync(async () =>
        {
            var l = await (from x in db.JournalLines.AsNoTracking() join e in db.JournalEntries.AsNoTracking() on x.JournalEntryId equals e.Id join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.Id
                           where x.Id == journalLineId && x.CompanyId == ctx.CompanyId select new { x.Id, x.Side, x.Amount, x.PostingDate, e.VoucherNumber, v.Status, v.ReversesVoucherId,
                               Cash = db.JournalLines.Any(c => c.JournalEntryId == e.Id && c.Side == Side.Credit && db.Accounts.Any(a => a.Id == c.AccountId && a.CashKind != CashKind.None)),
                               IsCash = db.Accounts.Any(a => a.Id == x.AccountId && a.CashKind != CashKind.None) }).FirstOrDefaultAsync() ?? throw new DomainException(ErrorCodes.NotFound, "Dòng sổ cái không tồn tại ở công ty này.");
            if (l.Status != VoucherStatus.Posted || l.ReversesVoucherId is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {l.VoucherNumber} chưa ghi sổ, đã đảo hoặc là bút toán đảo nên không dùng làm tiền nộp thuế.");
            if (l.Side != Side.Debit || !l.Cash || l.IsCash) throw new DomainException(ErrorCodes.ValidationFailed, "Tiền nộp thuế phải là dòng ghi Nợ tài khoản thuế trên chứng từ chi tiền.");
            var used = (await db.TaxObligationEntries.AsNoTracking().Where(x => x.JournalLineId == l.Id).Select(x => x.Amount).ToListAsync()).Sum();
            if (used + items.Sum(i => i.Amount) > l.Amount) throw new DomainException(ErrorCodes.SettlementExceedsOpen, $"Chứng từ {l.VoucherNumber} chỉ còn {(l.Amount - used).Vn()} đồng chưa nối với nghĩa vụ nào.");
            foreach (var i in items)
                await AddAsync(ctx, await FindAsync(ctx, i.ObligationId), new TaxObligationEntry { Kind = TaxObligationEntryKind.Payment, Amount = i.Amount, EntryDate = l.PostingDate, JournalLineId = l.Id, Reference = TaxText.Optional(reference, 200) });
            return items.Count;
        });
    }

    /// <summary>Chuyển số nộp thừa của nghĩa vụ này sang nghĩa vụ còn phải nộp khác, theo văn bản bù trừ.</summary>
    public async Task OffsetAsync(SessionContext ctx, Guid fromId, Guid toId, decimal amount, DateOnly date, string reference)
    {
        Require(ctx);
        TaxText.Money(amount, "Số bù trừ");
        reference = TaxText.Required(reference, "số văn bản bù trừ", 200);
        if (fromId == toId) throw new DomainException(ErrorCodes.ValidationFailed, "Hai nghĩa vụ phải khác nhau.");
        await db.InTransactionAsync(async () =>
        {
            var (a, b) = (await FindAsync(ctx, fromId), await FindAsync(ctx, toId));
            var (over, owed) = (-await RemainingAsync(ctx, a.Id), await RemainingAsync(ctx, b.Id));
            if (over < amount) throw new DomainException(ErrorCodes.ValidationFailed, $"Nghĩa vụ chuyển đi chỉ nộp thừa {Math.Max(0, over).Vn()} đồng.");
            if (owed < amount) throw new DomainException(ErrorCodes.ValidationFailed, $"Nghĩa vụ nhận chỉ còn phải nộp {Math.Max(0, owed).Vn()} đồng.");
            var (x, y) = (Ids.New(), Ids.New());
            await AddAsync(ctx, a, new TaxObligationEntry { Id = x, CounterEntryId = y, Kind = TaxObligationEntryKind.Offset, Amount = -amount, EntryDate = date, Reference = reference });
            await AddAsync(ctx, b, new TaxObligationEntry { Id = y, CounterEntryId = x, Kind = TaxObligationEntryKind.Offset, Amount = amount, EntryDate = date, Reference = reference });
        });
    }

    /// <summary>Ghi dòng ngược cho dòng nhập sai (bù trừ thì ngược cả hai phía).</summary>
    public async Task ReverseAsync(SessionContext ctx, Guid entryId, string reason)
    {
        Require(ctx);
        reason = TaxText.Required(reason, "lý do", 500);
        await db.InTransactionAsync(async () =>
        {
            var e = await db.TaxObligationEntries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == entryId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Dòng này không tồn tại.");
            var pair = new List<TaxObligationEntry> { e };
            if (e.CounterEntryId is { } c) pair.Add(await db.TaxObligationEntries.AsNoTracking().FirstAsync(x => x.Id == c));
            var ids = pair.Select(p => (Guid?)p.Id).ToList();
            if (e.ReversesEntryId is not null || await db.TaxObligationEntries.AnyAsync(x => ids.Contains(x.ReversesEntryId))) throw new DomainException(ErrorCodes.InvalidStateTransition, "Dòng này đã được ghi ngược hoặc chính là dòng ngược.");
            // Dòng ngược mang cùng ngày với dòng gốc nên hai dòng luôn triệt tiêu ở mọi ngày báo cáo.
            foreach (var p in pair)
                await AddAsync(ctx, await FindAsync(ctx, p.ObligationId), new TaxObligationEntry { Kind = p.Kind, Amount = -p.Amount, EntryDate = p.EntryDate, DossierId = p.DossierId, JournalLineId = p.JournalLineId, ReversesEntryId = p.Id, Reference = p.Reference, Note = reason });
        });
    }

    /// <summary>So số còn phải nộp trên sổ nghĩa vụ với số dư tài khoản thuế trên sổ cái.</summary>
    public async Task<IReadOnlyList<TaxLedgerCompare>> CompareLedgerAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var rows = await ListAsync(ctx, asOf);
        var result = new List<TaxLedgerCompare>();
        foreach (var type in LedgerRoles.Keys)
        {
            var own = rows.Where(r => r.TaxType == type).Sum(r => r.Remaining - r.Overpaid);
            var accounts = await AccountsAsync(ctx, type, null);
            if (accounts.Count == 0) { result.Add(new(type, own, null, null, $"Chưa khai tài khoản cho vai trò {string.Join(", ", LedgerRoles[type])}.")); continue; }
            var sums = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && accounts.Contains(l.AccountId) && l.PostingDate <= asOf).GroupBy(l => l.Side).Select(g => new { g.Key, T = g.Sum(l => l.Amount) }).ToListAsync();
            var balance = sums.Where(s => s.Key == Side.Credit).Sum(s => s.T) - sums.Where(s => s.Key == Side.Debit).Sum(s => s.T);
            result.Add(new(type, own, balance, balance - own, balance == own ? "Khớp." : "Lệch: kỳ chưa đưa vào sổ nghĩa vụ, tiền nộp chưa nối, hoặc bút toán ngoài tờ khai."));
        }
        return result;
    }

    // ----------------

    private static void Require(SessionContext ctx) => ctx.RequireAny(Permissions.TaxResult, Permissions.ConfigManage);
    private async Task<TaxObligation> FindAsync(SessionContext ctx, Guid id) => await db.TaxObligations.FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Nghĩa vụ thuế không tồn tại.");
    private async Task<decimal> RemainingAsync(SessionContext ctx, Guid id) => (await EntriesAsync(ctx.CompanyId, DateOnly.MaxValue)).Where(e => e.Counts && e.Entry.ObligationId == id).Sum(e => e.Entry.Effect);

    private async Task<TaxObligationEntry> AddAsync(SessionContext ctx, TaxObligation o, TaxObligationEntry e)
    {
        if (e.Id == Guid.Empty) e.Id = Ids.New();
        (e.CompanyId, e.ObligationId, e.CreatedAt, e.CreatedBy) = (ctx.CompanyId, o.Id, clock.UtcNow, ctx.UserId);
        o.RowVersion++;   // hai người cùng ghi một nghĩa vụ: người sau phải tải lại
        db.TaxObligationEntries.Add(e);
        await audit.AppendAsync(ctx.CompanyId, ctx, "tax.obligation." + e.Kind.ToString().ToLowerInvariant(), "tax_obligation", o.Id.ToString(), new { e.Amount, e.EntryDate, e.JournalLineId, e.DossierId, e.ReversesEntryId });
        await db.SaveChangesAsync();
        return e;
    }

    private async Task<List<Guid>> AccountsAsync(SessionContext ctx, string taxType, Guid? accountId)
    {
        var all = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToListAsync();
        List<Guid> roots;
        if (accountId is { } id) roots = all.Any(a => a.Id == id) ? [id] : throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản không tồn tại.");
        else
        {
            var roles = LedgerRoles.GetValueOrDefault(taxType) ?? [];
            roots = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && roles.Contains(m.RoleCode)).Select(m => m.AccountId).ToListAsync();
        }
        return roots.SelectMany(r => VatOffsetService.Subtree(all, r)).Select(a => a.Id).Distinct().ToList();
    }
}
