using Hak.Application.Accounting;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Hak.Integration.Tests;

/// <summary>
/// Tổng Nợ lưu sẵn trên chứng từ (Phase65, 28/12/2026, chị duyệt migration tăng tốc tìm theo số tiền): cột luôn bằng tổng bên Nợ của các dòng,
/// khóa khi chứng từ đã ghi sổ ở cả hai CSDL, migration điền đúng số cho chứng từ cũ, và tìm theo số tiền cho đúng kết quả như cộng từ dòng.
/// Chạy trên SQLite và PostgreSQL (HAK_TEST_PG).
/// </summary>
public class VoucherTotalsTests
{
    private static readonly DateOnly D = new(2026, 3, 10);

    /// <summary>Chứng từ nào có tổng lưu sẵn khác tổng Nợ cộng từ dòng (rỗng = khớp hết).</summary>
    internal static async Task<List<string>> MismatchesAsync(HakDbContext db)
    {
        var lines = await db.VoucherLines.AsNoTracking().Where(l => l.Side == Side.Debit).Select(l => new { l.VoucherId, l.Amount }).ToListAsync();
        var sums = lines.GroupBy(l => l.VoucherId).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));
        return (await db.Vouchers.AsNoTracking().Select(v => new { v.Id, v.Number, v.TotalDebitStored }).ToListAsync())
            .Where(v => v.TotalDebitStored != sums.GetValueOrDefault(v.Id)).Select(v => $"{v.Number}: lưu {v.TotalDebitStored}, dòng {sums.GetValueOrDefault(v.Id)}").ToList();
    }

    private static async Task<decimal> StoredAsync(TestHost h, Guid id)
    {
        using var s = h.NewScope();
        return await s.Db.Vouchers.AsNoTracking().Where(v => v.Id == id).Select(v => v.TotalDebitStored).SingleAsync();
    }

    [Fact]
    public async Task StoredTotal_FollowsLines_ThroughEditPostReverse_AndIsFrozenOncePosted()
    {
        using var h = await TestHost.CreateAsync();
        Guid id;
        using (var s = h.NewScope()) id = (await s.Engine.CreateDraftAsync(h.Preparer, h.Sale(100))).Id;
        Assert.Equal(100m, await StoredAsync(h, id));

        using (var s = h.NewScope())
        {
            var v = await s.Db.Vouchers.AsNoTracking().SingleAsync(x => x.Id == id);
            await s.Engine.UpdateDraftAsync(h.Preparer, id, v.RowVersion, h.Sale(251m));
        }
        Assert.Equal(251m, await StoredAsync(h, id));

        // Thêm, sửa, xóa dòng mà không nạp chứng từ: vẫn tính lại đủ, kể cả các dòng trong CSDL chưa nạp.
        var extra = Ids.New();
        using (var s = h.NewScope())
        {
            s.Db.VoucherLines.Add(new VoucherLine { Id = extra, VoucherId = id, CompanyId = h.CompanyId, LineNo = 90, AccountId = h.Acc["CASH"], Side = Side.Debit, Amount = 7 });
            s.Db.VoucherLines.Add(new VoucherLine { Id = Ids.New(), VoucherId = id, CompanyId = h.CompanyId, LineNo = 91, AccountId = h.Acc["REV"], Side = Side.Credit, Amount = 7 });
            await s.Db.SaveChangesAsync();
        }
        Assert.Equal(258m, await StoredAsync(h, id));
        using (var s = h.NewScope())
        {
            (await s.Db.VoucherLines.SingleAsync(l => l.Id == extra)).Amount = 9;
            await s.Db.SaveChangesAsync();
        }
        Assert.Equal(260m, await StoredAsync(h, id));
        using (var s = h.NewScope())
        {
            s.Db.VoucherLines.RemoveRange(s.Db.VoucherLines.Where(l => l.VoucherId == id && l.LineNo >= 90));
            await s.Db.SaveChangesAsync();
        }
        Assert.Equal(251m, await StoredAsync(h, id));

        Guid reversal;
        using (var s = h.NewScope())
        {
            await s.Engine.SubmitAsync(h.Preparer, id);
            await s.Engine.ApproveAsync(h.Approver, id);
            await s.Engine.PostAsync(h.Approver, id);
            reversal = (await s.Engine.ReverseAsync(h.Approver, id, D, "Nhập sai")).Id;
        }
        Assert.Equal(251m, await StoredAsync(h, id));
        Assert.Equal(251m, await StoredAsync(h, reversal));

        // Lớp CSDL: chứng từ đã ghi sổ, đã đảo không sửa được cột tổng, kể cả bằng câu lệnh trực tiếp.
        using (var s = h.NewScope())
        {
            foreach (var vid in new[] { id, reversal })
            {
                var e = await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync($"UPDATE vouchers SET total_debit_stored = total_debit_stored + 10000 WHERE id = {h.SqlGuidLiteral(vid)}"));
                Assert.Contains("LEDGER_IMMUTABLE", e.ToString());
            }
            Assert.Empty(await MismatchesAsync(s.Db));
            await LedgerInvariants.AssertAsync(s.Db);
        }
    }

    [Fact]
    public async Task Migration_FillsStoredTotal_ForExistingVouchers_PostedReversedAndDraft()
    {
        using var h = await TestHost.CreateAsync();
        using (var s = h.NewScope())
        {
            var posted = await h.PostedAsync(s, h.Sale(1_234m));
            await h.PostedAsync(s, h.Sale(900));
            await s.Engine.ReverseAsync(h.Approver, posted.Id, D, "Nhập sai");
            await s.Engine.CreateDraftAsync(h.Preparer, new VoucherInput(VoucherTypes.General, D, D, "Nhiều dòng",
            [
                new VoucherLineInput(h.Acc["AR"], Side.Debit, 300, h.Partner["KH01"]),
                new VoucherLineInput(h.Acc["CASH"], Side.Debit, 200),
                new VoucherLineInput(h.Acc["REV"], Side.Credit, 500),
            ]));
        }
        using (var s = h.NewScope())
        {
            var migrator = s.Db.GetService<IMigrator>();
            var all = s.Db.Database.GetMigrations().ToList();
            var before = all[all.FindIndex(m => m.EndsWith("_Phase65VoucherDebitTotal", StringComparison.Ordinal)) - 1];
            await migrator.MigrateAsync(before);       // xóa cột, như CSDL đang dùng trước bản này
            await migrator.MigrateAsync();             // thêm cột và điền số từ dòng chứng từ
        }
        using (var s = h.NewScope())
        {
            Assert.Empty(await MismatchesAsync(s.Db));
            var stored = await s.Db.Vouchers.AsNoTracking().Select(v => v.TotalDebitStored).ToListAsync();
            Assert.Equal([500m, 900m, 1_234m, 1_234m], stored.Order().ToList());   // nháp nhiều dòng, ghi sổ, ghi sổ rồi đảo, chứng từ đảo
            // Sau migration, chứng từ cũ vẫn khóa như trước và cột tổng khóa theo.
            var postedId = await s.Db.Vouchers.Where(v => v.Status == VoucherStatus.Posted).Select(v => v.Id).FirstAsync();
            var e = await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync($"UPDATE vouchers SET total_debit_stored = 1 WHERE id = {h.SqlGuidLiteral(postedId)}"));
            Assert.Contains("LEDGER_IMMUTABLE", e.ToString());
        }
    }

    [Fact]
    public async Task AmountSearch_FindsExactlyWhatLineSumsFind()
    {
        using var h = await TestHost.CreateAsync();
        var amounts = new[] { 50m, 100m, 150m, 199m, 200m, 300m, 301m, 750m, 1_000_000m };
        using (var s = h.NewScope())
        {
            var i = 0;
            foreach (var a in amounts)
            {
                var input = i % 3 == 0
                    ? h.Sale(a)
                    : new VoucherInput(VoucherTypes.General, D, D, i % 2 == 0 ? "Bán dăm keo" : "Thu tiền",
                    [
                        new VoucherLineInput(h.Acc["AR"], Side.Debit, a - 10, h.Partner["KH01"]),
                        new VoucherLineInput(h.Acc["CASH"], Side.Debit, 10),
                        new VoucherLineInput(h.Acc["REV"], Side.Credit, a),
                    ]);
                if (i % 2 == 0) await h.PostedAsync(s, input); else await s.Engine.CreateDraftAsync(h.Preparer, input);
                i++;
            }
        }
        using var q = h.NewScope();
        var ordered = q.Db.Vouchers.AsNoTracking().Where(v => v.CompanyId == h.CompanyId).OrderBy(v => v.PostingDate).ThenBy(v => v.Number).ThenBy(v => v.Id);
        var rows = await ordered.Select(v => new { v.Id, v.Number, v.Description, Debits = v.Lines.Where(l => l.Side == Side.Debit).Select(l => l.Amount).ToList() }).AsSplitQuery().ToListAsync();
        foreach (var text in new[] { ">150", ">=200", "<200", "<=199", "=300", "300", "!=300", "100..300", ">100 <1000", ">300 OR <100", "-(>200)", "ban >100", "keo !=750", ">1tr", ">=1tr", "(>100 thu) OR =50" })
        {
            var find = ListSearch.Parse(text, VoucherSearch.Fields).ThrowIfInvalid();
            var expected = rows.Where(v => find.Matches(v.Number, [v.Description], v.Debits.Sum())).Select(v => v.Id).ToList();
            Assert.True(expected.SequenceEqual(await VoucherSearch.FindIdsAsync(q.Db, h.CompanyId, ordered, find)), $"Truy vấn \"{text}\" cho kết quả khác cách cộng từ dòng");
        }
        // Có trường tk: thì đi đường đọc dòng; số tiền vẫn là tổng Nợ của cả chứng từ.
        var cashOnes = rows.Where(v => v.Debits.Count == 2 && v.Debits.Sum() > 200).Select(v => v.Id).ToList();
        var byLines = await VoucherSearch.FindIdsAsync(q.Db, h.CompanyId, ordered, ListSearch.Parse("tk:CASH >200", VoucherSearch.Fields).ThrowIfInvalid());
        Assert.Equal(cashOnes, byLines);
    }
}
