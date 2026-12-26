using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hak.Application.Common;
using Hak.Application.Regime;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Regime;
using Hak.Domain.Reports;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reports;

/// <summary><paramref name="Loaded"/>: phiên bản mới nhất công ty đang có, null khi chưa nạp.</summary>
public sealed record LibraryForm(string Code, string Name, string? LegalReference, string Duty, bool NotGoingConcern, string? Choice, int? Loaded, string? LoadedStatus);
public sealed record ReportLibrary(string Regime, string RegimeName, bool RegimeVerified, string? Family, string? Message, IReadOnlyList<LibraryForm> Forms);
public sealed record LibraryLoadResult(IReadOnlyList<string> Created, IReadOnlyList<string> Skipped);
public sealed record PackageCheck(string Regime, IReadOnlyList<string> Blocking, IReadOnlyList<string> Missing, IReadOnlyList<string> Hints);

/// <param name="State"><c>Newer</c>: công ty còn dùng đúng một bản phần mềm từng phát hành. <c>Edited</c>: nội dung công ty đã sửa, khác bản đi kèm. <c>Pending</c>: đã lấy bản đi kèm về làm nháp, bản đang dùng vẫn là bản xác minh trước đó.</param>
/// <param name="Version">Phiên bản mới nhất của công ty; <paramref name="InUse"/> là phiên bản đang dùng.</param>
public sealed record LibraryUpdate(string Code, string Name, string State, int Version, string Status, int InUse);
/// <param name="What">Layout, Name, Category, LegalReference, Columns, Order, LineAdded, LineRemoved, Formula, Indent, Bold, Note, CheckAdded, CheckRemoved.</param>
public sealed record LibraryChange(string What, string LineCode, string LineName, string? Column, string? Before, string? After);
/// <param name="Blocked">Lý do chưa lấy bản mới được; null = lấy được.</param>
public sealed record LibraryComparison(string Code, string Name, string State, int Version, IReadOnlyList<LibraryChange> Changes, string? Blocked, string Fingerprint);

/// <summary>
/// Mẫu báo cáo tài chính đi kèm phần mềm (thư mục <c>legal</c>), chọn theo chế độ của năm tài chính chứa ngày báo cáo. Nạp chỉ tạo bản nháp;
/// người chịu trách nhiệm tự đối chiếu văn bản gốc rồi xác minh từng mẫu.
/// </summary>
public sealed class ReportLibraryService(HakDbContext db, ReportService reports)
{
    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<ReportDefinitionInput>>> Packs = new(() =>
    {
        var assembly = Assembly.GetExecutingAssembly();
        return new[] { "TT133", "TT99" }.ToDictionary(pack => pack, pack => (IReadOnlyList<ReportDefinitionInput>)assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith($"Hak.Legal.{pack}.mau-", StringComparison.Ordinal)).Select(n =>
            {
                using var stream = assembly.GetManifestResourceStream(n)!;
                var form = JsonSerializer.Deserialize<ReportDefinitionInput>(stream, ReportService.Json)!;
                return form with { Code = form.Code.Trim().ToUpperInvariant() };
            }).OrderBy(d => d.Code, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
    });

    /// <summary>Mọi mẫu đi kèm của mọi chế độ; mã mẫu không trùng giữa các chế độ.</summary>
    public static IReadOnlyList<ReportDefinitionInput> AllForms => All.Value;
    private static readonly Lazy<IReadOnlyList<ReportDefinitionInput>> All = new(() => Packs.Value.Values.SelectMany(p => p).ToList());

    /// <summary>Dấu nội dung của mọi bản mẫu từng phát hành (<c>legal/mau-da-phat-hanh.txt</c>), để phân biệt bản cũ của phần mềm với mẫu công ty tự sửa.</summary>
    private static readonly Lazy<IReadOnlySet<string>> Released = new(() =>
    {
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Hak.Legal.Released")!);
        return reader.ReadToEnd().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToHashSet(StringComparer.Ordinal);
    });
    public static bool WasReleased(ReportDefinitionInput form) => Released.Value.Contains($"{form.Code.Trim().ToUpperInvariant()} {ContentHash(form)}");

    /// <summary>Mã các mẫu đi kèm của một chế độ; rỗng khi phần mềm chưa kèm bộ mẫu.</summary>
    internal static IReadOnlyList<string> CodesFor(string regimeCode) => RegimeChangeService.PackOf(regimeCode) is { } pack ? Packs.Value[pack].Select(d => d.Code).ToList() : [];

    public async Task<ReportLibrary> ListAsync(SessionContext ctx, DateOnly date)
    {
        ctx.Require(Permissions.ReportView);
        var regime = await RegimeResolver.AtAsync(db, ctx.CompanyId, date);
        var pack = RegimeChangeService.PackOf(regime.Code);
        if (pack is null || regime.Statements is not { } set)
            return new ReportLibrary(regime.Code, regime.Name, regime.Status == VerificationStatus.Verified, null, $"Phần mềm chưa kèm bộ mẫu cho chế độ {regime.Code}; khai báo mẫu bằng tệp JSON.", []);
        var have = (await db.ReportDefinitions.AsNoTracking().Where(d => d.CompanyId == ctx.CompanyId).Select(d => new { d.Code, d.Version, d.Status }).ToListAsync())
            .GroupBy(d => d.Code).ToDictionary(g => g.Key, g => g.MaxBy(d => d.Version)!, StringComparer.Ordinal);
        var interim = set.InterimFull.Concat(set.InterimCondensed).ToList();
        var forms = Packs.Value[pack].Select(d =>
        {
            var form = set.GoingConcern.Concat(set.NotGoingConcern).Concat(interim).FirstOrDefault(f => StatementSet.Belongs(d.Code, f));
            var own = have.GetValueOrDefault(d.Code);
            return new LibraryForm(d.Code, d.Name, d.LegalReference, (form?.Duty ?? StatementDuty.Encouraged).ToString(), form is not null && !set.GoingConcern.Concat(interim).Any(f => StatementSet.Belongs(d.Code, f)), form?.Choice,
                own?.Version, own?.Status.ToString());
        }).ToList();
        return new ReportLibrary(regime.Code, regime.Name, regime.Status == VerificationStatus.Verified, set.Family, null, forms);
    }

    /// <summary>Tạo bản nháp cho các mẫu công ty chưa có. Mẫu đã có (kể cả đã sửa) được giữ nguyên, không đè.</summary>
    public async Task<LibraryLoadResult> LoadAsync(SessionContext ctx, DateOnly date, IReadOnlyCollection<string> codes)
    {
        ctx.Require(Permissions.CatalogManage);
        var regime = await RegimeResolver.AtAsync(db, ctx.CompanyId, date);
        var pack = RegimeChangeService.PackOf(regime.Code) is { } p ? Packs.Value[p] : [];
        var wanted = codes.Select(c => c.Trim().ToUpperInvariant()).Distinct().ToList();
        if (wanted.Count == 0) throw new DomainException(ErrorCodes.ValidationFailed, "Chọn ít nhất một mẫu.");
        if (wanted.FirstOrDefault(c => pack.All(d => d.Code != c)) is { } alien) throw new DomainException(ErrorCodes.ValidationFailed, $"Mẫu {alien} không thuộc bộ mẫu của chế độ {regime.Code}.");
        return await db.InTransactionAsync(async () =>
        {
            var have = (await db.ReportDefinitions.Where(d => d.CompanyId == ctx.CompanyId && wanted.Contains(d.Code)).Select(d => d.Code).ToListAsync()).ToHashSet(StringComparer.Ordinal);
            foreach (var d in pack.Where(d => wanted.Contains(d.Code) && !have.Contains(d.Code))) await reports.SaveDraftAsync(ctx, d);
            return new LibraryLoadResult(wanted.Where(c => !have.Contains(c)).ToList(), wanted.Where(have.Contains).ToList());
        });
    }

    // ---------------- Bản mới của mẫu đã nạp ----------------

    /// <summary>Đưa về đúng dạng <see cref="ReportService.SaveDraftAsync"/> lưu, để so nội dung không phụ thuộc khoảng trắng hay cách ghi trống.</summary>
    private static ReportDefinitionInput Normalize(ReportDefinitionInput d)
    {
        static string? Text(string? x) => string.IsNullOrWhiteSpace(x) ? null : x.Trim();
        return new(d.Code.Trim().ToUpperInvariant(), d.Name.Trim(), d.Category.Trim(), Text(d.LegalReference),
            d.Lines.Select(l => l with { Code = l.Code.Trim().ToUpperInvariant(), Name = l.Name.Trim(), Formula = Text(l.Formula), Note = Text(l.Note) }).ToList(),
            (d.Checks ?? []).Where(c => !string.IsNullOrWhiteSpace(c.Rule)).Select(c => new ReportCheckInput(c.Rule.Trim(), c.Message.Trim())).ToList(),
            (d.Columns ?? []).Select(c => c.Trim()).ToList());
    }

    public static string ContentHash(ReportDefinitionInput form) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Normalize(form), ReportService.Json))));

    private static ReportDefinitionInput ContentOf(ReportDefinition d) => new(d.Code, d.Name, d.Category, d.LegalReference,
        d.Lines.OrderBy(l => l.LineNo).Select(l => new ReportLineInput(l.Code, l.Name, l.Formula, l.Indent, l.Bold, l.Note)).ToList(),
        d.Checks.OrderBy(c => c.LineNo).Select(c => new ReportCheckInput(c.Rule, c.Message)).ToList(), ReportColumns.Parse(d.Columns));

    private sealed record Loaded(ReportDefinitionInput Shipped, ReportDefinition Latest, ReportDefinitionInput Content, int InUse, string? State);

    /// <summary>Các mẫu đi kèm mà công ty đã nạp, so phiên bản mới nhất của công ty với bản đi kèm hiện nay. <c>State</c> null = đang đúng bản đi kèm.</summary>
    private async Task<List<Loaded>> LoadedAsync(Guid companyId, IReadOnlyCollection<string> codes)
    {
        var versions = await db.ReportDefinitions.AsNoTracking().Where(d => d.CompanyId == companyId && codes.Contains(d.Code)).Select(d => new { d.Id, d.Code, d.Version, d.Status }).ToListAsync();
        var byCode = versions.GroupBy(d => d.Code).ToDictionary(g => g.Key, g => (Latest: g.MaxBy(d => d.Version)!, InUse: g.OrderByDescending(d => d.Status == ReportDefinitionStatus.Verified).ThenByDescending(d => d.Version).First().Version), StringComparer.Ordinal);
        var ids = byCode.Values.Select(v => v.Latest.Id).ToList();
        var latest = await db.ReportDefinitions.AsNoTracking().AsSplitQuery().Include(d => d.Lines).Include(d => d.Checks).Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Code);
        return AllForms.Where(f => latest.ContainsKey(f.Code)).Select(f =>
        {
            var d = latest[f.Code];
            var content = Normalize(ContentOf(d));
            var inUse = byCode[f.Code].InUse;
            var state = ContentHash(content) == ContentHash(f) ? (inUse == d.Version ? null : "Pending") : WasReleased(content) ? "Newer" : "Edited";
            return new Loaded(Normalize(f), d, content, inUse, state);
        }).ToList();
    }

    /// <summary>Những mẫu đã nạp mà nội dung khác bản đi kèm, hoặc đã lấy bản đi kèm về nhưng chưa xác minh.</summary>
    public async Task<IReadOnlyList<LibraryUpdate>> UpdatesAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        return (await LoadedAsync(ctx.CompanyId, AllForms.Select(f => f.Code).ToList())).Where(x => x.State is not null)
            .Select(x => new LibraryUpdate(x.Shipped.Code, x.Shipped.Name, x.State!, x.Latest.Version, x.Latest.Status.ToString(), x.InUse)).OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
    }

    /// <summary>Chỗ khác giữa phiên bản mới nhất của công ty và bản đi kèm. Chỉ đọc.</summary>
    public async Task<LibraryComparison> CompareAsync(SessionContext ctx, string code)
    {
        ctx.Require(Permissions.ReportView);
        return await CompareCoreAsync(ctx, code);
    }

    private async Task<LibraryComparison> CompareCoreAsync(SessionContext ctx, string code)
    {
        var x = (await LoadedAsync(ctx.CompanyId, [code.Trim().ToUpperInvariant()])).SingleOrDefault()
                ?? throw new DomainException(ErrorCodes.NotFound, $"Công ty chưa nạp mẫu {code}, hoặc mẫu này không thuộc bộ đi kèm.");
        // Lưu nháp ghi đè lên bản nháp chưa chốt: phần công ty đang sửa dở sẽ mất, nên không cho lấy bản mới lúc này.
        var overwrites = x.State == "Edited" && x.Latest.Status == ReportDefinitionStatus.Draft && !await db.ReportSnapshots.AnyAsync(s => s.DefinitionId == x.Latest.Id);
        var blocked = x.State switch
        {
            null => "Công ty đang dùng đúng bản đi kèm.",
            "Pending" => $"Bản đi kèm đã được lấy về làm bản nháp phiên bản {x.Latest.Version}, đang chờ xác minh.",
            _ => overwrites ? $"Phiên bản {x.Latest.Version} là bản nháp công ty đang sửa. Xác minh hoặc xóa bản nháp đó trước, để phần đã sửa không bị ghi đè." : null,
        };
        var print = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{x.Latest.Id}|{ContentHash(x.Content)}|{ContentHash(x.Shipped)}")));
        return new LibraryComparison(x.Shipped.Code, x.Shipped.Name, x.State ?? "Same", x.Latest.Version, Differences(x.Content, x.Shipped), blocked, print);
    }

    /// <summary>Lấy bản đi kèm về làm bản nháp. Bản đã xác minh vẫn được dùng cho tới khi bản nháp này được xác minh. <paramref name="fingerprint"/> là dấu của bảng so sánh đã xem.</summary>
    public async Task<ReportDefinition> UpdateAsync(SessionContext ctx, string code, string fingerprint)
    {
        ctx.Require(Permissions.CatalogManage);
        return await db.InTransactionAsync(async () =>
        {
            var seen = await CompareCoreAsync(ctx, code);
            if (seen.Blocked is { } reason) throw new DomainException(ErrorCodes.InvalidStateTransition, reason);
            if (seen.Fingerprint != fingerprint) throw new DomainException(ErrorCodes.ClosingOutOfDate, "Mẫu đã thay đổi sau khi xem so sánh. Xem lại chỗ khác nhau rồi lấy bản mới.");
            return await reports.SaveDraftAsync(ctx, AllForms.Single(f => f.Code == seen.Code));
        });
    }

    private static List<LibraryChange> Differences(ReportDefinitionInput own, ReportDefinitionInput shipped)
    {
        var changes = new List<LibraryChange>();
        void Field(string what, string line, string name, string? before, string? after, string? column = null)
        {
            if (before != after) changes.Add(new LibraryChange(what, line, name, column, before, after));
        }
        Field("Name", "", "", own.Name, shipped.Name);
        Field("Category", "", "", own.Category, shipped.Category);
        Field("LegalReference", "", "", own.LegalReference, shipped.LegalReference);
        var sameColumns = own.Columns!.SequenceEqual(shipped.Columns!);
        if (!sameColumns) Field("Columns", "", "", string.Join(" | ", own.Columns!), string.Join(" | ", shipped.Columns!));

        var before = own.Lines.ToDictionary(l => l.Code, StringComparer.Ordinal);
        var after = shipped.Lines.ToDictionary(l => l.Code, StringComparer.Ordinal);
        if (!own.Lines.Where(l => after.ContainsKey(l.Code)).Select(l => l.Code).SequenceEqual(shipped.Lines.Where(l => before.ContainsKey(l.Code)).Select(l => l.Code)))
            changes.Add(new LibraryChange("Order", "", "", null, null, null));
        foreach (var l in shipped.Lines)
        {
            if (!before.TryGetValue(l.Code, out var o)) { changes.Add(new LibraryChange("LineAdded", l.Code, l.Name, null, null, l.Formula)); continue; }
            Field("Name", l.Code, l.Name, o.Name, l.Name);
            if (sameColumns && shipped.Columns!.Count > 0)
            {
                var (was, now) = (ReportColumns.Slots(o.Formula, shipped.Columns.Count), ReportColumns.Slots(l.Formula, shipped.Columns.Count));
                for (var k = 0; k < now.Count; k++) Field("Formula", l.Code, l.Name, was[k], now[k], shipped.Columns[k]);
            }
            else Field("Formula", l.Code, l.Name, o.Formula, l.Formula);
            Field("Indent", l.Code, l.Name, $"{o.Indent}", $"{l.Indent}");
            Field("Bold", l.Code, l.Name, o.Bold ? "Đậm" : "Thường", l.Bold ? "Đậm" : "Thường");
            Field("Note", l.Code, l.Name, o.Note, l.Note);
        }
        changes.AddRange(own.Lines.Where(l => !after.ContainsKey(l.Code)).Select(l => new LibraryChange("LineRemoved", l.Code, l.Name, null, l.Formula, null)));
        static string Rule(ReportCheckInput c) => $"{c.Rule} ({c.Message})";
        changes.AddRange(shipped.Checks!.Except(own.Checks!).Select(c => new LibraryChange("CheckAdded", "", "", null, null, Rule(c))));
        changes.AddRange(own.Checks!.Except(shipped.Checks!).Select(c => new LibraryChange("CheckRemoved", "", "", null, Rule(c), null)));
        // Khác nhau chỉ ở cách ghi (ví dụ khoảng trắng quanh dấu ngăn cột): vẫn cho thấy là có khác, không trả danh sách trống.
        if (changes.Count == 0 && ContentHash(own) != ContentHash(shipped)) changes.Add(new LibraryChange("Layout", "", "", null, null, null));
        return changes;
    }

    public async Task<PackageCheck> CheckAsync(SessionContext ctx, DateOnly date, IReadOnlyCollection<string> codes)
    {
        ctx.Require(Permissions.ReportView);
        var regime = await RegimeResolver.AtAsync(db, ctx.CompanyId, date);
        if (RegimeChangeService.PackOf(regime.Code) is null || regime.Statements is not { } set) return new PackageCheck(regime.Code, [], [], []);
        var (blocking, missing, hints) = set.CheckPackage(codes);
        return new PackageCheck(regime.Code, blocking, missing, hints);
    }
}
