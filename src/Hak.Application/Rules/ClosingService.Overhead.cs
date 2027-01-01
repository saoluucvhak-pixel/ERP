using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Production;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Production;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Rules;

/// <param name="Weight">Hệ số, tỷ lệ % hoặc số giờ do người dùng nhập; chỉ dùng với tiêu thức nhập tay.</param>
public sealed record OverheadShareInput(Guid CostObjectId, decimal? Weight = null);

/// <param name="AccountIds">Các tài khoản chi phí sản xuất chung cần chia (627x).</param>
/// <param name="BasisAccountIds">Tài khoản vật liệu trực tiếp hoặc nhân công trực tiếp làm căn cứ, mỗi tài khoản chuyển về một đối tượng. Trống thì phần mềm tự lấy theo phiếu xuất kho, bảng lương.</param>
public sealed record OverheadAllocationInput(OverheadBasis Basis, IReadOnlyList<Guid> AccountIds, IReadOnlyList<OverheadShareInput> Shares, IReadOnlyList<Guid>? BasisAccountIds = null, string? Note = null);

public sealed record OverheadAccountOption(Guid Id, string Code, string Name, decimal Balance, string TargetCode);
public sealed record OverheadObjectOption(Guid Id, string Code, string Name, string WipCode);
/// <summary>Dữ liệu để mở màn phân bổ: các tài khoản nguồn của bước chuyển chi phí sản xuất, các đối tượng và cách phân bổ đang lưu của kỳ (nếu có).</summary>
public sealed record OverheadOptions(Guid PeriodId, IReadOnlyList<OverheadAccountOption> Accounts, IReadOnlyList<OverheadObjectOption> Objects, OverheadAllocationInput? Current,
    Guid? VoucherId, string? VoucherNumber, string? VoucherStatus);

public sealed record OverheadObjectShare(Guid CostObjectId, string Code, string Name, string WipCode, decimal Weight, decimal Percent, decimal Amount);
public sealed record OverheadCell(Guid CostObjectId, decimal Amount);
public sealed record OverheadAccountRow(Guid AccountId, string Code, string Name, decimal Amount, IReadOnlyList<OverheadCell> Parts);
/// <summary>Bảng phân bổ trước khi ghi. Tổng các phần của mỗi tài khoản đúng bằng số dư tài khoản đó. Fingerprint gửi kèm khi lưu.</summary>
public sealed record OverheadPreview(OverheadBasis Basis, IReadOnlyList<OverheadObjectShare> Objects, IReadOnlyList<OverheadAccountRow> Accounts, decimal Total, IReadOnlyList<string> Notes, string Fingerprint);

public sealed partial class ClosingService
{
    /// <summary>Cách chia đang áp dụng khi dựng bút toán: tài khoản được chia và trọng số của từng tài khoản dở dang. Weights chỉ tính khi thật sự có số phải chia.</summary>
    private sealed record OverheadPlan(HashSet<Guid> Accounts, HashSet<Guid> Targets, Func<Task<IReadOnlyList<(Guid Wip, decimal Weight)>>> Weights);

    /// <summary>Một phần chi phí đi từ tài khoản nguồn sang tài khoản nhận (Nợ dương).</summary>
    private readonly record struct ClosingMove(Guid Source, Guid Target, decimal Amount);

    public async Task<OverheadOptions> OverheadOptionsAsync(SessionContext ctx, Guid periodId)
    {
        ctx.Require(Permissions.VoucherView);
        var period = await PeriodAsync(ctx, periodId);
        var objects = await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == ctx.CompanyId).OrderBy(o => o.Code).ToListAsync();
        var wip = objects.Select(o => o.WipAccountId).ToHashSet();
        var sets = await ActiveSetsAsync(db, ctx.CompanyId, period);
        var steps = sets.Count == 1 ? sets[0].Steps.Where(x => wip.Contains(x.TargetAccountId)).ToList() : [];
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id);
        var sources = new List<OverheadAccountOption>();
        var balances = await BalancesAsync(db, ctx.CompanyId, period.EndDate);
        foreach (var step in steps)
            sources.AddRange((await SourceAccountsAsync(db, ctx.CompanyId, [step])).Where(a => !wip.Contains(a.Key))
                .Select(a => new OverheadAccountOption(a.Key, a.Value, accounts[a.Key].Name, balances.GetValueOrDefault(a.Key), accounts[step.TargetAccountId].Code)));
        var saved = await db.OverheadAllocations.AsNoTracking().Include(x => x.Accounts).Include(x => x.Shares).FirstOrDefaultAsync(x => x.CompanyId == ctx.CompanyId && x.PeriodId == periodId);
        var live = await LiveProductionVoucherAsync(ctx.CompanyId, periodId);
        return new OverheadOptions(periodId, sources.OrderBy(a => a.Code, StringComparer.Ordinal).ToList(),
            objects.Select(o => new OverheadObjectOption(o.Id, o.Code, o.Name, accounts[o.WipAccountId].Code)).ToList(),
            saved is null ? null : InputOf(saved), live?.Id, live?.Number, live?.Status.ToString());
    }

    public async Task<OverheadPreview> PreviewOverheadAsync(SessionContext ctx, Guid periodId, OverheadAllocationInput input)
    {
        ctx.Require(Permissions.VoucherView);
        return await OverheadPreviewAsync(ctx.CompanyId, await PeriodAsync(ctx, periodId), input);
    }

    /// <summary>
    /// Lưu cách phân bổ của kỳ rồi lập chứng từ chuyển chi phí sản xuất (nháp) theo cách đó, trong cùng một giao dịch. Chứng từ đi tiếp quy trình duyệt, ghi sổ như mọi chứng từ kết chuyển.
    /// </summary>
    public async Task<Voucher> AllocateOverheadAsync(SessionContext ctx, Guid periodId, OverheadAllocationInput input, string fingerprint)
    {
        ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var period = await PeriodAsync(ctx, periodId);
            if (period.Status == PeriodStatus.Locked) throw new DomainException(ErrorCodes.PeriodLocked, $"Kỳ {period.StartDate:MM/yyyy} đã khóa sổ.");
            await RequireNoProductionVoucherAsync(ctx.CompanyId, periodId);
            var preview = await OverheadPreviewAsync(ctx.CompanyId, period, input);
            if (preview.Fingerprint != fingerprint)
                throw new DomainException(ErrorCodes.ConcurrencyConflict, "Chi phí hoặc số tiêu thức đã đổi sau khi xem trước; xem trước lại rồi mới lập chứng từ.");
            if (preview.Total == 0 && preview.Accounts.All(a => a.Amount == 0)) throw new DomainException(ErrorCodes.VoucherNoLines, "Các tài khoản đã chọn không còn số dư phải phân bổ.");
            await RemovePlanAsync(ctx.CompanyId, periodId);
            var plan = new OverheadAllocation
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, PeriodId = periodId, Basis = input.Basis, Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(), CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            };
            db.OverheadAllocations.Add(plan);
            db.AddRange(input.AccountIds.Distinct().Select(a => new OverheadAllocationAccount { Id = Ids.New(), CompanyId = ctx.CompanyId, AllocationId = plan.Id, AccountId = a }));
            db.AddRange((input.BasisAccountIds ?? []).Distinct().Select(a => new OverheadAllocationAccount { Id = Ids.New(), CompanyId = ctx.CompanyId, AllocationId = plan.Id, AccountId = a, IsBasis = true }));
            db.AddRange(preview.Objects.Select(o => new OverheadAllocationShare { Id = Ids.New(), CompanyId = ctx.CompanyId, AllocationId = plan.Id, CostObjectId = o.CostObjectId, Weight = MoneyMath.Round(o.Weight, MoneyMath.StorageScale) }));
            await audit.AppendAsync(ctx.CompanyId, ctx, "closing.overhead_allocation", "overhead_allocation", plan.Id.ToString(),
                new { period = period.StartDate, basis = input.Basis.ToString(), preview.Total, objects = preview.Objects.Select(o => new { o.Code, o.Weight, o.Amount }), accounts = preview.Accounts.Select(a => new { a.Code, a.Amount }) });
            await db.SaveChangesAsync();
            return await GenerateAsync(ctx, periodId, production: true);
        });
    }

    /// <summary>Bỏ cách phân bổ của kỳ: các tài khoản chuyển trọn về đích ghi trong bộ quy tắc kết chuyển.</summary>
    public async Task ClearOverheadAsync(SessionContext ctx, Guid periodId)
    {
        ctx.Require(Permissions.VoucherCreate);
        await db.InTransactionAsync(async () =>
        {
            var period = await PeriodAsync(ctx, periodId);
            if (period.Status == PeriodStatus.Locked) throw new DomainException(ErrorCodes.PeriodLocked, $"Kỳ {period.StartDate:MM/yyyy} đã khóa sổ.");
            await RequireNoProductionVoucherAsync(ctx.CompanyId, periodId);
            if (!await RemovePlanAsync(ctx.CompanyId, periodId)) throw new DomainException(ErrorCodes.NotFound, "Kỳ này chưa có cách phân bổ chi phí sản xuất chung.");
            await audit.AppendAsync(ctx.CompanyId, ctx, "closing.overhead_allocation_clear", "accounting_period", periodId.ToString(), new { period = period.StartDate });
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------------ helpers

    private async Task<AccountingPeriod> PeriodAsync(SessionContext ctx, Guid periodId)
        => await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
           ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");

    private async Task<bool> RemovePlanAsync(Guid companyId, Guid periodId)
    {
        var old = await db.OverheadAllocations.Include(x => x.Accounts).Include(x => x.Shares).FirstOrDefaultAsync(x => x.CompanyId == companyId && x.PeriodId == periodId);
        if (old is null) return false;
        db.OverheadAllocations.Remove(old);
        await db.SaveChangesAsync();
        return true;
    }

    private async Task<Voucher?> LiveProductionVoucherAsync(Guid companyId, Guid periodId)
        => (await SourceKeys.ResolveAsync(db, companyId, ProductionSourceSystem, periodId.ToString())).Live;

    /// <summary>Chứng từ đã lập theo cách phân bổ cũ còn hiệu lực thì không đổi cách phân bổ: chứng từ và căn cứ của nó phải khớp nhau.</summary>
    private async Task RequireNoProductionVoucherAsync(Guid companyId, Guid periodId)
    {
        var full = (await SourceKeys.ResolveAsync(db, companyId, SourceSystem, periodId.ToString())).Live;
        if (await LiveProductionVoucherAsync(companyId, periodId) is { } live || (live = full) is not null)
            throw new DomainException(ErrorCodes.DuplicateSource, $"Kỳ đã có chứng từ kết chuyển {live.Number}. Hủy nháp hoặc đảo chứng từ đó trước khi đổi cách phân bổ.");
    }

    private static OverheadAllocationInput InputOf(OverheadAllocation x) => new(x.Basis, x.Accounts.Where(a => !a.IsBasis).Select(a => a.AccountId).ToList(),
        x.Shares.Select(s => new OverheadShareInput(s.CostObjectId, x.Basis == OverheadBasis.Manual ? s.Weight : null)).ToList(), x.Accounts.Where(a => a.IsBasis).Select(a => a.AccountId).ToList(), x.Note);

    private async Task<OverheadPreview> OverheadPreviewAsync(Guid companyId, AccountingPeriod period, OverheadAllocationInput input)
    {
        DomainException Invalid(string text) => new(ErrorCodes.ValidationFailed, text);
        if (!Enum.IsDefined(input.Basis)) throw Invalid("Chọn tiêu thức phân bổ.");
        if (input.AccountIds is null || input.AccountIds.Count == 0) throw Invalid("Chọn ít nhất một tài khoản chi phí sản xuất chung để phân bổ.");
        if (input.Shares is null || input.Shares.Count == 0) throw Invalid("Chọn ít nhất một đối tượng tính giá thành nhận phân bổ.");
        if (input.Shares.GroupBy(s => s.CostObjectId).Any(g => g.Count() > 1)) throw Invalid("Một đối tượng tính giá thành chỉ khai một dòng.");
        if (input.Note?.Trim().Length > 500) throw Invalid("Ghi chú tối đa 500 ký tự.");
        if (input.Basis == OverheadBasis.Manual)
        {
            if (input.Shares.Any(s => s.Weight is null or < 0 || !MoneyMath.HasAtMostDecimals(s.Weight.Value, MoneyMath.StorageScale))) throw Invalid("Nhập hệ số, tỷ lệ hoặc số giờ không âm, tối đa 4 chữ số lẻ, cho từng đối tượng.");
            if (input.Shares.All(s => s.Weight == 0)) throw Invalid("Tổng hệ số phân bổ phải lớn hơn 0.");
        }
        var sets = await ActiveSetsAsync(db, companyId, period);
        var wip = await WipAccountsAsync(db, companyId);
        var steps = sets.Count == 1 ? sets[0].Steps.Where(x => wip.Contains(x.TargetAccountId)).ToList() : [];
        var sources = await SourceAccountsAsync(db, companyId, steps);
        if (input.AccountIds.FirstOrDefault(a => !sources.ContainsKey(a) || wip.Contains(a)) is var bad && bad != default)
            throw Invalid($"Tài khoản {await db.Accounts.AsNoTracking().Where(a => a.Id == bad && a.CompanyId == companyId).Select(a => a.Code).FirstOrDefaultAsync() ?? "đã chọn"} không nằm trong bước chuyển chi phí sản xuất nào của bộ quy tắc kết chuyển đang hiệu lực.");
        var basisAccounts = (input.BasisAccountIds ?? []).ToHashSet();
        if (basisAccounts.Count > 0 && input.Basis is not (OverheadBasis.DirectMaterial or OverheadBasis.DirectLabour)) throw Invalid("Tài khoản căn cứ chỉ dùng cho tiêu thức vật liệu trực tiếp hoặc nhân công trực tiếp.");
        if (basisAccounts.Any(a => !sources.ContainsKey(a) || input.AccountIds.Contains(a))) throw Invalid("Tài khoản căn cứ phải thuộc bước chuyển chi phí sản xuất và không trùng tài khoản đang phân bổ.");
        var ids = input.Shares.Select(s => s.CostObjectId).ToList();
        var objects = await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == companyId && ids.Contains(o.Id)).OrderBy(o => o.Code).ToListAsync();
        if (objects.Count != ids.Count) throw new DomainException(ErrorCodes.NotFound, "Đối tượng tính giá thành không tồn tại.");

        var weights = await WeightsAsync(db, companyId, period, input, objects);
        var total = weights.Sum(w => w.Weight);
        var plan = new OverheadPlan(input.AccountIds.ToHashSet(), objects.Select(o => o.WipAccountId).ToHashSet(), () => Task.FromResult<IReadOnlyList<(Guid, decimal)>>(weights));
        var (_, _, moves) = await ComputeCoreAsync(db, companyId, period, true, plan);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).Select(a => new { a.Id, a.Code, a.Name }).ToDictionaryAsync(a => a.Id);
        var rows = input.AccountIds.Distinct().Select(a => new OverheadAccountRow(a, accounts[a].Code, accounts[a].Name, moves.Where(m => m.Source == a).Sum(m => m.Amount),
            objects.Select(o => new OverheadCell(o.Id, moves.Where(m => m.Source == a && m.Target == o.WipAccountId).Sum(m => m.Amount))).ToList())).OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
        var result = objects.Select((o, i) => new OverheadObjectShare(o.Id, o.Code, o.Name, accounts[o.WipAccountId].Code, weights[i].Weight, MoneyMath.Round(weights[i].Weight * 100 / total, 4),
            rows.Sum(r => r.Parts[i].Amount))).ToList();
        var notes = result.Where(r => r.Weight == 0).Select(r => $"{r.Code} có số tiêu thức bằng 0 nên không nhận chi phí.").ToList();
        // Mọi dòng của chứng từ sẽ lập, không chỉ phần được chia: chi phí khác của kỳ đổi thì chứng từ cũng đổi.
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { period.Id, input.Basis, Weights = weights.Select(w => new { w.Wip, w.Weight }), Accounts = rows, Moves = moves.Select(m => new { m.Source, m.Target, m.Amount }) })))[..32];
        return new OverheadPreview(input.Basis, result, rows, rows.Sum(r => r.Amount), notes, fingerprint);
    }

    private static async Task<OverheadPlan?> SavedPlanAsync(HakDbContext db, Guid companyId, AccountingPeriod period)
    {
        var saved = await db.OverheadAllocations.AsNoTracking().Include(x => x.Accounts).Include(x => x.Shares).FirstOrDefaultAsync(x => x.CompanyId == companyId && x.PeriodId == period.Id);
        if (saved is null) return null;
        var input = InputOf(saved);
        var ids = input.Shares.Select(s => s.CostObjectId).ToList();
        var objects = await db.CostObjects.AsNoTracking().Where(o => o.CompanyId == companyId && ids.Contains(o.Id)).OrderBy(o => o.Code).ToListAsync();
        return new OverheadPlan(input.AccountIds.ToHashSet(), objects.Select(o => o.WipAccountId).ToHashSet(), async () => await WeightsAsync(db, companyId, period, input, objects));
    }

    /// <summary>Tài khoản chi phí sản xuất chung đang được chia cho nhiều đối tượng trong kỳ.</summary>
    internal static async Task<HashSet<Guid>> SharedAccountsAsync(HakDbContext db, Guid companyId, Guid periodId)
        => (await (from x in db.OverheadAllocations join a in db.OverheadAllocationAccounts on x.Id equals a.AllocationId where x.CompanyId == companyId && x.PeriodId == periodId && !a.IsBasis select a.AccountId).ToListAsync()).ToHashSet();

    private static async Task<Dictionary<Guid, decimal>> BalancesAsync(HakDbContext db, Guid companyId, DateOnly to)
        => (await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == companyId && l.PostingDate <= to).GroupBy(l => new { l.AccountId, l.Side }).Select(g => new { g.Key.AccountId, g.Key.Side, Total = g.Sum(x => x.Amount) }).ToListAsync())
            .GroupBy(x => x.AccountId).ToDictionary(g => g.Key, g => g.Sum(x => (int)x.Side * x.Total));

    /// <summary>Số tiêu thức của từng đối tượng trong kỳ, tính từ số đã ghi sổ. Tổng bằng 0 hoặc có số âm thì từ chối: không tự đổi sang chia đều.</summary>
    private static async Task<IReadOnlyList<(Guid Wip, decimal Weight)>> WeightsAsync(HakDbContext db, Guid companyId, AccountingPeriod period, OverheadAllocationInput input, IReadOnlyList<CostObject> objects)
    {
        if (input.Basis == OverheadBasis.Manual)
        {
            var typed = input.Shares.ToDictionary(s => s.CostObjectId, s => s.Weight ?? 0);
            return objects.Select(o => (o.WipAccountId, typed[o.Id])).ToList();
        }
        var sets = await ActiveSetsAsync(db, companyId, period);
        var steps = sets.Count == 1 ? sets[0].Steps : [];
        var chosen = (input.BasisAccountIds ?? []).ToHashSet();
        if (input.Basis == OverheadBasis.OutputQuantity)
        {
            var ids = objects.Select(o => o.ItemId).Distinct().ToList();
            var units = await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && ids.Contains(i.Id)).Select(i => i.Unit).ToListAsync();
            if (units.Count != ids.Count || units.Any(string.IsNullOrWhiteSpace) ||
                units.Select(u => u.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 1)
                throw new DomainException(ErrorCodes.ValidationFailed, "Sản lượng khác đơn vị tính hoặc thiếu đơn vị. Hãy chọn tiêu thức khác hoặc nhập trọng số đã quy đổi.");
        }
        var result = new List<(Guid Wip, decimal Weight)>();
        foreach (var o in objects)
        {
            var own = (await SourceAccountsAsync(db, companyId, steps.Where(x => x.TargetAccountId == o.WipAccountId).ToList())).Keys.Where(a => !input.AccountIds.Contains(a)).ToHashSet();
            result.Add((o.WipAccountId, input.Basis switch
            {
                OverheadBasis.OutputQuantity => (await ProductionCostService.ReceiptsAsync(db, companyId, o, period.StartDate, period.EndDate)).Sum(r => r.Quantity),
                _ when chosen.Count > 0 => await GatheredAsync(db, companyId, period, own.Where(chosen.Contains).ToHashSet()),
                OverheadBasis.DirectMaterial => await MaterialAsync(db, companyId, period, o, own),
                _ => await LabourAsync(db, companyId, period, o, own),
            }));
        }
        var name = input.Basis switch { OverheadBasis.OutputQuantity => "Sản lượng thành phẩm nhập kho", OverheadBasis.DirectMaterial => "Chi phí vật liệu trực tiếp", _ => "Chi phí nhân công trực tiếp" };
        if (result.FindIndex(r => r.Weight < 0) is >= 0 and var i) throw new DomainException(ErrorCodes.ValidationFailed, $"{name} của {objects[i].Code} trong kỳ là số âm ({result[i].Weight.Vn()}), không dùng làm tiêu thức được.");
        if (result.All(r => r.Weight == 0)) throw new DomainException(ErrorCodes.ValidationFailed, $"{name} của các đối tượng trong kỳ {period.StartDate:MM/yyyy} đều bằng 0. Chọn tiêu thức khác hoặc nhập hệ số.");
        return result;
    }

    /// <summary>Chi phí đã tập hợp trong kỳ ở các tài khoản, không tính bút toán kết chuyển (và bút toán đảo của nó).</summary>
    private static async Task<decimal> GatheredAsync(HakDbContext db, Guid companyId, AccountingPeriod period, HashSet<Guid> accounts)
    {
        var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                           where l.CompanyId == companyId && accounts.Contains(l.AccountId) && l.PostingDate >= period.StartDate && l.PostingDate <= period.EndDate
                               && v.VoucherType != VoucherTypes.Closing && !db.Vouchers.Any(x => x.Id == v.ReversesVoucherId && x.VoucherType == VoucherTypes.Closing)
                           select new { l.Side, l.Amount }).AsNoTracking().ToListAsync();
        return lines.Sum(l => (int)l.Side * l.Amount);
    }

    /// <summary>Giá trị vật tư xuất trừ trả lại theo sổ kho, ghi thẳng vào dở dang hoặc qua tài khoản vật liệu trực tiếp của riêng đối tượng.</summary>
    private static async Task<decimal> MaterialAsync(HakDbContext db, Guid companyId, AccountingPeriod period, CostObject o, HashSet<Guid> own)
    {
        var accounts = own.Append(o.WipAccountId).ToList();
        var values = await (from m in db.StockMovements join v in db.StockValuations on m.Id equals v.MovementId
                            where m.CompanyId == companyId && v.VoidedAt == null && m.CounterAccountId != null && accounts.Contains(m.CounterAccountId.Value) && m.ItemId != o.ItemId
                                && m.MovementDate >= period.StartDate && m.MovementDate <= period.EndDate
                            select v.Value).ToListAsync();
        return -values.Sum();
    }

    /// <summary>Tiền lương, bảo hiểm của bảng lương ghi vào dở dang hoặc tài khoản tập hợp của riêng đối tượng, cộng nhân công đã báo công của các lệnh hoàn thành trong kỳ.</summary>
    private static async Task<decimal> LabourAsync(HakDbContext db, Guid companyId, AccountingPeriod period, CostObject o, HashSet<Guid> own)
    {
        var accounts = own.Append(o.WipAccountId).ToList();
        var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id
                           where l.CompanyId == companyId && accounts.Contains(l.AccountId) && l.PostingDate >= period.StartDate && l.PostingDate <= period.EndDate
                               && db.PayrollSheets.Any(s => s.VoucherId == e.VoucherId) && !db.Vouchers.Any(r => r.ReversesVoucherId == e.VoucherId && r.Status == VoucherStatus.Posted)
                           select new { l.Side, l.Amount }).AsNoTracking().ToListAsync();
        var orders = await db.ProductionOrders.AsNoTracking().Where(x => x.CompanyId == companyId && x.CostObjectId == o.Id && x.Status == ProductionOrderStatus.Completed
            && x.CompletedDate >= period.StartDate && x.CompletedDate <= period.EndDate).Select(x => x.LaborCost).ToListAsync();
        return lines.Sum(l => (int)l.Side * l.Amount) + orders.Sum();
    }
}
