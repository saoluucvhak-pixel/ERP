using System.Text.Json;
using Hak.Application.Common;
using Hak.Application.Regime;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Printing;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Printing;

public sealed record PrintCompany(string Name, string? TaxCode, string? Address);
public sealed record PrintParty(string Code, string Name, string? TaxCode, string? Address);
public sealed record PrintAccount(string Code, string Name, bool Cash);
public sealed record PrintItem(string Code, string Name, string Unit);
public sealed record PrintWarehouse(string Code, string Name);
public sealed record PrintBank(string BankName, string AccountNo, string AccountName);

/// <summary>Thông tin danh mục cần để in một chứng từ, tra theo Id.</summary>
public sealed record PrintFacts(PrintCompany Company, Dictionary<Guid, PrintParty> Partners, Dictionary<Guid, PrintAccount> Accounts,
    Dictionary<Guid, PrintItem> Items, Dictionary<Guid, PrintWarehouse> Warehouses, PrintBank? Payer = null);

public sealed record PrintKeys(IEnumerable<Guid?> Partners, IEnumerable<Guid?> Accounts, IEnumerable<Guid?>? Items = null, IEnumerable<Guid?>? Warehouses = null, Guid? PayerAccount = null);

/// <summary>Đọc thông tin danh mục để in và chụp lại lúc ghi sổ hoặc duyệt, trong cùng giao dịch của chứng từ.</summary>
public static class PrintCapture
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<PrintFacts> ReadAsync(HakDbContext db, Guid companyId, DateOnly date, PrintKeys keys)
    {
        static List<Guid> Ids(IEnumerable<Guid?>? ids) => ids?.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList() ?? [];
        var company = await db.Companies.AsNoTracking().Where(c => c.Id == companyId).Select(c => new PrintCompany(c.Name, c.TaxCode, c.Address)).FirstAsync();
        var partnerIds = Ids(keys.Partners); var accountIds = Ids(keys.Accounts); var itemIds = Ids(keys.Items); var warehouseIds = Ids(keys.Warehouses);
        var partners = partnerIds.Count == 0 ? [] : await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == companyId && partnerIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => new PrintParty(p.Code, p.Name, p.TaxCode, p.Address));
        var accounts = accountIds.Count == 0 ? [] : await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => new PrintAccount(a.Code, a.Name, a.CashKind != CashKind.None));
        // Chuyển chế độ đổi số hiệu của chính tài khoản đó: chứng từ in theo số hiệu của ngày ghi sổ.
        if (accounts.Count > 0 && await db.AccountCodeHistories.AnyAsync(h => h.CompanyId == companyId && h.ValidTo >= date))
        {
            var labels = await RegimeResolver.LabelsAsync(db, companyId, date);
            foreach (var id in accounts.Keys.ToList()) if (labels.TryGetValue(id, out var l)) accounts[id] = accounts[id] with { Code = l.Code, Name = l.Name };
        }
        var items = itemIds.Count == 0 ? [] : await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => new PrintItem(i.Code, i.Name, i.Unit));
        var warehouses = warehouseIds.Count == 0 ? [] : await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == companyId && warehouseIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => new PrintWarehouse(w.Code, w.Name));
        PrintBank? payer = null;
        if (keys.PayerAccount is { } bankAccount)
        {
            // Nhiều số tài khoản cùng gắn một TK sổ cái thì không tự chọn: để trống cho người ký ghi.
            var own = await db.CompanyBankAccounts.AsNoTracking().Where(b => b.CompanyId == companyId && b.AccountId == bankAccount && b.IsActive).Take(2).ToListAsync();
            if (own.Count == 1) payer = new PrintBank(string.IsNullOrWhiteSpace(own[0].Branch) ? own[0].BankName : $"{own[0].BankName} – {own[0].Branch}", own[0].AccountNo, own[0].AccountName);
        }
        return new PrintFacts(company, partners, accounts, items, warehouses, payer);
    }

    /// <summary>Thêm bản chụp vào giao dịch đang mở; người gọi lưu.</summary>
    public static async Task AddAsync(HakDbContext db, IClock clock, Guid companyId, Guid userId, string type, Guid documentId, DateOnly date, PrintKeys keys)
    {
        var facts = await ReadAsync(db, companyId, date, keys);
        db.DocumentPrintFacts.Add(new DocumentPrintFacts
        {
            Id = Ids.New(), CompanyId = companyId, DocumentType = type, DocumentId = documentId, FactsJson = JsonSerializer.Serialize(facts, Json), CapturedAt = clock.UtcNow, CapturedBy = userId,
        });
    }
}
