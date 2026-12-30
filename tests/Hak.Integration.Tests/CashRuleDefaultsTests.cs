using Hak.Application.Rules;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Khai định khoản phiếu thu, chi, báo nợ, báo có từ màn Hạch toán tự động: công ty mới không có quy tắc nào thì không lập được phiếu.</summary>
public class CashRuleDefaultsTests
{
    private static readonly DateOnly Mar10 = new(2026, 3, 10);
    private static async Task<DomainException> Fails(Func<Task> act) => await Assert.ThrowsAsync<DomainException>(act);

    [Fact]
    public async Task EnablesEveryCashDocument_AndBooksTheRightSides()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await s.Rules.SetRoleMappingAsync(h.Admin, "AR_TRADE", "AR");
        await s.Rules.SetRoleMappingAsync(h.Admin, "AP_TRADE", "AP");
        h.Acc["ADV"] = (await s.Setup.CreateAccountAsync(h.Admin, "ADV", "Tạm ứng (thử)", null, true, true, BalanceDisplay.GrossByPartner, OpenItemNature.Receivable)).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "ADVANCE", "ADV");
        h.Acc["ADVX"] = (await s.Setup.CreateAccountAsync(h.Admin, "ADVX", "Phải trả nhân viên chi vượt tạm ứng (thử)", null, true, true, BalanceDisplay.GrossByPartner, OpenItemNature.Payable)).Id;
        await s.Rules.SetRoleMappingAsync(h.Admin, "ADVANCE_EXCESS_PAYABLE", "ADVX");
        Assert.All(await s.Rules.CashDefaultsAsync(h.Preparer), r => Assert.Equal("Ready", r.State));
        Assert.Contains("Thiết lập", (await Fails(() => s.Rules.ResolveAsync(h.CompanyId, VoucherTypes.CashReceipt, "CUSTOMER_RECEIPT", Mar10))).Message);

        var rows = await s.Rules.EnableCashDefaultsAsync(h.Admin);
        Assert.Equal(12, rows.Count);
        Assert.All(rows, r => Assert.Equal("Active", r.State));

        async Task<string> Book(string type, string ev, string main, string? partner, string? counter)
        {
            var v = await s.Documents.CreateAsync(h.Preparer, new BusinessDocument(type, ev, Mar10, Mar10, "Thử", partner is null ? null : h.Partner[partner], h.Acc[main],
                [new BusinessDocumentLine(1_500_000m, counter is null ? null : h.Acc[counter])]));
            var codes = h.Acc.ToDictionary(x => x.Value, x => x.Key);
            return string.Join(" ", v.Lines.OrderByDescending(l => l.Side == Side.Debit).Select(l => $"{l.Side}:{codes[l.AccountId]}{(l.PartnerId is null ? "" : "*")}"));
        }
        Assert.Equal("Debit:CASH Credit:AR*", await Book(VoucherTypes.CashReceipt, "CUSTOMER_RECEIPT", "CASH", "KH01", null));
        Assert.Equal("Debit:BANK Credit:AR*", await Book(VoucherTypes.BankReceipt, "CUSTOMER_RECEIPT", "BANK", "KH01", null));
        Assert.Equal("Debit:EXP Credit:CASH", await Book(VoucherTypes.CashPayment, "EXPENSE", "CASH", null, "EXP"));
        Assert.Equal("Debit:AP* Credit:CASH", await Book(VoucherTypes.CashPayment, "SUPPLIER_PAYMENT", "CASH", "NCC01", null));
        Assert.Equal("Debit:AP* Credit:BANK", await Book(VoucherTypes.BankPayment, "SUPPLIER_PAYMENT", "BANK", "NCC01", null));
        Assert.Equal("Debit:BANK2 Credit:BANK", await Book(VoucherTypes.BankPayment, "INTERNAL_TRANSFER", "BANK", null, "BANK2"));
        // Chi bổ sung phần chi vượt tạm ứng: Nợ TK phải trả nhân viên phần chi vượt theo nhân viên, không Nợ TK tạm ứng.
        Assert.Equal("Debit:ADVX* Credit:CASH", await Book(VoucherTypes.CashPayment, "ADVANCE_EXTRA_PAYMENT", "CASH", "KH01", null));
        Assert.Equal("Debit:ADVX* Credit:BANK", await Book(VoucherTypes.BankPayment, "ADVANCE_EXTRA_PAYMENT", "BANK", "KH01", null));

        await s.Rules.EnableCashDefaultsAsync(h.Admin);   // bấm lần hai không tạo thêm
        Assert.Equal(12, await s.Db.PostingRules.CountAsync(r => r.CompanyId == h.CompanyId));
    }

    [Fact]
    public async Task MissingRole_IsNamed_AndOnlyTheReadyOnesAreEnabled()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await s.Rules.SetRoleMappingAsync(h.Admin, "AR_TRADE", "AR");
        var rows = await s.Rules.EnableCashDefaultsAsync(h.Admin);
        Assert.Equal(["Active", "Active", "Active", "Active"], rows.Where(r => r.BusinessEvent is not ("SUPPLIER_PAYMENT" or "ADVANCE_PAYMENT" or "ADVANCE_REFUND" or "ADVANCE_EXTRA_PAYMENT")).Select(r => r.State));
        Assert.All(rows.Where(r => r.BusinessEvent is "ADVANCE_PAYMENT" or "ADVANCE_REFUND"), r => { Assert.Equal("Blocked", r.State); Assert.Contains("ADVANCE", r.Problem); });
        Assert.All(rows.Where(r => r.BusinessEvent == "ADVANCE_EXTRA_PAYMENT"), r => { Assert.Equal("Blocked", r.State); Assert.Contains("ADVANCE_EXCESS_PAYABLE", r.Problem); });
        Assert.All(rows.Where(r => r.BusinessEvent == "SUPPLIER_PAYMENT"), r => { Assert.Equal("Blocked", r.State); Assert.Contains("AP_TRADE", r.Problem); });
    }

    [Fact]
    public async Task NeedsConfigPermission_AndKeepsTheCompanysOwnRule()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        Assert.Equal(ErrorCodes.Forbidden, (await Fails(() => s.Rules.EnableCashDefaultsAsync(h.Preparer))).Code);
        await s.Rules.SetRoleMappingAsync(h.Admin, "AR_TRADE", "AR");
        await s.Rules.SetRoleMappingAsync(h.Admin, "CASH_DEFAULT", "CASH");
        var own = await s.Rules.CreateDraftAsync(h.Admin, "RIENG", VoucherTypes.CashReceipt, "CUSTOMER_RECEIPT", 1, new(2026, 1, 1), null, Phase2Fixture.CustomerReceiptDef, Phase2Fixture.CustomerReceiptTests);
        Assert.True((await s.Rules.ActivateAsync(h.Admin, own.Id)).Passed);
        await s.Rules.EnableCashDefaultsAsync(h.Admin);
        Assert.Equal(own.Id, (await s.Rules.ResolveAsync(h.CompanyId, VoucherTypes.CashReceipt, "CUSTOMER_RECEIPT", Mar10)).Id);
    }
}
