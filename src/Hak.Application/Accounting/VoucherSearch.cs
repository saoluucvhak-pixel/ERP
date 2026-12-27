using Hak.Application.Fx;
using Hak.Application.Settlement;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Accounting;

/// <summary>Tìm chứng từ theo số và diễn giải: nhiều từ (phải có đủ), không phân biệt dấu, hoa thường, dấu câu.</summary>
public static class VoucherSearch
{
    public static string[] Words(string? text) => VnText.Plain(text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    public static bool Matches(string[] words, string number, string description)
    {
        // Từ một, hai ký tự chỉ so với diễn giải: số chứng từ nào cũng có năm nên gõ "phòng 2" sẽ khớp cả "phòng 1" của 2026.
        var (no, text) = (VnText.Plain(number), VnText.Plain(description));
        return words.All(w => text.Contains(w) || (w.Length > 2 && no.Contains(w)));
    }

    /// <summary>ID các chứng từ khớp, theo ngày hạch toán rồi số. CSDL không bỏ dấu tiếng Việt được nên so ở máy chủ, chỉ đọc số và diễn giải.</summary>
    public static async Task<List<Guid>> FindIdsAsync(IQueryable<Voucher> query, string[] words)
        => (await query.OrderBy(v => v.PostingDate).ThenBy(v => v.Number).Select(v => new { v.Id, v.Number, v.Description }).ToListAsync())
            .Where(v => Matches(words, v.Number, v.Description)).Select(v => v.Id).ToList();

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
