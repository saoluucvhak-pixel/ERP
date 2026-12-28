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

public sealed record CostCenterInput(string Code, string Name, Guid? ParentId = null, bool IsActive = true);
public sealed record CostCenterView(Guid Id, string Code, string Name, Guid? ParentId, bool IsActive, int Level, long RowVersion);

/// <summary>Kết quả của một trung tâm: <c>Own…</c> là số ghi thẳng vào trung tâm, các cột còn lại gồm cả trung tâm con. <c>Id</c> trống là phần chưa gắn trung tâm.</summary>
public sealed record CostCenterPnlRow(Guid? Id, string Code, string Name, int Level, decimal Revenue, decimal Expense, decimal Profit, decimal OwnRevenue, decimal OwnExpense, decimal ProductionCost);
/// <summary>Chi tiết theo tài khoản; <c>Section</c> là Revenue (doanh thu, thu nhập, khoản giảm trừ ghi số âm), Expense hoặc Production (chi phí sản xuất đang tập hợp, chưa vào kết quả).</summary>
public sealed record CostCenterPnlDetail(Guid? CostCenterId, Guid AccountId, string AccountCode, string AccountName, string Section, decimal Amount);
public sealed record CostCenterPnl(DateOnly From, DateOnly To, IReadOnlyList<CostCenterPnlRow> Rows, decimal Revenue, decimal Expense, decimal Profit, IReadOnlyList<CostCenterPnlDetail> Details, IReadOnlyList<string> Notes);

/// <summary>
/// Danh mục trung tâm chi phí và báo cáo kết quả theo trung tâm. Tài khoản doanh thu, chi phí lấy từ bộ quy tắc kết chuyển đang hiệu lực của công ty, không suy từ số hiệu.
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

    internal static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors)
    {
        var used = v.Lines.Where(l => l.CostCenterId is not null).Select(l => l.CostCenterId!.Value).Distinct().ToList();
        if (used.Count == 0) return;
        var known = await db.CostCenters.AsNoTracking().Where(c => used.Contains(c.Id) && c.CompanyId == v.CompanyId).ToDictionaryAsync(c => c.Id);
        foreach (var l in v.Lines.Where(l => l.CostCenterId is not null))
        {
            if (!known.TryGetValue(l.CostCenterId!.Value, out var c)) errors.Add(new(ErrorCodes.NotFound, "Trung tâm chi phí không tồn tại ở công ty này.", l.LineNo));
            // Đảo phải ghi lại đúng dòng gốc, kể cả khi trung tâm đã ngừng dùng.
            else if (!c.IsActive && v.VoucherType != VoucherTypes.Reversal) errors.Add(new(ErrorCodes.ValidationFailed, $"Trung tâm chi phí {c.Code} đã ngừng dùng.", l.LineNo));
        }
    }

    public async Task<CostCenterPnl> PnlAsync(SessionContext ctx, DateOnly from, DateOnly to, Guid? costCenterId = null)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var notes = new List<string>();
        var (result, production) = await ResultAccountsAsync(ctx.CompanyId, from, to);
        if (result.Count == 0) notes.Add("Chưa có bộ quy tắc kết chuyển đang hiệu lực trong khoảng ngày này nên chưa biết tài khoản nào là doanh thu, chi phí. Khai ở Thiết lập → Hạch toán tự động.");
        var wanted = result.Concat(production).ToList();
        var sums = await ManagementLedger.SumsAsync(db, ctx.CompanyId, wanted, to);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && wanted.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var centers = await db.CostCenters.AsNoTracking().Where(c => c.CompanyId == ctx.CompanyId).ToListAsync();
        var deductions = (await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && (m.RoleCode == "SALES_RETURNS" || m.RoleCode == "SALES_DISCOUNT" || m.RoleCode == "SALES_TRADE_DISCOUNT")).Select(m => m.AccountId).ToListAsync()).ToHashSet();
        // Doanh thu hay chi phí: theo chiều phát sinh lũy kế của cả công ty, nên một khoản ghi ngược trong kỳ ngắn không đổi nhóm của tài khoản.
        var creditNature = sums.GroupBy(s => s.AccountId).Where(g => deductions.Contains(g.Key) || g.Sum(s => s.Credit - s.Debit) > 0).Select(g => g.Key).ToHashSet();
        var details = sums.Where(s => s.PostingDate >= from).GroupBy(s => (s.CostCenterId, s.AccountId)).Select(g =>
        {
            var a = accounts[g.Key.AccountId];
            var (debit, credit) = (g.Sum(s => s.Debit), g.Sum(s => s.Credit));
            var section = production.Contains(a.Id) ? "Production" : creditNature.Contains(a.Id) ? "Revenue" : "Expense";
            return new CostCenterPnlDetail(g.Key.CostCenterId, a.Id, a.Code, a.Name, section, section == "Revenue" ? credit - debit : debit - credit);
        }).Where(d => d.Amount != 0).OrderBy(d => d.AccountCode, StringComparer.Ordinal).ToList();

        if (costCenterId is { } only)
        {
            if (centers.All(c => c.Id != only)) throw new DomainException(ErrorCodes.NotFound, "Trung tâm chi phí không tồn tại.");
            var family = Subtree(centers, only);
            details = details.Where(d => d.CostCenterId is { } id && family.Contains(id)).ToList();
            centers = centers.Where(c => family.Contains(c.Id)).ToList();
            foreach (var c in centers.Where(c => c.Id == only)) c.ParentId = null;
        }
        decimal Total(IEnumerable<CostCenterPnlDetail> d, string section) => d.Where(x => x.Section == section).Sum(x => x.Amount);
        var rows = Tree(centers).Select(c =>
        {
            var family = Subtree(centers, c.Id);
            var (all, own) = (details.Where(d => d.CostCenterId is { } id && family.Contains(id)).ToList(), details.Where(d => d.CostCenterId == c.Id).ToList());
            var (revenue, expense) = (Total(all, "Revenue"), Total(all, "Expense"));
            return new CostCenterPnlRow(c.Id, c.Code, c.Name, c.Level, revenue, expense, revenue - expense, Total(own, "Revenue"), Total(own, "Expense"), Total(all, "Production"));
        }).ToList();
        var loose = details.Where(d => d.CostCenterId is null).ToList();
        if (loose.Count > 0)
        {
            var (r, e) = (Total(loose, "Revenue"), Total(loose, "Expense"));
            rows.Add(new(null, "", "Chưa gắn trung tâm chi phí", 0, r, e, r - e, r, e, Total(loose, "Production")));
        }
        if (Total(details, "Production") != 0) notes.Add("Chi phí sản xuất đang tập hợp (chuyển vào dở dang rồi giá thành) hiện ở cột riêng, chưa nằm trong chi phí và lãi, lỗ.");
        var (totalRevenue, totalExpense) = (Total(details, "Revenue"), Total(details, "Expense"));
        return new(from, to, rows, totalRevenue, totalExpense, totalRevenue - totalExpense, details, notes);
    }

    /// <summary>
    /// Tài khoản kết quả là nguồn của các bước chuyển vào tài khoản xác định kết quả; tài khoản xác định kết quả là nguồn của bước chuyển sang lợi nhuận.
    /// Bước chuyển sang tài khoản dở dang cho ra nhóm chi phí sản xuất. Bước đánh giá lại tỷ giá (có hai tài khoản nhận) không làm tài khoản nguồn thành tài khoản kết quả.
    /// </summary>
    private async Task<(HashSet<Guid> Result, HashSet<Guid> Production)> ResultAccountsAsync(Guid companyId, DateOnly from, DateOnly to)
    {
        var sets = await db.ClosingRuleSets.AsNoTracking().Include(r => r.Steps).Where(r => r.CompanyId == companyId && r.Status == RuleStatus.Active && r.EffectiveFrom <= to && (r.EffectiveTo == null || r.EffectiveTo >= from)).ToListAsync();
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && a.IsPostable).Select(a => new { a.Id, a.Code }).ToListAsync();
        var wip = (await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == companyId).Select(o => o.WipAccountId).ToListAsync()).ToHashSet();
        var revaluation = (await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == "FX_REVALUATION").Select(m => m.AccountId).ToListAsync()).ToHashSet();
        var (result, production) = (new HashSet<Guid>(), new HashSet<Guid>());
        foreach (var set in sets)
        {
            var steps = set.Steps.Select(s => (Step: s, Sources: accounts.Where(a => s.SourcePrefixes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(p => a.Code.StartsWith(p, StringComparison.Ordinal))).Select(a => a.Id).ToHashSet())).ToList();
            foreach (var s in steps.Where(s => wip.Contains(s.Step.TargetAccountId))) production.UnionWith(s.Sources);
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
        return (result, production);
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
