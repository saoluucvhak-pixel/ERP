using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Application.Setup;
using Hak.Data;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Regime;
using Hak.Domain.Rules;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Regime;

/// <summary>Phần số dư tách sang tài khoản khác: số dư có dấu (Nợ dương, Có âm) của một đối tượng.</summary>
public sealed record RegimeSplitInput(string TargetCode, decimal Amount, string? PartnerCode = null);

/// <summary>Ánh xạ một tài khoản chi tiết. <paramref name="TargetCode"/> null = ngừng dùng ở chế độ mới (chỉ khi số dư bằng 0).</summary>
public sealed record RegimeMapInput(string SourceCode, string? TargetCode, IReadOnlyList<RegimeSplitInput>? Splits = null);

public sealed record RegimeChangeInput(RegimeChangeKind Kind, Guid ToVersionId, Guid FiscalYearId, string Basis, string? NoticeNo, DateOnly? NoticeDate, string Explanation,
    IReadOnlyList<AccountImportRow> Chart, IReadOnlyList<RegimeMapInput> Map);

/// <summary><paramref name="Review"/>: người lập cần xem lại dòng này; false khi tài khoản giữ nguyên số hiệu và ý nghĩa.</summary>
public sealed record RegimeProposalRow(string SourceCode, string SourceName, string? TargetCode, string? TargetName, bool Used, decimal Balance, string? Note, bool Review);
public sealed record RegimeProposal(string FromRegime, string ToRegime, DateOnly Date, bool HasSuggestions, IReadOnlyList<AccountImportRow> Chart, IReadOnlyList<RegimeProposalRow> Rows);

/// <summary>Một dòng của bảng chuyển đổi số dư. Số có dấu: Nợ dương, Có âm.</summary>
public sealed record RegimeBalanceRow(string SourceCode, string SourceName, string? PartnerCode, string? Currency, decimal ForeignBalance, decimal Balance, string TargetCode, string TargetName, decimal TargetBalance);

public sealed record RegimeSimulation(string FromRegime, string ToRegime, DateOnly Date, IReadOnlyList<RegimeBalanceRow> Rows, IReadOnlyList<string> Blocking, IReadOnlyList<string> Pending,
    IReadOnlyList<string> Warnings, int RecodedAccounts, int NewAccounts, decimal TotalDebit, decimal TotalCredit, decimal NewTotalDebit, decimal NewTotalCredit, string Fingerprint)
{
    public bool CanApply => Blocking.Count == 0 && Pending.Count == 0;
}

public sealed record RegimeChangeInfo(Guid Id, string Kind, string Status, string FromRegime, string ToRegime, string FiscalYear, DateOnly EffectiveDate, string Basis, string? NoticeNo, DateOnly? NoticeDate,
    string Explanation, string? VoucherNumber, string CreatedBy, DateTime CreatedAt, string? AppliedBy, DateTime? AppliedAt, string? CancelReason, long RowVersion);

public sealed record RegimeVersionOption(Guid Id, string Code, string Name, string Version, DateOnly EffectiveFrom, DateOnly? EffectiveTo, bool Verified);
public sealed record RegimeYearOption(Guid Id, string Code, DateOnly StartDate, DateOnly EndDate, Guid RegimeVersionId, string Regime);
public sealed record RegimeOptions(IReadOnlyList<RegimeVersionOption> Versions, IReadOnlyList<RegimeYearOption> Years);

/// <summary>
/// Lựa chọn và chuyển chế độ kế toán từ ngày đầu một năm tài chính. Cách chuyển: giữ nguyên bản thân tài khoản (bút toán, công nợ, hạn, thẻ tài sản, tồn kho, khế ước đều gắn với nó) và chỉ
/// đổi số hiệu theo chế độ mới; số hiệu cũ lưu ở <see cref="AccountCodeHistory"/> để sổ năm cũ in như trước. Chỉ khi một tài khoản tách thành nhiều tài khoản mới có bút toán tách số dư
/// (RCV, ngày đầu năm, thuộc số dư đầu kỳ). Vì vậy không ghi lại số dư đầu kỳ lần hai và không làm đứt công nợ đang mở.
/// </summary>
public sealed class RegimeChangeService(HakDbContext db, AccountingEngine engine, CatalogImportService import, AuditService audit, IClock clock)
{
    public const string Source = "HAK.REGIME";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Gợi ý TT133 → TT99 cho các số hiệu đổi nghĩa. Chỉ là đề xuất; người lập xem và sửa từng dòng.</summary>
    private static readonly IReadOnlyDictionary<string, (string? Target, string Note)> To99 = new Dictionary<string, (string?, string)>
    {
        ["2112"] = ("212", "TT99 theo dõi TSCĐ thuê tài chính ở TK riêng."), ["2113"] = ("213", "TT99 theo dõi TSCĐ vô hình ở TK riêng."),
        ["1386"] = ("244", "TT99 dùng TK 244 cho ký quỹ, ký cược."), ["3385"] = ("3386", "Bảo hiểm thất nghiệp đổi số hiệu."), ["3386"] = ("344", "Nhận ký quỹ, ký cược đổi số hiệu; 3386 của TT99 là bảo hiểm thất nghiệp."),
        ["3524"] = ("3525", "Dự phòng phải trả khác đổi số hiệu."), ["4111"] = ("41111", "TT99 tách cổ phiếu phổ thông và ưu đãi; có cổ phiếu ưu đãi thì tách sang 41112."),
        ["821"] = ("82111", "TT99 tách thuế hiện hành và hoãn lại."), ["2281"] = ("222", "TT133 gộp công ty liên doanh, liên kết; phần đầu tư vào công ty con (nếu có) tách sang 221."),
        ["6421"] = ("6418", "6421 của TT133 là chi phí bán hàng, của TT99 là chi phí nhân viên quản lý. Chọn TK cấp 2 của 641 phù hợp."),
        ["6422"] = ("6428", "6422 của TT133 là chi phí quản lý doanh nghiệp. Chọn TK cấp 2 của 642 phù hợp."),
        ["611"] = (null, "TT99 không có TK 611."), ["631"] = (null, "TT99 không có TK 631."),
        ["2288"] = ("2288", "Kiểm tra bản chất khoản đầu tư: TT99 dùng 2281 cho góp vốn vào đơn vị khác."), ["1288"] = ("1288", "Khoản cho vay chuyển sang 1283."),
    };

    /// <summary>Gợi ý TT99 → TT133.</summary>
    private static readonly IReadOnlyDictionary<string, (string? Target, string Note)> To133 = new Dictionary<string, (string?, string)>
    {
        ["212"] = ("2112", ""), ["213"] = ("2113", ""), ["244"] = ("1386", ""), ["3386"] = ("3385", "Bảo hiểm thất nghiệp đổi số hiệu."), ["344"] = ("3386", ""), ["3525"] = ("3524", ""), ["222"] = ("2281", ""), ["1283"] = ("1288", "Trùng với 1288 đang dùng thì mở TK chi tiết."),
    };

    /// <summary>Hệ thống tài khoản đề xuất đi kèm phần mềm (trích từ phụ lục của Thông tư); rỗng khi không có cho chế độ đó.</summary>
    public static IReadOnlyList<AccountImportRow> BundledChart(string regimeCode)
    {
        if (PackOf(regimeCode) is not { } pack) return [];
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Hak.Legal.{pack}.nhap-he-thong-tk-de-xuat.csv");
        if (stream is null) return [];
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(l => l.TrimEnd('\r').Split(';'))
            .Select((c, i) => new AccountImportRow(i + 2, c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], c[8])).ToList();
    }

    /// <summary>Bộ dữ liệu pháp lý đi kèm ứng với mã chế độ.</summary>
    public static string? PackOf(string regimeCode)
    {
        var digits = new string(regimeCode.SkipWhile(c => !char.IsAsciiDigit(c)).TakeWhile(char.IsAsciiDigit).ToArray());
        return digits switch { "133" => "TT133", "99" => "TT99", _ => null };
    }

    public async Task<RegimeProposal> ProposeAsync(SessionContext ctx, Guid toVersionId, Guid fiscalYearId, IReadOnlyList<AccountImportRow>? chart = null)
    {
        ctx.Require(Permissions.ConfigManage);
        var (from, to, year) = await ScopeAsync(ctx, toVersionId, fiscalYearId);
        var rows = chart is { Count: > 0 } ? chart : BundledChart(to.Code);
        var byCode = rows.Where(r => !string.IsNullOrWhiteSpace(r.Code)).GroupBy(r => r.Code!.Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var suggestions = (PackOf(from.Code), PackOf(to.Code)) switch { ("TT133", "TT99") => To99, ("TT99", "TT133") => To133, _ => null };
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.IsPostable).OrderBy(a => a.Code).ToListAsync();
        var balances = await BalancesAsync(ctx.CompanyId, year.StartDate);
        var used = (await db.JournalLines.Where(l => l.CompanyId == ctx.CompanyId).Select(l => l.AccountId).Distinct().ToListAsync()).ToHashSet();
        var list = new List<RegimeProposalRow>();
        foreach (var a in accounts)
        {
            string? target = null, note = null; var kept = false;
            if (suggestions?.TryGetValue(a.Code, out var s) == true) (target, note) = (s.Target, s.Note);
            else if (byCode.TryGetValue(a.Code, out var same)) { if (Yes(same.IsPostable)) target = a.Code; else note = "Là TK tổng hợp ở chế độ mới: chọn TK chi tiết."; }
            else if (Ancestors(a.Code).FirstOrDefault(byCode.ContainsKey) is { } parent) { target = a.Code; note = $"TK chi tiết dưới {parent}, giữ nguyên."; kept = true; }
            else note = "Không có trong hệ thống tài khoản mới: chọn TK đích.";
            if (target is not null && note is null && byCode.GetValueOrDefault(target)?.Name is { } name && !string.Equals(name.Trim(), a.Name.Trim(), StringComparison.OrdinalIgnoreCase)) note = $"Tên ở chế độ mới: {name}.";
            list.Add(new RegimeProposalRow(a.Code, a.Name, target, target is null ? null : byCode.GetValueOrDefault(target)?.Name ?? a.Name, used.Contains(a.Id), balances.Where(b => b.AccountId == a.Id).Sum(b => b.Amount), string.IsNullOrEmpty(note) ? null : note, !kept && (!string.IsNullOrEmpty(note) || target != a.Code)));
        }
        return new RegimeProposal(from.Code, to.Code, year.StartDate, suggestions is not null, rows, list);
    }

    /// <summary>Mô phỏng: không ghi gì. Khoản thiếu dữ liệu vào danh sách chờ phân loại (<see cref="RegimeSimulation.Pending"/>), điều kiện chưa đạt vào <see cref="RegimeSimulation.Blocking"/>.</summary>
    public async Task<RegimeSimulation> SimulateAsync(SessionContext ctx, RegimeChangeInput input)
    {
        ctx.RequireAny(Permissions.ConfigManage, Permissions.PeriodLock);
        return (await PlanAsync(ctx, input)).Simulation;
    }

    public async Task<RegimeChange> SaveAsync(SessionContext ctx, RegimeChangeInput input, Guid? id = null, long? rowVersion = null)
    {
        ctx.Require(Permissions.ConfigManage);
        if (string.IsNullOrWhiteSpace(input.Basis)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi căn cứ áp dụng: quy mô, lĩnh vực và người quyết định.");
        if (input.Kind == RegimeChangeKind.Conversion && string.IsNullOrWhiteSpace(input.Explanation)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi giải trình chuyển chế độ (đưa vào thuyết minh báo cáo tài chính).");
        return await db.InTransactionAsync(async () =>
        {
            var (from, to, year) = await ScopeAsync(ctx, input.ToVersionId, input.FiscalYearId);
            if (input.Kind == RegimeChangeKind.Conversion && from.VersionId == to.VersionId) throw new DomainException(ErrorCodes.ValidationFailed, "Công ty đang theo chế độ này; dùng hồ sơ ghi nhận lựa chọn nếu chỉ cần lưu căn cứ.");
            if (input.Kind == RegimeChangeKind.Election && from.VersionId != to.VersionId) throw new DomainException(ErrorCodes.ValidationFailed, "Ghi nhận lựa chọn chỉ dùng cho chế độ năm đó đang áp dụng; muốn đổi chế độ thì lập hồ sơ chuyển.");
            RegimeChange c;
            if (id is { } existing)
            {
                c = await LoadAsync(ctx, existing);
                if (c.Status != RegimeChangeStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Chỉ sửa hồ sơ còn là bản nháp.");
                CheckVersion(c, rowVersion);
                c.RowVersion++;
                c.CreatedBy = ctx.UserId; c.CreatedAt = clock.UtcNow;   // người lập là người sửa sau cùng, để kiểm tra người áp dụng khác người lập
            }
            else db.RegimeChanges.Add(c = new RegimeChange { Id = Ids.New(), CompanyId = ctx.CompanyId, CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId });
            (c.Kind, c.FromVersionId, c.ToVersionId, c.FiscalYearId, c.EffectiveDate) = (input.Kind, from.VersionId, to.VersionId, year.Id, year.StartDate);
            (c.Basis, c.NoticeNo, c.NoticeDate, c.Explanation) = (input.Basis.Trim(), string.IsNullOrWhiteSpace(input.NoticeNo) ? null : input.NoticeNo.Trim(), input.NoticeDate, input.Explanation?.Trim() ?? "");
            c.InputJson = JsonSerializer.Serialize(input, Json);
            await audit.AppendAsync(ctx.CompanyId, ctx, "regime.change.save", "regime_change", c.Id.ToString(), new { c.Kind, from = from.Code, to = to.Code, c.EffectiveDate, accounts = input.Map.Count }, c.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    public async Task CancelAsync(SessionContext ctx, Guid id, long rowVersion, string reason)
    {
        ctx.Require(Permissions.ConfigManage);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(ErrorCodes.ReasonRequired, "Ghi lý do hủy hồ sơ.");
        await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, id);
            if (c.Status != RegimeChangeStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Hồ sơ đã áp dụng thì không hủy được.");
            CheckVersion(c, rowVersion);
            (c.Status, c.CancelReason) = (RegimeChangeStatus.Cancelled, reason.Trim());
            c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "regime.change.cancel", "regime_change", c.Id.ToString(), new { reason }, c.RowVersion);
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Áp dụng đúng kết quả mô phỏng đã xem: máy chủ mô phỏng lại trong giao dịch và so mã kết quả.</summary>
    public async Task<RegimeChange> ApplyAsync(SessionContext ctx, Guid id, long rowVersion, string? fingerprint)
    {
        ctx.Require(Permissions.PeriodLock);
        return await db.InTransactionAsync(async () =>
        {
            var c = await LoadAsync(ctx, id);
            if (c.Status != RegimeChangeStatus.Draft) throw new DomainException(ErrorCodes.InvalidStateTransition, "Hồ sơ đã áp dụng hoặc đã hủy.");
            CheckVersion(c, rowVersion);
            var company = await db.Companies.FirstAsync(x => x.Id == ctx.CompanyId);
            if (company.RequireDistinctApprover && c.CreatedBy == ctx.UserId) throw new DomainException(ErrorCodes.SodViolation, "Người lập hồ sơ không được tự áp dụng.");
            if (c.Kind == RegimeChangeKind.Conversion) await ConvertAsync(ctx, c, company, fingerprint);
            else (await db.FiscalYears.FirstAsync(f => f.Id == c.FiscalYearId)).RegimeVersionId = c.ToVersionId;
            (c.Status, c.AppliedAt, c.AppliedBy) = (RegimeChangeStatus.Applied, clock.UtcNow, ctx.UserId);
            c.RowVersion++;
            await audit.AppendAsync(ctx.CompanyId, ctx, "regime.change.apply", "regime_change", c.Id.ToString(), new { c.Kind, c.EffectiveDate, c.NoticeNo, c.ResultHash, c.VoucherId }, c.RowVersion);
            await db.SaveChangesAsync();
            return c;
        });
    }

    private async Task ConvertAsync(SessionContext ctx, RegimeChange c, Company company, string? fingerprint)
    {
        ctx.Require(Permissions.CatalogManage);
        var input = JsonSerializer.Deserialize<RegimeChangeInput>(c.InputJson, Json)!;
        var plan = await PlanAsync(ctx, input);
        var sim = plan.Simulation;
        if (string.IsNullOrWhiteSpace(fingerprint)) throw new DomainException(ErrorCodes.ValidationFailed, "Chạy mô phỏng và xem kết quả trước khi áp dụng.");
        if (fingerprint != sim.Fingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số dư, tài khoản hoặc hồ sơ đã khác kết quả mô phỏng đang xem. Mô phỏng lại rồi mới áp dụng.");
        if (!sim.CanApply) throw new DomainException(ErrorCodes.ValidationFailed, "Chưa đủ điều kiện chuyển: " + string.Join(" ", sim.Blocking.Concat(sim.Pending).Take(10)));

        // 1. Chế độ của từng năm: các năm trước giữ chế độ cũ, năm chuyển trở đi theo chế độ mới.
        foreach (var y in await db.FiscalYears.Where(f => f.CompanyId == ctx.CompanyId).ToListAsync())
            if (y.StartDate >= c.EffectiveDate) y.RegimeVersionId = c.ToVersionId; else y.RegimeVersionId ??= c.FromVersionId;
        company.RegimeVersionId = c.ToVersionId;
        company.RowVersion++;

        // 2. Đổi số hiệu. Đổi qua mã tạm trước để hoán vị (3385 → 3386 → 344) không vướng ràng buộc duy nhất.
        var accounts = await db.Accounts.Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Id);
        var last = c.EffectiveDate.AddDays(-1);
        void Remember(Account a) => db.AccountCodeHistories.Add(new AccountCodeHistory { Id = Ids.New(), CompanyId = ctx.CompanyId, ChangeId = c.Id, AccountId = a.Id, Code = a.Code, Name = a.Name, ParentId = a.ParentId, ValidTo = last });
        foreach (var (accId, _) in plan.Recode) { Remember(accounts[accId]); accounts[accId].Code = "~" + accId.ToString("N")[..20]; accounts[accId].ParentId = null; accounts[accId].RowVersion++; }
        foreach (var (accId, name) in plan.Rename) { if (!plan.Recode.ContainsKey(accId)) Remember(accounts[accId]); accounts[accId].Name = name; accounts[accId].RowVersion++; }
        foreach (var accId in plan.Retire) { accounts[accId].IsActive = false; accounts[accId].RowVersion++; }
        await db.SaveChangesAsync();
        foreach (var (accId, code) in plan.Recode) accounts[accId].Code = code;
        await db.SaveChangesAsync();

        // 3. Mở tài khoản mới, rồi nối cấp trên cho tài khoản đã đổi số hiệu.
        var created = await import.ImportAccountsAsync(ctx, plan.NewAccounts, commit: true);
        if (created.Issues.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, "Hệ thống tài khoản mới có lỗi: " + string.Join("; ", created.Issues.Take(5).Select(i => $"dòng {i.Line} {i.Field}: {i.Message}")));
        var byCode = await db.Accounts.Where(a => a.CompanyId == ctx.CompanyId).ToDictionaryAsync(a => a.Code, StringComparer.Ordinal);
        foreach (var (accId, code) in plan.Recode) accounts[accId].ParentId = Ancestors(code).Where(byCode.ContainsKey).Select(p => byCode[p]).FirstOrDefault(p => !p.IsPostable)?.Id;
        // Quy tắc kết chuyển đọc theo số hiệu nên hết hiệu lực cùng năm cũ; bộ mới soạn theo chế độ mới.
        foreach (var set in await db.ClosingRuleSets.Where(r => r.CompanyId == ctx.CompanyId && r.Status == RuleStatus.Active && r.EffectiveFrom < c.EffectiveDate && (r.EffectiveTo == null || r.EffectiveTo >= c.EffectiveDate)).ToListAsync()) set.EffectiveTo = last;
        await db.SaveChangesAsync();

        // 4. Bút toán tách số dư, nếu có.
        if (plan.Splits.Count > 0)
        {
            var lines = new List<VoucherLineInput>();
            foreach (var s in plan.Splits)
            {
                var (d, o) = s.Amount > 0 ? (Side.Debit, Side.Credit) : (Side.Credit, Side.Debit);
                var text = $"Tách số dư khi chuyển chế độ: {s.TargetCode}";
                lines.Add(new VoucherLineInput(byCode[s.TargetCode].Id, d, Math.Abs(s.Amount), s.PartnerId, Description: text));
                lines.Add(new VoucherLineInput(s.AccountId, o, Math.Abs(s.Amount), s.PartnerId, Description: text));
            }
            c.VoucherId = (await engine.PostSystemVoucherAsync(ctx, new VoucherInput(VoucherTypes.RegimeConversion, c.EffectiveDate, c.EffectiveDate,
                $"Tách số dư khi chuyển chế độ kế toán {sim.FromRegime} sang {sim.ToRegime}", lines, SourceSystem: Source, SourceId: c.Id.ToString()))).Id;
        }

        // 5. Kiểm lại trên sổ: số dư từng tài khoản sau khi chuyển đúng bảng mô phỏng.
        var after = (await db.JournalLines.Where(l => l.CompanyId == ctx.CompanyId && l.PostingDate <= c.EffectiveDate).GroupBy(l => new { l.AccountId, l.Side }).Select(g => new { g.Key.AccountId, g.Key.Side, Total = g.Sum(x => x.Amount) }).ToListAsync())
            .GroupBy(x => x.AccountId).ToDictionary(g => g.Key, g => g.Sum(x => (int)x.Side * x.Total));
        foreach (var g in sim.Rows.GroupBy(r => r.TargetCode))
            if (after.GetValueOrDefault(byCode[g.Key].Id) != g.Sum(r => r.TargetBalance)) throw new DomainException(ErrorCodes.IntegrityViolation, $"Số dư {g.Key} sau khi chuyển không khớp mô phỏng; đã hủy toàn bộ thao tác.");
        c.ResultJson = JsonSerializer.Serialize(sim, Json);
        c.ResultHash = Hash(c.ResultJson);
    }

    /// <summary>Các phiên bản chế độ đã khai báo và chế độ của từng năm tài chính, để chọn khi lập hồ sơ.</summary>
    public async Task<RegimeOptions> OptionsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var versions = await (from v in db.AccountingRegimeVersions join r in db.AccountingRegimes on v.RegimeId equals r.Id orderby r.Code, v.EffectiveFrom
                              select new RegimeVersionOption(v.Id, r.Code, r.Name, v.VersionCode, v.EffectiveFrom, v.EffectiveTo, v.VerificationStatus == VerificationStatus.Verified)).AsNoTracking().ToListAsync();
        var years = new List<RegimeYearOption>();
        foreach (var y in await db.FiscalYears.AsNoTracking().Where(y => y.CompanyId == ctx.CompanyId).OrderByDescending(y => y.StartDate).Select(y => new { y.Id, y.Code, y.StartDate, y.EndDate }).ToListAsync())
        {
            var regime = await RegimeResolver.AtAsync(db, ctx.CompanyId, y.StartDate);
            years.Add(new RegimeYearOption(y.Id, y.Code, y.StartDate, y.EndDate, regime.VersionId, regime.Code));
        }
        return new RegimeOptions(versions, years);
    }

    public async Task<IReadOnlyList<RegimeChangeInfo>> ListAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ReportView);
        var codes = await (from v in db.AccountingRegimeVersions join r in db.AccountingRegimes on v.RegimeId equals r.Id select new { v.Id, r.Code, v.VersionCode }).AsNoTracking().ToDictionaryAsync(x => x.Id, x => $"{x.Code} ({x.VersionCode})");
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName);
        var rows = await (from c in db.RegimeChanges join y in db.FiscalYears on c.FiscalYearId equals y.Id join v in db.Vouchers on c.VoucherId equals (Guid?)v.Id into vs from v in vs.DefaultIfEmpty()
                          where c.CompanyId == ctx.CompanyId orderby c.EffectiveDate descending, c.CreatedAt descending select new { c, Year = y.Code, Number = v == null ? null : v.Number }).AsNoTracking().ToListAsync();
        return rows.Select(x => new RegimeChangeInfo(x.c.Id, x.c.Kind.ToString(), x.c.Status.ToString(), codes[x.c.FromVersionId], codes[x.c.ToVersionId], x.Year, x.c.EffectiveDate, x.c.Basis, x.c.NoticeNo, x.c.NoticeDate, x.c.Explanation, x.Number,
            users.GetValueOrDefault(x.c.CreatedBy, ""), x.c.CreatedAt, x.c.AppliedBy is { } by ? users.GetValueOrDefault(by) : null, x.c.AppliedAt, x.c.CancelReason, x.c.RowVersion)).ToList();
    }

    /// <summary>Nội dung hồ sơ và bảng chuyển đổi: đã áp dụng thì trả bảng đã lưu (kèm kiểm tra mã băm), còn nháp thì mô phỏng theo số hiện tại.</summary>
    public async Task<(RegimeChangeInput Input, RegimeSimulation? Result, bool HashValid)> GetAsync(SessionContext ctx, Guid id)
    {
        ctx.Require(Permissions.ReportView);
        var c = await db.RegimeChanges.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Hồ sơ không tồn tại.");
        var input = JsonSerializer.Deserialize<RegimeChangeInput>(c.InputJson, Json)!;
        if (c.ResultJson is { } saved) return (input, JsonSerializer.Deserialize<RegimeSimulation>(saved, Json), Hash(saved) == c.ResultHash);
        return (input, c.Kind == RegimeChangeKind.Conversion && c.Status == RegimeChangeStatus.Draft ? (await PlanAsync(ctx, input)).Simulation : null, true);
    }

    // ---------------- Kế hoạch chuyển ----------------

    private sealed record Balance(Guid AccountId, Guid? PartnerId, string? Currency, decimal Amount, decimal Foreign);
    private sealed record Split(Guid AccountId, string TargetCode, Guid? PartnerId, decimal Amount);
    private sealed record Plan(RegimeSimulation Simulation, IReadOnlyDictionary<Guid, string> Recode, IReadOnlyDictionary<Guid, string> Rename, IReadOnlyList<Guid> Retire, IReadOnlyList<AccountImportRow> NewAccounts, IReadOnlyList<Split> Splits);

    private async Task<Plan> PlanAsync(SessionContext ctx, RegimeChangeInput input)
    {
        if (input.Kind != RegimeChangeKind.Conversion) throw new DomainException(ErrorCodes.ValidationFailed, "Chỉ mô phỏng hồ sơ chuyển chế độ.");
        var (from, to, year) = await ScopeAsync(ctx, input.ToVersionId, input.FiscalYearId);
        var start = year.StartDate;
        var blocking = new List<string>(); var pending = new List<string>(); var warnings = new List<string>();
        await CheckConditionsAsync(ctx, from, to, start, blocking, warnings);

        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToListAsync();
        var byCode = accounts.ToDictionary(a => a.Code, StringComparer.Ordinal);
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).Select(p => new { p.Id, p.Code }).ToListAsync();
        var partnerCode = partners.ToDictionary(p => p.Id, p => p.Code); var partnerId = partners.ToDictionary(p => p.Code, p => p.Id, StringComparer.Ordinal);
        var chart = input.Chart.Where(r => !string.IsNullOrWhiteSpace(r.Code)).GroupBy(r => r.Code!.Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        if (chart.Count == 0) blocking.Add("Chưa có hệ thống tài khoản của chế độ mới.");
        var balances = await BalancesAsync(ctx.CompanyId, start);
        var used = (await db.JournalLines.Where(l => l.CompanyId == ctx.CompanyId).Select(l => l.AccountId).Distinct().ToListAsync()).ToHashSet();

        // Ánh xạ từng tài khoản chi tiết.
        foreach (var dup in input.Map.GroupBy(m => Norm(m.SourceCode)).Where(g => g.Count() > 1)) pending.Add($"TK {dup.Key} khai hai lần trong bảng ánh xạ.");
        var map = input.Map.GroupBy(m => Norm(m.SourceCode)).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var unknown in map.Keys.Where(k => !byCode.TryGetValue(k, out var a) || !a.IsPostable)) pending.Add($"TK nguồn {unknown} không phải tài khoản chi tiết của công ty.");
        var recode = new Dictionary<Guid, string>(); var retire = new List<Guid>(); var final = new Dictionary<Guid, string>();
        foreach (var a in accounts) final[a.Id] = a.Code;
        foreach (var a in accounts.Where(a => a.IsPostable).OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            if (!map.TryGetValue(a.Code, out var m)) { pending.Add($"TK {a.Code} {a.Name}: chưa phân loại sang chế độ mới."); continue; }
            var balance = balances.Where(b => b.AccountId == a.Id).ToList();
            if (string.IsNullOrWhiteSpace(m.TargetCode))
            {
                if (balance.Any(b => b.Amount != 0 || b.Foreign != 0)) pending.Add($"TK {a.Code} {a.Name} còn số dư nên phải chọn TK đích.");
                else retire.Add(a.Id);
                continue;
            }
            var target = Norm(m.TargetCode);
            if (!SetupService.IsValidCode(target)) { pending.Add($"TK {a.Code}: mã đích '{target}' không hợp lệ."); continue; }
            if (chart.TryGetValue(target, out var row) && !Yes(row.IsPostable)) { pending.Add($"TK {a.Code} {a.Name}: {target} là TK tổng hợp ở chế độ mới, chọn TK chi tiết."); continue; }
            if (row is null && !Ancestors(target).Any(chart.ContainsKey)) { pending.Add($"TK {a.Code} {a.Name}: {target} không có trong hệ thống tài khoản mới."); continue; }
            if (target == a.Code) continue;
            recode[a.Id] = target; final[a.Id] = target;
        }
        // Tài khoản ngừng dùng mà chế độ mới dùng lại số hiệu đó cho nội dung khác: thêm hậu tố để nhường số hiệu.
        foreach (var a in accounts.Where(a => retire.Contains(a.Id) && (chart.ContainsKey(a.Code) || recode.ContainsValue(a.Code)))) { recode[a.Id] = final[a.Id] = $"{a.Code}.CU"; }
        foreach (var clash in final.GroupBy(x => x.Value, StringComparer.Ordinal).Where(g => g.Count() > 1))
            pending.Add($"Số hiệu {clash.Key} nhận nhiều tài khoản ({string.Join(", ", clash.Select(x => accounts.First(a => a.Id == x.Key).Code).Order())}): mở TK chi tiết riêng cho từng tài khoản.");
        var finalCodes = final.Values.ToHashSet(StringComparer.Ordinal);
        var postable = accounts.Where(a => a.IsPostable).Select(a => final[a.Id]).ToHashSet(StringComparer.Ordinal);

        // Tài khoản mới cần mở: bỏ những dòng nằm dưới một tài khoản chi tiết công ty đang dùng.
        var skipped = new List<string>(); var fresh = new List<AccountImportRow>();
        var parents = finalCodes.SelectMany(Ancestors).ToHashSet(StringComparer.Ordinal);
        foreach (var (code, row) in chart.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (finalCodes.Contains(code)) continue;
            if (Ancestors(code).Any(postable.Contains)) { skipped.Add(code); continue; }
            // Công ty có TK chi tiết dưới số hiệu này: mở thành TK tổng hợp.
            fresh.Add(parents.Contains(code) && Yes(row.IsPostable) ? row with { IsPostable = "Không", RequiresPartner = null, OpenItem = null, CashKind = null, NegativePolicy = null } : row);
        }
        if (skipped.Count > 0) warnings.Add($"Không mở {skipped.Count} TK cấp dưới của TK chi tiết đang dùng: {string.Join(", ", skipped.Take(15))}{(skipped.Count > 15 ? "…" : "")}.");
        var freshPostable = fresh.Where(r => Yes(r.IsPostable)).ToDictionary(r => Norm(r.Code), r => r, StringComparer.Ordinal);

        // Tên theo chế độ mới: chỉ đổi tên đang đúng nguyên văn hệ thống tài khoản cũ, không đè tên công ty tự đặt.
        var official = BundledChart(from.Code).ToDictionary(r => r.Code!, r => r.Name!.Trim(), StringComparer.Ordinal);
        var rename = new Dictionary<Guid, string>();
        foreach (var a in accounts)
            if (!final[a.Id].EndsWith(".CU", StringComparison.Ordinal) && chart.GetValueOrDefault(final[a.Id])?.Name?.Trim() is { Length: > 0 } name && name != a.Name && official.GetValueOrDefault(a.Code) == a.Name.Trim()) rename[a.Id] = name;

        // Tách số dư 1–n.
        var splits = new List<Split>();
        foreach (var a in accounts.Where(a => map.GetValueOrDefault(a.Code)?.Splits is { Count: > 0 }).OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            if (a.OpenItemNature != OpenItemNature.None) { blocking.Add($"TK {a.Code} theo dõi công nợ từng chứng từ nên không tách số dư bằng một bút toán; đổi số hiệu nguyên tài khoản rồi chuyển từng khoản sau."); continue; }
            var own = balances.Where(b => b.AccountId == a.Id).ToList();
            if (own.Any(b => b.Foreign != 0)) { blocking.Add($"TK {a.Code} có số dư ngoại tệ nên không tách bằng số tiền Việt Nam; đổi số hiệu nguyên tài khoản."); continue; }
            foreach (var s in map[a.Code].Splits!)
            {
                var code = Norm(s.TargetCode); Guid? partner = null;
                if (!string.IsNullOrWhiteSpace(s.PartnerCode)) { if (partnerId.TryGetValue(s.PartnerCode.Trim(), out var pid)) partner = pid; else { pending.Add($"TK {a.Code}: đối tượng {s.PartnerCode} không tồn tại."); continue; } }
                if (s.Amount == 0) { pending.Add($"TK {a.Code} tách sang {code}: chưa có số tiền."); continue; }
                if (!freshPostable.ContainsKey(code) && !postable.Contains(code)) { pending.Add($"TK {a.Code}: TK tách {code} không phải TK chi tiết ở chế độ mới."); continue; }
                if (code == final[a.Id]) { pending.Add($"TK {a.Code}: TK tách trùng TK đích chính."); continue; }
                splits.Add(new Split(a.Id, code, partner, s.Amount));
            }
            foreach (var g in splits.Where(s => s.AccountId == a.Id).GroupBy(s => s.PartnerId))
            {
                var have = own.Where(b => b.PartnerId == g.Key).Sum(b => b.Amount); var moved = g.Sum(s => s.Amount);
                if (have == 0 || Math.Sign(have) != Math.Sign(moved) || Math.Abs(moved) > Math.Abs(have) || g.Any(s => Math.Sign(s.Amount) != Math.Sign(have)))
                    pending.Add($"TK {a.Code}: số tách {moved.Vn()} không nằm trong số dư {have.Vn()}{(g.Key is { } k ? $" của {partnerCode[k]}" : "")} (Nợ dương, Có âm).");
            }
        }

        // Bảng chuyển đổi số dư.
        string NameOf(string code) => chart.GetValueOrDefault(code)?.Name ?? accounts.FirstOrDefault(a => final[a.Id] == code)?.Name ?? "";
        var acc = accounts.ToDictionary(a => a.Id);
        var rows = new List<RegimeBalanceRow>();
        foreach (var b in balances.Where(b => b.Amount != 0 || b.Foreign != 0).OrderBy(b => acc[b.AccountId].Code, StringComparer.Ordinal).ThenBy(b => b.PartnerId is { } p ? partnerCode.GetValueOrDefault(p) : null, StringComparer.Ordinal).ThenBy(b => b.Currency, StringComparer.Ordinal))
        {
            var a = acc[b.AccountId]; var partner = b.PartnerId is { } p ? partnerCode.GetValueOrDefault(p) : null;
            var parts = splits.Where(s => s.AccountId == a.Id && s.PartnerId == b.PartnerId).ToList();
            rows.Add(new RegimeBalanceRow(a.Code, a.Name, partner, b.Currency, b.Foreign, b.Amount, final[a.Id], NameOf(final[a.Id]), b.Amount - parts.Sum(s => s.Amount)));
            rows.AddRange(parts.Select(s => new RegimeBalanceRow(a.Code, a.Name, partner, null, 0, 0, s.TargetCode, NameOf(s.TargetCode), s.Amount)));
        }
        foreach (var g in balances.Where(b => b.Amount != 0 && acc[b.AccountId].Code[0] is >= '5' and <= '9').GroupBy(b => acc[b.AccountId]))
            blocking.Add($"TK {g.Key.Code} còn số dư {g.Sum(b => b.Amount).Vn()}: kết chuyển hết năm cũ trước khi chuyển chế độ.");
        var (debit, credit) = (rows.Where(r => r.Balance > 0).Sum(r => r.Balance), -rows.Where(r => r.Balance < 0).Sum(r => r.Balance));
        var (newDebit, newCredit) = (rows.Where(r => r.TargetBalance > 0).Sum(r => r.TargetBalance), -rows.Where(r => r.TargetBalance < 0).Sum(r => r.TargetBalance));
        if (debit != credit) blocking.Add($"Số dư nguồn không cân: Nợ {debit.Vn()}, Có {credit.Vn()}.");
        if (newDebit != newCredit) blocking.Add($"Số dư sau khi chuyển không cân: Nợ {newDebit.Vn()}, Có {newCredit.Vn()}.");

        var retiredUsed = accounts.Where(a => retire.Contains(a.Id) && used.Contains(a.Id)).Select(a => a.Code).ToList();
        if (retiredUsed.Count > 0) warnings.Add($"TK ngừng dùng từ {start.Vn()}: {string.Join(", ", retiredUsed)}.");
        warnings.Add("Mẫu báo cáo, bộ quy tắc kết chuyển và vai trò tài khoản của chế độ mới cần kế toán trưởng kiểm tra lại sau khi chuyển.");

        var sim = new RegimeSimulation(from.Code, to.Code, start, rows, blocking.Distinct().ToList(), pending.Distinct().ToList(), warnings, recode.Count, fresh.Count, debit, credit, newDebit, newCredit, "");
        var print = Hash(JsonSerializer.Serialize(new { sim, recode = recode.Select(r => $"{acc[r.Key].Code}>{r.Value}").Order(StringComparer.Ordinal), names = rename.Select(r => $"{acc[r.Key].Code}>{r.Value}").Order(StringComparer.Ordinal), fresh, retire = retire.Select(r => acc[r].Code).Order(StringComparer.Ordinal) }, Json));
        return new Plan(sim with { Fingerprint = print }, recode, rename, retire, fresh, splits);
    }

    private async Task CheckConditionsAsync(SessionContext ctx, RegimeInfo from, RegimeInfo to, DateOnly start, List<string> blocking, List<string> warnings)
    {
        if (from.VersionId == to.VersionId) blocking.Add("Chế độ đích trùng chế độ đang áp dụng.");
        var version = await db.AccountingRegimeVersions.AsNoTracking().FirstAsync(v => v.Id == to.VersionId);
        if (start < version.EffectiveFrom || (version.EffectiveTo is { } end && start > end)) blocking.Add($"Chế độ {to.Code} áp dụng cho năm tài chính bắt đầu từ {version.EffectiveFrom.Vn()}; năm chọn bắt đầu {start.Vn()}.");
        if (version.VerificationStatus != VerificationStatus.Verified) warnings.Add($"Phiên bản chế độ {to.Code} {to.VersionCode} chưa được xác minh; môi trường chính thức không cho ghi sổ tới khi xác minh.");
        if (await db.AccountingPeriods.AnyAsync(p => p.CompanyId == ctx.CompanyId && p.EndDate < start && p.Status != PeriodStatus.Locked)) blocking.Add($"Còn kỳ trước {start.Vn()} chưa khóa sổ: số dư nguồn có thể còn đổi.");
        var later = await db.JournalEntries.CountAsync(e => e.CompanyId == ctx.CompanyId && e.PostingDate >= start);
        if (later > 0) blocking.Add($"Đã có {later} bút toán từ {start.Vn()}. Chỉ chuyển chế độ trước khi phát sinh bút toán của năm mới.");
        if (await db.RegimeChanges.AnyAsync(c => c.CompanyId == ctx.CompanyId && c.Kind == RegimeChangeKind.Conversion && c.Status == RegimeChangeStatus.Applied && c.EffectiveDate >= start)) blocking.Add("Đã có lần chuyển chế độ từ ngày này trở đi.");
    }

    private async Task<List<Balance>> BalancesAsync(Guid companyId, DateOnly start)
    {
        var sums = await db.JournalLines.Where(l => l.CompanyId == companyId && l.PostingDate < start).GroupBy(l => new { l.AccountId, l.PartnerId, l.ForeignCurrency, l.Side })
            .Select(g => new { g.Key.AccountId, g.Key.PartnerId, g.Key.ForeignCurrency, g.Key.Side, Total = g.Sum(x => x.Amount) }).AsNoTracking().ToListAsync();
        var foreign = await db.JournalLines.Where(l => l.CompanyId == companyId && l.PostingDate < start && l.ForeignCurrency != null).Select(l => new { l.AccountId, l.PartnerId, l.ForeignCurrency, l.Side, l.ForeignAmount }).AsNoTracking().ToListAsync();
        return sums.GroupBy(x => (x.AccountId, x.PartnerId, x.ForeignCurrency)).Select(g => new Balance(g.Key.AccountId, g.Key.PartnerId, g.Key.ForeignCurrency, g.Sum(x => (int)x.Side * x.Total),
            foreign.Where(f => f.AccountId == g.Key.AccountId && f.PartnerId == g.Key.PartnerId && f.ForeignCurrency == g.Key.ForeignCurrency).Sum(f => (int)f.Side * (f.ForeignAmount ?? 0)))).ToList();
    }

    private async Task<(RegimeInfo From, RegimeInfo To, FiscalYear Year)> ScopeAsync(SessionContext ctx, Guid toVersionId, Guid fiscalYearId)
    {
        var year = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fiscalYearId && f.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.FiscalYearNotFound, "Năm tài chính không tồn tại trong công ty.");
        var to = await (from v in db.AccountingRegimeVersions join r in db.AccountingRegimes on v.RegimeId equals r.Id where v.Id == toVersionId select new RegimeInfo(v.Id, r.Code, r.Name, v.VersionCode, v.VerificationStatus, null)).AsNoTracking().FirstOrDefaultAsync()
                 ?? throw new DomainException(ErrorCodes.NotFound, "Phiên bản chế độ kế toán không tồn tại.");
        return (await RegimeResolver.AtAsync(db, ctx.CompanyId, year.StartDate), to, year);
    }

    private async Task<RegimeChange> LoadAsync(SessionContext ctx, Guid id) => await db.RegimeChanges.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == ctx.CompanyId) ?? throw new DomainException(ErrorCodes.NotFound, "Hồ sơ không tồn tại.");

    private static void CheckVersion(RegimeChange c, long? rowVersion)
    {
        if (rowVersion != c.RowVersion) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Hồ sơ đã thay đổi; tải lại rồi làm tiếp.");
    }

    private static string Norm(string? code) => code?.Trim().ToUpperInvariant() ?? "";
    private static bool Yes(string? postable) => postable is null || postable.Trim().ToUpperInvariant() is "" or "CÓ" or "CO" or "YES" or "TRUE" or "1" or "X";
    /// <summary>Các phần đầu ngắn hơn của số hiệu, dài trước.</summary>
    private static IEnumerable<string> Ancestors(string code) { for (var n = code.Length - 1; n >= 3; n--) yield return code[..n]; }
    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
