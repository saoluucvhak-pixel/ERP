using Hak.Data;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Accounting;

/// <summary>
/// Bút toán đảo số dư đầu kỳ (OPB) trong cùng năm tài chính cũng là số dư đầu kỳ, không phải phát sinh: nhập sai, đảo rồi nhập lại thì cột đầu kỳ chỉ còn số đúng,
/// và báo cáo lưu chuyển tiền không có khoản thu chi giả. Sổ, bảng cân đối phát sinh và báo cáo theo mẫu dùng chung danh sách này.
/// </summary>
internal static class OpeningEntries
{
    /// <summary>Mã các bút toán đảo OPB (thường rỗng, nhiều nhất vài dòng mỗi công ty).</summary>
    public static Task<List<Guid>> ReversalIdsAsync(HakDbContext db, Guid companyId)
        => (from e in db.JournalEntries
            join v in db.Vouchers on e.VoucherId equals v.Id
            join o in db.Vouchers on v.ReversesVoucherId equals (Guid?)o.Id
            where v.CompanyId == companyId && o.VoucherType == VoucherTypes.OpeningBalance && o.FiscalYearId == v.FiscalYearId
            select e.Id).ToListAsync();
}
