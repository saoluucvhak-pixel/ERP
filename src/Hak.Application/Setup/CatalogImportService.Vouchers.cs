using Hak.Application.Accounting;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Setup;

/// <summary>
/// One line of a voucher file (migration of transactions from another system): lines with the same <see cref="Key"/> form one
/// voucher. Number / description of the source voucher are kept in the description.
/// </summary>
public sealed record VoucherImportRow(int Line, string? Key, string? Date, string? Number = null, string? Description = null, string? AccountCode = null,
    string? PartnerCode = null, string? Debit = null, string? Credit = null, string? Currency = null, string? ForeignAmount = null, string? LineDescription = null,
    string? Type = null, string? CostCenterCode = null);

/// <summary>Nguồn của lần nhập: tên tệp, tên trang (ghi vào lô nhập để người duyệt nhận ra).</summary>
public sealed record ImportSourceInfo(string? FileName, string? SheetName);

/// <summary>Phạm vi của lệnh hàng loạt: một lô nhập, hoặc mọi chứng từ nhập của công ty khi chọn rõ <see cref="AllCompany"/>. Không chọn gì thì bị từ chối.</summary>
public sealed record ImportScope(Guid? BatchId = null, bool AllCompany = false);
public enum ImportAction { Submit, ApproveAndPost }

/// <summary>
/// Kết quả từng chứng từ: <c>submitted</c>, <c>posted</c>; <c>approved_not_posted</c> (đã duyệt nhưng ghi sổ lỗi, chạy lại sẽ chỉ ghi sổ);
/// <c>submit_failed</c>, <c>approve_failed</c> (chưa đổi trạng thái); <c>changed</c> (chứng từ đã khác lúc xem trước, không làm gì).
/// </summary>
public sealed record ImportPostItem(Guid Id, string Number, DateOnly PostingDate, decimal Amount, string Outcome, string? Message);
/// <summary>Result of a bulk submit / approve-and-post of imported vouchers. <c>Failures</c> giữ cho nơi gọi cũ; danh sách đủ ở <c>Items</c>.</summary>
public sealed record ImportPostResult(int Done, IReadOnlyList<string> Failures, IReadOnlyList<ImportPostItem>? Items = null);

public sealed record ImportScopeVoucher(Guid Id, string Number, DateOnly PostingDate, decimal Amount, string Status, long RowVersion);
/// <summary>Xem trước phạm vi lệnh: số chứng từ, kỳ, tổng tiền, trạng thái, và dấu (fingerprint) phải gửi kèm lệnh ghi.</summary>
public sealed record ImportScopePreview(ImportAction Action, Guid? BatchId, bool AllCompany, int Count, DateOnly? From, DateOnly? To, decimal Total,
    IReadOnlyDictionary<string, int> Statuses, IReadOnlyList<ImportScopeVoucher> Vouchers, string Fingerprint);
/// <param name="Status">Committed: đã tạo chứng từ nháp; Failed: lần nhập bị từ chối vì lỗi, không tạo gì.</param>
/// <param name="LineCount">Số dòng của tệp; 0 với lô nhập trước khi có cột này.</param>
/// <param name="FileTotal">Tổng Nợ của tệp lúc nhập; <paramref name="Total"/> là tổng Nợ của các chứng từ hiện còn trong lô.</param>
public sealed record ImportBatchView(Guid Id, DateTime CreatedAt, string CreatedBy, string? FileName, string? SheetName, int VoucherCount, DateOnly? From, DateOnly? To,
    decimal Total, IReadOnlyDictionary<string, int> Statuses, string Status = VoucherImportBatch.Committed, int LineCount = 0, decimal FileTotal = 0, int IssueCount = 0, string Kind = "vouchers");
/// <summary>Một chứng từ của lô: số, ngày, tổng Nợ, trạng thái hiện tại, mã chứng từ trong tệp và dòng đầu tiên của nó trong tệp.</summary>
public sealed record ImportBatchVoucher(Guid Id, string Number, DateOnly PostingDate, decimal Amount, string Status, string? SourceKey, int? SourceLine, int? LineCount);
/// <summary>Chi tiết một lô: chứng từ (lô đã nhập) hoặc danh sách lỗi (lần nhập lỗi).</summary>
public sealed record ImportBatchDetail(ImportBatchView Batch, IReadOnlyList<ImportBatchVoucher> Vouchers, IReadOnlyList<ImportIssue> Issues);

public sealed partial class CatalogImportService
{
    /// <summary>Source system of imported vouchers; the source id is the file's voucher key, so the same voucher is never imported twice.</summary>
    public const string ImportSource = "HAK.IMPORT";

    /// <summary>
    /// Validates the whole file and (commit) creates one General-journal Draft per key — all or nothing. Every voucher then goes
    /// through submit → approve → post like any other (bulk actions below keep maker ≠ checker).
    /// </summary>
    public async Task<ImportResult> ImportVouchersAsync(SessionContext ctx, IReadOnlyList<VoucherImportRow> rows, bool commit, ImportSourceInfo? source = null)
    {
        ctx.Require(Permissions.VoucherCreate);
        ctx.Require(Permissions.DataImport);
        RequireSize(rows.Count);
        var issues = new List<ImportIssue>();
        var notes = new List<string>();
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Code, StringComparer.Ordinal);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).ToDictionaryAsync(p => p.Code, StringComparer.Ordinal);
        var centers = await db.CostCenters.AsNoTracking().Where(c => c.CompanyId == ctx.CompanyId).ToDictionaryAsync(c => c.Code.ToUpperInvariant(), StringComparer.Ordinal);
        var functional = await db.Companies.Where(c => c.Id == ctx.CompanyId).Select(c => c.FunctionalCurrency).FirstAsync();
        var currencies = await db.Currencies.AsNoTracking().ToDictionaryAsync(c => c.Code, c => c.DecimalPlaces, StringComparer.Ordinal);
        var dp = currencies[functional];
        var years = await db.FiscalYears.AsNoTracking().Where(y => y.CompanyId == ctx.CompanyId).Select(y => new { y.StartDate, y.EndDate }).ToListAsync();
        var existing = (await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId && v.SourceSystem == ImportSource && v.Status != VoucherStatus.Cancelled)
            .Select(v => v.SourceId!).ToListAsync()).ToHashSet(StringComparer.Ordinal);

        var groups = new List<(string Key, int FirstLine, DateOnly Date, string Description, string Type, List<VoucherLineInput> Lines)>();
        foreach (var g in rows.GroupBy(r => Norm(r.Key) ?? "").OrderBy(g => g.Min(r => r.Line)))
        {
            var first = g.OrderBy(r => r.Line).First();
            if (g.Key.Length == 0) { foreach (var r in g) issues.Add(new(r.Line, "Mã chứng từ", "Thiếu mã chứng từ (các dòng cùng mã là một chứng từ).")); continue; }
            if (g.Key.Length > 100) { issues.Add(new(first.Line, "Mã chứng từ", "Mã chứng từ tối đa 100 ký tự.")); continue; }
            if (existing.Contains(g.Key)) { issues.Add(new(first.Line, "Mã chứng từ", $"Chứng từ {g.Key} đã được nhập trước đây.")); continue; }
            var before = issues.Count;
            var dates = g.Select(r => Norm(r.Date)).Where(d => d is not null).Distinct().ToList();
            DateOnly date = default;
            if (dates.Count != 1) issues.Add(new(first.Line, "Ngày", dates.Count == 0 ? "Thiếu ngày chứng từ." : $"Các dòng của chứng từ {g.Key} có nhiều ngày khác nhau."));
            else if (!TryDate(dates[0]!, out date)) issues.Add(new(first.Line, "Ngày", $"Ngày '{dates[0]}' không hợp lệ (dùng yyyy-MM-dd hoặc dd/MM/yyyy)."));
            else if (!years.Any(y => y.StartDate <= date && date <= y.EndDate)) issues.Add(new(first.Line, "Ngày", $"Ngày {date:dd/MM/yyyy} chưa có năm tài chính."));
            // Voucher type: general journal (default) or closing entry (kết chuyển, CLS — left out of income-statement movements).
            var types = g.Select(r => Norm(r.Type)?.ToUpperInvariant()).Where(x => x is not null).Distinct().ToList();
            var type = VoucherTypes.General;
            if (types.Count > 1) issues.Add(new(first.Line, "Loại chứng từ", $"Các dòng của chứng từ {g.Key} có nhiều loại khác nhau."));
            else if (types.Count == 1)
            {
                type = types[0] switch { "GJ" or "CHUNG" or "TONG HOP" => VoucherTypes.General, "CLS" or "KET CHUYEN" or "KẾT CHUYỂN" => VoucherTypes.Closing, _ => "" };
                if (type.Length == 0) issues.Add(new(first.Line, "Loại chứng từ", $"Loại '{types[0]}' không hỗ trợ (GJ hoặc CLS – kết chuyển)."));
            }
            // Số chứng từ gốc là thông tin chung: dòng sau được để trống, nhưng hai số khác nhau là hai chứng từ dùng chung một mã, không tự gộp.
            var sourceNumbers = g.Where(r => Norm(r.Number) is not null).GroupBy(r => Norm(r.Number)!, StringComparer.Ordinal).ToList();
            if (sourceNumbers.Count > 1)
                issues.Add(new(sourceNumbers[1].Min(r => r.Line), "Số chứng từ gốc", $"Chứng từ {g.Key} có {sourceNumbers.Count} số gốc khác nhau: {string.Join(", ", sourceNumbers.Select(n => $"{n.Key} (dòng {string.Join(", ", n.Select(r => r.Line).Order())})"))}. Mỗi số gốc dùng một mã chứng từ riêng; không gộp."));
            var number = sourceNumbers.FirstOrDefault()?.Key;
            // Diễn giải: dòng đầu có chữ là diễn giải chứng từ; dòng có diễn giải khác (tệp chuyển từ phần mềm cũ hay ghi diễn giải theo dòng ở cột này) giữ chữ của mình trên dòng, không bị thay bằng dòng đầu.
            var texts = g.Select(r => Norm(r.Description)).Where(x => x is not null).Distinct(StringComparer.Ordinal).ToList();
            var text = texts.FirstOrDefault();
            if (texts.Count > 1) notes.Add($"Chứng từ {g.Key}: {texts.Count} diễn giải khác nhau; diễn giải chứng từ lấy dòng {g.Where(r => Norm(r.Description) == text).Min(r => r.Line)}, các dòng khác giữ diễn giải của mình.");
            var description = $"{(number is null ? "" : $"[{number}] ")}{text ?? "Chứng từ chuyển từ hệ thống cũ"}";

            var lines = new List<VoucherLineInput>();
            foreach (var r in g.OrderBy(r => r.Line))
            {
                var lineBefore = issues.Count;
                var code = Norm(r.AccountCode)?.ToUpperInvariant();
                Account? acc = null;
                if (code is null) issues.Add(new(r.Line, "Mã TK", "Thiếu mã tài khoản."));
                else if (!accounts.TryGetValue(code, out acc)) issues.Add(new(r.Line, "Mã TK", $"TK {code} không tồn tại."));
                else if (!acc.IsPostable) issues.Add(new(r.Line, "Mã TK", $"TK {code} là TK tổng hợp."));
                else if (!acc.IsActive) issues.Add(new(r.Line, "Mã TK", $"TK {code} đã ngừng dùng."));
                var partnerCode = Norm(r.PartnerCode)?.ToUpperInvariant();
                Domain.Catalog.BusinessPartner? partner = null;
                if (partnerCode is not null && !partners.TryGetValue(partnerCode, out partner)) issues.Add(new(r.Line, "Đối tượng", $"Đối tượng {partnerCode} không tồn tại."));
                if (acc is { RequiresPartner: true } && partnerCode is null) issues.Add(new(r.Line, "Đối tượng", $"TK {code} bắt buộc đối tượng."));
                var centerCode = Norm(r.CostCenterCode)?.ToUpperInvariant();
                Domain.Management.CostCenter? center = null;
                if (centerCode is not null && !centers.TryGetValue(centerCode, out center)) issues.Add(new(r.Line, "Mã bộ phận", $"Bộ phận {centerCode} không tồn tại."));
                else if (center is { IsActive: false }) issues.Add(new(r.Line, "Mã bộ phận", $"Bộ phận {centerCode} đã ngừng dùng."));
                var debit = Amount(r.Debit, r.Line, "Nợ", issues);
                var credit = Amount(r.Credit, r.Line, "Có", issues);
                if (debit < 0 || credit < 0) issues.Add(new(r.Line, "Số tiền", "Số tiền không được âm."));
                else if ((debit > 0) == (credit > 0)) issues.Add(new(r.Line, "Số tiền", "Mỗi dòng ghi đúng một bên: Nợ hoặc Có."));
                var amount = debit > 0 ? debit : credit;
                if (amount > 0 && !MoneyMath.HasAtMostDecimals(amount, dp)) issues.Add(new(r.Line, "Số tiền", $"Số tiền {functional} tối đa {dp} chữ số thập phân."));
                var (currency, foreign, rate) = ReadForeign(r.Line, r.Currency, r.ForeignAmount, amount, functional, dp, currencies, issues);
                if (issues.Count == lineBefore && acc is not null)
                {
                    var own = Norm(r.LineDescription) ?? (Norm(r.Description) is { } lineText && lineText != text ? lineText : null);
                    lines.Add(new VoucherLineInput(acc.Id, debit > 0 ? Side.Debit : Side.Credit, amount, partner?.Id, currency, foreign, rate, own, CostCenterId: center?.Id));
                }
            }
            if (issues.Count > before) continue;
            var d = lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount);
            var c = lines.Where(l => l.Side == Side.Credit).Sum(l => l.Amount);
            if (lines.Count < 2 || d != c) { issues.Add(new(first.Line, "Tổng", $"Chứng từ {g.Key}: Nợ {d} – Có {c}, phải có ít nhất 2 dòng và cân.")); continue; }
            groups.Add((g.Key, first.Line, date, description.Length > 500 ? description[..500] : description, type, lines));
        }
        var suspects = (await VoucherSuspects.FindManyAsync(db, ctx, groups.Select(g => (g.Date, (IReadOnlyList<VoucherLineInput>)g.Lines)).ToList()))
            .Select(x => $"Dòng {groups[x.Index].FirstLine}: chứng từ {groups[x.Index].Key} giống {(x.Existing is { } e ? $"{e.Number} ngày {e.PostingDate:dd/MM/yyyy} đã có trên sổ" : $"chứng từ {groups[x.SameFileIndex!.Value].Key} trong cùng tệp")} (cùng tài khoản, đối tượng, số tiền, ngày gần nhau).").ToList();
        var result = new ImportResult(false, groups.Count, 0, Sorted(issues), notes, Suspects: suspects,
            TotalDebit: groups.Sum(g => g.Lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount)),
            TotalCredit: groups.Sum(g => g.Lines.Where(l => l.Side == Side.Credit).Sum(l => l.Amount)));
        if (!commit || (issues.Count == 0 && groups.Count == 0)) return result;
        if (issues.Count > 0)
        {
            // Bấm nhập mà tệp còn lỗi: không tạo chứng từ, chỉ ghi lại lần nhập lỗi để xem lịch sử và tải danh sách lỗi.
            var failed = new VoucherImportBatch { Id = Ids.New(), CompanyId = ctx.CompanyId, FileName = Trim(source?.FileName, 260), SheetName = Trim(source?.SheetName, 100), CreatedAt = audit.Clock.UtcNow, CreatedBy = ctx.UserId,
                Status = VoucherImportBatch.Failed, LineCount = rows.Count, TotalDebit = rows.Sum(r => SafeAmount(r.Debit)), IssuesJson = System.Text.Json.JsonSerializer.Serialize(result.Issues.Take(MaxStoredIssues)) };
            await db.InTransactionAsync(async () =>
            {
                db.VoucherImportBatches.Add(failed);
                await audit.AppendAsync(ctx.CompanyId, ctx, "import.vouchers.failed", "import_batch", failed.Id.ToString(), new { issues = issues.Count, lines = rows.Count, failed.FileName, failed.SheetName });
                await db.SaveChangesAsync();
                return 0;
            });
            return result with { BatchId = failed.Id };
        }
        var numbers = new List<string>();
        var batch = new VoucherImportBatch { Id = Ids.New(), CompanyId = ctx.CompanyId, FileName = Trim(source?.FileName, 260), SheetName = Trim(source?.SheetName, 100), VoucherCount = groups.Count, CreatedAt = audit.Clock.UtcNow, CreatedBy = ctx.UserId,
            LineCount = rows.Count, TotalDebit = result.TotalDebit };
        await db.InTransactionAsync(async () =>
        {
            db.VoucherImportBatches.Add(batch);
            foreach (var g in groups.OrderBy(g => g.Date).ThenBy(g => g.FirstLine))
            {
                var v = await WithLine(g.FirstLine, () => engine.CreateDraftAsync(ctx,
                    new VoucherInput(g.Type, g.Date, g.Date, g.Description, g.Lines, SourceSystem: ImportSource, SourceId: g.Key)));
                numbers.Add(v.Number);
                db.VoucherImportBatchLinks.Add(new VoucherImportBatchLink { BatchId = batch.Id, VoucherId = v.Id, CompanyId = ctx.CompanyId, SourceLine = g.FirstLine, LineCount = g.Lines.Count });
            }
            await audit.AppendAsync(ctx.CompanyId, ctx, "import.vouchers", "import_batch", batch.Id.ToString(), new { vouchers = groups.Count, lines = groups.Sum(g => g.Lines.Count), batch.FileName, batch.SheetName });
            await db.SaveChangesAsync();
        });
        return result with { Committed = true, Documents = numbers, BatchId = batch.Id };
    }

    /// <summary>Số lỗi tối đa lưu cho một lần nhập lỗi.</summary>
    public const int MaxStoredIssues = 1000;

    /// <summary>Số Nợ của một dòng tệp để ghi tổng của lần nhập lỗi: đọc như khi kiểm tra, dòng đọc không được tính 0.</summary>
    private static decimal SafeAmount(string? raw) => Norm(raw) is { } s && ParseAmount(s, out var error) is var v && error is null && v > 0 ? v : 0;

    private static string? Trim(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is var t && t.Length > max ? t[..max] : s.Trim();

    /// <summary>Các lô nhập chứng từ của công ty, mới nhất trước, kèm kỳ, tổng tiền và số chứng từ theo trạng thái.</summary>
    public async Task<IReadOnlyList<ImportBatchView>> ListImportBatchesAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.VoucherView, Permissions.VoucherSubmit, Permissions.VoucherApprove);
        var batches = await db.VoucherImportBatches.AsNoTracking().Where(b => b.CompanyId == ctx.CompanyId).OrderByDescending(b => b.CreatedAt).Take(200).ToListAsync();
        var ids = batches.Select(b => b.Id).ToList();
        var rows = await (from m in db.VoucherImportBatchLinks.AsNoTracking() join v in db.Vouchers.AsNoTracking() on m.VoucherId equals v.Id
                          where m.CompanyId == ctx.CompanyId && ids.Contains(m.BatchId) select new { m.BatchId, v.Id, v.PostingDate, v.Status }).ToListAsync();
        var debits = await DebitTotalsAsync(rows.Select(r => r.Id).ToList());
        var members = rows.Select(r => new { r.BatchId, r.PostingDate, TotalDebit = debits.GetValueOrDefault(r.Id), r.Status }).ToList();
        var people = batches.Select(b => b.CreatedBy).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return batches.Select(b =>
        {
            var mine = members.Where(m => m.BatchId == b.Id).ToList();
            return View(b, names.GetValueOrDefault(b.CreatedBy, ""), mine.Select(m => (m.PostingDate, m.TotalDebit, m.Status)).ToList());
        }).ToList();
    }

    private static ImportBatchView View(VoucherImportBatch b, string createdBy, IReadOnlyList<(DateOnly PostingDate, decimal TotalDebit, VoucherStatus Status)> mine)
        => new(b.Id, b.CreatedAt, createdBy, b.FileName, b.SheetName, b.VoucherCount,
            mine.Count == 0 ? null : mine.Min(m => m.PostingDate), mine.Count == 0 ? null : mine.Max(m => m.PostingDate), mine.Sum(m => m.TotalDebit),
            mine.GroupBy(m => m.Status.ToString()).ToDictionary(g => g.Key, g => g.Count()), b.Status, b.LineCount, b.TotalDebit, IssuesOf(b).Count, b.Kind);

    private static IReadOnlyList<ImportIssue> IssuesOf(VoucherImportBatch b)
        => string.IsNullOrEmpty(b.IssuesJson) ? [] : System.Text.Json.JsonSerializer.Deserialize<List<ImportIssue>>(b.IssuesJson) ?? [];

    /// <summary>Chi tiết một lô: từng chứng từ với trạng thái hiện tại và dòng nguồn trong tệp, hoặc danh sách lỗi của lần nhập lỗi. Chỉ đọc.</summary>
    public async Task<ImportBatchDetail> ImportBatchAsync(SessionContext ctx, Guid batchId)
    {
        ctx.RequireAny(Permissions.VoucherView, Permissions.VoucherSubmit, Permissions.VoucherApprove);
        var b = await db.VoucherImportBatches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == batchId && x.CompanyId == ctx.CompanyId)
                ?? throw new DomainException(ErrorCodes.NotFound, "Lô nhập không tồn tại ở công ty này.");
        var rows = await (from m in db.VoucherImportBatchLinks.AsNoTracking() join v in db.Vouchers.AsNoTracking() on m.VoucherId equals v.Id
                          where m.CompanyId == ctx.CompanyId && m.BatchId == b.Id
                          select new { v.Id, v.Number, v.PostingDate, v.Status, v.SourceId, m.SourceLine, m.LineCount }).ToListAsync();
        var debits = await DebitTotalsAsync(rows.Select(r => r.Id).ToList());
        var name = await db.Users.AsNoTracking().Where(u => u.Id == b.CreatedBy).Select(u => u.FullName).FirstOrDefaultAsync() ?? "";
        var vouchers = rows.OrderBy(r => r.SourceLine ?? int.MaxValue).ThenBy(r => r.PostingDate).ThenBy(r => r.Number, StringComparer.Ordinal)
            .Select(r => new ImportBatchVoucher(r.Id, r.Number, r.PostingDate, debits.GetValueOrDefault(r.Id), r.Status.ToString(), r.SourceId, r.SourceLine, r.LineCount)).ToList();
        return new ImportBatchDetail(View(b, name, rows.Select(r => (r.PostingDate, debits.GetValueOrDefault(r.Id), r.Status)).ToList()), vouchers, IssuesOf(b));
    }

    /// <summary>
    /// Chứng từ lệnh sẽ xử lý. Gửi duyệt: nháp do chính người gọi lập. Duyệt và ghi sổ: chứng từ đã trình, và chứng từ đã duyệt mà chưa ghi sổ (lần trước lỗi ở bước ghi sổ).
    /// Phải chọn một lô hoặc chọn rõ toàn công ty.
    /// </summary>
    public async Task<ImportScopePreview> PreviewImportedAsync(SessionContext ctx, ImportScope scope, ImportAction action)
    {
        if (action == ImportAction.Submit) ctx.Require(Permissions.VoucherSubmit);
        else { ctx.Require(Permissions.VoucherApprove); ctx.Require(Permissions.VoucherPost); }
        if ((scope.BatchId is null) == !scope.AllCompany) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn một lô nhập, hoặc chọn rõ toàn bộ chứng từ nhập của công ty.");
        if (scope.BatchId is { } bid && !await db.VoucherImportBatches.AnyAsync(b => b.Id == bid && b.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Lô nhập không tồn tại ở công ty này.");
        var q = db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId && v.SourceSystem == ImportSource);
        if (scope.BatchId is { } b2) q = q.Where(v => db.VoucherImportBatchLinks.Any(m => m.BatchId == b2 && m.VoucherId == v.Id));
        q = action == ImportAction.Submit ? q.Where(v => v.Status == VoucherStatus.Draft && v.CreatedBy == ctx.UserId)
            : q.Where(v => v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved);
        var found = await q.Select(v => new { v.Id, v.Number, v.PostingDate, v.Status, v.RowVersion }).ToListAsync();
        var debits = await DebitTotalsAsync(found.Select(v => v.Id).ToList());
        var list = found.OrderBy(v => v.PostingDate).ThenBy(v => v.Number, StringComparer.Ordinal)
            .Select(v => new ImportScopeVoucher(v.Id, v.Number, v.PostingDate, debits.GetValueOrDefault(v.Id), v.Status.ToString(), v.RowVersion)).ToList();
        var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            $"{action}|{scope.BatchId}|{scope.AllCompany}|" + string.Join(";", list.Select(v => $"{v.Id}:{v.RowVersion}:{v.Status}")))))[..32];
        return new(action, scope.BatchId, scope.AllCompany, list.Count, list.Count == 0 ? null : list[0].PostingDate, list.Count == 0 ? null : list[^1].PostingDate,
            list.Sum(v => v.Amount), list.GroupBy(v => v.Status).ToDictionary(g => g.Key, g => g.Count()), list, fingerprint);
    }

    /// <summary>Gửi duyệt các nháp nhập của người gọi. Không truyền phạm vi thì như trước: mọi nháp nhập của người gọi.</summary>
    public async Task<ImportPostResult> SubmitImportedAsync(SessionContext ctx, ImportScope? scope = null, string? fingerprint = null)
    {
        var preview = await CheckedPreviewAsync(ctx, scope ?? new(AllCompany: true), ImportAction.Submit, fingerprint);
        var items = new List<ImportPostItem>();
        foreach (var v in preview.Vouchers)
        {
            try { await engine.SubmitAsync(ctx, v.Id, v.RowVersion); items.Add(Item(v, "submitted", null)); }
            catch (DomainException ex) { items.Add(Item(v, ex.Code == ErrorCodes.ConcurrencyConflict ? "changed" : "submit_failed", ex.Message)); db.ChangeTracker.Clear(); }
        }
        return Summary(items, "submitted");
    }

    /// <summary>
    /// Duyệt và ghi sổ theo thứ tự ngày, mỗi chứng từ một giao dịch, các kiểm tra thường lệ vẫn áp dụng (người duyệt khác người lập, kỳ mở, chính sách số dư âm).
    /// Chứng từ đã duyệt từ lần trước mà chưa ghi sổ thì chỉ ghi sổ, không duyệt lại; chứng từ đã ghi sổ không nằm trong phạm vi nên không bao giờ ghi lần hai.
    /// </summary>
    public async Task<ImportPostResult> ApproveAndPostImportedAsync(SessionContext ctx, ImportScope? scope = null, string? fingerprint = null)
    {
        var preview = await CheckedPreviewAsync(ctx, scope ?? new(AllCompany: true), ImportAction.ApproveAndPost, fingerprint);
        var items = new List<ImportPostItem>();
        foreach (var v in preview.Vouchers)
        {
            var version = v.RowVersion;
            if (v.Status == nameof(VoucherStatus.Submitted))
            {
                try { version = (await engine.ApproveAsync(ctx, v.Id, version)).RowVersion; }
                catch (DomainException ex) { items.Add(Item(v, ex.Code == ErrorCodes.ConcurrencyConflict ? "changed" : "approve_failed", ex.Message)); db.ChangeTracker.Clear(); continue; }
            }
            try { await engine.PostAsync(ctx, v.Id, version); items.Add(Item(v, "posted", null)); }
            catch (DomainException ex) { items.Add(Item(v, "approved_not_posted", ex.Message)); db.ChangeTracker.Clear(); }
        }
        return Summary(items, "posted");
    }

    private async Task<ImportScopePreview> CheckedPreviewAsync(SessionContext ctx, ImportScope scope, ImportAction action, string? fingerprint)
    {
        var preview = await PreviewImportedAsync(ctx, scope, action);
        if (fingerprint is not null && fingerprint != preview.Fingerprint)
            throw new DomainException(ErrorCodes.ConcurrencyConflict, "Phạm vi lệnh đã khác lúc xem trước (có chứng từ đổi trạng thái hoặc được sửa); xem trước lại rồi mới chạy.");
        return preview;
    }

    /// <summary>Tổng Nợ của từng chứng từ, cộng ở máy chủ ứng dụng (tiền lưu dạng chữ trên SQLite nên không cộng trong câu truy vấn).</summary>
    private async Task<Dictionary<Guid, decimal>> DebitTotalsAsync(List<Guid> ids)
    {
        var result = new Dictionary<Guid, decimal>();
        foreach (var chunk in ids.Chunk(500))
            foreach (var l in await db.VoucherLines.AsNoTracking().Where(l => chunk.Contains(l.VoucherId) && l.Side == Side.Debit).Select(l => new { l.VoucherId, l.Amount }).ToListAsync())
                result[l.VoucherId] = result.GetValueOrDefault(l.VoucherId) + l.Amount;
        return result;
    }

    private static ImportPostItem Item(ImportScopeVoucher v, string outcome, string? message) => new(v.Id, v.Number, v.PostingDate, v.Amount, outcome, message);
    private static ImportPostResult Summary(List<ImportPostItem> items, string done)
        => new(items.Count(i => i.Outcome == done), items.Where(i => i.Outcome != done).Select(i => $"{i.Number}: {i.Message}").ToList(), items);
}
