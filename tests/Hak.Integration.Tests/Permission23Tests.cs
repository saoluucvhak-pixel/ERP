using Hak.Application.Setup;
using Hak.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// Rà soát đợt 23 (quyền): "đủ người lập và duyệt" tách khỏi "đủ quyền vận hành từ lập đến ghi sổ"; quyền gộp qua nhiều vai trò, người ngừng hoạt động không tính,
/// thu hồi một vai trò mà quyền còn từ vai trò khác vẫn tính, công ty khác không tính. Không đổi quyền mặc định (chị chọn phương án 1 ngày 01/01/2027).
/// </summary>
public class Permission23Tests
{
    private static Domain.Security.Role Role(string code, params string[] permissions)
    {
        var role = new Domain.Security.Role { Id = Ids.New(), Code = code, Name = code, Permissions = [.. permissions.Select(p => new Domain.Security.RolePermission { Permission = p })] };
        role.Permissions.ForEach(p => p.RoleId = role.Id);
        return role;
    }

    [Fact]
    public async Task Checklist_SeparatesMakerCheckerFromOperation_AcrossRoles_StoppedUsers_AndOtherCompanies()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var service = new SetupChecklistService(s.Db, h.Clock);
        async Task<(bool Approval, bool Operation, string Detail)> Steps()
        {
            var list = (await service.GetAsync(h.Approver)).Steps;
            var op = list.Single(x => x.Key == "operation");
            return (list.Single(x => x.Key == "approval").Done, op.Done, op.Detail);
        }
        // Mặc định: kế toán tổng hợp lập, gửi, ghi sổ; kế toán trưởng duyệt → đủ cả hai.
        Assert.Equal((true, true), ((await Steps()).Approval, (await Steps()).Operation));

        var P = Domain.Security.Permissions.VoucherCreate; var A = Domain.Security.Permissions.VoucherApprove;
        var maker = Role("LAP", P, Domain.Security.Permissions.VoucherSubmit); var checker = Role("DUYET", A); var poster = Role("GHI", Domain.Security.Permissions.VoucherPost);
        s.Db.AddRange(maker, checker, poster);
        await s.Db.UserCompanyRoles.Where(g => g.CompanyId == h.CompanyId).ExecuteDeleteAsync();
        s.Db.Add(new Domain.Security.UserCompanyRole { UserId = h.PreparerId, CompanyId = h.CompanyId, RoleId = maker.Id });
        s.Db.Add(new Domain.Security.UserCompanyRole { UserId = h.ApproverId, CompanyId = h.CompanyId, RoleId = checker.Id });
        await s.Db.SaveChangesAsync();
        // Đủ người lập và duyệt (hai người khác nhau) nhưng không ai được ghi sổ: chứng từ dừng ở bước ghi sổ.
        var noPost = await Steps();
        Assert.Equal((true, false), (noPost.Approval, noPost.Operation));
        Assert.Contains("ghi sổ", noPost.Detail);

        // Người ghi sổ là người đã ngừng hoạt động thì không tính.
        s.Db.Add(new Domain.Security.UserCompanyRole { UserId = h.AuditorId, CompanyId = h.CompanyId, RoleId = poster.Id });
        await s.Db.SaveChangesAsync();
        await s.Db.Users.Where(u => u.Id == h.AuditorId).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false));
        Assert.False((await Steps()).Operation);

        // Quyền gộp qua nhiều vai trò của cùng người: kế toán trưởng có thêm vai trò ghi sổ → đủ.
        s.Db.Add(new Domain.Security.UserCompanyRole { UserId = h.ApproverId, CompanyId = h.CompanyId, RoleId = poster.Id });
        await s.Db.SaveChangesAsync();
        Assert.True((await Steps()).Operation);

        // Vai trò ghi sổ ở công ty khác không tính cho công ty này.
        var here = h.CompanyId;
        await s.Db.UserCompanyRoles.Where(g => g.CompanyId == here && g.UserId == h.ApproverId && g.RoleId == poster.Id).ExecuteDeleteAsync();
        await h.UseNewCompanyAsync("TEST23B");
        using var s2 = h.NewScope();
        s2.Db.Add(new Domain.Security.UserCompanyRole { UserId = h.ApproverId, CompanyId = h.CompanyId, RoleId = poster.Id });
        await s2.Db.SaveChangesAsync();
        var back = await s2.Db.UserCompanyRoles.AnyAsync(g => g.CompanyId == here && g.RoleId == poster.Id && g.UserId == h.ApproverId);
        Assert.False(back);
        var oldCompany = new SetupChecklistService(s2.Db, h.Clock);
        var ctxOld = h.Approver with { CompanyId = here };
        Assert.False((await oldCompany.GetAsync(ctxOld)).Steps.Single(x => x.Key == "operation").Done);
    }
}
