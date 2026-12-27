using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Application.Tax;
using Hak.Data;
using Hak.Domain.Books;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Books;

public sealed record VatReliefInput(VatReliefKind Kind, bool Settled, decimal Amount, DateOnly EntryDate, string DocumentNo, DateOnly DocumentDate, string Description);
public sealed record VatReliefRow(Guid Id, DateOnly EntryDate, string DocumentNo, DateOnly DocumentDate, string Description, decimal? Granted, decimal? Settled);
/// <summary>S62, S63. LedgerRefund (chỉ sổ hoàn thuế): tiền hoàn đã ghi Có tài khoản thuế GTGT được khấu trừ trên sổ cái trong kỳ, để so với số đã hoàn ở sổ này; null khi chưa khai tài khoản.</summary>
public sealed record VatReliefBook(VatReliefKind Kind, DateOnly From, DateOnly To, decimal Opening, IReadOnlyList<VatReliefRow> Rows, decimal TotalGranted, decimal TotalSettled, decimal Closing, decimal? LedgerRefund);

/// <summary>Sổ chi tiết thuế GTGT được hoàn lại, được miễn giảm. Ghi theo văn bản của cơ quan thuế và chứng từ nhận tiền; không tạo bút toán.</summary>
public sealed class VatReliefService(HakDbContext db, AuditService audit, IClock clock)
{
    private static void Require(SessionContext ctx) => ctx.RequireAny(Permissions.VoucherCreate, Permissions.TaxResult, Permissions.ConfigManage);

    private IQueryable<VatReliefEntry> Live(SessionContext ctx, VatReliefKind kind) => db.VatReliefEntries.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId && e.Kind == kind && e.VoidedAt == null);

    public async Task<VatReliefBook> BookAsync(SessionContext ctx, VatReliefKind kind, DateOnly from, DateOnly to)
    {
        ctx.Require(Permissions.ReportView);
        if (!Enum.IsDefined(kind)) throw new DomainException(ErrorCodes.ValidationFailed, "Loại sổ không hợp lệ.");
        if (to < from) throw new DomainException(ErrorCodes.ValidationFailed, "Khoảng ngày không hợp lệ.");
        var all = (await Live(ctx, kind).Where(e => e.EntryDate <= to).ToListAsync()).OrderBy(e => e.EntryDate).ThenBy(e => e.Settled).ThenBy(e => e.CreatedAt).ToList();
        var opening = all.Where(e => e.EntryDate < from).Sum(Effect);
        var rows = all.Where(e => e.EntryDate >= from).Select(e => new VatReliefRow(e.Id, e.EntryDate, e.DocumentNo, e.DocumentDate, e.Description, e.Settled ? null : e.Amount, e.Settled ? e.Amount : null)).ToList();
        var (granted, settled) = (rows.Sum(r => r.Granted ?? 0), rows.Sum(r => r.Settled ?? 0));
        return new VatReliefBook(kind, from, to, opening, rows, granted, settled, opening + granted - settled, kind == VatReliefKind.Refund ? await LedgerRefundAsync(ctx, from, to) : null);
    }

    private static decimal Effect(VatReliefEntry e) => e.Settled ? -e.Amount : e.Amount;

    private async Task<decimal?> LedgerRefundAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        var roles = await BookEntries.RoleAsync(db, ctx.CompanyId, "VAT_INPUT");
        if (roles.Count == 0) return null;
        var family = BookEntries.Family(await RegimeResolver.LabelsAsync(db, ctx.CompanyId, to), [.. roles]);
        var money = (await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.CashKind != CashKind.None).Select(a => a.Id).ToListAsync()).ToHashSet();
        // Tiền hoàn là Nợ tiền / Có thuế được khấu trừ, không có dòng khác; bút toán đảo của nó trừ ra.
        return (await BookEntries.LoadAsync(db, ctx, from, to, family)).Where(e => e.All(l => family.Contains(l.AccountId) || money.Contains(l.AccountId)) && e.Any(l => money.Contains(l.AccountId)))
            .SelectMany(e => e).Where(l => family.Contains(l.AccountId)).Sum(l => -l.Signed);
    }

    public async Task<Guid> AddAsync(SessionContext ctx, VatReliefInput input)
    {
        Require(ctx);
        if (!Enum.IsDefined(input.Kind)) throw new DomainException(ErrorCodes.ValidationFailed, "Loại sổ không hợp lệ.");
        TaxText.Money(input.Amount, "Số tiền thuế");
        if (input.EntryDate == default || input.DocumentDate == default) throw new DomainException(ErrorCodes.ValidationFailed, "Nhập ngày ghi sổ và ngày chứng từ.");
        var (number, text) = (TaxText.Required(input.DocumentNo, "số văn bản, chứng từ", 100), TaxText.Required(input.Description, "diễn giải", 500));
        return await db.InTransactionAsync(async () =>
        {
            var e = new VatReliefEntry { Id = Ids.New(), CompanyId = ctx.CompanyId, Kind = input.Kind, Settled = input.Settled, Amount = input.Amount, EntryDate = input.EntryDate, DocumentNo = number, DocumentDate = input.DocumentDate, Description = text, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
            RequireCovered([.. await Live(ctx, input.Kind).ToListAsync(), e], input.Kind);
            db.VatReliefEntries.Add(e);
            await audit.AppendAsync(ctx.CompanyId, ctx, "vat_relief.add", "vat_relief_entry", e.Id.ToString(), new { e.Kind, e.Settled, e.Amount, e.EntryDate, number, text });
            await db.SaveChangesAsync();
            return e.Id;
        });
    }

    public async Task VoidAsync(SessionContext ctx, Guid id, string reason)
    {
        Require(ctx);
        reason = TaxText.Required(reason, "lý do hủy", 500);
        await db.InTransactionAsync(async () =>
        {
            var e = await db.VatReliefEntries.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Dòng không tồn tại.");
            if (e.VoidedAt is not null) throw new DomainException(ErrorCodes.ValidationFailed, "Dòng này đã hủy.");
            RequireCovered(await Live(ctx, e.Kind).Where(x => x.Id != id).ToListAsync(), e.Kind);
            (e.VoidedAt, e.VoidedBy, e.VoidReason) = (clock.UtcNow, ctx.UserId, reason);
            await audit.AppendAsync(ctx.CompanyId, ctx, "vat_relief.void", "vat_relief_entry", id.ToString(), new { e.Kind, e.Settled, e.Amount, reason });
            await db.SaveChangesAsync();
            return true;
        });
    }

    /// <summary>Tại mọi ngày, số đã hoàn (đã miễn giảm) không được lớn hơn số được hoàn (được miễn giảm).</summary>
    private static void RequireCovered(IEnumerable<VatReliefEntry> entries, VatReliefKind kind)
    {
        var balance = 0m;
        foreach (var e in entries.OrderBy(e => e.EntryDate).ThenBy(e => e.Settled))
            if ((balance += Effect(e)) < 0)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Đến ngày {e.EntryDate.Vn()}, số đã {(kind == VatReliefKind.Refund ? "hoàn" : "miễn giảm")} lớn hơn số được {(kind == VatReliefKind.Refund ? "hoàn" : "miễn giảm")} {(-balance).Vn()} đồng. Ghi quyết định trước.");
    }
}
