using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Forms;
using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Forms;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

/// <param name="Remaining">Theo ID tài sản: số tháng (hoặc sản lượng) còn lại sau đánh giá lại; không có thì giữ phần còn lại của thẻ.</param>
public sealed record RevaluationInput(RevaluationReason Reason, Dictionary<Guid, decimal>? Remaining = null, string? Fingerprint = null);
public sealed record RevaluationRow(Guid AssetId, string Code, string Name, DepreciationMethod Method, decimal OldCost, decimal OldWear, decimal NewCost, decimal NewWear, decimal NetChange, DateOnly ScheduleStart, int? RemainingMonths, decimal? RemainingUnits, DateOnly? ScheduleEnd);
public sealed record RevaluationEntryLine(string AccountCode, string AccountName, string Side, decimal Amount, string Description);
/// <summary>Bản xem trước: thẻ sẽ đổi thế nào, định khoản sẽ lập, việc phải xử lý trước (Problems) và điều cần biết (Notes).</summary>
public sealed record RevaluationPreview(DateOnly Date, IReadOnlyList<RevaluationRow> Rows, IReadOnlyList<RevaluationEntryLine> Lines, IReadOnlyList<string> Problems, IReadOnlyList<string> Notes, string Fingerprint);

/// <summary>
/// Hạch toán biên bản đánh giá lại TSCĐ (04-TSCĐ) đã chốt: người dùng chọn lý do, phần mềm lập chứng từ NHÁP; thẻ chỉ đổi giá trị khi chứng từ được ghi sổ (chị chốt 27/12/2026).
/// Nợ, Có tài khoản nguyên giá và hao mòn của thẻ; giá trị còn lại tăng, giảm vào vai trò ASSET_REVALUATION (412) hoặc ASSET_REVALUATION_GAIN (711), ASSET_REVALUATION_LOSS (811) theo lý do.
/// </summary>
public sealed class AssetRevaluationService(HakDbContext db, AccountingEngine engine, AssetService assets, AuditService audit, IClock clock)
{
    public const string Source = "HAK.REVAL";
    public const string FormNo = "04-TSCĐ";
    public const string EquityRole = "ASSET_REVALUATION", GainRole = "ASSET_REVALUATION_GAIN", LossRole = "ASSET_REVALUATION_LOSS";

    private sealed record Built(RevaluationPlan Plan, List<VoucherLineInput> Lines, string Fingerprint);

    public async Task<RevaluationPreview> PreviewAsync(SessionContext ctx, Guid recordId, RevaluationInput input)
    {
        ctx.Require(Permissions.AssetManage);
        var record = await RecordAsync(ctx, recordId, null);
        await FreeKeyAsync(ctx, record);
        return await ViewAsync(ctx, record, await BuildAsync(ctx, record, input));
    }

    public async Task<Voucher> GenerateAsync(SessionContext ctx, Guid recordId, long? rowVersion, RevaluationInput input)
    {
        ctx.Require(Permissions.AssetManage); ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var record = await RecordAsync(ctx, recordId, rowVersion ?? 0);
            var key = await FreeKeyAsync(ctx, record);
            var built = await BuildAsync(ctx, record, input);
            if (built.Plan.Problems.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, string.Join(" ", built.Plan.Problems.Take(5)));
            if (built.Lines.Count == 0) throw new DomainException(ErrorCodes.VoucherNoLines, "Giá đánh giá lại bằng giá ghi sổ, không có bút toán phải lập.");
            if (input.Fingerprint != built.Fingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số liệu đã khác bản xem trước; xem trước lại rồi mới lập chứng từ.");
            var v = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, record.RecordDate, record.RecordDate, $"Đánh giá lại TSCĐ theo biên bản {record.Number}", built.Lines,
                SourceSystem: Source, SourceId: key, SourceVersion: "1"));
            foreach (var item in built.Plan.Items)
            {
                var r = (AssetRevaluation)item.Row;
                (r.RecordId, r.VoucherId, r.Reason, r.CreatedAt, r.CreatedBy) = (record.Id, v.Id, input.Reason, clock.UtcNow, ctx.UserId);
                db.AssetRevaluations.Add(r);
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset.revaluation_draft", "form_record", record.Id.ToString(), new { record.Number, voucher = v.Number, reason = input.Reason.ToString(), assets = built.Plan.Items.Select(i => new { i.Asset.Code, i.Row.OldCost, i.Row.NewCost, i.Row.NewWear }) });
            await db.SaveChangesAsync();
            return v;
        });
    }

    /// <summary>Bỏ hạch toán của biên bản: chứng từ chưa ghi sổ thì hủy, đã ghi sổ thì đảo đúng ngày của nó. Không làm được khi đã khấu hao hoặc ghi giảm theo giá trị mới.</summary>
    public async Task UndoAsync(SessionContext ctx, Guid recordId, string? reason)
    {
        ctx.Require(Permissions.AssetManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi lý do hủy hạch toán.");
        await db.InTransactionAsync(async () =>
        {
            var record = await RecordAsync(ctx, recordId, null);
            var (_, live) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, Source, record.Id.ToString());
            if (live is null) throw new DomainException(ErrorCodes.NotFound, $"Biên bản {record.Number} chưa có chứng từ kế toán.");
            if (live.Status != VoucherStatus.Posted) { await engine.CancelAsync(ctx, live.Id, reason, live.RowVersion); return true; }
            ctx.Require(Permissions.VoucherReverse);
            var rows = await db.AssetRevaluations.AsNoTracking().Where(r => r.VoucherId == live.Id).ToListAsync();
            var ids = rows.Select(r => r.AssetId).ToList();
            var from = rows.Min(r => r.ScheduleStart);
            if (await db.DepreciationRuns.Where(r => r.CompanyId == ctx.CompanyId && r.Status == DepreciationRunStatus.Active && r.PeriodEnd >= from).OrderByDescending(r => r.PeriodEnd).Select(r => (DateOnly?)r.PeriodEnd).FirstOrDefaultAsync() is { } ran)
                throw new DomainException(ErrorCodes.PeriodDepreciated, $"Đã chạy khấu hao theo giá trị mới đến {ran.Vn()}; hủy các lần chạy từ kỳ {from:MM/yyyy} trước.");
            if (await db.LongTermAssets.Where(a => ids.Contains(a.Id) && a.Status == AssetStatus.Disposed).Select(a => a.Code).FirstOrDefaultAsync() is { } gone)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Tài sản {gone} đã ghi giảm theo giá trị mới; hủy ghi giảm trước.");
            var now = await AssetService.HistoryAsync(db, ctx.CompanyId);
            if (rows.FirstOrDefault(r => now[r.AssetId].Changes[^1].Id != r.Id) is not null)
                throw new DomainException(ErrorCodes.InvalidStateTransition, "Có tài sản đã đánh giá lại hoặc nâng cấp lần sau; hủy lần sau trước.");
            await engine.ReverseCoreAsync(ctx, live.Id, live.PostingDate, reason, allowModuleOwned: true);
            return true;
        });
    }

    /// <summary>Chứng từ nháp phải còn khớp thẻ và sổ ở mọi bước gửi duyệt, duyệt, ghi sổ.</summary>
    internal static async Task CheckVoucherAsync(HakDbContext db, AssetService assets, Voucher v, List<ValidationError> errors)
    {
        if (v.Status is not (VoucherStatus.Draft or VoucherStatus.Submitted or VoucherStatus.Approved)) return;
        var rows = await db.AssetRevaluations.AsNoTracking().Where(r => r.VoucherId == v.Id).ToListAsync();
        if (rows.Count == 0) return;   // đang lập: các dòng ghi ngay sau chứng từ, trong cùng giao dịch
        var plan = await assets.PlanRevaluationAsync(v.CompanyId, v.PostingDate, rows.Select(r => new RevaluationTarget(r.AssetId, r.OldCost, r.OldWear, r.NewCost, r.NewWear, r.RemainingMonths ?? r.RemainingUnits ?? (r.ScheduleEnd is null ? null : 1))).ToList(), v.Id);
        errors.AddRange(plan.Problems.Select(p => new ValidationError(ErrorCodes.AssetCostMismatch, $"Chứng từ đánh giá lại {v.Number}: {p}")));
        if (plan.Problems.Count == 0 && plan.Items.Any(i => rows.First(r => r.AssetId == i.Asset.Id).ScheduleStart != i.Row.ScheduleStart))
            errors.Add(new(ErrorCodes.AssetCostMismatch, $"Chứng từ đánh giá lại {v.Number}: kỳ khấu hao đã chạy thêm hoặc bị hủy sau khi lập; hủy hạch toán ở màn biên bản rồi lập lại."));
    }

    /// <summary>Khóa nguồn cho chứng từ mới; mỗi biên bản chỉ có một chứng từ còn hiệu lực.</summary>
    private async Task<string> FreeKeyAsync(SessionContext ctx, FormRecord record)
    {
        var (key, live) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, Source, record.Id.ToString());
        return live is null ? key : throw new DomainException(ErrorCodes.DuplicateSource, $"Biên bản {record.Number} đã có chứng từ {live.Number}.");
    }

    private async Task<FormRecord> RecordAsync(SessionContext ctx, Guid id, long? rowVersion)
    {
        var r = await db.FormRecords.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId && x.Form == FormNo)
                ?? throw new DomainException(ErrorCodes.NotFound, "Biên bản đánh giá lại không tồn tại.");
        if (rowVersion is { } rv && rv != r.RowVersion) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Biên bản vừa được người khác thay đổi. Tải lại rồi làm tiếp.");
        return r.Status == FormRecordStatus.Voided ? throw new DomainException(ErrorCodes.InvalidStateTransition, $"Biên bản {r.Number} đã hủy.")
            : r.Status == FormRecordStatus.Draft ? throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chốt biên bản {r.Number} trước khi lập chứng từ.") : r;
    }

    private async Task<Built> BuildAsync(SessionContext ctx, FormRecord record, RevaluationInput input)
    {
        if (!Enum.IsDefined(input.Reason)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn lý do đánh giá lại.");
        var (_, lines) = FormRecordService.Unpack(FormCatalog.Get(FormNo), record);
        var targets = lines.Select(l => (Id: Guid.Parse(l["asset"]!), l)).Select(x => new RevaluationTarget(x.Id, FormCalculator.Number(x.l, "bookCost") ?? 0, FormCalculator.Number(x.l, "bookWear") ?? 0,
            FormCalculator.Number(x.l, "newCost") ?? 0, FormCalculator.Number(x.l, "newWear"), input.Remaining is { } m && m.TryGetValue(x.Id, out var months) ? months : null)).ToList();
        var plan = await assets.PlanRevaluationAsync(ctx.CompanyId, record.RecordDate, targets, null);
        var equity = input.Reason is RevaluationReason.StateDecision or RevaluationReason.OtherByLaw;
        var gl = new List<VoucherLineInput>();
        var needed = plan.Items.Where(i => i.Row.NetChange != 0).Select(i => equity ? EquityRole : i.Row.NetChange > 0 ? GainRole : LossRole).Distinct().ToList();
        var roles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && needed.Contains(m.RoleCode)).ToDictionaryAsync(m => m.RoleCode, m => m.AccountId);
        if (needed.FirstOrDefault(r => !roles.ContainsKey(r)) is { } missing) throw new DomainException(ErrorCodes.RuleRoleUnmapped, $"Vai trò tài khoản {missing} chưa được ánh xạ.");
        foreach (var (a, r) in plan.Items)
        {
            void Add(Guid account, decimal signed, string what) { if (signed != 0) gl.Add(new VoucherLineInput(account, signed > 0 ? Side.Debit : Side.Credit, Math.Abs(signed), Description: $"{what} {a.Code}")); }
            Add(a.AssetAccountId, r.CostChange, "Đánh giá lại nguyên giá");
            if (a.AccumulatedAccountId is { } wear) Add(wear, -r.WearChange, "Đánh giá lại hao mòn");
            if (r.NetChange != 0) Add(roles[equity ? EquityRole : r.NetChange > 0 ? GainRole : LossRole], -r.NetChange, "Chênh lệch giá trị còn lại");
        }
        if (input.Reason == RevaluationReason.CapitalContribution)
            plan.Notes.Add("Chứng từ này chỉ đưa tài sản về giá đánh giá lại. Khi bàn giao tài sản góp vốn, ghi giảm thẻ và chọn tài khoản đầu tư nhận vốn góp làm tài khoản nhận giá trị còn lại.");
        var print = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { input.Reason, record.RecordDate, gl = gl.Select(l => new { l.AccountId, l.Side, l.Amount }),
            rows = plan.Items.Select(i => new { i.Asset.Id, i.Row.ScheduleStart, i.Row.RemainingMonths, i.Row.RemainingUnits, i.Row.ScheduleEnd, i.Row.DecliningFactor }) })))[..32];
        return new(plan, gl, print);
    }

    private async Task<RevaluationPreview> ViewAsync(SessionContext ctx, FormRecord record, Built b)
    {
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, record.RecordDate);
        return new RevaluationPreview(record.RecordDate,
            b.Plan.Items.Select(i => new RevaluationRow(i.Asset.Id, i.Asset.Code, i.Asset.Name, i.Asset.Method, i.Row.OldCost, i.Row.OldWear, i.Row.NewCost, i.Row.NewWear, i.Row.NetChange, i.Row.ScheduleStart, i.Row.RemainingMonths, i.Row.RemainingUnits, i.Row.ScheduleEnd)).ToList(),
            b.Lines.Select(l => new RevaluationEntryLine(labels[l.AccountId].Code, labels[l.AccountId].Name, l.Side == Side.Debit ? "D" : "C", l.Amount, l.Description ?? "")).ToList(), b.Plan.Problems, b.Plan.Notes, b.Fingerprint);
    }
}
