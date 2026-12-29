using System.Linq.Expressions;
using Hak.Data;
using Hak.Domain.Ledger;
using Hak.Domain.Management;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Management;

/// <summary>Cơ cấu dùng để cộng số theo trung tâm chi phí: theo cấp trên lúc phát sinh (mặc định), hoặc theo cơ cấu hiện tại khi người xem chọn rõ.</summary>
public enum CostCenterBasis { History = 0, Current = 1 }

/// <summary>
/// Cây trung tâm chi phí theo thời gian: cấp trên của một trung tâm ở một ngày lấy từ lịch sử <see cref="CostCenterParentChange"/>.
/// Trung tâm chưa có lịch sử (lập trước khi lưu lịch sử) dùng cấp trên hiện tại cho mọi ngày, và báo cáo phải ghi rõ giới hạn này.
/// </summary>
public sealed class CostCenterStructure
{
    private readonly Dictionary<Guid, CostCenter> centers;
    private readonly Dictionary<Guid, List<CostCenterParentChange>> changes;
    private readonly bool current;

    private CostCenterStructure(List<CostCenter> centers, List<CostCenterParentChange> changes, bool current)
    {
        this.centers = centers.ToDictionary(c => c.Id);
        this.changes = changes.GroupBy(c => c.CostCenterId).ToDictionary(g => g.Key, g => g.OrderBy(x => x.EffectiveFrom).ThenBy(x => x.RecordedAt).ToList());
        this.current = current;
    }

    public static async Task<CostCenterStructure> LoadAsync(HakDbContext db, Guid companyId, CostCenterBasis view = CostCenterBasis.History)
    {
        var centers = await db.CostCenters.AsNoTracking().Where(c => c.CompanyId == companyId).ToListAsync();
        var changes = view == CostCenterBasis.Current ? [] : await db.CostCenterParentChanges.AsNoTracking().Where(c => c.CompanyId == companyId).ToListAsync();
        return new(centers, changes, view == CostCenterBasis.Current);
    }

    public IReadOnlyCollection<CostCenter> Centers => centers.Values;
    public bool Contains(Guid id) => centers.ContainsKey(id);
    /// <summary>Có trung tâm từng đổi cấp trên (báo cáo theo lịch sử khác báo cáo theo cơ cấu hiện tại).</summary>
    public bool HasMoves => changes.Values.Any(l => l.Count > 1);
    /// <summary>Trung tâm chưa có dòng lịch sử nào: mọi kỳ dùng cấp trên hiện tại.</summary>
    public IReadOnlyList<string> WithoutHistory => current ? [] : centers.Values.Where(c => !changes.ContainsKey(c.Id)).Select(c => c.Code).OrderBy(x => x, StringComparer.Ordinal).ToList();

    public Guid? ParentAt(Guid id, DateOnly date)
    {
        if (current || !changes.TryGetValue(id, out var list)) return centers.TryGetValue(id, out var c) ? c.ParentId : null;
        CostCenterParentChange? hit = null;
        foreach (var x in list) { if (x.EffectiveFrom <= date) hit = x; else break; }
        return (hit ?? list[0]).ParentId;
    }

    /// <summary>Trung tâm <paramref name="id"/> là <paramref name="root"/> hoặc nằm dưới nó vào ngày <paramref name="date"/>.</summary>
    public bool IsUnder(Guid id, Guid root, DateOnly date)
    {
        var seen = new HashSet<Guid>();
        for (Guid? c = id; c is { } x && seen.Add(x); c = ParentAt(x, date)) if (x == root) return true;
        return false;
    }

    /// <summary>Ngày đầu tiên, tính từ <paramref name="from"/>, mà <paramref name="id"/> nằm dưới <paramref name="root"/>; trống nếu không có ngày nào.</summary>
    public DateOnly? FirstUnder(Guid id, Guid root, DateOnly from)
    {
        foreach (var day in changes.Values.SelectMany(l => l).Select(x => x.EffectiveFrom).Where(d => d > from).Append(from).Distinct().Order())
            if (IsUnder(id, root, day)) return day;
        return null;
    }

    /// <summary>Cây vào một ngày: cấp trên của từng trung tâm, để xếp dòng báo cáo.</summary>
    public List<CostCenter> TreeAt(DateOnly date) => centers.Values.Select(c => new CostCenter { Id = c.Id, CompanyId = c.CompanyId, Code = c.Code, Name = c.Name, IsActive = c.IsActive, ParentId = ParentAt(c.Id, date), RowVersion = c.RowVersion }).ToList();

    /// <summary>
    /// Điều kiện lọc dòng sổ cái thuộc <paramref name="root"/> (gồm cấp dưới) theo cấp trên lúc phát sinh: mỗi trung tâm một hay vài khoảng ngày.
    /// </summary>
    public Expression<Func<JournalLine, bool>> LinesUnder(Guid root)
    {
        var breaks = changes.Values.SelectMany(l => l).Select(x => x.EffectiveFrom).Where(d => d != DateOnly.MinValue).Distinct().Order().ToList();
        var starts = new List<DateOnly> { DateOnly.MinValue }; starts.AddRange(breaks);
        var parts = new List<(Guid Center, DateOnly From, DateOnly? Before)>();
        foreach (var c in centers.Keys)
            for (var i = 0; i < starts.Count; i++)
            {
                if (!IsUnder(c, root, starts[i])) continue;
                DateOnly? before = i + 1 < starts.Count ? starts[i + 1] : null;
                if (parts.Count > 0 && parts[^1].Center == c && parts[^1].Before == starts[i]) parts[^1] = (c, parts[^1].From, before);
                else parts.Add((c, starts[i], before));
            }
        var l = Expression.Parameter(typeof(JournalLine), "l");
        var center = Expression.Property(l, nameof(JournalLine.CostCenterId)); var date = Expression.Property(l, nameof(JournalLine.PostingDate));
        Expression body = Expression.Constant(false);
        foreach (var p in parts)
        {
            Expression one = Expression.Equal(center, Expression.Constant((Guid?)p.Center, typeof(Guid?)));
            if (p.From != DateOnly.MinValue) one = Expression.AndAlso(one, Expression.GreaterThanOrEqual(date, Expression.Constant(p.From)));
            if (p.Before is { } b) one = Expression.AndAlso(one, Expression.LessThan(date, Expression.Constant(b)));
            body = Expression.OrElse(body, one);
        }
        return Expression.Lambda<Func<JournalLine, bool>>(body, l);
    }

    /// <summary>Lời ghi chú về cơ cấu đang dùng, cho màn hình, Excel và bản in.</summary>
    public IEnumerable<string> Notes()
    {
        if (current) { yield return "Đang xem theo cơ cấu bộ phận hiện tại: số của kỳ cũ cộng vào cấp trên hiện nay, có thể khác báo cáo đã lập trước đây."; yield break; }
        if (WithoutHistory.Count > 0)
            yield return $"Trung tâm {string.Join(", ", WithoutHistory.Take(10))}{(WithoutHistory.Count > 10 ? "…" : "")} chưa có lịch sử cấp trên (lập trước khi phần mềm lưu lịch sử): mọi kỳ tính theo cấp trên hiện tại.";
        if (changes.Values.Any(l => l.Any(x => x.Assumed)))
            yield return "Cấp trên trước lần đổi đầu tiên được ghi lại lúc đổi, áp cho mọi ngày trước lần đổi đó.";
    }
}
