using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;

namespace Hak.Application.Reports;

/// <summary>Một phần của một dòng sổ cái. Amount theo đúng bên Nợ, Có của dòng đó, có thể âm khi phần này ngược chiều với cả dòng. ReversedType: loại chứng từ gốc khi dòng này thuộc bút toán đảo; đảo một bút toán kết chuyển vẫn là Closing.</summary>
public sealed record LedgerShare(Guid AccountId, Guid? PartnerId, Side Side, decimal Amount, string VoucherType, bool Closing, string? ReversedType)
{
    private bool OfReversal => VoucherType == VoucherTypes.Reversal;
    internal AccountFact Negated(string code)
    {
        decimal d = Side == Side.Debit ? -Amount : 0, c = Side == Side.Credit ? -Amount : 0;
        return new AccountFact(code, PartnerId, 0, d, c, Closing ? 0 : d, Closing ? 0 : c, 0, OfReversal ? d : 0, OfReversal ? c : 0);
    }
}

/// <summary>Phần sổ cái tạm bỏ ra: cả chứng từ, và phần của từng dòng trong chứng từ còn giữ lại.</summary>
public sealed record LedgerExclusion(IReadOnlySet<Guid> Vouchers, IReadOnlyList<LedgerShare> Shares);

/// <summary>Values: giá trị chỉ tiêu khi lập bình thường, rồi khi lần lượt bỏ từng phần. Column null khi mẫu có một cột.</summary>
public sealed record LineImpact(int LineNo, string Code, string Name, bool Bold, string? Column, decimal? Value, IReadOnlyList<decimal> Values, string? Error);

public sealed partial class ReportService
{
    /// <summary>
    /// Đo đóng góp của một phần sổ cái vào từng chỉ tiêu bằng cách lập lại đúng mẫu đó khi bỏ phần ấy ra. Dùng chính công thức của mẫu nên không có công thức thứ hai để lệch nhau;
    /// kết quả chỉ để giải trình, không thay số trên báo cáo.
    /// </summary>
    internal async Task<IReadOnlyList<IReadOnlyList<LineImpact>>> ImpactAsync(SessionContext ctx, IReadOnlyList<Guid> ids, DateOnly from, DateOnly to, IReadOnlyList<LedgerExclusion> steps)
    {
        ctx.Require(Permissions.ReportView);
        var definitions = new List<ReportDefinition>();
        foreach (var id in ids) definitions.Add(await LoadAsync(ctx, id));
        // Sổ chỉ đọc một lần cho mỗi phần bỏ ra; mọi mẫu dùng chung.
        var withYear = definitions.FirstOrDefault(UsesYearToDate);
        var sources = new List<(ReportFacts Period, ReportFacts? Year)>();
        foreach (var less in steps.Prepend(null))
            sources.Add(withYear is null ? (await FactsAsync(ctx.CompanyId, from, to, less: less), null) : await FactsWithYearAsync(ctx.CompanyId, withYear, from, to, less: less));
        return definitions.Select(d => Impact(d, sources)).ToList();
    }

    private static IReadOnlyList<LineImpact> Impact(ReportDefinition d, List<(ReportFacts Period, ReportFacts? Year)> sources)
    {
        var lines = d.Lines.OrderBy(l => l.LineNo).ToList();
        var names = ReportColumns.Parse(d.Columns);
        var count = Math.Max(names.Count, 1);
        var slots = lines.Select(l => names.Count == 0 ? [l.Formula] : ReportColumns.Slots(l.Formula, names.Count)).ToList();
        var runs = sources.Select(f => Enumerable.Range(0, count).Select(k => ReportEvaluator.Evaluate(lines.Select((l, i) => (l.Code, slots[i][k])).ToList(), [], f.Period, f.Year).Lines).ToArray()).ToList();
        return (from i in Enumerable.Range(0, lines.Count) from k in Enumerable.Range(0, count)
                let own = runs[0][k][i]
                select new LineImpact(lines[i].LineNo, lines[i].Code, lines[i].Name, lines[i].Bold, names.Count == 0 ? null : names[k], own.Value, runs.Select(r => r[k][i].Value ?? 0).ToList(), own.Error)).ToList();
    }
}
