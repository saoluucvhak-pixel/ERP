using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

public partial class PayrollTests
{
    /// <summary>01, 07, 08-LĐTL khớp số đã ghi sổ; người không có quyền xem dữ liệu nhạy cảm chỉ nhận số tổng.</summary>
    [Fact]
    public async Task PayrollForms_TieToTheLedger_AndHidePeopleWithoutPermission()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var result = await s.Payroll.ProcessAsync(h.Preparer, Package(h, "PKG-PAY-0001", "1", March()), commit: true);
        var id = await s.Db.PayrollSheets.Select(x => x.Id).SingleAsync();
        Assert.Equal("Draft", (await s.VoucherForms.PayrollAsync(h.Auditor, id)).VoucherStatus);
        await PostAsync(h, s, result.VoucherId!.Value);

        var form = await s.VoucherForms.PayrollAsync(h.Auditor, id);
        Assert.Equal(("Posted", "BL-2026-03/1"), (form.VoucherStatus, form.Number));
        Assert.Null(form.Employees);
        Assert.Equal([("SAL_GEN", 20_000_000m, 4_700_000m), ("SAL_PROD", 10_000_000m, 2_350_000m)],
            form.Groups.Select(g => (g.AccountCode!, g.Gross, g.UnionFee + g.SocialInsurance + g.HealthInsurance + g.UnemploymentInsurance)));
        foreach (var g in form.Groups) Assert.Equal(await BalanceAsync(s, h.Acc[g.AccountCode!]), g.Gross + g.UnionFee + g.SocialInsurance + g.HealthInsurance + g.UnemploymentInsurance);
        Assert.Equal(("SAL_PAY", 2_400_000m, 450_000m, 300_000m), (form.Withheld.AccountCode, form.Withheld.SocialInsurance, form.Withheld.HealthInsurance, form.Withheld.UnemploymentInsurance));
        Assert.Equal(-await BalanceAsync(s, h.Acc["SI_PAY"]), form.Withheld.SocialInsurance + form.Groups.Sum(g => g.SocialInsurance));
        Assert.Equal(-await BalanceAsync(s, h.Acc["UNION_PAY"]), form.UnionFee);
        Assert.Equal((3_150_000m, 6_450_000m), (form.EmployeeInsurance, form.EmployerInsurance));

        var people = (await s.VoucherForms.PayrollAsync(h.Auditor with { Permissions = new HashSet<string> { Permissions.ReportView, Permissions.SensitiveView } }, id)).Employees!;
        Assert.Equal([("NV01", 1_050_000m, 8_750_000m), ("NV02", 2_100_000m, 16_900_000m)], people.Select(p => (p.Code, p.Insurance, p.Net)));
        Assert.All(people, p => Assert.Equal(p.Net, p.Gross - p.Deductions));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => s.VoucherForms.PayrollAsync(h.Auditor, Guid.NewGuid())));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.VoucherForms.PayrollAsync(h.Auditor with { Permissions = new HashSet<string> { Permissions.SensitiveView } }, id)));
    }
}
