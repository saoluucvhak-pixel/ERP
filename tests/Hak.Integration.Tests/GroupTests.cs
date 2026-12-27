using Hak.Application.Assets;
using Hak.Application.Security;
using Hak.Application.Setup;
using Hak.Application.Accounting;
using Hak.Domain.Assets;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Nhóm danh mục nhiều cấp, mỗi mục thuộc nhiều nhóm.</summary>
public class GroupTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    [Fact]
    public async Task Tree_MultiLevel_MembershipInManyGroups_Descendants_AndRules()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = new GroupService(s.Db, s.Audit, h.Clock, new AssetService(s.Db, s.Engine, s.Audit, h.Clock), s.Stock);
        // Nhóm khách hàng: theo khu vực (nhiều cấp) và theo ngành — khách thuộc cả hai.
        var mien = await svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "kv-mien-trung", "Miền Trung", null));
        Assert.Equal("KV-MIEN-TRUNG", mien.Code);
        var dn = await svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "KV-DN", "Đà Nẵng", mien.Id));
        var qn = await svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "KV-QN", "Quảng Nam", mien.Id));
        var xk = await svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "NG-XK", "Ngành xuất khẩu", null));
        Assert.Equal(ErrorCodes.DuplicateCode, await CodeOf(() => svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "KV-DN", "Trùng", null))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "kv dn", "Mã sai", null))));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => svc.CreateAsync(h.Admin, new(GroupDomain.Item, "VT", "Cha khác loại", dn.Id))));       // cha thuộc loại danh mục khác
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => svc.CreateAsync(h.Auditor, new(GroupDomain.Partner, "ZZ", "x", null))));

        await svc.SetGroupsOfAsync(h.Admin, GroupDomain.Partner, h.Partner["KH01"], [dn.Id, xk.Id]);   // KH01: Đà Nẵng + xuất khẩu
        await svc.SetGroupsOfAsync(h.Admin, GroupDomain.Partner, h.Partner["KH02"], [qn.Id]);
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => svc.SetGroupsOfAsync(h.Admin, GroupDomain.Item, h.Partner["KH01"], [])));            // đối tượng không phải vật tư
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => svc.SetGroupsOfAsync(h.Admin, GroupDomain.Partner, h.Partner["KH01"], [Guid.NewGuid()])));

        var tree = await svc.TreeAsync(h.Auditor, GroupDomain.Partner);
        Assert.Equal(["KV-MIEN-TRUNG", "KV-DN", "KV-QN", "NG-XK"], tree.Select(r => r.Code).ToArray());
        Assert.Equal([0, 1, 1, 0], tree.Select(r => r.Level).ToArray());
        var mienRow = tree[0];
        Assert.Equal((0, 2, 2), (mienRow.DirectMembers, mienRow.AllMembers, mienRow.Children));          // nhóm cha gồm cả hai khách qua nhóm con
        Assert.Equal(2, (await svc.MembersAsync(h.Auditor, mien.Id, true)).Count);
        Assert.Empty(await svc.MembersAsync(h.Auditor, mien.Id, false));
        var kh01 = (await svc.MembersAsync(h.Auditor, dn.Id, true)).Single();
        Assert.Equal("KH01", kh01.Code);
        Assert.Equal([xk.Id], kh01.OtherGroupIds.ToArray());                       // thuộc thêm nhóm xuất khẩu

        // Không tạo vòng; không xóa nhóm còn con / thành viên; thêm / bỏ thành viên hàng loạt.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.UpdateAsync(h.Admin, mien.Id, "Miền Trung", dn.Id, null, true)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.DeleteAsync(h.Admin, mien.Id)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.DeleteAsync(h.Admin, dn.Id)));
        Assert.Equal(1, await svc.AddMembersAsync(h.Admin, xk.Id, [h.Partner["KH01"], h.Partner["NCC01"]]));   // KH01 đã có
        await svc.RemoveMembersAsync(h.Admin, xk.Id, [h.Partner["NCC01"]]);
        await svc.SetGroupsOfAsync(h.Admin, GroupDomain.Partner, h.Partner["KH01"], [xk.Id]);                // bỏ khỏi Đà Nẵng
        await svc.DeleteAsync(h.Admin, dn.Id);
        Assert.Equal(["KV-MIEN-TRUNG", "KV-QN", "NG-XK"], (await svc.TreeAsync(h.Auditor, GroupDomain.Partner)).Select(r => r.Code).ToArray());
        // Ngừng dùng thì không gán thêm được.
        await svc.UpdateAsync(h.Admin, qn.Id, "Quảng Nam", mien.Id, null, false);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.SetGroupsOfAsync(h.Admin, GroupDomain.Partner, h.Partner["KH01"], [qn.Id])));
        Assert.Equal(2, (await svc.LinksAsync(h.Auditor, GroupDomain.Partner)).Count(l => l.GroupId == xk.Id) + 1);   // KH01 + KH02 còn đúng liên kết
    }

    [Fact]
    public async Task Summary_ByGroup_CountsAnItemInEveryGroupItBelongsTo_AndReportsUngrouped()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = new GroupService(s.Db, s.Audit, h.Clock, new AssetService(s.Db, s.Engine, s.Audit, h.Clock), s.Stock);
        h.Clock.UtcNow = new DateTime(2026, 3, 31, 8, 0, 0, DateTimeKind.Utc);
        // Phải thu theo nhóm khách hàng: KH01 nợ 1.000, KH02 nợ 500 (HĐ bán ghi sổ), KH01 thuộc hai nhóm.
        await s.Rules.SetRoleMappingAsync(h.Admin, "AR_TRADE", "AR");
        await h.PostedAsync(s, h.Sale(1_000, new(2026, 3, 10), "KH01"));
        await h.PostedAsync(s, h.Sale(500, new(2026, 3, 11), "KH02"));
        var a = await svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "A", "Nhóm A", null));
        var b = await svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "B", "Nhóm B", null));
        await svc.SetGroupsOfAsync(h.Admin, GroupDomain.Partner, h.Partner["KH01"], [a.Id, b.Id]);
        await svc.SetGroupsOfAsync(h.Admin, GroupDomain.Partner, h.Partner["KH02"], [b.Id]);
        var sum = await svc.SummaryAsync(h.Auditor, GroupDomain.Partner, new(2026, 3, 31));
        Assert.Equal(["receivable", "payable"], sum.Columns.Select(c => c.Key).ToArray());
        Assert.Equal((1, 1_000m), (sum.Rows.Single(r => r.Code == "A").Count, sum.Rows.Single(r => r.Code == "A").Values["receivable"]));
        Assert.Equal((2, 1_500m), (sum.Rows.Single(r => r.Code == "B").Count, sum.Rows.Single(r => r.Code == "B").Values["receivable"]));
        Assert.Equal((1, 0m), (sum.UngroupedCount, sum.UngroupedValues["receivable"]));           // chỉ NCC01 chưa thuộc nhóm nào
    }

    [Fact]
    public async Task PartnerDefaults_OwnValueWins_ThenDeepestGroup_ThenStrictest()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = new GroupService(s.Db, s.Audit, h.Clock, new AssetService(s.Db, s.Engine, s.Audit, h.Clock), s.Stock);
        var cha = await svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "KV", "Khu vực", null, null, 500_000_000m, 30));
        var con = await svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "KV-DN", "Đà Nẵng", cha.Id, null, 200_000_000m, null));
        var nganh = await svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "NG", "Ngành", null, null, 100_000_000m, 15));
        var ngCon = await svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "NG-A", "Ngành A", nganh.Id, null, 150_000_000m, 45));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateAsync(h.Admin, new(GroupDomain.Item, "VT", "Vật tư", null, null, 1m, null))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "AM", "Âm", null, null, -1m, null))));

        var p = await s.Db.BusinessPartners.FindAsync(h.Partner["KH01"]);
        p!.CreditLimit = null; p.PaymentTermsDays = null;
        await s.Db.SaveChangesAsync();
        // Chưa thuộc nhóm nào: không có mặc định.
        var none = await GroupDefaults.PartnerTermsAsync(s.Db, h.Admin.CompanyId, p);
        Assert.Null(none.CreditLimit); Assert.Null(none.PaymentTermsDays);

        await svc.SetGroupsOfAsync(h.Admin, GroupDomain.Partner, p.Id, [con.Id, ngCon.Id]);       // cùng độ sâu 1: lấy giá trị chặt nhất
        var t = await GroupDefaults.PartnerTermsAsync(s.Db, h.Admin.CompanyId, p);
        Assert.Equal(150_000_000m, t.CreditLimit);         // min(200tr, 150tr)
        Assert.Equal(30, t.PaymentTermsDays);              // KV-DN không khai ngày → kế thừa nhóm cha KV (30); min(30, 45)
        await svc.SetPrimaryGroupAsync(h.Admin, GroupDomain.Partner, p.Id, con.Id);               // nhóm chính thắng, không xét nhóm khác
        t = await GroupDefaults.PartnerTermsAsync(s.Db, h.Admin.CompanyId, p);
        Assert.Equal(200_000_000m, t.CreditLimit); Assert.Equal(30, t.PaymentTermsDays);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.SetPrimaryGroupAsync(h.Admin, GroupDomain.Partner, p.Id, nganh.Id)));   // không thuộc nhóm đó
        await svc.SetPrimaryGroupAsync(h.Admin, GroupDomain.Partner, p.Id, null);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "VAT", "Sai loại", null, null, null, null, 10m))));   // thuế suất chỉ cho nhóm vật tư
        await svc.SetGroupsOfAsync(h.Admin, GroupDomain.Partner, p.Id, [cha.Id, ngCon.Id]);      // nhóm sâu hơn thắng nhóm cha
        t = await GroupDefaults.PartnerTermsAsync(s.Db, h.Admin.CompanyId, p);
        Assert.Equal(150_000_000m, t.CreditLimit); Assert.Equal(45, t.PaymentTermsDays);
        p.CreditLimit = 900_000_000m;                      // giá trị của chính đối tượng luôn thắng
        t = await GroupDefaults.PartnerTermsAsync(s.Db, h.Admin.CompanyId, p);
        Assert.Equal(900_000_000m, t.CreditLimit); Assert.Equal("đối tượng", t.LimitSource);
        await svc.UpdateAsync(h.Admin, ngCon.Id, "Ngành A", nganh.Id, null, false, 150_000_000m, 45);   // nhóm ngừng dùng bị bỏ qua
        t = await GroupDefaults.PartnerTermsAsync(s.Db, h.Admin.CompanyId, p);
        Assert.Equal(30, t.PaymentTermsDays);
    }

    [Fact]
    public async Task AssetGroupDefaults_AreStoredAndValidated()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = new GroupService(s.Db, s.Audit, h.Clock, new AssetService(s.Db, s.Engine, s.Audit, h.Clock), s.Stock);
        var acc = s.Db.Accounts.First(a => a.CompanyId == h.Admin.CompanyId).Id;
        var g = await svc.CreateAsync(h.Admin, new(GroupDomain.Asset, "MAY", "Máy móc", null, null, null, null, null, new AssetGroupDefaults(acc, acc, acc, 96, 1)));
        var row = (await svc.TreeAsync(h.Auditor, GroupDomain.Asset)).Single();
        Assert.Equal(96, row.Asset!.UsefulLifeMonths); Assert.Equal(acc, row.Asset.AssetAccountId); Assert.Equal(1, row.Asset.Method);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateAsync(h.Admin, new(GroupDomain.Item, "VT", "Sai loại", null, null, null, null, null, new AssetGroupDefaults(acc)))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.UpdateAsync(h.Admin, g.Id, "Máy móc", null, null, true, null, null, null, new AssetGroupDefaults(null, null, null, 0, null))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.UpdateAsync(h.Admin, g.Id, "Máy móc", null, null, true, null, null, null, new AssetGroupDefaults(null, null, null, null, 9))));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => svc.UpdateAsync(h.Admin, g.Id, "Máy móc", null, null, true, null, null, null, new AssetGroupDefaults(Guid.NewGuid()))));
        await svc.UpdateAsync(h.Admin, g.Id, "Máy móc", null, null, true);      // bỏ mặc định
        Assert.True((await svc.TreeAsync(h.Auditor, GroupDomain.Asset)).Single().Asset!.IsEmpty);
    }

    private static GroupService Service(TestHost h, Scope s) => new(s.Db, s.Audit, h.Clock, new AssetService(s.Db, s.Engine, s.Audit, h.Clock), s.Stock);

    private static async Task AccountsAsync(TestHost h, Scope s, params string[] codes)
    {
        foreach (var code in codes) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, $"TK {code} (mã thử)")).Id;
    }

    private static async Task<Guid> CardAsync(TestHost h, Scope s, string code, AssetClass cls, AllocationKind? kind = null)
    {
        var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, new(2026, 1, 5), new(2026, 1, 5), $"Mua {code}",
            [new VoucherLineInput(h.Acc["PREPAID"], Side.Debit, 1_200_000), new VoucherLineInput(h.Acc["AP"], Side.Credit, 1_200_000, h.Partner["NCC01"])]));
        var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == v.Id && l.Side == Side.Debit select l.Id).SingleAsync();
        var a = await s.Assets.CreateAsync(h.Preparer, new AssetInput(code, $"Thẻ {code}", cls, h.Acc["PREPAID"], cls == AssetClass.FixedAsset ? h.Acc["FA_ACC"] : null, h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 12, new(2026, 2, 1), [new AssetCostSourceInput(line, 1_200_000)]));
        // Thẻ cũ có thể chưa xác nhận là CCDC hay trả trước: đặt thẳng để dựng đủ ba trường hợp.
        await s.Db.LongTermAssets.Where(x => x.Id == a.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.AllocationKind, kind));
        s.Db.ChangeTracker.Clear();
        return a.Id;
    }

    [Fact]
    public async Task AssetGroups_AreSeparatedByCardKind_AndChildrenFollowTheParent()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = Service(h, s);
        await AccountsAsync(h, s, "PREPAID", "FA_ACC", "DEP_EXP");
        var fa = await CardAsync(h, s, "TS1", AssetClass.FixedAsset); var tool = await CardAsync(h, s, "CC1", AssetClass.Tool, AllocationKind.Tool);
        var pre = await CardAsync(h, s, "TT1", AssetClass.Tool, AllocationKind.Prepaid); var old = await CardAsync(h, s, "CU1", AssetClass.Tool);

        var may = await svc.CreateAsync(h.Admin, new(GroupDomain.Asset, "MAY", "Máy móc", null, AssetKind: AssetGroupKind.FixedAsset));
        var con = await svc.CreateAsync(h.Admin, new(GroupDomain.Asset, "MAY-1", "Máy băm", may.Id));                 // không khai loại: theo nhóm cha
        Assert.Equal(AssetGroupKind.FixedAsset, (await svc.TreeAsync(h.Auditor, GroupDomain.Asset)).Single(r => r.Id == con.Id).AssetKind);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateAsync(h.Admin, new(GroupDomain.Asset, "MAY-2", "Sai", may.Id, AssetKind: AssetGroupKind.Tool))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateAsync(h.Admin, new(GroupDomain.Item, "VT", "Sai loại", null, AssetKind: AssetGroupKind.Tool))));
        var cc = await svc.CreateAsync(h.Admin, new(GroupDomain.Asset, "CC", "Công cụ", null, AssetKind: AssetGroupKind.Tool));
        var tt = await svc.CreateAsync(h.Admin, new(GroupDomain.Asset, "TT", "Trả trước", null, AssetKind: AssetGroupKind.Prepaid));

        await svc.AddMembersAsync(h.Admin, con.Id, [fa]);
        await svc.SetGroupsOfAsync(h.Admin, GroupDomain.Asset, tool, [cc.Id]);
        await svc.SetGroupsOfAsync(h.Admin, GroupDomain.Asset, old, [cc.Id, tt.Id]);                                    // chưa xác nhận loại: vào được cả hai
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.SetGroupsOfAsync(h.Admin, GroupDomain.Asset, tool, [tt.Id])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.AddMembersAsync(h.Admin, cc.Id, [pre, fa])));
        s.Db.ChangeTracker.Clear();

        // Nhóm cũ không khai loại vẫn chứa mọi thẻ; đặt loại khi đang có thẻ khác loại thì từ chối, nêu mã thẻ.
        var chung = await svc.CreateAsync(h.Admin, new(GroupDomain.Asset, "CHUNG", "Dùng chung", null));
        await svc.AddMembersAsync(h.Admin, chung.Id, [fa, tool, pre]);
        var ex = await Assert.ThrowsAsync<DomainException>(() => svc.UpdateAsync(h.Admin, chung.Id, "Dùng chung", null, null, true, assetKind: AssetGroupKind.Tool));
        Assert.Contains("TS1", ex.Message); Assert.Contains("TT1", ex.Message);
        s.Db.ChangeTracker.Clear();

        await s.Assets.ActivateAsync(h.Approver, fa);        // báo cáo chỉ tính thẻ đã ghi tăng
        // Báo cáo theo loại: chỉ nhóm và thẻ của loại đó, thẻ khác loại không bị kể là "chưa thuộc nhóm".
        var report = await svc.SummaryAsync(h.Auditor, GroupDomain.Asset, new(2026, 3, 31), AssetGroupKind.FixedAsset);
        Assert.DoesNotContain(report.Rows, r => r.Code is "CC" or "TT");
        Assert.Equal(1, report.Rows.Single(r => r.Code == "MAY").Count);
        Assert.Equal(0, report.UngroupedCount);
    }

    [Fact]
    public async Task ItemGroupDefaults_AreStoredForNewItems_AndRefuseAccountsAnItemCannotUse()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = Service(h, s);
        await AccountsAsync(h, s, new[] { "INV", "COGS" }.Where(c => !h.Acc.ContainsKey(c)).ToArray());
        var g = await svc.CreateAsync(h.Admin, new(GroupDomain.Item, "NVL", "Nguyên vật liệu", null, DefaultVatRate: 8, Item: new ItemGroupDefaults(" MT ", h.Acc["INV"], h.Acc["REV"], h.Acc["COGS"])));
        var row = (await svc.TreeAsync(h.Auditor, GroupDomain.Item)).Single();
        Assert.Equal(new ItemGroupDefaults("MT", h.Acc["INV"], h.Acc["REV"], h.Acc["COGS"]), row.Item);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.UpdateAsync(h.Admin, g.Id, "NVL", null, null, true, item: new ItemGroupDefaults(null, h.Acc["CASH"]))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.UpdateAsync(h.Admin, g.Id, "NVL", null, null, true, item: new ItemGroupDefaults(null, h.Acc["AR"]))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => svc.CreateAsync(h.Admin, new(GroupDomain.Partner, "KH", "Sai loại", null, Item: new ItemGroupDefaults("MT")))));
    }

    [Fact]
    public async Task GroupsAndMembers_AreImportedFromAFile_AllOrNothing()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = Service(h, s);
        // Dòng con đứng trước dòng cha vẫn dựng được; loại CCDC thành nhóm tài sản chỉ nhận CCDC.
        GroupImportRow[] tree = [new(2, "Đối tượng", "kv-dn", "Đà Nẵng", "KV"), new(3, "doi tuong", "KV", "Khu vực"), new(4, "Vật tư", "GO", "Gỗ"), new(5, "CCDC", "DUNGCU", "Dụng cụ")];
        Assert.Equal((false, 4, 0), Shape(await svc.ImportTreeAsync(h.Admin, tree, false)));
        Assert.Empty(await svc.TreeAsync(h.Auditor, GroupDomain.Partner));                                                // xem trước không ghi gì
        var bad = await svc.ImportTreeAsync(h.Admin, [.. tree, new(6, "Vật tư", "X", "Thiếu cha", "KHONG-CO"), new(7, "Loại lạ", "Y", "Y"), new(8, "Vật tư", "GO", "Trùng")], true);
        Assert.False(bad.Committed); Assert.Equal([6, 7, 8], bad.Issues.Select(i => i.Line).ToArray());
        Assert.Empty(await svc.TreeAsync(h.Auditor, GroupDomain.Item));
        Assert.Equal(2, (await svc.ImportTreeAsync(h.Admin, [new(2, "Vật tư", "A", "A", "B"), new(3, "Vật tư", "B", "B", "A")], true)).Issues.Count);   // vòng
        Assert.True((await svc.ImportTreeAsync(h.Admin, tree, true)).Committed);
        Assert.Equal((false, 0, 4), Shape(await svc.ImportTreeAsync(h.Admin, tree, true)));                              // nhập lại: đã có, bỏ qua
        Assert.Equal(["KV", "KV-DN"], (await svc.TreeAsync(h.Auditor, GroupDomain.Partner)).Select(r => r.Code).ToArray());
        Assert.Equal(AssetGroupKind.Tool, (await svc.TreeAsync(h.Auditor, GroupDomain.Asset)).Single().AssetKind);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => svc.ImportTreeAsync(h.Auditor, tree, false)));

        var wrong = await LinesAsync(h.Admin, [new(2, "Đối tượng", "KHONGCO", "KV"), new(3, "Đối tượng", "KH02", "LA")]);
        Assert.Equal([2, 3], wrong);
        var done = await svc.ImportMembersAsync(h.Admin, [new(2, "Đối tượng", "kh01", "KV-DN, KV"), new(3, "Đối tượng", "KH02", "KV")], true);
        Assert.Equal((true, 2, 0), Shape(done));
        var links = await svc.LinksAsync(h.Auditor, GroupDomain.Partner);
        var tr = (await svc.TreeAsync(h.Auditor, GroupDomain.Partner)).ToDictionary(r => r.Id, r => r.Code);
        Assert.Equal("KV-DN", tr[links.Single(l => l.EntityId == h.Partner["KH01"] && l.IsPrimary).GroupId]);             // nhóm ghi đầu là nhóm chính
        Assert.Equal((false, 0, 1), Shape(await svc.ImportMembersAsync(h.Admin, [new(2, "Đối tượng", "KH01", "KV")], true)));
        async Task<int[]> LinesAsync(SessionContext by, GroupMemberImportRow[] rows) => (await svc.ImportMembersAsync(by, rows, true)).Issues.Select(i => i.Line).ToArray();
        static (bool, int, int) Shape(ImportResult r) => (r.Committed, r.Valid, r.Skipped);
    }

    /// <summary>Nâng cấp CSDL đang có nhóm: nhóm cũ giữ nguyên, thành nhóm dùng chung (chưa khai loại thẻ); hạ và nâng lại không mất nhóm.</summary>
    [Fact]
    public async Task Upgrade_KeepsExistingGroups()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var g = await Service(h, s).CreateAsync(h.Admin, new(GroupDomain.Asset, "CU", "Nhóm cũ", null, AssetKind: AssetGroupKind.Tool));
        var migrations = s.Db.Database.GetMigrations().ToList();
        await Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(s.Db)
            .MigrateAsync(migrations[migrations.FindIndex(m => m.EndsWith("_Phase50GroupStructure", StringComparison.Ordinal)) - 1]);
        Hak.Data.HakDb.Migrate(s.Db);
        s.Db.ChangeTracker.Clear();
        var row = Assert.Single(await Service(h, s).TreeAsync(h.Auditor, GroupDomain.Asset));
        Assert.Equal((g.Id, "CU", (AssetGroupKind?)null), (row.Id, row.Code, row.AssetKind));
    }
}
