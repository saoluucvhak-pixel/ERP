using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

public sealed record UnitInput(string Code, string Name, bool IsActive = true);
public sealed record UnitView(Guid Id, string Code, string Name, bool IsActive, int Items, long RowVersion);
/// <summary>Một cách ghi đơn vị đang có trên vật tư: số vật tư dùng làm đơn vị chính, làm đơn vị quy đổi, đã có trong danh mục chưa.</summary>
public sealed record UnitSpelling(string Text, int MainItems, int AltItems, bool InCatalog);
/// <summary>Các cách ghi đọc giống nhau khi bỏ dấu, hoa thường, dấu câu ("Tấn", "tấn", "TẤN"); hoặc cách ghi chưa có trong danh mục. Chỉ để xem, không tự gộp.</summary>
public sealed record UnitGroup(string Key, IReadOnlyList<UnitSpelling> Spellings, string? Suggested);
public sealed record UnitUsage(IReadOnlyList<UnitGroup> Groups, int ItemsOutsideCatalog);
public sealed record UnitMapResult(string From, string To, int MainItems, int AltItems);

/// <summary>
/// Danh mục đơn vị tính (chị duyệt 28/12/2026): mã không trùng trong công ty kể cả khi chỉ khác hoa thường hoặc dấu; vật tư mới, hoặc vật tư đổi đơn vị, phải chọn đơn vị
/// trong danh mục khi công ty đã khai danh mục; vật tư cũ giữ nguyên chữ đang ghi cho tới khi người dùng xác nhận gộp. Hệ số quy đổi theo từng vật tư, BDMT theo độ khô để riêng.
/// </summary>
public sealed class UnitService(HakDbContext db, AuditService audit, IClock clock)
{
    private static string Key(string s) => VnText.Plain(s).Replace(" ", "");

    public async Task<IReadOnlyList<UnitView>> ListAsync(SessionContext ctx)
    {
        var units = await db.UnitsOfMeasure.AsNoTracking().Where(u => u.CompanyId == ctx.CompanyId).OrderBy(u => u.Code).ToListAsync();
        var used = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).Select(i => i.Unit).ToListAsync();
        return units.Select(u => new UnitView(u.Id, u.Code, u.Name, u.IsActive, used.Count(x => x == u.Code), u.RowVersion)).ToList();
    }

    public async Task<UnitOfMeasure> SaveAsync(SessionContext ctx, Guid? id, UnitInput input, long? expectedVersion = null)
    {
        ctx.Require(Permissions.CatalogManage);
        var code = (input.Code ?? "").Trim();
        if (code.Length is 0 or > 20) throw new DomainException(ErrorCodes.ValidationFailed, "Mã đơn vị tính từ 1 đến 20 ký tự.");
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Tên đơn vị tính bắt buộc, tối đa 100 ký tự.");
        return await db.InTransactionAsync(async () =>
        {
            UnitOfMeasure u;
            if (id is { } existing)
            {
                u = await db.UnitsOfMeasure.FirstOrDefaultAsync(x => x.Id == existing && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Đơn vị tính không tồn tại.");
                if (expectedVersion is { } ev && u.RowVersion != ev) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Đơn vị {u.Code} vừa được người khác sửa. Tải lại rồi sửa tiếp.");
                if (code != u.Code) throw new DomainException(ErrorCodes.ValidationFailed, $"Mã đơn vị {u.Code} không đổi được vì vật tư, chứng từ đang ghi theo mã này. Lập mã mới rồi gộp.");
                var before = new { u.Name, u.IsActive };
                u.Name = input.Name.Trim(); u.IsActive = input.IsActive; u.RowVersion++;
                await audit.AppendAsync(ctx.CompanyId, ctx, "unit.update", "unit", u.Id.ToString(), new { u.Code, before, after = new { u.Name, u.IsActive } }, u.RowVersion);
            }
            else
            {
                var all = await db.UnitsOfMeasure.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId).Select(x => x.Code).ToListAsync();
                if (all.FirstOrDefault(c => Key(c) == Key(code)) is { } clash)
                    throw new DomainException(ErrorCodes.DuplicateCode, clash == code ? $"Đơn vị {code} đã có." : $"Đơn vị {code} đọc giống {clash} đã có trong danh mục. Dùng {clash}.");
                u = new UnitOfMeasure { Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, Name = input.Name.Trim(), IsActive = input.IsActive, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1 };
                db.UnitsOfMeasure.Add(u);
                await audit.AppendAsync(ctx.CompanyId, ctx, "unit.create", "unit", u.Id.ToString(), new { u.Code, u.Name }, u.RowVersion);
            }
            await db.SaveChangesAsync();
            return u;
        });
    }

    /// <summary>Thống kê cách ghi đơn vị trên vật tư, gom các cách ghi đọc giống nhau; chỉ những nhóm cần xem (nhiều cách ghi, hoặc chưa có trong danh mục).</summary>
    public async Task<UnitUsage> UsageAsync(SessionContext ctx)
    {
        var catalog = await db.UnitsOfMeasure.AsNoTracking().Where(u => u.CompanyId == ctx.CompanyId).Select(u => new { u.Code, u.IsActive }).ToListAsync();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).Select(i => new { i.Unit, i.AltUnit }).ToListAsync();
        var texts = items.Select(i => i.Unit).Concat(items.Where(i => i.AltUnit != null).Select(i => i.AltUnit!)).Concat(catalog.Select(c => c.Code)).Distinct(StringComparer.Ordinal).ToList();
        var codes = catalog.Select(c => c.Code).ToHashSet(StringComparer.Ordinal);
        var groups = texts.GroupBy(Key).Select(g =>
        {
            var spellings = g.OrderBy(t => t, StringComparer.Ordinal).Select(t => new UnitSpelling(t, items.Count(i => i.Unit == t), items.Count(i => i.AltUnit == t), codes.Contains(t))).ToList();
            var suggested = catalog.Where(c => c.IsActive && g.Contains(c.Code)).Select(c => c.Code).FirstOrDefault();
            return new UnitGroup(g.Key, spellings, suggested);
        }).Where(g => g.Spellings.Count(s => s.MainItems + s.AltItems > 0 || s.InCatalog) > 1 || g.Spellings.Any(s => !s.InCatalog && s.MainItems + s.AltItems > 0))
          .OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        return new UnitUsage(groups, items.Count(i => !codes.Contains(i.Unit)));
    }

    /// <summary>
    /// Người dùng xác nhận một cách ghi cũ là đơn vị <paramref name="to"/> của danh mục: đổi chữ đơn vị trên mọi vật tư đang ghi <paramref name="from"/> (đơn vị chính và đơn vị quy đổi).
    /// Chỉ đổi chữ hiển thị, không đổi số lượng hay hệ số; người xác nhận chịu trách nhiệm hai cách ghi là cùng một đơn vị. <paramref name="seenItems"/>: số vật tư người dùng đã thấy, khác thì từ chối.
    /// </summary>
    public async Task<UnitMapResult> MapAsync(SessionContext ctx, string from, string to, int seenItems)
    {
        ctx.Require(Permissions.CatalogManage);
        if (string.IsNullOrEmpty(from) || from == to) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn cách ghi cũ khác đơn vị trong danh mục.");
        return await db.InTransactionAsync(async () =>
        {
            var target = await db.UnitsOfMeasure.AsNoTracking().FirstOrDefaultAsync(u => u.CompanyId == ctx.CompanyId && u.Code == to && u.IsActive)
                         ?? throw new DomainException(ErrorCodes.ValidationFailed, $"Đơn vị {to} không có trong danh mục hoặc đã ngừng dùng.");
            if (await db.UnitsOfMeasure.AnyAsync(u => u.CompanyId == ctx.CompanyId && u.Code == from))
                throw new DomainException(ErrorCodes.ValidationFailed, $"{from} là một mã trong danh mục; ngừng dùng mã đó thay vì gộp.");
            var items = await db.Items.Where(i => i.CompanyId == ctx.CompanyId && (i.Unit == from || i.AltUnit == from)).ToListAsync();
            if (items.Count != seenItems) throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Số vật tư ghi {from} vừa thay đổi ({items.Count}, bạn đã xem {seenItems}). Tải lại rồi xác nhận lại.");
            if (items.FirstOrDefault(i => i.Unit == from && i.AltUnit == target.Code || i.AltUnit == from && i.Unit == target.Code) is { } both)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Vật tư {both.Code} có cả {from} và {target.Code}: đơn vị chính và đơn vị quy đổi sẽ trùng nhau. Sửa vật tư đó trước.");
            var main = 0; var alt = 0;
            foreach (var i in items)
            {
                if (i.Unit == from) { i.Unit = target.Code; main++; }
                if (i.AltUnit == from) { i.AltUnit = target.Code; alt++; }
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "unit.map", "unit", target.Id.ToString(), new { from, to = target.Code, items = items.Select(i => i.Code).ToList() });
            await db.SaveChangesAsync();
            return new UnitMapResult(from, target.Code, main, alt);
        });
    }

    /// <summary>
    /// Đơn vị khi lập vật tư hoặc đổi đơn vị: công ty đã khai danh mục thì phải là mã đang dùng trong danh mục (gõ khác hoa thường được đưa về đúng mã); chưa khai danh mục thì giữ như cũ.
    /// </summary>
    public static async Task<string> RequireAsync(HakDbContext db, Guid companyId, string unit, string what = "Đơn vị tính")
    {
        var typed = unit.Trim();
        var catalog = await db.UnitsOfMeasure.AsNoTracking().Where(u => u.CompanyId == companyId).Select(u => new { u.Code, u.IsActive }).ToListAsync();
        if (catalog.Count == 0) return typed;
        var hit = catalog.FirstOrDefault(u => u.Code == typed) ?? catalog.FirstOrDefault(u => Key(u.Code) == Key(typed));
        if (hit is null) throw new DomainException(ErrorCodes.ValidationFailed, $"{what} \"{typed}\" chưa có trong danh mục đơn vị tính. Thêm ở Danh mục → Kho, vật tư → Đơn vị tính, hoặc chọn đơn vị có sẵn.");
        if (!hit.IsActive) throw new DomainException(ErrorCodes.ValidationFailed, $"{what} {hit.Code} đã ngừng dùng trong danh mục.");
        return hit.Code;
    }
}
