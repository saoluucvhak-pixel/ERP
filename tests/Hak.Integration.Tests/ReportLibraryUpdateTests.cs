using Hak.Application.Reports;
using Hak.Domain.Common;
using Hak.Domain.Reports;

namespace Hak.Integration.Tests;

/// <summary>Mẫu báo cáo đi kèm được sửa ở bản phần mềm sau: báo cho công ty đã nạp bản cũ, cho xem chỗ khác rồi lấy về làm bản nháp.</summary>
public class ReportLibraryUpdateTests
{
    private const string Code = "B09-DN-V27";

    private static ReportDefinitionInput Shipped(string code = Code) => ReportLibraryService.AllForms.Single(f => f.Code == code);
    /// <summary>Đúng nội dung mẫu V.27a đã phát hành trước 26/12/2026, khi bút toán chuyển 4212 sang 4211 còn nằm ở cột tăng, giảm.</summary>
    private static ReportDefinitionInput Older() => Shipped() with
    {
        Lines = Shipped().Lines.Select(l => l with { Formula = l.Formula?.Replace(" - PS_C(421* ; 421*)", "").Replace(" - PS_D(421* ; 421*)", "") }).ToList(),
    };
    private static ReportDefinitionInput Edited() => Shipped() with { Lines = Shipped().Lines.Select((l, i) => i == 1 ? l with { Name = "Số dư đầu năm (công ty sửa)" } : l).ToList() };

    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;

    /// <summary>Sửa một mẫu trong thư mục legal thì phải thêm dấu của bản mới vào legal/mau-da-phat-hanh.txt và giữ các dòng cũ, để nhận ra công ty còn dùng bản nào.</summary>
    [Fact]
    public void EveryShippedForm_IsInTheListOfReleasedVersions()
    {
        Assert.Equal(ReportLibraryService.AllForms.Count, ReportLibraryService.AllForms.Select(f => f.Code).Distinct().Count());
        var missing = ReportLibraryService.AllForms.Where(f => !ReportLibraryService.WasReleased(f)).Select(f => $"{f.Code} {ReportLibraryService.ContentHash(f)}").ToList();
        Assert.True(missing.Count == 0, "Thêm vào legal/mau-da-phat-hanh.txt:\n" + string.Join("\n", missing));
    }

    [Fact]
    public async Task OlderReleasedForm_IsReported_Compared_AndReplacedOnlyAfterVerification()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var library = new ReportLibraryService(s.Db, s.Reports);
        await s.Reports.SaveDraftAsync(h.Admin, Shipped("B02-DN"));
        var old = await s.Reports.SaveDraftAsync(h.Admin, Older());
        await s.Reports.VerifyAsync(h.Approver, old.Id, "Bản cũ");

        var update = Assert.Single(await library.UpdatesAsync(h.Auditor));       // B02-DN đang đúng bản đi kèm thì không báo
        Assert.Equal((Code, "Newer", 1, 1), (update.Code, update.State, update.Version, update.InUse));

        var seen = await library.CompareAsync(h.Auditor, Code);
        Assert.Null(seen.Blocked);
        Assert.Equal([("V27A.3", "LNST chưa phân phối và các quỹ"), ("V27A.3", "Cộng"), ("V27A.6", "LNST chưa phân phối và các quỹ"), ("V27A.6", "Cộng")], seen.Changes.Select(c => (c.LineCode, c.Column)));
        Assert.All(seen.Changes, c => { Assert.Equal("Formula", c.What); Assert.DoesNotContain("421* ; 421*", c.Before); Assert.Contains("421* ; 421*", c.After); });

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => library.UpdateAsync(h.Auditor, Code, seen.Fingerprint)));
        var draft = await library.UpdateAsync(h.Admin, Code, seen.Fingerprint);
        Assert.Equal((2, ReportDefinitionStatus.Draft), (draft.Version, draft.Status));
        Assert.Equal(1, (await s.Reports.CurrentTemplateAsync(h.Auditor, Code))!.Version);              // bản đã xác minh vẫn đang dùng
        var pending = Assert.Single(await library.UpdatesAsync(h.Auditor));
        Assert.Equal(("Pending", 2, 1), (pending.State, pending.Version, pending.InUse));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => library.UpdateAsync(h.Admin, Code, seen.Fingerprint)));

        await s.Reports.VerifyAsync(h.Approver, draft.Id, "Đối chiếu mẫu B09-DN mục V.27a");
        Assert.Empty(await library.UpdatesAsync(h.Auditor));
        Assert.Equal(2, (await s.Reports.CurrentTemplateAsync(h.Auditor, Code))!.Version);
    }

    [Fact]
    public async Task FormEditedByTheCompany_IsToldApart_AndItsUnfinishedDraftIsNeverOverwritten()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var library = new ReportLibraryService(s.Db, s.Reports);
        var own = await s.Reports.SaveDraftAsync(h.Admin, Edited());
        Assert.Equal("Edited", Assert.Single(await library.UpdatesAsync(h.Auditor)).State);
        var seen = await library.CompareAsync(h.Auditor, Code);
        Assert.NotNull(seen.Blocked);
        var change = Assert.Single(seen.Changes);
        Assert.Equal(("Name", "Số dư đầu năm (công ty sửa)", "Số dư đầu năm"), (change.What, change.Before, change.After));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => library.UpdateAsync(h.Admin, Code, seen.Fingerprint)));
        Assert.Equal("Số dư đầu năm (công ty sửa)", (await s.Reports.ExportAsync(h.Auditor, own.Id)).Lines[1].Name);

        await s.Reports.VerifyAsync(h.Approver, own.Id, "Mẫu công ty");
        seen = await library.CompareAsync(h.Auditor, Code);
        Assert.Null(seen.Blocked);
        Assert.Equal(2, (await library.UpdateAsync(h.Admin, Code, seen.Fingerprint)).Version);
        Assert.Equal("Số dư đầu năm (công ty sửa)", (await s.Reports.ExportAsync(h.Auditor, own.Id)).Lines[1].Name);   // bản cũ còn nguyên
    }

    [Fact]
    public async Task FormChangedAfterTheComparison_MustBeComparedAgain_AndACompanyFormIsIgnored()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var library = new ReportLibraryService(s.Db, s.Reports);
        await s.Reports.SaveDraftAsync(h.Admin, new("QT-01", "Mẫu quản trị", "Quản trị", null, [new("10", "Tiền", "BAL_D(111*)")]));
        var first = await s.Reports.SaveDraftAsync(h.Admin, Older());
        Assert.Equal(Code, Assert.Single(await library.UpdatesAsync(h.Auditor)).Code);
        var seen = await library.CompareAsync(h.Auditor, Code);
        await s.Reports.VerifyAsync(h.Approver, first.Id, "Bản cũ");
        var edited = await s.Reports.SaveDraftAsync(h.Admin, Edited());
        await s.Reports.VerifyAsync(h.Approver, edited.Id, "Bản công ty sửa");
        Assert.Equal(ErrorCodes.ClosingOutOfDate, await CodeOf(() => library.UpdateAsync(h.Admin, Code, seen.Fingerprint)));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => library.CompareAsync(h.Auditor, "QT-01")));
    }

    [Fact]
    public async Task AddedRemovedAndMovedLines_AreListed()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var library = new ReportLibraryService(s.Db, s.Reports);
        var lines = Shipped().Lines.ToList();
        (lines[2], lines[3]) = (lines[3], lines[2]);
        lines.RemoveAt(lines.FindIndex(l => l.Code == "V27A.5"));
        lines.Add(new("THEM", "Dòng công ty thêm"));
        await s.Reports.SaveDraftAsync(h.Admin, Shipped() with { Lines = lines, Checks = [] });
        var seen = await library.CompareAsync(h.Auditor, Code);
        Assert.Equal([("Order", ""), ("LineAdded", "V27A.5"), ("LineRemoved", "THEM"), ("CheckAdded", "")], seen.Changes.Select(c => (c.What, c.LineCode)));
    }
}
