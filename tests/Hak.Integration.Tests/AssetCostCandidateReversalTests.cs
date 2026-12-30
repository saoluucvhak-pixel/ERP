using Hak.Application.Accounting;
using Hak.Application.Assets;
using Hak.Application.Security;
using Hak.Domain.Assets;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>
/// N2 của đợt rà soát (anh duyệt 30/12/2026): bút toán chọn làm nguyên giá không gồm chứng từ đảo và chứng từ đã bị đảo. Trước đây đảo một phát sinh Có tài khoản tài sản
/// sinh ra dòng Nợ hiện như một khoản mua, gán được làm nguyên giá. Số liệu giả.
/// </summary>
public class AssetCostCandidateReversalTests
{
    private static DateOnly D(int m, int d) => new(2026, m, d);

    [Fact]
    public async Task CostCandidates_LeaveOutReversalsAndReversedVouchers()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        foreach (var code in new[] { "FA", "FA_ACC", "DEP_EXP" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code)).Id;
        var boss = h.Admin with { Permissions = new HashSet<string>([.. h.Admin.Permissions, .. h.Preparer.Permissions, .. h.Approver.Permissions, Permissions.AssetManage, Permissions.ReportView]) };
        Task<Voucher> Post(string what, decimal amount, Side faSide) => h.PostedAsync(s, new VoucherInput(VoucherTypes.General, D(1, 5), D(1, 5), what,
            [new VoucherLineInput(h.Acc["FA"], faSide, amount), new VoucherLineInput(h.Acc["AP"], faSide == Side.Debit ? Side.Credit : Side.Debit, amount, h.Partner["NCC01"])]));

        var bought = await Post("Mua máy", 10_000_000, Side.Debit);
        var returned = await Post("Trả bớt phụ kiện", 5_000_000, Side.Credit);
        var undoReturn = await s.Engine.ReverseAsync(h.Approver, returned.Id, D(1, 10), "Ghi nhầm");      // chứng từ đảo có dòng Nợ FA 5 triệu
        var wrong = await Post("Mua nhầm", 7_000_000, Side.Debit);
        await s.Engine.ReverseAsync(h.Approver, wrong.Id, D(1, 11), "Không mua");                         // chứng từ gốc đã bị đảo

        var candidates = await s.Assets.CostCandidatesAsync(boss, h.Acc["FA"]);
        var only = Assert.Single(candidates);
        Assert.Equal((bought.Number, 10_000_000m), (only.VoucherNumber, only.LineAmount));

        // Máy chủ cũng từ chối gán dòng của chứng từ đảo.
        var reversalLine = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id
                                  where e.VoucherId == undoReturn.Id && l.AccountId == h.Acc["FA"] select l.Id).SingleAsync();
        var input = new AssetInput("TS01", "Máy", AssetClass.FixedAsset, h.Acc["FA"], h.Acc["FA_ACC"], h.Acc["DEP_EXP"], ProrationPolicy.FullMonth, 0, 60, D(1, 2), [new AssetCostSourceInput(reversalLine, 5_000_000)]);
        var e2 = await Assert.ThrowsAsync<DomainException>(() => s.Assets.CreateAsync(h.Preparer, input));
        Assert.Equal(ErrorCodes.AssetCostMismatch, e2.Code);
    }
}
