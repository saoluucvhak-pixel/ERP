using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Hak.Data;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

public sealed record NarrativeInput(DateOnly FromDate, DateOnly ToDate, string Section, string Title, string? Content = null, string? ResponsiblePerson = null, string? SourceReference = null,
    string? RelatedLines = null, bool ReviewedAfterCarry = false);
public sealed record NarrativeRow(Guid Id, string Section, string Title, string Content, string? ResponsiblePerson, string? SourceReference, string? RelatedLines, int Version, string Status,
    bool CarriedOver, bool ReviewedAfterCarry, string CreatedByName, string? ApprovedByName, DateTime? ApprovedAt, long RowVersion);
public sealed record NarrativeOutlineItem(string Section, string Title);

/// <summary>
/// Phần văn bản của thuyết minh báo cáo tài chính (BC06). Đề mục do doanh nghiệp nhập từ khung của mẫu đang áp dụng, phần mềm không dựng sẵn nội dung pháp lý.
/// Chép từ kỳ trước chỉ tạo bản nháp có đánh dấu, phải đọc lại rồi người khác duyệt.
/// </summary>
public sealed class ReportNarrativeService(HakDbContext db, AuditService audit, IClock clock)
{
    public async Task<IReadOnlyList<NarrativeRow>> ListAsync(SessionContext ctx, DateOnly from, DateOnly to, bool includeOld = false)
    {
        ctx.Require(Permissions.ReportView);
        var rows = await db.ReportNarratives.AsNoTracking().Where(n => n.CompanyId == ctx.CompanyId && n.FromDate == from && n.ToDate == to && (includeOld || n.Status != ReportNarrativeStatus.Superseded)).ToListAsync();
        var ids = rows.SelectMany(r => new[] { r.UpdatedBy ?? r.CreatedBy, r.ApprovedBy ?? r.CreatedBy }).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return rows.OrderBy(r => SortKey(r.Section), StringComparer.Ordinal).ThenByDescending(r => r.Version).Select(r => new NarrativeRow(r.Id, r.Section, r.Title, r.Content, r.ResponsiblePerson, r.SourceReference,
            r.RelatedLines, r.Version, r.Status.ToString(), r.CarriedFromId is not null, r.ReviewedAfterCarry, names.GetValueOrDefault(r.UpdatedBy ?? r.CreatedBy, ""),
            r.ApprovedBy is { } a ? names.GetValueOrDefault(a, "") : null, r.ApprovedAt, r.RowVersion)).ToList();
    }

    /// <summary>Tạo hoặc sửa bản nháp của một mục. Mục đang có bản đã duyệt thì tạo phiên bản sau, bản đã duyệt giữ nguyên hiệu lực cho đến khi phiên bản sau được duyệt.</summary>
    public async Task<NarrativeRow> SaveAsync(SessionContext ctx, NarrativeInput input, long? rowVersion)
    {
        ctx.Require(Permissions.CatalogManage);
        var section = Required(input.Section, "đề mục", 30).ToUpperInvariant();
        var title = Required(input.Title, "tên mục", 300);
        Period(input.FromDate, input.ToDate);
        await db.InTransactionAsync(async () =>
        {
            var all = await db.ReportNarratives.Where(n => n.CompanyId == ctx.CompanyId && n.FromDate == input.FromDate && n.ToDate == input.ToDate && n.Section == section).ToListAsync();
            var draft = all.FirstOrDefault(n => n.Status == ReportNarrativeStatus.Draft);
            if (draft is null)
            {
                if (rowVersion is not null) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Bản nháp này không còn; tải lại để xem bản mới nhất.");
                draft = new ReportNarrative { Id = Ids.New(), CompanyId = ctx.CompanyId, FromDate = input.FromDate, ToDate = input.ToDate, Section = section, Version = all.Count == 0 ? 1 : all.Max(n => n.Version) + 1, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
                db.ReportNarratives.Add(draft);
            }
            else
            {
                if (rowVersion is null) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Mục {section} đã có bản nháp; mở bản đó để sửa.");
                if (rowVersion != draft.RowVersion) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Mục này vừa được người khác sửa; tải lại rồi nhập tiếp.");
                draft.UpdatedAt = clock.UtcNow; draft.UpdatedBy = ctx.UserId; draft.RowVersion++;
            }
            draft.Title = title; draft.Content = (input.Content ?? "").Trim();
            draft.ResponsiblePerson = Trim(input.ResponsiblePerson, 200); draft.SourceReference = Trim(input.SourceReference, 500); draft.RelatedLines = Trim(input.RelatedLines, 200);
            draft.ReviewedAfterCarry = draft.CarriedFromId is not null && input.ReviewedAfterCarry;
            await audit.AppendAsync(ctx.CompanyId, ctx, "report.narrative.save", "report_narrative", draft.Id.ToString(), new { section, draft.Version }, draft.RowVersion);
            await db.SaveChangesAsync();
        });
        return (await ListAsync(ctx, input.FromDate, input.ToDate)).First(r => r.Section == section && r.Status == nameof(ReportNarrativeStatus.Draft));
    }

    /// <summary>Thêm các đề mục còn thiếu của kỳ (từ khung của mẫu do người dùng chọn). Mục đã có thì giữ nguyên.</summary>
    public async Task<int> AddOutlineAsync(SessionContext ctx, DateOnly from, DateOnly to, IReadOnlyList<NarrativeOutlineItem> items)
    {
        ctx.Require(Permissions.CatalogManage);
        Period(from, to);
        if (items.Count is 0 or > 500) throw new DomainException(ErrorCodes.ValidationFailed, "Khung thuyết minh cần từ 1 đến 500 mục.");
        var clean = items.Select(i => (Section: Required(i.Section, "đề mục", 30).ToUpperInvariant(), Title: Required(i.Title, "tên mục", 300))).ToList();
        if (clean.GroupBy(i => i.Section).FirstOrDefault(g => g.Count() > 1) is { } dup) throw new DomainException(ErrorCodes.ValidationFailed, $"Đề mục {dup.Key} lặp lại trong khung.");
        var added = 0;
        await db.InTransactionAsync(async () =>
        {
            var have = (await db.ReportNarratives.Where(n => n.CompanyId == ctx.CompanyId && n.FromDate == from && n.ToDate == to).Select(n => n.Section).ToListAsync()).ToHashSet(StringComparer.Ordinal);
            var missing = clean.Where(i => !have.Contains(i.Section)).ToList();
            foreach (var i in missing)
                db.ReportNarratives.Add(new ReportNarrative { Id = Ids.New(), CompanyId = ctx.CompanyId, FromDate = from, ToDate = to, Section = i.Section, Title = i.Title, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
            added = missing.Count;
            if (added > 0) await audit.AppendAsync(ctx.CompanyId, ctx, "report.narrative.outline", "report_narrative", $"{from:yyyy-MM-dd}..{to:yyyy-MM-dd}", new { added });
            await db.SaveChangesAsync();
        });
        return added;
    }

    /// <summary>Chép nội dung đã duyệt của kỳ trước thành bản nháp của kỳ này, chỉ cho các mục chưa có hoặc còn trống. Không bao giờ chép sẵn trạng thái duyệt.</summary>
    public async Task<int> CarryOverAsync(SessionContext ctx, DateOnly sourceFrom, DateOnly sourceTo, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.CatalogManage);
        Period(from, to);
        if (sourceFrom == from && sourceTo == to) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ nguồn phải khác kỳ đang lập.");
        var copied = 0;
        await db.InTransactionAsync(async () =>
        {
            copied = 0;
            var source = await db.ReportNarratives.AsNoTracking().Where(n => n.CompanyId == ctx.CompanyId && n.FromDate == sourceFrom && n.ToDate == sourceTo && n.Status == ReportNarrativeStatus.Approved).ToListAsync();
            if (source.Count == 0) throw new DomainException(ErrorCodes.NotFound, "Kỳ nguồn chưa có mục thuyết minh nào đã duyệt.");
            var target = await db.ReportNarratives.Where(n => n.CompanyId == ctx.CompanyId && n.FromDate == from && n.ToDate == to).ToListAsync();
            foreach (var s in source)
            {
                var own = target.Where(t => t.Section == s.Section).ToList();
                var draft = own.FirstOrDefault(t => t.Status == ReportNarrativeStatus.Draft);
                if (own.Count > 0 && (draft is null || draft.Content != "")) continue;
                if (draft is null) db.ReportNarratives.Add(draft = new ReportNarrative { Id = Ids.New(), CompanyId = ctx.CompanyId, FromDate = from, ToDate = to, Section = s.Section, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
                else { draft.UpdatedAt = clock.UtcNow; draft.UpdatedBy = ctx.UserId; draft.RowVersion++; }
                (draft.Title, draft.Content, draft.ResponsiblePerson, draft.SourceReference, draft.RelatedLines, draft.CarriedFromId, draft.ReviewedAfterCarry) =
                    (s.Title, s.Content, s.ResponsiblePerson, s.SourceReference, s.RelatedLines, s.Id, false);
                copied++;
            }
            if (copied > 0) await audit.AppendAsync(ctx.CompanyId, ctx, "report.narrative.carry", "report_narrative", $"{from:yyyy-MM-dd}..{to:yyyy-MM-dd}", new { copied, sourceFrom, sourceTo });
            await db.SaveChangesAsync();
        });
        return copied;
    }

    public async Task ApproveAsync(SessionContext ctx, Guid id, long rowVersion)
    {
        ctx.Require(Permissions.PeriodLock);
        await db.InTransactionAsync(async () =>
        {
            var n = await db.ReportNarratives.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Mục thuyết minh không tồn tại.");
            if (n.Status != ReportNarrativeStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ duyệt được bản nháp.");
            if (n.RowVersion != rowVersion) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Nội dung vừa thay đổi; đọc lại bản mới nhất trước khi duyệt.");
            if (n.Content == "") throw new DomainException(ErrorCodes.ValidationFailed, "Mục chưa có nội dung. Không phát sinh thì ghi rõ là không phát sinh.");
            if (n.CarriedFromId is not null && !n.ReviewedAfterCarry) throw new DomainException(ErrorCodes.ValidationFailed, "Nội dung chép từ kỳ trước: người lập phải đọc lại, sửa cho đúng kỳ này và đánh dấu đã rà trước khi duyệt.");
            var distinct = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.RequireDistinctApprover).FirstAsync();
            if (distinct && (n.UpdatedBy ?? n.CreatedBy) == ctx.UserId) throw new DomainException(ErrorCodes.SodViolation, "Người soạn không được tự duyệt mục thuyết minh của mình.");
            foreach (var old in await db.ReportNarratives.Where(x => x.CompanyId == ctx.CompanyId && x.FromDate == n.FromDate && x.ToDate == n.ToDate && x.Section == n.Section && x.Status == ReportNarrativeStatus.Approved).ToListAsync())
            { old.Status = ReportNarrativeStatus.Superseded; old.RowVersion++; }
            n.Status = ReportNarrativeStatus.Approved; n.ApprovedAt = clock.UtcNow; n.ApprovedBy = ctx.UserId; n.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "report.narrative.approve", "report_narrative", n.Id.ToString(), new { n.Section, n.Version }, n.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    private static void Period(DateOnly from, DateOnly to) { if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Kỳ báo cáo không hợp lệ."); }
    private static string Required(string? text, string what, int max)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t.Length > max) throw new DomainException(ErrorCodes.ValidationFailed, $"Nhập {what} (tối đa {max} ký tự).");
        return t;
    }
    private static string? Trim(string? text, int max)
    {
        var t = (text ?? "").Trim();
        if (t.Length > max) throw new DomainException(ErrorCodes.ValidationFailed, $"Nội dung quá {max} ký tự.");
        return t.Length == 0 ? null : t;
    }

    /// <summary>I.1 trước I.2 trước I.10, II sau I, V trước IX: đổi chữ số La Mã đầu mục và số thứ tự thành chuỗi cùng độ dài.</summary>
    internal static string SortKey(string section) => string.Concat(section.Split('.').Select((p, i) =>
        int.TryParse(p, out var n) ? n.ToString("0000") + "." : i == 0 && Roman(p) is > 0 and var r ? r.ToString("0000") + "." : p + "."));

    private static int Roman(string s)
    {
        var total = 0; var last = 0;
        foreach (var c in s.Reverse())
        {
            var v = c switch { 'I' => 1, 'V' => 5, 'X' => 10, 'L' => 50, _ => 0 };
            if (v == 0) return 0;
            if (v < last) total -= v; else { total += v; last = v; }
        }
        return total;
    }
}
