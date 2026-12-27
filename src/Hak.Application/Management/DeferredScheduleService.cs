using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Inventory;
using Hak.Application.Security;
using Hak.Application.Tax;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Management;
using Hak.Domain.Organization;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Management;

/// <summary>Khai số kỳ (<c>Months</c>) hoặc ngày kết thúc; tài khoản chờ phân bổ và đối tượng lấy từ dòng nguồn.</summary>
public sealed record DeferredScheduleInput(DeferredDirection Direction, Guid JournalLineId, decimal TotalAmount, DateOnly StartDate, Guid TargetAccountId, string Description, DateOnly? EndDate = null, int? Months = null,
    DeferredMethod Method = DeferredMethod.Monthly, string? ContractRef = null, Guid? CostCenterId = null);
public sealed record DeferredSource(Guid JournalLineId, string VoucherNumber, DateOnly PostingDate, Guid AccountId, string AccountCode, string? Partner, string? Description, decimal Amount, decimal Available);
public sealed record DeferredScheduleView(Guid Id, string Number, string Direction, string Method, string Description, string? ContractRef, string SourceVoucher, Guid SourceVoucherId, decimal TotalAmount, DateOnly StartDate, DateOnly EndDate, string DeferredAccount, string TargetAccount,
    string? CostCenter, string Status, decimal Booked, decimal Remaining, DateOnly? BookedThrough, string? CancelReason, long RowVersion, IReadOnlyList<DeferredEntryView> Entries);
public sealed record DeferredEntryView(DateOnly PeriodEnd, decimal Amount, string? VoucherNumber, bool Voided);
public sealed record DeferredPlanRow(Guid ScheduleId, string Number, string Description, string Direction, decimal TotalAmount, decimal Target, decimal Booked, decimal Amount, decimal RemainingAfter, string? Reason);
public sealed record DeferredPreview(Guid PeriodId, DateOnly PeriodStart, DateOnly PeriodEnd, IReadOnlyList<DeferredPlanRow> Rows, decimal Revenue, decimal Expense, IReadOnlyList<string> Problems, string Fingerprint);
public sealed record DeferredRunView(Guid Id, DateOnly PeriodStart, DateOnly PeriodEnd, string Status, string? VoucherNumber, Guid? VoucherId, decimal Total, string? ReverseReason, bool CanReverse);

/// <summary>
/// Phân bổ nhiều kỳ doanh thu nhận trước và chi phí trả trước dịch vụ. Mỗi khoản lấy tiền từ một dòng sổ cái đã ghi; mỗi kỳ chạy một lần, ra một chứng từ hệ thống, hủy ngược từ kỳ gần nhất.
/// Số mỗi kỳ = lũy kế phải phân bổ đến cuối kỳ trừ số đã ghi, nên kỳ cuối nhận phần còn lại và tổng luôn bằng số tiền đã khai.
/// </summary>
public sealed class DeferredScheduleService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string Source = "HAK.DEFER";

    /// <summary>Dòng sổ cái còn tiền để lập lịch: dòng Có (doanh thu nhận trước) hoặc dòng Nợ (chi phí trả trước) của tài khoản được chọn.</summary>
    public async Task<IReadOnlyList<DeferredSource>> SourcesAsync(SessionContext ctx, DeferredDirection direction, Guid accountId)
    {
        ctx.RequireAny(Permissions.VoucherCreate, Permissions.ReportView);
        var side = direction == DeferredDirection.Revenue ? Side.Credit : Side.Debit;
        var lines = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id join a in db.Accounts on l.AccountId equals a.Id
                           join p in db.BusinessPartners on l.PartnerId equals (Guid?)p.Id into ps from p in ps.DefaultIfEmpty()
                           where l.CompanyId == ctx.CompanyId && l.AccountId == accountId && l.Side == side && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null && v.SourceSystem != Source && v.VoucherType != VoucherTypes.Closing
                           orderby l.PostingDate descending, e.VoucherNumber descending, l.LineNo
                           select new { l.Id, e.VoucherNumber, l.PostingDate, a.Code, Partner = p == null ? null : p.Code + " " + p.Name, l.Description, l.Amount }).ToListAsync();
        var taken = await TakenAsync(lines.Select(l => l.Id).ToList());
        return lines.Select(l => new DeferredSource(l.Id, l.VoucherNumber, l.PostingDate, accountId, l.Code, l.Partner, l.Description, l.Amount, l.Amount - taken.GetValueOrDefault(l.Id))).Where(l => l.Available > 0).ToList();
    }

    /// <summary>Phần của dòng sổ cái đã đem phân bổ nhiều kỳ: khoản đang chạy giữ cả số tiền, khoản đã hủy chỉ giữ phần đã ghi.</summary>
    internal static async Task<Dictionary<Guid, decimal>> UsedAsync(HakDbContext db, IReadOnlyCollection<Guid> lineIds)
    {
        var schedules = await db.DeferredSchedules.AsNoTracking().Where(s => lineIds.Contains(s.JournalLineId)).Select(s => new { s.Id, s.JournalLineId, s.Status, s.TotalAmount }).ToListAsync();
        if (schedules.Count == 0) return [];
        var booked = await BookedAsync(db, schedules.Select(s => s.Id).ToList());
        return schedules.GroupBy(s => s.JournalLineId).ToDictionary(g => g.Key, g => g.Sum(s => s.Status == DeferredScheduleStatus.Active ? s.TotalAmount : booked.GetValueOrDefault(s.Id)));
    }

    private static async Task<Dictionary<Guid, decimal>> BookedAsync(HakDbContext db, IReadOnlyCollection<Guid> ids)
        => (await db.DeferredScheduleEntries.AsNoTracking().Where(e => ids.Contains(e.ScheduleId) && e.VoidedAt == null).Select(e => new { e.ScheduleId, e.Amount }).ToListAsync()).GroupBy(e => e.ScheduleId).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));

    /// <summary>Đã dùng cho lịch phân bổ khác, chi phí mua hàng và nguyên giá thẻ tài sản.</summary>
    private async Task<Dictionary<Guid, decimal>> TakenAsync(IReadOnlyList<Guid> ids)
    {
        var result = await LandedCostService.AllocatedAsync(db, ids);   // gồm cả phần của các lịch phân bổ
        var assets = await (from s in db.AssetCostSources.AsNoTracking() join a in db.LongTermAssets on s.AssetId equals a.Id where ids.Contains(s.JournalLineId) && (a.Status == AssetStatus.Active || a.Status == AssetStatus.Disposed)
                            select new { s.JournalLineId, s.Amount }).ToListAsync();
        foreach (var a in assets) result[a.JournalLineId] = result.GetValueOrDefault(a.JournalLineId) + a.Amount;
        return result;
    }

    public async Task<DeferredSchedule> CreateAsync(SessionContext ctx, DeferredScheduleInput input)
    {
        ctx.Require(Permissions.VoucherCreate);
        var description = TaxText.Required(input.Description, "nội dung khoản phân bổ", 500);
        var contract = TaxText.Optional(input.ContractRef, 100);
        if (!Enum.IsDefined(input.Direction) || !Enum.IsDefined(input.Method)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn loại khoản và cách phân bổ.");
        if (input.Months is < 1 or > 1200) throw new DomainException(ErrorCodes.ValidationFailed, "Số kỳ phân bổ từ 1 đến 1200 tháng.");
        var end = input.EndDate ?? (input.Months is { } m ? DeferredCalculator.EndOf(input.StartDate, m, input.Method) : throw new DomainException(ErrorCodes.ValidationFailed, "Nhập số kỳ hoặc ngày kết thúc."));
        if (end < input.StartDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày kết thúc phải từ ngày bắt đầu trở đi.");
        return await db.InTransactionAsync(async () =>
        {
            if (input.TotalAmount <= 0 || !MoneyMath.HasAtMostDecimals(input.TotalAmount, await ManagementLedger.DecimalsAsync(db, ctx.CompanyId))) throw new DomainException(ErrorCodes.ValidationFailed, "Số tiền phân bổ phải lớn hơn 0 và không có số lẻ dưới đơn vị tiền.");
            var src = await (from l in db.JournalLines.AsNoTracking() join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                             where l.Id == input.JournalLineId && l.CompanyId == ctx.CompanyId select new { Line = l, v.Number, v.Status, v.ReversesVoucherId, v.SourceSystem }).FirstOrDefaultAsync() ?? throw new DomainException(ErrorCodes.NotFound, "Dòng chứng từ nguồn không tồn tại.");
            if (src.Status != VoucherStatus.Posted || src.ReversesVoucherId is not null || src.SourceSystem == Source) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {src.Number} đã đảo hoặc không phải chứng từ gốc của khoản nhận trước, trả trước.");
            var side = input.Direction == DeferredDirection.Revenue ? Side.Credit : Side.Debit;
            if (src.Line.Side != side) throw new DomainException(ErrorCodes.ValidationFailed, input.Direction == DeferredDirection.Revenue ? "Doanh thu nhận trước phải lấy từ dòng ghi Có tài khoản chờ phân bổ." : "Chi phí trả trước phải lấy từ dòng ghi Nợ tài khoản chờ phân bổ.");
            var free = src.Line.Amount - (await TakenAsync([src.Line.Id])).GetValueOrDefault(src.Line.Id);
            if (input.TotalAmount > free) throw new DomainException(ErrorCodes.ValidationFailed, $"Dòng của chứng từ {src.Number} chỉ còn {free.Vn()} chưa đem phân bổ hoặc gán vào thẻ tài sản.");
            var deferred = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == src.Line.AccountId);
            if (deferred.OpenItemNature != OpenItemNature.None && src.Line.ForeignAmount is not null and not 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Tài khoản {deferred.Code} theo dõi từng khoản bằng nguyên tệ; chuyển số này sang tài khoản chờ phân bổ bằng tiền hạch toán trước.");
            var target = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.TargetAccountId && a.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.AccountNotFound, "Tài khoản nhận phân bổ không tồn tại.");
            if (!target.IsPostable || !target.IsActive || target.Id == deferred.Id || target.RequiresPartner || target.OpenItemNature != OpenItemNature.None)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Tài khoản {target.Code} không nhận phân bổ được: phải là tài khoản doanh thu, chi phí đang dùng, ghi sổ trực tiếp được, khác tài khoản chờ phân bổ và không theo dõi theo đối tượng.");
            await CostCenterService.RequireAsync(db, ctx.CompanyId, input.CostCenterId, "Khoản phân bổ");
            var s = new DeferredSchedule
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, Number = await Numbering.NextAsync(db, ctx.CompanyId, src.Line.PostingDate, "LPB"), Direction = input.Direction, Method = input.Method, Description = description, ContractRef = contract,
                JournalLineId = src.Line.Id, TotalAmount = input.TotalAmount, StartDate = input.StartDate, EndDate = end, DeferredAccountId = deferred.Id, TargetAccountId = target.Id, PartnerId = src.Line.PartnerId, CostCenterId = input.CostCenterId,
                CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1,
            };
            db.DeferredSchedules.Add(s);
            await audit.AppendAsync(ctx.CompanyId, ctx, "deferred.create", "deferred_schedule", s.Id.ToString(), new { s.Number, s.Direction, s.Method, source = src.Number, s.TotalAmount, s.StartDate, s.EndDate, target = target.Code }, s.RowVersion);
            await db.SaveChangesAsync();
            return s;
        });
    }

    /// <summary>Ngừng phân bổ từ nay về sau. Số đã ghi giữ nguyên; phần chưa phân bổ trả lại cho dòng nguồn để lập lịch khác hoặc xử lý bằng chứng từ.</summary>
    public async Task CancelAsync(SessionContext ctx, Guid id, string reason, long? expectedVersion = null)
    {
        ctx.Require(Permissions.VoucherCreate);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy khoản phân bổ.");
        reason = TaxText.Required(reason, "lý do", 500);
        await db.InTransactionAsync(async () =>
        {
            var s = await db.DeferredSchedules.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Khoản phân bổ không tồn tại.");
            RowVersionCheck.Require(expectedVersion, s.RowVersion, $"Khoản phân bổ {s.Number}");
            if (s.Status != DeferredScheduleStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, "Khoản phân bổ này đã hủy.");
            if ((await BookedAsync(db, [s.Id])).GetValueOrDefault(s.Id) == s.TotalAmount) throw new DomainException(ErrorCodes.InvalidStateTransition, "Khoản này đã phân bổ hết, không còn gì để hủy.");
            (s.Status, s.CancelledAt, s.CancelledBy, s.CancelReason) = (DeferredScheduleStatus.Cancelled, clock.UtcNow, ctx.UserId, reason);
            s.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "deferred.cancel", "deferred_schedule", s.Id.ToString(), new { s.Number, reason }, s.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<DeferredScheduleView>> ListAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.VoucherCreate, Permissions.ReportView);
        var rows = await (from s in db.DeferredSchedules.AsNoTracking() join l in db.JournalLines on s.JournalLineId equals l.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id
                          join d in db.Accounts on s.DeferredAccountId equals d.Id join t in db.Accounts on s.TargetAccountId equals t.Id join c in db.CostCenters on s.CostCenterId equals (Guid?)c.Id into cs from c in cs.DefaultIfEmpty()
                          where s.CompanyId == ctx.CompanyId select new { S = s, e.VoucherNumber, e.VoucherId, Deferred = d.Code + " " + d.Name, Target = t.Code + " " + t.Name, Center = c == null ? null : c.Code + " " + c.Name }).ToListAsync();
        var entries = (await (from x in db.DeferredScheduleEntries.AsNoTracking() join r in db.DeferredScheduleRuns on x.RunId equals r.Id join v in db.Vouchers on r.VoucherId equals (Guid?)v.Id into vs from v in vs.DefaultIfEmpty()
                              where x.CompanyId == ctx.CompanyId select new { x.ScheduleId, View = new DeferredEntryView(x.PeriodEnd, x.Amount, v == null ? null : v.Number, x.VoidedAt != null) }).ToListAsync()).ToLookup(x => x.ScheduleId, x => x.View);
        return rows.OrderBy(r => r.S.Status).ThenByDescending(r => r.S.StartDate).ThenBy(r => r.S.Number, StringComparer.Ordinal).Select(r =>
        {
            var own = entries[r.S.Id].OrderBy(e => e.PeriodEnd).ToList();
            var live = own.Where(e => !e.Voided).ToList();
            var booked = live.Sum(e => e.Amount);
            return new DeferredScheduleView(r.S.Id, r.S.Number, r.S.Direction.ToString(), r.S.Method.ToString(), r.S.Description, r.S.ContractRef, r.VoucherNumber, r.VoucherId, r.S.TotalAmount, r.S.StartDate, r.S.EndDate, r.Deferred, r.Target, r.Center,
                r.S.Status.ToString(), booked, r.S.Status == DeferredScheduleStatus.Active ? r.S.TotalAmount - booked : 0, live.Count == 0 ? null : live[^1].PeriodEnd, r.S.CancelReason, r.S.RowVersion, own);
        }).ToList();
    }

    // ------------------------------------------------------------------ chạy phân bổ

    public async Task<DeferredPreview> PreviewAsync(SessionContext ctx, Guid periodId)
    {
        ctx.Require(Permissions.ReportView);
        return (await PlanAsync(ctx.CompanyId, await PeriodAsync(ctx, periodId))).Preview;
    }

    private async Task<AccountingPeriod> PeriodAsync(SessionContext ctx, Guid periodId)
        => await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");

    private sealed record Due(DeferredSchedule Schedule, decimal Target, decimal Booked, bool SourceLater) { public decimal Amount => SourceLater ? 0 : Target - Booked; }

    /// <summary>Số đến hạn phân bổ của các khoản đang hiệu lực tính đến một ngày. Dòng nguồn ghi sổ sau ngày đó thì chưa phân bổ.</summary>
    private static async Task<List<Due>> DueAsync(HakDbContext db, Guid companyId, DateOnly asOf)
    {
        var schedules = await (from s in db.DeferredSchedules.AsNoTracking() join l in db.JournalLines on s.JournalLineId equals l.Id where s.CompanyId == companyId && s.Status == DeferredScheduleStatus.Active select new { S = s, l.PostingDate }).ToListAsync();
        if (schedules.Count == 0) return [];
        var decimals = await ManagementLedger.DecimalsAsync(db, companyId);
        var booked = await BookedAsync(db, schedules.Select(s => s.S.Id).ToList());
        return schedules.OrderBy(s => s.S.Number, StringComparer.Ordinal).Select(s => new Due(s.S, DeferredCalculator.Target(s.S, asOf, decimals), booked.GetValueOrDefault(s.S.Id), s.PostingDate > asOf)).ToList();
    }

    /// <summary>Số khoản và số tiền đã đến hạn mà chưa ghi tính đến một ngày; bảng kiểm đóng kỳ dùng.</summary>
    internal static async Task<(int Count, decimal Amount)> PendingAsync(HakDbContext db, Guid companyId, DateOnly asOf)
    {
        var due = (await DueAsync(db, companyId, asOf)).Where(d => d.Amount > 0).ToList();
        return (due.Count, due.Sum(d => d.Amount));
    }

    private async Task<(DeferredPreview Preview, List<Due> Due, List<DomainException> Errors)> PlanAsync(Guid companyId, AccountingPeriod period)
    {
        var errors = new List<DomainException>();
        if (period.Status == PeriodStatus.Locked) errors.Add(new(ErrorCodes.PeriodLocked, $"Kỳ {period.StartDate:MM/yyyy} đã khóa sổ."));
        var last = await db.DeferredScheduleRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == DeferredRunStatus.Active).OrderByDescending(r => r.PeriodStart).FirstOrDefaultAsync();
        if (last is not null && last.PeriodStart >= period.StartDate) errors.Add(new(ErrorCodes.InvalidStateTransition, $"Đã phân bổ đến {last.PeriodEnd.Vn()}; hủy từ lần chạy gần nhất nếu cần chạy lại."));
        else
        {
            // Kỳ trước còn mở mà có số đến hạn thì phải ghi ở kỳ đó, không dồn sang kỳ này. Kỳ đã khóa thì phần của nó dồn vào kỳ này.
            var after = last?.PeriodEnd ?? DateOnly.MinValue;
            foreach (var p in await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == companyId && p.EndDate < period.StartDate && p.StartDate > after && p.Status != PeriodStatus.Locked).OrderBy(p => p.StartDate).ToListAsync())
                if ((await PendingAsync(db, companyId, p.EndDate)).Count > 0)
                {
                    errors.Add(new(ErrorCodes.InvalidStateTransition, $"Kỳ {p.StartDate:MM/yyyy} còn mở và có khoản đến hạn phân bổ; chạy kỳ đó trước."));
                    break;
                }
        }
        var due = (await DueAsync(db, companyId, period.EndDate));
        var rows = due.Select(d => new DeferredPlanRow(d.Schedule.Id, d.Schedule.Number, d.Schedule.Description, d.Schedule.Direction.ToString(), d.Schedule.TotalAmount, d.Target, d.Booked, d.Amount, d.Schedule.TotalAmount - d.Booked - d.Amount,
            d.SourceLater ? "Chứng từ nguồn ghi sổ sau kỳ này" : d.Schedule.StartDate > period.EndDate ? $"Bắt đầu từ {d.Schedule.StartDate.Vn()}, sau kỳ này" : d.Booked == d.Schedule.TotalAmount ? "Đã phân bổ hết" : d.Amount == 0 ? "Không phát sinh trong kỳ" : null)).ToList();
        decimal Total(DeferredDirection direction) => due.Where(d => d.Schedule.Direction == direction).Sum(d => d.Amount);
        var seen = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(due.Where(d => d.Amount != 0).Select(d => new { period.Id, Schedule = d.Schedule.Id, d.Amount, d.Schedule.TargetAccountId, d.Schedule.CostCenterId }))))[..32];
        return (new(period.Id, period.StartDate, period.EndDate, rows, Total(DeferredDirection.Revenue), Total(DeferredDirection.Expense), errors.Select(e => e.Message).ToList(), seen), due, errors);
    }

    public async Task<DeferredScheduleRun> RunAsync(SessionContext ctx, Guid periodId, string? expectedFingerprint = null)
    {
        ctx.Require(Permissions.VoucherPost);
        return await db.InTransactionAsync(async () =>
        {
            var period = await PeriodAsync(ctx, periodId);
            var (preview, plan, errors) = await PlanAsync(ctx.CompanyId, period);
            if (errors.Count > 0) throw errors[0];
            if (expectedFingerprint is not null && expectedFingerprint != preview.Fingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số phân bổ đã khác bảng xem trước; xem trước lại rồi mới ghi.");
            var due = plan.Where(d => d.Amount > 0).ToList();
            if (due.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Kỳ {period.StartDate:MM/yyyy} không có khoản nào đến hạn phân bổ.");
            var openItem = (await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.OpenItemNature != OpenItemNature.None).Select(a => a.Id).ToListAsync()).ToHashSet();
            var run = new DeferredScheduleRun { Id = Ids.New(), CompanyId = ctx.CompanyId, PeriodId = period.Id, PeriodStart = period.StartDate, PeriodEnd = period.EndDate, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
            db.DeferredScheduleRuns.Add(run);
            var gl = new List<VoucherLineInput>();
            foreach (var d in due)
            {
                var s = d.Schedule;
                var revenue = s.Direction == DeferredDirection.Revenue;
                var text = $"Phân bổ {s.Number} {period.StartDate:MM/yyyy}: {s.Description}";
                var deferred = new VoucherLineInput(s.DeferredAccountId, revenue ? Side.Debit : Side.Credit, d.Amount, s.PartnerId, Description: text, SettleJournalLineId: openItem.Contains(s.DeferredAccountId) ? s.JournalLineId : null);
                var target = new VoucherLineInput(s.TargetAccountId, revenue ? Side.Credit : Side.Debit, d.Amount, Description: text, CostCenterId: s.CostCenterId);
                gl.AddRange(revenue ? [deferred, target] : [target, deferred]);
                db.DeferredScheduleEntries.Add(new DeferredScheduleEntry { Id = Ids.New(), CompanyId = ctx.CompanyId, ScheduleId = s.Id, RunId = run.Id, PeriodEnd = period.EndDate, Amount = d.Amount, CreatedAt = clock.UtcNow });
            }
            var v = await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.Allocation, period.EndDate, period.EndDate, $"Phân bổ doanh thu nhận trước, chi phí trả trước kỳ {period.StartDate:MM/yyyy}", gl, SourceSystem: Source, SourceId: run.Id.ToString()));
            run.VoucherId = v.Id;
            await audit.AppendAsync(ctx.CompanyId, ctx, "deferred.run", "deferred_run", run.Id.ToString(), new { period = period.StartDate, voucher = v.Number, items = due.Select(d => new { d.Schedule.Number, d.Amount }) });
            await db.SaveChangesAsync();
            return run;
        });
    }

    public async Task ReverseRunAsync(SessionContext ctx, Guid runId, string reason)
    {
        ctx.Require(Permissions.VoucherReverse);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Phải ghi lý do hủy lần phân bổ.");
        reason = TaxText.Required(reason, "lý do", 500);
        await db.InTransactionAsync(async () =>
        {
            var run = await db.DeferredScheduleRuns.FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Lần phân bổ không tồn tại.");
            if (run.Status != DeferredRunStatus.Active) throw new DomainException(ErrorCodes.InvalidStateTransition, "Lần phân bổ này đã hủy.");
            if (await db.DeferredScheduleRuns.AnyAsync(r => r.CompanyId == ctx.CompanyId && r.Status == DeferredRunStatus.Active && r.PeriodStart > run.PeriodStart)) throw new DomainException(ErrorCodes.InvalidStateTransition, "Các kỳ sau đã phân bổ; hủy từ kỳ gần nhất trở về trước.");
            foreach (var e in await db.DeferredScheduleEntries.Where(e => e.RunId == run.Id && e.VoidedAt == null).ToListAsync()) e.VoidedAt = clock.UtcNow;
            if (run.VoucherId is { } vid) await engine.ReverseCoreAsync(ctx, vid, run.PeriodEnd, $"Hủy phân bổ: {reason}", allowModuleOwned: true);
            (run.Status, run.ReversedAt, run.ReversedBy, run.ReverseReason) = (DeferredRunStatus.Reversed, clock.UtcNow, ctx.UserId, reason);
            await audit.AppendAsync(ctx.CompanyId, ctx, "deferred.reverse", "deferred_run", run.Id.ToString(), new { reason });
            await db.SaveChangesAsync();
        });
    }

    public async Task<IReadOnlyList<DeferredRunView>> RunsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var runs = await (from r in db.DeferredScheduleRuns.AsNoTracking() join v in db.Vouchers on r.VoucherId equals (Guid?)v.Id into vs from v in vs.DefaultIfEmpty() where r.CompanyId == ctx.CompanyId select new { R = r, Number = v == null ? null : v.Number }).ToListAsync();
        var totals = (await db.DeferredScheduleEntries.AsNoTracking().Where(e => e.CompanyId == ctx.CompanyId).Select(e => new { e.RunId, e.Amount }).ToListAsync()).GroupBy(e => e.RunId).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
        var latest = runs.Where(r => r.R.Status == DeferredRunStatus.Active).OrderByDescending(r => r.R.PeriodStart).Select(r => (Guid?)r.R.Id).FirstOrDefault();
        return runs.OrderByDescending(r => r.R.PeriodStart).ThenByDescending(r => r.R.CreatedAt).Select(r => new DeferredRunView(r.R.Id, r.R.PeriodStart, r.R.PeriodEnd, r.R.Status.ToString(), r.Number, r.R.VoucherId, totals.GetValueOrDefault(r.R.Id), r.R.ReverseReason, r.R.Id == latest)).ToList();
    }

    /// <summary>Đảo chứng từ nguồn khi khoản phân bổ còn chạy hoặc đã ghi thì tài khoản chờ phân bổ sẽ âm mà không ai thấy.</summary>
    internal static async Task CheckNotScheduledAsync(HakDbContext db, Voucher voucher)
    {
        var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == voucher.Id select l.Id).ToListAsync();
        if ((await UsedAsync(db, lines)).Values.All(x => x == 0)) return;
        var numbers = await db.DeferredSchedules.AsNoTracking().Where(s => lines.Contains(s.JournalLineId)).OrderBy(s => s.Number).Select(s => s.Number).ToListAsync();
        throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {voucher.Number} là nguồn của khoản phân bổ {string.Join(", ", numbers)}. Hủy các lần phân bổ đã chạy và hủy khoản phân bổ trước rồi mới đảo.");
    }
}
