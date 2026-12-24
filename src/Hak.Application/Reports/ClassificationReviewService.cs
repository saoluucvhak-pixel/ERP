using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Application.Loans;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Loans;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

/// <param name="ExpectedLongTerm">true: phần này đến hạn sau 12 tháng nhưng TK chưa gắn nhãn dài hạn (DH); false: TK gắn nhãn DH nhưng phần này đến hạn trong 12 tháng.</param>
public sealed record MaturityException(string AccountCode, string Source, string Party, decimal Amount, DateOnly? DueDate, bool ExpectedLongTerm);
public sealed record UnmappedAccount(string AccountCode, string AccountName, decimal Closing, decimal Taken, IReadOnlyList<string> LineCodes, string Problem, string Message);
public sealed record ClassificationReview(DateOnly AsOf, bool Applicable, IReadOnlyList<UnmappedAccount> Unmapped, IReadOnlyList<MaturityException> Maturity);

/// <summary>
/// Ngoại lệ phân loại trước khi phát hành báo cáo (BC05): số dư chưa vào chỉ tiêu, vào hai chỉ tiêu, và khoản đến hạn không khớp nhãn dài hạn của tài khoản.
/// Chỉ liệt kê để kế toán xem và quyết định; không tự đổi nhãn, tài khoản hay công thức.
/// </summary>
public sealed class ClassificationReviewService(HakDbContext db, ReportService reports, SettlementService settlement, LoanService loans)
{
    private const string LongTerm = "DH";

    public async Task<ClassificationReview> ReviewAsync(SessionContext ctx, Guid definitionId, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var (applicable, gaps) = await reports.CoverageAsync(ctx, definitionId, from, to);
        var tags = await Regime.RegimeResolver.TagsAsync(db, ctx.CompanyId, to);
        var accounts = (await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).Select(a => new { a.Id, a.Code, a.Name, a.OpenItemNature }).ToListAsync())
            .Select(a => new { a.Id, a.Code, a.Name, ReportTags = tags.GetValueOrDefault(a.Id), a.OpenItemNature }).ToList();
        var byCode = accounts.ToDictionary(a => a.Code, StringComparer.Ordinal);
        var unmapped = !applicable ? [] : gaps.Select(g => new UnmappedAccount(g.AccountCode, byCode[g.AccountCode].Name, g.Closing, g.Taken, g.LineCodes, g.Problem, g.Problem switch
        {
            BalanceCoverage.Missing => "Còn số dư nhưng không chỉ tiêu nào lấy",
            BalanceCoverage.Duplicate => $"Số dư bị lấy nhiều lần: {string.Join(", ", g.LineCodes)}",
            _ => $"Chỉ một phần số dư vào chỉ tiêu {string.Join(", ", g.LineCodes)}",
        })).ToList();

        var horizon = to.AddMonths(12);
        bool IsLong(string? tags) => tags?.Split(',').Contains(LongTerm) == true;
        var maturity = new List<MaturityException>();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).Select(p => new { p.Id, p.Code, p.Name }).ToDictionaryAsync(p => p.Id, p => $"{p.Code} {p.Name}");

        // Vay: theo lịch trả gốc còn lại; khế ước chưa có lịch thì theo ngày đáo hạn.
        var register = (await loans.RegisterAsync(ctx, to)).Where(l => l.Outstanding > 0).ToList();
        var loanIds = register.Select(l => l.Id).ToList();
        var schedule = (await db.LoanScheduleItems.AsNoTracking().Where(s => s.CompanyId == ctx.CompanyId && loanIds.Contains(s.LoanId)).ToListAsync()).ToLookup(s => s.LoanId);
        foreach (var l in register)
        {
            // Lịch trả tính bằng nguyên tệ với khế ước ngoại tệ: chia tỷ lệ vào dư nợ ghi sổ.
            var outstanding = l.OutstandingForeign is { } f && f > 0 ? f : l.Outstanding;
            var after = schedule[l.Id].Any() ? Math.Min(outstanding, schedule[l.Id].Where(s => s.DueDate > horizon).Sum(s => s.PrincipalDue)) : l.MaturityDate > horizon ? outstanding : 0;
            var longPart = outstanding == 0 ? 0 : after == outstanding ? l.Outstanding : Math.Round(l.Outstanding * after / outstanding, 0, MidpointRounding.AwayFromZero);
            var tagged = IsLong(byCode[l.AccountCode].ReportTags);
            var wrong = tagged ? l.Outstanding - longPart : longPart;
            if (wrong > 0) maturity.Add(new MaturityException(l.AccountCode, $"Khế ước {l.Code}", l.LenderCode, wrong, l.MaturityDate, !tagged));
        }

        var loanAccounts = register.Select(l => l.AccountCode).ToHashSet(StringComparer.Ordinal);
        foreach (var a in accounts.Where(a => a.OpenItemNature != OpenItemNature.None && !loanAccounts.Contains(a.Code)))
        {
            var tagged = IsLong(a.ReportTags);
            foreach (var o in (await settlement.OpenItemsAsync(ctx, a.Id, null, to)).Where(o => o.Open > 0 && o.DueDate > horizon != tagged))
                maturity.Add(new MaturityException(a.Code, $"Chứng từ {o.VoucherNumber}", partners.GetValueOrDefault(o.PartnerId, ""), o.Open, o.DueDate, !tagged));
        }
        return new ClassificationReview(to, applicable, unmapped, maturity.OrderBy(m => m.AccountCode, StringComparer.Ordinal).ThenBy(m => m.DueDate).ToList());
    }
}
