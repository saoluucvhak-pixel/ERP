using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Ledger;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Fx;

/// <summary>ApplyDiscount: hưởng/cấp chiết khấu thanh toán theo điều khoản của hóa đơn gốc (tính theo nguyên tệ của hóa đơn, bậc và hạn theo ngày thanh toán).</summary>
public sealed record FxSettleItem(Guid JournalLineId, decimal ForeignAmount, bool ApplyDiscount = false);

/// <summary>Receipt from a customer / payment to a supplier of foreign-currency invoices through a cash or bank account.
/// PaymentRate: chỉ cần khi THU. Khi chi, tiền ghi theo tỷ giá bình quân di động của tài khoản nên máy chủ tự tính, giá trị gửi lên bị bỏ qua.</summary>
public sealed record FxPaymentInput(DateOnly Date, Guid CashAccountId, decimal? PaymentRate, string Description, IReadOnlyList<FxSettleItem> Items,
    FxPaymentExpectation? Expected = null);

/// <summary>Các số người lập đã xem ở bước xem trước; máy chủ tính lại và từ chối nếu khác.</summary>
public sealed record FxPaymentExpectation(string Currency, decimal ForeignTotal, decimal CashAmount, decimal BookAmount, decimal Difference, decimal DiscountForeign = 0, decimal DiscountBook = 0);

/// <summary>Difference: + realised FX gain, − realised FX loss. Khi chi: CashRate là tỷ giá bình quân tính từ số dư CashForeignBefore / CashBookBefore của tài khoản tiền tại ngày chi.</summary>
public sealed record FxPaymentPreview(string Currency, decimal ForeignTotal, decimal CashAmount, decimal BookAmount, decimal Difference,
    IReadOnlyList<VoucherLineInput> Lines, decimal DiscountForeign = 0, decimal DiscountBook = 0,
    bool Paying = false, decimal CashRate = 0, decimal? CashForeignBefore = null, decimal? CashBookBefore = null);

/// <summary>
/// Thu/chi ngoại tệ theo hóa đơn. Builds the voucher: the cash/bank line at the payment rate, one settling line per invoice at
/// that invoice's carrying amount for the foreign part paid, and the realised exchange difference on the accounts mapped to
/// roles FX_REALIZED_GAIN / FX_REALIZED_LOSS. The voucher is created as a Draft and goes through the normal approval flow;
/// posting re-checks the carrying amounts (FX_BOOK_VALUE), so a payment recorded in between cannot be double-counted.
/// A receipt books the cash line at the payment rate entered; a payment books it at the cash account's moving weighted-average
/// carrying rate (company decision 16/10/2026), so the realised difference is invoice carrying amount vs cash carrying amount.
/// </summary>
/// <summary>Một lần chi ngoại tệ đã ghi sổ có giá trị khác giá bình quân tính lại: Booked là số đã ghi, Expected là số theo đúng thứ tự, Difference = Expected − Booked (giá trị xuất quỹ).</summary>
public sealed record FxAverageShift(Guid VoucherId, string VoucherNumber, DateOnly Date, Guid AccountId, string AccountCode, string Currency, decimal Foreign, decimal Booked, decimal Expected, decimal Difference);

public sealed class FxPaymentService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string GainRole = "FX_REALIZED_GAIN";
    public const string LossRole = "FX_REALIZED_LOSS";
    /// <summary>Nguồn của chứng từ thu/chi ngoại tệ không chiết khấu: ghi sổ kiểm tra lại giá xuất tiền bình quân (<see cref="CheckVoucherAsync"/>).</summary>
    public const string Source = "HAK.FXPAY";

    public async Task<FxPaymentPreview> PreviewAsync(SessionContext ctx, FxPaymentInput input)
    {
        ctx.Require(Permissions.VoucherCreate);
        return await BuildAsync(ctx, input);
    }

    public async Task<Voucher> CreateDraftAsync(SessionContext ctx, FxPaymentInput input)
    {
        return await db.InTransactionAsync(async () =>
        {
            var preview = await BuildAsync(ctx, input);
            if (input.Expected is { } seen && seen != new FxPaymentExpectation(preview.Currency, preview.ForeignTotal, preview.CashAmount, preview.BookAmount, preview.Difference, preview.DiscountForeign, preview.DiscountBook))
                throw new DomainException(ErrorCodes.ConcurrencyConflict,
                    $"Số liệu đã khác lúc xem trước (tiền {seen.CashAmount.Vn()} → {preview.CashAmount.Vn()}, chênh lệch tỷ giá {seen.Difference.Vn()} → {preview.Difference.Vn()}). Xem trước lại rồi mới lập chứng từ.");
            // Có chiết khấu: nguồn riêng để ghi sổ kiểm tra lại điều khoản / hạn / số tiền (PaymentDiscountService.CheckVoucherAsync) và khóa sửa tay.
            return await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, input.Date, input.Date, input.Description.Trim(), preview.Lines,
                SourceSystem: preview.DiscountForeign > 0 ? Hak.Application.Trade.PaymentDiscountService.Source : Source, SourceId: "FX:" + Ids.New().ToString("N")));
        });
    }

    private async Task<FxPaymentPreview> BuildAsync(SessionContext ctx, FxPaymentInput input)
    {
        ctx.Require(Permissions.VoucherCreate);
        if (string.IsNullOrWhiteSpace(input.Description)) throw new DomainException(ErrorCodes.ValidationFailed, "Diễn giải bắt buộc.");
        if (input.Items.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Chọn ít nhất một hóa đơn ngoại tệ cần thanh toán.");
        if (input.Items.Select(i => i.JournalLineId).Distinct().Count() != input.Items.Count)
            throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi hóa đơn chỉ chọn một lần.");
        if (input.Items.Any(i => i.ApplyDiscount) && !input.Items.All(i => i.ApplyDiscount))
            throw new DomainException(ErrorCodes.ValidationFailed, "Chiết khấu thanh toán: hoặc áp cho mọi hóa đơn trong chứng từ, hoặc không hóa đơn nào (tách chứng từ).");

        var settlement = new SettlementService(db, audit, clock);
        var dp = await settlement.FunctionalDecimalsAsync(ctx.CompanyId);
        var ids = input.Items.Select(i => i.JournalLineId).ToList();
        var targets = await db.JournalLines.AsNoTracking().Where(l => ids.Contains(l.Id) && l.CompanyId == ctx.CompanyId).ToListAsync();
        if (targets.Count != ids.Count) throw new DomainException(ErrorCodes.NotFound, "Có hóa đơn không tồn tại hoặc chưa ghi sổ.");
        var first = targets[0];
        if (first.ForeignCurrency is null || first.ForeignAmount is null)
            throw new DomainException(ErrorCodes.SettlementMismatch, "Chức năng này dùng cho công nợ gốc ngoại tệ.");
        if (targets.Any(t => t.AccountId != first.AccountId || t.PartnerId != first.PartnerId || t.ForeignCurrency != first.ForeignCurrency || t.Side != first.Side))
            throw new DomainException(ErrorCodes.SettlementMismatch, "Các hóa đơn phải cùng tài khoản công nợ, cùng đối tượng, cùng loại tiền và cùng chiều.");
        var paying = first.Side == Side.Credit;   // chiều theo dòng công nợ gốc, không theo tên tài khoản
        if (!paying && input.PaymentRate is not > 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Thu ngoại tệ phải có tỷ giá thanh toán lớn hơn 0.");
        if (!paying && decimal.Round(input.PaymentRate!.Value, MoneyMath.RateScale) != input.PaymentRate) throw new DomainException(ErrorCodes.ValidationFailed, $"Tỷ giá thanh toán có quá {MoneyMath.RateScale} chữ số thập phân.");
        var account = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == first.AccountId);
        if (account.OpenItemNature == OpenItemNature.None) throw new DomainException(ErrorCodes.SettlementMismatch, $"TK {account.Code} không theo dõi công nợ.");
        var cash = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.CashAccountId && a.CompanyId == ctx.CompanyId)
                   ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản tiền không tồn tại.");
        if (CashAccountProblem(cash) is { } wrong) throw new DomainException(ErrorCodes.ValidationFailed, wrong);

        var currency = first.ForeignCurrency;
        var lines = new List<VoucherLineInput>();
        decimal bookTotal = 0, discountForeign = 0, discountBook = 0;
        var settleSide = first.Side == Side.Debit ? Side.Credit : Side.Debit;
        foreach (var item in input.Items)
        {
            var t = targets.Single(x => x.Id == item.JournalLineId);
            var (openForeign, open) = await settlement.OpenBothAsync(t);
            var book = FxSettlementMath.BookValue(openForeign, open, item.ForeignAmount, dp);
            var rate = FxSettlementMath.ExactRate(item.ForeignAmount, book, dp)
                       ?? throw new DomainException(ErrorCodes.FxBookValue, $"Không biểu diễn được giá trị ghi sổ {book} theo tỷ giá 6 chữ số; tách thành nhiều lần thanh toán.");
            lines.Add(new VoucherLineInput(t.AccountId, settleSide, book, t.PartnerId, currency, item.ForeignAmount, rate,
                $"Thanh toán {item.ForeignAmount} {currency} – {t.Description}", SettleJournalLineId: t.Id));
            bookTotal += book;
            if (item.ApplyDiscount)
            {
                var d = await Hak.Application.Trade.PaymentDiscountService.ForeignDiscountAsync(db, ctx.CompanyId, t, item.ForeignAmount, input.Date);
                discountForeign += d;
                discountBook += MoneyMath.Convert(d, rate, dp);              // ghi theo giá trị ghi sổ của hóa đơn: chênh lệch tỷ giá chỉ phát sinh ở phần tiền thực trả/thu
            }
        }
        var foreignTotal = input.Items.Sum(i => i.ForeignAmount) - discountForeign;           // tiền thực chuyển bằng nguyên tệ
        decimal cashAmount, cashRate; decimal? foreignBefore = null, bookBefore = null;
        if (paying)
        {
            // Paying out of a foreign-currency cash account: book value at the account's moving weighted-average rate
            // (company decision 16/10/2026); paying out the whole foreign balance takes its whole carrying amount.
            var (foreignBalance, bookBalance) = await CashBalanceAsync(cash.Id, currency, input.Date);
            (foreignBefore, bookBefore) = (foreignBalance, bookBalance);
            if (foreignBalance < foreignTotal)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Số dư {currency} của TK {cash.Code} ngày {input.Date:dd/MM/yyyy} là {foreignBalance}, không đủ chi {foreignTotal}.");
            cashAmount = FxSettlementMath.BookValue(foreignBalance, bookBalance, foreignTotal, dp);
            cashRate = FxSettlementMath.ExactRate(foreignTotal, cashAmount, dp)
                       ?? throw new DomainException(ErrorCodes.FxBookValue, $"Không biểu diễn được giá trị ghi sổ {cashAmount} theo tỷ giá 6 chữ số; tách thành nhiều lần chi.");
        }
        else
        {
            cashAmount = MoneyMath.Convert(foreignTotal, input.PaymentRate!.Value, dp);
            cashRate = input.PaymentRate.Value;
        }
        lines.Insert(0, new VoucherLineInput(cash.Id, first.Side, cashAmount, null, currency, foreignTotal, cashRate, input.Description.Trim()));
        if (discountForeign > 0)
        {
            var dRole = first.Side == Side.Credit ? "PAYMENT_DISCOUNT_INCOME" : "PAYMENT_DISCOUNT_EXPENSE";
            var dAcc = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == dRole).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
                       ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {dRole}.");
            lines.Add(new VoucherLineInput(dAcc, first.Side, discountBook, null, Description: $"Chiết khấu thanh toán {discountForeign} {currency}"));
        }

        var signed = lines.Sum(l => (int)l.Side * l.Amount);
        if (signed != 0)
        {
            var role = signed > 0 ? GainRole : LossRole;
            var roleAccount = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == role)
                                  .Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
                              ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {role} (lãi/lỗ chênh lệch tỷ giá đã thực hiện).");
            lines.Add(new VoucherLineInput(roleAccount, signed > 0 ? Side.Credit : Side.Debit, Math.Abs(signed), null, Description:
                signed > 0 ? "Lãi chênh lệch tỷ giá đã thực hiện" : "Lỗ chênh lệch tỷ giá đã thực hiện"));
        }
        // Difference: + realised gain, − realised loss (receipt above book or payment below book is a gain).
        return new FxPaymentPreview(currency, foreignTotal, cashAmount, bookTotal, signed, lines, discountForeign, discountBook, paying, cashRate, foreignBefore, bookBefore);
    }

    /// <summary>Giá trị ghi sổ và tỷ giá khi xuất <paramref name="foreign"/> nguyên tệ khỏi một tài khoản tiền theo bình quân gia quyền di động; dùng chung cho mọi nghiệp vụ chi ngoại tệ.</summary>
    internal static async Task<(decimal Book, decimal Rate)> IssueValueAsync(HakDbContext db, Guid companyId, Guid cashAccountId, string currency, decimal foreign, DateOnly date)
    {
        var functional = await db.Companies.Where(c => c.Id == companyId).Select(c => c.FunctionalCurrency).FirstAsync();
        var dp = await db.Currencies.Where(c => c.Code == functional).Select(c => c.DecimalPlaces).FirstAsync();
        var (balance, bookBalance) = await CashBalanceAsync(db, cashAccountId, currency, date);
        if (balance < foreign)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Số dư {currency} của TK {await db.Accounts.Where(a => a.Id == cashAccountId).Select(a => a.Code).FirstAsync()} ngày {date.Vn()} là {balance.Vn(2)}, không đủ chi {foreign.Vn(2)}.");
        var book = FxSettlementMath.BookValue(balance, bookBalance, foreign, dp);
        return (book, FxSettlementMath.ExactRate(foreign, book, dp) ?? throw new DomainException(ErrorCodes.FxBookValue, $"Không biểu diễn được giá trị ghi sổ {book.Vn()} theo tỷ giá 6 chữ số; tách thành nhiều lần chi."));
    }

    /// <summary>Quy đổi một số nguyên tệ theo tỷ giá người dùng nhập; tỷ giá trống, không dương hoặc quá 6 chữ số lẻ thì từ chối.</summary>
    internal static async Task<decimal> ConvertAsync(HakDbContext db, Guid companyId, string currency, decimal foreign, decimal? rate, string what)
    {
        if (rate is not > 0) throw new DomainException(ErrorCodes.AmountNotPositive, $"{what} bằng {currency} phải nhập tỷ giá lớn hơn 0.");
        if (decimal.Round(rate.Value, MoneyMath.RateScale) != rate) throw new DomainException(ErrorCodes.ValidationFailed, $"Tỷ giá có quá {MoneyMath.RateScale} chữ số thập phân.");
        var functional = await db.Companies.Where(c => c.Id == companyId).Select(c => c.FunctionalCurrency).FirstAsync();
        return MoneyMath.Convert(foreign, rate.Value, await db.Currencies.Where(c => c.Code == functional).Select(c => c.DecimalPlaces).FirstAsync());
    }

    /// <summary>Mã ngoại tệ đã chuẩn hóa, hoặc null khi trống hay là đồng tiền hạch toán. Loại tiền chưa có trong danh mục thì từ chối.</summary>
    internal static async Task<string?> ForeignCodeAsync(HakDbContext db, Guid companyId, string? currency)
    {
        var code = currency?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code) || await db.Companies.AnyAsync(c => c.Id == companyId && c.FunctionalCurrency == code)) return null;
        return await db.Currencies.AnyAsync(c => c.Code == code) ? code : throw new DomainException(ErrorCodes.ValidationFailed, $"Loại tiền {code} không có trong danh mục loại tiền.");
    }

    /// <summary>Dòng chênh lệch tỷ giá đã thực hiện để hai vế bằng nhau; null khi không có chênh lệch.</summary>
    internal static async Task<VoucherLineInput?> RealizedLineAsync(HakDbContext db, Guid companyId, IEnumerable<VoucherLineInput> lines)
    {
        var signed = lines.Sum(l => (int)l.Side * l.Amount);
        if (signed == 0) return null;
        var role = signed > 0 ? GainRole : LossRole;
        var account = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == companyId && m.RoleCode == role).Select(m => (Guid?)m.AccountId).FirstOrDefaultAsync()
                      ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {role} (lãi/lỗ chênh lệch tỷ giá đã thực hiện).");
        return new VoucherLineInput(account, signed > 0 ? Side.Credit : Side.Debit, Math.Abs(signed), Description: signed > 0 ? "Lãi chênh lệch tỷ giá đã thực hiện" : "Lỗ chênh lệch tỷ giá đã thực hiện");
    }

    /// <summary>Các dòng của một lần chi ngoại tệ: công nợ theo giá trị ghi sổ (hoặc trả trước theo giá xuất), tiền theo tỷ giá bình quân, phần chênh là chênh lệch tỷ giá đã thực hiện.</summary>
    internal static async Task<List<VoucherLineInput>> PaymentLinesAsync(HakDbContext db, SettlementService settlement, Guid companyId, Guid cashAccountId, string currency, decimal foreign, DateOnly date, string text,
        JournalLine? target, Guid advanceAccountId, Guid partnerId)
    {
        var (paid, paidRate) = await IssueValueAsync(db, companyId, cashAccountId, currency, foreign, date);
        var lines = new List<VoucherLineInput>();
        if (target is null) lines.Add(new(advanceAccountId, Side.Debit, paid, partnerId, currency, foreign, paidRate, text));
        else
        {
            var dp = await settlement.FunctionalDecimalsAsync(companyId);
            var (openForeign, open) = await settlement.OpenBothAsync(target);
            var book = FxSettlementMath.BookValue(openForeign, open, foreign, dp);
            var rate = FxSettlementMath.ExactRate(foreign, book, dp) ?? throw new DomainException(ErrorCodes.FxBookValue, $"Không biểu diễn được giá trị ghi sổ {book.Vn()} theo tỷ giá 6 chữ số; tách thành nhiều lần chi.");
            lines.Add(new(target.AccountId, Side.Debit, book, target.PartnerId, currency, foreign, rate, text, SettleJournalLineId: target.Id));
        }
        lines.Add(new(cashAccountId, Side.Credit, paid, null, currency, foreign, paidRate, text));
        if (await RealizedLineAsync(db, companyId, lines) is { } difference) lines.Add(difference);
        return lines;
    }

    /// <summary>Vì sao một tài khoản không nhận, không chi được tiền ngoại tệ theo hóa đơn; null khi dùng được. Một quy tắc cho xem trước, lập nháp, gửi duyệt và ghi sổ; cùng điều kiện với ô chọn TK tiền trên màn.</summary>
    internal static string? CashAccountProblem(Account a)
        => a.CashKind == CashKind.None || a.OpenItemNature != OpenItemNature.None || a.RequiresPartner ? $"TK {a.Code} không phải tài khoản tiền (tiền mặt, tiền gửi, tiền đang chuyển)."
            : !a.IsActive ? $"TK {a.Code} đã ngừng dùng." : !a.IsPostable ? $"TK {a.Code} là tài khoản tổng hợp, chọn tài khoản chi tiết." : null;

    /// <summary>
    /// Gửi duyệt, duyệt, ghi sổ chứng từ thu, chi ngoại tệ theo hóa đơn: dòng tiền phải nằm trên tài khoản tiền. Chặn cả nháp lập trước khi có quy tắc này và trường hợp tài khoản đổi khai báo sau khi lập.
    /// Không dùng cho bù trừ công nợ, vì bù trừ không có dòng tiền.
    /// </summary>
    internal static void CheckCashAccounts(Voucher v, IReadOnlyDictionary<Guid, Account> accounts, List<ValidationError> errors)
    {
        var cash = v.Lines.Where(l => l.SettleJournalLineId is null && l.ForeignCurrency is not null && l.ForeignAmount is not null).ToList();
        if (cash.Count == 0) errors.Add(new(ErrorCodes.ValidationFailed, "Chứng từ thu, chi ngoại tệ không có dòng tiền; hủy chứng từ này rồi lập lại."));
        foreach (var l in cash)
            if (accounts.TryGetValue(l.AccountId, out var a) && CashAccountProblem(a) is { } wrong) errors.Add(new(ErrorCodes.ValidationFailed, $"{wrong} Hủy chứng từ này rồi lập lại.", l.LineNo));
    }

    /// <summary>Foreign and functional-currency balance of a cash account in one currency up to and including <paramref name="date"/>.</summary>
    public Task<(decimal Foreign, decimal Book)> CashBalanceAsync(Guid cashAccountId, string currency, DateOnly date) => CashBalanceAsync(db, cashAccountId, currency, date);

    /// <summary>
    /// Gửi duyệt / duyệt / ghi sổ chứng từ CHI ngoại tệ: số dư tài khoản tiền có thể đã đổi từ lúc lập nháp, nên giá xuất bình quân phải tính lại; khác thì chặn và yêu cầu lập lại,
    /// không tự thay số người duyệt đã xem. Phần công nợ do kiểm tra giá trị ghi sổ chung (FX_BOOK_VALUE) đảm nhiệm. Chứng từ thu không cần: tiền ghi theo tỷ giá đã nhập.
    /// </summary>
    internal static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors)
    {
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == v.CompanyId);
        var dp = await db.Currencies.Where(c => c.Code == company.FunctionalCurrency).Select(c => c.DecimalPlaces).FirstAsync();
        var accountIds = v.Lines.Select(l => l.AccountId).Distinct().ToList();
        var debts = (await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id) && a.OpenItemNature != OpenItemNature.None).Select(a => a.Id).ToListAsync()).ToHashSet();
        foreach (var cash in v.Lines.Where(l => l.SettleJournalLineId is null && !debts.Contains(l.AccountId) && l.Side == Side.Credit && l.ForeignCurrency is not null && l.ForeignAmount is > 0))
        {
            var paid = cash.ForeignAmount!.Value;
            var (foreign, book) = await CashBalanceAsync(db, cash.AccountId, cash.ForeignCurrency!, v.PostingDate);
            if (foreign < paid)
            {
                errors.Add(new(ErrorCodes.ValidationFailed, $"Số dư {cash.ForeignCurrency} của tài khoản tiền ngày {v.PostingDate.Vn()} chỉ còn {foreign.Vn(2)}, không đủ chi {paid.Vn(2)}.", cash.LineNo));
                continue;
            }
            var expected = FxSettlementMath.BookValue(foreign, book, paid, dp);
            if (expected != cash.Amount)
                errors.Add(new(ErrorCodes.FxBookValue, $"Giá xuất tiền bình quân đã đổi từ {cash.Amount.Vn()} thành {expected.Vn()} sau khi lập chứng từ; hủy chứng từ này rồi lập lại.", cash.LineNo));
        }
    }

    /// <summary>Mã cảnh báo (không chặn ghi sổ) khi chi ngoại tệ ngoài màn Ngoại tệ không theo giá xuất bình quân.</summary>
    public const string CarryingWarning = "FX_BOOK_VALUE_WARNING";

    /// <summary>
    /// Chứng từ khác (phiếu chi, báo Nợ, chứng từ chung, chứng từ do phân hệ khác sinh) có dòng Có tài khoản tiền ngoại tệ: chi quá số dư nguyên tệ thì chặn; số tiền khác giá
    /// xuất bình quân gia quyền di động (chị chốt 16/10/2026) thì cảnh báo kèm số đúng, không chặn, vì chi theo tỷ giá giao dịch rồi xử lý số dư còn lại khi đánh giá lại cuối kỳ
    /// vẫn là cách được hỗ trợ. Nhiều dòng chi cùng tài khoản, cùng loại tiền trong một chứng từ tính lần lượt theo thứ tự dòng.
    /// </summary>
    internal static async Task CheckCashOutAsync(HakDbContext db, Voucher v, IReadOnlyDictionary<Guid, Account> accounts, List<ValidationError> errors)
    {
        var outflows = v.Lines.Where(l => l.SettleJournalLineId is null && l.Side == Side.Credit && l.ForeignCurrency is not null && l.ForeignAmount is > 0
                                          && accounts.TryGetValue(l.AccountId, out var a) && a.CashKind != CashKind.None).OrderBy(l => l.LineNo).ToList();
        if (outflows.Count == 0) return;
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == v.CompanyId);
        var dp = await db.Currencies.Where(c => c.Code == company.FunctionalCurrency).Select(c => c.DecimalPlaces).FirstAsync();
        foreach (var g in outflows.GroupBy(l => (l.AccountId, Currency: l.ForeignCurrency!)))
        {
            var (foreign, book) = await CashBalanceAsync(db, g.Key.AccountId, g.Key.Currency, v.PostingDate);
            foreach (var cash in g)
            {
                var paid = cash.ForeignAmount!.Value;
                if (foreign < paid)
                {
                    errors.Add(new(ErrorCodes.ValidationFailed, $"Số dư {g.Key.Currency} của TK {accounts[g.Key.AccountId].Code} ngày {v.PostingDate.Vn()} chỉ còn {Math.Max(foreign, 0).Vn(2)}, không đủ chi {paid.Vn(2)}.", cash.LineNo));
                    foreign -= paid; book -= cash.Amount;
                    continue;
                }
                var expected = FxSettlementMath.BookValue(foreign, book, paid, dp);
                if (expected != cash.Amount && expected > 0 && FxSettlementMath.ExactRate(paid, expected, dp) is { } rate)
                    errors.Add(new(CarryingWarning, $"Cảnh báo: chi {paid.Vn(2)} {g.Key.Currency} theo giá xuất bình quân là {expected.Vn()} (tỷ giá {rate.Vn(6)}), dòng này ghi {cash.Amount.Vn()}. " +
                        "Ghi theo giá bình quân và đưa phần chênh vào lãi/lỗ tỷ giá, hoặc lập ở màn Ngoại tệ; giữ nguyên thì phần chênh còn lại trên số dư tiền đến lần đánh giá lại cuối kỳ.", cash.LineNo));
                foreign -= paid; book -= cash.Amount;
            }
        }
    }

    /// <summary>
    /// Phiếu chi ngoại tệ đã ghi sổ từ <paramref name="from"/> đến <paramref name="to"/> mà giá trị ghi sổ khác giá bình quân gia quyền di động tính lại theo đúng thứ tự
    /// (ngày ghi sổ, rồi thứ tự ghi sổ trong ngày). Lệch là do có chứng từ thu, chi ngoại tệ ghi lùi ngày sau khi phiếu chi đã ghi. Chỉ liệt kê, không sửa phiếu đã ghi (quyết định 17).
    /// </summary>
    public static async Task<IReadOnlyList<FxAverageShift>> AverageShiftsAsync(HakDbContext db, Guid companyId, DateOnly from, DateOnly to)
    {
        var functional = await db.Companies.Where(c => c.Id == companyId).Select(c => c.FunctionalCurrency).FirstAsync();
        var dp = await db.Currencies.Where(c => c.Code == functional).Select(c => c.DecimalPlaces).FirstAsync();
        var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join a in db.Accounts on l.AccountId equals a.Id
                           where l.CompanyId == companyId && a.CashKind != CashKind.None && l.ForeignCurrency != null && l.ForeignCurrency != functional && l.PostingDate <= to
                           select new { l.AccountId, a.Code, l.ForeignCurrency, l.Side, l.Amount, l.ForeignAmount, l.PostingDate, e.PostedAt, l.LineNo, e.VoucherId, e.VoucherNumber }).AsNoTracking().ToListAsync();
        var shifts = new List<FxAverageShift>();
        foreach (var g in lines.GroupBy(l => (l.AccountId, l.Code, Currency: l.ForeignCurrency!.ToUpperInvariant())))
        {
            decimal foreign = 0, book = 0;
            foreach (var l in g.OrderBy(x => x.PostingDate).ThenBy(x => x.PostedAt).ThenBy(x => x.VoucherNumber, StringComparer.Ordinal).ThenBy(x => x.LineNo))
            {
                var f = l.ForeignAmount ?? 0;
                if (l.Side == Side.Credit && f > 0)
                {
                    // Đi theo đúng thứ tự: giá trị đúng của lần chi này tính trên số dư đúng trước nó.
                    var expected = foreign >= f && foreign > 0 ? FxSettlementMath.BookValue(foreign, book, f, dp) : l.Amount;
                    if (expected != l.Amount && l.PostingDate >= from)
                        shifts.Add(new FxAverageShift(l.VoucherId, l.VoucherNumber, l.PostingDate, l.AccountId, g.Key.Code, g.Key.Currency, f, l.Amount, expected, expected - l.Amount));
                    foreign -= f; book -= expected;
                }
                else { foreign += (int)l.Side * f; book += (int)l.Side * l.Amount; }
            }
        }
        return shifts.OrderBy(x => x.AccountCode, StringComparer.Ordinal).ThenBy(x => x.Currency, StringComparer.Ordinal).ThenBy(x => x.Date).ThenBy(x => x.VoucherNumber, StringComparer.Ordinal).ToList();
    }

    internal static async Task<(decimal Foreign, decimal Book)> CashBalanceAsync(HakDbContext db, Guid cashAccountId, string currency, DateOnly date)
    {
        var rows = await db.JournalLines.AsNoTracking().Where(l => l.AccountId == cashAccountId && l.ForeignCurrency == currency && l.PostingDate <= date)
            .GroupBy(l => l.Side).Select(g => new { g.Key, Amount = g.Sum(x => x.Amount), Foreign = g.Sum(x => x.ForeignAmount ?? 0) }).ToListAsync();
        return (rows.Sum(r => (int)r.Key * r.Foreign), rows.Sum(r => (int)r.Key * r.Amount));
    }
}
