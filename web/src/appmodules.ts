import type { NavIntent } from './navIntents'

/** Một nút trên sơ đồ quy trình: bấm để mở tab (màn hình) tương ứng. */
export interface FlowNode { label: string; icon: string; screen: string; /** Tab mở sẵn của màn đích. */ tab?: string; /** Luồng chứa nghiệp vụ này, khi phân hệ có nhiều luồng. */ lane?: string }

export interface ModuleLink { label: string; screen: string; /** Tab mở sẵn ở màn Thiết lập. */ tab?: string }

/** Mục trong nút nhóm không phải là màn của phân hệ: mở một màn ở phân hệ khác. `needs` là quyền phải có để thấy mục. */
export interface TabLink { label: string; screen: string; intent: NavIntent; needs: string }
/** Nút nhóm trên hàng tab: gom các màn ít dùng hơn vào một bảng chọn. */
export interface TabGroup { label: string; screens: string[]; links?: TabLink[] }

export interface AppModule {
  key: string
  label: string
  icon: string
  /** Các màn hình (khóa trong bảng màn hình của App) hiện thành tab, sau tab "Quy trình" nếu phân hệ có sơ đồ. */
  screens: string[]
  /** Các màn trong `screens` được gom vào nút nhóm; nút nằm ở chỗ của màn đầu tiên trong nhóm. */
  groups?: TabGroup[]
  title: string
  flow: FlowNode[]
  reports: ModuleLink[]
  catalogs: ModuleLink[]
}

const CAT_PARTNERS: ModuleLink = { label: 'Khách hàng, nhà cung cấp', screen: 'catalog' }

const CAT_SETUP: ModuleLink = { label: 'Tùy chọn', screen: 'setup', tab: 'auto' }

const LANES = { books: 'Chứng từ & Sổ sách', funding: 'Vay, Vốn & Ngoại tệ', closing: 'Khóa kỳ, BCTC & Phân tích' } as const

/**
 * Cấu trúc phân hệ theo mẫu giao diện chị gửi: mỗi phân hệ một mục ở thanh bên; bên trong tab "Quy trình" vẽ các nghiệp vụ nối nhau theo thứ tự các khâu
 * của chu trình (docs/10), bên phải là các báo cáo, dưới cùng là lối tắt danh mục. Màn hình cũ vẫn giữ nguyên, chỉ được xếp vào tab của phân hệ.
 */
export const MODULES: AppModule[] = [
  { key: 'home', label: 'Tổng quan', icon: '▦', screens: ['home', 'cycles'], title: 'Tổng quan', flow: [], reports: [], catalogs: [] },
  {
    key: 'money', label: 'Quỹ & Ngân hàng', icon: '💵', screens: ['cash', 'bank', 'advances', 'cashcount', 'moneyforms'], title: 'NGHIỆP VỤ QUỸ, NGÂN HÀNG',
    flow: [
      { label: 'Thu tiền', icon: '🧾', screen: 'cash' }, { label: 'Đề nghị chi tiền (từ chấp nhận thanh toán, lương)', icon: '📝', screen: 'bank' }, { label: 'Chi tiền', icon: '💸', screen: 'cash' },
      { label: 'Lệnh thanh toán ngân hàng', icon: '🏦', screen: 'bank' }, { label: 'Đối chiếu ngân hàng', icon: '✅', screen: 'bank', tab: 'recon' }, { label: 'Tạm ứng, hoàn ứng', icon: '🧳', screen: 'advances' }, { label: 'Kiểm kê quỹ', icon: '🪙', screen: 'cashcount' }, { label: 'Kiểm kê quỹ ngoại tệ, vàng tiền tệ', icon: '🥇', screen: 'moneyforms' },
      { label: 'Thu, chi ngoại tệ', icon: '💱', screen: 'fx' },
    ],
    reports: [{ label: 'Sổ quỹ tiền mặt, sổ tiền gửi', screen: 'ledger' }, { label: 'Tuổi nợ tạm ứng, biên bản kiểm kê quỹ', screen: 'advances' }, { label: 'Dự báo dòng tiền (Tổng quan)', screen: 'home' }, { label: 'Đối chiếu sao kê ngân hàng', screen: 'bank' }],
    catalogs: [{ label: 'Tài khoản ngân hàng (công ty, đối tượng)', screen: 'companybanks' }, CAT_PARTNERS, CAT_SETUP],
  },
  {
    key: 'purchase', label: 'Mua hàng', icon: '🛒', screens: ['procurement', 'orders', 'trade', 'arap', 'contracts', 'services', 'einvoice', 'discounts', 'paydiscount'],
    groups: [{ label: 'Nghiệp vụ khác', screens: ['einvoice', 'discounts', 'paydiscount'], links: [{ label: 'Phân bổ chi phí mua (ở Kho)', screen: 'stock', intent: { stockTab: 'landed' }, needs: 'voucher.view' }] }], title: 'NGHIỆP VỤ MUA HÀNG',
    flow: [
      { label: 'Cần đặt hàng', icon: '📋', screen: 'procurement' }, { label: 'Hợp đồng mua', icon: '📑', screen: 'contracts' }, { label: 'Đơn mua hàng', icon: '📝', screen: 'orders' }, { label: 'Nhận hàng, kiểm nghiệm, nhập kho', icon: '📦', screen: 'procurement' },
      { label: 'Nghiệm thu dịch vụ', icon: '🧾', screen: 'services' }, { label: 'Hóa đơn mua', icon: '📄', screen: 'trade' }, { label: 'Chấp nhận thanh toán', icon: '✔️', screen: 'procurement' }, { label: 'Thanh toán', icon: '💸', screen: 'procurement' }, { label: 'Công nợ phải trả', icon: '🧮', screen: 'arap' },
    ],
    reports: [{ label: 'Tiến độ, lịch thanh toán, chênh lệch giá hợp đồng', screen: 'contracts' }, { label: 'Hàng chờ thanh toán theo ngày đáo hạn', screen: 'procurement' }, { label: 'Công nợ phải trả nhà cung cấp', screen: 'arap' }, { label: 'Xếp hạng nhà cung cấp', screen: 'procurement' }, { label: 'Sổ chi tiết công nợ', screen: 'ledger' }],
    catalogs: [{ label: 'Nhà cung cấp', screen: 'catalog' }, { label: 'Vật tư, hàng hóa', screen: 'items' }, CAT_SETUP],
  },
  {
    key: 'sales', label: 'Bán hàng', icon: '🛍️', screens: ['revenue', 'orders', 'trade', 'arap', 'contracts', 'services', 'einvoice', 'discounts', 'paydiscount', 'salesapproval', 'salesforms'],
    groups: [{ label: 'Nghiệp vụ khác', screens: ['einvoice', 'discounts', 'paydiscount', 'salesapproval', 'salesforms'] }], title: 'NGHIỆP VỤ BÁN HÀNG',
    flow: [
      { label: 'Hợp đồng bán', icon: '📑', screen: 'contracts' }, { label: 'Đơn bán, kiểm tra tín dụng', icon: '📝', screen: 'orders' }, { label: 'Lệnh bán hàng', icon: '📋', screen: 'revenue' }, { label: 'Giao hàng, xuất kho', icon: '🚚', screen: 'revenue' },
      { label: 'Nghiệm thu dịch vụ', icon: '🧾', screen: 'services' }, { label: 'Hóa đơn bán', icon: '📄', screen: 'trade' }, { label: 'Trả hàng, giảm giá (duyệt)', icon: '↩️', screen: 'salesapproval' }, { label: 'Theo dõi phải thu', icon: '🧮', screen: 'arap' }, { label: 'Thu tiền', icon: '💵', screen: 'revenue' }, { label: 'Xóa nợ khó đòi (duyệt)', icon: '🧾', screen: 'salesapproval' }, { label: 'Hàng đại lý, thẻ quầy hàng', icon: '🏪', screen: 'salesforms' },
    ],
    reports: [{ label: 'Tiến độ, lịch thanh toán, chênh lệch giá hợp đồng', screen: 'contracts' }, { label: 'Phân tích tiêu thụ, giá vốn, lãi gộp', screen: 'revenue' }, { label: 'Thu tiền bán hàng', screen: 'revenue' }, { label: 'Thông báo nợ quá hạn', screen: 'revenue' }, { label: 'Công nợ phải thu khách hàng', screen: 'arap' }],
    catalogs: [{ label: 'Khách hàng', screen: 'catalog' }, { label: 'Vật tư, hàng hóa', screen: 'items' }, CAT_SETUP],
  },
  {
    key: 'stock', label: 'Kho', icon: '📦', screens: ['stock', 'stockforms'], title: 'NGHIỆP VỤ KHO',
    flow: [
      { label: 'Nhập kho', icon: '📥', screen: 'stock' }, { label: 'Xuất kho', icon: '📤', screen: 'stock' }, { label: 'Chuyển kho', icon: '🔁', screen: 'stock' },
      { label: 'Tính giá xuất kho', icon: '🧮', screen: 'stock' }, { label: 'Kiểm kê', icon: '✅', screen: 'stock' }, { label: 'Bảng kê mua hàng, vật tư còn lại', icon: '📋', screen: 'stockforms' },
    ],
    reports: [{ label: 'Sổ chi tiết vật tư hàng hóa (thẻ kho)', screen: 'stock' }, { label: 'Tổng hợp tồn kho', screen: 'stock' }, { label: 'Đối chiếu kho và sổ cái', screen: 'stock' }],
    catalogs: [{ label: 'Kho, vật tư', screen: 'items' }, CAT_SETUP],
  },
  {
    key: 'production', label: 'Sản xuất', icon: '🏭', screens: ['production'], title: 'NGHIỆP VỤ SẢN XUẤT',
    flow: [
      { label: 'Định mức nguyên vật liệu', icon: '📐', screen: 'production' }, { label: 'Lệnh sản xuất', icon: '📋', screen: 'production' }, { label: 'Xuất nguyên vật liệu', icon: '📤', screen: 'stock' },
      { label: 'Báo công', icon: '⏱️', screen: 'production' }, { label: 'Nhập thành phẩm, giá thành', icon: '📥', screen: 'production' },
    ],
    reports: [{ label: 'Bảng giá thành lệnh sản xuất', screen: 'production' }, { label: 'So sánh thực xuất với định mức', screen: 'production' }, { label: 'Giá thành cuối kỳ theo đối tượng', screen: 'production' }],
    catalogs: [{ label: 'Định mức, tổ xưởng', screen: 'production' }, { label: 'Vật tư', screen: 'items' }, CAT_SETUP],
  },
  {
    key: 'assets', label: 'Tài sản, CCDC', icon: '🏗️', screens: ['assets', 'tools', 'prepaid', 'depreciation', 'deferred', 'assetcycle', 'assetcare', 'assetforms'],
    // Hàng tab phải nằm trên một dòng ở 1366 px: lịch phân bổ, bảo hiểm, kiểm định và đánh giá lại gom vào nút nhóm.
    groups: [{ label: 'Nghiệp vụ khác', screens: ['deferred', 'assetcare', 'assetforms'] }], title: 'TÀI SẢN CỐ ĐỊNH, CÔNG CỤ DỤNG CỤ, CHI PHÍ TRẢ TRƯỚC',
    flow: [
      { label: 'Đề nghị mua sắm', icon: '📝', screen: 'assetcycle' }, { label: 'Tài sản cố định', icon: '🏗️', screen: 'assets' }, { label: 'Công cụ dụng cụ', icon: '🧰', screen: 'tools' }, { label: 'Chi phí trả trước', icon: '🗓️', screen: 'prepaid' },
      { label: 'Khấu hao, phân bổ', icon: '🧮', screen: 'depreciation' }, { label: 'Lịch phân bổ doanh thu, chi phí theo kỳ', icon: '🗓️', screen: 'deferred' }, { label: 'Bàn giao, bảo trì, kiểm kê', icon: '✅', screen: 'assetcycle' }, { label: 'Bảo hiểm, kiểm định', icon: '🛡️', screen: 'assetcare' }, { label: 'Đánh giá lại TSCĐ', icon: '⚖️', screen: 'assetforms' },
    ],
    reports: [{ label: 'Sổ tài sản cố định', screen: 'assets' }, { label: 'Sổ công cụ dụng cụ', screen: 'tools' }, { label: 'Sổ chi phí trả trước', screen: 'prepaid' },
      { label: 'Chi phí khấu hao, phân bổ theo bộ phận', screen: 'depreciation' }, { label: 'Khấu hao tính thuế TNDN', screen: 'depreciation' }, { label: 'Đối chiếu thẻ và sổ cái', screen: 'depreciation' }],
    catalogs: [CAT_SETUP],
  },
  {
    key: 'payroll', label: 'Tiền lương', icon: '👥', screens: ['payroll', 'payrollcalc', 'payrollforms'], title: 'NGHIỆP VỤ TIỀN LƯƠNG',
    flow: [
      { label: 'Lập bảng lương', icon: '🧮', screen: 'payrollcalc' }, { label: 'Nhận bảng lương', icon: '📥', screen: 'payroll' }, { label: 'Kiểm tra gói dữ liệu', icon: '🔍', screen: 'payroll' }, { label: 'Chứng từ lương', icon: '🗂️', screen: 'vouchers' },
      { label: 'Hàng chờ trả lương', icon: '⏳', screen: 'payroll' }, { label: 'Trả lương qua ngân hàng', icon: '🏦', screen: 'bank' }, { label: 'Thưởng, làm thêm giờ, thuê ngoài, giao khoán', icon: '📝', screen: 'payrollforms' },
    ],
    reports: [{ label: 'Tổng hợp lương theo nhân viên', screen: 'payroll' }, { label: 'Các bảng lương đã nhập', screen: 'payroll' }],
    catalogs: [{ label: 'Nhân viên', screen: 'catalog' }, CAT_SETUP],
  },
  {
    key: 'tax', label: 'Thuế', icon: '🧮', screens: ['vat', 'tax', 'resourcetax', 'withholding'], title: 'NGHIỆP VỤ THUẾ',
    flow: [{ label: 'Hóa đơn đầu vào, đầu ra', icon: '📄', screen: 'vat' }, { label: 'Bảng kê', icon: '📋', screen: 'vat' }, { label: 'Hồ sơ khai thuế', icon: '🧾', screen: 'tax' }, { label: 'Thuế tài nguyên, phí thu hộ', icon: '💧', screen: 'resourcetax' }, { label: 'Thuế nhà thầu, TNCN đầu tư vốn', icon: '🌐', screen: 'withholding' }, { label: 'Sổ nghĩa vụ thuế', icon: '📒', screen: 'tax', tab: 'ledger' }],
    reports: [{ label: 'Bảng kê hóa đơn mua vào, bán ra', screen: 'vat' }, { label: 'Đối chiếu hóa đơn, sổ và tờ khai GTGT', screen: 'vat' }, { label: 'Hồ sơ khai thuế GTGT, TNDN, TNCN', screen: 'tax' }, { label: 'Tổng hợp tờ khai 01/TAIN, 02/TAIN, phí thu hộ', screen: 'resourcetax' }, { label: 'Bảng kê 01/NTNN, 06/TNCN', screen: 'withholding' }],
    catalogs: [CAT_SETUP],
  },
  {
    key: 'ledger', label: 'Tổng hợp & Tài chính', icon: '📚', title: 'KẾ TOÁN TỔNG HỢP, TÀI CHÍNH',
    screens: ['vouchers', 'journal', 'specialjournals', 'mainledger', 'ledger', 'detailforms', 'tb', 'loans', 'equity', 'fx', 'allowances', 'reconciliation', 'periods', 'reports', 'analysis', 'costpnl', 'budgets'],
    groups: [{ label: 'Sổ kế toán', screens: ['journal', 'specialjournals', 'mainledger', 'ledger', 'detailforms'] }, { label: 'Vốn, ngoại tệ, dự phòng', screens: ['loans', 'equity', 'fx', 'allowances'] }, { label: 'Báo cáo, phân tích', screens: ['reports', 'analysis', 'costpnl', 'budgets'] }],
    flow: [
      { label: 'Chứng từ kế toán', icon: '🗂️', screen: 'vouchers', lane: LANES.books }, { label: 'Sổ Nhật ký chung', icon: '📒', screen: 'journal', lane: LANES.books }, { label: 'Sổ nhật ký đặc biệt', icon: '📓', screen: 'specialjournals', lane: LANES.books },
      { label: 'Sổ Cái', icon: '📘', screen: 'mainledger', lane: LANES.books }, { label: 'Sổ chi tiết', icon: '📚', screen: 'ledger', lane: LANES.books }, { label: 'Sổ chi tiết theo mẫu', icon: '📑', screen: 'detailforms', lane: LANES.books }, { label: 'Cân đối phát sinh', icon: '⚖️', screen: 'tb', lane: LANES.books },
      { label: 'Vay, lịch trả nợ', icon: '🏷️', screen: 'loans', lane: LANES.funding }, { label: 'Vốn góp, cổ tức', icon: '🏛️', screen: 'equity', lane: LANES.funding }, { label: 'Thu, chi ngoại tệ, đánh giá lại', icon: '💱', screen: 'fx', lane: LANES.funding },
      { label: 'Trích lập dự phòng', icon: '🛡️', screen: 'allowances', lane: LANES.closing }, { label: 'Đối chiếu dữ liệu', icon: '🔎', screen: 'reconciliation', lane: LANES.closing }, { label: 'Kết chuyển, khóa kỳ', icon: '🔒', screen: 'periods', lane: LANES.closing }, { label: 'Báo cáo tài chính', icon: '📊', screen: 'reports', lane: LANES.closing }, { label: 'Phân tích tài chính', icon: '📈', screen: 'analysis', lane: LANES.closing },
      { label: 'Kết quả theo bộ phận', icon: '🏭', screen: 'costpnl', lane: LANES.closing }, { label: 'Ngân sách, thực hiện so với ngân sách', icon: '🎯', screen: 'budgets', lane: LANES.closing },
    ],
    reports: [{ label: 'Biên bản đối chiếu dữ liệu các phân hệ', screen: 'reconciliation' }, { label: 'Sổ Nhật ký chung', screen: 'journal' }, { label: 'Sổ Cái', screen: 'mainledger' }, { label: 'Sổ chi tiết tài khoản, sổ quỹ', screen: 'ledger' }, { label: 'Sổ chi tiết theo mẫu', screen: 'detailforms' }, { label: 'Bảng cân đối phát sinh', screen: 'tb' }, { label: 'Báo cáo theo mẫu (Bảng cân đối, kết quả kinh doanh, lưu chuyển tiền tệ)', screen: 'reports' }, { label: 'Các chỉ số phân tích tài chính cơ bản', screen: 'analysis' }, { label: 'Bảng kê khế ước vay và lịch trả nợ', screen: 'loans' }],
    catalogs: [{ label: 'Hệ thống tài khoản', screen: 'accounts' }, CAT_SETUP],
  },
  {
    key: 'data', label: 'Bảng dữ liệu', icon: '🔎', screens: ['dataentries', 'dataaccounts', 'datapartners', 'dataaging', 'datastock', 'datainvoices', 'dataassets', 'dataforms'],
    groups: [{ label: 'Công nợ, tuổi nợ', screens: ['datapartners', 'dataaging'] }, { label: 'Kho, hóa đơn, tài sản', screens: ['datastock', 'datainvoices', 'dataassets'] }], title: 'BẢNG DỮ LIỆU BÁO CÁO',
    flow: [{ label: 'Dữ liệu bút toán', icon: '🧾', screen: 'dataentries' }, { label: 'Số dư, phát sinh tài khoản', icon: '⚖️', screen: 'dataaccounts' }, { label: 'Dữ liệu công nợ', icon: '🤝', screen: 'datapartners' }, { label: 'Dữ liệu tuổi nợ', icon: '⏳', screen: 'dataaging' }, { label: 'Dữ liệu tồn kho', icon: '📦', screen: 'datastock' }, { label: 'Dữ liệu hóa đơn GTGT', icon: '📄', screen: 'datainvoices' }, { label: 'Dữ liệu tài sản', icon: '🏗️', screen: 'dataassets' }, { label: 'Dữ liệu báo cáo tài chính', icon: '📊', screen: 'dataforms' }],
    reports: [{ label: 'Báo cáo theo mẫu (để in, chốt, nộp)', screen: 'reports' }], catalogs: [],
  },
  {
    key: 'catalogs', label: 'Danh mục', icon: '🗃️', screens: ['accounts', 'catalog', 'items', 'companybanks', 'costcenters', 'groups', 'import'], title: 'DANH MỤC',
    flow: [{ label: 'Hệ thống tài khoản', icon: '📒', screen: 'accounts' }, { label: 'Khách hàng, nhà cung cấp, nhân viên', icon: '👤', screen: 'catalog' }, { label: 'Kho, vật tư, dịch vụ', icon: '🏬', screen: 'items' }, { label: 'Tài khoản ngân hàng', icon: '🏦', screen: 'companybanks' }, { label: 'Bộ phận, trung tâm chi phí', icon: '🏭', screen: 'costcenters' }, { label: 'Nhóm danh mục', icon: '🗂️', screen: 'groups' }, { label: 'Nhập từ Excel/CSV', icon: '📥', screen: 'import' }],
    reports: [{ label: 'Báo cáo theo nhóm danh mục', screen: 'groups' }],
    catalogs: [{ label: 'Đơn vị tính', screen: 'items' }, { label: 'Tiền tệ và tỷ giá', screen: 'fx' }],
  },
  {
    key: 'system', label: 'Thiết lập & Quản trị', icon: '⚙️', screens: ['setup', 'opening', 'admin'], title: 'THIẾT LẬP, QUẢN TRỊ',
    flow: [{ label: 'Thiết lập công ty', icon: '⚙️', screen: 'setup' }, { label: 'Số dư ban đầu', icon: '📥', screen: 'opening' }, { label: 'Người dùng, quyền, sao lưu', icon: '🔐', screen: 'admin' }],
    reports: [{ label: 'Cân đối phát sinh sau khi nhập số dư', screen: 'tb' }, { label: 'Nhật ký kiểm toán', screen: 'admin' }],
    catalogs: [],
  },
]

export const moduleOfScreen = (screen: string) => MODULES.find(m => m.screens.includes(screen))

export type TabItem = { screen: string } | { group: TabGroup }
/**
 * Hàng tab của phân hệ sau khi lọc quyền (`screens` của phân hệ đã lọc): tab trực tiếp giữ thứ tự, các màn cùng nhóm thành một nút ở chỗ màn đầu tiên.
 * Nhóm chỉ còn một mục thì hiện thẳng thành tab, không bắt mở bảng chọn.
 */
export function tabStrip(m: AppModule, has: (permission: string) => boolean): TabItem[] {
  const out: TabItem[] = [], placed = new Set<TabGroup>()
  for (const screen of m.screens) {
    const g = m.groups?.find(x => x.screens.includes(screen))
    if (!g) { out.push({ screen }); continue }
    if (placed.has(g)) continue
    placed.add(g)
    const group = { ...g, screens: g.screens.filter(s => m.screens.includes(s)), links: (g.links ?? []).filter(l => has(l.needs)) }
    out.push(group.screens.length + group.links.length > 1 ? { group } : { screen })
  }
  return out
}
/** Màn mở đầu tiên khi bấm phân hệ: sơ đồ quy trình, hoặc tab đầu nếu phân hệ không có sơ đồ. */
export const firstTab = (m: AppModule) => (m.flow.length > 0 ? 'flow' : m.screens[0])
