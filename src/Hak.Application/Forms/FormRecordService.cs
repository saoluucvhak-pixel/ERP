using System.Globalization;
using System.Text.Json;
using Hak.Application.Assets;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Forms;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Forms;

/// <summary>Số liệu gửi lên của một chứng từ. Values, Lines: khóa ô và giá trị; số là chữ số thập phân, danh mục là ID, ngày là yyyy-MM-dd.</summary>
public sealed record FormRecordInput(string Form, DateOnly RecordDate, DateOnly? PeriodFrom, DateOnly? PeriodTo, string? Department, Guid? PartnerId, Guid? PayrollSheetId, string? VoucherNumber,
    Dictionary<string, string?> Values, List<Dictionary<string, string?>> Lines, long? RowVersion = null);

public sealed record FormRecordRow(Guid Id, string Form, string Number, DateOnly RecordDate, DateOnly? PeriodFrom, DateOnly? PeriodTo, string? Department, string? PartnerName, decimal? Total, FormRecordStatus Status, string? VoidReason, Guid? PayrollSheetId, long RowVersion, FormBooking? Booking = null);
/// <summary>Chứng từ kế toán còn hiệu lực lập từ chứng từ này.</summary>
public sealed record FormBooking(Guid VoucherId, string Number, VoucherStatus Status);
/// <summary>Một mục danh mục để chọn trên màn nhập.</summary>
public sealed record FormChoice(Guid Id, string Code, string Name, string? Unit = null, bool IsActive = true);
/// <summary>Khai báo các mẫu người dùng xem được trong một nhóm, cùng các danh mục mà mẫu đó cần. Danh mục không mẫu nào cần thì để trống.</summary>
public sealed record FormSetup(IReadOnlyList<FormDefinition> Forms, int Decimals, string FunctionalCurrency, IReadOnlyList<string> Currencies, IReadOnlyList<FormChoice> Partners, IReadOnlyList<FormChoice> Employees, IReadOnlyList<FormChoice> Items, IReadOnlyList<FormChoice> Assets, IReadOnlyList<FormChoice> CashAccounts);
public sealed record FormRef(string Code, string Name, string? Unit = null);
public sealed record FormVoucher(Guid Id, string Number, DateOnly Date, string Type, IReadOnlyList<string> DebitAccounts, IReadOnlyList<string> CreditAccounts);
/// <summary>Một chứng từ đủ số liệu để xem, sửa, in. Refs: mã, tên của danh mục được nhắc tới trong Values và Lines.</summary>
public sealed record FormRecordView(FormRecordRow Row, Guid? PartnerId, IReadOnlyDictionary<string, string?> Values, IReadOnlyList<IReadOnlyDictionary<string, string?>> Lines, IReadOnlyDictionary<Guid, FormRef> Refs, FormVoucher? Voucher, string CreatedBy, string? ConfirmedBy);
/// <summary>Số lấy từ sổ hoặc bảng kỳ trước để điền vào chứng từ đang nhập. Note: nói rõ lấy từ đâu.</summary>
public sealed record FormSource(IReadOnlyDictionary<string, string?> Values, IReadOnlyList<IReadOnlyDictionary<string, string?>> Lines, string Note);

/// <summary>
/// Chứng từ ghi nhận số liệu theo mẫu Phụ lục I: lập nháp, sửa nháp, chốt, hủy. Chốt rồi thì bất biến; ghi sai thì hủy kèm lý do rồi lập lại.
/// Không tạo và không sửa bút toán, thẻ tài sản, phiếu kho hay công nợ.
/// </summary>
public sealed partial class FormRecordService(HakDbContext db, AssetService assets, AuditService audit, IClock clock)
{
    private const int MaxLines = 5000;

    /// <summary>Đọc: đủ một quyền trong danh sách. Mẫu có tên và tiền của từng người luôn đòi thêm quyền xem thông tin nhạy cảm.</summary>
    private static bool CanRead(SessionContext ctx, FormDefinition f) => f.Read.Split('|').Any(ctx.Permissions.Contains);
    private static void RequireRead(SessionContext ctx, FormDefinition f) => ctx.RequireAny(f.Read.Split('|'));
    private static void RequireWrite(SessionContext ctx, FormDefinition f) { RequireRead(ctx, f); ctx.Require(f.Write); }

    public async Task<IReadOnlyList<FormRecordRow>> ListAsync(SessionContext ctx, string area, DateOnly from, DateOnly to)
    {
        var forms = FormCatalog.All.Where(f => f.Area == area).ToList();
        if (forms.Count == 0) throw new DomainException(ErrorCodes.NotFound, "Không có nhóm mẫu này.");
        var allowed = forms.Where(f => CanRead(ctx, f)).Select(f => f.No).ToList();
        if (allowed.Count == 0) RequireRead(ctx, forms[0]);
        return await RowsAsync(db.FormRecords.Where(r => r.CompanyId == ctx.CompanyId && allowed.Contains(r.Form) && r.RecordDate >= from && r.RecordDate <= to));
    }

    /// <summary>Mẫu của một nhóm và danh mục để nhập. Bản rút gọn, nên người chỉ có quyền của phân hệ vẫn nhập được.</summary>
    public async Task<FormSetup> SetupAsync(SessionContext ctx, string area)
    {
        var forms = FormCatalog.All.Where(f => f.Area == area && CanRead(ctx, f)).ToList();
        if (forms.Count == 0) RequireRead(ctx, FormCatalog.All.FirstOrDefault(f => f.Area == area) ?? throw new DomainException(ErrorCodes.NotFound, "Không có nhóm mẫu này."));
        var types = forms.SelectMany(f => f.Header.Concat(f.Lines)).Select(f => f.Type).ToHashSet();
        var company = ctx.CompanyId;
        var functional = await db.Companies.Where(c => c.Id == company).Select(c => c.FunctionalCurrency).FirstAsync();
        var partners = types.Contains("employee") || forms.Any(f => f.Partner is not null)
            ? await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == company).OrderBy(p => p.Code).Select(p => new { p.Id, p.Code, p.Name, p.IsActive, p.Roles }).ToListAsync() : [];
        return new FormSetup(forms, await DecimalsAsync(company), functional,
            types.Contains("currency") ? await db.Currencies.Where(c => c.Code != functional).OrderBy(c => c.Code).Select(c => c.Code).ToListAsync() : [],
            forms.Any(f => f.Partner is not null) ? partners.Select(p => new FormChoice(p.Id, p.Code, p.Name, null, p.IsActive)).ToList() : [],
            types.Contains("employee") ? partners.Where(p => p.Roles.HasFlag(PartnerRoles.Employee)).Select(p => new FormChoice(p.Id, p.Code, p.Name, null, p.IsActive)).ToList() : [],
            types.Contains("item") ? await db.Items.AsNoTracking().Where(i => i.CompanyId == company && !i.IsService).OrderBy(i => i.Code).Select(i => new FormChoice(i.Id, i.Code, i.Name, i.Unit, i.IsActive)).ToListAsync() : [],
            types.Contains("asset") ? await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == company && a.Class == AssetClass.FixedAsset && a.Status == AssetStatus.Active).OrderBy(a => a.Code).Select(a => new FormChoice(a.Id, a.Code, a.Name, null, true)).ToListAsync() : [],
            types.Contains("cashAccount") ? await db.Accounts.AsNoTracking().Where(a => a.CompanyId == company && a.CashKind == CashKind.Cash && a.IsPostable).OrderBy(a => a.Code).Select(a => new FormChoice(a.Id, a.Code, a.Name, null, a.IsActive)).ToListAsync() : []);
    }

    private async Task<List<FormRecordRow>> RowsAsync(IQueryable<FormRecord> records)
    {
        var found = await (from r in records.AsNoTracking()
            join p in db.BusinessPartners on r.PartnerId equals (Guid?)p.Id into ps from p in ps.DefaultIfEmpty()
            select new { r, Name = p == null ? null : p.Name }).ToListAsync();
        var booked = found.Any(x => x.r.Form == AssetRevaluationService.FormNo) ? await BookingsAsync(found[0].r.CompanyId, found.Count == 1 ? found[0].r.Id : null) : [];
        return found.OrderByDescending(x => x.r.RecordDate).ThenByDescending(x => x.r.Number, StringComparer.Ordinal)
        .Select(x => new FormRecordRow(x.r.Id, x.r.Form, x.r.Number, x.r.RecordDate, x.r.PeriodFrom, x.r.PeriodTo, x.r.Department, x.Name, x.r.Total, x.r.Status, x.r.VoidReason, x.r.PayrollSheetId, x.r.RowVersion, booked.GetValueOrDefault(x.r.Id))).ToList();
    }

    /// <summary>Chứng từ kế toán còn hiệu lực theo ID chứng từ ghi nhận (một chứng từ, hoặc cả công ty).</summary>
    private async Task<Dictionary<Guid, FormBooking>> BookingsAsync(Guid companyId, Guid? recordId)
    {
        var key = recordId?.ToString();
        var vouchers = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.SourceSystem == AssetRevaluationService.Source && v.Status != VoucherStatus.Cancelled && v.Status != VoucherStatus.Reversed
            && (key == null || v.SourceId!.StartsWith(key))).Select(v => new { v.Id, v.Number, v.Status, v.SourceId }).ToListAsync();
        return vouchers.ToDictionary(v => Guid.Parse(SourceKeys.Base(v.SourceId)!), v => new FormBooking(v.Id, v.Number, v.Status));
    }

    public async Task<FormRecordView> GetAsync(SessionContext ctx, Guid id)
    {
        var r = await db.FormRecords.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw Missing();
        var form = FormCatalog.Get(r.Form);
        RequireRead(ctx, form);
        var (values, lines) = Unpack(form, r);
        var users = await db.Users.AsNoTracking().Where(u => u.Id == r.CreatedBy || u.Id == r.ConfirmedBy).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return new FormRecordView((await RowsAsync(db.FormRecords.Where(x => x.Id == id)))[0], r.PartnerId, values, lines, await RefsAsync(ctx.CompanyId, form, r, values, lines), await VoucherAsync(ctx, r), users.GetValueOrDefault(r.CreatedBy, ""),
            r.ConfirmedBy is { } c ? users.GetValueOrDefault(c) : null);
    }

    /// <summary>Phần chi tiết đang có hiệu lực (hoặc bản nháp) của một bảng lương; null khi chưa ghi.</summary>
    public async Task<FormRecordView?> ForSheetAsync(SessionContext ctx, Guid sheetId)
    {
        RequireRead(ctx, FormCatalog.All.First(f => f.Sheet));
        var id = await db.FormRecords.Where(r => r.CompanyId == ctx.CompanyId && r.PayrollSheetId == sheetId && r.Status != FormRecordStatus.Voided).Select(r => (Guid?)r.Id).FirstOrDefaultAsync();
        return id is { } found ? await GetAsync(ctx, found) : null;
    }

    public async Task<FormRecordRow> SaveAsync(SessionContext ctx, Guid? id, FormRecordInput input)
    {
        var form = FormCatalog.Get(input.Form);
        RequireWrite(ctx, form);
        await db.InTransactionAsync(async () =>
        {
            FormRecord r;
            if (id is { } existing)
            {
                r = await DraftAsync(ctx, existing, input.RowVersion);
                if (r.Form != form.No) throw Invalid("Không đổi được loại mẫu của chứng từ đã lập.");
                db.FormRecordLines.RemoveRange(await db.FormRecordLines.Where(l => l.RecordId == r.Id).ToListAsync());
            }
            else
            {
                r = new FormRecord { Id = Ids.New(), CompanyId = ctx.CompanyId, Form = form.No, CreatedAt = clock.UtcNow };
                db.FormRecords.Add(r);
            }
            r.CreatedBy = ctx.UserId;
            var lines = await FillAsync(ctx, form, r, input);
            if (id is null) r.Number = await Numbering.NextAsync(db, ctx.CompanyId, r.RecordDate, form.Key);
            else r.RowVersion++;
            db.FormRecordLines.AddRange(lines);
            await audit.AppendAsync(ctx.CompanyId, ctx, id is null ? "form_record.create" : "form_record.update", "form_record", r.Id.ToString(), new { r.Form, r.Number, r.RecordDate, lines = lines.Count });
            await db.SaveChangesAsync();
            id = r.Id;
            return true;
        });
        return (await RowsAsync(db.FormRecords.Where(x => x.Id == id)))[0];
    }

    /// <summary>Chốt: lấy lại số từ sổ tại thời điểm chốt, kiểm tra đủ ô bắt buộc, sau đó không sửa được nữa.</summary>
    public async Task<FormRecordRow> ConfirmAsync(SessionContext ctx, Guid id, long? rowVersion)
    {
        await db.InTransactionAsync(async () =>
        {
            var r = await DraftAsync(ctx, id, rowVersion);
            var form = FormCatalog.Get(r.Form);
            RequireWrite(ctx, form);
            var stored = await db.FormRecordLines.Where(l => l.RecordId == id).OrderBy(l => l.LineNo).ToListAsync();
            r.Lines = stored;
            var (values, lines) = Unpack(form, r);
            await ServerFieldsAsync(ctx, form, r, values, lines);
            FormCalculator.Run(form, values, lines, await DecimalsAsync(ctx.CompanyId));
            var errors = Missing(form, r, values, lines);
            if (errors.Count == 0) errors.AddRange(await ProblemsAsync(ctx, form, r, values, lines));
            if (errors.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, string.Join(" ", errors.Take(5)) + (errors.Count > 5 ? $" Còn {errors.Count - 5} lỗi khác." : ""));
            Pack(form, r, values);
            for (var i = 0; i < lines.Count; i++) stored[i].ValuesJson = LineJson(form, lines[i]);
            await db.SaveChangesAsync();   // dòng phải ghi xong khi chứng từ còn nháp, sau đó mới khóa
            (r.Status, r.ConfirmedAt, r.ConfirmedBy) = (FormRecordStatus.Confirmed, clock.UtcNow, ctx.UserId);
            r.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "form_record.confirm", "form_record", id.ToString(), new { r.Form, r.Number });
            await db.SaveChangesAsync();
            return true;
        });
        return (await RowsAsync(db.FormRecords.Where(x => x.Id == id)))[0];
    }

    public async Task VoidAsync(SessionContext ctx, Guid id, long? rowVersion, string? reason)
    {
        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 500) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi lý do hủy (tối đa 500 ký tự).");
        await db.InTransactionAsync(async () =>
        {
            var r = await LoadAsync(ctx, id, rowVersion);
            RequireWrite(ctx, FormCatalog.Get(r.Form));
            if (r.Status == FormRecordStatus.Voided) throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {r.Number} đã hủy.");
            if ((await BookingsAsync(ctx.CompanyId, r.Id)).GetValueOrDefault(r.Id) is { } booked)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {r.Number} đang có chứng từ kế toán {booked.Number}; hủy hạch toán trước rồi mới hủy chứng từ này.");
            if (r.Form == Trade.ConsignmentService.FormNo && (await Trade.ConsignmentService.LiveAsync(db, ctx.CompanyId, r.Id)).Values.FirstOrDefault() is { } made)
                throw new DomainException(ErrorCodes.InvalidStateTransition, $"Bảng {r.Number} đang có {(made.Type == "invoice" ? "hóa đơn" : "chứng từ")} {made.Number}; hủy hoặc đảo trước rồi mới hủy bảng này.");
            (r.Status, r.VoidedAt, r.VoidedBy, r.VoidReason) = (FormRecordStatus.Voided, clock.UtcNow, ctx.UserId, reason);
            r.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "form_record.void", "form_record", id.ToString(), new { r.Form, r.Number, reason });
            await db.SaveChangesAsync();
            return true;
        });
    }

    /// <summary>Lỗi của phần chi tiết trong gói lương JSON, báo ngay lúc xem trước.</summary>
    internal async Task<List<string>> CheckSheetDetailAsync(Hak.Domain.Payroll.PayrollSheet sheet, Dictionary<string, string?> values, List<Dictionary<string, string?>> lines)
    {
        var form = FormCatalog.All.First(f => f.Sheet);
        var decimals = await DecimalsAsync(sheet.CompanyId);
        try
        {
            var header = Read(form.Header, values, decimals, "");
            var rows = lines.Select((l, i) => Read(form.Lines, l, decimals, $"Chi tiết dòng {i + 1}, ")).ToList();
            FormCalculator.Run(form, header, rows, decimals);
            return SheetProblems(sheet, header, rows);
        }
        catch (DomainException ex) { return [ex.Message]; }
    }

    /// <summary>Phần chi tiết có sẵn trong gói lương JSON: ghi cùng giao dịch với bảng lương và chốt luôn, vì gói đã được ký và kiểm tra.</summary>
    internal async Task AddSheetDetailAsync(SessionContext ctx, Hak.Domain.Payroll.PayrollSheet sheet, Dictionary<string, string?> values, List<Dictionary<string, string?>> lines)
    {
        var form = FormCatalog.All.First(f => f.Sheet);
        var r = new FormRecord { Id = Ids.New(), CompanyId = ctx.CompanyId, Form = form.No, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId };
        db.FormRecords.Add(r);
        db.FormRecordLines.AddRange(await FillAsync(ctx, form, r, new FormRecordInput(form.No, sheet.PostingDate, null, null, null, null, sheet.Id, null, values, lines), sheet));
        r.Number = await Numbering.NextAsync(db, ctx.CompanyId, r.RecordDate, form.Key);
        await audit.AppendAsync(ctx.CompanyId, ctx, "form_record.create", "form_record", r.Id.ToString(), new { r.Form, r.Number, sheet = sheet.SourceId, lines = lines.Count });
        await db.SaveChangesAsync();
        (r.Status, r.ConfirmedAt, r.ConfirmedBy) = (FormRecordStatus.Confirmed, clock.UtcNow, ctx.UserId);
    }

    // ------------------------------------------------------------------ đọc, ghi

    private static DomainException Invalid(string message) => new(ErrorCodes.ValidationFailed, message);
    private static DomainException Missing() => new(ErrorCodes.NotFound, "Chứng từ không tồn tại.");

    private async Task<FormRecord> LoadAsync(SessionContext ctx, Guid id, long? rowVersion)
    {
        var r = await db.FormRecords.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw Missing();
        if (rowVersion != r.RowVersion) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Chứng từ vừa được người khác thay đổi. Tải lại rồi làm tiếp.");
        return r;
    }

    private async Task<FormRecord> DraftAsync(SessionContext ctx, Guid id, long? rowVersion)
    {
        var r = await LoadAsync(ctx, id, rowVersion);
        return r.Status == FormRecordStatus.Draft ? r : throw new DomainException(ErrorCodes.InvalidStateTransition, $"Chứng từ {r.Number} đã {(r.Status == FormRecordStatus.Confirmed ? "chốt" : "hủy")}, không sửa được. Ghi sai thì hủy rồi lập lại.");
    }

    private async Task<int> DecimalsAsync(Guid companyId)
    {
        var functional = await db.Companies.Where(c => c.Id == companyId).Select(c => c.FunctionalCurrency).FirstAsync();
        return await db.Currencies.Where(c => c.Code == functional).Select(c => c.DecimalPlaces).FirstAsync();
    }

    private async Task<List<FormRecordLine>> FillAsync(SessionContext ctx, FormDefinition form, FormRecord r, FormRecordInput input, Hak.Domain.Payroll.PayrollSheet? sheet = null)
    {
        if (input.Lines.Count > MaxLines) throw Invalid($"Mỗi chứng từ tối đa {MaxLines} dòng.");
        if (form.Period is not null && (input.PeriodFrom is null || input.PeriodTo is null || input.PeriodTo < input.PeriodFrom)) throw Invalid("Nhập kỳ của chứng từ: từ ngày, đến ngày.");
        var decimals = await DecimalsAsync(ctx.CompanyId);
        r.RecordDate = input.RecordDate;
        (r.PeriodFrom, r.PeriodTo) = form.Period is null ? (null, null) : (input.PeriodFrom, input.PeriodTo);
        r.Department = form.Department ? Clean(input.Department, 200, "Bộ phận") : null;
        r.PartnerId = form.Partner is null ? null : input.PartnerId;
        if (r.PartnerId is { } partner && !await db.BusinessPartners.AnyAsync(p => p.Id == partner && p.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.PartnerWrongCompany, "Đối tượng không thuộc công ty này.");
        r.PayrollSheetId = form.Sheet ? await SheetIdAsync(ctx, r, input.PayrollSheetId, sheet) : null;
        r.VoucherId = form.Voucher ? await VoucherIdAsync(ctx, input.VoucherNumber) : null;

        var values = Read(form.Header, input.Values, decimals, "");
        var lines = input.Lines.Select((l, i) => Read(form.Lines, l, decimals, $"Dòng {i + 1}, ")).ToList();
        await CheckRefsAsync(ctx.CompanyId, form, values, lines);
        await ServerFieldsAsync(ctx, form, r, values, lines);
        FormCalculator.Run(form, values, lines, decimals);
        Pack(form, r, values, lines);
        return lines.Select((l, i) => new FormRecordLine
        {
            Id = Ids.New(), RecordId = r.Id, CompanyId = ctx.CompanyId, LineNo = i + 1, PartnerId = Ref(l, "employee"), ItemId = Ref(l, "item"), AssetId = Ref(l, "asset"), ValuesJson = LineJson(form, l),
        }).ToList();
    }

    private static Guid? Ref(Dictionary<string, string?> row, string key) => FormCalculator.Blank(row, key) ? null : Guid.Parse(row[key]!);
    private static string? Clean(string? text, int max, string what)
    {
        var t = text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length > max ? throw Invalid($"{what}: tối đa {max} ký tự.") : t;
    }

    /// <summary>Đưa giá trị gửi lên về dạng chuẩn theo kiểu ô. Ô lạ bị từ chối; ô do máy chủ hoặc công thức tính thì bỏ qua số gửi lên.</summary>
    private static Dictionary<string, string?> Read(List<FormField> fields, Dictionary<string, string?>? sent, int decimals, string where)
    {
        sent ??= [];
        if (sent.Keys.FirstOrDefault(k => fields.All(f => f.Key != k)) is { } odd) throw Invalid($"{where}ô “{odd}” không có trong mẫu.");
        var row = new Dictionary<string, string?>();
        foreach (var f in fields)
        {
            if (f.Computed || f.Server) continue;
            var what = $"{where}{f.Label}";
            var text = Clean(sent.GetValueOrDefault(f.Key), f.Type == "note" ? 4000 : 500, what) ?? (f.Type == "choice" ? f.Initial : null);
            if (text is null) continue;
            row[f.Key] = f.Type switch
            {
                "date" => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 1900 and <= 2200 ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : throw Invalid($"{what}: ngày không hợp lệ."),
                "choice" => f.Options!.ContainsKey(text) ? text : throw Invalid($"{what}: lựa chọn không hợp lệ."),
                "employee" or "item" or "asset" or "cashAccount" => Guid.TryParse(text, out var g) ? g.ToString() : throw Invalid($"{what}: chọn trong danh mục."),
                "currency" => text.ToUpperInvariant(),
                _ when f.IsNumber => Number(text, f, decimals, what),
                _ => text,
            };
        }
        return row;
    }

    private static string Number(string text, FormField f, int decimals, string what)
    {
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v)) throw Invalid($"{what}: không phải số hợp lệ.");
        var scale = f.Type == "money" ? decimals : MoneyMath.StorageScale;
        if (v < 0 && !f.Signed) throw Invalid($"{what}: không nhận số âm.");
        if (Math.Abs(v) > 900_000_000_000_000m || !MoneyMath.HasAtMostDecimals(v, scale)) throw new DomainException(ErrorCodes.AmountPrecision, $"{what}: tối đa {scale} chữ số thập phân.");
        return FormCalculator.Text(v);
    }

    /// <summary>Danh mục được chọn phải thuộc công ty; vật tư đã chọn thì điền tên, đơn vị tính còn trống.</summary>
    private async Task CheckRefsAsync(Guid companyId, FormDefinition form, Dictionary<string, string?> values, List<Dictionary<string, string?>> lines)
    {
        List<Guid> Ids(string type) => form.Lines.Where(f => f.Type == type).SelectMany(f => lines.Select(l => Ref(l, f.Key))).Concat(form.Header.Where(f => f.Type == type).Select(f => Ref(values, f.Key))).OfType<Guid>().Distinct().ToList();
        var employees = Ids("employee");
        if (employees.Count > 0)
        {
            var good = (await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == companyId).Select(p => new { p.Id, p.Roles }).ToListAsync()).Where(p => p.Roles.HasFlag(PartnerRoles.Employee)).Select(p => p.Id).ToHashSet();
            if (employees.Any(e => !good.Contains(e))) throw new DomainException(ErrorCodes.PartnerWrongCompany, "Có dòng chọn đối tượng không phải nhân viên của công ty này.");
        }
        var fixedAssets = Ids("asset");
        if (fixedAssets.Count > 0 && await db.LongTermAssets.CountAsync(a => a.CompanyId == companyId && a.Class == AssetClass.FixedAsset && fixedAssets.Contains(a.Id)) != fixedAssets.Count) throw Invalid("Có dòng chọn tài sản không phải TSCĐ của công ty này.");
        var cash = Ids("cashAccount");
        if (cash.Count > 0 && await db.Accounts.CountAsync(a => a.CompanyId == companyId && a.CashKind == CashKind.Cash && cash.Contains(a.Id)) != cash.Count) throw Invalid("Tài khoản quỹ phải là tài khoản tiền mặt của công ty này.");
        if (form.Header.Any(f => f.Type == "currency") && !FormCalculator.Blank(values, "currency"))
        {
            var code = values["currency"];
            if (!await db.Currencies.AnyAsync(c => c.Code == code)) throw Invalid($"Loại tiền {code} chưa khai báo.");
            if (code == await db.Companies.Where(c => c.Id == companyId).Select(c => c.FunctionalCurrency).FirstAsync()) throw Invalid("Tiền hạch toán kiểm kê ở màn Kiểm kê quỹ (mẫu 08a-TT).");
        }
        var chosen = Ids("item");
        if (chosen.Count == 0) return;
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && chosen.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        if (items.Count != chosen.Count) throw Invalid("Có vật tư không thuộc công ty này.");
        foreach (var (fields, rows) in new[] { (form.Lines, lines), (form.Header, [values]) })
            foreach (var row in rows)
            {
                if (Ref(row, "item") is not { } id || fields.All(f => f.Key != "name")) continue;
                if (FormCalculator.Blank(row, "name")) row["name"] = items[id].Name;
                if (FormCalculator.Blank(row, "unit")) row["unit"] = items[id].Unit;
            }
    }

    private static string LineJson(FormDefinition form, Dictionary<string, string?> row) => Store(form.Lines.Where(f => f.Key is not ("employee" or "item" or "asset")), row);
    private static string Store(IEnumerable<FormField> fields, Dictionary<string, string?> row) => JsonSerializer.Serialize(fields.Where(f => !FormCalculator.Blank(row, f.Key)).ToDictionary(f => f.Key, f => row[f.Key]), Plain);
    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static void Pack(FormDefinition form, FormRecord r, Dictionary<string, string?> values, IReadOnlyList<Dictionary<string, string?>>? lines = null)
    {
        r.ValuesJson = Store(form.Header, values);
        if (form.Total is not { } total) return;
        if (total[0] == '@') r.Total = FormCalculator.Number(values, total[1..]);
        else if (lines is not null) r.Total = FormCalculator.Total(lines, total[1..]);
    }

    internal static (Dictionary<string, string?> Values, List<Dictionary<string, string?>> Lines) Unpack(FormDefinition form, FormRecord r)
    {
        static Dictionary<string, string?> Parse(string json) => JsonSerializer.Deserialize<Dictionary<string, string?>>(json) ?? [];
        return (Parse(r.ValuesJson), r.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var row = Parse(l.ValuesJson);
            foreach (var (key, id) in new[] { ("employee", l.PartnerId), ("item", l.ItemId), ("asset", l.AssetId) }) if (id is { } g) row[key] = g.ToString();
            return row;
        }).ToList());
    }

    private async Task<Dictionary<Guid, FormRef>> RefsAsync(Guid companyId, FormDefinition form, FormRecord r, Dictionary<string, string?> values, List<Dictionary<string, string?>> lines)
    {
        var refs = new Dictionary<Guid, FormRef>();
        var people = r.Lines.Select(l => l.PartnerId).Append(r.PartnerId).OfType<Guid>().Distinct().ToList();
        foreach (var p in await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == companyId && people.Contains(p.Id)).ToListAsync()) refs[p.Id] = new(p.Code, p.Name);
        var things = r.Lines.Select(l => l.ItemId).Append(form.Header.Any(f => f.Type == "item") ? Ref(values, "item") : null).OfType<Guid>().Distinct().ToList();
        foreach (var i in await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && things.Contains(i.Id)).ToListAsync()) refs[i.Id] = new(i.Code, i.Name, i.Unit);
        var cards = r.Lines.Select(l => l.AssetId).OfType<Guid>().Distinct().ToList();
        foreach (var a in await db.LongTermAssets.AsNoTracking().Where(a => a.CompanyId == companyId && cards.Contains(a.Id)).ToListAsync()) refs[a.Id] = new(a.Code, a.Name, a.Specs);
        if (form.Header.Any(f => f.Type == "cashAccount") && Ref(values, "account") is { } account)
            refs[account] = (await RegimeResolver.LabelsAsync(db, companyId, r.RecordDate)).TryGetValue(account, out var label) ? new(label.Code, label.Name) : new("", "");
        return refs;
    }

    private async Task<Guid?> VoucherIdAsync(SessionContext ctx, string? number)
    {
        if (Clean(number, 50, "Số chứng từ") is not { } n) return null;
        var found = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == ctx.CompanyId && v.Number == n && v.Status != VoucherStatus.Cancelled).Select(v => v.Id).ToListAsync();
        return found.Count == 1 ? found[0] : throw Invalid($"Không tìm thấy chứng từ kế toán số {n}.");
    }

    private async Task<FormVoucher?> VoucherAsync(SessionContext ctx, FormRecord r)
    {
        // Biên bản đã hạch toán trong phần mềm thì in số và tài khoản của chính chứng từ đó.
        if (((await BookingsAsync(ctx.CompanyId, r.Id)).GetValueOrDefault(r.Id)?.VoucherId ?? r.VoucherId) is not { } id) return null;
        var v = await db.Vouchers.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.Id == id);
        var labels = await RegimeResolver.LabelsAsync(db, ctx.CompanyId, v.PostingDate);
        IReadOnlyList<string> Codes(Side side) => v.Lines.Where(l => l.Side == side).Select(l => labels[l.AccountId].Code).Distinct().Order(StringComparer.Ordinal).ToList();
        return new FormVoucher(v.Id, v.Number, v.VoucherDate, v.VoucherType, Codes(Side.Debit), Codes(Side.Credit));
    }
}
