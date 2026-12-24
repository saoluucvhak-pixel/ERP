using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Regime;
using Hak.Domain.Reports;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Regime;

/// <summary>Chế độ áp dụng tại một ngày: theo NĂM TÀI CHÍNH của công ty chứa ngày đó, không theo năm dương lịch và không theo ngày hôm nay.</summary>
public sealed record RegimeInfo(Guid VersionId, string Code, string Name, string VersionCode, VerificationStatus Status, DateOnly? YearStart)
{
    /// <summary>Bộ mẫu báo cáo tài chính của chế độ; null khi phần mềm chưa có bộ mẫu (chế độ siêu nhỏ).</summary>
    public StatementSet? Statements => StatementSet.For(Code);
}

/// <summary>Số hiệu, tên, cấp trên của tài khoản tại một ngày (chuyển chế độ đổi số hiệu nhưng sổ năm cũ phải in số hiệu cũ).</summary>
public sealed record AccountLabel(string Code, string Name, Guid? ParentId);

public static class RegimeResolver
{
    public static async Task<RegimeInfo> AtAsync(HakDbContext db, Guid companyId, DateOnly date)
    {
        var year = await db.FiscalYears.AsNoTracking().Where(f => f.CompanyId == companyId && f.StartDate <= date && f.EndDate >= date).Select(f => new { f.StartDate, f.RegimeVersionId }).FirstOrDefaultAsync();
        var versionId = year?.RegimeVersionId ?? await VersionForNewYearAsync(db, companyId, year?.StartDate ?? date);
        var x = await (from v in db.AccountingRegimeVersions join r in db.AccountingRegimes on v.RegimeId equals r.Id where v.Id == versionId
                       select new { v.Id, r.Code, r.Name, v.VersionCode, v.VerificationStatus }).AsNoTracking().FirstAsync();
        return new RegimeInfo(x.Id, x.Code, x.Name, x.VersionCode, x.VerificationStatus, year?.StartDate);
    }

    /// <summary>Phiên bản chế độ cho một năm bắt đầu ngày <paramref name="start"/>: năm trước ngày chuyển vẫn theo chế độ cũ, còn lại theo chế độ hiện hành của công ty.</summary>
    public static async Task<Guid> VersionForNewYearAsync(HakDbContext db, Guid companyId, DateOnly start)
        => await db.RegimeChanges.AsNoTracking().Where(c => c.CompanyId == companyId && c.Kind == RegimeChangeKind.Conversion && c.Status == RegimeChangeStatus.Applied && c.EffectiveDate > start)
               .OrderBy(c => c.EffectiveDate).Select(c => (Guid?)c.FromVersionId).FirstOrDefaultAsync()
           ?? await db.Companies.AsNoTracking().Where(c => c.Id == companyId).Select(c => c.RegimeVersionId).FirstAsync();

    /// <summary>
    /// Nhãn mọi tài khoản của công ty tại <paramref name="date"/>. Tài khoản mở mới khi chuyển chế độ có thể trùng số hiệu cũ của tài khoản khác;
    /// khi xem năm cũ, tài khoản đó mang dấu "~" ở đầu để không lẫn (nó chưa có bút toán trong năm cũ).
    /// </summary>
    public static async Task<Dictionary<Guid, AccountLabel>> LabelsAsync(HakDbContext db, Guid companyId, DateOnly date)
    {
        var labels = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).Select(a => new { a.Id, a.Code, a.Name, a.ParentId }).ToDictionaryAsync(a => a.Id, a => new AccountLabel(a.Code, a.Name, a.ParentId));
        var old = (await db.AccountCodeHistories.AsNoTracking().Where(h => h.CompanyId == companyId && h.ValidTo >= date).ToListAsync())
            .GroupBy(h => h.AccountId).Select(g => g.OrderBy(h => h.ValidTo).First()).ToList();
        if (old.Count == 0) return labels;
        foreach (var h in old) labels[h.AccountId] = new AccountLabel(h.Code, h.Name, h.ParentId);
        var historic = old.ToDictionary(h => h.AccountId, h => h.Code);
        var taken = historic.Values.ToHashSet(StringComparer.Ordinal);
        foreach (var (id, l) in labels.Where(x => !historic.ContainsKey(x.Key) && taken.Contains(x.Value.Code)).ToList()) labels[id] = l with { Code = "~" + l.Code };
        return labels;
    }

    /// <summary>Nhãn báo cáo của từng tài khoản tại <paramref name="date"/> (chỉ tài khoản có nhãn).</summary>
    public static async Task<Dictionary<Guid, string>> TagsAsync(HakDbContext db, Guid companyId, DateOnly date)
    {
        var tags = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && a.ReportTags != null).ToDictionaryAsync(a => a.Id, a => a.ReportTags!);
        foreach (var g in (await db.AccountTagHistories.AsNoTracking().Where(x => x.CompanyId == companyId && x.ValidTo >= date).ToListAsync()).GroupBy(x => x.AccountId))
            if (g.MinBy(x => x.ValidTo)!.Tags is { } old) tags[g.Key] = old; else tags.Remove(g.Key);
        return tags;
    }
}
