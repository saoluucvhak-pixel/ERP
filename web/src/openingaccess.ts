/**
 * Quyền của từng thẻ nhập số dư ban đầu và thao tác hàng loạt, khớp đúng quyền mà máy chủ kiểm ở từng dịch vụ (rà soát đợt 23, chị chọn phương án 1 ngày 01/01/2027:
 * không thêm quyền, không đổi quyền mặc định; giao diện chỉ mở tác vụ người dùng làm được và nói rõ quyền còn thiếu). Máy chủ vẫn là nơi quyết định.
 */
export const PERMISSION_VI: Record<string, string> = {
  'voucher.view': 'xem chứng từ', 'report.view': 'xem báo cáo', 'voucher.create': 'lập chứng từ', 'voucher.submit': 'gửi duyệt', 'voucher.approve': 'duyệt chứng từ', 'voucher.post': 'ghi sổ',
  'catalog.manage': 'quản lý danh mục', 'config.manage': 'thiết lập hệ thống', 'stock.document': 'lập phiếu kho', 'asset.manage': 'quản lý tài sản', 'data.import': 'nhập dữ liệu',
}

/** Thẻ nhập → mọi quyền máy chủ đòi (đủ TẤT CẢ). Danh mục: catalog.manage; số dư: voucher.create; tồn kho: stock.document; thẻ tài sản: asset.manage; chuyển chứng từ: data.import và voucher.create. */
export const IMPORT_NEEDS: Record<string, readonly string[]> = {
  accounts: ['catalog.manage'], partners: ['catalog.manage'], items: ['catalog.manage'], groups: ['catalog.manage'], groupMembers: ['catalog.manage'],
  opening: ['voucher.create'], stock: ['stock.document'], assets: ['asset.manage'], vouchers: ['data.import', 'voucher.create'],
}
/** Đối chiếu số dư ban đầu (báo cáo), danh sách thiết lập (đọc chứng từ), gửi duyệt và duyệt, ghi sổ hàng loạt. */
export const ACTION_NEEDS: Record<string, readonly string[]> = {
  reconcile: ['report.view'], checklist: ['voucher.view'], submit: ['voucher.submit'], approvePost: ['voucher.approve', 'voucher.post'], openYear: ['config.manage'],
}

const label = (p: string) => `${PERMISSION_VI[p] ?? p} (${p})`

/** Quyền còn thiếu cho một thẻ nhập hay một thao tác; rỗng là làm được. */
export const missingFor = (needs: readonly string[] | undefined, has: (p: string) => boolean) => (needs ?? []).filter(p => !has(p))

/** Câu báo quyền còn thiếu, hoặc undefined khi đủ quyền. */
export function missingText(needs: readonly string[] | undefined, has: (p: string) => boolean): string | undefined {
  const miss = missingFor(needs, has)
  return miss.length === 0 ? undefined : `Cần quyền ${miss.map(label).join(' và ')}.`
}

/**
 * Quyền quản trị công ty (ADMIN: thiết lập, danh mục) đứng riêng không mở được màn Thiết lập, tài khoản, vật tư, nhập số dư vì các màn này còn đọc chứng từ hoặc báo cáo.
 * Không tự cấp quyền xem sổ; nói rõ vai trò phối hợp ở màn phân vai. Ngược lại người làm kế toán mà thiếu config.manage thì không mở năm, đặt phương pháp giá được.
 */
export function roleSetupNote(codes: ReadonlySet<string>): string | null {
  const reads = codes.has('voucher.view') || codes.has('report.view')
  if ((codes.has('config.manage') || codes.has('catalog.manage')) && !reads)
    return 'Chỉ có quyền quản trị công ty (thiết lập, danh mục) nên chưa mở được màn Thiết lập, Hệ thống tài khoản, Kho và vật tư, Số dư ban đầu: các màn này còn đọc chứng từ hoặc báo cáo. '
      + 'Người chịu trách nhiệm mở năm, đặt phương pháp giá và danh mục cần thêm một vai trò kế toán (ví dụ Kế toán trưởng) tại công ty này; hoặc để người quản trị và kế toán trưởng phối hợp.'
  if (reads && codes.has('voucher.create') && !codes.has('config.manage'))
    return 'Không có quyền thiết lập hệ thống (config.manage): không tự mở năm tài chính, đặt phương pháp tính giá được. Việc này do người có vai trò quản trị công ty (ADMIN) làm.'
  return null
}
