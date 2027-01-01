export interface SetupStep { key: string; title: string; done: boolean; detail: string }
export interface SetupChecklist { asOf: string; vatQuarterly?: boolean | null; hasFiscalYear: boolean; steps: SetupStep[] }
export type SetupTarget = { tab: string; label: string } | { screen: string; label: string }

/** Các tab danh mục trước đây nằm trong màn Thiết lập, nay là màn riêng ở phân hệ Danh mục. */
export const SETUP_CATALOGS: Record<string, string> = { accounts: 'accounts', stock: 'items', banks: 'companybanks', import: 'import' }

export interface SetupItem { label: string; /** Phần nằm trong màn Thiết lập. */ tab?: string; /** Màn riêng, mở ở phân hệ của nó. */ screen?: string }
/** Danh mục dọc của màn Thiết lập. Danh mục và số dư đầu kỳ chỉ có một màn nhập, ở đây là lối mở tới màn đó. */
export const SETUP_MENU: { title: string; items: SetupItem[] }[] = [
  { title: 'Khởi tạo & Chuyển tiếp', items: [{ label: 'Thiết lập ban đầu', tab: 'start' }, { label: 'Năm tài chính', tab: 'years' }, { label: 'Số dư ban đầu', screen: 'opening' }, { label: 'Nhập Excel/CSV', screen: 'import' }, { label: 'Chế độ kế toán', tab: 'regime' }] },
  { title: 'Hạch toán & Thuế', items: [{ label: 'Hệ thống tài khoản', screen: 'accounts' }, { label: 'Vai trò tài khoản', tab: 'roles' }, { label: 'Hạch toán tự động & Kết chuyển', tab: 'auto' }, { label: 'Kỳ kê khai GTGT', tab: 'vat' }] },
  { title: 'Kho, Chứng từ & In', items: [{ label: 'Kho & Vật tư', screen: 'items' }, { label: 'Tài khoản ngân hàng', screen: 'companybanks' }, { label: 'Bộ mã chứng từ', tab: 'numbering' }, { label: 'Quy trình duyệt', tab: 'approval' }, { label: 'Mẫu in', tab: 'print' }] },
]
const TABS = new Set(SETUP_MENU.flatMap(g => g.items).flatMap(i => i.tab ?? []))
export const isSetupTab = (tab: string | undefined): tab is string => tab !== undefined && TABS.has(tab)

/** Nơi xử lý của từng việc: một tab của màn Thiết lập hoặc một màn khác. Kỳ kê khai thuế sửa ngay tại danh sách nên không có. */
export function stepTarget(key: string, hasFiscalYear: boolean): SetupTarget | null {
  switch (key) {
    case 'regime': return { screen: 'admin', label: 'Mở Quản trị' }   // xác minh chế độ làm ở Quản trị; tab Chế độ kế toán chỉ để chuyển chế độ
    case 'accounts': return { screen: 'accounts', label: 'Mở Hệ thống tài khoản' }
    case 'roles': return { tab: 'roles', label: 'Mở Vai trò tài khoản' }
    case 'stock': return { screen: 'items', label: 'Mở Kho, vật tư' }
    case 'closing': return { tab: 'auto', label: 'Mở Hạch toán tự động' }
    case 'approval': return { tab: 'approval', label: 'Mở Quy trình duyệt' }
    case 'operation': return { screen: 'admin', label: 'Mở Quản trị' }   // cấp vai trò có quyền gửi duyệt, ghi sổ ở Người dùng và phân quyền
    case 'opening': return hasFiscalYear ? { screen: 'opening', label: 'Mở Số dư ban đầu' } : { tab: 'years', label: 'Mở Năm tài chính' }
    default: return null
  }
}
