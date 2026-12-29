using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Production;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Production;
using Hak.Domain.Rules;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Rules;

/// <param name="DebitTargetAccountCode">Tài khoản nhận khi số dư thuần của cả bước là dư Nợ (lỗ). Dùng cho 413: lãi về 515, lỗ về 635. Trống = luôn về TargetAccountCode.</param>
/// <param name="ResultGroup">Nhóm trong báo cáo kết quả theo bộ phận: Revenue, Deduction, OtherIncome, Expense, OtherExpense; trống là chưa phân loại.</param>
public sealed record ClosingStepInput(string Description, string SourcePrefixes, string TargetAccountCode, string? DebitTargetAccountCode = null, string? ResultGroup = null);

public sealed record ClosingStepInfo(int Sequence, string Description, string SourcePrefixes, string TargetAccountCode, string? DebitTargetAccountCode = null, string? ResultGroup = null);

/// <param name="Fingerprint">Dấu của nội dung đang xem; sửa, xóa hoặc kích hoạt bản nháp phải gửi lại dấu này để không làm trên bản người khác vừa sửa.</param>
public sealed record ClosingRuleSetInfo(Guid Id, string Code, int Version, string Status, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string? Description,
    IReadOnlyList<ClosingStepInfo> Steps, string Fingerprint);

public sealed record ClosingPreviewLine(string AccountCode, string AccountName, string Side, decimal Amount, string? PartnerName, string Description);

/// <summary>Bản xem trước bút toán kết chuyển: quy tắc và phiên bản sẽ dùng, từng dòng, chứng từ kết chuyển đang có của kỳ. Không ghi gì.
/// Warning: số dư nguồn đã có từ trước kỳ này (kỳ trước chưa kết chuyển, hoặc ghi thêm sau kết chuyển) sẽ vào kết quả của kỳ này.
/// ProductionPending: còn chi phí sản xuất chưa chuyển sang tài khoản dở dang; nên chuyển và tính giá thành trước khi kết chuyển.</summary>
public sealed record ClosingPreview(string RuleSet, DateOnly EffectiveFrom, DateOnly? EffectiveTo, IReadOnlyList<ClosingPreviewLine> Lines, decimal Total,
    Guid? VoucherId, string? VoucherNumber, string? VoucherStatus, string? Warning = null, bool ProductionPending = false);

public sealed record ClosingState(string? VoucherNumber, VoucherStatus? VoucherStatus, int ResidualCount, decimal Residual, string? ErrorCode, string? Error);

/// <summary>
/// GenerateClosingEntries (docs/03 §3). Produces one CLS Draft voucher per period from the active,
/// versioned closing rule set. Idempotent: the voucher carries source HAK.CLOSING/&lt;period id&gt;, so a
/// second run is refused while one exists (cancel the draft or reverse the posted one to regenerate).
/// Các bước có tài khoản nhận là tài khoản dở dang của một đối tượng tính giá thành (621, 622, 627 sang 154) lập được thành chứng từ riêng (<c>production</c>),
/// vì tính giá thành phải nằm giữa bước đó và bước kết chuyển giá vốn: chuyển chi phí sản xuất, tính giá thành, rồi kết chuyển kết quả.
/// </summary>
public sealed partial class ClosingService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string SourceSystem = "HAK.CLOSING";
    /// <summary>Chứng từ chỉ chuyển chi phí sản xuất sang dở dang, lập trước khi tính giá thành.</summary>
    public const string ProductionSourceSystem = "HAK.CLOSING.COST";

    public async Task<ClosingRuleSet> CreateRuleSetAsync(SessionContext ctx, string code, DateOnly effectiveFrom, DateOnly? effectiveTo,
        IReadOnlyList<ClosingStepInput> steps, string? description = null)
    {
        ctx.Require(Permissions.ConfigManage);
        return await db.InTransactionAsync(async () =>
        {
            var version = (await db.ClosingRuleSets.Where(r => r.CompanyId == ctx.CompanyId && r.Code == code).MaxAsync(r => (int?)r.Version) ?? 0) + 1;
            var set = new ClosingRuleSet
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, Version = version, EffectiveFrom = effectiveFrom, EffectiveTo = effectiveTo,
                Description = description, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            set.Steps.AddRange(await StepsAsync(ctx.CompanyId, set.Id, effectiveFrom, effectiveTo, steps));
            db.ClosingRuleSets.Add(set);
            await audit.AppendAsync(ctx.CompanyId, ctx, "closing.ruleset.create", "closing_rule_set", set.Id.ToString(), new { code, version, steps });
            await db.SaveChangesAsync();
            return set;
        });
    }

    /// <summary>Sửa bộ quy tắc còn là bản nháp: thay ngày hiệu lực, diễn giải và toàn bộ các bước. Mã và số phiên bản giữ nguyên; bộ đã kích hoạt thì lập phiên bản mới.</summary>
    public async Task<ClosingRuleSet> UpdateDraftAsync(SessionContext ctx, Guid ruleSetId, string fingerprint, DateOnly effectiveFrom, DateOnly? effectiveTo, IReadOnlyList<ClosingStepInput> steps, string? description = null)
    {
        ctx.Require(Permissions.ConfigManage);
        return await db.InTransactionAsync(async () =>
        {
            var set = await DraftAsync(ctx, ruleSetId, fingerprint, "sửa");
            var next = await StepsAsync(ctx.CompanyId, set.Id, effectiveFrom, effectiveTo, steps);
            var old = set.Steps.OrderBy(x => x.Sequence).Select(x => new { x.Description, x.SourcePrefixes, x.TargetAccountId, x.DebitTargetAccountId }).ToList();
            db.RemoveRange(set.Steps);
            set.EffectiveFrom = effectiveFrom;
            set.EffectiveTo = effectiveTo;
            set.Description = description;
            set.CreatedBy = ctx.UserId;      // người lập nội dung hiện tại
            set.CreatedAt = clock.UtcNow;
            db.AddRange(next);
            await audit.AppendAsync(ctx.CompanyId, ctx, "closing.ruleset.update", "closing_rule_set", set.Id.ToString(), new { set.Code, set.Version, effectiveFrom, effectiveTo, steps, old });
            await db.SaveChangesAsync();
            return set;
        });
    }

    /// <summary>Xóa bản nháp chưa từng kích hoạt. Nội dung đã xóa còn trong nhật ký.</summary>
    public async Task DiscardDraftAsync(SessionContext ctx, Guid ruleSetId, string fingerprint)
    {
        ctx.Require(Permissions.ConfigManage);
        await db.InTransactionAsync(async () =>
        {
            var set = await DraftAsync(ctx, ruleSetId, fingerprint, "xóa");
            await audit.AppendAsync(ctx.CompanyId, ctx, "closing.ruleset.discard", "closing_rule_set", set.Id.ToString(),
                new { set.Code, set.Version, set.EffectiveFrom, steps = set.Steps.OrderBy(x => x.Sequence).Select(x => new { x.Description, x.SourcePrefixes, x.TargetAccountId, x.DebitTargetAccountId }) });
            db.RemoveRange(set.Steps);
            db.ClosingRuleSets.Remove(set);
            await db.SaveChangesAsync();
        });
    }

    private async Task<ClosingRuleSet> DraftAsync(SessionContext ctx, Guid ruleSetId, string? fingerprint, string action)
    {
        var set = await db.ClosingRuleSets.Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == ruleSetId && r.CompanyId == ctx.CompanyId)
                  ?? throw new DomainException(ErrorCodes.NotFound, "Bộ quy tắc kết chuyển không tồn tại hoặc đã bị xóa.");
        if (set.Status != RuleStatus.Draft)
            throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chỉ {action} được bộ quy tắc còn ở trạng thái Nháp. Bộ đã kích hoạt giữ nguyên; hãy nhân bản thành phiên bản mới.");
        if (fingerprint is not null && Fingerprint(set) != fingerprint)
            throw new DomainException(ErrorCodes.ConcurrencyConflict, "Bản nháp này vừa được người khác sửa. Tải lại để xem nội dung mới rồi làm tiếp.");
        return set;
    }

    private static string Fingerprint(ClosingRuleSet set) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new
    {
        set.Id, set.Status, set.EffectiveFrom, set.EffectiveTo, set.Description,
        Steps = set.Steps.OrderBy(x => x.Sequence).Select(x => new { x.Description, x.SourcePrefixes, x.TargetAccountId, x.DebitTargetAccountId }),
    }))));

    /// <summary>Kiểm tra trọn các bước và dựng thành dòng lưu; lập mới và sửa bản nháp dùng chung.</summary>
    private async Task<List<ClosingStep>> StepsAsync(Guid companyId, Guid setId, DateOnly effectiveFrom, DateOnly? effectiveTo, IReadOnlyList<ClosingStepInput> steps)
    {
        if (steps.Count == 0) throw new DomainException(ErrorCodes.RuleInvalid, "Bộ quy tắc kết chuyển phải có ít nhất một bước.");
        if (effectiveTo is { } last && last < effectiveFrom) throw new DomainException(ErrorCodes.RuleInvalid, "Ngày hết hiệu lực trước ngày bắt đầu.");
        var result = new List<ClosingStep>();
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
            result.Add(new ClosingStep { Id = Ids.New(), RuleSetId = setId, Sequence = ++seq, Description = s.Description, SourcePrefixes = string.Join(",", prefixes), TargetAccountId = target.Id, DebitTargetAccountId = debitTarget?.Id, ResultGroup = Group(s.ResultGroup, s.Description) });
        }
        return result;

        async Task<Account> TargetAsync(string accountCode)
        {
            var target = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.CompanyId == companyId && a.Code == accountCode)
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
    }

    private static ResultGroup? Group(string? text, string step) => string.IsNullOrWhiteSpace(text) ? null
        : Enum.TryParse<ResultGroup>(text.Trim(), true, out var g) && Enum.IsDefined(g) ? g : throw new DomainException(ErrorCodes.RuleInvalid, $"Bước '{step}': nhóm báo cáo '{text}' không hợp lệ.");

    /// <summary>
    /// Khai nhóm báo cáo kết quả (doanh thu, giảm trừ, chi phí…) cho từng bước của một bộ quy tắc, cả bộ đang hiệu lực: chỉ dùng cho báo cáo quản trị,
    /// không đổi bút toán kết chuyển nên không cần lập phiên bản mới. Mỗi bước một giá trị, theo thứ tự bước; trống là chưa phân loại.
    /// </summary>
    public async Task SetResultGroupsAsync(SessionContext ctx, Guid ruleSetId, IReadOnlyList<string?> groups)
    {
        ctx.Require(Permissions.ConfigManage);
        await db.InTransactionAsync(async () =>
        {
            var set = await db.ClosingRuleSets.Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == ruleSetId && r.CompanyId == ctx.CompanyId)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Bộ quy tắc không tồn tại.");
            var steps = set.Steps.OrderBy(x => x.Sequence).ToList();
            if (groups.Count != steps.Count) throw new DomainException(ErrorCodes.ValidationFailed, $"Bộ quy tắc có {steps.Count} bước, cần đúng {steps.Count} nhóm.");
            var before = steps.Select(x => x.ResultGroup?.ToString()).ToList();
            for (var i = 0; i < steps.Count; i++) steps[i].ResultGroup = Group(groups[i], steps[i].Description);
            await audit.AppendAsync(ctx.CompanyId, ctx, "closing.result_groups", "closing_rule_set", set.Id.ToString(), new { set.Code, set.Version, before, after = steps.Select(x => x.ResultGroup?.ToString()) });
            await db.SaveChangesAsync();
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
            r.Steps.OrderBy(x => x.Sequence).Select(x => new ClosingStepInfo(x.Sequence, x.Description, x.SourcePrefixes, codes.GetValueOrDefault(x.TargetAccountId, "?"), x.DebitTargetAccountId is { } d ? codes.GetValueOrDefault(d, "?") : null, x.ResultGroup?.ToString())).ToList(), Fingerprint(r))).ToList();
    }

    /// <param name="fingerprint">Dấu của bản đang xem trên màn hình; null khi gọi nội bộ.</param>
    public async Task ActivateRuleSetAsync(SessionContext ctx, Guid ruleSetId, string? fingerprint = null)
    {
        ctx.Require(Permissions.ConfigManage);
        await db.InTransactionAsync(async () =>
        {
            var set = await DraftAsync(ctx, ruleSetId, fingerprint, "kích hoạt");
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
    public async Task<(ClosingRuleSet RuleSet, List<VoucherLineInput> Lines)> PreviewAsync(SessionContext ctx, Guid periodId, bool production = false)
    {
        ctx.Require(Permissions.VoucherView);
        var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
        return await ComputeAsync(db, ctx.CompanyId, period, production);
    }

    /// <summary>Như <see cref="PreviewAsync"/> nhưng kèm tên tài khoản, đối tượng và chứng từ đang có để hiện trên màn hình.</summary>
    public async Task<ClosingPreview> PreviewInfoAsync(SessionContext ctx, Guid periodId, bool production = false)
    {
        var (set, lines) = await PreviewAsync(ctx, periodId, production);
        var accountIds = lines.Select(l => l.AccountId).Distinct().ToList();
        var partnerIds = lines.Where(l => l.PartnerId != null).Select(l => l.PartnerId!.Value).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var (_, live) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, production ? ProductionSourceSystem : SourceSystem, periodId.ToString());
        var period = await db.AccountingPeriods.AsNoTracking().SingleAsync(p => p.Id == periodId);
        // Số dư nguồn tính lũy kế, nên phần còn lại của kỳ trước cũng vào kết quả kỳ này: nêu ra để người lập kết chuyển kỳ trước trước.
        var wip = await WipAccountsAsync(db, ctx.CompanyId);
        var costSteps = set.Steps.Where(x => wip.Contains(x.TargetAccountId)).ToList();
        var prefixes = (production ? costSteps : set.Steps).SelectMany(x => Prefixes(x.SourcePrefixes)).ToList();
        var before = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && l.PostingDate < period.StartDate)
            .Join(db.Accounts, l => l.AccountId, a => a.Id, (l, a) => new { a.Code, l.Side, l.Amount }).GroupBy(l => new { l.Code, l.Side }).Select(g => new { g.Key.Code, g.Key.Side, Total = g.Sum(x => x.Amount) }).ToListAsync();
        var prior = before.Where(x => prefixes.Any(p => x.Code.StartsWith(p, StringComparison.Ordinal))).GroupBy(x => x.Code).Select(g => (Code: g.Key, Balance: g.Sum(x => (int)x.Side * x.Total)))
            .Where(x => x.Balance != 0).OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
        var warning = prior.Count == 0 ? null : $"Trước ngày {period.StartDate.Vn()} còn số dư chưa kết chuyển: {string.Join("; ", prior.Select(x => $"{x.Code} dư {(x.Balance > 0 ? "Nợ" : "Có")} {Math.Abs(x.Balance).Vn()}"))}. Bút toán này chuyển cả số đó vào kết quả của kỳ đang chọn. Nếu không phải ý định, hãy hoàn tất kết chuyển kỳ trước rồi xem trước lại.";
        var costPrefixes = costSteps.SelectMany(x => Prefixes(x.SourcePrefixes)).ToList();
        var productionPending = !production && lines.Any(l => costPrefixes.Any(p => accounts[l.AccountId].Code.StartsWith(p, StringComparison.Ordinal)));
        if (productionPending)
            warning = $"Còn chi phí sản xuất chưa chuyển sang dở dang. Hãy chuyển chi phí sản xuất và tính giá thành trước, vì giá thành làm đổi giá vốn phải kết chuyển.{(warning is null ? "" : " " + warning)}";
        return new ClosingPreview($"{set.Code} v{set.Version}", set.EffectiveFrom, set.EffectiveTo,
            lines.Select(l => new ClosingPreviewLine(accounts[l.AccountId].Code, accounts[l.AccountId].Name, l.Side == Side.Debit ? "D" : "C", l.Amount,
                l.PartnerId is { } p ? partners.GetValueOrDefault(p) : null, l.Description ?? "")).ToList(),
            lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount), live?.Id, live?.Number, live?.Status.ToString(), warning, productionPending);
    }

    /// <summary>
    /// Kiểm tra chứng từ kết chuyển còn Nháp / Đã gửi / Đã duyệt vẫn KHỚP số dư hiện tại của tập nguồn (tính lại theo bộ quy tắc đang hiệu lực).
    /// Nếu sau khi tạo nháp có chứng từ khác được ghi sổ trong kỳ (hoặc bộ quy tắc đổi), việc duyệt / ghi sổ bị chặn: hủy nháp rồi tạo lại.
    /// </summary>
    public static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors)
    {
        if (v.SourceSystem is not (SourceSystem or ProductionSourceSystem) || v.Status is not (VoucherStatus.Draft or VoucherStatus.Submitted or VoucherStatus.Approved)) return;
        var id = v.SourceId?.Split('#')[0];
        var period = Guid.TryParse(id, out var pid)
            ? await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid && p.CompanyId == v.CompanyId) : null;
        if (period is null) { errors.Add(new(ErrorCodes.PeriodNotFound, "Không tìm thấy kỳ của chứng từ kết chuyển.")); return; }
        List<VoucherLineInput> expected;
        try { expected = (await ComputeAsync(db, v.CompanyId, period, v.SourceSystem == ProductionSourceSystem)).Lines; }
        catch (DomainException e) { errors.Add(new(e.Code, e.Message)); return; }
        static string Key(Guid account, Guid? partner, Side side, decimal amount) => $"{account}|{partner}|{(int)side}|{amount:0.0000}";
        var want = expected.Select(l => Key(l.AccountId, l.PartnerId, l.Side, l.Amount)).Order(StringComparer.Ordinal).ToList();
        var have = v.Lines.Select(l => Key(l.AccountId, l.PartnerId, l.Side, l.Amount)).Order(StringComparer.Ordinal).ToList();
        if (!want.SequenceEqual(have))
            errors.Add(new(ErrorCodes.ClosingOutOfDate, $"Chứng từ kết chuyển {v.Number} không còn khớp số dư hiện tại của kỳ (có biến động sau khi tạo nháp hoặc bộ quy tắc đã đổi). Hủy nháp và tạo lại."));
        else if (await CountedLaterAsync(db, v.CompanyId, period, expected) is { } problem) errors.Add(new(ErrorCodes.ClosingOutOfDate, problem));
    }

    /// <summary>Kết chuyển tính lũy kế: kỳ sau đã kết chuyển cả phần của kỳ này thì kết chuyển bù kỳ này sẽ tính kết quả hai lần. Kỳ sau lập khi kỳ này đã kết chuyển (rồi kỳ này bị đảo) thì số dư vẫn còn, lập lại được.</summary>
    private static async Task<string?> CountedLaterAsync(HakDbContext db, Guid companyId, AccountingPeriod period, IReadOnlyCollection<VoucherLineInput> lines)
    {
        if (await BalanceCover.LatestPostedAsync(db, companyId, [SourceSystem, ProductionSourceSystem], period.EndDate) is not { } later) return null;
        var moved = lines.GroupBy(l => (l.AccountId, l.PartnerId)).ToDictionary(g => g.Key, g => g.Sum(l => (int)l.Side * l.Amount));
        // Nguồn là tài khoản được đưa về 0; tài khoản nhận thì không xét.
        var sources = (await BalanceCover.BalancesAsync(db, companyId, moved.Keys.Select(k => k.AccountId).ToHashSet(), period.EndDate))
            .Where(b => b.Balance != 0 && moved.GetValueOrDefault((b.AccountId, b.PartnerId)) == -b.Balance).ToList();
        string Problem(string number, DateOnly date, string code) => $"Chứng từ kết chuyển {number} ngày {date.Vn()} đã gồm số dư tài khoản {code} của kỳ {period.StartDate:MM/yyyy}; kết chuyển thêm kỳ này sẽ tính hai lần. Đảo chứng từ kỳ sau rồi kết chuyển lần lượt từ kỳ trước.";
        if (await BalanceCover.UncoveredAsync(db, companyId, sources, later.Date, byPartner: true) is { } code) return Problem(later.Number, later.Date, code);
        // Số dư cuối kỳ sau có thể lại đủ nhờ phát sinh ghi sau chứng từ kỳ sau (hóa đơn ghi thêm ngày cuối kỳ, kỳ sau nữa chưa kết chuyển): xét phần đã ghi sổ trước chứng từ đó.
        return await BalanceCover.ConsumedAsync(db, companyId, sources, [SourceSystem, ProductionSourceSystem], period.EndDate, byPartner: true) is { } taken ? Problem(taken.Number, taken.Date, taken.Code) : null;
    }

    /// <summary>Bút toán đưa chi phí sản xuất vào dở dang (chuyển riêng, hoặc nằm trong kết chuyển cả kỳ) là nguồn của giá thành: đã tính giá thành từ nó thì phải hủy lần tính trước, nếu không tài khoản dở dang âm.</summary>
    internal static async Task CheckReversalAllowedAsync(HakDbContext db, Voucher original)
    {
        if (original.SourceSystem is not (SourceSystem or ProductionSourceSystem)) return;
        var accounts = original.Lines.Select(l => l.AccountId).ToHashSet();
        await RequireNotCostedAsync(db, original.CompanyId, accounts, original.PostingDate, original.SourceSystem == SourceSystem ? "đảo bút toán kết chuyển có chi phí sản xuất" : "đảo bút toán chuyển chi phí sản xuất");
    }

    /// <summary>
    /// Chi phí sản xuất theo quy tắc kết chuyển vào một tài khoản dở dang: các tài khoản nguồn và phần còn chưa chuyển đến hết kỳ. Trống khi công ty tập hợp thẳng vào dở dang (không có bước nào về tài khoản này).
    /// </summary>
    internal static async Task<(IReadOnlySet<Guid> Accounts, IReadOnlyList<(string Code, decimal Balance)> Pending)> ProductionSourcesAsync(HakDbContext db, Guid companyId, Guid wipAccountId, AccountingPeriod period)
    {
        var sets = await ActiveSetsAsync(db, companyId, period);
        if (sets.Count != 1) return (new HashSet<Guid>(), []);
        // Tài khoản chi phí chung chia cho nhiều đối tượng: là nguồn của mọi đối tượng có phần, không phải của riêng đích ghi trong quy tắc.
        var plan = await SavedPlanAsync(db, companyId, period);
        var wip = await WipAccountsAsync(db, companyId);
        var steps = sets[0].Steps.Where(x => x.TargetAccountId == wipAccountId || (plan is not null && plan.Targets.Contains(wipAccountId) && wip.Contains(x.TargetAccountId))).ToList();
        var accounts = await SourceAccountsAsync(db, companyId, steps);
        var own = await SourceAccountsAsync(db, companyId, steps.Where(x => x.TargetAccountId == wipAccountId).ToList());
        foreach (var id in accounts.Keys.ToList())
            if (plan is not null && plan.Accounts.Contains(id) ? !plan.Targets.Contains(wipAccountId) : !own.ContainsKey(id)) accounts.Remove(id);
        var (_, moves) = await LinesAsync(db, companyId, period, steps, plan);
        var pending = moves.Where(m => m.Target == wipAccountId && accounts.ContainsKey(m.Source))
            .GroupBy(m => m.Source).Select(g => (Code: accounts[g.Key], Balance: g.Sum(m => m.Amount))).Where(x => x.Balance != 0).OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
        return (accounts.Keys.ToHashSet(), pending);
    }

    /// <summary>Mọi tài khoản mà ghi vào là đã thành chi phí sản xuất: dở dang của các đối tượng giá thành và các tài khoản tập hợp (621, 622, 627) theo quy tắc chuyển đang hiệu lực.</summary>
    internal static async Task<HashSet<Guid>> ProductionAccountsAsync(HakDbContext db, Guid companyId)
    {
        var wip = await WipAccountsAsync(db, companyId);
        if (wip.Count == 0) return wip;
        var steps = await db.ClosingRuleSets.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == RuleStatus.Active).SelectMany(r => r.Steps).Where(x => wip.Contains(x.TargetAccountId)).ToListAsync();
        wip.UnionWith((await SourceAccountsAsync(db, companyId, steps)).Keys);
        return wip;
    }

    private static async Task<HashSet<Guid>> WipAccountsAsync(HakDbContext db, Guid companyId)
        => (await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == companyId).Select(o => o.WipAccountId).ToListAsync()).ToHashSet();

    private static async Task<Dictionary<Guid, string>> SourceAccountsAsync(HakDbContext db, Guid companyId, IReadOnlyCollection<ClosingStep> steps)
    {
        var prefixes = steps.SelectMany(x => Prefixes(x.SourcePrefixes)).ToList();
        return (await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && a.IsPostable).Select(a => new { a.Id, a.Code }).ToListAsync())
            .Where(a => prefixes.Any(p => a.Code.StartsWith(p, StringComparison.Ordinal))).ToDictionary(a => a.Id, a => a.Code);
    }

    private static async Task RequireNotCostedAsync(HakDbContext db, Guid companyId, IReadOnlySet<Guid> wipAccounts, DateOnly date, string action)
    {
        var costed = await (from r in db.ProductionCostRuns join o in db.CostObjects on r.CostObjectId equals o.Id
                            where r.CompanyId == companyId && r.Status == ProductionRunStatus.Active && r.PeriodEnd >= date && wipAccounts.Contains(o.WipAccountId)
                            orderby r.PeriodStart select new { o.Code, r.PeriodStart }).AsNoTracking().FirstOrDefaultAsync();
        if (costed is not null)
            throw new DomainException(ErrorCodes.PeriodCosted, $"Đối tượng {costed.Code} đã tính giá thành kỳ {costed.PeriodStart:MM/yyyy}: hủy lần tính giá thành đó trước khi {action}, rồi tính lại.");
    }

    private static Task<List<ClosingRuleSet>> ActiveSetsAsync(HakDbContext db, Guid companyId, AccountingPeriod period)
        => db.ClosingRuleSets.AsNoTracking().Include(r => r.Steps)
            .Where(r => r.CompanyId == companyId && r.Status == RuleStatus.Active && r.EffectiveFrom <= period.EndDate
                        && (r.EffectiveTo == null || r.EffectiveTo >= period.EndDate)).ToListAsync();

    private static async Task<(ClosingRuleSet RuleSet, List<VoucherLineInput> Lines)> ComputeAsync(HakDbContext db, Guid companyId, AccountingPeriod period, bool production = false)
    {
        var (set, lines, _) = await ComputeCoreAsync(db, companyId, period, production, await SavedPlanAsync(db, companyId, period));
        return (set, lines);
    }

    private static async Task<(ClosingRuleSet RuleSet, List<VoucherLineInput> Lines, List<ClosingMove> Moves)> ComputeCoreAsync(HakDbContext db, Guid companyId, AccountingPeriod period, bool production, OverheadPlan? plan)
    {
        var sets = await ActiveSetsAsync(db, companyId, period);
        if (sets.Count != 1)
            throw new DomainException(sets.Count == 0 ? ErrorCodes.RuleMissing : ErrorCodes.RuleAmbiguous,
                sets.Count == 0 ? "Chưa có bộ quy tắc kết chuyển đang hiệu lực." : "Có nhiều bộ quy tắc kết chuyển cùng hiệu lực.");
        var set = sets[0];
        var wip = await WipAccountsAsync(db, companyId);
        var costSteps = set.Steps.Where(x => wip.Contains(x.TargetAccountId)).ToList();
        if (production)
        {
            if (costSteps.Count == 0)
                throw new DomainException(ErrorCodes.RuleMissing, $"Bộ quy tắc {set.Code} v{set.Version} chưa có bước chuyển chi phí sản xuất (ví dụ 621, 622, 627) sang tài khoản dở dang của đối tượng tính giá thành.");
            // Vật tư xuất vào 621 mà chưa có giá thì số chuyển đang thiếu: dừng lại, không coi giá là 0.
            var sources = (await SourceAccountsAsync(db, companyId, costSteps)).Keys.ToList();
            var unpriced = await UnpricedIssuesAsync(db, companyId, sources, period.EndDate);
            if (unpriced.Count > 0)
                throw new DomainException(ErrorCodes.CostingPending, $"Phiếu xuất vật tư chưa tính giá: {string.Join(", ", unpriced.Select(x => x.Number).Distinct().Take(5))}. Tính giá xuất kho {string.Join(", ", unpriced.Select(x => x.Warehouse).Distinct())} trước rồi mới chuyển chi phí sản xuất.");
        }
        var (lines, moves) = await LinesAsync(db, companyId, period, production ? costSteps : set.Steps, plan);
        // Chi phí ghi thêm sau khi đã tính giá thành: chuyển vào dở dang lúc này sẽ không nằm trong giá thành nào.
        var late = production ? lines : (await LinesAsync(db, companyId, period, costSteps, plan)).Lines;
        if (late.Count > 0)
            await RequireNotCostedAsync(db, companyId, late.Select(l => l.AccountId).ToHashSet(), period.EndDate, "chuyển thêm chi phí sản xuất của kỳ");
        return (set, lines, moves);
    }

    /// <summary>Phiếu xuất ghi vào các tài khoản này mà chưa có giá (kho bình quân cuối tháng). Cặp xuất, đảo chưa tính giá tự triệt tiêu.</summary>
    internal static async Task<List<(string Number, string Warehouse)>> UnpricedIssuesAsync(HakDbContext db, Guid companyId, IReadOnlyCollection<Guid> accounts, DateOnly to)
        => (await (from m in db.StockMovements join d in db.StockDocuments on m.DocumentId equals d.Id join w in db.Warehouses on m.WarehouseId equals w.Id
                   where m.CompanyId == companyId && m.CounterAccountId != null && accounts.Contains(m.CounterAccountId.Value) && m.Quantity < 0 && m.ReversesMovementId == null && m.MovementDate <= to
                         && !db.StockValuations.Any(v => v.MovementId == m.Id && v.VoidedAt == null) && !db.StockMovements.Any(r => r.ReversesMovementId == m.Id)
                   orderby m.Sequence select new { d.Number, w.Code }).AsNoTracking().ToListAsync()).Select(x => (x.Number, x.Code)).ToList();

    private static async Task<(List<VoucherLineInput> Lines, List<ClosingMove> Moves)> LinesAsync(HakDbContext db, Guid companyId, AccountingPeriod period, IReadOnlyCollection<ClosingStep> steps, OverheadPlan? plan)
    {
        if (steps.Count == 0) return ([], []);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && a.IsPostable).ToListAsync();
        var sums = await db.JournalLines.Where(l => l.CompanyId == companyId && l.PostingDate <= period.EndDate)
            .GroupBy(l => new { l.AccountId, l.PartnerId, l.Side }).Select(g => new { g.Key.AccountId, g.Key.PartnerId, g.Key.Side, Total = g.Sum(x => x.Amount) })
            .ToListAsync();
        // Signed balance per (account, partner), updated as earlier steps move amounts into later steps' sources.
        var bal = sums.GroupBy(s => (s.AccountId, s.PartnerId)).ToDictionary(g => g.Key, g => g.Sum(s => (int)s.Side * s.Total));

        var lines = new List<VoucherLineInput>();
        var moves = new List<ClosingMove>();
        int? decimals = null;
        foreach (var step in steps.OrderBy(s => s.Sequence))
        {
            var prefixes = Prefixes(step.SourcePrefixes);
            var sources = accounts.Where(a => a.Id != step.TargetAccountId && a.Id != step.DebitTargetAccountId && prefixes.Any(p => a.Code.StartsWith(p, StringComparison.Ordinal)))
                .OrderBy(a => a.Code, StringComparer.Ordinal).ToList();
            // Dấu xét trên số thuần của cả bước: lãi 30, lỗ 12 trên 413 là lãi thuần 18, cả hai cùng về một tài khoản (TT99 TK 413 mục 1.5.2, TT133 Điều 52).
            var sourceIds = sources.Select(a => a.Id).ToHashSet();
            var target = step.DebitTargetAccountId is { } loss && bal.Where(b => sourceIds.Contains(b.Key.AccountId)).Sum(b => b.Value) > 0 ? loss : step.TargetAccountId;
            foreach (var acc in sources)
            {
                if (plan is not null && plan.Accounts.Contains(acc.Id) && plan.Targets.Count > 0)
                {
                    await SplitAsync(step, acc);
                    continue;
                }
                foreach (var key in bal.Keys.Where(k => k.AccountId == acc.Id).OrderBy(k => k.PartnerId).ToList())
                {
                    var b = bal[key];
                    if (b == 0) continue;
                    var desc = $"{step.Description}: {acc.Code}";
                    lines.Add(new VoucherLineInput(acc.Id, b > 0 ? Side.Credit : Side.Debit, Math.Abs(b), key.PartnerId, Description: desc));
                    moves.Add(new ClosingMove(acc.Id, target, b));
                    lines.Add(new VoucherLineInput(target, b > 0 ? Side.Debit : Side.Credit, Math.Abs(b), Description: desc));
                    bal[key] = 0;
                    var tKey = (target, (Guid?)null);
                    bal[tKey] = bal.GetValueOrDefault(tKey) + b;
                }
            }
        }
        return (lines, moves);

        // Chi phí sản xuất chung chia cho nhiều đối tượng: tất toán hết số dư tài khoản nguồn, phần nhận chia theo số dư lớn nhất nên tổng đúng từng đồng.
        async Task SplitAsync(ClosingStep step, Account acc)
        {
            var desc = $"{step.Description}: {acc.Code}";
            var total = 0m;
            foreach (var key in bal.Keys.Where(k => k.AccountId == acc.Id && bal[k] != 0).OrderBy(k => k.PartnerId).ToList())
            {
                var b = bal[key];
                lines.Add(new VoucherLineInput(acc.Id, b > 0 ? Side.Credit : Side.Debit, Math.Abs(b), key.PartnerId, Description: desc));
                bal[key] = 0;
                total += b;
            }
            if (total == 0) return;
            var weights = await plan!.Weights();
            decimals ??= await (from c in db.Companies join y in db.Currencies on c.FunctionalCurrency equals y.Code where c.Id == companyId select (int?)y.DecimalPlaces).FirstAsync();
            var parts = ProductionCostService.Spread(total, weights.Select(w => w.Weight).ToList(), decimals!.Value);
            for (var i = 0; i < parts.Length; i++)
            {
                if (parts[i] == 0) continue;
                moves.Add(new ClosingMove(acc.Id, weights[i].Wip, parts[i]));
                lines.Add(new VoucherLineInput(weights[i].Wip, parts[i] > 0 ? Side.Debit : Side.Credit, Math.Abs(parts[i]), Description: desc));
                var key = (weights[i].Wip, (Guid?)null);
                bal[key] = bal.GetValueOrDefault(key) + parts[i];
            }
        }
    }

    /// <summary>Tình trạng kết chuyển của một kỳ, dùng cho bảng kiểm và màn xem trước. Residual = tổng số dư nguồn còn phải kết chuyển theo quy tắc hiện hành (sau khi đã ghi sổ thì là phát sinh thêm).</summary>
    internal static async Task<ClosingState> StateAsync(HakDbContext db, Guid companyId, AccountingPeriod period)
    {
        var (_, live) = await SourceKeys.ResolveAsync(db, companyId, SourceSystem, period.Id.ToString());
        try
        {
            var lines = (await ComputeAsync(db, companyId, period)).Lines;
            return new ClosingState(live?.Number, live?.Status, lines.Select(l => l.Description).Distinct().Count(), lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount), null, null);
        }
        catch (DomainException e) { return new ClosingState(live?.Number, live?.Status, 0, 0, e.Code, e.Message); }
    }

    public async Task<Voucher> GenerateAsync(SessionContext ctx, Guid periodId, bool production = false)
    {
        ctx.Require(Permissions.VoucherCreate);
        var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
        // Chứng từ kết chuyển đã bị đảo thì kỳ được kết chuyển lại (chị chốt 21/10/2026). Khóa nguồn của bản đã đảo bị chiếm, nên bản mới mang hậu tố #n.
        var key = periodId.ToString();
        var source = production ? ProductionSourceSystem : SourceSystem;
        var (sourceId, existing) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, source, key);
        if (existing is not null)
            throw new DomainException(existing.Status is VoucherStatus.Posted ? ErrorCodes.AlreadyClosed : ErrorCodes.DuplicateSource,
                $"Kỳ đã có chứng từ {(production ? "chuyển chi phí sản xuất" : "kết chuyển")} {existing.Number} ({existing.Status}). Hủy nháp hoặc đảo chứng từ đó trước khi tạo lại.");
        var pending = await db.Vouchers.CountAsync(v => v.CompanyId == ctx.CompanyId && v.PostingDate >= period.StartDate && v.PostingDate <= period.EndDate
                                                       && (v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved));
        if (pending > 0)
            throw new DomainException(ErrorCodes.PeriodHasPending, $"Còn {pending} chứng từ đã gửi/đã duyệt chưa ghi sổ trong kỳ; xử lý trước khi kết chuyển.");

        var (set, lines) = await PreviewAsync(ctx, periodId, production);
        if (lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, production ? "Không còn chi phí sản xuất phải chuyển." : "Không có số dư cần kết chuyển.");
        if (await CountedLaterAsync(db, ctx.CompanyId, period, lines) is { } problem) throw new DomainException(ErrorCodes.ClosingOutOfDate, problem);
        return await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.Closing, period.EndDate, period.EndDate,
            $"{(production ? "Chuyển chi phí sản xuất sang dở dang" : "Kết chuyển cuối")} kỳ {period.StartDate:MM/yyyy} theo {set.Code} v{set.Version}", lines,
            SourceSystem: source, SourceId: sourceId, SourceVersion: $"{set.Code}:{set.Version}"));
    }

    private static List<string> Prefixes(string s) => s.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
}
