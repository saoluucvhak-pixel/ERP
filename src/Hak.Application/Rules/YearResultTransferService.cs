using System.Security.Cryptography;
using System.Text;
using Hak.Application.Accounting;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Application.Tax;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Rules;

/// <summary>Tình trạng chuyển kết quả năm trước ở một năm tài chính.</summary>
public enum YearResultState
{
    /// <summary>Không có số dư phải chuyển.</summary>
    Nothing,
    /// <summary>Chưa xác định được tài khoản nguồn hoặc tài khoản nhận.</summary>
    NotConfigured,
    /// <summary>Năm trước còn kỳ chưa khóa: số lãi lỗ chưa chốt.</summary>
    WaitingForLock,
    /// <summary>Kỳ đầu của năm mới đã khóa, không lập thêm chứng từ được.</summary>
    FirstPeriodLocked,
    Ready,
    /// <summary>Đã có chứng từ chuyển nhưng chưa ghi sổ.</summary>
    Pending,
    Done,
    /// <summary>Đã ghi sổ nhưng số đã chuyển khác số dư đầu năm.</summary>
    Mismatch,
}

public sealed record YearResultLine(string AccountCode, string AccountName, string Side, decimal Amount, string? PartnerName);
public sealed record YearResultVoucher(Guid Id, string Number, string Status, DateOnly PostingDate, decimal Amount);

/// <param name="Balance">Số dư đầu năm của tài khoản kết quả năm nay: dương là lãi (dư Có), âm là lỗ (dư Nợ).</param>
/// <param name="FromOpeningEntry">Năm đầu dùng phần mềm: số lấy từ chứng từ số dư đầu kỳ, không có năm trước để khóa.</param>
public sealed record YearResultTransfer(Guid FiscalYearId, string YearCode, DateOnly StartDate, string? PreviousYearCode, string State, decimal Balance, bool FromOpeningEntry,
    IReadOnlyList<YearResultLine> Lines, IReadOnlyList<YearResultVoucher> Vouchers, string Message, string? Warning, string Fingerprint);

/// <summary>
/// Đầu năm tài chính mới: chuyển lợi nhuận chưa phân phối của năm nay (4212) sang lũy kế đến cuối năm trước (4211). Số lấy từ số dư cuối năm trước đã khóa, chứng từ ghi đúng ngày đầu năm, luôn là bản Nháp.
/// Mỗi năm chỉ một chứng từ còn hiệu lực. Bút toán lập tay giữa hai tài khoản này trong năm cũng được tính là đã chuyển, để không chuyển hai lần.
/// Tài khoản lấy theo vai trò YEAR_RESULT_CURRENT, YEAR_RESULT_PRIOR; chưa khai thì dùng 4212, 4211 (trùng số hiệu ở cả TT99 và TT133).
/// </summary>
public sealed class YearResultTransferService(HakDbContext db, AccountingEngine engine)
{
    public const string SourceSystem = "HAK.CLOSING.YEAR";
    public const string CurrentRole = "YEAR_RESULT_CURRENT", PriorRole = "YEAR_RESULT_PRIOR";
    internal const string CurrentCode = "4212"; private const string PriorCode = "4211";

    private sealed record Plan(FiscalYear Year, FiscalYear? Previous, YearResultState State, decimal Balance, List<VoucherLineInput> Lines, List<YearResultVoucher> Vouchers, string Message, string? Warning)
    {
        public string Fingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Year.Id}|{State}|" + string.Join(';', Lines.Select(Key)))));
    }

    /// <summary>Mọi năm tài chính của công ty, năm mới nhất trước. Chỉ đọc.</summary>
    public async Task<IReadOnlyList<YearResultTransfer>> ListAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.VoucherView);
        var years = await db.FiscalYears.AsNoTracking().Where(y => y.CompanyId == ctx.CompanyId).OrderByDescending(y => y.StartDate).ToListAsync();
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id);
        var result = new List<YearResultTransfer>();
        foreach (var year in years)
        {
            var p = await PlanAsync(db, year, null);
            var partnerIds = p.Lines.Where(l => l.PartnerId != null).Select(l => l.PartnerId!.Value).Distinct().ToList();
            var partners = partnerIds.Count == 0 ? [] : await db.BusinessPartners.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && partnerIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name);
            result.Add(new YearResultTransfer(year.Id, year.Code, year.StartDate, p.Previous?.Code, p.State.ToString(), p.Balance, p.Previous is null,
                p.Lines.Select(l => new YearResultLine(accounts[l.AccountId].Code, accounts[l.AccountId].Name, l.Side == Side.Debit ? "D" : "C", l.Amount, l.PartnerId is { } id ? partners.GetValueOrDefault(id) : null)).ToList(),
                p.Vouchers, p.Message, p.Warning, p.Fingerprint));
        }
        return result;
    }

    /// <summary>Lập chứng từ nháp. <paramref name="fingerprint"/> là dấu của bản đã xem; số dư đổi sau khi xem thì phải xem lại.</summary>
    public async Task<Voucher> GenerateAsync(SessionContext ctx, Guid fiscalYearId, string fingerprint)
    {
        ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var year = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == fiscalYearId && y.CompanyId == ctx.CompanyId)
                       ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, "Năm tài chính không tồn tại.");
            var plan = await PlanAsync(db, year, null);
            if (plan.State != YearResultState.Ready)
                throw new DomainException(plan.State switch
                {
                    YearResultState.Pending => ErrorCodes.DuplicateSource,
                    YearResultState.Done or YearResultState.Mismatch => ErrorCodes.AlreadyClosed,
                    YearResultState.FirstPeriodLocked => ErrorCodes.PeriodLocked,
                    YearResultState.NotConfigured => ErrorCodes.RuleMissing,
                    YearResultState.Nothing => ErrorCodes.VoucherNoLines,
                    _ => ErrorCodes.ValidationFailed,
                }, plan.Message);
            if (plan.Fingerprint != fingerprint)
                throw new DomainException(ErrorCodes.ClosingOutOfDate, "Số dư đầu năm đã thay đổi sau khi xem. Tải lại và xem lại trước khi lập chứng từ.");
            var (sourceId, _) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, SourceSystem, year.Id.ToString());
            var text = Description(plan);
            return await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, year.StartDate, year.StartDate, text,
                plan.Lines.Select(l => l with { Description = text }).ToList(), SourceSystem: SourceSystem, SourceId: sourceId, SourceVersion: "1"));
        });
    }

    /// <summary>Bản nháp phải còn khớp số dư cuối năm trước ở mọi bước gửi duyệt, duyệt, ghi sổ; năm trước mở lại hoặc đã có bút toán chuyển khác thì chặn.</summary>
    internal static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors)
    {
        if (v.SourceSystem != SourceSystem || v.Status is not (VoucherStatus.Draft or VoucherStatus.Submitted or VoucherStatus.Approved)) return;
        var year = Guid.TryParse(SourceKeys.Base(v.SourceId), out var id) ? await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == id && y.CompanyId == v.CompanyId) : null;
        if (year is null) { errors.Add(new(ErrorCodes.FiscalYearNotFound, $"Không tìm thấy năm tài chính của chứng từ {v.Number}.")); return; }
        var plan = await PlanAsync(db, year, v.Id);
        if (plan.State != YearResultState.Ready)
        {
            // Kỳ đã khóa thì bước kiểm chung của chứng từ đã báo.
            if (plan.State != YearResultState.FirstPeriodLocked) errors.Add(new(ErrorCodes.ClosingOutOfDate, $"Chứng từ {v.Number} không còn dùng được: {plan.Message}"));
            return;
        }
        var have = v.Lines.Select(l => Key(new VoucherLineInput(l.AccountId, l.Side, l.Amount, l.PartnerId))).Order(StringComparer.Ordinal);
        if (v.PostingDate != year.StartDate || !have.SequenceEqual(plan.Lines.Select(Key).Order(StringComparer.Ordinal)))
            errors.Add(new(ErrorCodes.ClosingOutOfDate, $"Chứng từ {v.Number} không còn khớp số dư đầu năm {year.Code}. Hủy nháp và lập lại ở màn Kỳ kế toán."));
    }

    /// <summary>
    /// Tình trạng cho bảng kiểm đóng kỳ. Chỉ hỏi ở kỳ đầu năm (chứng từ ghi ngày đầu năm nên phải có trước khi khóa kỳ này) và kỳ cuối năm (trước khi lãi, lỗ năm mới vào cùng tài khoản).
    /// null = kỳ khác, hoặc không có gì phải chuyển, hoặc công ty không tách hai tài khoản.
    /// </summary>
    internal static async Task<(bool Done, decimal Balance, string Message)?> CheckAsync(HakDbContext db, AccountingPeriod period)
    {
        var year = await db.FiscalYears.AsNoTracking().FirstAsync(y => y.Id == period.FiscalYearId);
        if (period.StartDate > year.StartDate && period.EndDate < year.EndDate) return null;
        var plan = await PlanAsync(db, year, null);
        if (plan.State == YearResultState.Nothing || (plan.State == YearResultState.NotConfigured && plan.Balance == 0)) return null;
        return (plan.State == YearResultState.Done, plan.Balance, plan.State == YearResultState.Ready ? $"{plan.Message} Chưa lập chứng từ chuyển: lập ở khung phía trên của màn Kỳ kế toán." : plan.Message);
    }

    private static string Key(VoucherLineInput l) => $"{l.AccountId}|{l.PartnerId}|{(int)l.Side}|{l.Amount:0.0000}";
    private static string Description(Plan p) => $"Chuyển {(p.Balance < 0 ? "lỗ" : "lãi")} năm trước sang lũy kế đến cuối năm trước{(p.Previous is { } y ? $" ({y.Code})" : "")}";
    private static decimal Signed(Side side, decimal amount) => (int)side * amount;

    private static async Task<Plan> PlanAsync(HakDbContext db, FiscalYear year, Guid? ownVoucherId)
    {
        var companyId = year.CompanyId;
        var previous = await db.FiscalYears.AsNoTracking().Where(y => y.CompanyId == companyId && y.EndDate < year.StartDate).OrderByDescending(y => y.EndDate).FirstOrDefaultAsync();
        Plan Of(YearResultState state, string message, decimal balance = 0, List<VoucherLineInput>? lines = null, List<YearResultVoucher>? vouchers = null, string? warning = null)
            => new(year, previous, state, balance, lines ?? [], vouchers ?? [], message, warning);

        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).ToListAsync();
        var roles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && (m.RoleCode == CurrentRole || m.RoleCode == PriorRole)).ToDictionaryAsync(m => m.RoleCode, m => m.AccountId);
        List<Domain.Catalog.Account> Under(string role, string code)
        {
            var root = roles.TryGetValue(role, out var id) ? id : accounts.FirstOrDefault(a => a.Code == code)?.Id;
            return root is { } r ? VatOffsetService.Subtree(accounts, r).Where(a => a.IsPostable).OrderBy(a => a.Code, StringComparer.Ordinal).ToList() : [];
        }
        var sources = Under(CurrentRole, CurrentCode);
        var targets = Under(PriorRole, PriorCode);
        if (sources.Count == 0 || targets.Count == 0)
            return Of(YearResultState.NotConfigured, $"Chưa có tài khoản {(sources.Count == 0 ? "lợi nhuận chưa phân phối năm nay (4212)" : "lợi nhuận chưa phân phối đến cuối năm trước (4211)")}. Khai vai trò {(sources.Count == 0 ? CurrentRole : PriorRole)} ở Thiết lập.");
        var sourceIds = sources.Select(a => a.Id).ToHashSet();
        var targetIds = targets.Select(a => a.Id).ToHashSet();
        if (sourceIds.Overlaps(targetIds)) return Of(YearResultState.NotConfigured, $"Vai trò {CurrentRole} và {PriorRole} đang trỏ vào cùng một tài khoản.");

        // Số dư đầu năm: mọi dòng trước ngày đầu năm, cộng chứng từ số dư đầu kỳ (và lần đảo của nó) ghi trong năm.
        var reversedOpening = await OpeningEntries.ReversalIdsAsync(db, companyId);
        var sums = await (from l in db.JournalLines
                          join e in db.JournalEntries on l.JournalEntryId equals e.Id
                          join v in db.Vouchers on e.VoucherId equals v.Id
                          where l.CompanyId == companyId && sourceIds.Contains(l.AccountId)
                                && (l.PostingDate < year.StartDate || (l.PostingDate <= year.EndDate && (v.VoucherType == VoucherTypes.OpeningBalance || reversedOpening.Contains(e.Id))))
                          group l by new { l.AccountId, l.PartnerId, l.Side } into g
                          select new { g.Key.AccountId, g.Key.PartnerId, g.Key.Side, Total = g.Sum(x => x.Amount) }).ToListAsync();
        var opening = sums.GroupBy(x => (x.AccountId, x.PartnerId)).Select(g => (g.Key.AccountId, g.Key.PartnerId, Net: g.Sum(x => Signed(x.Side, x.Total)))).Where(x => x.Net != 0)
            .OrderBy(x => sources.FindIndex(a => a.Id == x.AccountId)).ThenBy(x => x.PartnerId).ToList();
        var balance = -opening.Sum(x => x.Net);

        // Mọi bút toán đang có giữa hai tài khoản trong năm, kể cả lập tay hoặc nhập từ phần mềm cũ.
        var candidates = await db.Vouchers.AsNoTracking().Include(v => v.Lines)
            .Where(v => v.CompanyId == companyId && v.PostingDate >= year.StartDate && v.PostingDate <= year.EndDate && v.Id != ownVoucherId
                        && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed
                        && v.VoucherType != VoucherTypes.OpeningBalance && v.VoucherType != VoucherTypes.Reversal && v.VoucherType != VoucherTypes.RegimeConversion
                        && v.Lines.Any(l => sourceIds.Contains(l.AccountId))).OrderBy(v => v.PostingDate).ThenBy(v => v.Number).ToListAsync();
        // Phần chuyển của một chứng từ, theo chiều Nợ tài khoản năm nay (lãi) là dương; chứng từ có thêm dòng khác thì lấy phần nhỏ hơn của hai bên.
        decimal Moved(Voucher v)
        {
            decimal Net(HashSet<Guid> ids) => v.Lines.Where(l => ids.Contains(l.AccountId)).Sum(l => Signed(l.Side, l.Amount));
            var (from, to) = (Net(sourceIds), Net(targetIds));
            return from * to < 0 ? Math.Sign(from) * Math.Min(Math.Abs(from), Math.Abs(to)) : 0;
        }
        var transfers = candidates.Select(v => (Voucher: v, Amount: Moved(v))).Where(x => x.Amount != 0).ToList();
        var found = transfers.Select(x => new YearResultVoucher(x.Voucher.Id, x.Voucher.Number, x.Voucher.Status.ToString(), x.Voucher.PostingDate, x.Amount)).ToList();
        if (transfers.FirstOrDefault(x => x.Voucher.Status != VoucherStatus.Posted) is { Voucher: { } waiting })
            return Of(YearResultState.Pending, $"Đã có chứng từ chuyển {waiting.Number}, chưa ghi sổ. Duyệt và ghi sổ chứng từ đó, hoặc trả lại, hủy rồi lập lại.", balance, vouchers: found);
        if (transfers.Count > 0)
        {
            var moved = transfers.Sum(x => x.Amount);
            return moved == balance
                ? Of(YearResultState.Done, $"Đã chuyển {Math.Abs(balance).Vn()} bằng {string.Join(", ", found.Select(x => x.Number))}.", balance, vouchers: found)
                : Of(YearResultState.Mismatch, $"Đã chuyển {moved.Vn()} nhưng số dư đầu năm là {balance.Vn()}, lệch {(balance - moved).Vn()}. Kiểm tra lại, đảo chứng từ chuyển rồi lập lại nếu số cuối năm trước đã đổi.", balance, vouchers: found);
        }
        if (opening.Count == 0) return Of(YearResultState.Nothing, "Không có lãi, lỗ năm trước cần chuyển.");
        if (previous is not null)
        {
            var open = await db.AccountingPeriods.AsNoTracking().Where(p => p.FiscalYearId == previous.Id && p.Status == PeriodStatus.Open).OrderBy(p => p.PeriodNo).Select(p => p.PeriodNo).ToListAsync();
            if (open.Count > 0) return Of(YearResultState.WaitingForLock, $"Năm {previous.Code} còn {open.Count} kỳ chưa khóa (từ kỳ {open[0]}). Khóa hết năm trước rồi mới chuyển, vì số lãi lỗ còn có thể đổi.", balance);
        }
        if (targets.Count > 1)
            return Of(YearResultState.NotConfigured, $"Có {targets.Count} tài khoản chi tiết nhận được số chuyển ({string.Join(", ", targets.Take(5).Select(a => a.Code))}). Khai vai trò {PriorRole} vào đúng một tài khoản ở Thiết lập.", balance);
        var first = await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == companyId && p.StartDate <= year.StartDate && p.EndDate >= year.StartDate).Select(p => (PeriodStatus?)p.Status).FirstOrDefaultAsync();
        if (first != PeriodStatus.Open) return Of(YearResultState.FirstPeriodLocked, $"Kỳ đầu của năm {year.Code} đã khóa nên không lập được chứng từ ngày {year.StartDate.Vn()}. Mở lại kỳ đó nếu cần chuyển.", balance);

        var lines = new List<VoucherLineInput>();
        foreach (var (accountId, partnerId, net) in opening)
        {
            lines.Add(new VoucherLineInput(accountId, net > 0 ? Side.Credit : Side.Debit, Math.Abs(net), partnerId));
            lines.Add(new VoucherLineInput(targets[0].Id, net > 0 ? Side.Debit : Side.Credit, Math.Abs(net), partnerId));
        }
        // Phát sinh khác trên tài khoản năm nay (chia cổ tức, điều chỉnh): không trừ vào số chuyển, chỉ nhắc để người lập xem lại.
        var others = candidates.Where(v => v.VoucherType != VoucherTypes.Closing && Moved(v) == 0).Select(v => v.Number).ToList();
        var warning = others.Count == 0 ? null : $"Trong năm đã có chứng từ khác ghi vào {string.Join(", ", sources.Select(a => a.Code))}: {string.Join(", ", others.Take(5))}{(others.Count > 5 ? "…" : "")}. Nếu đó là chia lãi năm trước, sau khi chuyển số dư năm nay sẽ lệch đúng phần này; hãy xem lại tài khoản của các chứng từ đó.";
        var basis = previous is null ? "số dư đầu kỳ đã nhập" : $"số dư cuối năm {previous.Code} đã khóa";
        return Of(YearResultState.Ready, $"{(balance < 0 ? "Lỗ" : "Lãi")} năm trước {Math.Abs(balance).Vn()}, lấy từ {basis}.", balance, lines, warning: warning);
    }
}
