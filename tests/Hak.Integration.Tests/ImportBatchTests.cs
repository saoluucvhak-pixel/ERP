using Hak.Application.Setup;
using Hak.Domain.Common;
using Hak.Domain.Organization;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>ERP-10 đợt C: lô nhập chứng từ, duyệt theo lô có xem trước, máy chủ kiểm lại phạm vi, chạy lại phần chưa xong mà không ghi sổ hai lần.</summary>
public class ImportBatchTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static VoucherImportRow[] Pair(string key, string date = "2026-01-05", string amount = "100000") =>
        [new(2, key, date, key, "Thử", "EXP", Debit: amount), new(3, key, date, key, null, "EQUITY", Credit: amount)];

    private static async Task<Guid> Batch(Scope s, Hak.Application.Security.SessionContext who, params VoucherImportRow[][] vouchers)
    {
        var r = await s.CatalogImport.ImportVouchersAsync(who, vouchers.SelectMany(x => x).Select((x, i) => x with { Line = i + 2 }).ToList(), true, new("so-cai.xlsx", "Mới"));
        Assert.True(r.Committed, string.Join(" | ", r.Issues.Select(i => i.Message)));
        return r.BatchId!.Value;
    }

    private static Task<int> Journals(Scope s) => s.Db.JournalEntries.CountAsync();

    [Fact]
    public async Task TwoBatches_TwoPeople_ActionOnOneBatch_LeavesTheOther()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var oldBatch = await Batch(s, h.Preparer, Pair("OLD"));
        var second = (await s.Setup.CreateUserAsync(h.AdminId, "ketoan2", "Kế toán thứ hai", TestHost.Password)).Id;
        await s.Setup.GrantRoleAsync(h.AdminId, second, h.CompanyId, "GL_ACCOUNTANT");
        var other = await s.Auth.ResolveContextAsync(second, h.CompanyId);
        var newBatch = await Batch(s, other, Pair("NEW"));
        var view = await s.CatalogImport.ListImportBatchesAsync(h.Auditor);
        Assert.Equal([(newBatch, "so-cai.xlsx", 1), (oldBatch, "so-cai.xlsx", 1)], view.Select(b => (b.Id, b.FileName!, b.VoucherCount)));

        // Lô của người khác: người lập không gửi duyệt hộ được.
        Assert.Equal(0, (await s.CatalogImport.PreviewImportedAsync(h.Preparer, new(newBatch), ImportAction.Submit)).Count);
        var p = await s.CatalogImport.PreviewImportedAsync(h.Preparer, new(oldBatch), ImportAction.Submit);
        Assert.Equal((1, 100_000m, new DateOnly(2026, 1, 5)), (p.Count, p.Total, p.From!.Value));
        Assert.Equal(1, (await s.CatalogImport.SubmitImportedAsync(h.Preparer, new(oldBatch), p.Fingerprint)).Done);
        await s.CatalogImport.SubmitImportedAsync(other, new(newBatch));

        var approve = await s.CatalogImport.PreviewImportedAsync(h.Approver, new(oldBatch), ImportAction.ApproveAndPost);
        var done = await s.CatalogImport.ApproveAndPostImportedAsync(h.Approver, new(oldBatch), approve.Fingerprint);
        Assert.Equal(("OLD", "posted"), (await s.Db.Vouchers.Where(v => v.Id == done.Items![0].Id).Select(v => v.SourceId).SingleAsync(), done.Items![0].Outcome));
        Assert.Equal(VoucherStatus.Submitted, await s.Db.Vouchers.Where(v => v.SourceId == "NEW").Select(v => v.Status).SingleAsync());
    }

    [Fact]
    public async Task CompanyWide_MustBeChosenExplicitly_AndAStaleFingerprintIsRefused()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var batch = await Batch(s, h.Preparer, Pair("A1"), Pair("A2"));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.CatalogImport.PreviewImportedAsync(h.Preparer, new(), ImportAction.Submit)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.CatalogImport.PreviewImportedAsync(h.Preparer, new(batch, true), ImportAction.Submit)));
        Assert.Equal(2, (await s.CatalogImport.PreviewImportedAsync(h.Preparer, new(AllCompany: true), ImportAction.Submit)).Count);
        var p = await s.CatalogImport.PreviewImportedAsync(h.Preparer, new(batch), ImportAction.Submit);
        var a1 = await s.Db.Vouchers.Where(v => v.SourceId == "A1").Select(v => v.Id).SingleAsync();
        await s.Engine.SubmitAsync(h.Preparer, a1);                     // có người gửi duyệt A1 ở máy khác sau lúc xem trước
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.CatalogImport.SubmitImportedAsync(h.Preparer, new(batch), p.Fingerprint)));
        Assert.Equal(VoucherStatus.Draft, await s.Db.Vouchers.Where(v => v.SourceId == "A2").Select(v => v.Status).SingleAsync());
    }

    [Fact]
    public async Task ApprovedButNotPosted_IsResumed_PostedOnce_AndARepeatRunDoesNothing()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var batch = await Batch(s, h.Preparer, Pair("K1"), Pair("K2"));
        await s.CatalogImport.SubmitImportedAsync(h.Preparer, new(batch));
        var k1 = await s.Db.Vouchers.Where(v => v.SourceId == "K1").Select(v => v.Id).SingleAsync();
        await s.Engine.ApproveAsync(h.Approver, k1);                     // duyệt xong thì mất kết nối trước bước ghi sổ
        var before = await Journals(s);
        var p = await s.CatalogImport.PreviewImportedAsync(h.Approver, new(batch), ImportAction.ApproveAndPost);
        Assert.Equal(new Dictionary<string, int> { ["Approved"] = 1, ["Submitted"] = 1 }, p.Statuses.OrderBy(x => x.Key).ToDictionary());
        var r = await s.CatalogImport.ApproveAndPostImportedAsync(h.Approver, new(batch), p.Fingerprint);
        Assert.Equal((2, 0), (r.Done, r.Failures.Count));
        Assert.Equal(before + 2, await Journals(s));
        var again = await s.CatalogImport.ApproveAndPostImportedAsync(h.Approver, new(batch));
        Assert.Equal((0, 0), (again.Done, again.Items!.Count));
        Assert.Equal(before + 2, await Journals(s));
    }

    [Fact]
    public async Task LockedPeriod_IsListed_AsApproveFailed_ThenRerunFinishesOnlyTheRest()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        var batch = await Batch(s, h.Preparer, Pair("JAN", "2026-01-05"), Pair("FEB", "2026-02-05"));
        await s.CatalogImport.SubmitImportedAsync(h.Preparer, new(batch));
        await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.PeriodNo == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, PeriodStatus.Locked));
        var r = await s.CatalogImport.ApproveAndPostImportedAsync(h.Approver, new(batch));
        var keys = await s.Db.Vouchers.Where(v => r.Items!.Select(i => i.Id).Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.SourceId!);   // một truy vấn: DbContext không chạy song song
        Assert.Equal([("FEB", "posted"), ("JAN", "approve_failed")], r.Items!.Select(i => (keys[i.Id], i.Outcome)).OrderBy(x => x.Item1));
        Assert.Equal(VoucherStatus.Submitted, await s.Db.Vouchers.Where(v => v.SourceId == "JAN").Select(v => v.Status).SingleAsync());
        await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.PeriodNo == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, PeriodStatus.Open));
        var rerun = await s.CatalogImport.ApproveAndPostImportedAsync(h.Approver, new(batch));
        Assert.Equal(1, rerun.Done);
        Assert.Equal(2, await s.Db.Vouchers.CountAsync(v => v.SourceSystem == CatalogImportService.ImportSource && v.Status == VoucherStatus.Posted));
    }

    [Fact]
    public async Task SourceKeys_StayUnique_AcrossBatches()
    {
        using var h = await TestHost.CreateAsync(); using var s = h.NewScope();
        await Batch(s, h.Preparer, Pair("DUP"));
        var again = await s.CatalogImport.ImportVouchersAsync(h.Preparer, Pair("DUP"), true);
        Assert.False(again.Committed);
        Assert.Contains("đã được nhập trước đây", Assert.Single(again.Issues).Message);
        // Lần bấm nhập bị từ chối được ghi lại là lô lỗi (giai đoạn 3), không tạo chứng từ.
        var list = await s.CatalogImport.ListImportBatchesAsync(h.Auditor);
        Assert.Equal([VoucherImportBatch.Failed, VoucherImportBatch.Committed], list.Select(b => b.Status));
        Assert.Equal(1, await s.Db.Vouchers.CountAsync(v => v.SourceId == "DUP"));
    }
}
