using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

public enum SimilarNameKind { Partner = 1, Item = 2, Warehouse = 3, PartnerGroup = 4, ItemGroup = 5, AssetGroup = 6, WarehouseGroup = 7 }
public enum SimilarReason { SameName = 1, CloseName = 2, SameTaxCode = 3 }

/// <summary>ExcludeId: mục đang sửa, không so với chính nó. TaxCode chỉ dùng cho đối tượng.</summary>
public sealed record SimilarNameQuery(SimilarNameKind Kind, string Name, string? TaxCode = null, Guid? ExcludeId = null);
public sealed record SimilarEntry(Guid Id, string Code, string Name, bool IsActive, SimilarReason Reason);

/// <summary>Tìm mục danh mục có tên gần trùng hoặc trùng mã số thuế trước khi thêm. Chỉ để cảnh báo: việc thêm không bị chặn, vì hai đối tượng khác nhau vẫn có thể trùng tên.</summary>
public sealed class SimilarNameService(HakDbContext db)
{
    public const int MaxHits = 5;

    public async Task<IReadOnlyList<SimilarEntry>> FindAsync(SessionContext ctx, SimilarNameQuery q)
    {
        ctx.Require(Permissions.CatalogManage);
        var rows = await RowsAsync(ctx.CompanyId, q.Kind);
        var index = new NameIndex<Row>(q.Kind == SimilarNameKind.Partner);
        foreach (var r in rows.Where(r => r.Id != q.ExcludeId)) index.Add(r, r.Name);
        var hits = index.Find(q.Name ?? "").Select(m => (Row: m.Key, Reason: m.Kind == NameMatchKind.Same ? SimilarReason.SameName : SimilarReason.CloseName)).ToList();
        if (TaxKey(q.TaxCode) is { } tax)
            hits.AddRange(rows.Where(r => r.Id != q.ExcludeId && TaxKey(r.TaxCode) == tax && hits.All(h => h.Row.Id != r.Id)).Select(r => (r, SimilarReason.SameTaxCode)));
        return hits.OrderBy(h => h.Reason == SimilarReason.CloseName).ThenBy(h => h.Row.Code, StringComparer.Ordinal).Take(MaxHits)
            .Select(h => new SimilarEntry(h.Row.Id, h.Row.Code, h.Row.Name, h.Row.IsActive, h.Reason)).ToList();
    }

    /// <summary>Mã số thuế bỏ khoảng trắng; giữ đuôi -001 vì chi nhánh là đối tượng riêng.</summary>
    internal static string? TaxKey(string? taxCode)
    {
        var s = string.Concat((taxCode ?? "").Where(c => !char.IsWhiteSpace(c)));
        return s.Length == 0 ? null : s.ToUpperInvariant();
    }

    private sealed record Row(Guid Id, string Code, string Name, bool IsActive, string? TaxCode);

    private Task<List<Row>> RowsAsync(Guid company, SimilarNameKind kind) => kind switch
    {
        SimilarNameKind.Partner => db.BusinessPartners.AsNoTracking().Where(x => x.CompanyId == company).Select(x => new Row(x.Id, x.Code, x.Name, x.IsActive, x.TaxCode)).ToListAsync(),
        SimilarNameKind.Item => db.Items.AsNoTracking().Where(x => x.CompanyId == company).Select(x => new Row(x.Id, x.Code, x.Name, x.IsActive, null)).ToListAsync(),
        SimilarNameKind.Warehouse => db.Warehouses.AsNoTracking().Where(x => x.CompanyId == company).Select(x => new Row(x.Id, x.Code, x.Name, x.IsActive, null)).ToListAsync(),
        SimilarNameKind.PartnerGroup => GroupsAsync(company, GroupDomain.Partner),
        SimilarNameKind.ItemGroup => GroupsAsync(company, GroupDomain.Item),
        SimilarNameKind.AssetGroup => GroupsAsync(company, GroupDomain.Asset),
        SimilarNameKind.WarehouseGroup => GroupsAsync(company, GroupDomain.Warehouse),
        _ => throw new DomainException(ErrorCodes.ValidationFailed, "Loại danh mục không hợp lệ."),
    };

    private Task<List<Row>> GroupsAsync(Guid company, GroupDomain domain)
        => db.CatalogGroups.AsNoTracking().Where(x => x.CompanyId == company && x.Domain == domain).Select(x => new Row(x.Id, x.Code, x.Name, x.IsActive, null)).ToListAsync();
}
