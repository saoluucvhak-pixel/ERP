using Hak.Domain.Common;
using Hak.Application.Advances;
using Hak.Domain.Advances;

namespace Hak.Api;

public sealed record AdvanceDecisionRequest(bool Approve, string? Note);
public sealed record AdvancePayRequest(Guid CashAccountId, DateOnly Date, bool ViaPaymentOrder = false);
public sealed record AdvanceSettleRequest(DateOnly Date, IReadOnlyList<AdvanceLineInput> Lines, Guid? CashAccountId, decimal Refund = 0, bool Final = true, string? Handling = null,
    bool ViaPaymentOrder = false, string? Note = null, Guid? PayrollJournalLineId = null);
public sealed record CashCountAdjustRequest(DateOnly Date, decimal? ExchangeRate = null);

public static class AdvanceEndpoints
{
    private static object Made(AdvanceSettleResult r) => new
    {
        roundId = r.Round.Id, round = r.Round.RoundNo, id = r.Voucher?.Id ?? r.CashVoucher?.Id, number = r.Voucher?.Number ?? r.CashVoucher?.Number,
        voucher = r.Voucher is null ? null : new { r.Voucher.Id, r.Voucher.Number, r.Voucher.VoucherType },
        cashVoucher = r.CashVoucher is null ? null : new { r.CashVoucher.Id, r.CashVoucher.Number, r.CashVoucher.VoucherType },
        paymentOrder = r.Order is null ? null : new { r.Order.Id, r.Order.Number },
    };

    public static void MapAdvanceEndpoints(this WebApplication app)
    {
        var adv = app.MapGroup("/api/advances");
        // Chế độ sổ tại một ngày (asOf): chỉ đề nghị lập đến hết ngày đó, số liệu theo chứng từ ghi sổ đến hết ngày đó.
        adv.MapGet("", async (HttpContext http, DateOnly? asOf, Guid? employeeId, AdvanceService s) =>
            Results.Ok(await s.ListAsync(await http.SessionAsync(), asOf ?? new SystemClock().Today(), employeeId)));
        // Danh sách làm việc lọc, tìm, phân trang ở máy chủ (asOf trống: tình hình hôm nay, mọi đề nghị).
        adv.MapGet("/page", async (HttpContext http, DateOnly? asOf, DateOnly? from, DateOnly? to, string? status, string? chip, Guid? employeeId, string? text, string? search, int? skip, int? take, AdvanceService s) =>
            Results.Ok(await s.PageAsync(await http.SessionAsync(), new AdvanceQuery(asOf, from, to, string.IsNullOrWhiteSpace(status) ? chip : status, employeeId, text ?? search, skip ?? 0, take ?? 100))));
        adv.MapGet("/aging", async (HttpContext http, DateOnly asOf, AdvanceService s) => Results.Ok(await s.AgingAsync(await http.SessionAsync(), asOf)));
        adv.MapGet("/holdings", async (HttpContext http, Guid employeeId, DateOnly date, Guid? except, AdvanceService s) => Results.Ok(await s.HoldingsAsync(await http.SessionAsync(), employeeId, date, except)));
        adv.MapPost("", async (HttpContext http, AdvanceInput i, AdvanceService s) => { var a = await s.CreateAsync(await http.SessionAsync(), i); return Results.Ok(new { a.Id, a.Number, a.RowVersion }); });
        adv.MapGet("/{id:guid}", async (HttpContext http, Guid id, DateOnly? asOf, AdvanceService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), id, asOf)));
        // Các thao tác thay đổi bắt buộc mang phiên bản đã xem (rowVersion): thiếu → 400, cũ → 409.
        adv.MapPut("/{id:guid}", async (HttpContext http, Guid id, long rowVersion, AdvanceInput i, AdvanceService s) =>
        { var a = await s.UpdateAsync(await http.SessionAsync(), id, i, rowVersion); return Results.Ok(new { a.Id, a.Number, a.RowVersion }); });
        adv.MapPost("/{id:guid}/decide", async (HttpContext http, Guid id, long rowVersion, AdvanceDecisionRequest r, AdvanceService s) =>
        { var a = await s.DecideAsync(await http.SessionAsync(), id, r.Approve, r.Note, rowVersion); return Results.Ok(new { a.Id, a.RowVersion }); });
        adv.MapPost("/{id:guid}/cancel", async (HttpContext http, Guid id, long rowVersion, ReasonRequest r, AdvanceService s) => { await s.CancelAsync(await http.SessionAsync(), id, r.Reason, rowVersion); return Results.NoContent(); });
        adv.MapPost("/{id:guid}/payment-voucher", async (HttpContext http, Guid id, long rowVersion, AdvancePayRequest r, AdvanceService s) =>
        {
            var ctx = await http.SessionAsync();
            if (r.ViaPaymentOrder) { var po = await s.CreatePaymentOrderAsync(ctx, id, r.CashAccountId, r.Date, rowVersion); return Results.Ok(new { po.Id, po.Number, paymentOrder = true }); }
            var v = await s.CreatePaymentVoucherAsync(ctx, id, r.CashAccountId, r.Date, rowVersion); return Results.Ok(new { v.Id, v.Number, v.VoucherType, paymentOrder = false });
        });
        adv.MapPost("/{id:guid}/settle", async (HttpContext http, Guid id, long rowVersion, AdvanceSettleRequest r, AdvanceService s) =>
            Results.Ok(Made(await s.SettleAsync(await http.SessionAsync(), id, new AdvanceSettleInput(r.Date, r.Lines, r.CashAccountId, r.Refund, r.Final, r.Handling, r.ViaPaymentOrder, r.Note, r.PayrollJournalLineId), rowVersion))));
        adv.MapPost("/{id:guid}/pay-extra", async (HttpContext http, Guid id, long rowVersion, AdvancePayRequest r, AdvanceService s) =>
            Results.Ok(Made(await s.PayExtraAsync(await http.SessionAsync(), id, r.CashAccountId, r.Date, r.ViaPaymentOrder, rowVersion))));

        var cc = app.MapGroup("/api/cash-counts");
        cc.MapGet("", async (HttpContext http, DateOnly? from, DateOnly? to, CashCountService s) => Results.Ok(await s.ListAsync(await http.SessionAsync(), from, to)));
        cc.MapPost("", async (HttpContext http, CashCountInput i, CashCountService s) => Results.Ok(new { (await s.CreateAsync(await http.SessionAsync(), i)).Id }));
        cc.MapGet("/{id:guid}", async (HttpContext http, Guid id, CashCountService s) => Results.Ok(await s.GetAsync(await http.SessionAsync(), id)));
        cc.MapPost("/{id:guid}/confirm", async (HttpContext http, Guid id, CashCountService s) => Results.Ok(new { (await s.ConfirmAsync(await http.SessionAsync(), id)).Id }));
        cc.MapPost("/{id:guid}/adjust", async (HttpContext http, Guid id, CashCountAdjustRequest r, CashCountService s) =>
        { var v = await s.CreateAdjustmentVoucherAsync(await http.SessionAsync(), id, r.Date, r.ExchangeRate); return Results.Ok(new { v.Id, v.Number }); });
        cc.MapPost("/{id:guid}/cancel", async (HttpContext http, Guid id, ReasonRequest r, CashCountService s) => { await s.CancelAsync(await http.SessionAsync(), id, r.Reason); return Results.NoContent(); });
    }
}
