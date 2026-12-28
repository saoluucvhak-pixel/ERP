using Hak.Application.Fx;
using Hak.Application.Settlement;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Accounting;

/// <summary>Tìm chứng từ theo số, diễn giải và số tiền, cùng cách hiểu với các danh sách khác (<see cref="ListSearch"/>).</summary>
public static class VoucherSearch
{
    /// <summary>
    /// ID các chứng từ khớp, giữ thứ tự của <paramref name="ordered"/>. CSDL không bỏ dấu tiếng Việt được nên so ở máy chủ, chỉ đọc số và diễn giải; có điều kiện số tiền
    /// thì đọc thêm số tiền của chứng từ (tổng bên Nợ lưu sẵn, đúng số hiện ở danh sách).
    /// </summary>
    public static async Task<List<Guid>> FindIdsAsync(HakDbContext db, Guid companyId, IQueryable<Voucher> ordered, ListSearch find)
    {
        if (find.Errors.Count > 0) return [];
        if (find.UsesLines) return await ByLinesAsync(db, companyId, ordered, find);
        if (!find.HasAmount)
            return (await ordered.Select(v => new { v.Id, v.Number, v.Description }).ToListAsync()).Where(v => find.Matches(v.Number, [v.Description])).Select(v => v.Id).ToList();
        // Số tiền là tổng Nợ lưu sẵn (Phase65), không đọc dòng; điều kiện số tiền bắt buộc lọc luôn ở CSDL.
        return (await ByAmount(ordered, find).Select(v => new { v.Id, v.Number, v.Description, v.TotalDebitStored }).ToListAsync())
            .Where(v => find.Matches(v.Number, [v.Description], v.TotalDebitStored)).Select(v => v.Id).ToList();
    }

    /// <summary>Lọc ở CSDL theo các điều kiện số tiền bắt buộc (<see cref="ListSearch.RequiredAmounts"/>) trên tổng Nợ lưu sẵn; vẫn phải so đủ ở máy chủ sau đó.</summary>
    private static IQueryable<Voucher> ByAmount(IQueryable<Voucher> q, ListSearch find)
    {
        foreach (var (op, value) in find.RequiredAmounts())
            q = op switch
            {
                ">" => q.Where(v => v.TotalDebitStored > value),
                ">=" => q.Where(v => v.TotalDebitStored >= value),
                "<" => q.Where(v => v.TotalDebitStored < value),
                "<=" => q.Where(v => v.TotalDebitStored <= value),
                "!=" => q.Where(v => v.TotalDebitStored != value),
                _ => q.Where(v => v.TotalDebitStored == value),
            };
        return q;
    }

    /// <summary>Trường ô tìm của danh sách chứng từ: tk:, kh: xét trên từng dòng chứng từ; so: theo số chứng từ.</summary>
    public static readonly string[] Fields = [ListSearch.Account, ListSearch.Partner, ListSearch.Number];

    /// <summary>Tìm theo tài khoản, đối tượng của từng dòng (tk:131 kh:KH01 phải đúng trên cùng một dòng): đọc thêm tài khoản, đối tượng của các dòng.</summary>
    private static async Task<List<Guid>> ByLinesAsync(HakDbContext db, Guid companyId, IQueryable<Voucher> ordered, ListSearch find)
    {
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).Select(a => new { a.Id, a.Code, a.Name }).ToDictionaryAsync(a => a.Id, a => $"{a.Code} {a.Name}");
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == companyId).Select(p => new { p.Id, p.Code, p.Name, p.TaxCode }).ToDictionaryAsync(p => p.Id, p => $"{p.Code} | {p.Name} | {p.TaxCode}");
        // Đợt 7: tk:, kh: bắt buộc (không nằm trong OR, NOT) thì chứng từ phải có ít nhất một dòng mang tài khoản, đối tượng khớp; lọc bớt ở CSDL trước
        // rồi mới đọc dòng và so đủ (cùng một dòng, các điều kiện khác) như cũ. Ở 100.000 chứng từ, tk:131 không còn phải đọc mọi dòng của cả năm.
        foreach (var value in find.Required(ListSearch.Account))
        {
            var ids = accounts.Where(a => ListSearch.FieldMatches(ListSearch.Account, value, a.Value)).Select(a => a.Key).ToList();
            ordered = ordered.Where(v => v.Lines.Any(l => ids.Contains(l.AccountId)));
        }
        foreach (var value in find.Required(ListSearch.Partner))
        {
            var ids = partners.Where(p => ListSearch.FieldMatches(ListSearch.Partner, value, p.Value)).Select(p => (Guid?)p.Key).ToList();
            ordered = ordered.Where(v => v.Lines.Any(l => ids.Contains(l.PartnerId)));
        }
        var rows = await ByAmount(ordered, find).Select(v => new { v.Id, v.Number, v.Description, v.TotalDebitStored, Lines = v.Lines.Select(l => new { l.AccountId, l.PartnerId }).ToList() }).AsSplitQuery().ToListAsync();
        return rows.Where(v => find.Matches(new SearchRow(v.Number, [v.Description], [v.TotalDebitStored], null,
                [.. v.Lines.Select(l => SearchRow.Of((ListSearch.Account, accounts.GetValueOrDefault(l.AccountId)), (ListSearch.Partner, l.PartnerId is { } p ? partners.GetValueOrDefault(p) : null)))])))
            .Select(v => v.Id).ToList();
    }

    /// <summary>
    /// Chứng từ do một màn nhập liệu lập ra, để màn đó hiện lại các chứng từ cũ của mình. Thu, chi ngoại tệ có chiết khấu thanh toán mang nguồn của chiết khấu nên nhận theo cả khóa nguồn;
    /// chiết khấu thanh toán chia chiều mua, bán theo tài khoản công nợ của chứng từ.
    /// </summary>
    public static IQueryable<Voucher> MadeBy(HakDbContext db, IQueryable<Voucher> query, string screen) => screen switch
    {
        "fxpay" => query.Where(v => v.SourceSystem == FxPaymentService.Source || (v.SourceSystem == PaymentDiscountService.Source && v.SourceId != null && v.SourceId.StartsWith("FX:"))),
        "offset" => query.Where(v => v.SourceSystem == DebtOffsetService.Source),
        "paydiscount-sales" => Discounts(db, query, OpenItemNature.Receivable),
        "paydiscount-purchase" => Discounts(db, query, OpenItemNature.Payable),
        _ => throw new DomainException(ErrorCodes.ValidationFailed, $"Không có danh sách chứng từ của màn '{screen}'."),
    };

    private static IQueryable<Voucher> Discounts(HakDbContext db, IQueryable<Voucher> query, OpenItemNature nature) =>
        query.Where(v => v.SourceSystem == PaymentDiscountService.Source && v.Lines.Any(l => db.Accounts.Any(a => a.Id == l.AccountId && a.OpenItemNature == nature)));
}
