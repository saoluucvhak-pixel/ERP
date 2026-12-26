using Hak.Application.Regime;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

/// <param name="Options">Các nhãn mà công thức của mẫu có xét ở đầu tài khoản này.</param>
/// <param name="Forms">Mã các mẫu có xét.</param>
/// <param name="Untagged">Tài khoản chưa mang nhãn nào trong số đó. Không gắn vẫn có thể đúng (ví dụ khoản phải thu ngắn hạn), nên đây là danh sách để rà, không phải lỗi.</param>
public sealed record AccountTagReview(Guid AccountId, string Code, IReadOnlyList<string> Options, IReadOnlyList<string> Forms, bool Untagged);
public sealed record ReportTagReview(string Regime, IReadOnlyList<string> Forms, IReadOnlyList<AccountTagReview> Accounts);

/// <summary>
/// Rà nhãn báo cáo của tài khoản chi tiết. Nhãn cần xét được đọc từ chính công thức của mẫu (bộ đi kèm theo chế độ hiện hành và mẫu mới nhất của công ty),
/// nên khi mẫu đổi thì danh sách đổi theo.
/// </summary>
public sealed class ReportTagReviewService(HakDbContext db, IClock clock)
{
    public async Task<ReportTagReview> ReviewAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.VoucherView, Permissions.ReportView);
        var today = clock.Today();
        var regime = await RegimeResolver.AtAsync(db, ctx.CompanyId, today);
        var own = await db.ReportDefinitions.AsNoTracking().Include(d => d.Lines).Where(d => d.CompanyId == ctx.CompanyId
            && d.Version == db.ReportDefinitions.Where(x => x.CompanyId == ctx.CompanyId && x.Code == d.Code).Max(x => x.Version)).ToListAsync();
        // Mẫu của chế độ khác (năm trước khi chuyển chế độ) không còn quyết định cách gắn nhãn hiện nay.
        var shipped = ReportLibraryService.CodesFor(regime.Code).ToHashSet(StringComparer.Ordinal);
        var others = shipped.Count == 0 ? [] : ReportLibraryService.AllForms.Select(f => f.Code).Where(c => !shipped.Contains(c)).ToHashSet(StringComparer.Ordinal);
        var forms = own.Where(d => !others.Contains(d.Code)).Select(d => (d.Code, Formulas: d.Lines.Select(l => l.Formula).ToList())).ToList();
        var loaded = forms.Select(f => f.Code).ToHashSet(StringComparer.Ordinal);
        forms.AddRange(ReportLibraryService.AllForms.Where(f => shipped.Contains(f.Code) && !loaded.Contains(f.Code)).Select(f => (f.Code, f.Lines.Select(l => l.Formula).ToList())));

        var patterns = forms.SelectMany(f => f.Formulas.SelectMany(Patterns).Select(p => (Form: f.Code, p.Code, p.Prefix, Tags: (p.With ?? []).Concat(p.Without ?? []).ToList())))
            .Where(x => x.Tags.Count > 0).SelectMany(x => x.Tags.Select(t => (x.Form, x.Code, x.Prefix, Tag: t))).Distinct().ToList();
        var tags = await RegimeResolver.TagsAsync(db, ctx.CompanyId, today);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.IsActive && a.IsPostable).OrderBy(a => a.Code).Select(a => new { a.Id, a.Code, a.CashKind }).ToListAsync();
        var rows = accounts.Select(a =>
        {
            var hit = patterns.Where(p => p.Prefix ? a.Code.StartsWith(p.Code, StringComparison.Ordinal) : a.Code == p.Code).ToList();
            var options = hit.Select(p => p.Tag).Distinct().Order(StringComparer.Ordinal).ToList();
            var has = (tags.GetValueOrDefault(a.Id) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            // Tài khoản tiền chỉ gắn nhãn khi bị hạn chế sử dụng; không gắn là chuyện bình thường nên không đưa vào danh sách rà.
            return new AccountTagReview(a.Id, a.Code, options, hit.Select(p => p.Form).Distinct().Order(StringComparer.Ordinal).ToList(), options.Count > 0 && a.CashKind == CashKind.None && !options.Any(has.Contains));
        }).Where(r => r.Options.Count > 0).ToList();
        return new ReportTagReview(regime.Code, forms.Select(f => f.Code).Order(StringComparer.Ordinal).ToList(), rows);
    }

    /// <summary>Mẫu tài khoản trong một công thức, kể cả công thức nhiều cột. Công thức hỏng của bản nháp thì bỏ qua: màn soạn mẫu đã báo lỗi đó.</summary>
    private static IEnumerable<AccountPattern> Patterns(string? formula)
    {
        foreach (var part in (formula ?? "").Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            FormulaNode node;
            try { node = ReportFormula.Parse(part); }
            catch (DomainException) { continue; }
            foreach (var p in ReportFormula.AccountsIn(node)) yield return p;
        }
    }
}
