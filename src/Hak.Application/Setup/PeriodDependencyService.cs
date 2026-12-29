using Hak.Application.Common;
using Hak.Application.Rules;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

/// <summary>
/// Một bước của việc cuối kỳ. Status: Ok (đã chạy, dữ liệu không đổi sau đó), NotRun (cần chạy mà chưa chạy), Pending (còn chứng từ nguồn chưa xong),
/// Stale (có chứng từ ghi sổ vào kỳ sau lần chạy), Rerun (bước trước đã đổi hoặc chạy sau bước này nên phải chạy lại), NotApplicable (kỳ này không dùng).
/// </summary>
/// <param name="ChangedAfter">Số chứng từ ghi sổ vào kỳ sau lần chạy làm đổi đầu vào của bước; <paramref name="ChangedExample"/> là số của một chứng từ như vậy.</param>
/// <param name="RerunBecause">Tên các bước trước làm bước này phải chạy lại.</param>
/// <param name="Permission">Quyền cần để chạy bước ở màn <paramref name="Screen"/>; <paramref name="CanAct"/>: người đang xem có quyền đó.</param>
public sealed record DependencyStep(int Order, string Code, string Title, string Status, decimal? Amount, string? VoucherNumber, Guid? VoucherId, DateTime? RanAt, string? RanBy,
    int ChangedAfter, string? ChangedExample, IReadOnlyList<string> DependsOn, IReadOnlyList<string> RerunBecause, string Detail, string Screen, string Permission, bool CanAct);

public sealed record PeriodDependencyBoard(Guid PeriodId, int PeriodNo, DateOnly From, DateOnly To, string PeriodStatus, IReadOnlyList<DependencyStep> Steps);

/// <summary>
/// Bảng phụ thuộc việc cuối kỳ (rà soát nhập liệu giai đoạn 3): giá kho, khấu hao, phân bổ trả trước, lương, chi phí chung, giá thành, giá vốn, tỷ giá, thuế, kết chuyển, báo cáo
/// theo thứ tự phụ thuộc thật. Mỗi bước có trạng thái, số tiền, chứng từ của lần chạy, người chạy, số chứng từ ghi sổ sau lần chạy, bước phải chạy lại và quyền cần để chạy.
/// CHỈ ĐỌC: không chạy, không hạch toán gì từ bảng này; người dùng mở đúng màn để chạy lại. Trạng thái thuế và kết chuyển lấy từ bảng kiểm khóa kỳ nên không có cách tính thứ hai.
/// </summary>
public sealed class PeriodDependencyService(HakDbContext db, PeriodCloseChecklistService checklist)
{
    private static readonly string[] Bad = ["NotRun", "Pending", "Stale", "Rerun"];

    private sealed class Step(int order, string code, string title, string screen, string permission, params string[] dependsOn)
    {
        public int Order = order; public string Code = code, Title = title, Screen = screen, Permission = permission; public string[] DependsOn = dependsOn;
        public string Status = "NotApplicable"; public decimal? Amount; public string? VoucherNumber; public Guid? VoucherId; public DateTime? RanAt; public Guid? RanBy;
        public int ChangedAfter; public string? ChangedExample; public List<string> RerunBecause = []; public string Detail = "";
    }

    public async Task<PeriodDependencyBoard> BoardAsync(SessionContext ctx, Guid periodId)
    {
        ctx.Require(Permissions.ReportView);
        var cid = ctx.CompanyId;
        var p = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(x => x.Id == periodId && x.CompanyId == cid)
                ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại trong công ty.");
        var (pStart, pEnd) = (p.StartDate, p.EndDate);
        var check = await checklist.ForPeriodAsync(ctx, periodId);
        Hak.Application.Setup.CloseCheckItem? Item(string code) => check.Items.FirstOrDefault(i => i.Code == code);

        var steps = new List<Step>
        {
            new(1, "STOCK_COSTING", "Tính giá xuất kho", "stock", Permissions.VoucherPost),
            new(2, "DEPRECIATION", "Khấu hao, phân bổ công cụ", "depreciation", Permissions.VoucherPost),
            new(3, "DEFERRED", "Phân bổ chi phí trả trước, doanh thu nhận trước", "deferred", Permissions.VoucherCreate),
            new(4, "PAYROLL", "Lương", "payroll", Permissions.VoucherCreate),
            new(5, "OVERHEAD", "Chia chi phí sản xuất chung", "production", Permissions.VoucherCreate, "DEPRECIATION", "DEFERRED", "PAYROLL"),
            new(6, "PRODUCTION", "Tính giá thành sản xuất", "production", Permissions.VoucherPost, "STOCK_COSTING", "OVERHEAD"),
            new(7, "COGS", "Giá vốn: tính lại giá xuất kho thành phẩm sau giá thành", "stock", Permissions.VoucherPost, "PRODUCTION"),
            new(8, "FX", "Đánh giá lại ngoại tệ", "fx", Permissions.VoucherPost),
            new(9, "VAT", "Khấu trừ thuế GTGT", "vat", Permissions.VoucherCreate),
            new(10, "CLOSING", "Kết chuyển cuối kỳ", "periods", Permissions.VoucherCreate, "STOCK_COSTING", "DEPRECIATION", "DEFERRED", "PAYROLL", "OVERHEAD", "PRODUCTION", "COGS", "FX", "VAT"),
            new(11, "REPORTS", "Báo cáo tài chính của kỳ", "reports", Permissions.ReportView, "CLOSING"),
        };
        Step S(string code) => steps.First(s => s.Code == code);

        // Chứng từ ghi sổ vào kỳ sau một thời điểm, chạm một nhóm tài khoản; không tính các chứng từ của chính lần chạy.
        async Task<(int Count, string? Example)> ChangedAsync(DateTime after, IReadOnlyCollection<Guid> accounts, IReadOnlyCollection<Guid> own, DateOnly? until = null, bool foreignOnly = false)
        {
            if (accounts.Count == 0 && !foreignOnly) return (0, null);
            var end = until ?? pEnd;
            var q = from l in db.JournalLines.AsNoTracking()
                    join e in db.JournalEntries.AsNoTracking() on l.JournalEntryId equals e.Id
                    where l.CompanyId == cid && l.PostingDate >= pStart && l.PostingDate <= end && e.PostedAt > after && !own.Contains(e.VoucherId)
                    select new { l.AccountId, l.ForeignAmount, e.VoucherId, e.VoucherNumber, e.PostedAt };
            q = foreignOnly ? q.Where(x => x.ForeignAmount != null && x.ForeignAmount != 0) : q.Where(x => accounts.Contains(x.AccountId));
            var hits = await q.Select(x => new { x.VoucherId, x.VoucherNumber, x.PostedAt }).Distinct().ToListAsync();
            return (hits.Count, hits.OrderBy(h => h.PostedAt).Select(h => h.VoucherNumber).FirstOrDefault());
        }
        async Task<decimal?> AmountAsync(IEnumerable<Guid?> vouchers)
        {
            var ids = vouchers.Where(v => v is not null).Select(v => v!.Value).ToList();
            return ids.Count == 0 ? null : await db.Vouchers.AsNoTracking().Where(v => ids.Contains(v.Id)).SumAsync(v => v.TotalDebitStored);
        }
        async Task<string?> NumberAsync(Guid? id) => id is { } v ? await db.Vouchers.AsNoTracking().Where(x => x.Id == v).Select(x => x.Number).FirstOrDefaultAsync() : null;
        void Ran(Step s, DateTime at, Guid by, Guid? voucher) { if (s.RanAt is null || at > s.RanAt) { s.RanAt = at; s.RanBy = by; s.VoucherId = voucher ?? s.VoucherId; } }

        // 1. Giá xuất kho (bình quân cuối kỳ): lần tính còn hiệu lực của từng kho; phiếu kho ghi sổ sau lần tính làm giá cũ.
        {
            var s = S("STOCK_COSTING");
            var runs = await db.CostingRuns.AsNoTracking().Where(r => r.CompanyId == cid && r.PeriodId == periodId && r.Status == Hak.Domain.Inventory.CostingRunStatus.Active).ToListAsync();
            var pending = Item("COSTING_PENDING");
            foreach (var r in runs) Ran(s, r.CreatedAt, r.CreatedBy, r.VoucherId);
            if (runs.Count > 0)
            {
                s.Amount = await AmountAsync(runs.Select(r => r.VoucherId));
                foreach (var r in runs)
                {
                    var own = runs.Where(x => x.VoucherId is not null).Select(x => x.VoucherId!.Value).ToList();
                    var hits = await (from d in db.StockDocuments.AsNoTracking()
                                      join e in db.JournalEntries.AsNoTracking() on d.VoucherId equals (Guid?)e.VoucherId
                                      where d.CompanyId == cid && d.WarehouseId == r.WarehouseId && d.PostingDate >= pStart && d.PostingDate <= pEnd && e.PostedAt > r.CreatedAt && !own.Contains(e.VoucherId)
                                      select new { d.Number, e.PostedAt }).ToListAsync();
                    s.ChangedAfter += hits.Count;
                    s.ChangedExample ??= hits.OrderBy(h => h.PostedAt).Select(h => h.Number).FirstOrDefault();
                }
            }
            if (pending is { Severity: not "Ok" }) { s.Status = "NotRun"; s.Detail = pending.Detail; }
            else if (runs.Count > 0) { s.Status = s.ChangedAfter > 0 ? "Stale" : "Ok"; if (s.ChangedAfter > 0) s.Detail = $"Có {s.ChangedAfter} phiếu kho ghi sổ vào kỳ sau lần tính giá: tính lại giá xuất kho của kho đó."; }
            else s.Detail = "Kỳ không có kho tính giá bình quân cuối kỳ cần tính, giá xuất ghi ngay khi xuất.";
        }

        // 2. Khấu hao: lần chạy phủ kỳ; tăng nguyên giá (mua, nâng cấp) ghi sổ sau lần chạy làm số khấu hao cũ.
        {
            var s = S("DEPRECIATION");
            var assetAccounts = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == cid && a.Status == Hak.Domain.Assets.AssetStatus.Active).Select(a => a.AssetAccountId).Distinct().ToListAsync();
            var run = await db.DepreciationRuns.AsNoTracking().Where(r => r.CompanyId == cid && r.Status == Hak.Domain.Assets.DepreciationRunStatus.Active && r.PeriodStart <= pEnd && r.PeriodEnd >= pEnd)
                .OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync();
            if (run is not null)
            {
                Ran(s, run.CreatedAt, run.CreatedBy, run.VoucherId);
                s.Amount = await AmountAsync([run.VoucherId]);
                (s.ChangedAfter, s.ChangedExample) = await ChangedAsync(run.CreatedAt, assetAccounts, run.VoucherId is { } v ? [v] : []);
                s.Status = s.ChangedAfter > 0 ? "Stale" : "Ok";
                if (s.ChangedAfter > 0) s.Detail = "Có chứng từ tăng nguyên giá tài sản ghi sổ vào kỳ sau lần chạy khấu hao: hủy lần chạy rồi chạy lại.";
            }
            else if (assetAccounts.Count > 0) { s.Status = "NotRun"; s.Detail = Item("DEPRECIATION_RUN")?.Detail ?? "Chưa chạy khấu hao kỳ này."; }
            else s.Detail = "Không có tài sản, công cụ đang dùng.";
        }

        // 3. Phân bổ trả trước, nhận trước.
        {
            var s = S("DEFERRED");
            var run = await db.DeferredScheduleRuns.AsNoTracking().Where(r => r.CompanyId == cid && r.PeriodId == periodId && r.Status == Hak.Domain.Management.DeferredRunStatus.Active)
                .OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync();
            var due = Item("DEFERRED_SCHEDULE");
            if (run is not null)
            {
                Ran(s, run.CreatedAt, run.CreatedBy, run.VoucherId);
                s.Amount = await AmountAsync([run.VoucherId]);
                var late = await db.DeferredSchedules.AsNoTracking().Where(x => x.CompanyId == cid && x.Status == Hak.Domain.Management.DeferredScheduleStatus.Active && x.StartDate <= pEnd && x.CreatedAt > run.CreatedAt)
                    .Select(x => x.Number).ToListAsync();
                (s.ChangedAfter, s.ChangedExample) = (late.Count, late.FirstOrDefault());
            }
            if (due is { Severity: not "Ok" }) { s.Status = run is null ? "NotRun" : "Stale"; s.Detail = due.Detail; }
            else if (run is not null) { s.Status = s.ChangedAfter > 0 ? "Stale" : "Ok"; if (s.ChangedAfter > 0) s.Detail = "Có lịch phân bổ lập sau lần chạy: chạy thêm phần còn thiếu của kỳ."; }
            else s.Detail = "Không có lịch phân bổ đến hạn trong kỳ.";
        }

        // 4. Lương: bảng lương của kỳ đã xác nhận.
        {
            var s = S("PAYROLL");
            var runs = await db.InternalPayrollRuns.AsNoTracking().Where(r => r.CompanyId == cid && r.PostingDate >= pStart && r.PostingDate <= pEnd && r.Status != Hak.Domain.Payroll.PayrollRunStatus.Cancelled).ToListAsync();
            foreach (var r in runs.Where(r => r.ConfirmedAt is not null)) Ran(s, r.ConfirmedAt!.Value, r.ConfirmedBy ?? r.CreatedBy, null);
            var open = runs.Where(r => r.ConfirmedAt is null).Select(r => r.Number).ToList();
            if (open.Count > 0) { s.Status = "Pending"; s.Detail = $"Bảng lương chưa xác nhận: {string.Join(", ", open.Take(5))}."; }
            else if (runs.Count > 0) s.Status = "Ok";
            else s.Detail = "Kỳ không có bảng lương lập trong phần mềm.";
        }

        // 5. Chia chi phí sản xuất chung: cách chia của kỳ và chứng từ chuyển; chi phí ghi sổ vào tài khoản được chia sau đó làm cách chia cũ.
        var production = await db.CostObjects.AsNoTracking().Where(c => c.CompanyId == cid && c.IsActive).Select(c => new { c.Id, c.Code, c.WipAccountId }).ToListAsync();
        {
            var s = S("OVERHEAD");
            var alloc = await db.OverheadAllocations.AsNoTracking().Include(x => x.Accounts).FirstOrDefaultAsync(x => x.CompanyId == cid && x.PeriodId == periodId);
            if (alloc is not null)
            {
                var live = (await SourceKeys.ResolveAsync(db, cid, ClosingService.ProductionSourceSystem, periodId.ToString())).Live;
                var posted = live is null ? null : await db.JournalEntries.AsNoTracking().Where(e => e.VoucherId == live.Id).Select(e => (DateTime?)e.PostedAt).FirstOrDefaultAsync();
                Ran(s, posted ?? alloc.CreatedAt, alloc.CreatedBy, live?.Id);
                s.Amount = live is null ? null : await AmountAsync([live.Id]);
                (s.ChangedAfter, s.ChangedExample) = await ChangedAsync(s.RanAt!.Value, alloc.Accounts.Where(a => !a.IsBasis).Select(a => a.AccountId).ToList(), live is null ? [] : [live.Id]);
                s.Status = live is null || posted is null ? "NotRun" : s.ChangedAfter > 0 ? "Stale" : "Ok";
                s.Detail = live is null ? "Đã khai cách chia nhưng chưa lập chứng từ chuyển chi phí." : posted is null ? $"Chứng từ chuyển chi phí {live.Number} chưa ghi sổ."
                         : s.ChangedAfter > 0 ? "Có chi phí ghi vào tài khoản được chia sau khi chia: đảo chứng từ chuyển rồi chia lại." : "";
            }
            else s.Detail = production.Count == 0 ? "Công ty không khai đối tượng tính giá thành." : "Kỳ chưa khai cách chia chi phí chung cho nhiều đối tượng.";
        }

        // 6. Giá thành: lần tính còn hiệu lực của từng đối tượng; chi phí ghi sổ vào dở dang sau lần tính làm giá cũ.
        var productionRuns = await db.ProductionCostRuns.AsNoTracking().Where(r => r.CompanyId == cid && r.PeriodId == periodId && r.Status == Hak.Domain.Production.ProductionRunStatus.Active).ToListAsync();
        {
            var s = S("PRODUCTION");
            foreach (var r in productionRuns) Ran(s, r.CreatedAt, r.CreatedBy, r.VoucherId);
            if (productionRuns.Count > 0)
            {
                s.Amount = productionRuns.Sum(r => r.ActualCost);
                var own = productionRuns.Where(r => r.VoucherId is not null).Select(r => r.VoucherId!.Value).ToList();
                foreach (var r in productionRuns)
                {
                    var wip = production.FirstOrDefault(c => c.Id == r.CostObjectId)?.WipAccountId;
                    if (wip is null) continue;
                    var (n, ex) = await ChangedAsync(r.CreatedAt, [wip.Value], own);
                    s.ChangedAfter += n; s.ChangedExample ??= ex;
                }
            }
            var open = Item("PRODUCTION_COST");
            if (open is { Severity: not "Ok" }) { s.Status = productionRuns.Count == 0 ? "NotRun" : s.ChangedAfter > 0 ? "Stale" : "NotRun"; s.Detail = open.Detail; }
            else if (productionRuns.Count > 0) { s.Status = s.ChangedAfter > 0 ? "Stale" : "Ok"; if (s.ChangedAfter > 0) s.Detail = "Có chi phí ghi vào dở dang sau lần tính giá thành: hủy lần tính rồi tính lại."; }
            else s.Detail = production.Count == 0 ? "Công ty không khai đối tượng tính giá thành." : "Kỳ không có chi phí dở dang cần tính giá thành.";
            // Tính giá thành phân bước: công đoạn trước phải tính trước công đoạn nhận bán thành phẩm của nó; tính ngược thứ tự thì công đoạn sau phải tính lại.
            var steps2 = await Hak.Application.Production.ProductionCostService.StepLinksAsync(db, cid, pStart, pEnd);
            if (steps2.Count > 0)
            {
                var runAt = productionRuns.ToDictionary(r => r.CostObjectId, r => r.CreatedAt);
                var wrong = steps2.Where(l => runAt.TryGetValue(l.Downstream.Id, out var down) && (!runAt.TryGetValue(l.Upstream.Id, out var up) || up > down)).ToList();
                var order = "Thứ tự công đoạn: " + string.Join("; ", steps2.Select(l => $"{l.Upstream.Code} trước {l.Downstream.Code}")) + ".";
                if (wrong.Count > 0) { s.Status = "Rerun"; s.RerunBecause.AddRange(wrong.Select(l => $"Giá thành {l.Upstream.Code}").Distinct()); }
                s.Detail = string.IsNullOrEmpty(s.Detail) ? order : $"{s.Detail} {order}";
            }
        }

        // 7. Giá vốn: kho tính giá bình quân cuối kỳ phải tính lại sau khi giá thành nhập kho thành phẩm.
        {
            var s = S("COGS"); var stock = S("STOCK_COSTING"); var prod = S("PRODUCTION");
            if (prod.RanAt is not null && stock.RanAt is not null)
            {
                (s.RanAt, s.RanBy) = (stock.RanAt, stock.RanBy);
                s.Status = prod.RanAt > stock.RanAt ? "Rerun" : "Ok";
                if (s.Status == "Rerun") { s.RerunBecause.Add(prod.Title); s.Detail = "Giá thành tính sau lần tính giá xuất kho: tính lại giá xuất kho để giá vốn hàng bán dùng giá thành mới."; }
            }
            else s.Detail = prod.RanAt is null ? "Kỳ chưa có lần tính giá thành." : "Giá vốn ghi ngay khi xuất kho (không có kho tính giá bình quân cuối kỳ).";
        }

        // 8. Đánh giá lại ngoại tệ: lần đánh giá trong kỳ; phát sinh ngoại tệ ghi sổ đến ngày đánh giá sau lần chạy làm số cũ.
        {
            var s = S("FX");
            var run = await db.FxRevaluationRuns.AsNoTracking().Where(r => r.CompanyId == cid && r.Status == Hak.Domain.Fx.FxRunStatus.Active && r.RevaluationDate >= pStart && r.RevaluationDate <= pEnd)
                .OrderByDescending(r => r.RevaluationDate).FirstOrDefaultAsync();
            var due = Item("FX_REVALUATION");
            if (run is not null)
            {
                Ran(s, run.CreatedAt, run.CreatedBy, run.VoucherId);
                s.Amount = await AmountAsync([run.VoucherId]);
                (s.ChangedAfter, s.ChangedExample) = await ChangedAsync(run.CreatedAt, [], run.VoucherId is { } v ? [v] : [], run.RevaluationDate, foreignOnly: true);
                s.Status = s.ChangedAfter > 0 ? "Stale" : "Ok";
                if (s.ChangedAfter > 0) s.Detail = "Có phát sinh ngoại tệ ghi sổ sau lần đánh giá lại: hủy lần đánh giá rồi đánh giá lại.";
            }
            else if (due is { Severity: not "Ok" }) { s.Status = "NotRun"; s.Detail = due.Detail; }
            else s.Detail = "Kỳ không bắt buộc đánh giá lại ngoại tệ.";
        }

        // 9. Thuế GTGT và 10. Kết chuyển: theo bảng kiểm khóa kỳ.
        {
            var s = S("VAT"); var vat = Item("VAT_OFFSET");
            if (vat is not null) { s.Status = vat.Severity == "Ok" ? (vat.Count == 0 && vat.Amount is null && vat.Detail.StartsWith("Không áp dụng") ? "NotApplicable" : "Ok") : "NotRun"; s.Amount = vat.Amount; s.Detail = vat.Detail; }
        }
        {
            var s = S("CLOSING"); var cls = Item("CLOSING_VOUCHER");
            var live = (await SourceKeys.ResolveAsync(db, cid, ClosingService.SourceSystem, periodId.ToString())).Live;
            if (live is not null)
            {
                var posted = await db.JournalEntries.AsNoTracking().Where(e => e.VoucherId == live.Id).Select(e => new { e.PostedAt, e.PostedBy }).FirstOrDefaultAsync();
                if (posted is not null) Ran(s, posted.PostedAt, posted.PostedBy, live.Id);
                s.VoucherId = live.Id; s.Amount = await AmountAsync([live.Id]);
            }
            s.Status = cls is null ? "NotApplicable" : cls.Severity == "Ok" ? "Ok" : live is not null && s.RanAt is not null ? "Stale" : "NotRun";
            s.Detail = cls?.Detail ?? "";
        }

        // Lan truyền: bước đã chạy mà bước trước còn dở, đã đổi, hoặc chạy sau nó thì phải chạy lại.
        foreach (var s in steps.OrderBy(x => x.Order))
        {
            foreach (var d in s.DependsOn.Select(S))
            {
                var upstreamChanged = Bad.Contains(d.Status) || (d.RanAt is not null && s.RanAt is not null && d.RanAt > s.RanAt);
                if (upstreamChanged && (s.Status == "Ok" || s.Status == "Stale" || s.Status == "Rerun") && !s.RerunBecause.Contains(d.Title)) s.RerunBecause.Add(d.Title);
            }
            if (s.RerunBecause.Count > 0 && s.Status == "Ok") s.Status = "Rerun";
            if (s.Code == "REPORTS")
            {
                var closing = S("CLOSING");
                s.Status = closing.Status == "Ok" && closing.RerunBecause.Count == 0 ? "Ok" : closing.Status == "NotApplicable" ? "NotApplicable" : "Rerun";
                if (s.Status == "Rerun" && !s.RerunBecause.Contains(closing.Title)) s.RerunBecause.Add(closing.Title);
                s.Detail = s.Status == "Ok" ? "" : "Xem, in lại báo cáo sau khi kết chuyển xong và các bước trước không còn phải chạy lại.";
            }
        }

        foreach (var s in steps.Where(s => s.VoucherId is not null)) s.VoucherNumber = await NumberAsync(s.VoucherId);
        var people = steps.Where(s => s.RanBy is not null).Select(s => s.RanBy!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return new PeriodDependencyBoard(p.Id, p.PeriodNo, pStart, pEnd, p.Status.ToString(), steps.OrderBy(s => s.Order).Select(s => new DependencyStep(s.Order, s.Code, s.Title, s.Status, s.Amount,
            s.VoucherNumber, s.VoucherId, s.RanAt, s.RanBy is { } by ? names.GetValueOrDefault(by) : null, s.ChangedAfter, s.ChangedExample,
            s.DependsOn.Select(d => S(d).Title).ToList(), s.RerunBecause, s.Detail, s.Screen, s.Permission, ctx.Permissions.Contains(s.Permission))).ToList());
    }
}
