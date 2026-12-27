using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Accounting;

/// <summary>Một cột chia ra của sổ. AccountId null: gộp các tài khoản không có cột riêng, và bút toán nhiều tài khoản đối ứng không tách được.</summary>
public sealed record BookColumn(Guid? AccountId, string Code, string Name);

/// <summary>Một dòng của sổ chia cột. Amount có dấu (Nợ dương với S36, S52; Có dương với S51); Column là vị trí cột chia ra, null khi chưa xếp được cột.</summary>
public sealed record SplitBookRow(DateOnly PostingDate, DateOnly DocumentDate, string VoucherNumber, Guid VoucherId, string? Description, string CounterAccounts, decimal Amount, int? Column);

/// <summary>
/// Sổ chi phí sản xuất, kinh doanh (S36). Số dư, phát sinh lấy từ bảng cân đối phát sinh cùng kỳ. BySubAccount: chia theo tài khoản chi tiết, khi đó đầu kỳ, ghi Có, cuối kỳ cũng chia được;
/// chia theo tài khoản đối ứng thì chỉ phát sinh Nợ có số từng cột (các phần còn lại là null).
/// </summary>
public sealed record ExpenseBook(string AccountCode, string AccountName, DateOnly From, DateOnly To, bool BySubAccount, IReadOnlyList<BookColumn> Columns, IReadOnlyList<string> Products, IReadOnlyList<SplitBookRow> Rows,
    decimal Opening, decimal Debit, decimal Credit, decimal Closing, IReadOnlyList<decimal>? OpeningParts, IReadOnlyList<decimal> DebitParts, IReadOnlyList<decimal>? CreditParts, IReadOnlyList<decimal>? ClosingParts);

/// <summary>Sổ theo dõi chi tiết vốn đầu tư của chủ sở hữu (S51). Bốn cột theo thứ tự: vốn góp, thặng dư vốn, quyền chọn chuyển đổi trái phiếu, vốn khác. Số dư dương là dư Có.</summary>
public sealed record CapitalBook(DateOnly From, DateOnly To, IReadOnlyList<string> Accounts, IReadOnlyList<SplitBookRow> Rows, IReadOnlyList<decimal> Opening, IReadOnlyList<decimal> Decrease, IReadOnlyList<decimal> Increase, IReadOnlyList<decimal> Closing);

/// <summary>
/// Sổ chi phí đầu tư xây dựng (S52). Năm cột: xây lắp, thiết bị cần lắp, thiết bị không cần lắp, công cụ dụng cụ, khác; xếp theo nhãn của tài khoản. Mỗi mảng có thêm phần tử cuối là phần chưa có nhãn.
/// Ghi Có là số âm, nên lũy kế từ khởi công đúng bằng số dư cuối kỳ.
/// </summary>
public sealed record ConstructionBook(string AccountCode, string AccountName, DateOnly From, DateOnly To, IReadOnlyList<SplitBookRow> Rows, IReadOnlyList<string> Untagged,
    IReadOnlyList<decimal> Opening, IReadOnlyList<decimal> Period, IReadOnlyList<decimal> Closing, DateOnly QuarterStart, IReadOnlyList<decimal> Quarter, DateOnly YearStart, IReadOnlyList<decimal> Year);

/// <summary>Các sổ chi tiết chia cột: lấy dòng từ sổ cái và số dư từ bảng cân đối phát sinh, không tính lại số kế toán.</summary>
public sealed partial class LedgerQueryService
{
    /// <summary>Nhãn xếp cột của S52 trên các tài khoản chi tiết xây dựng cơ bản, theo thứ tự cột.</summary>
    public static readonly IReadOnlyList<string> ConstructionTags = ["XD_XL", "XD_TBL", "XD_TBK", "XD_CC", "XD_KH"];

    internal sealed record BookLine(Guid EntryId, Guid AccountId, Side Side, decimal Amount, DateOnly PostingDate, DateOnly DocumentDate, string VoucherNumber, Guid VoucherId, string? Description, string Counters, Guid? CounterId);
    internal sealed record BookFamily(Dictionary<Guid, AccountLabel> Labels, List<BookLine> Lines, IReadOnlyList<TrialBalanceRow> Balances);

    /// <summary>Phát sinh của một nhóm tài khoản trong khoảng ngày, kèm tài khoản đối ứng từng dòng, và các dòng bảng cân đối của nhóm đó.</summary>
    internal async Task<BookFamily> FamilyAsync(SessionContext ctx, Func<Dictionary<Guid, AccountLabel>, IReadOnlySet<Guid>> choose, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var year = await BookYearAsync(db, ctx, from, to);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, to);
        var family = choose(labels);
        var all = await NumberedLinesAsync(ctx, year, from, to, await OpeningEntries.ReversalIdsAsync(db, ctx.CompanyId));
        var touched = all.Where(l => family.Contains(l.AccountId)).Select(l => l.EntryId).ToHashSet();
        var entries = all.Where(l => touched.Contains(l.EntryId)).ToLookup(l => l.EntryId);
        var lines = all.Where(l => family.Contains(l.AccountId)).Select(l =>
        {
            var other = entries[l.EntryId].Where(x => x.Side != l.Side).ToList();
            return new BookLine(l.EntryId, l.AccountId, l.Side, l.Amount, l.PostingDate, l.DocumentDate, l.VoucherNumber, l.VoucherId, l.Description,
                string.Join(", ", other.Select(x => labels[x.AccountId].Code).Distinct().OrderBy(c => c, StringComparer.Ordinal)), Single(l, other, entries[l.EntryId]));
        }).ToList();
        var tb = await TrialBalanceAsync(ctx, from, to);
        return new BookFamily(labels, lines, tb.Rows.Where(r => family.Contains(r.AccountId)).ToList());

        // Bút toán có một tài khoản đối ứng thì là tài khoản đó. Chứng từ gồm nhiều cặp cùng diễn giải và cùng số tiền hai bên (kết chuyển) thì lấy trong cặp. Còn lại không tách được, không tự chia.
        static Guid? Single(NumberedLine l, List<NumberedLine> other, IEnumerable<NumberedLine> entry)
        {
            var ids = other.Select(x => x.AccountId).Distinct().ToList();
            if (ids.Count == 1) return ids[0];
            if (string.IsNullOrWhiteSpace(l.Description)) return null;
            var pair = other.Where(x => x.Description == l.Description).ToList();
            ids = pair.Select(x => x.AccountId).Distinct().ToList();
            return ids.Count == 1 && pair.Sum(x => x.Amount) == entry.Where(x => x.Side == l.Side && x.Description == l.Description).Sum(x => x.Amount) ? ids[0] : null;
        }
    }

    internal static HashSet<Guid> Under(Dictionary<Guid, AccountLabel> labels, Guid root)
    {
        if (!labels.ContainsKey(root)) throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản không tồn tại.");
        return labels.Keys.Where(id => { for (Guid? p = id; p is { } x && labels.TryGetValue(x, out var a); p = a.ParentId) if (x == root) return true; return false; }).ToHashSet();
    }

    /// <summary>Chọn các cột chia ra: đủ chỗ thì mỗi tài khoản một cột, không đủ thì giữ các tài khoản có số lớn nhất, phần còn lại vào cột "Khác" ở cuối.</summary>
    internal static List<BookColumn> ColumnsOf(IEnumerable<(Guid? Account, decimal Size)> amounts, Dictionary<Guid, AccountLabel> labels, int slots)
    {
        var sizes = amounts.GroupBy(a => a.Account ?? Guid.Empty).Select(g => (Id: g.Key, Size: g.Sum(x => Math.Abs(x.Size)))).ToList();
        var named = sizes.Where(x => x.Id != Guid.Empty).OrderByDescending(x => x.Size).ThenBy(x => labels[x.Id].Code, StringComparer.Ordinal).ToList();
        var rest = sizes.Count > slots || named.Count < sizes.Count;
        var columns = named.Take(rest ? slots - 1 : slots).Select(x => new BookColumn(x.Id, labels[x.Id].Code, labels[x.Id].Name)).OrderBy(c => c.Code, StringComparer.Ordinal).ToList();
        if (rest) columns.Add(new BookColumn(null, "", "Khác"));
        return columns;
    }

    internal static int ColumnOf(IReadOnlyList<BookColumn> columns, Guid? account)
    {
        for (var i = 0; i < columns.Count; i++) if (columns[i].AccountId is { } id && id == account) return i;
        return columns.Count - 1;
    }

    private static decimal[] Parts<T>(int n, IEnumerable<T> rows, Func<T, int> column, Func<T, decimal> amount)
    {
        var sums = new decimal[n];
        foreach (var r in rows) sums[column(r)] += amount(r);
        return sums;
    }

    public async Task<ExpenseBook> ExpenseBookAsync(SessionContext ctx, Guid accountId, DateOnly from, DateOnly to, bool byCounter = false)
    {
        IReadOnlySet<Guid> family = new HashSet<Guid>();
        var f = await FamilyAsync(ctx, labels => family = Under(labels, accountId), from, to);
        var sub = !byCounter && family.Count > 1;
        var debits = f.Lines.Where(l => l.Side == Side.Debit).ToList();
        var columns = ColumnsOf(sub ? f.Balances.Select(b => ((Guid?)b.AccountId, Math.Max(b.PeriodDebit, Math.Max(Math.Abs(b.OpeningDebit - b.OpeningCredit), b.PeriodCredit)))) : debits.Select(l => (l.CounterId, l.Amount)), f.Labels, 7);
        int At(BookLine l) => ColumnOf(columns, sub ? l.AccountId : l.CounterId);
        decimal[] Of(Func<TrialBalanceRow, decimal> amount) => Parts(columns.Count, f.Balances, b => ColumnOf(columns, b.AccountId), amount);
        var products = await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == ctx.CompanyId && family.Contains(o.WipAccountId)).OrderBy(o => o.Code).Select(o => o.Code + " – " + o.Name).ToListAsync();
        var (label, tb) = (f.Labels[accountId], f.Balances);
        return new ExpenseBook(label.Code, label.Name, from, to, sub, columns, products,
            debits.Select(l => new SplitBookRow(l.PostingDate, l.DocumentDate, l.VoucherNumber, l.VoucherId, l.Description, l.Counters, l.Amount, At(l))).ToList(),
            tb.Sum(b => b.OpeningDebit - b.OpeningCredit), tb.Sum(b => b.PeriodDebit), tb.Sum(b => b.PeriodCredit), tb.Sum(b => b.ClosingDebit - b.ClosingCredit),
            sub ? Of(b => b.OpeningDebit - b.OpeningCredit) : null, Parts(columns.Count, debits, At, l => l.Amount), sub ? Of(b => b.PeriodCredit) : null, sub ? Of(b => b.ClosingDebit - b.ClosingCredit) : null);
    }

    public async Task<CapitalBook> CapitalBookAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        var contributed = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "CAPITAL_CONTRIBUTED").Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        IReadOnlySet<Guid> family = new HashSet<Guid>(), capital = new HashSet<Guid>();
        var f = await FamilyAsync(ctx, labels =>
        {
            capital = contributed is { } id && labels.ContainsKey(id) ? Under(labels, id) : new HashSet<Guid>();
            return family = labels.Where(x => x.Value.Code.StartsWith("411", StringComparison.Ordinal)).Select(x => x.Key).Concat(capital).ToHashSet();
        }, from, to);
        if (family.Count == 0) throw new DomainException(ErrorCodes.AccountNotFound, "Chưa có tài khoản vốn đầu tư của chủ sở hữu (411). Khai ở Danh mục, tab Tài khoản.");
        // Bốn cột đúng bằng bốn tài khoản cấp 2 của 411 trong danh mục của hai chế độ; tài khoản đặt số hiệu khác thì theo vai trò Vốn góp.
        int Column(Guid id) => f.Labels[id].Code switch { var c when c.StartsWith("4112", StringComparison.Ordinal) => 1, var c when c.StartsWith("4113", StringComparison.Ordinal) => 2,
            var c when c.StartsWith("4111", StringComparison.Ordinal) || capital.Contains(id) => 0, _ => 3 };
        decimal[] Of(Func<TrialBalanceRow, decimal> amount) => Parts(4, f.Balances, b => Column(b.AccountId), amount);
        return new CapitalBook(from, to, f.Labels.Where(x => family.Contains(x.Key) && (x.Value.ParentId is null || !family.Contains(x.Value.ParentId.Value))).Select(x => $"{x.Value.Code} – {x.Value.Name}").Order(StringComparer.Ordinal).ToList(),
            f.Lines.Select(l => new SplitBookRow(l.PostingDate, l.DocumentDate, l.VoucherNumber, l.VoucherId, l.Description, l.Counters, -(int)l.Side * l.Amount, Column(l.AccountId))).ToList(),
            Of(b => b.OpeningCredit - b.OpeningDebit), Of(b => b.PeriodDebit), Of(b => b.PeriodCredit), Of(b => b.ClosingCredit - b.ClosingDebit));
    }

    public async Task<ConstructionBook> ConstructionBookAsync(SessionContext ctx, Guid accountId, DateOnly from, DateOnly to)
    {
        IReadOnlySet<Guid> family = new HashSet<Guid>();
        var f = await FamilyAsync(ctx, labels => family = Under(labels, accountId), from, to);
        var year = await BookYearAsync(db, ctx, from, to);
        var tags = await RegimeResolver.TagsAsync(db, ctx.CompanyId, to);
        var none = ConstructionTags.Count;
        int Column(Guid id) { var own = tags.GetValueOrDefault(id, "").Split(','); for (var i = 0; i < none; i++) if (own.Contains(ConstructionTags[i])) return i; return none; }
        decimal[] Of(Func<TrialBalanceRow, decimal> amount) => Parts(none + 1, f.Balances, b => Column(b.AccountId), amount);
        var quarter = year.StartDate;
        while (quarter.AddMonths(3) <= to) quarter = quarter.AddMonths(3);
        async Task<decimal[]> Since(DateOnly start)
            => Parts(none + 1, (await SumBySideAsync(Movements(ctx, start, to, await OpeningEntries.ReversalIdsAsync(db, ctx.CompanyId)))).Where(s => family.Contains(s.AccountId)), s => Column(s.AccountId), s => (int)s.Side * s.Total);
        return new ConstructionBook(f.Labels[accountId].Code, f.Labels[accountId].Name, from, to,
            f.Lines.Select(l => new SplitBookRow(l.PostingDate, l.DocumentDate, l.VoucherNumber, l.VoucherId, l.Description, l.Counters, (int)l.Side * l.Amount, Column(l.AccountId) is var c && c < none ? c : null)).ToList(),
            f.Balances.Where(b => Column(b.AccountId) == none).Select(b => b.AccountCode).ToList(),
            Of(b => b.OpeningDebit - b.OpeningCredit), Of(b => b.PeriodDebit - b.PeriodCredit), Of(b => b.ClosingDebit - b.ClosingCredit), quarter, await Since(quarter), year.StartDate, await Since(year.StartDate));
    }
}
