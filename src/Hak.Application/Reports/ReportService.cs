using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

public sealed record ReportLineInput(string Code, string Name, string? Formula = null, int Indent = 0, bool Bold = false, string? Note = null);
public sealed record ReportCheckInput(string Rule, string Message);

/// <summary>Template as exchanged in JSON files and edited on screen.</summary>
public sealed record ReportDefinitionInput(string Code, string Name, string Category, string? LegalReference,
    IReadOnlyList<ReportLineInput> Lines, IReadOnlyList<ReportCheckInput>? Checks = null, IReadOnlyList<string>? Columns = null);

public sealed record ReportDefinitionInfo(Guid Id, string Code, int Version, string Name, string Category, string? LegalReference, string Status,
    string? VerificationNote, DateTime? VerifiedAt, int LineCount, int Snapshots, DateTime CreatedAt);

public sealed record ReportRunLine(int LineNo, string Code, string Name, int Indent, bool Bold, string? Note,
    decimal? Value, decimal? CompareValue, IReadOnlyList<Contribution> Contributions, string? Error,
    IReadOnlyList<decimal?>? Values = null, IReadOnlyList<decimal?>? CompareValues = null);

public sealed record ReportRunCheck(string Rule, string Message, decimal Left, decimal Right, bool Passed, string? Error,
    decimal? CompareLeft, decimal? CompareRight, bool? ComparePassed);

/// <param name="Area"><c>Header</c>, <c>Columns</c>, <c>Line</c> hoặc <c>Check</c>.</param>
/// <param name="Index">Vị trí dòng chỉ tiêu hoặc quy tắc trong danh sách đã gửi lên, đếm từ 0.</param>
public sealed record ReportProblem(string Area, int? Index, string? Code, string Message);
/// <summary>Kết quả kiểm tra một mẫu chưa lưu. <see cref="Run"/> chỉ có khi mẫu không còn lỗi công thức và người dùng có chọn kỳ.</summary>
public sealed record ReportTrial(bool Valid, IReadOnlyList<ReportProblem> Problems, ReportRun? Run);

/// <summary>Result of running a template. <see cref="Verified"/> false = print "CHƯA XÁC MINH" on every page.</summary>
public record ReportRun(Guid DefinitionId, string Code, int Version, string Name, string? LegalReference, bool Verified, string CompanyName,
    DateOnly FromDate, DateOnly ToDate, DateOnly? CompareFrom, DateOnly? CompareTo,
    IReadOnlyList<ReportRunLine> Lines, IReadOnlyList<ReportRunCheck> Checks, IReadOnlyList<string>? Columns = null, string? Regime = null, IReadOnlyList<string>? RegimeNotes = null)
{
    public bool HasErrors => Lines.Any(l => l.Error is not null) || Checks.Any(c => c.Error is not null);
    public bool ChecksPassed => Checks.All(c => c.Passed && c.ComparePassed != false);
}

public sealed record ReportSnapshotInfo(Guid Id, string DefinitionCode, int DefinitionVersion, bool DefinitionVerified, DateOnly FromDate, DateOnly ToDate,
    DateOnly? CompareFrom, DateOnly? CompareTo, string Sha256, string Note, DateTime CreatedAt, string CreatedBy,
    bool PeriodsLocked, Guid? PackageId, bool BooksChanged);

/// <summary>
/// Report Engine (docs/05 §1). Templates are company data: drafted (catalog.manage), verified by a second person
/// (period.lock, maker-checker), then frozen. Running reads posted journal lines only. A snapshot stores the exact result
/// (JSON + SHA-256) when figures are finalised; it can be re-displayed and its hash re-checked at any time.
/// </summary>
public sealed partial class ReportService(HakDbContext db, AuditService audit, IClock clock)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    // ---------------- Templates ----------------

    public async Task<IReadOnlyList<ReportDefinitionInfo>> ListAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var defs = await db.ReportDefinitions.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId)
            .Select(d => new { d.Id, d.Code, d.Version, d.Name, d.Category, d.LegalReference, d.Status, d.VerificationNote, d.VerifiedAt, Lines = d.Lines.Count, d.CreatedAt })
            .ToListAsync();
        var snaps = await db.ReportSnapshots.Where(s => s.CompanyId == ctx.CompanyId).GroupBy(s => s.DefinitionId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        return defs.OrderBy(d => d.Code, StringComparer.Ordinal).ThenByDescending(d => d.Version)
            .Select(d => new ReportDefinitionInfo(d.Id, d.Code, d.Version, d.Name, d.Category, d.LegalReference, d.Status.ToString(), d.VerificationNote,
                d.VerifiedAt, d.Lines, snaps.GetValueOrDefault(d.Id), d.CreatedAt)).ToList();
    }

    public async Task<ReportDefinitionInput> ExportAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.ReportView);
        var d = await LoadAsync(ctx, id);
        return new ReportDefinitionInput(d.Code, d.Name, d.Category, d.LegalReference,
            d.Lines.OrderBy(l => l.LineNo).Select(l => new ReportLineInput(l.Code, l.Name, l.Formula, l.Indent, l.Bold, l.Note)).ToList(),
            d.Checks.OrderBy(c => c.LineNo).Select(c => new ReportCheckInput(c.Rule, c.Message)).ToList(), ReportColumns.Parse(d.Columns) is { Count: > 0 } cols ? cols : null);
    }

    private sealed record Prepared(string Code, string Name, List<ReportLineInput> Lines, List<ReportCheckInput> Checks, List<string> Columns, List<ReportProblem> Problems);

    /// <summary>Chuẩn hóa và kiểm tra trọn mẫu. Lưu nháp và chạy thử dùng chung, nên mẫu đã kiểm tra đạt thì lưu được.</summary>
    private static Prepared Prepare(ReportDefinitionInput input)
    {
        var problems = new List<ReportProblem>();
        var code = (input.Code ?? "").Trim().ToUpperInvariant();
        if (!Setup.SetupService.IsValidCode(code)) problems.Add(new("Header", null, null, $"Mã mẫu '{code}' không hợp lệ (A–Z, 0–9, _ . -; tối đa 30 ký tự)."));
        if (string.IsNullOrWhiteSpace(input.Name)) problems.Add(new("Header", null, null, "Tên mẫu bắt buộc."));
        if (input.Lines is not { Count: > 0 }) problems.Add(new("Header", null, null, "Mẫu phải có ít nhất một chỉ tiêu."));
        var lines = (input.Lines ?? []).Select(l => l with
        {
            Code = (l.Code ?? "").Trim().ToUpperInvariant(), Name = (l.Name ?? "").Trim(), Formula = string.IsNullOrWhiteSpace(l.Formula) ? null : l.Formula.Trim(),
            Note = string.IsNullOrWhiteSpace(l.Note) ? null : l.Note.Trim(),
        }).ToList();
        var kept = (input.Checks ?? []).Select((c, i) => (Check: c, Index: i)).Where(x => !string.IsNullOrWhiteSpace(x.Check.Rule)).ToList();
        var checks = kept.Select(x => new ReportCheckInput(x.Check.Rule.Trim(), (x.Check.Message ?? "").Trim())).ToList();
        var columns = (input.Columns ?? []).Select(c => c.Trim()).ToList();
        var before = problems.Count;
        if (columns.Count > ReportColumns.Max) problems.Add(new("Columns", null, null, $"Tối đa {ReportColumns.Max} cột số liệu."));
        foreach (var c in columns.Where(c => c.Length == 0 || c.Length > ReportColumns.MaxNameLength || c.Contains('|')))
            problems.Add(new("Columns", null, null, $"Tên cột '{c}' phải có 1–{ReportColumns.MaxNameLength} ký tự, không chứa '|'."));
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Code.Length is 0 or > 30) problems.Add(new("Line", i, lines[i].Code, $"Chỉ tiêu '{lines[i].Name}': mã chỉ tiêu trống hoặc dài quá 30 ký tự."));
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Indent is < 0 or > 6) problems.Add(new("Line", i, lines[i].Code, $"Chỉ tiêu {lines[i].Code}: mức thụt lề 0–6."));
        if (problems.Count == before)
        {
            var slots = new List<IReadOnlyList<string?>>();
            for (var i = 0; i < lines.Count; i++)
            {
                try { slots.Add(ReportColumns.Slots(lines[i].Formula, columns.Count)); }
                catch (DomainException ex) { problems.Add(new("Line", i, lines[i].Code, $"Chỉ tiêu {lines[i].Code}: {ex.Message}")); slots.Add(ReportColumns.Slots(null, columns.Count)); }
            }
            var seen = new HashSet<FormulaProblem>();
            for (var k = 0; k < Math.Max(columns.Count, 1); k++)
                foreach (var p in ReportEvaluator.Problems(lines.Select((l, i) => (l.Code, slots[i][k])).ToList(), checks.Select(c => c.Rule).ToList()))
                    if (seen.Add(p)) problems.Add(new(p.Line is null ? "Check" : "Line", p.Line ?? kept[p.Check!.Value].Index, p.Line is { } at ? lines[at].Code : null, columns.Count > 0 ? $"[{columns[k]}] {p.Message}" : p.Message));
        }
        return new Prepared(code, (input.Name ?? "").Trim(), lines, checks, columns, problems);
    }

    /// <summary>
    /// Kiểm tra một mẫu đang soạn, chưa lưu: mọi lỗi kèm đúng dòng hoặc quy tắc. Có chọn kỳ và công thức không còn lỗi thì chạy luôn trên sổ đã ghi. Không ghi gì.
    /// </summary>
    public async Task<ReportTrial> TryAsync(SessionContext ctx, ReportDefinitionInput input, DateOnly? from = null, DateOnly? to = null)
    {
        ctx.Require(Permissions.CatalogManage);
        if ((from is null) != (to is null)) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ chạy thử cần đủ từ ngày và đến ngày.");
        if (from is not null) ctx.Require(Permissions.ReportView);
        var p = Prepare(input);
        ReportRun? run = null;
        if (from is { } f && p.Lines.Count > 0 && p.Problems.All(x => x.Area == "Header"))
            run = await RunDefinitionAsync(ctx, new ReportDefinition
            {
                CompanyId = ctx.CompanyId, Code = p.Code, Name = p.Name, Category = (input.Category ?? "").Trim(), LegalReference = string.IsNullOrWhiteSpace(input.LegalReference) ? null : input.LegalReference.Trim(),
                Columns = p.Columns.Count == 0 ? null : string.Join("|", p.Columns),
                Lines = p.Lines.Select((l, i) => new ReportLine { LineNo = i + 1, Code = l.Code, Name = l.Name, Formula = l.Formula, Indent = l.Indent, Bold = l.Bold, Note = l.Note }).ToList(),
                Checks = p.Checks.Select((c, i) => new ReportCheck { LineNo = i + 1, Rule = c.Rule, Message = c.Message }).ToList(),
            }, f, to!.Value, null, null);
        return new ReportTrial(p.Problems.Count == 0, p.Problems, run);
    }

    /// <summary>
    /// Saves a template as a Draft: replaces the latest version while it is a Draft without snapshots, otherwise creates the
    /// next version. Every formula is validated first; all problems are reported together.
    /// </summary>
    public async Task<ReportDefinition> SaveDraftAsync(SessionContext ctx, ReportDefinitionInput input)
    {
        ctx.Require(Permissions.CatalogManage);
        var (code, _, lines, checks, columns, problems) = Prepare(input);
        if (problems.FirstOrDefault(p => p.Area == "Header") is { } header) throw new DomainException(ErrorCodes.ValidationFailed, header.Message);
        if (problems.Count > 0) throw new DomainException(ErrorCodes.ReportFormulaInvalid, string.Join(" | ", problems.Select(p => p.Message)));

        return await db.InTransactionAsync(async () =>
        {
            var latest = await db.ReportDefinitions.Include(d => d.Lines).Include(d => d.Checks)
                .Where(d => d.CompanyId == ctx.CompanyId && d.Code == code).OrderByDescending(d => d.Version).FirstOrDefaultAsync();
            ReportDefinition def;
            if (latest is { Status: ReportDefinitionStatus.Draft } && !await db.ReportSnapshots.AnyAsync(s => s.DefinitionId == latest.Id))
            {
                def = latest;
                db.RemoveRange(def.Lines);
                db.RemoveRange(def.Checks);
                await db.SaveChangesAsync();
                def.Lines.Clear();
                def.Checks.Clear();
                def.RowVersion++;
            }
            else
            {
                def = new ReportDefinition { Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, Version = (latest?.Version ?? 0) + 1, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
                db.ReportDefinitions.Add(def);
            }
            def.Name = input.Name.Trim();
            def.Category = input.Category.Trim();
            def.LegalReference = string.IsNullOrWhiteSpace(input.LegalReference) ? null : input.LegalReference.Trim();
            def.Columns = columns.Count == 0 ? null : string.Join("|", columns);
            def.CreatedBy = ctx.UserId;      // the maker of this content (the verifier must be someone else)
            def.CreatedAt = clock.UtcNow;
            // Added through the context: children with preset keys found only via a tracked parent's navigation would be taken for existing rows.
            db.AddRange(lines.Select((l, i) => new ReportLine
            {
                Id = Ids.New(), DefinitionId = def.Id, LineNo = i + 1, Code = l.Code, Name = l.Name, Formula = l.Formula, Indent = l.Indent, Bold = l.Bold, Note = l.Note,
            }));
            db.AddRange(checks.Select((c, i) => new ReportCheck { Id = Ids.New(), DefinitionId = def.Id, LineNo = i + 1, Rule = c.Rule, Message = c.Message }));
            await audit.AppendAsync(ctx.CompanyId, ctx, "report.definition.save", "report_definition", def.Id.ToString(),
                new { code, def.Version, lines = lines.Count, checks = checks.Count, Sha256 = Hash(JsonSerializer.Serialize(input, Json)) }, def.RowVersion);
            await db.SaveChangesAsync();
            return def;
        });
    }

    /// <summary>Marks a Draft as checked (against the legal form, if it claims one) by a second person; it is frozen from then on.</summary>
    public async Task VerifyAsync(SessionContext ctx, Guid id, string note)
    {
        ctx.Require(Permissions.PeriodLock);
        if (string.IsNullOrWhiteSpace(note)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi rõ nội dung xác minh (đối chiếu văn bản / mẫu nào, ai chịu trách nhiệm).");
        await db.InTransactionAsync(async () =>
        {
            var d = await db.ReportDefinitions.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Mẫu báo cáo không tồn tại.");
            if (d.Status != ReportDefinitionStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Mẫu đã được xác minh.");
            var distinct = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.RequireDistinctApprover).FirstAsync();
            if (distinct && d.CreatedBy == ctx.UserId) throw new DomainException(ErrorCodes.SodViolation, "Người soạn mẫu không được tự xác minh mẫu của mình.");
            d.Status = ReportDefinitionStatus.Verified;
            d.VerificationNote = note.Trim();
            d.VerifiedBy = ctx.UserId;
            d.VerifiedAt = clock.UtcNow;
            d.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "report.definition.verify", "report_definition", d.Id.ToString(), new { d.Code, d.Version, note }, d.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Deletes a Draft that has no snapshot (a verified template is kept for ever).</summary>
    public async Task DiscardDraftAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.CatalogManage);
        await db.InTransactionAsync(async () =>
        {
            var d = await db.ReportDefinitions.Include(x => x.Lines).Include(x => x.Checks).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Mẫu báo cáo không tồn tại.");
            if (d.Status != ReportDefinitionStatus.Draft || await db.ReportSnapshots.AnyAsync(s => s.DefinitionId == id))
                throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ xóa được bản nháp chưa có kết quả đã chốt.");
            db.ReportDefinitions.Remove(d);
            await audit.AppendAsync(ctx.CompanyId, ctx, "report.definition.discard", "report_definition", d.Id.ToString(), new { d.Code, d.Version });
            await db.SaveChangesAsync();
        });
    }

    // ---------------- Running ----------------

    public async Task<ReportRun> RunAsync(SessionContext ctx, Guid id, DateOnly from, DateOnly to, DateOnly? compareFrom = null, DateOnly? compareTo = null)
    {
        ctx.Require(Permissions.ReportView);
        return await RunDefinitionAsync(ctx, await LoadAsync(ctx, id), from, to, compareFrom, compareTo);
    }

    /// <summary>Chạy một mẫu, đã lưu hoặc mới có trong bộ nhớ (<see cref="TryAsync"/>).</summary>
    private async Task<ReportRun> RunDefinitionAsync(SessionContext ctx, ReportDefinition d, DateOnly from, DateOnly to, DateOnly? compareFrom, DateOnly? compareTo)
    {
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Đến ngày phải sau từ ngày.");
        if ((compareFrom is null) != (compareTo is null) || compareTo < compareFrom)
            throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ so sánh cần đủ từ ngày và đến ngày hợp lệ.");
        var company = await db.Companies.Where(c => c.Id == ctx.CompanyId).Select(c => c.Name).FirstAsync();
        var lines = d.Lines.OrderBy(l => l.LineNo).ToList();
        var checks = d.Checks.OrderBy(c => c.LineNo).Select(c => (c.Rule, c.Message)).ToList();
        var columns = ReportColumns.Parse(d.Columns);
        var (regime, notes, restate) = await RegimeNotesAsync(ctx, d.Code, from, to, compareFrom, compareTo);
        if (columns.Count > 0) return (await RunColumnsAsync(ctx, d, company, lines, checks, columns, from, to, compareFrom, compareTo, restate)) with { Regime = regime, RegimeNotes = notes };
        var defs = lines.Select(l => (l.Code, l.Formula)).ToList();
        var (facts, yearFacts) = await FactsWithYearAsync(ctx.CompanyId, d, from, to);
        var current = ReportEvaluator.Evaluate(defs, checks, facts, yearFacts);
        (IReadOnlyList<LineResult> Lines, IReadOnlyList<CheckResult> Checks) compare = default;
        if (compareFrom is { } cf)
        {
            var (before, beforeYear) = await FactsWithYearAsync(ctx.CompanyId, d, cf, compareTo!.Value, restate, to);
            compare = ReportEvaluator.Evaluate(defs, checks, before, beforeYear);
        }
        var runLines = lines.Select((l, i) => new ReportRunLine(l.LineNo, l.Code, l.Name, l.Indent, l.Bold, l.Note,
            current.Lines[i].Value, compare.Lines?[i].Value, current.Lines[i].Contributions,
            current.Lines[i].Error ?? (compare.Lines?[i].Error is { } ce ? $"Kỳ so sánh: {ce}" : null))).ToList();
        var runChecks = current.Checks.Select((c, i) => new ReportRunCheck(c.Rule, c.Message, c.Left, c.Right, c.Passed, c.Error,
            compare.Checks?[i].Left, compare.Checks?[i].Right, compare.Checks?[i].Passed)).ToList();
        return new ReportRun(d.Id, d.Code, d.Version, d.Name, d.LegalReference, d.Status == ReportDefinitionStatus.Verified, company,
            from, to, compareFrom, compareTo, runLines, runChecks, Regime: regime, RegimeNotes: notes);
    }

    /// <summary>Tài khoản còn số dư mà mẫu bỏ sót hoặc lấy trùng. Mẫu không dùng số dư cuối kỳ (kết quả kinh doanh, lưu chuyển tiền) thì không áp dụng.</summary>
    internal async Task<(bool Applicable, IReadOnlyList<CoverageGap> Gaps)> CoverageAsync(SessionContext ctx, Guid id, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày báo cáo không hợp lệ.");
        var d = await LoadAsync(ctx, id);
        if (ReportColumns.Parse(d.Columns).Count > 0) return (false, []);
        return BalanceCoverage.Check(d.Lines.OrderBy(l => l.LineNo).Select(l => (l.Code, l.Formula)).ToList(), d.Checks.Select(c => c.Rule).ToList(), await FactsAsync(ctx.CompanyId, from, to));
    }

    /// <summary>
    /// Multi-column template: each column is evaluated as its own report (LINE() refers to the same column); every check must
    /// hold in every column. Drill-down sources are prefixed with the column name.
    /// </summary>
    private async Task<ReportRun> RunColumnsAsync(SessionContext ctx, ReportDefinition d, string company, List<ReportLine> lines,
        List<(string Rule, string Message)> checks, IReadOnlyList<string> columns, DateOnly from, DateOnly to, DateOnly? compareFrom, DateOnly? compareTo, DateOnly? restate)
    {
        var slots = lines.Select(l => ReportColumns.Slots(l.Formula, columns.Count)).ToList();
        var (facts, yearFacts) = await FactsWithYearAsync(ctx.CompanyId, d, from, to);
        (ReportFacts? compareFacts, ReportFacts? compareYear) = compareFrom is null ? (null, null) : await FactsWithYearAsync(ctx.CompanyId, d, compareFrom.Value, compareTo!.Value, restate, to);
        var current = new List<(IReadOnlyList<LineResult> Lines, IReadOnlyList<CheckResult> Checks)>();
        var compare = new List<(IReadOnlyList<LineResult> Lines, IReadOnlyList<CheckResult> Checks)>();
        for (var k = 0; k < columns.Count; k++)
        {
            var defs = lines.Select((l, i) => (l.Code, slots[i][k])).ToList();
            current.Add(ReportEvaluator.Evaluate(defs, checks, facts, yearFacts));
            if (compareFacts is not null) compare.Add(ReportEvaluator.Evaluate(defs, checks, compareFacts, compareYear));
        }
        var runLines = lines.Select((l, i) =>
        {
            var errors = Enumerable.Range(0, columns.Count)
                .Select(k => current[k].Lines[i].Error is { } e ? $"[{columns[k]}] {e}" : compare.Count > 0 && compare[k].Lines[i].Error is { } ce ? $"[{columns[k]}] Kỳ so sánh: {ce}" : null)
                .Where(e => e is not null).Distinct().ToList();
            return new ReportRunLine(l.LineNo, l.Code, l.Name, l.Indent, l.Bold, l.Note, null, null,
                Enumerable.Range(0, columns.Count).SelectMany(k => current[k].Lines[i].Contributions.Select(c => c with { Source = $"[{columns[k]}] {c.Source}" })).ToList(),
                errors.Count == 0 ? null : string.Join("; ", errors),
                Enumerable.Range(0, columns.Count).Select(k => current[k].Lines[i].Value).ToList(),
                compare.Count == 0 ? null : Enumerable.Range(0, columns.Count).Select(k => compare[k].Lines[i].Value).ToList());
        }).ToList();
        // Quy tắc không tham chiếu LINE() cho cùng một kết quả ở mọi cột: chỉ báo một lần, không gắn tên cột.
        var perColumn = checks.Select(c => ReportFormula.ParseCheck(c.Rule) is var (left, right) && (ReportFormula.LineRefs(left).Any() || ReportFormula.LineRefs(right).Any())).ToList();
        var runChecks = Enumerable.Range(0, columns.Count).SelectMany(k => current[k].Checks.Select((c, i) => (c, i)).Where(x => k == 0 || perColumn[x.i])
            .Select(x => new ReportRunCheck(x.c.Rule, perColumn[x.i] ? $"{x.c.Message} [{columns[k]}]" : x.c.Message,
            x.c.Left, x.c.Right, x.c.Passed, x.c.Error, compare.Count > 0 ? compare[k].Checks[x.i].Left : null, compare.Count > 0 ? compare[k].Checks[x.i].Right : null,
            compare.Count > 0 ? compare[k].Checks[x.i].Passed : null))).ToList();
        return new ReportRun(d.Id, d.Code, d.Version, d.Name, d.LegalReference, d.Status == ReportDefinitionStatus.Verified, company,
            from, to, compareFrom, compareTo, runLines, runChecks, columns);
    }

    /// <summary>Số liệu của kỳ và, khi mẫu có YTD(…), số liệu từ đầu năm tài chính đến cuối kỳ (null khi không biết năm tài chính).</summary>
    /// <param name="currentTo">Ngày cuối kỳ báo cáo khi <paramref name="to"/> thuộc kỳ so sánh: năm trước chưa mở trong phần mềm thì lùi ngày đầu niên độ hiện tại từng năm một.</param>
    private async Task<(ReportFacts Period, ReportFacts? Year)> FactsWithYearAsync(Guid companyId, ReportDefinition d, DateOnly from, DateOnly to, DateOnly? restateAt = null, DateOnly? currentTo = null, LedgerExclusion? less = null)
    {
        var period = await FactsAsync(companyId, from, to, restateAt, less);
        if (!UsesYearToDate(d)) return (period, null);
        async Task<DateOnly?> StartAsync(DateOnly day) => await db.FiscalYears.AsNoTracking().Where(f => f.CompanyId == companyId && f.StartDate <= day && f.EndDate >= day).Select(f => (DateOnly?)f.StartDate).FirstOrDefaultAsync();
        var start = await StartAsync(to);
        if (start is null && currentTo is { } now && await StartAsync(now) is { } own && own > to)
        {
            var back = 1;
            while (own.AddYears(-back) > to) back++;
            start = own.AddYears(-back);
        }
        return (period, start is null ? null : start == from ? period : await FactsAsync(companyId, start.Value, to, restateAt, less));
    }

    private static bool UsesYearToDate(ReportDefinition d) => d.Lines.Any(l => ReportFormula.UsesYearToDate(l.Formula)) || d.Checks.Any(c => ReportFormula.UsesYearToDate(c.Rule));

    /// <summary>
    /// Per account and partner: opening (before <paramref name="fromDate"/>, plus opening-balance vouchers OPB), debit and credit within the period, and the same
    /// movements without closing vouchers (CLS) for NET_D / NET_C, on revaluation vouchers (FXR) and on reversal vouchers (REV);
    /// plus each account's report tags.
    /// </summary>
    /// <param name="restateAt">Đọc số liệu theo số hiệu tài khoản tại ngày này (trình bày lại số so sánh của năm trước khi chuyển chế độ); null = số hiệu của chính kỳ đó.</param>
    /// <param name="less">Bỏ một phần sổ cái ra khỏi số liệu, để đo phần đó đóng góp bao nhiêu vào từng chỉ tiêu (<see cref="ImpactAsync"/>); null = lập báo cáo bình thường.</param>
    private async Task<ReportFacts> FactsAsync(Guid companyId, DateOnly fromDate, DateOnly toDate, DateOnly? restateAt = null, LedgerExclusion? less = null)
    {
        var entries = less is null ? db.JournalEntries : db.JournalEntries.Where(e => !less.Vouchers.Contains(e.VoucherId));
        var labels = await Regime.RegimeResolver.LabelsAsync(db, companyId, restateAt ?? toDate);
        string CodeOf(Guid id) => labels[id].Code;
        // Đảo số dư đầu kỳ cũng là đầu kỳ: không vào phát sinh, đối ứng hay dòng tiền (V13.2 LT15, LT19).
        var openingReversals = await Accounting.OpeningEntries.ReversalIdsAsync(db, companyId);
        // Bút toán đảo mang bản chất của bút toán gốc (BC03, KC06): đảo kết chuyển vẫn là kết chuyển, đảo đánh giá lại vẫn là đánh giá lại.
        // Rev độc lập với bản chất đó: bút toán đảo nào cũng triệt tiêu bên đã ghi, để PS_ không đếm phần đảo kết chuyển như phát sinh mới.
        var rows = await (from l in db.JournalLines
                          join e in entries on l.JournalEntryId equals e.Id
                          join v in db.Vouchers on e.VoucherId equals v.Id
                          join o in db.Vouchers on v.ReversesVoucherId equals (Guid?)o.Id into os
                          from o in os.DefaultIfEmpty()
                          let kind = o != null && (o.VoucherType == Domain.Vouchers.VoucherTypes.Closing || o.VoucherType == Domain.Vouchers.VoucherTypes.Revaluation) ? o.VoucherType : e.VoucherType
                          where l.CompanyId == companyId && l.PostingDate <= toDate
                          group l by new { l.AccountId, l.PartnerId, Before = l.PostingDate < fromDate || e.VoucherType == Domain.Vouchers.VoucherTypes.OpeningBalance || openingReversals.Contains(e.Id)
                                               || (e.VoucherType == Domain.Vouchers.VoucherTypes.RegimeConversion && l.PostingDate == fromDate), l.Side, Closing = kind == Domain.Vouchers.VoucherTypes.Closing,
                                           Reval = kind == Domain.Vouchers.VoucherTypes.Revaluation, Rev = e.VoucherType == Domain.Vouchers.VoucherTypes.Reversal } into g
                          select new { g.Key.AccountId, g.Key.PartnerId, g.Key.Before, g.Key.Side, g.Key.Closing, g.Key.Reval, g.Key.Rev, Total = g.Sum(x => x.Amount) }).AsNoTracking().ToListAsync();
        var facts = rows.GroupBy(r => (Code: CodeOf(r.AccountId), r.PartnerId))
            .Select(g => new AccountFact(g.Key.Code, g.Key.PartnerId,
                g.Where(r => r.Before).Sum(r => (int)r.Side * r.Total),
                g.Where(r => !r.Before && r.Side == Domain.Vouchers.Side.Debit).Sum(r => r.Total),
                g.Where(r => !r.Before && r.Side == Domain.Vouchers.Side.Credit).Sum(r => r.Total),
                g.Where(r => !r.Before && !r.Closing && r.Side == Domain.Vouchers.Side.Debit).Sum(r => r.Total),
                g.Where(r => !r.Before && !r.Closing && r.Side == Domain.Vouchers.Side.Credit).Sum(r => r.Total),
                g.Where(r => !r.Before && r.Reval).Sum(r => (int)r.Side * r.Total),
                g.Where(r => !r.Before && r.Rev && r.Side == Domain.Vouchers.Side.Debit).Sum(r => r.Total),
                g.Where(r => !r.Before && r.Rev && r.Side == Domain.Vouchers.Side.Credit).Sum(r => r.Total)))
            .ToList();
        facts.AddRange(await RevaluationClosing.FactsAsync(db, entries, companyId, fromDate, toDate, CodeOf));
        if (less is not null) facts.AddRange(less.Shares.Select(x => x.Negated(CodeOf(x.AccountId))));
        if (restateAt is { } at) facts.AddRange(await SplitAdjustmentsAsync(companyId, toDate, at, CodeOf));
        var tags = (await Regime.RegimeResolver.TagsAsync(db, companyId, restateAt ?? toDate))
            .ToDictionary(a => CodeOf(a.Key), a => (IReadOnlySet<string>)a.Value.Split(',').ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var grossByPartner = (await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && a.BalanceDisplay == Domain.Catalog.BalanceDisplay.GrossByPartner)
            .Select(a => a.Id).ToListAsync()).Select(CodeOf).ToHashSet(StringComparer.Ordinal);
        return new ReportFacts(facts, () =>
        {
            var lines = (from l in db.JournalLines
                         join e in entries on l.JournalEntryId equals e.Id
                         where l.CompanyId == companyId && l.PostingDate >= fromDate && l.PostingDate <= toDate && e.VoucherType != Domain.Vouchers.VoucherTypes.OpeningBalance && e.VoucherType != Domain.Vouchers.VoucherTypes.RegimeConversion && !openingReversals.Contains(e.Id)
                         select new { l.JournalEntryId, e.VoucherNumber, Reversal = e.VoucherType == Domain.Vouchers.VoucherTypes.Reversal, l.AccountId, l.Side, l.Amount }).AsNoTracking().ToList();
            var moves = new List<CounterMove>();
            var ambiguous = new List<AmbiguousEntry>();
            foreach (var g in lines.GroupBy(x => (x.JournalEntryId, x.VoucherNumber, x.Reversal)))
                ReportFacts.PairEntry(g.Key.VoucherNumber, g.Select(x => (CodeOf(x.AccountId), x.Side == Domain.Vouchers.Side.Debit, x.Amount)).ToList(), moves, ambiguous, g.Key.Reversal);
            return (moves, ambiguous);
        }, tags, () =>
        {
            // Cash = cash accounts (CashKind) + cash equivalents (tag TDT), excluding restricted cash (tag HCSD).
            var kinds = db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).Select(a => new { a.Id, a.CashKind }).ToDictionary(a => CodeOf(a.Id), a => a.CashKind, StringComparer.Ordinal);
            IReadOnlySet<string> TagsOf(string code) => tags.GetValueOrDefault(code) ?? new HashSet<string>();
            bool IsCash(string code) => !TagsOf(code).Contains("HCSD") && (kinds.GetValueOrDefault(code) != Domain.Catalog.CashKind.None || TagsOf(code).Contains("TDT"));
            var lines = (from l in db.JournalLines
                         join e in entries on l.JournalEntryId equals e.Id
                         where l.CompanyId == companyId && l.PostingDate >= fromDate && l.PostingDate <= toDate && e.VoucherType != Domain.Vouchers.VoucherTypes.OpeningBalance && e.VoucherType != Domain.Vouchers.VoucherTypes.RegimeConversion && !openingReversals.Contains(e.Id)
                         join v in db.Vouchers on e.VoucherId equals v.Id
                         let revaluation = e.VoucherType == Domain.Vouchers.VoucherTypes.Revaluation || db.Vouchers.Any(o => o.Id == v.ReversesVoucherId && o.VoucherType == Domain.Vouchers.VoucherTypes.Revaluation)
                         select new { l.JournalEntryId, e.VoucherNumber, Revaluation = revaluation, l.AccountId, l.Side, l.Amount, l.CashFlowCode }).AsNoTracking().ToList();
            var items = new List<CashFlowItem>();
            var unclassified = new List<string>();
            // Revaluation of cash in foreign currency is never a receipt or payment: it is Mã 61 whatever the counter-account.
            foreach (var g in lines.GroupBy(x => (x.JournalEntryId, x.VoucherNumber)))
                CashFlowBuilder.AddEntry(g.Key.VoucherNumber, g.Select(x => (CodeOf(x.AccountId), x.Side == Domain.Vouchers.Side.Debit, x.Amount,
                        x.Revaluation ? "61" : (string?)x.CashFlowCode)).ToList(),
                    IsCash, TagsOf, items, unclassified);
            return (items, unclassified);
        }, () =>
        {
            var rows = (from l in db.JournalLines
                        join e in entries on l.JournalEntryId equals e.Id
                        join v in db.Vouchers on e.VoucherId equals v.Id
                        join o in db.Vouchers on v.ReversesVoucherId equals (Guid?)o.Id into os
                        from o in os.DefaultIfEmpty()
                        where l.CompanyId == companyId && l.PostingDate >= fromDate && l.PostingDate <= toDate && e.VoucherType != Domain.Vouchers.VoucherTypes.OpeningBalance && e.VoucherType != Domain.Vouchers.VoucherTypes.RegimeConversion && !openingReversals.Contains(e.Id)
                        group l by new { l.AccountId, e.VoucherType, ReversedType = o == null ? null : o.VoucherType, l.Side } into g
                        select new { g.Key.AccountId, g.Key.VoucherType, g.Key.ReversedType, g.Key.Side, Total = g.Sum(x => x.Amount) }).AsNoTracking().ToList();
            var moves = rows.Concat((less?.Shares ?? []).Select(x => new { x.AccountId, x.VoucherType, x.ReversedType, x.Side, Total = -x.Amount })).ToList();
            // Bút toán đảo còn trừ vào bên đã ghi của loại chứng từ gốc, cùng cách với PS_: hiệu "PS_ trừ VT_" vẫn đúng sau khi đảo kết chuyển hoặc đảo ghi giảm tài sản.
            var cancelled = moves.Where(m => m.ReversedType != null).Select(m => new { m.AccountId, VoucherType = m.ReversedType!, m.ReversedType, Side = m.Side == Domain.Vouchers.Side.Debit ? Domain.Vouchers.Side.Credit : Domain.Vouchers.Side.Debit, Total = -m.Total });
            return moves.Concat(cancelled!).GroupBy(r => (Code: CodeOf(r.AccountId), r.VoucherType))
                .Select(g => new TypeMove(g.Key.Code, g.Key.VoucherType,
                    g.Where(r => r.Side == Domain.Vouchers.Side.Debit).Sum(r => r.Total), g.Where(r => r.Side == Domain.Vouchers.Side.Credit).Sum(r => r.Total)))
                .ToList();
        }, grossByPartner);
    }

    /// <summary>
    /// Chế độ của kỳ báo cáo và những điều người đọc phải biết: mẫu không thuộc bộ của chế độ, khoảng ngày vắt qua hai chế độ, số so sánh được trình bày lại.
    /// Kỳ so sánh nằm trước ngày chuyển chế độ được đọc theo số hiệu tài khoản của năm nay (trình bày lại); kết quả gốc của năm trước vẫn lập được bằng mẫu cũ.
    /// </summary>
    private async Task<(string? Regime, IReadOnlyList<string>? Notes, DateOnly? RestateAt)> RegimeNotesAsync(SessionContext ctx, string code, DateOnly from, DateOnly to, DateOnly? compareFrom, DateOnly? compareTo)
    {
        var regime = await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, to);
        var notes = new List<string>();
        if (FormMismatch(regime, code) is { } wrong) notes.Add(wrong);
        var changes = await db.RegimeChanges.AsNoTracking().Where(c => c.CompanyId == ctx.CompanyId && c.Kind == Domain.Regime.RegimeChangeKind.Conversion && c.Status == Domain.Regime.RegimeChangeStatus.Applied)
            .OrderBy(c => c.EffectiveDate).ToListAsync();
        if (changes.FirstOrDefault(c => c.EffectiveDate > from && c.EffectiveDate <= to) is { } across)
            notes.Add($"Khoảng ngày vắt qua ngày chuyển chế độ {across.EffectiveDate.Vn()}: số liệu lấy theo số hiệu tài khoản sau khi chuyển. Lập báo cáo riêng cho từng năm.");
        DateOnly? restate = null;
        if (compareTo is { } ct && changes.LastOrDefault(c => c.EffectiveDate > ct && c.EffectiveDate <= to) is { } change)
        {
            restate = to;
            var before = await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, ct);
            notes.Add($"Số so sánh của kỳ {compareFrom!.Value.Vn()} – {ct.Vn()} (chế độ {before.Code}) được trình bày lại theo tài khoản của chế độ {regime.Code}, căn cứ hồ sơ chuyển chế độ ngày {change.EffectiveDate.Vn()}. {change.Explanation}".TrimEnd());
            if (change.VoucherId is not null)
                notes.Add("Tài khoản tách thành nhiều tài khoản: số dư cuối kỳ so sánh tách theo số đã xác định tại ngày chuyển; số phát sinh của kỳ so sánh để ở tài khoản chính.");
            if (before.Statements?.Suffix == "DNN" && regime.Statements?.Suffix == "DN")
                notes.Add("Các khoản giảm trừ doanh thu của kỳ so sánh ghi trực tiếp vào Nợ 511 theo TT133 nên đã nằm trong doanh thu thuần; thuyết minh nếu trọng yếu.");
        }
        return (regime.Code, notes.Count == 0 ? null : notes, restate);
    }

    /// <summary>Mẫu của chế độ này dùng cho năm thuộc chế độ khác. Chỉ kết luận với chế độ phần mềm có bộ mẫu theo văn bản (TT99, TT133) hoặc chế độ siêu nhỏ.</summary>
    private static string? FormMismatch(Regime.RegimeInfo regime, string code)
    {
        if (StatementSet.SuffixOf(code) is not { } suffix) return null;
        if (regime.Statements is not { } set) return $"Năm này theo chế độ {regime.Code}; mẫu {code} không thuộc chế độ đó và phần mềm chưa có bộ mẫu của chế độ này.";
        var known = set.Suffix == "DNN" || regime.Code.Contains("99", StringComparison.Ordinal);
        return known && suffix != set.Suffix ? $"Mẫu {code} không thuộc bộ mẫu của chế độ {regime.Code} áp dụng cho năm này." : null;
    }

    /// <summary>Điều chỉnh số đầu kỳ của tài khoản tách, để số dư cuối kỳ so sánh bằng số dư đầu năm nay sau khi tách.</summary>
    private async Task<List<AccountFact>> SplitAdjustmentsAsync(Guid companyId, DateOnly compareTo, DateOnly at, Func<Guid, string> codeOf)
    {
        var vouchers = await db.RegimeChanges.AsNoTracking().Where(c => c.CompanyId == companyId && c.Status == Domain.Regime.RegimeChangeStatus.Applied && c.VoucherId != null && c.EffectiveDate > compareTo && c.EffectiveDate <= at)
            .Select(c => c.VoucherId!.Value).ToListAsync();
        if (vouchers.Count == 0) return [];
        var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id where vouchers.Contains(e.VoucherId)
                           select new { l.AccountId, l.PartnerId, l.Side, l.Amount }).AsNoTracking().ToListAsync();
        return lines.Select(l => new AccountFact(codeOf(l.AccountId), l.PartnerId, (int)l.Side * l.Amount, 0, 0)).ToList();
    }

    // ---------------- Snapshots ----------------

    /// <summary>Finalises the figures: runs the report and stores the exact result. Refused while any line or check fails.</summary>
    public async Task<ReportSnapshot> SnapshotAsync(SessionContext ctx, Guid id, DateOnly from, DateOnly to, DateOnly? compareFrom, DateOnly? compareTo, string note, string? expectedHash = null, Guid? packageId = null)
    {
        ctx.Require(Permissions.PeriodLock);
        // Tính lại, so với số người chốt đã xem và lưu trong cùng một giao dịch: không có bút toán nào chen vào giữa.
        return await db.InTransactionAsync(async () =>
        {
            var run = await RunAsync(ctx, id, from, to, compareFrom, compareTo);
            if (expectedHash is not null && !string.Equals(expectedHash, ResultHash(run), StringComparison.OrdinalIgnoreCase))
                throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số liệu, mẫu hoặc kỳ báo cáo đã khác kết quả đang xem (có thể có bút toán mới ghi sổ). Chạy lại báo cáo, xem lại rồi mới chốt.");
            if (FormMismatch(await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, to), run.Code) is { } wrong) throw new DomainException(ErrorCodes.ValidationFailed, wrong + " Không chốt.");
            if (StatementSet.SuffixOf(run.Code) is not null && await RegimeCrossingAsync(ctx.CompanyId, from, to) is { } crossing) throw new DomainException(ErrorCodes.ValidationFailed, crossing);
            if (run.HasErrors) throw new DomainException(ErrorCodes.ReportFormulaInvalid, "Báo cáo còn chỉ tiêu lỗi; sửa trước khi chốt.");
            if (!run.ChecksPassed)
                throw new DomainException(ErrorCodes.ValidationFailed, "Quy tắc kiểm tra chưa đạt: " + string.Join("; ", run.Checks.Where(c => !c.Passed || c.ComparePassed == false).Select(c => c.Message)));
            var json = JsonSerializer.Serialize(run, Json);
            var s = new ReportSnapshot
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, DefinitionId = run.DefinitionId, DefinitionCode = run.Code, DefinitionVersion = run.Version,
                DefinitionVerified = run.Verified, FromDate = from, ToDate = to, CompareFrom = compareFrom, CompareTo = compareTo,
                ResultJson = json, Sha256 = Hash(json), Note = note?.Trim() ?? "", PackageId = packageId,
                PeriodsLocked = await PeriodsLockedAsync(ctx.CompanyId, from, to), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            db.ReportSnapshots.Add(s);
            await audit.AppendAsync(ctx.CompanyId, ctx, "report.snapshot", "report_snapshot", s.Id.ToString(),
                new { run.Code, run.Version, from, to, compareFrom, compareTo, s.Sha256, run.Verified, s.PeriodsLocked, s.PackageId });
            await db.SaveChangesAsync();
            return s;
        });
    }

    private async Task<bool> PeriodsLockedAsync(Guid companyId, DateOnly from, DateOnly to)
    {
        var periods = await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == companyId && p.EndDate >= from && p.StartDate <= to).Select(p => new { p.StartDate, p.EndDate, p.Status }).ToListAsync();
        return periods.Count > 0 && periods.All(p => p.Status == Hak.Domain.Organization.PeriodStatus.Locked) && periods.Min(p => p.StartDate) <= from && periods.Max(p => p.EndDate) >= to;
    }

    public async Task<IReadOnlyList<ReportSnapshotInfo>> SnapshotsAsync(SessionContext ctx, Guid? definitionId = null)
    {
        ctx.Require(Permissions.ReportView);
        var q = from s in db.ReportSnapshots
                join u in db.Users on s.CreatedBy equals u.Id
                where s.CompanyId == ctx.CompanyId && (definitionId == null || s.DefinitionId == definitionId)
                orderby s.CreatedAt descending
                select new ReportSnapshotInfo(s.Id, s.DefinitionCode, s.DefinitionVersion, s.DefinitionVerified, s.FromDate, s.ToDate, s.CompareFrom, s.CompareTo,
                    s.Sha256, s.Note, s.CreatedAt, u.FullName, s.PeriodsLocked, s.PackageId,
                    db.JournalEntries.Any(e => e.CompanyId == s.CompanyId && e.PostingDate <= s.ToDate && e.PostedAt > s.CreatedAt));
        return await q.AsNoTracking().ToListAsync();
    }

    /// <summary>The stored result exactly as finalised, with a fresh check that it still matches its hash.</summary>
    public async Task<(ReportRun Run, bool HashValid, ReportSnapshotInfo Info)> SnapshotAsync(SessionContext ctx, Guid snapshotId)
    {
        ctx.Require(Permissions.ReportView);
        var s = await db.ReportSnapshots.AsNoTracking().FirstOrDefaultAsync(x => x.Id == snapshotId && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Kết quả đã chốt không tồn tại.");
        var by = await db.Users.Where(u => u.Id == s.CreatedBy).Select(u => u.FullName).FirstOrDefaultAsync() ?? "";
        var run = JsonSerializer.Deserialize<ReportRun>(s.ResultJson, Json)!;
        return (run, Hash(s.ResultJson) == s.Sha256, new ReportSnapshotInfo(s.Id, s.DefinitionCode, s.DefinitionVersion, s.DefinitionVerified,
            s.FromDate, s.ToDate, s.CompareFrom, s.CompareTo, s.Sha256, s.Note, s.CreatedAt, by, s.PeriodsLocked, s.PackageId,
            await db.JournalEntries.AnyAsync(e => e.CompanyId == s.CompanyId && e.PostingDate <= s.ToDate && e.PostedAt > s.CreatedAt)));
    }

    /// <summary>Mẫu dùng cho màn tổng hợp: bản đã xác minh mới nhất; chưa có bản nào xác minh thì bản nháp mới nhất (người gọi phải ghi rõ là chưa xác minh). Bản nháp mới không tự thay bản đã xác minh.</summary>
    public async Task<ReportDefinition?> CurrentTemplateAsync(SessionContext ctx, string code)
    {
        ctx.Require(Permissions.ReportView);
        return await db.ReportDefinitions.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && d.Code == code)
            .OrderByDescending(d => d.Status == ReportDefinitionStatus.Verified).ThenByDescending(d => d.Version).FirstOrDefaultAsync();
    }

    /// <summary>Mẫu của một loại báo cáo theo chế độ áp dụng tại <paramref name="date"/>. <c>Form</c> là mã mẫu cần có, để báo người dùng nhập khi chưa có mẫu.</summary>
    public async Task<(StatementSet? Set, string Form, ReportDefinition? Template, string Regime)> StatementAsync(SessionContext ctx, StatementKind kind, DateOnly date)
    {
        ctx.Require(Permissions.ReportView);
        var regime = await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, date);
        if (regime.Statements is not { } set) return (null, "", null, regime.Code);
        var forms = kind == StatementKind.Income ? [set.IncomeForm] : set.PositionForms;
        ReportDefinition? best = null;
        foreach (var f in forms)
            if (await CurrentTemplateAsync(ctx, f) is { } t && (best is null || (t.Status == ReportDefinitionStatus.Verified && best.Status != ReportDefinitionStatus.Verified))) best = t;
        return (set, best?.Code ?? string.Join(" hoặc ", forms), best, regime.Code);
    }

    /// <summary>Ngày bắt đầu niên độ chứa <paramref name="date"/>; null khi chưa mở niên độ đó.</summary>
    public async Task<DateOnly?> FiscalYearStartAsync(SessionContext ctx, DateOnly date)
    {
        ctx.Require(Permissions.ReportView);
        return (await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, date)).YearStart;
    }

    private async Task<ReportDefinition> LoadAsync(SessionContext ctx, Guid id) =>
        await db.ReportDefinitions.AsNoTracking().Include(d => d.Lines).Include(d => d.Checks).FirstOrDefaultAsync(d => d.Id == id && d.CompanyId == ctx.CompanyId)
        ?? throw new DomainException(ErrorCodes.NotFound, "Mẫu báo cáo không tồn tại.");

    /// <summary>Dấu vân tay của đúng kết quả người dùng đang xem (không có thời điểm sinh trong kết quả, nên cùng sổ + cùng mẫu cho cùng giá trị).</summary>
    public static string ResultHash(ReportRun run) => Hash(JsonSerializer.Serialize(run, Json));

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
