using System.Text.Json.Nodes;
using Hak.Application.Exchange;
using Hak.Application.Forms;
using Hak.Domain.Common;
using Hak.Domain.Forms;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Phần chi tiết của mẫu 01-LĐTL: nhập tay cho bảng lương đã nhận, hoặc đi cùng gói lương JSON (trường tùy chọn).</summary>
public partial class PayrollTests
{
    private static string Detailed(TestHost h, string id, Action<JsonObject>? payload, params JsonObject?[] details)
    {
        var employees = March();
        for (var i = 0; i < details.Length; i++) if (details[i] is { } d) employees[i]["details"] = d;
        var p = JsonNode.Parse(Package(h, id, "1", employees))!.AsObject();
        payload?.Invoke(p["payload"]!.AsObject());
        p.Remove("checksum"); p.Remove("auth");
        PackageCrypto.Seal(p, TestHost.ExchangeKeyId, h.ExchangeSecret);
        return p.ToJsonString();
    }

    [Fact]
    public async Task Import_WithDetails_CreatesTheConfirmedDetail_WithoutChangingTheVoucher()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var ctx = h.Approver with { Permissions = h.Approver.Permissions.Append(Permissions.SensitiveView).Append(Permissions.DataImport).Append(Permissions.VoucherCreate).ToHashSet() };
        var first = new JsonObject { ["grade"] = "Bậc 3/7", ["coefficient"] = "2.67", ["time_days"] = "24", ["time_amount"] = "8000000", ["piece_quantity"] = "120", ["piece_amount"] = "1500000", ["allowance"] = "500000", ["advance"] = "3000000" };

        // Tổng các khoản khác lương gộp: báo ngay lúc xem trước, không ghi gì.
        var wrong = await s.Payroll.ProcessAsync(ctx, Detailed(h, "pk-sai-01", null, new JsonObject { ["time_amount"] = "1" }), commit: false);
        Assert.Equal("INVALID", wrong.Outcome);
        Assert.Contains("khác lương gộp", wrong.Errors.Single().Message);
        wrong = await s.Payroll.ProcessAsync(ctx, Detailed(h, "pk-sai-2", null, new JsonObject { ["advance"] = "9000000" }), commit: true);
        Assert.Contains("lớn hơn thực lĩnh", wrong.Errors.Single().Message);
        Assert.Equal(0, await s.Db.PayrollSheets.CountAsync());

        var ok = await s.Payroll.ProcessAsync(ctx, Detailed(h, "pk-chi-tiet", p => p["leave_percent"] = "70", first), commit: true);
        Assert.Equal("CREATED", ok.Outcome);
        Assert.Equal("DUPLICATE", (await s.Payroll.ProcessAsync(ctx, Package(h, "pk-goi-cu", "1", March()), commit: false)).Outcome);   // cùng bảng lương, gói kiểu cũ
        var sheet = await s.Db.PayrollSheets.AsNoTracking().SingleAsync();
        var detail = (await s.Forms.ForSheetAsync(ctx, sheet.Id))!;
        Assert.Equal((FormRecordStatus.Confirmed, "70", "after"), (detail.Row.Status, detail.Values["leavePercent"], detail.Values["advanceMode"]));
        Assert.Equal(("Bậc 3/7", "10000000", "3000000"), (detail.Lines.Single()["grade"], detail.Lines.Single()["earned"], detail.Lines.Single()["advance"]));
        // Nợ chi phí (lương gộp và bảo hiểm doanh nghiệp chịu) và Nợ 334 các khoản khấu trừ vào lương.
        Assert.Equal(30_000_000m + 7_050_000m + 4_350_000m, (await s.Db.VoucherLines.Where(l => l.VoucherId == ok.VoucherId && l.Side == Domain.Vouchers.Side.Debit).Select(l => l.Amount).ToListAsync()).Sum());
    }

    [Fact]
    public async Task Detail_ByHand_OnlyPeopleOnTheSheet_OneInEffect_AndVoidingAllowsANewOne()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        var ctx = h.Approver with { Permissions = h.Approver.Permissions.Append(Permissions.SensitiveView).Append(Permissions.DataImport).Append(Permissions.VoucherCreate).ToHashSet() };
        Assert.Equal("CREATED", (await s.Payroll.ProcessAsync(ctx, Package(h, "pk-khong-chi-tiet", "1", March()), commit: true)).Outcome);
        var sheet = (await s.Db.PayrollSheets.AsNoTracking().SingleAsync()).Id;
        Assert.Null(await s.Forms.ForSheetAsync(ctx, sheet));   // gói cũ: không sinh chi tiết

        FormRecordInput In(Guid employee, string key, string value, string mode = "after") => new("01-LĐTL", new DateOnly(2026, 3, 31), null, null, null, null, sheet, null, new() { ["advanceMode"] = mode }, [new() { ["employee"] = employee.ToString(), [key] = value }]);
        var stranger = (await s.Setup.CreatePartnerAsync(h.Admin, "NV09", "Nhân viên 9", Domain.Catalog.PartnerRoles.Employee)).Id;
        var row = await s.Forms.SaveAsync(ctx, null, In(stranger, "timeDays", "1"));
        Assert.Contains("không có trong bảng lương", (await Assert.ThrowsAsync<DomainException>(() => s.Forms.ConfirmAsync(ctx, row.Id, row.RowVersion))).Message);
        Assert.Contains("đã có phần chi tiết", (await Assert.ThrowsAsync<DomainException>(() => s.Forms.SaveAsync(ctx, null, In(h.Partner["NV01"], "timeDays", "26")))).Message);
        s.Db.ChangeTracker.Clear();
        row = await s.Forms.SaveAsync(ctx, row.Id, In(h.Partner["NV01"], "advance", "1", "other") with { RowVersion = row.RowVersion });
        Assert.Contains("lớn hơn khoản khấu trừ khác", (await Assert.ThrowsAsync<DomainException>(() => s.Forms.ConfirmAsync(ctx, row.Id, row.RowVersion))).Message);
        await s.Forms.VoidAsync(ctx, row.Id, row.RowVersion, "Lập lại");
        row = await s.Forms.SaveAsync(ctx, null, In(h.Partner["NV01"], "timeDays", "26"));
        Assert.Equal(FormRecordStatus.Confirmed, (await s.Forms.ConfirmAsync(ctx, row.Id, row.RowVersion)).Status);
    }
}
