using Hak.Application.Assets;
using Hak.Application.Printing;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

public partial class AssetTests
{
    /// <summary>06-TSCĐ: tháng này = tháng trước + tăng − giảm ở mọi cột, kể cả khi đổi nơi chịu chi phí; bằng số khấu hao đã ghi sổ; công cụ không lẫn vào.</summary>
    [Fact]
    public async Task DepreciationForm_BridgesTheTwoMonths_AndTiesToTheLedger()
    {
        using var h = await HostAsync();
        using var s = h.NewScope();
        h.Acc["EXP_B"] = (await s.Setup.CreateAccountAsync(h.Admin, "EXP_B", "Chi phí bộ phận B (mã thử)")).Id;
        var a = await ActiveAsync(h, s, FixedAsset(h, "MAY1", await BuyAsync(h, s, "FA", 60_000_000, new(2026, 1, 5)), 60_000_000, new(2026, 1, 5)));
        var b = await ActiveAsync(h, s, FixedAsset(h, "MAY2", await BuyAsync(h, s, "FA", 120_000_000, new(2026, 2, 3)), 120_000_000, new(2026, 2, 3)));
        await ActiveAsync(h, s, new AssetInput("CC1", "Dụng cụ", AssetClass.Tool, h.Acc["PREPAID"], null, h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 12, new(2026, 1, 5),
            [new AssetCostSourceInput(await BuyAsync(h, s, "PREPAID", 12_000_000, new(2026, 1, 5)), 12_000_000)]));
        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 1));

        var jan = await s.VoucherForms.DepreciationAsync(h.Auditor, new(2026, 1, 20));
        Assert.Equal((true, 0m, 1_000_000m, 0m, 1_000_000m), (jan.HasRun, jan.Previous.Amount, jan.Increase.Amount, jan.Decrease.Amount, jan.Current.Amount));
        Assert.False((await s.VoucherForms.DepreciationAsync(h.Auditor, new(2026, 2, 1))).HasRun);

        await s.Assets.SetExpenseSplitsAsync(h.Preparer, a.Id, [new(h.Acc["DEP_EXP"], "Xưởng", 40), new(h.Acc["EXP_B"], "Kho", 60)]);
        await s.Assets.RunAsync(h.Approver, await PeriodAsync(h, s, 2));
        var feb = await s.VoucherForms.DepreciationAsync(h.Auditor, new(2026, 2, 28));
        Assert.Equal((60_000_000m, 120_000_000m, 0m, 180_000_000m), (feb.Previous.Cost, feb.Increase.Cost, feb.Decrease.Cost, feb.Current.Cost));
        Assert.Equal((1_000_000m, 3_000_000m), (feb.Previous.Amount, feb.Current.Amount));
        foreach (var c in feb.Columns)
        {
            static decimal At(DepreciationFormRow r, string key) => r.Parts.GetValueOrDefault(key);
            Assert.Equal(At(feb.Current, c.Key), At(feb.Previous, c.Key) + At(feb.Increase, c.Key) - At(feb.Decrease, c.Key));
        }
        Assert.Equal(feb.Current.Amount, feb.Current.Parts.Values.Sum());
        Assert.Equal(-4_000_000m, await BalanceAsync(s, h.Acc["FA_ACC"]));   // tháng 1 cộng tháng 2
        Assert.Equal(600_000m, feb.Current.Parts[feb.Columns.Single(c => c.Name == "Kho").Key]);

        // Công cụ phân bổ trong tháng nằm ở bảng 07-VT, cột trả trước.
        var tools = await s.VoucherForms.MaterialsAsync(h.Auditor, new(2026, 2, 1));
        Assert.Equal(("PREPAID", true), (tools.Columns.Single().Code, tools.Columns.Single().Prepaid));
        Assert.Equal(1_000_000m, tools.Rows.Single().Amounts.Values.Single());

        // Hủy lần chạy thì số của tháng không còn trên bảng.
        await s.Assets.ReverseRunAsync(h.Approver, (await s.Db.DepreciationRuns.SingleAsync(r => r.PeriodStart == new DateOnly(2026, 2, 1) && r.Status == DepreciationRunStatus.Active)).Id, "Chạy nhầm");
        Assert.Equal(0m, (await s.VoucherForms.DepreciationAsync(h.Auditor, new(2026, 2, 1))).Current.Amount);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.VoucherForms.DepreciationAsync(h.Auditor with { Permissions = new HashSet<string> { Permissions.VoucherView } }, new(2026, 2, 1))));
        Assert.NotEqual(a.Id, b.Id);
    }
}
