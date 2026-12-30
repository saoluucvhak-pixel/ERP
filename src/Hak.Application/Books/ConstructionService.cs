using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Application.Tax;
using Hak.Data;
using Hak.Domain.Books;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Books;

public sealed record ConstructionProjectInput(string Code, string Name, string? WorkItem = null, DateOnly? StartedOn = null, DateOnly? CompletedOn = null, decimal? Budget = null, long RowVersion = 0);
/// <summary>Remaining: chi phí đã tập hợp trừ phần đã bàn giao theo từng nội dung. HandedOverUnsplit: phần bàn giao phân loại tay, không ghi thuộc nội dung nào nên chỉ trừ được khỏi tổng.</summary>
public sealed record ConstructionProjectView(Guid Id, string Code, string Name, string? WorkItem, DateOnly? StartedOn, DateOnly? CompletedOn, decimal? Budget, long RowVersion, decimal Spent, decimal HandedOver,
    ConstructionSum Remaining, decimal HandedOverUnsplit);
public sealed record ConstructionPart(Guid ProjectId, ConstructionCostKind Kind, decimal Amount);
/// <summary>Một dòng sổ cái của tài khoản xây dựng cơ bản dở dang. Follows: chứng từ đảo tự theo phân loại của chứng từ gốc, không phân loại riêng.</summary>
public sealed record ConstructionLine(Guid JournalLineId, Guid VoucherId, string VoucherNumber, DateOnly PostingDate, string AccountCode, string CounterAccounts, string? Description, bool Credit, decimal Amount, bool Opening, bool Follows, IReadOnlyList<ConstructionPart> Parts);

/// <summary>Số theo cột của mẫu; Handover đứng riêng vì không phải chi phí phát sinh.</summary>
public sealed record ConstructionSum(decimal Building, decimal ToInstall, decimal Ready, decimal Tools, decimal Other)
{
    public decimal Total => Building + ToInstall + Ready + Tools + Other;
}
public sealed record ConstructionBookRow(DateOnly PostingDate, DateOnly DocumentDate, string VoucherNumber, Guid VoucherId, string? Description, string CounterAccounts, ConstructionSum Cost, decimal HandedOver);
/// <summary>S52. Cost là chi phí phát sinh (giảm chi phí là số âm); dư = chi phí lũy kế trừ giá trị đã bàn giao, quyết toán. Unassigned: số dòng của tài khoản này chưa phân loại tính đến ngày cuối.</summary>
public sealed record ConstructionBook(ConstructionProjectView Project, DateOnly From, DateOnly To, ConstructionSum OpeningCost, decimal OpeningHandedOver, IReadOnlyList<ConstructionBookRow> Rows, ConstructionSum Period, decimal PeriodHandedOver,
    DateOnly QuarterStart, ConstructionSum Quarter, ConstructionSum Year, ConstructionSum SinceStart, decimal SinceStartHandedOver, int Unassigned);

/// <summary>Công trình và phân loại chi phí xây dựng cơ bản dở dang để lập sổ S52. Không tạo và không đổi bút toán.</summary>
public sealed class ConstructionService(HakDbContext db, AuditService audit, IClock clock)
{
    internal sealed record Classified(BookLine Line, string Counters, bool Opening, bool Follows, IReadOnlyList<ConstructionCost> Parts);

    private static void Require(SessionContext ctx) => ctx.RequireAny(Permissions.VoucherCreate, Permissions.ConfigManage);

    public async Task<IReadOnlyList<ConstructionProjectView>> ProjectsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var projects = await db.ConstructionProjects.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToListAsync();
        if (projects.Count == 0) return [];
        var lines = await LinesAsync(ctx, DateOnly.MaxValue);
        var handed = await ConstructionHandoverService.PostedPartsAsync(db, ctx.CompanyId, DateOnly.MaxValue);
        return projects.OrderBy(p => p.Code, StringComparer.Ordinal).Select(p => View(p, lines, handed)).ToList();
    }

    private static ConstructionProjectView View(ConstructionProject p, IEnumerable<Classified> lines, ILookup<Guid, ConstructionHandoverLine> handedOver)
    {
        var (cost, handed) = Sum(lines, p.Id);
        decimal Of(ConstructionCostKind k) => handedOver[p.Id].Where(l => l.Kind == k).Sum(l => l.Amount);
        var remaining = new ConstructionSum(cost.Building - Of(ConstructionCostKind.Building), cost.ToInstall - Of(ConstructionCostKind.EquipmentToInstall), cost.Ready - Of(ConstructionCostKind.EquipmentReady),
            cost.Tools - Of(ConstructionCostKind.Tools), cost.Other - Of(ConstructionCostKind.Other));
        return new ConstructionProjectView(p.Id, p.Code, p.Name, p.WorkItem, p.StartedOn, p.CompletedOn, p.Budget, p.RowVersion, cost.Total, handed, remaining, remaining.Total - (cost.Total - handed));
    }

    public async Task<Guid> SaveProjectAsync(SessionContext ctx, Guid? id, ConstructionProjectInput input)
    {
        Require(ctx);
        var (code, name, item) = (TaxText.Required(input.Code, "mã công trình", 50), TaxText.Required(input.Name, "tên dự án, công trình", 200), TaxText.Optional(input.WorkItem, 200));
        if (input.CompletedOn < input.StartedOn) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày hoàn thành không được trước ngày khởi công.");
        if (input.Budget < 0) throw new DomainException(ErrorCodes.ValidationFailed, "Tổng dự toán không được âm.");
        return await db.InTransactionAsync(async () =>
        {
            if (await db.ConstructionProjects.AnyAsync(p => p.CompanyId == ctx.CompanyId && p.Code == code && p.Id != (id ?? Guid.Empty))) throw new DomainException(ErrorCodes.ValidationFailed, $"Mã công trình {code} đã có.");
            ConstructionProject p;
            if (id is { } known)
            {
                p = await db.ConstructionProjects.FirstOrDefaultAsync(x => x.Id == known && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Công trình không tồn tại.");
                TaxText.Version(p.RowVersion, input.RowVersion);
                p.RowVersion++;
            }
            else db.ConstructionProjects.Add(p = new ConstructionProject { Id = Ids.New(), CompanyId = ctx.CompanyId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
            (p.Code, p.Name, p.WorkItem, p.StartedOn, p.CompletedOn, p.Budget) = (code, name, item, input.StartedOn, input.CompletedOn, input.Budget);
            await audit.AppendAsync(ctx.CompanyId, ctx, id is null ? "construction.create" : "construction.update", "construction_project", p.Id.ToString(), new { code, name, item, input.StartedOn, input.CompletedOn, input.Budget });
            await db.SaveChangesAsync();
            return p.Id;
        });
    }

    public async Task DeleteProjectAsync(SessionContext ctx, Guid id, long rowVersion)
    {
        Require(ctx);
        await db.InTransactionAsync(async () =>
        {
            var p = await db.ConstructionProjects.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Công trình không tồn tại.");
            TaxText.Version(p.RowVersion, rowVersion);
            if (await db.ConstructionCosts.AnyAsync(c => c.ProjectId == id)) throw new DomainException(ErrorCodes.ValidationFailed, "Công trình đã có chi phí được phân loại, không xóa được. Bỏ phân loại các dòng đó trước.");
            if (await db.ConstructionHandovers.AnyAsync(h => h.ProjectId == id) || await db.PayrollSheetLines.AnyAsync(l => l.ConstructionProjectId == id) || await db.EmployeeCompensations.AnyAsync(c => c.ConstructionProjectId == id) || await db.InternalPayrollLines.AnyAsync(l => l.ConstructionProjectId == id) || await db.LoanContracts.AnyAsync(l => l.ConstructionProjectId == id))
                throw new DomainException(ErrorCodes.ValidationFailed, "Công trình đã có biên bản bàn giao, khế ước vay vốn hóa hoặc đang dùng ở phân hệ lương, không xóa được.");
            db.ConstructionProjects.Remove(p);
            await audit.AppendAsync(ctx.CompanyId, ctx, "construction.delete", "construction_project", id.ToString(), new { p.Code, p.Name });
            await db.SaveChangesAsync();
            return true;
        });
    }

    /// <summary>Mọi dòng của tài khoản 241 đến ngày, kèm phân loại đang có hiệu lực.</summary>
    private Task<List<Classified>> LinesAsync(SessionContext ctx, DateOnly to) => ReadLinesAsync(db, clock, ctx.CompanyId, to);

    /// <summary>Các tài khoản xây dựng cơ bản dở dang (241 và tài khoản con) tại một ngày.</summary>
    internal static async Task<HashSet<Guid>> FamilyAsync(HakDbContext db, IClock clock, Guid companyId, DateOnly at)
        => (await RegimeResolver.LabelsAsync(db, companyId, at == DateOnly.MaxValue ? DateOnly.FromDateTime(clock.UtcNow) : at)).Where(l => l.Value.Code.StartsWith("241", StringComparison.Ordinal)).Select(l => l.Key).ToHashSet();

    internal static async Task<List<Classified>> ReadLinesAsync(HakDbContext db, IClock clock, Guid companyId, DateOnly to)
    {
        var labels = await RegimeResolver.LabelsAsync(db, companyId, to == DateOnly.MaxValue ? DateOnly.FromDateTime(clock.UtcNow) : to);
        var family = (await FamilyAsync(db, clock, companyId, to)).ToList();
        if (family.Count == 0) return [];
        var entries = await BookEntries.ReadAsync(db, db.JournalLines.Where(l => l.CompanyId == companyId && l.PostingDate <= to && db.JournalLines.Any(x => x.JournalEntryId == l.JournalEntryId && family.Contains(x.AccountId))));
        var parts = (await db.ConstructionCosts.AsNoTracking().Where(c => c.CompanyId == companyId).ToListAsync()).ToLookup(c => c.JournalLineId);
        var openingReversals = (await OpeningEntries.ReversalIdsAsync(db, companyId)).ToHashSet();
        var byVoucher = entries.SelectMany(e => e).ToLookup(l => (l.VoucherId, l.LineNo));
        var result = new List<Classified>();
        foreach (var entry in entries)
            foreach (var l in entry.Where(l => family.Contains(l.AccountId)))
            {
                var original = l.ReversesVoucherId is { } r ? byVoucher[(r, l.LineNo)].FirstOrDefault() : null;
                result.Add(new Classified(l, BookEntries.CounterText(l, entry, labels), l.VoucherType is VoucherTypes.OpeningBalance or VoucherTypes.RegimeConversion || openingReversals.Contains(l.EntryId), original is not null, parts[original?.Id ?? l.Id].ToList()));
            }
        return result;
    }

    /// <summary>Các dòng tài khoản 241 ghi trong khoảng ngày để phân loại.</summary>
    public async Task<IReadOnlyList<ConstructionLine>> CostLinesAsync(SessionContext ctx, DateOnly from, DateOnly to, bool onlyOpen)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        return (await LinesAsync(ctx, to)).Where(l => l.Line.PostingDate >= from && (!onlyOpen || l.Parts.Count == 0)).Select(l => new ConstructionLine(l.Line.Id, l.Line.VoucherId, l.Line.Number, l.Line.PostingDate, labels[l.Line.AccountId].Code, l.Counters, l.Line.Description,
            l.Line.Side == Side.Credit, l.Line.Amount, l.Opening, l.Follows, l.Parts.Select(p => new ConstructionPart(p.ProjectId, p.Kind, p.Amount)).ToList())).ToList();
    }

    /// <summary>Phân loại lại toàn bộ một dòng: các phần phải cộng đúng bằng số tiền của dòng; danh sách rỗng là bỏ phân loại.</summary>
    public async Task ClassifyAsync(SessionContext ctx, Guid journalLineId, IReadOnlyList<ConstructionPart> parts)
    {
        Require(ctx);
        if (parts.Count > 50) throw new DomainException(ErrorCodes.ValidationFailed, "Một dòng chia tối đa 50 phần.");
        await db.InTransactionAsync(async () =>
        {
            var l = (await LinesAsync(ctx, DateOnly.MaxValue)).FirstOrDefault(x => x.Line.Id == journalLineId) ?? throw new DomainException(ErrorCodes.NotFound, "Không có dòng này trên tài khoản xây dựng cơ bản dở dang.");
            if (l.Follows) throw new DomainException(ErrorCodes.ValidationFailed, "Chứng từ đảo theo phân loại của chứng từ gốc; sửa ở chứng từ gốc.");
            if (await db.Vouchers.AnyAsync(v => v.Id == l.Line.VoucherId && v.SourceSystem == ConstructionHandoverService.Source)) throw new DomainException(ErrorCodes.ValidationFailed, "Dòng này do biên bản bàn giao ghi, phân loại theo biên bản. Lập sai thì hủy bàn giao rồi lập lại.");
            if (await db.Vouchers.AnyAsync(v => v.Id == l.Line.VoucherId && v.SourceSystem == Loans.LoanService.LoanSource)) throw new DomainException(ErrorCodes.ValidationFailed, "Dòng này do trích lãi vay vốn hóa tự động ghi vào công trình; hủy lần trích lãi nếu cần sửa.");
            if (parts.Any(p => p.Amount <= 0 || !MoneyMath.HasAtMostDecimals(p.Amount, MoneyMath.StorageScale))) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền từng phần phải lớn hơn 0.");
            if (parts.Any(p => !Enum.IsDefined(p.Kind))) throw new DomainException(ErrorCodes.ValidationFailed, "Nội dung chi phí không hợp lệ.");
            if (parts.Any(p => p.Kind == ConstructionCostKind.Handover) && l.Line.Side == Side.Debit) throw new DomainException(ErrorCodes.ValidationFailed, "Bàn giao, quyết toán chỉ dùng cho dòng ghi Có.");
            if (parts.Count > 0 && parts.Sum(p => p.Amount) != l.Line.Amount) throw new DomainException(ErrorCodes.ValidationFailed, $"Tổng các phần {parts.Sum(p => p.Amount).Vn()} khác số tiền của dòng {l.Line.Amount.Vn()}.");
            if (parts.GroupBy(p => (p.ProjectId, p.Kind)).Any(g => g.Count() > 1)) throw new DomainException(ErrorCodes.ValidationFailed, "Một công trình và nội dung chi phí chỉ ghi một lần cho mỗi dòng.");
            var ids = parts.Select(p => p.ProjectId).Distinct().ToList();
            if (await db.ConstructionProjects.CountAsync(p => p.CompanyId == ctx.CompanyId && ids.Contains(p.Id)) != ids.Count) throw new DomainException(ErrorCodes.NotFound, "Công trình không tồn tại.");
            db.ConstructionCosts.RemoveRange(await db.ConstructionCosts.Where(c => c.JournalLineId == journalLineId).ToListAsync());
            db.ConstructionCosts.AddRange(parts.Select(p => new ConstructionCost { Id = Ids.New(), CompanyId = ctx.CompanyId, JournalLineId = journalLineId, ProjectId = p.ProjectId, Kind = p.Kind, Amount = p.Amount, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId }));
            await audit.AppendAsync(ctx.CompanyId, ctx, "construction.classify", "journal_line", journalLineId.ToString(), new { l.Line.Number, l.Line.Amount, before = l.Parts.Select(p => new { p.ProjectId, p.Kind, p.Amount }), after = parts });
            await db.SaveChangesAsync();
            foreach (var project in l.Parts.Select(p => p.ProjectId).Concat(ids).Distinct()) await ConstructionHandoverService.RequireCoveredAsync(db, clock, ctx.CompanyId, project);
            return true;
        });
    }

    /// <summary>Chứng từ lương ghi sổ: phần chi phí của ban quản lý dự án vào thẳng công trình của từng người, nội dung "chi khác". Chỉ áp dụng khi tài khoản đã khai thuộc nhóm xây dựng cơ bản dở dang.</summary>
    internal static async Task OnPayrollPostedAsync(HakDbContext db, IClock clock, Voucher v, Domain.Ledger.JournalEntry entry, Guid userId)
    {
        if (v.ReversesVoucherId is not null || await db.PayrollSheets.AsNoTracking().Include(s => s.Lines).FirstOrDefaultAsync(s => s.VoucherId == v.Id) is not { } sheet) return;
        var parts = Payroll.PayrollService.ConstructionParts(sheet.Lines);
        if (parts.Count == 0) return;
        var family = await FamilyAsync(db, clock, v.CompanyId, v.PostingDate);
        foreach (var (line, part) in entry.Lines.OrderBy(l => l.LineNo).Zip(parts))
        {
            if (!family.Contains(line.AccountId)) continue;
            if (line.Side != Side.Debit || line.Amount != part.Amount) throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ lương {v.Number} khác bảng lương ở phần chi phí công trình.");
            db.ConstructionCosts.Add(new ConstructionCost { Id = Ids.New(), CompanyId = v.CompanyId, JournalLineId = line.Id, ProjectId = part.ProjectId, Kind = ConstructionCostKind.Other, Amount = part.Amount, CreatedAt = clock.UtcNow, CreatedBy = userId });
        }
    }

    private static (ConstructionSum Cost, decimal HandedOver) Sum(IEnumerable<Classified> lines, Guid projectId)
    {
        var parts = lines.SelectMany(l => l.Parts.Where(p => p.ProjectId == projectId).Select(p => (p.Kind, Amount: l.Line.Side == Side.Debit ? p.Amount : -p.Amount))).ToLookup(p => p.Kind, p => p.Amount);
        decimal Of(ConstructionCostKind k) => parts[k].Sum();
        return (new ConstructionSum(Of(ConstructionCostKind.Building), Of(ConstructionCostKind.EquipmentToInstall), Of(ConstructionCostKind.EquipmentReady), Of(ConstructionCostKind.Tools), Of(ConstructionCostKind.Other)), -Of(ConstructionCostKind.Handover));
    }

    public async Task<ConstructionBook> BookAsync(SessionContext ctx, Guid projectId, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var year = await LedgerQueryService.BookYearAsync(db, ctx, from, to);
        var project = await db.ConstructionProjects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId && p.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Công trình không tồn tại.");
        var all = await LinesAsync(ctx, to);
        var mine = all.Where(l => l.Parts.Any(p => p.ProjectId == projectId)).ToList();
        bool IsOpening(Classified l) => l.Opening || l.Line.PostingDate < from;
        var opening = Sum(mine.Where(IsOpening), projectId);
        var current = mine.Where(l => !IsOpening(l)).ToList();
        var period = Sum(current, projectId);
        var quarter = year.StartDate;
        while (quarter.AddMonths(3) <= to) quarter = quarter.AddMonths(3);
        ConstructionSum Since(DateOnly day) => Sum(mine.Where(l => !l.Opening && l.Line.PostingDate >= day), projectId).Cost;
        var everything = Sum(mine, projectId);
        var rows = current.Select(l => { var (cost, handed) = Sum([l], projectId); return new ConstructionBookRow(l.Line.PostingDate, l.Line.DocumentDate, l.Line.Number, l.Line.VoucherId, l.Line.Description, l.Counters, cost, handed); }).ToList();
        return new ConstructionBook(View(project, mine, await ConstructionHandoverService.PostedPartsAsync(db, ctx.CompanyId, to)), from, to, opening.Cost, opening.HandedOver, rows, period.Cost, period.HandedOver, quarter, Since(quarter), Since(year.StartDate), everything.Cost, everything.HandedOver, all.Count(l => l.Parts.Count == 0));
    }
}
