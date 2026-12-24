using Hak.Application.Setup;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Xunit;

namespace Hak.Integration.Tests;

/// <summary>Cảnh báo tên danh mục gần trùng: chỉ báo để người dùng xem lại, không chặn việc thêm.</summary>
public class SimilarNameTests
{
    [Fact]
    public async Task Partner_ByNameOrTaxCode_ExcludesItself_AndOtherCompanies()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = new SimilarNameService(s.Db);
        var dh = await s.Setup.CreatePartnerAsync(h.Admin, "DH", "Công ty TNHH Đại Hiệp", PartnerRoles.Supplier, "0400123456");
        Task<IReadOnlyList<SimilarEntry>> Find(string name, string? tax = null, Guid? self = null) => svc.FindAsync(h.Admin, new(SimilarNameKind.Partner, name, tax, self));

        var hit = Assert.Single(await Find("CTY DAI HIEP"));
        Assert.Equal((dh.Id, "DH", "Công ty TNHH Đại Hiệp", SimilarReason.SameName), (hit.Id, hit.Code, hit.Name, hit.Reason));
        Assert.Equal(SimilarReason.SameTaxCode, Assert.Single(await Find("Tên khác hẳn", " 0400 123456 ")).Reason);
        Assert.Empty(await Find("Tên khác hẳn", "0400123456-001"));          // chi nhánh có mã riêng
        Assert.Empty(await Find("Công ty Đại Hiệp", "0400123456", dh.Id));   // chính nó
        Assert.Empty(await Find("Tên khác hẳn"));
        Assert.Equal(ErrorCodes.Forbidden, (await Assert.ThrowsAsync<DomainException>(() => svc.FindAsync(h.Auditor, new(SimilarNameKind.Partner, "x")))).Code);

        // Trùng tên vẫn thêm được: cảnh báo không phải là chặn.
        await s.Setup.CreatePartnerAsync(h.Admin, "DH2", "Đại Hiệp", PartnerRoles.Customer);
        Assert.Equal(["DH", "DH2"], (await Find("Đại Hiệp")).Select(x => x.Code));

        await h.UseNewCompanyAsync("TEST02");
        Assert.Empty(await Find("Đại Hiệp"));
    }

    [Fact]
    public async Task Item_Warehouse_Group_EachLooksInItsOwnCatalog()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var svc = new SimilarNameService(s.Db);
        await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho");
        await s.Stock.CreateItemAsync(h.Admin, "GK", "Gỗ keo tròn", "TAN", "INV");
        await s.Stock.CreateWarehouseAsync(h.Admin, "K1", "Kho Quế Sơn");
        var groups = new GroupService(s.Db, s.Audit, h.Clock, new Hak.Application.Assets.AssetService(s.Db, s.Engine, s.Audit, h.Clock), s.Stock);
        await groups.CreateAsync(h.Admin, new(GroupDomain.Partner, "KV1", "Khu vực Đà Nẵng", null));
        async Task<string[]> Codes(SimilarNameKind k, string n) => (await svc.FindAsync(h.Admin, new(k, n))).Select(x => x.Code).ToArray();
        Assert.Equal(["GK"], await Codes(SimilarNameKind.Item, "GO KEO TRON"));
        Assert.Empty(await Codes(SimilarNameKind.Warehouse, "GO KEO TRON"));
        Assert.Equal(["K1"], await Codes(SimilarNameKind.Warehouse, "kho que son"));
        Assert.Equal(["KV1"], await Codes(SimilarNameKind.PartnerGroup, "Khu vuc Da Nang"));
        Assert.Empty(await Codes(SimilarNameKind.ItemGroup, "Khu vuc Da Nang"));
    }

    [Fact]
    public async Task Import_NotesNamesCloseToTheCatalogAndToEachOther_WithoutBlocking()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await s.Setup.CreatePartnerAsync(h.Admin, "DH", "Công ty TNHH Đại Hiệp", PartnerRoles.Supplier, "0400123456");
        PartnerImportRow[] rows = [new(2, "DH9", "CTY DAI HIEP"), new(3, "ML", "Gỗ Minh Long"), new(4, "ML2", "Go Minh Long"), new(5, "TX", "Tên khác", null, "0400123456"), new(6, "OK", "Không giống ai")];
        var r = await s.CatalogImport.ImportPartnersAsync(h.Admin, rows, commit: false);
        Assert.Empty(r.Issues);
        Assert.Equal(3, r.Notes.Count);
        Assert.Contains(r.Notes, n => n.StartsWith("Dòng 2:") && n.Contains("DH – Công ty TNHH Đại Hiệp"));
        Assert.Contains(r.Notes, n => n.StartsWith("Dòng 4:") && n.Contains("ML – Gỗ Minh Long"));
        Assert.Contains(r.Notes, n => n.StartsWith("Dòng 5:") && n.Contains("mã số thuế"));
        Assert.True((await s.CatalogImport.ImportPartnersAsync(h.Admin, rows, commit: true)).Committed);

        await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho");
        await s.Stock.CreateItemAsync(h.Admin, "GK", "Gỗ keo tròn", "TAN", "INV");
        var i = await s.CatalogImport.ImportItemsAsync(h.Admin, [new(2, "GK2", "go keo tron", "TAN", "INV")], commit: false);
        Assert.Contains("GK – Gỗ keo tròn", Assert.Single(i.Notes));
    }
}
