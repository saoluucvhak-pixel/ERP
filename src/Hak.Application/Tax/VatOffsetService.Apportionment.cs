using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Management;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

/// <summary>Đánh dấu thuế GTGT đầu vào dùng chung hoặc dùng riêng cho hoạt động không chịu thuế, và phân bổ theo tỷ lệ doanh thu.</summary>
public sealed partial class VatOffsetService
{
    public const string NonDeductibleRole = "VAT_NON_DEDUCTIBLE_EXPENSE";

    private sealed record Basis(decimal Taxable, decimal Exempt, decimal Shared, decimal ExemptVat)
    {
        public decimal Total => Taxable + Exempt;
        /// <summary>Tỷ lệ được khấu trừ trong [0, 1]; không có doanh thu thì chưa đủ cơ sở loại nên khấu trừ hết.</summary>
        public decimal Ratio => Total <= 0 ? 1 : Math.Clamp(Taxable / Total, 0, 1);
    }

    /// <summary>Doanh thu của hóa đơn bán đã ghi sổ (trả lại, giảm giá là số âm, không gồm phí thu hộ) và thuế đầu vào đã đánh dấu trên chứng từ còn hiệu lực.</summary>
    private static async Task<Basis> BasisAsync(HakDbContext db, Guid companyId, DateOnly from, DateOnly to, IReadOnlyCollection<Guid>? inputAccounts)
    {
        var revenue = await (from l in db.CommercialInvoiceLines.AsNoTracking() join i in db.CommercialInvoices on l.InvoiceId equals i.Id
                             where i.CompanyId == companyId && i.Kind == InvoiceKind.Sales && i.Status == InvoiceStatus.Posted && i.PostingDate >= @from && i.PostingDate <= to && !l.IsPassThroughFee
                             group l by new { i.Purpose, Exempt = l.VatRate == null } into g select new { g.Key.Purpose, g.Key.Exempt, T = g.Sum(x => x.FunctionalAmount) }).ToListAsync();
        decimal Revenue(bool exempt) => revenue.Where(r => r.Exempt == exempt).Sum(r => r.Purpose is InvoicePurpose.Return or InvoicePurpose.Discount ? -r.T : r.T);
        var marks = await (from m in db.TaxLineMarks.AsNoTracking() join l in db.JournalLines on m.JournalLineId equals l.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                           where m.CompanyId == companyId && m.VoidedAt == null && (m.Kind == TaxLineMarkKind.SharedInputVat || m.Kind == TaxLineMarkKind.ExemptInputVat) && l.PostingDate >= @from && l.PostingDate <= to && v.Status == VoucherStatus.Posted
                           select new { m.Kind, l.AccountId, l.Side, l.Amount }).ToListAsync();
        decimal Vat(TaxLineMarkKind kind) => marks.Where(m => m.Kind == kind && (inputAccounts is null || inputAccounts.Contains(m.AccountId))).Sum(m => (int)m.Side * m.Amount);
        return new(Revenue(false), Revenue(true), Vat(TaxLineMarkKind.SharedInputVat), Vat(TaxLineMarkKind.ExemptInputVat));
    }

    private Task<List<VatApportionment>> LiveApportionmentsAsync(Guid companyId)
        => (from a in db.VatApportionments.AsNoTracking() join v in db.Vouchers on a.VoucherId equals v.Id where a.CompanyId == companyId && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed select a).ToListAsync();

    private async Task<VatApportionmentView> ApportionAsync(Guid companyId, DateOnly start, DateOnly end, bool annual, List<Guid> inputAccounts, List<string> problems)
    {
        var from = start;
        if (annual) from = await db.FiscalYears.AsNoTracking().Where(f => f.CompanyId == companyId && f.StartDate <= end && f.EndDate >= end).Select(f => (DateOnly?)f.StartDate).FirstOrDefaultAsync() ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Không có năm tài chính chứa ngày {end.Vn()}.");
        var b = await BasisAsync(db, companyId, from, end, inputAccounts);
        var decimals = await ManagementLedger.DecimalsAsync(db, companyId);
        var target = b.ExemptVat + b.Shared - MoneyMath.Round(b.Shared * b.Ratio, decimals);
        var live = await LiveApportionmentsAsync(companyId);
        var inside = live.Where(a => a.PeriodFrom >= from && a.PeriodTo <= end).Sum(a => a.NonDeductible);
        if (live.FirstOrDefault(a => a.PeriodFrom <= end && a.PeriodTo >= from && !(a.PeriodFrom >= from && a.PeriodTo <= end) && (a.NonDeductible != 0 || target != 0)) is { } other)
            problems.Add($"Đã phân bổ thuế đầu vào cho {other.PeriodFrom.Vn()} đến {other.PeriodTo.Vn()}, chồng lên khoảng này; hủy hoặc đảo chứng từ đó, hoặc chọn phân bổ lại cả năm.");
        var note = b.Shared == 0 && b.ExemptVat == 0
            ? b.Exempt != 0 ? "Có doanh thu không chịu thuế GTGT nhưng chưa đánh dấu thuế đầu vào nào là dùng chung: toàn bộ thuế đầu vào đang được khấu trừ. Kiểm tra bảng đánh dấu." : "Không có thuế đầu vào phải phân bổ."
            : b.Total <= 0 ? "Chưa có doanh thu trong khoảng này nên chưa có tỷ lệ; thuế dùng chung tạm khấu trừ hết, phân bổ lại khi có doanh thu hoặc cuối năm."
            : "Tỷ lệ được khấu trừ = doanh thu chịu thuế (gồm 0%) ÷ tổng doanh thu, không tính phí thu hộ.";
        return new(from, end, annual, b.Taxable, b.Exempt, b.Total, MoneyMath.Round(b.Ratio * 100, 4), b.Shared, b.ExemptVat, target, inside, target - inside, note);
    }

    /// <summary>Nợ chi phí / Có thuế đầu vào. Thuế đầu vào đã bù trừ hết ở kỳ trước thì phần thiếu làm tăng thuế phải nộp. Số âm thì ghi ngược lại.</summary>
    private async Task NonDeductibleLinesAsync(Guid companyId, decimal amount, List<Account> inputAccounts, List<Account> outputAccounts, List<(Account Account, decimal Balance)> inputs, List<(Account Account, decimal Balance)> outputs, List<VatOffsetLine> lines, List<string> problems)
    {
        var expenseId = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == NonDeductibleRole).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync();
        if (expenseId is null) { problems.Add($"Có {Math.Abs(amount).Vn()} thuế đầu vào không được khấu trừ nhưng chưa khai tài khoản cho vai trò {NonDeductibleRole} (Thiết lập → Vai trò tài khoản)."); return; }
        var expense = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == expenseId);
        void Line(Account a, Side side, decimal value) => lines.Add(new(a.Id, a.Code, side, value, "NonDeductible"));
        void Raise(List<(Account Account, decimal Balance)> side, Account a, decimal by)
        {
            var i = side.FindIndex(x => x.Account.Id == a.Id);
            if (i >= 0) side[i] = (a, side[i].Balance + by); else side.Add((a, by));
        }
        if (amount < 0)
        {
            var a = inputs.Select(x => x.Account).Concat(inputAccounts).OrderBy(x => x.Code, StringComparer.Ordinal).First();
            Line(a, Side.Debit, -amount); Line(expense, Side.Credit, -amount);
            Raise(inputs, a, -amount);
            return;
        }
        Line(expense, Side.Debit, amount);
        var left = amount;
        foreach (var x in inputs.OrderBy(x => x.Account.Code, StringComparer.Ordinal).ToList())
        {
            var take = Math.Min(left, x.Balance);
            if (take <= 0) continue;
            Line(x.Account, Side.Credit, take);
            Raise(inputs, x.Account, -take);
            left -= take;
        }
        if (left <= 0) return;
        var owed = outputs.Select(x => x.Account).Concat(outputAccounts).OrderBy(x => x.Code, StringComparer.Ordinal).First();
        Line(owed, Side.Credit, left);
        Raise(outputs, owed, left);
    }

    /// <summary>Số thuế đã khác sau khi lập nháp (hóa đơn bị đảo, kỳ khác đã khấu trừ) thì ghi sổ nháp cũ là trừ quá số còn lại; doanh thu đổi thì số phân bổ không còn đúng.</summary>
    internal static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors)
    {
        var taken = Taken(v.Lines.Select(l => (l.AccountId, l.Side, l.Amount, l.Description == v.Description)));
        if (await BalanceCover.UncoveredAsync(db, v.CompanyId, taken, v.PostingDate, byPartner: false) is { } code)
            errors.Add(new(ErrorCodes.ConcurrencyConflict, $"Số thuế GTGT trên tài khoản {code} đã thay đổi sau khi lập chứng từ này nên không còn đủ để khấu trừ; hủy nháp rồi lập lại."));
        else if (await BalanceCover.LatestPostedAsync(db, v.CompanyId, [SourceSystem], v.PostingDate) is { } later && await BalanceCover.UncoveredAsync(db, v.CompanyId, taken, later.Date, byPartner: false) is not null)
            errors.Add(new(ErrorCodes.ConcurrencyConflict, CountedLater(later.Number, later.Date)));
        else if (await BalanceCover.ConsumedAsync(db, v.CompanyId, taken, [SourceSystem], v.PostingDate, byPartner: false) is { } used)
            errors.Add(new(ErrorCodes.ConcurrencyConflict, CountedLater(used.Number, used.Date)));
        var a = await db.VatApportionments.AsNoTracking().FirstOrDefaultAsync(x => x.VoucherId == v.Id);
        if (a is null) return;
        var now = await BasisAsync(db, v.CompanyId, a.PeriodFrom, a.PeriodTo, a.SharedVat == 0 && a.ExemptVat == 0 ? null : v.Lines.Select(l => l.AccountId).ToHashSet());
        if (now.Shared == 0 && now.ExemptVat == 0 && a.SharedVat == 0 && a.ExemptVat == 0) return;
        if (now.Taxable != a.TaxableRevenue || now.Total != a.TotalRevenue)
            errors.Add(new(ErrorCodes.ConcurrencyConflict, "Doanh thu của khoảng phân bổ thuế đầu vào đã đổi sau khi lập chứng từ này; hủy nháp rồi lập lại để tính đúng tỷ lệ."));
    }

    // ------------------------------------------------------------------ đánh dấu

    /// <summary>Các dòng thuế GTGT đầu vào đã ghi sổ trong khoảng ngày cùng dấu hiện tại.</summary>
    public async Task<IReadOnlyList<VatMarkRow>> InputLinesAsync(SessionContext ctx, DateOnly from, DateOnly to)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.TaxPrepare, Permissions.VoucherCreate);
        var accounts = await TaxAccrual.AccountsAsync(db, ctx.CompanyId, InputRole);
        if (accounts.Count == 0) throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa khai tài khoản cho vai trò {InputRole} (Thiết lập → Vai trò tài khoản).");
        var lines = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id join a in db.Accounts on l.AccountId equals a.Id
                           join i in db.CommercialInvoices on v.Id equals i.VoucherId into ins from i in ins.DefaultIfEmpty() join p in db.BusinessPartners on (Guid?)i.PartnerId equals (Guid?)p.Id into ps from p in ps.DefaultIfEmpty()
                           where l.CompanyId == ctx.CompanyId && accounts.Contains(l.AccountId) && l.PostingDate >= @from && l.PostingDate <= to && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null && v.SourceSystem != SourceSystem && v.VoucherType != VoucherTypes.OpeningBalance
                           orderby l.PostingDate, e.VoucherNumber, l.LineNo
                           select new { l.Id, e.VoucherNumber, VoucherId = v.Id, l.PostingDate, a.Code, Partner = p == null ? null : p.Code + " " + p.Name, l.Description, l.Side, l.Amount }).ToListAsync();
        var ids = lines.Select(l => l.Id).ToList();
        var marks = await db.TaxLineMarks.AsNoTracking().Where(m => ids.Contains(m.JournalLineId) && m.VoidedAt == null && m.Kind != TaxLineMarkKind.NoInvoice).ToDictionaryAsync(m => m.JournalLineId);
        return lines.Select(l => { var m = marks.GetValueOrDefault(l.Id); return new VatMarkRow(l.Id, m?.Id, m?.Kind.ToString(), l.VoucherNumber, l.VoucherId, l.PostingDate, l.Code, l.Partner, l.Description, (int)l.Side * l.Amount, m?.Note); }).ToList();
    }

    private static void RequireMark(SessionContext ctx) => ctx.RequireAny(Permissions.TaxPrepare, Permissions.VoucherCreate, Permissions.ConfigManage);

    /// <summary>Đánh dấu nhiều dòng một lần. Dòng đã mang dấu khác thì dấu cũ bị gỡ và giữ lại làm dấu vết; <paramref name="kind"/> trống là gỡ dấu, tức khấu trừ toàn bộ.</summary>
    public async Task<int> MarkInputAsync(SessionContext ctx, IReadOnlyList<Guid> lineIds, TaxLineMarkKind? kind, string? note)
    {
        RequireMark(ctx);
        if (kind is not (null or TaxLineMarkKind.SharedInputVat or TaxLineMarkKind.ExemptInputVat)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn cách khấu trừ của thuế đầu vào.");
        if (lineIds.Count is 0 or > 1000) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn từ 1 đến 1000 dòng thuế đầu vào.");
        note = TaxText.Optional(note, 500);
        return await db.InTransactionAsync(async () =>
        {
            var wanted = lineIds.Distinct().ToList();
            var accounts = await TaxAccrual.AccountsAsync(db, ctx.CompanyId, InputRole);
            var lines = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id where wanted.Contains(l.Id) && l.CompanyId == ctx.CompanyId
                               select new { l.Id, l.AccountId, l.PostingDate, e.VoucherNumber, v.Status, v.ReversesVoucherId, v.SourceSystem }).ToListAsync();
            if (lines.Count != wanted.Count) throw new DomainException(ErrorCodes.NotFound, "Có dòng sổ cái không tồn tại ở công ty này.");
            if (lines.FirstOrDefault(l => !accounts.Contains(l.AccountId) || l.Status != VoucherStatus.Posted || l.ReversesVoucherId is not null || l.SourceSystem == SourceSystem) is { } bad) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng của chứng từ {bad.VoucherNumber} không phải thuế GTGT đầu vào còn hiệu lực.");
            var live = await LiveApportionmentsAsync(ctx.CompanyId);
            // Kỳ đã khóa thì không lập lại được chứng từ tháng, nên cho đổi dấu để lần phân bổ lại cả năm ghi phần chênh.
            var locked = await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.Status == PeriodStatus.Locked).Select(p => new { p.StartDate, p.EndDate }).ToListAsync();
            if (lines.FirstOrDefault(l => live.Any(a => a.PeriodFrom <= l.PostingDate && a.PeriodTo >= l.PostingDate && (a.Annual || !locked.Any(p => p.StartDate <= l.PostingDate && p.EndDate >= l.PostingDate)))) is { } done)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Kỳ của chứng từ {done.VoucherNumber} đã lập chứng từ khấu trừ thuế; hủy nháp hoặc đảo chứng từ khấu trừ đó trước khi đổi dấu.");
            var old = await db.TaxLineMarks.Where(m => wanted.Contains(m.JournalLineId) && m.VoidedAt == null && m.Kind != TaxLineMarkKind.NoInvoice).ToListAsync();
            var changed = 0;
            foreach (var m in old.Where(m => m.Kind != kind)) { (m.VoidedAt, m.VoidedBy, m.VoidReason) = (clock.UtcNow, ctx.UserId, note ?? "Đổi cách khấu trừ"); changed++; }
            await db.SaveChangesAsync();
            if (kind is { } k)
                foreach (var id in wanted.Where(id => old.All(m => m.JournalLineId != id || m.Kind != k)))
                {
                    db.TaxLineMarks.Add(new TaxLineMark { Id = Ids.New(), CompanyId = ctx.CompanyId, JournalLineId = id, Kind = k, Note = note, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
                    if (old.All(m => m.JournalLineId != id)) changed++;
                }
            await audit.AppendAsync(ctx.CompanyId, ctx, "tax.vat.mark", "tax_line_mark", ctx.CompanyId.ToString(), new { kind = kind?.ToString(), lines = wanted, note });
            await db.SaveChangesAsync();
            return changed;
        });
    }
}
