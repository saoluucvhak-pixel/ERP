using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Ledger;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Settlement;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Settlement;

public sealed record OpenItem(Guid JournalLineId, Guid VoucherId, string VoucherNumber, string VoucherType, DateOnly PostingDate, DateOnly DueDate,
    Guid AccountId, Guid PartnerId, Side Side, decimal Amount, decimal Allocated, decimal Open, string? Description,
    string? ForeignCurrency = null, decimal? ForeignAmount = null, decimal? OpenForeign = null, int LineNo = 0,
    Guid? OriginLineId = null, string? OriginVoucherNumber = null, bool NoDueDate = false)
{
    /// <summary>Dòng còn phải theo dõi: còn tiền hạch toán, hoặc còn nguyên tệ dù phần quy đổi đã làm tròn về 0.</summary>
    public bool HasOpen => Open != 0 || (OpenForeign ?? 0) != 0;
}

/// <summary>Một cặp ghép tự động, kèm số còn lại của mỗi khoản sau khi ghép.</summary>
public sealed record AutoAllocationPair(Guid DebitLineId, string DebitVoucherNumber, DateOnly DueDate, Guid CreditLineId, string CreditVoucherNumber, DateOnly CreditDate,
    decimal Amount, decimal DebitAfter, decimal CreditAfter);
/// <summary>Khoản chưa dùng hết: số mở tại ngày xem, số còn được phép phân bổ và số còn lại sau khi ghép.</summary>
public sealed record AutoAllocationRest(Guid JournalLineId, string VoucherNumber, Side Side, decimal Open, decimal Usable, decimal After);
public sealed record AutoAllocationPlan(DateOnly Date, IReadOnlyList<AutoAllocationPair> Pairs, IReadOnlyList<AutoAllocationRest> Rest, decimal Total);
public sealed record AutoAllocationExpected(Guid DebitLineId, Guid CreditLineId, decimal Amount);

public sealed record AllocationPage(IReadOnlyList<AllocationRow> Rows, int Total);

public sealed record AllocationRow(Guid Id, DateOnly AllocationDate, decimal Amount, decimal? ForeignAmount, string Origin, bool IsActive, string? VoidReason,
    string DebitVoucherNumber, string CreditVoucherNumber, DateTime CreatedAt, string? OwnedBy = null);

public sealed record AgingRow(Guid PartnerId, string PartnerCode, string PartnerName, decimal NotDue, IReadOnlyList<decimal> Buckets,
    decimal OpenObligations, decimal UnappliedCredits, decimal Net, decimal DueToday = 0, decimal NoDueDate = 0);

public sealed record AgingAccountReport(Guid AccountId, string Code, string Name, string Nature, AgingReport Report);

public sealed record AgingReport(Guid AccountId, string AccountCode, DateOnly AsOf, IReadOnlyList<string> BucketLabels, IReadOnlyList<AgingRow> Rows);

/// <param name="Difference">Chênh số dư: sổ chi tiết trừ sổ cái (0 ở dòng phân bổ vượt, vì phân bổ vượt không làm lệch số dư).</param>
/// <param name="Overallocated">Số phân bổ vượt của một dòng (dương); 0 ở dòng chênh số dư.</param>
/// <param name="LineAmount">Số tiền của dòng bị phân bổ vượt.</param>
/// <param name="Allocated">Tổng đã phân bổ cho dòng bị phân bổ vượt.</param>
/// <param name="SubledgerDebit">Tổng các khoản Nợ còn mở của đối tượng (dòng chênh số dư).</param>
/// <param name="SubledgerCredit">Tổng các khoản Có còn mở của đối tượng (dòng chênh số dư).</param>
public sealed record ReconcileRow(Guid AccountId, string AccountCode, Guid? PartnerId, decimal LedgerBalance, decimal SubledgerBalance, decimal Difference, string? Issue,
    decimal Overallocated = 0, decimal LineAmount = 0, decimal Allocated = 0, Guid? VoucherId = null, Guid? JournalLineId = null, decimal SubledgerDebit = 0, decimal SubledgerCredit = 0);

public sealed record SubledgerReconciliation(DateOnly AsOf, IReadOnlyList<ReconcileRow> Rows)
{
    public bool IsReconciled => Rows.All(r => r.Difference == 0 && r.Issue is null);
}

/// <summary>
/// Receivables/payables subledger built on open items (master prompt §14). An open item is a posted
/// journal line on an account with <see cref="OpenItemNature"/> ≠ None. Its remaining balance is the
/// line amount minus active <see cref="SettlementAllocation"/>s. Voiding an allocation is retroactive
/// (it was wrong), so historical reports re-run after a void reflect the correction; both the original
/// allocation and the void remain in the table and the audit log.
/// </summary>
public sealed class SettlementService(HakDbContext db, AuditService audit, IClock clock)
{
    // ---------------------------------------------------------------- commands

    /// <summary>
    /// Manual matching. Two foreign-currency items must be matched with the foreign amount and only when that amount has the same
    /// carrying amount on both items; otherwise the difference is a realised FX gain/loss and needs a voucher (thu/chi ngoại tệ).
    /// </summary>
    public async Task<SettlementAllocation> AllocateAsync(SessionContext ctx, Guid lineA, Guid lineB, decimal amount, DateOnly? date = null, decimal? foreignAmount = null)
    {
        ctx.Require(Permissions.SettlementManage);
        return await db.InTransactionAsync(async () =>
        {
            var a = await FindLineAsync(ctx.CompanyId, lineA);
            var b = await FindLineAsync(ctx.CompanyId, lineB);
            var (debit, credit) = a.Side == Side.Debit ? (a, b) : (b, a);
            var effective = date ?? Max(a.PostingDate, b.PostingDate);
            await RequireOpenPeriodAsync(ctx.CompanyId, effective);
            if (debit.ForeignCurrency is not null && debit.ForeignAmount is not null && credit.ForeignAmount is not null)
            {
                if (foreignAmount is not { } fa)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Khoản ngoại tệ {debit.ForeignCurrency}: phải nhập số nguyên tệ phân bổ.");
                var dp = await FunctionalDecimalsAsync(ctx.CompanyId);
                var (dF, dV) = await OpenBothAsync(debit);
                var (cF, cV) = await OpenBothAsync(credit);
                var dBook = Domain.Fx.FxSettlementMath.BookValue(dF, dV, fa, dp);
                var cBook = Domain.Fx.FxSettlementMath.BookValue(cF, cV, fa, dp);
                if (dBook != amount || cBook != amount)
                    throw new DomainException(ErrorCodes.FxBookValue,
                        $"{fa} {debit.ForeignCurrency} có giá trị ghi sổ {dBook} bên Nợ và {cBook} bên Có (khác {amount}); lập chứng từ bù trừ có dòng chênh lệch tỷ giá.");
            }
            var alloc = await AllocateCoreAsync(ctx.CompanyId, debit, credit, amount, effective, SettlementOrigins.Manual, null, ctx.UserId, foreignAmount);
            await audit.AppendAsync(ctx.CompanyId, ctx, "settlement.allocate", "settlement_allocation", alloc.Id.ToString(),
                new { debit = debit.Id, credit = credit.Id, amount, foreignAmount, effective });
            await db.SaveChangesAsync();
            return alloc;
        });
    }

    /// <summary>
    /// Chia MỘT khoản (ví dụ phiếu thu, hoặc khoản có chưa phân bổ) cho NHIỀU chứng từ đối ứng trong một giao dịch: toàn bộ thành công hoặc không phân bổ gì.
    /// Mỗi mục có số tiền riêng; bỏ trống thì lấp theo thứ tự cho tới hết số còn lại của khoản gốc hoặc của chứng từ. Chỉ khoản VND (khoản ngoại tệ đi qua màn Ngoại tệ).
    /// Chỉ ghi phân bổ: không tạo dòng tiền hay bút toán mới.
    /// </summary>
    public async Task<IReadOnlyList<SettlementAllocation>> AllocateManyAsync(SessionContext ctx, Guid anchorLineId, IReadOnlyList<(Guid LineId, decimal? Amount)> targets, DateOnly? date = null)
    {
        ctx.Require(Permissions.SettlementManage);
        if (targets.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chưa chọn chứng từ để phân bổ.");
        if (targets.Select(t => t.LineId).Distinct().Count() != targets.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Một chứng từ chỉ được chọn một lần.");
        if (targets.Any(t => t.Amount is <= 0)) throw new DomainException(ErrorCodes.ValidationFailed, "Số tiền phân bổ phải lớn hơn 0.");
        return await db.InTransactionAsync(async () =>
        {
            var anchor = await FindLineAsync(ctx.CompanyId, anchorLineId);
            if (anchor.ForeignCurrency is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Khoản ngoại tệ phân bổ qua màn Ngoại tệ.");
            var open = (await OpenItemsCoreAsync(ctx.CompanyId, anchor.AccountId, anchor.PartnerId ?? throw new DomainException(ErrorCodes.PartnerRequired, "Khoản gốc phải có đối tượng."),
                DateOnly.MaxValue)).ToDictionary(i => i.JournalLineId);
            var anchorOpen = open.TryGetValue(anchor.Id, out var ao) ? ao.Open : 0;
            var created = new List<SettlementAllocation>();
            var remaining = anchorOpen;
            foreach (var (lineId, requested) in targets)
            {
                if (remaining <= 0) break;
                var line = await FindLineAsync(ctx.CompanyId, lineId);
                if (line.Side == anchor.Side) throw new DomainException(ErrorCodes.ValidationFailed, "Chứng từ chọn phải ở bên đối ứng với khoản gốc.");
                if (line.ForeignCurrency is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Khoản ngoại tệ phân bổ qua màn Ngoại tệ.");
                if (line.AccountId != anchor.AccountId || line.PartnerId != anchor.PartnerId) throw new DomainException(ErrorCodes.ValidationFailed, "Chứng từ phải cùng tài khoản công nợ và cùng đối tượng với khoản gốc.");
                var lineOpen = open.TryGetValue(line.Id, out var lo) ? lo.Open : 0;
                var amount = requested ?? Math.Min(remaining, lineOpen);
                if (amount <= 0) continue;
                if (amount > lineOpen || amount > remaining)
                    throw new DomainException(ErrorCodes.SettlementExceedsOpen, $"Phân bổ {amount} vượt số còn lại (chứng từ {lineOpen}, khoản gốc {remaining}).");
                var (debit, credit) = anchor.Side == Side.Debit ? (anchor, line) : (line, anchor);
                var effective = date ?? Max(anchor.PostingDate, line.PostingDate);
                await RequireOpenPeriodAsync(ctx.CompanyId, effective);
                created.Add(await AllocateCoreAsync(ctx.CompanyId, debit, credit, amount, effective, SettlementOrigins.Manual, null, ctx.UserId));
                remaining -= amount;
            }
            if (created.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Không có khoản nào còn mở để phân bổ.");
            await audit.AppendAsync(ctx.CompanyId, ctx, "settlement.allocate_many", "settlement_allocation", anchor.Id.ToString(),
                new { anchor = anchor.Id, date, count = created.Count, total = created.Sum(x => x.Amount), lines = created.Select(x => new { x.Id, x.Amount }) });
            await db.SaveChangesAsync();
            return (IReadOnlyList<SettlementAllocation>)created;
        });
    }

    public async Task VoidAsync(SessionContext ctx, Guid allocationId, string reason)
    {
        ctx.Require(Permissions.SettlementManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy phân bổ.");
        await db.InTransactionAsync(async () =>
        {
            var a = await db.SettlementAllocations.FirstOrDefaultAsync(x => x.Id == allocationId && x.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Phân bổ không tồn tại.");
            if (!a.IsActive) throw new DomainException(ErrorCodes.InvalidStateTransition, "Phân bổ đã bị hủy trước đó.");
            if (await OwnedByAsync(a) is { } owner) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phân bổ này do {owner} tạo ra; hủy riêng sẽ làm lệch công nợ với nghiệp vụ nguồn. Đảo hoặc hủy ở nghiệp vụ đó.");
            await RequireOpenPeriodAsync(ctx.CompanyId, a.AllocationDate);
            Void(a, ctx.UserId, reason);
            await audit.AppendAsync(ctx.CompanyId, ctx, "settlement.void", "settlement_allocation", a.Id.ToString(), new { reason, a.Amount });
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Nghiệp vụ hệ thống sở hữu phân bổ (đảo, đánh giá lại, thay thế hóa đơn, chiết khấu, chứng từ phân hệ, khoản ngoại tệ); null khi được phép hủy riêng.</summary>
    private async Task<string?> OwnedByAsync(SettlementAllocation a)
    {
        var v = await db.Vouchers.AsNoTracking().Where(x => x.Id == a.SourceVoucherId).Select(x => new { x.Number, x.VoucherType, x.SourceSystem }).FirstOrDefaultAsync();
        return OwnedBy(a, v is null ? null : (v.Number, v.VoucherType, v.SourceSystem));
    }

    private static string? OwnedBy(SettlementAllocation a, (string Number, string VoucherType, string? SourceSystem)? source)
    {
        if (a.Origin is SettlementOrigins.Manual or SettlementOrigins.Auto) return null;
        if (a.Origin == SettlementOrigins.Reversal) return "bút toán đảo";
        if (a.Origin == SettlementOrigins.InvoiceReplacement) return "hóa đơn thay thế";
        if (a.Origin == SettlementOrigins.Payroll) return "bảng lương";
        if (source is not { } v) return null;
        if (v.VoucherType == Domain.Vouchers.VoucherTypes.Revaluation) return $"bút toán đánh giá lại ngoại tệ {v.Number}";
        if (v.SourceSystem?.StartsWith("HAK.", StringComparison.Ordinal) == true) return $"chứng từ {v.Number} của phân hệ nghiệp vụ";
        return a.ForeignAmount is not null ? $"chứng từ thanh toán ngoại tệ {v.Number}" : null;
    }

    /// <summary>
    /// Danh sách ghép tự động: khoản đến hạn trước dùng trước (hạn nợ → ngày ghi sổ → số chứng từ → số dòng), chỉ khoản đồng tiền hạch toán. Khoản ngoại tệ có tỷ giá ghi sổ riêng
    /// nên phải ghép bằng chứng từ có dòng chênh lệch tỷ giá. Số dùng để ghép là số còn được phép phân bổ từ ngày chọn, có thể nhỏ hơn số mở tại ngày đó vì các phân bổ sau ngày.
    /// </summary>
    public async Task<AutoAllocationPlan> PreviewAutoAsync(SessionContext ctx, Guid accountId, Guid partnerId, DateOnly date)
    {
        ctx.Require(Permissions.ReportView);
        return await AutoPlanAsync(ctx.CompanyId, accountId, partnerId, date);
    }

    private async Task<AutoAllocationPlan> AutoPlanAsync(Guid companyId, Guid accountId, Guid partnerId, DateOnly date)
    {
        var items = (await OpenItemsCoreAsync(companyId, accountId, partnerId, date)).Where(i => i.ForeignCurrency is null && i.Open > 0)
            .OrderBy(i => i.DueDate).ThenBy(i => i.PostingDate).ThenBy(i => i.VoucherNumber, StringComparer.Ordinal).ThenBy(i => i.LineNo).ThenBy(i => i.JournalLineId).ToList();
        var usable = new Dictionary<Guid, decimal>();
        foreach (var i in items)
        {
            var line = await FindLineAsync(companyId, i.JournalLineId);
            usable[i.JournalLineId] = Math.Max(0, Math.Min(i.Open, Math.Min(await OpenAmountAsync(line), (await LeastOpenFromAsync(line, date)).Amount)));
        }
        var debits = new Queue<OpenItem>(items.Where(i => i.Side == Side.Debit && usable[i.JournalLineId] > 0));
        var credits = new Queue<OpenItem>(items.Where(i => i.Side == Side.Credit && usable[i.JournalLineId] > 0));
        var left = new Dictionary<Guid, decimal>(usable);
        var pairs = new List<AutoAllocationPair>();
        while (debits.TryPeek(out var d) && credits.TryPeek(out var c))
        {
            var amt = Math.Min(left[d.JournalLineId], left[c.JournalLineId]);
            left[d.JournalLineId] -= amt; left[c.JournalLineId] -= amt;
            pairs.Add(new AutoAllocationPair(d.JournalLineId, d.VoucherNumber, d.DueDate, c.JournalLineId, c.VoucherNumber, c.PostingDate, amt, left[d.JournalLineId], left[c.JournalLineId]));
            if (left[d.JournalLineId] == 0) debits.Dequeue();
            if (left[c.JournalLineId] == 0) credits.Dequeue();
        }
        var rest = items.Where(i => left[i.JournalLineId] > 0 || usable[i.JournalLineId] < i.Open)
            .Select(i => new AutoAllocationRest(i.JournalLineId, i.VoucherNumber, i.Side, i.Open, usable[i.JournalLineId], left[i.JournalLineId])).ToList();
        return new AutoAllocationPlan(date, pairs, rest, pairs.Sum(p => p.Amount));
    }

    /// <summary>Ghi các cặp của <see cref="PreviewAutoAsync"/>. <paramref name="expected"/>: danh sách người dùng đã xem; số liệu đổi thì từ chối để xem lại.</summary>
    public async Task<IReadOnlyList<SettlementAllocation>> AutoAllocateAsync(SessionContext ctx, Guid accountId, Guid partnerId, DateOnly date, IReadOnlyList<AutoAllocationExpected>? expected = null)
    {
        ctx.Require(Permissions.SettlementManage);
        return await db.InTransactionAsync(async () =>
        {
            await RequireOpenPeriodAsync(ctx.CompanyId, date);
            var plan = await AutoPlanAsync(ctx.CompanyId, accountId, partnerId, date);
            if (expected is not null && !expected.SequenceEqual(plan.Pairs.Select(p => new AutoAllocationExpected(p.DebitLineId, p.CreditLineId, p.Amount))))
                throw new DomainException(ErrorCodes.ConcurrencyConflict, "Công nợ đã thay đổi sau khi xem trước; xem lại danh sách ghép rồi mới ghi.");
            var created = new List<SettlementAllocation>();
            foreach (var p in plan.Pairs)
                created.Add(await AllocateCoreAsync(ctx.CompanyId, await FindLineAsync(ctx.CompanyId, p.DebitLineId), await FindLineAsync(ctx.CompanyId, p.CreditLineId), p.Amount, date,
                    SettlementOrigins.Auto, null, ctx.UserId));
            await audit.AppendAsync(ctx.CompanyId, ctx, "settlement.auto", "partner", partnerId.ToString(),
                new { accountId, date, count = created.Count, total = created.Sum(x => x.Amount) });
            await db.SaveChangesAsync();
            return (IReadOnlyList<SettlementAllocation>)created;
        });
    }

    // ---------------------------------------------------------------- queries

    public async Task<IReadOnlyList<OpenItem>> OpenItemsAsync(SessionContext ctx, Guid accountId, Guid? partnerId, DateOnly asOf, bool includeSettled = false)
    {
        ctx.Require(Permissions.ReportView);
        var items = await OpenItemsCoreAsync(ctx.CompanyId, accountId, partnerId, asOf);
        return includeSettled ? items : items.Where(i => i.HasOpen).ToList();
    }

    /// <summary>Allocations (active and voided) of one account + partner, newest first, with the vouchers on both sides.</summary>
    public async Task<IReadOnlyList<AllocationRow>> AllocationsAsync(SessionContext ctx, Guid accountId, Guid partnerId, int take = 200)
        => (await AllocationPageAsync(ctx, accountId, partnerId, null, null, 0, take)).Rows;

    /// <summary>Lịch sử phân bổ theo trang, có tổng số dòng; lọc theo ngày phân bổ. OwnedBy khác null: phân bổ do nghiệp vụ nguồn sở hữu, không hủy riêng được.</summary>
    public async Task<AllocationPage> AllocationPageAsync(SessionContext ctx, Guid accountId, Guid partnerId, DateOnly? from, DateOnly? to, int skip, int take)
    {
        ctx.Require(Permissions.ReportView);
        var q = db.SettlementAllocations.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.AccountId == accountId && a.PartnerId == partnerId);
        if (from is not null) q = q.Where(a => a.AllocationDate >= from);
        if (to is not null) q = q.Where(a => a.AllocationDate <= to);
        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 1000)).ToListAsync();
        var lineIds = rows.SelectMany(a => new[] { a.DebitLineId, a.CreditLineId }).Distinct().ToList();
        var numbers = await (from l in db.JournalLines.AsNoTracking().Where(l => lineIds.Contains(l.Id))
                             join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                             select new { l.Id, e.VoucherNumber }).ToDictionaryAsync(x => x.Id, x => x.VoucherNumber);
        var sourceIds = rows.Where(a => a.SourceVoucherId is not null).Select(a => a.SourceVoucherId!.Value).Distinct().ToList();
        var sources = (await db.Vouchers.AsNoTracking().Where(v => sourceIds.Contains(v.Id)).Select(v => new { v.Id, v.Number, v.VoucherType, v.SourceSystem }).ToListAsync())
            .ToDictionary(v => v.Id, v => (v.Number, v.VoucherType, v.SourceSystem));
        return new AllocationPage(rows.Select(a => new AllocationRow(a.Id, a.AllocationDate, a.Amount, a.ForeignAmount, a.Origin, a.IsActive, a.VoidReason,
            numbers.GetValueOrDefault(a.DebitLineId, ""), numbers.GetValueOrDefault(a.CreditLineId, ""), a.CreatedAt,
            OwnedBy(a, a.SourceVoucherId is { } sid && sources.TryGetValue(sid, out var sv) ? sv : null))).ToList(), total);
    }

    /// <summary>Tuổi nợ của mọi TK phải thu / phải trả trong một lần gọi (màn hình Tổng quan); TK không lập được báo cáo thì bỏ qua.</summary>
    public async Task<IReadOnlyList<AgingAccountReport>> AgingAllAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.CompanyId == ctx.CompanyId && (a.OpenItemNature == OpenItemNature.Receivable || a.OpenItemNature == OpenItemNature.Payable))
            .OrderBy(a => a.Code).ToListAsync();
        var result = new List<AgingAccountReport>();
        foreach (var a in accounts)
        {
            try { result.Add(new AgingAccountReport(a.Id, a.Code, a.Name, a.OpenItemNature.ToString(), await AgingAsync(ctx, a.Id, asOf))); }
            catch (DomainException) { /* bỏ qua TK không lập được */ }
        }
        return result;
    }

    public async Task<AgingReport> AgingAsync(SessionContext ctx, Guid accountId, DateOnly asOf, int[]? bucketDays = null)
    {
        ctx.Require(Permissions.ReportView);
        var bounds = bucketDays is { Length: > 0 } ? bucketDays.OrderBy(x => x).ToArray() : [30, 60, 90];
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản không tồn tại.");
        if (account.OpenItemNature == OpenItemNature.None)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Tài khoản {account.Code} không theo dõi công nợ theo chứng từ.");
        var obligationSide = account.OpenItemNature == OpenItemNature.Receivable ? Side.Debit : Side.Credit;

        var labels = new List<string>();
        for (var i = 0; i < bounds.Length; i++) labels.Add($"{(i == 0 ? 1 : bounds[i - 1] + 1)}-{bounds[i]}");
        labels.Add($">{bounds[^1]}");

        var items = await OpenItemsCoreAsync(ctx.CompanyId, accountId, null, asOf);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id);
        var rows = new List<AgingRow>();
        foreach (var g in items.Where(i => i.Open != 0).GroupBy(i => i.PartnerId))
        {
            decimal notDue = 0, today = 0, undated = 0;
            var buckets = new decimal[labels.Count];
            foreach (var o in g.Where(i => i.Side == obligationSide))
            {
                var overdue = asOf.DayNumber - o.DueDate.DayNumber;
                // Mỗi khoản đúng một nhóm: chưa có hạn, chưa đến hạn, đến hạn hôm nay, hoặc một khung quá hạn.
                if (o.NoDueDate) { undated += o.Open; continue; }
                if (overdue == 0) { today += o.Open; continue; }
                if (overdue < 0) { notDue += o.Open; continue; }
                var idx = Array.FindIndex(bounds, b => overdue <= b);
                buckets[idx < 0 ? bounds.Length : idx] += o.Open;
            }
            var obligations = g.Where(i => i.Side == obligationSide).Sum(i => i.Open);
            var unapplied = g.Where(i => i.Side != obligationSide).Sum(i => i.Open);
            var p = partners[g.Key];
            rows.Add(new AgingRow(p.Id, p.Code, p.Name, notDue, buckets, obligations, unapplied, obligations - unapplied, today, undated));
        }
        return new AgingReport(account.Id, account.Code, asOf, labels, rows.OrderBy(r => r.PartnerCode, StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// ReconcileSubledger: for every open-item account and partner, Σ open debits − Σ open credits must
    /// equal the general-ledger balance, and no line may be allocated beyond its amount.
    /// </summary>
    public async Task<SubledgerReconciliation> ReconcileAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.CompanyId == ctx.CompanyId && a.OpenItemNature != OpenItemNature.None).ToListAsync();
        var rows = new List<ReconcileRow>();
        foreach (var acc in accounts)
        {
            var items = await OpenItemsCoreAsync(ctx.CompanyId, acc.Id, null, asOf);
            foreach (var over in items.Where(i => i.Open < 0))
                rows.Add(new ReconcileRow(acc.Id, acc.Code, over.PartnerId, 0, 0, 0, $"Dòng {over.VoucherNumber} bị phân bổ vượt {-over.Open}.",
                    -over.Open, over.Amount, over.Allocated, over.VoucherId, over.JournalLineId));

            var ledger = await db.JournalLines.Where(l => l.CompanyId == ctx.CompanyId && l.AccountId == acc.Id && l.PostingDate <= asOf)
                .GroupBy(l => new { l.PartnerId, l.Side }).Select(g => new { g.Key.PartnerId, g.Key.Side, Total = g.Sum(x => x.Amount) }).ToListAsync();
            var partnerIds = ledger.Select(x => x.PartnerId).Concat(items.Select(i => (Guid?)i.PartnerId)).Distinct();
            foreach (var pid in partnerIds)
            {
                var lb = ledger.Where(x => x.PartnerId == pid).Sum(x => (int)x.Side * x.Total);
                var sb = items.Where(i => i.PartnerId == pid).Sum(i => (int)i.Side * i.Open);
                if (lb != sb || pid is null)
                    rows.Add(new ReconcileRow(acc.Id, acc.Code, pid, lb, sb, sb - lb, pid is null ? "Dòng sổ cái thiếu đối tượng trên TK theo dõi công nợ." : null,
                        SubledgerDebit: items.Where(i => i.PartnerId == pid && i.Side == Side.Debit).Sum(i => i.Open), SubledgerCredit: items.Where(i => i.PartnerId == pid && i.Side == Side.Credit).Sum(i => i.Open)));
            }
        }
        return new SubledgerReconciliation(asOf, rows);
    }

    // ---------------------------------------------------------------- engine hooks (inside caller's transaction)

    internal async Task<decimal> OpenAmountAsync(JournalLine line) => line.Amount - (await AllocatedAsync(line.Id)).Amount;

    /// <summary>Open foreign amount and open functional amount of a line.</summary>
    internal async Task<(decimal Foreign, decimal Amount)> OpenBothAsync(JournalLine line)
    {
        var a = await AllocatedAsync(line.Id);
        return ((line.ForeignAmount ?? 0) - a.Foreign, line.Amount - a.Amount);
    }

    internal async Task<int> FunctionalDecimalsAsync(Guid companyId)
    {
        var currency = await db.Companies.Where(c => c.Id == companyId).Select(c => c.FunctionalCurrency).FirstAsync();
        return await db.Currencies.Where(c => c.Code == currency).Select(c => c.DecimalPlaces).FirstAsync();
    }

    internal async Task<JournalLine> FindLineAsync(Guid companyId, Guid lineId)
    {
        var tracked = db.ChangeTracker.Entries<JournalLine>().FirstOrDefault(e => e.Entity.Id == lineId)?.Entity;
        var line = tracked ?? await db.JournalLines.AsNoTracking().FirstOrDefaultAsync(l => l.Id == lineId);
        if (line is null || line.CompanyId != companyId)
            throw new DomainException(ErrorCodes.NotFound, "Dòng sổ cái cần phân bổ không tồn tại.");
        return line;
    }

    internal async Task<SettlementAllocation> AllocateCoreAsync(Guid companyId, JournalLine debit, JournalLine credit, decimal amount,
        DateOnly date, string origin, Guid? sourceVoucherId, Guid userId, decimal? foreignAmount = null)
    {
        if (amount <= 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền phân bổ phải lớn hơn 0.");
        if (debit.Side != Side.Debit || credit.Side != Side.Credit)
            throw new DomainException(ErrorCodes.SettlementMismatch, "Phân bổ phải ghép một dòng Nợ với một dòng Có.");
        if (debit.CompanyId != companyId || credit.CompanyId != companyId || debit.AccountId != credit.AccountId)
            throw new DomainException(ErrorCodes.SettlementMismatch, "Hai dòng phân bổ phải cùng công ty và cùng tài khoản.");
        if (debit.PartnerId is null || debit.PartnerId != credit.PartnerId)
            throw new DomainException(ErrorCodes.SettlementMismatch, "Hai dòng phân bổ phải cùng đối tượng công nợ.");
        var account = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == debit.AccountId);
        if (account.OpenItemNature == OpenItemNature.None)
            throw new DomainException(ErrorCodes.SettlementMismatch, $"Tài khoản {account.Code} không theo dõi công nợ theo chứng từ.");
        if (date < Max(debit.PostingDate, credit.PostingDate))
            throw new DomainException(ErrorCodes.ValidationFailed, "Ngày phân bổ không được trước ngày hạch toán của các dòng.");

        if (debit.ForeignCurrency != credit.ForeignCurrency)
            throw new DomainException(ErrorCodes.SettlementMismatch,
                $"Không phân bổ khoản {debit.ForeignCurrency ?? "VND"} với khoản {credit.ForeignCurrency ?? "VND"}; dùng chức năng thu/chi ngoại tệ theo hóa đơn.");
        var (dOpenF, dOpen) = await OpenBothAsync(debit);
        var (cOpenF, cOpen) = await OpenBothAsync(credit);
        if (amount > dOpen || amount > cOpen)
            throw new DomainException(ErrorCodes.SettlementExceedsOpen,
                $"Số phân bổ {amount} vượt số còn lại (Nợ còn {dOpen}, Có còn {cOpen}). Phần vượt phải để là khoản ứng trước chưa phân bổ.");
        // Phân bổ lùi ngày: một phân bổ đã hủy do đảo ở ngày sau vẫn còn hiệu lực cho tới ngày đảo, nên số mở tại các ngày ở giữa có thể nhỏ hơn hiện nay.
        // Phân bổ do chính bút toán đảo sinh ra thì không chặn: ngày đảo đã được kiểm ở chứng từ, và số dư theo đối tượng vẫn khớp sổ tại từng ngày.
        var systemPair = origin == SettlementOrigins.Reversal;
        var dLeast = systemPair ? (Amount: amount, At: date) : await LeastOpenFromAsync(debit, date);
        var cLeast = systemPair ? (Amount: amount, At: date) : await LeastOpenFromAsync(credit, date);
        if (amount > dLeast.Amount || amount > cLeast.Amount)
        {
            var worst = dLeast.Amount <= cLeast.Amount ? dLeast : cLeast;
            throw new DomainException(ErrorCodes.SettlementExceedsOpen,
                $"Ngày phân bổ {date.Vn()} làm số mở bị âm: tại ngày {worst.At.Vn()} chỉ còn phân bổ được {worst.Amount.Vn()} (có chứng từ đảo sau ngày này). Chọn ngày phân bổ muộn hơn.");
        }
        if (debit.ForeignCurrency is null) foreignAmount = null;
        else
        {
            foreignAmount ??= 0;
            if (foreignAmount < 0 || foreignAmount > dOpenF || foreignAmount > cOpenF)
                throw new DomainException(ErrorCodes.SettlementExceedsOpen,
                    $"Số nguyên tệ phân bổ {foreignAmount} vượt số còn lại (Nợ còn {dOpenF}, Có còn {cOpenF} {debit.ForeignCurrency}).");
        }

        var a = new SettlementAllocation
        {
            Id = Ids.New(), CompanyId = companyId, AccountId = debit.AccountId, PartnerId = debit.PartnerId.Value,
            DebitLineId = debit.Id, CreditLineId = credit.Id, Amount = amount, ForeignAmount = foreignAmount, AllocationDate = date,
            Origin = origin, SourceVoucherId = sourceVoucherId, CreatedAt = clock.UtcNow, CreatedBy = userId,
        };
        db.SettlementAllocations.Add(a);
        return a;
    }

    /// <summary>Voids every active allocation touching the given journal lines (used by reversal).</summary>
    internal async Task<int> VoidForLinesAsync(Guid companyId, IReadOnlyCollection<Guid> lineIds, Guid userId, string reason, DateOnly? effectiveDate = null)
    {
        var list = await db.SettlementAllocations
            .Where(a => a.CompanyId == companyId && a.VoidedAt == null && (lineIds.Contains(a.DebitLineId) || lineIds.Contains(a.CreditLineId)))
            .ToListAsync();
        foreach (var a in list) { Void(a, userId, reason); a.VoidEffectiveDate = effectiveDate; }
        return list.Count;
    }

    // ---------------------------------------------------------------- helpers

    private void Void(SettlementAllocation a, Guid userId, string reason)
    {
        a.VoidedAt = clock.UtcNow;
        a.VoidedBy = userId;
        a.VoidReason = reason;
    }

    /// <summary>Active allocations of a line (functional and foreign): database rows merged with this unit of work's pending changes.</summary>
    private async Task<(decimal Amount, decimal Foreign)> AllocatedAsync(Guid lineId)
    {
        var tracked = db.ChangeTracker.Entries<SettlementAllocation>()
            .Where(e => e.Entity.DebitLineId == lineId || e.Entity.CreditLineId == lineId)
            .ToDictionary(e => e.Entity.Id, e => e.Entity);
        var stored = await db.SettlementAllocations.AsNoTracking()
            .Where(a => a.DebitLineId == lineId || a.CreditLineId == lineId)
            .Select(a => new { a.Id, a.Amount, a.ForeignAmount, a.VoidedAt }).ToListAsync();
        var fromDb = stored.Where(s => !tracked.ContainsKey(s.Id) && s.VoidedAt == null).ToList();
        var pending = tracked.Values.Where(t => t.VoidedAt == null).ToList();
        return (fromDb.Sum(s => s.Amount) + pending.Sum(t => t.Amount), fromDb.Sum(s => s.ForeignAmount ?? 0) + pending.Sum(t => t.ForeignAmount ?? 0));
    }

    /// <summary>
    /// Số nhỏ nhất còn mở của một dòng tính từ <paramref name="date"/> trở đi: phân bổ đã hủy do đảo có hiệu lực đến trước ngày đảo, phân bổ đang hiệu lực tính ở mọi ngày
    /// (kể cả phân bổ có ngày muộn hơn). Đây là số được phép phân bổ tại ngày đó, khác với số mở chỉ để xem.
    /// </summary>
    internal async Task<(decimal Amount, DateOnly At)> LeastOpenFromAsync(JournalLine line, DateOnly date)
    {
        var tracked = db.ChangeTracker.Entries<SettlementAllocation>().Select(e => e.Entity)
            .Where(a => a.DebitLineId == line.Id || a.CreditLineId == line.Id).ToDictionary(a => a.Id);
        var stored = await db.SettlementAllocations.AsNoTracking()
            .Where(a => (a.DebitLineId == line.Id || a.CreditLineId == line.Id) && (a.VoidedAt == null || a.VoidEffectiveDate > date)).ToListAsync();
        var all = stored.Where(a => !tracked.ContainsKey(a.Id)).Concat(tracked.Values.Where(a => a.VoidedAt == null || a.VoidEffectiveDate > date)).ToList();
        var active = all.Where(a => a.VoidedAt == null).Sum(a => a.Amount);
        var ended = all.Where(a => a.VoidedAt != null).ToList();
        var worst = (Amount: line.Amount - active, At: date);
        foreach (var at in ended.Select(a => a.AllocationDate > date ? a.AllocationDate : date).Distinct().Order())
        {
            var open = line.Amount - active - ended.Where(a => a.AllocationDate <= at && a.VoidEffectiveDate > at).Sum(a => a.Amount);
            if (open < worst.Amount) worst = (open, at);
        }
        return worst;
    }

    internal async Task<List<OpenItem>> OpenItemsCoreAsync(Guid companyId, Guid accountId, Guid? partnerId, DateOnly asOf)
    {
        var q = from l in db.JournalLines
                join e in db.JournalEntries on l.JournalEntryId equals e.Id
                where l.CompanyId == companyId && l.AccountId == accountId && l.PostingDate <= asOf && l.PartnerId != null
                select new { l, e.VoucherId, e.VoucherNumber, e.VoucherType };
        if (partnerId is not null) q = q.Where(x => x.l.PartnerId == partnerId);
        var lines = await q.AsNoTracking().ToListAsync();

        var allocs = await db.SettlementAllocations.AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.AccountId == accountId && a.AllocationDate <= asOf
                        && (a.VoidedAt == null || a.VoidEffectiveDate > asOf))   // hủy do đảo chỉ có hiệu lực từ ngày đảo
            .Select(a => new { a.DebitLineId, a.CreditLineId, a.Amount, a.ForeignAmount }).ToListAsync();
        var allocated = new Dictionary<Guid, decimal>();
        var allocatedForeign = new Dictionary<Guid, decimal>();
        foreach (var a in allocs)
        {
            allocated[a.DebitLineId] = allocated.GetValueOrDefault(a.DebitLineId) + a.Amount;
            allocated[a.CreditLineId] = allocated.GetValueOrDefault(a.CreditLineId) + a.Amount;
            allocatedForeign[a.DebitLineId] = allocatedForeign.GetValueOrDefault(a.DebitLineId) + (a.ForeignAmount ?? 0);
            allocatedForeign[a.CreditLineId] = allocatedForeign.GetValueOrDefault(a.CreditLineId) + (a.ForeignAmount ?? 0);
        }
        var origins = await OriginLinesAsync(companyId, lines.Where(x => x.VoucherType == Domain.Vouchers.VoucherTypes.Revaluation).Select(x => x.l.Id).ToList());
        return lines.Select(x =>
        {
            var hasOrigin = origins.TryGetValue(x.l.Id, out var origin);
            var alloc = allocated.GetValueOrDefault(x.l.Id);
            return new OpenItem(x.l.Id, x.VoucherId, x.VoucherNumber, x.VoucherType, x.l.PostingDate, x.l.DueDate ?? x.l.PostingDate,
                x.l.AccountId, x.l.PartnerId!.Value, x.l.Side, x.l.Amount, alloc, x.l.Amount - alloc, x.l.Description,
                x.l.ForeignCurrency, x.l.ForeignAmount, x.l.ForeignCurrency is null ? null : (x.l.ForeignAmount ?? 0) - allocatedForeign.GetValueOrDefault(x.l.Id), x.l.LineNo,
                hasOrigin ? origin.LineId : null, hasOrigin ? origin.VoucherNumber : null, x.l.DueDate is null);
        }).OrderBy(i => i.PostingDate).ThenBy(i => i.VoucherNumber).ThenBy(i => i.LineNo).ToList();
    }

    /// <summary>
    /// Khoản mở tra theo dòng công nợ GỐC của hóa đơn: đánh giá lại ngoại tệ tất toán dòng gốc và mở lại đúng số nguyên tệ ở dòng mới, nên nợ của hóa đơn nằm ở dòng mới đó.
    /// </summary>
    public static Dictionary<Guid, OpenItem> ByOriginalLine(IReadOnlyCollection<OpenItem> items)
    {
        var result = items.ToDictionary(i => i.JournalLineId);
        foreach (var item in items.Where(i => i.HasOpen && i.OriginLineId is not null)) result[item.OriginLineId!.Value] = item;
        return result;
    }

    /// <summary>
    /// Dòng công nợ gốc (hóa đơn) của các dòng do đánh giá lại ngoại tệ mở ra. Bút toán đánh giá lại luôn ghi cặp liền nhau: dòng tất toán trỏ về khoản cũ, dòng kế tiếp mở lại
    /// đúng số nguyên tệ đó; nên đi ngược qua dòng liền trước, lặp lại khi đã đánh giá nhiều kỳ.
    /// </summary>
    internal async Task<Dictionary<Guid, (Guid LineId, string VoucherNumber)>> OriginLinesAsync(Guid companyId, IReadOnlyCollection<Guid> revaluedLineIds)
    {
        var result = new Dictionary<Guid, (Guid, string)>();
        var current = revaluedLineIds.ToDictionary(id => id, id => id);   // dòng hỏi → dòng đang xét
        while (current.Count > 0)
        {
            var ids = current.Values.Distinct().ToList();
            var rows = await (from l in db.JournalLines.AsNoTracking()
                              join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                              where l.CompanyId == companyId && ids.Contains(l.Id)
                              select new { l.Id, l.LineNo, l.AccountId, l.PartnerId, e.VoucherId, e.VoucherNumber, e.VoucherType }).ToListAsync();
            var byId = rows.ToDictionary(r => r.Id);
            var vouchers = rows.Where(r => r.VoucherType == Domain.Vouchers.VoucherTypes.Revaluation).Select(r => r.VoucherId).Distinct().ToList();
            var closing = (await db.VoucherLines.AsNoTracking().Where(l => vouchers.Contains(l.VoucherId) && l.SettleJournalLineId != null)
                .Select(l => new { l.VoucherId, l.LineNo, l.AccountId, l.PartnerId, Target = l.SettleJournalLineId!.Value }).ToListAsync()).ToDictionary(l => (l.VoucherId, l.LineNo));
            var next = new Dictionary<Guid, Guid>();
            foreach (var (asked, at) in current)
            {
                if (!byId.TryGetValue(at, out var r)) continue;
                if (r.VoucherType == Domain.Vouchers.VoucherTypes.Revaluation && closing.TryGetValue((r.VoucherId, r.LineNo - 1), out var c) && c.AccountId == r.AccountId && c.PartnerId == r.PartnerId)
                    next[asked] = c.Target;
                else if (at != asked) result[asked] = (r.Id, r.VoucherNumber);
            }
            current = next;
        }
        return result;
    }

    private async Task RequireOpenPeriodAsync(Guid companyId, DateOnly date)
    {
        var p = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.StartDate <= date && x.EndDate >= date)
                ?? throw new DomainException(ErrorCodes.PeriodNotFound, $"Không có kỳ kế toán chứa ngày {date.Vn()}.");
        if (p.Status == PeriodStatus.Locked) throw new DomainException(ErrorCodes.PeriodLocked, $"Kỳ {p.StartDate:MM/yyyy} đã khóa sổ.");
    }

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
}
