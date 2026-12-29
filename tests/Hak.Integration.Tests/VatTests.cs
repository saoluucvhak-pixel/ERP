using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Common;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

public class VatTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private const string Own = "0101234567";
    private const string Supplier = "0309999999";

    private sealed class Fx : IDisposable
    {
        public required TestHost H;
        public required Scope S;
        public required InvoiceService Inv;
        public required VatService Vat;
        public Guid Sup, SupNoMst, Cus;
        public void Dispose() { S.Dispose(); H.Dispose(); }
    }

    private static async Task<Fx> SetupAsync()
    {
        var h = await TestHost.CreateAsync();
        var s = h.NewScope();
        await s.Setup.UpdateCompanyProfileAsync(h.AdminId, h.CompanyId, "Công ty kiểm thử", Own);
        foreach (var (code, name) in new[] { ("VATIN", "Thuế GTGT đầu vào"), ("VATOUT", "Thuế GTGT đầu ra"), ("SALESREV", "Doanh thu"), ("GRNI", "Hàng về chưa có HĐ") })
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, name + " (thử)")).Id;
        foreach (var (role, code) in new[] { ("AR_TRADE", "AR"), ("AP_TRADE", "AP"), ("VAT_INPUT", "VATIN"), ("VAT_OUTPUT", "VATOUT"), ("SALES_REVENUE", "SALESREV"), ("GRNI", "GRNI") })
            await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        var fx = new Fx { H = h, S = s, Inv = new InvoiceService(s.Db, s.Engine, s.Stock, s.Audit, h.Clock), Vat = new VatService(s.Db, s.Audit, h.Clock) };
        fx.Sup = (await s.Setup.CreatePartnerAsync(h.Admin, "NCC-MST", "NCC có MST", Domain.Catalog.PartnerRoles.Supplier, Supplier)).Id;
        fx.SupNoMst = h.Partner["NCC01"];
        fx.Cus = (await s.Setup.CreatePartnerAsync(h.Admin, "KH-MST", "Khách có MST", Domain.Catalog.PartnerRoles.Customer, "0207777777")).Id;
        return fx;
    }

    private static async Task<CommercialInvoice> Book(Fx fx, InvoiceKind kind, Guid partner, string series, string no, decimal amount, decimal vatRate, DateOnly date)
    {
        var acc = kind == InvoiceKind.Purchase ? fx.H.Acc["EXP"] : fx.H.Acc["SALESREV"];
        var inv = await fx.Inv.CreateAsync(fx.H.Preparer, new InvoiceInput(kind, partner, series, no, date, date, "Dịch vụ",
            [new InvoiceLineInput(amount, Quantity: 1, AccountId: acc, VatRate: vatRate)]));
        return await fx.Inv.PostAsync(fx.H.Approver, inv.Id);
    }

    private static EInvoiceInput EIn(string seller, string series, string no, decimal amount, decimal vat, DateOnly date, EInvoiceStatus st = EInvoiceStatus.Original, decimal rate = 10)
        => new(TaxDirection.Input, seller, "Người bán", series, no, date, amount, vat, amount + vat, st, [new EInvoiceRateInput(rate, amount, vat)], BuyerTaxCode: Own);

    private static EInvoiceInput EOut(string series, string no, decimal amount, decimal vat, DateOnly date, decimal rate = 8)
        => new(TaxDirection.Output, Own, "Công ty kiểm thử", series, no, date, amount, vat, amount + vat, EInvoiceStatus.Original, [new EInvoiceRateInput(rate, amount, vat)], BuyerTaxCode: "0207777777");

    [Fact]
    public async Task ThreeWayReconciliation_ListsEveryDiscrepancyWithAction()
    {
        using var fx = await SetupAsync();
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000123", 10_000_000, 10, D(3, 5));      // clean match
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000124", 2_000_000, 10, D(3, 6));       // cancelled on e-invoice system
        await Book(fx, InvoiceKind.Purchase, fx.SupNoMst, "1C26TXX", "0000009", 500_000, 10, D(3, 7));    // supplier without tax code
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000130", 3_000_000, 10, D(4, 2));       // issued in March, booked in April
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000001", 20_000_000, 8, D(3, 10));         // VAT differs on e-invoice
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000002", 5_000_000, 8, D(3, 11));          // no e-invoice data

        var r = await fx.Vat.ImportEInvoicesAsync(fx.H.Approver, "hddt-03.json", "file-1", [
            EIn(Supplier, "1C26TAA", "0000123", 10_000_000, 1_000_000, D(3, 5)),
            EIn(Supplier, "1C26TAA", "0000124", 2_000_000, 200_000, D(3, 6), EInvoiceStatus.Cancelled),
            EIn(Supplier, "1C26TAA", "0000125", 7_000_000, 700_000, D(3, 8)),                             // not booked
            EIn(Supplier, "1C26TAA", "0000130", 3_000_000, 300_000, D(3, 30)),
            EOut("1C26TBB", "0000001", 20_000_000, 1_700_000, D(3, 10)),
            EOut("1C26TBB", "0000003", 1, 1, D(3, 12)) with { TotalPayment = 3 },                          // rejected: totals do not add up
            EOut("1C26TBB", "0000004", 1, 0, D(3, 12)) with { SellerTaxCode = "0999999999" },              // rejected: not our own invoice
        ]);
        Assert.Equal((5, 0, 2), (r.Imported, r.Duplicates, r.Rejected.Count));

        var rec = await fx.Vat.ReconcileAsync(fx.H.Auditor, D(3, 1), D(3, 31));
        var types = rec.Differences.Select(d => d.Type).ToList();
        Assert.Contains(TaxDiffType.CancelledButRecorded, types);
        Assert.Contains(TaxDiffType.MissingInBooks, types);
        Assert.Contains(TaxDiffType.PartnerTaxCodeMissing, types);
        Assert.Contains(TaxDiffType.PeriodDifference, types);
        Assert.Contains(TaxDiffType.VatDifference, types);
        Assert.Contains(TaxDiffType.MissingEInvoice, types);
        var vat = rec.Differences.Single(d => d.Type == TaxDiffType.VatDifference);
        Assert.Equal((1_700_000m, 1_600_000m, -100_000m), (vat.EInvoiceVat!.Value, vat.BooksVat!.Value, vat.Difference));
        Assert.All(rec.Differences, d => Assert.False(string.IsNullOrWhiteSpace(d.Suggestion)));
        Assert.Equal(3, rec.Matched); // 0000123, 0000130 (period diff), 0000001 (VAT diff)
    }

    [Fact]
    public async Task PostedAdjustmentsWithoutEInvoice_AreReported_LikeNormalInvoices()
    {
        using var fx = await SetupAsync();
        fx.H.Acc["SALESDISC"] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "SALESDISC", "Giảm giá (thử)")).Id;
        await fx.S.Rules.SetRoleMappingAsync(fx.H.Admin, "SALES_DISCOUNT", "SALESDISC");
        var sale = await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000001", 20_000_000, 8, D(3, 5));
        var buy = await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000123", 10_000_000, 10, D(3, 5));
        var buyNoMst = await Book(fx, InvoiceKind.Purchase, fx.SupNoMst, "1C26TXX", "0000009", 1_000_000, 10, D(3, 5));
        async Task<Guid> Adjust(CommercialInvoice original, InvoicePurpose purpose, string series, string no, decimal amount, DateOnly date)
        {
            var a = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, new AdjustmentInput(original.Id, purpose, series, no, date, date, "Điều chỉnh",
                [new AdjustmentLineInput(1, Amount: amount)], purpose == InvoicePurpose.Discount ? DiscountKind.Allowance : null, AdjustmentReason: InvoiceAdjustmentReason.PriceChange));
            return (await fx.Inv.PostAsync(fx.H.Approver, a.Id)).Id;
        }
        var saleDown = await Adjust(sale, InvoicePurpose.Discount, "1C26TBB", "0000002", 1_000_000, D(3, 10));    // no e-invoice
        var saleUp = await Adjust(sale, InvoicePurpose.Increase, "1C26TBB", "0000003", 500_000, D(3, 11));        // no e-invoice
        var buyDown = await Adjust(buy, InvoicePurpose.Discount, "1C26TAA", "0000124", 2_000_000, D(3, 12));      // no e-invoice
        var noMst = await Adjust(buyNoMst, InvoicePurpose.Discount, "1C26TXX", "0000010", 100_000, D(3, 12));     // cannot be looked up: no tax code
        var matched = await Adjust(sale, InvoicePurpose.Discount, "1C26TBB", "0000004", 300_000, D(3, 13));       // has its e-invoice
        var otherPeriod = await Adjust(sale, InvoicePurpose.Discount, "1C26TBB", "0000005", 400_000, D(3, 14));   // e-invoice issued in April
        var april = await Adjust(sale, InvoicePurpose.Discount, "1C26TBB", "0000006", 200_000, D(4, 2));          // no e-invoice, next period
        await fx.Vat.ImportEInvoicesAsync(fx.H.Approver, "adj.json", "ADJ", [
            EOut("1C26TBB", "0000001", 20_000_000, 1_600_000, D(3, 5)), EIn(Supplier, "1C26TAA", "0000123", 10_000_000, 1_000_000, D(3, 5)),
            EOut("1C26TBB", "0000004", -300_000, -24_000, D(3, 13)) with { Status = EInvoiceStatus.Adjustment },
            EOut("1C26TBB", "0000005", -400_000, -32_000, D(4, 1)) with { Status = EInvoiceStatus.Adjustment }]);

        var march = (await fx.Vat.ReconcileAsync(fx.H.Auditor, D(3, 1), D(3, 31))).Differences;
        var missing = march.Where(d => d.Type == TaxDiffType.MissingEInvoice).ToDictionary(d => d.InvoiceId!.Value);
        Assert.Equal(new[] { saleDown, saleUp, buyDown }.Order(), missing.Keys.Order());
        Assert.Equal((-1_000_000m, -80_000m, -80_000m), (missing[saleDown].BooksAmount!.Value, missing[saleDown].BooksVat!.Value, missing[saleDown].Difference));
        Assert.Equal((500_000m, 40_000m), (missing[saleUp].BooksAmount!.Value, missing[saleUp].BooksVat!.Value));
        Assert.Equal((-2_000_000m, -200_000m), (missing[buyDown].BooksAmount!.Value, missing[buyDown].BooksVat!.Value));
        Assert.All(missing.Values, d => Assert.Contains("điều chỉnh", d.Suggestion));
        Assert.Contains(march, d => d.Type == TaxDiffType.PartnerTaxCodeMissing && d.InvoiceId == noMst);
        Assert.DoesNotContain(march, d => d.InvoiceId == matched || d.InvoiceId == otherPeriod || d.InvoiceId == april);

        var next = (await fx.Vat.ReconcileAsync(fx.H.Auditor, D(4, 1), D(4, 30))).Differences;
        Assert.Equal(april, Assert.Single(next, d => d.Type == TaxDiffType.MissingEInvoice).InvoiceId);
        Assert.Equal(otherPeriod, Assert.Single(next, d => d.Type == TaxDiffType.PeriodDifference).InvoiceId);
    }

    [Fact]
    public async Task PostedAdjustmentsWhoseEInvoiceWasCancelledOrReplaced_AreReported_LikeNormalInvoices()
    {
        using var fx = await SetupAsync();
        fx.H.Acc["SALESDISC"] = (await fx.S.Setup.CreateAccountAsync(fx.H.Admin, "SALESDISC", "Giảm giá (thử)")).Id;
        await fx.S.Rules.SetRoleMappingAsync(fx.H.Admin, "SALES_DISCOUNT", "SALESDISC");
        var sale = await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000001", 20_000_000, 8, D(3, 5));
        var buy = await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000123", 10_000_000, 10, D(3, 5));
        async Task<CommercialInvoice> Adjust(CommercialInvoice original, InvoicePurpose purpose, string series, string no, decimal amount, DateOnly date)
        {
            var a = await fx.Inv.CreateAdjustmentAsync(fx.H.Preparer, new AdjustmentInput(original.Id, purpose, series, no, date, date, "Điều chỉnh",
                [new AdjustmentLineInput(1, Amount: amount)], purpose == InvoicePurpose.Discount ? DiscountKind.Allowance : null, AdjustmentReason: InvoiceAdjustmentReason.PriceChange));
            return await fx.Inv.PostAsync(fx.H.Approver, a.Id);
        }
        var saleDown = await Adjust(sale, InvoicePurpose.Discount, "1C26TBB", "0000002", 1_000_000, D(3, 10));
        var saleUp = await Adjust(sale, InvoicePurpose.Increase, "1C26TBB", "0000003", 500_000, D(3, 11));
        var buyDown = await Adjust(buy, InvoicePurpose.Discount, "1C26TAA", "0000124", 2_000_000, D(3, 12));
        var valid = await Adjust(sale, InvoicePurpose.Discount, "1C26TBB", "0000004", 300_000, D(3, 13));
        var corrected = await Adjust(sale, InvoicePurpose.Discount, "1C26TBB", "0000005", 400_000, D(3, 14));
        EInvoiceInput[] adjustments = [
            EOut("1C26TBB", "0000002", -1_000_000, -80_000, D(3, 10)), EOut("1C26TBB", "0000003", 500_000, 40_000, D(3, 11)),
            EIn(Supplier, "1C26TAA", "0000124", -2_000_000, -200_000, D(3, 12)), EOut("1C26TBB", "0000004", -300_000, -24_000, D(3, 13)),
            EOut("1C26TBB", "0000005", -400_000, -32_000, D(3, 14))];
        await fx.Vat.ImportEInvoicesAsync(fx.H.Approver, "a.json", "A", [
            EOut("1C26TBB", "0000001", 20_000_000, 1_600_000, D(3, 5)), EIn(Supplier, "1C26TAA", "0000123", 10_000_000, 1_000_000, D(3, 5)),
            .. adjustments.Select(a => a with { Status = EInvoiceStatus.Adjustment })]);
        Assert.True((await fx.Vat.ReconcileAsync(fx.H.Auditor, D(3, 1), D(3, 31))).IsClean);

        // The provider later cancels / replaces four of them; one is also reversed in the books, so nothing is left to correct there.
        await fx.Vat.ImportEInvoicesAsync(fx.H.Approver, "b.json", "B", [
            adjustments[0] with { Status = EInvoiceStatus.Cancelled }, adjustments[1] with { Status = EInvoiceStatus.Replaced },
            adjustments[2] with { Status = EInvoiceStatus.Cancelled }, adjustments[4] with { Status = EInvoiceStatus.Cancelled }]);
        await fx.Inv.ReverseAsync(fx.H.Approver, corrected.Id, D(3, 20), "HĐĐT điều chỉnh đã hủy");

        var rec = await fx.Vat.ReconcileAsync(fx.H.Auditor, D(3, 1), D(3, 31));
        Assert.All(rec.Differences, d => Assert.Equal(TaxDiffType.CancelledButRecorded, d.Type));
        var found = rec.Differences.ToDictionary(d => d.InvoiceId!.Value);
        Assert.Equal(new[] { saleDown.Id, saleUp.Id, buyDown.Id }.Order(), found.Keys.Order());
        Assert.Equal((-1_000_000m, -80_000m, -80_000m), (found[saleDown.Id].BooksAmount!.Value, found[saleDown.Id].BooksVat!.Value, found[saleDown.Id].Difference));
        Assert.Equal((500_000m, 40_000m, 40_000m), (found[saleUp.Id].BooksAmount!.Value, found[saleUp.Id].BooksVat!.Value, found[saleUp.Id].Difference));
        Assert.Equal((-2_000_000m, -200_000m, -200_000m), (found[buyDown.Id].BooksAmount!.Value, found[buyDown.Id].BooksVat!.Value, found[buyDown.Id].Difference));
        Assert.Contains("bị hủy", found[saleDown.Id].Suggestion);
        Assert.Contains("bị thay thế", found[saleUp.Id].Suggestion);
        Assert.All(found.Values, d => Assert.Contains("điều chỉnh", d.Suggestion));
        Assert.Equal(3, rec.Matched); // two originals + the adjustment that is still valid
        Assert.DoesNotContain(valid.Id, found.Keys);
    }

    [Fact]
    public async Task Import_IsIdempotentPerFile_AndRecordsLaterStatusChanges()
    {
        using var fx = await SetupAsync();
        await fx.Vat.ImportEInvoicesAsync(fx.H.Approver, "a.json", "A", [EIn(Supplier, "1C26TAA", "1", 100, 10, D(3, 1))]);
        Assert.Equal(ErrorCodes.PackageReplayed, await CodeOf(() => fx.Vat.ImportEInvoicesAsync(fx.H.Approver, "a.json", "A", [])));
        var again = await fx.Vat.ImportEInvoicesAsync(fx.H.Approver, "b.json", "B", [EIn(Supplier, "1C26TAA", "1", 100, 10, D(3, 1))]);
        Assert.Equal((0, 1, 0), (again.Imported, again.Duplicates, again.StatusChanges));
        var cancel = await fx.Vat.ImportEInvoicesAsync(fx.H.Approver, "c.json", "C", [EIn(Supplier, "1C26TAA", "1", 100, 10, D(3, 1), EInvoiceStatus.Cancelled)]);
        Assert.Equal(1, cancel.StatusChanges);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => fx.Vat.ImportEInvoicesAsync(fx.H.Auditor, "d.json", "D", [])));
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() =>
            Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRawAsync(fx.S.Db.Database, "UPDATE e_invoice_records SET vat_amount = 0"))).Message);
    }

    [Fact]
    public async Task Declaration_ComparedWithBooks_AndFrozenOnceFiled()
    {
        using var fx = await SetupAsync();
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000123", 10_000_000, 10, D(3, 5));
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000001", 20_000_000, 8, D(3, 10));
        await fx.Vat.ImportEInvoicesAsync(fx.H.Approver, "x.json", "X", [EIn(Supplier, "1C26TAA", "0000123", 10_000_000, 1_000_000, D(3, 5)), EOut("1C26TBB", "0000001", 20_000_000, 1_600_000, D(3, 10))]);
        Assert.True((await fx.Vat.ReconcileAsync(fx.H.Auditor, D(3, 1), D(3, 31))).IsClean);

        var decl = await fx.Vat.SaveDeclarationAsync(fx.H.Admin, D(3, 1), D(3, 31), [
            new DeclarationLineInput("IN-VAT", "Thuế GTGT đầu vào được khấu trừ (nhập theo mẫu đang dùng)", 1_000_000, TaxMeasure.InputVat),
            new DeclarationLineInput("OUT-8", "Thuế GTGT đầu ra 8%", 1_500_000, TaxMeasure.OutputVat, 8),
        ]);
        var rec = await fx.Vat.ReconcileAsync(fx.H.Auditor, D(3, 1), D(3, 31));
        var d = Assert.Single(rec.Differences);
        Assert.Equal((TaxDiffType.DeclarationDifference, 100_000m), (d.Type, d.Difference));

        var summary = await fx.Vat.PayableSummaryAsync(fx.H.Auditor, D(3, 1), D(3, 31));
        Assert.Equal((1_600_000m, 1_000_000m, 600_000m), (summary.OutputVat, summary.InputVat, summary.NetPayable));

        // Người thứ hai lập cùng kỳ không ghi đè bản nháp; mã "[out-8]" và "OUT-8 " là một.
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => fx.Vat.SaveDeclarationAsync(fx.H.Admin, D(3, 1), D(3, 31), [new DeclarationLineInput("X", "x", 1)])));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Vat.SaveDeclarationAsync(fx.H.Admin, D(3, 1), D(3, 31), [new("[out-8]", "a", 1), new("OUT-8 ", "b", 1)], decl.RowVersion)));
        var seen = decl.RowVersion;
        // Dự thảo lấy số từ hóa đơn đã ghi sổ thì đối chiếu không còn lệch.
        var suggest = await fx.Vat.SuggestDeclarationAsync(fx.H.Auditor, D(3, 1), D(3, 31));
        Assert.Equal([(TaxMeasure.InputAmountBeforeVat, 10_000_000m), (TaxMeasure.InputVat, 1_000_000m), (TaxMeasure.OutputAmountBeforeVat, 20_000_000m), (TaxMeasure.OutputVat, 1_600_000m)], suggest.Select(x => (x.Measure, x.Amount)));
        decl = await fx.Vat.SaveDeclarationAsync(fx.H.Admin, D(3, 1), D(3, 31), suggest.Select((x, i) => new DeclarationLineInput($"C{i}", "Lấy từ sổ", x.Amount, x.Measure, x.VatRate)).ToList(), seen);
        Assert.Empty((await fx.Vat.ReconcileAsync(fx.H.Auditor, D(3, 1), D(3, 31))).Differences);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => fx.Vat.MarkFiledAsync(fx.H.Admin, decl.Id, "x", D(4, 20), seen)));

        await fx.Vat.MarkFiledAsync(fx.H.Admin, decl.Id, "11320260300001", D(4, 20), decl.RowVersion);
        Assert.Equal(ErrorCodes.LedgerImmutable, await CodeOf(() => fx.Vat.SaveDeclarationAsync(fx.H.Admin, D(3, 1), D(3, 31), [new DeclarationLineInput("X", "x", 1)])));
    }

    [Fact]
    public async Task PeriodEndOffset_DebitsOutputVat_CreditsInputVat_ForTheSmallerBalance_AndIsOncePerPeriod()
    {
        using var fx = await SetupAsync();
        var offset = new VatOffsetService(fx.S.Db, fx.S.Engine, fx.S.Audit, fx.H.Clock);
        var period = await fx.S.Db.AccountingPeriods.AsNoTracking().FirstAsync(p => p.CompanyId == fx.H.CompanyId && p.StartDate == D(3, 1));
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000901", 10_000_000, 10, D(3, 5));    // input VAT 1.000.000
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000902", 20_000_000, 8, D(3, 10));        // output VAT 1.600.000

        var preview = await offset.PreviewAsync(fx.H.Auditor, period.Id);
        Assert.Equal((1_000_000m, 1_600_000m, 1_000_000m, 600_000m, 0m), (preview.InputBalance, preview.OutputBalance, preview.OffsetAmount, preview.NetPayable, preview.CarryForward));
        Assert.Contains(preview.Lines, l => l.AccountCode == "VATOUT" && l.Side == Side.Debit && l.Amount == 1_000_000m);
        Assert.Contains(preview.Lines, l => l.AccountCode == "VATIN" && l.Side == Side.Credit && l.Amount == 1_000_000m);

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => offset.GenerateAsync(fx.H.Auditor, period.Id)));
        var voucher = await offset.GenerateAsync(fx.H.Preparer, period.Id);
        Assert.Equal(VoucherStatus.Draft, voucher.Status);
        Assert.Equal(D(3, 31), voucher.PostingDate);
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => offset.GenerateAsync(fx.H.Preparer, period.Id)));

        await fx.S.Engine.SubmitAsync(fx.H.Preparer, voucher.Id);
        await fx.S.Engine.ApproveAsync(fx.H.Approver, voucher.Id);
        await fx.S.Engine.PostAsync(fx.H.Approver, voucher.Id);

        var after = await offset.PreviewAsync(fx.H.Auditor, period.Id);
        Assert.Equal((0m, 600_000m, 0m), (after.InputBalance, after.OutputBalance, after.OffsetAmount));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => offset.GenerateAsync(fx.H.Preparer, period.Id)));
    }

    /// <summary>Số khấu trừ tính lũy kế: kỳ sau đã khấu trừ cả phần của kỳ trước thì lập bù kỳ trước là trừ hai lần.</summary>
    [Fact]
    public async Task PeriodEndOffset_IsNotCountedTwice_WhenAnEarlierPeriodIsMadeAfterALaterOne()
    {
        using var fx = await SetupAsync();
        var (s, h) = (fx.S, fx.H);
        var offset = new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock);
        async Task<Guid> Period(int m) => await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.StartDate == D(m, 1)).Select(p => p.Id).SingleAsync();
        async Task PostAsync(Voucher v) { await s.Engine.SubmitAsync(h.Preparer, v.Id); await s.Engine.ApproveAsync(h.Approver, v.Id); await s.Engine.PostAsync(h.Approver, v.Id); }
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000931", 10_000_000, 10, D(2, 5));
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000932", 20_000_000, 8, D(2, 10));
        var (feb, mar) = (await Period(2), await Period(3));

        // Nháp tháng 2 còn treo: số của tháng 3 gồm cả phần đó nên chưa cho lập.
        var early = await offset.GenerateAsync(h.Preparer, feb);
        Assert.Contains((await offset.PreviewAsync(h.Auditor, mar)).Problems, p => p.Contains(early.Number));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => offset.GenerateAsync(h.Preparer, mar)));
        await s.Engine.CancelAsync(h.Preparer, early.Id, "Lập lại");

        // Tháng 3 đã khấu trừ hết phần của tháng 2: không lập bù tháng 2 được nữa.
        var late = await offset.GenerateAsync(h.Preparer, mar);
        Assert.Contains((await offset.PreviewAsync(h.Auditor, feb)).Problems, p => p.Contains(late.Number));
        await PostAsync(late);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => offset.GenerateAsync(h.Preparer, feb)));
        Assert.Equal((0m, -600_000m), (await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["VATIN"], D(3, 31)), await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["VATOUT"], D(3, 31))));

        // Đảo chứng từ của tháng 3 thì lập lại được theo đúng thứ tự.
        await s.Engine.ReverseAsync(h.Approver, late.Id, D(3, 31), "Lập lại theo thứ tự");
        await PostAsync(await offset.GenerateAsync(h.Preparer, feb));
        Assert.Equal(0m, (await offset.PreviewAsync(h.Auditor, mar)).OffsetAmount);
        Assert.Equal((0m, -600_000m), (await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["VATIN"], D(3, 31)), await s.Ledger.AccountBalanceAsync(h.Auditor, h.Acc["VATOUT"], D(3, 31))));
    }

    /// <summary>Tháng 3 đã khấu trừ cả phần tháng 2, rồi ghi thêm hóa đơn ngày 31/3: hai tài khoản thuế lại đủ số dư nhưng phần tháng 2 đã trừ rồi, không lập bù được.</summary>
    [Fact]
    public async Task PeriodEndOffset_IsNotCountedTwice_WhenInvoicesBookedAfterTheLaterOffsetRefillTheAccounts()
    {
        using var fx = await SetupAsync();
        var (s, h) = (fx.S, fx.H);
        var offset = new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock);
        void Tick() => h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(1);   // mỗi việc ở một thời điểm sau việc trước, như ngoài thực tế
        async Task<Guid> Period(int m) => await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.StartDate == D(m, 1)).Select(p => p.Id).SingleAsync();
        async Task PostAsync(Voucher v) { await s.Engine.SubmitAsync(h.Preparer, v.Id); await s.Engine.ApproveAsync(h.Approver, v.Id); await s.Engine.PostAsync(h.Approver, v.Id); }
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000951", 10_000_000, 10, D(2, 5));
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000952", 20_000_000, 8, D(2, 10)); Tick();
        var (feb, mar) = (await Period(2), await Period(3));
        await PostAsync(await offset.GenerateAsync(h.Preparer, mar)); Tick();
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000953", 10_000_000, 10, D(3, 31));
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000954", 20_000_000, 8, D(3, 31)); Tick();
        Assert.Contains((await offset.PreviewAsync(h.Auditor, feb)).Problems, p => p.Contains("đã gồm số thuế"));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => offset.GenerateAsync(h.Preparer, feb)));
    }

    /// <summary>Hóa đơn bị đảo sau khi lập nháp khấu trừ: ghi sổ nháp cũ sẽ trừ quá số thuế còn lại.</summary>
    [Fact]
    public async Task PeriodEndOffset_DraftIsRefused_WhenTheVatItOffsetsIsGone()
    {
        using var fx = await SetupAsync();
        var (s, h) = (fx.S, fx.H);
        var offset = new VatOffsetService(s.Db, s.Engine, s.Audit, h.Clock);
        var mar = await s.Db.AccountingPeriods.Where(p => p.CompanyId == h.CompanyId && p.StartDate == D(3, 1)).Select(p => p.Id).SingleAsync();
        var purchase = await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000941", 10_000_000, 10, D(3, 5));
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000942", 20_000_000, 8, D(3, 10));
        var draft = await offset.GenerateAsync(h.Preparer, mar);
        var version = await s.Db.CommercialInvoices.AsNoTracking().Where(i => i.Id == purchase.Id).Select(i => i.RowVersion).SingleAsync();
        await fx.Inv.ReverseAsync(h.Approver, purchase.Id, D(3, 20), "Hủy", version);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => s.Engine.SubmitAsync(h.Preparer, draft.Id)));
    }

    [Fact]
    public async Task PeriodEndOffset_UsesTheAccountsTheUserPicks_AndRejectsOverlap()
    {
        using var fx = await SetupAsync();
        var offset = new VatOffsetService(fx.S.Db, fx.S.Engine, fx.S.Audit, fx.H.Clock);
        var period = await fx.S.Db.AccountingPeriods.AsNoTracking().FirstAsync(p => p.CompanyId == fx.H.CompanyId && p.StartDate == D(3, 1));
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000911", 10_000_000, 10, D(3, 5));
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000912", 20_000_000, 8, D(3, 10));
        var vatIn = await fx.S.Db.Accounts.AsNoTracking().FirstAsync(a => a.CompanyId == fx.H.CompanyId && a.Code == "VATIN");
        var vatOut = await fx.S.Db.Accounts.AsNoTracking().FirstAsync(a => a.CompanyId == fx.H.CompanyId && a.Code == "VATOUT");

        var picked = await offset.PreviewAsync(fx.H.Auditor, period.Id, [vatIn.Id], [vatOut.Id]);
        Assert.Equal(1_000_000m, picked.OffsetAmount);
        Assert.Equal(["VATOUT"], picked.OutputAccounts.Select(a => a.Code));
        Assert.Equal(["VATIN"], picked.InputAccounts.Select(a => a.Code));

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => offset.PreviewAsync(fx.H.Auditor, period.Id, [vatIn.Id], [vatIn.Id])));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => offset.PreviewAsync(fx.H.Auditor, period.Id, [vatIn.Id], [Guid.NewGuid()])));
    }

    [Fact]
    public async Task PeriodEndOffset_Quarterly_CoversTheCalendarQuarter_AndSharesTheOncePerPeriodGuard()
    {
        using var fx = await SetupAsync();
        var offset = new VatOffsetService(fx.S.Db, fx.S.Engine, fx.S.Audit, fx.H.Clock);
        var jan = await fx.S.Db.AccountingPeriods.AsNoTracking().FirstAsync(p => p.CompanyId == fx.H.CompanyId && p.StartDate == D(1, 1));
        var mar = await fx.S.Db.AccountingPeriods.AsNoTracking().FirstAsync(p => p.CompanyId == fx.H.CompanyId && p.StartDate == D(3, 1));
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000921", 10_000_000, 10, D(1, 15));
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000922", 20_000_000, 8, D(3, 10));

        var q = await offset.PreviewAsync(fx.H.Auditor, jan.Id, quarterly: true);   // any month of the quarter selects the same quarter
        Assert.Equal((D(1, 1), D(3, 31), mar.Id, 1_000_000m), (q.PeriodStart, q.PeriodEnd, q.PeriodId, q.OffsetAmount));
        Assert.Equal(0m, (await offset.PreviewAsync(fx.H.Auditor, jan.Id)).OffsetAmount);   // by month January has no output VAT yet

        var voucher = await offset.GenerateAsync(fx.H.Preparer, jan.Id, quarterly: true);
        Assert.Equal(D(3, 31), voucher.PostingDate);
        Assert.Contains("quý 1/", voucher.Description);
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => offset.GenerateAsync(fx.H.Preparer, mar.Id)));
    }

    [Fact]
    public async Task AddingMissingPartnerTaxCode_MakesTheInvoiceMatch()
    {
        using var fx = await SetupAsync();
        await Book(fx, InvoiceKind.Purchase, fx.SupNoMst, "1C26TAA", "0000777", 1_000_000, 10, D(3, 5));
        await fx.Vat.ImportEInvoicesAsync(fx.H.Approver, "m.json", "M", [EIn("0311111111", "1C26TAA", "0000777", 1_000_000, 100_000, D(3, 5))]);
        Assert.Contains((await fx.Vat.ReconcileAsync(fx.H.Auditor, D(3, 1), D(3, 31))).Differences, d => d.Type == TaxDiffType.PartnerTaxCodeMissing);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => fx.S.Setup.UpdatePartnerAsync(fx.H.Auditor, fx.SupNoMst, "NCC 01", "0311111111", true)));
        await fx.S.Setup.UpdatePartnerAsync(fx.H.Admin, fx.SupNoMst, "Nhà cung cấp 1", "0311111111", true);
        Assert.True((await fx.Vat.ReconcileAsync(fx.H.Auditor, D(3, 1), D(3, 31))).IsClean);
    }

    [Fact]
    public async Task PeriodEndOffset_CanBeRegenerated_AfterTheVoucherIsReversed()
    {
        using var fx = await SetupAsync();
        var offset = new VatOffsetService(fx.S.Db, fx.S.Engine, fx.S.Audit, fx.H.Clock);
        var period = await fx.S.Db.AccountingPeriods.AsNoTracking().FirstAsync(p => p.CompanyId == fx.H.CompanyId && p.StartDate == D(3, 1));
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000931", 10_000_000, 10, D(3, 5));
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000932", 20_000_000, 8, D(3, 10));
        for (var round = 1; round <= 3; round++)
        {
            var v = await offset.GenerateAsync(fx.H.Preparer, period.Id);
            Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => offset.GenerateAsync(fx.H.Preparer, period.Id)));   // vẫn chỉ một chứng từ còn hiệu lực
            await fx.S.Engine.SubmitAsync(fx.H.Preparer, v.Id);
            await fx.S.Engine.ApproveAsync(fx.H.Approver, v.Id);
            await fx.S.Engine.PostAsync(fx.H.Approver, v.Id);
            Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => offset.GenerateAsync(fx.H.Preparer, period.Id)));
            await fx.S.Engine.ReverseAsync(fx.H.Approver, v.Id, D(3, 31), "Sót hóa đơn đầu vào");
        }
        Assert.Equal(1_000_000m, (await offset.PreviewAsync(fx.H.Auditor, period.Id)).OffsetAmount);
    }

    [Fact]
    public async Task PayableSummary_IsNotReducedByTheOffsetVoucher_OrItsReversal()
    {
        using var fx = await SetupAsync();
        var offset = new VatOffsetService(fx.S.Db, fx.S.Engine, fx.S.Audit, fx.H.Clock);
        var period = await fx.S.Db.AccountingPeriods.AsNoTracking().FirstAsync(p => p.CompanyId == fx.H.CompanyId && p.StartDate == D(3, 1));
        await Book(fx, InvoiceKind.Purchase, fx.Sup, "1C26TAA", "0000941", 10_000_000, 10, D(3, 5));
        await Book(fx, InvoiceKind.Sales, fx.Cus, "1C26TBB", "0000942", 20_000_000, 8, D(3, 10));
        async Task CheckAsync()
        {
            var x = await fx.Vat.PayableSummaryAsync(fx.H.Auditor, D(3, 1), D(3, 31));
            Assert.Equal((1_600_000m, 1_000_000m, 600_000m), (x.OutputVat, x.InputVat, x.NetPayable));
        }
        var v = await offset.GenerateAsync(fx.H.Preparer, period.Id);
        await fx.S.Engine.SubmitAsync(fx.H.Preparer, v.Id);
        await fx.S.Engine.ApproveAsync(fx.H.Approver, v.Id);
        await fx.S.Engine.PostAsync(fx.H.Approver, v.Id);
        await CheckAsync();
        await fx.S.Engine.ReverseAsync(fx.H.Approver, v.Id, D(4, 1), "Lập lại");
        await CheckAsync();
        var april = await fx.Vat.PayableSummaryAsync(fx.H.Auditor, D(4, 1), D(4, 30));
        Assert.Equal((0m, 0m), (april.OutputVat, april.InputVat));
    }

    /// <summary>TH02: thiếu ánh xạ tài khoản thuế thì báo chưa đủ dữ liệu, không trả 0 như thể không phát sinh thuế.</summary>
    [Fact]
    public async Task PayableSummary_WithoutRoleMapping_IsUnknown_NotZero()
    {
        using var h = await TestHost.CreateAsync();
        using var s = h.NewScope();
        var acc = await s.Setup.CreateAccountAsync(h.Admin, "VOUT", "Thuế đầu ra");
        await s.Rules.SetRoleMappingAsync(h.Admin, "VAT_OUTPUT", "VOUT");
        var x = await new VatService(s.Db, s.Audit, new SystemClock()).PayableSummaryAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal((0m, null, null), (x.OutputVat, x.InputVat, x.NetPayable));
        Assert.Equal(["VAT_INPUT"], x.MissingRoles);
        Assert.Contains("Chưa đủ dữ liệu", x.Note);
    }
}
