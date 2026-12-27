using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

/// <summary>Các mục thuộc một nhóm, gồm mọi nhóm con: dùng làm điều kiện lọc của danh sách chứng từ (theo nhóm đối tượng, nhóm vật tư).</summary>
public static class GroupScope
{
    public static async Task<IQueryable<Guid>> EntitiesAsync(HakDbContext db, Guid companyId, GroupDomain domain, Guid groupId)
    {
        var parents = await db.CatalogGroups.AsNoTracking().Where(g => g.CompanyId == companyId && g.Domain == domain).Select(g => new { g.Id, g.ParentId }).ToListAsync();
        if (parents.All(g => g.Id != groupId)) throw new DomainException(ErrorCodes.NotFound, "Nhóm không tồn tại hoặc thuộc loại danh mục khác.");
        var kids = parents.Where(g => g.ParentId != null).ToLookup(g => g.ParentId!.Value, g => g.Id);
        var ids = new List<Guid> { groupId };
        for (var i = 0; i < ids.Count; i++) ids.AddRange(kids[ids[i]].Where(k => !ids.Contains(k)));
        return db.CatalogGroupMembers.Where(m => m.CompanyId == companyId && ids.Contains(m.GroupId)).Select(m => m.EntityId);
    }
}
