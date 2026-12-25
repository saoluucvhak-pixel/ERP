using System.Globalization;
using System.Text.Json;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

/// <summary>Số lấy từ sổ hoặc bảng tính; <see cref="Value"/> null = chưa có dữ liệu (khác với 0).</summary>
public sealed record TaxSourceValue(decimal? Value, string Note);
public sealed record TaxDossierCreate(string FormKey, DateOnly PeriodFrom, DateOnly PeriodTo, TaxDossierKind Kind = TaxDossierKind.Original, string? UnitScope = null, string? FormReason = null, string? SupplementReason = null, string? Note = null);
/// <summary>Số người lập nhập cho một chỉ tiêu; <see cref="Amount"/> null = bỏ số đã nhập, dùng lại số tính được.</summary>
public sealed record TaxLineEntry(string Code, decimal? Amount, string? Reason = null);
public sealed record TaxDossierLineView(string Code, string Label, string Kind, bool CanEdit, bool Negative, string? Formula, string? FormNote, decimal? Computed, decimal? Amount, decimal? Difference, bool Entered, string? OverrideReason, string? OverrideByName, string? SourceNote, string? Error);
public sealed record TaxDossierRow(Guid Id, string TaxType, string FormCode, string FormKey, string Circular, DateOnly PeriodFrom, DateOnly PeriodTo, string UnitScope, string Kind, int SupplementNo, int Attempt, string Status, string? SubmissionReference, DateTime? SubmittedAt, string PreparedByName, DateTime PreparedAt, long RowVersion);
public sealed record TaxEventView(string Action, string? Reference, string? Note, DateTime At, string ByName, string DataHash);
public sealed record TaxDossierView(TaxDossierRow Head, string Title, bool FormVerified, string UseLabel, string? FormReason, string? FormNote, IReadOnlyList<string> FormSources, string? SupplementReason, string? Note, Guid? PreviousId, string DataHash,
    string? ReviewedByName, DateTime? ReviewedAt, string? ApprovedByName, DateTime? ApprovedAt, string? ReceiptReference, DateTime? ReceivedAt, DateTime? DecidedAt, string? DecisionNote,
    IReadOnlyList<TaxDossierLineView> Lines, IReadOnlyList<TaxCheckResult> Checks, IReadOnlyList<string> Blocking, IReadOnlyList<TaxEventView> Events);
public sealed record TaxCompareLine(string Code, string Label, decimal? Before, decimal? After, decimal Difference);
public sealed record TaxCompare(Guid PreviousId, string PreviousLabel, bool SameForm, IReadOnlyList<TaxCompareLine> Changes, decimal PayableBefore, decimal PayableAfter, decimal? CarryBefore, decimal? CarryAfter, IReadOnlyList<string> Effects);
public sealed record TaxXmlCompareLine(string Code, string Label, decimal? Draft, decimal? File, decimal Difference);
public sealed record TaxXmlCompare(string? FormId, string? Version, string? Period, string? TaxCode, int Matched, IReadOnlyList<TaxXmlCompareLine> Differences, IReadOnlyList<string> Warnings);
public sealed record TaxFormView(string Key, string Code, string Title, string TaxType, string Circular, IReadOnlyList<string> PeriodKinds, DateOnly TaxPeriodFrom, DateOnly? TaxPeriodTo, string? Note, IReadOnlyList<string> Sources, int Indicators, string Hash,
    bool Verified, string? VerifiedByName, DateTime? VerifiedAt, string? LegalReference);
public sealed record TaxFormChoice(string Key, string Circular, string Fit, string Message, bool IsDefault);

/// <summary>
/// Hồ sơ khai thuế dự thảo: lập → soát → duyệt → ghi kết quả nộp bên ngoài. Phần mềm không ký, không gửi, không nộp thay. Hồ sơ đã nộp bất biến;
/// khai bổ sung là phiên bản mới nối về hồ sơ trước. Mẫu chưa được kế toán trưởng đối chiếu văn bản gốc thì mọi bản xem, in, xuất mang nhãn dự thảo.
/// </summary>
public sealed class TaxDossierService(HakDbContext db, AuditService audit, IClock clock, VatService vat, PitService pit, CitService cit)
{
    public const string DraftLabel = "Dự thảo đối chiếu, chưa dùng để nộp";

    // ---------------- Danh mục mẫu ----------------

    public async Task<IReadOnlyList<TaxFormView>> FormsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var done = await db.TaxFormVerifications.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId).OrderByDescending(v => v.VerifiedAt).ToListAsync();
        var names = await NamesAsync(done.Select(v => (Guid?)v.VerifiedBy));
        TaxFormView View(string key, string code, string title, string type, string circular, IReadOnlyList<string> kinds, DateOnly from, DateOnly? to, string? note, IReadOnlyList<string> sources, int count)
        {
            var hash = TaxFormCatalog.HashOf(key)!;
            var v = done.FirstOrDefault(x => x.FormKey == key && x.FormHash == hash);
            return new(key, code, title, type, circular, kinds, from, to, note, sources, count, hash, v is not null, v is null ? null : names.GetValueOrDefault(v.VerifiedBy), v?.VerifiedAt, v?.LegalReference);
        }
        return [.. TaxFormCatalog.Forms.Select(f => View(f.Key, f.Code, f.Title, f.TaxType, f.Circular, f.PeriodKinds, f.TaxPeriodFrom, f.TaxPeriodTo, f.Note, f.Sources, f.Indicators.Count)),
            .. TaxAppendixCatalog.All.Select(a => { var p = TaxFormCatalog.Get(a.Parent); return View(a.Key, a.Code, a.Title, p.TaxType, a.Circular, p.PeriodKinds, p.TaxPeriodFrom, p.TaxPeriodTo, a.Note, a.Sources, a.Sections.Sum(s => s.Indicators?.Count ?? s.Columns!.Count)); }),
            .. TaxFormCatalog.PitParameters.Select(p => View(p.Key, "Biểu thuế", $"Biểu thuế và giảm trừ gia cảnh TNCN từ {p.FromYear}{(p.ToYear is { } t ? $" đến {t}" : "")}", "TNCN", p.Basis, ["Year"], new(p.FromYear, 1, 1), p.ToYear is { } y ? new(y, 12, 31) : null, p.Note, p.Sources, p.Brackets.Count))];
    }

    /// <summary>Kế toán trưởng xác nhận đã đối chiếu đúng bản định nghĩa đang xem (băm) với văn bản gốc.</summary>
    public async Task VerifyFormAsync(SessionContext ctx, string key, string hash, string legalReference)
    {
        ctx.RequireAny(Permissions.TaxApprove, Permissions.ConfigManage);
        legalReference = TaxText.Required(legalReference, "văn bản gốc đã đối chiếu (số, ngày, phụ lục)", 500);
        if (TaxFormCatalog.HashOf(key) is not { } current) throw new DomainException(ErrorCodes.NotFound, "Mẫu không có trong danh mục.");
        if (current != hash) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Định nghĩa mẫu đã đổi so với bản đang xem; tải lại rồi đối chiếu lại.");
        await db.InTransactionAsync(async () =>
        {
            db.TaxFormVerifications.Add(new TaxFormVerification { Id = Ids.New(), CompanyId = ctx.CompanyId, FormKey = key, FormHash = hash, LegalReference = legalReference, VerifiedAt = clock.UtcNow, VerifiedBy = ctx.UserId });
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.form.verify", "tax_form", key, new { hash, legalReference });
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<TaxFormChoice>> ChoicesAsync(SessionContext ctx, string code, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var kind = TaxFormChooser.PeriodKind(from, to);
        var fallback = TaxFormChooser.Default(TaxFormCatalog.Forms, code, from, to);
        await Task.CompletedTask;
        return TaxFormCatalog.Forms.Where(f => f.Code == code && f.PeriodKinds.Contains(kind)).Select(f => { var (fit, m) = TaxFormChooser.Test(f, from, to); return new TaxFormChoice(f.Key, f.Circular, fit.ToString(), m, f.Key == fallback?.Key); }).ToList();
    }

    // ---------------- Xem ----------------

    public async Task<IReadOnlyList<TaxDossierRow>> ListAsync(SessionContext ctx, int year, string? taxType = null)
    {
        ctx.Require(Permissions.ReportView);
        TaxText.Year(year);
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var rows = await db.TaxDossiers.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId && d.PeriodFrom >= from && d.PeriodTo <= to && (taxType == null || d.TaxType == taxType)).ToListAsync();
        var names = await NamesAsync(rows.Select(r => (Guid?)r.PreparedBy));
        return rows.OrderByDescending(r => r.PeriodFrom).ThenBy(r => r.FormCode, StringComparer.Ordinal).ThenByDescending(r => r.SupplementNo).ThenByDescending(r => r.Attempt).Select(r => Row(r, names)).ToList();
    }

    private static TaxDossierRow Row(TaxDossier d, IReadOnlyDictionary<Guid, string> names) => new(d.Id, d.TaxType, d.FormCode, d.FormKey, TaxFormCatalog.Get(d.FormKey).Circular, d.PeriodFrom, d.PeriodTo, d.UnitScope, d.Kind.ToString(), d.SupplementNo, d.Attempt,
        d.Status.ToString(), d.SubmissionReference, d.SubmittedAt, names.GetValueOrDefault(d.PreparedBy, ""), d.PreparedAt, d.RowVersion);

    public async Task<TaxDossierView> GetAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.ReportView);
        var d = await LoadAsync(ctx, id, tracked: false);
        var form = TaxFormCatalog.Get(d.FormKey);
        var events = await db.TaxDossierEvents.AsNoTracking().Where(e => e.DossierId == id).OrderBy(e => e.At).ToListAsync();
        var names = await NamesAsync([d.PreparedBy, d.ReviewedBy, d.ApprovedBy, .. events.Select(e => (Guid?)e.By), .. d.Lines.Select(l => l.OverrideBy)]);
        var saved = d.Lines.ToDictionary(l => l.Code, StringComparer.Ordinal);
        var sameForm = TaxFormCatalog.HashOf(d.FormKey) == d.FormHash;
        var (lines, checks) = Recheck(form, d);
        var views = d.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var def = form.Indicators.FirstOrDefault(i => i.Code == l.Code);
            return new TaxDossierLineView(l.Code, l.Label, def?.KindOrAmount ?? "amount", def?.CanEdit ?? false, def?.Negative ?? false, def?.Formula ?? def?.Default, def?.Note, l.Computed, l.Amount,
                l.Entered && l.Computed is { } c && l.Amount is { } a ? a - c : null, l.Entered, l.OverrideReason, l.OverrideBy is { } o ? names.GetValueOrDefault(o) : null, l.SourceNote, lines.FirstOrDefault(x => x.Code == l.Code)?.Error);
        }).ToList();
        var verified = await IsVerifiedAsync(ctx, d);
        var blocking = new List<string>();
        if (!sameForm) blocking.Add("Định nghĩa mẫu trong phần mềm đã đổi sau khi lập hồ sơ này.");
        blocking.AddRange(views.Where(v => v.Error is not null).Select(v => $"[{v.Code}]: {v.Error}"));
        blocking.AddRange(checks.Where(c => c is { Passed: false, Blocking: true }).Select(c => c.Message));
        return new(Row(d, names), form.Title, verified, verified ? "Mẫu đã được kế toán trưởng đối chiếu. Phần mềm không ký, không gửi hồ sơ." : DraftLabel, d.FormReason, form.Note, form.Sources, d.SupplementReason, d.Note, d.PreviousId, d.DataHash,
            d.ReviewedBy is { } r ? names.GetValueOrDefault(r) : null, d.ReviewedAt, d.ApprovedBy is { } p ? names.GetValueOrDefault(p) : null, d.ApprovedAt, d.ReceiptReference, d.ReceivedAt, d.DecidedAt, d.DecisionNote,
            views, checks, blocking, events.Select(e => new TaxEventView(e.Action, e.Reference, e.Note, e.At, names.GetValueOrDefault(e.By, ""), e.DataHash)).ToList());
    }

    /// <summary>Kiểm tra lại số ĐANG LƯU của hồ sơ (không lấy lại số từ sổ).</summary>
    private static (IReadOnlyList<TaxLineValue>, IReadOnlyList<TaxCheckResult>) Recheck(TaxFormDefinition form, TaxDossier d)
    {
        var byCode = d.Lines.ToDictionary(l => l.Code, StringComparer.Ordinal);
        var sources = form.Indicators.Where(i => i.Source is not null).GroupBy(i => i.Source!).ToDictionary(g => g.Key, g => byCode.GetValueOrDefault(g.First().Code)?.Computed);
        return TaxFormEvaluator.Evaluate(form, sources, d.Lines.Where(l => l is { Entered: true, Amount: not null }).ToDictionary(l => TaxCodes.Normalize(l.Code), l => l.Amount!.Value));
    }

    /// <summary>Các mẫu, phụ lục mà công ty đã đối chiếu đúng bản định nghĩa hiện nay.</summary>
    internal async Task<IReadOnlySet<string>> VerifiedAsync(Guid companyId, IReadOnlyCollection<string> keys)
        => (await db.TaxFormVerifications.AsNoTracking().Where(v => v.CompanyId == companyId && keys.Contains(v.FormKey)).Select(v => new { v.FormKey, v.FormHash }).ToListAsync())
            .Where(v => TaxFormCatalog.HashOf(v.FormKey) == v.FormHash).Select(v => v.FormKey).ToHashSet(StringComparer.Ordinal);

    private async Task<bool> IsVerifiedAsync(SessionContext ctx, TaxDossier d)
        => TaxFormCatalog.HashOf(d.FormKey) == d.FormHash && await db.TaxFormVerifications.AnyAsync(v => v.CompanyId == ctx.CompanyId && v.FormKey == d.FormKey && v.FormHash == d.FormHash);

    /// <summary>So với hồ sơ trước cùng kỳ: chỉ tiêu nào đổi, ảnh hưởng số phải nộp và số chuyển kỳ sau.</summary>
    public async Task<TaxCompare?> CompareAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.ReportView);
        var d = await LoadAsync(ctx, id, tracked: false);
        if (d.PreviousId is not { } pid) return null;
        var p = await LoadAsync(ctx, pid, tracked: false);
        var (now, was) = (TaxFormCatalog.Get(d.FormKey), TaxFormCatalog.Get(p.FormKey));
        var after = d.Lines.ToDictionary(l => l.Code, l => l);
        var before = p.Lines.ToDictionary(l => l.Code, l => l);
        var same = d.FormKey == p.FormKey;
        // Hai mẫu khác nhau đánh số chỉ tiêu khác nhau: chỉ so số phải nộp và số chuyển kỳ, không so theo mã.
        var changes = !same ? [] : after.Keys.Union(before.Keys).Select(c => new TaxCompareLine(c, (after.GetValueOrDefault(c) ?? before[c]).Label, before.GetValueOrDefault(c)?.Amount, after.GetValueOrDefault(c)?.Amount,
            (after.GetValueOrDefault(c)?.Amount ?? 0) - (before.GetValueOrDefault(c)?.Amount ?? 0))).Where(c => c.Difference != 0).ToList();
        decimal Pay(TaxFormDefinition f, Dictionary<string, TaxDossierLine> l) { var n = l.ToDictionary(x => TaxCodes.Normalize(x.Key), x => x.Value.Amount ?? 0m); return TaxExpression.Evaluate(f.Payable, c => n[c]); }
        var (payBefore, payAfter) = (Pay(was, before), Pay(now, after));
        var (carryBefore, carryAfter) = (was.CarryForward is { } a ? before[a].Amount ?? 0 : (decimal?)null, now.CarryForward is { } b ? after[b].Amount ?? 0 : (decimal?)null);
        var effects = new List<string>();
        if (payAfter != payBefore) effects.Add(payAfter > payBefore ? $"Số thuế phải nộp tăng {(payAfter - payBefore).Vn()} đồng: kiểm tra tiền chậm nộp với cơ quan thuế." : $"Số thuế phải nộp giảm {(payBefore - payAfter).Vn()} đồng: có thể phát sinh số nộp thừa.");
        if (carryBefore is { } cb && carryAfter is { } ca && ca != cb)
            effects.Add($"Thuế còn được khấu trừ chuyển kỳ sau {(ca > cb ? "tăng" : "giảm")} {Math.Abs(ca - cb).Vn()} đồng. Phần mềm không tự sửa chỉ tiêu [22] của kỳ sau; phần chênh kê khai ở [{(ca > cb ? "38" : "37")}] của kỳ phát hiện sau khi hồ sơ bổ sung có hiệu lực.");
        if (effects.Count == 0) effects.Add("Không đổi số phải nộp và số chuyển kỳ sau.");
        if (d.Status != TaxDossierStatus.Accepted) effects.Add("Hồ sơ này chưa được cơ quan thuế chấp nhận nên số của hồ sơ trước vẫn đang có hiệu lực.");
        return new(p.Id, p.Kind == TaxDossierKind.Original ? $"Tờ khai lần đầu{(p.Attempt > 1 ? $" (lập lần {p.Attempt})" : "")}" : $"Khai bổ sung lần {p.SupplementNo}", same, changes, payBefore, payAfter, carryBefore, carryAfter, effects);
    }

    /// <summary>Số trên sổ hiện nay khác số lúc lập: hồ sơ đang lập thì cần tính lại, hồ sơ đã nộp thì xem có phải khai bổ sung không.</summary>
    public async Task<IReadOnlyList<TaxCompareLine>> BooksChangedAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.ReportView);
        var d = await LoadAsync(ctx, id, tracked: false);
        var form = TaxFormCatalog.Get(d.FormKey);
        var now = await SourcesAsync(ctx, d, form);
        var saved = d.Lines.ToDictionary(l => l.Code, StringComparer.Ordinal);
        return form.Indicators.Where(i => i.Source is not null && saved.ContainsKey(i.Code)).Select(i => (i, Was: saved[i.Code].Computed, Now: now[i.Source!].Value is { } v ? TaxFormEvaluator.Round(i, v) : (decimal?)null))
            .Where(x => x.Was != x.Now).Select(x => new TaxCompareLine(x.i.Code, x.i.Label, x.Was, x.Now, (x.Now ?? 0) - (x.Was ?? 0))).ToList();
    }

    /// <summary>So dự thảo với tệp XML do phần mềm kê khai kết xuất. Không lưu tệp, chỉ ghi lại băm và số chỉ tiêu lệch.</summary>
    public async Task<TaxXmlCompare> CompareXmlAsync(SessionContext ctx, Guid id, string xml)
    {
        ctx.Require(Permissions.ReportView);
        var x = TaxXmlReader.Read(xml);
        var d = await LoadAsync(ctx, id, tracked: false);
        var own = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.TaxCode).FirstAsync();
        string Digits(string? s) => string.Concat((s ?? "").Where(char.IsAsciiDigit));
        var warnings = new List<string>();
        if (x.TaxCode is null) warnings.Add("Tệp không có thẻ mã số thuế nên chưa kiểm tra được có đúng công ty này không.");
        else if (Digits(own).Length == 0) warnings.Add("Công ty chưa khai mã số thuế nên chưa kiểm tra được tệp.");
        else if (Digits(x.TaxCode) != Digits(own)) throw new DomainException(ErrorCodes.ValidationFailed, "Mã số thuế trong tệp khác mã số thuế của công ty đang mở.");
        warnings.Add($"Mã tờ khai trong tệp: {x.FormId ?? "không có"}, phiên bản {x.Version ?? "không có"}, kỳ {x.Period ?? "không có"}. Đối chiếu bằng mắt với mẫu {d.FormCode} và kỳ {d.PeriodFrom.Vn()} đến {d.PeriodTo.Vn()}.");
        if (x.Repeated.Count > 0) warnings.Add($"Bỏ qua các mã lặp nhiều dòng (bảng kê): {string.Join(", ", x.Repeated)}.");
        var mine = d.Lines.ToDictionary(l => TaxCodes.Normalize(l.Code), l => l);
        var foreign = x.Values.Keys.Where(k => !mine.ContainsKey(k)).Order(StringComparer.Ordinal).ToList();
        if (foreign.Count > 0) warnings.Add($"Tệp có mã không thuộc mẫu này: {string.Join(", ", foreign.Take(20))}.");
        var lines = mine.Where(m => x.Values.ContainsKey(m.Key) || m.Value.Amount is not (null or 0)).Select(m => new TaxXmlCompareLine(m.Value.Code, m.Value.Label, m.Value.Amount, x.Values.TryGetValue(m.Key, out var v) ? v : null, (x.Values.GetValueOrDefault(m.Key)) - (m.Value.Amount ?? 0))).ToList();
        await db.InTransactionAsync(async () =>
        {
            Log(ctx, d, "XmlCompared", TaxFormCatalog.Sha(xml), $"{lines.Count(l => l.Difference != 0)} chỉ tiêu lệch");
            await db.SaveChangesAsync();
        });
        return new(x.FormId, x.Version, x.Period, x.TaxCode, lines.Count(l => l.Difference == 0), lines.Where(l => l.Difference != 0).ToList(), warnings);
    }

    // ---------------- Lập ----------------

    public async Task<TaxDossierView> CreateAsync(SessionContext ctx, TaxDossierCreate input)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        ctx.Require(Permissions.ReportView);
        var form = TaxFormCatalog.Get(input.FormKey);
        var kind = TaxFormChooser.PeriodKind(input.PeriodFrom, input.PeriodTo);
        if (!form.PeriodKinds.Contains(kind)) throw new DomainException(ErrorCodes.ValidationFailed, $"Mẫu {form.Code} không dùng cho loại kỳ này.");
        var unit = TaxText.Optional(input.UnitScope, 50) ?? "";
        var reason = TaxText.Optional(input.FormReason, 500);
        var id = await db.InTransactionAsync(async () =>
        {
            var all = await db.TaxDossiers.AsNoTracking().Include(d => d.Lines).Where(d => d.CompanyId == ctx.CompanyId && d.FormCode == form.Code && d.UnitScope == unit && d.PeriodFrom <= input.PeriodTo && d.PeriodTo >= input.PeriodFrom).ToListAsync();
            bool Live(TaxDossier d) => d.Status is not (TaxDossierStatus.Rejected or TaxDossierStatus.Cancelled);
            if (all.FirstOrDefault(d => Live(d) && (d.PeriodFrom != input.PeriodFrom || d.PeriodTo != input.PeriodTo)) is { } other)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Đã có hồ sơ {form.Code} kỳ {other.PeriodFrom.Vn()} đến {other.PeriodTo.Vn()} trùng thời gian. Một kỳ chỉ kê khai theo tháng hoặc theo quý.");
            var same = all.Where(d => d.PeriodFrom == input.PeriodFrom && d.PeriodTo == input.PeriodTo).ToList();
            var entered = new List<TaxLineEntry>();
            TaxDossier? previous;
            int supplement = 0;
            if (input.Kind == TaxDossierKind.Supplementary)
            {
                previous = same.Where(d => d.IsFiled).OrderByDescending(d => d.SupplementNo).FirstOrDefault() ?? throw new DomainException(ErrorCodes.InvalidStateTransition, "Chưa có tờ khai lần đầu đã nộp của kỳ này trong phần mềm.");
                if (previous.Status != TaxDossierStatus.Accepted) throw new DomainException(ErrorCodes.InvalidStateTransition, "Hồ sơ trước chưa được ghi nhận là đã chấp nhận nên chưa lập khai bổ sung.");
                supplement = previous.SupplementNo + 1;
                TaxText.Required(input.SupplementReason, "lý do khai bổ sung", 500);
                if (previous.FormKey != form.Key && reason is null) throw new DomainException(ErrorCodes.ReasonRequired, $"Khai bổ sung dùng lại mẫu của hồ sơ trước ({previous.FormKey}); dùng mẫu khác phải ghi căn cứ.");
                if (previous.FormKey == form.Key) entered.AddRange(previous.Lines.Where(l => l.Entered).Select(l => new TaxLineEntry(l.Code, l.Amount, l.OverrideReason)));
            }
            else previous = same.Where(d => d.SupplementNo == 0 && d.Status == TaxDossierStatus.Rejected).OrderByDescending(d => d.Attempt).FirstOrDefault();
            if (same.FirstOrDefault(d => d.SupplementNo == supplement && Live(d)) is { } dup)
                throw new DomainException(ErrorCodes.DuplicateSource, dup.IsFiled ? "Kỳ này đã có tờ khai lần đầu đã nộp; lập khai bổ sung." : "Kỳ này đã có hồ sơ đang lập. Mở hồ sơ đó để làm tiếp.");
            var (fit, message) = TaxFormChooser.Test(form, input.PeriodFrom, input.PeriodTo);
            if (fit == TaxFormChooser.Fit.NotAllowed) throw new DomainException(ErrorCodes.ValidationFailed, message);
            if (fit == TaxFormChooser.Fit.NeedsReason && reason is null && previous?.FormKey != form.Key) throw new DomainException(ErrorCodes.ReasonRequired, message);
            var now = clock.UtcNow;
            var d = new TaxDossier
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, TaxType = form.TaxType, FormKey = form.Key, FormCode = form.Code, FormHash = TaxFormCatalog.HashOf(form.Key)!, FormReason = reason, PeriodKind = kind, PeriodFrom = input.PeriodFrom, PeriodTo = input.PeriodTo,
                UnitScope = unit, Kind = input.Kind, SupplementNo = supplement, Attempt = same.Where(x => x.SupplementNo == supplement).Select(x => x.Attempt).DefaultIfEmpty(0).Max() + 1, PreviousId = previous?.Id,
                SupplementReason = TaxText.Optional(input.SupplementReason, 500), Note = TaxText.Optional(input.Note, 1000), CreatedAt = now, CreatedBy = ctx.UserId, PreparedAt = now, PreparedBy = ctx.UserId,
            };
            db.TaxDossiers.Add(d);
            await FillAsync(ctx, d, form, entered);
            Log(ctx, d, "Created", null, d.SupplementReason);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.dossier.create", "tax_dossier", d.Id.ToString(), new { d.FormKey, d.PeriodFrom, d.PeriodTo, d.SupplementNo, d.Attempt });
            await db.SaveChangesAsync();
            return d.Id;
        });
        return await GetAsync(ctx, id);
    }

    /// <summary>Lưu số nhập tay (và lấy lại số mới nhất từ sổ). Gửi danh sách rỗng = chỉ tính lại.</summary>
    public async Task<TaxDossierView> SaveAsync(SessionContext ctx, Guid id, long rowVersion, IReadOnlyList<TaxLineEntry> entries, string? note)
    {
        ctx.RequireAny(Permissions.TaxPrepare, Permissions.ConfigManage);
        ctx.Require(Permissions.ReportView);
        await db.InTransactionAsync(async () =>
        {
            var d = await LoadAsync(ctx, id, tracked: true);
            Expect(d, rowVersion, TaxDossierStatus.Draft);
            var form = TaxFormCatalog.Get(d.FormKey);
            var merged = d.Lines.Where(l => l.Entered).ToDictionary(l => TaxCodes.Normalize(l.Code), l => new TaxLineEntry(l.Code, l.Amount, l.OverrideReason), StringComparer.Ordinal);
            if (entries.GroupBy(e => TaxCodes.Normalize(e.Code)).FirstOrDefault(g => g.Count() > 1) is { } dup) throw new DomainException(ErrorCodes.ValidationFailed, $"Chỉ tiêu [{dup.Key}] gửi hai lần.");
            foreach (var e in entries) { var c = TaxCodes.Normalize(e.Code); if (e.Amount is null) merged.Remove(c); else merged[c] = e; }
            if (note is not null) d.Note = TaxText.Optional(note, 1000);
            d.FormHash = TaxFormCatalog.HashOf(d.FormKey)!;
            await FillAsync(ctx, d, form, merged.Values.ToList());
            d.PreparedBy = ctx.UserId; d.PreparedAt = clock.UtcNow; d.RowVersion++;
            Log(ctx, d, "Saved", null, null);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.dossier.save", "tax_dossier", d.Id.ToString(), new { changed = entries.Select(e => e.Code), d.DataHash }, d.RowVersion);
            await db.SaveChangesAsync();
        });
        return await GetAsync(ctx, id);
    }

    private async Task FillAsync(SessionContext ctx, TaxDossier d, TaxFormDefinition form, IReadOnlyList<TaxLineEntry> entries)
    {
        var defs = form.Indicators.ToDictionary(i => TaxCodes.Normalize(i.Code), StringComparer.Ordinal);
        var typed = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var e in entries)
        {
            var c = TaxCodes.Normalize(e.Code);
            if (!defs.TryGetValue(c, out var def)) throw new DomainException(ErrorCodes.ValidationFailed, $"Mẫu {form.Code} của {form.Circular} không có chỉ tiêu [{e.Code}].");
            if (!def.CanEdit) throw new DomainException(ErrorCodes.ValidationFailed, $"[{def.Code}] tính theo công thức {def.Formula}, không nhập tay.");
            if (TaxFormEvaluator.Problem(def, e.Amount!.Value) is { } problem) throw new DomainException(ErrorCodes.ValidationFailed, problem);
            typed[c] = e.Amount.Value;
        }
        var sources = await SourcesAsync(ctx, d, form);
        var values = sources.ToDictionary(s => s.Key, s => s.Value.Value);
        var (lines, _) = TaxFormEvaluator.Evaluate(form, values, typed);
        var reasons = entries.ToDictionary(e => TaxCodes.Normalize(e.Code), e => TaxText.Optional(e.Reason, 500), StringComparer.Ordinal);
        var existing = d.Lines.ToDictionary(l => l.Code, StringComparer.Ordinal);
        for (var i = 0; i < form.Indicators.Count; i++)
        {
            var (def, v) = (form.Indicators[i], lines[i]);
            var c = TaxCodes.Normalize(def.Code);
            // Nhập đúng bằng số tính được thì không coi là sửa tay.
            var entered = typed.TryGetValue(c, out var t) && !(v.Computed == t);
            var needsReason = entered && (def.Source is not null || def.Default is not null);
            if (needsReason && reasons[c] is null) throw new DomainException(ErrorCodes.ReasonRequired, $"[{def.Code}] nhập {t.Vn()} khác số tính được ({(v.Computed is { } x ? x.Vn() : "chưa có")}): ghi lý do.");
            if (!existing.TryGetValue(def.Code, out var line)) { line = new TaxDossierLine { Id = Ids.New(), DossierId = d.Id, Code = def.Code }; db.TaxDossierLines.Add(line); if (!d.Lines.Contains(line)) d.Lines.Add(line); }
            var reason = entered ? reasons[c] : null;
            var by = !entered ? null : line.Entered && line.Amount == t && line.OverrideReason == reason ? line.OverrideBy : ctx.UserId;
            (line.LineNo, line.Label, line.Computed, line.Amount, line.Entered, line.OverrideReason, line.OverrideBy) = (i + 1, def.Label, v.Computed, v.Amount, entered, reason, by);
            line.SourceNote = def.Source is { } s ? sources.GetValueOrDefault(s)?.Note : null;
        }
        d.SourceHash = SourceHash(sources);
        d.DataHash = TaxFormCatalog.Sha(d.FormHash + "|" + d.SourceHash + "|" + string.Join(";", d.Lines.OrderBy(l => l.LineNo).Select(l => $"{l.Code}={F(l.Amount)}/{F(l.Computed)}/{l.OverrideReason}")));
    }

    private static string F(decimal? v) => v?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
    private static string SourceHash(Dictionary<string, TaxSourceValue> s) => TaxFormCatalog.Sha(string.Join(";", s.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={F(x.Value.Value)}")));

    private async Task<Dictionary<string, TaxSourceValue>> SourcesAsync(SessionContext ctx, TaxDossier d, TaxFormDefinition form)
    {
        var wanted = form.Indicators.Where(i => i.Source is not null).Select(i => i.Source!).Distinct().ToList();
        // Sổ chưa tách theo đơn vị phụ thuộc: khai riêng cho đơn vị thì không được lấy số toàn công ty.
        if (d.UnitScope != "") return wanted.ToDictionary(w => w, _ => new TaxSourceValue(null, $"Sổ chưa tách số liệu của đơn vị {d.UnitScope}; nhập tay và ghi nguồn."));
        var all = form.TaxType switch
        {
            "GTGT" => await VatSourcesAsync(ctx, d.PeriodFrom, d.PeriodTo),
            "TNCN" => await pit.SourcesAsync(ctx, d.PeriodFrom, d.PeriodTo),
            "TNDN" => await cit.SourcesAsync(ctx, d.PeriodFrom.Year),
            _ => [],
        };
        return wanted.ToDictionary(w => w, w => all.GetValueOrDefault(w) ?? new TaxSourceValue(null, "Chưa có nguồn số liệu."));
    }

    private async Task<Dictionary<string, TaxSourceValue>> VatSourcesAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        var s = await vat.SuggestDeclarationAsync(ctx, from, to);
        decimal Sum(TaxMeasure m, params decimal[] rates) => s.Where(x => x.Measure == m && x.VatRate is { } r && (rates.Length == 0 || rates.Contains(r))).Sum(x => x.Amount);
        var noRateIn = s.Where(x => x is { Measure: TaxMeasure.InputAmountBeforeVat, NotTaxed: true }).Sum(x => x.Amount);
        var odd = s.Where(x => x.Measure == TaxMeasure.OutputAmountBeforeVat && x.VatRate is { } r && r is not (0 or 5 or 8 or 10)).Select(x => x.VatRate!.Value).Distinct().ToList();
        const string basis = "Hóa đơn đã ghi sổ trong kỳ (Thuế GTGT → Bảng kê từ sổ).";
        TaxSourceValue Out(decimal v, string? extra = null) => odd.Count > 0 ? new(null, $"Có hóa đơn bán thuế suất lạ: {string.Join(", ", odd.Select(o => o.Vn() + "%"))}. Sửa hóa đơn hoặc nhập tay.") : new(v, basis + extra);
        return new()
        {
            ["VAT.CARRY"] = await CarryAsync(ctx, from),
            ["VAT.IN.NET"] = new(Sum(TaxMeasure.InputAmountBeforeVat), basis + (noRateIn != 0 ? $" Chưa gồm {noRateIn.Vn()} đồng hàng mua không ghi thuế suất." : "")),
            ["VAT.IN.TAX"] = new(Sum(TaxMeasure.InputVat), basis),
            ["VAT.OUT.KCT"] = Out(s.Where(x => x is { Measure: TaxMeasure.OutputAmountBeforeVat, NotTaxed: true }).Sum(x => x.Amount), " Gồm mọi hóa đơn bán không ghi thuế suất."),
            ["VAT.OUT.NET.0"] = Out(Sum(TaxMeasure.OutputAmountBeforeVat, 0)),
            ["VAT.OUT.NET.5"] = Out(Sum(TaxMeasure.OutputAmountBeforeVat, 5)), ["VAT.OUT.TAX.5"] = Out(Sum(TaxMeasure.OutputVat, 5)),
            ["VAT.OUT.NET.10"] = Out(Sum(TaxMeasure.OutputAmountBeforeVat, 8, 10), " Gồm cả thuế suất 8%."), ["VAT.OUT.TAX.10"] = Out(Sum(TaxMeasure.OutputVat, 8, 10), " Gồm cả thuế suất 8%."),
        };
    }

    /// <summary>[22] lấy từ [43] của tờ khai lần đầu kỳ liền trước đã được chấp nhận; không dùng số của hồ sơ chưa có hiệu lực hay của khai bổ sung.</summary>
    private async Task<TaxSourceValue> CarryAsync(SessionContext ctx, DateOnly from)
    {
        var last = from.AddDays(-1);
        var previous = await db.TaxDossiers.AsNoTracking().Include(d => d.Lines).Where(d => d.CompanyId == ctx.CompanyId && d.FormCode == "01/GTGT" && d.UnitScope == "" && d.PeriodTo == last && d.Status != TaxDossierStatus.Cancelled && d.Status != TaxDossierStatus.Rejected).ToListAsync();
        if (previous.FirstOrDefault(d => d.SupplementNo == 0) is { } p)
        {
            if (p.Status != TaxDossierStatus.Accepted) return new(null, $"Tờ khai kỳ {p.PeriodFrom.Vn()} đến {p.PeriodTo.Vn()} chưa được ghi nhận là đã chấp nhận.");
            return new(p.Lines.First(l => l.Code == "43").Amount ?? 0, $"[43] của tờ khai lần đầu kỳ {p.PeriodFrom.Vn()} đến {p.PeriodTo.Vn()}." + (previous.Any(d => d.SupplementNo > 0) ? " Kỳ đó có khai bổ sung: phần chênh khai ở [37] hoặc [38]." : ""));
        }
        var old = await db.TaxDeclarations.AsNoTracking().Include(d => d.Lines).FirstOrDefaultAsync(d => d.CompanyId == ctx.CompanyId && d.TaxType == "GTGT" && d.Status == DeclarationStatus.Filed && d.PeriodTo == last);
        return old?.Lines.FirstOrDefault(l => TaxCodes.Normalize(l.IndicatorCode) == "43") is { } line ? new(line.DeclaredAmount, $"[43] của số đã kê khai kỳ {old.PeriodFrom.Vn()} đến {old.PeriodTo.Vn()}.")
            : new(null, "Chưa có tờ khai kỳ liền trước trong phần mềm; nhập số theo tờ khai đã nộp.");
    }

    // ---------------- Các bước ----------------

    public Task<TaxDossierView> ReviewAsync(SessionContext ctx, Guid id, long rowVersion) => StepAsync(ctx, id, rowVersion, [Permissions.TaxReview, Permissions.ConfigManage], "Reviewed", null, null, async (d, distinct) =>
    {
        Expect(d, rowVersion, TaxDossierStatus.Draft);
        if (distinct && d.PreparedBy == ctx.UserId) throw new DomainException(ErrorCodes.SodViolation, "Người lập không được tự soát hồ sơ thuế của mình.");
        await ReadyAsync(ctx, d);
        (d.Status, d.ReviewedBy, d.ReviewedAt) = (TaxDossierStatus.Reviewed, ctx.UserId, clock.UtcNow);
    });

    public Task<TaxDossierView> ApproveAsync(SessionContext ctx, Guid id, long rowVersion) => StepAsync(ctx, id, rowVersion, [Permissions.TaxApprove, Permissions.ConfigManage], "Approved", null, null, async (d, distinct) =>
    {
        Expect(d, rowVersion, TaxDossierStatus.Reviewed);
        if (distinct && d.PreparedBy == ctx.UserId) throw new DomainException(ErrorCodes.SodViolation, "Người lập không được tự duyệt hồ sơ thuế của mình.");
        await ReadyAsync(ctx, d);
        await LockAppendicesAsync(ctx, d);
        (d.Status, d.ApprovedBy, d.ApprovedAt) = (TaxDossierStatus.Approved, ctx.UserId, clock.UtcNow);
    });

    /// <summary>Trả về bản nháp để sửa; phải soát và duyệt lại từ đầu.</summary>
    public Task<TaxDossierView> ReturnAsync(SessionContext ctx, Guid id, long rowVersion, string reason) => StepAsync(ctx, id, rowVersion, [Permissions.TaxReview, Permissions.TaxApprove, Permissions.ConfigManage], "Returned", null, TaxText.Required(reason, "lý do trả lại", 500), (d, _) =>
    {
        Expect(d, rowVersion, TaxDossierStatus.Reviewed, TaxDossierStatus.Approved);
        (d.Status, d.ReviewedBy, d.ReviewedAt, d.ApprovedBy, d.ApprovedAt) = (TaxDossierStatus.Draft, null, null, null, null);
        return Task.CompletedTask;
    });

    public Task<TaxDossierView> CancelAsync(SessionContext ctx, Guid id, long rowVersion, string reason) => StepAsync(ctx, id, rowVersion, [Permissions.TaxPrepare, Permissions.ConfigManage], "Cancelled", null, TaxText.Required(reason, "lý do hủy", 500), (d, _) =>
    {
        Expect(d, rowVersion, TaxDossierStatus.Draft, TaxDossierStatus.Reviewed, TaxDossierStatus.Approved);
        d.Status = TaxDossierStatus.Cancelled;
        return Task.CompletedTask;
    });

    /// <summary>Ghi lại việc người dùng đã nộp hồ sơ ở bên ngoài. Phần mềm không gửi gì đi.</summary>
    public Task<TaxDossierView> SubmitAsync(SessionContext ctx, Guid id, long rowVersion, string reference, DateTimeOffset at, string? note) => StepAsync(ctx, id, rowVersion, [Permissions.TaxResult, Permissions.ConfigManage], "Submitted", TaxText.Required(reference, "mã giao dịch hoặc số tham chiếu nộp", 100), TaxText.Optional(note, 500), async (d, _) =>
    {
        Expect(d, rowVersion, TaxDossierStatus.Approved);
        if (DateOnly.FromDateTime(at.UtcDateTime.AddHours(7)) <= d.PeriodFrom) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày nộp phải sau khi kỳ tính thuế bắt đầu.");
        Past(at);
        await ReadyAsync(ctx, d, checkBooks: false);
        if ((await LockedAsync(ctx.CompanyId, await GetAsync(ctx, id))).Count == 0) await LockAppendicesAsync(ctx, d);   // hồ sơ duyệt trước khi có chức năng khóa
        (d.Status, d.SubmissionReference, d.SubmittedAt, d.SubmittedBy) = (TaxDossierStatus.Submitted, reference.Trim(), at.UtcDateTime, ctx.UserId);
    });

    public Task<TaxDossierView> ReceiveAsync(SessionContext ctx, Guid id, long rowVersion, string reference, DateTimeOffset at, string? note) => StepAsync(ctx, id, rowVersion, [Permissions.TaxResult, Permissions.ConfigManage], "Received", TaxText.Required(reference, "số thông báo tiếp nhận", 100), TaxText.Optional(note, 500), (d, _) =>
    {
        Expect(d, rowVersion, TaxDossierStatus.Submitted);
        Past(at);
        if (at.UtcDateTime < d.SubmittedAt) throw new DomainException(ErrorCodes.ValidationFailed, "Thời điểm tiếp nhận không được trước thời điểm nộp.");
        (d.Status, d.ReceiptReference, d.ReceivedAt) = (TaxDossierStatus.Received, reference.Trim(), at.UtcDateTime);
        return Task.CompletedTask;
    });

    public Task<TaxDossierView> DecideAsync(SessionContext ctx, Guid id, long rowVersion, bool accepted, DateTimeOffset at, string note) => StepAsync(ctx, id, rowVersion, [Permissions.TaxResult, Permissions.ConfigManage], accepted ? "Accepted" : "Rejected", null, TaxText.Required(note, accepted ? "số thông báo chấp nhận" : "lý do không chấp nhận", 500), (d, _) =>
    {
        Expect(d, rowVersion, TaxDossierStatus.Submitted, TaxDossierStatus.Received);
        Past(at);
        if (at.UtcDateTime < (d.ReceivedAt ?? d.SubmittedAt)) throw new DomainException(ErrorCodes.ValidationFailed, "Thời điểm có kết quả không được trước thời điểm nộp, tiếp nhận.");
        (d.Status, d.DecidedAt, d.DecisionNote) = (accepted ? TaxDossierStatus.Accepted : TaxDossierStatus.Rejected, at.UtcDateTime, note.Trim());
        return Task.CompletedTask;
    });

    /// <summary>Xin phép xuất: kiểm quyền, ghi nhật ký rồi trả đúng số đang lưu. Hồ sơ đã hủy không xuất.</summary>
    public async Task<TaxDossierView> ExportAsync(SessionContext ctx, Guid id)
    {
        ctx.RequireAny(Permissions.TaxExport, Permissions.ConfigManage);
        ctx.Require(Permissions.DataExport);
        await db.InTransactionAsync(async () =>
        {
            var d = await LoadAsync(ctx, id, tracked: false);
            if (d.Status == TaxDossierStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, "Hồ sơ đã hủy, không xuất.");
            Log(ctx, d, "Exported", "Bảng tính Excel", null);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.dossier.export", "tax_dossier", id.ToString(), new { d.DataHash });
            await db.SaveChangesAsync();
        });
        return await GetAsync(ctx, id);
    }

    // ----------------

    private async Task<TaxDossierView> StepAsync(SessionContext ctx, Guid id, long rowVersion, string[] permissions, string action, string? reference, string? note, Func<TaxDossier, bool, Task> change)
    {
        ctx.RequireAny(permissions);
        ctx.Require(Permissions.ReportView);
        await db.InTransactionAsync(async () =>
        {
            var d = await LoadAsync(ctx, id, tracked: true);
            await change(d, await TaxText.DistinctAsync(db, ctx));
            d.RowVersion++;
            Log(ctx, d, action, reference, note);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.dossier." + action.ToLowerInvariant(), "tax_dossier", d.Id.ToString(), new { d.DataHash, reference, note }, d.RowVersion);
            await db.SaveChangesAsync();
        });
        return await GetAsync(ctx, id);
    }

    // ---------------- Khóa phụ lục ----------------

    private static readonly JsonSerializerOptions LockJson = new(JsonSerializerDefaults.Web);
    private static string PackageOf(string dossierHash, IEnumerable<(string Key, string Hash)> parts) => TaxFormCatalog.Sha(dossierHash + "|" + string.Join(";", parts.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Hash}")));

    /// <summary>Chụp mọi phụ lục của hồ sơ và ghép vân tay với tờ khai chính. Chạy trong giao dịch duyệt, trước khi đổi trạng thái.</summary>
    private async Task LockAppendicesAsync(SessionContext ctx, TaxDossier d)
    {
        if (d.UnitScope != "") return;   // đơn vị khai riêng không có phụ lục tính từ sổ
        var builder = new TaxAppendixBuilder(db, pit, cit);
        var forms = await builder.ApplicableAsync(ctx.CompanyId, d.FormKey, d.PeriodFrom.Year);
        if (forms.Count == 0) return;
        var view = await GetAsync(ctx, d.Id);
        var verified = await VerifiedAsync(ctx.CompanyId, forms.Select(f => f.Key).ToList());
        var parts = new List<(TaxAppendixDefinition Form, string Content, string Hash)>();
        foreach (var f in forms)
        {
            var content = JsonSerializer.Serialize(await builder.BuildAsync(ctx, view, f.Key, verified), LockJson);
            parts.Add((f, content, TaxFormCatalog.Sha(content)));
        }
        var package = PackageOf(d.DataHash, parts.Select(p => (p.Form.Key, p.Hash)));
        var round = (await db.TaxDossierAppendices.Where(x => x.DossierId == d.Id).MaxAsync(x => (int?)x.Round) ?? 0) + 1;
        db.TaxDossierAppendices.AddRange(parts.Select(p => new TaxDossierAppendix { Id = Ids.New(), CompanyId = ctx.CompanyId, DossierId = d.Id, Round = round, AppendixKey = p.Form.Key, Code = p.Form.Code, Content = p.Content, ContentHash = p.Hash,
            DossierHash = d.DataHash, PackageHash = package, TakenAt = clock.UtcNow, TakenBy = ctx.UserId }));
        Log(ctx, d, "AppendixLocked", string.Join(", ", parts.Select(p => p.Form.Code)), package);
        await db.SaveChangesAsync();
    }

    /// <summary>Phụ lục đã khóa của hồ sơ đang ở bước duyệt trở đi; rỗng khi hồ sơ còn lập, soát hoặc chưa có bản chụp. Vân tay không khớp thì dừng, không trả số.</summary>
    internal async Task<IReadOnlyDictionary<string, (TaxDossierAppendix Row, TaxAppendixView View)>> LockedAsync(Guid companyId, TaxDossierView d)
    {
        var none = new Dictionary<string, (TaxDossierAppendix, TaxAppendixView)>();
        if (Enum.Parse<TaxDossierStatus>(d.Head.Status) is < TaxDossierStatus.Approved or TaxDossierStatus.Cancelled) return none;
        var rows = await db.TaxDossierAppendices.AsNoTracking().Where(x => x.CompanyId == companyId && x.DossierId == d.Head.Id).ToListAsync();
        if (rows.Count == 0) return none;
        rows = rows.Where(x => x.Round == rows.Max(r => r.Round)).ToList();
        if (rows.Any(r => r.DossierHash != d.DataHash || TaxFormCatalog.Sha(r.Content) != r.ContentHash || r.PackageHash != PackageOf(r.DossierHash, rows.Select(x => (x.AppendixKey, x.ContentHash)))))
            throw new DomainException(ErrorCodes.LedgerImmutable, "Phụ lục đã khóa không khớp dấu vân tay: dữ liệu bị đổi ngoài phần mềm. Dừng xuất, nộp và khôi phục từ bản sao lưu.");
        return rows.ToDictionary(r => r.AppendixKey, r => (r, Plain(JsonSerializer.Deserialize<TaxAppendixView>(r.Content, LockJson)!)), StringComparer.Ordinal);
    }

    /// <summary>Ô bảng kê đọc lại từ JSON về đúng kiểu số, chữ, đánh dấu như lúc mới tính.</summary>
    private static TaxAppendixView Plain(TaxAppendixView v) => v with
    {
        Sections = v.Sections.Select(s => s with
        {
            Rows = s.Rows.Select(r => (IReadOnlyDictionary<string, object?>)r.ToDictionary(c => c.Key, c => c.Value is not JsonElement e ? c.Value : e.ValueKind switch
            { JsonValueKind.Number => e.GetDecimal(), JsonValueKind.True => true, JsonValueKind.False => false, JsonValueKind.String => e.GetString(), _ => (object?)null })).ToList(),
        }).ToList(),
    };

    /// <summary>Đủ số, qua mọi kiểm tra chặn, đúng định nghĩa mẫu, và sổ chưa đổi từ lúc lập.</summary>
    private async Task ReadyAsync(SessionContext ctx, TaxDossier d, bool checkBooks = true)
    {
        var form = TaxFormCatalog.Get(d.FormKey);
        if (TaxFormCatalog.HashOf(d.FormKey) != d.FormHash) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Định nghĩa mẫu đã đổi sau khi lập; trả hồ sơ về bản nháp và tính lại.");
        var (lines, checks) = Recheck(form, d);
        var errors = lines.Where(l => l.Error is not null).Select(l => $"[{l.Code}] {l.Error}").Concat(checks.Where(c => c is { Passed: false, Blocking: true }).Select(c => c.Message)).ToList();
        if (errors.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Hồ sơ còn {errors.Count} lỗi: {string.Join(" ", errors.Take(3))}");
        if (checkBooks && SourceHash(await SourcesAsync(ctx, d, form)) != d.SourceHash) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số trên sổ đã đổi sau khi lập hồ sơ. Trả về bản nháp, bấm Tính lại rồi soát số mới.");
    }

    private static void Expect(TaxDossier d, long rowVersion, params TaxDossierStatus[] allowed)
    {
        TaxText.Version(d.RowVersion, rowVersion);
        if (!allowed.Contains(d.Status)) throw new DomainException(d.IsFiled ? ErrorCodes.LedgerImmutable : ErrorCodes.InvalidStateTransition, d.IsFiled ? "Hồ sơ đã nộp không sửa được; khai bổ sung bằng hồ sơ mới." : "Trạng thái hiện tại của hồ sơ không cho phép bước này.");
    }

    private void Past(DateTimeOffset at) { if (at.UtcDateTime > clock.UtcNow.AddMinutes(5)) throw new DomainException(ErrorCodes.ValidationFailed, "Thời điểm không được ở tương lai."); }

    /// <summary>Ghi nhật ký của hồ sơ cho phụ lục: chỉ mã phụ lục và dấu vân tay, không ghi tên hay số của từng người.</summary>
    internal async Task LogAppendixAsync(SessionContext ctx, Guid id, string reference, string? hash)
    {
        ctx.RequireAny(Permissions.TaxExport, Permissions.ConfigManage);
        ctx.Require(Permissions.DataExport);
        await db.InTransactionAsync(async () =>
        {
            var d = await LoadAsync(ctx, id, tracked: false);
            if (d.Status == TaxDossierStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, "Hồ sơ đã hủy, không xuất.");
            Log(ctx, d, "Exported", reference, hash);
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.dossier.export", "tax_dossier", id.ToString(), new { reference, d.DataHash });
            await db.SaveChangesAsync();
        });
    }

    private void Log(SessionContext ctx, TaxDossier d, string action, string? reference, string? note) => db.TaxDossierEvents.Add(new TaxDossierEvent { Id = Ids.New(), CompanyId = ctx.CompanyId, DossierId = d.Id, Action = action, DataHash = d.DataHash, Reference = reference, Note = note, At = clock.UtcNow, By = ctx.UserId });

    private async Task<TaxDossier> LoadAsync(SessionContext ctx, Guid id, bool tracked)
    {
        var q = db.TaxDossiers.Include(d => d.Lines).Where(d => d.Id == id && d.CompanyId == ctx.CompanyId);
        return await (tracked ? q : q.AsNoTracking()).FirstOrDefaultAsync() ?? throw new DomainException(ErrorCodes.NotFound, "Hồ sơ thuế không tồn tại.");
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids)
    {
        var list = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }
}
