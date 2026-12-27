using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Hak.Application.Common;
using Hak.Application.Reports;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

/// <summary><see cref="CanOpen"/> false: bảng kê theo từng người cần quyền xem thông tin nhạy cảm.</summary>
public sealed record TaxAppendixRow(string Key, string Code, string Title, bool People, bool CanOpen, bool Verified);
public sealed record TaxAppendixLine(string Code, string Label, decimal? Amount, string? Note);
/// <summary>Ô null = chưa có số (khác với 0). Dòng tra theo mã cột.</summary>
public sealed record TaxAppendixSection(string Title, string? Blank, IReadOnlyList<TaxAppendixColumn> Columns, IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, IReadOnlyDictionary<string, decimal?> Totals, IReadOnlyList<TaxAppendixLine> Lines);
public sealed record TaxAppendixReconcile(string Label, string FormCodes, decimal? Appendix, decimal? Form, decimal? Difference, bool Matched);
public sealed record TaxAppendixView(string Key, string Code, string Title, string Circular, string? Note, bool People, bool Verified, string UseLabel, IReadOnlyList<TaxAppendixSection> Sections, IReadOnlyList<TaxAppendixReconcile> Reconcile,
    IReadOnlyList<string> Issues, string Hash, TaxAppendixLock? Lock = null);
/// <summary>Số của phụ lục đã khóa lúc nào, vân tay chung với tờ khai chính.</summary>
public sealed record TaxAppendixLock(DateTime At, string PackageHash);
public sealed record TaxAppendixXmlLine(string Row, string Code, string Label, decimal? Draft, decimal? File, decimal Difference);
public sealed record TaxAppendixXmlCompare(string Code, string FileName, int DraftRows, int FileRows, IReadOnlyList<TaxAppendixXmlLine> Differences, IReadOnlyList<string> Warnings);
public sealed record TaxFullXmlCompare(TaxXmlCompare Main, IReadOnlyList<TaxAppendixXmlCompare> Appendices);
public sealed record TaxDraftXml(string FileName, string Xml);

/// <summary>
/// Phụ lục của hồ sơ quyết toán: 03-1A, 03-2 của 03/TNDN; 03-3A, 03-8 khi có khai ưu đãi, phân bổ; bảng kê 05-1, 05-2, 05-3 của 05/QTT-TNCN. Hồ sơ còn lập, soát thì số tính lại từ sổ lúc mở rồi so với số ĐANG LƯU của tờ khai; từ lúc duyệt thì đọc bản đã khóa;
/// mỗi lần xuất ghi dấu vân tay để biết phụ lục đã xuất còn đúng với số hiện nay không.
/// </summary>
public sealed partial class TaxAppendixService(HakDbContext db, IClock clock, TaxDossierService dossiers, PitService pit, CitService cit)
{
    private readonly TaxAppendixBuilder builder = new(db, pit, cit);

    public async Task<IReadOnlyList<TaxAppendixRow>> ListAsync(SessionContext ctx, Guid dossierId)
    {
        var d = await dossiers.GetAsync(ctx, dossierId);
        var saved = await dossiers.LockedAsync(ctx.CompanyId, d);
        var all = saved.Count > 0 ? TaxAppendixCatalog.Of(d.Head.FormKey).Where(a => saved.ContainsKey(a.Key)).ToList() : await builder.ApplicableAsync(ctx.CompanyId, d.Head.FormKey, d.Head.PeriodFrom.Year);
        var verified = await dossiers.VerifiedAsync(ctx.CompanyId, all.Select(a => a.Key).ToList());
        return all.Select(a => new TaxAppendixRow(a.Key, a.Code, a.Title, a.People, !a.People || ctx.Permissions.Contains(Permissions.SensitiveView), verified.Contains(a.Key))).ToList();
    }

    public async Task<TaxAppendixView> GetAsync(SessionContext ctx, Guid dossierId, string key) => await ViewAsync(ctx, await dossiers.GetAsync(ctx, dossierId), key);

    /// <summary>Xuất ra ngoài: ghi mã phụ lục và dấu vân tay vào nhật ký hồ sơ, không ghi tên hay số của từng người.</summary>
    public async Task<TaxAppendixView> ExportAsync(SessionContext ctx, Guid dossierId, string key)
    {
        var v = await GetAsync(ctx, dossierId, key);
        await dossiers.LogAppendixAsync(ctx, dossierId, v.Code, v.Hash);
        return v;
    }

    /// <summary>Hồ sơ đã khóa phụ lục thì trả đúng bản đã chụp; chưa khóa thì tính lại từ sổ.</summary>
    private async Task<TaxAppendixView> ViewAsync(SessionContext ctx, TaxDossierView d, string key)
    {
        var a = TaxAppendixCatalog.Of(d.Head.FormKey).FirstOrDefault(x => x.Key == key);
        if (a?.People == true) ctx.Require(Permissions.SensitiveView);
        var verified = await dossiers.VerifiedAsync(ctx.CompanyId, [key]);
        var saved = await dossiers.LockedAsync(ctx.CompanyId, d);
        if (saved.TryGetValue(key, out var s))
            return s.View with { Verified = verified.Contains(key), UseLabel = TaxAppendixBuilder.UseLabel(verified.Contains(key)), Lock = new(s.Row.TakenAt, s.Row.PackageHash) };
        if (saved.Count > 0) throw new DomainException(ErrorCodes.NotFound, "Phụ lục này không có trong bộ đã khóa lúc duyệt hồ sơ.");
        var v = await builder.BuildAsync(ctx, d, key, verified);
        if (Enum.Parse<TaxDossierStatus>(d.Head.Status) is >= TaxDossierStatus.Approved and not TaxDossierStatus.Cancelled)
            v = v with { Issues = [.. v.Issues, "Hồ sơ này được duyệt trước khi phần mềm có chức năng khóa phụ lục: số dưới đây đang tính lại từ sổ hiện nay, có thể khác số đã nộp."] };
        return v;
    }

    // ---------------- XML ----------------

    [GeneratedRegex(@"(\d{2})[_-](\d)([A-Z]?)(?![A-Z0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex AppendixCode();

    /// <summary>"PL03_2A_TNDN" trong tệp ứng với phụ lục 03-2/TNDN: HTKK thêm chữ A mà mẫu in không có.</summary>
    private static bool Same(string code, string tag)
    {
        var (a, b) = (AppendixCode().Match(code), AppendixCode().Match(tag));
        return a.Success && b.Success && a.Groups[1].Value == b.Groups[1].Value && a.Groups[2].Value == b.Groups[2].Value && (a.Groups[3].Length == 0 || a.Groups[3].Value.Equals(b.Groups[3].Value, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>So tờ khai chính và từng phụ lục với tệp XML. Bảng kê theo người chỉ so khi có quyền xem thông tin nhạy cảm.</summary>
    public async Task<TaxFullXmlCompare> CompareXmlAsync(SessionContext ctx, Guid dossierId, string xml)
    {
        var main = await dossiers.CompareXmlAsync(ctx, dossierId, xml);
        var file = TaxXmlReader.Read(xml);
        if (file.Appendices.Count == 0) return new(main, []);
        var d = await dossiers.GetAsync(ctx, dossierId);
        var warnings = new List<string>(main.Warnings);
        var result = new List<TaxAppendixXmlCompare>();
        var open = await ListAsync(ctx, dossierId);
        foreach (var x in file.Appendices)
        {
            if (TaxAppendixCatalog.Of(d.Head.FormKey).FirstOrDefault(a => x.Code is { } mapped ? a.Code == mapped : Same(a.Code, x.Name)) is not { } a) warnings.Add($"Phụ lục {x.Name} trong tệp chưa so được: phần mềm không có mẫu này.");
            else if (d.Head.UnitScope != "") warnings.Add($"Phụ lục {a.Code} trong tệp chưa so: hồ sơ của đơn vị khai riêng không có phụ lục tính từ sổ.");
            else if (open.All(o => o.Key != a.Key)) warnings.Add($"Phụ lục {a.Code} có trong tệp nhưng phần mềm chưa có dữ liệu để lập (khai ở Thuế TNDN).");
            else if (a.People && !ctx.Permissions.Contains(Permissions.SensitiveView)) warnings.Add($"Phụ lục {a.Code} trong tệp chưa so: cần quyền xem thông tin của từng người.");
            else result.Add(Compare(a, await ViewAsync(ctx, d, a.Key), x));
        }
        return new(main with { Warnings = warnings }, result);
    }

    private static string RowKey(TaxAppendixDefinition a, TaxAppendixSection s, Func<string, string?> cell)
    {
        string? By(string source) => s.Columns.FirstOrDefault(c => c.Source == source) is { } c ? cell(c.Code) is { Length: > 0 } v ? v.Trim() : null : null;
        return string.Join(" / ", new[] { By("YEAR") ?? By("TAX_CODE") ?? By("NAME") ?? By("UNIT"), By("DEPENDANT_TAX_CODE") ?? By("DEPENDANT") }.Where(x => x is not null));
    }

    private static TaxAppendixXmlCompare Compare(TaxAppendixDefinition a, TaxAppendixView v, TaxXmlAppendix x)
    {
        var differences = new List<TaxAppendixXmlLine>();
        var warnings = new List<string>();
        void Check(string row, string code, string label, decimal? draft, decimal? file) { if ((draft ?? 0) != (file ?? 0)) differences.Add(new(row, code, label, draft, file, (file ?? 0) - (draft ?? 0))); }
        foreach (var l in v.Sections.SelectMany(s => s.Lines)) Check("", l.Code, l.Label, l.Amount, x.Values.TryGetValue(l.Code, out var f) ? f : null);
        foreach (var s in v.Sections)
            foreach (var c in s.Columns.Where(c => c.Total is not null))
                if (x.Values.TryGetValue(c.Total!, out var f)) Check("Tổng", c.Total!, c.Label, s.Totals[c.Total!], f);
        var pending = x.Rows.ToList();
        if (x.Unmapped.Count > 0) warnings.Add($"Thẻ trong tệp chưa có trong bảng ánh xạ: {string.Join(", ", x.Unmapped.Take(30))}. Bổ sung vào Tax/XmlMaps rồi so lại.");
        foreach (var (s, index) in v.Sections.Select((s, i) => (s, i)).Where(p => p.s.Columns.Count > 0))
        {
            var codes = s.Columns.Select(c => TaxCodes.Normalize(c.Code)).ToHashSet(StringComparer.Ordinal);
            // Mỗi phần của bảng kê dùng bộ mã cột riêng; hai phần cùng cột (03-2) mà bảng ánh xạ không chỉ rõ phần thì so với phần đầu.
            var mine = pending.Where(r => r.Section is { } n ? n == index : r.Cells.Keys.Count(codes.Contains) * 2 > r.Cells.Count).ToList();
            pending.RemoveAll(mine.Contains);
            var theirs = mine.GroupBy(r => RowKey(a, s, c => r.Cells.GetValueOrDefault(TaxCodes.Normalize(c)))).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            foreach (var g in s.Rows.GroupBy(r => RowKey(a, s, c => r[c]?.ToString())))
            {
                if (!theirs.Remove(g.Key, out var match)) { warnings.Add($"Tệp không có dòng {g.Key}."); continue; }
                if (match.Count != 1 || g.Count() != 1) { warnings.Add($"Dòng {g.Key} xuất hiện nhiều lần nên không so từng ô."); continue; }
                foreach (var c in s.Columns.Where(c => c is { Kind: "money" or "rate" } or { Kind: "count", Source: not "NO" }))
                {
                    var text = match[0].Cells.GetValueOrDefault(TaxCodes.Normalize(c.Code));
                    decimal? file = text is not null && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : null;
                    Check(g.Key, c.Code, c.Label, g.First()[c.Code] is { } own ? Convert.ToDecimal(own, CultureInfo.InvariantCulture) : null, file);
                }
            }
            // Mẫu chuyển lỗ in sẵn đủ năm năm: năm không có số nào trong tệp không phải dòng lệch.
            if (s.Columns.Any(c => c.Source == "YEAR"))
                foreach (var k in theirs.Where(t => t.Value.All(r => s.Columns.Where(c => c.Kind == "money").All(c => r.Cells.GetValueOrDefault(TaxCodes.Normalize(c.Code)) is not { } n || (decimal.TryParse(n, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) && amount == 0)))).Select(t => t.Key).ToList()) theirs.Remove(k);
            foreach (var k in theirs.Keys) warnings.Add($"Dòng {(k == "" ? "không có mã số thuế và tên" : k)} chỉ có trong tệp.");
        }
        if (pending.Count > 0) warnings.Add($"{pending.Count} dòng trong tệp dùng tên thẻ khác mã cột của mẫu nên chưa so được.");
        var draftRows = v.Sections.Sum(s => s.Rows.Count);
        if (x.Rows.Count == 0 && draftRows > 0) warnings.Add("Không nhận ra dòng bảng kê nào trong tệp.");
        return new(a.Code, x.Name, draftRows, x.Rows.Count, differences, warnings);
    }

    /// <summary>
    /// Bản nháp XML để lưu và đối chiếu lại bằng chính phần mềm. KHÔNG theo lược đồ của cơ quan thuế (chưa có lược đồ chính thức) nên cổng thuế không nhận;
    /// thẻ gốc và lời ghi chú nói rõ không dùng để nộp. Người không có quyền xem thông tin nhạy cảm nhận tệp không có bảng kê theo người.
    /// </summary>
    public async Task<TaxDraftXml> ExportXmlAsync(SessionContext ctx, Guid dossierId)
    {
        ctx.RequireAny(Permissions.TaxExport, Permissions.ConfigManage);
        ctx.Require(Permissions.DataExport);
        var d = await dossiers.GetAsync(ctx, dossierId);
        var taxCode = await db.Companies.AsNoTracking().Where(c => c.Id == ctx.CompanyId).Select(c => c.TaxCode).FirstAsync();
        static string? Text(object? v) => v switch { null => null, bool b => b ? "true" : "false", decimal m => m.ToString("0.####", CultureInfo.InvariantCulture), _ => Convert.ToString(v, CultureInfo.InvariantCulture) };
        XElement? Cell(string code, object? v) => Text(v) is { } t ? new XElement("ct" + code, t) : null;
        var attached = new XElement("PLuc");
        if (d.Head.UnitScope == "")
            foreach (var a in (await ListAsync(ctx, dossierId)).Where(a => a.CanOpen))
            {
                var v = await ViewAsync(ctx, d, a.Key);
                attached.Add(new XElement("PL" + Regex.Replace(a.Code, "[^A-Za-z0-9]+", "_"),
                    v.Sections.Where(s => s.Rows.Count > 0).Select(s => new XElement("BangKe", s.Rows.Select(r => new XElement("Dong", r.Select(c => Cell(c.Key, c.Value)))))),
                    v.Sections.SelectMany(s => s.Totals).Select(t => Cell(t.Key, t.Value)), v.Sections.SelectMany(s => s.Lines).Select(l => Cell(l.Code, l.Amount))));
            }
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), new XComment($" {TaxDossierService.DraftLabel}. Tệp do phần mềm kế toán tạo để đối chiếu, không dùng để nộp; không theo lược đồ của cơ quan thuế. "),
            new XElement("BanNhapDoiChieu", new XAttribute("mau", d.Head.FormKey), new XAttribute("lapLuc", clock.UtcNow.AddHours(7).ToString("yyyy-MM-ddTHH:mm:ss+07:00", CultureInfo.InvariantCulture)),
                new XElement("mst", taxCode ?? ""), new XElement("kyKKhai", $"{d.Head.PeriodFrom:yyyy-MM-dd}/{d.Head.PeriodTo:yyyy-MM-dd}"), new XElement("CTieuTKhaiChinh", d.Lines.Select(l => Cell(l.Code, l.Amount))), attached));
        await dossiers.LogAppendixAsync(ctx, dossierId, "XML nháp", TaxFormCatalog.Sha(doc.ToString()));
        return new($"Nhap_doi_chieu_{Regex.Replace(d.Head.FormCode, "[^A-Za-z0-9]+", "_")}_{d.Head.PeriodFrom:yyyyMMdd}.xml", doc.Declaration + "\n" + doc);
    }
}
