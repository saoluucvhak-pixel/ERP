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
                var stored = await Stored(ctx, touched).ToListAsync(cancellationToken);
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
        var stored = read(touched);
        foreach (var id in touched.Where(id => Tracked(ctx, id) is null)) ctx.Set<Voucher>().Find(id);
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

    private static bool Changed(EntityEntry e, string property) => e.Property(property) is { IsModified: true } p && !Equals(p.OriginalValue, p.CurrentValue);

    private static IQueryable<StoredLine> Stored(DbContext ctx, HashSet<Guid> ids) =>
        ctx.Set<VoucherLine>().AsNoTracking().Where(l => ids.Contains(l.VoucherId)).Select(l => new StoredLine(l.Id, l.VoucherId, l.Side, l.Amount));

    private static EntityEntry<Voucher>? Tracked(DbContext ctx, Guid id) => ctx.ChangeTracker.Entries<Voucher>().FirstOrDefault(e => e.Entity.Id == id);

    private static async Task LoadMissingAsync(DbContext ctx, HashSet<Guid> ids, CancellationToken ct)
    {
        foreach (var id in ids.Where(id => Tracked(ctx, id) is null).ToList()) await ctx.Set<Voucher>().FindAsync([id], ct);
    }

    /// <summary>Tổng = dòng đang theo dõi (trừ dòng đã xóa) + dòng trong CSDL chưa nạp. Chỉ gán khi khác để không chạm chứng từ không đổi.</summary>
    private static void Write(DbContext ctx, HashSet<Guid> ids, List<StoredLine> stored)
    {
        var lines = ctx.ChangeTracker.Entries<VoucherLine>().ToList();
        var seen = lines.Select(e => e.Entity.Id).ToHashSet();
        foreach (var id in ids)
        {
            if (Tracked(ctx, id) is not { } voucher || voucher.State == EntityState.Deleted) continue;
            var total = lines.Where(e => e.State is not (EntityState.Deleted or EntityState.Detached) && e.Entity.VoucherId == id && e.Entity.Side == Side.Debit).Sum(e => e.Entity.Amount)
                + stored.Where(l => l.VoucherId == id && !seen.Contains(l.Id) && l.Side == Side.Debit).Sum(l => l.Amount);
            if (voucher.Entity.TotalDebitStored != total) voucher.Entity.TotalDebitStored = total;
        }
    }
}
