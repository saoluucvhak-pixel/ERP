using System.Text.RegularExpressions;
using Hak.Data;
using Hak.Domain.Attachments;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Attachments;

public sealed record AttachmentCleanupResult(int Completed, int Deleted, int Quarantined);

/// <summary>
/// Dọn tệp đính kèm còn sót khi phần mềm tắt hoặc lỗi giữa chừng. Tệp chờ có dòng CSDL thì chuyển về vị trí chính thức; tệp chờ không có dòng, quá thời gian chờ, thì xóa
/// (người gửi chưa từng được báo là đã nhận). Tệp ở vị trí chính thức mà không có dòng thì chuyển sang thư mục cách ly, không xóa. Chỉ xét tệp mang đúng dạng tên phần mềm đặt.
/// </summary>
public sealed partial class AttachmentCleanup(HakDbContext db, AttachmentStore store)
{
    [GeneratedRegex(@"^[0-9a-f]{32}[/\\]\d{4}[/\\]\d{2}[/\\](?<id>[0-9a-f]{32})\.(jpg|png|webp|pdf)$")]
    private static partial Regex FinalName();

    /// <summary>Hoàn tất các tệp chờ mà dòng CSDL đã commit; trả về các tệp chờ không có dòng nào.</summary>
    public async Task<(int Completed, IReadOnlyList<string> Unknown)> CompleteAsync(CancellationToken ct = default)
    {
        var staged = store.Files(AttachmentStore.StagingFolder).ToList();
        var rows = await RowsAsync(staged.Select(f => IdOf(Path.GetFileName(f).Split('-')[0])), ct);
        var (done, unknown) = (0, new List<string>());
        foreach (var f in staged)
            if (IdOf(Path.GetFileName(f).Split('-')[0]) is { } id && rows.TryGetValue(id, out var a) && AttachmentStore.StagedName(a.Id, a.Sha256, a.StoragePath) == f) { if (store.Complete(a)) done++; }
            else unknown.Add(f);
        return (done, unknown);
    }

    public async Task<AttachmentCleanupResult> RunAsync(TimeSpan grace, CancellationToken ct = default)
    {
        // Đang sao lưu thì chờ: không chuyển tệp sang cách ly trong lúc bản sao lưu đọc tệp của bản chụp.
        await store.Gate.WaitAsync(ct);
        try { return await RunCoreAsync(grace, ct); }
        finally { store.Gate.Release(); }
    }

    private async Task<AttachmentCleanupResult> RunCoreAsync(TimeSpan grace, CancellationToken ct)
    {
        var before = DateTime.UtcNow - grace;
        var (completed, unknown) = await CompleteAsync(ct);
        var deleted = 0;
        foreach (var f in unknown.Where(f => store.WrittenAt(f) < before)) { store.Delete(f); deleted++; }

        var old = store.FinalFiles().Select(f => (File: f, Match: FinalName().Match(f))).Where(x => x.Match.Success && store.WrittenAt(x.File) < before).Select(x => (x.File, Id: Guid.ParseExact(x.Match.Groups["id"].Value, "N"))).ToList();
        var known = await RowsAsync(old.Select(x => (Guid?)x.Id), ct);
        var orphans = old.Where(x => !known.ContainsKey(x.Id)).ToList();
        foreach (var x in orphans) store.Quarantine(x.File);
        return new(completed, deleted, orphans.Count);
    }

    private static Guid? IdOf(string text) => Guid.TryParseExact(text, "N", out var id) ? id : null;

    private async Task<Dictionary<Guid, FileAttachment>> RowsAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var found = new Dictionary<Guid, FileAttachment>();
        foreach (var chunk in ids.Where(i => i is not null).Select(i => i!.Value).Distinct().Chunk(500))
            foreach (var a in await db.FileAttachments.AsNoTracking().Where(a => chunk.Contains(a.Id)).ToListAsync(ct)) found[a.Id] = a;
        return found;
    }
}
