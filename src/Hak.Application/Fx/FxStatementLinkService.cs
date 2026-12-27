using Hak.Application.Reports;
using Hak.Application.Rules;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Fx;

/// <summary>Realized, Unrealized: phần chênh lệch tỷ giá của kỳ nằm trong Value, theo dấu của chính chỉ tiêu.</summary>
public sealed record FxStatementLine(string Code, string Name, bool Bold, string? Column, decimal? Value, decimal Realized, decimal Unrealized);
/// <summary>DefinitionId null: công ty chưa nạp mẫu này. ErrorLines: số chỉ tiêu của mẫu đang báo lỗi, phần tỷ giá của chúng chưa kết luận được.</summary>
public sealed record FxStatementForm(string Form, string Name, Guid? DefinitionId, int Version, bool Verified, IReadOnlyList<FxStatementLine> Lines, int ErrorLines);
/// <summary>Phần chênh lệch không nằm trong lợi nhuận trước thuế của báo cáo kết quả, và nó đang ở đâu.</summary>
public sealed record FxStatementGap(decimal Amount, string Reason);
/// <summary>Net: chênh lệch ròng của bảng giải trình; Reported: phần nằm trong lợi nhuận trước thuế; null khi chưa có mẫu hoặc mẫu lỗi. Gaps cộng lại bằng Net trừ Reported.</summary>
public sealed record FxStatementLinks(DateOnly From, DateOnly To, string Regime, string PackageName, bool WholeYear, IReadOnlyList<FxStatementForm> Forms,
    string? IncomeForm, decimal Net, decimal? Reported, IReadOnlyList<FxStatementGap> Gaps, IReadOnlyList<string> Unresolved, IReadOnlyList<string> Notes);

/// <summary>
/// Nối bảng giải trình tỷ giá tới chỉ tiêu báo cáo. Không có công thức riêng: lập đúng mẫu của công ty ba lần (đủ sổ; bỏ chênh lệch đã thực hiện; bỏ cả đánh giá lại) rồi lấy hiệu.
/// Phần tỷ giá đã kết chuyển được theo dõi qua từng cặp dòng của bút toán kết chuyển, nên vẫn chỉ ra được ở lợi nhuận chưa phân phối.
/// </summary>
public sealed class FxStatementLinkService(HakDbContext db, FxExplanationService explanation, ReportService reports)
{
    private sealed record Part(Guid AccountId, DateOnly Date, decimal Realized, decimal Unrealized);   // Nợ dương
    private sealed record Entry(Guid VoucherId, string Number, string Type, DateOnly Date, DateTime PostedAt, bool System, Guid? Reverses, string? ReversedType, List<Line> Lines);
    private sealed record Line(int No, Guid AccountId, Guid? PartnerId, Side Side, decimal Amount);

    public async Task<FxStatementLinks> GetAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        var x = await explanation.GetAsync(ctx, from, to);
        var trail = await TrailAsync(ctx.CompanyId, from, to, x);
        var regime = await Regime.RegimeResolver.AtAsync(db, ctx.CompanyId, to);
        var whole = await db.FiscalYears.AnyAsync(f => f.CompanyId == ctx.CompanyId && f.StartDate == from && f.EndDate == to);
        if (regime.Statements is not { } set)
            return new FxStatementLinks(from, to, regime.Code, "", whole, [], null, x.Net, null, [], trail.Unresolved, []);

        var codes = await db.ReportDefinitions.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId).Select(d => d.Code).Distinct().ToListAsync();
        // Kỳ trọn năm xem bộ năm trước; kỳ khác xem bộ giữa niên độ trước. Loại bộ đầu tiên công ty đã có mẫu thì dùng.
        StatementPackageType[] order = whole ? [StatementPackageType.Annual, StatementPackageType.NotGoingConcern]
            : [StatementPackageType.InterimFull, StatementPackageType.InterimCondensed, StatementPackageType.Annual, StatementPackageType.NotGoingConcern];
        var type = order.FirstOrDefault(t => set.FormsOf(t).Any(f => f.Kind != StatementKind.TrialBalance && codes.Any(c => StatementSet.Belongs(c, f))), StatementPackageType.Annual);

        var forms = new List<FxStatementForm>();
        string? incomeForm = null; decimal? reported = null;
        LedgerExclusion[] steps = [new(new HashSet<Guid>(), trail.Realized), new(trail.Revaluations, [.. trail.Realized, .. trail.Unrealized])];
        var wanted = new List<(StatementForm Form, ReportDefinition? Template)>();
        foreach (var form in set.FormsOf(type).Where(f => f.Kind != StatementKind.TrialBalance))
        {
            var own = codes.Where(c => StatementSet.Belongs(c, form)).Order(StringComparer.Ordinal).ToList();
            foreach (var code in own) wanted.Add((form, await reports.CurrentTemplateAsync(ctx, code)));
            // Hai mẫu chọn một (B01a, B01b của TT133): chỉ báo thiếu khi chưa có mẫu nào.
            if (own.Count == 0 && !(form.Choice is { } choice && set.FormsOf(type).Any(f => f.Choice == choice && codes.Any(c => StatementSet.Belongs(c, f))))) wanted.Add((form, null));
        }
        var impacts = await reports.ImpactAsync(ctx, wanted.Where(w => w.Template is not null).Select(w => w.Template!.Id).ToList(), from, to, steps);
        var next = 0;
        foreach (var (form, d) in wanted)
        {
            if (d is null) { forms.Add(new FxStatementForm(form.Prefix, form.Name, null, 0, false, [], 0)); continue; }
            var impact = impacts[next++];
            forms.Add(new FxStatementForm(d.Code, d.Name, d.Id, d.Version, d.Status == ReportDefinitionStatus.Verified,
                impact.Select(l => new FxStatementLine(l.Code, l.Name, l.Bold, l.Column, l.Value, l.Values[0] - l.Values[1], l.Values[1] - l.Values[2])).Where(l => l.Realized != 0 || l.Unrealized != 0).ToList(),
                impact.Where(l => l.Error is not null).Select(l => l.Code).Distinct().Count()));
            if (form.Kind != StatementKind.Income) continue;
            incomeForm = d.Code;
            var profit = impact.FirstOrDefault(l => l.Code == StatementSet.Code(set.IncomeForm, Indicator.ProfitBeforeTax));
            reported = profit is null || profit.Error is not null ? null : profit.Values[0] - profit.Values[2];
        }
        var gaps = new List<FxStatementGap>();
        if (reported is { } r && x.Net != r)
        {
            // Có trừ Nợ: lãi dương, cùng dấu với chênh lệch ròng.
            if (trail.StillOnRevaluation != 0) gaps.Add(new(trail.StillOnRevaluation, $"Còn trên tài khoản {trail.RevaluationCodes}, chưa kết chuyển sang doanh thu, chi phí tài chính"));
            var rest = x.Net - r - gaps.Sum(g => g.Amount);
            if (rest != 0) gaps.Add(new(rest, "Đã chuyển sang tài khoản mà mẫu không tính vào lợi nhuận (ví dụ thẳng sang lợi nhuận chưa phân phối), hoặc nằm trong bút toán không tách được phần tỷ giá"));
        }
        // Lãi, lỗ đánh giá lại chưa phải là tiền: B03 gián tiếp chỉ loại ra được khi tài khoản nhận mang nhãn DGL.
        var tags = await Regime.RegimeResolver.TagsAsync(db, ctx.CompanyId, to);
        var plain = trail.Received.Where(id => tags.GetValueOrDefault(id)?.Split(',').Contains("DGL") != true).ToList();
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        string[] notes = plain.Count == 0 ? [] : [$"Tài khoản {string.Join(", ", plain.Select(id => labels[id].Code).Order(StringComparer.Ordinal))} nhận lãi, lỗ đánh giá lại nhưng chưa có nhãn DGL, nên báo cáo lưu chuyển tiền tệ gián tiếp chưa loại phần này. Mở tài khoản chi tiết riêng, gắn nhãn DGL và kết chuyển {trail.RevaluationCodes} sang đó"];
        return new FxStatementLinks(from, to, regime.Code, StatementSet.NameOf(type), whole, forms, incomeForm, x.Net, reported, gaps, trail.Unresolved, notes);
    }

    private sealed record Trail(HashSet<Guid> Revaluations, List<LedgerShare> Realized, List<LedgerShare> Unrealized, decimal StillOnRevaluation, IReadOnlyCollection<Guid> Received, string RevaluationCodes, List<string> Unresolved);

    /// <summary>Phần tỷ giá của kỳ trên từng dòng sổ cái: lãi, lỗ đã thực hiện; cả chứng từ đánh giá lại; và phần đi theo khi các tài khoản đó được kết chuyển.</summary>
    private async Task<Trail> TrailAsync(Guid companyId, DateOnly from, DateOnly to, FxExplanation x)
    {
        var roles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && (m.RoleCode == FxPaymentService.GainRole || m.RoleCode == FxPaymentService.LossRole || m.RoleCode == FxService.RevaluationRole))
            .Select(m => new { m.RoleCode, m.AccountId }).ToListAsync();
        HashSet<Guid> Of(string role) => roles.Where(r => r.RoleCode == role).Select(r => r.AccountId).ToHashSet();
        HashSet<Guid> gain = Of(FxPaymentService.GainRole), loss = Of(FxPaymentService.LossRole), reval = Of(FxService.RevaluationRole);

        var fxVouchers = x.Rows.Where(r => r.VoucherId is not null).Select(r => r.VoucherId!.Value).ToHashSet();
        var raw = await (from e in db.JournalEntries.AsNoTracking()
                         join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.Id
                         join o in db.Vouchers.AsNoTracking() on v.ReversesVoucherId equals (Guid?)o.Id into os
                         from o in os.DefaultIfEmpty()
                         where e.CompanyId == companyId && e.PostingDate >= @from && e.PostingDate <= to
                             && (fxVouchers.Contains(e.VoucherId) || e.VoucherType == VoucherTypes.Revaluation || e.VoucherType == VoucherTypes.Closing || (o != null && (o.VoucherType == VoucherTypes.Revaluation || o.VoucherType == VoucherTypes.Closing))
                                 || e.Lines.Any(l => reval.Contains(l.AccountId)))
                         select new { e.VoucherId, e.VoucherNumber, e.VoucherType, e.PostingDate, e.PostedAt, v.SourceSystem, v.ReversesVoucherId, ReversedType = o == null ? null : o.VoucherType,
                             Lines = e.Lines.Select(l => new { l.LineNo, l.AccountId, l.PartnerId, l.Side, l.Amount, l.ForeignCurrency }).ToList() }).ToListAsync();
        var entries = raw.Select(e => new Entry(e.VoucherId, e.VoucherNumber, e.VoucherType, e.PostingDate, e.PostedAt, e.SourceSystem == ClosingService.SourceSystem, e.ReversesVoucherId, e.ReversedType,
            e.Lines.OrderBy(l => l.LineNo).Select(l => new Line(l.LineNo, l.AccountId, l.PartnerId, l.Side, l.Amount)).ToList())).OrderBy(e => e.PostedAt).ThenBy(e => e.Date).ToList();
        var codes = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).ToDictionaryAsync(a => a.Id, a => a.Code);
        // Dòng nhận lãi, lỗ của chứng từ đánh giá lại: 413, hoặc thẳng 515, 635 khi năm áp dụng TT99. Dòng khoản mục luôn mang loại tiền.
        var counters = raw.ToDictionary(e => e.VoucherId, e => e.Lines.Where(l => l.ForeignCurrency is null).Select(l => l.LineNo).ToHashSet());
        var direct = new Dictionary<Guid, decimal>();

        var parts = new List<Part>();
        var revaluations = new HashSet<Guid>();
        List<LedgerShare> realized = [], unrealized = [];
        var moved = new Dictionary<Guid, List<(Part Part, Guid To)>>();
        var unresolved = new List<string>();
        var received = new HashSet<Guid>();   // tài khoản còn nhận lãi, lỗ từ tài khoản đánh giá lại sau khi trừ bút toán đảo
        var realizedByVoucher = x.Rows.Where(r => r.Kind != FxExplainKind.Revaluation && r.VoucherId is not null).GroupBy(r => r.VoucherId!.Value).ToDictionary(g => g.Key, g => (Net: g.Sum(r => r.Difference), Reversal: g.Any(r => r.Reversal)));

        void Move(Entry e, Part p, Guid target, Line source, Line dest)
        {
            var closing = (e.Type == VoucherTypes.Closing || e.ReversedType == VoucherTypes.Closing) && !RevaluationClosing.Lines(e.Lines.Select(l => (l.No, l.AccountId, l.Side, l.Amount)).ToList(), reval).Contains(source.No);
            // Phần này rời tài khoản nguồn và sang tài khoản đích với cùng dấu; ghi theo đúng bên của từng dòng.
            void Share(List<LedgerShare> list, decimal signed)
            {
                if (signed == 0) return;
                list.Add(new LedgerShare(source.AccountId, source.PartnerId, source.Side, -signed * (int)source.Side, e.Type, closing, e.ReversedType));
                list.Add(new LedgerShare(target, dest.PartnerId, dest.Side, signed * (int)dest.Side, e.Type, closing, e.ReversedType));
            }
            Share(realized, p.Realized); Share(unrealized, p.Unrealized);
            parts.Remove(p); parts.Add(p with { AccountId = target, Date = e.Date });
            if (reval.Contains(source.AccountId)) received.Add(target);
            if (reval.Contains(target)) received.Remove(source.AccountId);
        }

        foreach (var e in entries)
        {
            if (e.Type == VoucherTypes.Revaluation || e.ReversedType == VoucherTypes.Revaluation)
            {
                revaluations.Add(e.VoucherId);
                foreach (var g in e.Lines.Where(l => reval.Contains(l.AccountId) || counters[e.VoucherId].Contains(l.No)).GroupBy(l => l.AccountId))
                {
                    var amount = g.Sum(l => (int)l.Side * l.Amount);
                    parts.Add(new Part(g.Key, e.Date, 0, amount));
                    if (!reval.Contains(g.Key)) direct[g.Key] = direct.GetValueOrDefault(g.Key) + amount;
                }
                continue;
            }
            if (realizedByVoucher.TryGetValue(e.VoucherId, out var fx) && fx.Net != 0)
            {
                var accounts = fx.Net > 0 != fx.Reversal ? gain : loss;   // đảo một khoản lãi vẫn ghi trên tài khoản lãi
                var line = e.Lines.Where(l => accounts.Contains(l.AccountId)).OrderByDescending(l => l.Side == (fx.Net > 0 ? Side.Credit : Side.Debit)).ThenByDescending(l => l.Amount).FirstOrDefault();
                if (line is null) { unresolved.Add(e.Number); continue; }
                realized.Add(new LedgerShare(line.AccountId, line.PartnerId, line.Side, -fx.Net * (int)line.Side, e.Type, false, e.ReversedType));
                parts.Add(new Part(line.AccountId, e.Date, -fx.Net, 0));
                continue;
            }
            if (e.ReversedType == VoucherTypes.Closing && e.Reverses is { } original)
            {
                if (!moved.TryGetValue(original, out var back)) continue;
                foreach (var (p, target) in Enumerable.Reverse(back))
                    if (parts.FirstOrDefault(y => y.AccountId == target && y.Realized == p.Realized && y.Unrealized == p.Unrealized) is { } now
                        && e.Lines.FirstOrDefault(l => l.AccountId == target) is { } s && e.Lines.FirstOrDefault(l => l.AccountId == p.AccountId) is { } t) Move(e, now, p.AccountId, s, t);
                    else unresolved.Add(e.Number);
                continue;
            }
            // Kết chuyển của phần mềm: từng cặp dòng nguồn, đích liền nhau, chuyển hết số dư đến ngày kết chuyển. Bút toán khác chỉ tách được khi có đúng một dòng Nợ, một dòng Có và hết số tỷ giá.
            var pairs = e.Lines.Count % 2 == 0 && Enumerable.Range(0, e.Lines.Count / 2).All(i => e.Lines[2 * i].Amount == e.Lines[2 * i + 1].Amount && e.Lines[2 * i].Side != e.Lines[2 * i + 1].Side);
            var log = moved[e.VoucherId] = [];
            var touched = e.Lines.Where(l => parts.Any(p => p.AccountId == l.AccountId && p.Date <= e.Date && (p.Realized != 0 || p.Unrealized != 0))).ToList();
            if (e.System && pairs)
            {
                for (var i = 0; i < e.Lines.Count; i += 2)
                    foreach (var p in parts.Where(p => p.AccountId == e.Lines[i].AccountId && p.Date <= e.Date).ToList())
                    { Move(e, p, e.Lines[i + 1].AccountId, e.Lines[i], e.Lines[i + 1]); log.Add((p, e.Lines[i + 1].AccountId)); }
            }
            else if (touched.Count > 0)
            {
                var source = e.Lines.Count == 2 && pairs ? touched.FirstOrDefault(l => parts.Where(p => p.AccountId == l.AccountId && p.Date <= e.Date).Sum(p => p.Realized + p.Unrealized) == -(int)l.Side * l.Amount) : null;
                if (source is null) { if (e.Type == VoucherTypes.Closing || touched.Any(l => reval.Contains(l.AccountId))) unresolved.Add(e.Number); continue; }
                var dest = e.Lines.Single(l => l != source);
                foreach (var p in parts.Where(p => p.AccountId == source.AccountId && p.Date <= e.Date).ToList()) { Move(e, p, dest.AccountId, source, dest); log.Add((p, dest.AccountId)); }
            }
        }
        received.UnionWith(direct.Where(d => d.Value != 0).Select(d => d.Key));
        var still = -parts.Where(p => reval.Contains(p.AccountId)).Sum(p => p.Realized + p.Unrealized);
        return new Trail(revaluations, realized, unrealized, still, received, string.Join(", ", reval.Select(a => codes[a]).Order(StringComparer.Ordinal)), unresolved.Distinct().ToList());
    }
}
