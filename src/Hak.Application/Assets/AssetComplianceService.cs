using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Assets;

public sealed record InsuranceItemInput(Guid AssetId, decimal? SumInsured = null);
public sealed record InsurancePolicyInput(string PolicyNo, InsuranceKind Kind, DateOnly FromDate, DateOnly ToDate, decimal SumInsured, decimal Premium, IReadOnlyList<InsuranceItemInput> Items, Guid? InsurerPartnerId = null, string? InsurerName = null,
    Guid? PrepaidAssetId = null, Guid? VoucherId = null, string? Note = null);
public sealed record InsuranceItemView(Guid AssetId, string AssetCode, string AssetName, decimal? SumInsured);
public sealed record InsurancePolicyView(Guid Id, string PolicyNo, InsuranceKind Kind, Guid? InsurerPartnerId, string Insurer, DateOnly FromDate, DateOnly ToDate, decimal SumInsured, decimal Premium, Guid? PrepaidAssetId, string? PrepaidCode,
    Guid? VoucherId, string? VoucherNumber, InsurancePolicyStatus Status, DueState State, int DaysLeft, string? Note, IReadOnlyList<InsuranceItemView> Items, long RowVersion);
public sealed record InsuranceClaimInput(Guid PolicyId, DateOnly ClaimedOn, decimal ClaimAmount, InsuranceClaimStatus Status = InsuranceClaimStatus.Filed, decimal? ApprovedAmount = null, Guid? JournalLineId = null, string? Note = null);
public sealed record InsuranceClaimView(Guid Id, Guid PolicyId, string PolicyNo, Guid RepairId, string RepairNumber, string AssetCode, InsuranceClaimStatus Status, DateOnly ClaimedOn, decimal ClaimAmount, decimal? ApprovedAmount,
    Guid? JournalLineId, string? VoucherNumber, decimal? BookedAmount, string? Note, long RowVersion);
/// <summary>Dòng Có đã ghi sổ có thể là tiền bồi thường.</summary>
public sealed record ClaimReceiptOption(Guid JournalLineId, string VoucherNumber, DateOnly PostingDate, string AccountCode, string? Description, decimal Amount);
public sealed record InspectionInput(Guid AssetId, InspectionKind Kind, string CertNo, string? Issuer, DateOnly IssuedOn, DateOnly ExpiresOn, string? Note = null);
public sealed record InspectionView(Guid Id, Guid AssetId, string AssetCode, string AssetName, InspectionKind Kind, string CertNo, string? Issuer, DateOnly IssuedOn, DateOnly ExpiresOn, DueState State, int DaysLeft, bool Superseded, string? Note, DateTime? CancelledAt, string? CancelReason, long RowVersion);

/// <summary>None: chưa khai. Expiring: còn hạn nhưng hết trong số ngày nhắc. NotStarted: chỉ có đơn, giấy chưa đến ngày hiệu lực.</summary>
public enum DueState { None = 0, Valid = 1, Expiring = 2, Expired = 3, NotStarted = 4 }

/// <summary>
/// Hiệu lực tại một ngày của các đơn (giấy) cùng loại trên một tài sản. Index: đơn quyết định Until. Các đơn nối tiếp, chồng lấn được tính liền;
/// Gap là khoảng không có đơn nào phủ giữa ngày hết liên tục và đơn kế tiếp.
/// </summary>
public sealed record Coverage(DueState State, int Index, DateOnly Until, DateOnly? StartsOn, (DateOnly From, DateOnly To)? Gap)
{
    public string? Note => State == DueState.NotStarted ? $"chưa đến hiệu lực, từ {StartsOn!.Value.Vn()}" : Gap is { } g ? $"không có hiệu lực từ {g.From.Vn()} đến {g.To.Vn()}" : null;

    public static Coverage? Of(IReadOnlyList<(DateOnly From, DateOnly To)> spans, DateOnly today, int days)
    {
        if (spans.Count == 0) return null;
        int Longest(IEnumerable<int> set) => set.OrderByDescending(i => spans[i].To).ThenByDescending(i => i).First();
        // Nối dài từ một ngày kết thúc qua mọi đơn bắt đầu không muộn hơn ngày liền sau.
        int Chain(int last)
        {
            while (Enumerable.Range(0, spans.Count).Where(i => spans[i].From <= spans[last].To.AddDays(1) && spans[i].To > spans[last].To).ToList() is { Count: > 0 } next) last = Longest(next);
            return last;
        }
        (DateOnly, DateOnly)? GapAfter(DateOnly end) => spans.Where(x => x.From > end.AddDays(1)).Select(x => (DateOnly?)x.From).Min() is { } next ? (end.AddDays(1), next.AddDays(-1)) : null;

        var all = Enumerable.Range(0, spans.Count).ToList();
        var current = all.Where(i => spans[i].From <= today && spans[i].To >= today).ToList();
        if (current.Count > 0)
        {
            var end = Chain(Longest(current));
            return new(AssetComplianceService.StateOf(spans[end].To, today, days), end, spans[end].To, null, GapAfter(spans[end].To));
        }
        var past = all.Where(i => spans[i].To < today).ToList();
        if (past.Count > 0)
        {
            var last = Longest(past);
            return new(DueState.Expired, last, spans[last].To, null, GapAfter(spans[last].To));
        }
        var first = all.OrderBy(i => spans[i].From).ThenByDescending(i => spans[i].To).First();
        var chain = Chain(first);
        return new(DueState.NotStarted, chain, spans[chain].To, spans[first].From, GapAfter(spans[chain].To));
    }
}

/// <summary>Tình trạng 360 độ của một thẻ: ai giữ, sửa bao nhiêu lần, tốn bao nhiêu, còn hạn gì.</summary>
/// <param name="RepairCost">Chi phí của các phiếu đã nghiệm thu, đọc từ sổ kho và sổ cái; gồm cả phần tạm tính và phần khai tay nêu riêng ở hai cột sau.</param>
/// <param name="OverhaulCost">Tổng chi phí của các thẻ chi phí trả trước gắn với tài sản (đại tu), không gồm phí bảo hiểm.</param>
/// <param name="TotalCare">Chi phí sửa chữa cộng đại tu, mỗi đồng chỉ tính một lần dù vừa nằm trên phiếu vừa nằm trên thẻ.</param>
public sealed record AssetCareRow(Guid AssetId, string? Department, string? Custodian, int RepairCount, decimal RepairCost, decimal Provisional, decimal Declared, decimal OverhaulCost, decimal OverhaulAllocated, decimal TotalCare,
    decimal Cost, decimal? CarePercent, DueState Insurance, DateOnly? InsuredUntil, DueState Warranty, DateOnly? WarrantyUntil, DueState Inspection, DateOnly? InspectedUntil, bool UnderRepair, bool Suspended, bool DepreciationPaused,
    string? InsuranceNote = null, string? InspectionNote = null, int OpenRepairCount = 0, decimal MaterialCost = 0, decimal LabourCost = 0, decimal ClaimReceived = 0, decimal OverhaulRemaining = 0);

public sealed record DueAlert(string Kind, Guid Id, Guid? AssetId, string Reference, string Assets, DateOnly Until, int DaysLeft, string? Note = null);

/// <summary>
/// Bảo hiểm, yêu cầu bồi thường, kiểm định của tài sản và các hạn phải nhắc. Đây là hồ sơ quản lý, không lập bút toán: phí bảo hiểm ghi sổ bằng hóa đơn hoặc phiếu chi rồi phân bổ bằng thẻ
/// chi phí trả trước, tiền bồi thường ghi sổ bằng chứng từ thu; ở đây chỉ nối tới các chứng từ đó.
/// </summary>
public sealed class AssetComplianceService(HakDbContext db, AuditService audit, IClock clock)
{
    public const int DefaultAlertDays = 30;

    public static DueState StateOf(DateOnly? until, DateOnly today, int days) => until is not { } u ? DueState.None : u < today ? DueState.Expired : u.DayNumber - today.DayNumber <= days ? DueState.Expiring : DueState.Valid;

    // ------------------------------------------------------------ bảo hiểm

    public async Task<IReadOnlyList<InsurancePolicyView>> PoliciesAsync(SessionContext ctx, Guid? assetId = null, int days = DefaultAlertDays)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        var today = clock.Today();
        var rows = await db.AssetInsurancePolicies.AsNoTracking().Include(p => p.Items).Where(p => p.CompanyId == ctx.CompanyId && (assetId == null || p.Items.Any(i => i.AssetId == assetId))).OrderByDescending(p => p.ToDate).ThenBy(p => p.PolicyNo).Take(ListLimits.Rows).ToListAsync();
        var assets = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).Select(a => new { a.Id, a.Code, a.Name }).ToDictionaryAsync(a => a.Id);
        var partners = rows.Select(p => p.InsurerPartnerId).ToList(); var vouchers = rows.Select(p => p.VoucherId).ToList();
        var names = await db.BusinessPartners.AsNoTracking().Where(p => partners.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var numbers = await db.Vouchers.AsNoTracking().Where(v => vouchers.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Number);
        return rows.Select(p => new InsurancePolicyView(p.Id, p.PolicyNo, p.Kind, p.InsurerPartnerId, p.InsurerPartnerId is { } i ? names.GetValueOrDefault(i, "") : p.InsurerName ?? "", p.FromDate, p.ToDate, p.SumInsured, p.Premium,
            p.PrepaidAssetId, p.PrepaidAssetId is { } c ? assets[c].Code : null, p.VoucherId, p.VoucherId is { } v ? numbers.GetValueOrDefault(v) : null, p.Status, p.FromDate > today ? DueState.NotStarted : StateOf(p.ToDate, today, days), p.ToDate.DayNumber - today.DayNumber, p.Note,
            p.Items.Select(x => new InsuranceItemView(x.AssetId, assets[x.AssetId].Code, assets[x.AssetId].Name, x.SumInsured)).OrderBy(x => x.AssetCode, StringComparer.Ordinal).ToList(), p.RowVersion)).ToList();
    }

    public async Task<AssetInsurancePolicy> SavePolicyAsync(SessionContext ctx, Guid? id, InsurancePolicyInput input, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.AssetManage);
        if (!Enum.IsDefined(input.Kind)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn loại hình bảo hiểm.");
        var no = Text(input.PolicyNo, 100, "Số đơn bảo hiểm") ?? throw new DomainException(ErrorCodes.ValidationFailed, "Ghi số đơn hoặc hợp đồng bảo hiểm.");
        var insurer = Text(input.InsurerName, 250, "Doanh nghiệp bảo hiểm");
        if (input.InsurerPartnerId is null && insurer is null) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn hoặc ghi tên doanh nghiệp bảo hiểm.");
        if (input.ToDate < input.FromDate) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày hết hiệu lực phải từ ngày bắt đầu trở đi.");
        foreach (var (amount, what) in new[] { (input.SumInsured, "Số tiền bảo hiểm"), (input.Premium, "Phí bảo hiểm") }.Concat(input.Items.Select(i => (i.SumInsured ?? 0, "Số tiền bảo hiểm của tài sản")))) Money(amount, what);
        if (input.Items.Count == 0 || input.Items.Select(i => i.AssetId).Distinct().Count() != input.Items.Count) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ít nhất một tài sản được bảo hiểm, mỗi tài sản một dòng.");
        return await db.InTransactionAsync(async () =>
        {
            var ids = input.Items.Select(i => i.AssetId).ToList();
            var assets = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && ids.Contains(a.Id)).ToListAsync();
            if (assets.Count != ids.Count) throw new DomainException(ErrorCodes.NotFound, "Có tài sản không thuộc công ty này.");
            if (assets.FirstOrDefault(a => a.Status == AssetStatus.Cancelled) is { } dead) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Thẻ {dead.Code} đã hủy.");
            if (input.InsurerPartnerId is { } pid && !await db.BusinessPartners.AnyAsync(p => p.Id == pid && p.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Doanh nghiệp bảo hiểm không có trong danh mục.");
            if (input.PrepaidAssetId is { } card && !await db.LongTermAssets.AnyAsync(a => a.Id == card && a.CompanyId == ctx.CompanyId && a.Class == AssetClass.Tool && a.AllocationKind == AllocationKind.Prepaid && a.Status != AssetStatus.Cancelled))
                throw new DomainException(ErrorCodes.ValidationFailed, "Thẻ phân bổ phí bảo hiểm phải là thẻ chi phí trả trước chưa hủy.");
            if (input.VoucherId is { } vid && !await db.Vouchers.AnyAsync(v => v.Id == vid && v.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Chứng từ phí bảo hiểm không tồn tại.");
            AssetInsurancePolicy p;
            if (id is { } known)
            {
                p = await LoadPolicyAsync(ctx, known);
                RowVersionCheck.Require(expectedRowVersion, p.RowVersion, $"Đơn bảo hiểm {p.PolicyNo}");
                if (p.Status == InsurancePolicyStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đơn bảo hiểm {p.PolicyNo} đã hủy.");
                db.AssetInsuranceItems.RemoveRange(p.Items.Where(i => !ids.Contains(i.AssetId)));
                p.RowVersion++;
            }
            else db.AssetInsurancePolicies.Add(p = new() { Id = Ids.New(), CompanyId = ctx.CompanyId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1 });
            if (await db.AssetInsurancePolicies.AnyAsync(x => x.CompanyId == ctx.CompanyId && x.Id != p.Id && x.PolicyNo == no && x.Status == InsurancePolicyStatus.Active)) throw new DomainException(ErrorCodes.DuplicateSource, $"Đã có đơn bảo hiểm số {no}.");
            (p.PolicyNo, p.Kind, p.FromDate, p.ToDate, p.SumInsured, p.Premium) = (no, input.Kind, input.FromDate, input.ToDate, input.SumInsured, input.Premium);
            (p.InsurerPartnerId, p.InsurerName, p.PrepaidAssetId, p.VoucherId, p.Note) = (input.InsurerPartnerId, input.InsurerPartnerId is null ? insurer : null, input.PrepaidAssetId, input.VoucherId, Text(input.Note, 500, "Ghi chú"));
            foreach (var i in input.Items)
            {
                if (p.Items.FirstOrDefault(x => x.AssetId == i.AssetId) is { } old) old.SumInsured = i.SumInsured;
                else db.AssetInsuranceItems.Add(new() { Id = Ids.New(), CompanyId = ctx.CompanyId, PolicyId = p.Id, AssetId = i.AssetId, SumInsured = i.SumInsured });
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset_insurance.save", "asset_insurance", p.Id.ToString(), new { p.PolicyNo, kind = p.Kind.ToString(), p.FromDate, p.ToDate, p.SumInsured, p.Premium, assets = assets.Select(a => a.Code) }, p.RowVersion);
            await db.SaveChangesAsync();
            return p;
        });
    }

    public async Task CancelPolicyAsync(SessionContext ctx, Guid id, string? reason, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.AssetManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi lý do hủy đơn bảo hiểm.");
        await db.InTransactionAsync(async () =>
        {
            var p = await LoadPolicyAsync(ctx, id);
            RowVersionCheck.Require(expectedRowVersion, p.RowVersion, $"Đơn bảo hiểm {p.PolicyNo}");
            if (p.Status == InsurancePolicyStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đơn bảo hiểm {p.PolicyNo} đã hủy.");
            if (await db.AssetInsuranceClaims.AnyAsync(c => c.PolicyId == p.Id && c.Status != InsuranceClaimStatus.Cancelled && c.Status != InsuranceClaimStatus.Rejected)) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Đơn {p.PolicyNo} còn yêu cầu bồi thường đang theo dõi.");
            p.Status = InsurancePolicyStatus.Cancelled; p.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset_insurance.cancel", "asset_insurance", p.Id.ToString(), new { p.PolicyNo, reason }, p.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------ bồi thường

    public async Task<IReadOnlyList<InsuranceClaimView>> ClaimsAsync(SessionContext ctx, Guid? repairId = null)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        var rows = await (from c in db.AssetInsuranceClaims join p in db.AssetInsurancePolicies on c.PolicyId equals p.Id join r in db.AssetRepairs on c.RepairId equals r.Id join a in db.LongTermAssets on r.AssetId equals a.Id
                          where c.CompanyId == ctx.CompanyId && (repairId == null || c.RepairId == repairId) orderby c.ClaimedOn descending, r.Number select new { c, p.PolicyNo, r.Number, a.Code }).AsNoTracking().Take(ListLimits.Rows).ToListAsync();
        var lines = rows.Where(r => r.c.JournalLineId != null).Select(r => r.c.JournalLineId!.Value).ToList();
        var booked = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id where lines.Contains(l.Id) select new { l.Id, v.Number, l.Amount, Live = v.Status == VoucherStatus.Posted }).AsNoTracking().ToDictionaryAsync(x => x.Id);
        return rows.Select(r => { var b = r.c.JournalLineId is { } l ? booked.GetValueOrDefault(l) : null; return new InsuranceClaimView(r.c.Id, r.c.PolicyId, r.PolicyNo, r.c.RepairId, r.Number, r.Code, r.c.Status, r.c.ClaimedOn, r.c.ClaimAmount, r.c.ApprovedAmount,
            r.c.JournalLineId, b?.Number, b is null ? null : b.Live ? b.Amount : 0, r.c.Note, r.c.RowVersion); }).ToList();
    }

    public async Task<AssetInsuranceClaim> SaveClaimAsync(SessionContext ctx, Guid repairId, Guid? id, InsuranceClaimInput input, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.AssetManage);
        if (!Enum.IsDefined(input.Status)) throw new DomainException(ErrorCodes.ValidationFailed, "Trạng thái bồi thường không hợp lệ.");
        if (input.ClaimAmount <= 0) throw new DomainException(ErrorCodes.ValidationFailed, "Số tiền yêu cầu bồi thường phải lớn hơn 0.");
        Money(input.ClaimAmount, "Số tiền yêu cầu bồi thường"); Money(input.ApprovedAmount ?? 0, "Số tiền được bồi thường");
        if (input.Status is InsuranceClaimStatus.Accepted or InsuranceClaimStatus.Paid && input.ApprovedAmount is null) throw new DomainException(ErrorCodes.ValidationFailed, "Đã được chấp nhận bồi thường thì phải ghi số tiền được bồi thường.");
        if (input.Status == InsuranceClaimStatus.Paid && input.JournalLineId is null) throw new DomainException(ErrorCodes.ValidationFailed, "Đã nhận tiền bồi thường thì phải gắn chứng từ ghi nhận.");
        return await db.InTransactionAsync(async () =>
        {
            var r = await db.AssetRepairs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == repairId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu sửa chữa không tồn tại.");
            if (r.Status is RepairStatus.Cancelled or RepairStatus.Rejected) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Phiếu {r.Number} đã hủy hoặc bị từ chối.");
            var p = await LoadPolicyAsync(ctx, input.PolicyId);
            if (p.Status != InsurancePolicyStatus.Active || p.Items.All(i => i.AssetId != r.AssetId) || r.ReportedDate < p.FromDate || r.ReportedDate > p.ToDate)
                throw new DomainException(ErrorCodes.ValidationFailed, $"Đơn {p.PolicyNo} không còn hiệu lực vào ngày sự cố {r.ReportedDate.Vn()}, hoặc không bảo hiểm cho tài sản này.");
            if (input.JournalLineId is { } line)
            {
                var l = await (from x in db.JournalLines join e in db.JournalEntries on x.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id where x.Id == line && x.CompanyId == ctx.CompanyId select new { x.Side, v.Status, v.Number, v.ReversesVoucherId }).AsNoTracking().FirstOrDefaultAsync()
                        ?? throw new DomainException(ErrorCodes.NotFound, "Dòng bút toán bồi thường không tồn tại.");
                if (l.Side != Side.Credit || l.Status != VoucherStatus.Posted || l.ReversesVoucherId is not null) throw new DomainException(ErrorCodes.ValidationFailed, $"Chứng từ {l.Number} phải đã ghi sổ, còn hiệu lực, và chọn dòng Có ghi nhận tiền bồi thường.");
                if (await db.AssetInsuranceClaims.AnyAsync(c => c.JournalLineId == line && c.Id != id && c.Status != InsuranceClaimStatus.Cancelled)) throw new DomainException(ErrorCodes.DuplicateSource, $"Dòng của chứng từ {l.Number} đã gắn cho yêu cầu bồi thường khác.");
            }
            AssetInsuranceClaim c0;
            if (id is { } known)
            {
                c0 = await db.AssetInsuranceClaims.FirstOrDefaultAsync(c => c.Id == known && c.RepairId == repairId && c.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Yêu cầu bồi thường không tồn tại.");
                RowVersionCheck.Require(expectedRowVersion, c0.RowVersion, "Yêu cầu bồi thường");
                c0.RowVersion++;
            }
            else db.AssetInsuranceClaims.Add(c0 = new() { Id = Ids.New(), CompanyId = ctx.CompanyId, RepairId = repairId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1 });
            (c0.PolicyId, c0.Status, c0.ClaimedOn, c0.ClaimAmount, c0.ApprovedAmount, c0.JournalLineId, c0.Note) = (p.Id, input.Status, input.ClaimedOn, input.ClaimAmount, input.ApprovedAmount, input.JournalLineId, Text(input.Note, 500, "Ghi chú"));
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset_insurance.claim", "asset", r.AssetId.ToString(), new { r.Number, p.PolicyNo, status = c0.Status.ToString(), c0.ClaimAmount, c0.ApprovedAmount, c0.JournalLineId }, c0.RowVersion);
            await db.SaveChangesAsync();
            return c0;
        });
    }

    /// <summary>Dòng Có đã ghi sổ từ ngày sự cố của phiếu, không phải tiền, thuế và công nợ, để chọn làm khoản bồi thường.</summary>
    public async Task<IReadOnlyList<ClaimReceiptOption>> ReceiptOptionsAsync(SessionContext ctx, Guid repairId)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        var since = await db.AssetRepairs.Where(r => r.Id == repairId && r.CompanyId == ctx.CompanyId).Select(r => (DateOnly?)r.ReportedDate).FirstOrDefaultAsync() ?? throw new DomainException(ErrorCodes.NotFound, "Phiếu sửa chữa không tồn tại.");
        return await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id join a in db.Accounts on l.AccountId equals a.Id
                      where l.CompanyId == ctx.CompanyId && l.Side == Side.Credit && l.PostingDate >= since && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null && a.CashKind == Domain.Catalog.CashKind.None && a.OpenItemNature == Domain.Catalog.OpenItemNature.None
                            && (v.SourceSystem == null || !v.SourceSystem.StartsWith("HAK.ASSET") && !v.SourceSystem.StartsWith("HAK.CLOSING") && !v.SourceSystem.StartsWith("HAK.STOCK"))
                            && !db.AssetInsuranceClaims.Any(c => c.JournalLineId == l.Id && c.RepairId != repairId && c.Status != InsuranceClaimStatus.Cancelled)
                      orderby l.PostingDate descending, v.Number descending, l.LineNo select new ClaimReceiptOption(l.Id, v.Number, l.PostingDate, a.Code, l.Description ?? v.Description, l.Amount)).AsNoTracking().Take(200).ToListAsync();
    }

    // ------------------------------------------------------------ kiểm định, đăng kiểm

    public async Task<IReadOnlyList<InspectionView>> InspectionsAsync(SessionContext ctx, Guid? assetId = null, int days = DefaultAlertDays)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        var today = clock.Today();
        var rows = await (from c in db.AssetInspectionCerts join a in db.LongTermAssets on c.AssetId equals a.Id where c.CompanyId == ctx.CompanyId && (assetId == null || c.AssetId == assetId)
                          orderby c.ExpiresOn descending, a.Code select new { c, a.Code, a.Name }).AsNoTracking().Take(ListLimits.Rows).ToListAsync();
        // Giấy cũ bị thay khi có giấy cùng loại ĐÃ đến ngày cấp với hạn dài hơn: giấy cấp cho tương lai không che giấy đang hiệu lực.
        var started = rows.Where(r => r.c.CancelledAt == null && r.c.IssuedOn <= today).GroupBy(r => (r.c.AssetId, r.c.Kind)).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.c.ExpiresOn).ThenByDescending(r => r.c.CreatedAt).First().c);
        bool Superseded(AssetInspectionCert c) => c.CancelledAt is null && started.TryGetValue((c.AssetId, c.Kind), out var by) && by.Id != c.Id && by.ExpiresOn >= c.ExpiresOn;
        return rows.Select(r => new InspectionView(r.c.Id, r.c.AssetId, r.Code, r.Name, r.c.Kind, r.c.CertNo, r.c.Issuer, r.c.IssuedOn, r.c.ExpiresOn, r.c.IssuedOn > today ? DueState.NotStarted : StateOf(r.c.ExpiresOn, today, days), r.c.ExpiresOn.DayNumber - today.DayNumber,
            Superseded(r.c), r.c.Note, r.c.CancelledAt, r.c.CancelReason, r.c.RowVersion)).ToList();
    }

    public async Task<AssetInspectionCert> SaveInspectionAsync(SessionContext ctx, Guid? id, InspectionInput input, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.AssetManage);
        if (!Enum.IsDefined(input.Kind)) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn loại kiểm định.");
        var no = Text(input.CertNo, 100, "Số giấy chứng nhận") ?? throw new DomainException(ErrorCodes.ValidationFailed, "Ghi số giấy chứng nhận.");
        if (input.ExpiresOn < input.IssuedOn) throw new DomainException(ErrorCodes.ValidationFailed, "Ngày hết hạn phải từ ngày cấp trở đi.");
        return await db.InTransactionAsync(async () =>
        {
            var a = await db.LongTermAssets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.AssetId && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Thẻ tài sản không tồn tại.");
            if (a.Status == AssetStatus.Cancelled) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Thẻ {a.Code} đã hủy.");
            AssetInspectionCert c;
            if (id is { } known)
            {
                c = await LoadCertAsync(ctx, known);
                RowVersionCheck.Require(expectedRowVersion, c.RowVersion, $"Giấy chứng nhận {c.CertNo}");
                c.RowVersion++;
            }
            else db.AssetInspectionCerts.Add(c = new() { Id = Ids.New(), CompanyId = ctx.CompanyId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId, RowVersion = 1 });
            (c.AssetId, c.Kind, c.CertNo, c.Issuer, c.IssuedOn, c.ExpiresOn, c.Note) = (a.Id, input.Kind, no, Text(input.Issuer, 250, "Đơn vị cấp"), input.IssuedOn, input.ExpiresOn, Text(input.Note, 500, "Ghi chú"));
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset_inspection.save", "asset", a.Id.ToString(), new { a.Code, kind = c.Kind.ToString(), c.CertNo, c.IssuedOn, c.ExpiresOn }, c.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    public async Task CancelInspectionAsync(SessionContext ctx, Guid id, string? reason, long? expectedRowVersion = null)
    {
        ctx.Require(Permissions.AssetManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi lý do hủy giấy chứng nhận.");
        await db.InTransactionAsync(async () =>
        {
            var c = await LoadCertAsync(ctx, id);
            RowVersionCheck.Require(expectedRowVersion, c.RowVersion, $"Giấy chứng nhận {c.CertNo}");
            (c.CancelledAt, c.CancelReason) = (clock.UtcNow, reason.Trim()); c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "asset_inspection.cancel", "asset", c.AssetId.ToString(), new { c.CertNo, reason }, c.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------ hạn phải nhắc, tình trạng 360 độ

    /// <summary>Bảo hiểm, kiểm định đã hết hạn, sắp hết hạn, chưa đến hiệu lực hoặc có khoảng trống của tài sản đang dùng. Đơn, giấy nối tiếp tính là còn hiệu lực liền.</summary>
    public async Task<IReadOnlyList<DueAlert>> AlertsAsync(SessionContext ctx, int days = DefaultAlertDays)
    {
        ctx.RequireAny(Permissions.ReportView, Permissions.AssetManage);
        if (days is < 0 or > 3650) throw new DomainException(ErrorCodes.ValidationFailed, "Số ngày nhắc phải từ 0 đến 3650.");
        return await DueAsync(db, ctx.CompanyId, clock.Today(), days);
    }

    internal static async Task<IReadOnlyList<DueAlert>> DueAsync(HakDbContext db, Guid companyId, DateOnly today, int days)
    {
        var (policies, certs) = await CoveragesAsync(db, companyId, today, days);
        var codes = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == companyId && a.Status == AssetStatus.Active).ToDictionaryAsync(a => a.Id, a => a.Code);
        bool Due(Coverage c) => c.State != DueState.Valid || c.Gap is not null;
        DateOnly Date(Coverage c) => c.State == DueState.NotStarted ? c.StartsOn!.Value : c.Until;
        return policies.Where(p => Due(p.Cover)).GroupBy(p => (p.Policy.Id, At: Date(p.Cover), p.Cover.Note))
                .Select(g => new DueAlert("insurance", g.Key.Id, g.Count() == 1 ? g.First().AssetId : null, g.First().Policy.PolicyNo, string.Join(", ", g.Select(x => codes[x.AssetId]).Order(StringComparer.Ordinal)), g.Key.At, g.Key.At.DayNumber - today.DayNumber, g.Key.Note))
            .Concat(certs.Where(c => Due(c.Cover)).Select(c => new DueAlert("inspection", c.Cert.Id, c.Cert.AssetId, c.Cert.CertNo, codes[c.Cert.AssetId], Date(c.Cover), Date(c.Cover).DayNumber - today.DayNumber, c.Cover.Note)))
            .OrderBy(a => a.Until).ThenBy(a => a.Reference, StringComparer.Ordinal).ToList();
    }

    /// <summary>Hiệu lực của từng loại bảo hiểm, kiểm định trên từng tài sản đang dùng, kèm đơn, giấy quyết định ngày hết hạn.</summary>
    private static async Task<(List<(Guid AssetId, AssetInsurancePolicy Policy, Coverage Cover)> Policies, List<(AssetInspectionCert Cert, Coverage Cover)> Certs)> CoveragesAsync(HakDbContext db, Guid companyId, DateOnly today, int days)
    {
        var items = await (from i in db.AssetInsuranceItems join p in db.AssetInsurancePolicies on i.PolicyId equals p.Id join a in db.LongTermAssets on i.AssetId equals a.Id
                           where p.CompanyId == companyId && p.Status == InsurancePolicyStatus.Active && a.Status == AssetStatus.Active select new { i.AssetId, p }).AsNoTracking().ToListAsync();
        var certs = await (from c in db.AssetInspectionCerts join a in db.LongTermAssets on c.AssetId equals a.Id where c.CompanyId == companyId && c.CancelledAt == null && a.Status == AssetStatus.Active select c).AsNoTracking().ToListAsync();
        var policies = items.GroupBy(x => (x.AssetId, x.p.Kind)).Select(g =>
        {
            var list = g.Select(x => x.p).OrderBy(p => p.CreatedAt).ToList();
            var cover = Coverage.Of(list.Select(p => (p.FromDate, p.ToDate)).ToList(), today, days)!;
            return (g.Key.AssetId, list[cover.Index], cover);
        }).ToList();
        var inspections = certs.GroupBy(c => (c.AssetId, c.Kind)).Select(g =>
        {
            var list = g.OrderBy(c => c.CreatedAt).ToList();
            var cover = Coverage.Of(list.Select(c => (c.IssuedOn, c.ExpiresOn)).ToList(), today, days)!;
            return (list[cover.Index], cover);
        }).ToList();
        return (policies, inspections);
    }

    /// <summary>Nhiều loại thì nêu loại đáng lo nhất: quá hạn, chưa đến hiệu lực, sắp hết hạn, khoảng trống, còn hạn; cùng mức thì ngày sớm hơn.</summary>
    private static Coverage? Worst(IEnumerable<Coverage> all)
        => all.OrderByDescending(c => c.State switch { DueState.Expired => 4, DueState.NotStarted => 3, DueState.Expiring => 2, _ => 1 }).ThenByDescending(c => c.Gap is not null).ThenBy(c => c.Until).FirstOrDefault();

    public async Task<IReadOnlyList<AssetCareRow>> CareAsync(SessionContext ctx, Guid? assetId = null, int days = DefaultAlertDays)
    {
        ctx.Require(Permissions.ReportView);
        var today = clock.Today();
        var assets = await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.Status != AssetStatus.Cancelled && (assetId == null || a.Id == assetId)).ToListAsync();
        var history = await AssetService.HistoryAsync(db, ctx.CompanyId);
        var places = (await db.AssetAssignments.AsNoTracking().Where(x => x.CompanyId == ctx.CompanyId && x.EndDate == null).ToListAsync()).ToLookup(x => x.AssetId);
        var repairs = await db.AssetRepairs.AsNoTracking().Include(r => r.Materials).Where(r => r.CompanyId == ctx.CompanyId && r.Status != RepairStatus.Cancelled && r.Status != RepairStatus.Rejected && (assetId == null || r.AssetId == assetId)).ToListAsync();
        var done = repairs.Where(r => r.Status is RepairStatus.Completed or RepairStatus.Closed).ToList();
        var costs = await AssetRepairCosts.LoadAsync(db, done);
        var byAsset = repairs.ToLookup(r => r.AssetId);
        var premiums = await db.AssetInsurancePolicies.Where(p => p.CompanyId == ctx.CompanyId && p.PrepaidAssetId != null).Select(p => p.PrepaidAssetId!.Value).ToListAsync();
        var children = (await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.ParentAssetId != null && (a.Status == AssetStatus.Active || a.Status == AssetStatus.Disposed) && !premiums.Contains(a.Id)).ToListAsync());
        var childIds = children.Select(c => c.Id).ToList();
        var spread = (await db.DepreciationEntries.AsNoTracking().Where(e => childIds.Contains(e.AssetId) && e.VoidedAt == null).Select(e => new { e.AssetId, e.Amount }).ToListAsync()).GroupBy(e => e.AssetId).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
        var ofAsset = children.ToLookup(c => c.ParentAssetId!.Value);
        var pauses = (await db.AssetSuspensions.AsNoTracking().Where(s => s.CompanyId == ctx.CompanyId && s.CancelledAt == null && s.FromDate <= today && (s.ResumedDate == null || s.ResumedDate > today)).ToListAsync()).ToLookup(s => s.AssetId);
        var (policies, certs) = await CoveragesAsync(db, ctx.CompanyId, today, days);
        var insured = policies.ToLookup(p => p.AssetId, p => p.Cover); var inspected = certs.ToLookup(c => c.Cert.AssetId, c => c.Cover);
        // Tiền bồi thường đã nhận, theo phiếu sửa chữa của tài sản.
        var paid = (await (from c in db.AssetInsuranceClaims join r in db.AssetRepairs on c.RepairId equals r.Id where c.CompanyId == ctx.CompanyId && c.Status == InsuranceClaimStatus.Paid select new { r.AssetId, c.ApprovedAmount }).AsNoTracking().ToListAsync())
            .GroupBy(x => x.AssetId).ToDictionary(g => g.Key, g => g.Sum(x => x.ApprovedAmount ?? 0));
        return assets.Select(a =>
        {
            var mine = done.Where(r => r.AssetId == a.Id).ToList();
            var cards = ofAsset[a.Id].ToList();
            // Phiếu đại tu chuyển chi phí sang thẻ trả trước: cùng số tiền ở hai nơi, lấy số lớn hơn một lần.
            var linked = mine.Sum(r => Math.Max(costs[r.Id].Total, cards.Where(c => c.SourceRepairId == r.Id).Sum(c => c.OriginalCost)));
            var total = linked + cards.Where(c => mine.All(r => r.Id != c.SourceRepairId)).Sum(c => c.OriginalCost);
            var cost = a.OriginalCost + history[a.Id].CostTo(DateOnly.MaxValue);
            var (insurance, inspection) = (Worst(insured[a.Id]), Worst(inspected[a.Id]));
            var overhaul = cards.Sum(c => c.OriginalCost); var allocated = cards.Sum(c => c.OpeningAccumulated + spread.GetValueOrDefault(c.Id));
            var place = places[a.Id].FirstOrDefault();
            return new AssetCareRow(a.Id, place?.Department, place?.Custodian, mine.Count, mine.Sum(r => costs[r.Id].Total), mine.Sum(r => costs[r.Id].MaterialProvisional), mine.Sum(r => costs[r.Id].Declared),
                overhaul, allocated, total, cost, cost == 0 ? null : MoneyMath.Round(total * 100 / cost, 2),
                insurance?.State ?? DueState.None, insurance?.Until, StateOf(a.WarrantyUntil, today, days), a.WarrantyUntil, inspection?.State ?? DueState.None, inspection?.Until,
                byAsset[a.Id].Any(r => r.Status is RepairStatus.InProgress or RepairStatus.Testing), pauses[a.Id].Any(), pauses[a.Id].Any(s => s.PauseDepreciation),
                insurance?.Note, inspection?.Note, byAsset[a.Id].Count(r => r.Status is not (RepairStatus.Completed or RepairStatus.Closed)), mine.Sum(r => costs[r.Id].Material), mine.Sum(r => costs[r.Id].Labour),
                paid.GetValueOrDefault(a.Id), overhaul - allocated);
        }).ToList();
    }

    private async Task<AssetInsurancePolicy> LoadPolicyAsync(SessionContext ctx, Guid id)
        => await db.AssetInsurancePolicies.Include(p => p.Items).FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Đơn bảo hiểm không tồn tại.");

    private async Task<AssetInspectionCert> LoadCertAsync(SessionContext ctx, Guid id)
    {
        var c = await db.AssetInspectionCerts.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Giấy chứng nhận không tồn tại.");
        return c.CancelledAt is null ? c : throw new DomainException(ErrorCodes.InvalidStateTransition, $"Giấy chứng nhận {c.CertNo} đã hủy.");
    }

    private static void Money(decimal amount, string what)
    {
        if (amount < 0 || !MoneyMath.HasAtMostDecimals(amount, MoneyMath.StorageScale)) throw new DomainException(ErrorCodes.ValidationFailed, $"{what} không được âm, tối đa 4 chữ số thập phân.");
    }

    private static string? Text(string? v, int max, string label)
    {
        var x = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        return x?.Length > max ? throw new DomainException(ErrorCodes.ValidationFailed, $"{label} tối đa {max} ký tự.") : x;
    }
}
