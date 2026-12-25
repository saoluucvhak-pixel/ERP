using Hak.Application.Common;
using System.Text.Json;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Hak.Application.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

/// <summary>Một báo cáo trong bộ cần chốt, kèm mã kết quả (<see cref="ReportService.ResultHash"/>) của lần xem gần nhất. <paramref name="OwnCompare"/>: mẫu dùng kỳ so sánh riêng (để trống = không có số so sánh) thay cho kỳ chung của bộ.</summary>
public sealed record PackageItem(Guid DefinitionId, string ExpectedHash, DateOnly? CompareFrom = null, DateOnly? CompareTo = null, bool OwnCompare = false);

/// <summary>Lựa chọn khi chốt bộ. <paramref name="Type"/> null: suy từ mã mẫu. <paramref name="ExpectedNarrativesHash"/>: mã của phần lời đang xem; khác lúc chốt thì từ chối.</summary>
public sealed record PackageOptions(StatementPackageType? Type = null, bool ToTaxOffice = false, string? ExpectedNarrativesHash = null);

/// <summary>Kỳ so sánh gợi ý của một mẫu; null kèm lý do khi phần mềm không có số để so.</summary>
public sealed record PlannedForm(Guid DefinitionId, string Code, DateOnly? CompareFrom, DateOnly? CompareTo, string Reason);
public sealed record PackageTypeOption(StatementPackageType Type, string Name, IReadOnlyList<string> Forms);
/// <summary>Một mục lời thuyết minh đi cùng bộ, đúng phiên bản.</summary>
public sealed record PackageNarrative(Guid Id, string Section, string Title, string Content, string? ResponsiblePerson, string? SourceReference, string? RelatedLines, int Version, string Status);
public sealed record PackagePlan(string Regime, StatementPackageType Type, bool Official, IReadOnlyList<PackageTypeOption> Types, IReadOnlyList<PlannedForm> Items,
    IReadOnlyList<string> Blocking, IReadOnlyList<string> Gaps, IReadOnlyList<string> Hints, IReadOnlyList<PackageNarrative> Narratives, string NarrativesHash);
public sealed record ReportPackageInfo(Guid Id, string PackageType, string TypeName, bool ToTaxOffice, string Regime, DateOnly FromDate, DateOnly ToDate, IReadOnlyList<string> Gaps,
    IReadOnlyList<PackageNarrative> Narratives, bool NarrativesIntact, bool NarrativesChanged, string Note, DateTime CreatedAt, string CreatedBy, PackageIssue? Issue = null);

public sealed record ReportAccount(Guid Id, string Code, string Name);

/// <summary>Bộ báo cáo: chọn loại bộ, xét thành phần, kỳ so sánh riêng từng mẫu, phần lời thuyết minh, chốt trong một giao dịch (V13.3 BC04, BC06, mục 15.1 và 15.4).</summary>
public sealed partial class ReportService
{
    private const string Management = "Management";

    /// <summary>Xem trước một bộ: thành phần, điểm còn thiếu, kỳ so sánh gợi ý và phần lời sẽ đi cùng. Không lưu gì.</summary>
    public async Task<PackagePlan> PlanPackageAsync(SessionContext ctx, IReadOnlyCollection<Guid> definitionIds, DateOnly from, DateOnly to, StatementPackageType? type, bool toTaxOffice)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Đến ngày phải sau từ ngày.");
        var defs = await db.ReportDefinitions.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && definitionIds.Contains(d.Id)).Select(d => new PackageForm(d.Id, d.Code, d.Status == ReportDefinitionStatus.Verified)).ToListAsync();
        if (defs.Count != definitionIds.Distinct().Count()) throw new DomainException(ErrorCodes.NotFound, "Có mẫu báo cáo không tồn tại.");
        var regime = await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, to);
        var chosen = type ?? regime.Statements?.Detect(defs.Select(d => d.Code).ToList()) ?? StatementPackageType.Annual;
        var items = new List<PlannedForm>();
        foreach (var d in defs.OrderBy(d => d.Code, StringComparer.Ordinal))
        {
            var (period, reason) = await ComparisonAsync(ctx.CompanyId, regime.YearStart, regime.Statements?.FormOf(chosen, d.Code), d.Code, from, to);
            items.Add(new PlannedForm(d.Id, d.Code, period?.From, period?.To, reason));
        }
        var narratives = await NarrativesAsync(ctx.CompanyId, from, to);
        var official = defs.Any(d => StatementSet.SuffixOf(d.Code) is not null);
        var review = await ReviewPackageAsync(ctx.CompanyId, regime, defs, from, to, chosen, toTaxOffice, items.Where(i => i.CompareTo is null && NeedsComparison(regime.Statements?.FormOf(chosen, i.Code))).Select(i => i.Code).ToList(), narratives);
        var types = regime.Statements is { } set ? Enum.GetValues<StatementPackageType>().Where(t => set.FormsOf(t).Count > 0).Select(t => new PackageTypeOption(t, StatementSet.NameOf(t), set.FormsOf(t).Select(f => f.Prefix).ToList())).ToList() : [];
        return new PackagePlan(regime.Code, chosen, official, types, items, review.Blocking, review.Gaps, review.Hints, narratives, HashOf(narratives));
    }

    /// <summary>
    /// Chốt nhiều báo cáo cùng lúc: tính và lưu trong MỘT giao dịch nên mọi báo cáo trong bộ, kể cả phần lời thuyết minh, lấy cùng một mốc sổ. Một báo cáo lỗi hoặc không đạt quy tắc kiểm tra thì không chốt báo cáo nào.
    /// Bộ còn thiếu mẫu vẫn lưu được làm bản nội bộ, kèm danh sách điểm thiếu; lẫn mẫu, hai phương pháp B03 hoặc kỳ vắt qua ngày chuyển chế độ thì từ chối.
    /// </summary>
    /// <param name="items">Mẫu và mã kết quả người chốt đang xem; sổ đã đổi sau khi xem thì mẫu đó khác mã và cả bộ không chốt.</param>
    public async Task<IReadOnlyList<ReportSnapshot>> SnapshotPackageAsync(SessionContext ctx, IReadOnlyList<PackageItem> items, DateOnly from, DateOnly to, DateOnly? compareFrom, DateOnly? compareTo, string note, PackageOptions? options = null)
    {
        ctx.Require(Permissions.PeriodLock);
        var definitionIds = items.Select(i => i.DefinitionId).ToList();
        if (definitionIds.Count < 2 || definitionIds.Distinct().Count() != definitionIds.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn từ hai mẫu báo cáo khác nhau để chốt thành bộ.");
        if (items.Any(i => string.IsNullOrWhiteSpace(i.ExpectedHash))) throw new DomainException(ErrorCodes.ValidationFailed, "Chạy và xem từng báo cáo trong bộ trước khi chốt (thiếu mã kết quả đang xem).");
        options ??= new PackageOptions();
        var package = Ids.New();
        return await db.InTransactionAsync(async () =>
        {
            var defs = await db.ReportDefinitions.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && definitionIds.Contains(d.Id)).Select(d => new PackageForm(d.Id, d.Code, d.Status == ReportDefinitionStatus.Verified)).ToListAsync();
            if (defs.GroupBy(d => d.Code).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new DomainException(ErrorCodes.ValidationFailed, $"Bộ báo cáo có hai phiên bản của mẫu {twice.Key}; chỉ chọn một.");
            var regime = await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, to);
            var type = options.Type ?? regime.Statements?.Detect(defs.Select(d => d.Code).ToList()) ?? StatementPackageType.Annual;
            var compares = items.ToDictionary(i => i.DefinitionId, i => i.OwnCompare ? (From: i.CompareFrom, To: i.CompareTo) : (From: compareFrom, To: compareTo));
            var narratives = await NarrativesAsync(ctx.CompanyId, from, to);
            var narrativesHash = HashOf(narratives);
            if (options.ExpectedNarrativesHash is { } seen && !string.Equals(seen, narrativesHash, StringComparison.OrdinalIgnoreCase))
                throw new DomainException(ErrorCodes.ConcurrencyConflict, "Phần lời thuyết minh đã khác bản đang xem (có người vừa sửa hoặc duyệt). Xem lại trọn bộ rồi mới chốt.");
            var review = await ReviewPackageAsync(ctx.CompanyId, regime, defs, from, to, type, options.ToTaxOffice,
                defs.Where(d => compares.TryGetValue(d.Id, out var c) && c.To is null && NeedsComparison(regime.Statements?.FormOf(type, d.Code))).Select(d => d.Code).ToList(), narratives);
            if (review.Blocking.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, string.Join(" ", review.Blocking));
            var official = defs.Any(d => StatementSet.SuffixOf(d.Code) is not null);
            if (official && type == StatementPackageType.NotGoingConcern && string.IsNullOrWhiteSpace(note))
                throw new DomainException(ErrorCodes.ReasonRequired, "Bộ không đáp ứng hoạt động liên tục: ghi cơ sở xác định ở ô Ghi chú của bộ (văn bản, ngày, người quyết định).");
            var list = new List<ReportSnapshot>();
            foreach (var i in items)
            {
                var (cf, ct) = compares[i.DefinitionId];
                try { list.Add(await SnapshotAsync(ctx, i.DefinitionId, from, to, cf, ct, note, i.ExpectedHash, package)); }
                catch (DomainException e) { throw new DomainException(e.Code, $"{defs.FirstOrDefault(d => d.Id == i.DefinitionId)?.Code ?? "Mẫu"}: {e.Message}"); }
            }
            var saved = new ReportPackage
            {
                Id = package, CompanyId = ctx.CompanyId, PackageType = official ? type.ToString() : Management, ToTaxOffice = options.ToTaxOffice, Regime = regime.Code, FromDate = from, ToDate = to,
                NarrativesJson = JsonSerializer.Serialize(narratives, Json), NarrativesSha256 = narrativesHash, GapsJson = JsonSerializer.Serialize(review.Gaps, Json), Note = note?.Trim() ?? "", CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            db.ReportPackages.Add(saved);
            await audit.AppendAsync(ctx.CompanyId, ctx, "report.package", "report_package", saved.Id.ToString(),
                new { saved.PackageType, saved.ToTaxOffice, from, to, forms = defs.Select(d => d.Code), narratives = narratives.Count, saved.NarrativesSha256, gaps = review.Gaps });
            await db.SaveChangesAsync();
            return list;
        });
    }

    /// <summary>Các bộ đã chốt, kèm phần lời đúng phiên bản lúc chốt. <c>NarrativesChanged</c>: phần lời của kỳ đã được sửa hoặc duyệt lại sau khi chốt; bản trong bộ giữ nguyên.</summary>
    public async Task<IReadOnlyList<ReportPackageInfo>> PackagesAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var rows = await (from p in db.ReportPackages.AsNoTracking() join u in db.Users on p.CreatedBy equals u.Id where p.CompanyId == ctx.CompanyId orderby p.CreatedAt descending select new { p, u.FullName }).ToListAsync();
        var now = new Dictionary<(DateOnly, DateOnly), string>();
        foreach (var key in rows.Select(r => (r.p.FromDate, r.p.ToDate)).Distinct()) now[key] = HashOf(await NarrativesAsync(ctx.CompanyId, key.FromDate, key.ToDate));
        var issues = await IssuesAsync(ctx.CompanyId);
        return rows.Select(r =>
        {
            var narratives = JsonSerializer.Deserialize<List<PackageNarrative>>(r.p.NarrativesJson, Json)!;
            return new ReportPackageInfo(r.p.Id, r.p.PackageType, Enum.TryParse<StatementPackageType>(r.p.PackageType, out var t) ? StatementSet.NameOf(t) : "Bộ báo cáo quản trị", r.p.ToTaxOffice, r.p.Regime, r.p.FromDate, r.p.ToDate,
                JsonSerializer.Deserialize<List<string>>(r.p.GapsJson, Json)!, narratives, Hash(r.p.NarrativesJson) == r.p.NarrativesSha256, now[(r.p.FromDate, r.p.ToDate)] != r.p.NarrativesSha256, r.p.Note, r.p.CreatedAt, r.FullName, issues.GetValueOrDefault(r.p.Id));
        }).ToList();
    }

    /// <summary>Tài khoản theo đúng số hiệu in trên báo cáo tại một ngày, để mở Sổ chi tiết từ chi tiết chỉ tiêu (chuyển chế độ có thể đã đổi số hiệu của cùng tài khoản).</summary>
    public async Task<IReadOnlyList<ReportAccount>> AccountsAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        return (await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, asOf)).Select(x => new ReportAccount(x.Key, x.Value.Code, x.Value.Name)).OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
    }

    private sealed record PackageForm(Guid Id, string Code, bool Verified);

    private static string HashOf(IReadOnlyList<PackageNarrative> narratives) => Hash(JsonSerializer.Serialize(narratives, Json));

    /// <summary>Phần lời của đúng kỳ: mỗi mục lấy bản đã duyệt; mục chưa duyệt lần nào thì lấy bản nháp và ghi rõ là nháp.</summary>
    private async Task<IReadOnlyList<PackageNarrative>> NarrativesAsync(Guid companyId, DateOnly from, DateOnly to)
    {
        var rows = await db.ReportNarratives.AsNoTracking().Where(n => n.CompanyId == companyId && n.FromDate == from && n.ToDate == to && n.Status != ReportNarrativeStatus.Superseded).ToListAsync();
        return rows.GroupBy(n => n.Section).Select(g => g.OrderByDescending(n => n.Status == ReportNarrativeStatus.Approved).ThenByDescending(n => n.Version).First())
            .OrderBy(n => ReportNarrativeService.SortKey(n.Section), StringComparer.Ordinal)
            .Select(n => new PackageNarrative(n.Id, n.Section, n.Title, n.Content, n.ResponsiblePerson, n.SourceReference, n.RelatedLines, n.Version, n.Status.ToString())).ToList();
    }

    private static bool NeedsComparison(StatementForm? form) => form is { Kind: not StatementKind.TrialBalance };

    /// <summary>
    /// Kỳ so sánh theo bản chất của mẫu: số thời điểm (B01, thuyết minh số dư) so cuối niên độ trước; số phát sinh (B02, B03, thuyết minh kết quả) so cùng kỳ năm trước.
    /// Niên độ trước chưa có trong phần mềm thì để trống, không lấy 0 làm số năm trước.
    /// </summary>
    private async Task<((DateOnly From, DateOnly To)? Period, string Reason)> ComparisonAsync(Guid companyId, DateOnly? yearStart, StatementForm? form, string code, DateOnly from, DateOnly to)
    {
        if (form is { Kind: StatementKind.TrialBalance }) return (null, "Mẫu không có cột so sánh.");
        var years = await db.FiscalYears.AsNoTracking().Where(f => f.CompanyId == companyId).Select(f => new { f.StartDate, f.EndDate }).ToListAsync();
        var position = form?.Kind == StatementKind.Position || form?.Kind == StatementKind.Notes && code.Contains("-V", StringComparison.OrdinalIgnoreCase) && !code.Contains("-VI", StringComparison.OrdinalIgnoreCase);
        if (position)
        {
            var before = yearStart is { } ys ? years.FirstOrDefault(y => y.EndDate == ys.AddDays(-1)) : null;
            return before is null ? (null, "Niên độ trước chưa có trong phần mềm nên chưa có số đầu năm để so.") : ((before.StartDate, before.EndDate), "So với số cuối niên độ trước.");
        }
        var last = FinancialAnalysisService.LastYear(from, to);
        return years.Any(y => y.StartDate <= last.From && y.EndDate >= last.From) && years.Any(y => y.StartDate <= last.To && y.EndDate >= last.To)
            ? (last, "So với cùng kỳ năm trước.") : (null, "Cùng kỳ năm trước chưa có trong phần mềm nên chưa có số để so.");
    }

    /// <summary><c>Points</c> là phần của <c>Gaps</c> chỉ cần giải trình khi phát hành (bảng thuyết minh không áp dụng, chưa có số năm trước); các điểm thiếu còn lại chặn phát hành.</summary>
    private async Task<(IReadOnlyList<string> Blocking, IReadOnlyList<string> Gaps, IReadOnlyList<string> Hints, IReadOnlyList<string> Points)> ReviewPackageAsync(Guid companyId, Regime.RegimeInfo regime, IReadOnlyList<PackageForm> defs, DateOnly from, DateOnly to,
        StatementPackageType type, bool toTaxOffice, IReadOnlyList<string> withoutComparison, IReadOnlyList<PackageNarrative> narratives)
    {
        var codes = defs.Select(d => d.Code).ToList();
        if (codes.All(c => StatementSet.SuffixOf(c) is null)) return ([], [], [], []);   // chỉ mẫu quản trị do công ty tự soạn: không có bộ pháp định để đối chiếu
        if (regime.Statements is not { } set) return ([$"Phần mềm chưa có bộ mẫu báo cáo tài chính của chế độ {regime.Code}."], [], [], []);
        var (blocking, missing, hints) = set.CheckPackage(codes, type, toTaxOffice);
        var stop = blocking.ToList(); var gaps = missing.Select(m => $"Thiếu mẫu {m}.").ToList(); var points = new List<string>();
        void Point(string text) { gaps.Add(text); points.Add(text); }
        if (await RegimeCrossingAsync(companyId, from, to) is { } crossing) stop.Add(crossing);

        // Một bảng con của B09 chưa phải bản thuyết minh: liệt kê bảng còn lại của bộ mẫu đi kèm để người lập chọn hoặc giải thích không áp dụng.
        foreach (var notes in set.FormsOf(type).Where(f => f.Kind == StatementKind.Notes && codes.Any(c => StatementSet.Belongs(c, f))))
            if (ReportLibraryService.CodesFor(regime.Code).Where(c => StatementSet.Belongs(c, notes) && !codes.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList() is { Count: > 0 } tables)
                Point($"Thuyết minh chưa chọn bảng {string.Join(", ", tables)}. Không áp dụng thì ghi rõ trong phần lời.");
        if (narratives.Count == 0) gaps.Add("Chưa có phần lời thuyết minh cho đúng kỳ này.");
        else if (narratives.Where(n => n.Status != nameof(ReportNarrativeStatus.Approved)).Select(n => n.Section).ToList() is { Count: > 0 } drafts) gaps.Add($"Phần lời chưa duyệt: {string.Join(", ", drafts)}.");
        if (defs.Where(d => !d.Verified).Select(d => d.Code).ToList() is { Count: > 0 } unverified) gaps.Add($"Mẫu chưa xác minh: {string.Join(", ", unverified)}.");
        if (withoutComparison.Count > 0) Point($"Chưa có số so sánh: {string.Join(", ", withoutComparison)}.");
        var year = await db.FiscalYears.AsNoTracking().Where(f => f.CompanyId == companyId && f.StartDate <= to && f.EndDate >= to).Select(f => new { f.StartDate, f.EndDate }).FirstOrDefaultAsync();
        if (year is null) gaps.Add($"Chưa mở niên độ chứa ngày {to.Vn()}.");
        else if (type is StatementPackageType.InterimFull or StatementPackageType.InterimCondensed)
        {
            if (from < year.StartDate) gaps.Add($"Kỳ báo cáo bắt đầu trước niên độ ({year.StartDate.Vn()}).");
            else if (from == year.StartDate && to == year.EndDate) gaps.Add("Kỳ là trọn niên độ: dùng bộ báo cáo năm, không dùng bộ giữa niên độ.");
        }
        else if (type == StatementPackageType.Annual && (from != year.StartDate || to != year.EndDate)) gaps.Add($"Kỳ không phải trọn niên độ {year.StartDate.Vn()} – {year.EndDate.Vn()}" + (set.InterimFull.Count > 0 ? "; lập giữa niên độ thì chọn bộ giữa niên độ." : "."));
        if (!await PeriodsLockedAsync(companyId, from, to)) gaps.Add("Kỳ kế toán chưa khóa hết.");
        return (stop, gaps, hints, points);
    }

    /// <summary>Kỳ vắt qua ngày chuyển chế độ: xem phân tích thì được, chốt mẫu báo cáo tài chính thì không.</summary>
    private async Task<string?> RegimeCrossingAsync(Guid companyId, DateOnly from, DateOnly to)
        => await db.RegimeChanges.AsNoTracking().Where(c => c.CompanyId == companyId && c.Kind == Domain.Regime.RegimeChangeKind.Conversion && c.Status == Domain.Regime.RegimeChangeStatus.Applied && c.EffectiveDate > from && c.EffectiveDate <= to)
            .OrderBy(c => c.EffectiveDate).Select(c => (DateOnly?)c.EffectiveDate).FirstOrDefaultAsync() is { } at
            ? $"Kỳ {from.Vn()} – {to.Vn()} vắt qua ngày chuyển chế độ {at.Vn()}: lập riêng báo cáo đến {at.AddDays(-1).Vn()} và báo cáo từ {at.Vn()}." : null;
}
