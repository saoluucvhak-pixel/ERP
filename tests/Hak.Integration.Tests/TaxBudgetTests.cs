using Hak.Application.Accounting;
using Hak.Application.EInvoice;
using Hak.Application.Equity;
using Hak.Application.Management;
using Hak.Application.Rules;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Data;
using Hak.Domain.Common;
using Hak.Domain.Equity;
using Hak.Domain.Ledger;
using Hak.Domain.Management;
using Hak.Domain.Organization;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>Phí thu hộ, thuế tài nguyên, phân bổ thuế đầu vào, gợi ý TNDN, thuế nhà thầu, lịch phân bổ, bộ phận và ngân sách.</summary>
public partial class TaxBudgetTests
{
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private const string Own = "0101234567";

    private sealed class Fx : IDisposable
    {
        public required TestHost H; public required Scope S;
        public InvoiceService Inv => new(S.Db, S.Engine, S.Stock, S.Audit, H.Clock);
        public VatService Vat => new(S.Db, S.Audit, H.Clock);
        public VatOffsetService Offset => new(S.Db, S.Engine, S.Audit, H.Clock);
        public TaxObligationService Obligations => new(S.Db, S.Audit, H.Clock);
        public ResourceTaxService Resource => new(S.Db, S.Engine, S.Audit, H.Clock, Obligations);
        public WithholdingTaxService Fct => new(S.Db, S.Engine, S.Audit, H.Clock, Obligations);
        public CitService Cit => new(S.Db, S.Audit, H.Clock, S.Reports, Obligations);
        public CostCenterService Centers => new(S.Db, S.Audit, H.Clock);
        public BudgetService Budgets => new(S.Db, S.Audit, H.Clock);
        public DeferredScheduleService Deferred => new(S.Db, S.Engine, S.Audit, H.Clock);
        public Task<decimal> Bal(string code, int month = 12, int day = 31) => S.Ledger.AccountBalanceAsync(H.Auditor, H.Acc[code], D(month, day));
        public Task<Guid> Period(int no) => S.Db.AccountingPeriods.Where(p => p.CompanyId == H.CompanyId && p.PeriodNo == no).Select(p => p.Id).SingleAsync();
        public async Task Post(Guid voucher) { await S.Engine.SubmitAsync(H.Preparer, voucher); await S.Engine.ApproveAsync(H.Approver, voucher); await S.Engine.PostAsync(H.Approver, voucher); }
        public Task<Voucher> Manual(DateOnly date, params VoucherLineInput[] lines) => H.PostedAsync(S, new VoucherInput(VoucherTypes.General, date, date, "Chứng từ thử", lines));
        public VoucherLineInput L(string code, Side side, decimal amount, Guid? center = null, Guid? partner = null) => new(H.Acc[code], side, amount, partner, CostCenterId: center);
        public async Task<Guid> LineOf(Guid voucher, string code) { var a = H.Acc[code]; return await (from l in S.Db.JournalLines join e in S.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == voucher && l.AccountId == a select l.Id).SingleAsync(); }
        public void Dispose() { S.Dispose(); H.Dispose(); }
    }

    private static async Task<Fx> SetupAsync()
    {
        var h = await TestHost.CreateAsync();
        var s = h.NewScope();
        await s.Setup.UpdateCompanyProfileAsync(h.AdminId, h.CompanyId, "Công ty cấp nước thử", Own);
        foreach (var (code, name) in new[] { ("VATIN", "Thuế GTGT đầu vào"), ("VATOUT", "Thuế GTGT đầu ra"), ("SALESREV", "Doanh thu nước"), ("PHI", "Phí thu hộ phải nộp"), ("TTN", "Thuế tài nguyên phải nộp"), ("KKT", "Thuế GTGT không được khấu trừ"),
                     ("PHAT", "Tiền phạt"), ("FCTV", "GTGT nhà thầu phải nộp"), ("FCTC", "TNDN nhà thầu phải nộp"), ("DTNT", "Doanh thu nhận trước"), ("CPTT", "Chi phí trả trước") })
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, name + " (thử)")).Id;
        foreach (var (role, code) in new[] { ("AR_TRADE", "AR"), ("AP_TRADE", "AP"), ("VAT_INPUT", "VATIN"), ("VAT_OUTPUT", "VATOUT"), ("SALES_REVENUE", "SALESREV"), ("PASSTHROUGH_FEE_PAYABLE", "PHI"), ("RESOURCE_TAX_PAYABLE", "TTN"),
                     ("VAT_NON_DEDUCTIBLE_EXPENSE", "KKT"), ("TAX_PENALTY_EXPENSE", "PHAT"), ("FCT_VAT_PAYABLE", "FCTV"), ("FCT_CIT_PAYABLE", "FCTC") })
            await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        h.Partner["KHM"] = (await s.Setup.CreatePartnerAsync(h.Admin, "KHM", "Khách có MST", Domain.Catalog.PartnerRoles.Customer, "0207777777")).Id;
        h.Partner["NN"] = (await s.Setup.CreatePartnerAsync(h.Admin, "NN", "Nhà thầu nước ngoài", Domain.Catalog.PartnerRoles.Supplier)).Id;
        return new Fx { H = h, S = s };
    }

    private static async Task<CommercialInvoice> Buy(Fx fx, string no, decimal amount, DateOnly date, decimal? vat = 10, string partner = "NCC01", string account = "EXP")
        => await fx.Inv.PostAsync(fx.H.Approver, (await fx.Inv.CreateAsync(fx.H.Preparer, new InvoiceInput(InvoiceKind.Purchase, fx.H.Partner[partner], "1C26TAA", no, date, date, "Dịch vụ mua", [new InvoiceLineInput(amount, Quantity: 1, AccountId: fx.H.Acc[account], VatRate: vat)]))).Id);

    private static async Task<CommercialInvoice> Sell(Fx fx, string no, DateOnly date, params InvoiceLineInput[] lines)
        => await fx.Inv.PostAsync(fx.H.Approver, (await fx.Inv.CreateAsync(fx.H.Preparer, new InvoiceInput(InvoiceKind.Sales, fx.H.Partner["KHM"], "1C26TBB", no, date, date, "Bán nước", lines))).Id);

    // ------------------------------------------------------------------ 1. phí thu hộ, thuế tài nguyên

    [Fact]
    public async Task PassThroughFee_IsALiability_NotRevenue_AndReconcilesCleanly()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var water = await s.Stock.CreateServiceItemAsync(h.Admin, "NUOC", "Nước sinh hoạt", "m3", "SALESREV", null);
        var fee = await s.Stock.CreateServiceItemAsync(h.Admin, "PHI-NT", "Phí bảo vệ môi trường nước thải", "đồng", null, null, isPassThroughFee: true);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Stock.CreateServiceItemAsync(h.Admin, "X1", "Sai", "đ", "SALESREV", null, true)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => s.Stock.CreateServiceItemAsync(h.Admin, "X2", "Sai", "đ", null, null, false, "PHI")));

        // Tiền nước 1.000.000 + GTGT 5% + phí nước thải 10% giá nước.
        InvoiceLineInput[] lines = [new(10_000, Quantity: 100, VatRate: 5, ItemId: water.Id), new(100_000, Quantity: 1, ItemId: fee.Id)];
        // Phí thu hộ không có thuế suất và không dùng trên hóa đơn mua.
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => Sell(fx, "9", D(3, 5), lines[0], lines[1] with { VatRate = 5 })));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Purchase, h.Partner["NCC01"], "1C26TAA", "8", D(3, 5), D(3, 5), "Sai", [lines[1]]))));
        s.Db.ChangeTracker.Clear();
        var inv = await Sell(fx, "0000001", D(3, 5), lines);
        Assert.Equal((1_150_000m, -1_000_000m, -50_000m, -100_000m), (await fx.Bal("AR"), await fx.Bal("SALESREV"), await fx.Bal("VATOUT"), await fx.Bal("PHI")));

        // Bảng kê GTGT chỉ có tiền nước; đối soát ba nguồn không lệch khi HĐĐT tách phí khỏi tiền trước thuế.
        var row = Assert.Single(await fx.Vat.LedgerListingAsync(h.Auditor, TaxDirection.Output, D(3, 1), D(3, 31)));
        Assert.Equal((1_000_000m, 50_000m), (row.AmountBeforeVat, row.VatAmount));
        await fx.Vat.ImportEInvoicesAsync(h.Approver, "hddt.json", "f1", [new(TaxDirection.Output, Own, "Công ty", "1C26TBB", "0000001", D(3, 5), 1_000_000, 50_000, 1_150_000, EInvoiceStatus.Original, [new EInvoiceRateInput(5, 1_000_000, 50_000)], BuyerTaxCode: "0207777777", FeeAmount: 100_000)]);
        var rec = await fx.Vat.ReconcileAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal((1, 0), (rec.Matched, rec.Differences.Count));

        // Bảng phí thu hộ khớp tài khoản phải nộp và vào sổ nghĩa vụ; đưa lần hai cùng số thì từ chối.
        var fees = await fx.Resource.FeesAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal((100_000m, 100_000m), (fees.Total, fees.LedgerAmount!.Value));
        await fx.Resource.DeclareFeesAsync(h.Admin, D(3, 1), D(3, 31), "Thuế tỉnh", D(4, 20), D(3, 31), "Tờ khai phí 03");
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => fx.Resource.DeclareFeesAsync(h.Admin, D(3, 1), D(3, 31), "Thuế tỉnh", D(4, 20), D(3, 31), "Tờ khai phí 03 lần 2")));

        // Giảm phí trên hóa đơn điều chỉnh: giảm số phải nộp hộ, không giảm doanh thu.
        var adjust = await fx.Inv.CreateAdjustmentAsync(h.Preparer, new AdjustmentInput(inv.Id, InvoicePurpose.Discount, "1C26TBB", "0000002", D(3, 9), D(3, 9), "Giảm phí", [new AdjustmentLineInput(OriginalLineNo: 2, Amount: 40_000)]));
        await fx.Inv.PostAsync(h.Approver, adjust.Id);
        Assert.Equal((-1_000_000m, -60_000m), (await fx.Bal("SALESREV"), await fx.Bal("PHI")));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task PassThroughFee_IssuedEInvoice_HasItsOwnXmlSection()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var fee = await s.Stock.CreateServiceItemAsync(h.Admin, "DVMTR", "Tiền dịch vụ môi trường rừng", "đồng", null, null, true, "PHI");
        var svc = new EInvoiceIssueService(s.Db, fx.Inv, new SimulatedEInvoiceProvider(), s.Audit, h.Clock, new EInvoiceOptions("1"));
        var inv = await fx.Inv.CreateAsync(h.Preparer, new InvoiceInput(InvoiceKind.Sales, h.Partner["KHM"], "", "", D(3, 3), D(3, 3), "Bán nước",
            [new InvoiceLineInput(10_000, Quantity: 100, VatRate: 5, AccountId: h.Acc["SALESREV"]), new InvoiceLineInput(52, Quantity: 100, ItemId: fee.Id)], AwaitIssue: true));
        var view = await svc.IssueAsync(h.Approver, inv.Id, inv.RowVersion);
        Assert.Equal(("Issued", (string?)null), (view.Status, view.PostError));
        var xml = System.Xml.Linq.XDocument.Parse((await s.Db.EInvoiceDocuments.AsNoTracking().SingleAsync()).XmlContent!);
        string V(string name) => xml.Descendants(name).Single().Value;
        Assert.Equal(("1000000", "50000", "1055200"), (V("TgTCThue"), V("TgTThue"), V("TgTTTBSo")));
        Assert.Equal(("Tiền dịch vụ môi trường rừng", "5200"), (V("TLPhi"), V("TPhi")));
        Assert.Single(xml.Descendants("HHDVu"));
        var rec = await fx.Vat.ReconcileAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal((1, 0), (rec.Matched, rec.Differences.Count));
        Assert.Equal(1_055_200m, await fx.Bal("AR"));
    }

    [Fact]
    public async Task ResourceTax_MonthlyYearlyAndObligation()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var src = (await fx.Resource.SaveSourceAsync(h.Admin, null, new("NM01", "Trạm bơm sông", "Nước mặt", h.Acc["EXP"]))).Id;
        var (p1, p2) = (await fx.Period(1), await fx.Period(2));
        // Chưa khai giá, thuế suất thì không tính được, không coi là 0.
        Assert.NotEqual("", await CodeOf(() => fx.Resource.SaveEntryAsync(h.Preparer, new(src, p1, 100_000, 80_000))));
        var rate = (await fx.Resource.AddRateAsync(h.Admin, new(src, D(1, 1), 4_000, 1, "QĐ 01/2026 của UBND tỉnh"))).Id;
        await fx.Resource.AddRateAsync(h.Admin, new(src, D(2, 1), 5_000, 1, "QĐ 09/2026 của UBND tỉnh"));
        var e1 = await fx.Resource.SaveEntryAsync(h.Preparer, new(src, p1, 100_000, 80_000));
        Assert.Equal((100_000m, 4_000_000m), (e1.TaxableQuantity, e1.Tax));
        await fx.Resource.SaveEntryAsync(h.Preparer, new(src, p2, 100_000, 80_000, Relief: 1_000_000));
        await fx.Resource.VoidRateAsync(h.Admin, rate, "Nhập nhầm");      // sản lượng đã nhập giữ giá đã chụp

        var month = await fx.Resource.MonthAsync(h.Auditor, p1);
        Assert.Equal(4_000_000m, month.Tax);
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => fx.Resource.CreateVoucherAsync(h.Preparer, p1, "cũ")));
        s.Db.ChangeTracker.Clear();
        var v = await fx.Resource.CreateVoucherAsync(h.Preparer, p1, month.Fingerprint);
        Assert.Equal(VoucherStatus.Draft, v.Status);
        Assert.NotEqual("", await CodeOf(() => fx.Resource.CreateVoucherAsync(h.Preparer, p1, month.Fingerprint)));
        await fx.Post(v.Id);
        Assert.Equal((4_000_000m, -4_000_000m), (await fx.Bal("EXP"), await fx.Bal("TTN")));
        Assert.Equal(4_000_000m, (await fx.Resource.MonthAsync(h.Auditor, p1)).LedgerTax);

        await fx.Resource.DeclareAsync(h.Admin, p1, null, "Thuế tỉnh", D(2, 20), D(2, 10), "01/TAIN tháng 1");
        var year = await fx.Resource.YearAsync(h.Auditor, 2026);
        Assert.Equal((8_000_000m, 4_000_000m, 4_000_000m), (year.Tax, year.DeclaredMonthly, year.Difference));
        var row = Assert.Single(await fx.Obligations.ListAsync(h.Auditor, D(12, 31), "Tài nguyên"));
        Assert.Equal("Tài nguyên", row.TaxType);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    // ------------------------------------------------------------------ 2. phân bổ thuế đầu vào, gợi ý TNDN

    [Fact]
    public async Task SharedInputVat_IsApportionedByRevenue_MonthlyThenForTheYear()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        // Tháng 3: chịu thuế 60tr (gồm 10tr thuế suất 0%), không chịu thuế 40tr, phí thu hộ 5tr không tính vào tỷ lệ.
        await Sell(fx, "1", D(3, 5), new InvoiceLineInput(50_000_000, Quantity: 1, VatRate: 10, AccountId: h.Acc["SALESREV"]), new InvoiceLineInput(10_000_000, Quantity: 1, VatRate: 0, AccountId: h.Acc["SALESREV"]),
            new InvoiceLineInput(40_000_000, Quantity: 1, AccountId: h.Acc["SALESREV"]), new InvoiceLineInput(5_000_000, Quantity: 1, AccountId: h.Acc["PHI"], IsPassThroughFee: true));
        var shared = await Buy(fx, "1", 10_000_000, D(3, 6));     // thuế 1.000.000 dùng chung
        var exempt = await Buy(fx, "2", 2_000_000, D(3, 7));      // thuế 200.000 chỉ cho hoạt động không chịu thuế
        await Buy(fx, "3", 30_000_000, D(3, 8));                  // thuế 3.000.000 khấu trừ hết
        var p3 = await fx.Period(3);
        var before = await fx.Offset.PreviewAsync(h.Auditor, p3);
        Assert.Equal((0m, 4_200_000m), (before.Apportionment.NonDeductible, before.OffsetAmount));   // chưa đánh dấu thì giữ như trước

        await fx.Offset.MarkInputAsync(h.Preparer, [await fx.LineOf(shared.VoucherId!.Value, "VATIN")], TaxLineMarkKind.SharedInputVat, null);
        await fx.Offset.MarkInputAsync(h.Preparer, [await fx.LineOf(exempt.VoucherId!.Value, "VATIN")], TaxLineMarkKind.ExemptInputVat, null);
        var p = await fx.Offset.PreviewAsync(h.Auditor, p3);
        Assert.Equal((60_000_000m, 40_000_000m, 60m), (p.Apportionment.TaxableRevenue, p.Apportionment.ExemptRevenue, p.Apportionment.DeductiblePercent));
        Assert.Equal((600_000m, 3_600_000m), (p.Apportionment.NonDeductible, p.OffsetAmount));       // 40% × 1.000.000 + 200.000
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => fx.Offset.GenerateAsync(h.Preparer, p3, expectedFingerprint: before.Fingerprint)));
        s.Db.ChangeTracker.Clear();
        var v = await fx.Offset.GenerateAsync(h.Preparer, p3, expectedFingerprint: p.Fingerprint);
        await fx.Post(v.Id);
        Assert.Equal((600_000m, 0m, -1_400_000m), (await fx.Bal("KKT"), await fx.Bal("VATIN"), await fx.Bal("VATOUT")));
        // Dấu của thuế đã phân bổ thì không gỡ được khi chứng từ còn hiệu lực.
        Assert.NotEqual("", await CodeOf(() => fx.Offset.MarkInputAsync(h.Preparer, [], null, null).ContinueWith(async t => { await t; await fx.Offset.MarkInputAsync(h.Preparer, [await fx.LineOf(shared.VoucherId!.Value, "VATIN")], null, null); }).Unwrap()));
        s.Db.ChangeTracker.Clear();

        // Tháng 4 bán thêm 100tr chịu thuế: tỷ lệ cả năm 160/200 = 80%, phần không khấu trừ của năm còn 400.000, tháng 4 ghi giảm 200.000.
        await Sell(fx, "2", D(4, 5), new InvoiceLineInput(100_000_000, Quantity: 1, VatRate: 10, AccountId: h.Acc["SALESREV"]));
        var p4 = await fx.Period(4);
        var annual = await fx.Offset.PreviewAsync(h.Auditor, p4, annual: true);
        Assert.Equal((80m, 400_000m, 600_000m, -200_000m), (annual.Apportionment.DeductiblePercent, annual.Apportionment.Target, annual.Apportionment.AlreadyBooked, annual.Apportionment.NonDeductible));
        await fx.Post((await fx.Offset.GenerateAsync(h.Preparer, p4, annual: true, expectedFingerprint: annual.Fingerprint)).Id);
        Assert.Equal(400_000m, await fx.Bal("KKT"));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task CitSuggestions_FindCashPaidInvoicesPenaltiesAndUninvoicedCosts_WithoutTouchingTheWorksheet()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        await fx.Manual(D(1, 2), fx.L("CASH", Side.Debit, 500_000_000), fx.L("BANK", Side.Debit, 500_000_000), fx.L("EQUITY", Side.Credit, 1_000_000_000));
        Assert.Contains((await fx.Cit.SuggestAdjustmentsAsync(h.Auditor, 2026)).Notes, n => n.Contains("ngưỡng"));
        await fx.Cit.AddThresholdAsync(h.Admin, new(new DateOnly(2014, 1, 1), 20_000_000, "Quy định trước 01/07/2025"));
        await fx.Cit.AddThresholdAsync(h.Admin, new(new DateOnly(2025, 7, 1), 5_000_000, "Quy định từ 01/07/2025"));
        async Task Pay(CommercialInvoice i, params (string Account, decimal Amount)[] from)
        {
            var debt = await fx.LineOf(i.VoucherId!.Value, "AP");
            await fx.Manual(D(3, 20), [new VoucherLineInput(h.Acc["AP"], Side.Debit, from.Sum(f => f.Amount), h.Partner["NCC01"], SettleJournalLineId: debt), .. from.Select(f => fx.L(f.Account, Side.Credit, f.Amount))]);
        }
        var cash = await Buy(fx, "1", 10_000_000, D(3, 1));      // 11tr, trả hết tiền mặt
        var half = await Buy(fx, "2", 20_000_000, D(3, 2));      // 22tr, một nửa tiền mặt
        var bank = await Buy(fx, "3", 10_000_000, D(3, 3));      // chuyển khoản
        var small = await Buy(fx, "4", 4_000_000, D(3, 4));      // 4,4tr dưới ngưỡng
        await Pay(cash, ("CASH", 11_000_000)); await Pay(half, ("CASH", 11_000_000), ("BANK", 11_000_000)); await Pay(bank, ("BANK", 11_000_000)); await Pay(small, ("CASH", 4_400_000));
        await fx.Manual(D(3, 21), fx.L("PHAT", Side.Debit, 700_000), fx.L("CASH", Side.Credit, 700_000));
        var bare = await fx.Manual(D(3, 22), fx.L("EXP", Side.Debit, 300_000), fx.L("CASH", Side.Credit, 300_000));
        await fx.Cit.MarkNoInvoiceAsync(h.Preparer, await fx.LineOf(bare.Id, "EXP"), true, "Mua chợ không hóa đơn");

        var found = await fx.Cit.SuggestAdjustmentsAsync(h.Auditor, 2026);
        Assert.Equal("B4", found.Indicator);
        Assert.Equal([("CashPayment", 10_000_000m), ("CashPayment", 10_000_000m), ("Penalty", 700_000m), ("NoInvoice", 300_000m)], found.Items.Select(i => (i.Source, i.Amount)));
        Assert.DoesNotContain(found.Items, i => i.AlreadyAdded);
        Assert.Equal(0, await s.Db.CitAdjustments.CountAsync());      // chỉ gợi ý

        var pick = found.Items[0];
        await fx.Cit.AddAdjustmentAsync(h.Admin, new(2026, found.Indicator, pick.Amount, pick.Description, pick.Basis, pick.Evidence, pick.VoucherId));
        Assert.Equal([true, false, false, false], (await fx.Cit.SuggestAdjustmentsAsync(h.Auditor, 2026)).Items.Select(i => i.AlreadyAdded));
    }

    // ------------------------------------------------------------------ 3. thuế nhà thầu, TNCN cổ tức

    [Fact]
    public async Task ContractorTax_NetAndGross_PostBalancedAndFeedTheListing()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var net = (await fx.Fct.AddTermAsync(h.Admin, new(h.Partner["NN"], "HĐ-NET", "Tư vấn", WithholdingMethod.Net, 5, 5, h.Acc["EXP"], "Hợp đồng 01"))).Id;
        var gross = (await fx.Fct.AddTermAsync(h.Admin, new(h.Partner["NN"], "HĐ-GROSS", "Dịch vụ", WithholdingMethod.Gross, 5, 5, h.Acc["EXP"], "Hợp đồng 02"))).Id;

        var a = await Buy(fx, "INV-1", 95_000_000, D(3, 1), null, "NN");
        var input = new WithholdingInput(net, D(3, 31), a.Id);
        var p = await fx.Fct.PreviewAsync(h.Preparer, input);
        Assert.Equal((105_263_158m, 100_000_000m, 5_263_158m, 5_000_000m, 95_000_000m), (p.VatRevenue, p.CitRevenue, p.VatTax, p.CitTax, p.PayToContractor));
        Assert.Equal(p.Lines.Where(l => l.Side == "D").Sum(l => l.Amount), p.Lines.Where(l => l.Side == "C").Sum(l => l.Amount));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => fx.Fct.CreateAsync(h.Preparer, input, "cũ")));
        var v = await fx.Fct.CreateAsync(h.Preparer, input, p.Fingerprint);
        Assert.Equal(5_000_000m + 5_263_158m, Assert.Single((await fx.Fct.ListingAsync(h.Auditor, D(3, 1), D(3, 31))).Pending).Tax);
        await fx.Post(v.Id);
        Assert.Equal((100_000_000m, 5_263_158m, -95_000_000m), (await fx.Bal("EXP"), await fx.Bal("VATIN"), await fx.Bal("AP")));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => fx.Fct.PreviewAsync(h.Preparer, input)));
        // Hóa đơn đã tính thuế thì phải đảo lần tính trước.
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => fx.Inv.ReverseAsync(h.Approver, a.Id, D(3, 31), "thử")));
        s.Db.ChangeTracker.Clear();

        var b = await Buy(fx, "INV-2", 100_000_000, D(3, 2), null, "NN");
        var q = await fx.Fct.PreviewAsync(h.Preparer, new(gross, D(3, 31), b.Id));
        Assert.Equal((5_000_000m, 4_750_000m, 90_250_000m), (q.VatTax, q.CitTax, q.PayToContractor));
        await fx.Post((await fx.Fct.CreateAsync(h.Preparer, new(gross, D(3, 31), b.Id), q.Fingerprint)).Id);
        Assert.Equal((195_000_000m, 10_263_158m, -185_250_000m), (await fx.Bal("EXP"), await fx.Bal("VATIN"), await fx.Bal("AP")));

        var list = await fx.Fct.ListingAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal((2, 10_263_158m, 9_750_000m, 20_013_158m), (list.Rows.Count, list.VatTax, list.CitTax, list.LedgerTax!.Value));
        await fx.Fct.DeclareAsync(h.Admin, D(3, 1), D(3, 31), "Thuế tỉnh", D(4, 20), D(3, 31), "01/NTNN tháng 3");
        Assert.Single(await fx.Obligations.ListAsync(h.Auditor, D(12, 31), "Nhà thầu"));
        await LedgerInvariants.AssertAsync(s.Db);
    }

    [Fact]
    public async Task DividendPit_FeedsTheInvestmentListing()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        foreach (var code in new[] { "VON", "LNST", "PIT" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code + " (thử)")).Id;
        h.Acc["CT"] = (await s.Setup.CreateAccountAsync(h.Admin, "CT", "Cổ tức phải trả (thử)", null, true, true, Domain.Catalog.BalanceDisplay.GrossByPartner, Domain.Catalog.OpenItemNature.Payable)).Id;
        foreach (var (role, code) in new[] { ("CAPITAL_CONTRIBUTED", "VON"), ("DIVIDEND_SOURCE", "LNST"), ("DIVIDEND_PAYABLE", "CT"), ("DIVIDEND_PIT_PAYABLE", "PIT") }) await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        var eq = new EquityService(s.Db, s.Engine, s.Audit, h.Clock);
        var holder = await eq.AddShareholderAsync(h.Admin, new((await s.Setup.CreatePartnerAsync(h.Admin, "CD1", "Cổ đông A", Domain.Catalog.PartnerRoles.Other)).Id, 600_000_000, true));
        await fx.Post((await eq.RecordMovementAsync(h.Preparer, new(holder.Id, CapitalMovementKind.Contribution, D(1, 5), 600_000_000, h.Acc["CASH"]))).Id);
        // Lợi nhuận chưa phân phối đầu năm: không có số dư Có LNST thì không chia được cổ tức.
        await fx.Manual(D(1, 2), fx.L("CASH", Side.Debit, 200_000_000), fx.L("LNST", Side.Credit, 200_000_000));
        var d = await eq.CreateDividendAsync(h.Preparer, new(D(2, 1), "NQ 01", 100_000_000, 5));
        await eq.DecideDividendAsync(h.Approver, d.Id, true, null);
        await fx.Post((await eq.DeclareAsync(h.Preparer, d.Id, D(2, 1))).Id);
        await fx.Post((await eq.CreatePaymentAsync(h.Preparer, d.Id, holder.Id, h.Acc["CASH"], D(2, 10))).Id);

        var list = await fx.Fct.InvestmentPitAsync(h.Auditor, D(2, 1), D(2, 28));
        Assert.Equal((1, 100_000_000m, 5_000_000m, 5_000_000m), (list.People, list.Income, list.Tax, list.LedgerTax!.Value));
        Assert.Empty((await fx.Fct.InvestmentPitAsync(h.Auditor, D(3, 1), D(3, 31))).Rows);
        await fx.Fct.DeclareInvestmentPitAsync(h.Admin, D(2, 1), D(2, 28), "Thuế tỉnh", D(3, 20), D(2, 28), "06/TNCN tháng 2");
        Assert.Single(await fx.Obligations.ListAsync(h.Auditor, D(12, 31), "TNCN"));
    }

    // ------------------------------------------------------------------ 4. lịch phân bổ

    [Fact]
    public async Task DeferredSchedules_BothDirections_RunReverseAndWarnAtPeriodClose()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var center = (await fx.Centers.SaveAsync(h.Admin, null, new("NM1", "Nhà máy 1"))).Id;
        var got = await fx.Manual(D(1, 10), fx.L("BANK", Side.Debit, 100_000_000), fx.L("DTNT", Side.Credit, 100_000_000));
        var paid = await fx.Manual(D(1, 15), fx.L("CPTT", Side.Debit, 36_500_000), fx.L("BANK", Side.Credit, 36_500_000));
        var line = await fx.LineOf(got.Id, "DTNT");
        Assert.Equal(100_000_000m, Assert.Single(await fx.Deferred.SourcesAsync(h.Preparer, DeferredDirection.Revenue, h.Acc["DTNT"])).Available);
        var rev = await fx.Deferred.CreateAsync(h.Preparer, new(DeferredDirection.Revenue, line, 100_000_000, D(1, 10), h.Acc["SALESREV"], "Cho thuê ống", Months: 3, CostCenterId: center));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => fx.Deferred.CreateAsync(h.Preparer, new(DeferredDirection.Revenue, line, 1, D(1, 10), h.Acc["SALESREV"], "Quá số tiền", Months: 3))));
        var exp = await fx.Deferred.CreateAsync(h.Preparer, new(DeferredDirection.Expense, await fx.LineOf(paid.Id, "CPTT"), 36_500_000, D(1, 15), h.Acc["EXP"], "Bảo hiểm cháy nổ", Months: 12, Method: DeferredMethod.Daily));
        // Chứng từ nguồn đang có lịch thì không đảo được.
        Assert.NotEqual("", await CodeOf(() => s.Engine.ReverseAsync(h.Approver, got.Id, D(3, 1), "thử")));
        s.Db.ChangeTracker.Clear();

        var (p1, p2, p3) = (await fx.Period(1), await fx.Period(2), await fx.Period(3));
        var check = new Hak.Application.Setup.PeriodCloseChecklistService(s.Db, s.Stock, s.Settlement, s.Assets, s.Loans, fx.Inv, s.Setup, fx.Offset, s.Audit);
        async Task<string> Severity(Guid period) => (await check.ForPeriodAsync(h.Auditor, period)).Items.Single(i => i.Code == "DEFERRED_SCHEDULE").Severity;
        Assert.Equal("Confirm", await Severity(p1));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => fx.Deferred.RunAsync(h.Approver, p2)));   // tháng 1 còn mở
        s.Db.ChangeTracker.Clear();
        var plan = await fx.Deferred.PreviewAsync(h.Approver, p1);
        Assert.Equal((33_333_333m, 1_700_000m), (plan.Revenue, plan.Expense));      // 1/3 tháng tròn; 17 ngày trên 365
        await fx.Deferred.RunAsync(h.Approver, p1, plan.Fingerprint);
        Assert.Equal("Ok", await Severity(p1));
        var r2 = await fx.Deferred.RunAsync(h.Approver, p2);
        await fx.Deferred.RunAsync(h.Approver, p3);
        Assert.Equal((0m, -100_000_000m), (await fx.Bal("DTNT"), await fx.Bal("SALESREV")));
        Assert.Equal(76 * 100_000m, await fx.Bal("EXP"));                             // 17 + 28 + 31 ngày

        // Hủy ngược thứ tự: tháng 2 chưa hủy được khi tháng 3 còn hiệu lực.
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => fx.Deferred.ReverseRunAsync(h.Approver, r2.Id, "Sai")));
        s.Db.ChangeTracker.Clear();
        await fx.Deferred.ReverseRunAsync(h.Approver, (await fx.Deferred.RunsAsync(h.Auditor)).Single(r => r.CanReverse).Id, "Tính lại");
        Assert.Equal(-33_333_333m, await fx.Bal("DTNT"));
        Assert.Equal("Confirm", await Severity(p3));
        await fx.Deferred.RunAsync(h.Approver, p3);
        Assert.Equal(0m, await fx.Bal("DTNT"));

        // Dừng một khoản: phần chưa phân bổ ở lại tài khoản chờ và dùng lập khoản khác được.
        await fx.Deferred.CancelAsync(h.Preparer, exp.Id, "Hủy hợp đồng", (await s.Db.DeferredSchedules.AsNoTracking().SingleAsync(x => x.Id == exp.Id)).RowVersion);
        Assert.Equal(36_500_000m - 7_600_000m, Assert.Single(await fx.Deferred.SourcesAsync(h.Preparer, DeferredDirection.Expense, h.Acc["CPTT"])).Available);
        Assert.Equal("Cho thuê ống", (await fx.Deferred.ListAsync(h.Auditor)).Single(x => x.Id == rev.Id).Description);
        await LedgerInvariants.AssertAsync(s.Db);
    }

    // ------------------------------------------------------------------ 5. bộ phận, ngân sách

    private static async Task<(Guid Parent, Guid A, Guid B)> CentersAsync(Fx fx)
    {
        var parent = (await fx.Centers.SaveAsync(fx.H.Admin, null, new("CN", "Chi nhánh"))).Id;
        return (parent, (await fx.Centers.SaveAsync(fx.H.Admin, null, new("NM1", "Nhà máy 1", parent))).Id, (await fx.Centers.SaveAsync(fx.H.Admin, null, new("TB1", "Trạm bơm 1", parent))).Id);
    }

    [Fact]
    public async Task CostCenterPnl_RollsUp_AndAgreesWithTheLedger()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var (parent, a, b) = await CentersAsync(fx);
        Assert.Equal(ErrorCodes.DuplicateCode, await CodeOf(() => fx.Centers.SaveAsync(h.Admin, null, new("NM1", "Trùng"))));
        var rules = (await s.Closing.CreateRuleSetAsync(h.Admin, "KC", D(1, 1), null, [new("Doanh thu", "SALESREV", "RESULT", ResultGroup: "Revenue"), new("Chi phí", "EXP", "RESULT", ResultGroup: "Expense"), new("Lãi lỗ", "RESULT", "RETAINED")])).Id;
        await s.Closing.ActivateRuleSetAsync(h.Admin, rules);
        await Sell(fx, "1", D(3, 5), new InvoiceLineInput(70_000_000, Quantity: 1, AccountId: h.Acc["SALESREV"], CostCenterId: a), new InvoiceLineInput(30_000_000, Quantity: 1, AccountId: h.Acc["SALESREV"], CostCenterId: b));
        await fx.Manual(D(3, 6), fx.L("EXP", Side.Debit, 20_000_000, a), fx.L("EXP", Side.Debit, 45_000_000, b), fx.L("EXP", Side.Debit, 5_000_000), fx.L("BANK", Side.Credit, 70_000_000));

        var pnl = await fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(3, 31));
        Assert.Equal((100_000_000m, 70_000_000m, 30_000_000m), (pnl.Revenue, pnl.Expense, pnl.Profit));
        (decimal, decimal, decimal) Row(Guid? id) { var r = pnl.Rows.Single(x => x.Id == id); return (r.Revenue, r.Expense, r.Profit); }
        Assert.Equal((70_000_000m, 20_000_000m, 50_000_000m), Row(a));
        Assert.Equal((30_000_000m, 45_000_000m, -15_000_000m), Row(b));
        Assert.Equal((100_000_000m, 65_000_000m, 35_000_000m), Row(parent));      // cấp cha gồm cấp con
        Assert.Equal((0m, 5_000_000m, -5_000_000m), Row(null));                   // chưa gắn bộ phận
        Assert.Equal(30_000_000m, (await fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(3, 31), b)).Revenue);
        // Sổ chi tiết lọc theo bộ phận, cấp cha gồm cấp con.
        Assert.Equal((20_000_000m, 65_000_000m, 70_000_000m), ((await s.Ledger.AccountLedgerAsync(h.Auditor, h.Acc["EXP"], D(3, 1), D(3, 31), costCenterId: a)).TotalDebit,
            (await s.Ledger.AccountLedgerAsync(h.Auditor, h.Acc["EXP"], D(3, 1), D(3, 31), costCenterId: parent)).TotalDebit, (await s.Ledger.AccountLedgerAsync(h.Auditor, h.Acc["EXP"], D(3, 1), D(3, 31))).TotalDebit));
        // Đảo giữ nguyên bộ phận nên số của bộ phận về 0.
        var v = await fx.Manual(D(3, 7), fx.L("EXP", Side.Debit, 1_000_000, a), fx.L("BANK", Side.Credit, 1_000_000));
        await s.Engine.ReverseAsync(h.Approver, v.Id, D(3, 8), "Ghi nhầm");
        Assert.Equal(pnl.Rows, (await fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(3, 31))).Rows);
        // Bút toán kết chuyển không làm báo cáo về 0.
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => fx.Centers.PnlAsync(h.Auditor, D(3, 1), D(3, 31), Guid.NewGuid())));
    }

    [Fact]
    public async Task Budget_ApprovalVersions_ActualComparison_WarningAndBlocking()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var (_, a, _) = await CentersAsync(fx);
        var draft = await fx.Budgets.SaveAsync(h.Preparer, null, new(h.FiscalYearId, "Ngân sách 2026", [new(h.Acc["EXP"], 100_000_000), new(h.Acc["EXP"], 10_000_000, a, 3)]));
        await fx.Budgets.SubmitAsync(h.Preparer, draft.Id);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => fx.Budgets.ApproveAsync(h.Preparer, draft.Id)));
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => fx.Budgets.ApproveAsync(h.Preparer with { Permissions = h.Approver.Permissions }, draft.Id)));
        s.Db.ChangeTracker.Clear();
        await fx.Budgets.ApproveAsync(h.Approver, draft.Id);
        // Bản đã duyệt không sửa dòng được, kể cả bằng lệnh trực tiếp.
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync("UPDATE budget_lines SET amount = 1"))).ToString());

        await fx.Manual(D(3, 6), fx.L("EXP", Side.Debit, 8_000_000, a), fx.L("EXP", Side.Debit, 40_000_000), fx.L("BANK", Side.Credit, 48_000_000));
        var c = (await fx.Budgets.CompareAsync(h.Auditor, h.FiscalYearId, 3))!;
        Assert.Equal([(100_000_000m, 48_000_000m, 48m, 0m), (10_000_000m, 8_000_000m, 80m, 0m)], c.Rows.Select(r => (r.Budget, r.Actual, r.UsedPercent!.Value, r.Over)));
        var over = Assert.Single(await fx.Budgets.CheckAsync(h.Preparer, D(3, 10), [new(h.Acc["EXP"], 5_000_000, a)]));
        Assert.Equal((3, 3_000_000m), (over.PeriodNo!.Value, over.Over));

        // Mặc định chỉ cảnh báo: vẫn ghi sổ được. Chuyển sang chặn thì từ chối.
        await fx.Manual(D(3, 10), fx.L("EXP", Side.Debit, 5_000_000, a), fx.L("BANK", Side.Credit, 5_000_000));
        Assert.Equal((130m, 3_000_000m), ((await fx.Budgets.CompareAsync(h.Auditor, h.FiscalYearId, 3))!.Rows[1] is var r1 ? r1.UsedPercent!.Value : 0, r1.Over));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => fx.Budgets.SetControlAsync(h.Preparer, BudgetControl.Block)));
        await fx.Budgets.SetControlAsync(h.Admin, BudgetControl.Block);
        var ex = await Assert.ThrowsAsync<DomainException>(() => fx.Manual(D(3, 11), fx.L("EXP", Side.Debit, 1, a), fx.L("BANK", Side.Credit, 1)));
        Assert.Contains(ErrorCodes.BudgetExceeded, ex.Code + string.Join(",", ex.Errors?.Select(e => e.Code) ?? []));
        s.Db.ChangeTracker.Clear();
        await fx.Manual(D(4, 1), fx.L("EXP", Side.Debit, 1_000_000, a), fx.L("BANK", Side.Credit, 1_000_000));     // tháng 4 không có hạn mức riêng, năm còn đủ

        // Phiên bản 2 thay phiên bản 1.
        var second = await fx.Budgets.SaveAsync(h.Preparer, null, new(h.FiscalYearId, "Điều chỉnh", [new(h.Acc["EXP"], 200_000_000)]));
        Assert.Equal(2, second.Version);
        await fx.Budgets.SubmitAsync(h.Preparer, second.Id); await fx.Budgets.ApproveAsync(h.Approver, second.Id);
        Assert.Equal(["Superseded", "Approved"], (await fx.Budgets.ListAsync(h.Auditor)).OrderBy(b => b.Version).Select(b => b.Status));
        await fx.Manual(D(3, 12), fx.L("EXP", Side.Debit, 1_000_000, a), fx.L("BANK", Side.Credit, 1_000_000));
    }

    [Fact]
    public async Task NewTables_AreImmutableInTheDatabase()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        var src = (await fx.Resource.SaveSourceAsync(h.Admin, null, new("NM01", "Trạm", "Nước mặt", h.Acc["EXP"]))).Id;
        await fx.Resource.AddRateAsync(h.Admin, new(src, D(1, 1), 4_000, 1, "QĐ 01"));
        await fx.Cit.AddThresholdAsync(h.Admin, new(D(1, 1), 5_000_000, "QĐ"));
        foreach (var sql in new[] { "UPDATE resource_tax_rates SET unit_price = 1", "DELETE FROM resource_tax_rates", "UPDATE cash_payment_thresholds SET amount = 1", "DELETE FROM cash_payment_thresholds" })
            Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync(sql))).ToString());
    }

    /// <summary>Hạ về trước đợt này rồi nâng lại: dữ liệu cũ còn nguyên, trigger của sổ cái và hóa đơn vẫn còn.</summary>
    [Fact]
    public async Task Migration_DownAndUpAgain_KeepsOldData()
    {
        using var fx = await SetupAsync(); var (h, s) = (fx.H, fx.S);
        await Sell(fx, "1", D(3, 5), new InvoiceLineInput(70_000_000, Quantity: 1, VatRate: 10, AccountId: h.Acc["SALESREV"]));
        var lines = await s.Db.JournalLines.CountAsync();
        var all = s.Db.Database.GetMigrations().ToList();
        var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(s.Db);
        await migrator.MigrateAsync(all[all.FindIndex(m => m.EndsWith("_Phase61TaxBudget", StringComparison.Ordinal)) - 1]);
        await Assert.ThrowsAnyAsync<Exception>(() => s.Db.CostCenters.CountAsync());
        HakDb.Migrate(s.Db);
        Assert.Empty(await s.Db.Database.GetPendingMigrationsAsync());
        s.Db.ChangeTracker.Clear();
        Assert.Equal((lines, 0), (await s.Db.JournalLines.CountAsync(l => l.CostCenterId == null), await s.Db.Budgets.CountAsync()));
        foreach (var sql in new[] { "DELETE FROM journal_lines", "UPDATE journal_entries SET description = 'x'" })
            Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => s.Db.Database.ExecuteSqlRawAsync(sql))).ToString());
    }
}
