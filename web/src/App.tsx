import { setDistinctApprover, useDistinctApprover } from './approval'
import { AppearanceButton, PasswordButton, PrintPrefsButton, TwoFactorButton } from './DialogButton'
import { AskHost } from './AskHost'
import { Suspense, lazy, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { get, post, session, setForbiddenHandler, setSessionExpiredHandler } from './api'
import { askConfirm } from './ask'
import { FlowTab } from './Modules'
import { MODULES, firstTab, moduleOfScreen, tabStrip } from './appmodules'
import { TabMenu } from './TabMenu'
import { SETUP_CATALOGS } from './setupsteps'
import { QuickAdd } from './QuickAdd'
import { GlobalSearch } from './GlobalSearch'
import { followSection } from './sections'
import { PendingBanner } from './common'
import { loadWorkQueue, useWorkQueue } from './workqueue'
import { navStore } from './nav'
import { FirstPassword, Login } from './Login'
import { RequiredTwoFactor } from './TwoFactor'
import { PRODUCT_NAME } from './brand'
import { confirmLeave } from './unsaved'
import { hasPermission, setPermissions, usePermissions } from './perms'
import { canSeeScreen, hasNoWork } from './screenaccess'
import { isMobileRoute } from './mobileroute'

// Màn hình nghiệp vụ tải theo nhu cầu (mỗi màn một chunk): lần mở đầu chỉ tải khung, Tổng quan và màn đang mở.
const HomeLauncher = lazy(() => import('./Home').then(m => ({ default: m.HomeLauncher })))
const DashboardView = lazy(() => import('./Dashboard').then(m => ({ default: m.DashboardView })))
const MaintenanceHome = lazy(() => import('./MobileMaintenance').then(m => ({ default: m.MaintenanceHome })))
const MobileMaintenance = lazy(() => import('./MobileMaintenance').then(m => ({ default: m.MobileMaintenance })))
const AdminView = lazy(() => import('./Admin').then(m => ({ default: m.AdminView })))
const PayrollCalcView = lazy(() => import('./PayrollCalc').then(m => ({ default: m.PayrollCalcView })))
const AssetsView = lazy(() => import('./Assets').then(m => ({ default: m.AssetsView })))
const AssetCycleView = lazy(() => import('./AssetCycle').then(m => ({ default: m.AssetCycleView })))
const AssetCareView = lazy(() => import('./AssetCare').then(m => ({ default: m.AssetCareView })))
const DepreciationView = lazy(() => import('./Depreciation').then(m => ({ default: m.DepreciationView })))
const BankingView = lazy(() => import('./Banking').then(m => ({ default: m.BankingView })))
const CashDocsView = lazy(() => import('./CashDocs').then(m => ({ default: m.CashDocsView })))
const CatalogView = lazy(() => import('./Catalog').then(m => ({ default: m.CatalogView })))
const AnalysisView = lazy(() => import('./Analysis').then(m => ({ default: m.AnalysisView })))
const ReconciliationView = lazy(() => import('./Reconciliation').then(m => ({ default: m.ReconciliationView })))
const OpeningBalancesView = lazy(() => import('./OpeningBalances').then(m => ({ default: m.OpeningBalancesView })))
const FxView = lazy(() => import('./Fx').then(m => ({ default: m.FxView })))
const InventoryView = lazy(() => import('./Inventory').then(m => ({ default: m.InventoryView })))
const LoansView = lazy(() => import('./Loans').then(m => ({ default: m.LoansView })))
const OrdersView = lazy(() => import('./Orders').then(m => ({ default: m.OrdersView })))
const ContractsView = lazy(() => import('./Contracts').then(m => ({ default: m.ContractsView })))
const AdvancesView = lazy(() => import('./Advances').then(m => ({ default: m.AdvancesView })))
const CashCountView = lazy(() => import('./Advances').then(m => ({ default: m.CashCountView })))
const FormRecordsView = lazy(() => import('./FormRecords').then(m => ({ default: m.FormRecordsView })))
const EquityView = lazy(() => import('./Equity').then(m => ({ default: m.EquityView })))
const AllowancesView = lazy(() => import('./Allowances').then(m => ({ default: m.AllowancesView })))
const SalesApprovalsView = lazy(() => import('./SalesApprovals').then(m => ({ default: m.SalesApprovalsView })))
const ServiceAcceptancesView = lazy(() => import('./ServiceAcceptances').then(m => ({ default: m.ServiceAcceptancesView })))
const SpecialJournalsView = lazy(() => import('./SpecialJournals').then(m => ({ default: m.SpecialJournalsView })))
const DetailFormsView = lazy(() => import('./DetailForms').then(m => ({ default: m.DetailFormsView })))
const EInvoiceView = lazy(() => import('./Einvoice').then(m => ({ default: m.EInvoiceView })))
const DiscountsView = lazy(() => import('./Discounts').then(m => ({ default: m.DiscountsView })))
const PaymentDiscountView = lazy(() => import('./PaymentDiscount').then(m => ({ default: m.PaymentDiscountView })))
const GroupsView = lazy(() => import('./Groups').then(m => ({ default: m.GroupsView })))
const PayrollView = lazy(() => import('./Payroll').then(m => ({ default: m.PayrollView })))
const ProcurementView = lazy(() => import('./Procurement').then(m => ({ default: m.ProcurementView })))
const RevenueView = lazy(() => import('./Revenue').then(m => ({ default: m.RevenueView })))
const SetupView = lazy(() => import('./Setup').then(m => ({ default: m.SetupView })))
const AccountsView = lazy(() => import('./Masters').then(m => ({ default: m.AccountsView })))
const ItemsView = lazy(() => import('./Masters').then(m => ({ default: m.ItemsView })))
const CompanyBanksView = lazy(() => import('./Masters').then(m => ({ default: m.CompanyBanksView })))
const ImportView = lazy(() => import('./Masters').then(m => ({ default: m.ImportView })))
const ProductionView = lazy(() => import('./ProductionOrders').then(m => ({ default: m.ProductionView })))
const ReportEngineView = lazy(() => import('./ReportEngine').then(m => ({ default: m.ReportEngineView })))
const PeriodsView = lazy(() => import('./Periods').then(m => ({ default: m.PeriodsView })))
const TradeView = lazy(() => import('./Trade').then(m => ({ default: m.TradeView })))
const TaxView = lazy(() => import('./Tax').then(m => ({ default: m.TaxView })))
const VatView = lazy(() => import('./Vat').then(m => ({ default: m.VatView })))
const ResourceTaxView = lazy(() => import('./ResourceTax').then(m => ({ default: m.ResourceTaxView })))
const WithholdingTaxView = lazy(() => import('./WithholdingTax').then(m => ({ default: m.WithholdingTaxView })))
const CostCenterPnlView = lazy(() => import('./Management').then(m => ({ default: m.CostCenterPnlView })))
const BudgetsView = lazy(() => import('./Management').then(m => ({ default: m.BudgetsView })))
const DeferredView = lazy(() => import('./Deferred').then(m => ({ default: m.DeferredView })))
const CostCentersView = lazy(() => import('./Masters').then(m => ({ default: m.CostCentersView })))
const AccountLedgerView = lazy(() => import('./Reports').then(m => ({ default: m.AccountLedgerView })))
const GeneralJournalView = lazy(() => import('./MainBooks').then(m => ({ default: m.GeneralJournalView })))
const DataTableView = lazy(() => import('./DataTables').then(m => ({ default: m.DataTableView })))
const MainLedgerView = lazy(() => import('./MainBooks').then(m => ({ default: m.MainLedgerView })))
const ReceivablesView = lazy(() => import('./Reports').then(m => ({ default: m.ReceivablesView })))
const TrialBalanceView = lazy(() => import('./Reports').then(m => ({ default: m.TrialBalanceView })))
const VouchersView = lazy(() => import('./Vouchers').then(m => ({ default: m.VouchersView })))

interface Company { id: string; code: string; name: string; roles?: string[]; permissions?: string[] }

/** Các màn hình (tab) của phần mềm; phân hệ ở thanh bên xếp chúng thành tab theo cấu trúc trong Modules.tsx. */
const SCREENS = [
  { key: 'home', label: 'Tổng quan', el: () => <DashboardView /> },
  { key: 'cycles', label: 'Quản lý chu trình', el: (can: (screen: string) => boolean) => <HomeLauncher screens={LAUNCHER.filter(l => can('screen' in l ? l.screen : l.key))} /> },
  { key: 'contracts', label: 'Hợp đồng', el: () => <ContractsView /> },
  { key: 'orders', label: 'Đơn hàng', el: () => <OrdersView /> },
  { key: 'revenue', label: 'Bán hàng → Thu tiền', el: () => <RevenueView /> },
  { key: 'arap', label: 'Công nợ', el: () => <ReceivablesView /> },
  { key: 'procurement', label: 'Mua hàng → Thanh toán', el: () => <ProcurementView /> },
  { key: 'trade', label: 'Hóa đơn', el: () => <TradeView /> },
  { key: 'stock', label: 'Kho', el: () => <InventoryView /> },
  { key: 'production', label: 'Sản xuất', el: () => <ProductionView /> },
  { key: 'payroll', label: 'Lương', el: () => <PayrollView /> },
  { key: 'cash', label: 'Thu / Chi tiền', el: () => <CashDocsView /> },
  { key: 'advances', label: 'Tạm ứng', el: () => <AdvancesView /> },
  { key: 'cashcount', label: 'Kiểm kê quỹ', el: () => <CashCountView /> },
  { key: 'moneyforms', label: 'Kiểm kê ngoại tệ, vàng', el: () => <FormRecordsView key="money" area="money" /> },
  { key: 'stockforms', label: 'Bảng kê mua hàng, vật tư', el: () => <FormRecordsView key="stock" area="stock" /> },
  { key: 'payrollcalc', label: 'Lập bảng lương', el: () => <PayrollCalcView /> },
  { key: 'payrollforms', label: 'Thưởng, làm thêm, giao khoán', el: () => <FormRecordsView key="payroll" area="payroll" /> },
  { key: 'assetforms', label: 'Đánh giá lại TSCĐ', el: () => <FormRecordsView key="asset" area="asset" /> },
  { key: 'salesforms', label: 'Đại lý, thẻ quầy hàng', el: () => <FormRecordsView key="sales" area="sales" /> },
  { key: 'equity', label: 'Vốn góp, cổ tức', el: () => <EquityView /> },
  { key: 'allowances', label: 'Dự phòng', el: () => <AllowancesView /> },
  { key: 'salesapproval', label: 'Phê duyệt bán hàng', el: () => <SalesApprovalsView /> },
  { key: 'services', label: 'Nghiệm thu dịch vụ', el: () => <ServiceAcceptancesView /> },
  { key: 'einvoice', label: 'Hóa đơn điện tử', el: () => <EInvoiceView /> },
  { key: 'discounts', label: 'Chiết khấu thương mại', el: () => <DiscountsView /> },
  { key: 'paydiscount', label: 'Chiết khấu thanh toán', el: () => <PaymentDiscountView /> },
  { key: 'groups', label: 'Nhóm danh mục', el: () => <GroupsView /> },
  { key: 'bank', label: 'Ngân hàng', el: () => <BankingView /> },
  { key: 'fx', label: 'Ngoại tệ', el: () => <FxView /> },
  { key: 'loans', label: 'Vay', el: () => <LoansView /> },
  { key: 'vat', label: 'Thuế GTGT', el: () => <VatView /> },
  { key: 'tax', label: 'Hồ sơ và nghĩa vụ thuế', el: () => <TaxView /> },
  { key: 'resourcetax', label: 'Thuế tài nguyên, phí thu hộ', el: () => <ResourceTaxView /> },
  { key: 'withholding', label: 'Thuế nhà thầu, đầu tư vốn', el: () => <WithholdingTaxView /> },
  { key: 'assets', label: 'Tài sản cố định', el: () => <AssetsView kind="FixedAsset" /> },
  { key: 'tools', label: 'Công cụ dụng cụ', el: () => <AssetsView kind="Tool" /> },
  { key: 'prepaid', label: 'Chi phí trả trước', el: () => <AssetsView kind="Prepaid" /> },
  { key: 'depreciation', label: 'Khấu hao, phân bổ', el: () => <DepreciationView /> },
  { key: 'deferred', label: 'Lịch phân bổ', el: () => <DeferredView /> },
  { key: 'assetcycle', label: 'Mua sắm, bàn giao, kiểm kê', el: () => hasPermission('report.view') ? <AssetCycleView /> : <MaintenanceHome /> },
  { key: 'assetcare', label: 'Bảo hiểm, kiểm định', el: () => <AssetCareView /> },
  { key: 'vouchers', label: 'Chứng từ kế toán', el: () => <VouchersView /> },
  { key: 'journal', label: 'Sổ Nhật ký chung', el: () => <GeneralJournalView /> },
  { key: 'specialjournals', label: 'Sổ nhật ký đặc biệt', el: () => <SpecialJournalsView /> },
  { key: 'detailforms', label: 'Sổ chi tiết theo mẫu', el: () => <DetailFormsView /> },
  { key: 'mainledger', label: 'Sổ Cái', el: () => <MainLedgerView /> },
  { key: 'ledger', label: 'Sổ chi tiết / Sổ quỹ', el: () => <AccountLedgerView /> },
  { key: 'tb', label: 'Cân đối phát sinh', el: () => <TrialBalanceView /> },
  { key: 'reports', label: 'Báo cáo theo mẫu', el: () => <ReportEngineView /> },
  { key: 'catalog', label: 'Danh mục đối tượng', el: () => <CatalogView /> },
  { key: 'accounts', label: 'Hệ thống tài khoản', el: () => <AccountsView /> },
  { key: 'items', label: 'Kho, vật tư', el: () => <ItemsView /> },
  { key: 'companybanks', label: 'Tài khoản ngân hàng', el: () => <CompanyBanksView /> },
  { key: 'import', label: 'Nhập từ Excel/CSV', el: () => <ImportView /> },
  { key: 'setup', label: 'Thiết lập', el: () => <SetupView /> },
  { key: 'periods', label: 'Kỳ kế toán', el: () => <PeriodsView /> },
  { key: 'admin', label: 'Quản trị', el: () => <AdminView /> },
  { key: 'opening', label: 'Số dư ban đầu', el: () => <OpeningBalancesView /> },
  { key: 'reconciliation', label: 'Đối chiếu dữ liệu', el: () => <ReconciliationView /> },
  { key: 'dataentries', label: 'Dữ liệu bút toán', el: () => <DataTableView key="dataentries" name="dataentries" /> },
  { key: 'dataaccounts', label: 'Số dư, phát sinh tài khoản', el: () => <DataTableView key="dataaccounts" name="dataaccounts" /> },
  { key: 'datapartners', label: 'Dữ liệu công nợ', el: () => <DataTableView key="datapartners" name="datapartners" /> },
  { key: 'dataaging', label: 'Dữ liệu tuổi nợ', el: () => <DataTableView key="dataaging" name="dataaging" /> },
  { key: 'datastock', label: 'Dữ liệu tồn kho', el: () => <DataTableView key="datastock" name="datastock" /> },
  { key: 'datainvoices', label: 'Dữ liệu hóa đơn GTGT', el: () => <DataTableView key="datainvoices" name="datainvoices" /> },
  { key: 'dataassets', label: 'Dữ liệu tài sản', el: () => <DataTableView key="dataassets" name="dataassets" /> },
  { key: 'dataforms', label: 'Dữ liệu báo cáo tài chính', el: () => <DataTableView key="dataforms" name="dataforms" /> },
  { key: 'analysis', label: 'Phân tích tài chính', el: () => <AnalysisView /> },
  { key: 'costpnl', label: 'Kết quả theo bộ phận', el: () => <CostCenterPnlView /> },
  { key: 'budgets', label: 'Ngân sách', el: () => <BudgetsView /> },
  { key: 'costcenters', label: 'Bộ phận', el: () => <CostCentersView /> },
] as const
/** Màn hình "Việc cần làm" giữ nguyên: ô theo chu trình, mỗi ô một màn hình; bấm ô mở đúng tab trong phân hệ tương ứng. */
const LAUNCHER = [
  // Đơn và hóa đơn bán thuộc chu trình doanh thu, đơn và hóa đơn mua thuộc chu trình cung ứng: hai ô riêng, mỗi ô mở đúng phân hệ và đúng chiều.
  { key: 'contracts:Sales', screen: 'contracts', kind: 'Sales', group: 'Chu trình doanh thu', label: 'Hợp đồng bán' },
  { key: 'orders:Sales', screen: 'orders', kind: 'Sales', group: 'Chu trình doanh thu', label: 'Đơn bán hàng' },
  { key: 'revenue', group: 'Chu trình doanh thu', label: 'Bán hàng → Thu tiền' },
  { key: 'arap', group: 'Chu trình doanh thu', label: 'Công nợ phải thu / phải trả' },
  { key: 'trade:Sales', screen: 'trade', kind: 'Sales', group: 'Chu trình doanh thu', label: 'Hóa đơn bán hàng' },
  { key: 'salesapproval', group: 'Chu trình doanh thu', label: 'Phê duyệt bán hàng' },
  { key: 'services', group: 'Chu trình doanh thu', label: 'Nghiệm thu dịch vụ' },
  { key: 'einvoice:Sales', screen: 'einvoice', kind: 'Sales', group: 'Chu trình doanh thu', label: 'Hóa đơn điện tử (phát hành)' },
  { key: 'discounts:Sales', screen: 'discounts', kind: 'Sales', group: 'Chu trình doanh thu', label: 'Chiết khấu thương mại' },
  { key: 'paydiscount', group: 'Chu trình doanh thu', label: 'Chiết khấu thanh toán' },
  { key: 'salesforms', group: 'Chu trình doanh thu', label: 'Hàng đại lý, thẻ quầy hàng' },
  { key: 'contracts:Purchase', screen: 'contracts', kind: 'Purchase', group: 'Chu trình cung ứng', label: 'Hợp đồng mua' },
  { key: 'orders:Purchase', screen: 'orders', kind: 'Purchase', group: 'Chu trình cung ứng', label: 'Đơn mua hàng' },
  { key: 'procurement', group: 'Chu trình cung ứng', label: 'Mua hàng → Thanh toán' },
  { key: 'trade:Purchase', screen: 'trade', kind: 'Purchase', group: 'Chu trình cung ứng', label: 'Hóa đơn mua hàng' },
  { key: 'stock', group: 'Chu trình cung ứng', label: 'Kho (phiếu, kiểm kê, tồn)' },
  { key: 'stockforms', group: 'Chu trình cung ứng', label: 'Bảng kê mua hàng, vật tư còn lại' },
  { key: 'einvoice:Purchase', screen: 'einvoice', kind: 'Purchase', group: 'Chu trình cung ứng', label: 'Hóa đơn điện tử của nhà cung cấp' },
  { key: 'production', group: 'Chu trình chuyển đổi', label: 'Sản xuất (lệnh, giá thành)' },
  { key: 'payroll', group: 'Nhân sự – tiền lương', label: 'Lương' },
  { key: 'payrollcalc', group: 'Nhân sự – tiền lương', label: 'Lập bảng lương' },
  { key: 'payrollforms', group: 'Nhân sự – tiền lương', label: 'Thưởng, làm thêm giờ, giao khoán' },
  { key: 'cash', group: 'Quỹ & Ngân hàng', label: 'Thu / Chi tiền' },
  { key: 'bank', group: 'Quỹ & Ngân hàng', label: 'Ngân hàng' },
  { key: 'advances', group: 'Quỹ & Ngân hàng', label: 'Tạm ứng' },
  { key: 'cashcount', group: 'Quỹ & Ngân hàng', label: 'Kiểm kê quỹ' },
  { key: 'moneyforms', group: 'Quỹ & Ngân hàng', label: 'Kiểm kê quỹ ngoại tệ, vàng tiền tệ' },
  { key: 'assets', group: 'Tài sản, CCDC', label: 'Tài sản cố định' },
  { key: 'tools', group: 'Tài sản, CCDC', label: 'Công cụ dụng cụ' },
  { key: 'prepaid', group: 'Tài sản, CCDC', label: 'Chi phí trả trước' },
  { key: 'depreciation', group: 'Tài sản, CCDC', label: 'Khấu hao, phân bổ' },
  { key: 'deferred', group: 'Tài sản, CCDC', label: 'Lịch phân bổ doanh thu, chi phí' },
  { key: 'assetcycle', group: 'Tài sản, CCDC', label: 'Mua sắm, bàn giao, bảo trì, kiểm kê' },
  { key: 'assetcare', group: 'Tài sản, CCDC', label: 'Bảo hiểm, kiểm định' },
  { key: 'assetforms', group: 'Tài sản, CCDC', label: 'Đánh giá lại TSCĐ' },
  { key: 'vat', group: 'Thuế', label: 'Thuế GTGT' },
  { key: 'tax', group: 'Thuế', label: 'Hồ sơ và nghĩa vụ thuế' },
  { key: 'resourcetax', group: 'Thuế', label: 'Thuế tài nguyên, phí thu hộ' },
  { key: 'withholding', group: 'Thuế', label: 'Thuế nhà thầu, đầu tư vốn' },
  { key: 'vouchers', group: 'Tổng hợp & Tài chính', label: 'Chứng từ kế toán' },
  { key: 'journal', group: 'Tổng hợp & Tài chính', label: 'Sổ Nhật ký chung' },
  { key: 'specialjournals', group: 'Tổng hợp & Tài chính', label: 'Sổ nhật ký đặc biệt' },
  { key: 'mainledger', group: 'Tổng hợp & Tài chính', label: 'Sổ Cái' },
  { key: 'ledger', group: 'Tổng hợp & Tài chính', label: 'Sổ chi tiết / Sổ quỹ' },
  { key: 'detailforms', group: 'Tổng hợp & Tài chính', label: 'Sổ chi tiết theo mẫu' },
  { key: 'tb', group: 'Tổng hợp & Tài chính', label: 'Cân đối phát sinh' },
  { key: 'loans', group: 'Tổng hợp & Tài chính', label: 'Vay' },
  { key: 'equity', group: 'Tổng hợp & Tài chính', label: 'Vốn góp, cổ tức' },
  { key: 'fx', group: 'Tổng hợp & Tài chính', label: 'Ngoại tệ' },
  { key: 'allowances', group: 'Tổng hợp & Tài chính', label: 'Dự phòng nợ khó đòi, hàng tồn kho' },
  { key: 'periods', group: 'Tổng hợp & Tài chính', label: 'Kỳ kế toán' },
  { key: 'reconciliation', group: 'Tổng hợp & Tài chính', label: 'Đối chiếu dữ liệu' },
  { key: 'reports', group: 'Tổng hợp & Tài chính', label: 'Báo cáo theo mẫu' },
  { key: 'analysis', group: 'Tổng hợp & Tài chính', label: 'Phân tích tài chính' },
  { key: 'costpnl', group: 'Tổng hợp & Tài chính', label: 'Kết quả theo bộ phận' },
  { key: 'budgets', group: 'Tổng hợp & Tài chính', label: 'Ngân sách' },
  { key: 'dataentries', group: 'Bảng dữ liệu', label: 'Dữ liệu bút toán' },
  { key: 'dataaccounts', group: 'Bảng dữ liệu', label: 'Số dư, phát sinh tài khoản' },
  { key: 'datapartners', group: 'Bảng dữ liệu', label: 'Dữ liệu công nợ' },
  { key: 'dataaging', group: 'Bảng dữ liệu', label: 'Dữ liệu tuổi nợ' },
  { key: 'datastock', group: 'Bảng dữ liệu', label: 'Dữ liệu tồn kho' },
  { key: 'datainvoices', group: 'Bảng dữ liệu', label: 'Dữ liệu hóa đơn GTGT' },
  { key: 'dataassets', group: 'Bảng dữ liệu', label: 'Dữ liệu tài sản' },
  { key: 'dataforms', group: 'Bảng dữ liệu', label: 'Dữ liệu báo cáo tài chính' },
  { key: 'groups', group: 'Danh mục', label: 'Nhóm danh mục' },
  { key: 'catalog', group: 'Danh mục', label: 'Danh mục đối tượng' },
  { key: 'accounts', group: 'Danh mục', label: 'Hệ thống tài khoản' },
  { key: 'items', group: 'Danh mục', label: 'Kho, vật tư' },
  { key: 'companybanks', group: 'Danh mục', label: 'Tài khoản ngân hàng' },
  { key: 'costcenters', group: 'Danh mục', label: 'Bộ phận' },
  { key: 'import', group: 'Danh mục', label: 'Nhập từ Excel/CSV' },
  { key: 'setup', group: 'Thiết lập & Quản trị', label: 'Thiết lập' },
  { key: 'opening', group: 'Thiết lập & Quản trị', label: 'Số dư ban đầu' },
  { key: 'admin', group: 'Thiết lập & Quản trị', label: 'Quản trị' },
] as const
const SCREEN_LABELS: Record<string, string> = Object.fromEntries(SCREENS.map(s => [s.key, s.label]))

/**
 * Đơn hàng, hóa đơn, hợp đồng, nghiệm thu dịch vụ dùng chung màn hình cho hai chu trình. Mỗi phân hệ (Mua hàng / Bán hàng) chỉ thấy MỘT chiều:
 * nhãn tab nói rõ mua hay bán và số việc chờ chỉ tính chiều của phân hệ đó.
 */
const KIND_OF_MODULE: Record<string, 'Purchase' | 'Sales'> = { purchase: 'Purchase', sales: 'Sales' }
const KINDED_SCREENS = new Set(['orders', 'trade', 'services', 'einvoice', 'discounts'])   // 'paydiscount' cũng theo chiều của phân hệ nhưng không có số việc chờ riêng
const workKey = (moduleKey: string, screen: string) => (KIND_OF_MODULE[moduleKey] && KINDED_SCREENS.has(screen) ? `${screen}:${KIND_OF_MODULE[moduleKey]}` : screen)
const KIND_LABELS: Record<string, Record<string, string>> = {
  purchase: { orders: 'Đơn mua hàng', trade: 'Hóa đơn mua', contracts: 'Hợp đồng mua', arap: 'Công nợ phải trả', einvoice: 'HĐĐT nhà cung cấp', discounts: 'CK thương mại được hưởng', paydiscount: 'CK thanh toán được hưởng' },
  sales: { orders: 'Đơn bán hàng', trade: 'Hóa đơn bán', contracts: 'Hợp đồng bán', arap: 'Công nợ phải thu', discounts: 'CK thương mại cho khách', paydiscount: 'CK thanh toán cho khách' },
}
const tabLabel = (moduleKey: string, screen: string) => KIND_LABELS[moduleKey]?.[screen] ?? SCREEN_LABELS[screen]

export default function App() {
  const [token, setToken] = useState(session.token)
  // Danh sách công ty gắn với phiên đã tải nó: đổi phiên thì coi như chưa tải (không cần đặt lại trong effect).
  const [loaded, setLoaded] = useState<{ token: string | null; list: Company[] } | null>(null)
  const companies = loaded && loaded.token === token ? loaded.list : null
  const [companyId, setCompanyId] = useState(session.companyId)
  const [isSystemAdmin, setIsSystemAdmin] = useState(false)
  const [systemAdmin, setSystemAdmin] = useState(false)
  const [moduleKey, setModuleKey] = useState('home')
  const [tab, setTab] = useState<string>('home')
  const [navSeq, setNavSeq] = useState(0)   // tăng khi phải dựng lại màn đang mở cho một ý định mới (Thêm nhanh)
  const tabRef = useRef(tab)
  useEffect(() => { tabRef.current = tab })
  const appliedIntent = useRef('')
  const work = useWorkQueue()
  const [mobile, setMobile] = useState(isMobileRoute())
  const [expired, setExpired] = useState(false)
  const [mustChange, setMustChange] = useState(false)   // đang giữ mật khẩu do quản trị đặt hộ
  const [mustTotp, setMustTotp] = useState(false)       // hệ thống bắt buộc mã xác thực mà tài khoản chưa bật
  // A request refused as unauthenticated (session expired / revoked / server restarted) returns to the login screen instead of leaving empty lists.
  useEffect(() => { setSessionExpiredHandler(() => { setExpired(true); setToken(null); setLoaded(null); setSystemAdmin(false) }); return () => setSessionExpiredHandler(null) }, [])
  useEffect(() => { const h = () => setMobile(isMobileRoute()); window.addEventListener('hashchange', h); return () => window.removeEventListener('hashchange', h) }, [])

  useEffect(() => {
    if (!token) return
    get<Company[]>('/me/companies').then(list => setLoaded({ token, list }))
      .catch((e: { code?: string }) => { if (e?.code === 'PASSWORD_CHANGE_REQUIRED') { setMustChange(true); return } if (e?.code === 'TOTP_SETUP_REQUIRED') { setMustTotp(true); return } session.setToken(null); setToken(null) })
    get<{ isSystemAdmin: boolean }>('/me').then(m => setIsSystemAdmin(m.isSystemAdmin)).catch(() => setIsSystemAdmin(false))
  }, [token, mustChange, mustTotp])

  // Màn dùng chung giữa Mua hàng và Bán hàng (hợp đồng, đơn hàng, hóa đơn…): ở lại phân hệ đang mở nếu phân hệ đó có màn này,
  // không nhảy sang phân hệ đầu tiên chứa nó (trước đây "Hợp đồng bán" luôn nhảy vào Mua hàng).
  const moduleKeyRef = useRef(moduleKey)
  useEffect(() => { moduleKeyRef.current = moduleKey })
  useEffect(() => {
    navStore.go = async (key, kind, intent, options) => {
      const list = key === 'setup' ? SETUP_CATALOGS[intent?.setupTab ?? ''] : undefined   // danh mục trước đây là tab của Thiết lập
      if (list) { key = list; intent = undefined }
      const current = MODULES.find(x => x.key === moduleKeyRef.current)
      // Có chỉ định chiều bán / mua thì vào đúng phân hệ Bán hàng / Mua hàng (màn dùng chung đọc chiều từ phân hệ đang mở).
      const wanted = kind === 'Sales' ? 'sales' : kind === 'Purchase' ? 'purchase' : undefined
      const byKind = wanted ? MODULES.find(x => x.key === wanted && x.screens.includes(key)) : undefined
      const m = byKind ?? (current?.screens.includes(key) ? current : moduleOfScreen(key))
      if (!m) return false
      const intentKey = intent ? JSON.stringify(intent) : ''
      const sameScreen = m.key === moduleKeyRef.current && key === tabRef.current
      const rebuild = sameScreen && (!!intent || !!options?.reopen)
      // Đang ở đúng màn: chỉ dựng lại khi ý định khác cái đang mở. Nội dung nhập dở chưa lưu sẽ mất nên luôn hỏi trước, mỗi lần đi chỉ hỏi một câu.
      if (rebuild && !options?.reopen && intentKey === appliedIntent.current) return true
      const creates = intent && (intent.from || intent.voucherType || intent.stockType || intent.stockTab)
      if (rebuild && !options?.reopen && creates ? !await askConfirm('Mở lại màn hình này?', 'Màn hình sẽ mở lại cho chức năng mới. Nội dung đang nhập chưa lưu sẽ bị bỏ.', 'Mở lại', true) : !await confirmLeave()) return false
      navStore.intent = intent; navStore.intentDest = intent ? `${m.key}/${key}` : undefined; appliedIntent.current = intentKey
      if (rebuild) setNavSeq(n => n + 1)
      else { setModuleKey(m.key); setTab(key) }
      return true
    }
  }, [])
  // Sang màn khác thì về đầu trang, nếu không thanh chọn của màn mới bị khuất. Chạy trước các hiệu ứng tự cuộn tới biểu mẫu, khối, dòng của màn.
  useLayoutEffect(() => { window.scrollTo(0, 0) }, [moduleKey, tab, navSeq])
  // Khối cần xem trong màn dài (Sao lưu ở Quản trị, Kiểm kê ở Tài sản…).
  useEffect(() => { const s = navStore.intent?.section; return s ? followSection(s) : undefined }, [moduleKey, tab, navSeq])
  // Ý định gắn với màn đích: màn dùng lazy-load nên có thể dựng SAU lần commit này, không được xóa khi còn ở đúng màn đích;
  // rời màn đích (kể cả bấm tab tay) thì bỏ, để lần mở sau không thừa hưởng ý định cũ.
  useEffect(() => {
    if (navStore.intentDest !== `${moduleKey}/${tab}`) { navStore.intent = undefined; navStore.intentDest = undefined; appliedIntent.current = '' }
  }, [moduleKey, tab, navSeq])
  // Số việc đang chờ: tải khi vào công ty, khi mở lại Tổng quan / Quản lý chu trình, và sau khi ghi xong (gộp nhiều lần ghi liền nhau). Đổi tab khác không gọi máy chủ.
  const workKeyNow = token && companyId ? `${session.ownerId}|${companyId}` : ''
  const overview = tab === 'home' || tab === 'cycles' ? tab : ''
  const loadedFor = useRef<string | null>(null)
  useEffect(() => { if (overview || loadedFor.current !== workKeyNow) { loadedFor.current = workKeyNow; void loadWorkQueue(workKeyNow) } }, [workKeyNow, overview])
  useEffect(() => {
    let timer: ReturnType<typeof setTimeout> | undefined
    const written = () => { clearTimeout(timer); timer = setTimeout(() => void loadWorkQueue(workKeyNow), 400) }
    window.addEventListener('hak-written', written)
    return () => { clearTimeout(timer); window.removeEventListener('hak-written', written) }
  }, [workKeyNow])

  // Đổi công ty: bỏ mọi trạng thái điều hướng còn sót của công ty cũ (nguồn lập chứng từ, sổ cái nhảy tới, ý định mở chứng từ) để không dùng nhầm id của công ty khác.
  useEffect(() => { navStore.intent = undefined; navStore.intentDest = undefined; appliedIntent.current = '' }, [companyId])
  // Quyền tại công ty đang chọn: xóa quyền cũ trước khi tải; chưa tải được thì chưa vào màn nào. Bị máy chủ từ chối thì tải lại (quyền vừa đổi).
  const { state: permState } = usePermissions()
  const [permSeq, setPermSeq] = useState(0)
  useEffect(() => { setPermissions('loading') }, [token, companyId])
  useEffect(() => {
    if (!token || !companyId) return
    let live = true
    // Hết mọi vai trò ở công ty này thì máy chủ trả 403: coi là không còn quyền nào, khác với lỗi kết nối.
    // Mã người dùng phải có trước khi vào màn: bộ lọc nhớ trên máy tách theo người dùng và công ty (lỗi 6, 28/12/2026).
    Promise.all([get<string[]>('/me/permissions'), session.userId ? null : get<{ id: string }>('/me').then(m => session.setUser(m.id))])
      .then(([p]) => { if (live) setPermissions(p) }).catch((e: { status?: number }) => { if (live) setPermissions(e?.status === 403 ? [] : 'error') })
    return () => { live = false }
  }, [token, companyId, permSeq])
  useEffect(() => {
    // Nhiều lời từ chối liền nhau chỉ tải lại một lần, nhưng lời từ chối cuối cùng luôn được tính.
    let last = 0, timer: ReturnType<typeof setTimeout> | undefined
    setForbiddenHandler(() => { timer ??= setTimeout(() => { timer = undefined; last = Date.now(); setPermSeq(n => n + 1) }, Math.max(0, last + 5000 - Date.now())) })
    return () => { setForbiddenHandler(null); clearTimeout(timer) }
  }, [])

  // Nhãn "người khác duyệt" theo quy trình duyệt của công ty; chưa tải được thì giữ cách gọi chặt.
  useDistinctApprover()
  useEffect(() => {
    setDistinctApprover(true)
    if (!token || !companyId) return
    let live = true
    get<{ requireDistinctApprover: boolean }>('/settings/approval').then(r => { if (live) setDistinctApprover(r.requireDistinctApprover) }).catch(() => { /* giữ cách gọi chặt */ })
    return () => { live = false }
  }, [token, companyId])

  // Rời công ty / phiên: đi qua cùng một câu hỏi như khi rời màn.
  const switchCompany = async () => { if (!await confirmLeave()) return; session.setCompany(null); setCompanyId(null) }
  const logout = async () => {
    if (!await confirmLeave()) return
    try { await post('/auth/logout') } catch { /* already expired */ }
    session.setToken(null); session.setCompany(null); setCompanyId(null); setLoaded(null); setSystemAdmin(false); setToken(null); setMustChange(false); setMustTotp(false)
  }
  if (!token) return <><Login expired={expired} onLogin={t => { session.setToken(t); setToken(t); setExpired(false); setMustChange(false); setMustTotp(false) }} /><AppearanceButton className="skin-corner" /></>
  if (mustChange) return <FirstPassword onDone={() => setMustChange(false)} onLogout={logout} />
  if (mustTotp) return <RequiredTwoFactor onDone={() => setMustTotp(false)} onLogout={logout} />
  if (companies === null) return <div className="login"><div className="panel"><span className="muted">Đang tải…</span></div></div>
  if (systemAdmin) {
    // System administration needs no company: users, grants, backups (a fresh installation has no company role yet).
    return (
      <main className="main">
        <div className="toolbar"><button onClick={() => { setSystemAdmin(false); if (token) get<Company[]>('/me/companies').then(list => setLoaded({ token, list })).catch(() => undefined) }}>← Chọn công ty</button><PasswordButton /><TwoFactorButton /><button onClick={logout}>Đăng xuất</button></div>
        <Suspense fallback={<span className="muted">Đang tải…</span>}><AdminView /></Suspense>
        <AskHost />
      </main>
    )
  }
  const company = companies.find(c => c.id === companyId)
  if (!company) {
    return (
      <div className="login"><div className="panel">
        <h2>Chọn công ty</h2>
        {companies.length === 0 && <p className="muted">Tài khoản chưa được cấp quyền ở công ty nào{isSystemAdmin ? ' — dùng "Quản trị hệ thống" để cấp quyền.' : '.'}</p>}
        {companies.map(c => <button key={c.id} onClick={() => { session.setCompany(c.id); setCompanyId(c.id) }}>{c.code} – {c.name}{c.roles?.length ? ` (vai trò: ${c.roles.join(', ')})` : ''}</button>)}
        {isSystemAdmin && <button onClick={() => setSystemAdmin(true)}>Quản trị hệ thống (người dùng, sao lưu)</button>}
        <PasswordButton /><TwoFactorButton />
        <button onClick={logout}>Đăng xuất</button>
      </div></div>
    )
  }

  if (permState !== 'ready') return <div className="login"><div className="panel"><h2>{company.code} – {company.name}</h2>
    {permState === 'loading' ? <span className="muted">Đang tải quyền…</span> : <>
      <div className="msg error" role="alert">Chưa tải được quyền của bạn tại công ty này nên chưa mở màn nào.</div>
      <button className="primary" onClick={() => { setPermissions('loading'); setPermSeq(n => n + 1) }}>Tải lại</button></>}
    <button onClick={switchCompany}>Đổi công ty</button><button onClick={logout}>Đăng xuất</button></div></div>
  // Chưa có vai trò nghiệp vụ (ví dụ chỉ "Administrator"): nói rõ và chỉ người cần liên hệ, không gợi ý cấp quyền kế toán chỉ để vào được.
  if (hasNoWork(SCREENS.map(s => s.key), hasPermission)) {
    return (
      <div className="login"><div className="panel">
        <h2>{company.code} – {company.name}</h2>
        <div className="msg error">Tài khoản này chưa được cấp quyền làm việc tại công ty {company.code}{company.roles?.length ? <> (vai trò hiện có: <b>{company.roles.join(', ')}</b>)</> : ''}.</div>
        <p className="muted">Hãy báo quản trị hệ thống cấp vai trò đúng với công việc của bạn tại công ty này.{isSystemAdmin ? ' Bạn là quản trị hệ thống: mở Đổi công ty → Quản trị hệ thống → Người dùng & phân quyền.' : ''} Cấp xong bấm Tải lại quyền.</p>
        <button className="primary" onClick={() => setPermSeq(n => n + 1)}>Tải lại quyền</button>
        <PasswordButton /><TwoFactorButton />
        <button onClick={switchCompany}>Đổi công ty</button>
        <button onClick={logout}>Đăng xuất</button>
      </div></div>
    )
  }
  if (mobile) return <><Suspense fallback={<span className="muted">Đang tải…</span>}><MobileMaintenance company={`${company.code} – ${company.name}`} onFull={() => { window.location.hash = '' }} onLogout={logout} /></Suspense><AskHost /></>
  const can = (key: string) => canSeeScreen(key, hasPermission, isSystemAdmin)
  const modules = MODULES.map(m => ({ ...m, screens: m.screens.filter(can) })).filter(m => m.screens.length > 0)
  const module = modules.find(m => m.key === moduleKey) ?? modules[0]
  // Không có quyền ở phân hệ đang nhớ: mở phân hệ đầu tiên của người dùng; được dẫn tới đúng một màn không có quyền thì nói rõ màn đó.
  const shown = module.key === moduleKey || !(tab === 'flow' || tab === 'home' || can(tab)) ? tab : firstTab(module)
  // Cố ý ghi lúc render: màn dùng chung đọc chiều bán/mua ngay khi dựng (trước mọi effect).
  // oxlint-disable-next-line react/immutability
  navStore.kind = module.key === 'purchase' ? 'Purchase' : module.key === 'sales' ? 'Sales' : undefined   // đọc khi màn dùng chung được dựng
  const moduleCount = (m: (typeof MODULES)[number]) => m.screens.reduce((n, k) => n + (work[workKey(m.key, k)]?.count ?? 0), 0)
  const screenEl = (key: string) => can(key) ? SCREENS.find(s => s.key === key)?.el(can)
    : <div className="msg error" role="alert">Bạn không có quyền mở màn {SCREEN_LABELS[key]} tại công ty này. Cần dùng thì báo quản trị hệ thống.</div>
  const openModule = async (m: (typeof MODULES)[number]) => { if (!await confirmLeave()) return; setModuleKey(m.key); setTab(firstTab(m)) }
  const waiting = (screen: string) => work[workKey(module.key, screen)]?.count ?? 0
  const openTab = async (key: string) => { if (await confirmLeave()) { setModuleKey(module.key); setTab(key) } }
  return (
    <div className="shell">
      <nav className="sidebar" aria-label="Phân hệ">
        <h1>{PRODUCT_NAME}</h1>
        <div className="company">{company.code} – {company.name}</div>
        <GlobalSearch key={company.id} companyId={company.id} systemAdmin={isSystemAdmin} />
        <QuickAdd />
        {modules.map(m => <button key={m.key} className={m.key === module.key ? 'active' : ''} onClick={() => openModule(m)}>
          <span className="nav-icon" aria-hidden>{m.icon}</span>{m.label}{moduleCount(m) > 0 && <span className="nav-count" aria-label={`${moduleCount(m)} việc đang chờ`}>{moduleCount(m)}</span>}</button>)}
        <AppearanceButton />
        <PrintPrefsButton />
        <PasswordButton /><TwoFactorButton />
        <button onClick={switchCompany}>Đổi công ty</button>
        <button onClick={logout}>Đăng xuất</button>
      </nav>
      <div className="content">
        <div className="module-tabs" role="tablist" aria-label={module.label}>
          {module.flow.length > 0 && <button role="tab" aria-selected={shown === 'flow'} className={shown === 'flow' ? 'active' : ''} onClick={() => openTab('flow')}>Quy trình</button>}
          {tabStrip(module, hasPermission).map(t => 'group' in t
            ? <TabMenu key={t.group.label} label={t.group.label} current={shown} items={[
              ...t.group.screens.map(k => ({ key: k, label: tabLabel(module.key, k), count: waiting(k), open: () => openTab(k) })),
              ...(t.group.links ?? []).map(l => ({ key: l.label, label: l.label, count: 0, open: () => navStore.go?.(l.screen, undefined, l.intent) }))]} />
            : <button key={t.screen} role="tab" aria-selected={shown === t.screen} className={shown === t.screen ? 'active' : ''} onClick={() => openTab(t.screen)}>
              {tabLabel(module.key, t.screen)}{waiting(t.screen) > 0 && <span className="nav-count">{waiting(t.screen)}</span>}</button>)}
        </div>
        <main className="main" key={company.id + module.key + shown + ':' + navSeq}>
          <AskHost />
          <PendingBanner />
          <Suspense fallback={<span className="muted">Đang tải…</span>}>
            {shown === 'flow' ? <FlowTab module={module} labels={SCREEN_LABELS} counts={Object.fromEntries(module.screens.filter(k => waiting(k) > 0).map(k => [k, waiting(k)]))} />
              : screenEl(shown)}
          </Suspense>
        </main>
      </div>
    </div>
  )
}
