using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Inventory;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Hak.Data;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

/// <summary>Booked: phiếu xuất đã ghi sổ và đã có giá vốn. Provisional: tạm tính theo đơn giá dự toán vì phiếu còn nháp hoặc kho chưa tính giá. Void: phiếu xuất đã đảo hoặc hủy, không tính.</summary>
public enum RepairCostState { Booked = 1, Provisional = 2, Void = 3 }

public sealed record RepairMaterialCost(Guid MaterialId, decimal Amount, RepairCostState State, string? Note);

/// <summary>Một dòng chứng từ gắn vào phiếu. Live: chứng từ còn Đã ghi sổ; đã đảo thì dòng còn hiện nhưng không tính.</summary>
public sealed record RepairCostSourceRow(Guid Id, Guid JournalLineId, Guid VoucherId, string VoucherNumber, DateOnly PostingDate, string AccountCode, string? Description, decimal LineAmount, decimal Amount, bool Live);

/// <param name="Labour">Thuê ngoài, nhân công: từ các dòng chứng từ gắn kèm; phiếu chưa gắn dòng nào thì là số khai tay lúc nghiệm thu.</param>
/// <param name="Declared">Phần khai tay, chưa có chứng từ: nằm trong Total nhưng không nằm trong Booked.</param>
public sealed record RepairCost(decimal MaterialBooked, decimal MaterialProvisional, decimal Labour, decimal Declared, IReadOnlyList<RepairMaterialCost> Materials, IReadOnlyList<RepairCostSourceRow> Sources)
{
    public static readonly RepairCost None = new(0, 0, 0, 0, [], []);
    public decimal Material => MaterialBooked + MaterialProvisional;
    /// <summary>Phần đã có trong sổ cái: giá vốn vật tư đã xuất và các dòng chứng từ còn hiệu lực.</summary>
    public decimal Booked => MaterialBooked + Labour - Declared;
    public decimal Total => Material + Labour;
}

/// <param name="Assigned">Đã gán cho mọi phiếu, kể cả phiếu đang xem.</param><param name="Held">Phần trong <paramref name="Assigned"/> đang gắn vào chính phiếu này: bỏ gắn trên màn rồi gắn lại thì dòng còn trống thêm chừng đó.</param>
public sealed record RepairCostCandidate(Guid JournalLineId, string VoucherNumber, DateOnly PostingDate, string AccountCode, string? PartnerName, string? Description, decimal LineAmount, decimal Assigned, decimal Held = 0);

/// <summary>Chi phí thực tế của phiếu sửa chữa, đọc từ sổ kho và sổ cái. Nơi duy nhất tính số này; nơi nào cần chi phí sửa chữa đều gọi vào đây.</summary>
public static class AssetRepairCosts
{
    public const string ProvisionalNote = "Tạm tính / Chờ tính giá xuất kho";

    public static async Task<Dictionary<Guid, RepairCost>> LoadAsync(HakDbContext db, IReadOnlyCollection<AssetRepair> repairs)
    {
        if (repairs.Count == 0) return [];
        var materials = repairs.SelectMany(r => r.Materials).Where(m => m.StockDocumentId is not null && m.Status != RepairMaterialStatus.Cancelled).ToList();
        var docIds = materials.Select(m => m.StockDocumentId!.Value).Distinct().ToList();
        var docs = await db.StockDocuments.AsNoTracking().Where(d => docIds.Contains(d.Id)).Select(d => new { d.Id, d.Number, d.Status }).ToDictionaryAsync(d => d.Id);
        // Mỗi vật tư chỉ một dòng trên phiếu sửa chữa, nên cả giá trị xuất của vật tư đó trên phiếu kho là của phiếu này, kể cả khi số lượng trên phiếu nháp đã được sửa trước lúc ghi sổ.
        var values = (await (from m in db.StockMovements where docIds.Contains(m.DocumentId) && m.ReversesMovementId == null
                             select new
                             {
                                 m.DocumentId, m.ItemId,
                                 Priced = db.StockValuations.Any(v => v.MovementId == m.Id && v.VoidedAt == null),
                                 Value = db.StockValuations.Where(v => v.MovementId == m.Id && v.VoidedAt == null).Sum(v => (decimal?)v.Value) ?? 0,
                                 Adjusted = db.StockValueAdjustments.Where(v => v.TargetMovementId == m.Id).Sum(v => (decimal?)v.Value) ?? 0,
                                 // Chi phí mua phân bổ về sau cho lượng đã xuất mà chứng từ nguồn ghi vào chính tài khoản nhận vật tư của phiếu xuất (chi phí sửa chữa):
                                 // mang dấu chi phí tăng thêm, nên trừ khỏi giá trị xuất (số âm). Phần đã vào giá vốn không thuộc chi phí sửa chữa.
                                 Later = db.IssueCostAdjustments.Where(a => a.IssueMovementId == m.Id && a.AccountId != null && a.AccountId == m.CounterAccountId).Sum(a => (decimal?)a.Amount) ?? 0,
                             }).AsNoTracking().ToListAsync()).ToLookup(x => (x.DocumentId, x.ItemId));
        RepairMaterialCost Material(AssetRepairMaterial m)
        {
            var doc = docs.GetValueOrDefault(m.StockDocumentId!.Value);
            if (doc is null || doc.Status is StockDocumentStatus.Reversed or StockDocumentStatus.Cancelled) return new(m.Id, 0, RepairCostState.Void, $"Phiếu xuất {doc?.Number} đã đảo hoặc hủy, không tính vào chi phí; lập lại phiếu xuất nếu vẫn dùng vật tư.");
            var rows = values[(doc.Id, m.ItemId)].ToList();
            return doc.Status != StockDocumentStatus.Posted || rows.Any(r => !r.Priced)
                ? new(m.Id, MoneyMath.Round(m.QtyIssued * m.UnitPrice, MoneyMath.StorageScale), RepairCostState.Provisional, ProvisionalNote)
                : new(m.Id, -rows.Sum(r => r.Value + r.Adjusted - r.Later), RepairCostState.Booked, null);
        }
        var ids = repairs.Select(r => r.Id).ToList();
        var sources = (await (from s in db.AssetRepairCostSources join l in db.JournalLines on s.JournalLineId equals l.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id join a in db.Accounts on l.AccountId equals a.Id
                              where ids.Contains(s.RepairId) orderby l.PostingDate, v.Number
                              select new { s.RepairId, Row = new RepairCostSourceRow(s.Id, l.Id, v.Id, v.Number, l.PostingDate, a.Code, l.Description ?? v.Description, l.Amount, s.Amount, v.Status == VoucherStatus.Posted) }).AsNoTracking().ToListAsync())
            .ToLookup(x => x.RepairId, x => x.Row);
        return repairs.ToDictionary(r => r.Id, r =>
        {
            var mats = r.Materials.Where(m => m.StockDocumentId is not null && m.Status != RepairMaterialStatus.Cancelled).Select(Material).ToList();
            var own = sources[r.Id].ToList();
            var declared = own.Count == 0 ? r.ActualLaborCost ?? 0 : 0;
            return new RepairCost(mats.Where(m => m.State == RepairCostState.Booked).Sum(m => m.Amount), mats.Where(m => m.State == RepairCostState.Provisional).Sum(m => m.Amount),
                own.Count == 0 ? declared : own.Where(x => x.Live).Sum(x => x.Amount), declared, mats, own);
        });
    }
}

/// <summary>Gắn dòng Nợ đã ghi sổ (hóa đơn dịch vụ, phiếu chi, chứng từ tổng hợp) vào phiếu sửa chữa.</summary>
public sealed partial class AssetRepairService
{
    private const int CandidateLimit = 300;

    /// <summary>Dòng Nợ có thể là chi phí sửa chữa trong khoảng ngày: đã ghi sổ, không phải tiền, công nợ, thuế GTGT đầu vào, hàng tồn kho, và chưa gắn hết cho phiếu khác.</summary>
    public async Task<IReadOnlyList<RepairCostCandidate>> CostCandidatesAsync(SessionContext ctx, Guid repairId, DateOnly first, DateOnly last)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        var r = await LoadAsync(ctx, repairId);
        var own = await StockVouchersAsync(r);
        var rows = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id join a in db.Accounts on l.AccountId equals a.Id
                          where l.CompanyId == ctx.CompanyId && l.Side == Side.Debit && l.PostingDate >= first && l.PostingDate <= last && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null && !own.Contains(v.Id)
                                && a.CashKind == CashKind.None && a.OpenItemNature == OpenItemNature.None
                                && !db.AccountRoleMappings.Any(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "VAT_INPUT" && m.AccountId == a.Id)
                                && !db.Items.Any(i => i.CompanyId == ctx.CompanyId && i.InventoryAccountId == a.Id)
                                && (v.SourceSystem == null || v.SourceSystem != AssetService.AssetSource)
                          orderby l.PostingDate descending, v.Number descending, l.LineNo
                          select new { l.Id, v.Number, l.PostingDate, a.Code, l.PartnerId, VoucherPartner = v.PartnerId, Text = l.Description ?? v.Description, l.Amount }).AsNoTracking().Take(CandidateLimit).ToListAsync();
        var used = await AssignedAsync(rows.Select(x => x.Id).ToList(), null);
        var mine = (await db.AssetRepairCostSources.AsNoTracking().Where(s => s.RepairId == r.Id).Select(s => new { s.JournalLineId, s.Amount }).ToListAsync()).ToDictionary(s => s.JournalLineId, s => s.Amount);
        var partners = rows.Select(x => x.PartnerId ?? x.VoucherPartner).Where(x => x != null).Distinct().ToList();
        var names = await db.BusinessPartners.AsNoTracking().Where(p => partners.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        return rows.Select(x => new RepairCostCandidate(x.Id, x.Number, x.PostingDate, x.Code, (x.PartnerId ?? x.VoucherPartner) is { } p ? names.GetValueOrDefault(p) : null, x.Text, x.Amount, used.GetValueOrDefault(x.Id), mine.GetValueOrDefault(x.Id)))
            .Where(x => x.Assigned - x.Held < x.LineAmount).ToList();
    }

    /// <summary>Đặt lại danh sách dòng chứng từ của phiếu. Được làm cả sau khi đóng phiếu vì hóa đơn thường về sau; danh sách rỗng là bỏ hết, chi phí nhân công trở về số khai tay.</summary>
    public async Task<AssetRepair> SetCostSourcesAsync(SessionContext ctx, Guid repairId, IReadOnlyList<AssetCostSourceInput> sources, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.AssetManage);
        if (sources.Select(s => s.JournalLineId).Distinct().Count() != sources.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Mỗi dòng bút toán chỉ gắn một lần vào phiếu.");
        if (sources.Any(s => s.Amount <= 0 || !MoneyMath.HasAtMostDecimals(s.Amount, MoneyMath.StorageScale))) throw new DomainException(ErrorCodes.ValidationFailed, "Số tiền gắn vào phiếu phải lớn hơn 0.");
        return await db.InTransactionAsync(async () =>
        {
            var r = await LoadAsync(ctx, repairId);
            RowVersionCheck.Require(expectedRowVersion, r.RowVersion, $"Phiếu {r.Number}");
            if (r.Status is RepairStatus.Cancelled or RepairStatus.Rejected) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {r.Number} đã hủy hoặc bị từ chối.");
            var old = await db.AssetRepairCostSources.Where(s => s.RepairId == r.Id).ToListAsync();
            var ids = sources.Select(s => s.JournalLineId).ToList();
            var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id join a in db.Accounts on l.AccountId equals a.Id
                               where ids.Contains(l.Id) && l.CompanyId == ctx.CompanyId
                               select new { l.Id, l.Side, l.Amount, a.Code, AccountId = a.Id, a.CashKind, a.OpenItemNature, VoucherId = v.Id, v.Number, v.Status, v.ReversesVoucherId }).AsNoTracking().ToDictionaryAsync(l => l.Id);
            var used = await AssignedAsync(ids, r.Id);
            var own = await StockVouchersAsync(r);
            var vat = await db.AccountRoleMappings.Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == "VAT_INPUT").Select(m => m.AccountId).ToListAsync();
            foreach (var s in sources)
            {
                if (!lines.TryGetValue(s.JournalLineId, out var l)) throw new DomainException(ErrorCodes.NotFound, "Dòng bút toán không tồn tại trong công ty.");
                var kept = old.FirstOrDefault(o => o.JournalLineId == l.Id);
                if (kept is not null && kept.Amount == s.Amount) continue;   // dòng đã gắn từ trước, kể cả khi chứng từ vừa bị đảo: giữ làm dấu vết
                if (l.Status != VoucherStatus.Posted || l.ReversesVoucherId is not null) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {l.Number} chưa ghi sổ hoặc đã đảo.");
                if (l.Side != Side.Debit || l.CashKind != CashKind.None || l.OpenItemNature != OpenItemNature.None || vat.Contains(l.AccountId))
                    throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng tài khoản {l.Code} của {l.Number} không phải phát sinh Nợ chi phí (tiền, công nợ và thuế GTGT không tính vào chi phí sửa chữa).");
                if (own.Contains(l.VoucherId)) throw new DomainException(ErrorCodes.DuplicateSource, $"Chứng từ {l.Number} là phiếu xuất vật tư của chính phiếu này, giá vốn đã tính ở phần vật tư.");
                var taken = used.GetValueOrDefault(l.Id);
                if (taken + s.Amount > l.Amount) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng của chứng từ {l.Number}: {l.Amount.Vn()}, đã gắn cho phiếu khác {taken.Vn()}, không đủ để gắn thêm {s.Amount.Vn()}.");
            }
            db.AssetRepairCostSources.RemoveRange(old.Where(o => !sources.Any(s => s.JournalLineId == o.JournalLineId)));
            foreach (var s in sources)
            {
                if (old.FirstOrDefault(o => o.JournalLineId == s.JournalLineId) is { } row) row.Amount = s.Amount;
                else db.AssetRepairCostSources.Add(new() { Id = Ids.New(), CompanyId = ctx.CompanyId, RepairId = r.Id, JournalLineId = s.JournalLineId, Amount = s.Amount, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
            }
            r.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset_repair.cost_sources", "asset", r.AssetId.ToString(), new { r.Number, before = old.Select(o => new { o.JournalLineId, o.Amount }), after = sources }, r.RowVersion);
            await db.SaveChangesAsync();
            return r;
        });
    }

    private async Task<List<Guid>> StockVouchersAsync(AssetRepair r)
    {
        var docs = r.Materials.Where(m => m.StockDocumentId != null).Select(m => m.StockDocumentId!.Value).Distinct().ToList();
        return await db.StockDocuments.Where(d => docs.Contains(d.Id) && d.VoucherId != null).Select(d => d.VoucherId!.Value).ToListAsync();
    }

    private async Task<Dictionary<Guid, decimal>> AssignedAsync(IReadOnlyCollection<Guid> lineIds, Guid? exceptRepair)
        => (await db.AssetRepairCostSources.AsNoTracking().Where(s => lineIds.Contains(s.JournalLineId) && s.RepairId != exceptRepair).Select(s => new { s.JournalLineId, s.Amount }).ToListAsync())
            .GroupBy(s => s.JournalLineId).ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));
}
