using Hak.Application.Fx;
using Hak.Application.Setup;
using Hak.Domain.Common;
using Hak.Domain.Fx;
using Hak.Domain.Trade;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Danh mục đơn vị tính và bảng tỷ giá (rà soát nhập liệu giai đoạn 2, chị duyệt 28/12/2026). Số liệu giả.</summary>
public class UnitsFxQuotesTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    [Fact]
    public async Task UnitCatalog_ChecksNewItems_KeepsOldSpellingsUntilConfirmed_AndFactorsStayPerItem()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        h.Acc["INV"] = (await s.Setup.CreateAccountAsync(h.Admin, "INV", "Hàng tồn kho (thử)")).Id;
        var units = new UnitService(s.Db, s.Audit, h.Clock);

        // Chưa khai danh mục: vật tư ghi đơn vị tự do như cũ.
        var oldUpper = await s.Stock.CreateItemAsync(h.Admin, "CU1", "Hàng cũ ghi Tấn", "Tấn", "INV");
        var oldShort = await s.Stock.CreateItemAsync(h.Admin, "CU2", "Hàng cũ ghi T", "T", "INV");

        await units.SaveAsync(h.Admin, null, new("tấn", "Tấn (1.000 kg)"));
        await units.SaveAsync(h.Admin, null, new("cái", "Cái"));
        var thung = await units.SaveAsync(h.Admin, null, new("thùng", "Thùng"));
        Assert.Equal(ErrorCodes.DuplicateCode, await CodeOf(() => units.SaveAsync(h.Admin, null, new("TẤN", "trùng khi bỏ hoa thường"))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => units.SaveAsync(h.Admin, thung.Id, new("hộp", "Thùng"))));   // mã không đổi
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => units.SaveAsync(h.Auditor, null, new("hộp", "Hộp"))));

        // Đã có danh mục: vật tư mới phải dùng mã trong danh mục; gõ khác hoa thường được đưa về đúng mã.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Stock.CreateItemAsync(h.Admin, "M1", "Hàng mới", "kg", "INV")));
        Assert.Equal("tấn", (await s.Stock.CreateItemAsync(h.Admin, "M2", "Hàng mới", "Tấn", "INV")).Unit);

        // Cùng mã "thùng", hệ số theo từng vật tư: thùng A = 12 cái, thùng B = 24 cái.
        var a = await s.Stock.CreateItemAsync(h.Admin, "A", "Hàng A", "cái", "INV");
        var b = await s.Stock.CreateItemAsync(h.Admin, "B", "Hàng B", "cái", "INV");
        await s.Stock.SetItemAltUnitAsync(h.Admin, a.Id, "thùng", 12);
        await s.Stock.SetItemAltUnitAsync(h.Admin, b.Id, "Thùng", 24);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Stock.SetItemAltUnitAsync(h.Admin, a.Id, "lốc", 6)));
        var ab = await s.Db.Items.AsNoTracking().Where(i => i.Id == a.Id || i.Id == b.Id).OrderBy(i => i.Code).Select(i => new { i.AltUnit, i.AltFactor }).ToListAsync();
        Assert.Equal([("thùng", (decimal?)12m), ("thùng", (decimal?)24m)], ab.Select(x => (x.AltUnit, x.AltFactor)).ToList());

        // Thống kê: "Tấn" đọc giống "tấn" nên cùng nhóm; "T" chưa có trong danh mục. Không tự gộp gì.
        var usage = await units.UsageAsync(h.Auditor);
        var tan = Assert.Single(usage.Groups, g => g.Key == "tan");
        Assert.Equal(["Tấn", "tấn"], tan.Spellings.Select(x => x.Text).ToList());
        Assert.Equal("tấn", tan.Suggested);
        Assert.Contains(usage.Groups, g => g.Spellings.Any(x => x.Text == "T" && !x.InCatalog));
        Assert.Equal("Tấn", (await s.Db.Items.AsNoTracking().FirstAsync(i => i.Id == oldUpper.Id)).Unit);

        // Người dùng xác nhận gộp: số vật tư đã xem phải khớp; chỉ đổi chữ đơn vị của đúng cách ghi đó.
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => units.MapAsync(h.Admin, "Tấn", "tấn", 2)));
        var r = await units.MapAsync(h.Admin, "Tấn", "tấn", 1);
        Assert.Equal((1, 0), (r.MainItems, r.AltItems));
        Assert.Equal("tấn", (await s.Db.Items.AsNoTracking().FirstAsync(i => i.Id == oldUpper.Id)).Unit);
        Assert.Equal("T", (await s.Db.Items.AsNoTracking().FirstAsync(i => i.Id == oldShort.Id)).Unit);
    }

    [Fact]
    public async Task FxQuotes_SuggestBuyForSales_SellForPurchases_FromTheLatestDayNotAfterTheInvoice()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var fx = new FxQuoteService(s.Db, s.Audit, h.Clock);
        await fx.SaveAsync(h.Admin, new("USD", new(2026, 3, 1), "Vietcombank", FxQuoteKind.Buy, 25_000));
        await fx.SaveAsync(h.Admin, new("USD", new(2026, 3, 1), "Vietcombank", FxQuoteKind.Sell, 25_300));
        await fx.SaveAsync(h.Admin, new("usd", new(2026, 3, 2), "BIDV", FxQuoteKind.Buy, 25_050));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.SaveAsync(h.Admin, new("VND", new(2026, 3, 1), "Vietcombank", FxQuoteKind.Buy, 1))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.SaveAsync(h.Admin, new("USD", new(2026, 3, 1), "Vietcombank", FxQuoteKind.Buy, 0))));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => fx.SaveAsync(h.Auditor, new("USD", new(2026, 3, 1), "Vietcombank", FxQuoteKind.Buy, 25_000))));

        var sale = await fx.SuggestAsync(h.Auditor, "USD", new(2026, 3, 1), InvoiceKind.Sales);
        Assert.Equal((FxQuoteKind.Buy, 25_000m, "Vietcombank"), (sale.Kind, Assert.Single(sale.Quotes).ExchangeRate, sale.Quotes[0].Source));
        var later = await fx.SuggestAsync(h.Auditor, "USD", new(2026, 3, 5), InvoiceKind.Sales);
        Assert.Equal((new DateOnly(2026, 3, 2), 25_050m), (later.AsOf, Assert.Single(later.Quotes).ExchangeRate));
        var buy = await fx.SuggestAsync(h.Auditor, "USD", new(2026, 3, 5), InvoiceKind.Purchase);
        Assert.Equal((FxQuoteKind.Sell, 25_300m), (buy.Kind, Assert.Single(buy.Quotes).ExchangeRate));
        Assert.Empty((await fx.SuggestAsync(h.Auditor, "USD", new(2026, 2, 28), InvoiceKind.Sales)).Quotes);   // chưa có tỷ giá trước ngày đó: không lấy loại khác thay

        // Lưu lại cùng ngày, nguồn, loại là sửa số, không thêm dòng; xóa được, có kiểm phiên bản.
        await fx.SaveAsync(h.Admin, new("USD", new(2026, 3, 1), "Vietcombank", FxQuoteKind.Buy, 25_010));
        var list = await fx.ListAsync(h.Auditor, "USD", null, null);
        Assert.Equal(3, list.Count);
        var vcb = list.Single(x => x.Source == "Vietcombank" && x.Kind == FxQuoteKind.Buy);
        Assert.Equal(25_010m, vcb.ExchangeRate);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => fx.DeleteAsync(h.Admin, vcb.Id, vcb.RowVersion - 1)));
        await fx.DeleteAsync(h.Admin, vcb.Id, vcb.RowVersion);
        Assert.Equal(2, (await fx.ListAsync(h.Auditor, null, null, null)).Count);
    }
}
