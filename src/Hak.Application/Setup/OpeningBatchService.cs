using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Reconciliation;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

/// <summary>Tổng kiểm soát một tài khoản lấy từ hệ thống cũ: dư Nợ, dư Có tách hai phía.</summary>
public sealed record OpeningBatchTotalInput(string AccountCode, decimal Debit, decimal Credit);

/// <param name="Modules">Mã phân hệ áp dụng (<see cref="OpeningModules"/>).</param>
/// <param name="ClearingAccountCode">TK trung gian tồn kho đầu kỳ (bắt buộc khi có phân hệ tồn kho).</param>
/// <param name="WarehouseCodes">Kho phải có phiếu nhập tồn đầu kỳ.</param>
/// <param name="ExpectedLines">Số dòng số dư của nguồn cũ, để so với số dòng chứng từ số dư đầu kỳ.</param>
public sealed record OpeningBatchInput(string Code, DateOnly Cutoff, string SourceSystem, IReadOnlyList<string>? Modules, string? ClearingAccountCode,
    IReadOnlyList<string>? WarehouseCodes, int? ExpectedLines, IReadOnlyList<OpeningBatchTotalInput>? Totals, bool NoOpening = false, string? NoOpeningReason = null, string? Note = null);

public sealed record OpeningBatchTotalView(string AccountCode, string AccountName, decimal Debit, decimal Credit);
public sealed record OpeningBatchEntryView(string Kind, string? VoucherNumber, string? Documents, string? Reason, DateTime CreatedAt, string CreatedBy, bool Released);
public sealed record OpeningBatchView(Guid Id, string Code, int Version, DateOnly Cutoff, string FiscalYear, string Currency, string SourceSystem, bool NoOpening, string? NoOpeningReason,
    IReadOnlyList<string> Modules, string? ClearingAccountCode, IReadOnlyList<string> Warehouses, int? ExpectedLines, string? Note, string Status,
    string CreatedBy, DateTime CreatedAt, string? CheckedBy, DateTime? CheckedAt, long RowVersion, IReadOnlyList<OpeningBatchTotalView> Totals, IReadOnlyList<OpeningBatchEntryView> Entries);

/// <summary>
/// Đợt chuyển số đầu kỳ (rà soát đợt 23): người lập khai ngày cắt, nguồn, phân hệ, kho, TK trung gian và tổng kiểm soát từ hệ thống cũ; người kiểm chỉ xác nhận được khi
/// đối chiếu số dư ban đầu tại ngày cắt không còn chênh lệch và đủ dữ liệu. Mỗi công ty chỉ một đợt còn hiệu lực cho một ngày cắt; muốn bổ sung thì sửa khai báo (tăng phiên bản).
/// Không tạo, không sửa chứng từ hay sổ cái.
/// </summary>
public sealed class OpeningBatchService(HakDbContext db, IClock clock, AuditService audit, OpeningReconciliationService reconciliation)
{
    public async Task<IReadOnlyList<OpeningBatchView>> ListAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.VoucherView, Permissions.ReportView, Permissions.VoucherCreate, Permissions.StockDocument);
        var batches = await db.OpeningBatches.AsNoTracking().Include(b => b.Totals).Include(b => b.Warehouses)
            .Where(b => b.CompanyId == ctx.CompanyId && b.Status != OpeningBatch.Cancelled).OrderByDescending(b => b.Cutoff).ThenBy(b => b.Code).ToListAsync();
        return await ViewsAsync(ctx.CompanyId, batches);
    }

    public async Task<OpeningBatchView> GetAsync(SessionContext ctx, Guid id)
    {
        ctx.RequireAny(Permissions.VoucherView, Permissions.ReportView, Permissions.VoucherCreate, Permissions.StockDocument);
        var b = await db.OpeningBatches.AsNoTracking().Include(x => x.Totals).Include(x => x.Warehouses).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Không tìm thấy đợt chuyển số.");
        return (await ViewsAsync(ctx.CompanyId, [b]))[0];
    }

    public async Task<OpeningBatchView> CreateAsync(SessionContext ctx, OpeningBatchInput input)
    {
        ctx.Require(Permissions.VoucherCreate);
        var id = await db.InTransactionAsync(async () =>
        {
            var code = (input.Code ?? "").Trim().ToUpperInvariant();
            if (!SetupService.IsValidCode(code)) throw new DomainException(ErrorCodes.ValidationFailed, $"Mã đợt '{code}' không hợp lệ (chỉ A–Z, 0–9, _ . -; tối đa 30 ký tự).");
            if (await db.OpeningBatches.AnyAsync(b => b.CompanyId == ctx.CompanyId && b.Code == code))
                throw new DomainException(ErrorCodes.DuplicateCode, $"Mã đợt {code} đã có; muốn bổ sung thì sửa đợt đó (phiên bản tăng lên).");
            var batch = new OpeningBatch { Id = Ids.New(), CompanyId = ctx.CompanyId, Code = code, CreatedBy = ctx.UserId, CreatedAt = clock.UtcNow, RowVersion = 1 };
            await ApplyAsync(ctx, batch, input);
            db.OpeningBatches.Add(batch);
            await audit.AppendAsync(ctx.CompanyId, ctx, "opening_batch.create", "opening_batch", batch.Id.ToString(), Summary(batch), batch.RowVersion);
            await db.SaveChangesAsync();
            return batch.Id;
        });
        return await GetAsync(ctx, id);
    }

    public async Task<OpeningBatchView> UpdateAsync(SessionContext ctx, Guid id, long expectedRowVersion, OpeningBatchInput input)
    {
        ctx.Require(Permissions.VoucherCreate);
        await db.InTransactionAsync(async () =>
        {
            var batch = await LoadAsync(ctx, id, expectedRowVersion);
            if (batch.Status != OpeningBatch.Draft) throw new DomainException(ErrorCodes.ValidationFailed, $"Đợt {batch.Code} đã kiểm; bấm Mở lại trước khi sửa khai báo.");
            if (!string.Equals((input.Code ?? "").Trim(), batch.Code, StringComparison.OrdinalIgnoreCase))
                throw new DomainException(ErrorCodes.ValidationFailed, "Không đổi mã đợt; lập đợt mới nếu là nguồn khác.");
            db.OpeningBatchTotals.RemoveRange(batch.Totals);
            db.OpeningBatchWarehouses.RemoveRange(batch.Warehouses);
            batch.Totals = [];
            batch.Warehouses = [];
            await ApplyAsync(ctx, batch, input);
            db.OpeningBatchTotals.AddRange(batch.Totals);
            db.OpeningBatchWarehouses.AddRange(batch.Warehouses);
            batch.Version++;
            batch.UpdatedBy = ctx.UserId; batch.UpdatedAt = clock.UtcNow; batch.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "opening_batch.update", "opening_batch", batch.Id.ToString(), Summary(batch), batch.RowVersion);
            await db.SaveChangesAsync();
        });
        return await GetAsync(ctx, id);
    }

    /// <summary>
    /// Người kiểm xác nhận đợt: đối chiếu số dư ban đầu tại ngày cắt phải ở trạng thái "Đã đối chiếu" (không chênh lệch, đủ dữ liệu), mọi chứng từ số dư đầu kỳ của năm đã ghi sổ.
    /// Công ty bắt buộc người duyệt khác người lập thì người kiểm phải khác người lập và người sửa đợt.
    /// </summary>
    public async Task<OpeningBatchView> CheckAsync(SessionContext ctx, Guid id, long expectedRowVersion)
    {
        ctx.Require(Permissions.VoucherApprove);
        ctx.Require(Permissions.ReportView);
        var peek = await db.OpeningBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id && b.CompanyId == ctx.CompanyId)
                   ?? throw new DomainException(ErrorCodes.NotFound, "Không tìm thấy đợt chuyển số.");
        var report = await reconciliation.RunAsync(ctx, peek.Cutoff);
        if (report.State != OpeningReconcileState.Reconciled)
            throw new DomainException(ErrorCodes.ValidationFailed, $"Đợt {peek.Code} chưa kiểm được: đối chiếu tại ngày {peek.Cutoff.Vn()} đang ở trạng thái \"{OpeningReconcileState.Vietnamese(report.State)}\" "
                + $"({report.Differences} mục chênh lệch, {report.Warnings} mục cảnh báo). Xử lý các mục ở bảng đối chiếu rồi kiểm lại.");
        await db.InTransactionAsync(async () =>
        {
            var batch = await LoadAsync(ctx, id, expectedRowVersion);
            if (batch.Status != OpeningBatch.Draft) throw new DomainException(ErrorCodes.ValidationFailed, $"Đợt {batch.Code} không ở trạng thái đang khai.");
            var distinct = await db.Companies.Where(c => c.Id == ctx.CompanyId).Select(c => c.RequireDistinctApprover).FirstAsync();
            if (distinct && (batch.CreatedBy == ctx.UserId || batch.UpdatedBy == ctx.UserId))
                throw new DomainException(ErrorCodes.ValidationFailed, "Công ty yêu cầu người kiểm khác người lập: người đã lập hoặc sửa đợt này không tự kiểm được.");
            batch.Status = OpeningBatch.Checked;
            batch.CheckedBy = ctx.UserId; batch.CheckedAt = clock.UtcNow; batch.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "opening_batch.check", "opening_batch", batch.Id.ToString(),
                new { batch.Code, batch.Version, batch.Cutoff, report.Matched, report.Warnings }, batch.RowVersion);
            await db.SaveChangesAsync();
        });
        return await GetAsync(ctx, id);
    }

    /// <summary>Mở lại đợt đã kiểm để bổ sung: về Đang khai, phiên bản tăng, bỏ xác nhận kiểm; phải kiểm lại.</summary>
    public async Task<OpeningBatchView> ReopenAsync(SessionContext ctx, Guid id, long expectedRowVersion)
    {
        ctx.Require(Permissions.VoucherCreate);
        await db.InTransactionAsync(async () =>
        {
            var batch = await LoadAsync(ctx, id, expectedRowVersion);
            if (batch.Status != OpeningBatch.Checked) throw new DomainException(ErrorCodes.ValidationFailed, $"Đợt {batch.Code} chưa kiểm nên không cần mở lại.");
            batch.Status = OpeningBatch.Draft; batch.Version++;
            batch.CheckedBy = null; batch.CheckedAt = null;
            batch.UpdatedBy = ctx.UserId; batch.UpdatedAt = clock.UtcNow; batch.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "opening_batch.reopen", "opening_batch", batch.Id.ToString(), new { batch.Code, batch.Version }, batch.RowVersion);
            await db.SaveChangesAsync();
        });
        return await GetAsync(ctx, id);
    }

    /// <summary>Bỏ đợt đang khai chưa có lần nhập nào còn hiệu lực.</summary>
    public async Task CancelAsync(SessionContext ctx, Guid id, long expectedRowVersion)
    {
        ctx.Require(Permissions.VoucherCreate);
        await db.InTransactionAsync(async () =>
        {
            var batch = await LoadAsync(ctx, id, expectedRowVersion);
            if (batch.Status != OpeningBatch.Draft) throw new DomainException(ErrorCodes.ValidationFailed, $"Đợt {batch.Code} đã kiểm; mở lại trước khi bỏ.");
            if (await db.OpeningBatchEntries.AnyAsync(e => e.BatchId == id && e.ReleasedAt == null))
                throw new DomainException(ErrorCodes.ValidationFailed, $"Đợt {batch.Code} đã có lần nhập số dư hoặc tồn kho; hủy, đảo các chứng từ đó trước, hoặc sửa khai báo thay vì bỏ đợt.");
            batch.Status = OpeningBatch.Cancelled; batch.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "opening_batch.cancel", "opening_batch", batch.Id.ToString(), new { batch.Code }, batch.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    private async Task<OpeningBatch> LoadAsync(SessionContext ctx, Guid id, long expectedRowVersion)
    {
        var batch = await db.OpeningBatches.Include(b => b.Totals).Include(b => b.Warehouses).FirstOrDefaultAsync(b => b.Id == id && b.CompanyId == ctx.CompanyId)
                    ?? throw new DomainException(ErrorCodes.NotFound, "Không tìm thấy đợt chuyển số.");
        if (batch.RowVersion != expectedRowVersion)
            throw new DomainException(ErrorCodes.ConcurrencyConflict, $"Đợt {batch.Code} vừa được người khác sửa; tải lại rồi làm lại.");
        return batch;
    }

    private async Task ApplyAsync(SessionContext ctx, OpeningBatch batch, OpeningBatchInput input)
    {
        var year = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(y => y.CompanyId == ctx.CompanyId && y.StartDate <= input.Cutoff && y.EndDate >= input.Cutoff)
                   ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, $"Chưa mở năm tài chính chứa ngày cắt {input.Cutoff.Vn()}: mở năm ở màn Thiết lập trước khi khai đợt chuyển số.");
        if (await db.OpeningBatches.AnyAsync(b => b.CompanyId == ctx.CompanyId && b.Id != batch.Id && b.Cutoff == input.Cutoff && b.Status != OpeningBatch.Cancelled))
            throw new DomainException(ErrorCodes.ValidationFailed, $"Đã có đợt chuyển số khác cho ngày cắt {input.Cutoff.Vn()}; bổ sung vào đợt đó (sửa khai báo) thay vì lập đợt mới.");
        var source = (input.SourceSystem ?? "").Trim();
        if (source.Length == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Ghi hệ thống nguồn của số liệu (phần mềm cũ, tệp, người cung cấp).");
        if (source.Length > 120) throw new DomainException(ErrorCodes.ValidationFailed, "Hệ thống nguồn tối đa 120 ký tự.");
        var functional = await db.Companies.Where(c => c.Id == ctx.CompanyId).Select(c => c.FunctionalCurrency).FirstAsync();
        var dp = await db.Currencies.Where(c => c.Code == functional).Select(c => c.DecimalPlaces).FirstAsync();
        batch.Cutoff = input.Cutoff; batch.FiscalYearId = year.Id; batch.Currency = functional; batch.SourceSystem = source;
        batch.Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim()[..Math.Min(500, input.Note.Trim().Length)];
        batch.NoOpening = input.NoOpening;
        if (input.NoOpening)
        {
            var reason = (input.NoOpeningReason ?? "").Trim();
            if (reason.Length < 5) throw new DomainException(ErrorCodes.ValidationFailed, "Xác nhận không có số đầu kỳ phải ghi lý do (ví dụ: công ty mới thành lập, chưa phát sinh).");
            if ((input.Totals?.Count ?? 0) > 0 || (input.WarehouseCodes?.Count ?? 0) > 0)
                throw new DomainException(ErrorCodes.ValidationFailed, "Đợt xác nhận không có số đầu kỳ thì không khai tổng kiểm soát hay kho.");
            var opb = await db.Vouchers.Where(v => v.CompanyId == ctx.CompanyId && v.FiscalYearId == year.Id && v.VoucherType == VoucherTypes.OpeningBalance
                                                   && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed).Select(v => v.Number).ToListAsync();
            if (opb.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Năm chứa ngày cắt đã có chứng từ số dư đầu kỳ {string.Join(", ", opb)}: không xác nhận được là không có số đầu kỳ.");
            batch.NoOpeningReason = reason[..Math.Min(500, reason.Length)];
            batch.Modules = ""; batch.ClearingAccountId = null; batch.ExpectedLines = null;
            return;
        }
        batch.NoOpeningReason = null;
        var modules = (input.Modules ?? []).Select(m => m.Trim().ToUpperInvariant()).Where(m => m.Length > 0).Distinct().ToList();
        if (modules.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ít nhất một phân hệ chuyển số (số dư tài khoản, công nợ, tồn kho…).");
        var unknown = modules.Where(m => !OpeningModules.Names.ContainsKey(m)).ToList();
        if (unknown.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Phân hệ không có: {string.Join(", ", unknown)}.");
        batch.Modules = string.Join(",", modules);
        if (input.ExpectedLines is < 0) throw new DomainException(ErrorCodes.ValidationFailed, "Số dòng nguồn không âm.");
        batch.ExpectedLines = input.ExpectedLines;

        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Code, StringComparer.Ordinal);
        batch.ClearingAccountId = null;
        if (Code(input.ClearingAccountCode) is { } clearingCode)
        {
            if (!accounts.TryGetValue(clearingCode, out var clearing)) throw new DomainException(ErrorCodes.ValidationFailed, $"TK trung gian {clearingCode} không tồn tại.");
            if (!clearing.IsPostable || !clearing.IsActive || clearing.RequiresPartner)
                throw new DomainException(ErrorCodes.ValidationFailed, $"TK trung gian {clearingCode} phải là TK chi tiết đang dùng, không theo dõi đối tượng.");
            batch.ClearingAccountId = clearing.Id;
        }
        var warehouseCodes = (input.WarehouseCodes ?? []).Select(Code).OfType<string>().Distinct().ToList();
        if (modules.Contains(OpeningModules.Stock))
        {
            if (batch.ClearingAccountId is null) throw new DomainException(ErrorCodes.ValidationFailed, "Đợt có chuyển tồn kho phải khai TK trung gian tồn kho đầu kỳ.");
            if (warehouseCodes.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Đợt có chuyển tồn kho phải khai các kho có tồn đầu kỳ.");
        }
        else if (warehouseCodes.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, "Khai kho chỉ khi đợt có phân hệ tồn kho.");
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == ctx.CompanyId && warehouseCodes.Contains(w.Code)).ToListAsync();
        var missingWh = warehouseCodes.Except(warehouses.Select(w => w.Code)).ToList();
        if (missingWh.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Kho không tồn tại: {string.Join(", ", missingWh)}.");
        var inactiveWh = warehouses.Where(w => !w.IsActive).Select(w => w.Code).ToList();
        if (inactiveWh.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, $"Kho đã ngừng sử dụng: {string.Join(", ", inactiveWh)}.");
        batch.Warehouses = warehouses.Select(w => new OpeningBatchWarehouse { BatchId = batch.Id, WarehouseId = w.Id }).ToList();

        var totals = new List<OpeningBatchTotal>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in input.Totals ?? [])
        {
            var code = Code(t.AccountCode) ?? throw new DomainException(ErrorCodes.ValidationFailed, "Dòng tổng kiểm soát thiếu mã TK.");
            if (!seen.Add(code)) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {code} khai hai lần trong tổng kiểm soát; gộp thành một dòng, dư Nợ và dư Có ghi riêng hai cột.");
            if (!accounts.TryGetValue(code, out var acc)) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {code} trong tổng kiểm soát không tồn tại.");
            if (!acc.IsPostable) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {code} là TK tổng hợp; tổng kiểm soát khai theo TK chi tiết.");
            if (t.Debit < 0 || t.Credit < 0) throw new DomainException(ErrorCodes.ValidationFailed, $"TK {code}: dư Nợ, dư Có không âm.");
            if (!MoneyMath.HasAtMostDecimals(t.Debit, dp) || !MoneyMath.HasAtMostDecimals(t.Credit, dp))
                throw new DomainException(ErrorCodes.ValidationFailed, $"TK {code}: số tiền {functional} tối đa {dp} chữ số thập phân.");
            if (acc.Id == batch.ClearingAccountId && (t.Debit != 0 || t.Credit != 0))
                throw new DomainException(ErrorCodes.ValidationFailed, $"TK trung gian {code} phải về 0 tại ngày cắt; không khai số dư cho TK này.");
            totals.Add(new OpeningBatchTotal { Id = Ids.New(), BatchId = batch.Id, AccountId = acc.Id, Debit = t.Debit, Credit = t.Credit });
        }
        batch.Totals = totals;
    }

    private static string? Code(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToUpperInvariant();

    private static object Summary(OpeningBatch b) => new
    {
        b.Code, b.Version, b.Cutoff, b.SourceSystem, b.NoOpening, b.Modules, b.ClearingAccountId, b.ExpectedLines,
        totals = b.Totals.Count, debit = b.Totals.Sum(t => t.Debit), credit = b.Totals.Sum(t => t.Credit), warehouses = b.Warehouses.Count,
    };

    private async Task<IReadOnlyList<OpeningBatchView>> ViewsAsync(Guid companyId, List<OpeningBatch> batches)
    {
        var ids = batches.Select(b => b.Id).ToList();
        var entries = await db.OpeningBatchEntries.AsNoTracking().Where(e => ids.Contains(e.BatchId)).OrderBy(e => e.CreatedAt).ToListAsync();
        var voucherIds = entries.Select(e => e.VoucherId).OfType<Guid>().ToList();
        var numbers = await db.Vouchers.AsNoTracking().Where(v => voucherIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Number);
        var people = batches.SelectMany(b => new[] { b.CreatedBy, b.CheckedBy ?? Guid.Empty }).Concat(entries.Select(e => e.CreatedBy)).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var accountIds = batches.SelectMany(b => b.Totals.Select(t => t.AccountId).Append(b.ClearingAccountId ?? Guid.Empty)).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => new { a.Code, a.Name });
        var whIds = batches.SelectMany(b => b.Warehouses.Select(w => w.WarehouseId)).Distinct().ToList();
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code);
        var yearIds = batches.Select(b => b.FiscalYearId).Distinct().ToList();
        var years = await db.FiscalYears.AsNoTracking().Where(y => y.CompanyId == companyId && yearIds.Contains(y.Id)).ToDictionaryAsync(y => y.Id, y => y.Code);
        return batches.Select(b => new OpeningBatchView(b.Id, b.Code, b.Version, b.Cutoff, years.GetValueOrDefault(b.FiscalYearId, ""), b.Currency, b.SourceSystem, b.NoOpening, b.NoOpeningReason,
            b.Modules.Split(',', StringSplitOptions.RemoveEmptyEntries), b.ClearingAccountId is { } c ? accounts.GetValueOrDefault(c)?.Code : null,
            b.Warehouses.Select(w => warehouses.GetValueOrDefault(w.WarehouseId, "")).OrderBy(x => x, StringComparer.Ordinal).ToList(), b.ExpectedLines, b.Note, b.Status,
            names.GetValueOrDefault(b.CreatedBy, ""), b.CreatedAt, b.CheckedBy is { } cb ? names.GetValueOrDefault(cb, "") : null, b.CheckedAt, b.RowVersion,
            b.Totals.Select(t => new OpeningBatchTotalView(accounts.GetValueOrDefault(t.AccountId)?.Code ?? "", accounts.GetValueOrDefault(t.AccountId)?.Name ?? "", t.Debit, t.Credit))
                .OrderBy(t => t.AccountCode, StringComparer.Ordinal).ToList(),
            entries.Where(e => e.BatchId == b.Id).Select(e => new OpeningBatchEntryView(e.Kind, e.VoucherId is { } v ? numbers.GetValueOrDefault(v) : null, e.Documents, e.Reason, e.CreatedAt,
                names.GetValueOrDefault(e.CreatedBy, ""), e.ReleasedAt is not null)).ToList())).ToList();
    }
}
