using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

/// <summary>Một dòng của sổ tài sản cố định (S21). YearlyRate trống khi mức khấu hao thay đổi theo năm; khi đó YearlyAmount là số đã ghi trong năm.</summary>
public sealed record FixedAssetBookRow(Guid AssetId, Guid AccountId, string AccountCode, string AccountName, string Code, string Name, string? Specs, string? Origin, DateOnly InServiceDate,
    string DocumentNumber, DateOnly DocumentDate, decimal Cost, decimal? YearlyRate, decimal? YearlyAmount, decimal? AccumulatedAtDisposal, string? DisposalNumber, DateOnly? DisposalDate, string? DisposalReason);

/// <summary>Sổ từ đầu năm tài chính chứa ngày xem đến ngày xem.</summary>
public sealed record FixedAssetBook(DateOnly From, DateOnly To, DateOnly YearEnd, IReadOnlyList<FixedAssetBookRow> Rows);

/// <summary>Một lần tài sản, dụng cụ ở tại một nơi sử dụng (S22): chứng từ đưa đến và, nếu đã rời đi, chứng từ và lý do.</summary>
public sealed record AssetLocationRow(string Department, Guid AssetId, AssetClass Kind, string Code, string Name, string? Specs, string? Unit, string? InNumber, DateOnly InDate, decimal? Quantity, decimal? UnitPrice, decimal Amount,
    string? OutNumber, DateOnly? OutDate, string? OutReason, string? Note);

/// <summary>Unassigned: số thẻ TSCĐ, CCDC đang dùng chưa bàn giao cho nơi nào nên không có ở sổ nào.</summary>
public sealed record AssetLocationBook(DateOnly From, DateOnly To, DateOnly YearEnd, IReadOnlyList<AssetLocationRow> Rows, int Unassigned);

public sealed record AssetCardCost(string Number, DateOnly Date, string? Description, decimal Amount);
public sealed record AssetCardWear(string Year, decimal Amount, decimal Cumulative);
/// <summary>Thẻ tài sản cố định (S23) tại một ngày.</summary>
public sealed record AssetCard(Guid AssetId, string Code, string Name, AssetClass Class, AssetStatus Status, DateOnly InServiceDate, string? Department, AssetProfile Profile, IReadOnlyList<AssetCardCost> Costs, IReadOnlyList<AssetCardWear> Wear,
    string? DisposalNumber, DateOnly? DisposalDate, string? DisposalReason);

/// <summary>Số liệu cho sổ và thẻ tài sản theo Phụ lục III Thông tư 99/2025 (S21, S22, S23). Chỉ đọc, dựng từ thẻ, bút toán nguyên giá, khấu hao đã ghi và lần bàn giao.</summary>
public sealed class AssetBookService(HakDbContext db)
{
    private sealed record Doc(string Number, DateOnly DocumentDate, DateOnly PostingDate, string? Description);
    private sealed record Disposal(string? Number, DateOnly Date, string? Reason);
    private sealed record Card(LongTermAsset Asset, List<(Doc Doc, decimal Amount)> Docs, List<AssetRevaluation> Revalued, Disposal? Disposal, int Decimals)
    {
        /// <summary>Nguyên giá đang ghi sổ, sau các lần đánh giá lại.</summary>
        public decimal Cost => Docs.Sum(d => d.Amount) + Revalued.Sum(r => r.CostChange);
    }

    public async Task<FixedAssetBook> FixedAssetsAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var (from, end) = await YearAsync(ctx, asOf);
        var cards = await CardsAsync(ctx, from, asOf, a => a.Class == AssetClass.FixedAsset);
        var labels = await Regime.RegimeResolver.LabelsAsync(db, ctx.CompanyId, asOf);
        var ids = cards.Select(c => c.Asset.Id).ToList();
        var entries = (await db.DepreciationEntries.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId && e.VoidedAt == null && ids.Contains(e.AssetId)).ToListAsync()).ToLookup(e => e.AssetId);
        var rows = cards.Select(c =>
        {
            var a = c.Asset;
            var own = entries[a.Id].Where(e => AssetService.PostedOn(e, a) <= asOf).ToList();
            decimal? rate = null, amount = own.Where(e => AssetService.PostedOn(e, a) >= from).Sum(e => e.Amount);
            if (a.Method == DepreciationMethod.StraightLine)
            {
                var plan = AssetService.Stage(a, c.Revalued, asOf);
                amount = Math.Min(plan.ScheduleBase, MoneyMath.Round(plan.ScheduleBase * 12m / plan.ScheduleMonths, c.Decimals));
                // Sau đánh giá lại, mức khấu hao tính trên giá trị còn lại mới nên tỷ lệ là mức một năm trên nguyên giá mới.
                rate = plan == a ? Math.Min(100m, MoneyMath.Round(1200m / a.UsefulLifeMonths, 2)) : plan.OriginalCost > 0 ? MoneyMath.Round(100m * amount.Value / plan.OriginalCost, 2) : null;
            }
            var account = labels[a.AssetAccountId];
            return new FixedAssetBookRow(a.Id, a.AssetAccountId, account.Code, account.Name, a.Code, a.Name, a.Specs, a.Origin, a.InServiceDate,
                string.Join(", ", c.Docs.Select(d => d.Doc.Number).Distinct()), c.Docs.Max(d => d.Doc.DocumentDate), c.Cost, rate, amount,
                c.Disposal is null ? null : a.OpeningAccumulated + c.Revalued.Sum(r => r.WearChange) + own.Sum(e => e.Amount), c.Disposal?.Number, c.Disposal?.Date, c.Disposal?.Reason);
        }).OrderBy(r => r.AccountCode, StringComparer.Ordinal).ThenBy(r => r.InServiceDate).ThenBy(r => r.Code, StringComparer.Ordinal).ToList();
        return new FixedAssetBook(from, asOf, end, rows);
    }

    public async Task<AssetLocationBook> LocationsAsync(SessionContext ctx, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var (from, end) = await YearAsync(ctx, asOf);
        var cards = await CardsAsync(ctx, from, asOf, a => a.Class == AssetClass.FixedAsset || a.AllocationKind != AllocationKind.Prepaid);
        var stays = (await db.AssetAssignments.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.StartDate <= asOf).ToListAsync()).ToLookup(x => x.AssetId);
        var rows = new List<AssetLocationRow>();
        var unassigned = 0;
        foreach (var c in cards)
        {
            var a = c.Asset;
            // Bỏ lần bàn giao chuyển đi ngay trong ngày; đổi người giữ trong cùng nơi sử dụng không phải tăng, giảm.
            var places = new List<(AssetAssignment In, AssetAssignment? Next)>();
            foreach (var x in stays[a.Id].Where(x => x.EndDate != x.StartDate).OrderBy(x => x.StartDate).ThenBy(x => x.CreatedAt))
            {
                if (places.Count > 0 && places[^1].In.Department == x.Department) continue;
                if (places.Count > 0) places[^1] = (places[^1].In, x);
                places.Add((x, null));
            }
            if (places.Count == 0 && c.Disposal is null) unassigned++;
            decimal? quantity = a.Class == AssetClass.FixedAsset ? 1 : a.Quantity;
            var amount = c.Cost;
            foreach (var (stay, next) in places)
            {
                var left = next?.StartDate ?? c.Disposal?.Date;
                if (left < from) continue;
                rows.Add(new AssetLocationRow(stay.Department, a.Id, a.Class, a.Code, a.Name, a.Specs, a.QuantityUnit, stay.DocumentNo, stay.StartDate, quantity,
                    quantity is { } q ? MoneyMath.Round(amount / q, MoneyMath.StorageScale) : null, amount,
                    next is null ? c.Disposal?.Number : next.DocumentNo, left, next is null ? c.Disposal?.Reason : $"Điều chuyển sang {next.Department}", stay.Note));
            }
        }
        return new AssetLocationBook(from, asOf, end, rows.OrderBy(r => r.Department, StringComparer.Ordinal).ThenBy(r => r.InDate).ThenBy(r => r.Code, StringComparer.Ordinal).ToList(), unassigned);
    }

    public async Task<AssetCard> CardAsync(SessionContext ctx, Guid assetId, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var a = await db.LongTermAssets.AsNoTracking().Include(x => x.CostSources).FirstOrDefaultAsync(x => x.Id == assetId && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Thẻ tài sản không tồn tại.");
        var docs = await DocsAsync([a]);
        var costs = a.CostSources.Select(s => (Doc: docs[s.JournalLineId], s.Amount)).Where(x => x.Doc.PostingDate <= asOf).OrderBy(x => x.Doc.DocumentDate).ThenBy(x => x.Doc.Number)
            .Select(x => new AssetCardCost(x.Doc.Number, x.Doc.DocumentDate, x.Doc.Description, x.Amount)).ToList();
        var revalued = (await AssetService.RevaluationsAsync(db, ctx.CompanyId))[a.Id].Where(r => r.Date <= asOf).ToList();
        var numbers = await db.Vouchers.AsNoTracking().Where(v => revalued.Select(r => r.VoucherId).Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Number);
        costs.AddRange(revalued.Where(r => r.CostChange != 0).Select(r => new AssetCardCost(numbers[r.VoucherId], r.Date, "Đánh giá lại tài sản", r.CostChange)));
        var years = await db.FiscalYears.AsNoTracking().Where(y => y.CompanyId == ctx.CompanyId).ToListAsync();
        var wear = new List<AssetCardWear>();
        decimal total = 0;
        if (a.OpeningAccumulated != 0 && a.ScheduleStartDate <= asOf.AddDays(1))
            wear.Add(new AssetCardWear($"Đến {a.ScheduleStartDate.AddDays(-1):dd/MM/yyyy}", a.OpeningAccumulated, total = a.OpeningAccumulated));
        var entries = (await db.DepreciationEntries.AsNoTracking().Where(e => e.AssetId == a.Id && e.VoidedAt == null).ToListAsync()).Select(e => (On: AssetService.PostedOn(e, a), e.Amount)).Where(e => e.On <= asOf);
        int YearOf(DateOnly d) => years.FirstOrDefault(y => y.StartDate <= d && y.EndDate >= d)?.EndDate.Year ?? d.Year;
        // Hao mòn điều chỉnh khi đánh giá lại ghi thành dòng riêng, sau số khấu hao của năm đó.
        foreach (var (_, _, label, amount) in entries.GroupBy(e => YearOf(e.On)).Select(g => (Year: g.Key, Order: 0, Label: $"{g.Key}", Amount: g.Sum(e => e.Amount)))
                     .Concat(revalued.Where(r => r.WearChange != 0).Select((r, i) => (Year: YearOf(r.Date), Order: i + 1, Label: $"Đánh giá lại {r.Date:dd/MM/yyyy}", Amount: r.WearChange))).OrderBy(x => x.Year).ThenBy(x => x.Order).ToList())
            wear.Add(new AssetCardWear(label, amount, total += amount));
        var place = await db.AssetAssignments.AsNoTracking().Where(x => x.AssetId == a.Id && x.StartDate <= asOf).OrderByDescending(x => x.StartDate).ThenByDescending(x => x.CreatedAt).Select(x => x.Department).FirstOrDefaultAsync();
        var gone = (await DisposalsAsync([a], asOf)).GetValueOrDefault(a.Id);
        return new AssetCard(a.Id, a.Code, a.Name, a.Class, a.Status, a.InServiceDate, place, AssetProfile.Of(a), costs, wear, gone?.Number, gone?.Date, gone?.Reason);
    }

    private async Task<(DateOnly From, DateOnly End)> YearAsync(SessionContext ctx, DateOnly asOf)
    {
        var y = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == ctx.CompanyId && x.StartDate <= asOf && x.EndDate >= asOf)
                ?? throw new DomainException(ErrorCodes.PeriodNotFound, $"Chưa khai năm tài chính chứa ngày {asOf:dd/MM/yyyy}.");
        return (y.StartDate, y.EndDate);
    }

    /// <summary>Các thẻ có trên sổ trong khoảng ngày: đã có nguyên giá đến <paramref name="asOf"/> và chưa ghi giảm trước <paramref name="from"/>.</summary>
    private async Task<List<Card>> CardsAsync(SessionContext ctx, DateOnly from, DateOnly asOf, Func<LongTermAsset, bool> pick)
    {
        var assets = (await db.LongTermAssets.AsNoTracking().Include(a => a.CostSources)
            .Where(a => a.CompanyId == ctx.CompanyId && (a.Status == AssetStatus.Active || a.Status == AssetStatus.Disposed) && (a.DisposalDate == null || a.DisposalDate >= from)).ToListAsync()).Where(pick).ToList();
        var docs = await DocsAsync(assets);
        var gone = await DisposalsAsync(assets, asOf);
        var decimals = await (from c in db.Companies join y in db.Currencies on c.FunctionalCurrency equals y.Code where c.Id == ctx.CompanyId select y.DecimalPlaces).FirstAsync();
        var revalued = await AssetService.RevaluationsAsync(db, ctx.CompanyId);
        return assets.Select(a => new Card(a, a.CostSources.Select(s => (Doc: docs[s.JournalLineId], s.Amount)).Where(x => x.Doc.PostingDate <= asOf).OrderBy(x => x.Doc.DocumentDate).ThenBy(x => x.Doc.Number).ToList(), revalued[a.Id].Where(r => r.Date <= asOf).ToList(), gone.GetValueOrDefault(a.Id), decimals))
            .Where(c => c.Docs.Count > 0).ToList();
    }

    private async Task<Dictionary<Guid, Doc>> DocsAsync(List<LongTermAsset> assets)
    {
        var ids = assets.SelectMany(a => a.CostSources).Select(s => s.JournalLineId).ToList();
        return await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                      where ids.Contains(l.Id) select new { l.Id, e.VoucherNumber, v.VoucherDate, l.PostingDate, l.Description, Whole = v.Description }).AsNoTracking()
            .ToDictionaryAsync(x => x.Id, x => new Doc(x.VoucherNumber, x.VoucherDate, x.PostingDate, string.IsNullOrWhiteSpace(x.Description) ? x.Whole : x.Description));
    }

    /// <summary>Lần ghi giảm đã xảy ra đến <paramref name="asOf"/>. Lý do là phần người dùng nhập, bỏ câu mở đầu "Ghi giảm mã –" của phần mềm.</summary>
    private async Task<Dictionary<Guid, Disposal>> DisposalsAsync(List<LongTermAsset> assets, DateOnly asOf)
    {
        var gone = assets.Where(a => a.Status == AssetStatus.Disposed && a.DisposalDate <= asOf).ToList();
        var ids = gone.Select(a => a.DisposalVoucherId).ToList();
        var vouchers = await db.Vouchers.AsNoTracking().Where(v => ids.Contains(v.Id)).Select(v => new { v.Id, v.Number, v.Description }).ToDictionaryAsync(v => v.Id);
        return gone.ToDictionary(a => a.Id, a =>
        {
            var v = a.DisposalVoucherId is { } id ? vouchers.GetValueOrDefault(id) : null;
            var lead = $"Ghi giảm {a.Code} – ";
            return new Disposal(v?.Number, a.DisposalDate!.Value, v?.Description?.StartsWith(lead, StringComparison.Ordinal) == true ? v.Description[lead.Length..] : v?.Description);
        });
    }
}
