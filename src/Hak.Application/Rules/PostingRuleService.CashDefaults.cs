using System.Text.Json;
using Hak.Application.Common;
using Hak.Application.Security;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Rules;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Rules;

/// <summary>Một nghiệp vụ thu, chi và định khoản của nó. State: Active đang dùng, Ready bật được ngay, Blocked còn thiếu (<see cref="Problem"/>).</summary>
public sealed record CashRuleRow(string DocumentType, string BusinessEvent, string Label, string Debit, string Credit, string State, string? Problem, DateOnly? EffectiveFrom);

public sealed partial class PostingRuleService
{
    private const string Main = "DOC:MAIN_ACCOUNT", Counter = "LINE:COUNTER_ACCOUNT";
    private sealed record CashRule(string Code, string Type, string Event, string Label, CashKind Kind, RuleLineTemplate Debit, RuleLineTemplate Credit);
    private static RuleLineTemplate Line(string side, string account, bool settle = false, string? constraint = null)
        => new() { Side = side, Account = account, Partner = settle ? "DOC:PARTNER" : null, Settle = settle ? "LINE:SETTLE" : null, Constraint = constraint };

    /// <summary>Các nghiệp vụ thu, chi có định khoản mẫu: sáu nghiệp vụ của màn Thu, chi và sáu nghiệp vụ của màn Tạm ứng. Không ghi số hiệu tài khoản: lấy theo vai trò công ty đã gán và tài khoản người lập chọn.</summary>
    private static readonly IReadOnlyList<CashRule> CashRules =
    [
        new("CR-CUST", VoucherTypes.CashReceipt, "CUSTOMER_RECEIPT", "Phiếu thu, thu tiền khách hàng", CashKind.Cash, Line("D", Main), Line("C", "ROLE:AR_TRADE", settle: true)),
        new("BR-CUST", VoucherTypes.BankReceipt, "CUSTOMER_RECEIPT", "Báo có, khách hàng chuyển khoản", CashKind.Bank, Line("D", Main), Line("C", "ROLE:AR_TRADE", settle: true)),
        new("CP-EXP", VoucherTypes.CashPayment, "EXPENSE", "Phiếu chi, chi phí", CashKind.Cash, Line("D", Counter, constraint: "NOT_CASH_EQUIVALENT"), Line("C", Main)),
        new("CP-SUPP", VoucherTypes.CashPayment, "SUPPLIER_PAYMENT", "Phiếu chi, trả nhà cung cấp", CashKind.Cash, Line("D", "ROLE:AP_TRADE", settle: true), Line("C", Main)),
        new("BP-SUPP", VoucherTypes.BankPayment, "SUPPLIER_PAYMENT", "Báo nợ, trả nhà cung cấp", CashKind.Bank, Line("D", "ROLE:AP_TRADE", settle: true), Line("C", Main)),
        new("BP-XFER", VoucherTypes.BankPayment, "INTERNAL_TRANSFER", "Báo nợ, chuyển tiền nội bộ", CashKind.Bank, Line("D", Counter, constraint: "CASH_EQUIVALENT"), Line("C", Main)),
        // Tạm ứng: chi tạm ứng hoặc chi bổ sung (Nợ TK tạm ứng theo nhân viên, hạn quyết toán) và nhân viên nộp lại tiền (Có TK tạm ứng, bù trừ khoản đã chi).
        new("CP-ADV", VoucherTypes.CashPayment, "ADVANCE_PAYMENT", "Phiếu chi, chi tạm ứng", CashKind.Cash, Advance("D"), Line("C", Main)),
        new("BP-ADV", VoucherTypes.BankPayment, "ADVANCE_PAYMENT", "Báo nợ, chi tạm ứng", CashKind.Bank, Advance("D"), Line("C", Main)),
        new("CR-ADV", VoucherTypes.CashReceipt, "ADVANCE_REFUND", "Phiếu thu, nhân viên nộp lại tạm ứng", CashKind.Cash, Line("D", Main), Line("C", "ROLE:ADVANCE", settle: true)),
        new("BR-ADV", VoucherTypes.BankReceipt, "ADVANCE_REFUND", "Báo có, nhân viên nộp lại tạm ứng", CashKind.Bank, Line("D", Main), Line("C", "ROLE:ADVANCE", settle: true)),
        // Chi bổ sung phần chi vượt tạm ứng: Nợ TK phải trả nhân viên phần chi vượt (vai trò ADVANCE_EXCESS_PAYABLE, thường 3388) theo nhân viên, bù trừ dòng Có của quyết toán.
        new("CP-ADVX", VoucherTypes.CashPayment, "ADVANCE_EXTRA_PAYMENT", "Phiếu chi, chi bổ sung phần chi vượt tạm ứng", CashKind.Cash, Line("D", "ROLE:ADVANCE_EXCESS_PAYABLE", settle: true), Line("C", Main)),
        new("BP-ADVX", VoucherTypes.BankPayment, "ADVANCE_EXTRA_PAYMENT", "Báo nợ, chi bổ sung phần chi vượt tạm ứng", CashKind.Bank, Line("D", "ROLE:ADVANCE_EXCESS_PAYABLE", settle: true), Line("C", Main)),
    ];

    private static RuleLineTemplate Advance(string side) => new() { Side = side, Account = "ROLE:ADVANCE", Partner = "DOC:PARTNER", Settle = "LINE:SETTLE", DueDate = "LINE:DUE_DATE" };

    private static readonly IReadOnlyDictionary<string, string> RoleNames = new Dictionary<string, string>
    {
        ["AR_TRADE"] = "phải thu khách hàng", ["AP_TRADE"] = "phải trả người bán", ["ADVANCE"] = "tạm ứng nhân viên, theo dõi theo đối tượng",
        ["ADVANCE_EXCESS_PAYABLE"] = "phải trả nhân viên phần chi vượt tạm ứng, theo dõi theo đối tượng",
    };

    private static string CashRuleMissing(string documentType, string businessEvent, DateOnly date)
    {
        var label = CashRules.FirstOrDefault(r => r.Type == documentType && r.Event == businessEvent)?.Label ?? $"{documentType}/{businessEvent}";
        return $"Công ty chưa khai định khoản cho nghiệp vụ \"{label}\" ở ngày {date.Vn()}. Vào Thiết lập, tab Hạch toán tự động, mục Phiếu thu, phiếu chi để khai.";
    }

    public async Task<IReadOnlyList<CashRuleRow>> CashDefaultsAsync(SessionContext ctx)
    {
        ctx.RequireAny(Permissions.VoucherView, Permissions.ConfigManage);
        return (await CashPlanAsync(ctx)).Select(x => x.Row).ToList();
    }

    /// <summary>
    /// Khai các nghiệp vụ còn thiếu, hiệu lực từ ngày đầu năm tài chính đầu tiên. Mỗi quy tắc vẫn phải qua bộ thử trên tài khoản của công ty như quy tắc lập tay.
    /// Nghiệp vụ đã có quy tắc đang dùng thì giữ nguyên.
    /// </summary>
    public async Task<IReadOnlyList<CashRuleRow>> EnableCashDefaultsAsync(SessionContext ctx)
    {
        ctx.Require(Permissions.ConfigManage);
        await db.InTransactionAsync(async () =>
        {
            var from = await db.FiscalYears.Where(y => y.CompanyId == ctx.CompanyId).OrderBy(y => y.StartDate).Select(y => (DateOnly?)y.StartDate).FirstOrDefaultAsync()
                       ?? throw new DomainException(ErrorCodes.ValidationFailed, "Chưa có năm tài chính. Tạo năm tài chính trước khi khai định khoản.");
            foreach (var (rule, row, main, other) in (await CashPlanAsync(ctx)).Where(x => x.Row.State == "Ready"))
            {
                string Expected(RuleLineTemplate t) => t.Account == Main ? main!.Code : other!.Code;
                var definition = JsonSerializer.Serialize(new RuleDefinition { Lines = [rule.Debit, rule.Credit] });
                var tests = JsonSerializer.Serialize(new[] { new RuleTestCase
                {
                    Name = rule.Label,
                    Document = new RuleTestDocument { MainAccountCode = main!.Code, Lines = [new RuleTestDocLine { Amount = "1000", CounterAccountCode = rule.Debit.Account == Counter ? other!.Code : null }] },
                    Expected = [new RuleTestExpectedLine { Side = "D", AccountCode = Expected(rule.Debit), Amount = "1000" }, new RuleTestExpectedLine { Side = "C", AccountCode = Expected(rule.Credit), Amount = "1000" }],
                } });
                var draft = await CreateDraftAsync(ctx, rule.Code, rule.Type, rule.Event, 1, from, null, definition, tests, rule.Label);
                var run = await ActivateAsync(ctx, draft.Id);
                if (!run.Passed) throw new DomainException(ErrorCodes.RuleTestFailed, $"{rule.Label}: {run.Cases.First(c => !c.Passed).Detail}");
            }
        });
        return await CashDefaultsAsync(ctx);
    }

    private async Task<List<(CashRule Rule, CashRuleRow Row, Account? Main, Account? Other)>> CashPlanAsync(SessionContext ctx)
    {
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == ctx.CompanyId && a.IsPostable && a.IsActive).OrderBy(a => a.Code).ToListAsync();
        var roles = await db.AccountRoleMappings.AsNoTracking().Where(m => m.CompanyId == ctx.CompanyId).ToDictionaryAsync(m => m.RoleCode, m => m.AccountId);
        var active = await db.PostingRules.AsNoTracking().Where(r => r.CompanyId == ctx.CompanyId && r.Status == RuleStatus.Active).ToListAsync();
        return CashRules.Select(rule =>
        {
            var side = rule.Debit.Account == Main ? rule.Credit : rule.Debit;
            var main = accounts.FirstOrDefault(a => a.CashKind == rule.Kind);
            var role = side.Account.StartsWith("ROLE:", StringComparison.Ordinal) ? side.Account[5..] : null;
            var other = role is not null ? accounts.FirstOrDefault(a => roles.TryGetValue(role, out var id) && a.Id == id)
                : side.Constraint == "CASH_EQUIVALENT" ? accounts.FirstOrDefault(a => a.CashKind != CashKind.None && a.Id != main?.Id)
                : accounts.FirstOrDefault(a => a.CashKind == CashKind.None);
            var mainText = rule.Kind == CashKind.Cash ? "Quỹ chọn trên phiếu" : "Tài khoản ngân hàng chọn trên phiếu";
            var otherText = role is null ? "Tài khoản đối ứng chọn ở từng dòng" : other is null ? "(chưa gán)" : $"{other.Code} – {other.Name}";
            var used = active.Where(r => r.DocumentType == rule.Type && r.BusinessEvent == rule.Event).OrderBy(r => r.EffectiveFrom).FirstOrDefault();
            var problem = used is not null ? null
                : main is null ? $"Chưa có tài khoản nào khai loại tiền là {(rule.Kind == CashKind.Cash ? "tiền mặt" : "ngân hàng")} ở Hệ thống tài khoản."
                : other is not null ? null
                : role is not null ? $"Chưa gán vai trò tài khoản {role} ({RoleNames.GetValueOrDefault(role, role)})."
                : "Chưa có tài khoản tiền thứ hai để chuyển đến.";
            var row = new CashRuleRow(rule.Type, rule.Event, rule.Label, rule.Debit.Account == Main ? mainText : otherText, rule.Credit.Account == Main ? mainText : otherText,
                used is not null ? "Active" : problem is null ? "Ready" : "Blocked", problem, used?.EffectiveFrom);
            return (rule, row, main, other);
        }).ToList();
    }
}
