using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Hak.Data;

/// <summary>
/// Giữ <see cref="Voucher.TotalDebitStored"/> luôn bằng tổng bên Nợ của các dòng (28/12/2026, chị duyệt migration tăng tốc tìm theo số tiền).
/// Chạy trước <see cref="LedgerImmutabilityInterceptor"/> để lớp khóa sổ thấy đúng trạng thái cuối: dòng chỉ đổi được khi chứng từ còn nháp,
/// nên chứng từ đã ghi sổ không bao giờ bị ghi lại cột này.
/// Dòng thay đổi mà không nạp đủ dòng của chứng từ thì đọc phần còn lại trong CSDL, không cộng thiếu.
/// </summary>
public sealed class VoucherTotalsInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is { } ctx) Apply(ctx, ids => Stored(ctx, ids).ToList());
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } ctx)
        {
            var touched = Touched(ctx);
            if (touched.Count > 0)
            {
                var existing = Existing(ctx, touched);
                var stored = existing.Count == 0 ? [] : await Stored(ctx, existing).ToListAsync(cancellationToken);
                await LoadMissingAsync(ctx, touched, cancellationToken);
                Write(ctx, touched, stored);
            }
        }
        return result;
    }

    private static void Apply(DbContext ctx, Func<HashSet<Guid>, List<StoredLine>> read)
    {
        var touched = Touched(ctx);
        if (touched.Count == 0) return;
        var stored = read(Existing(ctx, touched));
        foreach (var id in Untracked(ctx, touched)) ctx.Set<Voucher>().Find(id);
        Write(ctx, touched, stored);
    }

    private sealed record StoredLine(Guid Id, Guid VoucherId, Side Side, decimal Amount);

    /// <summary>Chứng từ mới, và chứng từ có dòng thêm, xóa hoặc đổi số tiền, bên Nợ/Có, chứng từ cha.</summary>
    private static HashSet<Guid> Touched(DbContext ctx)
    {
        var ids = new HashSet<Guid>();
        foreach (var e in ctx.ChangeTracker.Entries<Voucher>())
            if (e.State == EntityState.Added) ids.Add(e.Entity.Id);
        foreach (var e in ctx.ChangeTracker.Entries<VoucherLine>())
        {
            if (e.State is EntityState.Added or EntityState.Deleted) ids.Add(e.Entity.VoucherId);
            if (e.State == EntityState.Modified && (Changed(e, nameof(VoucherLine.Amount)) || Changed(e, nameof(VoucherLine.Side)) || Changed(e, nameof(VoucherLine.VoucherId))))
            {
                ids.Add(e.Entity.VoucherId);
                if (e.OriginalValues[nameof(VoucherLine.VoucherId)] is Guid before) ids.Add(before);
            }
        }
        return ids;
    }

    /// <summary>Chứng từ đã có trong CSDL (chứng từ mới thêm thì chưa có dòng nào trong CSDL, khỏi đọc).</summary>
    private static HashSet<Guid> Existing(DbContext ctx, HashSet<Guid> ids)
    {
        var added = ctx.ChangeTracker.Entries<Voucher>().Where(e => e.State == EntityState.Added).Select(e => e.Entity.Id).ToHashSet();
        return ids.Where(id => !added.Contains(id)).ToHashSet();
    }

    private static bool Changed(EntityEntry e, string property) => e.Property(property) is { IsModified: true } p && !Equals(p.OriginalValue, p.CurrentValue);

    private static IQueryable<StoredLine> Stored(DbContext ctx, HashSet<Guid> ids) =>
        ctx.Set<VoucherLine>().AsNoTracking().Where(l => ids.Contains(l.VoucherId)).Select(l => new StoredLine(l.Id, l.VoucherId, l.Side, l.Amount));

    /// <summary>Chứng từ có dòng thay đổi mà chính chứng từ chưa nạp: nạp để ghi được cột tổng.</summary>
    private static List<Guid> Untracked(DbContext ctx, HashSet<Guid> ids)
    {
        var tracked = ctx.ChangeTracker.Entries<Voucher>().Select(e => e.Entity.Id).ToHashSet();
        return ids.Where(id => !tracked.Contains(id)).ToList();
    }

    private static async Task LoadMissingAsync(DbContext ctx, HashSet<Guid> ids, CancellationToken ct)
    {
        foreach (var id in Untracked(ctx, ids)) await ctx.Set<Voucher>().FindAsync([id], ct);
    }

    /// <summary>Tổng = dòng đang theo dõi (trừ dòng đã xóa) + dòng trong CSDL chưa nạp. Chỉ gán khi khác để không chạm chứng từ không đổi.</summary>
    private static void Write(DbContext ctx, HashSet<Guid> ids, List<StoredLine> stored)
    {
        var lines = ctx.ChangeTracker.Entries<VoucherLine>().ToList();
        var seen = lines.Select(e => e.Entity.Id).ToHashSet();
        var tracked = lines.Where(e => e.State is not (EntityState.Deleted or EntityState.Detached) && e.Entity.Side == Side.Debit)
            .GroupBy(e => e.Entity.VoucherId).ToDictionary(g => g.Key, g => g.Sum(e => e.Entity.Amount));
        var fromDb = stored.Where(l => !seen.Contains(l.Id) && l.Side == Side.Debit).GroupBy(l => l.VoucherId).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));
        var vouchers = ctx.ChangeTracker.Entries<Voucher>().Where(e => ids.Contains(e.Entity.Id) && e.State != EntityState.Deleted).ToList();
        foreach (var voucher in vouchers)
        {
            var id = voucher.Entity.Id;
            var total = tracked.GetValueOrDefault(id) + fromDb.GetValueOrDefault(id);
            if (voucher.Entity.TotalDebitStored != total) voucher.Entity.TotalDebitStored = total;
        }
    }
}
