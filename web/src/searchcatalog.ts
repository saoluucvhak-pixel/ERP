import { MODULES, moduleOfScreen } from './appmodules.ts'
import { fold, matchesQuery } from './filter.ts'
import type { NavIntent, NavKind } from './navIntents.ts'
import { familyOf, latestForms, yearToDate, type FormRef } from './reportpick.ts'
import { canCreateAt, canSeeScreen } from './screenaccess.ts'

/**
 * Chỉ mục của ô tìm kiếm chức năng. Tệp này chỉ được nạp cùng hộp tìm kiếm, không nằm trong gói tải lần đầu.
 * Thêm màn, tab, báo cáo hoặc mục Thêm nhanh thì thêm một dòng ở đây; `globalsearch.test.ts` báo mục còn thiếu.
 */
export type SearchGroup = 'entry' | 'report' | 'catalog' | 'setup'
export const GROUPS: Record<SearchGroup, { title: string; badge: string }> = {
  entry: { title: 'Nhập liệu, lập chứng từ', badge: 'Nhập liệu' }, report: { title: 'Báo cáo, sổ sách', badge: 'Báo cáo' },
  catalog: { title: 'Nghiệp vụ, danh mục', badge: 'Danh mục' }, setup: { title: 'Thiết lập, quản trị', badge: 'Thiết lập' },
}

export interface SearchItem {
  /** Khóa cố định: danh sách mở gần đây lưu theo khóa này. */
  id: string
  group: SearchGroup
  label: string
  screen: string
  kind?: NavKind
  intent?: NavIntent
  /** Tên gọi khác và chữ viết tắt. Gõ đúng một từ khóa thì mục đứng đầu. */
  keywords: string[]
  /** Một dòng nói thêm khi mục chưa mở thẳng tới việc cần làm. */
  note?: string
  /** Quyền phải có thêm ngoài quyền mở màn (tab hoặc khối chỉ hiện với quyền đó). */
  needs?: string
  /** Mở một hộp thay vì đi tới màn: hiện chỉ có đổi mật khẩu ở chân thanh bên. */
  dialog?: 'password' | 'totp'
  /** Chỉ quản trị hệ thống thấy phần này của màn. */
  system?: boolean
}
type Extra = Partial<Pick<SearchItem, 'kind' | 'intent' | 'note' | 'needs' | 'system' | 'dialog'>>

const adder = (group: SearchGroup) => (id: string, label: string, screen: string, keywords: string, extra: Extra = {}): SearchItem =>
  ({ id, group, label, screen, keywords: keywords.split(';').map(k => k.trim()).filter(Boolean), ...extra })
const entry = adder('entry'), report = adder('report'), catalog = adder('catalog'), setup = adder('setup')
const SALES = { kind: 'Sales' } as const, BUY = { kind: 'Purchase' } as const
const PAY = { needs: 'sensitive.view' } as const   // lương, thuế TNCN từng người
const SEE = 'report.view'

export const CATALOG: readonly SearchItem[] = [
  // ---- Nhập liệu
  entry('pt', 'Phiếu thu', 'cash', 'pt; thu tiền; thu tiền mặt; thu tiền khách hàng', { intent: { voucherType: 'CR', businessEvent: 'CUSTOMER_RECEIPT' } }),
  entry('pc', 'Phiếu chi', 'cash', 'pc; chi tiền; chi tiền mặt; chi phí tiền mặt', { intent: { voucherType: 'CP', businessEvent: 'EXPENSE' } }),
  entry('pc-ncc', 'Phiếu chi trả nhà cung cấp', 'cash', 'trả nợ nhà cung cấp; trả tiền ncc; chi tiền ncc', { intent: { voucherType: 'CP', businessEvent: 'SUPPLIER_PAYMENT' } }),
  entry('bn', 'Báo Nợ ngân hàng', 'cash', 'bn; giấy báo nợ; chi tiền gửi; chuyển khoản trả nhà cung cấp; ủy nhiệm chi', { intent: { voucherType: 'BP', businessEvent: 'SUPPLIER_PAYMENT' } }),
  entry('bc', 'Báo Có ngân hàng', 'cash', 'bc; giấy báo có; thu tiền gửi; khách hàng chuyển khoản; nộp tiền vào tài khoản', { intent: { voucherType: 'BR', businessEvent: 'CUSTOMER_RECEIPT' } }),
  entry('ctnb', 'Chuyển tiền nội bộ', 'cash', 'ctnb; chuyển quỹ; rút tiền gửi; chuyển khoản nội bộ', { intent: { voucherType: 'BP', businessEvent: 'INTERNAL_TRANSFER' } }),
  entry('unc', 'Lệnh thanh toán ngân hàng', 'bank', 'unc; ủy nhiệm chi; lệnh chi; đề nghị chi tiền; chuyển khoản', { intent: { tab: 'orders' } }),
  entry('tu', 'Đề nghị tạm ứng', 'advances', 'tu; tạm ứng; phiếu tạm ứng; ứng tiền', { intent: { tab: 'list', create: true } }),
  entry('hu', 'Quyết toán, hoàn ứng', 'advances', 'hu; hoàn ứng; thanh toán tạm ứng; giấy thanh toán tạm ứng', { intent: { tab: 'list' }, note: 'Bấm Quyết toán ở dòng tạm ứng đã chi' }),
  entry('kkq', 'Kiểm kê quỹ', 'cashcount', 'kkq; biên bản kiểm kê quỹ; đếm tiền; kiểm quỹ', { intent: { create: true } }),
  entry('ttnt', 'Thu, chi ngoại tệ theo hóa đơn', 'fx', 'ttnt; thu tiền usd; trả tiền usd; thanh toán ngoại tệ', { intent: { section: 'payment' } }),
  entry('kuv', 'Khế ước vay', 'loans', 'kuv; hợp đồng vay; giải ngân; khoản vay mới; vay ngân hàng; giấy nhận nợ', { intent: { create: true } }),
  entry('gv', 'Góp vốn, rút vốn', 'equity', 'gv; góp vốn; vốn góp; tăng vốn điều lệ', { intent: { tab: 'moves' } }),
  entry('ct', 'Chia cổ tức', 'equity', 'cổ tức; chia lợi nhuận; trả cổ tức', { intent: { tab: 'dividends' } }),
  entry('hdm', 'Hợp đồng mua', 'contracts', 'lập hợp đồng mua; hợp đồng nhà cung cấp', { ...BUY, intent: { create: true } }),
  entry('dmh', 'Đơn mua hàng', 'orders', 'dmh; đặt hàng; po; đơn đặt hàng; purchase order', BUY),
  entry('nh', 'Nhận hàng, nhập kho mua', 'procurement', 'nhận hàng; biên bản kiểm nghiệm; kiểm nghiệm; bbkn; qc', { ...BUY, intent: { section: 'receipts' } }),
  entry('ntdvm', 'Nghiệm thu dịch vụ mua', 'services', 'nghiệm thu; biên bản nghiệm thu; dịch vụ thuê ngoài', { ...BUY, intent: { tab: 'acc', create: true } }),
  entry('mh', 'Hóa đơn mua', 'trade', 'mh; hóa đơn đầu vào; hóa đơn mua hàng; mua hàng', BUY),
  entry('dcm', 'Hóa đơn điều chỉnh mua, trả hàng mua', 'trade', 'hàng mua trả lại; trả hàng nhà cung cấp; giảm giá hàng mua; điều chỉnh hóa đơn mua', { ...BUY, intent: { list: { status: 'Posted' }, section: 'invoices' }, note: 'Bấm Điều chỉnh ở hóa đơn gốc đã ghi sổ' }),
  entry('hdb', 'Hợp đồng bán', 'contracts', 'lập hợp đồng bán; hợp đồng khách hàng; hợp đồng kinh tế', { ...SALES, intent: { create: true } }),
  entry('dbh', 'Đơn bán hàng', 'orders', 'dbh; so; đơn khách đặt; sales order', SALES),
  entry('lbh', 'Lệnh bán hàng', 'revenue', 'lbh; lệnh xuất hàng; lệnh bán, giao hàng', { ...SALES, intent: { section: 'dispatch' } }),
  entry('gh', 'Phiếu giao hàng', 'revenue', 'gh; giao hàng; vận đơn; xuất hàng cho khách', { ...SALES, intent: { section: 'delivery' }, note: 'Bấm giao hàng ở lệnh bán đã phát hành' }),
  entry('ntdvb', 'Nghiệm thu dịch vụ bán', 'services', 'nghiệm thu; biên bản nghiệm thu; dịch vụ cung cấp', { ...SALES, intent: { tab: 'acc', create: true } }),
  entry('bh', 'Hóa đơn bán', 'trade', 'bh; hóa đơn đầu ra; hóa đơn bán hàng; bán hàng; xuất hóa đơn', SALES),
  entry('dcb', 'Hóa đơn điều chỉnh bán', 'trade', 'hóa đơn điều chỉnh; hdđc; điều chỉnh giảm; điều chỉnh tăng; thay thế hóa đơn', { ...SALES, intent: { list: { status: 'Posted' }, section: 'invoices' }, note: 'Bấm Điều chỉnh ở hóa đơn gốc đã ghi sổ' }),
  entry('thb', 'Yêu cầu trả hàng, giảm giá bán', 'salesapproval', 'hàng bán trả lại; khách trả hàng; giảm giá hàng bán', { ...SALES, intent: { tab: 'adj', create: true } }),
  entry('xn', 'Xóa nợ khó đòi', 'salesapproval', 'xóa nợ; nợ khó đòi; nợ xấu; phiếu xóa nợ', { ...SALES, intent: { tab: 'wo', create: true } }),
  entry('pn', 'Phiếu nhập kho', 'stock', 'pn; pnk; nhập kho; nhập hàng', { intent: { stockTab: 'docs', stockType: 'Receipt' } }),
  entry('px', 'Phiếu xuất kho', 'stock', 'px; pxk; xuất kho; xuất vật tư', { intent: { stockTab: 'docs', stockType: 'Issue' } }),
  entry('ck', 'Phiếu chuyển kho', 'stock', 'pck; chuyển kho; điều chuyển hàng; điều chuyển nội bộ', { intent: { stockTab: 'docs', stockType: 'Transfer' } }),
  entry('kkk', 'Kiểm kê kho', 'stock', 'kkk; kiểm kê; biên bản kiểm kê kho; kiểm kho', { intent: { stockTab: 'count', create: true } }),
  entry('lsx', 'Lệnh sản xuất', 'production', 'lsx; lập lệnh sản xuất; xuất nguyên vật liệu cho sản xuất', { intent: { tab: 'orders' } }),
  entry('bcong', 'Báo công sản xuất', 'production', 'báo công; chấm công xưởng; giờ công; giờ máy', { intent: { tab: 'orders' }, note: 'Mở lệnh đang sản xuất rồi báo công' }),
  entry('ntp', 'Nhập thành phẩm', 'production', 'ntp; nhập kho thành phẩm; hoàn thành lệnh; giá thành lệnh sản xuất', { intent: { tab: 'orders' }, note: 'Mở lệnh đang sản xuất rồi nhập thành phẩm' }),
  entry('gt-ts', 'Thẻ tài sản cố định mới', 'assets', 'ghi tăng; tăng tscđ; thẻ tài sản mới; mua tài sản cố định; ghi tăng tài sản', { intent: { create: true }, needs: SEE }),
  entry('gt-cc', 'Thẻ công cụ dụng cụ mới', 'tools', 'tăng ccdc; ghi tăng công cụ dụng cụ; mua công cụ dụng cụ', { intent: { create: true }, needs: SEE }),
  entry('gt-tt', 'Chi phí trả trước mới', 'prepaid', 'ghi nhận chi phí trả trước; chi phí chờ phân bổ', { intent: { create: true }, needs: SEE }),
  entry('dn-ts', 'Đề nghị mua sắm tài sản', 'assetcycle', 'mua sắm; đề nghị mua', { intent: { section: 'requests' }, needs: SEE }),
  entry('bg-ts', 'Bàn giao, điều chuyển tài sản', 'assetcycle', 'bàn giao; biên bản bàn giao; điều chuyển tài sản', { intent: { section: 'handover' }, needs: SEE }),
  entry('bg-ct', 'Bàn giao công trình thành tài sản', 'detailforms', 'quyết toán công trình; nghiệm thu công trình; 2412; kết chuyển xây dựng cơ bản; hình thành tscđ', { intent: { tab: 'S52-DN' }, needs: SEE }),
  entry('kk-ts', 'Kiểm kê tài sản', 'assetcycle', 'kiểm kê tscđ; kiểm kê ccdc', { intent: { section: 'count' }, needs: SEE }),
  entry('gg-ts', 'Ghi giảm, thanh lý tài sản', 'assets', 'ghi giảm; thanh lý; nhượng bán tài sản; giảm tscđ', { intent: { tab: 'cards' }, note: 'Bấm Ghi giảm ở dòng tài sản đang dùng', needs: SEE }),
  entry('ycsc', 'Yêu cầu sửa chữa tài sản', 'assetcycle', 'ycsc; báo sự cố; sửa chữa; phiếu thi công', { intent: { section: 'repair' }, needs: SEE }),
  entry('cp-sua', 'Chi phí sửa chữa, đại tu tài sản', 'assetcycle', 'scts; chi phí sửa chữa; đại tu; sửa chữa lớn; 2413; gắn hóa đơn sửa chữa; bồi thường bảo hiểm', { intent: { section: 'orders' }, note: 'Bấm Chi phí, bồi thường ở dòng phiếu thi công', needs: SEE }),
  entry('bh-ts', 'Đơn bảo hiểm tài sản', 'assetcare', 'bảo hiểm tài sản; bảo hiểm cháy nổ; bảo hiểm xe; bảo hiểm máy móc; hạn bảo hiểm', { intent: { tab: 'insurance' }, needs: SEE }),
  entry('kd-ts', 'Kiểm định, đăng kiểm tài sản', 'assetcare', 'đăng kiểm; kiểm định; an toàn nồi hơi; cầu cân; pccc; hạn đăng kiểm', { intent: { tab: 'inspection' }, needs: SEE }),
  entry('nc-ts', 'Nâng cấp, tăng nguyên giá TSCĐ', 'assets', 'nâng cấp tài sản; cải tạo; tăng nguyên giá', { intent: { tab: 'cards' }, note: 'Bấm Nâng cấp ở dòng tài sản đang dùng', needs: SEE }),
  entry('td-ts', 'Tạm dừng khấu hao, tạm dừng sử dụng', 'assets', 'tạm dừng khấu hao; ngừng trích khấu hao; đình chỉ sử dụng; dừng sử dụng tài sản', { intent: { tab: 'cards' }, note: 'Bấm Tạm dừng ở dòng tài sản đang dùng', needs: SEE }),
  entry('pb-627', 'Phân bổ chi phí sản xuất chung', 'production', 'phân bổ 627; chi phí sản xuất chung; chi phí chung nhiều sản phẩm; tiêu thức phân bổ; 6274', { intent: { tab: 'period', section: 'overhead' } }),
  entry('luong-tinh', 'Lập bảng lương tháng', 'payrollcalc', 'tính lương; chấm công; bảng công; làm thêm giờ; tăng ca; bảng tính lương', { intent: { tab: 'runs' }, ...PAY }),
  entry('luong-nhap', 'Nhận bảng lương', 'payroll', 'nhập lương; bảng lương; import lương; hạch toán lương; kiểm tra gói dữ liệu', PAY),
  entry('02ldtl', 'Bảng thanh toán tiền thưởng', 'payrollforms', '02-lđtl; tiền thưởng; thưởng quý', { intent: { tab: '02-LĐTL', create: true }, ...PAY }),
  entry('03ldtl', 'Bảng thanh toán tiền làm thêm giờ', 'payrollforms', '03-lđtl; làm thêm giờ; tăng ca; ngoài giờ', { intent: { tab: '03-LĐTL', create: true }, ...PAY }),
  entry('04ldtl', 'Bảng thanh toán tiền thuê ngoài', 'payrollforms', '04-lđtl; thuê ngoài; thuê nhân công; bốc vác', { intent: { tab: '04-LĐTL', create: true }, ...PAY }),
  entry('05ldtl', 'Hợp đồng giao khoán', 'payrollforms', '05-lđtl; giao khoán; khoán việc', { intent: { tab: '05-LĐTL', create: true }, ...PAY }),
  entry('06ldtl', 'Biên bản thanh lý hợp đồng giao khoán', 'payrollforms', '06-lđtl; thanh lý hợp đồng khoán; nghiệm thu khoán', { intent: { tab: '06-LĐTL', create: true }, ...PAY }),
  entry('01ldtl', 'Chi tiết bảng lương 01-LĐTL', 'payroll', '01-lđtl; hệ số lương; ngày công; phụ cấp; tạm ứng kỳ i; bảng thanh toán tiền lương', { intent: { section: 'sheets' }, note: 'Bấm Chi tiết 01-LĐTL ở dòng bảng lương', ...PAY }),
  entry('08btt', 'Kiểm kê quỹ ngoại tệ, vàng', 'moneyforms', '08b-tt; kiểm kê ngoại tệ; kiểm kê vàng', { intent: { tab: '08b-TT', create: true } }),
  entry('07tt', 'Bảng kê vàng tiền tệ', 'moneyforms', '07-tt; vàng bạc; bảng kê vàng bạc', { intent: { tab: '07-TT', create: true } }),
  entry('06vt', 'Bảng kê mua hàng', 'stockforms', '06-vt; bảng kê thu mua; mua hàng không hóa đơn', { intent: { tab: '06-VT', create: true } }),
  entry('04vt', 'Bảng kê vật tư còn lại cuối kỳ', 'stockforms', '04-vt; vật tư còn lại; phiếu báo vật tư còn lại', { intent: { tab: '04-VT', create: true } }),
  entry('04tscd', 'Biên bản đánh giá lại TSCĐ', 'assetforms', '04-tscđ; đánh giá lại tài sản; định giá lại', { intent: { create: true } }),
  entry('01bh', 'Bảng thanh toán hàng đại lý, ký gửi', 'salesforms', '01-bh; đại lý; ký gửi; hoa hồng đại lý', { ...SALES, intent: { tab: '01-BH', create: true } }),
  entry('02bh', 'Thẻ quầy hàng', 'salesforms', '02-bh; quầy hàng; thẻ quầy', { ...SALES, intent: { tab: '02-BH', create: true } }),
  entry('gj', 'Chứng từ kế toán', 'vouchers', 'pkt; phiếu kế toán; chứng từ nghiệp vụ khác; hạch toán tổng hợp; bút toán; định khoản; gj', { intent: { create: true } }),
  entry('sddk', 'Số dư ban đầu', 'opening', 'sddk; số dư đầu kỳ; tồn kho đầu kỳ; số dư tài khoản, công nợ; tscđ, ccdc đầu kỳ; đầu kỳ'),

  // ---- Báo cáo, sổ
  report('nkc', 'Sổ Nhật ký chung', 'journal', 'nkc; nhật ký chung; s03a; s03a-dn'),
  report('socai', 'Sổ Cái', 'mainledger', 'sc; s03b; s03b-dn; sổ cái tài khoản'),
  report('sct', 'Sổ chi tiết tài khoản', 'ledger', 'sct; sổ chi tiết; s38; s38-dn; sổ tài khoản; sổ chi tiết tài khoản, sổ quỹ'),
  report('soquy', 'Sổ quỹ tiền mặt, sổ tiền gửi', 'ledger', 'sổ quỹ; sổ tiền mặt; sổ tiền gửi; sổ ngân hàng; s07; s07a; s08; 111; 112', { note: 'Chọn tài khoản quỹ hoặc ngân hàng' }),
  report('sct-cn', 'Sổ chi tiết công nợ', 'ledger', 's31; s31-dn; sổ chi tiết thanh toán với người mua; sổ chi tiết thanh toán với người bán; 131; 331', { intent: { tab: 'S31-DN' } }),
  report('sct-nt', 'Sổ thanh toán bằng ngoại tệ', 'ledger', 's32; s33; s32-dn; sổ công nợ ngoại tệ; sổ chi tiết ngoại tệ', { intent: { tab: 'S32-DN' } }),
  report('th-dt', 'Tổng hợp công nợ theo đối tượng', 'ledger', 'tổng hợp công nợ; thcn; bảng tổng hợp theo đối tượng', { intent: { tab: 'partners' } }),
  report('cdps', 'Bảng cân đối phát sinh', 'tb', 'cdps; cđps; cdtk; cân đối phát sinh; cân đối tài khoản; cân đối số phát sinh; s06; s06-dn; trial balance; cân đối phát sinh sau khi nhập số dư'),
  report('nkdb', 'Sổ nhật ký đặc biệt', 'specialjournals', 'nkdb; nhật ký đặc biệt'),
  report('nkbh', 'Nhật ký bán hàng', 'specialjournals', 'nkbh; s03a4', { intent: { tab: 'Sales' } }),
  report('nkmh', 'Nhật ký mua hàng', 'specialjournals', 'nkmh; s03a3', { intent: { tab: 'Purchases' } }),
  report('nktt', 'Nhật ký thu tiền', 'specialjournals', 'nktt; s03a1', { intent: { tab: 'CashReceipts' } }),
  report('nkct', 'Nhật ký chi tiền', 'specialjournals', 'nkct; s03a2', { intent: { tab: 'CashPayments' } }),
  report('ct-mau', 'Sổ chi tiết theo mẫu', 'detailforms', 'sổ chi tiết theo mẫu; phụ lục iii'),
  report('ct-bh', 'Sổ chi tiết bán hàng', 'detailforms', 's35; s35-dn; lãi gộp theo mặt hàng', { intent: { tab: 'S35-DN' } }),
  report('ct-cp', 'Sổ chi phí sản xuất, kinh doanh', 'detailforms', 's36; s36-dn; sổ chi phí; 621; 622; 627; 641; 642', { intent: { tab: 'S36-DN' } }),
  report('ct-gt', 'Thẻ tính giá thành sản phẩm', 'detailforms', 's37; s37-dn; thẻ giá thành', { intent: { tab: 'S37-DN' } }),
  report('ct-von', 'Sổ theo dõi vốn chủ sở hữu', 'detailforms', 's51; s51-dn; 411; vốn góp; thặng dư vốn', { intent: { tab: 'S51-DN' } }),
  report('ct-xd', 'Sổ chi phí đầu tư xây dựng', 'detailforms', 's52; s52-dn; 241; công trình; xây dựng cơ bản dở dang', { intent: { tab: 'S52-DN' } }),
  report('ct-gtgt', 'Sổ theo dõi thuế GTGT', 'detailforms', 's61; s61-dn; thuế gtgt phương pháp trực tiếp', { intent: { tab: 'S61-DN' } }),
  report('ct-hoan', 'Sổ thuế GTGT được hoàn lại', 'detailforms', 's62; s62-dn; hoàn thuế', { intent: { tab: 'S62-DN' } }),
  report('ct-giam', 'Sổ thuế GTGT được miễn giảm', 'detailforms', 's63; s63-dn; miễn giảm thuế', { intent: { tab: 'S63-DN' } }),
  report('kh-thue', 'Khấu hao tính thuế TNDN', 'depreciation', 'khấu hao không được trừ; khấu hao vượt mức; b4; xe trên 1,6 tỷ; chênh lệch khấu hao thuế', { intent: { section: 'tax-dep' } }),
  report('b01', 'B01 – Bảng cân đối kế toán (Báo cáo tình hình tài chính)', 'reports', 'b01; b01-dn; cdkt; cđkt; bảng cân đối kế toán; cân đối kế toán; báo cáo tình hình tài chính', { intent: { reportForm: 'B01' } }),
  report('b02', 'B02 – Báo cáo kết quả hoạt động kinh doanh', 'reports', 'b02; b02-dn; kqkd; kết quả kinh doanh; lãi lỗ; doanh thu, chi phí', { intent: { reportForm: 'B02' } }),
  report('b03', 'B03 – Báo cáo lưu chuyển tiền tệ', 'reports', 'b03; b03-dn; lctt; lưu chuyển tiền tệ; dòng tiền', { intent: { reportForm: 'B03' } }),
  report('b09', 'B09 – Bản thuyết minh báo cáo tài chính', 'reports', 'b09; b09-dn; tmbctc; thuyết minh', { intent: { reportForm: 'B09' } }),
  report('bctc', 'Báo cáo tài chính, báo cáo theo mẫu', 'reports', 'bctc; báo cáo tài chính; báo cáo theo mẫu (Bảng cân đối, kết quả kinh doanh, lưu chuyển tiền tệ); báo cáo theo mẫu (B01, B02, B03); báo cáo theo mẫu (để in, chốt, nộp)', { intent: { tab: 'run' } }),
  report('tm-loi', 'Thuyết minh bằng lời', 'reports', 'phần lời thuyết minh', { intent: { tab: 'notes' } }),
  report('bc-chot', 'Báo cáo đã chốt, đã phát hành', 'reports', 'kết quả đã chốt; bộ báo cáo đã chốt; phát hành báo cáo', { intent: { tab: 'snaps' } }),
  report('dc-lien-ph', 'Đối chiếu dữ liệu các phân hệ', 'reconciliation', 'đối chiếu dữ liệu; đcdl; dcdl; đối chiếu liên phân hệ; đối chiếu liên màn hình; đối chiếu và rà soát dữ liệu liên màn hình; rà soát dữ liệu; rà soát số liệu; biên bản đối chiếu dữ liệu các phân hệ; lệch sổ; kiểm tra lệch'),
  report('ptc', 'Phân tích tài chính', 'analysis', 'pttc; chỉ số tài chính; các chỉ số phân tích tài chính cơ bản; khả năng thanh toán; khả năng sinh lời; cơ cấu tài chính'),
  report('dong-tien', 'Tổng quan, dự báo dòng tiền', 'home', 'dashboard; tổng quan; kế hoạch tiền; dự báo dòng tiền (Tổng quan)'),
  report('thekho', 'Thẻ kho, sổ chi tiết vật tư', 'stock', 'thẻ kho; s12; s12-dn; s10; s10-dn; sổ kho; sổ chi tiết vật tư hàng hóa (thẻ kho)', { intent: { stockTab: 'card' }, needs: SEE }),
  report('nxt', 'Tổng hợp tồn kho (nhập – xuất – tồn)', 'stock', 'nxt; xnt; nhập xuất tồn; xuất nhập tồn; tồn kho; s11; s11-dn; 152; 153; 155; 156', { intent: { stockTab: 'summary' }, needs: SEE }),
  report('pb-vl', 'Bảng phân bổ nguyên liệu, vật liệu, dụng cụ', 'stock', '07-vt; mẫu 07; phân bổ vật liệu; phân bổ nguyên vật liệu', { intent: { stockTab: 'summary' }, note: 'Chọn tháng rồi bấm In hoặc Excel bảng phân bổ', needs: SEE }),
  report('dc-kho', 'Đối chiếu kho và sổ cái', 'stock', 'đối chiếu kho; lệch kho; đối chiếu kho – sổ cái', { intent: { stockTab: 'summary' }, note: 'Bấm Xem, kết quả đối chiếu nằm trên bảng', needs: SEE }),
  report('so-ts', 'Sổ tài sản cố định', 'assets', 's21; s21-dn; sổ tscđ', { intent: { tab: 'S21-DN' }, needs: SEE }),
  report('so-ts-nsd', 'Sổ tài sản, công cụ tại nơi sử dụng', 'assets', 's22; s22-dn; sổ theo dõi tại nơi sử dụng', { intent: { tab: 'S22-DN' }, needs: SEE }),
  report('so-cc', 'Sổ công cụ dụng cụ', 'tools', 'sổ ccdc; sổ theo dõi công cụ', { intent: { tab: 'book' }, needs: SEE }),
  report('so-tt', 'Sổ chi phí trả trước', 'prepaid', 'sổ cptt; chi phí trả trước còn lại', { intent: { tab: 'book' }, needs: SEE }),
  report('ts-ngay', 'Danh mục tài sản tại một ngày', 'assets', 'nguyên giá, hao mòn, giá trị còn lại; thẻ tài sản', { intent: { tab: 'book' }, needs: SEE }),
  report('kh-ts', 'Bảng khấu hao, phân bổ', 'depreciation', 'khấu hao; bkh; trích khấu hao; tính khấu hao; phân bổ ccdc; chạy khấu hao; 214; 242', { intent: { section: 'depreciation' }, needs: SEE }),
  report('pb-kh', 'Bảng tính và phân bổ khấu hao theo tháng', 'depreciation', '06-tscđ; mẫu 06; bảng phân bổ khấu hao', { intent: { section: 'dep-form' }, needs: SEE }),
  report('kh-bp', 'Chi phí khấu hao theo bộ phận', 'depreciation', 'khấu hao theo bộ phận; phân bổ theo bộ phận', { intent: { section: 'expense' }, needs: SEE }),
  report('dc-ts', 'Đối chiếu sổ tài sản và sổ cái', 'depreciation', 'đối chiếu tài sản; đối chiếu thẻ và sổ cái', { intent: { section: 'recon' }, needs: SEE }),
  report('gt-lsx', 'Bảng giá thành lệnh sản xuất', 'production', 'giá thành; so sánh thực xuất với định mức; giá thành đơn vị', { intent: { tab: 'orders' }, note: 'Mở một lệnh để xem bảng giá thành' }),
  report('gt-ck', 'Giá thành cuối kỳ theo đối tượng', 'production', 'bảng giá thành; tính giá thành; 154; dở dang cuối kỳ', { intent: { tab: 'period' } }),
  report('tn-thu', 'Tuổi nợ, công nợ phải thu khách hàng', 'arap', 'tuổi nợ phải thu; công nợ phải thu; cnpt; nợ khách hàng; tuổi nợ; theo dõi phải thu; đối chiếu công nợ khách hàng', SALES),
  report('tn-tra', 'Tuổi nợ, công nợ phải trả nhà cung cấp', 'arap', 'tuổi nợ phải trả; công nợ phải trả; nợ nhà cung cấp; tuổi nợ; đối chiếu công nợ nhà cung cấp', BUY),
  report('tn-tu', 'Tuổi nợ tạm ứng', 'advances', 'tạm ứng quá hạn; 141; tuổi nợ tạm ứng, biên bản kiểm kê quỹ', { intent: { tab: 'aging' } }),
  report('cho-thu', 'Hàng chờ thu tiền', 'revenue', 'chờ thu tiền; đến hạn thu; hóa đơn chưa thu', { ...SALES, intent: { section: 'queue' } }),
  report('no-qh', 'Thông báo nợ quá hạn', 'revenue', 'nợ quá hạn; nhắc nợ; thư nhắc nợ', { ...SALES, intent: { section: 'overdue' } }),
  report('ban-hang', 'Báo cáo bán hàng, giá vốn, lãi gộp', 'revenue', 'doanh thu theo khách hàng; doanh thu theo mặt hàng; phân tích tiêu thụ, giá vốn, lãi gộp; thu tiền bán hàng; lãi gộp; 511; 632', { ...SALES, intent: { section: 'reports' } }),
  report('cho-tra', 'Hàng chờ thanh toán nhà cung cấp', 'procurement', 'chờ thanh toán; đến hạn trả; chấp nhận thanh toán; hàng chờ thanh toán theo ngày đáo hạn', { ...BUY, intent: { section: 'queue' } }),
  report('xh-ncc', 'Xếp hạng nhà cung cấp', 'procurement', 'duyệt nhà cung cấp; đánh giá nhà cung cấp', { ...BUY, intent: { section: 'suppliers' } }),
  report('hd-ban-tt', 'Tiến độ, lịch thanh toán hợp đồng bán', 'contracts', 'tiến độ hợp đồng; tiến độ, lịch thanh toán, chênh lệch giá hợp đồng', SALES),
  report('hd-mua-tt', 'Tiến độ, lịch thanh toán hợp đồng mua', 'contracts', 'tiến độ hợp đồng; tiến độ, lịch thanh toán, chênh lệch giá hợp đồng', BUY),
  report('ck-bc', 'Báo cáo chiết khấu thương mại', 'discounts', 'cktm; báo cáo chiết khấu', { ...SALES, intent: { tab: 'report' } }),
  report('ck-bc-mua', 'Báo cáo chiết khấu thương mại được hưởng', 'discounts', 'cktm mua; chiết khấu nhà cung cấp', { ...BUY, intent: { tab: 'report' } }),
  report('cktt-bc', 'Báo cáo chiết khấu thanh toán', 'paydiscount', 'cktt; dso; dpo', { ...SALES, intent: { tab: 'report' } }),
  report('vay-bk', 'Sổ tiền vay, lịch trả nợ', 'loans', 's34; s34-dn; bảng kê khế ước vay và lịch trả nợ; 341', { note: 'Mở sổ hoặc lịch trả nợ ở dòng khế ước' }),
  report('vay-dc', 'Đối chiếu sổ vay và sổ cái', 'loans', 'đối chiếu vay', { intent: { section: 'recon' } }),
  report('dc-nh', 'Sao kê, đối chiếu ngân hàng', 'bank', 'sao kê; đối chiếu ngân hàng; đối chiếu sao kê ngân hàng; nhập sao kê', { intent: { tab: 'recon' } }),
  report('bk-hd', 'Bảng kê hóa đơn GTGT mua vào, bán ra', 'vat', 'bảng kê; bảng kê thuế; bảng kê hóa đơn mua vào, bán ra; bảng kê hóa đơn gtgt; đầu vào đầu ra', { intent: { tab: 'listing' } }),
  report('dc-gtgt', 'Đối chiếu hóa đơn, sổ và tờ khai GTGT', 'vat', 'đối chiếu thuế; đối chiếu hóa đơn điện tử; đối chiếu 3 nguồn', { intent: { tab: 'rec' } }),
  report('tk-gtgt', 'Tờ khai thuế GTGT (01/GTGT)', 'tax', '01gtgt; 01/gtgt; tờ khai gtgt; tờ khai thuế; hồ sơ khai thuế gtgt, tndn, tncn; hskt; khai thuế', { intent: { tab: 'dossiers' } }),
  report('tk-tndn', 'Quyết toán thuế TNDN (03/TNDN)', 'tax', '03tndn; 03/tndn; tờ khai tndn; quyết toán thuế; tndn; thuế thu nhập doanh nghiệp', { intent: { tab: 'dossiers' } }),
  report('tk-tncn', 'Tờ khai thuế TNCN (05/KK-TNCN)', 'tax', '05tncn; 05/tncn; 05kk; tờ khai tncn; quyết toán tncn', { intent: { tab: 'dossiers' }, ...PAY }),
  report('bt-tndn', 'Bảng tính thuế TNDN', 'tax', 'tính thuế tndn; tạm tính tndn; chi phí không được trừ; 8211', { intent: { tab: 'cit' } }),
  report('bt-tncn', 'Bảng tính thuế TNCN', 'tax', 'tncn; tính thuế tncn; giảm trừ gia cảnh; người phụ thuộc; 3335', { intent: { tab: 'pit' }, ...PAY }),
  report('so-thue', 'Sổ nghĩa vụ thuế', 'tax', 'nghĩa vụ thuế; tiền thuế phải nộp; nộp thuế; 333', { intent: { tab: 'ledger' } }),
  report('tk-tain', 'Tổng hợp tờ khai thuế tài nguyên (01/TAIN, 02/TAIN)', 'resourcetax', '01tain; 01/tain; 02tain; 02/tain; thuế tài nguyên; tổng hợp tờ khai 01/tain, 02/tain, phí thu hộ; sản lượng khai thác; nước mặt; nước dưới đất; 3336', { intent: { tab: 'month' } }),
  report('phi-thu-ho', 'Bảng kê phí thu hộ trên hóa đơn bán', 'resourcetax', 'phí thu hộ; phí bảo vệ môi trường; nước thải; dịch vụ môi trường rừng; 3339', { intent: { tab: 'fees' } }),
  report('bk-ntnn', 'Bảng kê thuế nhà thầu nước ngoài (01/NTNN)', 'withholding', '01ntnn; 01/ntnn; thuế nhà thầu; fct; nhà thầu nước ngoài; bảng kê 01/ntnn, 06/tncn', { intent: { tab: 'listing' } }),
  report('bk-06tncn', 'Bảng kê thuế TNCN từ đầu tư vốn (06/TNCN)', 'withholding', '06tncn; 06/tncn; thuế tncn cổ tức; đầu tư vốn; chia cổ tức cá nhân', { intent: { tab: 'pit' }, ...PAY }),
  report('kq-bp', 'Kết quả theo bộ phận', 'costpnl', 'lãi lỗ bộ phận; kết quả bộ phận; trung tâm chi phí; p&l bộ phận; nhà máy nước; trạm bơm'),
  report('ns-th', 'Thực hiện so với ngân sách', 'budgets', 'ngân sách thực hiện; vượt ngân sách; actual vs budget; ngân sách, thực hiện so với ngân sách; dự toán', { intent: { tab: 'compare' } }),
  report('luong-th', 'Tổng hợp lương theo nhân viên', 'payroll', 'bảng tổng hợp lương; lương nhân viên; 334', { intent: { section: 'summary' }, ...PAY }),
  report('luong-ds', 'Các bảng lương đã nhập', 'payroll', 'bảng lương đã nhận', { intent: { section: 'sheets' }, ...PAY }),
  report('bc-nhom', 'Báo cáo theo nhóm danh mục', 'groups', 'báo cáo nhóm', { intent: { tab: 'report' } }),
  report('dl-bt', 'Dữ liệu bút toán', 'dataentries', 'bảng dữ liệu; lọc bút toán; tìm bút toán'),
  report('dl-tk', 'Dữ liệu số dư, phát sinh tài khoản', 'dataaccounts', 'bảng dữ liệu; số dư, phát sinh tài khoản; lọc tài khoản'),
  report('dl-cn', 'Dữ liệu công nợ', 'datapartners', 'bảng dữ liệu; lọc công nợ'),
  report('dl-tn', 'Dữ liệu tuổi nợ', 'dataaging', 'bảng dữ liệu; lọc tuổi nợ'),
  report('dl-kho', 'Dữ liệu tồn kho', 'datastock', 'bảng dữ liệu; lọc tồn kho; tồn âm; hàng không luân chuyển'),
  report('dl-hd', 'Dữ liệu hóa đơn GTGT', 'datainvoices', 'bảng dữ liệu; lọc hóa đơn; hóa đơn thiếu mã số thuế'),
  report('dl-ts', 'Dữ liệu tài sản', 'dataassets', 'bảng dữ liệu; lọc tài sản'),
  report('dl-bctc', 'Dữ liệu báo cáo tài chính', 'dataforms', 'bảng dữ liệu; chỉ tiêu báo cáo; lọc chỉ tiêu'),

  // ---- Nghiệp vụ, danh mục
  catalog('viec', 'Việc cần làm (Quản lý chu trình)', 'cycles', 'việc cần làm; quản lý chu trình; việc đang chờ; chờ duyệt; worklist'),
  catalog('dat-hang', 'Danh mục cần đặt hàng', 'procurement', 'cần đặt hàng; tồn tối thiểu; đề xuất mua', { ...BUY, intent: { section: 'reorder' } }),
  catalog('pbcp', 'Phân bổ chi phí mua', 'stock', 'pbcp; chi phí mua hàng; chi phí vận chuyển; thuế nhập khẩu; landed cost', { intent: { stockTab: 'landed' }, needs: 'voucher.view' }),
  catalog('gia-xuat', 'Tính giá xuất kho cuối tháng', 'stock', 'tính giá xuất kho; giá vốn; giá bình quân; bình quân cuối tháng', { intent: { stockTab: 'costing' }, needs: 'voucher.view' }),
  catalog('bdmt', 'Đo độ khô, BDMT', 'stock', 'bdmt; độ khô; dăm gỗ; chứng thư; đo độ khô bdmt; mt/bdmt', { intent: { stockTab: 'bdmt' } }),
  catalog('du-phong', 'Dự phòng nợ phải thu khó đòi', 'allowances', 'trích lập dự phòng; hoàn nhập dự phòng; 2293; nợ quá hạn', { intent: { tab: 'Receivable' } }),
  catalog('du-phong-kho', 'Dự phòng giảm giá hàng tồn kho', 'allowances', 'giá trị thuần có thể thực hiện được; 2294; nrv', { intent: { tab: 'Inventory' } }),
  catalog('bac-du-phong', 'Bậc trích dự phòng theo tuổi nợ', 'allowances', 'tỷ lệ trích lập; chính sách dự phòng', { intent: { tab: 'policy' } }),
  catalog('no-da-xu-ly', 'Sổ theo dõi nợ khó đòi đã xử lý', 'salesapproval', 'nợ đã xóa; thu lại nợ đã xóa; nợ khó đòi đã xử lý', { ...SALES, intent: { tab: 'bad' } }),
  catalog('giu-hang', 'Giữ hàng', 'stock', 'giữ hàng cho đơn; đặt trước hàng', { intent: { stockTab: 'reserve' } }),
  catalog('dinh-muc', 'Định mức, tổ xưởng', 'production', 'định mức nguyên vật liệu; bom; tổ xưởng; đơn giá nhân công', { intent: { tab: 'master' } }),
  catalog('hddt', 'Hóa đơn điện tử', 'einvoice', 'hddt; hđđt; phát hành hóa đơn', { ...SALES, intent: { tab: 'docs' } }),
  catalog('ss04', 'Thông báo sai sót hóa đơn (04/SS-HĐĐT)', 'einvoice', '04ss; 04/ss; sai sót hóa đơn', { ...SALES, intent: { tab: 'notices' } }),
  catalog('rsdt', 'Thông báo của cơ quan thuế (01/TB-RSĐT)', 'einvoice', '01tb; rsdt; rủi ro hóa đơn', { ...SALES, intent: { tab: 'risk' } }),
  catalog('hddt-ncc', 'Hóa đơn điện tử của nhà cung cấp', 'einvoice', 'hddt mua; hóa đơn điều chỉnh của nhà cung cấp', BUY),
  catalog('duyet-ban', 'Phê duyệt bán hàng', 'salesapproval', 'duyệt trả hàng; duyệt giảm giá', { ...SALES, intent: { tab: 'adj' } }),
  catalog('cktm', 'Chiết khấu thương mại cho khách', 'discounts', 'thỏa thuận chiết khấu; chiết khấu doanh số', { ...SALES, intent: { tab: 'agreements' } }),
  catalog('cktm-mua', 'Chiết khấu thương mại được hưởng', 'discounts', 'thỏa thuận chiết khấu; chiết khấu mua hàng', { ...BUY, intent: { tab: 'agreements' } }),
  catalog('cktt', 'Chiết khấu thanh toán cho khách', 'paydiscount', 'chiết khấu trả sớm', SALES),
  catalog('cktt-mua', 'Chiết khấu thanh toán được hưởng', 'paydiscount', 'chiết khấu trả sớm', BUY),
  catalog('fx', 'Đánh giá lại ngoại tệ', 'fx', 'ngoại tệ; tỷ giá; chênh lệch tỷ giá; 413', { intent: { section: 'revaluation' } }),
  catalog('lai-vay', 'Trích lãi vay', 'loans', 'lãi vay; tính lãi vay; chi phí lãi vay; 335', { intent: { section: 'interest' } }),
  catalog('csh', 'Chủ sở hữu, vốn cam kết', 'equity', 'cổ đông; thành viên góp vốn; 411', { intent: { tab: 'holders' } }),
  catalog('vat', 'Thuế GTGT', 'vat', 'gtgt; vat; thuế giá trị gia tăng; 133; 1331; 1332; 3331; thuế đầu vào; thuế đầu ra'),
  catalog('vat-kt', 'Khấu trừ thuế GTGT cuối kỳ', 'vat', 'khấu trừ thuế; bù trừ thuế; kết chuyển thuế gtgt', { intent: { tab: 'offset' } }),
  catalog('vat-nhap', 'Nhập dữ liệu hóa đơn điện tử', 'vat', 'nhập xml hóa đơn; tải hóa đơn thuế', { intent: { tab: 'import' } }),
  catalog('vat-dt', 'Dự thảo tờ khai GTGT', 'vat', 'số đã kê khai', { intent: { tab: 'decl' } }),
  catalog('mau-thue', 'Danh mục mẫu tờ khai thuế', 'tax', 'mẫu tờ khai; phụ lục thuế', { intent: { tab: 'forms' } }),
  catalog('vat-pb', 'Phân bổ thuế GTGT đầu vào dùng chung', 'vat', 'gtgt dùng chung; phân bổ thuế đầu vào; thuế không được khấu trừ; doanh thu không chịu thuế', { intent: { tab: 'offset' } }),
  catalog('tn-nguon', 'Nguồn khai thác, biểu giá thuế tài nguyên', 'resourcetax', 'nguồn khai thác; giá tính thuế tài nguyên; thuế suất tài nguyên', { intent: { tab: 'sources' } }),
  catalog('tn-qt', 'Quyết toán thuế tài nguyên năm (02/TAIN)', 'resourcetax', 'quyết toán thuế tài nguyên', { intent: { tab: 'year' } }),
  catalog('ntnn-dk', 'Điều khoản thuế nhà thầu theo hợp đồng', 'withholding', 'hợp đồng nhà thầu; net; gross; tỷ lệ thuế nhà thầu', { intent: { tab: 'terms' } }),
  catalog('lich-pb', 'Lịch phân bổ doanh thu nhận trước, chi phí trả trước', 'deferred', 'phân bổ doanh thu; doanh thu chưa thực hiện; 3387; chi phí trả trước dịch vụ; bảo hiểm; thuê phần mềm; cấp quyền khai thác nước'),
  catalog('ns', 'Lập, duyệt ngân sách', 'budgets', 'ngân sách; dự toán; kế hoạch chi phí; duyệt ngân sách', { intent: { tab: 'list' } }),
  catalog('tra-luong', 'Hàng chờ trả lương', 'payroll', 'trả lương; chi lương; trả lương qua ngân hàng', { intent: { section: 'queue' }, ...PAY }),
  catalog('ho-so-luong', 'Hồ sơ lương nhân viên', 'payrollcalc', 'mức lương; lương cơ bản; lương đóng bảo hiểm; phụ cấp', { intent: { tab: 'pay' }, ...PAY }),
  catalog('tham-so-bh', 'Tham số bảo hiểm, làm thêm giờ', 'payrollcalc', 'tỷ lệ bhxh; bhyt; bhtn; kinh phí công đoàn; mức trần bảo hiểm; tỷ lệ làm thêm giờ', { intent: { tab: 'policy' }, needs: 'config.manage' }),
  catalog('luong', 'Tiền lương', 'payroll', 'lương; nhân công', PAY),
  catalog('bao-tri', 'Lịch bảo trì tài sản', 'assetcycle', 'bảo trì; bảo dưỡng; kpi bảo trì; mtbf; mttr', { intent: { section: 'maintenance' }, needs: SEE }),
  catalog('ts', 'Tài sản cố định', 'assets', 'tscđ; danh mục tài sản; 211; tài sản, công cụ dụng cụ'),
  catalog('ccdc', 'Công cụ dụng cụ', 'tools', 'ccdc; danh mục công cụ dụng cụ; 153; 242'),
  catalog('cptt', 'Chi phí trả trước', 'prepaid', 'cptt; danh mục chi phí trả trước; 242'),
  catalog('moc-dv', 'Mốc, chấm giờ dịch vụ bán', 'services', 'chấm giờ; tiến độ dịch vụ', { ...SALES, intent: { tab: 'progress' } }),
  catalog('moc-dv-mua', 'Mốc, chấm giờ dịch vụ mua', 'services', 'chấm giờ; tiến độ dịch vụ', { ...BUY, intent: { tab: 'progress' } }),
  catalog('ct-ds', 'Danh sách chứng từ kế toán', 'vouchers', 'tìm chứng từ; duyệt chứng từ; ghi sổ; đảo chứng từ; chứng từ lương'),
  catalog('tk', 'Hệ thống tài khoản', 'accounts', 'httk; tài khoản kế toán; cây tài khoản; danh mục tài khoản'),
  catalog('kh', 'Khách hàng', 'catalog', 'danh mục khách hàng; khách hàng, nhà cung cấp, nhân viên; đối tượng; danh mục đối tượng; kh'),
  catalog('ncc', 'Nhà cung cấp', 'catalog', 'ncc; danh mục nhà cung cấp; người bán'),
  catalog('nv', 'Nhân viên', 'catalog', 'danh mục nhân viên; người lao động'),
  catalog('vt', 'Kho, vật tư, hàng hóa, dịch vụ', 'items', 'kho & vật tư; vật tư; hàng hóa; vthh; danh mục kho; danh mục vật tư; 152; 156'),
  catalog('dvt', 'Đơn vị tính', 'items', 'đơn vị tính; dvt; đvt; đơn vị; gộp đơn vị; thùng; cái; tấn', { intent: { section: 'units' } }),
  catalog('tygia', 'Bảng tỷ giá theo ngày, ngân hàng', 'fx', 'tỷ giá; bảng tỷ giá; tỷ giá mua; tỷ giá bán; tỷ giá chuyển khoản; ngân hàng; tiền tệ', { intent: { section: 'rates' } }),
  catalog('vieccuoiky', 'Thứ tự việc cuối kỳ', 'periods', 'việc cuối kỳ; thứ tự cuối kỳ; phụ thuộc; chạy lại; tính lại; giá kho; khấu hao; giá thành; kết chuyển', { intent: { section: 'period-dependencies' } }),
  catalog('doichieudauky', 'Đối chiếu số dư ban đầu', 'opening', 'đối chiếu số dư ban đầu; số dư đầu kỳ; ngày cắt; tính hai lần; tồn đầu kỳ; công nợ đầu kỳ', { intent: { section: 'opening-reconcile' } }),
  catalog('nh-ty', 'Tài khoản ngân hàng', 'companybanks', 'số tài khoản ngân hàng; tài khoản ngân hàng (công ty, đối tượng)'),
  catalog('bo-phan', 'Bộ phận, trung tâm chi phí', 'costcenters', 'bộ phận; trung tâm chi phí; cost center; nhà máy; trạm bơm; chi nhánh'),
  catalog('nhom', 'Nhóm danh mục', 'groups', 'tạo nhóm mới; thêm nhóm; nhóm khách hàng; nhóm vật tư; nhóm tài sản; cây nhóm', { intent: { tab: 'tree' } }),

  // ---- Thiết lập, quản trị
  setup('tl', 'Thiết lập ban đầu', 'setup', 'thiết lập; thiết lập công ty; cấu hình; tùy chọn', { intent: { setupTab: 'start' } }),
  setup('vai-tro', 'Vai trò tài khoản', 'setup', 'vttk; ánh xạ tài khoản; tài khoản mặc định', { intent: { setupTab: 'roles' } }),
  setup('auto', 'Hạch toán tự động', 'setup', 'bút toán tự động', { intent: { setupTab: 'auto' } }),
  setup('dk-tien', 'Định khoản phiếu thu, chi', 'setup', 'quy tắc hạch toán; quy tắc thu chi', { intent: { setupTab: 'auto', section: 'cash-rules' } }),
  setup('ket-chuyen', 'Bộ quy tắc kết chuyển', 'setup', 'kết chuyển; bút toán kết chuyển; quy tắc kết chuyển; 911', { intent: { setupTab: 'auto', section: 'closing' } }),
  setup('pp-gia', 'Phương pháp tính giá xuất kho', 'setup', 'fifo; nhập trước xuất trước; bình quân tức thời', { intent: { setupTab: 'auto', section: 'costing' } }),
  setup('ky', 'Khóa kỳ, kết chuyển cuối kỳ', 'periods', 'khóa sổ; khóa kỳ; kỳ kế toán; mở kỳ; đóng kỳ; bảng kiểm đóng kỳ; kết chuyển lãi lỗ; khóa kỳ, kết chuyển'),
  setup('lai-lo', 'Chuyển lãi, lỗ đầu năm (4212 → 4211)', 'periods', '4212; 4211; 421; chuyển lãi lỗ; chuyển lãi/lỗ; lợi nhuận chưa phân phối; chuyển lãi lỗ đầu năm', { intent: { section: 'year-result' } }),
  setup('nam', 'Năm tài chính', 'setup', 'niên độ; mở năm mới; năm kế toán', { intent: { setupTab: 'years' } }),
  setup('che-do', 'Chế độ kế toán', 'setup', 'tt99; tt200; tt133; thông tư 99; chuyển chế độ', { intent: { setupTab: 'regime' } }),
  setup('duyet', 'Quy trình duyệt', 'setup', 'phê duyệt; người lập khác người duyệt', { intent: { setupTab: 'approval' } }),
  setup('ky-gtgt', 'Kỳ kê khai GTGT', 'setup', 'kê khai tháng; kê khai quý; kỳ kê khai thuế', { intent: { setupTab: 'vat' } }),
  setup('ma-ct', 'Bộ mã chứng từ', 'setup', 'đánh số chứng từ; số chứng từ; ký hiệu chứng từ', { intent: { setupTab: 'numbering' } }),
  setup('mau-in', 'Mẫu in', 'setup', 'logo; bản in; chữ ký trên mẫu; mẫu chứng từ; mẫu trống; in mẫu trống; phụ lục i; biểu mẫu chứng từ', { intent: { setupTab: 'print' } }),
  setup('mau-bc', 'Mẫu báo cáo, soạn công thức', 'reports', 'nạp mẫu báo cáo; công thức báo cáo; cập nhật mẫu', { intent: { tab: 'defs' } }),
  setup('nhap-xl', 'Nhập từ Excel/CSV', 'import', 'nhập excel; nhập csv; import; nhập danh mục từ tệp'),
  setup('tich-hop', 'Tình trạng tích hợp (hóa đơn điện tử, sao lưu, truy cập từ xa)', 'admin', 'kết nối; tích hợp; trạng thái; lỗi kết nối; thử nghiệm; giả lập', { intent: { section: 'integrations' }, system: true }),
  setup('sao-luu', 'Sao lưu, khôi phục (AES-256)', 'admin', 'sao lưu; backup; khôi phục; sao lưu aes-256; sao lưu tự động', { intent: { section: 'backup' }, system: true }),
  setup('noi-luu', 'Nơi lưu dữ liệu (SQLite, PostgreSQL)', 'admin', 'cơ sở dữ liệu; csdl; sql; sqlite; postgresql; chuyển dữ liệu; máy chủ dữ liệu', { intent: { section: 'database' }, system: true }),
  setup('truy-cap-xa', 'Truy cập từ xa (mạng nội bộ, internet)', 'admin', 'ip tĩnh; online; làm từ xa; https; chứng chỉ ssl; tên miền; internet; lan; điện thoại', { intent: { section: 'remote' }, system: true }),
  setup('ket-noi-pg', 'Đổi mật khẩu, thông tin kết nối PostgreSQL', 'admin', 'đổi mật khẩu cơ sở dữ liệu; đổi máy chủ dữ liệu; chuỗi kết nối; connection string', { intent: { section: 'database' }, system: true }),
  setup('dich-vu', 'Chạy như dịch vụ Windows', 'admin', 'windows service; tự khởi động; tự chạy khi bật máy; chạy nền; máy chủ', { intent: { section: 'remote' }, system: true }),
  setup('nguoi-dung', 'Người dùng, phân quyền', 'admin', 'user; tài khoản đăng nhập; vai trò người dùng; quyền; người dùng, quyền, sao lưu', { intent: { section: 'users' }, system: true }),
  setup('cong-ty', 'Công ty', 'admin', 'thêm công ty; thông tin công ty; mã số thuế công ty', { intent: { section: 'companies' }, system: true }),
  setup('cd-xm', 'Khai báo, xác minh chế độ kế toán', 'admin', 'xác minh chế độ', { intent: { section: 'regimes' }, system: true }),
  setup('nkkt', 'Nhật ký kiểm toán', 'admin', 'nkkt; audit; lịch sử thao tác; ai đã sửa', { intent: { section: 'audit' }, needs: 'audit.view' }),
  setup('mat-khau', 'Đổi mật khẩu của tôi', 'home', 'mật khẩu; đổi mật khẩu; password', { dialog: 'password' }),
  setup('ma-xac-thuc', 'Mã xác thực lần hai của tôi', 'home', 'totp; 2fa; xác thực hai lớp; bảo mật hai lớp; mã otp; authenticator', { dialog: 'totp' }),
]

/** Tên phân hệ của mục: màn dùng chung lấy theo chiều mua hoặc bán. */
export function moduleLabel(i: Pick<SearchItem, 'screen' | 'kind' | 'dialog'>): string {
  if (i.dialog) return 'Thanh bên'
  const key = i.kind === 'Sales' ? 'sales' : i.kind === 'Purchase' ? 'purchase' : moduleOfScreen(i.screen)?.key ?? i.screen
  return MODULES.find(m => m.key === key)?.label ?? ''
}

/** Mục người dùng được thấy: nhập liệu cần quyền lập, còn lại cần quyền mở màn. Máy chủ vẫn là nơi quyết định. */
export const allowed = (i: SearchItem, has: (p: string) => boolean, systemAdmin = false) =>
  (!!i.dialog || (i.group === 'entry' ? canCreateAt(i.screen, has) : canSeeScreen(i.screen, has, systemAdmin))) && (!i.needs || has(i.needs)) && (!i.system || systemAdmin)

/** Ghép các mẫu báo cáo công ty đã nạp vào chỉ mục. Mục B01, B02… chung nhường chỗ khi đã biết đúng mẫu; chưa tải được thì giữ mục chung. */
export function withForms(defs: readonly FormRef[]): SearchItem[] {
  // Mẫu năm (B01-DN) đứng trước mẫu giữa niên độ và mẫu gián tiếp cùng họ, nên gõ "b01" rồi Enter ra mẫu dùng thường xuyên.
  const annual = (code: string) => /^B\d\d-DNN?$/i.test(code)
  const forms = latestForms(defs).sort((a, b) => Number(annual(b.code)) - Number(annual(a.code))), names = new Set(forms.map(d => familyOf(d.code)))
  const items = forms.map((d): SearchItem => {
    const same = CATALOG.find(i => i.intent?.reportForm && i.intent.reportForm === familyOf(d.code))
    return { id: `form:${d.code}`, group: 'report', label: `${d.code} – ${d.name}`, screen: 'reports', keywords: same?.keywords ?? [], intent: { report: yearToDate(d.id) },
      note: d.status === 'Verified' ? undefined : 'Mẫu chưa xác minh' }
  })
  const at = CATALOG.findIndex(i => i.intent?.reportForm)
  const fixed = (i: SearchItem) => !i.intent?.reportForm || !names.has(i.intent.reportForm)
  return [...CATALOG.slice(0, at).filter(fixed), ...items, ...CATALOG.slice(at).filter(fixed)]
}

const plain = (s: string) => fold(s).split(/[^a-z0-9]+/).filter(Boolean).join(' ')
/** Bậc khớp, số nhỏ đứng trước; null: không khớp. Nhãn và từ khóa trùng hẳn đứng trên, mục chỉ khớp giữa từ đứng cuối. */
export function rank(i: SearchItem, query: string): number | null {
  const q = plain(query)
  if (!q) return null
  const label = plain(i.label), keys = i.keywords.map(plain), all = [label, ...keys, plain(moduleLabel(i))].join(' ')
  // Cụm trong ngoặc kép giữ thứ tự và phải nằm gọn trong một tên hoặc một từ khóa: "thu phiếu" không ra Phiếu thu.
  const phrases = [...query.matchAll(/"([^"]+)"/g)].map(m => plain(m[1])).filter(Boolean)
  if (phrases.length) {
    if (!phrases.every(p => [label, ...keys].some(f => ` ${f} `.includes(` ${p} `)))) return null
  } else if (!matchesQuery([i.label, ...i.keywords, moduleLabel(i), all].join(' '), null, query) && !matchesQuery(all, null, q)) return null
  // Số hiệu (tài khoản, mẫu) chỉ khớp từ đầu một từ: gõ 331 không ra mục có 1331, 3331 (lỗi 12, 28/12/2026).
  if (q.split(' ').some(w => /^\d+$/.test(w) && !` ${all}`.includes(` ${w}`))) return null
  const starts = (text: string) => ` ${text}`.includes(` ${q}`), words = q.split(' '), eachIn = (text: string) => words.every(w => ` ${text}`.includes(` ${w}`))
  if (label === q) return 0
  if (keys.includes(q)) return 1
  if (label.startsWith(`${q} `)) return 2
  if (` ${label} `.includes(` ${q} `)) return 3
  if (starts(label)) return 4
  if (keys.some(starts)) return 5
  if (eachIn(label)) return 6
  return eachIn(all) ? 7 : 8
}
export const search = (items: readonly SearchItem[], query: string): SearchItem[] =>
  items.flatMap((i, n) => { const r = rank(i, query); return r === null ? [] : [{ i, r, n }] }).sort((a, b) => a.r - b.r || a.n - b.n).map(x => x.i)

/** Khoảng cách sửa chữ (thêm, bớt, thay, đảo hai chữ cạnh nhau) giữa hai từ không dấu; dừng sớm khi đã vượt `limit`. */
export function editDistance(a: string, b: string, limit = 2): number {
  if (Math.abs(a.length - b.length) > limit) return limit + 1
  const d = Array.from({ length: a.length + 1 }, (_, i) => Array.from({ length: b.length + 1 }, (_, j) => (i === 0 ? j : j === 0 ? i : 0)))
  for (let i = 1; i <= a.length; i++) {
    let best = limit + 1
    for (let j = 1; j <= b.length; j++) {
      const cost = a[i - 1] === b[j - 1] ? 0 : 1
      d[i][j] = Math.min(d[i - 1][j] + 1, d[i][j - 1] + 1, d[i - 1][j - 1] + cost)
      if (i > 1 && j > 1 && a[i - 1] === b[j - 2] && a[i - 2] === b[j - 1]) d[i][j] = Math.min(d[i][j], d[i - 2][j - 2] + 1)
      best = Math.min(best, d[i][j])
    }
    if (best > limit) return limit + 1
  }
  return d[a.length][b.length]
}

/**
 * Gõ sai chữ (thiếu, thừa, sai, đảo một chữ; từ dài từ 7 chữ được sai hai) mà không ra mục nào: thay từ sai bằng từ gần nhất có trong tên, từ khóa của các mục.
 * Trả truy vấn đã sửa cùng kết quả của nó; không sửa được hoặc vẫn không ra gì thì null. Số không sửa (gõ 1311 không thành 1331).
 */
export function didYouMean(items: readonly SearchItem[], query: string): { query: string; items: SearchItem[] } | null {
  const words = plain(query).split(' ').filter(Boolean)
  if (!words.length || search(items, query).length) return null
  const freq = new Map<string, number>()
  for (const w of items.flatMap(i => [i.label, ...i.keywords].flatMap(t => plain(t).split(' ')))) if (w.length > 1) freq.set(w, (freq.get(w) ?? 0) + 1)
  // Mỗi từ sai thử các từ gần nhất, giữ từ cho kết quả khớp tốt nhất (bậc của mục đầu), hòa thì từ hay gặp hơn: "thuu" thành "thu" chứ không thành "huu".
  const fixed = [...words]
  let changed = false
  words.forEach((w, n) => {
    if (freq.has(w) || /\d/.test(w) || w.length < 3) return
    const limit = w.length >= 7 ? 2 : 1
    let best: { word: string; score: number; often: number } | null = null
    for (const [v, often] of freq) {
      if (editDistance(w, v, limit) > limit) continue
      const q = [...fixed.slice(0, n), v, ...fixed.slice(n + 1)].join(' '), top = search(items, q)[0]
      if (!top) continue
      const score = rank(top, q) ?? 9
      if (!best || score < best.score || (score === best.score && (often > best.often || (often === best.often && v < best.word)))) best = { word: v, score, often }
    }
    if (best) { fixed[n] = best.word; changed = true }
  })
  if (!changed) return null
  const q = fixed.join(' '), found = search(items, q)
  return found.length ? { query: q, items: found } : null
}

const RECENT = 6
const recentKey = (companyId: string) => `hak.search.recent.${companyId}`
const countKey = (companyId: string) => `hak.search.count.${companyId}`
type Store = Pick<Storage, 'getItem' | 'setItem'>

function counts(store: Store, companyId: string): Record<string, number> {
  try { const v: unknown = JSON.parse(store.getItem(countKey(companyId)) ?? '{}'); return v && typeof v === 'object' && !Array.isArray(v) ? Object.fromEntries(Object.entries(v).filter(([, n]) => typeof n === 'number')) : {} } catch { return {} }
}
/** Mục hay dùng của một công ty trên máy này: mở từ 3 lần trở lên, nhiều lần nhất trước, tối đa 5 mục. */
export function frequentIds(store: Store, companyId: string, min = 3, take = 5): string[] {
  return Object.entries(counts(store, companyId)).filter(([, n]) => n >= min).sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0])).slice(0, take).map(([k]) => k)
}
/** Khóa các mục mở gần đây của một công ty, mới nhất trước. Không đọc được bộ nhớ trình duyệt thì coi như chưa có. */
export function recentIds(store: Store, companyId: string): string[] {
  try { const v: unknown = JSON.parse(store.getItem(recentKey(companyId)) ?? '[]'); return Array.isArray(v) ? v.filter(x => typeof x === 'string').slice(0, RECENT) : [] } catch { return [] }
}
export function keepRecent(store: Store, companyId: string, id: string) {
  try {
    store.setItem(recentKey(companyId), JSON.stringify([id, ...recentIds(store, companyId).filter(x => x !== id)].slice(0, RECENT)))
    // Đếm số lần mở để có nhóm "Hay dùng"; giữ 100 mục nhiều nhất cho bộ nhớ khỏi phình.
    const c = counts(store, companyId); c[id] = (c[id] ?? 0) + 1
    store.setItem(countKey(companyId), JSON.stringify(Object.fromEntries(Object.entries(c).sort((a, b) => b[1] - a[1]).slice(0, 100))))
  } catch { /* bộ nhớ đầy hoặc bị chặn: bỏ qua */ }
}
