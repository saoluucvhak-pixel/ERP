using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

/// <summary>Một nhóm trong tệp: loại (Đối tượng, Vật tư, TSCĐ, CCDC, Chi phí trả trước, Tài sản, Kho), mã, tên, mã nhóm cha.</summary>
public sealed record GroupImportRow(int Line, string? Domain, string? Code, string? Name, string? ParentCode = null, string? Note = null);
/// <summary>Xếp một mục đã có vào các nhóm (nhiều nhóm cách nhau dấu phẩy, nhóm đầu là nhóm chính).</summary>
public sealed record GroupMemberImportRow(int Line, string? Domain, string? Code, string? Groups);

/// <summary>
/// Dựng cây nhóm và xếp hàng loạt mục vào nhóm từ Excel/CSV. Cùng quy tắc với các phần nhập danh mục khác: có lỗi thì không ghi gì, mã đã có thì giữ nguyên;
/// xếp nhóm chỉ thêm, không gỡ mục khỏi nhóm cũ và không đổi nhóm chính đã chọn.
/// </summary>
public sealed partial class GroupService
{
    private static (GroupDomain Domain, AssetGroupKind? Kind)? DomainOf(string? raw) => VnText.Plain(raw ?? "") switch
    {
        "doi tuong" or "khach hang" or "nha cung cap" or "kh" or "ncc" or "partner" => (GroupDomain.Partner, null),
        "vat tu" or "hang hoa" or "vat tu hang hoa" or "hang" or "item" => (GroupDomain.Item, null),
        "kho" or "warehouse" => (GroupDomain.Warehouse, null),
        "tai san" or "tai san ccdc" or "asset" => (GroupDomain.Asset, null),
        "tscd" or "tai san co dinh" => (GroupDomain.Asset, AssetGroupKind.FixedAsset),
        "ccdc" or "cong cu dung cu" => (GroupDomain.Asset, AssetGroupKind.Tool),
        "chi phi tra truoc" or "tra truoc" or "cptt" => (GroupDomain.Asset, AssetGroupKind.Prepaid),
        _ => null,
    };
    private const string DomainHelp = "Đối tượng, Vật tư, TSCĐ, CCDC, Chi phí trả trước, Kho";

    public async Task<ImportResult> ImportTreeAsync(SessionContext ctx, IReadOnlyList<GroupImportRow> rows, bool commit)
    {
        ctx.Require(Permissions.CatalogManage);
        var issues = new List<ImportIssue>(); var notes = new List<string>(); var skipped = 0;
        RequireSize(rows.Count);
        var existing = (await db.CatalogGroups.AsNoTracking().Where(g => g.CompanyId == ctx.CompanyId).ToListAsync()).ToDictionary(g => (g.Domain, g.Code));
        var file = new Dictionary<(GroupDomain, string), (GroupImportRow Row, AssetGroupKind? Kind, string Name, string? Parent)>();
        foreach (var r in rows)
        {
            if (DomainOf(r.Domain) is not { } d) { issues.Add(new(r.Line, "Loại danh mục", $"Loại '{r.Domain}' không nhận ra (dùng: {DomainHelp}).")); continue; }
            var code = (r.Code ?? "").Trim().ToUpperInvariant();
            if (!CodeRule.IsMatch(code)) { issues.Add(new(r.Line, "Mã nhóm", $"Mã '{r.Code}' không hợp lệ (chữ hoa, số, dấu -; tối đa 20 ký tự).")); continue; }
            if (file.TryGetValue((d.Domain, code), out var first)) { issues.Add(new(r.Line, "Mã nhóm", $"Mã {code} trùng với dòng {first.Row.Line}.")); continue; }
            if (existing.TryGetValue((d.Domain, code), out var old))
            {
                skipped++;
                if (!string.IsNullOrWhiteSpace(r.Name) && r.Name.Trim() != old.Name) notes.Add($"Dòng {r.Line}: nhóm {code} đã có tên '{old.Name}', giữ nguyên.");
                continue;
            }
            if (string.IsNullOrWhiteSpace(r.Name)) { issues.Add(new(r.Line, "Tên nhóm", "Thiếu tên nhóm.")); continue; }
            var parent = string.IsNullOrWhiteSpace(r.ParentCode) ? null : r.ParentCode.Trim().ToUpperInvariant();
            file[(d.Domain, code)] = (r, d.Kind, r.Name.Trim(), parent);
        }
        // Nhóm cha tạo trước nhóm con, bất kể thứ tự dòng; còn sót lại là thiếu nhóm cha hoặc vòng.
        var order = new List<(GroupDomain Domain, string Code)>(); var done = existing.Keys.ToHashSet(); var left = file.Keys.ToList();
        while (left.Where(k => file[k].Parent is not { } p || done.Contains((k.Item1, p))).ToList() is { Count: > 0 } ready)
        {
            foreach (var k in ready) { order.Add(k); done.Add(k); }
            left = left.Except(ready).ToList();
        }
        foreach (var k in left)
            issues.Add(new(file[k].Row.Line, "Mã nhóm cha", left.Contains((k.Item1, file[k].Parent!)) ? $"Nhóm {k.Item2} và nhóm cha {file[k].Parent} chờ nhau (vòng, hoặc nhóm cha cũng lỗi)." : $"Không có nhóm cha {file[k].Parent} trong tệp hay trong danh mục cùng loại."));
        var result = new ImportResult(false, order.Count, skipped, issues.OrderBy(i => i.Line).ToList(), notes);
        if (!commit || issues.Count > 0 || order.Count == 0) return result;
        await db.InTransactionAsync(async () =>
        {
            var ids = existing.ToDictionary(x => x.Key, x => x.Value.Id);
            foreach (var k in order)
            {
                var (row, kind, name, parent) = file[k];
                try { ids[k] = (await CreateAsync(ctx, new GroupInput(k.Domain, k.Code, name, parent is null ? null : ids[(k.Domain, parent)], string.IsNullOrWhiteSpace(row.Note) ? null : row.Note.Trim(), AssetKind: kind))).Id; }
                catch (DomainException ex) { throw new DomainException(ex.Code, $"Dòng {row.Line}: {ex.Message}"); }
            }
        });
        return result with { Committed = true };
    }

    public async Task<ImportResult> ImportMembersAsync(SessionContext ctx, IReadOnlyList<GroupMemberImportRow> rows, bool commit)
    {
        ctx.Require(Permissions.CatalogManage);
        RequireSize(rows.Count);
        var issues = new List<ImportIssue>(); var notes = new List<string>(); var skipped = 0;
        var groups = (await db.CatalogGroups.AsNoTracking().Where(g => g.CompanyId == ctx.CompanyId).ToListAsync()).ToDictionary(g => (g.Domain, g.Code));
        var links = await db.CatalogGroupMembers.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId).Select(m => new { m.EntityId, m.GroupId, m.IsPrimary }).ToListAsync();
        var have = links.Select(l => (l.EntityId, l.GroupId)).ToHashSet();
        var domainOf = groups.Values.ToDictionary(g => g.Id, g => g.Domain);
        var primary = links.Where(l => l.IsPrimary).Select(l => (domainOf[l.GroupId], l.EntityId)).ToHashSet();
        var count = links.GroupBy(l => (domainOf[l.GroupId], l.EntityId)).ToDictionary(x => x.Key, x => x.Count());
        var codes = new Dictionary<GroupDomain, Dictionary<string, Guid>>();
        async Task<Dictionary<string, Guid>> CodesAsync(GroupDomain d) => codes.TryGetValue(d, out var c) ? c : codes[d] = d switch
        {
            GroupDomain.Partner => await db.BusinessPartners.Where(x => x.CompanyId == ctx.CompanyId).ToDictionaryAsync(x => x.Code, x => x.Id),
            GroupDomain.Item => await db.Items.Where(x => x.CompanyId == ctx.CompanyId).ToDictionaryAsync(x => x.Code, x => x.Id),
            GroupDomain.Asset => await db.LongTermAssets.Where(x => x.CompanyId == ctx.CompanyId).ToDictionaryAsync(x => x.Code, x => x.Id),
            _ => await db.Warehouses.Where(x => x.CompanyId == ctx.CompanyId).ToDictionaryAsync(x => x.Code, x => x.Id),
        };
        var cards = rows.Any(r => DomainOf(r.Domain)?.Domain == GroupDomain.Asset)
            ? (await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).Select(a => new { a.Id, a.Class, a.AllocationKind }).ToListAsync()).ToDictionary(a => a.Id) : [];
        var seen = new Dictionary<(GroupDomain, Guid), int>();
        var valid = new List<(GroupDomain Domain, Guid Entity, List<CatalogGroup> Add, Guid? Primary)>();
        foreach (var r in rows)
        {
            if (DomainOf(r.Domain) is not { } d) { issues.Add(new(r.Line, "Loại danh mục", $"Loại '{r.Domain}' không nhận ra (dùng: {DomainHelp}).")); continue; }
            var code = (r.Code ?? "").Trim().ToUpperInvariant();
            var known = await CodesAsync(d.Domain);
            if (!known.TryGetValue(code, out var entity) && !known.TryGetValue((r.Code ?? "").Trim(), out entity)) { issues.Add(new(r.Line, "Mã", $"Không có mã {r.Code} trong danh mục.")); continue; }
            if (seen.TryGetValue((d.Domain, entity), out var line)) { issues.Add(new(r.Line, "Mã", $"Mã {code} trùng với dòng {line}; ghi các nhóm trên cùng một dòng.")); continue; }
            seen[(d.Domain, entity)] = r.Line;
            var wanted = new List<CatalogGroup>(); var bad = false;
            foreach (var part in (r.Groups ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.ToUpperInvariant()).Distinct())
            {
                string? problem = !groups.TryGetValue((d.Domain, part), out var g) ? $"Không có nhóm {part} cho loại này." : !g.IsActive ? $"Nhóm {part} đã ngừng dùng."
                    : d.Domain == GroupDomain.Asset && g.AssetKind is { } k && !Fits(k, cards[entity].Class, cards[entity].AllocationKind) ? $"Nhóm {part} chỉ nhận {KindName(k)}." : null;
                if (problem is not null) { issues.Add(new(r.Line, "Nhóm", problem)); bad = true; } else wanted.Add(g!);
            }
            if (bad) continue;
            if (wanted.Count == 0) { issues.Add(new(r.Line, "Nhóm", "Thiếu mã nhóm.")); continue; }
            var add = wanted.Where(g => !have.Contains((entity, g.Id))).ToList();
            if (add.Count == 0) { skipped++; continue; }
            // Mục có từ hai nhóm mà chưa chọn nhóm chính: lấy nhóm ghi đầu tiên trong tệp.
            var many = count.GetValueOrDefault((d.Domain, entity)) + add.Count > 1;
            valid.Add((d.Domain, entity, add, many && !primary.Contains((d.Domain, entity)) ? wanted[0].Id : null));
        }
        var result = new ImportResult(false, valid.Count, skipped, issues.OrderBy(i => i.Line).ToList(), notes);
        if (!commit || issues.Count > 0 || valid.Count == 0) return result;
        await db.InTransactionAsync(async () =>
        {
            foreach (var v in valid) foreach (var g in v.Add)
                db.CatalogGroupMembers.Add(new CatalogGroupMember { Id = Ids.New(), CompanyId = ctx.CompanyId, GroupId = g.Id, EntityId = v.Entity, IsPrimary = g.Id == v.Primary });
            // Nhóm chính vừa chọn có thể là nhóm mục đã thuộc từ trước.
            foreach (var v in valid.Where(v => v.Primary is { } p && v.Add.All(g => g.Id != p)))
                (await db.CatalogGroupMembers.FirstAsync(m => m.GroupId == v.Primary && m.EntityId == v.Entity)).IsPrimary = true;
            await audit.AppendAsync(ctx.CompanyId, ctx, "import.group_members", "company", ctx.CompanyId.ToString(), new { items = valid.Count, links = valid.Sum(v => v.Add.Count), skipped });
            await db.SaveChangesAsync();
        });
        return result with { Committed = true };
    }

    private static void RequireSize(int count)
    {
        if (count > CatalogImportService.MaxRows) throw new DomainException(ErrorCodes.ValidationFailed, $"Tệp quá lớn: tối đa {CatalogImportService.MaxRows} dòng mỗi lần nhập.");
    }

    /// <summary>Thêm một mục danh mục và xếp ngay vào nhóm trong cùng giao dịch: không để lại mục đã thêm mà chưa vào nhóm.</summary>
    public async Task<Guid> CreateInGroupAsync(SessionContext ctx, GroupDomain domain, Guid? groupId, Func<Task<Guid>> create)
    {
        if (groupId is not { } gid) return await create();
        return await db.InTransactionAsync(async () => { var id = await create(); await SetGroupsOfAsync(ctx, domain, id, [gid]); return id; });
    }
}
