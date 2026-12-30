using Hak.Data;
using Hak.Domain.Advances;
using Hak.Domain.Banking;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Advances;

/// <summary>Một chứng từ thuộc khoản tạm ứng: chi tạm ứng, quyết toán của một đợt, tiền của một đợt (thu hoàn ứng, chi bổ sung), hoặc chứng từ đảo của chúng.</summary>
/// <param name="Lines">Chỉ các dòng (theo số dòng) thuộc khoản; null là mọi dòng TK tạm ứng của nhân viên trên chứng từ. Dùng cho chứng từ của phân hệ khác bù trừ vào khoản (khấu trừ lương).</param>
internal sealed record AdvanceVoucher(Guid Id, Guid AdvanceId, AdvanceVoucherRole Role, Guid? RoundId, string Number, string Type, VoucherStatus Status, DateOnly PostingDate, Guid? Reverses,
    IReadOnlySet<int>? Lines = null)
{
    internal bool Owns(AdvanceLedgerLine l) => Lines is null || Lines.Contains(l.LineNo);
}

/// <summary>Deducted: chứng từ ngoài khoản (bảng lương, nhập lương) có dòng TK tạm ứng bù trừ vào dòng chi tạm ứng của khoản.</summary>
internal enum AdvanceVoucherRole { Payment = 1, Settlement = 2, Refund = 3, Extra = 4, Deducted = 5 }

/// <summary>Một dòng của TK tạm ứng thuộc khoản (đã ghi sổ).</summary>
internal sealed record AdvanceLedgerLine(Guid LineId, Guid VoucherId, Guid? PartnerId, Side Side, decimal Amount, DateOnly PostingDate, int LineNo = 0);

/// <summary>Số liệu của một khoản tại một ngày, lấy từ chính các dòng sổ cái của khoản: số còn nợ luôn khớp sổ cái TK tạm ứng của nhân viên tại ngày đó.</summary>
/// <param name="Owed">Phần chi vượt công ty còn phải chi bổ sung: số dư Có TK phải trả phần chi vượt (vai trò ADVANCE_EXCESS_PAYABLE) của khoản, cộng số dư Có TK tạm ứng
/// của khoản quyết toán theo cách làm trước 30/12/2026 (chi vượt ghi Có TK tạm ứng).</param>
/// <param name="ExtraOnAdvance">Phần chi bổ sung ghi Nợ TK tạm ứng (cách làm cũ).</param>
internal sealed record AdvanceFigures(decimal Paid, decimal Spent, decimal Refunded, decimal Payroll, decimal ExtraPaid, decimal Outstanding, bool PaymentPending, bool SettlementPending,
    AdvanceVoucher? PaymentVoucher, DateOnly? PaidDate, AdvanceVoucher? LastSettlement, int Rounds, decimal Owed = 0, decimal ExtraOnAdvance = 0);

/// <summary>
/// Sổ theo dõi tạm ứng tính từ sổ cái. Chứng từ thuộc khoản: nguồn <c>HAK.ADVANCE</c> có khóa bắt đầu bằng mã khoản, chứng từ báo Nợ của lệnh thanh toán gắn với khoản hoặc với đợt,
/// và chứng từ đảo của các chứng từ đó. Số còn nợ = Σ (Nợ − Có) các dòng TK tạm ứng của nhân viên trên các chứng từ đó, ngày ghi sổ đến hết ngày xét.
/// </summary>
internal static class AdvanceBook
{
    internal static bool Live(VoucherStatus s) => s is not (VoucherStatus.Cancelled or VoucherStatus.Reversed);
    internal static bool Waiting(VoucherStatus s) => s is VoucherStatus.Draft or VoucherStatus.Submitted or VoucherStatus.Approved;

    /// <summary>Mã khoản tạm ứng ghi ở đầu khóa nguồn của chứng từ (<c>{mã khoản}:…</c>).</summary>
    internal static Guid? AdvanceIdOf(string? sourceId) => sourceId is { Length: >= 36 } s && Guid.TryParse(s[..36], out var id) ? id : null;

    internal static async Task<List<AdvanceVoucher>> VouchersAsync(HakDbContext db, Guid companyId, IReadOnlyCollection<AdvanceRequest> advances, IReadOnlyCollection<AdvanceSettlement> rounds)
    {
        var ids = advances.Select(a => a.Id).ToHashSet();
        var result = new List<AdvanceVoucher>();
        var src = db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.SourceSystem == AdvanceService.Source && v.SourceId != null);
        if (advances.Count == 1) { var one = advances.First().Id.ToString(); src = src.Where(v => v.SourceId!.StartsWith(one)); }
        var own = await src.Select(v => new { v.Id, v.SourceId, v.Number, v.VoucherType, v.Status, v.PostingDate }).ToListAsync();
        var roundOf = rounds.Where(r => r.VoucherId != null).ToDictionary(r => r.VoucherId!.Value, r => r.Id);
        var cashOf = rounds.Where(r => r.CashVoucherId != null).GroupBy(r => r.CashVoucherId!.Value).ToDictionary(g => g.Key, g => g.First());
        foreach (var v in own)
        {
            if (AdvanceIdOf(v.SourceId) is not { } aid || !ids.Contains(aid)) continue;
            var key = v.SourceId!.Length > 37 ? v.SourceId[37..].Split('#')[0] : "";
            var (role, round) = key == "pay" ? (AdvanceVoucherRole.Payment, (Guid?)null)
                : roundOf.TryGetValue(v.Id, out var r1) ? (AdvanceVoucherRole.Settlement, (Guid?)r1)
                : cashOf.TryGetValue(v.Id, out var r2) ? (r2.Extra > 0 ? AdvanceVoucherRole.Extra : AdvanceVoucherRole.Refund, (Guid?)r2.Id)
                : key == "settle" ? (AdvanceVoucherRole.Settlement, (Guid?)null)                                   // quyết toán theo cách làm cũ
                : key.StartsWith("x", StringComparison.Ordinal) ? (AdvanceVoucherRole.Extra, (Guid?)null)
                : key.StartsWith("h", StringComparison.Ordinal) ? (AdvanceVoucherRole.Refund, (Guid?)null)
                : (AdvanceVoucherRole.Settlement, (Guid?)null);
            result.Add(new(v.Id, aid, role, round, v.Number, v.VoucherType, v.Status, v.PostingDate, null));
        }
        // Lệnh thanh toán: chi tạm ứng qua ngân hàng (gắn ở khoản) hoặc chi bổ sung (gắn ở đợt). Mỗi lần ngân hàng chi, lệnh sinh một chứng từ báo Nợ có khóa {mã lệnh}:{lần}.
        var orders = advances.Where(a => a.PaymentOrderId != null).ToDictionary(a => a.PaymentOrderId!.Value, a => (a.Id, AdvanceVoucherRole.Payment, (Guid?)null));
        foreach (var r in rounds.Where(r => r.PaymentOrderId != null)) orders[r.PaymentOrderId!.Value] = (r.AdvanceId, AdvanceVoucherRole.Extra, r.Id);
        if (orders.Count > 0)
        {
            var po = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.SourceSystem == PaymentOrder.SourceSystem && v.SourceId != null)
                .Select(v => new { v.Id, v.SourceId, v.Number, v.VoucherType, v.Status, v.PostingDate }).ToListAsync();
            foreach (var v in po)
                if (AdvanceIdOf(v.SourceId) is { } oid && orders.TryGetValue(oid, out var o))
                    result.Add(new(v.Id, o.Item1, o.Item2, o.Item3, v.Number, v.VoucherType, v.Status, v.PostingDate, null));
        }
        // Khấu trừ lương (bảng lương trên phần mềm hoặc gói lương nhập): dòng Có TK tạm ứng bù trừ vào dòng chi tạm ứng của khoản. Lấy cả phân bổ đã hủy do đảo,
        // vì dòng của chứng từ đảo (cùng số dòng) bù lại đúng dòng đó trên sổ cái.
        var payIds = result.Where(v => v.Role == AdvanceVoucherRole.Payment).ToDictionary(v => v.Id, v => v.AdvanceId);
        if (payIds.Count > 0)
        {
            var keys = payIds.Keys.ToList();
            var known = result.Select(v => v.Id).ToHashSet();
            var links = await (from s in db.SettlementAllocations.AsNoTracking()
                               join dl in db.JournalLines.AsNoTracking() on s.DebitLineId equals dl.Id join de in db.JournalEntries.AsNoTracking() on dl.JournalEntryId equals de.Id
                               join cl in db.JournalLines.AsNoTracking() on s.CreditLineId equals cl.Id join ce in db.JournalEntries.AsNoTracking() on cl.JournalEntryId equals ce.Id
                               where s.CompanyId == companyId && keys.Contains(de.VoucherId) && (s.VoidedAt == null || s.VoidEffectiveDate != null)
                               select new { Pay = de.VoucherId, Other = ce.VoucherId, cl.LineNo }).ToListAsync();
            var groups = links.Where(x => !known.Contains(x.Other)).GroupBy(x => (x.Other, Advance: payIds[x.Pay])).ToList();
            if (groups.Count > 0)
            {
                var others = groups.Select(g => g.Key.Other).Distinct().ToList();
                var info = await db.Vouchers.AsNoTracking().Where(v => others.Contains(v.Id)).Select(v => new { v.Id, v.Number, v.VoucherType, v.Status, v.PostingDate, v.ReversesVoucherId }).ToDictionaryAsync(v => v.Id);
                foreach (var g in groups)
                {
                    var v = info[g.Key.Other];
                    if (v.ReversesVoucherId is { } of && known.Contains(of)) continue;   // chứng từ đảo của chính khoản (cũng ghép với dòng chi khi đảo) lấy ở bước dưới
                    result.Add(new(v.Id, g.Key.Advance, AdvanceVoucherRole.Deducted, null, v.Number, v.VoucherType, v.Status, v.PostingDate, null, g.Select(x => x.LineNo).ToHashSet()));
                }
            }
        }
        if (result.Count > 0)
        {
            var byId = result.GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.ToList());
            var origin = byId.Keys.ToList();
            var reversals = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.ReversesVoucherId != null && origin.Contains(v.ReversesVoucherId.Value))
                .Select(v => new { v.Id, v.Number, v.VoucherType, v.Status, v.PostingDate, Of = v.ReversesVoucherId!.Value }).ToListAsync();
            foreach (var v in reversals)
                foreach (var o in byId[v.Of])
                    result.Add(new(v.Id, o.AdvanceId, o.Role, o.RoundId, v.Number, v.VoucherType, v.Status, v.PostingDate, o.Id, o.Lines));
        }
        return result;
    }

    /// <summary>Các dòng đã ghi sổ của TK tạm ứng đến hết ngày <paramref name="day"/>; <paramref name="vouchers"/> trống là mọi dòng của tài khoản.</summary>
    internal static async Task<List<AdvanceLedgerLine>> LinesAsync(HakDbContext db, Guid companyId, Guid accountId, DateOnly day, IReadOnlyCollection<Guid>? vouchers = null)
    {
        var q = from l in db.JournalLines.AsNoTracking()
                join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                where l.CompanyId == companyId && l.AccountId == accountId && l.PostingDate <= day
                select new { l.Id, e.VoucherId, l.PartnerId, l.Side, l.Amount, l.PostingDate, l.LineNo };
        if (vouchers is not null) { var ids = vouchers.ToList(); q = q.Where(x => ids.Contains(x.VoucherId)); }
        return (await q.ToListAsync()).Select(x => new AdvanceLedgerLine(x.Id, x.VoucherId, x.PartnerId, x.Side, x.Amount, x.PostingDate, x.LineNo)).ToList();
    }

    /// <param name="lines">Dòng TK tạm ứng.</param>
    /// <param name="excess">Dòng TK phải trả phần chi vượt (vai trò ADVANCE_EXCESS_PAYABLE); trống khi công ty chưa khai vai trò.</param>
    internal static AdvanceFigures Figures(AdvanceRequest a, IReadOnlyList<AdvanceVoucher> vouchers, IReadOnlyList<AdvanceSettlement> rounds, IReadOnlyList<AdvanceLedgerLine> lines,
        IReadOnlyDictionary<Guid, PaymentOrderStatus> orders, DateOnly day, IReadOnlyList<AdvanceLedgerLine>? excess = null)
    {
        var mine = vouchers.Where(v => v.AdvanceId == a.Id).ToList();
        var role = mine.ToDictionary(v => v.Id);
        var ledger = lines.Where(l => l.PartnerId == a.EmployeeId && role.TryGetValue(l.VoucherId, out var rv) && rv.Owns(l)).ToList();
        var over = (excess ?? []).Where(l => l.PartnerId == a.EmployeeId && role.TryGetValue(l.VoucherId, out var rv) && rv.Role is AdvanceVoucherRole.Settlement or AdvanceVoucherRole.Extra).ToList();
        decimal Net(Func<AdvanceVoucher, bool> f) => ledger.Where(l => f(role[l.VoucherId])).Sum(l => (int)l.Side * l.Amount);
        var paid = Net(v => v.Role == AdvanceVoucherRole.Payment);
        var extraOnAdvance = Net(v => v.Role == AdvanceVoucherRole.Extra);
        var extra = extraOnAdvance + over.Where(l => role[l.VoucherId].Role == AdvanceVoucherRole.Extra).Sum(l => (int)l.Side * l.Amount);
        var refunded = -Net(v => v.Role == AdvanceVoucherRole.Refund);
        var outstanding = ledger.Sum(l => (int)l.Side * l.Amount);
        var owed = Math.Max(-outstanding, 0) - over.Sum(l => (int)l.Side * l.Amount);

        // Đợt còn hiệu lực tại ngày xét: chứng từ quyết toán (nếu có) đã ghi sổ đến hết ngày đó và chưa bị đảo trước ngày đó.
        bool Booked(Guid? id) => id is { } v && role.TryGetValue(v, out var x) && x.Status is VoucherStatus.Posted or VoucherStatus.Reversed && x.PostingDate <= day
                                 && !mine.Any(r => r.Reverses == v && r.Status == VoucherStatus.Posted && r.PostingDate <= day);
        var liveRounds = rounds.Where(r => r.AdvanceId == a.Id && Booked(r.VoucherId)).ToList();
        var spent = liveRounds.Sum(r => r.Spent);
        var payroll = liveRounds.Sum(r => r.Payroll) - Net(v => v.Role == AdvanceVoucherRole.Deducted);   // cả phần trừ trên bảng lương
        // Bảng kê theo cách làm cũ: một chứng từ quyết toán, số chi thực tế ghi ở khoản.
        var legacy = mine.FirstOrDefault(v => v.Role == AdvanceVoucherRole.Settlement && v.RoundId is null && v.Reverses is null && v.Id == a.SettlementVoucherId);
        if (legacy is not null && !rounds.Any(r => r.AdvanceId == a.Id) && Booked(legacy.Id)) spent += a.SpentAmount ?? 0;

        var payVouchers = mine.Where(v => v.Role == AdvanceVoucherRole.Payment && v.Reverses is null).ToList();
        var payment = payVouchers.Where(v => Live(v.Status)).OrderByDescending(v => v.PostingDate).FirstOrDefault() ?? payVouchers.OrderByDescending(v => v.PostingDate).FirstOrDefault();
        var orderPending = a.PaymentOrderId is { } po && orders.TryGetValue(po, out var ps) && ps is not (PaymentOrderStatus.Posted or PaymentOrderStatus.Reconciled or PaymentOrderStatus.Cancelled);
        var paymentPending = payVouchers.Any(v => Waiting(v.Status)) || (orderPending && paid == 0);
        var settlementPending = mine.Any(v => v.Role != AdvanceVoucherRole.Payment && v.Reverses is null && Waiting(v.Status))
                                || rounds.Any(r => r.AdvanceId == a.Id && r.PaymentOrderId is { } rpo && orders.TryGetValue(rpo, out var rs) && rs is not (PaymentOrderStatus.Posted or PaymentOrderStatus.Reconciled or PaymentOrderStatus.Cancelled));
        var paidDate = ledger.Where(l => role[l.VoucherId].Role == AdvanceVoucherRole.Payment && l.Side == Side.Debit).Select(l => (DateOnly?)l.PostingDate).Min();
        var lastRound = mine.Where(v => v.Role == AdvanceVoucherRole.Settlement && v.Reverses is null && Live(v.Status)).OrderByDescending(v => v.PostingDate).ThenByDescending(v => v.Number, StringComparer.Ordinal).FirstOrDefault();
        return new(paid, spent, refunded, payroll, extra, outstanding, paymentPending, settlementPending, payment, paidDate, lastRound, rounds.Count(r => r.AdvanceId == a.Id), owed, extraOnAdvance);
    }

    /// <summary>Trạng thái tại ngày xét suy từ số liệu sổ cái: đề nghị chờ duyệt, từ chối, hủy giữ nguyên; còn lại theo số đã chi và số còn nợ.</summary>
    internal static AdvanceStatus StatusOf(AdvanceRequest a, AdvanceFigures f)
    {
        if (a.Status is AdvanceStatus.Requested or AdvanceStatus.Rejected or AdvanceStatus.Cancelled) return a.Status;
        if (f.Paid <= 0 && f.ExtraPaid <= 0 && f.Outstanding == 0 && f.Owed == 0) return AdvanceStatus.Approved;
        if (f.Outstanding == 0) return f.Owed == 0 ? AdvanceStatus.Settled : AdvanceStatus.PartiallySettled;   // còn phần chi vượt chờ chi bổ sung
        if (f.Outstanding < 0) return AdvanceStatus.PartiallySettled;
        return f.Outstanding < f.Paid + f.ExtraOnAdvance ? AdvanceStatus.PartiallySettled : AdvanceStatus.Paid;
    }
}
