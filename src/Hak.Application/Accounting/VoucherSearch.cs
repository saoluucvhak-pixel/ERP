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
    /// thì đọc thêm số tiền của chứng từ (tổng bên Nợ, đúng số hiện ở danh sách).
    /// </summary>
    public static async Task<List<Guid>> FindIdsAsync(IQueryable<Voucher> ordered, ListSearch find)
    {
        if (!find.HasAmount)
            return (await ordered.Select(v => new { v.Id, v.Number, v.Description }).ToListAsync()).Where(v => find.Matches(v.Number, [v.Description])).Select(v => v.Id).ToList();
        return (await ordered.Select(v => new { v.Id, v.Number, v.Description, Debits = v.Lines.Where(l => l.Side == Hak.Domain.Vouchers.Side.Debit).Select(l => l.Amount).ToList() }).AsSplitQuery().ToListAsync())
            .Where(v => find.Matches(v.Number, [v.Description], v.Debits.Sum(a => a))).Select(v => v.Id).ToList();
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
