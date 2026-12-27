using System.Globalization;
using Hak.Application.Tax;
using Hak.Domain.Tax;

namespace Hak.Integration.Tests;

/// <summary>
/// Tệp XML dựng theo đúng khung và tên thẻ của tờ khai HTKK, cổng thuế đã nộp (xem docs/audit/2026-12-27-htkk-xml.md). Mọi số, tên và mã số thuế ở đây là số giả.
/// </summary>
public sealed partial class TaxDossierTests
{
    private static string Htkk(string form, string period, string main, string appendices = "") => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <HSoThueDTu xmlns="http://kekhaithue.gdt.gov.vn/TKhaiThue"><HSoKhaiThue id="ID_1"><TTinChung>
        <TTinDVu><maDVu>HTKK</maDVu><tenDVu>HTKK</tenDVu><pbanDVu>5.8.6</pbanDVu><ttinNhaCCapDVu/></TTinDVu>
        <TTinTKhaiThue><TKhaiThue><maTKhai>{form}</maTKhai><pbanTKhaiXML>3.0.9</pbanTKhaiXML><loaiTKhai>C</loaiTKhai><soLan>0</soLan><KyKKhaiThue><kieuKy>Y</kieuKy><kyKKhai>{period}</kyKKhai></KyKKhaiThue></TKhaiThue>
        <NNT><mst>0101234567</mst><tenNNT>Công ty thử</tenNNT></NNT></TTinTKhaiThue></TTinChung>
        <CTieuTKhaiChinh>{main}</CTieuTKhaiChinh><PLuc>{appendices}</PLuc></HSoKhaiThue></HSoThueDTu>
        """;

    private static string LossSection(string tag, decimal total, params (int Year, decimal Amount, decimal Before, decimal Used, decimal After)[] rows)
    {
        FormattableString Row((int Year, decimal Amount, decimal Before, decimal Used, decimal After) r, int i) => $"<noiDungNamThu{i}><ct2>{r.Year}</ct2><ct3>{r.Amount}</ct3><ct4>{r.Before}</ct4><ct5>{r.Used}</ct5><ct6>{r.After}</ct6></noiDungNamThu{i}>";
        return $"<{tag}><BangChiTietSoLo>{string.Concat(rows.Select((r, i) => Row(r, i + 1).ToString(CultureInfo.InvariantCulture)))}</BangChiTietSoLo><tongCong>{total.ToString(CultureInfo.InvariantCulture)}</tongCong></{tag}>";
    }

    [Fact]
    public void HtkkFile_FormVersion_IsTheOneOfTheReturn_NotOfTheProgram()
        => Assert.Equal(("2032", "3.0.9", "11/2026"), TaxXmlReader.Read(Htkk("2032", "11/2026", "<ct21>0</ct21>")) is var x ? (x.FormId, x.Version, x.Period) : default);

    [Fact]
    public void HtkkVatReturn_ReadsIndicators_ButNotTheColumnsOfTheTaxAuthority()
    {
        var x = TaxXmlReader.Read(Htkk("2032", "11/2026", "<HHDVBRaChiuTSuat10><ct32>100</ct32><ct32_Cqt>7</ct32_Cqt><ct33>10</ct33><ct33_Cqt>7</ct33_Cqt><ct32_33_Ghichu/></HHDVBRaChiuTSuat10><ct32a>1</ct32a><ct32a_Cqt>7</ct32a_Cqt><ct40b>2</ct40b>"));
        Assert.Equal([("32", 100m), ("33", 10m), ("32A", 1m), ("40B", 2m)], x.Values.Select(v => (v.Key, v.Value)));
    }

    [Fact]
    public void HtkkCitReturn_ReadsTheTotalsWithoutDigits_AndTheIncomeAtTheStandardRate()
    {
        var x = TaxXmlReader.Read(Htkk("892", "2025", "<ctTen>5</ctTen><ctC7_thuNhap>70</ctC7_thuNhap><ctC7_tenThueSuat>Thuế suất 20%</ctC7_tenThueSuat><ctC7_thueSuat>20</ctC7_thueSuat><ctE>14</ctE><ctE1>14</ctE1><ctG>4</ctG><thueTNDN_tamnop_sxkd>4</thueTNDN_tamnop_sxkd><ctG2>4</ctG2><ctI>10</ctI><ctI1>10</ctI1>"));
        Assert.Equal([("C7", 70m), ("E", 14m), ("E1", 14m), ("G", 4m), ("G2", 4m), ("I", 10m), ("I1", 10m)], x.Values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => (v.Key, v.Value)));
    }

    [Fact]
    public async Task HtkkLossAppendix_IsComparedYearByYear_InItsOwnSection()
    {
        using var k = await SetupAsync();
        await k.S.Setup.UpdateCompanyProfileAsync(k.H.AdminId, k.H.CompanyId, "Công ty kiểm thử", "0101234567");
        var loss = await k.Cit.AddLossAsync(k.Maker, new(2023, 25_000_000, "QT 2023"));
        await k.Cit.UseLossAsync(k.Maker, new(loss, 2024, 5_000_000));
        await k.Cit.UseLossAsync(k.Maker, new(loss, 2026, 8_000_000));
        var d = await k.Tax.CreateAsync(k.Maker, new(Cit89, D(1, 1), D(12, 31)));
        string File(decimal used, decimal total) => Htkk("892", "2026", "<ctA1>0</ctA1>", "<PLuc_03_2_TNDN>"
            + LossSection("Lo_HDSXKD", total, (2021, 0, 0, 0, 0), (2022, 0, 0, 0, 0), (2023, 25_000_000, 5_000_000, used, 12_000_000), (2024, 0, 0, 0, 0), (2025, 0, 0, 0, 0))
            + LossSection("Lo_CNBDS", 0, (2021, 0, 0, 0, 0), (2022, 0, 0, 0, 0), (2023, 0, 0, 0, 0), (2024, 0, 0, 0, 0), (2025, 0, 0, 0, 0)) + "</PLuc_03_2_TNDN>");

        var same = Assert.Single((await k.Apx.CompareXmlAsync(k.Maker, d.Head.Id, File(8_000_000, 8_000_000))).Appendices);
        Assert.Equal("03-2/TNDN", same.Code);
        Assert.Empty(same.Differences);
        Assert.Empty(same.Warnings);                                                                  // năm không có lỗ là dòng in sẵn của mẫu, không phải dòng lệch

        var other = Assert.Single((await k.Apx.CompareXmlAsync(k.Maker, d.Head.Id, File(9_000_000, 9_000_000))).Appendices);
        Assert.Equal([("Tổng", "04", 1_000_000m), ("2023", "USED", 1_000_000m)], other.Differences.Select(l => (l.Row, l.Code, l.Difference)));
    }

    [Fact]
    public async Task HtkkLossAppendix_YearOnlyInTheFile_IsReported()
    {
        using var k = await SetupAsync();
        await k.S.Setup.UpdateCompanyProfileAsync(k.H.AdminId, k.H.CompanyId, "Công ty kiểm thử", "0101234567");
        await k.Cit.AddLossAsync(k.Maker, new(2023, 25_000_000, "QT 2023"));
        var d = await k.Tax.CreateAsync(k.Maker, new(Cit89, D(1, 1), D(12, 31)));
        var r = Assert.Single((await k.Apx.CompareXmlAsync(k.Maker, d.Head.Id, Htkk("892", "2026", "<ctA1>0</ctA1>", "<PLuc_03_2_TNDN>"
            + LossSection("Lo_HDSXKD", 0, (2023, 25_000_000, 0, 0, 25_000_000)) + LossSection("Lo_CNBDS", 3, (2023, 3, 0, 3, 0)) + "</PLuc_03_2_TNDN>"))).Appendices);
        Assert.Equal(["Dòng 2023 chỉ có trong tệp."], r.Warnings);                                    // lỗ bất động sản không lẫn sang lỗ sản xuất kinh doanh cùng năm
        Assert.Equal([("Tổng", "05", 3m)], r.Differences.Select(l => (l.Row, l.Code, l.Difference)));
    }

    [Theory]
    [InlineData("0", "1", "<coDieuChinhSoLieu>0</coDieuChinhSoLieu>")]        // tệp do HTKK kết xuất
    [InlineData("false", "true", "<ct15.1>0</ct15.1>")]                       // tệp kết xuất từ cổng thuế
    public void HtkkPeopleAppendix_ReadsEachPerson_AndTheTotals(string no, string yes, string extra)
    {
        string Person(int n, string small) => $"<BKeCTietCNhan id=\"ID_{n}\"><ct07>Người {n}</ct07><ct08>00{n}</ct08><nguoiVNSongNN_NguoiNN>{no}</nguoiVNSongNN_NguoiNN><ct09a_ma>01</ct09a_ma><ct09a_ten>Căn cước</ct09a_ten><ct09>00{n}</ct09><ct10>{yes}</ct10><ct12>{n * 100}</ct12>{extra}<ct22>{n}</ct22><ct27>{small}</ct27></BKeCTietCNhan>";
        var x = TaxXmlReader.Read(Htkk("953", "2025", "<ct16>2</ct16>", $"<PLuc_05_1_BK_QTT>{Person(1, no)}{Person(2, yes)}<ct28>300</ct28><ct38>3</ct38></PLuc_05_1_BK_QTT>"));
        var a = Assert.Single(x.Appendices);
        Assert.Equal("05-1/BK-QTT-TNCN", a.Code);
        Assert.Equal([(0, "Người 1", "100", "1"), (0, "Người 2", "200", "2")], a.Rows.Select(r => (r.Section!.Value, r.Cells["07"], r.Cells["12"], r.Cells["22"])));
        Assert.Equal([("28", 300m), ("38", 3m)], a.Values.Select(v => (v.Key, v.Value)));
    }

    [Fact]
    public void HtkkPeopleAppendix_WithOnePerson_IsStillARow()
        => Assert.Equal("Người 1", Assert.Single(Assert.Single(TaxXmlReader.Read(Htkk("953", "2025", "<ct16>1</ct16>", "<PLuc_05_1_BK_QTT><BKeCTietCNhan><ct07>Người 1</ct07><ct08>001</ct08><ct12>100</ct12></BKeCTietCNhan><ct28>100</ct28></PLuc_05_1_BK_QTT>")).Appendices).Rows).Cells["07"]);
}
