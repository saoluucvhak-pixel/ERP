using Hak.Application.Accounting;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Rules;

/// <summary>Chứng từ chưa ghi sổ (phiếu thu/chi hoặc lệnh thanh toán) đã nhắm tới một khoản mở: không trừ số còn lại, chỉ để người lập mở tiếp thay vì lập trùng.</summary>
public sealed record PendingSettlement(Guid JournalLineId, string Type, Guid Id, string Number, decimal Amount);
public sealed record OtherAccountOpen(Guid AccountId, string AccountCode, decimal Open);

/// <summary>Khoản công nợ một phiếu thu/chi thanh toán được: đúng tài khoản mà quy tắc định khoản sẽ ghi. <see cref="OtherAccounts"/> cho biết đối tượng còn nợ ở tài khoản khác (không thanh toán được bằng nghiệp vụ này).</summary>
public sealed record DocumentOpenItems(Guid? AccountId, string? AccountCode, IReadOnlyList<OpenItem> Items, IReadOnlyList<OtherAccountOpen> OtherAccounts, IReadOnlyList<PendingSettlement> Pending);

/// <summary>
/// Cash and bank documents (master prompt §10–11): phiếu thu (CR), phiếu chi (CP), báo Có (BR), báo Nợ (BP).
/// The document is turned into voucher lines by the active posting rule, then follows the normal
/// Draft → Submitted → Approved → Posted workflow of the Accounting Engine.
/// </summary>
public sealed class BusinessDocumentService(HakDbContext db, AccountingEngine engine, PostingRuleService rules, SettlementService settlement)
{
    public async Task<Voucher> CreateAsync(SessionContext ctx, BusinessDocument doc)
    {
        var (input, meta) = await PrepareAsync(ctx, doc);
        return await engine.CreateDraftCoreAsync(ctx, input, null, meta);
    }

    /// <summary>Chứng từ nháp của lệnh chi ngoại tệ: các dòng tính sẵn theo tỷ giá, không qua quy tắc định khoản (quy tắc chỉ mang một số tiền).</summary>
    internal Task<Voucher> CreateLinesAsync(SessionContext ctx, VoucherInput input) => engine.CreateDraftCoreAsync(ctx, input, null, null);

    public async Task<Voucher> UpdateAsync(SessionContext ctx, Guid voucherId, long expectedRowVersion, BusinessDocument doc)
    {
        var (input, meta) = await PrepareAsync(ctx, doc);
        return await engine.UpdateDraftCoreAsync(ctx, voucherId, expectedRowVersion, input, meta);
    }

    /// <summary>Phiếu đã có giống phiếu sắp lưu, xét trên bút toán mà quy tắc định khoản sẽ sinh ra. Chỉ để nhắc, không ghi gì.</summary>
    public async Task<List<VoucherSuspect>> SuspectsAsync(SessionContext ctx, BusinessDocument doc, Guid? excludeId = null) => await VoucherSuspects.FindAsync(db, ctx, (await PrepareAsync(ctx, doc)).Item1, excludeId);

    /// <summary>
    /// Khoản mở để chọn khi lập phiếu. Số còn lại là số nhỏ hơn giữa số mở tại ngày phiếu và số mở hiện tại: phiếu lập lùi ngày không được dùng phần đã thu/chi sau đó
    /// (cùng cách tính với bước kiểm tra khi ghi sổ). Khoản ngoại tệ đi theo màn Ngoại tệ nên không có ở đây.
    /// </summary>
    public async Task<DocumentOpenItems> OpenItemsAsync(SessionContext ctx, string documentType, string businessEvent, Guid partnerId, DateOnly date)
    {
        ctx.Require(Permissions.ReportView);
        var rule = await rules.ResolveAsync(ctx.CompanyId, documentType, businessEvent, date);
        var line = PostingRuleService.ParseDefinition(rule.DefinitionJson).Lines.FirstOrDefault(l => l.Settle == "LINE:SETTLE" && l.Partner == "DOC:PARTNER");
        if (line is null) return new DocumentOpenItems(null, null, [], [], []);
        var accountId = await rules.RoleAccountAsync(ctx.CompanyId, line.Account);
        var side = line.Side == "D" ? Side.Credit : Side.Debit;
        async Task<List<OpenItem>> OnAsync(Guid acc)
        {
            var now = (await settlement.OpenItemsAsync(ctx, acc, partnerId, DateOnly.MaxValue)).ToDictionary(i => i.JournalLineId, i => i.Open);
            return (await settlement.OpenItemsAsync(ctx, acc, partnerId, date)).Where(i => i.Side == side && i.ForeignCurrency is null)
                .Select(i => i with { Open = Math.Min(i.Open, now.GetValueOrDefault(i.JournalLineId)) }).Where(i => i.Open > 0).ToList();
        }
        var account = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == accountId);
        var others = new List<OtherAccountOpen>();
        foreach (var other in await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.IsPostable && a.Id != accountId && a.OpenItemNature == account.OpenItemNature
                                                                          && account.OpenItemNature != OpenItemNature.None && db.JournalLines.Any(j => j.AccountId == a.Id && j.PartnerId == partnerId)).OrderBy(a => a.Code).ToListAsync())
        {
            var open = (await OnAsync(other.Id)).Sum(i => i.Open);
            if (open != 0) others.Add(new OtherAccountOpen(other.Id, other.Code, open));
        }
        var items = await OnAsync(accountId);
        var ids = items.Select(i => i.JournalLineId).ToList();
        var pending = (await (from l in db.VoucherLines.AsNoTracking() join v in db.Vouchers on l.VoucherId equals v.Id
                              where v.CompanyId == ctx.CompanyId && l.SettleJournalLineId != null && ids.Contains(l.SettleJournalLineId.Value)
                                    && (v.Status == VoucherStatus.Draft || v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved)
                              select new { Line = l.SettleJournalLineId!.Value, v.Id, v.Number, l.Amount }).ToListAsync())
            .Select(x => new PendingSettlement(x.Line, "voucher", x.Id, x.Number, x.Amount)).ToList();
        pending.AddRange((await db.PaymentOrders.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.SettleJournalLineId != null && ids.Contains(p.SettleJournalLineId.Value)
                              && p.VoucherId == null && p.Status != Domain.Banking.PaymentOrderStatus.Cancelled).ToListAsync())
            .Select(p => new PendingSettlement(p.SettleJournalLineId!.Value, "paymentOrder", p.Id, p.Number, p.Amount)));
        return new DocumentOpenItems(accountId, account.Code, items, others, pending);
    }

    private async Task<(VoucherInput, DocumentMeta)> PrepareAsync(SessionContext ctx, BusinessDocument doc)
    {
        var (permission, kind) = doc.DocumentType switch
        {
            VoucherTypes.CashReceipt or VoucherTypes.CashPayment => (Permissions.CashDocument, CashKind.Cash),
            VoucherTypes.BankReceipt or VoucherTypes.BankPayment => (Permissions.BankDocument, CashKind.Bank),
            _ => throw new DomainException(ErrorCodes.ValidationFailed, $"Loại chứng từ {doc.DocumentType} không phải chứng từ thu/chi."),
        };
        ctx.Require(permission);
        if (doc.Lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Chứng từ chưa có dòng chi tiết.");
        if (string.IsNullOrWhiteSpace(doc.BusinessEvent)) throw new DomainException(ErrorCodes.ValidationFailed, "Phải chọn nghiệp vụ.");

        if (doc.MainAccountId is { } mainId)
        {
            var main = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == mainId && a.CompanyId == ctx.CompanyId)
                       ?? throw new DomainException(ErrorCodes.AccountWrongCompany, "Quỹ/tài khoản ngân hàng không thuộc công ty.");
            if (main.CashKind != kind)
                throw new DomainException(ErrorCodes.ValidationFailed,
                    $"Tài khoản {main.Code} không phải {(kind == CashKind.Cash ? "quỹ tiền mặt" : "tài khoản tiền gửi ngân hàng")}.");
        }
        // ACC-09: đối tượng ở đầu chứng từ được lưu lên chứng từ (in phiếu, sổ theo đối tượng) dù quy tắc có đưa xuống dòng hay không,
        // nên phải thuộc công ty — trước đây chỉ dòng chi tiết được kiểm.
        if (doc.PartnerId is { } partnerId && !await db.BusinessPartners.AsNoTracking().AnyAsync(p => p.Id == partnerId && p.CompanyId == ctx.CompanyId))
            throw new DomainException(ErrorCodes.PartnerWrongCompany, "Đối tượng không tồn tại hoặc không thuộc công ty.");

        var rule = await rules.ResolveAsync(ctx.CompanyId, doc.DocumentType, doc.BusinessEvent, doc.PostingDate);
        var lines = await rules.EvaluateAsync(rule, doc);
        var input = new VoucherInput(doc.DocumentType, doc.VoucherDate, doc.PostingDate, doc.Description, lines,
            SourceSystem: doc.SourceSystem, SourceId: doc.SourceId, AttachedCount: doc.AttachedCount);
        return (input, new DocumentMeta(doc.BusinessEvent, rule.Id, rule.Version, doc.MainAccountId, doc.PartnerId,
            string.IsNullOrWhiteSpace(doc.CounterpartyName) ? null : doc.CounterpartyName.Trim(), string.IsNullOrWhiteSpace(doc.CounterpartyUnit) ? null : doc.CounterpartyUnit.Trim()));
    }
}
