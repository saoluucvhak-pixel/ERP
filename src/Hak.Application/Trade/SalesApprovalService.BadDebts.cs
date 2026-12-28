using Hak.Application.Accounting;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

/// <summary>
/// Một dòng của Sổ theo dõi nợ khó đòi đã xử lý: phần nợ đã xóa của một phiếu theo một loại tiền. <paramref name="Remaining"/> theo loại tiền của dòng;
/// <paramref name="Recovered"/> là số tiền hạch toán đã thu lại.
/// </summary>
public sealed record BadDebtRow(Guid WriteOffId, string Number, Guid PartnerId, string PartnerCode, string PartnerName, DateOnly WrittenOffOn, string VoucherNumber, string Reason, string Basis,
    string Documents, string? Currency, decimal? ForeignAmount, decimal Amount, decimal Provision, decimal Expense, int? TrackingYears, DateOnly? TrackUntil,
    decimal Recovered, decimal? RecoveredForeign, decimal Remaining, bool TrackingEnded, IReadOnlyList<BadDebtRecoveryRow> Recoveries);
public sealed record BadDebtRecoveryRow(Guid Id, DateOnly Date, string VoucherNumber, bool Pending, decimal Amount, decimal? ForeignAmount, string? Note);
/// <summary>Thu lại nợ đã xóa. Khoản ngoại tệ nhập số nguyên tệ và tỷ giá; <paramref name="ReceivedInFunctional"/> khi khách trả bằng đồng tiền hạch toán.</summary>
public sealed record RecoveryInput(DateOnly Date, Guid CashAccountId, decimal Amount = 0, string? Currency = null, decimal? ForeignAmount = null, decimal? ExchangeRate = null,
    bool ReceivedInFunctional = false, Guid? IncomeAccountId = null, string? Note = null);

public sealed partial class SalesApprovalService
{
    public const string RecoverySource = "HAK.DEBT_RECOVERY";
    public const string RecoveryRole = "BAD_DEBT_RECOVERY";

    /// <summary>Nợ khó đòi đã xóa bằng chứng từ còn hiệu lực đến ngày <paramref name="asOf"/>, kèm số đã thu lại và số còn theo dõi ngoài bảng.</summary>
    public async Task<IReadOnlyList<BadDebtRow>> RegisterAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var posted = await (from w in db.DebtWriteOffs.AsNoTracking() join v in db.Vouchers.AsNoTracking() on w.VoucherId equals v.Id join p in db.BusinessPartners.AsNoTracking() on w.PartnerId equals p.Id
                            where w.CompanyId == ctx.CompanyId && v.Status == VoucherStatus.Posted && v.PostingDate <= asOf
                            select new { w, v.Number, v.PostingDate, p.Code, p.Name }).ToListAsync();
        var ids = posted.Select(x => x.w.Id).ToList();
        var items = await (from i in db.DebtWriteOffItems.AsNoTracking() join l in db.JournalLines.AsNoTracking() on i.JournalLineId equals l.Id join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                           where ids.Contains(i.WriteOffId) select new { i, e.VoucherNumber, l.PostingDate }).ToListAsync();
        var recoveries = await (from r in db.DebtRecoveries.AsNoTracking() join v in db.Vouchers.AsNoTracking() on r.VoucherId equals v.Id
                                where ids.Contains(r.WriteOffId) && r.Date <= asOf && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed
                                select new { r, v.Number, v.Status }).ToListAsync();
        var rows = new List<BadDebtRow>();
        foreach (var x in posted)
            foreach (var g in items.Where(i => i.i.WriteOffId == x.w.Id).GroupBy(i => i.i.Currency))
            {
                var got = recoveries.Where(r => r.r.WriteOffId == x.w.Id && r.r.Currency == g.Key).OrderBy(r => r.r.Date).ToList();
                var done = got.Where(r => r.Status == VoucherStatus.Posted).ToList();
                var amount = g.Sum(i => i.i.Amount); var provision = g.Sum(i => i.i.ProvisionUsed);
                decimal? foreign = g.Key is null ? null : g.Sum(i => i.i.ForeignAmount ?? 0);
                var recovered = done.Sum(r => r.r.Amount);
                decimal? recoveredForeign = g.Key is null ? null : done.Sum(r => r.r.ForeignAmount ?? 0);
                DateOnly? until = x.w.TrackingYears is { } y ? x.PostingDate.AddYears(y) : null;
                rows.Add(new BadDebtRow(x.w.Id, x.w.Number, x.w.PartnerId, x.Code, x.Name, x.PostingDate, x.Number, x.w.Reason, x.w.Basis,
                    string.Join("; ", g.OrderBy(i => i.PostingDate).Select(i => $"{i.VoucherNumber} ngày {i.PostingDate.Vn()}")), g.Key, foreign, amount, provision, amount - provision, x.w.TrackingYears, until,
                    recovered, recoveredForeign, g.Key is null ? amount - recovered : foreign!.Value - recoveredForeign!.Value, until < asOf,
                    got.Select(r => new BadDebtRecoveryRow(r.r.Id, r.r.Date, r.Number, r.Status != VoucherStatus.Posted, r.r.Amount, r.r.ForeignAmount, r.r.Note)).ToList()));
            }
        return rows.OrderBy(r => r.WrittenOffOn).ThenBy(r => r.Number, StringComparer.Ordinal).ThenBy(r => r.Currency, StringComparer.Ordinal).ToList();
    }

    /// <summary>Chứng từ nháp thu lại nợ đã xóa: Nợ tiền / Có thu nhập (vai trò BAD_DEBT_RECOVERY hoặc tài khoản kế toán chọn).</summary>
    public async Task<Voucher> RecordRecoveryAsync(SessionContext ctx, Guid writeOffId, RecoveryInput input)
    {
        ctx.Require(Permissions.SettlementManage); ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var currency = await Fx.FxPaymentService.ForeignCodeAsync(db, ctx.CompanyId, input.Currency);
            var row = (await RegisterAsync(ctx, DateOnly.MaxValue)).FirstOrDefault(r => r.WriteOffId == writeOffId && r.Currency == currency)
                      ?? throw new DomainException(ErrorCodes.NotFound, "Không có khoản nợ đã xóa (chứng từ còn hiệu lực) theo loại tiền này.");
            if (input.Date < row.WrittenOffOn) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày thu lại không được trước ngày xóa nợ {row.WrittenOffOn.Vn()}.");
            var waiting = row.Recoveries.Where(r => r.Pending).Sum(r => currency is null ? r.Amount : r.ForeignAmount ?? 0);
            var asked = currency is null ? input.Amount : input.ForeignAmount ?? 0;
            if (asked <= 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Số thu lại phải lớn hơn 0.");
            if (asked > row.Remaining - waiting)
                throw new DomainException(ErrorCodes.SettlementExceedsOpen, $"Thu lại {asked.Vn(2)} {currency} vượt số còn theo dõi {(row.Remaining - waiting).Vn(2)} {currency} của phiếu {row.Number}. Phần khách trả thêm ghi bằng phiếu thu riêng.");
            var amount = currency is null ? input.Amount : await Fx.FxPaymentService.ConvertAsync(db, ctx.CompanyId, currency, asked, input.ExchangeRate, "Thu lại nợ");
            var cash = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.CashAccountId && a.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản tiền không tồn tại.");
            if (cash.CashKind is not (CashKind.Cash or CashKind.Bank)) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {cash.Code} không phải tài khoản tiền.");
            var income = input.IncomeAccountId is { } chosen
                ? await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == chosen && a.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản thu nhập không tồn tại.")
                : await RoleAsync(ctx, RecoveryRole, "thu nhập từ nợ khó đòi đã xử lý nay thu được");
            var id = Ids.New();
            var text = $"Thu lại nợ đã xóa {row.Number} – {row.PartnerCode}";
            var inForeign = currency is not null && !input.ReceivedInFunctional;
            var v = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, input.Date, input.Date, $"{text}{(string.IsNullOrWhiteSpace(input.Note) ? "" : $": {input.Note.Trim()}")}",
                [new VoucherLineInput(cash.Id, Side.Debit, amount, ForeignCurrency: inForeign ? currency : null, ForeignAmount: inForeign ? asked : null, ExchangeRate: inForeign ? input.ExchangeRate : null, Description: text),
                 new VoucherLineInput(income.Id, Side.Credit, amount, income.RequiresPartner ? row.PartnerId : null, Description: text)],
                SourceSystem: RecoverySource, SourceId: id.ToString()));
            db.DebtRecoveries.Add(new DebtRecovery { Id = id, CompanyId = ctx.CompanyId, WriteOffId = writeOffId, Date = input.Date, Amount = amount, Currency = currency, ForeignAmount = currency is null ? null : asked, VoucherId = v.Id, Note = input.Note, CreatedBy = ctx.UserId, CreatedAt = clock.UtcNow });
            await audit.AppendAsync(ctx.CompanyId, ctx, "debt_writeoff.recovery", "debt_writeoff", writeOffId.ToString(), new { row.Number, amount, currency, input.ForeignAmount, voucher = v.Number });
            await db.SaveChangesAsync();
            return v;
        });
    }
}
