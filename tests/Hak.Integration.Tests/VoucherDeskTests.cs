using Hak.Application.Rules;
using Hak.Application.Accounting;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Bàn làm việc chứng từ của V13.5: thu hồi, tìm không dấu, nhắc nghi trùng.</summary>
public class VoucherDeskTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static DateOnly D(int m, int d) => new(2026, m, d);

    [Fact]
    public async Task Recall_OnlyBySenderWhileWaiting_NeedsReason_AndTheOldVersionCannotBeApproved()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var v = await s.Engine.CreateDraftAsync(h.Preparer, h.Sale(100));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Engine.RecallAsync(h.Preparer, v.Id, "x")));
        var sent = await s.Engine.SubmitAsync(h.Preparer, v.Id);
        var version = sent.RowVersion;
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => s.Engine.RecallAsync(h.Preparer, v.Id, " ")));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => s.Engine.RecallAsync(h.Approver, v.Id, "không phải người gửi")));

        var back = await s.Engine.RecallAsync(h.Preparer, v.Id, "Sai số tiền", version);
        Assert.Equal((VoucherStatus.Draft, (Guid?)null), (back.Status, back.SubmittedBy));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Engine.ApproveAsync(h.Approver, v.Id, version)));   // người duyệt đang xem bản cũ
        s.Db.ChangeTracker.Clear();
        await s.Engine.SubmitAsync(h.Preparer, v.Id);
        await s.Engine.ApproveAsync(h.Approver, v.Id);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => s.Engine.RecallAsync(h.Preparer, v.Id, "đã duyệt")));
        s.Db.ChangeTracker.Clear();
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(a => a.Action == "voucher.recall" && a.EntityId == v.Id.ToString()));
    }

    [Theory]
    [InlineData("ban hang", true)]
    [InlineData("HÀNG tiền bán", true)]
    [InlineData("đã ghi", false)]
    [InlineData("ban 0007", true)]
    [InlineData("ban 0008", false)]
    [InlineData("ban 2", false)]
    public void Search_IgnoresAccents_AndNeedsEveryWord(string text, bool found)
        => Assert.Equal(found, VoucherSearch.Matches(VoucherSearch.Words(text), "GJ2026-0007", "Thu tiền bán hàng"));

    [Fact]
    public async Task Suspects_SameAccountsPartnerAndTotalWithinThreeDays_IsOnlyAReminder()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var first = await h.PostedAsync(s, h.Sale(100, D(3, 10)));
        Task<List<VoucherSuspect>> Find(VoucherInput i, Guid? except = null) => VoucherSuspects.FindAsync(s.Db, h.Preparer, i, except);

        Assert.Equal(first.Id, Assert.Single(await Find(h.Sale(100, D(3, 13)))).Id);
        Assert.Empty(await Find(h.Sale(100, D(3, 14))));
        Assert.Empty(await Find(h.Sale(101, D(3, 10))));
        Assert.Empty(await Find(h.Sale(100, D(3, 10), "KH02")));
        Assert.Empty(await Find(h.Sale(100, D(3, 10)), first.Id));                  // đang sửa chính chứng từ đó
        await s.Engine.CreateDraftAsync(h.Preparer, h.Sale(100, D(3, 10)));        // vẫn lưu được: hai khoản có thể đều đúng
        Assert.Equal(2, (await Find(h.Sale(100, D(3, 10)))).Count);
        await s.Engine.ReverseAsync(h.Approver, first.Id, D(3, 11), "Ghi nhầm");
        Assert.Single(await Find(h.Sale(100, D(3, 10))));                           // bản đã đảo và bút toán đảo không tính
    }

    [Fact]
    public async Task CashDocuments_AreComparedByTheEntryTheirRuleWillMake()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        await Phase2Fixture.ConfigureAsync(h, s);
        var doc = new BusinessDocument(VoucherTypes.CashReceipt, "CUSTOMER_RECEIPT", D(3, 10), D(3, 10), "Khách trả tiền", h.Partner["KH01"], h.Acc["CASH"], [new BusinessDocumentLine(500_000)]);
        Assert.Empty(await s.Documents.SuspectsAsync(h.Preparer, doc));
        var saved = await s.Documents.CreateAsync(h.Preparer, doc);

        Assert.Equal(saved.Id, Assert.Single(await s.Documents.SuspectsAsync(h.Preparer, doc with { PostingDate = D(3, 12), Description = "Diễn giải khác" })).Id);
        Assert.Empty(await s.Documents.SuspectsAsync(h.Preparer, doc, saved.Id));                                    // đang sửa chính phiếu đó
        Assert.Empty(await s.Documents.SuspectsAsync(h.Preparer, doc with { PartnerId = h.Partner["KH02"] }));
        Assert.Empty(await s.Documents.SuspectsAsync(h.Preparer, doc with { Lines = [new BusinessDocumentLine(500_001)] }));
        Assert.Equal(1, await s.Db.Vouchers.CountAsync(v => v.VoucherType == VoucherTypes.CashReceipt));             // chỉ hỏi, không ghi gì
    }
}
