
namespace Hak.Api;

public sealed record ImportRequest<T>(IReadOnlyList<T> Rows, bool Commit);
public sealed record VoucherImportRequest(IReadOnlyList<Hak.Application.Setup.VoucherImportRow> Rows, bool Commit, string? FileName = null, string? SheetName = null);
/// <summary>Lệnh hàng loạt: lô (batchId) hoặc toàn công ty (all = true), kèm dấu của lần xem trước.</summary>
public sealed record ImportScopeRequest(Guid? BatchId, bool All = false, string? Fingerprint = null);
public sealed record AssetImportRequest(string OpeningVoucherNumber, IReadOnlyList<Hak.Application.Setup.AssetImportRow> Rows, bool Commit);
/// <param name="BatchId">Đợt chuyển số (tùy chọn); <paramref name="Reason"/>: lý do khi tệp có dòng giống hệt phiếu, chứng từ đầu kỳ đã có (lô bổ sung).</param>
public sealed record OpeningStockRequest(DateOnly Date, string CounterAccountCode, string? Description, IReadOnlyList<Hak.Application.Setup.OpeningStockRow> Rows, bool Commit,
    Guid? BatchId = null, string? Reason = null);
public sealed record OpeningImportRequest(DateOnly Date, string? Description, IReadOnlyList<Hak.Application.Setup.OpeningImportRow> Rows, bool Commit, Guid? BatchId = null, string? Reason = null);
public sealed record OpeningBatchRowVersion(long RowVersion);
public sealed record OpeningBatchUpdateRequest(long RowVersion, Hak.Application.Setup.OpeningBatchInput Batch);

/// <summary>Bulk import from Excel / CSV (chart of accounts, partners, items, opening balances, vouchers); commit=false is a dry run.</summary>
public static class ImportEndpoints
{
    public static void MapImportEndpoints(this WebApplication app)
    {
        app.MapPost("/api/import/accounts", async (HttpContext http, ImportRequest<Hak.Application.Setup.AccountImportRow> r, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.ImportAccountsAsync(await http.SessionAsync(), r.Rows, r.Commit))).LargeBody();
        app.MapPost("/api/import/partners", async (HttpContext http, ImportRequest<Hak.Application.Setup.PartnerImportRow> r, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.ImportPartnersAsync(await http.SessionAsync(), r.Rows, r.Commit))).LargeBody();
        app.MapPost("/api/import/items", async (HttpContext http, ImportRequest<Hak.Application.Setup.ItemImportRow> r, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.ImportItemsAsync(await http.SessionAsync(), r.Rows, r.Commit))).LargeBody();
        app.MapPost("/api/import/groups", async (HttpContext http, ImportRequest<Hak.Application.Setup.GroupImportRow> r, Hak.Application.Setup.GroupService s) =>
            Results.Ok(await s.ImportTreeAsync(await http.SessionAsync(), r.Rows, r.Commit))).LargeBody();
        app.MapPost("/api/import/group-members", async (HttpContext http, ImportRequest<Hak.Application.Setup.GroupMemberImportRow> r, Hak.Application.Setup.GroupService s) =>
            Results.Ok(await s.ImportMembersAsync(await http.SessionAsync(), r.Rows, r.Commit))).LargeBody();
        app.MapPost("/api/import/opening-stock", async (HttpContext http, OpeningStockRequest r, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.ImportOpeningStockAsync(await http.SessionAsync(), r.Date, r.CounterAccountCode, r.Description, r.Rows, r.Commit, r.BatchId, r.Reason))).LargeBody();
        app.MapPost("/api/import/assets", async (HttpContext http, AssetImportRequest r, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.ImportAssetsAsync(await http.SessionAsync(), r.OpeningVoucherNumber, r.Rows, r.Commit))).LargeBody();
        app.MapGet("/api/import/opening-vouchers", async (HttpContext http, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.OpeningVouchersAsync(await http.SessionAsync())));
        app.MapPost("/api/import/opening-balances", async (HttpContext http, OpeningImportRequest r, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.ImportOpeningBalancesAsync(await http.SessionAsync(), r.Date, r.Description, r.Rows, r.Commit, r.BatchId, r.Reason))).LargeBody();
        // Đợt chuyển số đầu kỳ: khai, sửa (tăng phiên bản), kiểm, mở lại, bỏ.
        app.MapGet("/api/opening-batches", async (HttpContext http, Hak.Application.Setup.OpeningBatchService s) => Results.Ok(await s.ListAsync(await http.SessionAsync())));
        app.MapPost("/api/opening-batches", async (HttpContext http, Hak.Application.Setup.OpeningBatchInput r, Hak.Application.Setup.OpeningBatchService s) =>
            Results.Ok(await s.CreateAsync(await http.SessionAsync(), r)));
        app.MapPut("/api/opening-batches/{id:guid}", async (HttpContext http, Guid id, OpeningBatchUpdateRequest r, Hak.Application.Setup.OpeningBatchService s) =>
            Results.Ok(await s.UpdateAsync(await http.SessionAsync(), id, r.RowVersion, r.Batch)));
        app.MapPost("/api/opening-batches/{id:guid}/check", async (HttpContext http, Guid id, OpeningBatchRowVersion r, Hak.Application.Setup.OpeningBatchService s) =>
            Results.Ok(await s.CheckAsync(await http.SessionAsync(), id, r.RowVersion)));
        app.MapPost("/api/opening-batches/{id:guid}/reopen", async (HttpContext http, Guid id, OpeningBatchRowVersion r, Hak.Application.Setup.OpeningBatchService s) =>
            Results.Ok(await s.ReopenAsync(await http.SessionAsync(), id, r.RowVersion)));
        app.MapPost("/api/opening-batches/{id:guid}/cancel", async (HttpContext http, Guid id, OpeningBatchRowVersion r, Hak.Application.Setup.OpeningBatchService s) =>
        { await s.CancelAsync(await http.SessionAsync(), id, r.RowVersion); return Results.NoContent(); });
        app.MapPost("/api/import/vouchers", async (HttpContext http, VoucherImportRequest r, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.ImportVouchersAsync(await http.SessionAsync(), r.Rows, r.Commit, new(r.FileName, r.SheetName)))).LargeBody();
        app.MapGet("/api/import/vouchers/batches", async (HttpContext http, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.ListImportBatchesAsync(await http.SessionAsync())));
        app.MapGet("/api/import/vouchers/batches/{id:guid}", async (HttpContext http, Guid id, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.ImportBatchAsync(await http.SessionAsync(), id)));
        // Xem trước phạm vi rồi mới chạy: lệnh gửi duyệt, duyệt và ghi sổ phải chọn lô hoặc chọn rõ toàn công ty, và gửi dấu của lần xem trước.
        app.MapPost("/api/import/vouchers/preview", async (HttpContext http, ImportScopeRequest r, string action, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.PreviewImportedAsync(await http.SessionAsync(), new(r.BatchId, r.All), action == "submit" ? Hak.Application.Setup.ImportAction.Submit : Hak.Application.Setup.ImportAction.ApproveAndPost)));
        app.MapPost("/api/import/vouchers/submit", async (HttpContext http, ImportScopeRequest r, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.SubmitImportedAsync(await http.SessionAsync(), new(r.BatchId, r.All), Seen.Require(r.Fingerprint))));
        app.MapPost("/api/import/vouchers/approve-post", async (HttpContext http, ImportScopeRequest r, Hak.Application.Setup.CatalogImportService s) =>
            Results.Ok(await s.ApproveAndPostImportedAsync(await http.SessionAsync(), new(r.BatchId, r.All), Seen.Require(r.Fingerprint))));
    }
}
