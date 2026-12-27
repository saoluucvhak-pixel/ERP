using System.Text.RegularExpressions;
using Hak.Application.Common;
using Hak.Application.Regime;
using Hak.Application.Reports;
using Hak.Application.Rules;
using Hak.Application.Tax;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Reports;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Application.Reconciliation;

/// <summary>Nhóm 2 (tiếp): thuế, lương, báo cáo tài chính.</summary>
public sealed partial class ReconciliationCenterService
{
    private async Task TaxAsync(Scope s, Sheet sheet)
    {
        var roles = await RolesAsync(s.Company, "VAT_INPUT", "VAT_OUTPUT");
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == s.Company).ToListAsync();
        var cash = accounts.Where(a => a.CashKind != CashKind.None).Select(a => a.Id).ToHashSet();
        var activity = false;
        foreach (var (direction, role, name) in new[] { (TaxDirection.Output, "VAT_OUTPUT", "đầu ra"), (TaxDirection.Input, "VAT_INPUT", "đầu vào") })
        {
            var sales = direction == TaxDirection.Output;
            var listing = (await vat.LedgerListingAsync(s.Ctx, direction, s.From, s.To)).ToDictionary(x => x.InvoiceId);
            activity |= listing.Count > 0;
            if (!roles.TryGetValue(role, out var root))
            {
                if (listing.Values.Any(x => x.VatAmount != 0)) sheet.Add(ReconcileStatus.Warning, $"Thuế {name} trên sổ cái và bảng kê", "Vai trò tài khoản", null, null, listing.Values.Sum(x => x.VatAmount), $"Chưa khai tài khoản cho vai trò {role} nên chưa so được với sổ cái.", new("setup", Tab: "roles"));
                continue;
            }
            // Ghép từng chứng từ của sổ cái với từng hóa đơn của bảng kê: tổng các dòng lệch đúng bằng chênh lệch giữa hai tổng.
            var ids = VatOffsetService.Subtree(accounts, root).Select(a => a.Id).ToList();
            var offsets = db.Vouchers.Where(v => v.CompanyId == s.Company && v.SourceSystem == VatOffsetService.SourceSystem).Select(v => v.Id);
            var lines = await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                               where l.CompanyId == s.Company && ids.Contains(l.AccountId) && l.PostingDate >= s.From && l.PostingDate <= s.To
                                     && v.VoucherType != VoucherTypes.OpeningBalance && v.VoucherType != VoucherTypes.RegimeConversion && !offsets.Contains(v.Id) && (v.ReversesVoucherId == null || !offsets.Contains(v.ReversesVoucherId.Value))
                               group l by new { v.Id, v.Number, v.PostingDate, v.ReversesVoucherId, l.Side } into g select new { g.Key.Id, g.Key.Number, g.Key.PostingDate, g.Key.ReversesVoucherId, g.Key.Side, T = g.Sum(x => x.Amount) }).ToListAsync();
            var vouchers = lines.GroupBy(x => x.Id).Select(g => (g.Key, g.First().Number, g.First().PostingDate, Root: g.First().ReversesVoucherId ?? g.Key, Tax: g.Sum(x => (int)x.Side * x.T) * (sales ? -1 : 1))).ToList();
            var rootIds = vouchers.Select(v => v.Root).Distinct().ToList();
            var listed = listing.Keys.ToList();
            var known = await db.CommercialInvoices.AsNoTracking().Where(i => i.CompanyId == s.Company && (listed.Contains(i.Id) || i.VoucherId != null && rootIds.Contains(i.VoucherId.Value)))
                .Select(i => new { i.Id, i.Number, i.PostingDate, i.Status, i.VoucherId, i.InvoiceSeries, i.InvoiceNo }).ToListAsync();
            var byVoucher = known.Where(i => i.VoucherId != null).ToDictionary(i => i.VoucherId!.Value);
            var check = $"Thuế {name} trên sổ cái và bảng kê";
            foreach (var i in known)
            {
                var booked = vouchers.Where(v => v.Root == i.VoucherId).Sum(v => v.Tax);
                var inListing = listing.TryGetValue(i.Id, out var row);
                var declared = row?.VatAmount ?? 0;
                if (booked == declared) continue;
                var moved = i.PostingDate < s.From || i.PostingDate > s.To || i.Status == InvoiceStatus.Reversed || !inListing && i.Status == InvoiceStatus.Posted;
                var why = i.Status == InvoiceStatus.Reversed ? "Hóa đơn và bút toán đảo nằm ở hai kỳ khác nhau: bảng kê chỉ gồm hóa đơn còn hiệu lực."
                    : inListing && moved ? $"Hóa đơn hạch toán ngày {i.PostingDate.Vn()} nhưng kê khai ở kỳ này theo ngày nhận." : moved ? "Hóa đơn hạch toán ở kỳ này nhưng kê khai ở kỳ khác theo ngày nhận."
                    : "Thuế trên hóa đơn khác thuế đã ghi sổ.";
                sheet.Add(moved ? ReconcileStatus.CarryOver : ReconcileStatus.Difference, check, $"{i.Number}, {i.InvoiceSeries}/{i.InvoiceNo}", i.PostingDate, booked, declared, why, ReconcileTarget.Invoice(i.Id, sales));
            }
            // Hóa đơn mua vào kê trên bảng kê hoàn ứng: thuế ghi trên chứng từ quyết toán của đợt phải bằng tổng thuế các hóa đơn của đợt đó.
            var fromAdvances = listing.Values.Where(x => x.AdvanceId != null).Select(x => x.InvoiceId).ToList();
            var roundOf = fromAdvances.Count == 0 ? new Dictionary<Guid, Guid>()
                : await (from l in db.AdvanceSettlementLines.AsNoTracking() join r in db.AdvanceSettlements.AsNoTracking() on l.SettlementId equals (Guid?)r.Id
                         where fromAdvances.Contains(l.Id) && r.VoucherId != null select new { l.Id, Voucher = r.VoucherId!.Value }).ToDictionaryAsync(x => x.Id, x => x.Voucher);
            foreach (var g in listing.Values.Where(x => roundOf.ContainsKey(x.InvoiceId)).GroupBy(x => roundOf[x.InvoiceId]))
            {
                var booked = vouchers.Where(v => v.Root == g.Key).Sum(v => v.Tax);
                var declared = g.Sum(x => x.VatAmount);
                if (booked != declared)
                    sheet.Add(ReconcileStatus.Difference, check, $"{g.First().Number}, {string.Join("; ", g.Select(x => $"{x.Series}/{x.InvoiceNo}"))}", g.Max(x => x.PostingDate), booked, declared,
                        "Thuế trên hóa đơn của bảng kê hoàn ứng khác thuế đã ghi trên chứng từ quyết toán.", ReconcileTarget.Voucher(g.Key));
            }
            var advanceRounds = roundOf.Values.ToHashSet();
            // Nợ TK thuế đầu ra đối ứng tiền là nộp thuế, không phải thuế phát sinh.
            var loose = vouchers.Where(v => v.Tax != 0 && !byVoucher.ContainsKey(v.Root) && !advanceRounds.Contains(v.Root)).ToList();
            var looseIds = loose.Select(v => v.Key).ToList();
            var paying = sales && looseIds.Count > 0 ? await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id where looseIds.Contains(e.VoucherId) && cash.Contains(l.AccountId) select e.VoucherId).Distinct().ToListAsync() : [];
            var paid = loose.Where(v => v.Tax < 0 && paying.Contains(v.Key)).ToList();
            var net = loose.Except(paid).GroupBy(v => v.Root).Where(g => g.Sum(v => v.Tax) != 0).SelectMany(g => g).ToList();   // chứng từ và bút toán đảo cùng kỳ tự hết
            var withheld = net.Count == 0 ? [] : (await db.WithholdingTaxEntries.AsNoTracking().Where(x => x.CompanyId == s.Company && x.VatTax != 0).Select(x => x.VoucherId).ToListAsync()).ToHashSet();
            foreach (var v in net.Where(v => withheld.Contains(v.Root)))
                sheet.Add(ReconcileStatus.CarryOver, check, v.Number, v.PostingDate, v.Tax, 0, "Thuế GTGT nhà thầu nộp thay: kê ở bảng kê 01/NTNN, không nằm trong bảng kê hóa đơn.", ReconcileTarget.Voucher(v.Key));
            net.RemoveAll(v => withheld.Contains(v.Root));
            foreach (var v in net)
                sheet.Add(ReconcileStatus.Difference, check, v.Number, v.PostingDate, v.Tax, 0, $"Bút toán ghi thẳng vào tài khoản thuế {name}, không có hóa đơn nên không nằm trong bảng kê.", ReconcileTarget.Voucher(v.Key));
            // Hóa đơn không có thuế: vẫn phải có trên bảng kê.
            var kind = sales ? InvoiceKind.Sales : InvoiceKind.Purchase;
            var elsewhere = await db.CommercialInvoices.AsNoTracking().Where(i => i.CompanyId == s.Company && i.Kind == kind && i.Status == InvoiceStatus.Posted && i.PostingDate >= s.From && i.PostingDate <= s.To && !listed.Contains(i.Id) && i.Lines.All(l => l.VatAmount == 0))
                .Select(i => new { i.Id, i.Number, i.PostingDate }).ToListAsync();
            foreach (var i in elsewhere) sheet.Add(ReconcileStatus.CarryOver, check, i.Number, i.PostingDate, null, null, "Hóa đơn hạch toán ở kỳ này nhưng kê khai ở kỳ khác theo ngày nhận.", ReconcileTarget.Invoice(i.Id, sales));
            activity |= vouchers.Count > 0;
            sheet.Notes.Add($"Thuế {name}: sổ cái {(vouchers.Sum(v => v.Tax) - paid.Sum(v => v.Tax)).Vn()}, bảng kê {listing.Values.Sum(x => x.VatAmount).Vn()} trên doanh số {listing.Values.Sum(x => x.AmountBeforeVat).Vn()}{(paid.Count == 0 ? "" : $"; {paid.Count} chứng từ nộp thuế {(-paid.Sum(v => v.Tax)).Vn()} không tính")}.");
        }

        // Dữ liệu hóa đơn đầu vào và tờ khai cũ: theo phép đối chiếu của màn Thuế GTGT. Chiều đầu ra nằm ở mục Hóa đơn điện tử.
        foreach (var x in (await vat.ReconcileAsync(s.Ctx, s.From, s.To)).Differences.Where(x => x.Direction != TaxDirection.Output))
            if (x.Type == TaxDiffType.DeclarationDifference) sheet.Add(ReconcileStatus.Difference, "Sổ và tờ khai đã lập", x.Key, s.To, x.BooksAmount, x.BooksAmount - x.Difference, x.Suggestion, new("vat", Tab: "decl"));
            else AddVatDifference(sheet, x, hasData: false);

        // Dự thảo hoặc bản đã nộp của tờ khai GTGT có kỳ giao với khoảng ngày đang xem.
        var candidates = await db.TaxDossiers.AsNoTracking().Where(d => d.CompanyId == s.Company && d.TaxType == "GTGT" && d.PeriodFrom <= s.To && d.PeriodTo >= s.From && d.Status != TaxDossierStatus.Cancelled && d.Status != TaxDossierStatus.Rejected).ToListAsync();
        foreach (var d in candidates.GroupBy(d => (d.FormCode, d.PeriodFrom, d.PeriodTo, d.UnitScope)).Select(g => g.OrderByDescending(d => d.SupplementNo).ThenByDescending(d => d.Attempt).ThenByDescending(d => d.CreatedAt).First()))
            foreach (var l in await dossiers.BooksChangedAsync(s.Ctx, d.Id))
                sheet.Add(ReconcileStatus.Difference, "Sổ và tờ khai GTGT", $"{d.FormCode}, chỉ tiêu [{l.Code}]", d.PeriodTo, l.After, l.Before, $"{l.Label}: sổ đã thay đổi sau khi lập hồ sơ kỳ {d.PeriodFrom.Vn()} đến {d.PeriodTo.Vn()}. {(d.IsFiled ? "Hồ sơ đã nộp: xét khai bổ sung." : "Lấy lại số liệu trước khi nộp.")}", new("tax", Tab: "dossiers"), difference: l.Difference);
        if (candidates.Count == 0 && activity && s.EndedPeriods.Count > 0)
            sheet.Add(ReconcileStatus.CarryOver, "Sổ và tờ khai GTGT", "Chưa có hồ sơ khai thuế", s.To, null, null, "Kỳ có hóa đơn hoặc bút toán thuế nhưng chưa lập hồ sơ khai thuế GTGT nên chưa so được chỉ tiêu tờ khai.", new("tax", Tab: "dossiers"));

        if (await db.TaxObligations.AnyAsync(o => o.CompanyId == s.Company))
            foreach (var c in (await obligations.CompareLedgerAsync(s.Ctx, s.To)).Where(c => c.Difference is not null and not 0))
                sheet.Add(ReconcileStatus.Warning, "Sổ nghĩa vụ thuế và sổ cái", $"Thuế {c.TaxType}", s.To, c.ObligationRemaining, c.LedgerBalance, c.Note, new("tax", Tab: "ledger"));
    }

    /// <summary>Lương: chỉ nêu tổng theo bảng lương và theo tài khoản, không nêu số của từng người (quyền xem lương từng người không đổi).</summary>
    private async Task PayrollAsync(Scope s, Sheet sheet)
    {
        var role = (await RolesAsync(s.Company, "PAYROLL_PAYABLE")).Values.Cast<Guid?>().FirstOrDefault();
        var sheets = await db.PayrollSheets.AsNoTracking().Where(p => p.CompanyId == s.Company && p.PostingDate >= s.From && p.PostingDate <= s.To)
            .Select(p => new { p.Id, p.SourceSystem, p.SourceId, p.SourceVersion, p.PostingDate, p.VoucherId, p.CreatedAt }).ToListAsync();
        var sheetIds = sheets.Select(p => p.Id).ToList();
        var nets = (await db.PayrollSheetLines.AsNoTracking().Where(l => sheetIds.Contains(l.SheetId)).GroupBy(l => l.SheetId).Select(g => new { g.Key, Net = g.Sum(l => l.Net) }).ToListAsync()).ToDictionary(x => x.Key, x => x.Net);
        var voucherIds = sheets.Select(p => p.VoucherId).ToList();
        var vouchers = await db.Vouchers.AsNoTracking().Where(v => voucherIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => new { v.Number, v.Status });
        var payable = role is not { } acc ? [] : (await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id where voucherIds.Contains(e.VoucherId) && l.AccountId == acc
                group l by new { e.VoucherId, l.Side } into g select new { g.Key.VoucherId, g.Key.Side, T = g.Sum(x => x.Amount) }).ToListAsync()).GroupBy(x => x.VoucherId).ToDictionary(g => g.Key, g => -g.Sum(x => (int)x.Side * x.T));
        foreach (var p in sheets)
        {
            var (v, net, name) = (vouchers.GetValueOrDefault(p.VoucherId), nets.GetValueOrDefault(p.Id), $"Bảng lương {p.SourceId}, bản {p.SourceVersion}");
            if (v is null) sheet.Add(ReconcileStatus.Difference, "Bảng lương và chứng từ lương", name, p.PostingDate, net, 0, "Bảng lương đã nhận nhưng không có chứng từ.", new("payroll"));
            else if (v.Status is VoucherStatus.Cancelled or VoucherStatus.Reversed)
            {
                if (sheets.Any(o => o.SourceSystem == p.SourceSystem && o.SourceId == p.SourceId && o.CreatedAt > p.CreatedAt)) continue;   // đã có bản mới hơn thay
                sheet.Add(ReconcileStatus.Warning, "Bảng lương và chứng từ lương", $"{name}, {v.Number}", p.PostingDate, net, 0, $"Chứng từ lương đã {(v.Status == VoucherStatus.Reversed ? "đảo" : "hủy")} và chưa nhập bản lương mới.", new("payroll"));
            }
            else if (v.Status != VoucherStatus.Posted) sheet.Add(ReconcileStatus.CarryOver, "Bảng lương và chứng từ lương", $"{name}, {v.Number}", p.PostingDate, net, 0, "Chứng từ lương chưa ghi sổ.", ReconcileTarget.Voucher(p.VoucherId));
            else if (role is not null && payable.GetValueOrDefault(p.VoucherId) is var booked && booked != net)
                sheet.Add(ReconcileStatus.Difference, "Bảng lương và chứng từ lương", $"{name}, {v.Number}", p.PostingDate, net, booked, "Tổng thực lĩnh trên bảng lương khác số phải trả người lao động đã ghi sổ.", ReconcileTarget.Voucher(p.VoucherId));
        }
        if (role is not { } account)
        {
            if (sheets.Count > 0) sheet.Add(ReconcileStatus.Warning, "Phải trả lương và hàng chờ trả lương", "Vai trò tài khoản", null, null, null, "Chưa khai tài khoản cho vai trò PAYROLL_PAYABLE nên chưa so được.", new("setup", Tab: "roles"));
            else sheet.Notes.Add("Công ty chưa dùng phân hệ lương.");
            return;
        }
        var a = await db.Accounts.AsNoTracking().FirstAsync(x => x.Id == account);
        var balance = -(await BalancesAsync(s.Company, [account], s.To)).GetValueOrDefault(account);
        if (a.OpenItemNature == OpenItemNature.None) { sheet.Add(ReconcileStatus.Warning, "Phải trả lương và hàng chờ trả lương", $"TK {a.Code}", s.To, balance, null, "Tài khoản chưa bật theo dõi công nợ theo khoản nên không có hàng chờ trả lương để so.", new("accounts")); return; }
        // Đúng tập khoản mà hàng chờ trả lương hiện ra: các khoản phải trả còn mở.
        var queue = (await settlement.OpenItemsAsync(s.Ctx, account, null, s.To)).Where(o => o.Side == Side.Credit).Sum(o => o.Open);
        if (queue != balance)
            sheet.Add(ReconcileStatus.Difference, "Phải trả lương và hàng chờ trả lương", $"TK {a.Code}", s.To, balance, queue, "Số dư phải trả người lao động khác tổng còn chờ trả: có khoản đã chi hoặc tạm ứng lương chưa ghép với bảng lương.", ReconcileTarget.Ledger(account));
        sheet.Notes.Add($"Phải trả người lao động {balance.Vn()}, hàng chờ trả lương {queue.Vn()}.");
    }

    private async Task StatementsAsync(Scope s, Sheet sheet)
    {
        var start = await reports.FiscalYearStartAsync(s.Ctx, s.To);
        if (start is not { } yearStart) { sheet.Add(ReconcileStatus.Warning, "Báo cáo tài chính", "Niên độ", s.To, null, null, $"Chưa mở niên độ chứa ngày {s.To.Vn()}.", new("setup", Tab: "years")); return; }

        // Chưa kết chuyển hết thì tài sản và nguồn vốn lệch nhau đúng phần lãi, lỗ còn ở tài khoản doanh thu, chi phí: việc còn dở, chưa phải sai sót.
        var closing = s.LastPeriod is { } lp ? await ClosingService.StateAsync(db, s.Company, lp) : null;
        var closed = closing is { Error: null, ResidualCount: 0, VoucherStatus: null or VoucherStatus.Posted };
        var (gap, hint) = closed ? (ReconcileStatus.Difference, "") : (ReconcileStatus.CarryOver, " Kỳ chưa kết chuyển xong nên phần lãi, lỗ chưa sang vốn chủ sở hữu: kết chuyển rồi chạy lại.");

        async Task<ReportRun?> Run(ReportDefinition? template, string form)
        {
            if (template is null) { sheet.Add(ReconcileStatus.Warning, "Báo cáo tài chính", form, s.To, null, null, $"Chưa có mẫu {form} nên chưa kiểm tra được.", new("reports")); return null; }
            var run = await reports.RunAsync(s.Ctx, template.Id, yearStart, s.To);
            // Một nguyên nhân làm hỏng nhiều chỉ tiêu: gộp theo nguyên nhân; lỗi nêu số chứng từ thì mở thẳng chứng từ đó.
            foreach (var g in run.Lines.Where(l => l.Error is not null).GroupBy(l => Dependency().Replace(l.Error!, "")))
            {
                var named = VoucherNumbers().Matches(g.Key).Select(m => m.Value).Distinct().ToList();
                var causes = await db.Vouchers.AsNoTracking().Where(v => v.CompanyId == s.Company && named.Contains(v.Number)).OrderBy(v => v.Number).Select(v => new { v.Id, v.Number, v.PostingDate }).ToListAsync();
                var note = $"{g.Count()} chỉ tiêu chưa tính được ({string.Join(", ", g.Take(8).Select(l => l.Code))}{(g.Count() > 8 ? "…" : "")}): {g.Key}";
                if (causes.Count == 0) sheet.Add(ReconcileStatus.Warning, "Chỉ tiêu chưa tính được", run.Code, s.To, null, null, note, new("reports", ReportId: template.Id, From: yearStart));
                foreach (var v in causes) sheet.Add(ReconcileStatus.Warning, "Chỉ tiêu chưa tính được", $"{run.Code}, {v.Number}", v.PostingDate, null, null, note, ReconcileTarget.Voucher(v.Id));
            }
            return run;
        }
        static decimal? Value(ReportRun? run, string? code) => run is null || code is null ? null : run.Lines.FirstOrDefault(l => l.Code == code && l.Error is null) is { } l ? l.Value ?? l.Values?.LastOrDefault() : null;

        var position = await reports.StatementAsync(s.Ctx, StatementKind.Position, s.To);
        if (position.Set is not { } set) { sheet.Add(ReconcileStatus.Warning, "Báo cáo tài chính", position.Regime, s.To, null, null, "Phần mềm chưa có bộ mẫu của chế độ này.", new("reports")); return; }
        var income = await reports.StatementAsync(s.Ctx, StatementKind.Income, s.To);
        var b01 = await Run(position.Template, position.Form);
        var b02 = await Run(income.Template, income.Form);
        var flow = set.GoingConcern.First(f => f.Kind == StatementKind.CashFlow);
        var flowTemplate = await reports.CurrentTemplateAsync(s.Ctx, flow.Prefix) ?? await reports.CurrentTemplateAsync(s.Ctx, flow.Prefix + "-GT");
        // B03 của TT133 chỉ khuyến khích: thiếu mẫu không phải là cảnh báo.
        var b03 = flowTemplate is null && flow.Duty != StatementDuty.Required ? null : await Run(flowTemplate, flow.Prefix);

        foreach (var (run, id) in new[] { (b01, position.Template?.Id), (b03, flowTemplate?.Id) })
            foreach (var c in run?.Checks ?? [])
                if (c.Error is not null) sheet.Add(ReconcileStatus.Warning, "Đẳng thức trong mẫu báo cáo", $"{run!.Code}: {c.Rule}", s.To, null, null, $"Chưa kiểm tra được: {c.Error}", new("reports", ReportId: id, From: yearStart));
                else if (!c.Passed) sheet.Add(run == b01 ? gap : ReconcileStatus.Difference, run == b01 ? "Tổng tài sản và tổng nguồn vốn" : "Đẳng thức trong mẫu báo cáo", run!.Code, s.To, c.Left, c.Right, c.Message + "." + (run == b01 ? hint : ""), new("reports", ReportId: id, From: yearStart));

        // Tiền: báo cáo lưu chuyển, báo cáo tình hình tài chính, số dư sổ cái.
        var cashB01 = Value(b01, b01 is null ? null : StatementSet.Code(b01.Code, Indicator.Cash));
        if (b03 is not null && cashB01 is { } k1 && Value(b03, StatementSet.Code(b03.Code, Indicator.ClosingCash)) is { } k3 && k1 != k3)
            sheet.Add(ReconcileStatus.Difference, "Tiền cuối kỳ trên B03 và B01", b03.Code, s.To, k3, k1, "Tiền cuối kỳ của báo cáo lưu chuyển tiền tệ khác chỉ tiêu tiền trên báo cáo tình hình tài chính: có tài khoản tiền chưa khai Loại tiền, hoặc dòng tiền mang mã không có trên mẫu.", new("reports", ReportId: flowTemplate!.Id, From: yearStart));
        if (cashB01 is { } k)
        {
            var cashAccounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == s.Company && a.CashKind != CashKind.None && a.IsPostable).Select(a => a.Id).ToListAsync();
            var tags = await RegimeResolver.TagsAsync(db, s.Company, s.To);
            bool Tagged(string tag) => tags.Values.Any(t => t.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Contains(tag));
            var book = (await BalancesAsync(s.Company, cashAccounts, s.To)).Values.Sum();
            // Tương đương tiền (nhãn TDT) và tiền hạn chế sử dụng (nhãn HCSD) làm hai số khác nhau một cách hợp lệ.
            var explained = Tagged("TDT") || Tagged("HCSD");
            if (book != k)
                sheet.Add(explained ? ReconcileStatus.Warning : ReconcileStatus.Difference, "Tiền trên B01 và các tài khoản tiền", b01!.Code, s.To, k, book,
                    explained ? "Có tài khoản gắn nhãn tương đương tiền hoặc hạn chế sử dụng: kiểm tra phần chênh đúng bằng các khoản đó." : "Chỉ tiêu tiền trên báo cáo khác tổng số dư tài khoản tiền mặt, tiền gửi, tiền đang chuyển: có tài khoản tiền khai sai loại, hoặc đang dư Có.", new("reports", ReportId: position.Template!.Id, From: yearStart));
        }

        // Lợi nhuận sau thuế: báo cáo kết quả, phần đã kết chuyển vào lợi nhuận năm nay, bảng biến động vốn chủ sở hữu.
        if (b02 is not null && Value(b02, StatementSet.Code(b02.Code, Indicator.ProfitAfterTax)) is { } profit)
        {
            if (await ResultAccountsAsync(s.Company) is { Count: > 0 } result)
            {
                var transferred = -(await (from l in db.JournalLines join e in db.JournalEntries on l.JournalEntryId equals e.Id join v in db.Vouchers on e.VoucherId equals v.Id
                                           join o in db.Vouchers on v.ReversesVoucherId equals (Guid?)o.Id into os from o in os.DefaultIfEmpty()
                                           where l.CompanyId == s.Company && result.Contains(l.AccountId) && l.PostingDate >= yearStart && l.PostingDate <= s.To && (v.VoucherType == VoucherTypes.Closing || o != null && o.VoucherType == VoucherTypes.Closing)
                                           group l by l.Side into g select new { g.Key, T = g.Sum(x => x.Amount) }).ToListAsync()).Sum(x => (int)x.Key * x.T);
                if (transferred != profit)
                    sheet.Add(gap, "Lãi sau thuế trên B02 và lãi đã kết chuyển", b02.Code, s.To, profit, transferred, "Lợi nhuận sau thuế từ đầu năm khác số đã kết chuyển vào lợi nhuận chưa phân phối năm nay." + hint, new("periods", PeriodId: s.LastPeriod?.Id));
            }
            if (set.EquityProfit is { } eq && await reports.CurrentTemplateAsync(s.Ctx, eq.Form) is { } equity && await Run(equity, eq.Form) is { } note && Value(note, eq.Gain) is { } gain && Value(note, eq.Loss) is { } loss && gain - loss != profit)
                sheet.Add(ReconcileStatus.Difference, "Lãi sau thuế trên B02 và bảng biến động vốn B09", eq.Form, s.To, profit, gain - loss, "Lãi, lỗ trong năm ở bảng biến động vốn chủ sở hữu khác báo cáo kết quả.", new("reports", ReportId: equity.Id, From: yearStart));
        }

        var first = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == s.Company && p.StartDate == yearStart);
        if (first is not null && await YearResultTransferService.CheckAsync(db, first) is { Done: false } year)
            sheet.Add(ReconcileStatus.Warning, "Lãi, lỗ năm trước", "Đầu năm", yearStart, year.Balance, 0, year.Message, new("periods"));
        sheet.Notes.Add($"Báo cáo tính từ {yearStart.Vn()} đến {s.To.Vn()}.");
    }

    private async Task<List<Guid>> ResultAccountsAsync(Guid companyId)
    {
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).ToListAsync();
        var root = (await RolesAsync(companyId, YearResultTransferService.CurrentRole)).Values.Cast<Guid?>().FirstOrDefault() ?? accounts.FirstOrDefault(a => a.Code == YearResultTransferService.CurrentCode)?.Id;
        return root is { } r ? VatOffsetService.Subtree(accounts, r).Select(a => a.Id).ToList() : [];
    }

    [GeneratedRegex(@"^(Chỉ tiêu [^:]+: )+")]
    private static partial Regex Dependency();

    [GeneratedRegex(@"[A-Z][A-Z0-9]*-\d{4,}")]
    private static partial Regex VoucherNumbers();
}
