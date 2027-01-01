/** Ý định mở màn hình từ "Thêm nhanh": chiều bán/mua + loại chứng từ cụ thể, để mỗi nút mở ĐÚNG form (không phụ thuộc màn đang mở hay mặc định của màn). */
export type NavKind = 'Sales' | 'Purchase'
/** Chứng từ cần mở thẳng (từ danh sách việc cần làm). */
export type OpenType = 'voucher' | 'invoice' | 'stockDocument' | 'paymentOrder' | 'order' | 'contract' | 'advance' | 'serviceAcceptance' | 'productionOrder' | 'assetRequest' | 'purchaseRequest' | 'assetRepair' | 'partner' | 'item'
export interface OpenTarget { type: OpenType; id: string }
/** Nguồn để lập chứng từ mới ở màn đích. Chỉ mang khóa: màn đích tải lại nguồn theo phiên, công ty và quyền hiện tại, không tin số liệu của màn đi. */
export type SourceRef =
  | { type: 'contract'; id: string }                               // hợp đồng → đơn hàng
  | { type: 'order'; id: string }                                  // đơn hàng → phiếu kho, hoặc dịch vụ đã nghiệm thu → hóa đơn
  | { type: 'reservation'; id: string; orderId: string }           // phần giữ hàng → phiếu xuất đúng kho, đơn, dòng
  | { type: 'receivable'; partnerId: string; lineIds: string[] }   // khoản phải thu → phiếu đề nghị xóa nợ
  | { type: 'stockDocument'; id: string }                          // phiếu kho → hóa đơn
  | { type: 'openItems'; partnerId: string; lineIds: string[] }    // khoản công nợ mở → phiếu thu / chi
  | { type: 'fxItems'; accountId: string; partnerId: string; lineIds: string[] }   // khoản nguyên tệ còn mở → thu / chi ngoại tệ theo hóa đơn
  | { type: 'assetRequest'; id: string }                           // đề nghị mua sắm đã duyệt → thẻ tài sản
  | { type: 'assetRepair'; id: string }                            // phiếu sửa chữa đã đóng → thẻ phân bổ đại tu, hoặc tăng nguyên giá
export type SourceType = SourceRef['type']
/** Ba ý định khác nhau: `open` mở đúng một hồ sơ, `from` lập chứng từ mới từ nguồn, `list` mở danh sách đã lọc. */
export interface NavIntent {
  open?: OpenTarget
  from?: SourceRef
  /** Mở danh sách đúng tập hồ sơ (vd các lệnh chi vừa tạo) hoặc theo trạng thái. */
  list?: { ids?: string[]; status?: string; from?: string; to?: string }
  /** Công nợ: tài khoản và đối tượng cần chọn sẵn (ngày xem lấy ở `list.to`). Chỉ mang mã; màn đích tải lại theo quyền hiện tại. */
  debt?: { accountId: string; partnerId?: string }
  /** Sổ chi tiết: tài khoản và khoảng ngày. */
  ledger?: { accountId: string; from: string; to: string }
  /** Báo cáo theo mẫu: mẫu và kỳ cần chạy (màn đích tự chạy lại, không nhận số). */
  report?: { definitionId: string; from: string; to: string }
  /** Thiết lập: tab cần mở. */
  setupTab?: string
  /** Thu/Chi tiền: loại chứng từ (CR, CP, BR, BP) và nghiệp vụ (businessEvent). */
  voucherType?: 'CR' | 'CP' | 'BR' | 'BP'
  businessEvent?: string
  /** Kho: loại phiếu hoặc tab kiểm kê. */
  stockType?: 'Receipt' | 'Issue' | 'Transfer'
  stockTab?: 'docs' | 'count' | 'lots' | 'summary' | 'card' | 'costing' | 'landed' | 'bdmt' | 'reserve'
  /** Màn có nhiều tab / kỳ: tab và kỳ kế toán cần mở. */
  tab?: string
  /** Khối cần cuộn tới trong màn dài: giá trị `data-section` của khối. */
  section?: string
  /** Mở sẵn biểu mẫu lập mới của màn (biểu mẫu nằm sau một nút bấm). */
  create?: boolean
  /** Chữ điền sẵn vào ô tìm của danh sách ở màn đích (tìm nhanh Ctrl+K: "Xem tất cả", mở đối tượng, vật tư). Chỉ cho lần mở này. */
  search?: string
  /** Báo cáo theo mẫu: họ mẫu cần mở (B01, B02, B03, B09) khi chưa biết mẫu công ty đang dùng. */
  reportForm?: string
  periodId?: string
}
export interface QuickItem { label: string; screen: string; kind?: NavKind; intent?: NavIntent }
export interface QuickGroup { title: string; items: QuickItem[] }

export const QUICK_GROUPS: QuickGroup[] = [
  { title: 'Quỹ & Ngân hàng', items: [
    { label: 'Thu tiền', screen: 'cash', intent: { voucherType: 'CR', businessEvent: 'CUSTOMER_RECEIPT' } },
    { label: 'Chi tiền', screen: 'cash', intent: { voucherType: 'CP', businessEvent: 'EXPENSE' } },
    { label: 'Lệnh thanh toán ngân hàng', screen: 'bank' }] },
  { title: 'Mua hàng', items: [
    { label: 'Đơn mua hàng', screen: 'orders', kind: 'Purchase' },
    { label: 'Nhận hàng, nhập kho', screen: 'procurement', kind: 'Purchase' },
    { label: 'Hóa đơn mua', screen: 'trade', kind: 'Purchase' }] },
  { title: 'Bán hàng', items: [
    { label: 'Đơn bán hàng', screen: 'orders', kind: 'Sales' },
    { label: 'Lệnh bán, giao hàng', screen: 'revenue', kind: 'Sales' },
    { label: 'Hóa đơn bán', screen: 'trade', kind: 'Sales' }] },
  { title: 'Kho', items: [
    { label: 'Nhập kho', screen: 'stock', intent: { stockTab: 'docs', stockType: 'Receipt' } },
    { label: 'Xuất kho', screen: 'stock', intent: { stockTab: 'docs', stockType: 'Issue' } },
    { label: 'Kiểm kê', screen: 'stock', intent: { stockTab: 'count', create: true } }] },
  { title: 'Sản xuất', items: [{ label: 'Lệnh sản xuất', screen: 'production' }] },
  { title: 'Tài sản, CCDC', items: [
    { label: 'Tài sản cố định', screen: 'assets', intent: { create: true } },
    { label: 'Công cụ dụng cụ', screen: 'tools', intent: { create: true } },
    { label: 'Chi phí trả trước', screen: 'prepaid', intent: { create: true } },
    { label: 'Đề nghị mua sắm tài sản', screen: 'assetcycle' }] },
  { title: 'Tổng hợp & Tài chính', items: [{ label: 'Chứng từ nghiệp vụ khác', screen: 'vouchers' }] },
]
