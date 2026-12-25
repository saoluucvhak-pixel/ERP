using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Rules;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Rules;

/// <param name="DebitTargetAccountCode">Tài khoản nhận khi số dư thuần của cả bước là dư Nợ (lỗ). Dùng cho 413: lãi về 515, lỗ về 635. Trống = luôn về TargetAccountCode.</param>
public sealed record ClosingStepInput(string Description, string SourcePrefixes, string TargetAccountCode, string? DebitTargetAccountCode = null);

public sealed record ClosingStepInfo(int Sequence, string Description, string SourcePrefixes, string TargetAccountCode, string? DebitTargetAccountCode = null);

public sealed record ClosingRuleSetInfo(Guid Id, string Code, int Version, string Status, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? Description,
    IReadOnlyList<ClosingStepInfo> Steps);

public sealed record ClosingPreviewLine(string AccountCode, string AccountName, string Side, decimal Amount, string? PartnerName, string Description);

/// <summary>Bản xem trước bút toán kết chuyển: quy tắc và phiên bản sẽ dùng, từng dòng, chứng từ kết chuyển đang có của kỳ. Không ghi gì.
/// Warning: số dư nguồn đã có từ trước kỳ này (kỳ trước chưa kết chuyển, hoặc ghi thêm sau kết chuyển) sẽ vào kết quả của kỳ này.</summary>
public sealed record ClosingPreview(string RuleSet, DateOnly EffectiveFrom, DateOnly? EffectiveTo, IReadOnlyList<ClosingPreviewLine> Lines, decimal Total,
    Guid? VoucherId, string? VoucherNumber, string? VoucherStatus, string? Warning = null);

public sealed record ClosingState(string? VoucherNumber, VoucherStatus? VoucherStatus, int ResidualCount, decimal Residual, string? ErrorCode, string? Error);

/// <summary>
/// GenerateClosingEntries (docs/03 §3). Produces one CLS Draft voucher per period from the active,
/// versioned closing rule set. Idempotent: the voucher carries source HAK.CLOSING/&lt;period id&gt;, so a
/// second run is refused while one exists (cancel the draft or reverse the posted one to regenerate).
/// </summary>
public sealed class ClosingService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string SourceSystem = "HAK.CLOSING";

    public async Task<ClosingRuleSet> CreateRuleSetAsync(SessionContext ctx, string code, DateOnly effectiveFrom, DateOnly? effectiveTo,
        IReadOnlyList<ClosingStepInput> steps, string? description = null)
    {
        ctx.Require(Permissions.ConfigManage);
        if (steps.Count == 0) throw new DomainException(ErrorCodes.RuleInvalid, "Bộ quy tắc kết chuyển phải có ít nhất một bước.");
        return await db.InTransactionAsync(async () =>
        {
            var version = (await db.ClosingRuleSets.Where(r => r.CompanyId == ctx.CompanyId && r.Code == code).MaxAsync(r => (int?)r.Version) ?? 0) + 1;
            var set = new ClosingRuleSet
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, Version = version, EffectiveFrom = effectiveFrom, EffectiveTo = effectiveTo,
                Description = description, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            if (effectiveTo is { } last && last < effectiveFrom) throw new DomainException(ErrorCodes.RuleInvalid, "Ngày hết hiệu lực trước ngày bắt đầu.");
            var seq = 0;
            var used = new List<(string Prefix, string Step)>();
            foreach (var s in steps)
            {
                var prefixes = Prefixes(s.SourcePrefixes);
                if (prefixes.Count == 0) throw new DomainException(ErrorCodes.RuleInvalid, $"Bước '{s.Description}' thiếu tài khoản nguồn.");
                var target = await TargetAsync(s.TargetAccountCode);
                var debitTarget = string.IsNullOrWhiteSpace(s.DebitTargetAccountCode) || s.DebitTargetAccountCode.Trim() == target.Code ? null : await TargetAsync(s.DebitTargetAccountCode.Trim());
                foreach (var t in debitTarget is null ? [target] : new[] { target, debitTarget }) CheckTarget(s.Description, prefixes, t);
                foreach (var prefix in prefixes)
                    if (used.FirstOrDefault(u => u.Prefix.StartsWith(prefix, StringComparison.Ordinal) || prefix.StartsWith(u.Prefix, StringComparison.Ordinal)) is { Prefix: not null } dup)
                        throw new DomainException(ErrorCodes.RuleInvalid, $"Bước '{s.Description}' lấy nguồn {prefix} trùng với bước '{dup.Step}' ({dup.Prefix}); mỗi tài khoản nguồn chỉ kết chuyển một lần.");
                used.AddRange(prefixes.Select(x => (x, s.Description)));
                set.Steps.Add(new ClosingStep { Id = Ids.New(), RuleSetId = set.Id, Sequence = ++seq, Description = s.Description, SourcePrefixes = string.Join(",", prefixes), TargetAccountId = target.Id, DebitTargetAccountId = debitTarget?.Id });
            }
            db.ClosingRuleSets.Add(set);
            await audit.AppendAsync(ctx.CompanyId, ctx, "closing.ruleset.create", "closing_rule_set", set.Id.ToString(), new { code, version, steps });
            await db.SaveChangesAsync();
            return set;

            async Task<Account> TargetAsync(string accountCode)
            {
                var target = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.CompanyId == ctx.CompanyId && a.Code == accountCode)
                             ?? throw new DomainException(ErrorCodes.AccountNotFound, $"Tài khoản đích {accountCode} không tồn tại.");
                return target.IsPostable ? target : throw new DomainException(ErrorCodes.AccountNotPostable, $"Tài khoản đích {target.Code} không phải tài khoản chi tiết.");
            }

            void CheckTarget(string step, List<string> prefixes, Account target)
            {
                if (prefixes.Any(p => target.Code.StartsWith(p, StringComparison.Ordinal)))
                    throw new DomainException(ErrorCodes.RuleInvalid, $"Bước '{step}': tài khoản đích nằm trong nhóm nguồn.");
                if (!target.IsActive) throw new DomainException(ErrorCodes.AccountNotPostable, $"Tài khoản đích {target.Code} đã ngừng dùng.");
                if (target.RequiresPartner) throw new DomainException(ErrorCodes.RuleInvalid, $"Bước '{step}': tài khoản đích {target.Code} bắt buộc đối tượng nên bút toán kết chuyển không ghi sổ được.");
                // Đích trả về nguồn của bước trước: số vừa kết chuyển lại quay về, tài khoản nguồn không tất toán.
                if (used.FirstOrDefault(u => target.Code.StartsWith(u.Prefix, StringComparison.Ordinal)) is { Prefix: not null } loop)
                    throw new DomainException(ErrorCodes.RuleInvalid, $"Bước '{step}' chuyển ngược về {target.Code}, là nguồn của bước '{loop.Step}': các bước quay vòng.");
            }
        });
    }

    /// <summary>All closing rule sets of the company (newest version first) with their steps, for the setup screen.</summary>
    public async Task<IReadOnlyList<ClosingRuleSetInfo>> ListRuleSetsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.VoucherView);
        var sets = await db.ClosingRuleSets.AsNoTracking().Include(r => r.Steps).Where(r => r.CompanyId == ctx.CompanyId)
            .OrderBy(r => r.Code).ThenByDescending(r => r.Version).ToListAsync();
        var accountIds = sets.SelectMany(r => r.Steps).SelectMany(x => new[] { x.TargetAccountId, x.DebitTargetAccountId ?? x.TargetAccountId }).Distinct().ToList();
        var codes = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code);
        return sets.Select(r => new ClosingRuleSetInfo(r.Id, r.Code, r.Version, r.Status.ToString(), r.EffectiveFrom, r.EffectiveTo, r.Description,
            r.Steps.OrderBy(x => x.Sequence).Select(x => new ClosingStepInfo(x.Sequence, x.Description, x.SourcePrefixes, codes.GetValueOrDefault(x.TargetAccountId, "?"), x.DebitTargetAccountId is { } d ? codes.GetValueOrDefault(d, "?") : null)).ToList())).ToList();
    }

    public async Task ActivateRuleSetAsync(SessionContext ctx, Guid ruleSetId)
    {
        ctx.Require(Permissions.ConfigManage);
        await db.InTransactionAsync(async () =>
        {
            var set = await db.ClosingRuleSets.FirstOrDefaultAsync(r => r.Id == ruleSetId && r.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Bộ quy tắc kết chuyển không tồn tại.");
            if (set.Status != RuleStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ kích hoạt bộ quy tắc ở trạng thái Draft.");
            foreach (var old in await db.ClosingRuleSets.Where(r => r.CompanyId == ctx.CompanyId && r.Code == set.Code && r.Status == RuleStatus.Active).ToListAsync())
            {
                // Bản mới bắt đầu sau: bản cũ vẫn áp dụng cho các kỳ trước đó (lập lại, đối chiếu năm cũ), chỉ kết thúc hiệu lực. Bản mới phủ hết thì bản cũ ngừng.
                if (old.EffectiveFrom >= set.EffectiveFrom) old.Status = RuleStatus.Retired;
                else if (old.EffectiveTo is null || old.EffectiveTo >= set.EffectiveFrom) old.EffectiveTo = set.EffectiveFrom.AddDays(-1);
            }
            set.Status = RuleStatus.Active;
            set.ActivatedAt = clock.UtcNow;
            set.ActivatedBy = ctx.UserId;
            await audit.AppendAsync(ctx.CompanyId, ctx, "closing.ruleset.activate", "closing_rule_set", set.Id.ToString(), new { set.Code, set.Version });
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Computes the closing lines without writing anything.</summary>
    public async Task<(ClosingRuleSet RuleSet, List<VoucherLineInput> Lines)> PreviewAsync(SessionContext ctx, Guid periodId)
    {
        ctx.Require(Permissions.VoucherView);
        var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
        return await ComputeAsync(db, ctx.CompanyId, period);
    }

    /// <summary>Như <see cref="PreviewAsync"/> nhưng kèm tên tài khoản, đối tượng và chứng từ đang có để hiện trên màn hình.</summary>
    public async Task<ClosingPreview> PreviewInfoAsync(SessionContext ctx, Guid periodId)
    {
        var (set, lines) = await PreviewAsync(ctx, periodId);
        var accountIds = lines.Select(l => l.AccountId).Distinct().ToList();
        var partnerIds = lines.Where(l => l.PartnerId != null).Select(l => l.PartnerId!.Value).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var (_, live) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, SourceSystem, periodId.ToString());
        var period = await db.AccountingPeriods.AsNoTracking().SingleAsync(p => p.Id == periodId);
        // Số dư nguồn tính lũy kế, nên phần còn lại của kỳ trước cũng vào kết quả kỳ này: nêu ra để người lập kết chuyển kỳ trước trước.
        var prefixes = set.Steps.SelectMany(x => Prefixes(x.SourcePrefixes)).ToList();
        var before = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && l.PostingDate < period.StartDate)
            .Join(db.Accounts, l => l.AccountId, a => a.Id, (l, a) => new { a.Code, l.Side, l.Amount }).GroupBy(l => new { l.Code, l.Side }).Select(g => new { g.Key.Code, g.Key.Side, Total = g.Sum(x => x.Amount) }).ToListAsync();
        var prior = before.Where(x => prefixes.Any(p => x.Code.StartsWith(p, StringComparison.Ordinal))).GroupBy(x => x.Code).Select(g => (Code: g.Key, Balance: g.Sum(x => (int)x.Side * x.Total)))
            .Where(x => x.Balance != 0).OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
        var warning = prior.Count == 0 ? null : $"Trước ngày {period.StartDate.Vn()} còn số dư chưa kết chuyển: {string.Join("; ", prior.Select(x => $"{x.Code} dư {(x.Balance > 0 ? "Nợ" : "Có")} {Math.Abs(x.Balance).Vn()}"))}. Bút toán này chuyển cả số đó vào kết quả của kỳ đang chọn. Nếu không phải ý định, hãy hoàn tất kết chuyển kỳ trước rồi xem trước lại.";
        return new ClosingPreview($"{set.Code} v{set.Version}", set.EffectiveFrom, set.EffectiveTo,
            lines.Select(l => new ClosingPreviewLine(accounts[l.AccountId].Code, accounts[l.AccountId].Name, l.Side == Side.Debit ? "D" : "C", l.Amount,
                l.PartnerId is { } p ? partners.GetValueOrDefault(p) : null, l.Description ?? "")).ToList(),
            lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount), live?.Id, live?.Number, live?.Status.ToString(), warning);
    }

    /// <summary>
    /// Kiểm tra chứng từ kết chuyển còn Nháp / Đã gửi / Đã duyệt vẫn KHỚP số dư hiện tại của tập nguồn (tính lại theo bộ quy tắc đang hiệu lực).
    /// Nếu sau khi tạo nháp có chứng từ khác được ghi sổ trong kỳ (hoặc bộ quy tắc đổi), việc duyệt / ghi sổ bị chặn: hủy nháp rồi tạo lại.
    /// </summary>
    public static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors)
    {
        if (v.SourceSystem != SourceSystem || v.Status is not (VoucherStatus.Draft or VoucherStatus.Submitted or VoucherStatus.Approved)) return;
        var id = v.SourceId?.Split('#')[0];
        var period = Guid.TryParse(id, out var pid)
            ? await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid && p.CompanyId == v.CompanyId) : null;
        if (period is null) { errors.Add(new(ErrorCodes.PeriodNotFound, "Không tìm thấy kỳ của chứng từ kết chuyển.")); return; }
        List<VoucherLineInput> expected;
        try { expected = (await ComputeAsync(db, v.CompanyId, period)).Lines; }
        catch (DomainException e) { errors.Add(new(e.Code, e.Message)); return; }
        static string Key(Guid account, Guid? partner, Side side, decimal amount) => $"{account}|{partner}|{(int)side}|{amount:0.0000}";
        var want = expected.Select(l => Key(l.AccountId, l.PartnerId, l.Side, l.Amount)).Order(StringComparer.Ordinal).ToList();
        var have = v.Lines.Select(l => Key(l.AccountId, l.PartnerId, l.Side, l.Amount)).Order(StringComparer.Ordinal).ToList();
        if (!want.SequenceEqual(have))
            errors.Add(new(ErrorCodes.ClosingOutOfDate, $"Chứng từ kết chuyển {v.Number} không còn khớp số dư hiện tại của kỳ (có biến động sau khi tạo nháp hoặc bộ quy tắc đã đổi). Hủy nháp và tạo lại."));
    }

    private static async Task<(ClosingRuleSet RuleSet, List<VoucherLineInput> Lines)> ComputeAsync(HakDbContext db, Guid companyId, AccountingPeriod period)
    {
        var sets = await db.ClosingRuleSets.AsNoTracking().Include(r => r.Steps)
            .Where(r => r.CompanyId == companyId && r.Status == RuleStatus.Active && r.EffectiveFrom <= period.EndDate
                        && (r.EffectiveTo == null || r.EffectiveTo >= period.EndDate)).ToListAsync();
        if (sets.Count != 1)
            throw new DomainException(sets.Count == 0 ? ErrorCodes.RuleMissing : ErrorCodes.RuleAmbiguous,
                sets.Count == 0 ? "Chưa có bộ quy tắc kết chuyển đang hiệu lực." : "Có nhiều bộ quy tắc kết chuyển cùng hiệu lực.");
        var set = sets[0];

        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && a.IsPostable).ToListAsync();
        var sums = await db.JournalLines.Where(l => l.CompanyId == companyId && l.PostingDate <= period.EndDate)
            .GroupBy(l => new { l.AccountId, l.PartnerId, l.Side }).Select(g => new { g.Key.AccountId, g.Key.PartnerId, g.Key.Side, Total = g.Sum(x => x.Amount) })
            .ToListAsync();
        // Signed balance per (account, partner), updated as earlier steps move amounts into later steps' sources.
        var bal = sums.GroupBy(s => (s.AccountId, s.PartnerId)).ToDictionary(g => g.Key, g => g.Sum(s => (int)s.Side * s.Total));

        var lines = new List<VoucherLineInput>();
        foreach (var step in set.Steps.OrderBy(s => s.Sequence))
        {
            var prefixes = Prefixes(step.SourcePrefixes);
            var sources = accounts.Where(a => a.Id != step.TargetAccountId && a.Id != step.DebitTargetAccountId && prefixes.Any(p => a.Code.StartsWith(p, StringComparison.Ordinal)))
                .OrderBy(a => a.Code, StringComparer.Ordinal).ToList();
            // Dấu xét trên số thuần của cả bước: lãi 30, lỗ 12 trên 413 là lãi thuần 18, cả hai cùng về một tài khoản (TT99 TK 413 mục 1.5.2, TT133 Điều 52).
            var sourceIds = sources.Select(a => a.Id).ToHashSet();
            var target = step.DebitTargetAccountId is { } loss && bal.Where(b => sourceIds.Contains(b.Key.AccountId)).Sum(b => b.Value) > 0 ? loss : step.TargetAccountId;
            foreach (var acc in sources)
            {
                foreach (var key in bal.Keys.Where(k => k.AccountId == acc.Id).OrderBy(k => k.PartnerId).ToList())
                {
                    var b = bal[key];
                    if (b == 0) continue;
                    var desc = $"{step.Description}: {acc.Code}";
                    lines.Add(new VoucherLineInput(acc.Id, b > 0 ? Side.Credit : Side.Debit, Math.Abs(b), key.PartnerId, Description: desc));
                    lines.Add(new VoucherLineInput(target, b > 0 ? Side.Debit : Side.Credit, Math.Abs(b), Description: desc));
                    bal[key] = 0;
                    var tKey = (target, (Guid?)null);
                    bal[tKey] = bal.GetValueOrDefault(tKey) + b;
                }
            }
        }
        return (set, lines);
    }

    /// <summary>Tình trạng kết chuyển của một kỳ, dùng cho bảng kiểm và màn xem trước. Residual = tổng số dư nguồn còn phải kết chuyển theo quy tắc hiện hành (sau khi đã ghi sổ thì là phát sinh thêm).</summary>
    internal static async Task<ClosingState> StateAsync(HakDbContext db, Guid companyId, AccountingPeriod period)
    {
        var (_, live) = await SourceKeys.ResolveAsync(db, companyId, SourceSystem, period.Id.ToString());
        try
        {
            var lines = (await ComputeAsync(db, companyId, period)).Lines;
            return new ClosingState(live?.Number, live?.Status, lines.Count / 2, lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount), null, null);
        }
        catch (DomainException e) { return new ClosingState(live?.Number, live?.Status, 0, 0, e.Code, e.Message); }
    }

    public async Task<Voucher> GenerateAsync(SessionContext ctx, Guid periodId)
    {
        ctx.Require(Permissions.VoucherCreate);
        var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
        // Chứng từ kết chuyển đã bị đảo thì kỳ được kết chuyển lại (chị chốt 21/10/2026). Khóa nguồn của bản đã đảo bị chiếm, nên bản mới mang hậu tố #n.
        var key = periodId.ToString();
        var (sourceId, existing) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, SourceSystem, key);
        if (existing is not null)
            throw new DomainException(existing.Status is VoucherStatus.Posted ? ErrorCodes.AlreadyClosed : ErrorCodes.DuplicateSource,
                $"Kỳ đã có chứng từ kết chuyển {existing.Number} ({existing.Status}). Hủy nháp hoặc đảo chứng từ đó trước khi tạo lại.");
        var pending = await db.Vouchers.CountAsync(v => v.CompanyId == ctx.CompanyId && v.PostingDate >= period.StartDate && v.PostingDate <= period.EndDate
                                                       && (v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved));
        if (pending > 0)
            throw new DomainException(ErrorCodes.PeriodHasPending, $"Còn {pending} chứng từ đã gửi/đã duyệt chưa ghi sổ trong kỳ; xử lý trước khi kết chuyển.");

        var (set, lines) = await PreviewAsync(ctx, periodId);
        if (lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Không có số dư cần kết chuyển.");
        return await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.Closing, period.EndDate, period.EndDate,
            $"Kết chuyển cuối kỳ {period.StartDate:MM/yyyy} theo {set.Code} v{set.Version}", lines,
            SourceSystem: SourceSystem, SourceId: sourceId, SourceVersion: $"{set.Code}:{set.Version}"));
    }

    private static List<string> Prefixes(string s) => s.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
}
