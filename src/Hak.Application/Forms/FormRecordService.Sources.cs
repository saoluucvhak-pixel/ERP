using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Common;
using Hak.Domain.Forms;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Forms;

/// <summary>Số lấy từ sổ, và phần kiểm tra khi chốt.</summary>
public sealed partial class FormRecordService
{
    /// <summary>Ô do máy chủ lấy từ sổ cái, thẻ tài sản tại ngày chứng từ.</summary>
    private async Task ServerFieldsAsync(SessionContext ctx, FormDefinition form, FormRecord r, Dictionary<string, string?> values, List<Dictionary<string, string?>> lines)
    {
        if (form.No == "08b-TT")
        {
            values.Remove("bookQty"); values.Remove("bookAmount");
            if (Ref(values, "account") is not { } account) return;
            var entries = db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && l.AccountId == account && l.PostingDate <= r.RecordDate);
            if (!FormCalculator.Blank(values, "currency")) { var code = values["currency"]; entries = entries.Where(l => l.ForeignCurrency == code); }
            var moves = await entries.Select(l => new { l.Side, l.Amount, l.ForeignAmount }).ToListAsync();
            values["bookAmount"] = FormCalculator.Text(moves.Sum(m => (int)m.Side * m.Amount));
            if (!FormCalculator.Blank(values, "currency")) values["bookQty"] = FormCalculator.Text(moves.Sum(m => (int)m.Side * (m.ForeignAmount ?? 0)));
        }
        else if (form.No == "04-TSCĐ")
        {
            var books = lines.Any(l => Ref(l, "asset") is not null) ? await assets.ValuesAsync(ctx.CompanyId, r.RecordDate) : [];
            foreach (var l in lines)
            {
                l.Remove("bookCost"); l.Remove("bookWear");
                if (Ref(l, "asset") is not { } id || !books.TryGetValue(id, out var book)) continue;
                (l["bookCost"], l["bookWear"]) = (FormCalculator.Text(book.Cost), FormCalculator.Text(book.Accumulated));
            }
        }
    }

    /// <summary>Số để điền vào chứng từ đang nhập: số dư sổ quỹ, giá trị ghi sổ của tài sản, tồn và nợ của kỳ trước. Không lưu gì.</summary>
    public async Task<FormSource> SourceAsync(SessionContext ctx, FormRecordInput input)
    {
        var form = FormCatalog.Get(input.Form);
        RequireWrite(ctx, form);
        if (!form.Source) throw Invalid("Mẫu này không có số lấy từ sổ.");
        var decimals = await DecimalsAsync(ctx.CompanyId);
        var values = Read(form.Header, input.Values, decimals, "");
        var lines = input.Lines.Select((l, i) => Read(form.Lines, l, decimals, $"Dòng {i + 1}, ")).ToList();
        await CheckRefsAsync(ctx.CompanyId, form, values, lines);
        if (form.No is "08b-TT" or "04-TSCĐ")
        {
            await ServerFieldsAsync(ctx, form, new FormRecord { RecordDate = input.RecordDate }, values, lines);
            var asOf = input.RecordDate.Vn();
            if (form.No == "08b-TT") return new(values.Where(v => v.Key is "bookQty" or "bookAmount").ToDictionary(), [], FormCalculator.Blank(values, "bookAmount") ? "Chọn tài khoản quỹ trước." : $"Số dư sổ quỹ đến hết ngày {asOf}.");
            return new(new Dictionary<string, string?>(), lines.Select(l => l.Where(v => v.Key is "asset" or "bookCost" or "bookWear").ToDictionary()).ToList(), $"Giá trị ghi sổ đến hết ngày {asOf}.");
        }
        return await PreviousAsync(ctx, form, input, values);
    }

    /// <summary>Bảng đã chốt gần nhất trước kỳ này: 01-BH cùng bên, cùng vai trò; 02-BH cùng mặt hàng, cùng quầy.</summary>
    private async Task<FormSource> PreviousAsync(SessionContext ctx, FormDefinition form, FormRecordInput input, Dictionary<string, string?> values)
    {
        var agency = form.No == "01-BH";
        if (agency && input.PartnerId is null) throw Invalid("Chọn bên kia trước khi lấy số kỳ trước.");
        if (input.PeriodFrom is not { } from) throw Invalid("Nhập kỳ của chứng từ.");
        var past = await db.FormRecords.AsNoTracking().Include(r => r.Lines).Where(r => r.CompanyId == ctx.CompanyId && r.Form == form.No && r.Status == FormRecordStatus.Confirmed && r.PeriodTo < from && (!agency || r.PartnerId == input.PartnerId)).ToListAsync();
        var same = past.OrderByDescending(r => r.PeriodTo).ThenByDescending(r => r.Number, StringComparer.Ordinal).Select(r => (Record: r, Data: Unpack(form, r)))
            .FirstOrDefault(x => agency ? x.Data.Values.GetValueOrDefault("side") == values.GetValueOrDefault("side")
                : x.Data.Values.GetValueOrDefault("counter") == values.GetValueOrDefault("counter") && (FormCalculator.Blank(values, "item") ? x.Data.Values.GetValueOrDefault("name") == values.GetValueOrDefault("name") : x.Data.Values.GetValueOrDefault("item") == values["item"]));
        if (same.Record is null) return new(new Dictionary<string, string?>(), [], "Chưa có bảng đã chốt của kỳ trước; nhập số đầu kỳ.");
        var note = $"Lấy từ {same.Record.Number}, kỳ đến ngày {same.Record.PeriodTo!.Value.Vn()}.";
        if (!agency) return new(new Dictionary<string, string?>(), [new Dictionary<string, string?> { ["opening"] = same.Data.Lines.LastOrDefault()?.GetValueOrDefault("closing") }], note);
        var left = same.Data.Lines.Where(l => FormCalculator.Number(l, "closing") is > 0).Select(l =>
        {
            var row = l.Where(v => v.Key is "item" or "name" or "unit" or "price").ToDictionary();
            row["opening"] = l["closing"];
            return row;
        }).ToList();
        return new(new Dictionary<string, string?> { ["prior"] = same.Data.Values.GetValueOrDefault("remaining") is { } owed && !owed.StartsWith('-') ? owed : null }, left, note);
    }

    // ------------------------------------------------------------------ kiểm tra khi chốt

    private static List<string> Missing(FormDefinition form, FormRecord r, Dictionary<string, string?> values, List<Dictionary<string, string?>> lines)
    {
        var errors = new List<string>();
        if (form.DepartmentRequired && r.Department is null) errors.Add($"Nhập {(form.DepartmentLabel ?? "Bộ phận").ToLowerInvariant()}.");
        if (form.PartnerRequired && r.PartnerId is null) errors.Add("Chọn đối tượng của chứng từ.");
        errors.AddRange(form.Header.Where(f => f.Required && FormCalculator.Blank(values, f.Key)).Select(f => $"Nhập {f.Label}."));
        if (form.Lines.Count > 0 && lines.Count == 0) errors.Add("Chưa có dòng nào.");
        for (var i = 0; i < lines.Count; i++)
        {
            errors.AddRange(form.Lines.Where(f => f.Required && FormCalculator.Blank(lines[i], f.Key)).Select(f => $"Dòng {i + 1}: thiếu {f.Label}."));
            errors.AddRange(form.Lines.Where(f => f.NotNegative && FormCalculator.Number(lines[i], f.Key) < 0).Select(f => $"Dòng {i + 1}: {f.Label} bị âm."));
        }
        foreach (var f in form.Lines.Where(f => f.Unique))
            errors.AddRange(lines.Select((l, i) => (Value: l.GetValueOrDefault(f.Key), No: i + 1)).Where(x => x.Value is not null).GroupBy(x => x.Value).Where(g => g.Count() > 1).Select(g => $"{f.Label} ở dòng {string.Join(", ", g.Select(x => x.No))} bị trùng."));
        return errors;
    }

    private async Task<List<string>> ProblemsAsync(SessionContext ctx, FormDefinition form, FormRecord r, Dictionary<string, string?> values, List<Dictionary<string, string?>> lines)
    {
        switch (form.No)
        {
            case "01-LĐTL":
                return SheetProblems(await db.PayrollSheets.AsNoTracking().Include(s => s.Lines).FirstAsync(s => s.Id == r.PayrollSheetId), values, lines);
            case "08b-TT" when !FormCalculator.Blank(values, "currency") && FormCalculator.Blank(values, "rate"):
                return ["Nhập tỷ giá tính ra VNĐ."];
            case "04-TSCĐ":
                return lines.Select((l, i) => (l, i)).Where(x => FormCalculator.Blank(x.l, "bookCost")).Select(x => $"Dòng {x.i + 1}: tài sản không có trên sổ ngày {r.RecordDate.Vn()}.").ToList();
            case "02-BH":
                return lines.Select((l, i) => (Date: l["date"]!, i)).Where(x => string.CompareOrdinal(x.Date, r.PeriodFrom!.Value.ToString("yyyy-MM-dd")) < 0 || string.CompareOrdinal(x.Date, r.PeriodTo!.Value.ToString("yyyy-MM-dd")) > 0
                    || x.i > 0 && string.CompareOrdinal(x.Date, lines[x.i - 1]["date"]) < 0).Select(x => $"Dòng {x.i + 1}: ngày ngoài kỳ của thẻ hoặc trước dòng ở trên.").ToList();
            default: return [];
        }
    }

    /// <summary>
    /// Phần chi tiết của bảng lương: có nhập tiền thì tổng các khoản phải bằng lương gộp đã nhận, để cột 11 của mẫu luôn khớp sổ. Chỉ nhập hệ số, công, tạm ứng thì không so.
    /// </summary>
    internal static List<string> SheetProblems(Hak.Domain.Payroll.PayrollSheet sheet, Dictionary<string, string?> values, List<Dictionary<string, string?>> lines)
    {
        var people = sheet.Lines.ToDictionary(l => l.EmployeeId);
        var errors = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (Ref(lines[i], "employee") is not { } id || !people.TryGetValue(id, out var pay)) { errors.Add($"Dòng {i + 1}: nhân viên không có trong bảng lương đã nhận."); continue; }
            if (FormCalculator.Number(lines[i], "earned") is { } earned && earned != pay.Gross) errors.Add($"Dòng {i + 1}: cộng các khoản {earned.Vn()} khác lương gộp {pay.Gross.Vn()} của bảng lương.");
            var advance = FormCalculator.Number(lines[i], "advance") ?? 0;
            if (values.GetValueOrDefault("advanceMode") == "other" ? advance > pay.OtherDeduction : advance > pay.Net)
                errors.Add($"Dòng {i + 1}: tạm ứng kỳ I lớn hơn {(values["advanceMode"] == "other" ? "khoản khấu trừ khác" : "thực lĩnh")} của bảng lương.");
        }
        return errors;
    }

    private async Task<Guid> SheetIdAsync(SessionContext ctx, FormRecord r, Guid? sheetId, Hak.Domain.Payroll.PayrollSheet? arriving)
    {
        if (arriving is not null) return arriving.Id;
        if (sheetId is not { } id || !await db.PayrollSheets.AnyAsync(s => s.Id == id && s.CompanyId == ctx.CompanyId)) throw new DomainException(ErrorCodes.NotFound, "Bảng lương không tồn tại.");
        var other = await db.FormRecords.Where(x => x.CompanyId == ctx.CompanyId && x.PayrollSheetId == id && x.Id != r.Id && x.Status != FormRecordStatus.Voided).Select(x => x.Number).FirstOrDefaultAsync();
        return other is null ? id : throw new DomainException(ErrorCodes.DuplicateSource, $"Bảng lương này đã có phần chi tiết {other}; hủy bản đó trước khi lập bản mới.");
    }
}
