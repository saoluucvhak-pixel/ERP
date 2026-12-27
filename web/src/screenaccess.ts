/**
 * Quyền để mở từng màn: đủ MỘT quyền trong danh sách là mở được. Khớp với quyền mà API đọc của màn đó đòi (máy chủ vẫn là nơi quyết định).
 * Màn không có trong bảng dùng mặc định: xem chứng từ hoặc xem báo cáo.
 */
const DEFAULT = ['voucher.view', 'report.view']
const REPORT = ['report.view']
const SCREEN_NEEDS: Record<string, readonly string[]> = {
  stock: ['voucher.view', 'stock.document'],
  assets: ['report.view', 'asset.manage'],
  advances: ['report.view', 'cash.document'], cashcount: ['report.view', 'cash.document'],
  procurement: REPORT, payroll: REPORT, production: REPORT, loans: REPORT, arap: REPORT, equity: REPORT, fx: REPORT, vat: REPORT, tax: REPORT,
  journal: REPORT, mainledger: REPORT, specialjournals: REPORT, detailforms: REPORT, ledger: REPORT, tb: REPORT, reports: REPORT, analysis: REPORT,
  dataentries: REPORT, dataaccounts: REPORT, datapartners: REPORT, dataaging: REPORT, datastock: REPORT, datainvoices: REPORT, dataassets: REPORT, dataforms: REPORT,
  orders: ['voucher.view'], trade: ['voucher.view'], revenue: ['voucher.view'], services: ['voucher.view'], bank: ['voucher.view'], cash: ['voucher.view'], vouchers: ['voucher.view'],
  admin: [],   // ai cũng đổi được mật khẩu của mình; phần quản trị bên trong tự kiểm quyền
}
/** Quyền lập chứng từ của từng mục "Thêm nhanh" và mục Nhập liệu ở ô tìm kiếm. */
const CREATE_NEEDS: Record<string, readonly string[]> = {
  cash: ['cash.document'], bank: ['bank.document'], orders: ['invoice.document'], trade: ['invoice.document'], revenue: ['invoice.document', 'stock.document'], procurement: ['stock.document'], stock: ['stock.document'],
  production: ['production.manage'], assets: ['asset.manage'], vouchers: ['voucher.create'],
  advances: ['cash.document'], cashcount: ['cash.document'], equity: ['cash.document'], paydiscount: ['cash.document'], fx: ['voucher.create'], loans: ['loan.manage'],
  contracts: ['invoice.document'], services: ['invoice.document'], salesapproval: ['invoice.document'], payroll: ['data.import'], opening: ['catalog.manage', 'voucher.create'],
}

export const canOpenScreen = (screen: string, has: (p: string) => boolean) => { const need = SCREEN_NEEDS[screen] ?? DEFAULT; return need.length === 0 || need.some(has) }
export const canCreateAt = (screen: string, has: (p: string) => boolean) => canOpenScreen(screen, has) && (CREATE_NEEDS[screen] === undefined || CREATE_NEEDS[screen].some(has))
/** Chưa có quyền nghiệp vụ nào ở công ty này (chỉ còn trang quản trị / đổi mật khẩu). */
export const hasNoWork = (screens: readonly string[], has: (p: string) => boolean) => !screens.some(s => s !== 'admin' && canOpenScreen(s, has))
