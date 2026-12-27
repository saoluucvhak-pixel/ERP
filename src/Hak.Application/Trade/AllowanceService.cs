using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Application.Settlement;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Trade;

/// <summary>Quá hạn từ <paramref name="FromMonths"/> tháng tròn trở lên thì trích <paramref name="Percent"/> % số còn nợ, đến khi gặp bậc kế tiếp.</summary>
public sealed record AllowanceBracket(int FromMonths, decimal Percent);
public sealed record AllowancePolicyInput(DateOnly EffectiveFrom, IReadOnlyList<AllowanceBracket> Brackets, string Basis);
public sealed record AllowancePolicyRow(Guid Id, DateOnly EffectiveFrom, IReadOnlyList<AllowanceBracket> Brackets, string Basis, DateTime CreatedAt, bool Superseded);

/// <summary>Tỷ lệ riêng cho một khoản nợ (khách phá sản, bỏ trốn, mất khả năng thanh toán; hoặc có bảo đảm nên trích thấp hơn), bắt buộc có lý do.</summary>
public sealed record AllowanceOverride(Guid JournalLineId, decimal Percent, string Reason);
public sealed record NetRealizableInput(Guid ItemId, decimal UnitValue, string Evidence);
public sealed record AllowanceInput(AllowanceKind Kind, DateOnly AsOf, IReadOnlyList<Guid>? AccountIds = null, IReadOnlyList<AllowanceOverride>? Overrides = null,
    IReadOnlyList<NetRealizableInput>? NetRealizable = null, Guid? ExpenseAccountId = null, string? Note = null, string? Fingerprint = null);

public sealed record AllowancePreviewLine(int LineNo, Guid? JournalLineId, string? VoucherNumber, DateOnly? DueDate, Guid? PartnerId, string? PartnerCode, string? PartnerName,
    Guid? ItemId, string? ItemCode, string? ItemName, string? Unit, decimal? Quantity, decimal Amount, int? OverdueMonths, decimal? Percent, decimal? NetRealizable, decimal Required, decimal PreviousRequired, string? Evidence);
/// <param name="Problems">Điều phải xử lý trước khi lập chứng từ; còn mục nào thì không lập được.</param>
/// <param name="Notes">Điều cần biết, không chặn.</param>
public sealed record AllowancePreview(AllowanceKind Kind, DateOnly AsOf, Guid ProvisionAccountId, string ProvisionAccountCode, Guid ExpenseAccountId, string ExpenseAccountCode,
    decimal Required, decimal Existing, decimal Difference, IReadOnlyList<AllowancePreviewLine> Lines, IReadOnlyList<string> Problems, IReadOnlyList<string> Notes, string Fingerprint);
public sealed record AllowanceRunRow(Guid Id, string Number, AllowanceKind Kind, DateOnly AsOf, decimal Required, decimal Existing, decimal Difference, Guid VoucherId, string VoucherNumber, string VoucherStatus, string? Note);
public sealed record AllowanceRunView(AllowanceRunRow Row, string ProvisionAccountCode, string ExpenseAccountCode, IReadOnlyList<AllowancePreviewLine> Lines);

/// <summary>
/// Dự phòng nợ phải thu khó đòi và dự phòng giảm giá hàng tồn kho. Mỗi lần xác định số dự phòng CẦN CÓ tại một ngày, so với số dư đang có của tài khoản dự phòng rồi lập
/// chứng từ nháp cho phần chênh lệch (trích thêm hoặc hoàn nhập). Bậc trích do kế toán khai, giá trị thuần của hàng do kế toán nhập kèm chứng cứ: phần mềm không tự đặt số nào.
/// </summary>
public sealed class AllowanceService(HakDbContext db, AccountingEngine engine, StockService stock, AuditService audit, IClock clock)
{
    public const string Source = "HAK.ALLOWANCE";

    // ------------------------------------------------------------------ bậc trích

    public async Task<IReadOnlyList<AllowancePolicyRow>> PoliciesAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var list = await db.AllowancePolicies.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.CreatedAt).ToListAsync();
        return list.Select((p, i) => new AllowancePolicyRow(p.Id, p.EffectiveFrom, Brackets(p), p.Basis, p.CreatedAt, i > 0 && list[i - 1].EffectiveFrom == p.EffectiveFrom)).ToList();
    }

    public async Task<AllowancePolicy> AddPolicyAsync(SessionContext ctx, AllowancePolicyInput input)
    {
        ctx.RequireAny(Permissions.ConfigManage, Permissions.SettlementManage);
        if (input.Brackets.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Khai ít nhất một bậc trích.");
        if (input.Brackets.Any(b => b.FromMonths < 0 || b.Percent is <= 0 or > 100)) throw new DomainException(ErrorCodes.ValidationFailed, "Số tháng quá hạn không âm, tỷ lệ trích lớn hơn 0 và không quá 100%.");
        if (string.IsNullOrWhiteSpace(input.Basis)) throw new DomainException(ErrorCodes.ValidationFailed, "Phải ghi căn cứ của bậc trích (thông tư, quy chế công ty).");
        var sorted = input.Brackets.OrderBy(b => b.FromMonths).ToList();
        for (var i = 1; i < sorted.Count; i++)
            if (sorted[i].FromMonths == sorted[i - 1].FromMonths || sorted[i].Percent < sorted[i - 1].Percent)
                throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi mốc quá hạn khai một lần, và quá hạn lâu hơn không được trích tỷ lệ thấp hơn.");
        return await db.InTransactionAsync(async () =>
        {
            var p = new AllowancePolicy { Id = Ids.New(), CompanyId = ctx.CompanyId, EffectiveFrom = input.EffectiveFrom, BracketsJson = JsonSerializer.Serialize(sorted), Basis = input.Basis.Trim(), CreatedBy = ctx.UserId, CreatedAt = clock.UtcNow };
            db.AllowancePolicies.Add(p);
            await audit.AppendAsync(ctx.CompanyId, ctx, "allowance.policy", "allowance_policy", p.Id.ToString(), new { p.EffectiveFrom, brackets = sorted, p.Basis });
            await db.SaveChangesAsync();
            return p;
        });
    }

    private static List<AllowanceBracket> Brackets(AllowancePolicy p) => JsonSerializer.Deserialize<List<AllowanceBracket>>(p.BracketsJson) ?? [];

    // ------------------------------------------------------------------ xem trước, lập chứng từ

    public async Task<AllowancePreview> PreviewAsync(SessionContext ctx, AllowanceInput input)
    {
        ctx.Require(Permissions.ReportView);
        var receivable = input.Kind == AllowanceKind.Receivable;
        var provision = receivable ? await RoleAsync(ctx, "BAD_DEBT_PROVISION", "dự phòng phải thu khó đòi") : await RoleAsync(ctx, "INVENTORY_PROVISION", "dự phòng giảm giá hàng tồn kho");
        var expense = input.ExpenseAccountId is { } id
            ? await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id && a.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản chi phí không tồn tại.")
            : receivable ? await RoleAsync(ctx, "BAD_DEBT_EXPENSE", "chi phí nợ phải thu khó đòi")
            : await FindRoleAsync(ctx, "INVENTORY_PROVISION_EXPENSE") ?? await RoleAsync(ctx, "COGS", "giá vốn hàng bán");
        if (provision.Id == expense.Id) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {provision.Code} vừa là dự phòng vừa là chi phí: chọn hai tài khoản khác nhau.");
        if (await db.AccountRoleMappings.AnyAsync(m => m.CompanyId == ctx.CompanyId && m.AccountId == provision.Id && m.RoleCode == (receivable ? "INVENTORY_PROVISION" : "BAD_DEBT_PROVISION")))
            throw new DomainException(ErrorCodes.ValidationFailed, $"TK {provision.Code} đang dùng chung cho dự phòng nợ phải thu và dự phòng hàng tồn kho nên không tách được số đang có. Khai hai tài khoản riêng ở Thiết lập, tab Vai trò tài khoản.");

        List<string> problems = [], notes = [];
        var runs = await (from r in db.AllowanceRuns.AsNoTracking() join v in db.Vouchers.AsNoTracking() on r.VoucherId equals v.Id
                          where r.CompanyId == ctx.CompanyId && r.Kind == input.Kind && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed
                          orderby r.AsOf descending, r.CreatedAt descending select new { r.Id, r.Number, r.AsOf, v.Status, Voucher = v.Number }).ToListAsync();
        if (runs.FirstOrDefault(r => r.Status != VoucherStatus.Posted) is { } waiting) problems.Add($"Lần trích {waiting.Number} còn chứng từ {waiting.Voucher} chưa ghi sổ: ghi sổ hoặc hủy chứng từ đó trước.");
        if (runs.FirstOrDefault(r => r.Status == VoucherStatus.Posted && r.AsOf > input.AsOf) is { } later) problems.Add($"Đã có lần trích {later.Number} tại ngày {later.AsOf.Vn()}, sau ngày {input.AsOf.Vn()}: chọn ngày từ {later.AsOf.Vn()} trở đi, hoặc đảo chứng từ {later.Voucher} trước.");
        var previous = runs.FirstOrDefault(r => r.Status == VoucherStatus.Posted) is { } last
            ? await db.AllowanceLines.AsNoTracking().Where(l => l.RunId == last.Id).ToListAsync() : [];

        var dp = await new SettlementService(db, audit, clock).FunctionalDecimalsAsync(ctx.CompanyId);
        var lines = receivable ? await ReceivableLinesAsync(ctx, input, previous, dp, problems, notes) : await InventoryLinesAsync(ctx, input, previous, dp, problems, notes);
        var required = lines.Sum(l => l.Required);
        var existing = await BalanceAsync(db, ctx.CompanyId, provision.Id, input.AsOf, null);
        if (existing < 0) problems.Add($"TK dự phòng {provision.Code} đang dư Nợ {(-existing).Vn()} đến ngày {input.AsOf.Vn()}: kiểm tra lại các chứng từ xóa nợ, sử dụng dự phòng.");
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            input.Kind, input.AsOf, provision = provision.Id, expense = expense.Id, existing, lines = lines.Select(l => new { l.JournalLineId, l.ItemId, l.Quantity, l.Amount, l.Percent, l.NetRealizable, l.Required, l.Evidence }),
        })));
        return new AllowancePreview(input.Kind, input.AsOf, provision.Id, provision.Code, expense.Id, expense.Code, required, existing, required - existing, lines, problems, notes, fingerprint);
    }

    public async Task<Voucher> CreateVoucherAsync(SessionContext ctx, AllowanceInput input)
    {
        ctx.Require(Permissions.VoucherCreate);
        ctx.Require(input.Kind == AllowanceKind.Receivable ? Permissions.SettlementManage : Permissions.StockDocument);
        return await db.InTransactionAsync(async () =>
        {
            var p = await PreviewAsync(ctx, input);
            if (input.Fingerprint is not null && input.Fingerprint != p.Fingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Công nợ, tồn kho hoặc số dư dự phòng đã đổi so với lúc xem. Xem trước lại rồi mới lập chứng từ.");
            if (p.Problems.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, string.Join(" ", p.Problems));
            if (p.Difference == 0) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Dự phòng cần có {p.Required.Vn()} bằng số đang có trên sổ: không phải lập chứng từ.");
            var up = p.Difference > 0; var amount = Math.Abs(p.Difference);
            var what = input.Kind == AllowanceKind.Receivable ? "dự phòng nợ phải thu khó đòi" : "dự phòng giảm giá hàng tồn kho";
            var text = $"{(up ? "Trích" : "Hoàn nhập")} {what} tại ngày {input.AsOf.Vn()}";
            var id = Ids.New();
            var number = await Numbering.NextAsync(db, ctx.CompanyId, input.AsOf, "TLDP");
            var v = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, input.AsOf, input.AsOf, $"{text} ({number}): cần có {p.Required.Vn()}, đang có {p.Existing.Vn()}",
                up ? [new(p.ExpenseAccountId, Side.Debit, amount, Description: text), new(p.ProvisionAccountId, Side.Credit, amount, Description: text)]
                   : [new(p.ProvisionAccountId, Side.Debit, amount, Description: text), new(p.ExpenseAccountId, Side.Credit, amount, Description: text)],
                SourceSystem: Source, SourceId: id.ToString()));
            db.AllowanceRuns.Add(new AllowanceRun
            {
                Id = id, CompanyId = ctx.CompanyId, Number = number, Kind = input.Kind, AsOf = input.AsOf, Required = p.Required, Existing = p.Existing, ProvisionAccountId = p.ProvisionAccountId, ExpenseAccountId = p.ExpenseAccountId,
                VoucherId = v.Id, Fingerprint = p.Fingerprint, Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(), CreatedBy = ctx.UserId, CreatedAt = clock.UtcNow,
            });
            // Dòng nợ chưa quá hạn, hàng chưa nhập giá trị thuần không thuộc căn cứ trích nên không lưu.
            db.AllowanceLines.AddRange(p.Lines.Where(l => l.Percent is not null || l.NetRealizable is not null).Select((l, i) => new AllowanceLine
            {
                Id = Ids.New(), RunId = id, CompanyId = ctx.CompanyId, LineNo = i + 1, JournalLineId = l.JournalLineId, PartnerId = l.PartnerId, ItemId = l.ItemId, Quantity = l.Quantity, Amount = l.Amount,
                OverdueMonths = l.OverdueMonths, Percent = l.Percent, NetRealizable = l.NetRealizable, Required = l.Required, Evidence = l.Evidence,
            }));
            await audit.AppendAsync(ctx.CompanyId, ctx, "allowance.voucher", "allowance_run", id.ToString(), new { number, input.Kind, input.AsOf, p.Required, p.Existing, voucher = v.Number });
            await db.SaveChangesAsync();
            return v;
        });
    }

    private async Task<List<AllowancePreviewLine>> ReceivableLinesAsync(SessionContext ctx, AllowanceInput input, IReadOnlyList<AllowanceLine> previous, int dp, List<string> problems, List<string> notes)
    {
        var policy = await db.AllowancePolicies.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId && p.EffectiveFrom <= input.AsOf).OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.CreatedAt).FirstOrDefaultAsync();
        if (policy is null) problems.Add($"Chưa khai bậc trích dự phòng áp dụng đến ngày {input.AsOf.Vn()}. Khai ở tab Bậc trích.");
        var brackets = policy is null ? [] : Brackets(policy);
        var overrides = (input.Overrides ?? []).ToList();
        if (overrides.GroupBy(o => o.JournalLineId).Any(g => g.Count() > 1)) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi khoản nợ chỉ khai một tỷ lệ riêng.");
        if (overrides.Any(o => o.Percent is < 0 or > 100)) throw new DomainException(ErrorCodes.ValidationFailed, "Tỷ lệ trích riêng từ 0 đến 100%.");
        if (overrides.Any(o => string.IsNullOrWhiteSpace(o.Reason))) throw new DomainException(ErrorCodes.ReasonRequired, "Tỷ lệ trích khác bậc phải ghi lý do.");

        var accountIds = input.AccountIds is { Count: > 0 } chosen ? chosen.Distinct().ToList() : [(await RoleAsync(ctx, "AR_TRADE", "phải thu khách hàng")).Id];
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && accountIds.Contains(a.Id)).ToListAsync();
        if (accounts.Count != accountIds.Count) throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản phải thu không tồn tại.");
        if (accounts.FirstOrDefault(a => a.OpenItemNature != OpenItemNature.Receivable) is { } wrong) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {wrong.Code} không theo dõi công nợ phải thu theo từng khoản.");
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id);
        var settlement = new SettlementService(db, audit, clock);
        var lines = new List<AllowancePreviewLine>();
        decimal noDue = 0;
        foreach (var account in accounts.OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            var open = await settlement.OpenItemsAsync(ctx, account.Id, null, input.AsOf);
            var prepaid = open.Where(o => o.Side == Side.Credit && o.Open > 0).Select(o => o.PartnerId).ToHashSet();
            if (prepaid.Count > 0) notes.Add($"TK {account.Code}: {string.Join(", ", prepaid.Select(p => partners[p].Code).Order(StringComparer.Ordinal).Take(10))} còn khoản trả trước, trả lại chưa bù trừ. Bù trừ công nợ trước nếu các khoản này thuộc hóa đơn quá hạn.");
            foreach (var o in open.Where(o => o.Side == Side.Debit && o.Open > 0).OrderBy(o => partners[o.PartnerId].Code, StringComparer.Ordinal).ThenBy(o => o.DueDate))
            {
                var special = overrides.FirstOrDefault(x => x.JournalLineId == o.JournalLineId);
                int? months = o.NoDueDate ? null : OverdueMonths(o.DueDate, input.AsOf);
                if (months is null && special is null) noDue += o.Open;
                var percent = special?.Percent ?? (months is { } m && o.DueDate < input.AsOf ? brackets.LastOrDefault(b => b.FromMonths <= m)?.Percent : null);
                var p = partners[o.PartnerId];
                // Đánh giá lại tỷ giá chuyển khoản nợ sang bút toán mới: vẫn nêu số chứng từ gốc.
                lines.Add(new AllowancePreviewLine(lines.Count + 1, o.JournalLineId, o.OriginVoucherNumber ?? o.VoucherNumber, o.NoDueDate ? null : o.DueDate, p.Id, p.Code, p.Name, null, null, null, null, null, o.Open, months, percent, null,
                    MoneyMath.Round(o.Open * (percent ?? 0) / 100m, dp), previous.FirstOrDefault(x => x.JournalLineId == o.JournalLineId)?.Required ?? 0, special?.Reason.Trim()));
            }
        }
        if (overrides.FirstOrDefault(o => lines.All(l => l.JournalLineId != o.JournalLineId)) is not null) problems.Add("Có tỷ lệ riêng khai cho khoản nợ không còn mở tại ngày này. Xem trước lại và khai lại.");
        if (noDue > 0) notes.Add($"{noDue.Vn()} chưa có hạn thanh toán nên không tính theo bậc; khoản nào khó đòi thì khai tỷ lệ riêng kèm lý do.");
        return lines;
    }

    /// <summary>Số tháng tròn đã quá hạn: hạn 31/8 thì đến 28/2 (tháng không có ngày 31) là đủ 6 tháng.</summary>
    public static int OverdueMonths(DateOnly due, DateOnly asOf)
    {
        if (asOf <= due) return 0;
        var months = (asOf.Year - due.Year) * 12 + asOf.Month - due.Month;
        return due.AddMonths(months) > asOf ? months - 1 : months;
    }

    private async Task<List<AllowancePreviewLine>> InventoryLinesAsync(SessionContext ctx, AllowanceInput input, IReadOnlyList<AllowanceLine> previous, int dp, List<string> problems, List<string> notes)
    {
        var entered = (input.NetRealizable ?? []).ToList();
        if (entered.GroupBy(n => n.ItemId).Any(g => g.Count() > 1)) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi mặt hàng nhập một giá trị thuần.");
        if (entered.Any(n => n.UnitValue < 0)) throw new DomainException(ErrorCodes.ValidationFailed, "Giá trị thuần có thể thực hiện được không âm.");
        if (entered.Any(n => string.IsNullOrWhiteSpace(n.Evidence))) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi giá trị thuần phải ghi chứng cứ (báo giá, hợp đồng bán, giá thị trường ngày nào).");
        var lines = new List<AllowancePreviewLine>();
        foreach (var g in (await stock.SummaryAsync(ctx, input.AsOf, input.AsOf)).GroupBy(r => r.ItemId).OrderBy(g => g.First().ItemCode, StringComparer.Ordinal))
        {
            var first = g.First(); var quantity = g.Sum(r => r.ClosingQty); var cost = g.Sum(r => r.ClosingValue);
            if (quantity <= 0) continue;
            var nrv = entered.FirstOrDefault(n => n.ItemId == g.Key);
            var before = previous.FirstOrDefault(l => l.ItemId == g.Key)?.Required ?? 0;
            if (nrv is not null && g.Sum(r => r.PendingOutQty) > 0) problems.Add($"{first.ItemCode}: còn phiếu xuất chưa tính giá đến ngày {input.AsOf.Vn()} nên chưa biết giá gốc. Chạy tính giá cuối tháng trước.");
            if (nrv is null && before > 0) problems.Add($"{first.ItemCode}: lần trước đã trích {before.Vn()}, nay chưa nhập giá trị thuần. Nhập lại để biết giữ hay hoàn nhập.");
            decimal? net = nrv is null ? null : MoneyMath.Round(nrv.UnitValue * quantity, dp);
            lines.Add(new AllowancePreviewLine(lines.Count + 1, null, null, null, null, null, null, g.Key, first.ItemCode, first.ItemName, first.Unit, quantity, cost, null, null, net,
                net is null ? 0 : Math.Max(cost - net.Value, 0), before, nrv?.Evidence.Trim()));
        }
        if (entered.FirstOrDefault(n => lines.All(l => l.ItemId != n.ItemId)) is { } gone)
            problems.Add($"{await db.Items.Where(i => i.Id == gone.ItemId).Select(i => i.Code).FirstOrDefaultAsync() ?? "Mặt hàng"} không còn tồn kho đến ngày {input.AsOf.Vn()}.");
        notes.Add("Chỉ tính hàng trong kho của công ty; hàng đang gửi đại lý và chi phí dở dang không nằm trong bảng này.");
        return lines;
    }

    // ------------------------------------------------------------------ lịch sử

    public async Task<IReadOnlyList<AllowanceRunRow>> RunsAsync(SessionContext ctx, AllowanceKind? kind = null)
    {
        ctx.Require(Permissions.ReportView);
        var rows = await (from r in db.AllowanceRuns.AsNoTracking() join v in db.Vouchers.AsNoTracking() on r.VoucherId equals v.Id
                          where r.CompanyId == ctx.CompanyId && (kind == null || r.Kind == kind) select new { r, v.Number, v.Status }).ToListAsync();
        return rows.OrderByDescending(x => x.r.AsOf).ThenByDescending(x => x.r.CreatedAt).Select(x => new AllowanceRunRow(x.r.Id, x.r.Number, x.r.Kind, x.r.AsOf, x.r.Required, x.r.Existing, x.r.Required - x.r.Existing, x.r.VoucherId, x.Number, x.Status.ToString(), x.r.Note)).ToList();
    }

    public async Task<AllowanceRunView> RunAsync(SessionContext ctx, Guid id)
    {
        var row = (await RunsAsync(ctx)).FirstOrDefault(r => r.Id == id) ?? throw new DomainException(ErrorCodes.NotFound, "Lần trích dự phòng không tồn tại.");
        var run = await db.AllowanceRuns.AsNoTracking().FirstAsync(r => r.Id == id);
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, run.AsOf);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id);
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == ctx.CompanyId).ToDictionaryAsync(i => i.Id);
        var lines = await db.AllowanceLines.AsNoTracking().Where(l => l.RunId == id).OrderBy(l => l.LineNo).ToListAsync();
        var lineIds = lines.Where(l => l.JournalLineId != null).Select(l => l.JournalLineId!.Value).ToList();
        var docs = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id where lineIds.Contains(l.Id) select new { l.Id, e.VoucherNumber, l.DueDate }).ToDictionaryAsync(x => x.Id);
        return new AllowanceRunView(row, labels[run.ProvisionAccountId].Code, labels[run.ExpenseAccountId].Code, lines.Select(l =>
        {
            var p = l.PartnerId is { } pid ? partners.GetValueOrDefault(pid) : null; var i = l.ItemId is { } iid ? items.GetValueOrDefault(iid) : null; var d = l.JournalLineId is { } jid ? docs.GetValueOrDefault(jid) : null;
            return new AllowancePreviewLine(l.LineNo, l.JournalLineId, d?.VoucherNumber, d?.DueDate, l.PartnerId, p?.Code, p?.Name, l.ItemId, i?.Code, i?.Name, i?.Unit, l.Quantity, l.Amount, l.OverdueMonths, l.Percent, l.NetRealizable, l.Required, 0, l.Evidence);
        }).ToList());
    }

    /// <summary>Số dự phòng đang có phải còn đúng như lúc lập: có bút toán khác vào tài khoản dự phòng sau khi lập nháp thì chênh lệch đã sai.</summary>
    internal static async Task CheckVoucherAsync(HakDbContext db, Voucher v, List<ValidationError> errors)
    {
        var run = await db.AllowanceRuns.AsNoTracking().FirstOrDefaultAsync(r => r.VoucherId == v.Id && r.CompanyId == v.CompanyId);
        if (run is null) return;
        var now = await BalanceAsync(db, v.CompanyId, run.ProvisionAccountId, run.AsOf, v.Id);
        if (now != run.Existing) errors.Add(new(ErrorCodes.ConcurrencyConflict, $"Số dư dự phòng đến ngày {run.AsOf.Vn()} đã đổi từ {run.Existing.Vn()} thành {now.Vn()} sau khi lập {run.Number}. Hủy chứng từ này và lập lại."));
    }

    private static async Task<decimal> BalanceAsync(HakDbContext db, Guid companyId, Guid accountId, DateOnly asOf, Guid? excludeVoucher)
    {
        var q = db.JournalLines.AsNoTracking().Where(l => l.CompanyId == companyId && l.AccountId == accountId && l.PostingDate <= asOf);
        if (excludeVoucher is { } id) q = q.Where(l => !db.JournalEntries.Any(e => e.Id == l.JournalEntryId && e.VoucherId == id));
        return -(await q.GroupBy(l => l.Side).Select(g => new { g.Key, Amount = g.Sum(l => l.Amount) }).ToListAsync()).Sum(g => (int)g.Key * g.Amount);
    }

    private async Task<Account?> FindRoleAsync(SessionContext ctx, string role)
        => await (from m in db.AccountRoleMappings join a in db.Accounts on m.AccountId equals a.Id where m.CompanyId == ctx.CompanyId && m.RoleCode == role select a).AsNoTracking().FirstOrDefaultAsync();

    private async Task<Account> RoleAsync(SessionContext ctx, string role, string what)
        => await FindRoleAsync(ctx, role) ?? throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Chưa ánh xạ vai trò tài khoản {role} ({what}).");
}
