/**
 * Quyền để mở từng màn: đủ MỘT quyền trong danh sách là mở được. Khớp với quyền mà API đọc của màn đó đòi (máy chủ vẫn là nơi quyết định).
 * Màn không có trong bảng dùng mặc định: xem chứng từ hoặc xem báo cáo.
 */
const DEFAULT = ['voucher.view', 'report.view']
const REPORT = ['report.view']
const SCREEN_NEEDS: Record<string, readonly string[]> = {
  stock: ['voucher.view', 'stock.document'],
  assets: REPORT, tools: REPORT, prepaid: REPORT, depreciation: REPORT,
  assetcare: ['report.view', 'asset.manage'], assetcycle: ['report.view', 'asset.manage'],   // người chỉ có quyền tài sản thấy trang bảo trì
  advances: ['report.view', 'cash.document'], cashcount: ['report.view', 'cash.document'],
  moneyforms: ['report.view', 'cash.document'], stockforms: ['report.view', 'stock.document'], salesforms: ['report.view', 'invoice.document'], payrollforms: ['sensitive.view'], payrollcalc: ['sensitive.view', 'config.manage'], assetforms: REPORT,
  procurement: REPORT, payroll: REPORT, production: REPORT, loans: REPORT, arap: REPORT, equity: REPORT, fx: REPORT, allowances: REPORT, vat: REPORT, tax: REPORT,
  journal: REPORT, mainledger: REPORT, specialjournals: REPORT, detailforms: REPORT, ledger: REPORT, tb: REPORT, reports: REPORT, analysis: REPORT, reconciliation: REPORT,
  dataentries: REPORT, dataaccounts: REPORT, datapartners: REPORT, dataaging: REPORT, datastock: REPORT, datainvoices: REPORT, dataassets: REPORT, dataforms: REPORT,
  orders: ['voucher.view'], trade: ['voucher.view'], revenue: ['voucher.view'], services: ['voucher.view'], bank: ['voucher.view'], cash: ['voucher.view'], vouchers: ['voucher.view'],
  costcenters: ['voucher.view', 'report.view', 'catalog.manage', 'invoice.document', 'voucher.create'], costpnl: REPORT, budgets: REPORT, deferred: ['report.view', 'voucher.create'],
  resourcetax: ['report.view', 'tax.prepare', 'voucher.create', 'config.manage', 'catalog.manage'], withholding: ['report.view', 'tax.prepare', 'voucher.create', 'config.manage'],
  admin: ['audit.view'],   // quản trị hệ thống mở được dù không có quyền này: xem canSeeScreen
  // Rà soát đợt 23 (phương án 1): người lập số dư, phiếu kho, thẻ tài sản mở được màn dù không có quyền xem sổ; mỗi thẻ vẫn khóa theo quyền dịch vụ (openingaccess.ts).
  // Quyền quản trị công ty (thiết lập, danh mục) đứng riêng không mở màn này: phương án 1 giữ tách quản trị khỏi nghiệp vụ, màn phân vai báo cần vai trò kế toán đi kèm.
  // data.import đơn lẻ không đủ cho thẻ nào.
  opening: [...DEFAULT, 'voucher.create', 'stock.document', 'asset.manage'],
}
/** Quyền lập chứng từ của từng mục "Thêm nhanh" và mục Nhập liệu ở ô tìm kiếm. */
const CREATE_NEEDS: Record<string, readonly string[]> = {
  cash: ['cash.document'], bank: ['bank.document'], orders: ['invoice.document'], trade: ['invoice.document'], revenue: ['invoice.document', 'stock.document'], procurement: ['stock.document'], stock: ['stock.document'],
  production: ['production.manage'], assets: ['asset.manage'], tools: ['asset.manage'], prepaid: ['asset.manage'], assetcycle: ['asset.manage'], assetcare: ['asset.manage'], vouchers: ['voucher.create'],
  advances: ['cash.document'], cashcount: ['cash.document'], equity: ['cash.document'], paydiscount: ['cash.document'], fx: ['voucher.create'], allowances: ['voucher.create'], loans: ['loan.manage'],
  moneyforms: ['cash.document'], stockforms: ['stock.document'], salesforms: ['invoice.document'], payrollforms: ['data.import'], payrollcalc: ['voucher.create'], assetforms: ['asset.manage'],
  contracts: ['invoice.document'], services: ['invoice.document'], salesapproval: ['invoice.document'], payroll: ['data.import'], opening: ['catalog.manage', 'voucher.create', 'stock.document', 'asset.manage'],
  costcenters: ['catalog.manage'], budgets: ['voucher.create', 'config.manage'], deferred: ['voucher.create'], resourcetax: ['tax.prepare', 'voucher.create', 'config.manage'], withholding: ['voucher.create', 'tax.prepare'],
}

export const canOpenScreen = (screen: string, has: (p: string) => boolean) => { const need = SCREEN_NEEDS[screen] ?? DEFAULT; return need.length === 0 || need.some(has) }
/** Màn hiện trên menu của người đang đăng nhập: Quản trị mở cho quản trị hệ thống và người xem nhật ký kiểm toán. Đổi mật khẩu nằm ở chân thanh bên, không cần màn này. */
export const canSeeScreen = (screen: string, has: (p: string) => boolean, isSystemAdmin: boolean) => (screen === 'admin' && isSystemAdmin) || canOpenScreen(screen, has)
export const canCreateAt = (screen: string, has: (p: string) => boolean) => canOpenScreen(screen, has) && (CREATE_NEEDS[screen] === undefined || CREATE_NEEDS[screen].some(has))
/** Chưa có quyền nghiệp vụ nào ở công ty này (chỉ còn trang quản trị). */
export const hasNoWork = (screens: readonly string[], has: (p: string) => boolean) => !screens.some(s => s !== 'admin' && canOpenScreen(s, has))
