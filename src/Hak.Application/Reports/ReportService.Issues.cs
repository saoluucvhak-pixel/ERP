using System.Text.Json;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

/// <summary>Lần phát hành của một bộ đã chốt. <paramref name="BooksChanged"/>: sau khi phát hành có bút toán ghi thêm vào kỳ, hoặc có kỳ được mở lại.</summary>
public sealed record PackageIssue(Guid Id, int IssueNo, bool InForce, string ContentSha256, string? Reason, IReadOnlyList<string> Points, string Explanation, DateTime IssuedAt, string IssuedBy, bool BooksChanged);

/// <summary><paramref name="Blocking"/>: phải xử lý xong mới phát hành được. <paramref name="Points"/>: phát hành được nhưng phải giải trình. <paramref name="Replaces"/>: bản đang hiệu lực của đúng loại bộ và kỳ này, sẽ bị thay thế.</summary>
public sealed record IssueReview(IReadOnlyList<string> Blocking, IReadOnlyList<string> Points, string ContentSha256, PackageIssue? Replaces, string Fingerprint);

/// <summary>
/// Phát hành bộ báo cáo chính thức. Khác bản chốt nội bộ: chỉ phát hành đúng một bộ đã chốt, khi mọi mẫu đã xác minh, mọi kỳ đến ngày lập đã khóa, đủ mẫu bắt buộc,
/// phần lời đã duyệt, mã băm còn nguyên và số tính lại từ sổ vẫn bằng số đã chốt. Bản đã phát hành chỉ thay được bằng bản sau có lý do.
/// </summary>
public sealed partial class ReportService
{
    /// <summary>Rà điều kiện phát hành một bộ đã chốt. Không lưu gì.</summary>
    public async Task<IssueReview> ReviewIssueAsync(SessionContext ctx, Guid packageId)
    {
        ctx.Require(Permissions.ReportView);
        var (_, review, distinct) = await ReviewIssueCoreAsync(ctx, packageId);
        return distinct is null ? review : review with { Blocking = [.. review.Blocking, distinct] };
    }

    public async Task<ReportIssue> IssuePackageAsync(SessionContext ctx, Guid packageId, string fingerprint, string? reason, string? explanation)
    {
        ctx.Require(Permissions.PeriodLock);
        return await db.InTransactionAsync(async () =>
        {
            var (p, review, distinct) = await ReviewIssueCoreAsync(ctx, packageId);
            if (review.Blocking.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chưa phát hành được. " + string.Join(" ", review.Blocking));
            if (distinct is not null) throw new DomainException(ErrorCodes.SodViolation, distinct);
            if (!string.Equals(fingerprint, review.Fingerprint, StringComparison.OrdinalIgnoreCase))
                throw new DomainException(ErrorCodes.ConcurrencyConflict, "Điều kiện phát hành đã khác lúc xem (có người vừa phát hành bản khác hoặc thay đổi thiết lập). Xem lại rồi mới phát hành.");
            if (review.Replaces is { } old && string.IsNullOrWhiteSpace(reason))
                throw new DomainException(ErrorCodes.ReasonRequired, $"Kỳ này đã có bản phát hành lần {old.IssueNo}. Ghi rõ lý do phát hành bản thay thế.");
            if (review.Points.Count > 0 && string.IsNullOrWhiteSpace(explanation))
                throw new DomainException(ErrorCodes.ReasonRequired, "Ghi giải trình cho các điểm còn thiếu trước khi phát hành: " + string.Join(" ", review.Points));
            var issue = new ReportIssue
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, PackageId = p.Id, IssueNo = (review.Replaces?.IssueNo ?? 0) + 1, PackageType = p.PackageType, FromDate = p.FromDate, ToDate = p.ToDate,
                ContentSha256 = review.ContentSha256, ReplacesIssueId = review.Replaces?.Id, Reason = review.Replaces is null ? null : reason!.Trim(),
                PointsJson = JsonSerializer.Serialize(review.Points, Json), Explanation = explanation?.Trim() ?? "", IssuedAt = clock.UtcNow, IssuedBy = ctx.UserId,
            };
            db.ReportIssues.Add(issue);
            await audit.AppendAsync(ctx.CompanyId, ctx, "report.issue", "report_issue", issue.Id.ToString(),
                new { issue.PackageId, issue.IssueNo, issue.PackageType, issue.FromDate, issue.ToDate, issue.ContentSha256, issue.ReplacesIssueId, issue.Reason, review.Points, issue.Explanation });
            await db.SaveChangesAsync();
            return issue;
        });
    }

    /// <summary>Mã chung của cả bộ: từng mẫu đúng phiên bản và mã băm, cùng phần lời. Hai bộ có cùng nội dung cho cùng mã.</summary>
    private static string ContentHash(ReportPackage p, IEnumerable<ReportSnapshot> parts) => Hash(JsonSerializer.Serialize(new
    {
        p.PackageType, p.ToTaxOffice, p.Regime, p.FromDate, p.ToDate, p.NarrativesSha256,
        forms = parts.OrderBy(x => x.DefinitionCode, StringComparer.Ordinal).Select(x => new { x.DefinitionCode, x.DefinitionVersion, x.CompareFrom, x.CompareTo, x.Sha256 }),
    }, Json));

    private async Task<(ReportPackage Package, IssueReview Review, string? Distinct)> ReviewIssueCoreAsync(SessionContext ctx, Guid packageId)
    {
        var p = await db.ReportPackages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == packageId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Bộ báo cáo đã chốt không tồn tại.");
        var parts = await db.ReportSnapshots.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.PackageId == packageId).ToListAsync();
        var stop = new List<string>(); IReadOnlyList<string> points = [];
        var content = ContentHash(p, parts);
        var issues = await IssuesAsync(ctx.CompanyId);
        if (issues.TryGetValue(packageId, out var own)) stop.Add($"Bộ này đã phát hành (lần {own.IssueNo}).");
        var sameKey = await db.ReportPackages.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.PackageType == p.PackageType && x.FromDate == p.FromDate && x.ToDate == p.ToDate).Select(x => x.Id).ToListAsync();
        var current = issues.Where(x => sameKey.Contains(x.Key) && x.Value.InForce).Select(x => x.Value).FirstOrDefault();
        if (own is null && current?.ContentSha256 == content) stop.Add($"Nội dung giống hệt bản phát hành lần {current.IssueNo}; không cần bản thay thế.");
        if (!Enum.TryParse<StatementPackageType>(p.PackageType, out var type)) stop.Add("Bộ chỉ gồm mẫu quản trị, không phát hành làm báo cáo tài chính.");
        else
        {
            var regime = await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, p.ToDate);
            if (regime.Code != p.Regime) stop.Add($"Bộ chốt theo chế độ {p.Regime}, nay kỳ này áp dụng {regime.Code}.");
            var narratives = await NarrativesAsync(ctx.CompanyId, p.FromDate, p.ToDate);
            var forms = parts.Select(x => new PackageForm(x.DefinitionId, x.DefinitionCode, x.DefinitionVerified)).ToList();
            var review = await ReviewPackageAsync(ctx.CompanyId, regime, forms, p.FromDate, p.ToDate, type, p.ToTaxOffice,
                parts.Where(x => x.CompareTo is null && NeedsComparison(regime.Statements?.FormOf(type, x.DefinitionCode))).Select(x => x.DefinitionCode).ToList(), narratives);
            stop.AddRange(review.Blocking); stop.AddRange(review.Gaps.Except(review.Points)); points = review.Points;
            if (HashOf(narratives) != p.NarrativesSha256) stop.Add("Phần lời thuyết minh đã sửa hoặc duyệt lại sau khi chốt; chốt bộ mới.");
        }
        if (parts.Any(x => !x.PeriodsLocked) && !stop.Any(t => t.StartsWith("Kỳ kế toán chưa khóa", StringComparison.Ordinal))) stop.Add("Bộ được chốt khi kỳ kế toán chưa khóa hết; chốt lại sau khóa sổ.");
        // Số dư cuối kỳ gồm mọi bút toán từ trước, nên kỳ còn mở trước ngày bắt đầu báo cáo cũng làm số thay đổi được.
        var open = await db.AccountingPeriods.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.StartDate < p.FromDate && x.Status != PeriodStatus.Locked).OrderBy(x => x.StartDate).Select(x => new { x.StartDate, x.EndDate }).ToListAsync();
        if (open.Count > 0) stop.Add($"Còn {open.Count} kỳ trước kỳ báo cáo chưa khóa (từ {open[0].StartDate.Vn()} đến {open[^1].EndDate.Vn()}).");
        if (Hash(p.NarrativesJson) != p.NarrativesSha256 || parts.Any(x => Hash(x.ResultJson) != x.Sha256)) stop.Add("Mã băm của bộ không khớp nội dung đã lưu; dữ liệu đã bị thay đổi sau khi chốt.");
        else foreach (var x in parts.OrderBy(x => x.DefinitionCode, StringComparer.Ordinal))
        {
            var run = await RunAsync(ctx, x.DefinitionId, x.FromDate, x.ToDate, x.CompareFrom, x.CompareTo);
            if (run.HasErrors || !run.ChecksPassed) stop.Add($"{x.DefinitionCode}: tính lại từ sổ thì còn chỉ tiêu lỗi hoặc không đạt kiểm tra cân đối.");
            else if (ResultHash(run) != x.Sha256) stop.Add($"{x.DefinitionCode}: tính lại từ sổ không còn bằng bản đã chốt; chốt bộ mới.");
        }
        var distinct = p.CreatedBy == ctx.UserId && await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.RequireDistinctApprover).FirstAsync()
            ? "Công ty đang bật quy trình hai người: người chốt bộ không được tự phát hành. Nhờ người khác có quyền khóa kỳ, hoặc đổi ở Thiết lập, tab Quy trình duyệt." : null;
        return (p, new IssueReview(stop, points, content, own is null ? current : null, Hash(JsonSerializer.Serialize(new { content, points, replaces = current?.Id }, Json))), distinct);
    }

    /// <summary>Lần phát hành theo mã bộ.</summary>
    private async Task<Dictionary<Guid, PackageIssue>> IssuesAsync(Guid companyId)
    {
        var rows = await (from i in db.ReportIssues.AsNoTracking() join u in db.Users on i.IssuedBy equals u.Id where i.CompanyId == companyId
                          select new { i, u.FullName, Replaced = db.ReportIssues.Any(o => o.ReplacesIssueId == i.Id),
                              Changed = db.JournalEntries.Any(e => e.CompanyId == companyId && e.PostingDate <= i.ToDate && e.PostedAt > i.IssuedAt) || db.AccountingPeriods.Any(a => a.CompanyId == companyId && a.StartDate <= i.ToDate && a.Status != PeriodStatus.Locked) }).ToListAsync();
        return rows.ToDictionary(r => r.i.PackageId, r => new PackageIssue(r.i.Id, r.i.IssueNo, !r.Replaced, r.i.ContentSha256, r.i.Reason, JsonSerializer.Deserialize<List<string>>(r.i.PointsJson, Json)!, r.i.Explanation, r.i.IssuedAt, r.FullName, r.Changed));
    }
}
