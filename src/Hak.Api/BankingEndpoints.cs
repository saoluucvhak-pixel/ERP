using Hak.Domain.Common;
using Hak.Application.Banking;
using Hak.Data;
using Hak.Domain.Banking;
using Hak.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace Hak.Api;

public sealed record ExecuteRequest(DateOnly ExecutedDate, string BankReference);
public sealed record StatementRequest(Guid BankAccountId, DateOnly FromDate, DateOnly ToDate, decimal OpeningBalance, decimal ClosingBalance,
    string SourceName, string SourceContent, List<StatementLineInput> Lines, string? Currency = null);
public sealed record ConfirmMatchRequest(Guid? StatementLineId, Guid? JournalLineId, List<Guid>? StatementLineIds = null, List<Guid>? JournalLineIds = null);

public sealed record TransferFileRequest(IReadOnlyList<TransferFileItem> Items);
public sealed record BeneficiaryRequest(string Name);
public sealed record StatementVoucherRequest(Guid CounterAccountId, Guid? PartnerId, string? Description, decimal? ExchangeRate = null);

public static class BankingEndpoints
{
    private static object Dto(PaymentOrder p) => new
    {
        p.Id, p.Number, p.BankAccountId, p.PartnerId, p.BusinessEvent, p.Amount, p.Currency, p.RequestedDate, p.Description, p.BeneficiaryAccountNo,
        p.BeneficiaryBank, p.BeneficiaryName, status = p.Status.ToString(), p.ExecutedDate, p.BankReference, p.VoucherId, p.CancelReason, p.RowVersion,
    };

    public static void MapBankingEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/payment-orders", async (HttpContext http, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            var list = await db.PaymentOrders.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId).OrderByDescending(p => p.Number).Take(500).ToListAsync();
            return Results.Ok(list.Select(Dto));
        });
        api.MapGet("/payment-orders/page", async (HttpContext http, HakDbContext db, string? ids, string? status, int? skip, int? take, string? after, string? text, DateOnly? from, DateOnly? to, Guid? bankAccountId, Guid? partnerGroupId) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            var q = db.PaymentOrders.AsNoTracking().Where(p => p.CompanyId == ctx.CompanyId);
            // Mở từ màn khác: đúng tập lệnh vừa lập (ids) hoặc theo trạng thái, kể cả lệnh nằm ngoài trang đầu.
            var only = QueryLists.Ids(ids); var statuses = QueryLists.Enums<PaymentOrderStatus>(status);
            if (only.Count > 0) q = q.Where(p => only.Contains(p.Id));
            if (statuses.Count > 0) q = q.Where(p => statuses.Contains(p.Status));
            if (from is not null) q = q.Where(p => p.RequestedDate >= from);
            if (to is not null) q = q.Where(p => p.RequestedDate <= to);
            if (bankAccountId is not null) q = q.Where(p => p.BankAccountId == bankAccountId);
            if (partnerGroupId is { } pg) { var of = await Hak.Application.Setup.GroupScope.EntitiesAsync(db, ctx.CompanyId, Hak.Domain.Catalog.GroupDomain.Partner, pg); q = q.Where(p => of.Contains(p.PartnerId)); }
            var s = Math.Max(0, skip ?? 0); var t = Math.Clamp(take ?? 200, 1, 500);
            var ordered = q.OrderByDescending(p => p.Number).ThenByDescending(p => p.Id);
            var rest = ListCursor.Parse(after) is { } c ? ordered.Where(p => string.Compare(p.Number, c.Number) < 0 || (p.Number == c.Number && p.Id.CompareTo(c.Id) < 0)) : null;
            List<Guid>? hits = null;
            var find = ListSearch.Parse(text, ListSearch.Partner, ListSearch.Number).ThrowIfInvalid();
            if (!find.IsEmpty)
            {
                var partners = await ListPages.PartnersAsync(db, ctx.CompanyId);
                hits = (await ordered.Select(p => new { p.Id, p.Number, p.PartnerId, p.Description, p.BeneficiaryName, p.BeneficiaryAccountNo, p.BeneficiaryBank, p.BankReference, p.Amount }).ToListAsync())
                    .Where(p => find.Matches(new SearchRow(p.Number, [p.Description, partners.Text(p.PartnerId), p.BeneficiaryName, p.BeneficiaryAccountNo, p.BeneficiaryBank, p.BankReference], [p.Amount],
                        SearchRow.Of((ListSearch.Partner, partners.Text(p.PartnerId)), (ListSearch.Partner, p.BeneficiaryName))))).Select(p => p.Id).ToList();
            }
            var (rows, total, next) = await ListPages.PageAsync(ordered, rest, hits, s, t, p => new ListCursor(p.RequestedDate, p.Number, p.Id));
            // Số tiền lệnh mỗi loại tiền một dòng (lệnh không ghi loại tiền là tiền ghi sổ), không cộng chung.
            // Chỉ tính ở lần tải đầu; tải tiếp thì giao diện giữ tổng của lần đầu.
            var amounts = rest is null && s == 0 ? await ordered.Select(p => new { p.Id, p.Currency, p.Amount }).ToListAsync() : null;
            var sums = amounts is null ? null : ListSum.Of(ListSum.Matching(amounts, hits, p => p.Id), [new("amount", p => p.Amount, p => p.Currency)]);
            return Results.Ok(new { items = rows.Select(Dto), total, hasMore = next is not null, next, sums });
        });
        api.MapPost("/payment-orders", async (HttpContext http, PaymentOrderInput r, PaymentOrderService s) => Results.Ok(Dto(await s.CreateAsync(await http.SessionAsync(), r))));
        api.MapPost("/payment-orders/transfer-file", async (HttpContext http, TransferFileRequest r, PaymentOrderService s) => Results.Ok(await s.TransferFileAsync(await http.SessionAsync(), r.Items)));
        api.MapPost("/payment-orders/{id:guid}/beneficiary", async (HttpContext http, Guid id, long rowVersion, BeneficiaryRequest r, PaymentOrderService s) => Results.Ok(Dto(await s.ConfirmBeneficiaryAsync(await http.SessionAsync(), id, r.Name, rowVersion))));
        api.MapPost("/payment-orders/{id:guid}/approve", async (HttpContext http, Guid id, long rowVersion, PaymentOrderService s) => Results.Ok(Dto(await s.ApproveAsync(await http.SessionAsync(), id, rowVersion))));
        api.MapPost("/payment-orders/{id:guid}/send", async (HttpContext http, Guid id, PaymentOrderService s) => Results.Ok(Dto(await s.MarkSentAsync(await http.SessionAsync(), id))));
        api.MapPost("/payment-orders/{id:guid}/cancel", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, PaymentOrderService s) => Results.Ok(Dto(await s.CancelAsync(await http.SessionAsync(), id, r.Reason, rowVersion))));
        api.MapPost("/payment-orders/{id:guid}/execute", async (HttpContext http, Guid id, ExecuteRequest r, PaymentOrderService s) =>
        {
            var (order, voucher) = await s.MarkExecutedAsync(await http.SessionAsync(), id, r.ExecutedDate, r.BankReference);
            return Results.Ok(new { order = Dto(order), voucher = VoucherDto.From(voucher) });
        });
        api.MapPost("/payment-orders/{id:guid}/recreate-voucher", async (HttpContext http, Guid id, PaymentOrderService s) =>
            Results.Ok(VoucherDto.From(await s.RecreateVoucherAsync(await http.SessionAsync(), id))));

        api.MapGet("/bank-statements", async (HttpContext http, Guid bankAccountId, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            return Results.Ok(await db.BankStatements.AsNoTracking().Where(s => s.CompanyId == ctx.CompanyId && s.BankAccountId == bankAccountId)
                .OrderByDescending(s => s.ToDate).Select(s => new { s.Id, s.Currency, s.FromDate, s.ToDate, s.OpeningBalance, s.ClosingBalance, s.SourceName, s.ImportedAt, lines = s.Lines.Count, openLines = s.Lines.Count(l => l.Status != StatementLineStatus.Matched) })
                .ToListAsync());
        });
        api.MapPost("/bank-statements", async (HttpContext http, StatementRequest r, BankReconciliationService s) =>
        {
            var st = await s.ImportAsync(await http.SessionAsync(),
                new StatementInput(r.BankAccountId, r.FromDate, r.ToDate, r.OpeningBalance, r.ClosingBalance, r.SourceName, r.SourceContent, r.Lines, r.Currency));
            return Results.Ok(new { st.Id, lines = st.Lines.Count });
        }).LargeBody();
        api.MapPost("/bank-statements/{id:guid}/auto-match", async (HttpContext http, Guid id, int? toleranceDays, BankReconciliationService s) =>
            Results.Ok(await s.AutoMatchAsync(await http.SessionAsync(), id, toleranceDays ?? 3)));
        api.MapGet("/bank-statement-lines/{id:guid}/suggestion", async (HttpContext http, Guid id, StatementVoucherService s) =>
            Results.Ok(await s.SuggestAsync(await http.SessionAsync(), id)));
        api.MapPost("/bank-statement-lines/{id:guid}/voucher", async (HttpContext http, Guid id, StatementVoucherRequest r, StatementVoucherService s) =>
        {
            var v = await s.CreateDraftAsync(await http.SessionAsync(), id, r.CounterAccountId, r.PartnerId, r.Description, r.ExchangeRate);
            return Results.Ok(new { v.Id, v.Number });
        });
        api.MapPost("/bank-reconciliation/confirm", async (HttpContext http, ConfirmMatchRequest r, BankReconciliationService s) =>
        {
            var matches = await s.ConfirmAsync(await http.SessionAsync(), r.StatementLineIds ?? (r.StatementLineId is { } sl ? [sl] : []), r.JournalLineIds ?? (r.JournalLineId is { } jl ? [jl] : []));
            return Results.Ok(new { matches[0].Id, matches[0].MatchGroupId });
        });
        api.MapPost("/bank-reconciliation/{id:guid}/unmatch", async (HttpContext http, Guid id, ReasonRequest r, BankReconciliationService s) =>
        { await s.UnmatchAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
        api.MapGet("/bank-reconciliation/matches", async (HttpContext http, Guid bankAccountId, HakDbContext db) =>
        {
            var ctx = await http.SessionAsync(); ctx.Require(Permissions.VoucherView);
            return Results.Ok(await (from m in db.ReconciliationMatches
                                     join sl in db.BankStatementLines on m.StatementLineId equals sl.Id
                                     join jl in db.JournalLines on m.JournalLineId equals jl.Id
                                     join e in db.JournalEntries on jl.JournalEntryId equals e.Id
                                     where m.CompanyId == ctx.CompanyId && sl.BankAccountId == bankAccountId && m.VoidedAt == null
                                     orderby sl.TransactionDate
                                     select new { m.Id, m.MatchGroupId, m.StatementLineId, m.JournalLineId, origin = m.Origin.ToString(), m.Score, sl.TransactionDate, sl.Amount, db.BankStatements.First(b => b.Id == sl.StatementId).Currency, bookAmount = (int)jl.Side * (jl.ForeignAmount ?? jl.Amount), sl.BankReference, e.VoucherNumber, jl.PostingDate })
                .AsNoTracking().ToListAsync());
        });
        api.MapGet("/reports/bank-reconciliation", async (HttpContext http, Guid bankAccountId, DateOnly asOf, string? currency, BankReconciliationService s) =>
            Results.Ok(await s.ReportAsync(await http.SessionAsync(), bankAccountId, asOf, currency)));
    }
}
