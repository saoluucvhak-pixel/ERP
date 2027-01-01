using Hak.Application.Common;
using Hak.Domain.Advances;
using Hak.Domain.Banking;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reconciliation;

/// <summary>Nhóm 1: sổ cái với các sổ chi tiết.</summary>
public sealed partial class ReconciliationCenterService
{
    private async Task LedgerAsync(Scope s, Sheet sheet)
    {
        var tb = await ledger.TrialBalanceAsync(s.Ctx, s.From, s.To);
        foreach (var (name, debit, credit) in new[]
                 {
                     ("đầu kỳ", tb.TotalOpeningDebit, tb.TotalOpeningCredit), ("phát sinh trong kỳ", tb.TotalPeriodDebit, tb.TotalPeriodCredit), ("cuối kỳ", tb.TotalClosingDebit, tb.TotalClosingCredit),
                 })
            if (debit != credit)
                sheet.Add(ReconcileStatus.Difference, "Tổng Nợ và tổng Có", $"Số {name}", s.To, debit, credit, "Bảng cân đối phát sinh không cân. Xem các chứng từ lệch bên dưới; nếu không có dòng nào thì báo quản trị kiểm tra cơ sở dữ liệu.", new("tb"));
        sheet.Notes.Add($"Phát sinh trong kỳ: Nợ {tb.TotalPeriodDebit.Vn()}, Có {tb.TotalPeriodCredit.Vn()}.");

        await VouchersAgainstJournalAsync(s, sheet);

        var bare = await (from l in db.JournalLines join a in db.Accounts on l.AccountId equals a.Id join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                          where l.CompanyId == s.Company && l.PostingDate <= s.To && l.PartnerId == null && a.RequiresPartner && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null
                          select new { v.Id, v.Number, l.PostingDate, a.Code, l.Side, l.Amount }).AsNoTracking().ToListAsync();
        foreach (var l in bare)
            sheet.Add(ReconcileStatus.Warning, "Dòng thiếu đối tượng", $"{l.Number}, TK {l.Code}", l.PostingDate, (int)l.Side * l.Amount, null, $"TK {l.Code} bắt buộc có đối tượng nhưng dòng này để trống nên không vào sổ chi tiết của ai. Đảo chứng từ rồi lập lại có đối tượng.", ReconcileTarget.Voucher(l.Id));
    }

    /// <summary>
    /// Từng chứng từ trong khoảng ngày so hai chiều với bút toán của nó theo khóa tài khoản, đối tượng, bên Nợ/Có, trung tâm chi phí và hợp đồng bán (không theo vị trí dòng):
    /// dòng có ở chứng từ mà sổ thiếu, dòng sổ có mà chứng từ không có, sai số tiền, sai đối tượng; nguyên tệ so riêng theo đơn vị nguyên tệ; ngày ghi sổ và số lần ghi sổ kiểm riêng.
    /// Một chứng từ lệch là một sự cố: số tiền của sự cố là mức lệch lớn nhất của một bên (đổi tài khoản 25 triệu là 25 triệu, không phải 50), chênh ròng là chênh của bên lệch nhiều hơn.
    /// Chỉ đọc; không tạo bút toán cân chênh.
    /// </summary>
    private async Task VouchersAgainstJournalAsync(Scope s, Sheet sheet)
    {
        var vouchers = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == s.Company && v.PostingDate >= s.From && v.PostingDate <= s.To && v.Status != VoucherStatus.Draft)
            .Select(v => new { v.Id, v.Number, v.PostingDate, v.Status }).ToListAsync();
        var inScope = db.Vouchers.Where(v => v.CompanyId == s.Company && v.PostingDate >= s.From && v.PostingDate <= s.To);
        var source = await (from l in db.VoucherLines join v in inScope on l.VoucherId equals v.Id
                            group l by new { l.VoucherId, l.AccountId, l.PartnerId, l.Side, l.CostCenterId, l.SalesContractId, l.ForeignCurrency } into g
                            select new { g.Key.VoucherId, g.Key.AccountId, g.Key.PartnerId, g.Key.Side, g.Key.CostCenterId, g.Key.SalesContractId, g.Key.ForeignCurrency,
                                T = g.Sum(x => x.Amount), F = g.Sum(x => x.ForeignAmount ?? 0) }).AsNoTracking().ToListAsync();
        var entries = await (from e in db.JournalEntries join v in inScope on e.VoucherId equals v.Id select new { e.Id, e.VoucherId, e.PostingDate }).AsNoTracking().ToListAsync();
        var booked = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in inScope on e.VoucherId equals v.Id
                            group l by new { e.VoucherId, l.AccountId, l.PartnerId, l.Side, l.CostCenterId, l.SalesContractId, l.ForeignCurrency } into g
                            select new { g.Key.VoucherId, g.Key.AccountId, g.Key.PartnerId, g.Key.Side, g.Key.CostCenterId, g.Key.SalesContractId, g.Key.ForeignCurrency,
                                T = g.Sum(x => x.Amount), F = g.Sum(x => x.ForeignAmount ?? 0) }).AsNoTracking().ToListAsync();
        var accountIds = source.Select(x => x.AccountId).Concat(booked.Select(x => x.AccountId)).Distinct().ToList();
        var codes = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code);
        var partnerIds = source.Select(x => x.PartnerId).Concat(booked.Select(x => x.PartnerId)).Where(p => p != null).Select(p => p!.Value).Distinct().ToList();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code);
        var srcBy = source.ToLookup(x => x.VoucherId);
        var bookBy = booked.ToLookup(x => x.VoucherId);
        var entryBy = entries.ToLookup(x => x.VoucherId);
        static string SideName(Side side) => side == Side.Debit ? "Nợ" : "Có";

        foreach (var v in vouchers)
        {
            var src = srcBy[v.Id].ToList();
            var bk = bookBy[v.Id].ToList();
            var (vd, vc) = (src.Where(x => x.Side == Side.Debit).Sum(x => x.T), src.Where(x => x.Side == Side.Credit).Sum(x => x.T));
            var (bd, bc) = (bk.Where(x => x.Side == Side.Debit).Sum(x => x.T), bk.Where(x => x.Side == Side.Credit).Sum(x => x.T));
            var own = entryBy[v.Id].ToList();
            if (v.Status is VoucherStatus.Submitted or VoucherStatus.Approved or VoucherStatus.Cancelled)
            {
                if (own.Count > 0)
                    sheet.Add(ReconcileStatus.Difference, "Bút toán của chứng từ chưa ghi sổ", v.Number, v.PostingDate, 0, bd,
                        $"Sổ cái có bút toán nhưng chứng từ đang ở trạng thái {(v.Status == VoucherStatus.Cancelled ? "đã hủy" : "chưa ghi sổ")}: báo quản trị kiểm tra cơ sở dữ liệu.", ReconcileTarget.Voucher(v.Id), difference: -bd);
                else if (v.Status != VoucherStatus.Cancelled)
                    sheet.Add(ReconcileStatus.CarryOver, "Chứng từ và sổ cái", v.Number, v.PostingDate, vd, 0, v.Status == VoucherStatus.Approved ? "Đã duyệt nhưng chưa ghi sổ." : "Đã gửi duyệt, chưa duyệt và chưa ghi sổ.", ReconcileTarget.Voucher(v.Id));
                continue;
            }
            if (own.Count == 0)
            {
                sheet.Add(ReconcileStatus.Difference, "Chứng từ và sổ cái", v.Number, v.PostingDate, vd, 0, "Chứng từ ở trạng thái đã ghi sổ nhưng sổ cái không có bút toán.", ReconcileTarget.Voucher(v.Id));
                continue;
            }
            var key = v.Id.ToString();
            var totals = $"Chứng từ Nợ {vd.Vn()}, Có {vc.Vn()}; sổ cái Nợ {bd.Vn()}, Có {bc.Vn()}; chênh bên Nợ {(vd - bd).Vn()}, bên Có {(vc - bc).Vn()}.";
            if (own.Count > 1)
                sheet.Add(ReconcileStatus.Difference, "Chứng từ ghi sổ nhiều lần", v.Number, v.PostingDate, 1, own.Count, $"Một chứng từ có {own.Count} bút toán trên sổ cái. {totals}", ReconcileTarget.Voucher(v.Id), unit: "bút toán");
            foreach (var e in own.Where(e => e.PostingDate != v.PostingDate))
                sheet.Add(ReconcileStatus.Difference, "Ngày ghi sổ", v.Number, v.PostingDate, null, null, $"Chứng từ ngày {v.PostingDate.Vn()} nhưng bút toán ghi ngày {e.PostingDate.Vn()}.", ReconcileTarget.Voucher(v.Id));
            if (bd != bc)
                sheet.Lines.Add(new(ReconcileStatus.Difference, "Nợ và Có của bút toán", v.Number, v.PostingDate, bd, bc, bd - bc, null, $"Bút toán không cân. {totals}", ReconcileTarget.Voucher(v.Id), key));

            // Tiền hạch toán theo khóa dòng (không gồm nguyên tệ): thiếu, thừa hoặc sai số tiền.
            var moneyKeys = src.Select(x => (x.AccountId, x.PartnerId, x.Side, x.CostCenterId, x.SalesContractId))
                .Concat(bk.Select(x => (x.AccountId, x.PartnerId, x.Side, x.CostCenterId, x.SalesContractId))).Distinct()
                .OrderBy(k => k.Side).ThenBy(k => codes.GetValueOrDefault(k.AccountId, ""), StringComparer.Ordinal).ToList();
            var side = new Dictionary<Side, (decimal Plus, decimal Minus)> { [Side.Debit] = (0, 0), [Side.Credit] = (0, 0) };
            foreach (var k in moneyKeys)
            {
                bool Match(Guid a, Guid? p, Side sd, Guid? cc, Guid? sc) => a == k.AccountId && p == k.PartnerId && sd == k.Side && cc == k.CostCenterId && sc == k.SalesContractId;
                var left = src.Where(x => Match(x.AccountId, x.PartnerId, x.Side, x.CostCenterId, x.SalesContractId)).Sum(x => x.T);
                var right = bk.Where(x => Match(x.AccountId, x.PartnerId, x.Side, x.CostCenterId, x.SalesContractId)).Sum(x => x.T);
                if (left == right) continue;
                var diff = left - right;
                var (plus, minus) = side[k.Side];
                side[k.Side] = diff > 0 ? (plus + diff, minus) : (plus, minus - diff);
                var who = k.PartnerId is { } pid ? $", {partners.GetValueOrDefault(pid, "?")}" : "";
                var why = right == 0 ? "Chứng từ có dòng này nhưng sổ cái không có." : left == 0 ? "Sổ cái có dòng này nhưng chứng từ không có." : "Số tiền trên chứng từ khác số đã ghi sổ.";
                sheet.Lines.Add(new(ReconcileStatus.Difference, $"Chứng từ và sổ cái, bên {SideName(k.Side)}", $"{v.Number}, TK {codes.GetValueOrDefault(k.AccountId, "?")}{who}", v.PostingDate, left, right, diff, null,
                    $"{why} {totals}", ReconcileTarget.Voucher(v.Id), key));
            }
            // Số của sự cố: bên lệch nhiều nhất; lệch cùng bên giữa hai tài khoản (đổi tài khoản, đổi đối tượng) là một lần, không cộng hai lần.
            var worst = side.Select(x => (Amount: Math.Max(x.Value.Plus, x.Value.Minus), Net: x.Value.Plus - x.Value.Minus)).ToList();
            var amount = worst.Max(x => x.Amount);
            var netSide = worst.OrderByDescending(x => Math.Abs(x.Net)).First().Net;
            if (amount != 0 || bd != bc) sheet.Incidents[key] = (Math.Max(amount, Math.Abs(bd - bc)), amount != 0 ? netSide : bd - bc);

            // Nguyên tệ: so theo khóa dòng và loại tiền, đơn vị là mã nguyên tệ, không cộng vào tiền hạch toán.
            var fxKeys = src.Where(x => x.ForeignCurrency != null).Select(x => (x.AccountId, x.PartnerId, x.Side, x.ForeignCurrency))
                .Concat(bk.Where(x => x.ForeignCurrency != null).Select(x => (x.AccountId, x.PartnerId, x.Side, x.ForeignCurrency))).Distinct().ToList();
            foreach (var k in fxKeys)
            {
                var left = src.Where(x => x.AccountId == k.AccountId && x.PartnerId == k.PartnerId && x.Side == k.Side && x.ForeignCurrency == k.ForeignCurrency).Sum(x => x.F);
                var right = bk.Where(x => x.AccountId == k.AccountId && x.PartnerId == k.PartnerId && x.Side == k.Side && x.ForeignCurrency == k.ForeignCurrency).Sum(x => x.F);
                if (left == right) continue;
                var who = k.PartnerId is { } pid ? $", {partners.GetValueOrDefault(pid, "?")}" : "";
                sheet.Lines.Add(new(ReconcileStatus.Difference, $"Nguyên tệ trên chứng từ và sổ cái, bên {SideName(k.Side)}", $"{v.Number}, TK {codes.GetValueOrDefault(k.AccountId, "?")}{who}", v.PostingDate, left, right, left - right, k.ForeignCurrency,
                    $"Số nguyên tệ {k.ForeignCurrency} trên chứng từ khác số đã ghi sổ.", ReconcileTarget.Voucher(v.Id), key));
            }
        }
    }

    /// <summary>
    /// Khi một tài khoản đã lệch: liệt kê bút toán ghi thẳng vào tài khoản mà không qua phân hệ (lập tay, nhập từ ngoài). Đây là nơi cần xem trước, không phải kết luận,
    /// nên không cộng vào số tiền chênh lệch.
    /// </summary>
    private async Task SuspectsAsync(Scope s, Sheet sheet, IReadOnlyCollection<Guid> accounts, IQueryable<Guid>? linked, string module)
    {
        if (accounts.Count == 0) return;
        // Thứ tự ổn định (ngày, Id dòng) để mốc cắt không đổi giữa các lần chạy. Lấy thêm một dòng để biết còn nữa và ghi chú, không cắt im lặng.
        var limit = s.Full ? ListLimits.Rows : SuspectPreviewLimit;
        var rows = await DirectPostings.Query(db, s.Company, accounts, null, s.To, linked).OrderByDescending(x => x.PostingDate).ThenBy(x => x.LineId).Take(limit + 1).ToListAsync();
        foreach (var x in rows.Take(limit))
            // Gợi ý là danh sách cần xem, không phải chênh lệch đã xác định: mức Cảnh báo, không đếm vào số đối tượng lệch và tiền lệch (quyết định 9).
            sheet.Lines.Add(new(ReconcileStatus.Warning, "Bút toán không qua phân hệ", $"{x.Number}, TK {x.AccountCode}", x.PostingDate, x.Signed, null, null, null,
                $"Cần xem: ghi thẳng vào TK {x.AccountCode} mà {module} không có dòng tương ứng, có thể là nguyên nhân gây lệch.", ReconcileTarget.Voucher(x.VoucherId)));
        if (rows.Count > limit) sheet.Truncated = true;
        if (rows.Count > limit)
            sheet.Notes.Add(s.Full
                ? $"Còn hơn {((decimal)limit).Vn()} bút toán ghi thẳng vào tài khoản lệch mà {module} không có: mới liệt kê {((decimal)limit).Vn()} bút toán mới nhất đến {s.To.Vn()}, chọn ngày kết thúc sớm hơn để xem tiếp các bút toán cũ hơn."
                : $"Còn hơn {((decimal)limit).Vn()} bút toán ghi thẳng vào tài khoản lệch mà {module} không có: mới liệt kê {((decimal)limit).Vn()} bút toán mới nhất, mở xem đủ mục này để thấy hết.");
    }

    /// <summary>
    /// Tài khoản đã khớp số dư cuối nhưng trong kỳ có bút toán ghi thẳng, không qua phân hệ (ví dụ Nợ kho rồi Có kho bằng chứng từ thường): dòng cần xác minh, mức Cảnh báo,
    /// không cộng vào tiền lệch (quyết định 11 đến 13).
    /// </summary>
    private async Task StraysInPeriodAsync(Scope s, Sheet sheet, IReadOnlyCollection<Guid> accounts, IQueryable<Guid>? linked, string check, string note)
    {
        if (accounts.Count == 0) return;
        var limit = s.Full ? ListLimits.Rows : SuspectPreviewLimit;
        var rows = await DirectPostings.Query(db, s.Company, accounts, s.From, s.To, linked).OrderByDescending(x => x.PostingDate).ThenBy(x => x.LineId).Take(limit + 1).ToListAsync();
        foreach (var x in rows.Take(limit))
            sheet.Lines.Add(new(ReconcileStatus.Warning, check, $"{x.Number}, TK {x.AccountCode}", x.PostingDate, x.Signed, null, null, null, note, ReconcileTarget.Voucher(x.VoucherId)));
        if (rows.Count > limit) sheet.Truncated = true;
        if (rows.Count > limit)
            sheet.Notes.Add($"Còn hơn {((decimal)limit).Vn()} dòng \"{check}\" trong kỳ: {(s.Full ? "chọn khoảng ngày ngắn hơn để xem tiếp" : "mở xem đủ mục này để thấy hết")}.");
    }

    private async Task InventoryAsync(Scope s, Sheet sheet)
    {
        var rows = await stock.ReconcileAsync(s.Ctx, s.To);
        // Kho bình quân cuối tháng: sau lần tính giá, sổ kho giảm theo ngày xuất còn bút toán ghi ngày cuối kỳ. Phần chênh đúng bằng giá trị đó là chênh do thời điểm,
        // tách thành dòng chuyển kỳ; phần còn lại (nếu có) vẫn là chênh lệch.
        foreach (var r in rows.Where(r => r.UnpostedCostingValue != 0 && r.Difference != 0))
            sheet.Add(ReconcileStatus.CarryOver, "Sổ kho và sổ cái", $"TK {r.AccountCode}, giá xuất bình quân cuối tháng", s.To, r.UnpostedCostingValue, 0,
                "Đã tính giá xuất bình quân cuối tháng: sổ kho đã trừ theo ngày xuất, bút toán giá vốn ghi ngày cuối kỳ nên chưa có trong sổ cái ở ngày xem.", new("stock", Tab: "costing"));
        var wrong = rows.Where(r => r.Difference - r.UnpostedCostingValue != 0).ToList();
        foreach (var r in wrong)
            sheet.Add(ReconcileStatus.Difference, "Sổ kho và sổ cái", $"TK {r.AccountCode}", s.To, r.StockValue - r.UnpostedCostingValue, r.LedgerBalance,
                r.UnpostedCostingValue != 0 ? "Giá trị tồn trên sổ kho khác số dư tài khoản, ngoài phần chênh do tính giá bình quân cuối tháng." : "Giá trị tồn trên sổ kho khác số dư tài khoản.", ReconcileTarget.Ledger(r.AccountId));
        await SuspectsAsync(s, sheet, wrong.Select(r => r.AccountId).ToList(), null, "sổ kho");
        await StraysInPeriodAsync(s, sheet, rows.Select(r => r.AccountId).Except(wrong.Select(r => r.AccountId)).ToList(), null, "Bút toán vào TK kho không có phiếu kho",
            "Số dư cuối vẫn khớp, nhưng bút toán này ghi thẳng vào TK kho bằng chứng từ thường, không có phiếu nhập, xuất: cần xác minh có đúng nghiệp vụ kho không.");
        sheet.Notes.Add($"Tồn kho đến {s.To.Vn()}: sổ kho {rows.Sum(r => r.StockValue).Vn()}, sổ cái {rows.Sum(r => r.LedgerBalance).Vn()}.");

        // Xuất kho bình quân cuối tháng chưa tính giá: hàng đã ra khỏi kho theo số lượng nhưng chưa có giá vốn.
        var unpriced = await (from m in db.StockMovements join d in db.StockDocuments on m.DocumentId equals d.Id join i in db.Items on m.ItemId equals i.Id
                              where m.CompanyId == s.Company && m.MovementDate <= s.To && m.Quantity < 0 && !db.StockValuations.Any(v => v.MovementId == m.Id && v.VoidedAt == null)
                                    && m.ReversesMovementId == null && !db.StockMovements.Any(r => r.ReversesMovementId == m.Id)
                              select new { d.Id, d.Number, m.MovementDate, i.Code, i.Unit, m.Quantity }).AsNoTracking().ToListAsync();
        var periods = await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == s.Company && p.EndDate <= s.To).Select(p => new { p.StartDate, p.EndDate }).ToListAsync();
        foreach (var u in unpriced)
        {
            var ended = periods.Any(p => p.StartDate <= u.MovementDate && p.EndDate >= u.MovementDate);
            sheet.Add(ended ? ReconcileStatus.Warning : ReconcileStatus.CarryOver, "Xuất kho chưa có giá vốn", $"{u.Number}, {u.Code}", u.MovementDate, -u.Quantity, 0,
                ended ? "Tháng đã hết mà chưa chạy tính giá xuất kho: giá vốn và tồn kho chưa đúng." : "Kho tính giá bình quân cuối tháng: chờ chạy tính giá khi hết tháng.", new("stock", Tab: "costing"), unit: u.Unit);
        }

        foreach (var f in await stock.FifoDifferencesAsync(s.Company, s.To))
            sheet.Add(ReconcileStatus.Difference, "Lớp nhập trước xuất trước và sổ kho", $"Kho {f.WarehouseCode}, {f.ItemCode}", s.To, f.LayerValue, f.BookValue, "Giá trị các lô còn lại dựng từ lịch sử khác giá trị sổ kho: lần xuất tiếp theo sẽ lấy giá sai.", new("stock", Tab: "card"));
    }

    private async Task SubledgerAsync(Scope s, Sheet sheet)
    {
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == s.Company && a.OpenItemNature != OpenItemNature.None).ToListAsync();
        if (accounts.Count == 0)
        {
            // Phân biệt không áp dụng (sổ không có đối tượng nào) với chưa cấu hình (có số dư theo đối tượng mà chưa khai tài khoản theo dõi theo khoản): chưa cấu hình không phải Khớp.
            var withPartner = await (from l in db.JournalLines join a in db.Accounts on l.AccountId equals a.Id
                                     where l.CompanyId == s.Company && l.PartnerId != null && l.PostingDate <= s.To
                                     group l by new { a.Id, a.Code } into g select new { g.Key.Id, g.Key.Code, Lines = g.Count() }).AsNoTracking().ToListAsync();
            if (withPartner.Count == 0) { sheet.Notes.Add("Không áp dụng: sổ cái chưa có dòng nào ghi đối tượng và công ty chưa có tài khoản nào theo dõi công nợ theo khoản."); return; }
            sheet.Add(ReconcileStatus.Warning, "Chưa cấu hình", "Tài khoản theo dõi công nợ theo khoản", s.To, null, null,
                $"Chưa khai tài khoản nào theo dõi công nợ theo khoản (phải thu, phải trả) nên chưa so được sổ chi tiết với sổ cái; sổ cái có {withPartner.Sum(x => x.Lines)} dòng ghi đối tượng trên "
                + $"TK {string.Join(", ", withPartner.Select(x => x.Code).Order(StringComparer.Ordinal).Take(10))}{(withPartner.Count > 10 ? "…" : "")}. Khai tính chất công nợ của tài khoản ở Thiết lập rồi đối chiếu lại.",
                new("accounts"));
            return;
        }
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == s.Company).ToDictionaryAsync(p => p.Id, p => $"{p.Code} {p.Name}");
        string Who(Guid? id) => id is { } p ? partners.GetValueOrDefault(p, "?") : "không có đối tượng";
        foreach (var r in (await settlement.ReconcileAsync(s.Ctx, s.To)).Rows)
        {
            var nature = accounts.First(a => a.Id == r.AccountId).OpenItemNature;
            var arap = new ReconcileTarget("arap", nature == OpenItemNature.Receivable ? "Sales" : "Purchase", AccountId: r.AccountId, PartnerId: r.PartnerId);
            if (r.Overallocated != 0)
            {
                // Phân bổ vượt không làm lệch số dư (hai dòng cùng giảm) nên không trùng với dòng chênh số dư: số tiền là phần vượt, giữ số của dòng và số đã phân bổ.
                sheet.Add(ReconcileStatus.Difference, "Phân bổ công nợ", $"TK {r.AccountCode}, {Who(r.PartnerId)}", s.To, r.LineAmount, r.Allocated,
                    $"{r.Issue} Dòng {r.LineAmount.Vn()} đã phân bổ {r.Allocated.Vn()}, phân bổ vượt {r.Overallocated.Vn()}: hủy phân bổ sai ở màn Công nợ.", r.VoucherId is { } vid ? ReconcileTarget.Voucher(vid) : arap, difference: r.Overallocated);
                continue;
            }
            sheet.Add(ReconcileStatus.Difference, "Sổ chi tiết và sổ cái", $"TK {r.AccountCode}, {Who(r.PartnerId)}", s.To, r.SubledgerBalance, r.LedgerBalance,
                (r.Issue ?? "Tổng các khoản còn mở khác số dư tài khoản của đối tượng.") + $" Khoản mở: Nợ {r.SubledgerDebit.Vn()}, Có {r.SubledgerCredit.Vn()}; sổ cái dư {(r.LedgerBalance >= 0 ? "Nợ" : "Có")} {Math.Abs(r.LedgerBalance).Vn()}.",
                r.PartnerId is null ? ReconcileTarget.Ledger(r.AccountId) : arap);
        }

        var ids = accounts.Select(a => a.Id).ToList();
        var sums = (await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == s.Company && ids.Contains(l.AccountId) && l.PartnerId != null && l.PostingDate <= s.To)
                .GroupBy(l => new { l.AccountId, l.PartnerId, l.Side }).Select(g => new { g.Key.AccountId, g.Key.PartnerId, g.Key.Side, T = g.Sum(x => x.Amount) }).ToListAsync())
            .GroupBy(x => (x.AccountId, x.PartnerId)).Select(g => (g.Key.AccountId, g.Key.PartnerId, Balance: g.Sum(x => (int)x.Side * x.T))).ToList();
        foreach (var a in accounts)
        {
            var receivable = a.OpenItemNature == OpenItemNature.Receivable;
            var own = sums.Where(x => x.AccountId == a.Id).ToList();
            foreach (var x in own.Where(x => receivable ? x.Balance < 0 : x.Balance > 0))
                sheet.Add(ReconcileStatus.Warning, "Số dư ngược chiều", $"TK {a.Code}, {Who(x.PartnerId)}", s.To, x.Balance, null,
                    receivable ? "Tài khoản phải thu đang dư Có: đúng nếu khách trả trước, sai nếu thu tiền ghi nhầm người hoặc hóa đơn chưa ghi sổ." : "Tài khoản phải trả đang dư Nợ: đúng nếu ứng trước cho người bán, sai nếu chi tiền ghi nhầm người hoặc hóa đơn mua chưa ghi sổ.",
                    new("arap", receivable ? "Sales" : "Purchase", AccountId: a.Id, PartnerId: x.PartnerId));
        }
        sheet.Notes.Add($"Số dư sổ cái đến {s.To.Vn()}: phải thu {sums.Where(x => accounts.Any(a => a.Id == x.AccountId && a.OpenItemNature == OpenItemNature.Receivable)).Sum(x => x.Balance).Vn()}, phải trả {(-sums.Where(x => accounts.Any(a => a.Id == x.AccountId && a.OpenItemNature == OpenItemNature.Payable)).Sum(x => x.Balance)).Vn()}.");
    }

    /// <summary>
    /// Sổ theo dõi tạm ứng tại ngày cuối ↔ số dư TK vai trò ADVANCE trên sổ cái và sổ chi tiết theo nhân viên. Bút toán ghi thẳng vào TK tạm ứng không qua hồ sơ tạm ứng,
    /// hoặc chứng từ của khoản tạm ứng ghi cho đối tượng khác, là dòng lệch đúng số tiền, mở thẳng chứng từ.
    /// </summary>
    private async Task AdvancesAsync(Scope s, Sheet sheet)
    {
        var (account, rows, stray) = await advances.BookAsync(s.Company, s.To);
        if (account is not { } aid)
        {
            if (await db.AdvanceRequests.AnyAsync(a => a.CompanyId == s.Company))
                sheet.Add(ReconcileStatus.Warning, "Sổ theo dõi tạm ứng và sổ cái", "Vai trò tài khoản", null, null, null, "Chưa khai tài khoản cho vai trò ADVANCE (tạm ứng nhân viên) nên chưa so được sổ tạm ứng với sổ cái.", new("setup", Tab: "roles"));
            else sheet.Notes.Add("Công ty chưa khai tài khoản tạm ứng (vai trò ADVANCE) và chưa có đề nghị tạm ứng.");
            return;
        }
        var code = await db.Accounts.AsNoTracking().Where(a => a.Id == aid).Select(a => a.Code).FirstAsync();
        var partners = await db.BusinessPartners.AsNoTracking().Where(p => p.CompanyId == s.Company).ToDictionaryAsync(p => p.Id, p => $"{p.Code} {p.Name}");
        string Who(Guid? id) => id is { } p ? partners.GetValueOrDefault(p, "?") : "không có đối tượng";
        var check = $"Sổ theo dõi tạm ứng và sổ cái TK {code}";
        var owned = rows.ToDictionary(r => r.Id);
        var numbers = stray.Select(x => x.VoucherId).Distinct().ToList();
        var vouchers = await db.Vouchers.AsNoTracking().Where(v => numbers.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => (v.Number, v.SourceSystem, v.SourceId));
        foreach (var g in stray.GroupBy(x => (x.VoucherId, x.PartnerId)))
        {
            var amount = g.Sum(x => x.Signed);
            if (amount == 0) continue;
            var (number, source, sourceId) = vouchers[g.Key.VoucherId];
            var ofAdvance = source == Hak.Application.Advances.AdvanceService.Source && Hak.Application.Advances.AdvanceBook.AdvanceIdOf(sourceId) is { } adv && owned.ContainsKey(adv);
            sheet.Add(ReconcileStatus.Difference, check, $"{number}, {Who(g.Key.PartnerId)}", g.Max(x => x.Date), 0, amount,
                ofAdvance ? "Chứng từ của khoản tạm ứng ghi TK tạm ứng cho đối tượng khác người nhận tạm ứng: sửa đối tượng trên chứng từ (đảo và lập lại)."
                          : "Bút toán ghi thẳng vào TK tạm ứng, không qua hồ sơ tạm ứng: lập đề nghị tạm ứng và chi qua màn Tạm ứng, hoặc đảo bút toán nếu ghi nhầm tài khoản.",
                ReconcileTarget.Voucher(g.Key.VoucherId));
        }
        var ledgerTotal = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == s.Company && l.AccountId == aid && l.PostingDate <= s.To)
            .GroupBy(l => l.Side).Select(g => new { g.Key, T = g.Sum(x => x.Amount) }).ToListAsync();
        var ledger = ledgerTotal.Sum(x => (int)x.Key * x.T);
        var book = rows.Sum(r => r.Outstanding);
        foreach (var r in rows.Where(r => r.Owed > 0 && !r.SettlementPending))
            sheet.Add(ReconcileStatus.CarryOver, "Chi vượt tạm ứng chờ chi bổ sung", $"{r.Number}, {r.EmployeeCode} {r.EmployeeName}", s.To, -r.Owed, -r.Owed,
                "Quyết toán ghi nhận phần chi vượt, công ty còn phải trả nhân viên: lập phiếu chi hoặc lệnh thanh toán chi bổ sung ở màn Tạm ứng.", new("advances", OpenType: "advance", OpenId: r.Id), 0);
        sheet.Notes.Add($"Đến {s.To.Vn()}: sổ theo dõi tạm ứng còn {book.Vn()} ({rows.Count(r => r.Outstanding > 0)} khoản đang giữ tiền, {rows.Count(r => r.OverdueDays > 0)} khoản quá hạn quyết toán); số dư sổ cái TK {code} {ledger.Vn()}.");
    }

    private async Task AssetsAsync(Scope s, Sheet sheet)
    {
        var rows = await assets.ReconcileAsync(s.Ctx, s.To);
        foreach (var r in rows.Where(r => r.NoCards && r.LedgerBalance != 0))
            sheet.Add(ReconcileStatus.Warning, "Tài khoản tài sản chưa gắn thẻ", $"TK {r.AccountCode} ({r.Kind.ToLowerInvariant()})", s.To, 0, r.LedgerBalance,
                "Tài khoản có số dư nhưng chưa có thẻ tài sản nào trên sổ: nguồn chưa gắn thẻ. Lập thẻ cho số dư này, hoặc đảo bút toán nếu ghi nhầm tài khoản.", ReconcileTarget.Ledger(r.AccountId));
        var wrong = rows.Where(r => !r.NoCards && r.Difference != 0).ToList();
        foreach (var r in wrong)
            sheet.Add(ReconcileStatus.Difference, "Thẻ tài sản và sổ cái", $"TK {r.AccountCode} ({r.Kind.ToLowerInvariant()})", s.To, r.RegisterBalance, r.LedgerBalance, "Tổng trên các thẻ khác số dư tài khoản.", ReconcileTarget.Ledger(r.AccountId), difference: r.RegisterBalance - r.LedgerBalance);
        await SuspectsAsync(s, sheet, wrong.Select(r => r.AccountId).ToList(), db.AssetCostSources.Where(c => c.CompanyId == s.Company).Select(c => c.JournalLineId)
            .Concat(from x in db.AssetImprovementSources join i in db.AssetImprovements on x.ImprovementId equals i.Id where i.CompanyId == s.Company && i.VoidedAt == null select x.JournalLineId), "thẻ tài sản");
        sheet.Notes.Add(rows.Count(r => !r.NoCards) == 0 ? "Chưa có thẻ tài sản nào trên sổ đến ngày này." : $"Đã so {rows.Count(r => !r.NoCards)} tài khoản nguyên giá, hao mòn và giá trị còn phân bổ.");

        // Chi phí của kỳ: kỳ đã hết mà còn thẻ đang dùng nhưng chưa chạy khấu hao thì hao mòn và chi phí phân bổ đều thiếu.
        if (s.EndedPeriods.LastOrDefault() is { } p && await db.LongTermAssets.AnyAsync(a => a.CompanyId == s.Company && a.Status == Domain.Assets.AssetStatus.Active && a.ScheduleStartDate <= p.EndDate)
            && !await db.DepreciationRuns.AnyAsync(r => r.CompanyId == s.Company && r.Status == Domain.Assets.DepreciationRunStatus.Active && r.PeriodEnd >= p.EndDate))
            sheet.Add(ReconcileStatus.Warning, "Khấu hao, phân bổ của kỳ", $"Kỳ {p.PeriodNo}", p.EndDate, null, null, "Kỳ đã hết nhưng chưa chạy khấu hao, phân bổ.", new("depreciation", PeriodId: p.Id));
    }

    private async Task LoansAsync(Scope s, Sheet sheet)
    {
        var rows = await loans.ReconcileAsync(s.Ctx, s.To);
        var wrong = rows.Where(r => r.Difference != 0).ToList();
        foreach (var r in wrong)
            sheet.Add(ReconcileStatus.Difference, "Khế ước vay và sổ cái", $"TK {r.AccountCode}, {r.LenderCode}", s.To, r.RegisterBalance + r.RevaluationAdjustments, r.LedgerBalance,
                r.RevaluationAdjustments == 0 ? "Dư nợ gốc trên khế ước khác số dư tài khoản." : $"Dư nợ gốc trên khế ước {r.RegisterBalance.Vn()} cộng đánh giá lại tỷ giá {r.RevaluationAdjustments.Vn()} khác số dư tài khoản.", ReconcileTarget.Ledger(r.AccountId));
        await SuspectsAsync(s, sheet, wrong.Select(r => r.AccountId).Distinct().ToList(), db.LoanLinks.Where(l => l.CompanyId == s.Company).Select(l => l.JournalLineId), "khế ước vay");
        foreach (var o in await loans.OutsideContractsAsync(s.Ctx, s.To))
            sheet.Add(ReconcileStatus.Warning, "Tài khoản vay chưa gắn khế ước", o.PartnerCode is null ? $"TK {o.AccountCode}, không có đối tượng" : $"TK {o.AccountCode}, {o.PartnerCode}", s.To, 0, o.Balance,
                o.PartnerCode is null ? $"{o.Lines} dòng trên TK vay không ghi đối tượng: chưa phân loại vào khế ước nào. Sửa đối tượng (đảo và lập lại) hoặc lập khế ước."
                                      : $"Đối tượng {o.PartnerCode} có số dư trên TK vay nhưng chưa có khế ước trên tài khoản này: lập khế ước, hoặc đảo bút toán nếu ghi nhầm.", ReconcileTarget.Ledger(o.AccountId));
        sheet.Notes.Add(rows.Count == 0 ? "Chưa có khế ước vay nào đến ngày này." : $"Dư nợ gốc: khế ước {rows.Sum(r => r.RegisterBalance + r.RevaluationAdjustments).Vn()}, sổ cái {rows.Sum(r => r.LedgerBalance).Vn()}.");
    }

    private async Task CashAsync(Scope s, Sheet sheet)
    {
        var counts = await db.CashCounts.AsNoTracking().Where(c => c.CompanyId == s.Company && c.CountDate >= s.From && c.CountDate <= s.To && c.Status != CashCountStatus.Cancelled).ToListAsync();
        var adjustIds = counts.Where(c => c.AdjustmentVoucherId != null).Select(c => c.AdjustmentVoucherId!.Value).ToList();
        var adjusted = await db.Vouchers.AsNoTracking().Where(v => adjustIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => new { v.Number, v.Status });
        foreach (var c in counts)
        {
            if (c.Status == CashCountStatus.Draft) { sheet.Add(ReconcileStatus.CarryOver, "Kiểm kê quỹ và sổ quỹ", c.Currency is null ? c.Number : $"{c.Number} ({c.Currency})", c.CountDate, c.CountedTotal, null, "Biên bản còn nháp: người khác người đếm phải xác nhận.", new("cashcount")); continue; }
            if (c.Difference is null or 0) continue;
            var fix = c.AdjustmentVoucherId is { } id ? adjusted.GetValueOrDefault(id) : null;
            if (fix is { Status: VoucherStatus.Posted }) continue;
            var live = fix is not null && fix.Status is not (VoucherStatus.Cancelled or VoucherStatus.Reversed);
            sheet.Add(live ? ReconcileStatus.CarryOver : ReconcileStatus.Difference, "Kiểm kê quỹ và sổ quỹ", c.Currency is null ? c.Number : $"{c.Number} ({c.Currency})", c.CountDate, c.CountedTotal, c.BookBalance,
                live ? $"Chứng từ xử lý chênh lệch {fix!.Number} chưa ghi sổ." : $"Quỹ {(c.Difference < 0 ? "thiếu" : "thừa")} so với sổ, chưa lập chứng từ xử lý.", live ? ReconcileTarget.Voucher(c.AdjustmentVoucherId!.Value) : new("cashcount"));
        }

        var statements = await db.BankStatements.AsNoTracking().Where(b => b.CompanyId == s.Company && b.FromDate <= s.To).Select(b => new { b.BankAccountId, b.ToDate, b.Currency }).ToListAsync();
        var functional = await db.Companies.Where(c => c.Id == s.Company).Select(c => c.FunctionalCurrency).FirstAsync();
        var codes = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == s.Company && a.CashKind == CashKind.Bank).ToDictionaryAsync(a => a.Id, a => a.Code);
        foreach (var g in statements.GroupBy(b => new { b.BankAccountId, b.Currency }))
        {
            var (code, covered) = (codes.GetValueOrDefault(g.Key.BankAccountId, "?") + (g.Key.Currency is null ? "" : $" ({g.Key.Currency})"), g.Max(b => b.ToDate));
            var r = await bank.ReportAsync(s.Ctx, g.Key.BankAccountId, s.To, g.Key.Currency ?? functional);
            foreach (var l in r.StatementOnly)
                sheet.Add(ReconcileStatus.CarryOver, "Sao kê và sổ tiền gửi", $"TK {code}, {(l.BankReference.Length > 0 ? l.BankReference : l.Description)}", l.TransactionDate, l.Amount, 0,
                    l.Status == StatementLineStatus.PendingConfirmation ? "Dòng sao kê đã có gợi ý khớp, chờ xác nhận." : "Ngân hàng đã ghi nhưng sổ chưa có (phí, lãi, tiền về chưa hạch toán) hoặc chưa ghép.", new("bank", Tab: "recon"));
            // Khoản ghi sổ sau ngày cuối của sao kê thì chưa có sao kê để so: không phải chênh lệch, nhưng chưa kiểm tra được nên là Cảnh báo (quyết định 7).
            var bookOnly = r.BookOnly.Where(l => l.PostingDate <= covered).ToList();
            var after = r.BookOnly.Where(l => l.PostingDate > covered && l.PostingDate >= s.From).ToList();
            if (after.Count > 0)
                sheet.Add(ReconcileStatus.Warning, "Thiếu sao kê", $"TK {code}", s.To, null, after.Sum(l => l.SignedAmount),
                    $"Sao kê mới đến {covered.Vn()}: {after.Count} giao dịch ghi sổ từ {after.Min(l => l.PostingDate).Vn()} đến {after.Max(l => l.PostingDate).Vn()} chưa có sao kê để đối chiếu. Nhập sao kê tiếp theo.", new("bank", Tab: "recon"));
            var lineIds = bookOnly.Select(l => l.JournalLineId).ToList();
            var vouchers = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id where lineIds.Contains(l.Id) select new { l.Id, e.VoucherId }).ToDictionaryAsync(x => x.Id, x => x.VoucherId);
            foreach (var l in bookOnly)
                sheet.Add(ReconcileStatus.CarryOver, "Sao kê và sổ tiền gửi", $"TK {code}, {l.VoucherNumber}", l.PostingDate, 0, l.SignedAmount, "Sổ đã ghi nhưng sao kê chưa có hoặc chưa ghép: tiền đang chuyển, hoặc ghi nhầm.", ReconcileTarget.Voucher(vouchers[l.JournalLineId]));
            if (r.UnexplainedDifference is { } u && u != 0)
                sheet.Add(ReconcileStatus.Difference, "Số dư sao kê và số dư sổ", $"TK {code}", s.To, r.StatementBalance, r.BookBalance, "Sau khi trừ các khoản chưa ghép vẫn còn chênh: sao kê thiếu ngày, sai số dư đầu hoặc số dư đầu kỳ trên sổ chưa đúng.", new("bank", Tab: "recon"), difference: u);
        }
        // Tài khoản tiền gửi có phát sinh trong kỳ mà chưa có sao kê nào: không kiểm tra được thì là Cảnh báo, không phải Khớp (quyết định 7).
        var active = await db.JournalLines.AsNoTracking().Where(l => l.CompanyId == s.Company && l.PostingDate >= s.From && l.PostingDate <= s.To && codes.Keys.Contains(l.AccountId))
            .GroupBy(l => l.AccountId).Select(g => new { AccountId = g.Key, Count = g.Count(), Net = g.Sum(l => (int)l.Side * l.Amount) }).ToListAsync();
        foreach (var a in active.Where(a => statements.All(b => b.BankAccountId != a.AccountId)).OrderBy(a => codes[a.AccountId], StringComparer.Ordinal))
            sheet.Add(ReconcileStatus.Warning, "Thiếu sao kê", $"TK {codes[a.AccountId]}", s.To, null, a.Net,
                $"Chưa có sao kê để đối chiếu: {a.Count} dòng ghi sổ trong kỳ. Nhập sao kê của kỳ này.", new("bank", Tab: "recon"));
        foreach (var x in await Hak.Application.Fx.FxPaymentService.AverageShiftsAsync(db, s.Company, s.From, s.To))
            sheet.Add(ReconcileStatus.Warning, "Chi ngoại tệ và giá bình quân", $"{x.VoucherNumber}, TK {x.AccountCode} {x.Currency}", x.Date, x.Expected, x.Booked,
                $"Có chứng từ ngoại tệ ghi lùi ngày sau khi phiếu chi {x.Foreign.Vn(2)} {x.Currency} đã ghi: theo đúng thứ tự, giá trị xuất quỹ là {x.Expected.Vn()} thay vì {x.Booked.Vn()}. Phiếu đã ghi không tự sửa; xử lý theo quy trình duyệt.", ReconcileTarget.Voucher(x.VoucherId));
        sheet.Notes.Add($"{counts.Count} biên bản kiểm kê quỹ trong kỳ.");
    }
}
