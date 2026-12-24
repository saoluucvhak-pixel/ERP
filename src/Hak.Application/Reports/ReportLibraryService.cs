using System.Reflection;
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

    public async Task<PackageCheck> CheckAsync(SessionContext ctx, DateOnly date, IReadOnlyCollection<string> codes)
    {
        ctx.Require(Permissions.ReportView);
        var regime = await RegimeResolver.AtAsync(db, ctx.CompanyId, date);
        if (RegimeChangeService.PackOf(regime.Code) is null || regime.Statements is not { } set) return new PackageCheck(regime.Code, [], [], []);
        var (blocking, missing, hints) = set.CheckPackage(codes);
        return new PackageCheck(regime.Code, blocking, missing, hints);
    }
}
