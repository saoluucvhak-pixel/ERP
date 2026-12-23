using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Fx;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Settlement;

/// <summary>Amount: số bù của khoản đó, theo nguyên tệ khi là khoản ngoại tệ, còn lại theo đồng tiền hạch toán.</summary>
public sealed record DebtOffsetItem(Guid JournalLineId, decimal Amount);

/// <summary>Evidence: số và ngày biên bản / thỏa thuận bù trừ đã ký với đối tác (bắt buộc).</summary>
public sealed record DebtOffsetInput(DateOnly Date, Guid PartnerId, IReadOnlyList<DebtOffsetItem> Receivables, IReadOnlyList<DebtOffsetItem> Payables, string Evidence, string? Reason = null);

public sealed record DebtOffsetLine(Guid JournalLineId, string VoucherNumber, Side Side, decimal Offset, decimal BookAmount, decimal OpenBefore, decimal OpenAfter);

/// <summary>Difference: + lãi, − lỗ chênh lệch tỷ giá đã thực hiện (chỉ có khi bù khoản ngoại tệ có giá ghi sổ khác nhau).</summary>
public sealed record DebtOffsetPreview(string? Currency, decimal Total, IReadOnlyList<DebtOffsetLine> Lines, decimal Difference, IReadOnlyList<VoucherLineInput> VoucherLines);

/// <summary>
/// Bù trừ công nợ phải thu với phải trả của CÙNG một đối tác ở hai tài khoản khác nhau. Không phân bổ chéo tài khoản: lập một chứng từ NHÁP Nợ phải trả / Có phải thu, mỗi dòng tất toán
/// đúng khoản của nó, đi qua gửi duyệt – duyệt – ghi sổ như mọi chứng từ; khi ghi sổ hai vế được phân bổ trong cùng một giao dịch, khi đảo cả hai vế mở lại. Không qua tài khoản tiền,
/// không phát sinh doanh thu hay chi phí. Ngoại tệ: cùng loại tiền, mỗi khoản ra theo giá ghi sổ của nó, phần chênh vào lãi/lỗ tỷ giá đã thực hiện.
/// </summary>
public sealed class DebtOffsetService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string Source = "HAK.OFFSET";

    public async Task<DebtOffsetPreview> PreviewAsync(SessionContext ctx, DebtOffsetInput input)
    {
        ctx.Require(Permissions.VoucherCreate);
        if (input.Receivables.Count == 0 || input.Payables.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ít nhất một khoản phải thu và một khoản phải trả để bù trừ.");
        var wanted = input.Receivables.Concat(input.Payables).ToList();
        if (wanted.Select(i => i.JournalLineId).Distinct().Count() != wanted.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi khoản chỉ chọn một lần.");
        if (wanted.Any(i => i.Amount <= 0)) throw new DomainException(ErrorCodes.AmountNotPositive, "Số bù trừ phải lớn hơn 0.");

        var settlement = new SettlementService(db, audit, clock);
        var dp = await settlement.FunctionalDecimalsAsync(ctx.CompanyId);
        var ids = wanted.Select(i => i.JournalLineId).ToList();
        var found = await (from l in db.JournalLines.AsNoTracking()
                           join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                           join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                           where ids.Contains(l.Id) && l.CompanyId == ctx.CompanyId
                           select new { Line = l, e.VoucherNumber, a.OpenItemNature, a.Code }).ToDictionaryAsync(x => x.Line.Id);
        if (found.Count != ids.Count) throw new DomainException(ErrorCodes.NotFound, "Có khoản công nợ không tồn tại hoặc chưa ghi sổ.");
        if (found.Values.Any(x => x.Line.PartnerId != input.PartnerId)) throw new DomainException(ErrorCodes.SettlementMismatch, "Chỉ bù trừ các khoản của cùng một đối tác.");
        var currency = found.Values.First().Line.ForeignCurrency;
        if (found.Values.Any(x => x.Line.ForeignCurrency != currency)) throw new DomainException(ErrorCodes.SettlementMismatch, "Các khoản bù trừ phải cùng một loại tiền.");

        var lines = new List<DebtOffsetLine>();
        var gl = new List<VoucherLineInput>();
        async Task AddAsync(DebtOffsetItem item, OpenItemNature nature)
        {
            var x = found[item.JournalLineId];
            var side = nature == OpenItemNature.Receivable ? Side.Debit : Side.Credit;
            if (x.OpenItemNature != nature || x.Line.Side != side)
                throw new DomainException(ErrorCodes.SettlementMismatch, $"{x.VoucherNumber} không phải khoản {(nature == OpenItemNature.Receivable ? "phải thu" : "phải trả")} còn nợ (TK {x.Code}).");
            if (x.Line.PostingDate > input.Date) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày bù trừ {input.Date.Vn()} trước ngày ghi sổ của {x.VoucherNumber}.");
            var (openForeign, open) = await settlement.OpenBothAsync(x.Line);
            if (item.Amount > (currency is null ? open : openForeign))
                throw new DomainException(ErrorCodes.SettlementExceedsOpen, $"{x.VoucherNumber} chỉ còn {(currency is null ? open : openForeign).Vn(2)} {currency}, không bù được {item.Amount.Vn(2)}.");
            var settleSide = side == Side.Debit ? Side.Credit : Side.Debit;
            var text = $"Bù trừ công nợ {x.VoucherNumber}";
            if (currency is null)
            {
                gl.Add(new VoucherLineInput(x.Line.AccountId, settleSide, item.Amount, input.PartnerId, Description: text, SettleJournalLineId: x.Line.Id));
                lines.Add(new DebtOffsetLine(x.Line.Id, x.VoucherNumber, side, item.Amount, item.Amount, open, open - item.Amount));
                return;
            }
            var book = FxSettlementMath.BookValue(openForeign, open, item.Amount, dp);
            var rate = FxSettlementMath.ExactRate(item.Amount, book, dp) ?? throw new DomainException(ErrorCodes.FxBookValue, $"Không biểu diễn được giá trị ghi sổ {book.Vn()} của {x.VoucherNumber} theo tỷ giá 6 chữ số; tách thành nhiều lần.");
            gl.Add(new VoucherLineInput(x.Line.AccountId, settleSide, book, input.PartnerId, currency, item.Amount, rate, text, SettleJournalLineId: x.Line.Id));
            lines.Add(new DebtOffsetLine(x.Line.Id, x.VoucherNumber, side, item.Amount, book, openForeign, openForeign - item.Amount));
        }
        foreach (var i in input.Payables) await AddAsync(i, OpenItemNature.Payable);
        foreach (var i in input.Receivables) await AddAsync(i, OpenItemNature.Receivable);

        decimal ar = input.Receivables.Sum(i => i.Amount), ap = input.Payables.Sum(i => i.Amount);
        if (ar != ap) throw new DomainException(ErrorCodes.ValidationFailed, $"Hai vế bù trừ phải bằng nhau: phải thu {ar.Vn(2)}, phải trả {ap.Vn(2)}.");
        var signed = gl.Sum(l => (int)l.Side * l.Amount);   // dương: giá trị nợ phải trả xóa đi lớn hơn phải thu → lãi
        if (signed != 0)
        {
            var role = signed > 0 ? FxPaymentService.GainRole : FxPaymentService.LossRole;
            var account = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == role).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
                          ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {role} (lãi/lỗ chênh lệch tỷ giá đã thực hiện).");
            gl.Add(new VoucherLineInput(account, signed > 0 ? Side.Credit : Side.Debit, Math.Abs(signed), Description: signed > 0 ? "Lãi chênh lệch tỷ giá khi bù trừ" : "Lỗ chênh lệch tỷ giá khi bù trừ"));
        }
        return new DebtOffsetPreview(currency, ar, lines, signed, gl);
    }

    /// <summary>Lập chứng từ nháp. Ghi sổ kiểm tra lại số còn mở của từng khoản (SETTLEMENT_EXCEEDS_OPEN, FX_BOOK_VALUE) nên không bù quá phần đã thu/trả ở nơi khác.</summary>
    public async Task<Voucher> CreateDraftAsync(SessionContext ctx, DebtOffsetInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Evidence)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi số, ngày biên bản hoặc thỏa thuận bù trừ với đối tác.");
        return await db.InTransactionAsync(async () =>
        {
            var preview = await PreviewAsync(ctx, input);
            var partner = await db.BusinessPartners.AsNoTracking().FirstAsync(p => p.Id == input.PartnerId && p.CompanyId == ctx.CompanyId);
            var why = string.IsNullOrWhiteSpace(input.Reason) ? "" : $" {input.Reason.Trim()}";
            return await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, input.Date, input.Date,
                $"Bù trừ công nợ phải thu, phải trả {partner.Code} (căn cứ: {input.Evidence.Trim()}).{why}", preview.VoucherLines, SourceSystem: Source, SourceId: Ids.New().ToString("N")));
        });
    }
}
