using Hak.Application.Security;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

/// <summary>Một phần chi phí đã ghi sổ của một thẻ. Group: TSCĐ, CCDC, Chi phí trả trước, Chưa phân loại.</summary>
public sealed record ExpenseDetailRow(Guid AssetId, string AssetCode, string AssetName, string Group, DateOnly PeriodStart, DateOnly PostingDate, bool IsDisposal, Guid ExpenseAccountId, string AccountCode, string AccountName, string? Label,
    Guid? CostCenterId, string? CostCenterCode, bool CenterKnown, decimal Amount, Guid? VoucherId, string? VoucherNumber);

public sealed record AssetReconcilePart(string Group, decimal RegisterBalance);

/// <summary>Số trên sổ của một thẻ tại một tài khoản. MissingSource: thẻ đang dùng không gắn chứng từ nguyên giá.</summary>
public sealed record AssetReconcileCard(Guid AssetId, string Code, string Name, string Group, decimal RegisterBalance, decimal SourceAmount, bool MissingSource);

/// <summary>Bút toán trên tài khoản không do phân hệ tài sản sinh ra và chưa gắn vào thẻ nào (nguồn chưa gắn thẻ, bút toán tay).</summary>
public sealed record AssetUnlinkedLine(Guid VoucherId, string VoucherNumber, DateOnly PostingDate, string? Description, decimal Amount);

public sealed record AssetReconcileDetail(IReadOnlyList<AssetReconcileCard> Cards, IReadOnlyList<AssetUnlinkedLine> Unlinked);

/// <summary>
/// Cầu nối một tài khoản trong khoảng ngày, theo nhóm thẻ, tính từ thẻ: Đầu kỳ + Tăng − Giảm − Phân bổ ± Điều chỉnh = Cuối kỳ. Số mang dấu nợ dương (tài khoản hao mòn âm).
/// Gap là phần các cột không giải thích được, phải bằng 0.
/// </summary>
public sealed record AssetRollForwardRow(Guid AccountId, string AccountCode, string Group, decimal Opening, decimal Increase, decimal Decrease, decimal Allocation, decimal Adjustment, decimal Closing, decimal Gap);

public sealed partial class AssetService
{
    private sealed record SplitRow(LongTermAsset Asset, DepreciationEntry Entry, DepreciationEntrySplit Split, DateOnly PostedOn, Guid? CostCenterId, bool CenterKnown, Guid? VoucherId);

    /// <summary>
    /// Các phần chi phí đã ghi sổ trong khoảng ngày. Dòng cũ chưa lưu trung tâm chỉ lấy lại từ bút toán khi cùng tài khoản, diễn giải và số tiền chỉ có một trung tâm;
    /// không suy từ cách chia đang khai.
    /// </summary>
    private async Task<List<SplitRow>> SplitRowsAsync(Guid companyId, DateOnly fromDate, DateOnly toDate)
    {
        var rows = await (from sp in db.DepreciationEntrySplits join e in db.DepreciationEntries on sp.EntryId equals e.Id join t in db.LongTermAssets on e.AssetId equals t.Id
                          let postedOn = e.IsDisposal && t.DisposalDate != null ? t.DisposalDate.Value : e.PeriodEnd
                          where sp.CompanyId == companyId && e.VoidedAt == null && postedOn >= fromDate && postedOn <= toDate
                          select new { sp, e, t }).AsNoTracking().ToListAsync();
        var runIds = rows.Where(r => r.e.RunId != null).Select(r => r.e.RunId!.Value).Distinct().ToList();
        var runs = await db.DepreciationRuns.AsNoTracking().Where(r => runIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.VoucherId);
        Guid? VoucherOf(DepreciationEntry e, LongTermAsset a) => e.IsDisposal ? a.DisposalVoucherId : e.RunId is { } id ? runs.GetValueOrDefault(id) : null;

        var old = rows.Where(r => !r.sp.CenterRecorded).Select(r => VoucherOf(r.e, r.t)).OfType<Guid>().Distinct().ToList();
        var lines = (await (from l in db.JournalLines join j in db.JournalEntries on l.JournalEntryId equals j.Id where old.Contains(j.VoucherId) && l.Side == Side.Debit
                            select new { j.VoucherId, l.AccountId, l.Amount, l.Description, l.CostCenterId }).AsNoTracking().ToListAsync()).ToLookup(l => l.VoucherId);

        return rows.Select(r =>
        {
            var voucher = VoucherOf(r.e, r.t);
            if (r.sp.CenterRecorded) return new SplitRow(r.t, r.e, r.sp, PostedOn(r.e, r.t), r.sp.CostCenterId, true, voucher);
            var head = r.e.IsDisposal ? $"Khấu hao tháng ghi giảm {r.t.Code}" : $"{(r.t.Class == AssetClass.FixedAsset ? "Khấu hao" : "Phân bổ")} {r.t.Code} {r.e.PeriodStart:MM/yyyy}";
            var text = r.sp.Label is null ? head : $"{head} – {r.sp.Label}";
            var centers = voucher is { } v ? lines[v].Where(l => l.AccountId == r.sp.ExpenseAccountId && l.Amount == r.sp.Amount && l.Description == text).Select(l => l.CostCenterId).Distinct().ToList() : [];
            return new SplitRow(r.t, r.e, r.sp, PostedOn(r.e, r.t), centers.Count == 1 ? centers[0] : null, centers.Count == 1, voucher);
        }).ToList();
    }

    private async Task<Dictionary<Guid, string>> CenterCodesAsync(Guid companyId)
        => await db.CostCenters.AsNoTracking().Where(c => c.CompanyId == companyId).ToDictionaryAsync(c => c.Id, c => c.Code);

    /// <summary>Chi phí khấu hao / phân bổ đã ghi sổ theo tài khoản chi phí, bộ phận và trung tâm chi phí trong khoảng ngày, tính theo ngày ghi sổ (cuối kỳ của lần chạy, hoặc ngày ghi giảm) nên hai khoảng nối nhau không cộng trùng; không tính các dòng đã hủy.</summary>
    public async Task<IReadOnlyList<ExpenseAllocationRow>> ExpenseAllocationAsync(SessionContext ctx, DateOnly fromDate, DateOnly toDate)
        => (await ExpenseDetailAsync(ctx, fromDate, toDate))
            .GroupBy(r => (r.ExpenseAccountId, r.AccountCode, r.AccountName, r.Label, r.CostCenterId, r.CostCenterCode, r.CenterKnown))
            .OrderBy(g => g.Key.AccountCode, StringComparer.Ordinal).ThenBy(g => g.Key.Label, StringComparer.Ordinal).ThenBy(g => g.Key.CostCenterCode, StringComparer.Ordinal).ThenBy(g => g.Key.CenterKnown)
            .Select(g => new ExpenseAllocationRow(g.Key.ExpenseAccountId, g.Key.AccountCode, g.Key.AccountName, g.Key.Label, g.Sum(r => r.Amount), g.Key.CostCenterId, g.Key.CostCenterCode, g.Key.CenterKnown)).ToList();

    public async Task<IReadOnlyList<ExpenseDetailRow>> ExpenseDetailAsync(SessionContext ctx, DateOnly fromDate, DateOnly toDate)
    {
        ctx.Require(Permissions.ReportView);
        var rows = await SplitRowsAsync(ctx.CompanyId, fromDate, toDate);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).Select(a => new { a.Id, a.Code, a.Name }).ToDictionaryAsync(a => a.Id);
        var centers = await CenterCodesAsync(ctx.CompanyId);
        var voucherIds = rows.Select(r => r.VoucherId).OfType<Guid>().Distinct().ToList();
        var numbers = await db.Vouchers.AsNoTracking().Where(v => voucherIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Number);
        var info = await InfoAsync(db, ctx.CompanyId);
        return rows.Select(r =>
        {
            var account = accounts[r.Split.ExpenseAccountId];
            // Loại lưu lúc ghi sổ; dòng cũ lấy phiên bản tại ngày ghi sổ, thẻ chưa từng phân loại thì để chưa phân loại.
            var kind = r.Split.AllocationKind ?? info.At(r.Asset, r.PostedOn).AllocationKind;
            return new ExpenseDetailRow(r.Asset.Id, r.Asset.Code, r.Asset.Name, GroupName(r.Asset.Class, kind), r.Entry.PeriodStart, r.PostedOn, r.Entry.IsDisposal, account.Id, account.Code, account.Name, r.Split.Label,
                r.CostCenterId, r.CostCenterId is { } c ? centers.GetValueOrDefault(c) : null, r.CenterKnown, r.Split.Amount, r.VoucherId, r.VoucherId is { } v ? numbers.GetValueOrDefault(v) : null);
        }).OrderBy(r => r.PostingDate).ThenBy(r => r.AssetCode, StringComparer.Ordinal).ThenBy(r => r.AccountCode, StringComparer.Ordinal).ThenBy(r => r.Label, StringComparer.Ordinal).ThenBy(r => r.CostCenterCode, StringComparer.Ordinal).ToList();
    }

    /// <summary>Chi tiết một tài khoản ở bảng đối chiếu: số từng thẻ (hai thẻ lệch bù trừ nhau vẫn thấy), thẻ thiếu nguồn, và bút toán chưa gắn thẻ.</summary>
    public async Task<AssetReconcileDetail> ReconcileDetailAsync(SessionContext ctx, Guid accountId, DateOnly asOf)
    {
        ctx.Require(Permissions.ReportView);
        var books = await OnBooksAsync(ctx.CompanyId, asOf);
        var info = await InfoAsync(db, ctx.CompanyId);
        var sourceIds = books.SelectMany(b => b.Asset.CostSources.Select(s => s.JournalLineId)).ToList();
        var dated = await db.JournalLines.AsNoTracking().Where(l => sourceIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.PostingDate);
        var cards = books.Where(b => b.OnBooks && (b.Asset.AssetAccountId == accountId || b.Asset.AccumulatedAccountId == accountId)).Select(b =>
        {
            var a = b.Asset;
            var value = a.AccumulatedAccountId == accountId ? -b.Accumulated : a.AccumulatedAccountId is null ? b.Cost - b.Accumulated : b.Cost;
            return new AssetReconcileCard(a.Id, a.Code, a.Name, GroupName(a.Class, info.At(a, asOf).AllocationKind), value,
                a.AssetAccountId == accountId ? a.CostSources.Where(s => dated[s.JournalLineId] <= asOf).Sum(s => s.Amount) : 0, a.CostSources.Count == 0);
        }).OrderBy(c => c.Code, StringComparer.Ordinal).ToList();

        var improvements = await (from x in db.AssetImprovementSources join i in db.AssetImprovements on x.ImprovementId equals i.Id where i.CompanyId == ctx.CompanyId && i.VoidedAt == null select x.JournalLineId).ToListAsync();
        var linked = sourceIds.Concat(improvements).ToHashSet();
        var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                           where l.CompanyId == ctx.CompanyId && l.AccountId == accountId && l.PostingDate <= asOf && v.SourceSystem != AssetSource
                           select new { l.Id, VoucherId = v.Id, e.VoucherNumber, l.PostingDate, l.Description, Whole = v.Description, l.Side, l.Amount }).AsNoTracking().ToListAsync();
        var unlinked = lines.Where(l => !linked.Contains(l.Id)).OrderBy(l => l.PostingDate).ThenBy(l => l.VoucherNumber, StringComparer.Ordinal)
            .Select(l => new AssetUnlinkedLine(l.VoucherId, l.VoucherNumber, l.PostingDate, l.Description ?? l.Whole, l.Side == Side.Debit ? l.Amount : -l.Amount)).ToList();
        return new AssetReconcileDetail(cards, unlinked);
    }

    public async Task<IReadOnlyList<AssetRollForwardRow>> RollForwardAsync(SessionContext ctx, DateOnly fromDate, DateOnly toDate)
    {
        ctx.Require(Permissions.ReportView);
        if (toDate < fromDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày cuối phải từ ngày đầu trở đi.");
        var start = fromDate.AddDays(-1);
        var opening = (await OnBooksAsync(ctx.CompanyId, start)).Where(x => x.OnBooks).ToDictionary(x => x.Asset.Id);
        var closing = await OnBooksAsync(ctx.CompanyId, toDate);
        var history = await HistoryAsync(db, ctx.CompanyId);
        var entries = (await ActiveEntriesAsync(ctx.CompanyId)).ToLookup(e => e.AssetId);
        var info = await InfoAsync(db, ctx.CompanyId);
        var sourceIds = closing.SelectMany(b => b.Asset.CostSources.Select(s => s.JournalLineId)).ToList();
        var dated = await db.JournalLines.AsNoTracking().Where(l => sourceIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.PostingDate);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id, a => a.Code);

        var rows = new Dictionary<(Guid Account, string Group), decimal[]>();   // đầu, tăng, giảm, phân bổ, điều chỉnh, cuối
        void Add(Guid account, string group, params decimal[] values)
        {
            if (values.All(v => v == 0)) return;
            if (!rows.TryGetValue((account, group), out var row)) rows[(account, group)] = row = new decimal[6];
            for (var i = 0; i < 6; i++) row[i] += values[i];
        }
        foreach (var (a, onBooks, cost, accumulated) in closing)
        {
            if (a.DisposalDate is { } gone && gone <= start) continue;
            var disposed = a.DisposalDate is { } d && d <= toDate;
            var (openCost, openWear) = opening.TryGetValue(a.Id, out var o) ? (o.Cost, o.Accumulated) : (0m, 0m);
            var increase = a.CostSources.Where(s => dated[s.JournalLineId] > start && dated[s.JournalLineId] <= toDate).Sum(s => s.Amount);
            var costChange = history[a.Id].CostTo(toDate) - history[a.Id].CostTo(start);
            var wearChange = history[a.Id].WearTo(toDate) - history[a.Id].WearTo(start);
            var brought = a.ScheduleStartDate > start.AddDays(1) && a.ScheduleStartDate <= toDate.AddDays(1) ? a.OpeningAccumulated : 0;
            var charged = entries[a.Id].Where(e => PostedOn(e, a) > start && PostedOn(e, a) <= toDate).Sum(e => e.Amount);
            // Giá trị bỏ khỏi sổ khi ghi giảm: tính từ chính thẻ tại ngày giảm, không lấy số cân đối.
            var goneCost = disposed ? a.CostSources.Where(s => dated[s.JournalLineId] <= toDate).Sum(s => s.Amount) + history[a.Id].CostTo(toDate) : 0;
            var goneWear = disposed ? history[a.Id].WearTo(toDate) + (a.ScheduleStartDate <= toDate.AddDays(1) ? a.OpeningAccumulated : 0) + entries[a.Id].Where(e => PostedOn(e, a) <= toDate).Sum(e => e.Amount) : 0;
            var group = GroupName(a.Class, info.At(a, toDate).AllocationKind);
            var (endCost, endWear) = onBooks ? (cost, accumulated) : (0m, 0m);
            if (a.AccumulatedAccountId is { } worn)
            {
                Add(a.AssetAccountId, group, openCost, increase, goneCost, 0, costChange, endCost);
                Add(worn, group, -openWear, -brought, -goneWear, charged, -wearChange, -endWear);
            }
            else
                Add(a.AssetAccountId, group, openCost - openWear, increase - brought, goneCost - goneWear, charged, costChange - wearChange, endCost - endWear);
        }
        // Tài khoản hao mòn: phân bổ làm số dư (âm) tăng thêm nên cột Phân bổ bị trừ giống tài khoản giá trị.
        return rows.OrderBy(r => accounts[r.Key.Account], StringComparer.Ordinal).ThenBy(r => r.Key.Group, StringComparer.Ordinal).Select(r =>
        {
            var v = r.Value;
            return new AssetRollForwardRow(r.Key.Account, accounts[r.Key.Account], r.Key.Group, v[0], v[1], v[2], v[3], v[4], v[5], v[0] + v[1] - v[2] - v[3] + v[4] - v[5]);
        }).ToList();
    }
}
