using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Ledger;
using Hak.Domain.Management;
using Hak.Domain.Organization;
using Hak.Domain.Tax;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Hak.Data;

/// <summary>Mô hình của trung tâm chi phí, ngân sách, lịch phân bổ, thuế tài nguyên, thuế nhà thầu và phân bổ thuế GTGT đầu vào.</summary>
public static class ManagementModel
{
    /// <summary>Bảng chỉ thêm, không sửa, không xóa.</summary>
    public static readonly IReadOnlyList<string> AppendOnly = ["withholding_tax_entries", "vat_apportionments"];

    /// <summary>Bảng chỉ hủy một lần: các cột này không đổi sau khi ghi, cột hủy chỉ ghi khi chưa hủy.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> VoidOnce = new Dictionary<string, string[]>
    {
        ["resource_tax_rates"] = ["company_id", "source_id", "effective_from", "unit_price", "tax_percent", "legal_basis"],
        ["resource_tax_entries"] = ["company_id", "source_id", "period_id", "extracted_quantity", "commercial_quantity", "taxable_quantity", "unit_price", "tax_percent", "gross_tax", "relief", "tax"],
        ["withholding_tax_terms"] = ["company_id", "partner_id", "contract_no", "method", "vat_percent", "cit_percent", "vat_deductible", "expense_account_id"],
        ["cash_payment_thresholds"] = ["company_id", "effective_from", "amount", "legal_basis"],
        ["tax_line_marks"] = ["company_id", "journal_line_id", "kind"],
        ["deferred_schedule_entries"] = ["company_id", "schedule_id", "run_id", "period_end", "amount"],
    };

    /// <summary>Khoản phân bổ: số tiền, thời gian, tài khoản không đổi sau khi lập; sai thì hủy rồi lập lại.</summary>
    public static readonly IReadOnlyList<string> ScheduleFrozen = ["company_id", "number", "direction", "method", "journal_line_id", "total_amount", "start_date", "end_date", "deferred_account_id", "target_account_id", "cost_center_id"];

    private static readonly Type[] Types =
    [
        typeof(CostCenter), typeof(Budget), typeof(BudgetLine), typeof(DeferredSchedule), typeof(DeferredScheduleRun), typeof(DeferredScheduleEntry),
        typeof(ResourceSource), typeof(ResourceTaxRate), typeof(ResourceTaxEntry), typeof(WithholdingTaxTerm), typeof(WithholdingTaxEntry),
        typeof(CashPaymentThreshold), typeof(TaxLineMark), typeof(VatApportionment),
    ];

    public static void Configure(ModelBuilder b)
    {
        foreach (var t in Types.Where(t => t != typeof(BudgetLine))) b.Entity(t).HasOne(typeof(Company)).WithMany().HasForeignKey("CompanyId").OnDelete(DeleteBehavior.Restrict);
        b.Entity<CostCenter>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(30); e.Property(x => x.Name).HasMaxLength(250);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Budget>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.FiscalYearId, x.Version }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.FiscalYearId }).IsUnique().HasFilter("status = 3").HasDatabaseName("ix_budgets_one_approved");
            e.Property(x => x.Name).HasMaxLength(250); e.Property(x => x.Note).HasMaxLength(500); e.Property(x => x.CloseReason).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne<FiscalYear>().WithMany().HasForeignKey(x => x.FiscalYearId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.BudgetId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<BudgetLine>(e =>
        {
            e.HasIndex(x => new { x.BudgetId, x.LineNo }); e.HasIndex(x => new { x.CompanyId, x.AccountId });
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DeferredSchedule>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.JournalLineId });
            e.Property(x => x.Number).HasMaxLength(50); e.Property(x => x.Description).HasMaxLength(500); e.Property(x => x.ContractRef).HasMaxLength(100); e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.DeferredAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.TargetAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DeferredScheduleRun>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.PeriodId }).IsUnique().HasFilter("status = 1").HasDatabaseName("ix_deferred_runs_one_active");
            e.Property(x => x.ReverseReason).HasMaxLength(500);
            e.HasOne<AccountingPeriod>().WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DeferredScheduleEntry>(e =>
        {
            e.HasIndex(x => new { x.RunId, x.ScheduleId }).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.ScheduleId, x.PeriodEnd });
            e.HasOne<DeferredSchedule>().WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DeferredScheduleRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ResourceSource>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(30); e.Property(x => x.Name).HasMaxLength(250); e.Property(x => x.Kind).HasMaxLength(100); e.Property(x => x.TaxCode).HasMaxLength(50);
            e.Property(x => x.Unit).HasMaxLength(20); e.Property(x => x.LicenseNo).HasMaxLength(100);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ResourceTaxRate>(e =>
        {
            e.HasIndex(x => new { x.SourceId, x.EffectiveFrom }).IsUnique().HasFilter("voided_at IS NULL");
            e.Property(x => x.LegalBasis).HasMaxLength(500); e.Property(x => x.VoidReason).HasMaxLength(500);
            e.HasOne<ResourceSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ResourceTaxEntry>(e =>
        {
            e.HasIndex(x => new { x.SourceId, x.PeriodId }).IsUnique().HasFilter("voided_at IS NULL"); e.HasIndex(x => new { x.CompanyId, x.PeriodEnd });
            e.Property(x => x.Note).HasMaxLength(500); e.Property(x => x.VoidReason).HasMaxLength(500);
            e.HasOne<ResourceSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AccountingPeriod>().WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<WithholdingTaxTerm>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.PartnerId });
            e.Property(x => x.ContractNo).HasMaxLength(100); e.Property(x => x.Description).HasMaxLength(500); e.Property(x => x.LegalBasis).HasMaxLength(500); e.Property(x => x.VoidReason).HasMaxLength(500);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<WithholdingTaxEntry>(e =>
        {
            e.HasIndex(x => x.VoucherId).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.TaxDate });
            e.Property(x => x.Currency).HasMaxLength(3);
            e.HasOne<WithholdingTaxTerm>().WithMany().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Hak.Domain.Trade.CommercialInvoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CashPaymentThreshold>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EffectiveFrom }).IsUnique().HasFilter("voided_at IS NULL");
            e.Property(x => x.LegalBasis).HasMaxLength(500); e.Property(x => x.VoidReason).HasMaxLength(500);
        });
        b.Entity<TaxLineMark>(e =>
        {
            e.HasIndex(x => new { x.JournalLineId, x.Kind }).IsUnique().HasFilter("voided_at IS NULL"); e.HasIndex(x => new { x.CompanyId, x.Kind });
            e.Property(x => x.Note).HasMaxLength(500); e.Property(x => x.VoidReason).HasMaxLength(500);
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<VatApportionment>(e =>
        {
            e.HasIndex(x => x.VoucherId).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.PeriodTo });
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
        });
        // Cột trung tâm chi phí trên các bảng đã có dữ liệu không khai khóa ngoại: SQLite phải dựng lại bảng để thêm khóa ngoại và làm mất trigger bất biến. Dịch vụ kiểm tra khi ghi.
        b.Entity<JournalLine>().HasIndex(x => new { x.CompanyId, x.CostCenterId, x.PostingDate });
    }

    /// <summary>SQLite lưu số thập phân là số nguyên × 10^4; tỷ giá giữ dạng chữ như mọi bảng khác.</summary>
    internal static void SqliteMoney(ModelBuilder b, ValueConverter<decimal, long> money, ValueConverter<decimal?, long?> moneyNullable)
    {
        foreach (var type in Types)
            foreach (var p in type.GetProperties().Where(p => p.CanWrite && p.Name != "ExchangeRate" && (p.PropertyType == typeof(decimal) || p.PropertyType == typeof(decimal?))))
                b.Entity(type).Property(p.Name).HasConversion(p.PropertyType == typeof(decimal) ? money : moneyNullable);
        b.Entity<EInvoiceRecord>().Property(x => x.FeeAmount).HasConversion(money);
    }

    /// <summary>Lớp bảo vệ đầu tiên; lớp thứ hai là trigger của cơ sở dữ liệu. Trả lý do khi thay đổi không được phép.</summary>
    internal static string? Problem(DbContext ctx, Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
    {
        if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) return null;
        bool Changed(params string[] allowed) => entry.Properties.Any(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && !allowed.Contains(p.Metadata.Name));
        var added = entry.State == EntityState.Added;
        switch (entry.Entity)
        {
            case WithholdingTaxEntry or VatApportionment when !added:
                return "Kết quả tính thuế đã gắn với chứng từ không được sửa hoặc xóa; tính sai thì hủy hoặc đảo chứng từ rồi tính lại.";
            case ResourceTaxRate or ResourceTaxEntry or WithholdingTaxTerm or CashPaymentThreshold or TaxLineMark or DeferredScheduleEntry when !added
                && (entry.State == EntityState.Deleted || entry.OriginalValues["VoidedAt"] is not null || Changed("VoidedAt", "VoidedBy", "VoidReason")):
                return "Dòng đã ghi chỉ được hủy một lần kèm lý do, không sửa, không xóa; ghi sai thì hủy rồi ghi lại.";
            case DeferredScheduleRun when !added && (entry.State == EntityState.Deleted || (DeferredRunStatus)entry.OriginalValues["Status"]! == DeferredRunStatus.Reversed
                || Changed("Status", "ReversedAt", "ReversedBy", "ReverseReason", "VoucherId")):
                return "Lần chạy phân bổ chỉ được hủy một lần, không sửa, không xóa.";
            case DeferredSchedule when !added && (entry.State == EntityState.Deleted || Changed("Status", "CancelledAt", "CancelledBy", "CancelReason", "RowVersion")):
                return "Khoản phân bổ đã lập không được sửa hoặc xóa; sai thì hủy rồi lập lại.";
            case Budget when entry.State == EntityState.Deleted:
                return "Phiên bản ngân sách không được xóa; không dùng nữa thì hủy.";
            case BudgetLine line:
            {
                var head = ctx.ChangeTracker.Entries<Budget>().FirstOrDefault(e => e.Entity.Id == line.BudgetId);
                var was = head is null ? ctx.Set<Budget>().AsNoTracking().Where(x => x.Id == line.BudgetId).Select(x => (BudgetStatus?)x.Status).FirstOrDefault()
                    : head.State == EntityState.Added ? null : (BudgetStatus)head.OriginalValues["Status"]!;
                return was is not null and not BudgetStatus.Draft ? "Chỉ sửa được dòng ngân sách còn là bản nháp; bản đã trình hoặc đã duyệt thì lập phiên bản mới." : null;
            }
            default: return null;
        }
    }
}
