using System.Security.Cryptography;
using System.Text.Json;
using Hak.Application.Accounting;
using Hak.Application.Audit;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Tax;

/// <summary><c>Kind</c>: Offset là dòng bù trừ hai tài khoản thuế, NonDeductible là dòng chuyển phần thuế đầu vào không được khấu trừ vào chi phí.</summary>
public sealed record VatOffsetLine(Guid AccountId, string AccountCode, Side Side, decimal Amount, string Kind = "Offset");

/// <summary>
/// Phân bổ thuế đầu vào theo doanh thu trong khoảng: tỷ lệ được khấu trừ = doanh thu chịu thuế (gồm 0%) ÷ tổng doanh thu, không tính phí thu hộ. <c>NonDeductible</c> là số ghi lần này = <c>Target</c> − <c>AlreadyBooked</c>, âm khi phân bổ lại cả năm cho thấy đã loại nhiều hơn.
/// </summary>
public sealed record VatApportionmentView(DateOnly From, DateOnly To, bool Annual, decimal TaxableRevenue, decimal ExemptRevenue, decimal TotalRevenue, decimal DeductiblePercent, decimal SharedVat, decimal ExemptVat, decimal Target, decimal AlreadyBooked, decimal NonDeductible, string Note);
public sealed record VatMarkRow(Guid JournalLineId, Guid? MarkId, string? Kind, string VoucherNumber, Guid VoucherId, DateOnly PostingDate, string AccountCode, string? Partner, string? Description, decimal Amount, string? Note);

/// <summary>
/// Period-end VAT offset preview. Balances are cumulative up to the period end (so input VAT carried forward from earlier
/// periods counts): InputBalance = debit balance of the accounts under role VAT_INPUT, OutputBalance = credit balance of those
/// under VAT_OUTPUT. Offset = min(input, output); NetPayable = output − offset (to pay), CarryForward = input − offset (still deductible).
/// </summary>
public sealed record VatOffsetPreview(Guid PeriodId, DateOnly PeriodStart, DateOnly PeriodEnd, decimal InputBalance, decimal OutputBalance,
    decimal OffsetAmount, decimal NetPayable, decimal CarryForward, IReadOnlyList<VatOffsetLine> Lines, string Note,
    IReadOnlyList<VatOffsetAccount> InputAccounts, IReadOnlyList<VatOffsetAccount> OutputAccounts, VatApportionmentView Apportionment, IReadOnlyList<string> Problems, string Fingerprint);

/// <summary>Tài khoản tham gia khấu trừ (mặc định theo vai trò VAT_INPUT / VAT_OUTPUT, hoặc do người dùng chọn).</summary>
public sealed record VatOffsetAccount(Guid AccountId, string Code, string Name);

/// <summary>
/// Kết chuyển / khấu trừ thuế GTGT cuối kỳ: Nợ thuế GTGT đầu ra / Có thuế GTGT đầu vào được khấu trừ, số tiền = phần nhỏ hơn của hai số dư.
/// Tạo chứng từ NHÁP (người có quyền duyệt và ghi sổ như mọi chứng từ). Mỗi kỳ chỉ một chứng từ khấu trừ còn hiệu lực. Tài khoản lấy theo vai
/// trò VAT_INPUT / VAT_OUTPUT và các tài khoản con của chúng (ví dụ 1331, 1332). Cách hạch toán là mặc định phổ biến; công ty dùng cách khác
/// ([CẦN XÁC MINH căn cứ TT99]) thì tạo chứng từ tay hoặc bộ quy tắc kết chuyển riêng.
/// </summary>
public sealed partial class VatOffsetService(HakDbContext db, AccountingEngine engine, AuditService audit, IClock clock)
{
    public const string SourceSystem = "HAK.VAT.OFFSET";
    public const string InputRole = "VAT_INPUT";
    public const string OutputRole = "VAT_OUTPUT";

    /// <param name="inputAccountIds">Tài khoản thuế đầu vào được khấu trừ do người dùng chọn; null = theo vai trò VAT_INPUT (cùng tài khoản con).</param>
    /// <param name="outputAccountIds">Tài khoản thuế đầu ra do người dùng chọn; null = theo vai trò VAT_OUTPUT (cùng tài khoản con).</param>
    /// <param name="annual">Phân bổ lại thuế đầu vào dùng chung theo doanh thu từ đầu năm tài chính đến hết kỳ; chỉ ghi phần chênh với số đã ghi trong năm.</param>
    public async Task<VatOffsetPreview> PreviewAsync(SessionContext ctx, Guid periodId, IReadOnlyList<Guid>? inputAccountIds = null, IReadOnlyList<Guid>? outputAccountIds = null, bool quarterly = false, bool annual = false)
    {
        ctx.Require(Permissions.ReportView);
        var (period, start, end) = await ResolveAsync(ctx, periodId, quarterly);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId).ToListAsync();
        List<Domain.Catalog.Account> Chosen(IReadOnlyList<Guid> chosen, string what)
        {
            var list = chosen.Distinct().Select(id => accounts.FirstOrDefault(a => a.Id == id)
                ?? throw new DomainException(ErrorCodes.NotFound, $"Tài khoản {what} đã chọn không tồn tại.")).ToList();
            var bad = list.FirstOrDefault(a => !a.IsPostable);
            if (bad is not null) throw new DomainException(ErrorCodes.ValidationFailed, $"Tài khoản {bad.Code} không hạch toán trực tiếp được; chọn tài khoản chi tiết.");
            return list;
        }
        List<Domain.Catalog.Account> FromRole(string role, string label)
        {
            var root = db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId && m.RoleCode == role).Select(m => (Guid?)m.AccountId).FirstOrDefault();
            return root is { } r ? Subtree(accounts, r)
                : throw new DomainException(ErrorCodes.RuleMissing, $"Chưa gán vai trò tài khoản {role} ({label}) ở Thiết lập; hoặc chọn tài khoản khấu trừ trực tiếp.");
        }
        var inputAccounts = inputAccountIds is { Count: > 0 } ? Chosen(inputAccountIds, "thuế đầu vào") : FromRole(InputRole, "thuế GTGT được khấu trừ");
        var outputAccounts = outputAccountIds is { Count: > 0 } ? Chosen(outputAccountIds, "thuế đầu ra") : FromRole(OutputRole, "thuế GTGT đầu ra");
        if (inputAccounts.Select(a => a.Id).Intersect(outputAccounts.Select(a => a.Id)).Any())
            throw new DomainException(ErrorCodes.ValidationFailed, "Một tài khoản không thể vừa là thuế đầu vào vừa là thuế đầu ra.");
        var ids = inputAccounts.Concat(outputAccounts).Select(a => a.Id).ToList();
        var sums = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == ctx.CompanyId && ids.Contains(l.AccountId) && l.PostingDate <= end)
            .GroupBy(l => new { l.AccountId, l.Side }).Select(g => new { g.Key.AccountId, g.Key.Side, T = g.Sum(x => x.Amount) }).ToListAsync();
        decimal Net(Guid accountId, Side positive)
            => sums.Where(s => s.AccountId == accountId && s.Side == positive).Sum(s => s.T) - sums.Where(s => s.AccountId == accountId && s.Side != positive).Sum(s => s.T);

        var inputs = inputAccounts.Select(a => (Account: a, Balance: Net(a.Id, Side.Debit))).Where(x => x.Balance > 0).ToList();
        var outputs = outputAccounts.Select(a => (Account: a, Balance: Net(a.Id, Side.Credit))).Where(x => x.Balance > 0).ToList();
        var input = inputs.Sum(x => x.Balance);
        var output = outputs.Sum(x => x.Balance);

        // Phần không được khấu trừ ra khỏi tài khoản thuế đầu vào trước, phần còn lại mới bù trừ với thuế đầu ra.
        var lines = new List<VatOffsetLine>();
        var problems = new List<string>();
        var apportionment = await ApportionAsync(ctx.CompanyId, start, end, annual, inputAccounts.Select(a => a.Id).ToList(), problems);
        if (apportionment.NonDeductible != 0) await NonDeductibleLinesAsync(ctx.CompanyId, apportionment.NonDeductible, inputAccounts, outputAccounts, inputs, outputs, lines, problems);
        var (inputLeft, outputOwed) = (inputs.Sum(x => x.Balance), outputs.Sum(x => x.Balance));
        var offset = Math.Min(inputLeft, outputOwed);

        void Allocate(IEnumerable<(Domain.Catalog.Account Account, decimal Balance)> side, Side lineSide)
        {
            var left = offset;
            foreach (var (account, balance) in side.OrderBy(x => x.Account.Code, StringComparer.Ordinal))
            {
                if (left <= 0) break;
                var take = Math.Min(balance, left);
                lines.Add(new VatOffsetLine(account.Id, account.Code, lineSide, take));
                left -= take;
            }
        }
        if (offset > 0) { Allocate(outputs, Side.Debit); Allocate(inputs, Side.Credit); }
        if (lines.Count > 0) await OrderProblemsAsync(ctx.CompanyId, end, lines, problems);
        var seen = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { period.Id, start, end, lines, apportionment })))[..32];
        return new VatOffsetPreview(period.Id, start, end, input, output, offset, outputOwed - offset, inputLeft - offset, lines,
            "Số dư lũy kế đến hết kỳ (gồm thuế đầu vào chuyển từ kỳ trước). Chưa tính điều chỉnh khác và không phải tờ khai chính thức.",
            inputAccounts.OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => new VatOffsetAccount(a.Id, a.Code, a.Name)).ToList(),
            outputAccounts.OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => new VatOffsetAccount(a.Id, a.Code, a.Name)).ToList(), apportionment, problems, seen);
    }

    public async Task<Voucher> GenerateAsync(SessionContext ctx, Guid periodId, IReadOnlyList<Guid>? inputAccountIds = null, IReadOnlyList<Guid>? outputAccountIds = null, bool quarterly = false, bool annual = false, string? expectedFingerprint = null)
    {
        ctx.Require(Permissions.VoucherCreate);
        return await db.InTransactionAsync(async () =>
        {
            var (period, start, end) = await ResolveAsync(ctx, periodId, quarterly);
            var (sourceId, existing) = await SourceKeys.ResolveAsync(db, ctx.CompanyId, SourceSystem, period.Id.ToString());
            if (existing is not null)
                throw new DomainException(ErrorCodes.DuplicateSource,
                    $"Kỳ đã có chứng từ khấu trừ thuế GTGT {existing.Number} ({existing.Status}). Hủy nháp hoặc đảo chứng từ đó trước khi tạo lại.");
            var pending = await db.Vouchers.CountAsync(v => v.CompanyId == ctx.CompanyId && v.PostingDate >= start && v.PostingDate <= end
                                                           && (v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved));
            if (pending > 0)
                throw new DomainException(ErrorCodes.PeriodHasPending, $"Còn {pending} chứng từ đã gửi/đã duyệt chưa ghi sổ trong kỳ; xử lý trước khi khấu trừ thuế.");

            var preview = await PreviewAsync(ctx, periodId, inputAccountIds, outputAccountIds, quarterly, annual);
            if (expectedFingerprint is not null && expectedFingerprint != preview.Fingerprint) throw new DomainException(ErrorCodes.ConcurrencyConflict, "Số thuế khấu trừ hoặc phân bổ đã khác bảng xem trước; xem trước lại rồi mới lập chứng từ.");
            if (preview.Problems.Count > 0) throw new DomainException(ErrorCodes.ValidationFailed, preview.Problems[0]);
            if (preview.Lines.Count == 0)
                throw new DomainException(ErrorCodes.VoucherNoLines, "Không có số thuế GTGT để khấu trừ (thuế đầu vào hoặc đầu ra bằng 0).");
            var description = quarterly ? $"Khấu trừ thuế GTGT quý {(start.Month - 1) / 3 + 1}/{start.Year}" : $"Khấu trừ thuế GTGT kỳ {start:MM/yyyy}";
            var voucher = await engine.CreateDraftAsync(ctx, new VoucherInput(VoucherTypes.General, end, end, description,
                preview.Lines.Select(l => new VoucherLineInput(l.AccountId, l.Side, l.Amount, Description: l.Kind == "Offset" ? description : $"Thuế GTGT đầu vào không được khấu trừ {start.Vn()} đến {end.Vn()}")).ToList(),
                SourceSystem: SourceSystem, SourceId: sourceId, SourceVersion: "1"));
            var a = preview.Apportionment;
            db.VatApportionments.Add(new VatApportionment
            {
                Id = Ids.New(), CompanyId = ctx.CompanyId, VoucherId = voucher.Id, PeriodFrom = a.From, PeriodTo = a.To, Annual = a.Annual, TaxableRevenue = a.TaxableRevenue, TotalRevenue = a.TotalRevenue, SharedVat = a.SharedVat, ExemptVat = a.ExemptVat, NonDeductible = a.NonDeductible,
                CreatedAt = clock.UtcNow, CreatedBy = ctx.UserId,
            });
            await db.SaveChangesAsync();
            return voucher;
        });
    }

    /// <summary>Số khấu trừ tính lũy kế nên phải lập lần lượt: chứng từ khấu trừ khác còn chưa ghi sổ, hoặc kỳ sau đã trừ cả phần này, thì số của kỳ này bị tính hai lần.</summary>
    private async Task OrderProblemsAsync(Guid companyId, DateOnly end, List<VatOffsetLine> lines, List<string> problems)
    {
        var waiting = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == companyId && v.SourceSystem == SourceSystem && v.PostingDate != end && (v.Status == VoucherStatus.Draft || v.Status == VoucherStatus.Submitted || v.Status == VoucherStatus.Approved))
            .OrderBy(v => v.PostingDate).Select(v => new { v.Number, v.PostingDate }).FirstOrDefaultAsync();
        if (waiting is not null) problems.Add($"Chứng từ khấu trừ thuế {waiting.Number} ngày {waiting.PostingDate.Vn()} chưa ghi sổ nên số dưới đây có thể gồm cả phần đó; ghi sổ hoặc hủy nháp đó rồi xem trước lại.");
        var taken = Taken(lines.Select(l => (l.AccountId, l.Side, l.Amount, l.Kind == "Offset")));
        if (await BalanceCover.LatestPostedAsync(db, companyId, [SourceSystem], end) is { } later && await BalanceCover.UncoveredAsync(db, companyId, taken, later.Date, byPartner: false) is not null)
            problems.Add(CountedLater(later.Number, later.Date));
        else if (await BalanceCover.ConsumedAsync(db, companyId, taken, [SourceSystem], end, byPartner: false) is { } used)
            problems.Add(CountedLater(used.Number, used.Date));
    }

    /// <summary>Số thuần chuyển khỏi mỗi tài khoản có dòng khấu trừ, gồm cả phần phân bổ ghi trên cùng chứng từ (phân bổ lại cả năm trả thuế về tài khoản đầu vào rồi mới khấu trừ).</summary>
    private static List<BalanceCover.Taken> Taken(IEnumerable<(Guid AccountId, Side Side, decimal Amount, bool Offset)> lines)
        => lines.GroupBy(l => l.AccountId).Where(g => g.Any(l => l.Offset)).Select(g => new BalanceCover.Taken(g.Key, null, -g.Sum(l => (int)l.Side * l.Amount))).ToList();

    private static string CountedLater(string number, DateOnly date) => $"Chứng từ khấu trừ thuế {number} ngày {date.Vn()} đã gồm số thuế của kỳ này; khấu trừ thêm sẽ tính hai lần. Đảo chứng từ kỳ sau rồi lập lần lượt từ kỳ trước.";

    /// <summary>Kỳ kê khai: tháng = chính kỳ được chọn; quý = quý dương lịch chứa kỳ đó, kết thúc ở kỳ kế toán cuối quý (dùng làm khóa chống tạo trùng).</summary>
    private async Task<(Domain.Organization.AccountingPeriod Period, DateOnly Start, DateOnly End)> ResolveAsync(SessionContext ctx, Guid periodId, bool quarterly)
    {
        var period = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodId && p.CompanyId == ctx.CompanyId)
                     ?? throw new DomainException(ErrorCodes.PeriodNotFound, "Kỳ kế toán không tồn tại.");
        if (!quarterly) return (period, period.StartDate, period.EndDate);
        var firstMonth = (period.StartDate.Month - 1) / 3 * 3 + 1;
        var start = new DateOnly(period.StartDate.Year, firstMonth, 1);
        var end = start.AddMonths(3).AddDays(-1);
        var last = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == ctx.CompanyId && p.StartDate <= end && p.EndDate >= end)
                   ?? throw new DomainException(ErrorCodes.PeriodNotFound, $"Chưa có kỳ kế toán chứa ngày cuối quý {end:dd/MM/yyyy}; mở năm tài chính trước.");
        return (last, start, end);
    }

    internal static List<Domain.Catalog.Account> Subtree(List<Domain.Catalog.Account> all, Guid rootId)
    {
        var result = new List<Domain.Catalog.Account>();
        var queue = new Queue<Guid>([rootId]);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            var account = all.FirstOrDefault(a => a.Id == id);
            if (account is null) continue;
            if (account.IsPostable) result.Add(account);
            foreach (var child in all.Where(a => a.ParentId == id)) queue.Enqueue(child.Id);
        }
        return result;
    }
}
