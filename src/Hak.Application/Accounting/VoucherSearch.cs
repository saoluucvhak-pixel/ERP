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
}
