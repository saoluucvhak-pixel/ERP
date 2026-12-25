using System.Text.Json;
using System.Xml.Linq;
using Hak.Application.Tax;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Khóa phụ lục khi duyệt hồ sơ, phụ lục ưu đãi 03-3A, phân bổ 03-8 và bảng ánh xạ thẻ XML.</summary>
public sealed partial class TaxDossierTests
{
    private const string Loss89 = "03-2/TNDN@TT89", Incentive89 = "03-3A/TNDN@TT89", Allocation89 = "03-8/TNDN@TT89";

    [Fact]
    public async Task Approving_LocksTheAppendices_AndLaterBookChangesDoNotMoveThem()
    {
        using var k = await SetupAsync();
        var loss = await k.Cit.AddLossAsync(k.Maker, new(2023, 25_000_000, "QT 2023"));
        await k.Cit.UseLossAsync(k.Maker, new(loss, 2026, 8_000_000));
        var d = await k.Tax.CreateAsync(k.Maker, new(Cit89, D(1, 1), D(12, 31)));
        Assert.Null((await k.Apx.GetAsync(k.Maker, d.Head.Id, Loss89)).Lock);                          // còn lập: tính lại từ sổ
        d = await ForceApproved(k, d);
        var v = await k.Apx.GetAsync(k.Maker, d.Head.Id, Loss89);
        Assert.NotNull(v.Lock); Assert.Equal(8_000_000m, Money(v, 0, 0, "USED"));
        var log = await k.S.Db.TaxDossierEvents.SingleAsync(e => e.DossierId == d.Head.Id && e.Action == "AppendixLocked");
        Assert.Equal(v.Lock!.PackageHash, log.Note);

        await k.Cit.UseLossAsync(k.Maker, new(loss, 2026, 1_000_000));
        await k.Cit.AddUnitAsync(k.Maker, new(2026, CitUnitKind.HeadOffice, "Đà Nẵng", 1_000_000));   // khai thêm sau khi duyệt: không chen vào bộ đã khóa
        v = await k.Apx.GetAsync(k.Maker, d.Head.Id, Loss89);
        Assert.Equal(8_000_000m, Money(v, 0, 0, "USED"));
        Assert.Equal([Loss89], (await k.Apx.ListAsync(k.Maker, d.Head.Id)).Select(a => a.Key));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => k.Apx.GetAsync(k.Maker, d.Head.Id, Allocation89)));

        d = await k.Tax.ReturnAsync(k.Boss, d.Head.Id, d.Head.RowVersion, "Tính lại lỗ");              // trả lại rồi duyệt lại: chụp lần mới, giữ lần cũ
        Assert.Null((await k.Apx.GetAsync(k.Maker, d.Head.Id, Loss89)).Lock);
        d = await ForceApproved(k, d);
        Assert.Equal(9_000_000m, Money(await k.Apx.GetAsync(k.Maker, d.Head.Id, Loss89), 0, 0, "USED"));
        Assert.Equal([1, 2, 2], await k.S.Db.TaxDossierAppendices.Where(x => x.DossierId == d.Head.Id).OrderBy(x => x.Round).Select(x => x.Round).ToListAsync());
        d = await k.Tax.SubmitAsync(k.Clerk, d.Head.Id, d.Head.RowVersion, "THU-9", new(2026, 12, 20, 9, 0, 0, TimeSpan.FromHours(7)), null);
        Assert.Equal(3, await k.S.Db.TaxDossierAppendices.CountAsync(x => x.DossierId == d.Head.Id));  // đã có bản khóa: nộp không chụp thêm
    }

    /// <summary>Đưa hồ sơ qua soát, duyệt; dòng còn thiếu nguồn được điền tay có lý do (lợi nhuận 100 triệu, còn lại 0).</summary>
    private static async Task<TaxDossierView> ForceApproved(Kit k, TaxDossierView d)
    {
        var missing = d.Lines.Where(l => l.Error is not null && l.CanEdit).Select(l => new TaxLineEntry(l.Code, l.Code == "A1" ? 100_000_000 : 0, "Số thử")).ToList();
        d = await k.Tax.SaveAsync(k.Maker, d.Head.Id, d.Head.RowVersion, missing, null);
        return await k.Approved(d);
    }

    [Fact]
    public async Task LockedAppendix_CannotBeChanged_AndTamperingStopsTheScreen()
    {
        using var k = await SetupAsync();
        await k.Cit.AddLossAsync(k.Maker, new(2023, 25_000_000, "QT 2023"));
        var d = await ForceApproved(k, await k.Tax.CreateAsync(k.Maker, new(Cit89, D(1, 1), D(12, 31))));
        var db = k.S.Db;
        await Assert.ThrowsAnyAsync<Exception>(() => db.TaxDossierAppendices.ExecuteUpdateAsync(x => x.SetProperty(a => a.Content, "{}")));
        await Assert.ThrowsAnyAsync<Exception>(() => db.TaxDossierAppendices.ExecuteDeleteAsync());
        var row = await db.TaxDossierAppendices.AsNoTracking().FirstAsync();
        await k.Cit.AddUnitAsync(k.Maker, new(2026, CitUnitKind.HeadOffice, "Đà Nẵng", 1));
        await Assert.ThrowsAnyAsync<Exception>(() => db.CitAllocationUnits.ExecuteDeleteAsync());

        // Bản chụp giả được chen thẳng vào cơ sở dữ liệu (hồ sơ đã duyệt vẫn cho thêm để nộp được hồ sơ cũ): vân tay không khớp nên bị chặn.
        db.TaxDossierAppendices.Add(new() { Id = Guid.NewGuid(), CompanyId = row.CompanyId, DossierId = row.DossierId, Round = 2, AppendixKey = row.AppendixKey, Code = row.Code, Content = row.Content.Replace("25000000", "35000000"), ContentHash = row.ContentHash,
            DossierHash = row.DossierHash, PackageHash = row.PackageHash, TakenAt = row.TakenAt, TakenBy = row.TakenBy });
        await db.SaveChangesAsync();
        Assert.Equal(ErrorCodes.LedgerImmutable, await CodeOf(() => k.Apx.GetAsync(k.Maker, d.Head.Id, Loss89)));
        Assert.Equal(ErrorCodes.LedgerImmutable, await CodeOf(() => k.Tax.SubmitAsync(k.Clerk, d.Head.Id, d.Head.RowVersion, "THU", new(2026, 12, 20, 9, 0, 0, TimeSpan.FromHours(7)), null)));
    }

    [Fact]
    public async Task ApproverWithoutSensitiveView_LocksThePeopleLists_ButCannotOpenThem()
    {
        using var k = await PeopleAsync();
        var d = await k.Tax.CreateAsync(k.Maker, new(Qtt89, D(1, 1), D(12, 31)));
        d = await ForceApproved(k, d);
        Assert.Equal(3, await k.S.Db.TaxDossierAppendices.CountAsync(x => x.DossierId == d.Head.Id));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Apx.GetAsync(k.Boss, d.Head.Id, "05-1/BK-QTT-TNCN@TT89")));
        var one = await k.Apx.GetAsync(k.Maker, d.Head.Id, "05-1/BK-QTT-TNCN@TT89");
        Assert.Equal(("Nhân viên 1", true, 690_000_000m), ((string?)one.Sections[0].Rows[0]["07"], (bool?)one.Sections[0].Rows[0]["10"], Money(one, 0, 0, "12")));   // đọc lại từ bản khóa vẫn đúng kiểu
        var log = JsonSerializer.Serialize(k.S.Db.TaxDossierEvents.Where(e => e.DossierId == d.Head.Id).ToList());
        Assert.DoesNotContain("Nhân viên", log);
    }

    [Fact]
    public async Task IncentiveAppendix_AppearsOnlyWhenDeclared_AndComputesTheFormColumns()
    {
        using var k = await SetupAsync();
        var d = await k.Tax.CreateAsync(k.Maker, new(Cit89, D(1, 1), D(12, 31)));
        Assert.Equal([Loss89], (await k.Apx.ListAsync(k.Maker, d.Head.Id)).Select(a => a.Key));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Cit.AddIncentiveAsync(k.Boss, new(2026, "x", "y", "z", 1, 0, 20, 10))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Cit.AddIncentiveAsync(k.Maker, new(2026, "Dự án", "Nhà máy", "Điều kiện", 1, 0, 20, 25))));
        // (1.000 − 600) triệu: phổ thông 20% = 80, ưu đãi 10% = 40, giảm 50% = 20 → tổng ưu đãi 60, còn nộp 20.
        await k.Cit.AddIncentiveAsync(k.Maker, new(2026, "Dự án đầu tư mới", "Nhà máy 1", "Địa bàn khó khăn (thử)", 1_000_000_000, 600_000_000, 20, 10, "0101234567-001", OtherProvince: true, RateYears: 15, RateFrom: 2024, ReliefPercent: 50, PriorOverpaid: 1_000_000, PaidInYear: 5_000_000));
        var free = await k.Cit.AddIncentiveAsync(k.Maker, new(2026, "Dự án đầu tư mới", "Nhà máy 2", "Miễn thuế (thử)", 100_000_000, 0, 20, 10, ReliefPercent: 100));
        var v = await k.Apx.GetAsync(k.Maker, d.Head.Id, Incentive89);
        Assert.Equal((400_000_000m, 80_000_000m, 40_000_000m, 40_000_000m, 0m, 20_000_000m, 60_000_000m),
            (Money(v, 0, 0, "INCOME"), Money(v, 0, 0, "STANDARD_TAX"), Money(v, 0, 0, "INCENTIVE_TAX"), Money(v, 0, 0, "SAVING"), Money(v, 0, 0, "EXEMPTED"), Money(v, 0, 0, "REDUCED"), Money(v, 0, 0, "TOTAL")));
        Assert.Equal((10_000_000m, 0m), (Money(v, 0, 1, "EXEMPTED"), Money(v, 0, 1, "REDUCED")));
        Assert.Equal((500_000_000m, 100_000_000m, 50_000_000m, 10_000_000m, 20_000_000m, 80_000_000m), (v.Sections[0].Totals["10"], v.Sections[0].Totals["11"], v.Sections[0].Totals["12"], v.Sections[0].Totals["13"], v.Sections[0].Totals["14"], v.Sections[0].Totals["15"]));
        Assert.Equal((20_000_000m, 1_000_000m, 5_000_000m, 15_000_000m, 14_000_000m), (Money(v, 1, 0, "PAYABLE"), Money(v, 1, 0, "PRIOR"), Money(v, 1, 0, "PAID"), Money(v, 1, 0, "DIFFERENCE"), Money(v, 1, 0, "LEFT")));
        Assert.Single(v.Sections[1].Rows);                                                             // chỉ đơn vị khác tỉnh lên mục B
        Assert.Equal(3, v.Reconcile.Count); Assert.All(v.Reconcile, r => Assert.False(r.Matched));     // tờ khai chưa điền C11, C12, C13 thì phải báo
        await k.Cit.VoidAsync(k.Maker, "incentive", free, "Khai nhầm");
        Assert.Single((await k.Apx.GetAsync(k.Maker, d.Head.Id, Incentive89)).Sections[0].Rows);
        Assert.Single((await k.Cit.ExtrasAsync(k.Maker, 2026)).Incentives);
    }

    [Fact]
    public async Task AllocationAppendix_SplitsTheTaxByCost_WithoutLosingAUnit()
    {
        using var k = await SetupAsync();
        await k.Cit.AddUnitAsync(k.Maker, new(2026, CitUnitKind.HeadOffice, "Đà Nẵng", 100, PaidInYear: 3));
        await k.Cit.AddUnitAsync(k.Maker, new(2026, CitUnitKind.Dependent, "Nhà máy A", 100, "0101234567-001", PriorOverpaid: 2));
        var last = await k.Cit.AddUnitAsync(k.Maker, new(2026, CitUnitKind.Dependent, "Nhà máy B", 100));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => k.Cit.AddUnitAsync(k.Maker, new(2026, CitUnitKind.HeadOffice, "Hai trụ sở", 1))));
        var d = await k.Tax.CreateAsync(k.Maker, new(Cit89, D(1, 1), D(12, 31)));
        var v = await k.Apx.GetAsync(k.Maker, d.Head.Id, Allocation89);
        Assert.Null(v.Sections[0].Lines[0].Amount); Assert.Null(Money(v, 1, 0, "TAX")); Assert.NotEmpty(v.Issues);   // chưa có [E1]: để trống, không ghi 0
        d = await SetTaxAsync(k, d, 100);
        v = await k.Apx.GetAsync(k.Maker, d.Head.Id, Allocation89);
        Assert.Equal((100m, 300m), (v.Sections[0].Lines[0].Amount, v.Sections[0].Lines[1].Amount));
        Assert.Equal(100m, v.Sections[1].Rows.Sum(r => (decimal)r["TAX"]!));                          // 33 + 33 + 34, không mất đồng nào
        Assert.Equal(33.3333m, Money(v, 1, 0, "RATIO"));
        Assert.Equal(Money(v, 1, 1, "TAX") - 2, Money(v, 1, 1, "LEFT")); Assert.Equal(Money(v, 1, 0, "TAX") - 3, Money(v, 1, 0, "DIFFERENCE"));
        Assert.Equal((2m, 3m), (v.Sections[1].Totals["06"], v.Sections[1].Totals["07"]));
        await k.Cit.AddIncentiveAsync(k.Maker, new(2026, "Dự án", "Nhà máy 1", "Điều kiện", 400, 0, 20, 10));   // còn nộp 40, khai riêng ở 03-3A
        v = await k.Apx.GetAsync(k.Maker, d.Head.Id, Allocation89);
        Assert.Equal(60m, v.Sections[1].Rows.Sum(r => (decimal)r["TAX"]!));
        await k.Cit.VoidAsync(k.Maker, "unit", last, "Khai nhầm");
        Assert.Equal(2, (await k.Cit.ExtrasAsync(k.Maker, 2026)).Units.Count);
    }

    /// <summary>Điền tay các chỉ tiêu nguồn để [E1] ra đúng số cần thử.</summary>
    private static async Task<TaxDossierView> SetTaxAsync(Kit k, TaxDossierView d, decimal tax)
    {
        var edits = d.Lines.Where(l => l.Error is not null && l.CanEdit).Select(l => new TaxLineEntry(l.Code, l.Code == "E1" ? tax : 0, "Số thử")).ToList();
        if (edits.All(e => e.Code != "E1")) edits.Add(new("E1", tax, "Số thử"));
        d = await k.Tax.SaveAsync(k.Maker, d.Head.Id, d.Head.RowVersion, edits, null);
        Assert.Equal(tax, Amount(d, "E1"));
        return d;
    }

    /// <summary>Tên thẻ dưới đây là tên giả để thử cơ chế: chưa có tệp HTKK thật.</summary>
    [Fact]
    public void XmlMap_ReadsFilesWithTheirOwnTagNames_WithoutCodeChanges()
    {
        const string xml = "<Goc><to>777</to><ky>2026</ky><tongThue>1500</tongThue><Kem><BK_THU><Phan1><Muc><hoTen>A</hoTen><thuNhap>100</thuNhap><la>1</la></Muc></Phan1><Phan2><Muc><hoTen>B</hoTen><thuNhap>7</thuNhap></Muc></Phan2><cong>107</cong></BK_THU></Kem></Goc>";
        var map = TaxXmlMap.Parse("""
            {"key":"thu","source":"Thử","formIds":["777"],"tags":{"form":["to"],"version":[],"period":["ky"],"taxCode":[],"supplement":[]},"attachments":["Kem"],"codePrefix":"ct","cells":{"tongThue":"40"},
             "appendices":[{"code":"05-1/BK-QTT-TNCN","names":["BK_THU"],"rows":[{"path":"Phan1/Muc","section":0},{"path":"Phan2/Muc","section":1}],"cells":{"hoTen":"07","thuNhap":"12","cong":"26"}}]}
            """);
        var file = TaxXmlReader.Read(xml, map);
        Assert.Equal(("777", 1500m), (file.FormId, file.Values["40"]));
        var a = Assert.Single(file.Appendices);
        Assert.Equal("05-1/BK-QTT-TNCN", a.Code);
        Assert.Equal([(0, "A", "100"), (1, "B", "7")], a.Rows.Select(r => (r.Section!.Value, r.Cells["07"], r.Cells["12"])));
        Assert.Equal(107m, a.Values["26"]);
        Assert.Equal(["la"], a.Unmapped);                                                              // chỉ báo tên thẻ, không kèm giá trị
        Assert.Equal("default", TaxXmlMap.For(XDocument.Parse(xml)).Key);
    }
}
