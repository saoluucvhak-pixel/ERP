using System.Text.Json.Nodes;
using Hak.Application.Accounting;
using Hak.Application.Exchange;
using Hak.Application.Reports;
using Hak.Application.Security;
using Hak.Application.Tax;
using Hak.Application.Trade;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Security;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;

namespace Hak.Integration.Tests;

/// <summary>TH03 – TH05, 14.2 và CK05 – CK07: hồ sơ thuế GTGT, TNDN, TNCN và sổ nghĩa vụ. Mọi mã tài khoản, số tiền, số tham chiếu là số thử.</summary>
public sealed partial class TaxDossierTests
{
    private const string Old = "01/GTGT@TT80", New = "01/GTGT@TT89", Pit80 = "05/KK-TNCN@TT80", Cit80 = "03/TNDN@TT80";
    private static async Task<string> CodeOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Code;
    private static async Task<string> MessageOf(Func<Task> act) => (await Assert.ThrowsAsync<DomainException>(act)).Message;
    private static DateOnly D(int m, int d) => new(2026, m, d);
    private static DateTimeOffset At(int m, int d) => new(2026, m, d, 3, 0, 0, TimeSpan.Zero);

    private sealed class Kit(TestHost h, Scope s) : IDisposable
    {
        public TestHost H => h;
        public Scope S => s;
        public InvoiceService Inv { get; } = new(s.Db, s.Engine, s.Stock, s.Audit, h.Clock);
        public TaxObligationService Obl { get; } = new(s.Db, s.Audit, h.Clock);
        public PitService Pit { get; } = new(s.Db, s.Audit, h.Clock);
        public CitService Cit => new(s.Db, s.Audit, h.Clock, s.Reports, Obl);
        public TaxAppendixService Apx => new(s.Db, h.Clock, Tax, Pit, Cit);
        public TaxDossierService Tax => new(s.Db, s.Audit, h.Clock, new VatService(s.Db, s.Audit, h.Clock), Pit, Cit);
        /// <summary>Người có đúng những quyền đã nêu ở công ty hiện tại.</summary>
        public SessionContext With(Guid user, params string[] permissions) => new(user, h.CompanyId, permissions.ToHashSet());
        public SessionContext Maker => With(h.PreparerId, Permissions.ReportView, Permissions.TaxPrepare, Permissions.SensitiveView);
        public SessionContext Reviewer => With(h.AuditorId, Permissions.ReportView, Permissions.TaxReview);
        public SessionContext Boss => With(h.ApproverId, Permissions.ReportView, Permissions.TaxApprove);
        public SessionContext Clerk => With(h.AuditorId, Permissions.ReportView, Permissions.TaxResult);

        public async Task Book(InvoiceKind kind, string no, decimal amount, decimal? rate, DateOnly date)
        {
            var inv = await Inv.CreateAsync(h.Preparer, new InvoiceInput(kind, h.Partner[kind == InvoiceKind.Sales ? "KH01" : "NCC01"], "1C26TAA", no, date, date, "Dịch vụ",
                [new InvoiceLineInput(amount, Quantity: 1, AccountId: h.Acc[kind == InvoiceKind.Sales ? "REV" : "EXP"], VatRate: rate)]));
            await Inv.PostAsync(h.Approver, inv.Id);
        }

        public async Task<TaxDossierView> Approved(TaxDossierView d)
        {
            d = await Tax.ReviewAsync(Reviewer, d.Head.Id, d.Head.RowVersion);
            return await Tax.ApproveAsync(Boss, d.Head.Id, d.Head.RowVersion);
        }

        public async Task<TaxDossierView> Accepted(TaxDossierView d, DateTimeOffset at)
        {
            d = await Approved(d);
            d = await Tax.SubmitAsync(Clerk, d.Head.Id, d.Head.RowVersion, "THU-0001", at, null);
            d = await Tax.ReceiveAsync(Clerk, d.Head.Id, d.Head.RowVersion, "TN-0001", at.AddHours(1), null);
            return await Tax.DecideAsync(Clerk, d.Head.Id, d.Head.RowVersion, true, at.AddHours(2), "CN-0001");
        }

        /// <summary>Chi tiền ghi Nợ một tài khoản thuế, đã ghi sổ; trả dòng Nợ.</summary>
        public async Task<(Guid Line, Guid Voucher)> PaySlip(string account, decimal amount, DateOnly day, Guid? partner = null)
        {
            var v = await h.PostedAsync(s, new VoucherInput(VoucherTypes.General, day, day, "Nộp thuế", [new(h.Acc[account], Side.Debit, amount, partner), new(h.Acc["BANK"], Side.Credit, amount)]));
            var line = await (from l in s.Db.JournalLines join e in s.Db.JournalEntries on l.JournalEntryId equals e.Id where e.VoucherId == v.Id && l.Side == Side.Debit select l.Id).SingleAsync();
            return (line, v.Id);
        }

        public void Dispose() { s.Dispose(); h.Dispose(); }
    }

    private static decimal? Amount(TaxDossierView d, string code) => d.Lines.Single(l => l.Code == code).Amount;

    private static async Task<Kit> SetupAsync()
    {
        var h = await TestHost.CreateAsync();
        h.Clock.UtcNow = new(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc);
        var s = h.NewScope();
        foreach (var (code, name) in new[] { ("VATIN", "Thuế GTGT đầu vào"), ("VATOUT", "Thuế GTGT đầu ra"), ("GRNI", "Hàng về chưa có HĐ"), ("CITPAY", "Thuế TNDN phải nộp"), ("PIT_PAY", "Thuế TNCN phải nộp") })
            h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, name + " (thử)")).Id;
        foreach (var (role, code) in new[] { ("AR_TRADE", "AR"), ("AP_TRADE", "AP"), ("VAT_INPUT", "VATIN"), ("VAT_OUTPUT", "VATOUT"), ("SALES_REVENUE", "REV"), ("GRNI", "GRNI"), ("CIT_PAYABLE", "CITPAY"), ("PAYROLL_PIT_PAYABLE", "PIT_PAY") })
            await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        return new Kit(h, s);
    }

    [Fact]
    public async Task Catalogue_EveryFormIsWellFormed_ChosenByTaxPeriod_AndStartsUnverified()
    {
        Assert.Equal(8, TaxFormCatalog.Forms.Count);
        foreach (var f in TaxFormCatalog.Forms) TaxFormEvaluator.Validate(f);
        Assert.NotEmpty(TaxFormCatalog.Unsupported);
        Assert.Equal(("PIT-PARAM@2020", "PIT-PARAM@2026"), (TaxFormCatalog.PitFor(2025)!.Key, TaxFormCatalog.PitFor(2026)!.Key));
        using var k = await SetupAsync();
        async Task<string?> Pick(string code, DateOnly a, DateOnly b) => (await k.Tax.ChoicesAsync(k.Maker, code, a, b)).SingleOrDefault(c => c.IsDefault)?.Key;
        Assert.Equal(Old, await Pick("01/GTGT", D(6, 1), D(6, 30)));       // đồng hồ đang là 20/12: nộp muộn vẫn mẫu của kỳ
        Assert.Equal(New, await Pick("01/GTGT", D(7, 1), D(7, 31)));
        Assert.Equal(New, await Pick("01/GTGT", D(7, 1), D(9, 30)));
        Assert.Equal("03/TNDN@TT89", await Pick("03/TNDN", D(1, 1), D(12, 31)));   // ghi chú 3 của mẫu mới lấy ví dụ kỳ 2026
        Assert.Equal(["Quarter"], TaxFormCatalog.Get("05/KK-TNCN@TT89").PeriodKinds);   // mẫu mới chỉ có kỳ quý
        Assert.Equal("05/QTT-TNCN@TT89", await Pick("05/QTT-TNCN", D(1, 1), D(12, 31)));

        var forms = await k.Tax.FormsAsync(k.Maker);
        Assert.All(forms, f => Assert.False(f.Verified));
        var form = forms.Single(f => f.Key == Old);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Tax.VerifyFormAsync(k.Maker, Old, form.Hash, "TT80")));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => k.Tax.VerifyFormAsync(k.Boss, Old, "khác", "TT80")));
        await k.Tax.VerifyFormAsync(k.Boss, Old, form.Hash, "Bản gốc thử");
        Assert.True((await k.Tax.FormsAsync(k.Maker)).Single(f => f.Key == Old).Verified);
        Assert.False((await k.Tax.FormsAsync(k.Maker)).Single(f => f.Key == New).Verified);
    }

    [Fact]
    public async Task VatDossier_TakesBooks_BlocksBadEntries_AndKeepsOverrideEvidence()
    {
        using var k = await SetupAsync();
        await k.Book(InvoiceKind.Sales, "0000001", 20_000_000, 10, D(6, 5));
        await k.Book(InvoiceKind.Sales, "0000002", 1_000_000, 5, D(6, 6));
        await k.Book(InvoiceKind.Purchase, "0000003", 10_000_000, 10, D(6, 7));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Tax.CreateAsync(k.Clerk, new(Old, D(6, 1), D(6, 30)))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Tax.CreateAsync(k.Maker, new(New, D(6, 1), D(6, 30)))));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => k.Tax.CreateAsync(k.Maker, new(Old, D(7, 1), D(7, 31)))));
        var d = await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30)));
        Assert.Equal(TaxDossierService.DraftLabel, d.UseLabel);
        Assert.Equal((10_000_000m, 1_000_000m, 20_000_000m, 2_000_000m, 50_000m), (Amount(d, "23"), Amount(d, "24"), Amount(d, "32"), Amount(d, "33"), Amount(d, "31")));
        Assert.Contains(d.Blocking, b => b.StartsWith("[22]"));                    // chưa có kỳ trước: không tự lấy 0
        Assert.Contains("[22]", await MessageOf(() => k.Tax.ReviewAsync(k.Reviewer, d.Head.Id, d.Head.RowVersion)));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30)))));
        Assert.Contains("trùng thời gian", await MessageOf(() => k.Tax.CreateAsync(k.Maker, new(Old, D(4, 1), D(6, 30)))));

        Task<TaxDossierView> Save(params TaxLineEntry[] e) => k.Tax.SaveAsync(k.Maker, d.Head.Id, d.Head.RowVersion, e, null);
        Assert.Contains("không có chỉ tiêu", await MessageOf(() => Save(new TaxLineEntry("99", 1))));
        Assert.Contains("không nhập tay", await MessageOf(() => Save(new TaxLineEntry("40a", 1))));
        Assert.Contains("không được âm", await MessageOf(() => Save(new TaxLineEntry("22", -1, "x"))));
        Assert.Contains("số lẻ", await MessageOf(() => Save(new TaxLineEntry("22", 1.5m, "x"))));
        Assert.Contains("hai lần", await MessageOf(() => Save(new TaxLineEntry("23a", 1), new TaxLineEntry("[23A]", 2))));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => Save(new TaxLineEntry("25", 900_000))));
        d = await Save(new TaxLineEntry("22", 300_000, "Tờ khai tháng 5 đã nộp"), new TaxLineEntry("25", 900_000, "Hóa đơn không đủ điều kiện"));
        Assert.Empty(d.Blocking);
        Assert.Equal(2_050_000m - 900_000m - 300_000m, Amount(d, "40"));
        var line = d.Lines.Single(l => l.Code == "25");
        Assert.Equal((1_000_000m, -100_000m, "Kế toán tổng hợp"), (line.Computed!.Value, line.Difference!.Value, line.OverrideByName));
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => k.Tax.SaveAsync(k.Maker, d.Head.Id, d.Head.RowVersion - 1, [], null)));
        Assert.Equal(1_000_000m, Amount(d = await Save(new TaxLineEntry("25", null)), "25"));      // bỏ số nhập tay
        // Vượt [40a] thì chặn bước soát.
        d = await Save(new TaxLineEntry("40b", 9_000_000));
        Assert.Contains(d.Checks, c => c is { Passed: false, Blocking: true });
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Tax.ReviewAsync(k.Reviewer, d.Head.Id, d.Head.RowVersion)));
    }

    [Fact]
    public async Task Steps_AreSeparate_BooksMustNotMove_AndFiledDossierIsFrozenInTheDatabase()
    {
        using var k = await SetupAsync();
        await k.Book(InvoiceKind.Sales, "0000001", 10_000_000, 10, D(6, 5));
        var d = await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30)));
        d = await k.Tax.SaveAsync(k.Maker, d.Head.Id, d.Head.RowVersion, [new("22", 0, "Kỳ đầu dùng phần mềm")], null);
        var id = d.Head.Id;
        // Người lập có đủ mọi quyền vẫn không tự soát, tự duyệt.
        var all = k.With(k.H.PreparerId, Permissions.ReportView, Permissions.TaxPrepare, Permissions.TaxReview, Permissions.TaxApprove, Permissions.TaxResult);
        Assert.Equal(ErrorCodes.SodViolation, await CodeOf(() => k.Tax.ReviewAsync(all, id, d.Head.RowVersion)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Tax.ReviewAsync(k.Boss, id, d.Head.RowVersion)));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => k.Tax.ApproveAsync(k.Boss, id, d.Head.RowVersion)));
        d = await k.Tax.ReviewAsync(k.Reviewer, id, d.Head.RowVersion);
        await k.Book(InvoiceKind.Sales, "0000002", 5_000_000, 10, D(6, 20));                       // sổ đổi giữa soát và duyệt
        Assert.Equal(ErrorCodes.ConcurrencyConflict, await CodeOf(() => k.Tax.ApproveAsync(k.Boss, id, d.Head.RowVersion)));
        Assert.Contains(await k.Tax.BooksChangedAsync(k.Maker, id), c => c is { Code: "33", Before: 1_000_000m, After: 1_500_000m });
        d = await k.Tax.ReturnAsync(k.Reviewer, id, d.Head.RowVersion, "Tính lại");
        d = await k.Tax.SaveAsync(k.Maker, id, d.Head.RowVersion, [], null);
        Assert.Equal(1_500_000m, Amount(d, "40"));
        d = await k.Approved(d);
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Tax.SubmitAsync(k.Boss, id, d.Head.RowVersion, "X", At(7, 20), null)));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Tax.SubmitAsync(k.Clerk, id, d.Head.RowVersion, "X", new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), null)));
        d = await k.Tax.SubmitAsync(k.Clerk, id, d.Head.RowVersion, "THU-01", At(7, 20), null);
        Assert.Equal(ErrorCodes.LedgerImmutable, await CodeOf(() => k.Tax.SaveAsync(k.Maker, id, d.Head.RowVersion, [], null)));
        Assert.Equal(ErrorCodes.LedgerImmutable, await CodeOf(() => k.Tax.CancelAsync(k.Maker, id, d.Head.RowVersion, "x")));
        // Sửa thẳng trong CSDL cũng bị chặn.
        foreach (var sql in new[] { "UPDATE tax_dossier_lines SET amount = 0", "DELETE FROM tax_dossier_lines", "UPDATE tax_dossiers SET status = 1", "UPDATE tax_dossiers SET submission_reference = 'khac'", "DELETE FROM tax_dossiers", "DELETE FROM tax_dossier_events", "UPDATE tax_dossier_events SET note = 'x'" })
            Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => k.S.Db.Database.ExecuteSqlRawAsync(sql))).ToString());
        d = await k.Tax.ReceiveAsync(k.Clerk, id, d.Head.RowVersion, "TN-01", At(7, 21), null);
        d = await k.Tax.DecideAsync(k.Clerk, id, d.Head.RowVersion, true, At(7, 22), "CN-01");
        Assert.Equal(("Accepted", 1_500_000m), (d.Head.Status, Amount(d, "40")));
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => k.S.Db.Database.ExecuteSqlRawAsync("UPDATE tax_dossiers SET decision_note = 'x'"))).ToString());
        string[] steps = ["Created", "Saved", "Reviewed", "Returned", "Saved", "Reviewed", "Approved", "Submitted", "Received", "Accepted"];
        Assert.Equal(steps.Order(StringComparer.Ordinal), d.Events.Select(e => e.Action).Order(StringComparer.Ordinal));   // đồng hồ thử đứng yên nên không so thứ tự

        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Tax.ExportAsync(k.Maker, id)));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Tax.ExportAsync(k.With(k.H.AuditorId, Permissions.ReportView, Permissions.TaxExport), id)));   // còn cần data.export
        Assert.Contains((await k.Tax.ExportAsync(k.With(k.H.AuditorId, Permissions.ReportView, Permissions.TaxExport, Permissions.DataExport), id)).Events, e => e.Action == "Exported");
    }

    /// <summary>CK05: khai bổ sung kỳ cũ giữ mẫu cũ, không đè [22] của kỳ sau; TH05: từ chối thì lập lại lần 2.</summary>
    [Fact]
    public async Task Supplement_KeepsHistory_ComparesIndicators_AndCarryUsesOnlyAcceptedOriginal()
    {
        using var k = await SetupAsync();
        await k.Book(InvoiceKind.Purchase, "0000001", 30_000_000, 10, D(6, 5));
        await k.Book(InvoiceKind.Sales, "0000002", 10_000_000, 10, D(6, 6));
        var june = await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30)));
        june = await k.Tax.SaveAsync(k.Maker, june.Head.Id, june.Head.RowVersion, [new("22", 0, "Kỳ đầu")], null);
        Assert.Equal(2_000_000m, Amount(june, "43"));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30), TaxDossierKind.Supplementary, SupplementReason: "Sót hóa đơn"))));
        var july = await k.Tax.CreateAsync(k.Maker, new(New, D(7, 1), D(7, 31)));
        Assert.Null(Amount(july, "22"));                                                         // tháng 6 chưa được chấp nhận
        june = await k.Accepted(june, At(7, 20));
        july = await k.Tax.SaveAsync(k.Maker, july.Head.Id, july.Head.RowVersion, [], null);
        Assert.Equal(2_000_000m, Amount(july, "22"));

        await k.Book(InvoiceKind.Sales, "0000009", 5_000_000, 10, D(6, 25));
        Assert.Contains(await k.Tax.BooksChangedAsync(k.Maker, june.Head.Id), c => c.Code == "33");
        Assert.Contains("lý do khai bổ sung", await MessageOf(() => k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30), TaxDossierKind.Supplementary))));
        // Nộp bổ sung sau 01/07 vẫn dùng mẫu của kỳ tháng 6.
        var sup = await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30), TaxDossierKind.Supplementary, SupplementReason: "Sót hóa đơn bán"));
        Assert.Equal((1, june.Head.Id, 1_500_000m), (sup.Head.SupplementNo, sup.PreviousId!.Value, Amount(sup, "43")!.Value));
        var cmp = (await k.Tax.CompareAsync(k.Maker, sup.Head.Id))!;
        Assert.Contains(cmp.Changes, c => c is { Code: "33", Before: 1_000_000m, After: 1_500_000m, Difference: 500_000m });
        Assert.Equal((2_000_000m, 1_500_000m), (cmp.CarryBefore!.Value, cmp.CarryAfter!.Value));
        Assert.Contains(cmp.Effects, e => e.Contains("[37]"));
        Assert.Contains(cmp.Effects, e => e.Contains("vẫn đang có hiệu lực"));
        july = await k.Tax.SaveAsync(k.Maker, july.Head.Id, july.Head.RowVersion, [], null);
        Assert.Equal(2_000_000m, Amount(july, "22"));                                            // không bị số bổ sung đè
        sup = await k.Approved(sup);
        sup = await k.Tax.SubmitAsync(k.Clerk, sup.Head.Id, sup.Head.RowVersion, "THU-02", At(8, 20), null);
        sup = await k.Tax.DecideAsync(k.Clerk, sup.Head.Id, sup.Head.RowVersion, false, At(8, 21), "Sai phụ lục");
        var again = await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30), TaxDossierKind.Supplementary, SupplementReason: "Lập lại"));
        Assert.Equal((1, 2), (again.Head.SupplementNo, again.Head.Attempt));
        Assert.Equal("Rejected", (await k.Tax.GetAsync(k.Maker, sup.Head.Id)).Head.Status);
        Assert.Equal(2_000_000m, Amount(await k.Tax.GetAsync(k.Maker, june.Head.Id), "43"));
    }

    [Fact]
    public async Task XmlFile_IsComparedByNormalizedCode_AndNeverStored()
    {
        using var k = await SetupAsync();
        await k.S.Setup.UpdateCompanyProfileAsync(k.H.AdminId, k.H.CompanyId, "Công ty kiểm thử", "0101234567");
        await k.Book(InvoiceKind.Sales, "0000001", 10_000_000, 10, D(6, 5));
        var d = await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30)));
        string Xml(string mst, string extra = "") => $"<HSoThueDTu><HSoKhaiThue><maTKhai>01</maTKhai><mst>{mst}</mst><kyKKhai>06/2026</kyKKhai><CTieuTKhaiChinh><ct32>10000000</ct32><ct33>900000</ct33><ct88>5</ct88>{extra}</CTieuTKhaiChinh></HSoKhaiThue></HSoThueDTu>";
        var r = await k.Tax.CompareXmlAsync(k.Maker, d.Head.Id, Xml("0101234567", "<BKe><ct07>1</ct07><ct07>2</ct07></BKe>"));
        Assert.Contains(r.Differences, x => x is { Code: "33", Draft: 1_000_000m, File: 900_000m, Difference: -100_000m });
        Assert.DoesNotContain(r.Differences, x => x.Code == "32");
        Assert.Contains(r.Warnings, w => w.Contains("88")); Assert.Contains(r.Warnings, w => w.Contains("07"));
        Assert.Contains("khác mã số thuế", await MessageOf(() => k.Tax.CompareXmlAsync(k.Maker, d.Head.Id, Xml("0999999999"))));
        foreach (var bad in new[] { "", "khong phai xml", "<a/>", "<!DOCTYPE a [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><a><ct22>&x;</ct22></a>" })
            Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Tax.CompareXmlAsync(k.Maker, d.Head.Id, bad)));
        Assert.Single((await k.Tax.GetAsync(k.Maker, d.Head.Id)).Events, e => e.Action == "XmlCompared");
    }

    /// <summary>CK06: một giấy nộp nhiều khoản, không ghi hai lần, đảo chứng từ thì hết hiệu lực.</summary>
    [Fact]
    public async Task ObligationLedger_LinksPostedPaymentsOnce_WithoutNewEntries()
    {
        using var k = await SetupAsync();
        await k.H.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, D(1, 2), D(1, 2), "Góp vốn", [new(k.H.Acc["BANK"], Side.Debit, 100_000_000), new(k.H.Acc["EQUITY"], Side.Credit, 100_000_000)]));
        await k.Book(InvoiceKind.Sales, "0000001", 10_000_000, 10, D(6, 5));
        var d = await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30)));
        d = await k.Tax.SaveAsync(k.Maker, d.Head.Id, d.Head.RowVersion, [new("22", 0, "Kỳ đầu")], null);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => k.Obl.FromDossierAsync(k.Clerk, d.Head.Id, "Thuế cơ sở thử", null, D(7, 20))));
        d = await k.Accepted(d, At(7, 20));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Obl.FromDossierAsync(k.Maker, d.Head.Id, "Thuế cơ sở thử", null, D(7, 20))));
        var june = await k.Obl.FromDossierAsync(k.Clerk, d.Head.Id, "Thuế cơ sở thử", null, D(7, 20));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => k.Obl.FromDossierAsync(k.Clerk, d.Head.Id, "Thuế cơ sở thử", null, D(7, 20))));
        var late = await k.Obl.CreateAsync(k.Clerk, new("GTGT", "Thuế cơ sở thử", D(6, 1), D(6, 30), "CHAM-NOP", DueDate: D(8, 1)));
        await k.Obl.RecordAsync(k.Clerk, late, TaxObligationEntryKind.Adjustment, 50_000, D(7, 25), "TB-CN-01", null);

        var entries = await k.S.Db.JournalEntries.CountAsync();
        var (slip, voucher) = await k.PaySlip("VATOUT", 1_050_000, D(7, 28));
        entries++;
        var found = Assert.Single(await k.Obl.CandidatesAsync(k.Clerk, "GTGT", null, D(7, 1), D(7, 31)));
        Assert.Equal((slip, 1_050_000m), (found.JournalLineId, found.Available));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => k.Obl.PayAsync(k.Clerk, slip, [new(june, 1_000_000), new(late, 50_001)], null)));
        await k.Obl.PayAsync(k.Clerk, slip, [new(june, 1_000_000), new(late, 50_000)], "GNT-01");
        Assert.Empty(await k.Obl.CandidatesAsync(k.Clerk, "GTGT", null, D(7, 1), D(7, 31)));
        Assert.Equal(ErrorCodes.SettlementExceedsOpen, await CodeOf(() => k.Obl.PayAsync(k.Clerk, slip, [new(june, 1)], null)));
        Assert.Equal(entries, await k.S.Db.JournalEntries.CountAsync());                          // chỉ có chứng từ chi, không sinh bút toán
        var rows = await k.Obl.ListAsync(k.Clerk, D(7, 31));
        Assert.All(rows, r => Assert.Equal((0m, 0m, false), (r.Remaining, r.Overpaid, r.Overdue)));
        Assert.Equal(1_000_000m, (await k.Obl.ListAsync(k.Clerk, D(7, 27))).Single(r => r.Id == june).Remaining);   // trước ngày nộp
        Assert.Equal((0m, 50_000m), (await k.Obl.CompareLedgerAsync(k.Clerk, D(7, 31))).Where(c => c.TaxType == "GTGT").Select(c => (c.ObligationRemaining, -c.LedgerBalance!.Value)).Single());

        await k.S.Engine.ReverseAsync(k.H.Approver, voucher, D(8, 5), "Chi nhầm");
        rows = await k.Obl.ListAsync(k.Clerk, D(8, 31));
        Assert.Equal((1_000_000m, true), (rows.Single(r => r.Id == june).Remaining, rows.Single(r => r.Id == june).Overdue));
        Assert.Contains(rows.Single(r => r.Id == june).Entries, e => e is { Kind: "Payment", Counts: false });
        Assert.NotEqual("", await CodeOf(() => k.Obl.PayAsync(k.Clerk, slip, [new(june, 1)], null)));

        // Nộp thừa rồi bù trừ sang nghĩa vụ khác, ghi ngược cả cặp.
        var (slip2, _) = await k.PaySlip("VATOUT", 1_200_000, D(9, 1));
        await k.Obl.PayAsync(k.Clerk, slip2, [new(june, 1_200_000)], null);
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Obl.OffsetAsync(k.Clerk, june, late, 60_000, D(9, 2), "BT-01")));
        await k.Obl.OffsetAsync(k.Clerk, june, late, 50_000, D(9, 2), "BT-01");
        rows = await k.Obl.ListAsync(k.Clerk, D(9, 30));
        Assert.Equal((150_000m, 0m), (rows.Single(r => r.Id == june).Overpaid, rows.Single(r => r.Id == late).Remaining));
        var offset = rows.Single(r => r.Id == late).Entries.Single(e => e.Kind == "Offset").Id;
        await k.Obl.ReverseAsync(k.Clerk, offset, "Sai văn bản");
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => k.Obl.ReverseAsync(k.Clerk, offset, "lần hai")));
        rows = await k.Obl.ListAsync(k.Clerk, D(9, 30));
        Assert.Equal((200_000m, 50_000m), (rows.Single(r => r.Id == june).Overpaid, rows.Single(r => r.Id == late).Remaining));
        Assert.Contains("LEDGER_IMMUTABLE", (await Assert.ThrowsAnyAsync<Exception>(() => k.S.Db.Database.ExecuteSqlRawAsync("UPDATE tax_obligation_entries SET amount = 1"))).ToString());
    }

    [Fact]
    public async Task ObligationSupplement_BooksOnlyTheDifference()
    {
        using var k = await SetupAsync();
        await k.Book(InvoiceKind.Sales, "0000001", 10_000_000, 10, D(6, 5));
        var d = await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30)));
        d = await k.Accepted(await k.Tax.SaveAsync(k.Maker, d.Head.Id, d.Head.RowVersion, [new("22", 0, "Kỳ đầu")], null), At(7, 20));
        await k.Book(InvoiceKind.Sales, "0000002", 3_000_000, 10, D(6, 15));
        var sup = await k.Accepted(await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30), TaxDossierKind.Supplementary, SupplementReason: "Sót")), At(8, 20));
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => k.Obl.FromDossierAsync(k.Clerk, sup.Head.Id, "CQT thử", null, null)));
        var o = await k.Obl.FromDossierAsync(k.Clerk, d.Head.Id, "CQT thử", null, D(7, 20));
        Assert.Equal(o, await k.Obl.FromDossierAsync(k.Clerk, sup.Head.Id, "CQT thử", null, null));
        var row = Assert.Single(await k.Obl.ListAsync(k.Clerk, D(12, 31)));
        Assert.Equal((1_000_000m, 300_000m, 1_300_000m), (row.Principal, row.Adjustment, row.Remaining));
    }

    /// <summary>CK07 phần TNDN: điều chỉnh có căn cứ, lỗ từng năm có hạn, tạm nộp 80%; không có tờ khai quý.</summary>
    [Fact]
    public async Task CitWorksheet_FeedsTheAnnualReturn_WithLossLimitsAndProvisionalCheck()
    {
        using var k = await SetupAsync();
        var h = k.H;
        await h.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, D(3, 1), D(3, 1), "Doanh thu", [new(h.Acc["BANK"], Side.Debit, 100_000_000), new(h.Acc["REV"], Side.Credit, 100_000_000)]));
        await h.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, D(4, 1), D(4, 1), "Chi phí", [new(h.Acc["EXP"], Side.Debit, 40_000_000), new(h.Acc["BANK"], Side.Credit, 40_000_000)]));
        var blank = await k.Cit.WorksheetAsync(k.Maker, 2026);                // chưa có mẫu B02: để trống, không tính như lợi nhuận bằng 0
        Assert.Equal((null, null), (blank.AccountingProfit, blank.IncomeBeforeLoss));
        await k.S.Reports.SaveDraftAsync(h.Preparer, new ReportDefinitionInput("B02-DN", "KQKD thử", "T", null, [new("50", "Lợi nhuận trước thuế", "PS_C(REV) - PS_D(EXP)")]));
        Assert.Equal(60_000_000m, (await k.Cit.WorksheetAsync(k.Maker, 2026)).AccountingProfit);

        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Cit.AddAdjustmentAsync(k.Maker, new(2026, "B13", 1, "x", "y"))));
        Assert.NotEqual("", await CodeOf(() => k.Cit.AddAdjustmentAsync(k.Maker, new(2026, "B4", 5_000_000, "Chi không chứng từ", " "))));
        Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => k.Cit.AddAdjustmentAsync(k.Clerk, new(2026, "B4", 5_000_000, "a", "b"))));
        await k.Cit.AddAdjustmentAsync(k.Maker, new(2026, "B4", 5_000_000, "Chi không chứng từ", "Căn cứ thử"));
        var expired = await k.Cit.AddLossAsync(k.Maker, new(2020, 9_000_000, "QT 2020"));
        var loss = await k.Cit.AddLossAsync(k.Maker, new(2023, 25_000_000, "QT 2023"));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => k.Cit.AddLossAsync(k.Maker, new(2023, 1, "x"))));
        var w = await k.Cit.WorksheetAsync(k.Maker, 2026);
        Assert.Equal<(decimal?, decimal?, decimal?)>((65_000_000m, 0m, 25_000_000m), (w.IncomeBeforeLoss, w.Losses[0].Suggested, w.Losses[1].Suggested));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Cit.UseLossAsync(k.Maker, new(expired, 2026, 1))));
        Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => k.Cit.UseLossAsync(k.Maker, new(loss, 2026, 25_000_001))));
        var part = await k.Cit.UseLossAsync(k.Maker, new(loss, 2026, 5_000_000));
        Assert.Contains("Còn 20.000.000 đồng", (await k.Cit.SourcesAsync(k.Maker, 2026))["CIT.LOSS"].Note);   // chuyển thiếu thì nhắc, không chặn
        await k.Cit.VoidAsync(k.Maker, "use", part, "Nhập thiếu");
        var use = await k.Cit.UseLossAsync(k.Maker, new(loss, 2026, 25_000_000));
        Assert.DoesNotContain("Còn", (await k.Cit.SourcesAsync(k.Maker, 2026))["CIT.LOSS"].Note);
        Assert.Equal(ErrorCodes.InvalidStateTransition, await CodeOf(() => k.Cit.VoidAsync(k.Maker, "loss", loss, "x")));

        Assert.Contains("loại kỳ", await MessageOf(() => k.Tax.CreateAsync(k.Maker, new(Cit80, D(1, 1), D(3, 31)))));
        Assert.Equal(ErrorCodes.ReasonRequired, await CodeOf(() => k.Tax.CreateAsync(k.Maker, new(Cit80, D(1, 1), D(12, 31)))));
        var q = await k.Obl.CreateAsync(k.Clerk, new("TNDN", "CQT thử", D(1, 1), D(3, 31), "TAM-NOP"));
        var (slip, _) = await k.PaySlip("CITPAY", 2_000_000, D(4, 28));
        await k.Obl.PayAsync(k.Clerk, slip, [new(q, 2_000_000)], null);
        var d = await k.Tax.CreateAsync(k.Maker, new(Cit80, D(1, 1), D(12, 31), FormReason: "Mẫu điện tử đang dùng"));
        Assert.Empty(d.Blocking);
        Assert.Equal((60_000_000m, 65_000_000m, 25_000_000m, 40_000_000m, 8_000_000m, 2_000_000m, 6_000_000m),
            (Amount(d, "A1"), Amount(d, "B13"), Amount(d, "C3a"), Amount(d, "C7"), Amount(d, "E"), Amount(d, "G2"), Amount(d, "I")));
        w = await k.Cit.WorksheetAsync(k.Maker, 2026);
        Assert.Equal((6_400_000m, 4_400_000m), (w.Provisional.Required!.Value, w.Provisional.Shortfall!.Value));
        await k.Cit.VoidAsync(k.Maker, "use", use, "Nhập nhầm");
        Assert.Equal(25_000_000m, (await k.Cit.WorksheetAsync(k.Maker, 2026)).Losses[1].Remaining);
    }

    private static async Task<Guid> PayrollAsync(Kit k)
    {
        var (h, s) = (k.H, k.S);
        foreach (var code in new[] { "SAL_GEN", "SI_PAY" }) h.Acc[code] = (await s.Setup.CreateAccountAsync(h.Admin, code, code + " (thử)")).Id;
        h.Acc["SAL_PAY"] = (await s.Setup.CreateAccountAsync(h.Admin, "SAL_PAY", "Phải trả NLĐ (thử)", requiresPartner: true, display: BalanceDisplay.GrossByPartner, openItemNature: OpenItemNature.Payable)).Id;
        foreach (var (role, code) in new[] { ("PAYROLL_EXPENSE_GENERAL", "SAL_GEN"), ("PAYROLL_PAYABLE", "SAL_PAY"), ("PAYROLL_SI_PAYABLE", "SI_PAY"), ("PAYROLL_HI_PAYABLE", "SI_PAY"), ("PAYROLL_UI_PAYABLE", "SI_PAY"), ("PAYROLL_UNION_PAYABLE", "SI_PAY") })
            await s.Rules.SetRoleMappingAsync(h.Admin, role, code);
        foreach (var c in new[] { "NV01", "NV02" }) h.Partner[c] = (await s.Setup.CreatePartnerAsync(h.Admin, c, "Nhân viên " + c[^1], PartnerRoles.Employee)).Id;
        JsonObject Emp(string code, string gross, string si, string pit, string net) => new()
        {
            ["employee_code"] = code, ["expense_group"] = "ADMIN", ["gross"] = gross, ["net"] = net,
            ["deductions"] = new JsonObject { ["social_insurance"] = si, ["health_insurance"] = "0", ["unemployment_insurance"] = "0", ["personal_income_tax"] = pit },
            ["employer"] = new JsonObject { ["social_insurance"] = "0", ["health_insurance"] = "0", ["unemployment_insurance"] = "0", ["union_fee"] = "0" },
        };
        var p = new JsonObject
        {
            ["schema_version"] = "1.0", ["package_id"] = "PKG-TAX-0001", ["event_id"] = "evt-tax", ["source_system"] = TestHost.ExchangeSource, ["company_code"] = "TEST01", ["created_at"] = "2026-04-01T09:00:00+07:00",
            ["document_type"] = "payroll", ["source_id"] = "BL-2026-03", ["source_version"] = "1",
            ["payload"] = new JsonObject { ["period_from"] = "2026-03-01", ["period_to"] = "2026-03-31", ["posting_date"] = "2026-03-31", ["description"] = "Bảng lương tháng 3",
                ["employees"] = new JsonArray(Emp("NV01", "30000000", "3000000", "1000000", "26000000"), Emp("NV02", "10000000", "1000000", "0", "9000000")) },
        };
        PackageCrypto.Seal(p, TestHost.ExchangeKeyId, h.ExchangeSecret);
        var r = await s.Payroll.ProcessAsync(h.Preparer, p.ToJsonString(), commit: true);
        await s.Engine.SubmitAsync(h.Preparer, r.VoucherId!.Value); await s.Engine.ApproveAsync(h.Approver, r.VoucherId.Value); await s.Engine.PostAsync(h.Approver, r.VoucherId.Value);
        return r.VoucherId.Value;
    }

    /// <summary>CK07 phần TNCN: theo tiền thực trả; trả hai đợt không khấu trừ hai lần; chưa trả thì chưa vào kỳ.</summary>
    [Fact]
    public async Task Pit_FollowsActualPayments_AndHidesPeopleFromReportViewers()
    {
        using var k = await SetupAsync();
        var h = k.H;
        await h.PostedAsync(k.S, new VoucherInput(VoucherTypes.General, D(1, 2), D(1, 2), "Góp vốn", [new(h.Acc["BANK"], Side.Debit, 100_000_000), new(h.Acc["EQUITY"], Side.Credit, 100_000_000)]));
        await PayrollAsync(k);
        var viewer = k.With(h.AuditorId, Permissions.ReportView);
        Assert.Empty((await k.Pit.PeriodAsync(k.Maker, D(3, 1), D(3, 31))).People);              // đã ghi sổ nhưng chưa trả
        async Task Pay(string who, decimal amount, DateOnly day)
        {
            var (line, _) = await k.PaySlip("SAL_PAY", amount, day, h.Partner[who]);
            var open = await k.S.Db.JournalLines.Where(l => l.AccountId == h.Acc["SAL_PAY"] && l.Side == Side.Credit && l.PartnerId == h.Partner[who]).Select(l => l.Id).SingleAsync();
            await k.S.Settlement.AllocateAsync(h.Approver, line, open, amount, day);
        }
        await Pay("NV01", 13_000_000, D(4, 5));
        await Pay("NV01", 13_000_000, D(5, 5));
        var april = Assert.Single((await k.Pit.PeriodAsync(k.Maker, D(4, 1), D(4, 30))).People);
        Assert.Equal((15_000_000m, 1_500_000m, 500_000m, null), (april.Income, april.Insurance, april.TaxWithheld, april.Resident));
        var q2 = (await k.Pit.PeriodAsync(k.Maker, D(4, 1), D(6, 30))).People;
        Assert.Equal((30_000_000m, 1_000_000m), (Assert.Single(q2).Income, q2[0].TaxWithheld));      // NV02 chưa trả nên không có mặt
        Assert.Equal(0m, (await k.Pit.PeriodAsync(k.Maker, D(6, 1), D(6, 30))).People.Sum(p => p.TaxWithheld));

        var d = await k.Tax.CreateAsync(k.Maker, new(Pit80, D(4, 1), D(6, 30)));
        Assert.Contains(d.Blocking, b => b.StartsWith("[22]"));                                     // chưa có hồ sơ cư trú
        await k.Pit.AddProfileAsync(k.Maker, new(h.Partner["NV01"], D(1, 1), null, true, true, true));
        var child = await k.Pit.AddDependantAsync(k.Maker, new(h.Partner["NV01"], "Người phụ thuộc thử", "Con", D(1, 1), null, "8000000001"));
        Assert.Equal(ErrorCodes.DuplicateSource, await CodeOf(() => k.Pit.AddDependantAsync(k.Maker, new(h.Partner["NV02"], "Tên khác", "Cháu", D(5, 1), null, "8000000001"))));
        d = await k.Tax.SaveAsync(k.Maker, d.Head.Id, d.Head.RowVersion, [], null);
        Assert.Empty(d.Blocking);
        Assert.Equal((1m, 30_000_000m, 30_000_000m, 1_000_000m), (Amount(d, "16"), Amount(d, "21"), Amount(d, "27"), Amount(d, "29")));

        // Người chỉ có report.view xem được số tổng, không xem được từng người; hồ sơ và nhật ký không mang tên ai.
        foreach (var act in new Func<Task>[] { () => k.Pit.PeriodAsync(viewer, D(4, 1), D(6, 30)), () => k.Pit.YearAsync(viewer, 2026), () => k.Pit.RecordsAsync(viewer) }) Assert.Equal(ErrorCodes.Forbidden, await CodeOf(act));
        var shown = System.Text.Json.JsonSerializer.Serialize(await k.Tax.GetAsync(viewer, d.Head.Id));
        Assert.DoesNotContain("NV01", shown); Assert.DoesNotContain("Nhân viên", shown);
        Assert.DoesNotContain(await k.S.Db.AuditLogs.Where(a => a.Action.StartsWith("tax.pit")).ToListAsync(), a => System.Text.Json.JsonSerializer.Serialize(a).Contains("phụ thuộc thử"));

        var year = await k.Pit.YearAsync(k.Maker, 2026);
        var row = Assert.Single(year.People);
        var p = TaxFormCatalog.PitFor(2026)!;
        Assert.Equal((12, 12, 12 * (p.SelfDeduction + p.DependantDeduction), 0m, -1_000_000m), (row.SelfMonths, row.DependantMonths, row.Deduction, row.TaxDue, row.Difference));
        await k.Pit.EndAsync(k.Maker, "dependant", child, D(6, 15), null);
        Assert.Equal(6, (await k.Pit.YearAsync(k.Maker, 2026)).People[0].DependantMonths);
    }

    /// <summary>Biên lai của hồ sơ thuế: nhận PDF, cần quyền phân hệ thuế; phiếu bảo trì vẫn chỉ nhận ảnh.</summary>
    [Fact]
    public async Task Receipts_AcceptPdfOnlyForTaxDossiers_WithTaxPermissions()
    {
        using var k = await SetupAsync();
        var dir = Path.Combine(TestHost.Root, "tax-files-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = new Hak.Application.Attachments.AttachmentService(k.S.Db, new(dir), k.S.Audit, k.H.Clock);
            var d = await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30)));
            var pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.7 thu");
            Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => files.AddAsync(k.With(k.H.AuditorId, Permissions.ReportView, Permissions.AssetManage), "tax_dossier", d.Head.Id, "tb.pdf", pdf, "TB", null)));
            Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => files.AddAsync(k.Clerk, "tax_dossier", d.Head.Id, "a.exe", [77, 90, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10], null, null)));
            Assert.Equal(ErrorCodes.ValidationFailed, await CodeOf(() => files.AddAsync(k.With(k.H.AuditorId, Permissions.AssetManage), "asset_repair", Guid.NewGuid(), "tb.pdf", pdf, null, null)));
            var a = await files.AddAsync(k.Clerk, "tax_dossier", d.Head.Id, "tb.pdf", pdf, "Thông báo tiếp nhận", null);
            Assert.Equal("application/pdf", (await files.ReadAsync(k.Clerk, a.Id)).Item1.ContentType);
            Assert.Equal(ErrorCodes.Forbidden, await CodeOf(() => files.ReadAsync(k.With(k.H.AuditorId, Permissions.AssetManage), a.Id)));
            Assert.Single(await files.ListAsync(k.With(k.H.AuditorId, Permissions.ReportView), "tax_dossier", d.Head.Id));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task TwoCompanies_NeverShareDossiersOrObligations_AndOldRolesKeepTheirPermissions()
    {
        using var k = await SetupAsync();
        var d = await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30)));
        var o = await k.Obl.CreateAsync(k.Clerk, new("GTGT", "CQT thử", D(6, 1), D(6, 30)));
        await k.H.UseNewCompanyAsync("TEST02");
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => k.Tax.GetAsync(k.Maker, d.Head.Id)));
        Assert.Equal(ErrorCodes.NotFound, await CodeOf(() => k.Obl.RecordAsync(k.Clerk, o, TaxObligationEntryKind.Declared, 1, D(7, 1), "x", null)));
        Assert.Empty(await k.Tax.ListAsync(k.Maker, 2026)); Assert.Empty(await k.Obl.ListAsync(k.Clerk, D(12, 31)));
        await k.Tax.CreateAsync(k.Maker, new(Old, D(6, 1), D(6, 30)));                              // cùng kỳ, công ty khác
        // Quyền mới chưa giao cho vai trò mặc định nào: chờ chị quyết.
        foreach (var (role, def) in RoleCatalog.Defaults)
            Assert.True(role == "ADMIN" || !def.Perms.Any(x => x.StartsWith("tax.", StringComparison.Ordinal)), role);
    }
}
