import type { Voucher } from './api.ts'
import type { AssetCard } from './bookform.ts'
import type { Cell, Column, Section } from './cells.ts'
import type { PrintData } from './printdata.ts'
import { accounts, advanceRequestForm, advanceSettleForm, assetCountForm, BLANK, board, cashCountForm, CODE, col, contributionForm, DECISION, depreciationForm, DEPRECIATION_ROWS, disposalForm, DOTS, expenseListForm, HAND_DATE, handoverForm, inspectionForm, kv, materialForm, NAME, NO, num, payrollAllocationForm, payrollForm, paymentRequestForm, receiptForm,
  repairForm, s, STAMP, stockCountForm, stockForm, UNIT, voucherForm, type FormLine, type VoucherForm } from './voucherform.ts'

/**
 * Mẫu trống của Phụ lục I Thông tư 99/2025/TT-BTC để in ra ghi tay.
 * Mẫu phần mềm có số liệu thì lấy chính hàm dựng mẫu đó rồi bỏ số, nên cột, dòng cộng và chỗ ký không khai lại. Mười hai mẫu chưa có số liệu nguồn thì khai ở đây.
 */
type Blank = (d: PrintData) => VoucherForm
/** `rows`: số dòng trống, hoặc các dòng chữ có sẵn của mẫu; bảng thứ hai của mẫu luôn hai dòng trống. */
interface Rest { rows?: number | Cell[][]; date?: string; signDate?: boolean; columns?: (columns: Column[]) => Column[] }

const lineOf = (l: FormLine): FormLine[] => (typeof l === 'string' ? [l] : l.blank ?? [`${l.label}: ${DOTS}`])
const padded = (row: Cell[], columns: Column[]): Cell[] => columns.map((_, i) => row[i] ?? null)
function emptied(f: VoucherForm, { rows = 5, date = HAND_DATE, signDate = f.signDate, columns = c => c }: Rest): VoucherForm {
  const table = (t: Section, k: number): Section => {
    const kept = columns(t.columns), at = kept.map(c => t.columns.findIndex(x => x.letter === c.letter || c.letter === '14' && x.letter === '14a')), fixed = k === 0 ? rows : 2
    return { ...t, breakAt: undefined, columns: kept, rows: typeof fixed === 'number' ? Array.from({ length: fixed }, () => kept.map(() => null)) : fixed.map(r => padded(r, kept)),
      totals: (t.totals ?? []).map(r => at.map(i => (r[i] === 'x' || r[i]?.startsWith('Cộng') ? r[i] : null))) }
  }
  return { ...f, blank: true, stamp: undefined, date, signDate, unit: undefined, tables: f.tables.map(table), refs: f.refs.flatMap(l => (typeof l === 'string' || l.blank ? [] : [{ label: l.label, value: BLANK }])),
    lines: f.lines.flatMap(lineOf), after: f.after.flatMap(lineOf), tail: f.tail?.flatMap(lineOf) }
}

// ------------------------------------------------------------------ Dữ liệu rỗng cho các hàm dựng mẫu; mọi giá trị ở đây bị bỏ trước khi in.
const DAY = '2026-01-01'
const voucher = (type: string) => ({ voucherType: type, number: '', status: 'Posted', voucherDate: DAY, postingDate: DAY, description: '', totalDebit: '0', lines: [] }) as unknown as Voucher
const paid = (d: PrintData, inward: boolean): PrintData => ({ ...d, money: { inward, amount: '0', currency: null, currencyName: null, foreignAmount: null, rate: null } })
const stock = (type: string) => ({ id: '', number: '', type, status: 'Posted', postingDate: DAY, description: '', warehouseId: '', toWarehouseId: null })
const card: AssetCard = { code: '', name: '', inServiceDate: DAY, department: null, costs: [], wear: [], disposalNumber: null, disposalDate: null, disposalReason: null,
  profile: { specs: null, origin: null, madeYear: null, capacity: null, handoverNo: null, handoverDate: null, suspendedOn: null, suspendReason: null, accessories: null } }
const advance = { row: { number: '', employeeCode: '', employeeName: '', purpose: '', amount: '0', requestDate: DAY, dueDate: DAY, status: '', paymentVoucherNumber: null, settlementVoucherNumber: null, spentAmount: null }, lines: [] }
const group = { accountCode: null, name: '', gross: '0', unionFee: '0', socialInsurance: '0', healthInsurance: '0', unemploymentInsurance: '0' }
const wages = { number: '', periodFrom: DAY, periodTo: DAY, voucherStatus: 'Posted', groups: [], withheld: group, employeeInsurance: '0', employerInsurance: '0', unionFee: '0' }
const none = { cost: '0', amount: '0', parts: {} }

const MONTH = 'Tháng …… năm …………'
const EXPENSES = [['622', 'Chi phí nhân công trực tiếp'], ['623', 'Chi phí sử dụng máy thi công'], ['627', 'Chi phí sản xuất chung'], ['641', 'Chi phí bán hàng'], ['642', 'Chi phí quản lý doanh nghiệp'], ['242', 'Chi phí chờ phân bổ'], ['335', 'Chi phí phải trả'], ['241', 'Xây dựng cơ bản dở dang'],
  ['334', 'Phải trả người lao động'], ['338', 'Phải trả, phải nộp khác']]
const expenseRows = (list: string[][]): Cell[][] => [...list.map(([code, name], i) => [`${i + 1}`, `TK ${code} - ${name}`]), [`${list.length + 1}`]]
const PLACES = [...['a', 'b', 'c', 'd'].map(key => ({ key, code: '627', name: 'Phân xưởng (sản phẩm)' })), ...[['623', 'Chi phí sử dụng máy thi công'], ['641', 'Chi phí bán hàng'], ['642', 'Chi phí quản lý doanh nghiệp'], ['241', 'XDCB dở dang'], ['242', 'Chi phí chờ phân bổ'], ['335', 'Chi phí phải trả']].map(([code, name]) => ({ key: code, code, name }))]
const ADVANCE_ROWS = ['I. Số tiền tạm ứng', '1. Số tạm ứng các kỳ trước chưa chi hết', '2. Số tạm ứng kỳ này:', '- Phiếu chi số ………… ngày …………', '- Phiếu chi số ………… ngày …………', '- …', 'II. Số tiền đã chi', '1. Chứng từ số ………… ngày …………', '2. …', 'III. Chênh lệch', '1. Số tạm ứng chi không hết (I – II)', '2. Chi quá số tạm ứng (II – I)'].map(x => [x])
const cashRows = (sheets: number, x: Cell[]): Cell[][] => [['I', 'Số dư theo sổ quỹ', ...x], ['II', 'Số kiểm kê thực tế', ...x], ...Array.from({ length: sheets }, (_, i) => [`${i + 1}`, `${i ? '' : 'Trong đó: '}- Loại …………`]), ['III', 'Chênh lệch (III = I – II)', ...x]]
/** Cột 14 của bảng lương gốc để mở ("…"), phần mềm tách thành BHYT, BHTN và khoản khác khi có số. */
const payrollColumns = (cs: Column[]) => cs.filter(c => c.letter !== '14b' && c.letter !== '14c').map(c => (c.letter === '14a' ? { ...c, letter: '14', header: '…', label: '…' } : c.letter === '16' ? { ...c, label: 'Cộng' } : c))

// ------------------------------------------------------------------ Mười hai mẫu chưa có số liệu nguồn

const PEOPLE = [col('A', 'STT', NO), col('B', 'Họ và tên', { width: 30 })], RANK = 'Ngạch bậc lương hoặc cấp bậc chức vụ', WORDS = `Tổng số tiền (viết bằng chữ): ${DOTS}`
const n = (letter: string, header: string) => col(letter, header, { numeric: true })
const empty = (name: string, columns: Column[], rows: number | Cell[][], total?: Cell[]): Section => ({ name, columns, rows: typeof rows === 'number' ? Array.from({ length: rows }, () => columns.map(() => null)) : rows.map(r => padded(r, columns)), totals: total && [padded(total, columns)] })
const only = (no: string, title: string, f: Partial<VoucherForm> & Pick<VoucherForm, 'lines' | 'signers'>): Blank => () => ({ no, title, blank: true, date: HAND_DATE, refs: [kv('Số', BLANK)], tables: [], after: [], ...f })
const BOOK = [kv('Quyển số', BLANK), kv('Số', BLANK)], TRIP = 'từ ngày …… / …… / ……… đến ngày …… / …… / ………', HAND = `${DOTS}${DOTS}`

const OVERTIME = ['Làm thêm ngày làm việc', 'Làm thêm ngày thứ bảy, chủ nhật', 'Làm thêm ngày lễ, ngày tết', 'Làm thêm buổi đêm']
const REVALUE = ['Giá trị đang ghi sổ', 'Giá trị còn lại theo đánh giá lại', 'Chênh lệch']

const ONLY_BLANK: Record<string, Blank> = {
  '02-LĐTL': only('02-LĐTL', 'BẢNG THANH TOÁN TIỀN THƯỞNG', { date: 'Quý …… năm …………', lines: [], after: [WORDS], signDate: true, signers: [s('Người lập bảng'), s('Kế toán trưởng'), s('Giám đốc')],
    tables: [empty('Tiền thưởng', [...PEOPLE, col('C', RANK), col('1', 'Mức thưởng: xếp loại thưởng', { group: 'Mức thưởng', label: 'Xếp loại thưởng' }), num('2', 'Mức thưởng', 'Số tiền'), col('D', 'Mức thưởng: ký nhận', { group: 'Mức thưởng', label: 'Ký nhận' }), col('E', 'Ghi chú')], 8, [null, 'Cộng', 'x', null, null, 'x', 'x'])] }),
  '03-LĐTL': only('03-LĐTL', 'BẢNG THANH TOÁN TIỀN LÀM THÊM GIỜ', { date: MONTH, lines: [], after: [WORDS], signDate: true, signers: [s('Người lập bảng'), s('Kế toán trưởng'), s('Người duyệt')],
    tables: [empty('Làm thêm giờ', [...PEOPLE, col('C', RANK), n('1', 'Hệ số lương'), n('2', 'Hệ số phụ cấp chức vụ'), n('3', 'Cộng hệ số'), n('4', 'Tiền lương tháng'), num('5', 'Mức lương', 'Ngày'), num('6', 'Mức lương', 'Giờ'),
      ...OVERTIME.flatMap((x, i) => [num(`${7 + i * 2}`, x, 'Số giờ'), num(`${8 + i * 2}`, x, 'Thành tiền')]), n('15', 'Tổng cộng tiền'), num('16', 'Số ngày nghỉ bù', 'Số giờ'), num('17', 'Số ngày nghỉ bù', 'Thành tiền'), n('18', 'Số tiền thực được thanh toán'), col('D', 'Người nhận tiền ký tên')], 6,
    [null, 'Cộng', null, 'x', 'x', 'x', 'x', 'x', 'x', 'x', null, 'x', null, 'x', null, 'x', null, null, 'x', null, null, 'x'])] }),
  '04-LĐTL': only('04-LĐTL', 'BẢNG THANH TOÁN TIỀN THUÊ NGOÀI', { date: '(Dùng cho thuê nhân công, thuê khoán việc)', signDate: true, signers: [s('Người đề nghị thanh toán'), s('Kế toán trưởng'), s('Người duyệt')],
    lines: [`Họ và tên người thuê: ${DOTS}`, `Bộ phận (hoặc địa chỉ): ${DOTS}`, `Đã thuê những công việc sau để ${HAND} tại địa điểm ${HAND} ${TRIP}`], after: [`Đề nghị ${DOTS} cho thanh toán số tiền: ${DOTS}`, `Số tiền (viết bằng chữ): ${DOTS}`, `(Kèm theo ${BLANK} chứng từ kế toán khác)`],
    tables: [empty('Thuê ngoài', [col('A', 'STT', NO), col('B', 'Họ và tên người được thuê'), col('C', 'CCCD/MST TNCN của người được thuê'), col('D', 'Nội dung hoặc tên công việc thuê'), n('1', 'Số công hoặc khối lượng công việc đã làm'), n('2', 'Đơn giá thanh toán'), n('3', 'Thành tiền'), n('4', 'Tiền thuế khấu trừ'),
      n('5 = 3 - 4', 'Số tiền còn lại được nhận'), col('E', 'Ký nhận')], 5, [null, 'Cộng', 'x', 'x', 'x', 'x', null, null, null, 'x'])] }),
  '05-LĐTL': only('05-LĐTL', 'HỢP ĐỒNG GIAO KHOÁN', { signers: [s('Đại diện bên nhận khoán'), s('Đại diện bên giao khoán')],
    lines: [...['giao', 'nhận'].flatMap(x => [`Họ và tên: ${DOTS} Chức vụ: ${DOTS}`, `Đại diện ${DOTS} bên ${x} khoán ${DOTS}`]), 'CÙNG KÝ KẾT HỢP ĐỒNG GIAO KHOÁN NHƯ SAU:', 'I- Điều khoản chung:', ...['Phương thức giao khoán', 'Điều kiện thực hiện hợp đồng', 'Thời gian thực hiện hợp đồng', 'Các điều kiện khác'].map(x => `- ${x}: ${DOTS}`),
      'II- Điều khoản cụ thể:', ...['1. Nội dung công việc khoán:', '2. Trách nhiệm, quyền lợi và nghĩa vụ của người nhận khoán:', '3. Trách nhiệm, quyền lợi và nghĩa vụ của bên giao khoán:'].flatMap(x => [x, `- ${DOTS}`, `- ${DOTS}`])] }),
  '06-LĐTL': only('06-LĐTL', 'BIÊN BẢN THANH LÝ (NGHIỆM THU) HỢP ĐỒNG GIAO KHOÁN', { signers: [s('Đại diện bên nhận khoán'), s('Đại diện bên giao khoán', STAMP)],
    lines: [...['giao', 'nhận'].map(x => `Họ và tên: ${DOTS} Chức vụ: ……………… Đại diện: ……………… Bên ${x} khoán: ${DOTS}`), `Cùng thanh lý Hợp đồng số ${DOTS} ngày …… tháng …… năm ………`, `Nội dung công việc (ghi trong hợp đồng) đã được thực hiện: ${DOTS}`, `Giá trị hợp đồng đã thực hiện: ${DOTS}`,
      `Bên …………… đã thanh toán cho bên …………… số tiền là ${DOTS} đồng (viết bằng chữ): ${DOTS}`, `Số tiền bị phạt do bên …………… vi phạm hợp đồng: ${DOTS} đồng (viết bằng chữ): ${DOTS}`, `Số tiền bên …………… còn phải thanh toán cho bên …………… là ${DOTS} đồng (viết bằng chữ): ${DOTS}`, `Kết luận: ${DOTS}`] }),
  '04-VT': only('04-VT', 'BẢNG KÊ CHI TIẾT VẬT TƯ CÒN LẠI CUỐI KỲ', { lines: [`Bộ phận sử dụng: ${DOTS}`], signers: [s('Phụ trách bộ phận sử dụng')],
    tables: [empty('Vật tư còn lại', [col('A', 'Số TT', NO), col('B', 'Tên, nhãn hiệu, quy cách, phẩm chất vật tư', NAME), col('C', 'Mã số', CODE), col('D', 'Đơn vị tính', UNIT), num('1', 'Số lượng', 'Tổng'), num('2', 'Số lượng', 'Để lại sử dụng'), num('3', 'Số lượng', 'Nhập lại kho')], 10)] }),
  '06-VT': only('06-VT', 'BẢNG KÊ MUA HÀNG', { refs: [...BOOK, ...accounts([], [])], lines: [`- Họ và tên người mua: ${DOTS}`, `- Bộ phận (phòng, ban): ${DOTS}`], after: [WORDS, `* Ghi chú: ${DOTS}`], signers: [s('Người mua'), s('Kế toán trưởng'), s('Người duyệt mua')],
    tables: [empty('Mua hàng', [col('A', 'STT', NO), col('B', 'Tên, quy cách, phẩm chất hàng hóa (vật tư, công cụ...)', NAME), col('C', 'Địa chỉ mua hàng'), col('D', 'Đơn vị tính', UNIT), n('1', 'Số lượng'), n('2', 'Đơn giá'), n('3', 'Thành tiền')], 8, [null, 'Cộng', 'x', 'x', 'x', 'x'])] }),
  '01-BH': only('01-BH', 'BẢNG THANH TOÁN HÀNG ĐẠI LÝ, KÝ GỬI', { refs: [...BOOK, ...accounts([], [])],
    lines: [`Căn cứ Hợp đồng số ${BLANK} ngày …… tháng …… năm ……… về việc bán hàng đại lý (ký gửi),`, 'Chúng tôi gồm:', ...[`${DOTS} có hàng đại lý (ký gửi)`, DOTS, `${DOTS} nhận bán hàng đại lý (ký gửi)`, `đơn vị ${DOTS}`].map(x => `- Ông/Bà ${DOTS} chức vụ ……………… Đại diện ${x}`), `I- Thanh quyết toán số hàng đại lý ${TRIP} như sau:`],
    tables: [empty('Hàng đại lý', [col('A', 'Số TT', NO), col('B', 'Tên, quy cách, phẩm chất sản phẩm (hàng hóa)', NAME), col('C', 'Đơn vị tính', UNIT), n('1', 'Số lượng tồn đầu kỳ'), n('2', 'Số lượng nhận trong kỳ'), n('3 = 1+2', 'Tổng số'), num('4', 'Số hàng đã bán trong kỳ', 'Số lượng'), num('5', 'Số hàng đã bán trong kỳ', 'Đơn giá'),
      num('6', 'Số hàng đã bán trong kỳ', 'Thành tiền'), n('7 = 3-4', 'Số lượng tồn cuối kỳ')], 4, [null, 'Cộng', 'x', 'x', 'x', 'x', 'x', 'x', null, 'x'])],
    after: [`II- Số tiền còn nợ của các kỳ trước: ${DOTS}`, `III- Số tiền phải thanh toán đến kỳ này (III = II + Cột 6): ${DOTS}`, `IV- Số tiền được nhận lại: ${DOTS}`, `+ Hoa hồng: ${DOTS}`, `+ Thuế nộp hộ: ${DOTS}`, `+ Chi phí (nếu có): ${DOTS}`, `+ ${DOTS}`, 'V- Số tiền thanh toán kỳ này:', `+ Tiền mặt: ${DOTS}`, `+ Séc: ${DOTS}`,
      `VI- Số tiền nợ lại (VI = III - IV - V): ${DOTS}`, `* Ghi chú: ${DOTS}`],
    signers: [s('Giám đốc đơn vị gửi hàng đại lý (ký gửi)', STAMP), s('Kế toán trưởng đơn vị gửi hàng đại lý (ký gửi)'), s('Người lập bảng thanh toán'), s('Kế toán trưởng đơn vị nhận bán hàng đại lý'), s('Giám đốc đơn vị nhận bán hàng đại lý', STAMP)] }),
  '02-BH': only('02-BH', 'THẺ QUẦY HÀNG', { date: `Ngày lập thẻ: ${DOTS} Tờ số: ${BLANK}`, refs: [], lines: [`- Tên hàng: ${HAND} Quy cách: ${DOTS}`, `- Đơn vị tính: ${HAND} Đơn giá: ${DOTS}`], signers: [s('Người lập', 'Ký, họ và tên')],
    tables: [empty('Quầy hàng', [col('A', 'Ngày tháng'), col('B', 'Tên người bán hàng'), n('1', 'Số lượng tồn đầu ngày (ca)'), n('2', 'Số lượng nhập từ kho trong ngày (ca)'), n('3', 'Số lượng nhập khác trong ngày (ca)'), n('4 = 1+2+3', 'Cộng tồn đầu ngày (ca) và nhập trong ngày (ca)'),
      num('5', 'Xuất bán', 'Lượng'), num('6', 'Xuất bán', 'Tiền'), num('7', 'Xuất khác', 'Lượng'), num('8', 'Xuất khác', 'Tiền'), n('9 = 4-5-7', 'Số lượng tồn cuối ngày (ca)')], 14, ['Cộng'])] }),
  '07-TT': only('07-TT', 'BẢNG KÊ VÀNG TIỀN TỆ', { date: `(Đính kèm phiếu ${DOTS} ngày …… tháng …… năm ………)`, refs: BOOK, lines: [], signDate: true, signers: [s('Kế toán trưởng'), s('Người nộp (nhận)'), s('Thủ quỹ'), s('Người kiểm nghiệm')],
    tables: [empty('Vàng tiền tệ', [col('A', 'STT', NO), col('B', 'Tên, loại, qui cách phẩm chất', NAME), col('C', 'Đơn vị tính', UNIT), n('1', 'Số lượng'), n('2', 'Đơn giá'), n('3', 'Thành tiền'), col('D', 'Ghi chú')], 8, [null, 'Cộng', 'x', 'x', 'x', null, 'x'])] }),
  '08b-TT': only('08b-TT', 'BẢNG KIỂM KÊ QUỸ', { date: '(Dùng cho ngoại tệ, vàng tiền tệ)', signers: [s('Thủ quỹ'), s('Kế toán trưởng'), s('Người chịu trách nhiệm kiểm kê quỹ')],
    lines: [`Hôm nay, vào …… giờ …… ${HAND_DATE.toLowerCase()}`, 'Chúng tôi gồm:', ...['kế toán', 'thủ quỹ', DOTS].map(x => `- Ông/Bà ${DOTS} đại diện ${x}`), 'Cùng tiến hành kiểm kê quỹ ngoại tệ, vàng bạc... kết quả như sau:'], after: [`- Lý do: + Thừa: ${DOTS}`, `+ Thiếu: ${DOTS}`, `- Kết luận sau khi kiểm kê quỹ: ${DOTS}`],
    tables: [empty('Kiểm kê quỹ', [col('A', 'STT', NO), col('B', 'Diễn giải', NAME), col('C', 'Đơn vị tính', UNIT), n('1', 'Số lượng'), n('2', 'Đơn giá'), num('3', 'Tính ra VNĐ', 'Tỷ giá'), num('4', 'Tính ra VNĐ', 'VNĐ'), col('D', 'Ghi chú')],
      [['I', 'Số dư theo sổ quỹ', 'x', 'x'], ['II', 'Số kiểm kê thực tế (*)', 'x', 'x'], ['1', '- Loại'], ['2', '- Loại'], ['3', '- …'], ['III', 'Chênh lệch (III = I - II)', 'x', 'x']])] }),
  '04-TSCĐ': only('04-TSCĐ', 'BIÊN BẢN ĐÁNH GIÁ LẠI TSCĐ', { refs: [kv('Số', BLANK), ...accounts([], [])], lines: [`- ${DECISION} về việc đánh giá lại TSCĐ`, ...board('Chủ tịch Hội đồng', 'Ủy viên', 'Ủy viên'), 'Đã thực hiện đánh giá lại giá trị các TSCĐ sau đây:'], after: [`Kết luận: ${DOTS}`, DOTS], signDate: true,
    signers: [s('Ủy viên/người lập'), s('Kế toán trưởng'), s('Chủ tịch Hội đồng')], tables: [empty('Đánh giá lại', [col('A', 'STT', NO), col('B', 'Tên, ký mã hiệu, qui cách (cấp hạng) TSCĐ', { width: 32 }), col('C', 'Số hiệu TSCĐ'), col('D', 'Số thẻ TSCĐ'),
      ...REVALUE.flatMap((x, i) => ['Nguyên giá', 'Hao mòn', 'Giá trị còn lại'].map((l, k) => num(`${i * 3 + k + 1}`, x, l)))], 5, [null, 'Cộng', 'x', 'x'])] }),
}

/** Đủ 33 mẫu của Phụ lục I, theo thứ tự của văn bản. */
export const BLANK_FORMS: Record<string, Blank> = {
  '01-LĐTL': d => emptied(payrollForm({ sheet: { sourceId: '', sourceVersion: '', periodFrom: DAY, periodTo: DAY, postingDate: DAY, voucherNumber: '', voucherStatus: 'Posted' }, lines: [] }, d), { rows: 6, date: MONTH, signDate: true, columns: payrollColumns }),
  '02-LĐTL': ONLY_BLANK['02-LĐTL'], '03-LĐTL': ONLY_BLANK['03-LĐTL'], '04-LĐTL': ONLY_BLANK['04-LĐTL'], '05-LĐTL': ONLY_BLANK['05-LĐTL'], '06-LĐTL': ONLY_BLANK['06-LĐTL'],
  '07-LĐTL': d => emptied(contributionForm(wages, d), { rows: 6, date: MONTH }),
  '08-LĐTL': d => emptied(payrollAllocationForm(wages, d), { rows: expenseRows(EXPENSES), date: MONTH }),
  '01-VT': d => emptied(stockForm(stock('Receipt'), { ...d, valuesHidden: false }), { rows: 8, signDate: true }),
  '02-VT': d => emptied(stockForm(stock('Issue'), { ...d, valuesHidden: false }), { rows: 8, signDate: true }),
  '03-VT': () => emptied(inspectionForm({ number: '', inspectionDate: DAY, inspector: '', conclusion: null, stockNumber: '', partnerName: '', lines: [] }), { rows: 6 }),
  '04-VT': ONLY_BLANK['04-VT'],
  '05-VT': d => emptied(stockCountForm({ warehouse: '', date: DAY, rows: [] }, d), { rows: 5, date: `Thời điểm kiểm kê: …… giờ ${HAND_DATE.toLowerCase()}`, signDate: true }),
  '06-VT': ONLY_BLANK['06-VT'],
  '07-VT': d => emptied(materialForm({ from: DAY, to: DAY, pending: 0, rows: [], columns: ['152', '153', '242'].map(code => ({ key: code, code, prepaid: code === '242' })) }, d), { rows: expenseRows([['621', 'Chi phí nguyên liệu, vật liệu trực tiếp'], ...EXPENSES.slice(1, 6)]), date: MONTH }),
  '01-BH': ONLY_BLANK['01-BH'], '02-BH': ONLY_BLANK['02-BH'],
  '01-TT': d => emptied(voucherForm(voucher('CR'), paid(d, true)), { signDate: true }),
  '02-TT': d => emptied(voucherForm(voucher('CP'), paid(d, false)), { signDate: true }),
  '03-TT': d => emptied(advanceRequestForm(advance, d), {}),
  '04-TT': d => emptied(advanceSettleForm(advance, d), { rows: ADVANCE_ROWS }),
  '05-TT': d => emptied(paymentRequestForm({ number: '', requestedDate: DAY, amount: '0', description: '', beneficiaryName: null }, null, d), {}),
  '06-TT': d => emptied(receiptForm(voucher('CR'), paid(d, true)), {}),
  '07-TT': ONLY_BLANK['07-TT'],
  '08a-TT': d => emptied(cashCountForm({ row: { number: '', cashAccountCode: '', countDate: DAY, status: '', countedTotal: '0', bookBalance: null, difference: null, note: null }, participants: null, lines: [] }, d), { rows: cashRows(5, ['x']), date: '(Dùng cho VNĐ)' }),
  '08b-TT': ONLY_BLANK['08b-TT'],
  '09-TT': d => emptied(expenseListForm(voucher('CP'), paid(d, false)), { rows: 10 }),
  '01-TSCĐ': d => emptied(handoverForm({ start: DAY, giver: null, receiver: '', note: null, originalCost: null, card }, d), { rows: 3 }),
  '02-TSCĐ': d => emptied(disposalForm(card, d), {}),
  '03-TSCĐ': d => emptied(repairForm({ number: '', description: '', solutionPlan: null, vendor: null, assignedTech: null, estimatedTotal: '0', actualTotal: '0', startTime: null, endTime: null, note: null }, card, d), { rows: 4 }),
  '04-TSCĐ': ONLY_BLANK['04-TSCĐ'],
  '05-TSCĐ': d => emptied(assetCountForm({ number: '', countDate: DAY, note: null, status: 'Completed', lines: [] }, d), { rows: 6, date: `Thời điểm kiểm kê: …… giờ ${HAND_DATE.toLowerCase()}`, signDate: true }),
  '06-TSCĐ': d => emptied(depreciationForm({ from: DAY, to: DAY, hasRun: true, columns: PLACES, previous: none, increase: none, decrease: none, current: none }, d), { rows: DEPRECIATION_ROWS.map((r, i) => [`${i + 1}`, r]), date: MONTH }),
}
/** Loại mẫu in của máy chủ: phiếu thu, chi dùng loại cash, phiếu kho dùng loại stock, các mẫu còn lại theo số hiệu. */
export const templateKind = (no: string) => (no === '01-TT' || no === '02-TT' ? 'cash' : no === '01-VT' || no === '02-VT' ? 'stock' : no)
/** Các mẫu in trống được của một dòng ở Danh mục bản in. */
export const blanksOf = (kind: string) => Object.keys(BLANK_FORMS).filter(no => templateKind(no) === kind)
