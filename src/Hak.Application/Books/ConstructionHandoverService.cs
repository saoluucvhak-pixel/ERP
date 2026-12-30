using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Application.Tax;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Books;
using Hak.Domain.Common;
using Hak.Domain.Ledger;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Books;

public sealed record HandoverPart(ConstructionCostKind Kind, decimal Amount);
/// <summary>Một tài sản hình thành từ công trình: tài khoản nguyên giá do người lập chọn, giá trị lấy từ các nội dung chi phí.</summary>
public sealed record HandoverAssetInput(string Name, Guid AssetAccountId, IReadOnlyList<HandoverPart> Parts);
public sealed record HandoverInput(DateOnly Date, string WorkItem, string? Note, IReadOnlyList<HandoverAssetInput> Assets, string? Fingerprint = null);
public sealed record HandoverEntryLine(string AccountCode, string AccountName, string Side, decimal Amount, string Description);
public sealed record HandoverPreview(IReadOnlyList<HandoverEntryLine> Lines, decimal Total, ConstructionSum Remaining, IReadOnlyList<string> Problems, string Fingerprint);
public sealed record HandoverAssetView(int AssetNo, string Name, Guid AssetAccountId, string AccountCode, decimal Amount, IReadOnlyList<HandoverPart> Parts, Guid? JournalLineId, Guid? CardId, string? CardCode, string? CardStatus);
public sealed record HandoverView(Guid Id, Guid ProjectId, string ProjectCode, string ProjectName, string Number, DateOnly Date, string WorkItem, string? Note, Guid VoucherId, string VoucherNumber, string VoucherStatus, decimal Total, IReadOnlyList<HandoverAssetView> Assets);

/// <summary>
/// Quyết toán, bàn giao công trình hoàn thành thành tài sản. Biên bản sinh chứng từ NHÁP Nợ tài khoản tài sản / Có tài khoản xây dựng cơ bản dở dang; khi ghi sổ, dòng Có tự phân loại là bàn giao của công trình nên sổ S52 trừ đúng số đó.
/// Thẻ tài sản tạo từ biên bản lấy nguyên giá đúng bằng dòng Nợ đã ghi, nên sổ tài sản khớp sổ cái.
/// </summary>
public sealed class ConstructionHandoverService(HakDbContext db, AccountingEngine engine, AssetService assets, AuditService audit, IClock clock)
{
    public const string Source = "HAK.XDCB";
    public const string NumberKey = "AST-BBNT";

    private static readonly ConstructionCostKind[] CostKinds = [ConstructionCostKind.Building, ConstructionCostKind.EquipmentToInstall, ConstructionCostKind.EquipmentReady, ConstructionCostKind.Tools, ConstructionCostKind.Other];
    private static readonly VoucherStatus[] Dead = [VoucherStatus.Cancelled, VoucherStatus.Reversed];

    private sealed record Built(List<ConstructionHandoverLine> Lines, List<VoucherLineInput> Entry, ConstructionSum Remaining, List<string> Problems, string Fingerprint);

    public async Task<HandoverPreview> PreviewAsync(SessionContext ctx, Guid projectId, HandoverInput input)
    {
        ctx.Require(Permissions.AssetManage);
        var b = await BuildAsync(ctx, await ProjectAsync(ctx, projectId), input);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, input.Date);
        return new HandoverPreview(b.Entry.Select(l => new HandoverEntryLine(labels[l.AccountId].Code, labels[l.AccountId].Name, l.Side == Side.Debit ? "D" : "C", l.Amount, l.Description ?? "")).ToList(),
            b.Lines.Sum(l => l.Amount), b.Remaining, b.Problems, b.Fingerprint);
    }

    public async Task<ConstructionHandover> GenerateAsync(SessionContext ctx, Guid projectId, HandoverInput input)
    {
        ctx.Require(Permissions.AssetManage); ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var project = await ProjectAsync(ctx, projectId);
            var b = await BuildAsync(ctx, project, input);
            if (b.Problems.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, string.Join(" ", b.Problems.Take(5)));
            if (input.Fingerprint != b.Fingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Chi phí công trình đã khác bản xem trước; xem trước lại rồi mới lập biên bản.");
            var h = new ConstructionHandover
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, ProjectId = project.Id, Date = input.Date, WorkItem = TaxText.Required(input.WorkItem, "hạng mục bàn giao", 200), Note = TaxText.Optional(input.Note, 500),
                CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, Lines = b.Lines,
            };
            h.Number = await Numbering.NextAsync(db, ctx.CompanyId, input.Date, NumberKey);
            foreach (var l in h.Lines) (l.HandoverId, l.CompanyId) = (h.Id, ctx.CompanyId);
            var v = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, input.Date, input.Date, $"Bàn giao công trình {project.Code} theo biên bản {h.Number}: {h.WorkItem}", b.Entry,
                SourceSystem: Source, SourceId: h.Id.ToString(), SourceVersion: "1"));
            h.VoucherId = v.Id;
            db.ConstructionHandovers.Add(h);
            await audit.AppendAsync(ctx.CompanyId, ctx, "construction.handover", "construction_handover", h.Id.ToString(), new { h.Number, project = project.Code, h.WorkItem, voucher = v.Number, total = b.Lines.Sum(l => l.Amount) });
            await db.SaveChangesAsync();
            return h;
        });
    }

    /// <summary>Hủy bàn giao: chứng từ chưa ghi sổ thì hủy, đã ghi sổ thì đảo đúng ngày của nó. Không làm được khi thẻ tài sản đã ghi tăng từ biên bản.</summary>
    public async Task UndoAsync(SessionContext ctx, Guid handoverId, string? reason)
    {
        ctx.Require(Permissions.AssetManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi lý do hủy bàn giao.");
        await db.InTransactionAsync(async () =>
        {
            var h = await LoadAsync(ctx, handoverId);
            var v = await db.Vouchers.AsNoTracking().FirstAsync(x => x.Id == h.VoucherId);
            if (Dead.Contains(v.Status)) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Biên bản {h.Number} đã hủy.");
            if (v.Status != VoucherStatus.Posted) { await engine.CancelAsync(ctx, v.Id, reason, v.RowVersion); return; }
            var draft = await (from s in db.AssetCostSources join a in db.LongTermAssets on s.AssetId equals a.Id join l in db.JournalLines on s.JournalLineId equals l.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id
                               where e.VoucherId == v.Id && a.Status == AssetStatus.Draft select a.Code).FirstOrDefaultAsync();
            if (draft is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Thẻ tài sản nháp {draft} đang dùng biên bản này; hủy thẻ đó trước.");
            await engine.ReverseCoreAsync(ctx, v.Id, v.PostingDate, reason, allowModuleOwned: true);   // tự chặn khi thẻ đã ghi tăng
        });
    }

    public async Task<IReadOnlyList<HandoverView>> ListAsync(SessionContext ctx, Guid? projectId)
    {
        ctx.Require(Permissions.ReportView);
        var list = await db.ConstructionHandovers.AsNoTracking().Include(h => h.Lines).Where(h => h.CompanyId == ctx.CompanyId && (projectId == null || h.ProjectId == projectId)).ToListAsync();
        if (list.Count == 0) return [];
        var projects = await db.ConstructionProjects.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Id);
        var ids = list.Select(h => h.VoucherId).ToList();
        var vouchers = await db.Vouchers.AsNoTracking().Where(v => ids.Contains(v.Id)).Select(v => new { v.Id, v.Number, v.Status }).ToDictionaryAsync(v => v.Id);
        var debits = (await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id where ids.Contains(e.VoucherId) && l.Side == Side.Debit select new { e.VoucherId, l.LineNo, l.Id }).AsNoTracking().ToListAsync())
            .ToDictionary(x => (x.VoucherId, x.LineNo), x => x.Id);
        var lineIds = debits.Values.ToList();
        var cards = (await (from s in db.AssetCostSources join a in db.LongTermAssets on s.AssetId equals a.Id where lineIds.Contains(s.JournalLineId) && a.Status != AssetStatus.Cancelled select new { s.JournalLineId, a.Id, a.Code, a.Status })
                .Concat(from s in db.AssetImprovementSources join i in db.AssetImprovements on s.ImprovementId equals i.Id join a in db.LongTermAssets on i.AssetId equals a.Id   // bàn giao để nâng cấp tài sản đang dùng
                        where lineIds.Contains(s.JournalLineId) && i.VoidedAt == null select new { s.JournalLineId, a.Id, a.Code, a.Status }).AsNoTracking().ToListAsync())
            .ToLookup(x => x.JournalLineId);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, clock.Today());
        return list.OrderByDescending(h => h.Date).ThenByDescending(h => h.Number, StringComparer.Ordinal).Select(h =>
        {
            var (p, v) = (projects[h.ProjectId], vouchers[h.VoucherId]);
            return new HandoverView(h.Id, h.ProjectId, p.Code, p.Name, h.Number, h.Date, h.WorkItem, h.Note, h.VoucherId, v.Number, v.Status.ToString(), h.Lines.Sum(l => l.Amount),
                h.Lines.GroupBy(l => l.AssetNo).OrderBy(g => g.Key).Select(g =>
                {
                    var first = g.First();
                    Guid? line = debits.TryGetValue((h.VoucherId, g.Key), out var id) ? id : null;
                    var card = line is { } x ? cards[x].FirstOrDefault() : null;
                    return new HandoverAssetView(g.Key, first.AssetName, first.AssetAccountId, labels.TryGetValue(first.AssetAccountId, out var a) ? a.Code : "", g.Sum(l => l.Amount),
                        g.GroupBy(l => l.Kind).OrderBy(k => k.Key).Select(k => new HandoverPart(k.Key, k.Sum(l => l.Amount))).ToList(), line, card?.Id, card?.Code, card?.Status.ToString());
                }).ToList());
        }).ToList();
    }

    /// <summary>Lập thẻ nháp từ một tài sản trên biên bản đã ghi sổ. Tài khoản, nguồn nguyên giá, số và ngày biên bản lấy từ biên bản, không lấy từ dữ liệu gửi lên.</summary>
    public async Task<LongTermAsset> CreateCardAsync(SessionContext ctx, Guid handoverId, int assetNo, AssetInput input)
    {
        ctx.Require(Permissions.AssetManage);
        return await db.InTransactionAsync(async () =>
        {
            var h = await LoadAsync(ctx, handoverId);
            var part = h.Lines.Where(l => l.AssetNo == assetNo).ToList();
            if (part.Count == 0) throw new DomainException(ErrorCodes.NotFound, $"Biên bản {h.Number} không có tài sản số {assetNo}.");
            var line = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                              where v.Id == h.VoucherId && v.Status == VoucherStatus.Posted && l.LineNo == assetNo && l.Side == Side.Debit select new { l.Id, l.Amount }).AsNoTracking().FirstOrDefaultAsync()
                       ?? throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ bàn giao {h.Number} chưa ghi sổ hoặc đã hủy; ghi sổ rồi mới lập thẻ.");
            if (await (from s in db.AssetCostSources join a in db.LongTermAssets on s.AssetId equals a.Id where s.JournalLineId == line.Id && a.Status != AssetStatus.Cancelled select a.Code).FirstOrDefaultAsync() is { } had)
                throw new DomainException(ErrorCodes.DuplicateSource, $"Tài sản này đã có thẻ {had}.");
            if (input.InServiceDate < h.Date) throw new DomainException(ErrorCodes.ValidationFailed, $"Ngày đưa vào sử dụng không được trước ngày bàn giao {h.Date.Vn()}.");
            var card = await assets.CreateAsync(ctx, input with
            {
                Name = string.IsNullOrWhiteSpace(input.Name) ? part[0].AssetName : input.Name, AssetAccountId = part[0].AssetAccountId, CostSources = [new AssetCostSourceInput(line.Id, line.Amount)],
                OpeningAccumulated = 0, RemainingLifeMonths = null,
            });
            await assets.SetProfileAsync(ctx, card.Id, AssetProfile.Of(card) with { HandoverNo = h.Number, HandoverDate = h.Date });
            await audit.AppendAsync(ctx.CompanyId, ctx, "construction.handover_card", "asset", card.Id.ToString(), new { card.Code, h.Number, assetNo });
            await db.SaveChangesAsync();
            return card;
        });
    }

    // ------------------------------------------------------------------ phần dùng khi ghi sổ, đảo, phân loại

    /// <summary>Các phần bàn giao đã ghi sổ đến ngày, theo công trình.</summary>
    internal static async Task<ILookup<Guid, ConstructionHandoverLine>> PostedPartsAsync(HakDbContext db, Guid companyId, DateOnly to)
        => (await (from l in db.ConstructionHandoverLines join h in db.ConstructionHandovers on l.HandoverId equals h.Id join v in db.Vouchers on h.VoucherId equals v.Id
                   where h.CompanyId == companyId && v.Status == VoucherStatus.Posted && h.Date <= to select new { h.ProjectId, l }).AsNoTracking().ToListAsync()).ToLookup(x => x.ProjectId, x => x.l);

    /// <summary>
    /// Phần chi phí còn bàn giao được của một công trình theo tài khoản và nội dung; Loose là phần bàn giao phân loại tay (không rõ nội dung) còn phải trừ khỏi từng tài khoản.
    /// </summary>
    private sealed record Pool(Dictionary<(Guid Account, ConstructionCostKind Kind), decimal> Parts, Dictionary<Guid, decimal> Loose)
    {
        public decimal Account(Guid id) => Parts.Where(p => p.Key.Account == id).Sum(p => p.Value) - Loose.GetValueOrDefault(id);
        public decimal Of(ConstructionCostKind kind) => Parts.Where(p => p.Key.Kind == kind).Sum(p => p.Value);
        public bool Covered => Parts.Values.All(v => v >= 0) && Parts.Keys.Select(k => k.Account).Concat(Loose.Keys).Distinct().All(a => Account(a) >= 0);
    }

    private static async Task<Pool> PoolAsync(HakDbContext db, IClock clock, Guid companyId, Guid projectId, DateOnly to, Guid? exceptVoucher, bool pending)
    {
        var parts = new Dictionary<(Guid, ConstructionCostKind), decimal>();
        var loose = new Dictionary<Guid, decimal>();
        var own = (await db.ConstructionHandovers.AsNoTracking().Where(h => h.CompanyId == companyId).Select(h => h.VoucherId).ToListAsync()).ToHashSet();
        foreach (var l in await ConstructionService.ReadLinesAsync(db, clock, companyId, to))
            foreach (var p in l.Parts.Where(p => p.ProjectId == projectId))
            {
                var signed = l.Line.Side == Side.Debit ? p.Amount : -p.Amount;
                if (p.Kind != ConstructionCostKind.Handover) parts[(l.Line.AccountId, p.Kind)] = parts.GetValueOrDefault((l.Line.AccountId, p.Kind)) + signed;
                else if (!own.Contains(l.Line.VoucherId) && !(l.Line.ReversesVoucherId is { } r && own.Contains(r))) loose[l.Line.AccountId] = loose.GetValueOrDefault(l.Line.AccountId) - signed;
            }
        // Trừ mọi biên bản còn hiệu lực, kể cả biên bản ghi ngày sau: chi phí chỉ bàn giao một lần.
        var taken = await (from l in db.ConstructionHandoverLines join h in db.ConstructionHandovers on l.HandoverId equals h.Id join v in db.Vouchers on h.VoucherId equals v.Id
                           where h.ProjectId == projectId && h.VoucherId != exceptVoucher && (v.Status == VoucherStatus.Posted || pending && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed)
                           select new { l.CostAccountId, l.Kind, l.Amount }).AsNoTracking().ToListAsync();
        foreach (var t in taken) parts[(t.CostAccountId, t.Kind)] = parts.GetValueOrDefault((t.CostAccountId, t.Kind)) - t.Amount;
        return new Pool(parts, loose);
    }

    /// <summary>Chứng từ bàn giao phải còn đủ chi phí ở mọi bước gửi duyệt, duyệt, ghi sổ.</summary>
    internal static async Task CheckVoucherAsync(HakDbContext db, IClock clock, Voucher v, List<ValidationError> errors)
    {
        if (v.Status is not (VoucherStatus.Draft or VoucherStatus.Submitted or VoucherStatus.Approved)) return;
        if (await db.ConstructionHandovers.AsNoTracking().Include(h => h.Lines).FirstOrDefaultAsync(h => h.VoucherId == v.Id) is not { } h) return;   // đang lập: biên bản ghi ngay sau chứng từ, trong cùng giao dịch
        foreach (var to in new[] { h.Date, DateOnly.MaxValue })
        {
            var pool = await PoolAsync(db, clock, v.CompanyId, h.ProjectId, to, v.Id, pending: false);
            foreach (var l in h.Lines) pool.Parts[(l.CostAccountId, l.Kind)] = pool.Parts.GetValueOrDefault((l.CostAccountId, l.Kind)) - l.Amount;
            if (pool.Covered) continue;
            errors.Add(new(ErrorCodes.ValidationFailed, $"Biên bản bàn giao {h.Number}: chi phí đã tập hợp của công trình không còn đủ số bàn giao; hủy biên bản rồi lập lại."));
            return;
        }
    }

    /// <summary>Ghi sổ chứng từ bàn giao: dòng Có tài khoản xây dựng cơ bản tự phân loại là bàn giao của công trình.</summary>
    internal static async Task OnVoucherPostedAsync(HakDbContext db, IClock clock, Voucher v, JournalEntry entry, Guid userId)
    {
        if (v.SourceSystem != Source || v.ReversesVoucherId is not null) return;
        var project = await db.ConstructionHandovers.AsNoTracking().Where(h => h.VoucherId == v.Id).Select(h => h.ProjectId).FirstAsync();
        db.ConstructionCosts.AddRange(entry.Lines.Where(l => l.Side == Side.Credit).Select(l => new ConstructionCost
            { Id = Ids.New(), CompanyId = v.CompanyId, JournalLineId = l.Id, ProjectId = project, Kind = ConstructionCostKind.Handover, Amount = l.Amount, CreatedAt = clock.UtcNow, CreatedBy = userId }));
    }

    /// <summary>Sau khi đổi phân loại hoặc đảo chứng từ chi phí: công trình đã bàn giao phải còn đủ chi phí cho số đã bàn giao.</summary>
    internal static async Task RequireCoveredAsync(HakDbContext db, IClock clock, Guid companyId, Guid projectId)
    {
        var posted = await (from h in db.ConstructionHandovers join v in db.Vouchers on h.VoucherId equals v.Id where h.ProjectId == projectId && v.Status == VoucherStatus.Posted orderby h.Date select h.Number).AsNoTracking().ToListAsync();
        if (posted.Count == 0 || (await PoolAsync(db, clock, companyId, projectId, DateOnly.MaxValue, null, pending: false)).Covered) return;
        throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chi phí này đã được bàn giao thành tài sản theo biên bản {string.Join(", ", posted)}; hủy bàn giao trước.");
    }

    /// <summary>
    /// Ngày công trình đã bàn giao hết: ngày của biên bản đã ghi sổ muộn nhất mà chi phí tập hợp đến ngày đó trừ mọi biên bản đã ghi sổ không còn lại gì (cùng cách tính với <see cref="RequireCoveredAsync"/>).
    /// Null khi chưa có biên bản đã ghi sổ hoặc công trình còn chi phí chưa bàn giao (bàn giao từng phần). Dùng để không vốn hóa thêm lãi vay vào công trình đã thành tài sản.
    /// </summary>
    internal static async Task<DateOnly?> HandedOverOnAsync(HakDbContext db, IClock clock, Guid companyId, Guid projectId)
    {
        var last = await (from h in db.ConstructionHandovers join v in db.Vouchers on h.VoucherId equals v.Id where h.CompanyId == companyId && h.ProjectId == projectId && v.Status == VoucherStatus.Posted
                          orderby h.Date descending select (DateOnly?)h.Date).AsNoTracking().FirstOrDefaultAsync();
        if (last is not { } date) return null;
        var pool = await PoolAsync(db, clock, companyId, projectId, date, null, pending: false);
        return pool.Parts.Keys.Select(k => k.Account).Concat(pool.Loose.Keys).Distinct().All(a => pool.Account(a) <= 0) ? date : null;
    }

    /// <summary>Các công trình có chi phí phân loại trên một chứng từ.</summary>
    internal static Task<List<Guid>> ProjectsOfAsync(HakDbContext db, Guid voucherId)
        => (from c in db.ConstructionCosts join l in db.JournalLines on c.JournalLineId equals l.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id
            where e.VoucherId == voucherId && c.Kind != ConstructionCostKind.Handover select c.ProjectId).Distinct().ToListAsync();

    // ------------------------------------------------------------------ lập bút toán

    private async Task<ConstructionProject> ProjectAsync(SessionContext ctx, Guid id)
        => await db.ConstructionProjects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Công trình không tồn tại.");

    private async Task<ConstructionHandover> LoadAsync(SessionContext ctx, Guid id)
        => await db.ConstructionHandovers.AsNoTracking().Include(h => h.Lines).FirstOrDefaultAsync(h => h.Id == id && h.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Biên bản bàn giao không tồn tại.");

    private async Task<Built> BuildAsync(SessionContext ctx, ConstructionProject project, HandoverInput input)
    {
        if (input.Assets is not { Count: > 0 and <= 100 }) throw new DomainException(ErrorCodes.ValidationFailed, "Biên bản phải có từ 1 đến 100 tài sản.");
        if (input.Date < project.StartedOn) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày bàn giao không được trước ngày khởi công.");
        var wanted = input.Assets.SelectMany(a => a.Parts ?? []).ToList();
        if (wanted.Any(p => !CostKinds.Contains(p.Kind))) throw new DomainException(ErrorCodes.ValidationFailed, "Nội dung chi phí không hợp lệ.");
        if (wanted.Any(p => p.Amount < 0 || !MoneyMath.HasAtMostDecimals(p.Amount, MoneyMath.StorageScale))) throw new DomainException(ErrorCodes.AmountNotPositive, "Giá trị bàn giao không được âm.");
        var accountIds = input.Assets.Select(a => a.AssetAccountId).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var family = await ConstructionService.FamilyAsync(db, clock, ctx.CompanyId, input.Date);
        var problems = new List<string>();
        foreach (var a in input.Assets)
        {
            TaxText.Required(a.Name, "tên tài sản", 200);
            if (!accounts.TryGetValue(a.AssetAccountId, out var acc)) throw new DomainException(ErrorCodes.AccountNotFound, $"Chọn tài khoản nguyên giá cho {a.Name}.");
            if (!acc.IsPostable || acc.RequiresPartner || acc.OpenItemNature != Domain.Catalog.OpenItemNature.None || acc.CashKind != Domain.Catalog.CashKind.None || family.Contains(acc.Id))
                problems.Add($"Tài khoản {acc.Code} không dùng làm tài khoản tài sản nhận bàn giao.");
            if ((a.Parts ?? []).Sum(p => p.Amount) <= 0) problems.Add($"{a.Name}: chưa có giá trị bàn giao.");
        }

        // Số lấy được là số nhỏ hơn giữa ngày bàn giao và hiện nay: không bàn giao chi phí phát sinh sau, cũng không bàn giao phần đã bị giảm sau đó.
        var at = await PoolAsync(db, clock, ctx.CompanyId, project.Id, input.Date, null, pending: true);
        var now = await PoolAsync(db, clock, ctx.CompanyId, project.Id, DateOnly.MaxValue, null, pending: true);
        var codes = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, input.Date);
        var order = at.Parts.Keys.Select(k => k.Account).Distinct().OrderBy(a => codes[a].Code, StringComparer.Ordinal).ToList();
        var remaining = new ConstructionSum(at.Of(CostKinds[0]), at.Of(CostKinds[1]), at.Of(CostKinds[2]), at.Of(CostKinds[3]), at.Of(CostKinds[4]));
        var lines = new List<ConstructionHandoverLine>();
        foreach (var (a, i) in input.Assets.Select((a, i) => (a, i)))
            foreach (var kind in (a.Parts ?? []).GroupBy(p => p.Kind).OrderBy(g => g.Key))
            {
                var need = kind.Sum(p => p.Amount);
                foreach (var account in order)
                {
                    decimal Free(Pool pool) => Math.Min(pool.Parts.GetValueOrDefault((account, kind.Key)), pool.Account(account));
                    var take = Math.Min(need, Math.Min(Free(at), Free(now)));
                    if (take <= 0) continue;
                    foreach (var pool in new[] { at, now }) pool.Parts[(account, kind.Key)] = pool.Parts.GetValueOrDefault((account, kind.Key)) - take;
                    lines.Add(new ConstructionHandoverLine { Id = Ids.New(), LineNo = lines.Count + 1, AssetNo = i + 1, AssetName = a.Name.Trim(), AssetAccountId = a.AssetAccountId, Kind = kind.Key, CostAccountId = account, Amount = take });
                    need -= take;
                }
                if (need > 0) problems.Add($"{a.Name}, {KindName(kind.Key)}: số bàn giao vượt chi phí chưa bàn giao {need.Vn()}.");
            }

        // Dòng Nợ thứ i là tài sản thứ i: thẻ tài sản tìm nguồn nguyên giá theo số dòng này.
        var entry = input.Assets.Select((a, i) => new VoucherLineInput(a.AssetAccountId, Side.Debit, lines.Where(l => l.AssetNo == i + 1).Sum(l => l.Amount), Description: $"Nguyên giá {a.Name.Trim()} từ công trình {project.Code}")).ToList();
        entry.AddRange(lines.GroupBy(l => l.CostAccountId).OrderBy(g => codes[g.Key].Code, StringComparer.Ordinal).Select(g => new VoucherLineInput(g.Key, Side.Credit, g.Sum(l => l.Amount), Description: $"Bàn giao công trình {project.Code}")));
        var print = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { project.Id, input.Date, WorkItem = input.WorkItem?.Trim(), remaining, lines = lines.Select(l => new { l.AssetNo, l.AssetName, l.AssetAccountId, l.Kind, l.CostAccountId, l.Amount }) })))[..32];
        return new(lines, entry, remaining, problems, print);
    }

    private static string KindName(ConstructionCostKind kind) => kind switch
    {
        ConstructionCostKind.Building => "xây lắp", ConstructionCostKind.EquipmentToInstall => "thiết bị cần lắp", ConstructionCostKind.EquipmentReady => "thiết bị không cần lắp", ConstructionCostKind.Tools => "công cụ, khí cụ", _ => "chi khác",
    };
}
