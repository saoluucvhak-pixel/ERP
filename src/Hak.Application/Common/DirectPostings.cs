using Hak.Data;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Common;

/// <summary>Một dòng ghi sổ bằng chứng từ thường (không do phân hệ HAK.* lập) vào tài khoản mà một phân hệ theo dõi. Signed: Nợ dương.</summary>
public sealed class DirectPosting
{
    public Guid LineId { get; init; }
    public Guid VoucherId { get; init; }
    public string Number { get; init; } = "";
    public DateOnly PostingDate { get; init; }
    public string AccountCode { get; init; } = "";
    public decimal Signed { get; init; }
}

/// <summary>
/// Bút toán ghi thẳng vào tài khoản của phân hệ (kho, tài sản, vay) mà phân hệ không có dòng tương ứng. Dùng chung cho đối chiếu dữ liệu và bảng kiểm khóa kỳ
/// để hai nơi đếm cùng một danh sách. Bỏ chứng từ đảo và chứng từ do phân hệ lập; <paramref name="linked"/> là các dòng đã gắn với hồ sơ của phân hệ.
/// </summary>
public static class DirectPostings
{
    public static IQueryable<DirectPosting> Query(HakDbContext db, Guid companyId, IReadOnlyCollection<Guid> accounts, DateOnly? start, DateOnly to, IQueryable<Guid>? linked = null)
    {
        var q = from l in db.JournalLines join a in db.Accounts on l.AccountId equals a.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                where l.CompanyId == companyId && accounts.Contains(l.AccountId) && l.PostingDate <= to && (start == null || l.PostingDate >= start)
                      && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null && (v.SourceSystem == null || !v.SourceSystem.StartsWith("HAK."))
                select new { l.Id, VoucherId = v.Id, v.Number, l.PostingDate, a.Code, l.Side, l.Amount };
        if (linked is not null) q = q.Where(x => !linked.Contains(x.Id));
        return q.AsNoTracking().Select(x => new DirectPosting { LineId = x.Id, VoucherId = x.VoucherId, Number = x.Number, PostingDate = x.PostingDate, AccountCode = x.Code, Signed = (int)x.Side * x.Amount });
    }
}
