export interface SetupStep { key: string; title: string; done: boolean; detail: string }
export interface SetupChecklist { asOf: string; vatQuarterly?: boolean | null; hasFiscalYear: boolean; steps: SetupStep[] }
export type SetupTarget = { tab: string; label: string } | { screen: string; label: string }

/** Các tab danh mục trước đây nằm trong màn Thiết lập, nay là màn riêng ở phân hệ Danh mục. */
export const SETUP_CATALOGS: Record<string, string> = { accounts: 'accounts', stock: 'items', banks: 'companybanks', import: 'import' }

/** Nơi xử lý của từng việc: một tab của màn Thiết lập hoặc một màn khác. Kỳ kê khai thuế sửa ngay tại danh sách nên không có. */
export function stepTarget(key: string, hasFiscalYear: boolean): SetupTarget | null {
  switch (key) {
    case 'regime': return { screen: 'admin', label: 'Mở Quản trị' }   // xác minh chế độ làm ở Quản trị; tab Chế độ kế toán chỉ để chuyển chế độ
    case 'accounts': return { screen: 'accounts', label: 'Mở Hệ thống tài khoản' }
    case 'roles': return { tab: 'roles', label: 'Mở Vai trò tài khoản' }
    case 'stock': return { screen: 'items', label: 'Mở Kho, vật tư' }
    case 'closing': return { tab: 'auto', label: 'Mở Hạch toán tự động' }
    case 'approval': return { tab: 'approval', label: 'Mở Quy trình duyệt' }
    case 'opening': return hasFiscalYear ? { screen: 'opening', label: 'Mở Số dư ban đầu' } : { tab: 'years', label: 'Mở Năm tài chính' }
    default: return null
  }
}
