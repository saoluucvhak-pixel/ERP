using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Management;
using Hak.Domain.Rules;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Management;

/// <param name="ParentFrom">Ngày cấp trên mới có hiệu lực khi đổi cấp trên; trống là hôm nay.</param>
public sealed record CostCenterInput(string Code, string Name, Guid? ParentId = null, bool IsActive = true, DateOnly? ParentFrom = null);
public sealed record CostCenterView(Guid Id, string Code, string Name, Guid? ParentId, bool IsActive, int Level, long RowVersion);

/// <summary>Kết quả của một trung tâm: <c>Own…</c> là số ghi thẳng vào trung tâm, các cột còn lại gồm cả trung tâm con. <c>Id</c> trống là phần chưa gắn trung tâm.</summary>
public sealed record CostCenterPnlRow(Guid? Id, string Code, string Name, int Level, decimal Revenue, decimal Expense, decimal Profit, decimal OwnRevenue, decimal OwnExpense, decimal ProductionCost, decimal Unclassified = 0);
/// <summary>Chi tiết theo tài khoản; <c>Section</c> là Revenue (doanh thu, thu nhập, khoản giảm trừ ghi số âm), Expense (khoản hoàn, giảm chi phí ghi số âm), Production (chi phí sản xuất đang tập hợp, chưa vào kết quả)
/// hoặc Unclassified (tài khoản kết quả chưa khai nhóm, ghi Nợ trừ Có, không vào lãi lỗ).</summary>
public sealed record CostCenterPnlDetail(Guid? CostCenterId, Guid AccountId, string AccountCode, string AccountName, string Section, decimal Amount);
public sealed record CostCenterPnl(DateOnly From, DateOnly To, IReadOnlyList<CostCenterPnlRow> Rows, decimal Revenue, decimal Expense, decimal Profit, IReadOnlyList<CostCenterPnlDetail> Details, IReadOnlyList<string> Notes,
    decimal Unclassified = 0, string Basis = "History");

/// <summary>
/// Danh mục trung tâm chi phí và báo cáo kết quả theo trung tâm. Tài khoản kết quả lấy từ bộ quy tắc kết chuyển đang hiệu lực, nhóm doanh thu, chi phí từ nhóm khai trên từng bước; không suy từ số hiệu hay dấu số dư.
/// </summary>
public sealed class CostCenterService(HakDbContext db, AuditService audit, IClock clock)
{
    public async Task<IReadOnlyList<CostCenterView>> ListAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.VoucherView, Permissions.ReportView, Permissions.CatalogManage, Permissions.InvoiceDocument, Permissions.VoucherCreate);
        return Tree(await db.CostCenters.AsNoTracking().Where(c => c.CompanyId == ctx.CompanyId).ToListAsync());
    }

    /// <summary>Xếp theo cây: trung tâm cha rồi đến các con, theo mã.</summary>
    private static List<CostCenterView> Tree(List<CostCenter> all)
    {
        var children = all.ToLookup(c => c.ParentId);
        var result = new List<CostCenterView>();
        void Walk(Guid? parent, int level)
        {
            foreach (var c in children[parent].OrderBy(c => c.Code, StringComparer.Ordinal))
            {
                result.Add(new(c.Id, c.Code, c.Name, c.ParentId, c.IsActive, level, c.RowVersion));
                Walk(c.Id, level + 1);
            }
        }
        Walk(null, 0);
        return result;
    }

    public async Task<CostCenter> SaveAsync(SessionContext ctx, Guid? id, CostCenterInput input, long? expectedVersion = null)
    {
        ctx.Require(Permissions.CatalogManage);
        var (code, name) = ((input.Code ?? "").Trim(), (input.Name ?? "").Trim());
        if (code.Length is 0 or > 30 || name.Length is 0 or > 250) throw new DomainException(ErrorCodes.ValidationFailed, "Nhập mã (tối đa 30 ký tự) và tên trung tâm chi phí.");
        return await db.InTransactionAsync(async () =>
        {
            var all = await db.CostCenters.Where(c => c.CompanyId == ctx.CompanyId).ToListAsync();
            var c = id is null ? null : all.FirstOrDefault(x => x.Id == id) ?? throw new DomainException(ErrorCodes.NotFound, "Trung tâm chi phí không tồn tại.");
            if (all.Any(x => x.Id != id && string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))) throw new DomainException(ErrorCodes.DuplicateCode, $"Mã trung tâm chi phí {code} đã có.");
            if (input.ParentId is { } p)
            {
                var parent = all.FirstOrDefault(x => x.Id == p) ?? throw new DomainException(ErrorCodes.NotFound, "Trung tâm cấp trên không tồn tại.");
                if (id is { } self && Subtree(all, self).Contains(p)) throw new DomainException(ErrorCodes.ValidationFailed, "Trung tâm cấp trên không được là chính nó hoặc trung tâm con của nó.");
                if (input.IsActive && !parent.IsActive) throw new DomainException(ErrorCodes.ValidationFailed, $"Trung tâm cấp trên {parent.Code} đã ngừng dùng.");
            }
            if (c is null)
            {
                c = new CostCenter { Id = Ids.New(), CompanyId = ctx.CompanyId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
                db.CostCenters.Add(c);
            }
            else
            {
                RowVersionCheck.Require(expectedVersion, c.RowVersion, $"Trung tâm chi phí {c.Code}");
                if (!input.IsActive && all.Any(x => x.ParentId == id && x.IsActive)) throw new DomainException(ErrorCodes.ValidationFailed, "Còn trung tâm con đang dùng; ngừng dùng các trung tâm con trước.");
                if (!input.IsActive && await db.DeferredSchedules.AnyAsync(s => s.CompanyId == ctx.CompanyId && s.CostCenterId == id && s.Status == DeferredScheduleStatus.Active))
                    throw new DomainException(ErrorCodes.ValidationFailed, "Còn khoản phân bổ nhiều kỳ ghi vào trung tâm này; hủy hoặc phân bổ xong rồi mới ngừng dùng.");
            }
            var before = new { c.Code, c.Name, c.ParentId, c.IsActive };
            // Lịch sử cấp trên: báo cáo kỳ cũ cộng theo cấp trên lúc phát sinh, không theo cây hiện tại.
            var history = await db.CostCenterParentChanges.Where(x => x.CostCenterId == c.Id).OrderBy(x => x.EffectiveFrom).ThenBy(x => x.RecordedAt).ToListAsync();
            var from = input.ParentFrom ?? clock.Today();
            if (id is null) db.CostCenterParentChanges.Add(new CostCenterParentChange { Id = Ids.New(), CompanyId = ctx.CompanyId, CostCenterId = c.Id, ParentId = input.ParentId, EffectiveFrom = DateOnly.MinValue, RecordedAt = clock.UtcNow, RecordedBy = ctx.UserId });
            else if (c.ParentId != input.ParentId)
            {
                if (from == DateOnly.MinValue)
                    throw new DomainException(ErrorCodes.ValidationFailed, "Cần ngày cấp trên mới có hiệu lực; không đổi cấp trên cho toàn bộ quá khứ.");
                if (history.Count > 0 && from < history[^1].EffectiveFrom)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày đổi cấp trên {from.Vn()} trước lần đổi gần nhất ({history[^1].EffectiveFrom.Vn()}); không ghi lùi lịch sử cấp trên.");
                if (history.Count == 0) db.CostCenterParentChanges.Add(new CostCenterParentChange { Id = Ids.New(), CompanyId = ctx.CompanyId, CostCenterId = c.Id, ParentId = c.ParentId, EffectiveFrom = DateOnly.MinValue, Assumed = true, RecordedAt = clock.UtcNow, RecordedBy = ctx.UserId });
                db.CostCenterParentChanges.Add(new CostCenterParentChange { Id = Ids.New(), CompanyId = ctx.CompanyId, CostCenterId = c.Id, ParentId = input.ParentId, EffectiveFrom = from, RecordedAt = clock.UtcNow.AddTicks(1), RecordedBy = ctx.UserId });
                // Cây hiện tại không vòng chưa đủ: hai trung tâm đổi cấp trên ở hai ngày khác nhau có thể thành cấp trên của nhau trong một khoảng ngày, khi đó cả hai mất khỏi báo cáo của khoảng đó.
                if (input.ParentId is { } above && (await CostCenterStructure.LoadAsync(db, ctx.CompanyId)).FirstUnder(above, c.Id, from) is { } day)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày {day.Vn()}, cấp trên {all.First(x => x.Id == above).Code} vẫn còn thuộc {c.Code} nên không nhận {c.Code} làm cấp dưới được. Chọn ngày hiệu lực sau khi {all.First(x => x.Id == above).Code} đã tách ra.");
            }
            (c.Code, c.Name, c.ParentId, c.IsActive) = (code, name, input.ParentId, input.IsActive);
            c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, id is null ? "cost_center.create" : "cost_center.update", "cost_center", c.Id.ToString(), new { before, after = new { c.Code, c.Name, c.ParentId, c.IsActive } }, c.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    internal static HashSet<Guid> Subtree(IReadOnlyCollection<CostCenter> all, Guid root)
    {
        var result = new HashSet<Guid> { root };
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var c in all) if (c.ParentId is { } p && result.Contains(p) && result.Add(c.Id)) grew = true;
        }
        return result;
    }

    /// <summary>Trung tâm được chọn phải của công ty này và đang dùng.</summary>
    internal static async Task RequireAsync(HakDbContext db, Guid companyId, Guid? id, string what)
    {
        if (id is null) return;
        var c = await db.CostCenters.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId) ?? throw new DomainException(ErrorCodes.NotFound, $"{what}: trung tâm chi phí không tồn tại.");
        if (!c.IsActive) throw new DomainException(ErrorCodes.ValidationFailed, $"{what}: trung tâm chi phí {c.Code} đã ngừng dùng.");
    }

    /// <summary>
    /// Bộ phận khai trên hồ sơ lương, kho, lệnh sản xuất, phiếu sửa chữa, dòng phiếu kho: phải thuộc công ty và đang dùng.
    /// <paramref name="inherited"/> (L2): bộ phận kế thừa từ chứng từ gốc chỉ cần thuộc công ty, đã ngừng dùng vẫn được.
    /// </summary>
    internal static async Task RequireActiveAsync(HakDbContext db, Guid companyId, IEnumerable<Guid?> ids, IReadOnlySet<Guid>? inherited = null)
    {
        var used = ids.OfType<Guid>().Distinct().ToList();
        if (used.Count == 0) return;
        var known = await db.CostCenters.AsNoTracking().Where(c => used.Contains(c.Id) && c.CompanyId == companyId).Select(c => new { c.Id, c.IsActive }).ToListAsync();
        if (known.Count != used.Count || known.Any(c => !c.IsActive && inherited?.Contains(c.Id) != true))
            throw new DomainException(ErrorCodes.ValidationFailed, "Bộ phận không tồn tại ở công ty này hoặc đã ngừng dùng.");
    }

    /// <param name="inherited">L2: bộ phận kế thừa từ chứng từ gốc của chứng từ hệ thống đang ghi; đã ngừng dùng vẫn ghi được (như dòng đảo).</param>
    internal static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors, IReadOnlySet<Guid>? inherited = null)
    {
        var used = v.Lines.Where(l => l.CostCenterId is not null).Select(l => l.CostCenterId!.Value).Distinct().ToList();
        if (used.Count == 0) return;
        var known = await db.CostCenters.AsNoTracking().Where(c => used.Contains(c.Id) && c.CompanyId == v.CompanyId).ToDictionaryAsync(c => c.Id);
        foreach (var l in v.Lines.Where(l => l.CostCenterId is not null))
        {
            if (!known.TryGetValue(l.CostCenterId!.Value, out var c)) errors.Add(new(ErrorCodes.NotFound, "Trung tâm chi phí không tồn tại ở công ty này.", l.LineNo));
            // Đảo phải ghi lại đúng dòng gốc, kể cả khi trung tâm đã ngừng dùng.
            else if (!c.IsActive && v.VoucherType != VoucherTypes.Reversal && inherited?.Contains(c.Id) != true) errors.Add(new(ErrorCodes.ValidationFailed, $"Trung tâm chi phí {c.Code} đã ngừng dùng.", l.LineNo));
        }
    }

    /// <summary>
    /// Kết quả theo trung tâm chi phí. Doanh thu, chi phí theo nhóm khai trên bước kết chuyển (<see cref="ResultGroup"/>); tài khoản kết quả chưa khai nhóm hiện ở cột Chưa phân loại, không tự suy từ dấu số dư.
    /// Mặc định cộng lên cấp trên theo cơ cấu lúc phát sinh; <paramref name="basis"/> = Current thì theo cơ cấu hiện tại, có ghi chú.
    /// </summary>
    public async Task<CostCenterPnl> PnlAsync(SessionContext ctx, DateOnly from, DateOnly to, Guid? costCenterId = null, CostCenterBasis basis = CostCenterBasis.History)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var notes = new List<string>();
        var (result, production, groups) = await ResultAccountsAsync(ctx.CompanyId, from, to, notes);
        if (result.Count == 0) notes.Add("Chưa có bộ quy tắc kết chuyển đang hiệu lực trong khoảng ngày này nên chưa biết tài khoản nào là doanh thu, chi phí. Khai ở Thiết lập → Hạch toán tự động.");
        var wanted = result.Concat(production).ToList();
        var sums = await ManagementLedger.SumsAsync(db, ctx.CompanyId, wanted, to, from);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && wanted.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var tree = await CostCenterStructure.LoadAsync(db, ctx.CompanyId, basis);
        string Section(Guid account) => production.Contains(account) ? "Production" : groups.TryGetValue(account, out var g) ? g is ResultGroup.Revenue or ResultGroup.Deduction or ResultGroup.OtherIncome ? "Revenue" : "Expense" : "Unclassified";
        decimal Amount(string section, decimal debit, decimal credit) => section == "Revenue" ? credit - debit : debit - credit;

        if (costCenterId is { } only && !tree.Contains(only)) throw new DomainException(ErrorCodes.NotFound, "Trung tâm chi phí không tồn tại.");
        // Từng dòng phát sinh (trung tâm, tài khoản, ngày) cộng vào chính trung tâm và mọi cấp trên của nó vào ngày đó.
        var lines = sums.Where(s => costCenterId is not { } root || s.CostCenterId is { } c && tree.IsUnder(c, root, s.PostingDate)).ToList();
        var details = lines.GroupBy(s => (s.CostCenterId, s.AccountId)).Select(g =>
        {
            var a = accounts[g.Key.AccountId];
            var section = Section(a.Id);
            return new CostCenterPnlDetail(g.Key.CostCenterId, a.Id, a.Code, a.Name, section, Amount(section, g.Sum(x => x.Debit), g.Sum(x => x.Credit)));
        }).Where(d => d.Amount != 0).OrderBy(d => d.AccountCode, StringComparer.Ordinal).ToList();

        var display = tree.TreeAt(to);
        if (costCenterId is { } top) { var family = Subtree(display, top); display = display.Where(c => family.Contains(c.Id)).ToList(); foreach (var c in display.Where(c => c.Id == top)) c.ParentId = null; }
        decimal Sum(IEnumerable<ManagementLedger.Sum> part, string section) => part.Where(x => Section(x.AccountId) == section).Sum(x => Amount(section, x.Debit, x.Credit));
        var rows = Tree(display).Select(c =>
        {
            var all = lines.Where(x => x.CostCenterId is { } id && tree.IsUnder(id, c.Id, x.PostingDate)).ToList();
            var own = lines.Where(x => x.CostCenterId == c.Id).ToList();
            var (revenue, expense) = (Sum(all, "Revenue"), Sum(all, "Expense"));
            return new CostCenterPnlRow(c.Id, c.Code, c.Name, c.Level, revenue, expense, revenue - expense, Sum(own, "Revenue"), Sum(own, "Expense"), Sum(all, "Production"), Sum(all, "Unclassified"));
        }).ToList();
        var loose = lines.Where(d => d.CostCenterId is null).ToList();
        if (loose.Count > 0)
        {
            var (r, e) = (Sum(loose, "Revenue"), Sum(loose, "Expense"));
            rows.Add(new(null, "", "Chưa gắn trung tâm chi phí", 0, r, e, r - e, r, e, Sum(loose, "Production"), Sum(loose, "Unclassified")));
        }
        var unclassified = Sum(lines, "Unclassified");
        if (details.Any(d => d.Section == "Unclassified"))
            notes.Add($"Có {unclassified.Vn()} (Nợ trừ Có) ở tài khoản kết quả chưa khai nhóm doanh thu hay chi phí: {string.Join(", ", details.Where(d => d.Section == "Unclassified").Select(d => d.AccountCode).Distinct())}. Số này chưa vào lãi, lỗ; khai nhóm cho bước kết chuyển ở Thiết lập → Hạch toán tự động.");
        if (details.Any(d => d.Section == "Production")) notes.Add("Chi phí sản xuất đang tập hợp (chuyển vào dở dang rồi giá thành) hiện ở cột riêng, chưa nằm trong chi phí và lãi, lỗ.");
        notes.AddRange(tree.Notes());
        var (totalRevenue, totalExpense) = (Sum(lines, "Revenue"), Sum(lines, "Expense"));
        return new(from, to, rows, totalRevenue, totalExpense, totalRevenue - totalExpense, details, notes, unclassified, basis.ToString());
    }

    /// <summary>
    /// Tài khoản kết quả là nguồn của các bước chuyển vào tài khoản xác định kết quả; tài khoản xác định kết quả là nguồn của bước chuyển sang lợi nhuận.
    /// Bước chuyển sang tài khoản dở dang cho ra nhóm chi phí sản xuất. Bước đánh giá lại tỷ giá (có hai tài khoản nhận) không làm tài khoản nguồn thành tài khoản kết quả.
    /// </summary>
    private async Task<(HashSet<Guid> Result, HashSet<Guid> Production, Dictionary<Guid, ResultGroup> Groups)> ResultAccountsAsync(Guid companyId, DateOnly from, DateOnly to, List<string> notes)
    {
        var sets = (await db.ClosingRuleSets.AsNoTracking().Include(r => r.Steps).Where(r => r.CompanyId == companyId && r.Status == RuleStatus.Active && r.EffectiveFrom <= to && (r.EffectiveTo == null || r.EffectiveTo >= from)).ToListAsync())
            .OrderByDescending(r => r.EffectiveFrom).ThenByDescending(r => r.Version).ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && a.IsPostable).Select(a => new { a.Id, a.Code }).ToListAsync();
        var wip = (await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == companyId).Select(o => o.WipAccountId).ToListAsync()).ToHashSet();
        var revaluation = (await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == "FX_REVALUATION").Select(m => m.AccountId).ToListAsync()).ToHashSet();
        var (result, production) = (new HashSet<Guid>(), new HashSet<Guid>());
        var groups = new Dictionary<Guid, ResultGroup>();
        var clash = new HashSet<string>();
        foreach (var set in sets)
        {
            var steps = set.Steps.Select(s => (Step: s, Sources: accounts.Where(a => s.SourcePrefixes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(p => a.Code.StartsWith(p, StringComparison.Ordinal))).Select(a => a.Id).ToHashSet())).ToList();
            foreach (var s in steps.Where(s => wip.Contains(s.Step.TargetAccountId))) production.UnionWith(s.Sources);
            foreach (var (step, src) in steps.Where(x => x.Step.ResultGroup is not null))
                foreach (var a in src)
                    if (!groups.TryAdd(a, step.ResultGroup!.Value) && groups[a] != step.ResultGroup) clash.Add(accounts.First(x => x.Id == a).Code);
            steps.RemoveAll(s => wip.Contains(s.Step.TargetAccountId) || s.Step.DebitTargetAccountId is not null);
            var sources = steps.SelectMany(s => s.Sources).ToHashSet();
            var targets = steps.Select(s => s.Step.TargetAccountId).ToHashSet();
            // Tài khoản xác định kết quả: vừa nhận từ bước khác vừa chuyển tiếp sang tài khoản lợi nhuận. Bộ quy tắc kết chuyển thẳng sang lợi nhuận thì không có tài khoản này.
            var clearing = steps.Where(s => !sources.Contains(s.Step.TargetAccountId)).SelectMany(s => s.Sources).Where(targets.Contains).ToHashSet();
            var queue = new Queue<Guid>(clearing.Concat(steps.Where(s => !sources.Contains(s.Step.TargetAccountId)).Select(s => s.Step.TargetAccountId)).Distinct());
            while (queue.Count > 0)
            {
                var target = queue.Dequeue();
                foreach (var a in steps.Where(s => s.Step.TargetAccountId == target).SelectMany(s => s.Sources))
                    if (!clearing.Contains(a) && !revaluation.Contains(a) && result.Add(a)) queue.Enqueue(a);
            }
        }
        production.ExceptWith(result);
        if (clash.Count > 0) notes.Add($"Tài khoản {string.Join(", ", clash.Order())} được khai hai nhóm khác nhau ở các bộ quy tắc cùng hiệu lực; lấy nhóm của bộ quy tắc mới nhất.");
        return (result, production, groups);
    }
}

/// <summary>Phát sinh theo tài khoản và trung tâm chi phí, không gồm số dư đầu kỳ, bút toán kết chuyển và bút toán đảo kết chuyển.</summary>
internal static class ManagementLedger
{
    internal sealed record Sum(Guid AccountId, Guid? CostCenterId, DateOnly PostingDate, decimal Debit, decimal Credit);

    /// <summary>Chứng từ chỉ chuyển số giữa các tài khoản cuối kỳ hoặc đưa số đầu kỳ, không phải doanh thu, chi phí phát sinh.</summary>
    internal static bool IsTransfer(string voucherType, string? source)
        => voucherType is VoucherTypes.Closing or VoucherTypes.OpeningBalance or VoucherTypes.RegimeConversion || source is { } s && s.StartsWith("HAK.CLOSING", StringComparison.Ordinal);

    /// <summary>Số chữ số lẻ của tiền hạch toán.</summary>
    internal static async Task<int> DecimalsAsync(HakDbContext db, Guid companyId)
        => await (from c in db.Companies join m in db.Currencies on c.FunctionalCurrency equals m.Code where c.Id == companyId select m.DecimalPlaces).FirstAsync();

    internal static async Task<List<Sum>> SumsAsync(HakDbContext db, Guid companyId, IReadOnlyCollection<Guid> accounts, DateOnly to, DateOnly? from = null)
    {
        var transfers = db.Vouchers.Where(v => v.CompanyId == companyId && (v.VoucherType == VoucherTypes.Closing || v.VoucherType == VoucherTypes.OpeningBalance || v.VoucherType == VoucherTypes.RegimeConversion
            || (v.SourceSystem != null && v.SourceSystem.StartsWith("HAK.CLOSING"))));
        var rows = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.Id
                          where l.CompanyId == companyId && accounts.Contains(l.AccountId) && l.PostingDate <= to && (@from == null || l.PostingDate >= @from)
                                && !transfers.Any(t => t.Id == v.Id || t.Id == v.ReversesVoucherId)
                          group l by new { l.AccountId, l.CostCenterId, l.PostingDate, l.Side } into g
                          select new { g.Key.AccountId, g.Key.CostCenterId, g.Key.PostingDate, g.Key.Side, Total = g.Sum(x => x.Amount) }).ToListAsync();
        return rows.GroupBy(r => (r.AccountId, r.CostCenterId, r.PostingDate)).Select(g => new Sum(g.Key.AccountId, g.Key.CostCenterId, g.Key.PostingDate,
            g.Where(x => x.Side == Side.Debit).Sum(x => x.Total), g.Where(x => x.Side == Side.Credit).Sum(x => x.Total))).ToList();
    }
}
