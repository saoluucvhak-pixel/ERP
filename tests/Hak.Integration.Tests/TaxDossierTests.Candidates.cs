using Hak.Application.Accounting;
using Hak.Application.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Màn chọn chứng từ nộp thuế: điều kiện "còn tiền chưa nối" phải áp trước giới hạn số dòng. Mọi mã tài khoản, số tiền là số thử.</summary>
public sealed partial class TaxDossierTests
{
    /// <summary>Một chứng từ chi tiền, mỗi dòng Nợ VATOUT một khoản; trả các dòng Nợ theo thứ tự dòng.</summary>
    private static async Task<List<Guid>> ManySlipsAsync(Kit k, int count, decimal each, DateOnly day)
    {
        var lines = Enumerable.Range(0, count).Select(_ => new VoucherLineInput(k.H.Acc["VATOUT"], Side.Debit, each)).ToList();
        lines.Add(new(k.H.Acc["BANK"], Side.Credit, each * count));
        var v = await k.H.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, day, day, "Nộp thuế nhiều khoản", lines));
        return await (from l in k.S.Db.JournalLines join e in k.S.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == v.Id && l.Side == Side.Debit orderby l.LineNo select l.Id).ToListAsync();
    }

    /// <summary>Lỗi P1-1: 500 dòng mới nhất đã nối hết, dòng cũ hơn còn 300.000 vẫn phải hiện với đúng số còn lại.</summary>
    [Fact]
    public async Task PaymentCandidates_OlderOpenLine_IsFound_WhenNewestLimitAreAllLinked()
    {
        using var k = await SetupAsync();
        await k.H.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, D(1, 2), D(1, 2), "Góp vốn", [new(k.H.Acc["BANK"], Side.Debit, 100_000_000), new(k.H.Acc["EQUITY"], Side.Credit, 100_000_000)]));
        var (old, _) = await k.PaySlip("VATOUT", 300_000, D(7, 1));
        var recent = await ManySlipsAsync(k, TaxObligationService.CandidateLimit, 1_000, D(7, 20));
        var obligation = await k.Obl.CreateAsync(k.Clerk, new("GTGT", "Thuế cơ sở thử", D(6, 1), D(6, 30), "NHIEU-DONG", DueDate: D(7, 20)));
        foreach (var line in recent) await k.Obl.PayAsync(k.Clerk, line, [new(obligation, 1_000)], null);

        var found = Assert.Single(await k.Obl.CandidatesAsync(k.Clerk, "GTGT", null, D(7, 1), D(7, 31)));
        Assert.Equal((old, 300_000m, 300_000m), (found.JournalLineId, found.Amount, found.Available));
    }

    /// <summary>Mốc N−1, N, N+1 dòng còn tiền; nhiều dòng cùng ngày cùng chứng từ trả cùng thứ tự ở mọi lần gọi; nối một phần thì còn đúng phần dư.</summary>
    [Theory, InlineData(-1), InlineData(0), InlineData(1)]
    public async Task PaymentCandidates_AtTheLimit_AreStable_AndKeepPartialRemainders(int delta)
    {
        using var k = await SetupAsync();
        await k.H.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, D(1, 2), D(1, 2), "Góp vốn", [new(k.H.Acc["BANK"], Side.Debit, 100_000_000), new(k.H.Acc["EQUITY"], Side.Credit, 100_000_000)]));
        var count = TaxObligationService.CandidateLimit + delta;
        var lines = await ManySlipsAsync(k, count, 1_000, D(7, 20));
        var obligation = await k.Obl.CreateAsync(k.Clerk, new("GTGT", "Thuế cơ sở thử", D(6, 1), D(6, 30), "MOC", DueDate: D(7, 20)));
        await k.Obl.PayAsync(k.Clerk, lines[0], [new(obligation, 400)], null);          // nối một phần

        var first = await k.Obl.CandidatesAsync(k.Clerk, "GTGT", null, D(7, 1), D(7, 31));
        var again = await k.Obl.CandidatesAsync(k.Clerk, "GTGT", null, D(7, 1), D(7, 31));
        Assert.Equal(Math.Min(count, TaxObligationService.CandidateLimit), first.Count);
        Assert.Equal(first.Select(c => c.JournalLineId), again.Select(c => c.JournalLineId));
        Assert.Equal(first.Count, first.Select(c => c.JournalLineId).Distinct().Count());
        Assert.All(first, c => Assert.True(c.Available > 0));
        if (first.FirstOrDefault(c => c.JournalLineId == lines[0]) is { } partial) Assert.Equal(600m, partial.Available);
    }

    /// <summary>Không có dòng nào còn tiền thì trả rỗng thật.</summary>
    [Fact]
    public async Task PaymentCandidates_AllLinked_IsTrulyEmpty()
    {
        using var k = await SetupAsync();
        await k.H.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, D(1, 2), D(1, 2), "Góp vốn", [new(k.H.Acc["BANK"], Side.Debit, 100_000_000), new(k.H.Acc["EQUITY"], Side.Credit, 100_000_000)]));
        var lines = await ManySlipsAsync(k, 3, 1_000, D(7, 20));
        var obligation = await k.Obl.CreateAsync(k.Clerk, new("GTGT", "Thuế cơ sở thử", D(6, 1), D(6, 30), "HET", DueDate: D(7, 20)));
        foreach (var line in lines) await k.Obl.PayAsync(k.Clerk, line, [new(obligation, 1_000)], null);
        Assert.Empty(await k.Obl.CandidatesAsync(k.Clerk, "GTGT", null, D(7, 1), D(7, 31)));
    }
}
