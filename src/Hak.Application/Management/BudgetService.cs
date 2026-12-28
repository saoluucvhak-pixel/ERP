using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Application.Tax;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Management;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Management;

public sealed record BudgetLineInput(Guid AccountId, decimal Amount, Guid? CostCenterId = null, int? PeriodNo = null, string? Note = null);
public sealed record BudgetInput(Guid FiscalYearId, string Name, IReadOnlyList<BudgetLineInput> Lines, string? Note = null);
/// <param name="WithinLine">Số dòng của hạn mức chứa trọn dòng này (trần con); trần con không cộng vào tổng.</param>
public sealed record BudgetLineView(Guid Id, int LineNo, Guid AccountId, string AccountCode, string AccountName, Guid? CostCenterId, string? CostCenterCode, string? CostCenterName, int? PeriodNo, decimal Amount, string? Note, int? WithinLine = null);
/// <param name="Total">Tổng các hạn mức ngoài cùng (không cộng trần con); trống khi có hai dòng giao nhau mà không lồng nhau, xem <paramref name="TotalNotes"/>.</param>
public sealed record BudgetView(Guid Id, Guid FiscalYearId, string FiscalYear, int Version, string Name, string? Note, string Status, decimal? Total, string CreatedBy, DateTime CreatedAt, string? ApprovedBy, DateTime? ApprovedAt, string? CloseReason, long RowVersion, IReadOnlyList<BudgetLineView> Lines, IReadOnlyList<string>? TotalNotes = null);

/// <summary><c>UsedPercent</c> trống khi ngân sách bằng 0; <c>Over</c> là phần vượt, <c>Remaining</c> là phần còn lại (cả hai không âm).</summary>
public sealed record BudgetActualRow(Guid AccountId, string AccountCode, string AccountName, Guid? CostCenterId, string? CostCenterCode, string? CostCenterName, int? PeriodNo, decimal Budget, decimal Actual, decimal? UsedPercent, decimal Over, decimal Remaining);
public sealed record BudgetComparison(Guid BudgetId, string Name, int Version, string FiscalYear, int ThroughPeriod, DateOnly Through, IReadOnlyList<BudgetActualRow> Rows);
public sealed record BudgetCheckLine(Guid AccountId, decimal Amount, Guid? CostCenterId = null);
public sealed record BudgetExcess(string AccountCode, string? CostCenterCode, int? PeriodNo, decimal Budget, decimal Before, decimal Added, decimal Over, string Message);

/// <summary>
/// Ngân sách chi phí theo năm: lập nháp, trình, duyệt (người khác người lập khi công ty bật duyệt hai người). Bản đã duyệt không sửa; đổi số thì lập phiên bản mới, duyệt bản mới thì bản cũ
/// chuyển sang Đã thay thế. Hạn mức của một tài khoản tính cả tài khoản con; hạn mức không chọn trung tâm tính cho mọi trung tâm.
/// </summary>
public sealed class BudgetService(HakDbContext db, AuditService audit, IClock clock)
{
    public async Task<IReadOnlyList<BudgetView>> ListAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var budgets = await db.Budgets.AsNoTracking().Include(b => b.Lines).Where(b => b.CompanyId == ctx.CompanyId).ToListAsync();
        var years = await db.FiscalYears.AsNoTracking().Where(f => f.CompanyId == ctx.CompanyId).ToDictionaryAsync(f => f.Id);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id);
        var centers = await db.CostCenters.AsNoTracking().Where(c => c.CompanyId == ctx.CompanyId).ToDictionaryAsync(c => c.Id);
        var people = budgets.SelectMany(b => new[] { b.CreatedBy, b.ApprovedBy ?? b.CreatedBy }).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return budgets.OrderByDescending(b => years[b.FiscalYearId].StartDate).ThenByDescending(b => b.Version).Select(b =>
        {
            var nest = Nesting(b.Lines.OrderBy(l => l.LineNo).ToList(), id => accounts[id].ParentId, id => centers[id].ParentId, l => Describe(l, accounts, centers));
            return new BudgetView(b.Id, b.FiscalYearId, Label(years[b.FiscalYearId]), b.Version, b.Name, b.Note, b.Status.ToString(),
                nest.Total, names.GetValueOrDefault(b.CreatedBy, ""), b.CreatedAt, b.ApprovedBy is { } who ? names.GetValueOrDefault(who) : null, b.ApprovedAt, b.CloseReason, b.RowVersion,
                b.Lines.OrderBy(l => l.LineNo).Select(l => new BudgetLineView(l.Id, l.LineNo, l.AccountId, accounts[l.AccountId].Code, accounts[l.AccountId].Name, l.CostCenterId,
                    l.CostCenterId is { } c ? centers[c].Code : null, l.CostCenterId is { } c2 ? centers[c2].Name : null, l.PeriodNo, l.Amount, l.Note, nest.Within.GetValueOrDefault(l.LineNo))).ToList(), nest.Notes);
        }).ToList();
    }

    private static string Describe(BudgetLine l, IReadOnlyDictionary<Guid, Domain.Catalog.Account> accounts, IReadOnlyDictionary<Guid, CostCenter> centers)
        => $"dòng {l.LineNo} ({accounts[l.AccountId].Code}{(l.CostCenterId is { } c ? $", {centers[c].Code}" : "")}, {(l.PeriodNo is { } p ? $"kỳ {p}" : "cả năm")})";

    internal sealed record BudgetNest(decimal? Total, IReadOnlyDictionary<int, int?> Within, IReadOnlyList<string> Notes);

    /// <summary>
    /// Quan hệ giữa các hạn mức của một bản ngân sách. Dòng B nằm trọn trong dòng A khi tài khoản của B là tài khoản của A hoặc tài khoản con,
    /// bộ phận của B thuộc bộ phận của A (A không chọn bộ phận thì chứa mọi bộ phận) và kỳ của B nằm trong kỳ của A (A cả năm thì chứa mọi kỳ).
    /// Trần con không cộng vào tổng. Hai dòng có phần chung mà không dòng nào chứa trọn dòng kia (kể cả hai dòng cùng phạm vi) thì không đưa ra số tổng.
    /// Bộ phận xét theo cơ cấu hiện tại, vì ngân sách là kế hoạch lập theo cơ cấu đang dùng.
    /// </summary>
    internal static BudgetNest Nesting(IReadOnlyList<BudgetLine> lines, Func<Guid, Guid?> accountParent, Func<Guid, Guid?> centerParent, Func<BudgetLine, string> describe)
    {
        static bool Under(Guid id, Guid root, Func<Guid, Guid?> parent)
        {
            for (Guid? cur = id; cur is { } c; cur = parent(c)) if (c == root) return true;
            return false;
        }
        bool Contains(BudgetLine a, BudgetLine b)
            => Under(b.AccountId, a.AccountId, accountParent)
               && (a.CostCenterId is not { } ac || b.CostCenterId is { } bc && Under(bc, ac, centerParent))
               && (a.PeriodNo is null || a.PeriodNo == b.PeriodNo);
        bool Meets(BudgetLine a, BudgetLine b)
            => (Under(a.AccountId, b.AccountId, accountParent) || Under(b.AccountId, a.AccountId, accountParent))
               && (a.CostCenterId is not { } ac || b.CostCenterId is not { } bc || Under(ac, bc, centerParent) || Under(bc, ac, centerParent))
               && (a.PeriodNo is null || b.PeriodNo is null || a.PeriodNo == b.PeriodNo);
        var within = new Dictionary<int, int?>();
        var notes = new List<string>();
        for (var i = 0; i < lines.Count; i++)
            for (var j = 0; j < lines.Count; j++)
            {
                if (i == j) continue;
                var (a, b) = (lines[i], lines[j]);
                var (ab, ba) = (Contains(a, b), Contains(b, a));
                if (ab && !ba) { if (!within.ContainsKey(b.LineNo)) within[b.LineNo] = a.LineNo; }
                else if (i < j && !ba && Meets(a, b) || i < j && ab && ba)
                    notes.Add(ab ? $"{describe(a)} và {describe(b)} cùng phạm vi; mỗi dòng vẫn là một hạn mức riêng, không cộng được tổng."
                                 : $"{describe(a)} và {describe(b)} có phần chung nhưng không dòng nào nằm trọn trong dòng kia; mỗi dòng vẫn là một hạn mức riêng, không cộng được tổng.");
            }
        var total = notes.Count > 0 ? (decimal?)null : lines.Where(l => !within.ContainsKey(l.LineNo)).Sum(l => l.Amount);
        if (total is not null && within.Count > 0) notes.Add($"Tổng chỉ cộng hạn mức ngoài cùng; {within.Count} dòng là trần con nằm trong dòng khác nên không cộng thêm.");
        return new(total, within, notes);
    }

    private static string Label(FiscalYear y) => y.StartDate.Year == y.EndDate.Year ? y.StartDate.Year.ToString() : $"{y.StartDate.Vn()} đến {y.EndDate.Vn()}";

    /// <summary>Lập phiên bản nháp mới (<paramref name="id"/> trống) hoặc sửa bản nháp.</summary>
    public async Task<Budget> SaveAsync(SessionContext ctx, Guid? id, BudgetInput input, long? expectedVersion = null)
    {
        ctx.RequireAny(Permissions.VoucherCreate, Permissions.ConfigManage);
        var name = TaxText.Required(input.Name, "tên ngân sách", 250);
        var note = TaxText.Optional(input.Note, 500);
        if (input.Lines.Count is 0 or > 5000) throw new DomainException(ErrorCodes.ValidationFailed, "Ngân sách phải có từ 1 đến 5000 dòng.");
        return await db.InTransactionAsync(async () =>
        {
            var year = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.Id == input.FiscalYearId && f.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, "Năm tài chính không tồn tại.");
            var periods = (await db.AccountingPeriods.AsNoTracking().Where(p => p.FiscalYearId == year.Id).Select(p => p.PeriodNo).ToListAsync()).ToHashSet();
            var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id);
            var centers = await db.CostCenters.AsNoTracking().Where(c => c.CompanyId == ctx.CompanyId).ToDictionaryAsync(c => c.Id);
            var keys = new HashSet<(Guid, Guid?, int?)>();
            var n = 0;
            foreach (var l in input.Lines)
            {
                n++;
                if (!accounts.TryGetValue(l.AccountId, out var account)) throw new DomainException(ErrorCodes.AccountNotFound, $"Dòng {n}: tài khoản không tồn tại.");
                if (l.Amount < 0 || !MoneyMath.HasAtMostDecimals(l.Amount, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: số tiền ngân sách không được âm.");
                if (l.CostCenterId is { } c && !centers.ContainsKey(c)) throw new DomainException(ErrorCodes.NotFound, $"Dòng {n}: trung tâm chi phí không tồn tại.");
                if (l.PeriodNo is { } p && !periods.Contains(p)) throw new DomainException(ErrorCodes.PeriodNotFound, $"Dòng {n}: năm này không có kỳ {p}.");
                if (!keys.Add((l.AccountId, l.CostCenterId, l.PeriodNo))) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng {n}: trùng tài khoản {account.Code}, trung tâm và kỳ với dòng trước.");
            }
            Budget b;
            if (id is null)
            {
                var last = await db.Budgets.Where(x => x.CompanyId == ctx.CompanyId && x.FiscalYearId == year.Id).MaxAsync(x => (int?)x.Version) ?? 0;
                b = new Budget { Id = Ids.New(), CompanyId = ctx.CompanyId, FiscalYearId = year.Id, Version = last + 1, CreatedAt = clock.UtcNow };
                db.Budgets.Add(b);
            }
            else
            {
                b = await LoadAsync(ctx, id.Value, expectedVersion);
                if (b.Status != BudgetStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ sửa được bản nháp; bản đã trình hoặc đã duyệt thì lập phiên bản mới.");
                if (b.FiscalYearId != year.Id) throw new DomainException(ErrorCodes.ValidationFailed, "Không đổi được năm của bản ngân sách; lập bản mới cho năm đó.");
                db.BudgetLines.RemoveRange(b.Lines);
            }
            (b.Name, b.Note, b.CreatedBy) = (name, note, ctx.UserId);   // người sửa thành người lập để duyệt hai người không bị lách
            b.RowVersion++;
            b.Lines = [];
            db.BudgetLines.AddRange(input.Lines.Select((l, i) => new BudgetLine { Id = Ids.New(), BudgetId = b.Id, CompanyId = ctx.CompanyId, LineNo = i + 1, AccountId = l.AccountId, CostCenterId = l.CostCenterId, PeriodNo = l.PeriodNo, Amount = l.Amount, Note = TaxText.Optional(l.Note, 500) }));
            await audit.AppendAsync(ctx.CompanyId, ctx, id is null ? "budget.create" : "budget.update", "budget", b.Id.ToString(), new { b.Version, b.Name, lines = input.Lines.Count, total = input.Lines.Sum(l => l.Amount) }, b.RowVersion);
            await db.SaveChangesAsync();
            return b;
        });
    }

    private async Task<Budget> LoadAsync(SessionContext ctx, Guid id, long? expectedVersion)
    {
        var b = await db.Budgets.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Bản ngân sách không tồn tại.");
        RowVersionCheck.Require(expectedVersion, b.RowVersion, $"Ngân sách {b.Name} phiên bản {b.Version}");
        return b;
    }

    public Task<Budget> SubmitAsync(SessionContext ctx, Guid id, long? expectedVersion = null) => MoveAsync(ctx, id, expectedVersion, "submit", b =>
    {
        ctx.RequireAny(Permissions.VoucherCreate, Permissions.ConfigManage);
        if (b.Status != BudgetStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ trình duyệt được bản nháp.");
        (b.Status, b.SubmittedAt, b.SubmittedBy) = (BudgetStatus.Submitted, clock.UtcNow, ctx.UserId);
        return Task.CompletedTask;
    });

    public Task<Budget> ReturnAsync(SessionContext ctx, Guid id, string reason, long? expectedVersion = null) => MoveAsync(ctx, id, expectedVersion, "return", b =>
    {
        ctx.Require(Permissions.VoucherApprove);
        if (b.Status != BudgetStatus.Submitted) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ trả lại được bản đang chờ duyệt.");
        b.CloseReason = Reason(reason);
        b.Status = BudgetStatus.Draft;
        return Task.CompletedTask;
    });

    public Task<Budget> ApproveAsync(SessionContext ctx, Guid id, long? expectedVersion = null) => MoveAsync(ctx, id, expectedVersion, "approve", async b =>
    {
        ctx.Require(Permissions.VoucherApprove);
        if (b.Status != BudgetStatus.Submitted) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ duyệt được bản đã trình.");
        if (await TaxText.DistinctAsync(db, ctx) && (b.CreatedBy == ctx.UserId || b.SubmittedBy == ctx.UserId)) throw new DomainException(ErrorCodes.SodViolation, "Người duyệt ngân sách không được trùng người lập hoặc người trình.");
        // Lưu bản cũ trước: mỗi năm chỉ có một bản hiệu lực, chỉ mục duy nhất của cơ sở dữ liệu cũng giữ điều này.
        foreach (var old in await db.Budgets.Where(x => x.CompanyId == ctx.CompanyId && x.FiscalYearId == b.FiscalYearId && x.Status == BudgetStatus.Approved).ToListAsync())
        {
            (old.Status, old.CloseReason) = (BudgetStatus.Superseded, $"Thay bằng phiên bản {b.Version}");
            old.RowVersion++;
        }
        await db.SaveChangesAsync();
        (b.Status, b.ApprovedAt, b.ApprovedBy, b.CloseReason) = (BudgetStatus.Approved, clock.UtcNow, ctx.UserId, null);
    });

    public Task<Budget> CancelAsync(SessionContext ctx, Guid id, string reason, long? expectedVersion = null) => MoveAsync(ctx, id, expectedVersion, "cancel", b =>
    {
        // Bản đã duyệt đang kiểm soát chi phí: bỏ nó là việc của người duyệt.
        if (b.Status == BudgetStatus.Approved) ctx.Require(Permissions.VoucherApprove); else ctx.RequireAny(Permissions.VoucherCreate, Permissions.ConfigManage);
        if (b.Status is BudgetStatus.Cancelled or BudgetStatus.Superseded) throw new DomainException(ErrorCodes.InvalidStateTransition, "Bản này không còn hiệu lực.");
        (b.Status, b.CloseReason) = (BudgetStatus.Cancelled, Reason(reason));
        return Task.CompletedTask;
    });

    private static string Reason(string? reason) => string.IsNullOrWhiteSpace(reason) ? throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do.") : TaxText.Required(reason, "lý do", 500);

    private async Task<Budget> MoveAsync(SessionContext ctx, Guid id, long? expectedVersion, string action, Func<Budget, Task> apply)
        => await db.InTransactionAsync(async () =>
        {
            var b = await LoadAsync(ctx, id, expectedVersion);
            var from = b.Status;
            await apply(b);
            b.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, $"budget.{action}", "budget", b.Id.ToString(), new { b.Version, from, to = b.Status, b.CloseReason }, b.RowVersion);
            await db.SaveChangesAsync();
            return b;
        });

    public async Task<BudgetControl> ControlAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.ConfigManage);
        return await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.BudgetControl).FirstAsync();
    }

    public async Task SetControlAsync(SessionContext ctx, BudgetControl control)
    {
        ctx.Require(Permissions.ConfigManage);
        if (!Enum.IsDefined(control)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn cách xử lý khi vượt ngân sách.");
        await db.InTransactionAsync(async () =>
        {
            var c = await db.Companies.FirstAsync(x => x.Id == ctx.CompanyId);
            var before = c.BudgetControl;
            c.BudgetControl = control;
            await audit.AppendAsync(ctx.CompanyId, ctx, "company.budget_control", "company", c.Id.ToString(), new { before, after = control });
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Thực hiện so với ngân sách đến hết kỳ <paramref name="throughPeriod"/>. Không chỉ định bản thì lấy bản đang hiệu lực của năm.</summary>
    public async Task<BudgetComparison?> CompareAsync(SessionContext ctx, Guid fiscalYearId, int? throughPeriod = null, Guid? budgetId = null, Guid? costCenterId = null)
    {
        ctx.Require(Permissions.ReportView);
        var year = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fiscalYearId && f.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, "Năm tài chính không tồn tại.");
        var b = await db.Budgets.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.CompanyId == ctx.CompanyId && x.FiscalYearId == year.Id && (budgetId == null ? x.Status == BudgetStatus.Approved : x.Id == budgetId));
        if (b is null) return budgetId is null ? null : throw new DomainException(ErrorCodes.NotFound, "Bản ngân sách không tồn tại.");
        var periods = await db.AccountingPeriods.AsNoTracking().Where(p => p.FiscalYearId == year.Id).OrderBy(p => p.PeriodNo).ToListAsync();
        var last = throughPeriod is { } t ? periods.FirstOrDefault(p => p.PeriodNo == t) ?? throw new DomainException(ErrorCodes.PeriodNotFound, $"Năm này không có kỳ {t}.") : periods[^1];
        var scope = await ScopeAsync(db, ctx.CompanyId);
        var wanted = costCenterId is { } only ? scope.Centers.Any(c => c.Id == only) ? CostCenterService.Subtree(scope.Structure.TreeAt(last.EndDate), only) : throw new DomainException(ErrorCodes.NotFound, "Trung tâm chi phí không tồn tại.") : null;
        var lines = b.Lines.Where(l => (l.PeriodNo is null || l.PeriodNo <= last.PeriodNo) && (wanted is null || l.CostCenterId is { } c && wanted.Contains(c))).ToList();
        var sums = await ManagementLedger.SumsAsync(db, ctx.CompanyId, lines.SelectMany(l => scope.Family(l.AccountId)).Distinct().ToList(), last.EndDate, year.StartDate);
        var rows = lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var p = l.PeriodNo is { } no ? periods.First(x => x.PeriodNo == no) : null;
            var actual = scope.Actual(sums, l, p?.StartDate ?? year.StartDate, p?.EndDate ?? last.EndDate);
            var (a, c) = (scope.Accounts[l.AccountId], l.CostCenterId is { } cid ? scope.Centers.First(x => x.Id == cid) : null);
            return new BudgetActualRow(a.Id, a.Code, a.Name, c?.Id, c?.Code, c?.Name, l.PeriodNo, l.Amount, actual, l.Amount == 0 ? null : MoneyMath.Round(actual / l.Amount * 100, 2), Math.Max(0, actual - l.Amount), Math.Max(0, l.Amount - actual));
        }).ToList();
        return new(b.Id, b.Name, b.Version, Label(year), last.PeriodNo, last.EndDate, rows);
    }

    /// <summary>Tài khoản, cây trung tâm theo thời gian: hạn mức của một trung tâm tính số của các trung tâm thuộc nó vào ngày phát sinh, như báo cáo kết quả theo bộ phận.</summary>
    private sealed record Scope(Dictionary<Guid, Domain.Catalog.Account> Accounts, List<CostCenter> Centers, ILookup<Guid?, Guid> Children, CostCenterStructure Structure)
    {
        private readonly Dictionary<Guid, HashSet<Guid>> families = [];

        public HashSet<Guid> Family(Guid root)
        {
            if (families.TryGetValue(root, out var known)) return known;
            var result = new HashSet<Guid>();
            var queue = new Queue<Guid>([root]);
            while (queue.Count > 0) { var id = queue.Dequeue(); if (result.Add(id)) foreach (var c in Children[id]) queue.Enqueue(c); }
            return families[root] = result;
        }

        public bool Covers(BudgetLine l, Guid account, Guid? center, DateOnly date)
        {
            if (!Family(l.AccountId).Contains(account)) return false;
            if (l.CostCenterId is not { } root) return true;
            return center is { } c && Structure.IsUnder(c, root, date);
        }

        public decimal Actual(IEnumerable<ManagementLedger.Sum> sums, BudgetLine l, DateOnly from, DateOnly to)
            => sums.Where(s => s.PostingDate >= from && s.PostingDate <= to && Covers(l, s.AccountId, s.CostCenterId, s.PostingDate)).Sum(s => s.Debit - s.Credit);
    }

    private static async Task<Scope> ScopeAsync(HakDbContext db, Guid companyId)
    {
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).ToListAsync();
        var structure = await CostCenterStructure.LoadAsync(db, companyId);
        return new(accounts.ToDictionary(a => a.Id), structure.Centers.ToList(), accounts.ToLookup(a => a.ParentId, a => a.Id), structure);
    }

    /// <summary>Kiểm tra trước các khoản sắp ghi (form chứng từ, hóa đơn gọi khi đang nhập); chỉ trả lời, không ghi gì.</summary>
    public async Task<IReadOnlyList<BudgetExcess>> CheckAsync(SessionContext ctx, DateOnly date, IReadOnlyList<BudgetCheckLine> lines)
    {
        ctx.RequireAny(Permissions.VoucherCreate, Permissions.InvoiceDocument, Permissions.ReportView, Permissions.CashDocument, Permissions.BankDocument);
        return await ExcessAsync(db, ctx.CompanyId, date, lines);
    }

    /// <summary>
    /// Số vượt của từng hạn mức mà các dòng này chạm tới: phát sinh đã ghi sổ cộng phần sắp ghi, so với hạn mức. Hạn mức cả năm tính theo phát sinh cả năm, hạn mức kỳ tính theo kỳ chứa ngày hạch toán.
    /// Dòng làm giảm chi phí không bao giờ bị báo.
    /// </summary>
    private static async Task<List<BudgetExcess>> ExcessAsync(HakDbContext db, Guid companyId, DateOnly date, IReadOnlyList<BudgetCheckLine> lines)
    {
        var budget = await (from b in db.Budgets.AsNoTracking().Include(x => x.Lines) join f in db.FiscalYears on b.FiscalYearId equals f.Id
                            where b.CompanyId == companyId && b.Status == BudgetStatus.Approved && f.StartDate <= date && f.EndDate >= date select b).FirstOrDefaultAsync();
        if (budget is null) return [];
        var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == companyId && p.StartDate <= date && p.EndDate >= date);
        if (period is null) return [];
        var scope = await ScopeAsync(db, companyId);
        var touched = budget.Lines.Where(l => l.PeriodNo is null || l.PeriodNo == period.PeriodNo).Select(l => (Line: l, Added: lines.Where(x => scope.Covers(l, x.AccountId, x.CostCenterId, date)).Sum(x => x.Amount))).Where(x => x.Added > 0).ToList();
        if (touched.Count == 0) return [];
        var year = await db.FiscalYears.AsNoTracking().FirstAsync(f => f.Id == budget.FiscalYearId);
        var sums = await ManagementLedger.SumsAsync(db, companyId, touched.SelectMany(x => scope.Family(x.Line.AccountId)).Distinct().ToList(), year.EndDate, year.StartDate);
        var result = new List<BudgetExcess>();
        foreach (var (l, added) in touched)
        {
            var before = l.PeriodNo is null ? scope.Actual(sums, l, year.StartDate, year.EndDate) : scope.Actual(sums, l, period.StartDate, period.EndDate);
            var over = before + added - l.Amount;
            if (over <= 0) continue;
            var (account, center) = (scope.Accounts[l.AccountId], l.CostCenterId is { } c ? scope.Centers.First(x => x.Id == c) : null);
            var where = $"tài khoản {account.Code}{(center is null ? "" : $", trung tâm {center.Code}")} {(l.PeriodNo is { } no ? $"kỳ {no}" : "cả năm")}";
            result.Add(new(account.Code, center?.Code, l.PeriodNo, l.Amount, before, added, over, $"Vượt ngân sách {where}: ngân sách {l.Amount.Vn()}, đã ghi {before.Vn()}, thêm {added.Vn()}, vượt {over.Vn()}."));
        }
        return result;
    }

    /// <summary>AccountingEngine gọi ở mọi bước kiểm tra chứng từ. Bút toán chuyển số cuối kỳ, đảo, khấu hao, tính giá và phân bổ định kỳ không bị kiểm vì chi phí đó đã quyết định từ trước.</summary>
    internal static async Task CheckVoucherAsync(HakDbContext db, Voucher v, Company company, List<ValidationError> errors)
    {
        if (company.BudgetControl == BudgetControl.Off || v.SourceSystem == DeferredScheduleService.Source || ManagementLedger.IsTransfer(v.VoucherType, v.SourceSystem)
            || v.VoucherType is VoucherTypes.Reversal or VoucherTypes.Depreciation or VoucherTypes.InventoryCosting or VoucherTypes.Allocation) return;
        if (!await db.Budgets.AnyAsync(b => b.CompanyId == v.CompanyId && b.Status == BudgetStatus.Approved)) return;
        var block = company.BudgetControl == BudgetControl.Block;
        foreach (var x in await ExcessAsync(db, v.CompanyId, v.PostingDate, v.Lines.Select(l => new BudgetCheckLine(l.AccountId, (int)l.Side * l.Amount, l.CostCenterId)).ToList()))
            errors.Add(new(block ? ErrorCodes.BudgetExceeded : ErrorCodes.BudgetExceededWarning, block ? x.Message : "Cảnh báo: " + char.ToLowerInvariant(x.Message[0]) + x.Message[1..]));
    }
}
