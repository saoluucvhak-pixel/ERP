using System.Text;
using Hak.Domain.Advances;
using Hak.Domain.Assets;
using Hak.Domain.Attachments;
using Hak.Domain.Banking;
using Hak.Domain.Catalog;
using Hak.Domain.Common;
using Hak.Domain.Cycles;
using Hak.Domain.Equity;
using Hak.Domain.Fx;
using Hak.Domain.Integration;
using Hak.Domain.Inventory;
using Hak.Domain.Ledger;
using Hak.Domain.Loans;
using Hak.Domain.Organization;
using Hak.Domain.Payroll;
using Hak.Domain.Production;
using Hak.Domain.Regime;
using Hak.Domain.Rules;
using Hak.Domain.Settlement;
using Hak.Domain.Tax;
using Hak.Domain.Trade;
using Hak.Domain.Security;
using Hak.Domain.Vouchers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Hak.Data;

public sealed class HakDbContext(DbContextOptions<HakDbContext> options) : DbContext(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Currency> Currencies => Set<Currency>();
    public DbSet<Hak.Domain.Catalog.UnitOfMeasure> UnitsOfMeasure => Set<Hak.Domain.Catalog.UnitOfMeasure>();
    public DbSet<Hak.Domain.Fx.FxQuote> FxQuotes => Set<Hak.Domain.Fx.FxQuote>();
    public DbSet<FiscalYear> FiscalYears => Set<FiscalYear>();
    public DbSet<AccountingPeriod> AccountingPeriods => Set<AccountingPeriod>();
    public DbSet<AccountingRegime> AccountingRegimes => Set<AccountingRegime>();
    public DbSet<AccountingRegimeVersion> AccountingRegimeVersions => Set<AccountingRegimeVersion>();
    public DbSet<LegalSource> LegalSources => Set<LegalSource>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<BusinessPartner> BusinessPartners => Set<BusinessPartner>();
    public DbSet<Voucher> Vouchers => Set<Voucher>();
    public DbSet<VoucherImportBatch> VoucherImportBatches => Set<VoucherImportBatch>();
    public DbSet<VoucherImportBatchLink> VoucherImportBatchLinks => Set<VoucherImportBatchLink>();
    public DbSet<OpeningBatch> OpeningBatches => Set<OpeningBatch>();
    public DbSet<OpeningBatchTotal> OpeningBatchTotals => Set<OpeningBatchTotal>();
    public DbSet<OpeningBatchWarehouse> OpeningBatchWarehouses => Set<OpeningBatchWarehouse>();
    public DbSet<OpeningBatchEntry> OpeningBatchEntries => Set<OpeningBatchEntry>();
    public DbSet<VoucherLine> VoucherLines => Set<VoucherLine>();
    public DbSet<VoucherHistory> VoucherHistory => Set<VoucherHistory>();
    public DbSet<VoucherNumberSequence> VoucherNumberSequences => Set<VoucherNumberSequence>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserCompanyRole> UserCompanyRoles => Set<UserCompanyRole>();
    public DbSet<AccessModeState> AccessModes => Set<AccessModeState>();
    public DbSet<LoginSession> LoginSessions => Set<LoginSession>();
    public DbSet<LoginThrottle> LoginThrottles => Set<LoginThrottle>();
    public DbSet<AuditChainAnchor> AuditChainAnchors => Set<AuditChainAnchor>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<ExchangePartnerKey> ExchangePartnerKeys => Set<ExchangePartnerKey>();
    public DbSet<SettlementAllocation> SettlementAllocations => Set<SettlementAllocation>();
    public DbSet<AccountRoleMapping> AccountRoleMappings => Set<AccountRoleMapping>();
    public DbSet<PostingRule> PostingRules => Set<PostingRule>();
    public DbSet<ClosingRuleSet> ClosingRuleSets => Set<ClosingRuleSet>();
    public DbSet<ClosingStep> ClosingSteps => Set<ClosingStep>();
    public DbSet<PaymentOrder> PaymentOrders => Set<PaymentOrder>();
    public DbSet<PaymentAcceptance> PaymentAcceptances => Set<PaymentAcceptance>();
    public DbSet<PurchaseMatchPolicy> PurchaseMatchPolicies => Set<PurchaseMatchPolicy>();
    public DbSet<PurchaseVarianceApproval> PurchaseVarianceApprovals => Set<PurchaseVarianceApproval>();
    public DbSet<GoodsInspection> GoodsInspections => Set<GoodsInspection>();
    public DbSet<GoodsInspectionLine> GoodsInspectionLines => Set<GoodsInspectionLine>();
    public DbSet<GoodsReinspection> GoodsReinspections => Set<GoodsReinspection>();
    public DbSet<GoodsReinspectionLine> GoodsReinspectionLines => Set<GoodsReinspectionLine>();
    public DbSet<SalesDispatchOrder> SalesDispatchOrders => Set<SalesDispatchOrder>();
    public DbSet<SalesDispatchLine> SalesDispatchLines => Set<SalesDispatchLine>();
    public DbSet<SalesDelivery> SalesDeliveries => Set<SalesDelivery>();
    public DbSet<SalesDeliveryLine> SalesDeliveryLines => Set<SalesDeliveryLine>();
    public DbSet<BankStatement> BankStatements => Set<BankStatement>();
    public DbSet<BankStatementLine> BankStatementLines => Set<BankStatementLine>();
    public DbSet<ReconciliationMatch> ReconciliationMatches => Set<ReconciliationMatch>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<CostingPolicy> CostingPolicies => Set<CostingPolicy>();
    public DbSet<StockDocument> StockDocuments => Set<StockDocument>();
    public DbSet<StockDocumentLine> StockDocumentLines => Set<StockDocumentLine>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockValuation> StockValuations => Set<StockValuation>();
    public DbSet<CostingRun> CostingRuns => Set<CostingRun>();
    public DbSet<StockValueAdjustment> StockValueAdjustments => Set<StockValueAdjustment>();
    public DbSet<IssueCostAdjustment> IssueCostAdjustments => Set<IssueCostAdjustment>();
    public DbSet<StockLot> StockLots => Set<StockLot>();
    public DbSet<StockLotEntry> StockLotEntries => Set<StockLotEntry>();
    public DbSet<LandedCost> LandedCosts => Set<LandedCost>();
    public DbSet<LandedCostSource> LandedCostSources => Set<LandedCostSource>();
    public DbSet<LandedCostTarget> LandedCostTargets => Set<LandedCostTarget>();
    public DbSet<DrynessMethod> DrynessMethods => Set<DrynessMethod>();
    public DbSet<DrynessDailyRate> DrynessDailyRates => Set<DrynessDailyRate>();
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<StockMeasurement> StockMeasurements => Set<StockMeasurement>();
    public DbSet<CommercialInvoice> CommercialInvoices => Set<CommercialInvoice>();
    public DbSet<CommercialInvoiceLine> CommercialInvoiceLines => Set<CommercialInvoiceLine>();
    public DbSet<TradeOrder> TradeOrders => Set<TradeOrder>();
    public DbSet<TradeOrderLine> TradeOrderLines => Set<TradeOrderLine>();
    public DbSet<PurchaseRequest> PurchaseRequests => Set<PurchaseRequest>();
    public DbSet<PurchaseRequestLine> PurchaseRequestLines => Set<PurchaseRequestLine>();
    public DbSet<EInvoiceDocument> EInvoiceDocuments => Set<EInvoiceDocument>();
    public DbSet<EInvoiceOutboxItem> EInvoiceOutbox => Set<EInvoiceOutboxItem>();
    public DbSet<EInvoiceMessage> EInvoiceMessages => Set<EInvoiceMessage>();
    public DbSet<EInvoiceErrorNotice> EInvoiceErrorNotices => Set<EInvoiceErrorNotice>();
    public DbSet<EInvoiceErrorNoticeLine> EInvoiceErrorNoticeLines => Set<EInvoiceErrorNoticeLine>();
    public DbSet<EInvoiceRiskNotice> EInvoiceRiskNotices => Set<EInvoiceRiskNotice>();
    public DbSet<EInvoiceRiskNoticeLine> EInvoiceRiskNoticeLines => Set<EInvoiceRiskNoticeLine>();
    public DbSet<DiscountAgreement> DiscountAgreements => Set<DiscountAgreement>();
    public DbSet<DiscountAgreementTier> DiscountAgreementTiers => Set<DiscountAgreementTier>();
    public DbSet<DiscountAgreementRun> DiscountAgreementRuns => Set<DiscountAgreementRun>();
    public DbSet<DiscountSettlementInvoiceLink> DiscountSettlementInvoiceLinks => Set<DiscountSettlementInvoiceLink>();
    public DbSet<DiscountAccrual> DiscountAccruals => Set<DiscountAccrual>();
    public DbSet<DiscountAgreementRunInvoice> DiscountAgreementRunInvoices => Set<DiscountAgreementRunInvoice>();
    public DbSet<EInvoiceRecord> EInvoiceRecords => Set<EInvoiceRecord>();
    public DbSet<EInvoiceRateLine> EInvoiceRateLines => Set<EInvoiceRateLine>();
    public DbSet<EInvoiceImportBatch> EInvoiceImportBatches => Set<EInvoiceImportBatch>();
    public DbSet<EInvoiceStatusChange> EInvoiceStatusChanges => Set<EInvoiceStatusChange>();
    public DbSet<TaxDeclaration> TaxDeclarations => Set<TaxDeclaration>();
    public DbSet<TaxDeclarationLine> TaxDeclarationLines => Set<TaxDeclarationLine>();
    public DbSet<RegimeChange> RegimeChanges => Set<RegimeChange>();
    public DbSet<AccountCodeHistory> AccountCodeHistories => Set<AccountCodeHistory>();
    public DbSet<AccountTagHistory> AccountTagHistories => Set<AccountTagHistory>();
    public DbSet<TaxDossier> TaxDossiers => Set<TaxDossier>();
    public DbSet<TaxDossierLine> TaxDossierLines => Set<TaxDossierLine>();
    public DbSet<TaxDossierAppendix> TaxDossierAppendices => Set<TaxDossierAppendix>();
    public DbSet<CitIncentive> CitIncentives => Set<CitIncentive>();
    public DbSet<CitAllocationUnit> CitAllocationUnits => Set<CitAllocationUnit>();
    public DbSet<TaxDossierEvent> TaxDossierEvents => Set<TaxDossierEvent>();
    public DbSet<TaxFormVerification> TaxFormVerifications => Set<TaxFormVerification>();
    public DbSet<TaxObligation> TaxObligations => Set<TaxObligation>();
    public DbSet<TaxObligationEntry> TaxObligationEntries => Set<TaxObligationEntry>();
    public DbSet<Domain.Books.ConstructionProject> ConstructionProjects => Set<Domain.Books.ConstructionProject>();
    public DbSet<Domain.Books.ConstructionHandover> ConstructionHandovers => Set<Domain.Books.ConstructionHandover>();
    public DbSet<Domain.Books.ConstructionHandoverLine> ConstructionHandoverLines => Set<Domain.Books.ConstructionHandoverLine>();
    public DbSet<Domain.Books.ConstructionCost> ConstructionCosts => Set<Domain.Books.ConstructionCost>();
    public DbSet<Domain.Trade.ConsignmentCost> ConsignmentCosts => Set<Domain.Trade.ConsignmentCost>();
    public DbSet<Domain.Trade.ConsignmentInvoice> ConsignmentInvoices => Set<Domain.Trade.ConsignmentInvoice>();
    public DbSet<Domain.Assets.AssetRevaluation> AssetRevaluations => Set<Domain.Assets.AssetRevaluation>();
    public DbSet<Domain.Assets.AssetImprovement> AssetImprovements => Set<Domain.Assets.AssetImprovement>();
    public DbSet<Domain.Assets.AssetImprovementSource> AssetImprovementSources => Set<Domain.Assets.AssetImprovementSource>();
    public DbSet<Domain.Assets.AssetSuspension> AssetSuspensions => Set<Domain.Assets.AssetSuspension>();
    public DbSet<Domain.Assets.AssetRepairCostSource> AssetRepairCostSources => Set<Domain.Assets.AssetRepairCostSource>();
    public DbSet<Domain.Assets.AssetInsurancePolicy> AssetInsurancePolicies => Set<Domain.Assets.AssetInsurancePolicy>();
    public DbSet<Domain.Assets.AssetInsuranceItem> AssetInsuranceItems => Set<Domain.Assets.AssetInsuranceItem>();
    public DbSet<Domain.Assets.AssetInsuranceClaim> AssetInsuranceClaims => Set<Domain.Assets.AssetInsuranceClaim>();
    public DbSet<Domain.Assets.AssetInspectionCert> AssetInspectionCerts => Set<Domain.Assets.AssetInspectionCert>();
    public DbSet<Domain.Production.OverheadAllocation> OverheadAllocations => Set<Domain.Production.OverheadAllocation>();
    public DbSet<Domain.Production.OverheadAllocationAccount> OverheadAllocationAccounts => Set<Domain.Production.OverheadAllocationAccount>();
    public DbSet<Domain.Production.OverheadAllocationShare> OverheadAllocationShares => Set<Domain.Production.OverheadAllocationShare>();
    public DbSet<Domain.Forms.FormRecord> FormRecords => Set<Domain.Forms.FormRecord>();
    public DbSet<Domain.Forms.FormRecordLine> FormRecordLines => Set<Domain.Forms.FormRecordLine>();
    public DbSet<Domain.Books.VatReliefEntry> VatReliefEntries => Set<Domain.Books.VatReliefEntry>();
    public DbSet<Domain.Management.CostCenter> CostCenters => Set<Domain.Management.CostCenter>();
    public DbSet<Domain.Management.Budget> Budgets => Set<Domain.Management.Budget>();
    public DbSet<Domain.Management.BudgetLine> BudgetLines => Set<Domain.Management.BudgetLine>();
    public DbSet<Domain.Management.DeferredSchedule> DeferredSchedules => Set<Domain.Management.DeferredSchedule>();
    public DbSet<Domain.Management.CostCenterParentChange> CostCenterParentChanges => Set<Domain.Management.CostCenterParentChange>();
    public DbSet<Domain.Management.DeferredScheduleRun> DeferredScheduleRuns => Set<Domain.Management.DeferredScheduleRun>();
    public DbSet<Domain.Management.DeferredScheduleEntry> DeferredScheduleEntries => Set<Domain.Management.DeferredScheduleEntry>();
    public DbSet<ResourceSource> ResourceSources => Set<ResourceSource>();
    public DbSet<ResourceTaxRate> ResourceTaxRates => Set<ResourceTaxRate>();
    public DbSet<ResourceTaxEntry> ResourceTaxEntries => Set<ResourceTaxEntry>();
    public DbSet<WithholdingTaxTerm> WithholdingTaxTerms => Set<WithholdingTaxTerm>();
    public DbSet<WithholdingTaxEntry> WithholdingTaxEntries => Set<WithholdingTaxEntry>();
    public DbSet<CashPaymentThreshold> CashPaymentThresholds => Set<CashPaymentThreshold>();
    public DbSet<InterestCapRule> InterestCapRules => Set<InterestCapRule>();
    public DbSet<CitRelatedPartyYear> CitRelatedPartyYears => Set<CitRelatedPartyYear>();
    public DbSet<TaxLineMark> TaxLineMarks => Set<TaxLineMark>();
    public DbSet<VatApportionment> VatApportionments => Set<VatApportionment>();
    public DbSet<CitAdjustment> CitAdjustments => Set<CitAdjustment>();
    public DbSet<CitLoss> CitLosses => Set<CitLoss>();
    public DbSet<CitLossUse> CitLossUses => Set<CitLossUse>();
    public DbSet<PitProfile> PitProfiles => Set<PitProfile>();
    public DbSet<PitDependant> PitDependants => Set<PitDependant>();
    public DbSet<PitIncomeItem> PitIncomeItems => Set<PitIncomeItem>();
    public DbSet<LongTermAsset> LongTermAssets => Set<LongTermAsset>();
    public DbSet<AssetCostSource> AssetCostSources => Set<AssetCostSource>();
    public DbSet<DepreciationRun> DepreciationRuns => Set<DepreciationRun>();
    public DbSet<Bom> Boms => Set<Bom>();
    public DbSet<BomLine> BomLines => Set<BomLine>();
    public DbSet<ProductionOrderBomLine> ProductionOrderBomLines => Set<ProductionOrderBomLine>();
    public DbSet<WorkCenter> WorkCenters => Set<WorkCenter>();
    public DbSet<ProductionOrder> ProductionOrders => Set<ProductionOrder>();
    public DbSet<ProductionOrderIssue> ProductionOrderIssues => Set<ProductionOrderIssue>();
    public DbSet<ProductionConfirmation> ProductionConfirmations => Set<ProductionConfirmation>();
    public DbSet<AssetRequest> AssetRequests => Set<AssetRequest>();
    public DbSet<AssetAssignment> AssetAssignments => Set<AssetAssignment>();
    public DbSet<Contract> Contracts => Set<Contract>();
    public DbSet<ContractLine> ContractLines => Set<ContractLine>();
    public DbSet<ContractMilestone> ContractMilestones => Set<ContractMilestone>();
    public DbSet<ContractMilestonePayment> ContractMilestonePayments => Set<ContractMilestonePayment>();
    public DbSet<ContractAmendment> ContractAmendments => Set<ContractAmendment>();
    public DbSet<ContractDocument> ContractDocuments => Set<ContractDocument>();
    public DbSet<AssetRepair> AssetRepairs => Set<AssetRepair>();
    public DbSet<AssetRepairMaterial> AssetRepairMaterials => Set<AssetRepairMaterial>();
    public DbSet<MaintenanceRequest> MaintenanceRequests => Set<MaintenanceRequest>();
    public DbSet<PreventiveSchedule> PreventiveSchedules => Set<PreventiveSchedule>();
    public DbSet<AssetCount> AssetCounts => Set<AssetCount>();
    public DbSet<AssetCountLine> AssetCountLines => Set<AssetCountLine>();
    public DbSet<DepreciationEntry> DepreciationEntries => Set<DepreciationEntry>();
    public DbSet<AssetUsage> AssetUsages => Set<AssetUsage>();
    public DbSet<PartnerBankAccount> PartnerBankAccounts => Set<PartnerBankAccount>();
    public DbSet<CompanyBankAccount> CompanyBankAccounts => Set<CompanyBankAccount>();
    public DbSet<Shareholder> Shareholders => Set<Shareholder>();
    public DbSet<CapitalMovement> CapitalMovements => Set<CapitalMovement>();
    public DbSet<DividendResolution> DividendResolutions => Set<DividendResolution>();
    public DbSet<DividendLine> DividendLines => Set<DividendLine>();
    public DbSet<ServiceAcceptance> ServiceAcceptances => Set<ServiceAcceptance>();
    public DbSet<ServiceAcceptanceLine> ServiceAcceptanceLines => Set<ServiceAcceptanceLine>();
    public DbSet<ContractAcceptancePlan> ContractAcceptancePlans => Set<ContractAcceptancePlan>();
    public DbSet<ServiceMilestone> ServiceMilestones => Set<ServiceMilestone>();
    public DbSet<ServiceTimeEntry> ServiceTimeEntries => Set<ServiceTimeEntry>();
    public DbSet<CatalogGroup> CatalogGroups => Set<CatalogGroup>();
    public DbSet<CatalogGroupMember> CatalogGroupMembers => Set<CatalogGroupMember>();
    public DbSet<NumberingRule> NumberingRules => Set<NumberingRule>();
    public DbSet<FileAttachment> FileAttachments => Set<FileAttachment>();
    public DbSet<AdjustmentRequest> AdjustmentRequests => Set<AdjustmentRequest>();
    public DbSet<AdjustmentRequestLine> AdjustmentRequestLines => Set<AdjustmentRequestLine>();
    public DbSet<DebtWriteOff> DebtWriteOffs => Set<DebtWriteOff>();
    public DbSet<DebtWriteOffItem> DebtWriteOffItems => Set<DebtWriteOffItem>();
    public DbSet<AdvanceRequest> AdvanceRequests => Set<AdvanceRequest>();
    public DbSet<AdvanceSettlementLine> AdvanceSettlementLines => Set<AdvanceSettlementLine>();
    public DbSet<AdvanceSettlement> AdvanceSettlements => Set<AdvanceSettlement>();
    public DbSet<CashCount> CashCounts => Set<CashCount>();
    public DbSet<CashCountLine> CashCountLines => Set<CashCountLine>();
    public DbSet<Domain.Inventory.InventoryCount> InventoryCounts => Set<Domain.Inventory.InventoryCount>();
    public DbSet<Domain.Inventory.InventoryCountLine> InventoryCountLines => Set<Domain.Inventory.InventoryCountLine>();
    public DbSet<Domain.Trade.AllowancePolicy> AllowancePolicies => Set<Domain.Trade.AllowancePolicy>();
    public DbSet<Domain.Trade.AllowanceRun> AllowanceRuns => Set<Domain.Trade.AllowanceRun>();
    public DbSet<Domain.Trade.AllowanceLine> AllowanceLines => Set<Domain.Trade.AllowanceLine>();
    public DbSet<Domain.Trade.DebtRecovery> DebtRecoveries => Set<Domain.Trade.DebtRecovery>();
    public DbSet<AssetExpenseSplit> AssetExpenseSplits => Set<AssetExpenseSplit>();
    public DbSet<AssetInfoVersion> AssetInfoVersions => Set<AssetInfoVersion>();
    public DbSet<DepreciationEntrySplit> DepreciationEntrySplits => Set<DepreciationEntrySplit>();
    public DbSet<FxRevaluationRun> FxRevaluationRuns => Set<FxRevaluationRun>();
    public DbSet<LoanContract> LoanContracts => Set<LoanContract>();
    public DbSet<LoanRate> LoanRates => Set<LoanRate>();
    public DbSet<LoanLink> LoanLinks => Set<LoanLink>();
    public DbSet<LoanScheduleItem> LoanScheduleItems => Set<LoanScheduleItem>();
    public DbSet<LoanInterestRun> LoanInterestRuns => Set<LoanInterestRun>();
    public DbSet<LoanInterestEntry> LoanInterestEntries => Set<LoanInterestEntry>();
    public DbSet<PayrollSheet> PayrollSheets => Set<PayrollSheet>();
    public DbSet<PayrollInsurancePolicy> PayrollInsurancePolicies => Set<PayrollInsurancePolicy>();
    public DbSet<EmployeeCompensation> EmployeeCompensations => Set<EmployeeCompensation>();
    public DbSet<InternalPayrollRun> InternalPayrollRuns => Set<InternalPayrollRun>();
    public DbSet<InternalPayrollLine> InternalPayrollLines => Set<InternalPayrollLine>();
    public DbSet<PayrollSheetLine> PayrollSheetLines => Set<PayrollSheetLine>();
    public DbSet<CostObject> CostObjects => Set<CostObject>();
    public DbSet<ProductionCostRun> ProductionCostRuns => Set<ProductionCostRun>();
    public DbSet<Hak.Domain.Reports.ReportDefinition> ReportDefinitions => Set<Hak.Domain.Reports.ReportDefinition>();
    public DbSet<Hak.Domain.Reports.ReportNarrative> ReportNarratives => Set<Hak.Domain.Reports.ReportNarrative>();
    public DbSet<Hak.Domain.Printing.DocumentPrintFacts> DocumentPrintFacts => Set<Hak.Domain.Printing.DocumentPrintFacts>();
    public DbSet<Hak.Domain.Printing.PrintTemplate> PrintTemplates => Set<Hak.Domain.Printing.PrintTemplate>();
    public DbSet<Hak.Domain.Printing.PrintLogo> PrintLogos => Set<Hak.Domain.Printing.PrintLogo>();
    public DbSet<Hak.Domain.Printing.PrintPreference> PrintPreferences => Set<Hak.Domain.Printing.PrintPreference>();
    public DbSet<Hak.Domain.Reports.ReportPackage> ReportPackages => Set<Hak.Domain.Reports.ReportPackage>();
    public DbSet<Hak.Domain.Reports.ReportIssue> ReportIssues => Set<Hak.Domain.Reports.ReportIssue>();
    public DbSet<Hak.Domain.Reports.ReportSnapshot> ReportSnapshots => Set<Hak.Domain.Reports.ReportSnapshot>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // SQLite stores decimals as INTEGER × 10^4 (see ApplySqliteMoneyStorage), so literal bounds in check constraints scale too.
        var scale = Database.IsSqlite() ? MoneyMath.StorageFactor : 1m;
        string Bound(decimal v) => (v * scale).ToString(System.Globalization.CultureInfo.InvariantCulture);
        b.Entity<Company>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(250);
            e.Property(x => x.FunctionalCurrency).HasMaxLength(3);
            e.Property(x => x.FxQuoteBank).HasMaxLength(60);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne<AccountingRegimeVersion>().WithMany().HasForeignKey(x => x.RegimeVersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Currency>().WithMany().HasForeignKey(x => x.FunctionalCurrency).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Branch>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Currency>(e =>
        {
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(3);
            e.ToTable(t => t.HasCheckConstraint("ck_currencies_decimal_places", "decimal_places BETWEEN 0 AND 4"));
        });
        b.Entity<FiscalYear>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            // RegimeVersionId không khai khóa ngoại: thêm khóa ngoại trên SQLite buộc dựng lại bảng fiscal_years; giá trị chỉ do dịch vụ gán từ phiên bản có thật.
            e.HasMany(x => x.Periods).WithOne().HasForeignKey(x => x.FiscalYearId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_fiscal_years_dates", "end_date >= start_date"));
        });
        b.Entity<AccountingPeriod>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.FiscalYearId, x.PeriodNo }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.StartDate });
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<AccountingRegime>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.HasMany(x => x.Versions).WithOne().HasForeignKey(x => x.RegimeId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AccountingRegimeVersion>(e =>
        {
            e.HasIndex(x => new { x.RegimeId, x.VersionCode }).IsUnique();
            e.HasMany(x => x.LegalSources).WithOne().HasForeignKey(x => x.RegimeVersionId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Account>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.ReportTags).HasMaxLength(200);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<BusinessPartner>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.TaxCode });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Voucher>(e =>
        {
            e.Property(x => x.CounterpartyName).HasMaxLength(200);
            e.Property(x => x.CounterpartyUnit).HasMaxLength(300);
            e.HasIndex(x => new { x.CompanyId, x.VoucherType, x.FiscalYearId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.SourceSystem, x.SourceId }).IsUnique().HasFilter("source_id IS NOT NULL AND status <> 9"); // cancelled drafts do not block re-creation
            e.HasIndex(x => new { x.CompanyId, x.ReversesVoucherId }).IsUnique().HasFilter("reverses_voucher_id IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.Status, x.PostingDate });
            e.Property(x => x.Number).HasMaxLength(30);
            e.Property(x => x.VoucherType).HasMaxLength(10);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FiscalYear>().WithMany().HasForeignKey(x => x.FiscalYearId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.ReversesVoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.AdjustsVoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.TotalDebit);
            e.Ignore(x => x.TotalCredit);
        });
        b.Entity<VoucherLine>(e =>
        {
            e.Property(x => x.CashFlowCode).HasMaxLength(4);
            e.HasIndex(x => new { x.VoucherId, x.LineNo }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_voucher_lines_amount", "amount > 0");
                t.HasCheckConstraint("ck_voucher_lines_side", "side IN (1, -1)");
            });
        });
        b.Entity<VoucherHistory>(e => e.HasIndex(x => new { x.CompanyId, x.VoucherId, x.At }));
        b.Entity<VoucherNumberSequence>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.FiscalYearId, x.VoucherType }).IsUnique();
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<JournalEntry>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.VoucherId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.PostingDate });
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AccountingPeriod>().WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AccountingRegimeVersion>().WithMany().HasForeignKey(x => x.RegimeVersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<JournalLine>(e =>
        {
            e.Property(x => x.CashFlowCode).HasMaxLength(4);
            e.HasIndex(x => new { x.CompanyId, x.AccountId, x.PostingDate });
            e.HasIndex(x => new { x.CompanyId, x.PartnerId, x.AccountId });
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_journal_lines_amount", "amount > 0");
                t.HasCheckConstraint("ck_journal_lines_side", "side IN (1, -1)");
            });
        });
        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.NormalizedUserName).IsUnique();
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Role>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.HasMany(x => x.Permissions).WithOne().HasForeignKey(x => x.RoleId);
        });
        b.Entity<RolePermission>(e => e.HasKey(x => new { x.RoleId, x.Permission }));
        b.Entity<UserCompanyRole>(e =>
        {
            e.HasKey(x => new { x.UserId, x.CompanyId, x.RoleId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId);
            e.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId);
        });
        b.Entity<AccessModeState>(e =>
        {
            e.ToTable("access_modes");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.DirectKeyHash).HasMaxLength(64);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<LoginSession>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });
        b.Entity<LoginThrottle>(e =>
        {
            e.HasKey(x => new { x.UserId, x.Source });
            e.Property(x => x.Source).HasMaxLength(200);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });
        b.Entity<AuditLog>(e => e.HasIndex(x => new { x.CompanyId, x.Seq }).IsUnique());
        b.Entity<AuditChainAnchor>(e => { e.HasKey(x => x.CompanyId); e.Property(x => x.CompanyId).ValueGeneratedNever(); });   // Guid.Empty = phạm vi hệ thống, không sinh khóa mới
        b.Entity<ImportBatch>(e => e.HasIndex(x => new { x.CompanyId, x.PackageId }).IsUnique());
        b.Entity<ExchangePartnerKey>(e => e.HasIndex(x => new { x.CompanyId, x.SourceSystem, x.KeyId }).IsUnique());
        b.Entity<SettlementAllocation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.DebitLineId });
            e.HasIndex(x => new { x.CompanyId, x.CreditLineId });
            e.HasIndex(x => new { x.CompanyId, x.AccountId, x.PartnerId });
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.DebitLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.CreditLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.IsActive);
            e.ToTable(t => t.HasCheckConstraint("ck_settlement_allocations_amount", "amount > 0"));
        });
        b.Entity<AccountRoleMapping>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.RoleCode }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<PostingRule>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code, x.Version }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.DocumentType, x.BusinessEvent, x.Status });
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<ClosingRuleSet>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code, x.Version }).IsUnique();
            e.HasMany(x => x.Steps).WithOne().HasForeignKey(x => x.RuleSetId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ClosingStep>(e =>
        {
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.TargetAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.DebitTargetAccountId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Warehouse>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Item>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.InventoryAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.RevenueAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ServiceAcceptance>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => x.OrderId);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.AcceptanceId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<CostingPolicy>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.EffectiveFrom }).IsUnique();
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<StockDocument>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.ReversesDocumentId }).IsUnique().HasFilter("reverses_document_id IS NOT NULL");
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.ToWarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<StockDocumentLine>(e =>
        {
            e.HasIndex(x => new { x.DocumentId, x.LineNo }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.OrderId, x.OrderLineNo });
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_document_lines_quantity", "quantity > 0"));
        });
        b.Entity<StockMovement>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Sequence }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.ItemId, x.Sequence });
            e.HasIndex(x => new { x.CompanyId, x.DocumentId });
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_movements_quantity", "quantity <> 0"));
        });
        b.Entity<StockValuation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.MovementId }).IsUnique().HasFilter("voided_at IS NULL");
            e.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.MovementId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<StockValueAdjustment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Sequence }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.ItemId, x.Sequence });
            e.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.TargetMovementId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_value_adjustments_value", "value <> 0"));
        });
        b.Entity<IssueCostAdjustment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.IssueDocumentId, x.IssueLineNo });
            e.HasIndex(x => new { x.CompanyId, x.SourceId });
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.AdjustmentDate });
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.IssueMovementId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_issue_cost_adjustments_amount", "amount <> 0"));
        });
        b.Entity<StockLot>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.ExpiryDate });
            e.Property(x => x.Code).HasMaxLength(60);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_lots_dates", "expiry_date IS NULL OR manufactured_date IS NULL OR expiry_date >= manufactured_date"));
        });
        b.Entity<StockLotEntry>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.WarehouseId, x.LotId, x.Sequence });
            e.HasIndex(x => x.LotId);
            e.HasIndex(x => x.MovementId);
            e.HasOne<StockLot>().WithMany().HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.MovementId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockValueAdjustment>().WithMany().HasForeignKey(x => x.AdjustmentId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_lot_entries_source", "(movement_id IS NOT NULL AND quantity <> 0) OR (adjustment_id IS NOT NULL AND quantity = 0)"));
        });
        b.Entity<LandedCost>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasMany(x => x.Sources).WithOne().HasForeignKey(x => x.LandedCostId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Targets).WithOne().HasForeignKey(x => x.LandedCostId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<LandedCostSource>(e =>
        {
            e.HasIndex(x => new { x.LandedCostId, x.LineNo }).IsUnique();
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<LandedCostTarget>(e =>
        {
            e.HasIndex(x => new { x.LandedCostId, x.LineNo }).IsUnique();
            e.HasOne<StockDocument>().WithMany().HasForeignKey(x => x.StockDocumentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CostingRun>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.PeriodId }).IsUnique().HasFilter("status = 1");
        });
        b.Entity<DrynessMethod>(e => e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique());
        b.Entity<DrynessDailyRate>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.Date }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_dryness_daily_rates_percent", $"dryness_percent > 0 AND dryness_percent <= {Bound(100)}"));
        });
        b.Entity<IdempotencyRecord>(e =>
        {
            e.HasIndex(x => new { x.Scope, x.Key }).IsUnique();
            e.HasIndex(x => x.CreatedAt);
            e.Property(x => x.Scope).HasMaxLength(64);
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.RequestHash).HasMaxLength(64);
        });
        b.Entity<StockReservation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.WarehouseId, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.OrderId, x.OrderLineNo });
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TradeOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.Remaining);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_reservations_quantity", "quantity > 0 AND consumed_quantity >= 0 AND consumed_quantity <= quantity"));
        });
        b.Entity<StockMeasurement>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.DocumentId, x.LineNo }).IsUnique().HasFilter("superseded_at IS NULL");
            e.HasIndex(x => new { x.CompanyId, x.EvidenceNo });
            e.HasOne<StockDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DrynessMethod>().WithMany().HasForeignKey(x => x.MethodId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_stock_measurements_dryness", $"dryness_percent > 0 AND dryness_percent <= {Bound(100)}");
                t.HasCheckConstraint("ck_stock_measurements_mt", "measured_mt > 0");
            });
        });
        b.Entity<CommercialInvoice>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.PartnerId, x.InvoiceSeries, x.InvoiceNo });
            e.HasIndex(x => new { x.CompanyId, x.AdjustsInvoiceId });
            e.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.AdjustsInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<CommercialInvoiceLine>(e =>
        {
            e.HasIndex(x => new { x.InvoiceId, x.LineNo }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.StockDocumentId, x.StockLineNo });
            e.ToTable(t => t.HasCheckConstraint("ck_commercial_invoice_lines_amount", "amount >= 0 AND vat_amount >= 0"));
        });
        b.Entity<TradeOrder>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.Status });
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.ToTable(t => t.HasCheckConstraint("ck_trade_orders_tolerance", $"over_delivery_tolerance_percent >= 0 AND over_delivery_tolerance_percent <= {Bound(100)}"));
        });
        b.Entity<TradeOrderLine>(e =>
        {
            e.HasIndex(x => new { x.OrderId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_trade_order_lines_quantity", "quantity > 0 AND unit_price >= 0"));
            e.HasIndex(x => x.PurchaseRequestLineId);
            e.HasOne<PurchaseRequestLine>().WithMany().HasForeignKey(x => x.PurchaseRequestLineId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PurchaseRequest>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.Property(x => x.Number).HasMaxLength(50);
            e.Property(x => x.Department).HasMaxLength(200);
            e.Property(x => x.Reason).HasMaxLength(2000);
            e.HasOne<Hak.Domain.Management.CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<PurchaseRequestLine>(e =>
        {
            e.HasIndex(x => new { x.RequestId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.SuggestedPartnerId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_purchase_request_lines_quantity", "quantity > 0 AND (estimated_price IS NULL OR estimated_price >= 0)"));
        });
        b.Entity<EInvoiceDocument>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.InvoiceId });
            e.HasIndex(x => new { x.CompanyId, x.Series, x.Number }).IsUnique().HasFilter("series IS NOT NULL AND number IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<EInvoiceOutboxItem>(e =>
        {
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.State, x.NextAttemptAt });
            e.HasOne<EInvoiceDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EInvoiceMessage>(e => e.HasIndex(x => new { x.CompanyId, x.DocumentId, x.At }));
        b.Entity<EInvoiceErrorNotice>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.NoticeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<EInvoiceRiskNotice>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.AuthorityNoticeNo }).IsUnique();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.NoticeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<EInvoiceErrorNoticeLine>(e => e.HasOne<EInvoiceDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict));
        b.Entity<DiscountAgreement>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.PartnerId });
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Tiers).WithOne().HasForeignKey(x => x.AgreementId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.ToTable(t => t.HasCheckConstraint("ck_discount_agreements_dates", "from_date <= to_date"));
        });
        b.Entity<DiscountAgreementTier>(e =>
        {
            e.HasIndex(x => new { x.AgreementId, x.Threshold }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_discount_agreement_tiers_values", $"threshold >= 0 AND percent > 0 AND percent <= {Bound(100)}"));
        });
        b.Entity<DiscountAccrual>(e =>
        {
            e.HasIndex(x => new { x.AgreementId, x.AsOf });
            e.HasOne<DiscountAgreement>().WithMany().HasForeignKey(x => x.AgreementId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DiscountAgreementRun>(e =>
        {
            e.HasIndex(x => x.AgreementId).IsUnique().HasFilter("voided_at IS NULL AND parent_run_id IS NULL");
            e.HasIndex(x => x.ParentRunId).IsUnique().HasFilter("voided_at IS NULL AND parent_run_id IS NOT NULL");
            e.HasIndex(x => new { x.AgreementId, x.Sequence }).IsUnique().HasFilter("voided_at IS NULL");
            e.HasOne<DiscountAgreementRun>().WithMany().HasForeignKey(x => x.ParentRunId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DiscountAgreement>().WithMany().HasForeignKey(x => x.AgreementId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Invoices).WithOne().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DiscountAgreementRunInvoice>(e =>
        {
            e.HasIndex(x => x.AdjustmentInvoiceId).IsUnique();
            e.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.OriginalInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.AdjustmentInvoiceId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DiscountSettlementInvoiceLink>(e =>
        {
            e.HasIndex(x => x.AdjustmentInvoiceId).IsUnique();
            e.HasIndex(x => new { x.RunId, x.OriginalInvoiceId });
            e.HasOne<DiscountAgreementRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.OriginalInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.AdjustmentInvoiceId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EInvoiceRecord>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Direction, x.SellerTaxCode, x.Series, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IssueDate });
            e.HasMany(x => x.RateLines).WithOne().HasForeignKey(x => x.EInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EInvoiceImportBatch>().WithMany().HasForeignKey(x => x.ImportBatchId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EInvoiceImportBatch>(e => e.HasIndex(x => new { x.CompanyId, x.SourceSha256 }).IsUnique());
        b.Entity<EInvoiceStatusChange>(e =>
        {
            e.HasIndex(x => new { x.EInvoiceId, x.At });
            e.HasOne<EInvoiceRecord>().WithMany().HasForeignKey(x => x.EInvoiceId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<TaxDeclaration>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.TaxType, x.PeriodFrom, x.PeriodTo }).IsUnique();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.DeclarationId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<TaxDeclarationLine>(e => e.HasIndex(x => new { x.DeclarationId, x.IndicatorCode }).IsUnique());
        b.Entity<RegimeChange>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EffectiveDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AccountingRegimeVersion>().WithMany().HasForeignKey(x => x.FromVersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AccountingRegimeVersion>().WithMany().HasForeignKey(x => x.ToVersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FiscalYear>().WithMany().HasForeignKey(x => x.FiscalYearId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.NoticeNo).HasMaxLength(100); e.Property(x => x.ResultHash).HasMaxLength(64);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<AccountCodeHistory>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ValidTo }); e.HasIndex(x => new { x.ChangeId, x.AccountId }).IsUnique();
            e.HasOne<RegimeChange>().WithMany().HasForeignKey(x => x.ChangeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(30); e.Property(x => x.Name).HasMaxLength(250);
        });
        b.Entity<AccountTagHistory>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ValidTo }); e.HasIndex(x => new { x.AccountId, x.ValidTo }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Tags).HasMaxLength(200);
        });
        b.Entity<TaxDossier>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.FormCode, x.PeriodFrom, x.PeriodTo, x.UnitScope, x.SupplementNo, x.Attempt }).IsUnique();
            e.HasOne<TaxDossier>().WithMany().HasForeignKey(x => x.PreviousId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.TaxType).HasMaxLength(20); e.Property(x => x.FormKey).HasMaxLength(40); e.Property(x => x.FormCode).HasMaxLength(30);
            e.Property(x => x.FormHash).HasMaxLength(64); e.Property(x => x.DataHash).HasMaxLength(64); e.Property(x => x.SourceHash).HasMaxLength(64);
            e.Property(x => x.PeriodKind).HasMaxLength(10); e.Property(x => x.UnitScope).HasMaxLength(50);
            e.Property(x => x.SubmissionReference).HasMaxLength(100); e.Property(x => x.ReceiptReference).HasMaxLength(100);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.Ignore(x => x.IsFiled);
        });
        b.Entity<TaxDossierLine>(e => { e.HasIndex(x => new { x.DossierId, x.Code }).IsUnique(); e.Property(x => x.Code).HasMaxLength(20); });
        b.Entity<TaxDossierAppendix>(e =>
        {
            e.HasIndex(x => new { x.DossierId, x.Round, x.AppendixKey }).IsUnique();
            e.HasOne<TaxDossier>().WithMany().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.AppendixKey).HasMaxLength(50); e.Property(x => x.Code).HasMaxLength(50);
            foreach (var hash in new[] { nameof(TaxDossierAppendix.ContentHash), nameof(TaxDossierAppendix.DossierHash), nameof(TaxDossierAppendix.PackageHash) }) e.Property(hash).HasMaxLength(64);
        });
        b.Entity<CitIncentive>(e => { e.HasIndex(x => new { x.CompanyId, x.Year }); foreach (var p in new[] { "TaxableIncome", "StandardTax", "IncentiveTax", "RateSaving", "Exempted", "Reduced", "TotalSaving", "Payable" }) e.Ignore(p); });
        b.Entity<CitAllocationUnit>(e => e.HasIndex(x => new { x.CompanyId, x.Year }));
        b.Entity<TaxDossierEvent>(e => { e.HasIndex(x => new { x.DossierId, x.At }); e.HasOne<TaxDossier>().WithMany().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Restrict); e.Property(x => x.Action).HasMaxLength(30); });
        b.Entity<TaxFormVerification>(e => { e.HasIndex(x => new { x.CompanyId, x.FormKey, x.FormHash }); e.Property(x => x.FormKey).HasMaxLength(40); e.Property(x => x.FormHash).HasMaxLength(64); });
        b.Entity<TaxObligation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.TaxType, x.Authority, x.UnitScope, x.PeriodFrom, x.PeriodTo, x.Code }).IsUnique();
            e.Property(x => x.TaxType).HasMaxLength(20); e.Property(x => x.Authority).HasMaxLength(200); e.Property(x => x.UnitScope).HasMaxLength(50); e.Property(x => x.Code).HasMaxLength(50);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<TaxObligationEntry>(e =>
        {
            e.HasIndex(x => x.ObligationId); e.HasIndex(x => x.JournalLineId); e.HasIndex(x => x.ReversesEntryId).IsUnique();
            e.HasOne<TaxObligation>().WithMany().HasForeignKey(x => x.ObligationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TaxDossier>().WithMany().HasForeignKey(x => x.DossierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.Effect);
        });
        b.Entity<Domain.Books.ConstructionProject>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(50); e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.WorkItem).HasMaxLength(200);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Domain.Books.ConstructionCost>(e =>
        {
            e.HasIndex(x => x.JournalLineId); e.HasIndex(x => new { x.CompanyId, x.ProjectId });
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Domain.Books.ConstructionProject>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Domain.Books.ConstructionHandover>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique(); e.HasIndex(x => x.VoucherId).IsUnique(); e.HasIndex(x => x.ProjectId);
            e.Property(x => x.Number).HasMaxLength(50); e.Property(x => x.WorkItem).HasMaxLength(200); e.Property(x => x.Note).HasMaxLength(500);
            e.HasOne<Domain.Books.ConstructionProject>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.HandoverId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Domain.Books.ConstructionHandoverLine>(e =>
        {
            e.HasIndex(x => new { x.HandoverId, x.LineNo }).IsUnique(); e.Property(x => x.AssetName).HasMaxLength(200);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AssetAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.CostAccountId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Domain.Books.VatReliefEntry>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.EntryDate });
            e.Property(x => x.DocumentNo).HasMaxLength(100); e.Property(x => x.Description).HasMaxLength(500); e.Property(x => x.VoidReason).HasMaxLength(500);
        });
        b.Entity<Domain.Trade.ConsignmentCost>(e =>
        {
            e.HasIndex(x => new { x.VoucherId, x.ItemId }).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.PartnerId, x.ItemId, x.Date });
            e.HasOne<Domain.Forms.FormRecord>().WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Domain.Trade.ConsignmentInvoice>(e =>
        {
            e.HasIndex(x => x.InvoiceId).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.RecordId });
            e.HasOne<Domain.Forms.FormRecord>().WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Domain.Assets.AssetRevaluation>(e =>
        {
            e.HasIndex(x => new { x.VoucherId, x.AssetId }).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.AssetId, x.Date });
            e.HasOne<Domain.Forms.FormRecord>().WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Domain.Assets.LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.CostChange); e.Ignore(x => x.WearChange); e.Ignore(x => x.NetChange);
        });
        b.Entity<Domain.Assets.AssetImprovement>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.AssetId, x.Date }); e.HasIndex(x => x.RepairId);
            e.Property(x => x.DocumentNo).HasMaxLength(50); e.Property(x => x.Description).HasMaxLength(400); e.Property(x => x.VoidReason).HasMaxLength(500);
            e.HasOne<Domain.Assets.LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Domain.Assets.AssetRepair>().WithMany().HasForeignKey(x => x.RepairId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.CostChange); e.Ignore(x => x.WearChange); e.Ignore(x => x.NetChange);
        });
        b.Entity<Domain.Assets.AssetImprovementSource>(e =>
        {
            e.HasIndex(x => new { x.ImprovementId, x.JournalLineId }).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.JournalLineId });
            e.HasOne<Domain.Assets.AssetImprovement>().WithMany().HasForeignKey(x => x.ImprovementId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_asset_improvement_sources_amount", "amount > 0"));
        });
        b.Entity<Domain.Assets.AssetSuspension>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.AssetId, x.FromDate });
            e.Property(x => x.DocumentNo).HasMaxLength(50); e.Property(x => x.Reason).HasMaxLength(250); e.Property(x => x.CancelReason).HasMaxLength(500);
            e.HasOne<Domain.Assets.LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Domain.Assets.AssetRepairCostSource>(e =>
        {
            e.HasIndex(x => new { x.RepairId, x.JournalLineId }).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.JournalLineId });
            e.HasOne<Domain.Assets.AssetRepair>().WithMany().HasForeignKey(x => x.RepairId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_asset_repair_cost_sources_amount", "amount > 0"));
        });
        b.Entity<Domain.Assets.AssetInsurancePolicy>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ToDate }); e.HasIndex(x => new { x.CompanyId, x.PolicyNo });
            e.Property(x => x.PolicyNo).HasMaxLength(100); e.Property(x => x.InsurerName).HasMaxLength(250); e.Property(x => x.Note).HasMaxLength(500);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.InsurerPartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Domain.Assets.LongTermAsset>().WithMany().HasForeignKey(x => x.PrepaidAssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.PolicyId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Domain.Assets.AssetInsuranceItem>(e =>
        {
            e.HasIndex(x => new { x.PolicyId, x.AssetId }).IsUnique();
            e.HasOne<Domain.Assets.LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Domain.Assets.AssetInsuranceClaim>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.RepairId }); e.HasIndex(x => x.PolicyId);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasOne<Domain.Assets.AssetInsurancePolicy>().WithMany().HasForeignKey(x => x.PolicyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Domain.Assets.AssetRepair>().WithMany().HasForeignKey(x => x.RepairId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Domain.Assets.AssetInspectionCert>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.AssetId, x.ExpiresOn });
            e.Property(x => x.CertNo).HasMaxLength(100); e.Property(x => x.Issuer).HasMaxLength(250); e.Property(x => x.Note).HasMaxLength(500); e.Property(x => x.CancelReason).HasMaxLength(500);
            e.HasOne<Domain.Assets.LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<OverheadAllocation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.PeriodId }).IsUnique();
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasOne<AccountingPeriod>().WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Accounts).WithOne().HasForeignKey(x => x.AllocationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Shares).WithOne().HasForeignKey(x => x.AllocationId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<OverheadAllocationAccount>(e =>
        {
            e.HasIndex(x => new { x.AllocationId, x.AccountId, x.IsBasis }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<OverheadAllocationShare>(e =>
        {
            e.HasIndex(x => new { x.AllocationId, x.CostObjectId }).IsUnique();
            e.HasOne<CostObject>().WithMany().HasForeignKey(x => x.CostObjectId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Domain.Forms.FormRecord>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Form, x.Number }).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.RecordDate }); e.HasIndex(x => x.PayrollSheetId);
            e.Property(x => x.Form).HasMaxLength(20); e.Property(x => x.Number).HasMaxLength(50); e.Property(x => x.Department).HasMaxLength(200); e.Property(x => x.VoidReason).HasMaxLength(500);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PayrollSheet>().WithMany().HasForeignKey(x => x.PayrollSheetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Domain.Forms.FormRecordLine>(e =>
        {
            e.HasIndex(x => new { x.RecordId, x.LineNo }).IsUnique();
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Domain.Assets.LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CitAdjustment>(e => { e.HasIndex(x => new { x.CompanyId, x.Year }); e.Property(x => x.Indicator).HasMaxLength(20); e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict); });
        b.Entity<CitLoss>(e => e.HasIndex(x => new { x.CompanyId, x.LossYear }));
        b.Entity<CitLossUse>(e => { e.HasIndex(x => new { x.CompanyId, x.Year }); e.HasOne<CitLoss>().WithMany().HasForeignKey(x => x.LossId).OnDelete(DeleteBehavior.Restrict); });
        b.Entity<PitProfile>(e => { e.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.EffectiveFrom }); e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict); });
        b.Entity<PitDependant>(e => { e.HasIndex(x => new { x.CompanyId, x.EmployeeId }); e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict); });
        b.Entity<PitIncomeItem>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.PaidDate }); e.HasIndex(x => x.SheetId);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PayrollSheet>().WithMany().HasForeignKey(x => x.SheetId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PaymentOrder>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.VoucherId });
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.ToTable(t => t.HasCheckConstraint("ck_payment_orders_amount", "amount > 0"));
        });
        b.Entity<GoodsInspection>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.StockDocumentId });
            e.HasOne<StockDocument>().WithMany().HasForeignKey(x => x.StockDocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.InspectionId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<GoodsReinspection>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.InspectionId });
            e.HasIndex(x => new { x.CompanyId, x.StockDocumentId });
            e.HasOne<GoodsInspection>().WithMany().HasForeignKey(x => x.InspectionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockDocument>().WithMany().HasForeignKey(x => x.StockDocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.ReinspectionId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<GoodsReinspectionLine>(e =>
        {
            e.HasIndex(x => new { x.ReinspectionId, x.StockLineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_goods_reinspection_lines_qty", "accepted_qty >= 0 AND accepted_qty <= received_qty"));
        });
        b.Entity<GoodsInspectionLine>(e =>
        {
            e.HasIndex(x => new { x.InspectionId, x.StockLineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_goods_inspection_lines_qty", "accepted_qty >= 0 AND accepted_qty <= received_qty"));
        });
        b.Entity<SalesDispatchOrder>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.OrderId });
            e.HasOne<TradeOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.DispatchOrderId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<SalesDispatchLine>(e =>
        {
            e.HasIndex(x => new { x.DispatchOrderId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_sales_dispatch_lines_qty", "quantity > 0"));
        });
        b.Entity<SalesDelivery>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.DispatchOrderId });
            e.HasIndex(x => new { x.CompanyId, x.StockDocumentId });
            e.HasOne<SalesDispatchOrder>().WithMany().HasForeignKey(x => x.DispatchOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockDocument>().WithMany().HasForeignKey(x => x.StockDocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<SalesDeliveryLine>(e =>
        {
            e.HasIndex(x => new { x.DeliveryId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_sales_delivery_lines_qty", "quantity > 0"));
        });
        b.Entity<PurchaseMatchPolicy>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Scope, x.PartnerId, x.Version }).IsUnique();
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_purchase_match_policies_tolerance", "price_percent >= 0 AND price_absolute >= 0 AND quantity_percent >= 0"));
        });
        b.Entity<PurchaseVarianceApproval>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.InvoiceId, x.Status });
            e.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PaymentAcceptance>(e =>
        {
            // One active acceptance per invoice is enforced by the service inside the single-writer transaction.
            e.HasIndex(x => new { x.CompanyId, x.InvoiceId });
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.ToTable(t => t.HasCheckConstraint("ck_payment_acceptances_amount", "amount > 0"));
        });
        b.Entity<BankStatement>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.SourceSha256 }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.StatementId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<BankStatementLine>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.BankReference }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.Status });
            e.ToTable(t => t.HasCheckConstraint("ck_bank_statement_lines_amount", "amount <> 0"));
        });
        b.Entity<ReconciliationMatch>(e =>
        {
            // Khớp nhóm có nhiều bản ghi cho một dòng; BankReconciliationService kiểm mỗi dòng chỉ nằm trong một lần khớp còn hiệu lực.
            e.HasIndex(x => new { x.CompanyId, x.StatementLineId }).IsUnique().HasFilter("voided_at IS NULL AND match_group_id IS NULL");
            e.HasIndex(x => new { x.CompanyId, x.JournalLineId }).IsUnique().HasFilter("voided_at IS NULL AND match_group_id IS NULL");
            e.HasIndex(x => new { x.MatchGroupId, x.StatementLineId, x.JournalLineId }).IsUnique().HasFilter("match_group_id IS NOT NULL");
            e.HasOne<BankStatementLine>().WithMany().HasForeignKey(x => x.StatementLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<LongTermAsset>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AssetAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccumulatedAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            // SupplierId không đặt khóa ngoại: SQLite thêm khóa ngoại phải dựng lại bảng, làm mất trigger bất biến của thẻ tài sản. AssetService kiểm tra nhà cung cấp thuộc công ty.
            e.Property(x => x.QuantityUnit).HasMaxLength(30); e.Property(x => x.ContractRef).HasMaxLength(100);
            e.Property(x => x.Specs).HasMaxLength(250); e.Property(x => x.Origin).HasMaxLength(100); e.Property(x => x.Capacity).HasMaxLength(100); e.Property(x => x.HandoverNo).HasMaxLength(50); e.Property(x => x.SuspendReason).HasMaxLength(250);
            // ParentAssetId, SourceRepairId không đặt khóa ngoại vì cùng lý do; AssetService kiểm tra cùng công ty.
            e.Property(x => x.WarrantyProvider).HasMaxLength(250); e.Property(x => x.WarrantyNote).HasMaxLength(500); e.Ignore(x => x.Pauses);
            e.HasMany(x => x.CostSources).WithOne().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(250);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_long_term_assets_amounts", "original_cost >= 0 AND residual_value >= 0 AND opening_accumulated >= 0");
                t.HasCheckConstraint("ck_long_term_assets_life", "useful_life_months > 0 AND (remaining_life_months IS NULL OR remaining_life_months > 0)");
            });
        });
        b.Entity<AssetCostSource>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.JournalLineId });
            e.HasIndex(x => new { x.AssetId, x.JournalLineId }).IsUnique();
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_asset_cost_sources_amount", "amount > 0"));
        });
        b.Entity<LoanScheduleItem>(e =>
        {
            e.HasIndex(x => new { x.LoanId, x.DueDate });
            e.HasOne<LoanContract>().WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Bom>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<BomLine>(e =>
        {
            e.HasIndex(x => new { x.BomId, x.RawItemId }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.RawItemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<WorkCenter>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<ProductionOrder>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostObject>().WithMany().HasForeignKey(x => x.CostObjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<ProductionOrderBomLine>(e =>
        {
            e.HasIndex(x => new { x.OrderId, x.RawItemId }).IsUnique();
            e.HasOne<ProductionOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.RawItemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ProductionOrderIssue>(e =>
        {
            e.HasIndex(x => x.StockDocumentId).IsUnique();
            e.Property(x => x.Kind).HasDefaultValue(ProductionDocumentKind.MaterialIssue).HasSentinel((ProductionDocumentKind)0);
            e.HasOne<ProductionOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockDocument>().WithMany().HasForeignKey(x => x.StockDocumentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ProductionConfirmation>(e =>
        {
            e.HasIndex(x => new { x.OrderId, x.WorkDate });
            e.HasOne<ProductionOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WorkCenter>().WithMany().HasForeignKey(x => x.WorkCenterId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AssetRequest>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<AssetAssignment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.AssetId, x.StartDate });
            e.Property(x => x.DocumentNo).HasMaxLength(50);
            e.HasOne<LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Contract>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ContractId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Milestones).WithOne().HasForeignKey(m => m.ContractId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<ContractLine>(e =>
        {
            e.HasIndex(x => new { x.ContractId, x.ItemId }).IsUnique();
            e.HasOne<Hak.Domain.Inventory.Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.NetPrice);
        });
        // Cấu hình chung cho cả hai CSDL (trước đây nằm trong phần chỉ dành cho SQLite nên PostgreSQL thiếu chỉ mục, khóa ngoại, độ dài).
        b.Entity<ContractMilestonePayment>(e =>
        {
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.HasIndex(x => new { x.MilestoneId, x.PaidDate });
            e.HasIndex(x => new { x.CompanyId, x.VoucherId });
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ContractMilestone>().WithMany().HasForeignKey(x => x.MilestoneId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Contract>().WithMany().HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ContractAmendment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Contract>().WithMany().HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ContractDocument>(e =>
        {
            e.HasIndex(x => x.ContractId);
            e.HasOne<Contract>().WithMany().HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<TradeOrder>().HasOne<Contract>().WithMany().HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MaintenanceRequest>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.AssetId });
            e.HasOne<LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<PreventiveSchedule>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.AssetId });
            e.HasOne<LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<AssetRepair>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.AssetId });
            e.HasOne<LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<MaintenanceRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PreventiveSchedule>().WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Materials).WithOne().HasForeignKey(m => m.RepairId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.EstimatedTotal); e.Ignore(x => x.ActualMaterialCost); e.Ignore(x => x.ActualTotal);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<AssetRepairMaterial>(e =>
        {
            e.HasIndex(x => x.RepairId);
            e.HasOne<Hak.Domain.Inventory.Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AssetCount>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.CountId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<AssetCountLine>(e =>
        {
            e.HasIndex(x => new { x.CountId, x.AssetId }).IsUnique();
            e.HasOne<LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DepreciationRun>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.PeriodId }).IsUnique().HasFilter("status = 1");
            e.HasIndex(x => new { x.CompanyId, x.PeriodStart });
        });
        b.Entity<Hak.Domain.Catalog.UnitOfMeasure>(e =>
        {
            e.ToTable("units_of_measure");
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Hak.Domain.Fx.FxQuote>(e =>
        {
            e.ToTable("fx_quotes");
            e.HasIndex(x => new { x.CompanyId, x.Currency, x.Kind, x.Date, x.Source }).IsUnique();
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Source).HasMaxLength(60);
            e.Property(x => x.Note).HasMaxLength(200);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Currency>().WithMany().HasForeignKey(x => x.Currency).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CatalogGroup>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Domain, x.Code }).IsUnique();
            e.HasOne<CatalogGroup>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CatalogGroupMember>(e =>
        {
            e.HasIndex(x => new { x.GroupId, x.EntityId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.EntityId });
            e.HasOne<CatalogGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<NumberingRule>(e => e.HasIndex(x => new { x.CompanyId, x.Key }).IsUnique());
        b.Entity<FileAttachment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EntityType, x.EntityId });
        });
        b.Entity<AdjustmentRequest>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.InvoiceId, x.Status });
            e.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AdjustmentRequestLine>(e => e.HasIndex(x => new { x.RequestId, x.OriginalLineNo }).IsUnique());
        b.Entity<DebtWriteOff>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.WriteOffId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<DebtWriteOffItem>(e => e.HasIndex(x => new { x.WriteOffId, x.JournalLineId }).IsUnique());
        b.Entity<PartnerBankAccount>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.PartnerId, x.AccountNo, x.BankName }).IsUnique();
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CompanyBankAccount>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.AccountNo, x.BankName }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Shareholder>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.PartnerId }).IsUnique();
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CapitalMovement>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ShareholderId, x.Date });
            e.HasOne<Shareholder>().WithMany().HasForeignKey(x => x.ShareholderId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_capital_movements_amount", "amount > 0"));
        });
        b.Entity<DividendResolution>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.ResolutionId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<DividendLine>(e =>
        {
            e.HasIndex(x => new { x.ResolutionId, x.ShareholderId }).IsUnique();
            e.HasOne<Shareholder>().WithMany().HasForeignKey(x => x.ShareholderId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AdvanceRequest>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.Status });
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.AdvanceId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_advance_requests_amount", "amount > 0"));
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.Property(x => x.Department).HasMaxLength(200);
            e.Property(x => x.OverdueOverride).HasMaxLength(1000);
        });
        b.Entity<AdvanceSettlement>(e =>
        {
            e.HasIndex(x => new { x.AdvanceId, x.RoundNo }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.SettlementDate });
            e.HasOne<AdvanceRequest>().WithMany().HasForeignKey(x => x.AdvanceId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Handling).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(1000);
        });
        b.Entity<AdvanceSettlementLine>(e =>
        {
            e.HasIndex(x => new { x.AdvanceId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.SettlementId);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AdvanceSettlement>().WithMany().HasForeignKey(x => x.SettlementId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.SellerName).HasMaxLength(400);
            e.Property(x => x.SellerTaxCode).HasMaxLength(20);
            e.Property(x => x.InvoiceSeries).HasMaxLength(20);
        });
        b.Entity<CashCount>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.CashAccountId, x.CountDate });
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.CashCountId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<CashCountLine>(e => e.HasIndex(x => new { x.CashCountId, x.Denomination }).IsUnique());
        b.Entity<Domain.Inventory.InventoryCount>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.CountDate });
            e.HasOne<Domain.Inventory.Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.CountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Domain.Inventory.InventoryCountLine>(e =>
        {
            e.HasIndex(x => new { x.CountId, x.LineNo }).IsUnique();
            e.HasIndex(x => new { x.CountId, x.ItemId }).IsUnique();
            e.HasOne<Domain.Inventory.Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.Difference);
        });
        b.Entity<Domain.Inventory.StockDocument>().HasIndex(x => x.InventoryCountId).HasFilter("inventory_count_id IS NOT NULL");
        b.Entity<Domain.Trade.AllowancePolicy>(e => e.HasIndex(x => new { x.CompanyId, x.EffectiveFrom, x.CreatedAt }));
        b.Entity<Domain.Trade.AllowanceRun>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.AsOf });
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Domain.Trade.AllowanceLine>(e => e.HasIndex(x => new { x.RunId, x.LineNo }).IsUnique());
        b.Entity<Domain.Trade.DebtRecovery>(e =>
        {
            e.HasIndex(x => x.WriteOffId);
            e.HasOne<DebtWriteOff>().WithMany().HasForeignKey(x => x.WriteOffId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AssetUsage>(e =>
        {
            e.HasIndex(x => new { x.AssetId, x.PeriodId }).IsUnique();
            e.HasOne<LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AccountingPeriod>().WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AssetExpenseSplit>(e =>
        {
            e.HasIndex(x => new { x.AssetId, x.EffectiveFrom, x.ExpenseAccountId, x.Label, x.CostCenterId }).IsUnique();
            e.HasOne<Hak.Domain.Management.CostCenter>().WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.EffectiveFrom).HasDefaultValue(DateOnly.MinValue);
            e.HasOne<LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AssetInfoVersion>(e =>
        {
            e.HasIndex(x => new { x.AssetId, x.Sequence }).IsUnique();
            e.HasOne<LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DepreciationEntrySplit>(e =>
        {
            e.HasIndex(x => x.EntryId);
            e.HasIndex(x => new { x.CompanyId, x.ExpenseAccountId });
            e.HasOne<DepreciationEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DepreciationEntry>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.AssetId });
            e.HasIndex(x => new { x.RunId });
            e.HasOne<LongTermAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DepreciationRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_depreciation_entries_amount", "amount > 0"));
        });

        b.Entity<FxRevaluationRun>(e => e.HasIndex(x => new { x.CompanyId, x.RevaluationDate }));
        b.Entity<LoanContract>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.LenderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PrincipalAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.InterestExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccruedInterestAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Rates).WithOne().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            // Công trình, tài khoản vốn hóa thêm sau (Phase75): không khai khóa ngoại để SQLite không dựng lại bảng làm mất trigger; dịch vụ kiểm tra khi lưu.
            e.HasIndex(x => x.ConstructionProjectId);
            e.ToTable(t => t.HasCheckConstraint("ck_loan_contracts_dates", "maturity_date >= start_date AND contract_amount > 0"));
        });
        b.Entity<LoanRate>(e =>
        {
            e.HasIndex(x => new { x.LoanId, x.EffectiveFrom }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_loan_rates_rate", $"annual_rate_percent >= 0 AND annual_rate_percent <= {Bound(100)}"));
        });
        b.Entity<LoanLink>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.JournalLineId }).IsUnique();
            e.HasIndex(x => x.LoanId);
            e.HasOne<LoanContract>().WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<LoanInterestRun>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.PeriodId }).IsUnique().HasFilter("status = 1");
            e.HasIndex(x => new { x.CompanyId, x.PeriodStart });
        });
        b.Entity<CostObject>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.WipAccountId }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.WipAccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(30);
        });
        b.Entity<ProductionCostRun>(e =>
        {
            e.HasIndex(x => new { x.CostObjectId, x.PeriodId }).IsUnique().HasFilter("status = 1");
            e.HasOne<CostObject>().WithMany().HasForeignKey(x => x.CostObjectId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Hak.Domain.Reports.ReportDefinition>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code, x.Version }).IsUnique();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Checks).WithOne().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Columns).HasMaxLength(600);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Hak.Domain.Reports.ReportLine>(e =>
        {
            e.ToTable("report_lines");
            e.HasIndex(x => new { x.DefinitionId, x.LineNo }).IsUnique();
            e.HasIndex(x => new { x.DefinitionId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(30);
        });
        b.Entity<Hak.Domain.Reports.ReportCheck>(e => { e.ToTable("report_checks"); e.HasIndex(x => new { x.DefinitionId, x.LineNo }).IsUnique(); });
        b.Entity<Hak.Domain.Reports.ReportNarrative>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.FromDate, x.ToDate, x.Section, x.Version }).IsUnique();
            e.Property(x => x.Section).HasMaxLength(30);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.ResponsiblePerson).HasMaxLength(200);
            e.Property(x => x.SourceReference).HasMaxLength(500);
            e.Property(x => x.RelatedLines).HasMaxLength(200);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Hak.Domain.Printing.DocumentPrintFacts>(e =>
        {
            e.ToTable("document_print_facts");
            e.HasIndex(x => new { x.CompanyId, x.DocumentType, x.DocumentId }).IsUnique();
            e.Property(x => x.DocumentType).HasMaxLength(20);
        });
        b.Entity<Hak.Domain.Printing.PrintTemplate>(e =>
        {
            e.ToTable("print_templates");
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.Version }).IsUnique();
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<Hak.Domain.Printing.PrintLogo>(e =>
        {
            e.ToTable("print_logos");
            e.HasIndex(x => new { x.CompanyId, x.Sha256 }).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.ContentType).HasMaxLength(20);
            e.Property(x => x.Sha256).HasMaxLength(64);
        });
        b.Entity<Hak.Domain.Printing.PrintPreference>(e =>
        {
            e.ToTable("print_preferences");
            e.HasIndex(x => new { x.CompanyId, x.UserId, x.Kind }).IsUnique();
            e.Property(x => x.Kind).HasMaxLength(20);
        });
        b.Entity<Hak.Domain.Reports.ReportPackage>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ToDate });
            e.Property(x => x.PackageType).HasMaxLength(30);
            e.Property(x => x.Regime).HasMaxLength(50);
        });
        b.Entity<Hak.Domain.Reports.ReportIssue>(e =>
        {
            e.HasIndex(x => x.PackageId).IsUnique();
            e.HasIndex(x => x.ReplacesIssueId).IsUnique();   // một bản chỉ bị thay thế một lần
            e.HasIndex(x => new { x.CompanyId, x.PackageType, x.FromDate, x.ToDate, x.IssueNo }).IsUnique();
            e.HasOne<Hak.Domain.Reports.ReportPackage>().WithMany().HasForeignKey(x => x.PackageId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Hak.Domain.Reports.ReportIssue>().WithMany().HasForeignKey(x => x.ReplacesIssueId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.PackageType).HasMaxLength(30);
            e.Property(x => x.ContentSha256).HasMaxLength(64);
        });
        b.Entity<Hak.Domain.Reports.ReportSnapshot>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.DefinitionCode, x.ToDate });
            e.HasOne<Hak.Domain.Reports.ReportDefinition>().WithMany().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.DefinitionCode).HasMaxLength(30);
        });
        b.Entity<PayrollSheet>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.SourceSystem, x.SourceId, x.SourceVersion }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.PostingDate });
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SheetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.SourceSystem).HasMaxLength(30);
            e.Property(x => x.SourceId).HasMaxLength(100);
            e.Property(x => x.SourceVersion).HasMaxLength(50);
        });
        b.Entity<PayrollSheetLine>(e =>
        {
            e.HasIndex(x => new { x.SheetId, x.LineNo }).IsUnique();
            e.HasIndex(x => new { x.SheetId, x.EmployeeId }).IsUnique();
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.EmployeeDeductions);
            e.Ignore(x => x.EmployerContributions);
            e.ToTable(t => t.HasCheckConstraint("ck_payroll_sheet_lines_balance",
                "gross - social_insurance - health_insurance - unemployment_insurance - personal_income_tax - other_deduction = net"));
        });
        b.Entity<PayrollInsurancePolicy>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EffectiveFrom });
            e.Property(x => x.LegalBasis).HasMaxLength(500); e.Property(x => x.OvertimeBasis).HasMaxLength(500); e.Property(x => x.VoidReason).HasMaxLength(500);
        });
        b.Entity<EmployeeCompensation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.EffectiveFrom });
            e.Property(x => x.ExemptBasis).HasMaxLength(500); e.Property(x => x.VoidReason).HasMaxLength(500);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostObject>().WithMany().HasForeignKey(x => x.CostObjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Domain.Books.ConstructionProject>().WithMany().HasForeignKey(x => x.ConstructionProjectId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<InternalPayrollRun>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique(); e.HasIndex(x => new { x.CompanyId, x.PeriodFrom });
            e.Property(x => x.Number).HasMaxLength(50); e.Property(x => x.Description).HasMaxLength(400); e.Property(x => x.CancelReason).HasMaxLength(500);
            e.HasOne<PayrollSheet>().WithMany().HasForeignKey(x => x.SheetId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });
        b.Entity<InternalPayrollLine>(e =>
        {
            e.HasIndex(x => new { x.RunId, x.EmployeeId }).IsUnique(); e.HasIndex(x => x.EmployeeId);
            e.Property(x => x.ExemptOtherBasis).HasMaxLength(500); e.Property(x => x.AdjustReason).HasMaxLength(500);
            e.HasOne<BusinessPartner>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostObject>().WithMany().HasForeignKey(x => x.CostObjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Domain.Books.ConstructionProject>().WithMany().HasForeignKey(x => x.ConstructionProjectId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.Exempt);
        });
        b.Entity<LoanInterestEntry>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.LoanId });
            e.HasIndex(x => x.RunId);
            e.HasOne<LoanContract>().WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LoanInterestRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_loan_interest_entries_amount", "amount > 0"));
        });

        ManagementModel.Configure(b);
        b.Entity<VoucherImportBatch>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.CreatedAt });
            e.Property(x => x.Kind).HasMaxLength(30); e.Property(x => x.FileName).HasMaxLength(260); e.Property(x => x.SheetName).HasMaxLength(100); e.Property(x => x.Status).HasMaxLength(20).HasDefaultValue(VoucherImportBatch.Committed);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<VoucherImportBatchLink>(e =>
        {
            e.HasKey(x => new { x.BatchId, x.VoucherId });
            e.HasIndex(x => x.VoucherId).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.BatchId });
            e.HasOne<VoucherImportBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<OpeningBatch>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Cutoff });
            e.Property(x => x.Code).HasMaxLength(40); e.Property(x => x.Currency).HasMaxLength(3); e.Property(x => x.SourceSystem).HasMaxLength(120);
            e.Property(x => x.NoOpeningReason).HasMaxLength(500); e.Property(x => x.Modules).HasMaxLength(200); e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FiscalYear>().WithMany().HasForeignKey(x => x.FiscalYearId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ClearingAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Totals).WithOne().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Warehouses).WithOne().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<OpeningBatchTotal>(e =>
        {
            e.HasIndex(x => new { x.BatchId, x.AccountId }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<OpeningBatchWarehouse>(e =>
        {
            e.HasKey(x => new { x.BatchId, x.WarehouseId });
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<OpeningBatchEntry>(e =>
        {
            // Gửi lại đúng cùng nội dung vào cùng đợt chỉ có một lần nhập còn hiệu lực, kể cả hai phiên cùng bấm.
            e.HasIndex(x => new { x.BatchId, x.Kind, x.ContentHash }).IsUnique().HasFilter("released_at IS NULL");
            e.HasIndex(x => new { x.CompanyId, x.BatchId });
            e.Property(x => x.Kind).HasMaxLength(10); e.Property(x => x.ContentHash).HasMaxLength(64); e.Property(x => x.Documents).HasMaxLength(500); e.Property(x => x.Reason).HasMaxLength(500);
            e.HasOne<OpeningBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Voucher>().WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
        });
        if (Database.IsSqlite()) ApplySqliteMoneyStorage(b);
        else ApplyExactDecimalPrecision(b);
        ApplySnakeCaseNames(b);
    }

    /// <summary>
    /// SQLite has no decimal type; EF would store TEXT, which breaks SUM/ORDER BY.
    /// Money is stored as INTEGER scaled by 10^4 (docs/02 ADR-05). Exchange rates are not
    /// aggregated and stay as invariant TEXT (EF default for decimal on SQLite).
    /// </summary>
    private static void ApplySqliteMoneyStorage(ModelBuilder b)
    {
        var money = new ValueConverter<decimal, long>(v => MoneyMath.ToStorage(v), v => MoneyMath.FromStorage(v));
        var moneyNullable = new ValueConverter<decimal?, long?>(
            v => v.HasValue ? MoneyMath.ToStorage(v.Value) : null,
            v => v.HasValue ? MoneyMath.FromStorage(v.Value) : null);

        ManagementModel.SqliteMoney(b, money, moneyNullable);
        b.Entity<VoucherLine>().Property(x => x.Amount).HasConversion(money);
        b.Entity<OpeningBatchTotal>().Property(x => x.Debit).HasConversion(money);
        b.Entity<OpeningBatchTotal>().Property(x => x.Credit).HasConversion(money);
        b.Entity<Voucher>().Property(x => x.TotalDebitStored).HasConversion(money);   // so sánh, cộng ở CSDL như số tiền dòng
        b.Entity<VoucherLine>().Property(x => x.ForeignAmount).HasConversion(moneyNullable);
        b.Entity<JournalLine>().Property(x => x.Amount).HasConversion(money);
        b.Entity<JournalLine>().Property(x => x.ForeignAmount).HasConversion(moneyNullable);
        b.Entity<SettlementAllocation>().Property(x => x.Amount).HasConversion(money);
        b.Entity<SettlementAllocation>().Property(x => x.ForeignAmount).HasConversion(moneyNullable);
        b.Entity<PaymentOrder>().Property(x => x.Amount).HasConversion(money);
        b.Entity<PaymentAcceptance>().Property(x => x.Amount).HasConversion(money);
        b.Entity<PurchaseMatchPolicy>().Property(x => x.PricePercent).HasConversion(money);
        b.Entity<PurchaseMatchPolicy>().Property(x => x.PriceAbsolute).HasConversion(money);
        b.Entity<PurchaseMatchPolicy>().Property(x => x.QuantityPercent).HasConversion(money);
        b.Entity<GoodsInspectionLine>().Property(x => x.ReceivedQty).HasConversion(money);
        b.Entity<GoodsInspectionLine>().Property(x => x.AcceptedQty).HasConversion(money);
        b.Entity<GoodsReinspectionLine>().Property(x => x.ReceivedQty).HasConversion(money);
        b.Entity<GoodsReinspectionLine>().Property(x => x.OriginalAcceptedQty).HasConversion(money);
        b.Entity<GoodsReinspectionLine>().Property(x => x.AcceptedQty).HasConversion(money);
        b.Entity<SalesDispatchLine>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<SalesDeliveryLine>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<BusinessPartner>().Property(x => x.CreditLimit).HasConversion(moneyNullable);
        b.Entity<ServiceAcceptanceLine>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<ContractAcceptancePlan>(e =>
        {
            e.HasIndex(x => new { x.ContractId, x.ContractLineNo, x.PlanNo }).IsUnique();
            e.HasOne<Contract>().WithMany().HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ContractAcceptancePlan>().Property(x => x.PlannedQty).HasConversion(money);
        b.Entity<ServiceMilestone>(e => { e.HasIndex(x => new { x.OrderId, x.OrderLineNo, x.MilestoneNo }).IsUnique(); e.HasIndex(x => x.AcceptanceId); });
        b.Entity<ServiceMilestone>().Property(x => x.Percentage).HasConversion(money);
        b.Entity<ServiceTimeEntry>(e => { e.HasIndex(x => new { x.OrderId, x.OrderLineNo, x.WorkDate }); e.HasIndex(x => x.AcceptanceId); });
        b.Entity<ServiceTimeEntry>().Property(x => x.Hours).HasConversion(money);
        b.Entity<CatalogGroup>().Property(x => x.DefaultCreditLimit).HasConversion(moneyNullable);
        b.Entity<CatalogGroup>().Property(x => x.DefaultVatRate).HasConversion(moneyNullable);
        b.Entity<BusinessPartner>().Property(x => x.PaymentDiscountPercent).HasConversion(moneyNullable);
        b.Entity<CommercialInvoice>().Property(x => x.PaymentDiscountPercent).HasConversion(moneyNullable);
        b.Entity<Item>().Property(x => x.SalePrice).HasConversion(moneyNullable);
        b.Entity<Item>().Property(x => x.AltFactor).HasConversion(moneyNullable);
        b.Entity<Item>().Property(x => x.DefaultVatRate).HasConversion(moneyNullable);
        b.Entity<Item>().Property(x => x.MinStock).HasConversion(moneyNullable);
        b.Entity<Item>().Property(x => x.ReorderQty).HasConversion(moneyNullable);
        b.Entity<BankStatement>().Property(x => x.OpeningBalance).HasConversion(money);
        b.Entity<BankStatement>().Property(x => x.ClosingBalance).HasConversion(money);
        b.Entity<BankStatementLine>().Property(x => x.Amount).HasConversion(money);
        b.Entity<StockDocumentLine>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<StockDocumentLine>().Property(x => x.Amount).HasConversion(moneyNullable);
        b.Entity<StockMovement>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<StockValuation>().Property(x => x.Value).HasConversion(money);
        b.Entity<StockValueAdjustment>().Property(x => x.Value).HasConversion(money);
        b.Entity<StockValueAdjustment>().Property(x => x.QuantityInStock).HasConversion(money);
        b.Entity<IssueCostAdjustment>().Property(x => x.Amount).HasConversion(money);
        b.Entity<IssueCostAdjustment>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<StockLotEntry>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<StockLotEntry>().Property(x => x.Value).HasConversion(moneyNullable);
        b.Entity<LandedCostSource>().Property(x => x.Amount).HasConversion(money);
        b.Entity<LandedCostTarget>().Property(x => x.Amount).HasConversion(money);
        b.Entity<LandedCostTarget>().Property(x => x.InventoryPart).HasConversion(money);
        b.Entity<LandedCostTarget>().Property(x => x.QuantityInStock).HasConversion(money);
        b.Entity<DrynessDailyRate>().Property(x => x.DrynessPercent).HasConversion(money);
        b.Entity<StockReservation>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<StockReservation>().Property(x => x.ConsumedQuantity).HasConversion(money);
        b.Entity<StockMeasurement>().Property(x => x.MeasuredMt).HasConversion(money);
        b.Entity<StockMeasurement>().Property(x => x.DrynessPercent).HasConversion(money);
        b.Entity<StockMeasurement>().Property(x => x.Bdmt).HasConversion(money);
        b.Entity<CommercialInvoiceLine>().Property(x => x.StockQuantity).HasConversion(moneyNullable);
        b.Entity<CommercialInvoiceLine>().Property(x => x.ReceiptValue).HasConversion(moneyNullable);
        b.Entity<CommercialInvoiceLine>().Property(x => x.AdvanceDifference).HasConversion(moneyNullable);
        b.Entity<CommercialInvoiceLine>().Property(x => x.BasisQuantity).HasConversion(money);
        b.Entity<CommercialInvoiceLine>().Property(x => x.Amount).HasConversion(money);
        b.Entity<CommercialInvoiceLine>().Property(x => x.FunctionalAmount).HasConversion(money);
        b.Entity<CommercialInvoiceLine>().Property(x => x.VatAmount).HasConversion(money);
        b.Entity<CommercialInvoiceLine>().Property(x => x.DiscountPercent).HasConversion(moneyNullable);
        b.Entity<CommercialInvoiceLine>().Property(x => x.DiscountAmount).HasConversion(money);
        b.Entity<CommercialInvoiceLine>().Property(x => x.FunctionalDiscountAmount).HasConversion(money);
        b.Entity<TradeOrderLine>().Property(x => x.DiscountPercent).HasConversion(moneyNullable);
        b.Entity<DiscountAgreementTier>().Property(x => x.Threshold).HasConversion(money);
        b.Entity<DiscountAgreementTier>().Property(x => x.Percent).HasConversion(money);
        b.Entity<DiscountAgreementRun>().Property(x => x.EligibleSales).HasConversion(money);
        b.Entity<DiscountAgreementRun>().Property(x => x.Percent).HasConversion(money);
        b.Entity<DiscountAgreementRun>().Property(x => x.Amount).HasConversion(money);
        b.Entity<DiscountAgreementRun>().Property(x => x.AccruedAmount).HasConversion(money);
        b.Entity<DiscountAccrual>().Property(x => x.Estimated).HasConversion(money);
        b.Entity<DiscountAccrual>().Property(x => x.Adjustment).HasConversion(money);
        b.Entity<DiscountAgreementRunInvoice>().Property(x => x.Amount).HasConversion(money);
        b.Entity<DiscountAgreementRunInvoice>().Property(x => x.AccruedAmount).HasConversion(money);
        b.Entity<DiscountSettlementInvoiceLink>().Property(x => x.Amount).HasConversion(money);
        b.Entity<TradeOrder>().Property(x => x.OverDeliveryTolerancePercent).HasConversion(money);
        b.Entity<TradeOrderLine>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<TradeOrderLine>().Property(x => x.UnitPrice).HasConversion(money);
        b.Entity<PurchaseRequestLine>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<PurchaseRequestLine>().Property(x => x.EstimatedPrice).HasConversion(moneyNullable);
        b.Entity<EInvoiceRecord>().Property(x => x.AmountBeforeVat).HasConversion(money);
        b.Entity<EInvoiceRecord>().Property(x => x.VatAmount).HasConversion(money);
        b.Entity<EInvoiceRecord>().Property(x => x.TotalPayment).HasConversion(money);
        b.Entity<EInvoiceRateLine>().Property(x => x.AmountBeforeVat).HasConversion(money);
        b.Entity<EInvoiceRateLine>().Property(x => x.VatAmount).HasConversion(money);
        b.Entity<TaxDeclarationLine>().Property(x => x.DeclaredAmount).HasConversion(money);
        b.Entity<TaxDossierLine>().Property(x => x.Computed).HasConversion(moneyNullable);
        b.Entity<TaxDossierLine>().Property(x => x.Amount).HasConversion(moneyNullable);
        b.Entity<TaxObligationEntry>().Property(x => x.Amount).HasConversion(money);
        b.Entity<CitIncentive>().Property(x => x.Revenue).HasConversion(money);
        b.Entity<CitIncentive>().Property(x => x.Cost).HasConversion(money);
        b.Entity<CitIncentive>().Property(x => x.ExemptIncome).HasConversion(money);
        b.Entity<CitIncentive>().Property(x => x.LossOffset).HasConversion(money);
        b.Entity<CitIncentive>().Property(x => x.StandardRate).HasConversion(money);
        b.Entity<CitIncentive>().Property(x => x.IncentiveRate).HasConversion(money);
        b.Entity<CitIncentive>().Property(x => x.ReliefPercent).HasConversion(money);
        b.Entity<CitIncentive>().Property(x => x.PriorOverpaid).HasConversion(money);
        b.Entity<CitIncentive>().Property(x => x.PaidInYear).HasConversion(money);
        b.Entity<CitAllocationUnit>().Property(x => x.Cost).HasConversion(money);
        b.Entity<CitAllocationUnit>().Property(x => x.PriorOverpaid).HasConversion(money);
        b.Entity<CitAllocationUnit>().Property(x => x.PaidInYear).HasConversion(money);
        b.Entity<Domain.Books.ConstructionProject>().Property(x => x.Budget).HasConversion(moneyNullable);
        b.Entity<Domain.Books.ConstructionCost>().Property(x => x.Amount).HasConversion(money);
        b.Entity<Domain.Trade.ConsignmentCost>().Property(x => x.Quantity).HasConversion(money); b.Entity<Domain.Trade.ConsignmentCost>().Property(x => x.Value).HasConversion(money);
        foreach (var prop in new[] { nameof(Domain.Assets.AssetRevaluation.OldCost), nameof(Domain.Assets.AssetRevaluation.OldWear), nameof(Domain.Assets.AssetRevaluation.NewCost), nameof(Domain.Assets.AssetRevaluation.NewWear) }) b.Entity<Domain.Assets.AssetRevaluation>().Property(prop).HasConversion(money);
        foreach (var prop in new[] { nameof(Domain.Assets.AssetRevaluation.RemainingUnits), nameof(Domain.Assets.AssetRevaluation.DecliningFactor) }) b.Entity<Domain.Assets.AssetRevaluation>().Property(prop).HasConversion(moneyNullable);
        foreach (var prop in new[] { nameof(Domain.Assets.AssetImprovement.OldCost), nameof(Domain.Assets.AssetImprovement.OldWear), nameof(Domain.Assets.AssetImprovement.NewCost), nameof(Domain.Assets.AssetImprovement.NewWear) }) b.Entity<Domain.Assets.AssetImprovement>().Property(prop).HasConversion(money);
        foreach (var prop in new[] { nameof(Domain.Assets.AssetImprovement.RemainingUnits), nameof(Domain.Assets.AssetImprovement.DecliningFactor) }) b.Entity<Domain.Assets.AssetImprovement>().Property(prop).HasConversion(moneyNullable);
        b.Entity<Domain.Assets.AssetImprovementSource>().Property(x => x.Amount).HasConversion(money);
        b.Entity<Domain.Assets.AssetRepairCostSource>().Property(x => x.Amount).HasConversion(money);
        b.Entity<LongTermAsset>().Property(x => x.TaxOriginalCostCap).HasConversion(moneyNullable);
        b.Entity<Domain.Assets.AssetInsurancePolicy>().Property(x => x.SumInsured).HasConversion(money);
        b.Entity<Domain.Assets.AssetInsurancePolicy>().Property(x => x.Premium).HasConversion(money);
        b.Entity<Domain.Assets.AssetInsuranceItem>().Property(x => x.SumInsured).HasConversion(moneyNullable);
        b.Entity<Domain.Assets.AssetInsuranceClaim>().Property(x => x.ClaimAmount).HasConversion(money);
        b.Entity<Domain.Assets.AssetInsuranceClaim>().Property(x => x.ApprovedAmount).HasConversion(moneyNullable);
        b.Entity<OverheadAllocationShare>().Property(x => x.Weight).HasConversion(money);
        b.Entity<Domain.Forms.FormRecord>().Property(x => x.Total).HasConversion(moneyNullable);
        b.Entity<Domain.Books.VatReliefEntry>().Property(x => x.Amount).HasConversion(money);
        b.Entity<CitAdjustment>().Property(x => x.Amount).HasConversion(money);
        b.Entity<CitLoss>().Property(x => x.Amount).HasConversion(money);
        b.Entity<CitLossUse>().Property(x => x.Amount).HasConversion(money);
        b.Entity<PitIncomeItem>().Property(x => x.Amount).HasConversion(money);
        b.Entity<PitIncomeItem>().Property(x => x.Insurance).HasConversion(money);
        b.Entity<PitIncomeItem>().Property(x => x.TaxWithheld).HasConversion(money);
        b.Entity<AssetRequest>().Property(x => x.EstimatedCost).HasConversion(money);
        foreach (var prop in new[] { nameof(Contract.ExchangeRate), nameof(Contract.TotalAmount), nameof(Contract.TaxAmount) }) b.Entity<Contract>().Property(prop).HasConversion(money);
        foreach (var prop in new[] { nameof(ContractLine.CommittedQty), nameof(ContractLine.UnitPrice), nameof(ContractLine.DiscountRate), nameof(ContractLine.TaxRate) }) b.Entity<ContractLine>().Property(prop).HasConversion(money);
        b.Entity<ContractMilestone>().Property(x => x.Percentage).HasConversion(moneyNullable);
        b.Entity<ContractMilestone>().Property(x => x.DueAmount).HasConversion(money);
        b.Entity<ContractMilestone>().Property(x => x.PaidAmount).HasConversion(money);
        b.Entity<ContractMilestonePayment>().Property(x => x.Amount).HasConversion(money);
        b.Entity<ContractAmendment>().Property(x => x.ValueChange).HasConversion(money);
        b.Entity<AssetRepair>().Property(x => x.EstimatedLaborCost).HasConversion(money);
        b.Entity<AssetRepair>().Property(x => x.EstimatedMaterialCost).HasConversion(money);
        b.Entity<AssetRepair>().Property(x => x.ActualLaborCost).HasConversion(moneyNullable);
        b.Entity<AssetRepairMaterial>().Property(x => x.QtyRequested).HasConversion(money);
        b.Entity<AssetRepairMaterial>().Property(x => x.QtyIssued).HasConversion(money);
        b.Entity<AssetRepairMaterial>().Property(x => x.UnitPrice).HasConversion(money);
        b.Entity<BomLine>().Property(x => x.QuantityPerUnit).HasConversion(money);
        b.Entity<BomLine>().Property(x => x.ScrapRate).HasConversion(money);
        b.Entity<ProductionOrderBomLine>().Property(x => x.QuantityPerUnit).HasConversion(money);
        b.Entity<ProductionOrderBomLine>().Property(x => x.ScrapRate).HasConversion(money);
        b.Entity<WorkCenter>().Property(x => x.LaborRatePerHour).HasConversion(money);
        b.Entity<WorkCenter>().Property(x => x.OverheadRatePerHour).HasConversion(money);
        b.Entity<ProductionOrder>().Property(x => x.PlannedQuantity).HasConversion(money);
        b.Entity<ProductionOrder>().Property(x => x.ActualQuantity).HasConversion(moneyNullable);
        b.Entity<ProductionOrder>().Property(x => x.MaterialCost).HasConversion(money);
        b.Entity<ProductionOrder>().Property(x => x.LaborCost).HasConversion(money);
        b.Entity<ProductionOrder>().Property(x => x.OverheadCost).HasConversion(money);
        b.Entity<ProductionOrder>().Property(x => x.TotalCost).HasConversion(money);
        b.Entity<ProductionOrder>().Property(x => x.UnitCost).HasConversion(money);
        b.Entity<ProductionConfirmation>().Property(x => x.LaborHours).HasConversion(money);
        b.Entity<ProductionConfirmation>().Property(x => x.MachineHours).HasConversion(money);
        b.Entity<ProductionConfirmation>().Property(x => x.LaborRate).HasConversion(money);
        b.Entity<ProductionConfirmation>().Property(x => x.OverheadRate).HasConversion(money);
        b.Entity<ProductionConfirmation>().Property(x => x.LaborCost).HasConversion(money);
        b.Entity<ProductionConfirmation>().Property(x => x.OverheadCost).HasConversion(money);
        b.Entity<LongTermAsset>().Property(x => x.OriginalCost).HasConversion(money);
        b.Entity<LongTermAsset>().Property(x => x.ResidualValue).HasConversion(money);
        b.Entity<LongTermAsset>().Property(x => x.OpeningAccumulated).HasConversion(money);
        b.Entity<AssetCostSource>().Property(x => x.Amount).HasConversion(money);
        b.Entity<DepreciationEntry>().Property(x => x.Amount).HasConversion(money);
        b.Entity<AssetExpenseSplit>().Property(x => x.Percent).HasConversion(money);
        b.Entity<AssetInfoVersion>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<AssetUsage>().Property(x => x.Quantity).HasConversion(money);
        b.Entity<AdjustmentRequestLine>().Property(x => x.Quantity).HasConversion(moneyNullable);
        b.Entity<AdjustmentRequestLine>().Property(x => x.Amount).HasConversion(moneyNullable);
        b.Entity<DebtWriteOffItem>().Property(x => x.Amount).HasConversion(money);
        b.Entity<DebtWriteOffItem>().Property(x => x.ProvisionUsed).HasConversion(money);
        b.Entity<Shareholder>().Property(x => x.CommittedCapital).HasConversion(money);
        b.Entity<CapitalMovement>().Property(x => x.Amount).HasConversion(money);
        b.Entity<DividendResolution>().Property(x => x.TotalAmount).HasConversion(money);
        b.Entity<DividendResolution>().Property(x => x.PitRatePercent).HasConversion(money);
        b.Entity<DividendLine>().Property(x => x.CapitalBasis).HasConversion(money);
        b.Entity<DividendLine>().Property(x => x.Gross).HasConversion(money);
        b.Entity<DividendLine>().Property(x => x.PitWithheld).HasConversion(money);
        b.Entity<DividendLine>().Property(x => x.Net).HasConversion(money);
        b.Entity<AdvanceRequest>().Property(x => x.Amount).HasConversion(money);
        b.Entity<AdvanceRequest>().Property(x => x.SpentAmount).HasConversion(moneyNullable);
        b.Entity<AdvanceSettlementLine>().Property(x => x.Amount).HasConversion(money);
        b.Entity<AdvanceSettlementLine>().Property(x => x.VatAmount).HasConversion(money);
        b.Entity<AdvanceSettlementLine>().Property(x => x.VatRate).HasConversion(moneyNullable);
        foreach (var prop in new[] { nameof(AdvanceSettlement.Spent), nameof(AdvanceSettlement.Refund), nameof(AdvanceSettlement.Payroll), nameof(AdvanceSettlement.Extra) }) b.Entity<AdvanceSettlement>().Property(prop).HasConversion(money);
        b.Entity<CashCount>().Property(x => x.CountedTotal).HasConversion(money);
        b.Entity<CashCount>().Property(x => x.BookBalance).HasConversion(moneyNullable);
        b.Entity<CashCount>().Property(x => x.Difference).HasConversion(moneyNullable);
        b.Entity<CashCountLine>().Property(x => x.Denomination).HasConversion(money);
        b.Entity<CashCount>().Property(x => x.BookValue).HasConversion(moneyNullable);
        b.Entity<Domain.Inventory.InventoryCountLine>().Property(x => x.BookQuantity).HasConversion(moneyNullable);
        b.Entity<Domain.Inventory.InventoryCountLine>().Property(x => x.BookValue).HasConversion(moneyNullable);
        b.Entity<Domain.Inventory.InventoryCountLine>().Property(x => x.CountedQuantity).HasConversion(money);
        b.Entity<Domain.Inventory.InventoryCountLine>().Property(x => x.DamagedQuantity).HasConversion(money);
        b.Entity<Domain.Inventory.InventoryCountLine>().Property(x => x.SurplusValue).HasConversion(moneyNullable);
        b.Entity<Domain.Trade.AllowanceRun>().Property(x => x.Required).HasConversion(money);
        b.Entity<Domain.Trade.AllowanceRun>().Property(x => x.Existing).HasConversion(money);
        b.Entity<Domain.Trade.AllowanceLine>().Property(x => x.Quantity).HasConversion(moneyNullable);
        b.Entity<Domain.Trade.AllowanceLine>().Property(x => x.Amount).HasConversion(money);
        b.Entity<Domain.Trade.AllowanceLine>().Property(x => x.Percent).HasConversion(moneyNullable);
        b.Entity<Domain.Trade.AllowanceLine>().Property(x => x.NetRealizable).HasConversion(moneyNullable);
        b.Entity<Domain.Trade.AllowanceLine>().Property(x => x.Required).HasConversion(money);
        b.Entity<Domain.Trade.DebtRecovery>().Property(x => x.Amount).HasConversion(money);
        b.Entity<Domain.Trade.DebtRecovery>().Property(x => x.ForeignAmount).HasConversion(moneyNullable);
        b.Entity<DebtWriteOffItem>().Property(x => x.ForeignAmount).HasConversion(moneyNullable);
        b.Entity<CapitalMovement>().Property(x => x.ForeignAmount).HasConversion(moneyNullable);
        b.Entity<LongTermAsset>().Property(x => x.DecliningFactor).HasConversion(moneyNullable);
        b.Entity<LongTermAsset>().Property(x => x.TotalUnits).HasConversion(moneyNullable);
        b.Entity<LongTermAsset>().Property(x => x.Quantity).HasConversion(moneyNullable);
        b.Entity<DepreciationEntrySplit>().Property(x => x.Amount).HasConversion(money);
        b.Entity<LoanContract>().Property(x => x.ContractAmount).HasConversion(money);
        b.Entity<LoanScheduleItem>().Property(x => x.PrincipalDue).HasConversion(money);
        b.Entity<LoanScheduleItem>().Property(x => x.InterestDue).HasConversion(money);
        b.Entity<LoanRate>().Property(x => x.AnnualRatePercent).HasConversion(money);
        b.Entity<LoanInterestEntry>().Property(x => x.Amount).HasConversion(money);
        b.Entity<LoanInterestEntry>().Property(x => x.ForeignAmount).HasConversion(moneyNullable);
        b.Entity<LoanInterestEntry>().Property(x => x.CapitalizedAmount).HasConversion(money);
        b.Entity<LoanContract>().Property(x => x.CapitalizationPercent).HasConversion(moneyNullable);
        b.Entity<Domain.Books.ConstructionHandoverLine>().Property(x => x.Amount).HasConversion(money);
        // Mọi số thập phân của bộ tính lương dùng chung cách lưu; thêm cột mới không phải khai lại ở đây.
        foreach (var type in new[] { typeof(PayrollInsurancePolicy), typeof(EmployeeCompensation), typeof(InternalPayrollRun), typeof(InternalPayrollLine) })
            foreach (var p in type.GetProperties().Where(p => p.CanWrite && (p.PropertyType == typeof(decimal) || p.PropertyType == typeof(decimal?))))
                b.Entity(type).Property(p.Name).HasConversion(p.PropertyType == typeof(decimal) ? money : moneyNullable);
        b.Entity<PayrollSheetLine>().Property(x => x.Gross).HasConversion(money);
        b.Entity<CostObject>().Property(x => x.PlannedUnitCost).HasConversion(money);
        b.Entity<ProductionCostRun>().Property(x => x.WipBalanceBefore).HasConversion(money);
        b.Entity<ProductionCostRun>().Property(x => x.ProvisionalValue).HasConversion(money);
        b.Entity<ProductionCostRun>().Property(x => x.ClosingWip).HasConversion(money);
        b.Entity<ProductionCostRun>().Property(x => x.OutputQuantity).HasConversion(money);
        b.Entity<ProductionCostRun>().Property(x => x.ActualCost).HasConversion(money);
        b.Entity<ProductionCostRun>().Property(x => x.Difference).HasConversion(money);
        b.Entity<ProductionCostRun>().Property(x => x.FixedOverhead).HasConversion(money);
        b.Entity<ProductionCostRun>().Property(x => x.CapacityPercent).HasConversion(moneyNullable);
        b.Entity<ProductionCostRun>().Property(x => x.NormalOutput).HasConversion(moneyNullable);
        b.Entity<ProductionCostRun>().Property(x => x.UnabsorbedOverhead).HasConversion(money);
        b.Entity<PayrollSheetLine>().Property(x => x.SocialInsurance).HasConversion(money);
        b.Entity<PayrollSheetLine>().Property(x => x.HealthInsurance).HasConversion(money);
        b.Entity<PayrollSheetLine>().Property(x => x.UnemploymentInsurance).HasConversion(money);
        b.Entity<PayrollSheetLine>().Property(x => x.PersonalIncomeTax).HasConversion(money);
        b.Entity<PayrollSheetLine>().Property(x => x.OtherDeduction).HasConversion(money);
        b.Entity<PayrollSheetLine>().Property(x => x.Net).HasConversion(money);
        b.Entity<PayrollSheetLine>().Property(x => x.EmployerSocialInsurance).HasConversion(money);
        b.Entity<PayrollSheetLine>().Property(x => x.EmployerHealthInsurance).HasConversion(money);
        b.Entity<PayrollSheetLine>().Property(x => x.EmployerUnemploymentInsurance).HasConversion(money);
        b.Entity<PayrollSheetLine>().Property(x => x.EmployerUnionFee).HasConversion(money);
    }

    /// <summary>
    /// Server databases (PostgreSQL): exact numeric columns — money and quantities numeric(19,4), rates numeric(18,6)
    /// (docs/02 ADR-05). Applied to every decimal property so a new entity cannot silently get a float type.
    /// </summary>
    private static void ApplyExactDecimalPrecision(ModelBuilder b)
    {
        foreach (var p in b.Model.GetEntityTypes().SelectMany(e => e.GetProperties())
                     .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
        {
            // Cột có hậu tố Rate giữ kiểu numeric(18,6) đã tạo; số chữ số lẻ được phép GHI là DecimalLimits, giống nhau ở cả hai loại cơ sở dữ liệu.
            if (p.Name.EndsWith("Rate", StringComparison.Ordinal) && p.Name != nameof(Domain.Trade.CommercialInvoiceLine.VatRate)) p.SetPrecision(18);
            else p.SetPrecision(19);
            p.SetScale(p.Name.EndsWith("Rate", StringComparison.Ordinal) && p.Name != nameof(Domain.Trade.CommercialInvoiceLine.VatRate) ? 6 : 4);
        }
    }

    /// <summary>
    /// Số chữ số lẻ và độ lớn mà một cột số thập phân nhận, giống nhau ở SQLite và PostgreSQL. Để mỗi bên tự quyết thì có số ghi được ở SQLite mà không chuyển được sang
    /// PostgreSQL (cột chữ của SQLite nhận bao nhiêu số lẻ cũng được), và ngược lại (cột numeric(18,6) nhận 6 số lẻ, còn SQLite lưu số nguyên × 10^4); PostgreSQL còn tự làm tròn mà không báo.
    /// Tỷ giá: 6 chữ số lẻ. Mọi số khác, kể cả lãi suất, thuế suất, tỷ lệ, hệ số và tỷ giá tham chiếu của hợp đồng: 4.
    /// </summary>
    public static (int Scale, decimal Max) DecimalLimits(IReadOnlyProperty p)
    {
        var scale = p.Name == nameof(JournalLine.ExchangeRate) && p.DeclaringType.ClrType != typeof(Domain.Trade.Contract) ? MoneyMath.RateScale : MoneyMath.StorageScale;
        return (scale, p.Name.EndsWith("Rate", StringComparison.Ordinal) ? 999_999_999_999m : 900_000_000_000_000m);
    }

    /// <summary>Vì sao cột không nhận số này; null = nhận.</summary>
    public static string? DecimalProblem(IReadOnlyProperty p, decimal value)
    {
        var (scale, max) = DecimalLimits(p);
        return !MoneyMath.HasAtMostDecimals(value, scale) ? $"{value.ToString(System.Globalization.CultureInfo.InvariantCulture)} có quá {scale} chữ số lẻ"
            : Math.Abs(value) > max ? $"{value.ToString(System.Globalization.CultureInfo.InvariantCulture)} quá lớn" : null;
    }

    private static void ApplySnakeCaseNames(ModelBuilder b)
    {
        foreach (var entity in b.Model.GetEntityTypes())
        {
            entity.SetTableName(ToSnake(entity.GetTableName() ?? entity.ClrType.Name));
            foreach (var p in entity.GetProperties()) p.SetColumnName(ToSnake(p.Name));
            foreach (var k in entity.GetKeys()) k.SetName(ToSnake(k.GetName() ?? ""));
            foreach (var fk in entity.GetForeignKeys()) fk.SetConstraintName(ToSnake(fk.GetConstraintName() ?? ""));
            foreach (var ix in entity.GetIndexes()) ix.SetDatabaseName(ToSnake(ix.GetDatabaseName() ?? ""));
        }
    }

    public static string ToSnake(string name)
    {
        var sb = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                if (i > 0 && name[i - 1] != '_' && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
                    sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
