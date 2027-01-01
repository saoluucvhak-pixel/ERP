using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Equity;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Equity;

public sealed record ShareholderInput(Guid PartnerId, decimal CommittedCapital, bool IsIndividual = true, string? Note = null);
public sealed record CapitalInput(Guid ShareholderId, CapitalMovementKind Kind, DateOnly Date, decimal Amount, Guid? CashAccountId, string? Note = null,
    string? Currency = null, decimal? ForeignAmount = null, decimal? ExchangeRate = null, Guid? CounterAccountId = null, string? Evidence = null, Guid? SettleJournalLineId = null, Guid? SourceVoucherId = null);
public sealed record CapitalSourceRow(Guid VoucherId, string Number, DateOnly PostingDate, string Description, decimal Remaining);
public sealed record DividendInput(DateOnly ResolutionDate, string Description, decimal TotalAmount, decimal PitRatePercent);

public sealed record ShareholderRow(Guid Id, Guid PartnerId, string PartnerCode, string PartnerName, bool IsIndividual, bool IsActive, decimal CommittedCapital, decimal Contributed, decimal Remaining, decimal? OwnershipPercent, decimal Pending = 0);
public sealed record CapitalMovementRow(Guid Id, Guid ShareholderId, string PartnerCode, string PartnerName, CapitalMovementKind Kind, DateOnly Date, decimal Amount, string? VoucherNumber, bool VoucherPending, string? Note,
    string? Currency = null, decimal? ForeignAmount = null, decimal? ExchangeRate = null, string? CounterAccountCode = null, string? Evidence = null);
public sealed record DividendLineView(Guid ShareholderId, string PartnerCode, string PartnerName, bool IsIndividual, decimal CapitalBasis, decimal? Percent, decimal Gross, decimal PitWithheld, decimal Net, string? PaymentVoucherNumber, bool PaymentPending, bool Paid);
public sealed record DividendRow(Guid Id, string Number, DateOnly ResolutionDate, string Description, decimal TotalAmount, decimal PitRatePercent, DividendStatus Status, string? DeclarationVoucherNumber, bool DeclarationPending, decimal PitTotal, decimal NetTotal);
public sealed record DividendView(DividendRow Row, string? DecisionNote, IReadOnlyList<DividendLineView> Lines);

/// <summary>
/// Vốn góp và cổ tức. Góp vốn: chứng từ nháp Nợ tiền / Có vốn góp (vai trò CAPITAL_CONTRIBUTED); rút vốn ngược lại — số thực góp của từng chủ sở hữu lấy từ các lần góp
/// có chứng từ còn hiệu lực. Cổ tức: dự thảo chia theo tỷ lệ vốn thực góp đến ngày nghị quyết (làm tròn đồng, phần dư vào người góp nhiều nhất), thuế TNCN khấu trừ cho
/// cá nhân theo thuế suất khai báo; duyệt (người khác) → chứng từ ghi nhận Nợ lợi nhuận chưa phân phối / Có cổ tức phải trả theo từng người (số thực nhận) và Có thuế TNCN
/// phải nộp → chứng từ chi từng người bù trừ đúng khoản phải trả. Không seed tài khoản: mọi tài khoản qua vai trò do kế toán ánh xạ.
/// </summary>
public sealed class EquityService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string Source = "HAK.EQUITY";

    // ------------------------------------------------------------------ chủ sở hữu

    public async Task<Shareholder> AddShareholderAsync(SessionContext ctx, ShareholderInput input)
    {
        ctx.Require(Permissions.CatalogManage);
        if (input.CommittedCapital < 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Vốn cam kết không âm.");
        return await db.InTransactionAsync(async () =>
        {
            if (!await db.BusinessPartners.AnyAsync(p => p.Id == input.PartnerId && p.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.PartnerWrongCompany, "Đối tượng không tồn tại.");
            if (await db.Shareholders.AnyAsync(s => s.CompanyId == ctx.CompanyId && s.PartnerId == input.PartnerId)) throw new DomainException(ErrorCodes.DuplicateCode, "Đối tượng này đã là chủ sở hữu.");
            var s = new Shareholder { Id = Ids.New(), CompanyId = ctx.CompanyId, PartnerId = input.PartnerId, CommittedCapital = input.CommittedCapital, IsIndividual = input.IsIndividual, Note = input.Note, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
            db.Shareholders.Add(s);
            await audit.AppendAsync(ctx.CompanyId, ctx, "equity.shareholder_add", "shareholder", s.Id.ToString(), input);
            await db.SaveChangesAsync();
            return s;
        });
    }

    public async Task UpdateShareholderAsync(SessionContext ctx, Guid id, decimal committedCapital, bool isIndividual, bool isActive, string? note)
    {
        ctx.Require(Permissions.CatalogManage);
        if (committedCapital < 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Vốn cam kết không âm.");
        await db.InTransactionAsync(async () =>
        {
            var s = await db.Shareholders.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Chủ sở hữu không tồn tại.");
            s.CommittedCapital = committedCapital; s.IsIndividual = isIndividual; s.IsActive = isActive; s.Note = note;
            await audit.AppendAsync(ctx.CompanyId, ctx, "equity.shareholder_update", "shareholder", id.ToString(), new { committedCapital, isIndividual, isActive, note });
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<ShareholderRow>> ShareholdersAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var list = await (from s in db.Shareholders join p in db.BusinessPartners on s.PartnerId equals p.Id where s.CompanyId == ctx.CompanyId
                          select new { s, p.Code, p.Name }).AsNoTracking().ToListAsync();
        var paid = await ContributedAsync(ctx.CompanyId, asOf);
        var pending = (await PendingAsync(ctx.CompanyId)).Where(m => m.Date <= asOf).GroupBy(m => m.ShareholderId)
            .ToDictionary(g => g.Key, g => g.Sum(m => m.Kind == CapitalMovementKind.Contribution ? m.Amount : -m.Amount));
        var total = list.Sum(x => paid.GetValueOrDefault(x.s.Id));
        return list.Select(x =>
        {
            var c = paid.GetValueOrDefault(x.s.Id);
            return new ShareholderRow(x.s.Id, x.s.PartnerId, x.Code, x.Name, x.s.IsIndividual, x.s.IsActive, x.s.CommittedCapital, c, Math.Max(x.s.CommittedCapital - c, 0), total > 0 ? MoneyMath.Round(c / total * 100, 4) : null, pending.GetValueOrDefault(x.s.Id));
        }).OrderByDescending(r => r.Contributed).ThenBy(r => r.PartnerCode, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Thực góp ròng (góp − rút) của từng chủ sở hữu tại ngày <paramref name="asOf"/>, chỉ tính chứng từ đã ghi sổ (LT21). Chứng từ bị đảo vẫn tính cho các ngày trước ngày đảo,
    /// vì vậy một lần đảo ở kỳ sau không đổi cơ sở chia của nghị quyết cũ.
    /// </summary>
    private Task<Dictionary<Guid, decimal>> ContributedAsync(Guid companyId, DateOnly asOf) => ContributedAsync(db, companyId, asOf);

    private static async Task<Dictionary<Guid, decimal>> ContributedAsync(HakDbContext db, Guid companyId, DateOnly asOf)
    {
        var rows = await (from m in db.CapitalMovements join v in db.Vouchers on m.VoucherId equals v.Id
                          where m.CompanyId == companyId && v.PostingDate <= asOf && (v.Status == VoucherStatus.Posted || v.Status == VoucherStatus.Reversed)
                          select new { m.ShareholderId, m.Kind, m.Amount, ReversedOn = db.Vouchers.Where(r => r.ReversesVoucherId == v.Id).Select(r => (DateOnly?)r.PostingDate).FirstOrDefault() }).AsNoTracking().ToListAsync();
        return rows.Where(r => r.ReversedOn is not { } on || on > asOf)
            .GroupBy(r => r.ShareholderId).ToDictionary(g => g.Key, g => g.Sum(r => r.Kind == CapitalMovementKind.Contribution ? r.Amount : -r.Amount));
    }

    /// <summary>Các lần góp / rút còn nằm ở chứng từ chưa ghi sổ: chỉ hiển thị và giữ chỗ cho phần rút, không vào cơ sở chia cổ tức.</summary>
    private Task<List<CapitalMovement>> PendingAsync(Guid companyId)
        => db.CapitalMovements.AsNoTracking().Where(m => m.CompanyId == companyId && db.Vouchers.Any(v => v.Id == m.VoucherId
            && v.Status != VoucherStatus.Posted && v.Status != VoucherStatus.Reversed && v.Status != VoucherStatus.Cancelled)).ToListAsync();

    /// <summary>Kiểm lại phiếu rút vốn khi gửi duyệt / duyệt / ghi sổ: phần góp có thể đã bị đảo hoặc rút bằng phiếu khác sau khi lập nháp.</summary>
    internal static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors)
    {
        if (v.SourceId?.StartsWith("dividend:", StringComparison.Ordinal) == true && v.SourceId.Contains(":declare", StringComparison.Ordinal))
        {
            var source = v.Lines.First(l => l.Side == Side.Debit);
            if (await ProfitProblemAsync(db, v.CompanyId, source.AccountId, source.Amount, v.PostingDate, v.Id) is { } problem) errors.Add(new(ErrorCodes.ValidationFailed, problem, source.LineNo));
            return;
        }
        await Fx.FxPaymentService.CheckVoucherAsync(db, v, errors);   // rút vốn ngoại tệ: giá xuất bình quân có thể đã đổi
        var m = await db.CapitalMovements.AsNoTracking().FirstOrDefaultAsync(x => x.VoucherId == v.Id && x.CompanyId == v.CompanyId);
        if (m is not { Kind: CapitalMovementKind.Withdrawal }) return;
        var net = Math.Min((await ContributedAsync(db, v.CompanyId, v.PostingDate)).GetValueOrDefault(m.ShareholderId), (await ContributedAsync(db, v.CompanyId, DateOnly.MaxValue)).GetValueOrDefault(m.ShareholderId));
        if (m.Amount > net) errors.Add(new(ErrorCodes.ValidationFailed, $"Rút vốn {m.Amount.Vn()} vượt số thực góp đã ghi sổ {net.Vn()} đến ngày {v.PostingDate.Vn()}."));
    }

    /// <summary>
    /// Lợi nhuận còn được chia: số dư Có của tài khoản nguồn đến ngày ghi nhận (và đến nay, vì phần đã chia ở ngày sau không chia lại được) trừ các chứng từ chia cổ tức khác
    /// chưa ghi sổ. Trả về lời báo khi không đủ, null khi đủ.
    /// </summary>
    private static async Task<string?> ProfitProblemAsync(HakDbContext db, Guid companyId, Guid sourceAccountId, decimal amount, DateOnly date, Guid? exclude)
    {
        async Task<decimal> CreditAsync(DateOnly asOf) => -(await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == companyId && l.AccountId == sourceAccountId && l.PostingDate <= asOf)
            .GroupBy(l => l.Side).Select(g => new { g.Key, Amount = g.Sum(l => l.Amount) }).ToListAsync()).Sum(g => (int)g.Key * g.Amount);
        var atDate = await CreditAsync(date);
        var now = await CreditAsync(DateOnly.MaxValue);
        var balance = Math.Min(atDate, now);
        var code = await db.Accounts.Where(a => a.Id == sourceAccountId).Select(a => a.Code).FirstAsync();
        var where = now < atDate ? $"hiện nay (tính cả các bút toán sau ngày {date.Vn()})" : $"đến ngày {date.Vn()}";
        if (balance <= 0) return $"Không ghi nhận chia cổ tức {amount.Vn()} được: số dư Có TK {code} {where} là {balance.Vn()}, không có lợi nhuận để chia.";
        var waiting = (await (from l in db.VoucherLines.AsNoTracking() join v in db.Vouchers.AsNoTracking() on l.VoucherId equals v.Id
                              where v.CompanyId == companyId && v.Id != exclude && v.SourceSystem == Source && v.SourceId!.StartsWith("dividend:") && v.SourceId.Contains(":declare")
                                    && v.Status != VoucherStatus.Posted && v.Status != VoucherStatus.Reversed && v.Status != VoucherStatus.Cancelled && l.AccountId == sourceAccountId && l.Side == Side.Debit
                              select l.Amount).ToListAsync()).Sum();
        return amount <= balance - waiting ? null
            : $"Chia cổ tức {amount.Vn()} vượt lợi nhuận còn được chia {(balance - waiting).Vn()}: số dư Có TK {code} {where} là {balance.Vn()}{(waiting > 0 ? $", trừ {waiting.Vn()} của các chứng từ chia cổ tức khác đang chờ ghi sổ" : "")}.";
    }

    // ------------------------------------------------------------------ góp / rút vốn

    public async Task<Voucher> RecordMovementAsync(SessionContext ctx, CapitalInput input)
    {
        ctx.Require(Permissions.VoucherCreate); ctx.Require(Permissions.CashDocument);
        if (new[] { input.CashAccountId, input.CounterAccountId, input.SourceVoucherId }.Count(x => x is not null) != 1)
            throw new DomainException(ErrorCodes.ValidationFailed, "Chọn đúng một cách góp, rút: tài khoản tiền, tài khoản tài sản / công nợ, hoặc chứng từ đã ghi sổ.");
        if (input.CashAccountId is null && string.IsNullOrWhiteSpace(input.Evidence))
            throw new DomainException(ErrorCodes.ValidationFailed, "Góp, rút vốn không bằng tiền phải ghi biên bản định giá hoặc hợp đồng chuyển nợ thành vốn.");
        if (input.SettleJournalLineId is not null && input.CounterAccountId is null) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ chọn khoản công nợ khi đối ứng là tài khoản công nợ.");
        return await db.InTransactionAsync(async () =>
        {
            var sh = await db.Shareholders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.ShareholderId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Chủ sở hữu không tồn tại.");
            if (!sh.IsActive) throw new DomainException(ErrorCodes.ValidationFailed, "Chủ sở hữu đã ngừng theo dõi.");
            var partner = await db.BusinessPartners.AsNoTracking().FirstAsync(p => p.Id == sh.PartnerId);
            var capital = await RoleAccountAsync(ctx, "CAPITAL_CONTRIBUTED", "vốn góp của chủ sở hữu");
            var contribution = input.Kind == CapitalMovementKind.Contribution;
            var label = contribution ? "Góp vốn" : "Rút vốn";

            var currency = await Fx.FxPaymentService.ForeignCodeAsync(db, ctx.CompanyId, input.Currency);
            if (currency is not null && input.CashAccountId is null) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ góp, rút bằng tiền mới khai ngoại tệ; tài sản và công nợ ghi theo giá trị đã định giá bằng đồng tiền hạch toán.");
            var amount = input.Amount;
            if (currency is not null)
            {
                if (input.ForeignAmount is not > 0) throw new DomainException(ErrorCodes.AmountNotPositive, $"Số {currency} phải lớn hơn 0.");
                amount = await Fx.FxPaymentService.ConvertAsync(db, ctx.CompanyId, currency, input.ForeignAmount.Value, input.ExchangeRate, label);
                if (input.Amount != 0 && input.Amount != amount)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Số vốn {input.Amount.Vn()} khác {input.ForeignAmount.Value.Vn(2)} {currency} × tỷ giá = {amount.Vn()}.");
            }
            if (amount <= 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Số tiền phải lớn hơn 0.");

            if (!contribution)
            {
                var net = Math.Min((await ContributedAsync(ctx.CompanyId, input.Date)).GetValueOrDefault(sh.Id), (await ContributedAsync(ctx.CompanyId, DateOnly.MaxValue)).GetValueOrDefault(sh.Id));
                var waiting = (await PendingAsync(ctx.CompanyId)).Where(m => m.ShareholderId == sh.Id && m.Kind == CapitalMovementKind.Withdrawal).Sum(m => m.Amount);
                if (amount > net - waiting)
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Rút vốn {amount.Vn()} vượt số còn được rút {(net - waiting).Vn()} của {partner.Code} đến ngày {input.Date.Vn()} (thực góp đã ghi sổ {net.Vn()}, phiếu rút đang chờ {waiting.Vn()}).");
            }

            if (input.SettleJournalLineId is { } settleId) await CheckSettleTargetAsync(ctx, settleId, input.CounterAccountId!.Value, partner, contribution, amount, input.Date);

            var id = Ids.New();
            Voucher v;
            if (input.SourceVoucherId is { } sourceId) v = await LinkedVoucherAsync(ctx, sourceId, capital, contribution, amount, input.Date);
            else
            {
                var text = $"{label} {partner.Code}";
                var side = contribution ? Side.Debit : Side.Credit;
                var other = input.CashAccountId is { } cashId ? await CashLineAsync(ctx, cashId, side, amount, currency, input, text) : await CounterLineAsync(ctx, side, amount, capital, partner, input, text);
                var lines = new List<VoucherLineInput> { other, new(capital.Id, contribution ? Side.Credit : Side.Debit, amount, capital.RequiresPartner ? partner.Id : null, Description: text) };
                if (!contribution) lines.Reverse();
                if (await Fx.FxPaymentService.RealizedLineAsync(db, ctx.CompanyId, lines) is { } difference) lines.Add(difference);
                v = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, input.Date, input.Date,
                    $"{label} – {partner.Name}{(string.IsNullOrWhiteSpace(input.Evidence) ? "" : $" theo {input.Evidence.Trim()}")}{(string.IsNullOrWhiteSpace(input.Note) ? "" : $": {input.Note}")}", lines,
                    SourceSystem: Source, SourceId: $"capital:{id}"));
            }
            db.CapitalMovements.Add(new CapitalMovement
            {
                Id = id, CompanyId = ctx.CompanyId, ShareholderId = sh.Id, Kind = input.Kind, Date = input.Date, Amount = amount, Note = input.Note, VoucherId = v.Id, CashAccountId = input.CashAccountId,
                Currency = currency, ForeignAmount = currency is null ? null : input.ForeignAmount, ExchangeRate = currency is null ? null : input.ExchangeRate, CounterAccountId = input.CounterAccountId,
                Evidence = string.IsNullOrWhiteSpace(input.Evidence) ? null : input.Evidence.Trim(), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            });
            await audit.AppendAsync(ctx.CompanyId, ctx, "equity.capital_movement", "capital_movement", id.ToString(), new { sh.PartnerId, input.Kind, input.Date, amount, currency, input.ForeignAmount, input.ExchangeRate, input.CounterAccountId, input.Evidence, voucher = v.Number });
            await db.SaveChangesAsync();
            return v;
        });
    }

    /// <summary>
    /// ERP 25: chuyển nợ thành vốn có chọn khoản công nợ thì máy chủ kiểm lại lúc lưu, không tin danh sách giao diện đã tải theo ngày khác: khoản phải là dòng đã ghi sổ của đúng
    /// TK đối ứng và đúng chủ sở hữu, đúng chiều (góp vốn tất toán khoản phải trả: dòng Có; rút vốn tất toán khoản phải thu: dòng Nợ), ghi sổ không sau ngày góp/rút, còn mở đủ số tiền.
    /// </summary>
    private async Task CheckSettleTargetAsync(SessionContext ctx, Guid lineId, Guid counterAccountId, BusinessPartner partner, bool contribution, decimal amount, DateOnly date)
    {
        var target = await db.JournalLines.AsNoTracking().FirstOrDefaultAsync(j => j.Id == lineId && j.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.SettlementMismatch, "Khoản công nợ đã chọn không tồn tại hoặc chưa ghi sổ; chọn lại khoản công nợ.");
        if (target.AccountId != counterAccountId || target.PartnerId != partner.Id || target.Side != (contribution ? Side.Credit : Side.Debit))
            throw new DomainException(ErrorCodes.SettlementMismatch, $"Khoản công nợ đã chọn không phải khoản {(contribution ? "phải trả" : "phải thu")} của {partner.Code} trên tài khoản đối ứng; chọn lại khoản công nợ.");
        if (target.PostingDate > date)
            throw new DomainException(ErrorCodes.SettlementMismatch, $"Khoản công nợ đã chọn ghi sổ ngày {target.PostingDate.Vn()}, sau ngày {(contribution ? "góp" : "rút")} vốn {date.Vn()}; chọn khoản đã có tại ngày đó.");
        if (target.ForeignCurrency is not null)
            throw new DomainException(ErrorCodes.SettlementMismatch, "Khoản công nợ ngoại tệ không chuyển thành vốn ở đây: chọn khoản bằng đồng tiền hạch toán.");
        var (_, open) = await new SettlementService(db, audit, clock).OpenBothAsync(target);
        if (amount > open)
            throw new DomainException(ErrorCodes.SettlementExceedsOpen, $"Khoản công nợ đã chọn chỉ còn mở {open.Vn()}, không đủ {amount.Vn()}; tải lại danh sách khoản công nợ và chọn lại.");
    }

    /// <summary>Dòng tiền: góp ngoại tệ ghi theo tỷ giá nhập; rút ngoại tệ xuất theo bình quân gia quyền di động của tài khoản.</summary>
    private async Task<VoucherLineInput> CashLineAsync(SessionContext ctx, Guid accountId, Side side, decimal amount, string? currency, CapitalInput input, string text)
    {
        var cash = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản tiền không tồn tại.");
        if (cash.CashKind is not (CashKind.Cash or CashKind.Bank)) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {cash.Code} không phải tài khoản tiền.");
        if (currency is null) return new VoucherLineInput(cash.Id, side, amount, Description: text);
        var foreign = input.ForeignAmount!.Value;
        var (book, rate) = side == Side.Debit ? (amount, input.ExchangeRate!.Value) : await Fx.FxPaymentService.IssueValueAsync(db, ctx.CompanyId, cash.Id, currency, foreign, input.Date);
        return new VoucherLineInput(cash.Id, side, book, ForeignCurrency: currency, ForeignAmount: foreign, ExchangeRate: rate, Description: text);
    }

    private async Task<VoucherLineInput> CounterLineAsync(SessionContext ctx, Side side, decimal amount, Account capital, BusinessPartner partner, CapitalInput input, string text)
    {
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.CounterAccountId && a.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản đối ứng không tồn tại.");
        if (acc.Id == capital.Id) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {acc.Code} là tài khoản vốn góp, không làm đối ứng được.");
        if (acc.CashKind is CashKind.Cash or CashKind.Bank) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {acc.Code} là tài khoản tiền: chọn ở ô tài khoản tiền.");
        // Ghi thẳng vào TK kho thì sổ cái có tiền mà sổ kho không có lượng: hàng phải vào bằng phiếu nhập.
        if (await db.Items.AnyAsync(i => i.CompanyId == ctx.CompanyId && i.InventoryAccountId == acc.Id))
            throw new DomainException(ErrorCodes.ValidationFailed, $"TK {acc.Code} theo dõi hàng tồn kho: lập phiếu {(side == Side.Debit ? "nhập" : "xuất")} kho với tài khoản đối ứng {capital.Code} theo biên bản định giá, ghi sổ, rồi chọn chứng từ đó ở mục \"Từ chứng từ đã ghi sổ\".");
        return new VoucherLineInput(acc.Id, side, amount, acc.RequiresPartner ? partner.Id : null, Description: text, SettleJournalLineId: input.SettleJournalLineId);
    }

    /// <summary>Tài sản, hàng hóa đã ghi tăng bằng chứng từ của phân hệ khác: chỉ nối phần vốn của chứng từ đó với chủ sở hữu, không ghi sổ lần hai.</summary>
    private async Task<Voucher> LinkedVoucherAsync(SessionContext ctx, Guid voucherId, Account capital, bool contribution, decimal amount, DateOnly date)
    {
        var v = await db.Vouchers.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == voucherId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Chứng từ không tồn tại.");
        if (v.Status != VoucherStatus.Posted) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {v.Number} chưa ghi sổ hoặc đã đảo.");
        if (v.PostingDate != date) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày góp, rút phải là ngày ghi sổ {v.PostingDate.Vn()} của chứng từ {v.Number}.");
        var total = v.Lines.Where(l => l.AccountId == capital.Id && l.Side == (contribution ? Side.Credit : Side.Debit)).Sum(l => l.Amount);
        var linked = (await db.CapitalMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.VoucherId == v.Id).Select(m => m.Amount).ToListAsync()).Sum();
        if (amount > total - linked)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ {v.Number} ghi {(contribution ? "Có" : "Nợ")} TK {capital.Code} {total.Vn()}, đã nối {linked.Vn()}; không nối thêm {amount.Vn()} được.");
        return v;
    }

    /// <summary>Chứng từ đã ghi sổ có phát sinh ở tài khoản vốn góp mà chưa nối hết với chủ sở hữu.</summary>
    public async Task<IReadOnlyList<CapitalSourceRow>> SourceVouchersAsync(SessionContext ctx, CapitalMovementKind kind)
    {
        ctx.Require(Permissions.ReportView);
        var capital = await RoleAccountAsync(ctx, "CAPITAL_CONTRIBUTED", "vốn góp của chủ sở hữu");
        var side = kind == CapitalMovementKind.Contribution ? Side.Credit : Side.Debit;
        var rows = await (from l in db.VoucherLines.AsNoTracking() join v in db.Vouchers.AsNoTracking() on l.VoucherId equals v.Id
                          where v.CompanyId == ctx.CompanyId && v.Status == VoucherStatus.Posted && l.AccountId == capital.Id && l.Side == side && v.ReversesVoucherId == null && v.VoucherType != VoucherTypes.OpeningBalance
                          select new { v.Id, v.Number, v.PostingDate, v.Description, l.Amount }).ToListAsync();
        var used = (await db.CapitalMovements.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.VoucherId != null).Select(m => new { m.VoucherId, m.Amount }).ToListAsync())
            .GroupBy(m => m.VoucherId!.Value).ToDictionary(g => g.Key, g => g.Sum(m => m.Amount));
        return rows.GroupBy(r => (r.Id, r.Number, r.PostingDate, r.Description)).Select(g => new CapitalSourceRow(g.Key.Id, g.Key.Number, g.Key.PostingDate, g.Key.Description, g.Sum(r => r.Amount) - used.GetValueOrDefault(g.Key.Id)))
            .Where(r => r.Remaining > 0).OrderByDescending(r => r.PostingDate).ToList();
    }

    public async Task<IReadOnlyList<CapitalMovementRow>> MovementsAsync(SessionContext ctx, DateOnly? fromDate, DateOnly? toDate)
    {
        ctx.Require(Permissions.ReportView);
        var rows = await (from m in db.CapitalMovements join s in db.Shareholders on m.ShareholderId equals s.Id join p in db.BusinessPartners on s.PartnerId equals p.Id
                          join v in db.Vouchers on m.VoucherId equals v.Id
                          where m.CompanyId == ctx.CompanyId && (fromDate == null || m.Date >= fromDate) && (toDate == null || m.Date <= toDate) && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed
                          select new CapitalMovementRow(m.Id, m.ShareholderId, p.Code, p.Name, m.Kind, m.Date, m.Amount, v.Number, v.Status != VoucherStatus.Posted, m.Note,
                              m.Currency, m.ForeignAmount, m.ExchangeRate, db.Accounts.Where(a => a.Id == m.CounterAccountId).Select(a => a.Code).FirstOrDefault(), m.Evidence)).AsNoTracking().ToListAsync();
        return rows.OrderByDescending(r => r.Date).ThenBy(r => r.PartnerCode, StringComparer.Ordinal).ToList();
    }

    // ------------------------------------------------------------------ cổ tức

    /// <summary>Dự thảo phương án chia cổ tức theo tỷ lệ vốn thực góp đến ngày nghị quyết; chênh lệch làm tròn dồn vào người góp nhiều nhất.</summary>
    public async Task<DividendResolution> CreateDividendAsync(SessionContext ctx, DividendInput input)
    {
        ctx.Require(Permissions.CashDocument);
        if (input.TotalAmount <= 0) throw new DomainException(ErrorCodes.AmountNotPositive, "Tổng cổ tức phải lớn hơn 0.");
        if (input.PitRatePercent is < 0 or > 100) throw new DomainException(ErrorCodes.ValidationFailed, "Thuế suất từ 0 đến 100%.");
        if (string.IsNullOrWhiteSpace(input.Description)) throw new DomainException(ErrorCodes.ValidationFailed, "Phải ghi căn cứ (số nghị quyết, kỳ lợi nhuận).");
        return await db.InTransactionAsync(async () =>
        {
            var holders = await db.Shareholders.AsNoTracking().Where(s => s.CompanyId == ctx.CompanyId).ToListAsync();
            var paid = await ContributedAsync(ctx.CompanyId, input.ResolutionDate);
            var basis = holders.Select(h => (h, c: paid.GetValueOrDefault(h.Id))).Where(x => x.c > 0).ToList();
            // Bỏ người đã ngừng theo dõi mà còn vốn góp tại ngày chốt sẽ chia phần của họ cho người khác, nên phải xử lý trước.
            if (basis.FirstOrDefault(x => !x.h.IsActive).h is { } off)
                throw new DomainException(ErrorCodes.ValidationFailed, $"{await db.BusinessPartners.Where(p => p.Id == off.PartnerId).Select(p => p.Code).FirstAsync()} đã ngừng theo dõi nhưng còn vốn thực góp tại ngày {input.ResolutionDate.Vn()}: ghi nhận rút / chuyển vốn, hoặc bật lại theo dõi, rồi lập phương án.");
            var total = basis.Sum(x => x.c);
            if (total <= 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Chưa có vốn thực góp đến ngày {input.ResolutionDate.Vn()}.");
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            var dp = await db.Currencies.Where(c => c.Code == company.FunctionalCurrency).Select(c => c.DecimalPlaces).FirstAsync();
            var shares = basis.Select(x => (x.h, x.c, gross: MoneyMath.Round(input.TotalAmount * x.c / total, dp))).ToList();
            var rest = input.TotalAmount - shares.Sum(x => x.gross);
            var maxIdx = shares.IndexOf(shares.OrderByDescending(x => x.c).ThenBy(x => x.h.Id).First());
            shares[maxIdx] = (shares[maxIdx].h, shares[maxIdx].c, shares[maxIdx].gross + rest);

            var d = new DividendResolution { Id = Ids.New(), CompanyId = ctx.CompanyId, ResolutionDate = input.ResolutionDate, Description = input.Description.Trim(), TotalAmount = input.TotalAmount,
                PitRatePercent = input.PitRatePercent, CreatedBy = ctx.UserId, CreatedAt = clock.UtcNow };
            d.Number = await NextNumberAsync(ctx.CompanyId, input.ResolutionDate);
            foreach (var (h, c, gross) in shares)
            {
                var pit = h.IsIndividual ? MoneyMath.Round(gross * input.PitRatePercent / 100m, dp) : 0m;
                d.Lines.Add(new DividendLine { Id = Ids.New(), ResolutionId = d.Id, ShareholderId = h.Id, CapitalBasis = c, Gross = gross, PitWithheld = pit, Net = gross - pit });
            }
            db.DividendResolutions.Add(d);
            await audit.AppendAsync(ctx.CompanyId, ctx, "equity.dividend_create", "dividend", d.Id.ToString(), new { d.Number, d.TotalAmount, d.PitRatePercent, holders = shares.Count });
            await db.SaveChangesAsync();
            return d;
        });
    }

    public async Task<DividendResolution> DecideDividendAsync(SessionContext ctx, Guid id, bool approve, string? note)
    {
        ctx.Require(Permissions.VoucherApprove);
        if (!approve && string.IsNullOrWhiteSpace(note)) throw new DomainException(ErrorCodes.ReasonRequired, "Từ chối phải ghi lý do.");
        return await db.InTransactionAsync(async () =>
        {
            var d = await LoadAsync(ctx, id);
            if (d.Status != DividendStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phương án {d.Number} không ở trạng thái dự thảo.");
            var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == ctx.CompanyId);
            if (company.RequireDistinctApprover && d.CreatedBy == ctx.UserId) throw new DomainException(ErrorCodes.SodViolation, "Người duyệt phương án chia cổ tức phải khác người lập.");
            if (approve)
            {
                var now = (await ContributedAsync(ctx.CompanyId, d.ResolutionDate)).Where(x => x.Value > 0).ToDictionary();
                var snapshot = await db.DividendLines.AsNoTracking().Where(l => l.ResolutionId == d.Id).Select(l => new { l.ShareholderId, l.CapitalBasis }).ToListAsync();
                if (now.Count != snapshot.Count || snapshot.Any(l => now.GetValueOrDefault(l.ShareholderId) != l.CapitalBasis))
                    throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Vốn thực góp tại ngày {d.ResolutionDate.Vn()} đã thay đổi sau khi lập phương án {d.Number}; hủy dự thảo này và lập lại để xem tỷ lệ mới.");
            }
            d.Status = approve ? DividendStatus.Approved : DividendStatus.Cancelled; d.DecisionNote = note; d.ApprovedBy = ctx.UserId; d.ApprovedAt = clock.UtcNow;
            await audit.AppendAsync(ctx.CompanyId, ctx, approve ? "equity.dividend_approve" : "equity.dividend_reject", "dividend", d.Id.ToString(), new { d.Number, note });
            await db.SaveChangesAsync();
            return d;
        });
    }

    /// <summary>Chứng từ ghi nhận cổ tức phải trả (nháp): Nợ lợi nhuận chưa phân phối = tổng gộp; Có phải trả cổ đông (theo người, số gộp). Thuế TNCN khấu trừ khi chi trả (<see cref="CreatePaymentAsync"/>).</summary>
    public async Task<Voucher> DeclareAsync(SessionContext ctx, Guid id, DateOnly date)
    {
        ctx.Require(Permissions.VoucherCreate); ctx.Require(Permissions.CashDocument);
        return await db.InTransactionAsync(async () =>
        {
            var d = await db.DividendResolutions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Phương án chia cổ tức không tồn tại.");
            var live = await LiveVoucherAsync(d.DeclarationVoucherId);
            if (live is not null) throw new DomainException(ErrorCodes.DuplicateSource, $"Đã có chứng từ ghi nhận {live.Number}.");
            if (d.Status != DividendStatus.Approved && !(d.Status == DividendStatus.Declared && live is null)) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phương án {d.Number} chưa được duyệt.");
            var source = await RoleAccountAsync(ctx, "DIVIDEND_SOURCE", "lợi nhuận chưa phân phối");
            var payable = await RoleAccountAsync(ctx, "DIVIDEND_PAYABLE", "cổ tức phải trả");
            if (!payable.RequiresPartner || payable.OpenItemNature == OpenItemNature.None) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {payable.Code} (cổ tức phải trả) phải theo dõi theo đối tượng và theo từng khoản để bù trừ khi chi.");
            var pitTotal = d.Lines.Sum(l => l.PitWithheld);
            if (await ProfitProblemAsync(db, ctx.CompanyId, source.Id, d.TotalAmount, date, null) is { } problem) throw new DomainException(ErrorCodes.ValidationFailed, problem);
            var partners = await (from l in db.DividendLines join s in db.Shareholders on l.ShareholderId equals s.Id join p in db.BusinessPartners on s.PartnerId equals p.Id
                                  where l.ResolutionId == d.Id select new { l.ShareholderId, PartnerId = p.Id, p.Code }).AsNoTracking().ToDictionaryAsync(x => x.ShareholderId);
            var lines = new List<VoucherLineInput> { new(source.Id, Side.Debit, d.TotalAmount, Description: $"Chia cổ tức, lợi nhuận theo {d.Number}") };
            foreach (var l in d.Lines.Where(x => x.Gross > 0).OrderBy(x => partners[x.ShareholderId].Code, StringComparer.Ordinal))
                lines.Add(new VoucherLineInput(payable.Id, Side.Credit, l.Gross, partners[l.ShareholderId].PartnerId, Description: $"Cổ tức {d.Number} – {partners[l.ShareholderId].Code}"));
            var v = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, date, date, $"Ghi nhận cổ tức, lợi nhuận phải trả {d.Number}: {d.Description}", lines, SourceSystem: Source, SourceId: await SourceKeys.NextAsync(db, ctx.CompanyId, Source, $"dividend:{d.Id}:declare")));
            d.DeclarationVoucherId = v.Id; d.Status = DividendStatus.Declared;
            await audit.AppendAsync(ctx.CompanyId, ctx, "equity.dividend_declare", "dividend", d.Id.ToString(), new { d.Number, d.TotalAmount, pit = pitTotal, voucher = v.Number });
            await db.SaveChangesAsync();
            return v;
        });
    }

    /// <summary>Chứng từ chi cổ tức nháp cho một chủ sở hữu: Nợ phải trả cổ tức (bù trừ khoản đã ghi nhận) / Có tiền số thực nhận / Có thuế TNCN khấu trừ. Phương án đã ghi nhận theo cách cũ (thuế ghi ngay lúc ghi nhận, khoản phải trả bằng số thực nhận) thì chỉ chi số thực nhận. Chỉ sau khi chứng từ ghi nhận đã ghi sổ.</summary>
    public async Task<Voucher> CreatePaymentAsync(SessionContext ctx, Guid id, Guid shareholderId, Guid cashAccountId, DateOnly date)
    {
        ctx.Require(Permissions.VoucherCreate); ctx.Require(Permissions.CashDocument);
        return await db.InTransactionAsync(async () =>
        {
            var d = await db.DividendResolutions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Phương án chia cổ tức không tồn tại.");
            var decl = await LiveVoucherAsync(d.DeclarationVoucherId);
            if (d.Status != DividendStatus.Declared || decl is not { Status: VoucherStatus.Posted }) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chứng từ ghi nhận cổ tức phải trả chưa được ghi sổ.");
            var line = d.Lines.FirstOrDefault(l => l.ShareholderId == shareholderId) ?? throw new DomainException(ErrorCodes.NotFound, "Chủ sở hữu không có trong phương án.");
            if (line.Net <= 0) throw new DomainException(ErrorCodes.InvalidStateTransition, "Không có số thực nhận để chi.");
            var existing = await LiveVoucherAsync(line.PaymentVoucherId);
            if (existing is not null) throw new DomainException(ErrorCodes.DuplicateSource, $"Đã có chứng từ chi {existing.Number}.");
            var cash = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == cashAccountId && a.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản tiền không tồn tại.");
            if (cash.CashKind is not (CashKind.Cash or CashKind.Bank)) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {cash.Code} không phải tài khoản tiền.");
            var payable = await RoleAccountAsync(ctx, "DIVIDEND_PAYABLE", "cổ tức phải trả");
            var partner = await (from s in db.Shareholders join p in db.BusinessPartners on s.PartnerId equals p.Id where s.Id == shareholderId select p).AsNoTracking().FirstAsync();
            var target = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id
                                where e.VoucherId == decl.Id && l.AccountId == payable.Id && l.PartnerId == partner.Id && l.Side == Side.Credit select new { l.Id, l.Amount }).FirstAsync();
            var pit = target.Amount - line.Net;
            var v = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, date, date, $"Chi cổ tức {d.Number} – {partner.Name}",
                [new VoucherLineInput(payable.Id, Side.Debit, target.Amount, partner.Id, Description: $"Chi cổ tức {d.Number}", SettleJournalLineId: target.Id), new VoucherLineInput(cash.Id, Side.Credit, line.Net, Description: $"Chi cổ tức {partner.Code}"),
                 .. pit > 0 ? [new VoucherLineInput((await RoleAccountAsync(ctx, "DIVIDEND_PIT_PAYABLE", "thuế TNCN khấu trừ trên cổ tức")).Id, Side.Credit, pit, Description: $"Thuế TNCN khấu trừ trên cổ tức {d.Number} – {partner.Code}")] : Array.Empty<VoucherLineInput>()],
                SourceSystem: Source, SourceId: await SourceKeys.NextAsync(db, ctx.CompanyId, Source, $"dividend:{d.Id}:pay:{shareholderId}")));
            line.PaymentVoucherId = v.Id;
            await audit.AppendAsync(ctx.CompanyId, ctx, "equity.dividend_pay_voucher", "dividend", d.Id.ToString(), new { d.Number, partner = partner.Code, line.Net, voucher = v.Number });
            await db.SaveChangesAsync();
            return v;
        });
    }

    public async Task CancelDividendAsync(SessionContext ctx, Guid id, string reason)
    {
        ctx.Require(Permissions.CashDocument);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy.");
        await db.InTransactionAsync(async () =>
        {
            var d = await db.DividendResolutions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Phương án chia cổ tức không tồn tại.");
            if (d.Status is DividendStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, "Phương án đã hủy.");
            if (await LiveVoucherAsync(d.DeclarationVoucherId) is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, "Đã có chứng từ ghi nhận cổ tức; hủy hoặc đảo chứng từ đó trước.");
            d.Status = DividendStatus.Cancelled; d.DecisionNote = reason;
            await audit.AppendAsync(ctx.CompanyId, ctx, "equity.dividend_cancel", "dividend", d.Id.ToString(), new { d.Number, reason });
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<DividendRow>> DividendsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var list = await db.DividendResolutions.AsNoTracking().Include(x => x.Lines).Where(x => x.CompanyId == ctx.CompanyId).ToListAsync();
        var vids = list.Where(x => x.DeclarationVoucherId != null).Select(x => x.DeclarationVoucherId!.Value).ToList();
        var vs = await db.Vouchers.AsNoTracking().Where(v => vids.Contains(v.Id)).Select(v => new { v.Id, v.Number, v.Status }).ToDictionaryAsync(v => v.Id);
        return list.Select(d =>
        {
            var v = d.DeclarationVoucherId is { } id && vs.TryGetValue(id, out var x) && x.Status is not (VoucherStatus.Cancelled or VoucherStatus.Reversed) ? x : null;
            var status = d.Status == DividendStatus.Declared && v is null ? DividendStatus.Approved : d.Status;
            return new DividendRow(d.Id, d.Number, d.ResolutionDate, d.Description, d.TotalAmount, d.PitRatePercent, status, v?.Number, v is { Status: not VoucherStatus.Posted }, d.Lines.Sum(l => l.PitWithheld), d.Lines.Sum(l => l.Net));
        }).OrderByDescending(r => r.ResolutionDate).ThenByDescending(r => r.Number, StringComparer.Ordinal).ToList();
    }

    public async Task<DividendView> DividendAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.ReportView);
        var row = (await DividendsAsync(ctx)).FirstOrDefault(r => r.Id == id) ?? throw new DomainException(ErrorCodes.NotFound, "Phương án chia cổ tức không tồn tại.");
        var d = await db.DividendResolutions.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.Id == id);
        var holders = await (from s in db.Shareholders join p in db.BusinessPartners on s.PartnerId equals p.Id where s.CompanyId == ctx.CompanyId select new { s.Id, p.Code, p.Name, s.IsIndividual }).AsNoTracking().ToDictionaryAsync(x => x.Id);
        var pids = d.Lines.Where(l => l.PaymentVoucherId != null).Select(l => l.PaymentVoucherId!.Value).ToList();
        var pv = await db.Vouchers.AsNoTracking().Where(v => pids.Contains(v.Id)).Select(v => new { v.Id, v.Number, v.Status }).ToDictionaryAsync(v => v.Id);
        var basis = d.Lines.Sum(l => l.CapitalBasis);
        var lines = d.Lines.OrderByDescending(l => l.CapitalBasis).Select(l =>
        {
            var h = holders[l.ShareholderId];
            var v = l.PaymentVoucherId is { } vid && pv.TryGetValue(vid, out var x) && x.Status is not (VoucherStatus.Cancelled or VoucherStatus.Reversed) ? x : null;
            return new DividendLineView(l.ShareholderId, h.Code, h.Name, h.IsIndividual, l.CapitalBasis, basis > 0 ? MoneyMath.Round(l.CapitalBasis / basis * 100, 4) : null, l.Gross, l.PitWithheld, l.Net, v?.Number, v is { Status: not VoucherStatus.Posted }, v is { Status: VoucherStatus.Posted });
        }).ToList();
        return new DividendView(row, d.DecisionNote, lines);
    }

    private async Task<Voucher?> LiveVoucherAsync(Guid? id)
    {
        if (id is null) return null;
        var v = await db.Vouchers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return v is null || v.Status is VoucherStatus.Cancelled or VoucherStatus.Reversed ? null : v;
    }

    private async Task<DividendResolution> LoadAsync(SessionContext ctx, Guid id)
        => await db.DividendResolutions.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Phương án chia cổ tức không tồn tại.");

    private async Task<Account> RoleAccountAsync(SessionContext ctx, string role, string what)
    {
        var m = await db.AccountRoleMappings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == ctx.CompanyId && x.RoleCode == role)
                ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {role} ({what}).");
        return await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == m.AccountId);
    }

    private Task<string> NextNumberAsync(Guid companyId, DateOnly date) => Numbering.NextAsync(db, companyId, date, "CTC");
}
