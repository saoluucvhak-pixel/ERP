import type { Cell, Column } from './cells.ts'
import { totalOf, type Row } from './formcalc.ts'
import { amountInWords, formatDate, formatMoney, formatMonth } from './money.ts'
import { functionalUnit, longDate, type PrintData } from './printdata.ts'
import { accounts, BLANK, board, CODE, col, DECISION, DOTS, HAND_DATE, kv, NAME, NO, num, s, STAMP, UNIT, type FormLine, type VoucherForm } from './voucherform.ts'

/**
 * Mười hai mẫu Phụ lục I lấy số từ chứng từ ghi nhận số liệu (`FormRecord`). Mẫu trống (`blankforms.ts`) dựng từ chính các hàm này,
 * nên dòng nào khi in trống khác "nhãn: ……" thì khai `blank` ngay ở dòng đó. Ô không nhập thì để trống hoặc để chấm.
 */
export interface RecordRow { id: string; form: string; number: string; recordDate: string; periodFrom: string | null; periodTo: string | null; department: string | null; partnerName: string | null; total: string | null
  status: 'Draft' | 'Confirmed' | 'Voided'; voidReason: string | null; payrollSheetId: string | null; rowVersion: number
  /** Chứng từ kế toán còn hiệu lực lập từ bản ghi này. */ booking?: { voucherId: string; number: string; status: string } | null }
export interface RecordView { row: RecordRow; partnerId: string | null; values: Row; lines: Row[]; refs: Record<string, { code: string; name: string; unit: string | null }>
  voucher: { id: string; number: string; date: string; type: string; debitAccounts: string[]; creditAccounts: string[] } | null; createdBy: string; confirmedBy: string | null }

export const RECORD_STATUS = { Draft: 'Nháp', Confirmed: 'Đã chốt', Voided: 'Đã hủy' } as const
type Build = (r: RecordView, d: PrintData) => VoucherForm

const RANK = 'Ngạch bậc lương hoặc cấp bậc chức vụ', HAND = `${DOTS}${DOTS}`, TRIP = 'từ ngày …… / …… / ……… đến ngày …… / …… / ………'
const n = (letter: string, header: string): Column => col(letter, header, { numeric: true })
/** Nhãn và nội dung; `text` là chữ in ở mẫu trống, không ghi thì là "nhãn: ……". */
const say = (label: string, value: string | null | undefined, ...text: string[]): FormLine => ({ ...(kv(label, value) as Exclude<FormLine, string>), ...(text.length ? { blank: text } : {}) })
/** Dòng chỉ in khi có số liệu, mẫu gốc không có. */
const extra = (label: string, value: string | null | undefined): FormLine[] => (value ? [{ label, value, blank: [] }] : [])
/** Nội dung nhiều dòng: dòng đầu đi cùng nhãn. */
const paragraphs = (label: string, value: string | null | undefined, ...text: string[]): FormLine[] => { const [first, ...rest] = (value ?? '').split(/\r?\n/).map(x => x.trim()).filter(Boolean); return [say(label, first, ...text), ...rest] }
const money = (label: string, value: string | null | undefined, unit: string, ...text: string[]): FormLine => (value ? { label, value: `${formatMoney(value)} ${unit}`, amount: value, blank: text.length ? text : undefined } : say(label, null, ...text))
/** "1.000 đồng (viết bằng chữ: Một nghìn đồng)" */
const spelt = (value: string, unit: string) => `${formatMoney(value)} ${unit} (viết bằng chữ: ${amountInWords(value, unit)})`
const words = (total: string | null, unit: string) => say('Tổng số tiền (viết bằng chữ)', total && amountInWords(total, unit))
const spoken = (lines: Row[], keys: string[]): Cell[] => keys.map(k => totalOf(lines, k))
/** Cột có dòng để trống vì chưa có số thì không cộng, để tổng không thiếu mà không ai biết. */
const allOf = (lines: Row[], key: string): Cell => (lines.length && lines.every(l => l[key]) ? totalOf(lines, key) : null)

/** "Tháng 12/2026", "Quý 4 năm 2026" khi kỳ đúng trọn tháng, quý; kỳ khác thì ghi từ ngày, đến ngày. */
export function periodText(from: string | null, to: string | null): string {
  if (!from || !to) return ''
  const [y, m] = from.split('-').map(Number), end = (month: number) => new Date(Date.UTC(y, month, 0)).toISOString().slice(0, 10)
  if (from.endsWith('-01') && to === end(m)) return `Tháng ${formatMonth(from)}`
  if (from.endsWith('-01') && m % 3 === 1 && to === end(m + 2)) return `Quý ${(m + 2) / 3} năm ${y}`
  return `Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`
}
const between = (r: RecordView) => (r.row.periodFrom && r.row.periodTo ? `từ ngày ${formatDate(r.row.periodFrom)} đến ngày ${formatDate(r.row.periodTo)}` : TRIP)
const head = (r: RecordView): Pick<VoucherForm, 'stamp' | 'refs' | 'department' | 'after' | 'date'> =>
  ({ stamp: r.row.status === 'Confirmed' ? undefined : r.row.status === 'Draft' ? 'BẢN NHÁP, CHƯA CHỐT' : 'ĐÃ HỦY', refs: [kv('Số', r.row.number, true)], department: r.row.department, after: [], date: r.row.recordDate && longDate(r.row.recordDate) })
const book = (r: RecordView): FormLine[] => [kv('Quyển số', BLANK), kv('Số', r.row.number, true)]
const posted = (r: RecordView) => accounts(r.voucher?.debitAccounts ?? [], r.voucher?.creditAccounts ?? [])
const nameOf = (r: RecordView, id: string | null | undefined) => { const x = id ? r.refs[id] : undefined; return x ? `${x.name} (${x.code})` : null }
/** "Nguyễn A. Chức vụ: Tổ trưởng" */
const who = (v: Row, key: string) => (v[`${key}Name`] ? `${v[`${key}Name`]}${v[`${key}Title`] ? `. Chức vụ: ${v[`${key}Title`]}` : ''}` : null)
/** Hai chữ số phần trăm sau tên cột hệ số: "Làm thêm ngày làm việc". */
const OVERTIME = [['weekday', 'Làm thêm ngày làm việc'], ['weekend', 'Làm thêm ngày thứ bảy, chủ nhật'], ['holiday', 'Làm thêm ngày lễ, ngày tết'], ['night', 'Làm thêm buổi đêm']]
const REVALUE = [['book', 'Giá trị đang ghi sổ'], ['new', 'Giá trị còn lại theo đánh giá lại'], ['diff', 'Chênh lệch']]

const bonus: Build = (r, d) => ({ ...head(r), no: '02-LĐTL', title: 'BẢNG THANH TOÁN TIỀN THƯỞNG', date: periodText(r.row.periodFrom, r.row.periodTo), unit: functionalUnit(d), lines: [], after: [words(totalOf(r.lines, 'amount'), functionalUnit(d))], signDate: true,
  signers: [s('Người lập bảng'), s('Kế toán trưởng'), s('Giám đốc')],
  tables: [{ name: 'Tiền thưởng', columns: [col('A', 'STT', NO), col('B', 'Họ và tên', { width: 30 }), col('C', RANK), col('1', 'Mức thưởng: xếp loại thưởng', { group: 'Mức thưởng', label: 'Xếp loại thưởng' }), num('2', 'Mức thưởng', 'Số tiền'), col('D', 'Mức thưởng: ký nhận', { group: 'Mức thưởng', label: 'Ký nhận' }), col('E', 'Ghi chú')],
    rows: r.lines.map((l, i) => [`${i + 1}`, nameOf(r, l.employee), l.grade, l.rating, l.amount, null, l.note]), totals: [[null, 'Cộng', 'x', null, totalOf(r.lines, 'amount'), 'x', 'x']] }] })

const overtime: Build = (r, d) => {
  const hours = OVERTIME.flatMap(([k]) => [`${k}Hours`, `${k}Amount`]), keys = ['coefficient', 'allowanceCoef', 'totalCoef', 'monthlyWage', 'dailyWage', 'hourlyWage', ...hours, 'total', 'timeOffHours', 'timeOffAmount', 'net']
  const rate = (k: string) => (r.values[`${k}Rate`] ? ` (${formatMoney(r.values[`${k}Rate`])}%)` : '')
  return { ...head(r), no: '03-LĐTL', title: 'BẢNG THANH TOÁN TIỀN LÀM THÊM GIỜ', date: periodText(r.row.periodFrom, r.row.periodTo), unit: functionalUnit(d), lines: [], after: [words(totalOf(r.lines, 'net'), functionalUnit(d))], signDate: true,
    signers: [s('Người lập bảng'), s('Kế toán trưởng'), s('Người duyệt')],
    tables: [{ name: 'Làm thêm giờ', columns: [col('A', 'STT', NO), col('B', 'Họ và tên', { width: 30 }), col('C', RANK), n('1', 'Hệ số lương'), n('2', 'Hệ số phụ cấp chức vụ'), n('3', 'Cộng hệ số'), n('4', 'Tiền lương tháng'), num('5', 'Mức lương', 'Ngày'), num('6', 'Mức lương', 'Giờ'),
      ...OVERTIME.flatMap(([k, x], i) => [num(`${7 + i * 2}`, x + rate(k), 'Số giờ'), num(`${8 + i * 2}`, x + rate(k), 'Thành tiền')]), n('15', 'Tổng cộng tiền'), num('16', 'Số ngày nghỉ bù' + rate('timeOff'), 'Số giờ'), num('17', 'Số ngày nghỉ bù' + rate('timeOff'), 'Thành tiền'), n('18', 'Số tiền thực được thanh toán'), col('D', 'Người nhận tiền ký tên')],
      rows: r.lines.map((l, i) => [`${i + 1}`, nameOf(r, l.employee), l.grade, ...keys.map(k => l[k]), null]),
      totals: [[null, 'Cộng', null, ...keys.map(k => (k.endsWith('Amount') || k === 'total' || k === 'net' ? totalOf(r.lines, k) : 'x')), 'x']] }] }
}

const hired: Build = (r, d) => {
  const v = r.values, own = functionalUnit(d), total = totalOf(r.lines, 'amount')
  return { ...head(r), no: '04-LĐTL', title: 'BẢNG THANH TOÁN TIỀN THUÊ NGOÀI', date: '(Dùng cho thuê nhân công, thuê khoán việc)', unit: own, signDate: true, signers: [s('Người đề nghị thanh toán'), s('Kế toán trưởng'), s('Người duyệt')],
    lines: [say('Họ và tên người thuê', v.hirer), say('Bộ phận (hoặc địa chỉ)', r.row.department), say('Đã thuê những công việc sau để', `${v.purpose || HAND} tại địa điểm ${v.place || HAND} ${between(r)}`, `Đã thuê những công việc sau để ${HAND} tại địa điểm ${HAND} ${TRIP}`), ...extra('Ngày lập', formatDate(r.row.recordDate))],
    after: [money(`Đề nghị ${DOTS} cho thanh toán số tiền`, total, own), say('Số tiền (viết bằng chữ)', total && amountInWords(total, own)), say('Kèm theo', `${v.attachments || BLANK} chứng từ kế toán khác`, `(Kèm theo ${BLANK} chứng từ kế toán khác)`)],
    tables: [{ name: 'Thuê ngoài', columns: [col('A', 'STT', NO), col('B', 'Họ và tên người được thuê'), col('C', 'CCCD/MST TNCN của người được thuê'), col('D', 'Nội dung hoặc tên công việc thuê'), n('1', 'Số công hoặc khối lượng công việc đã làm'), n('2', 'Đơn giá thanh toán'), n('3', 'Thành tiền'), n('4', 'Tiền thuế khấu trừ'),
      n('5 = 3 - 4', 'Số tiền còn lại được nhận'), col('E', 'Ký nhận')],
      rows: r.lines.map((l, i) => [`${i + 1}`, l.name, l.idNo, l.work, l.quantity, l.price, l.amount, l.tax, l.net, null]), totals: [[null, 'Cộng', 'x', 'x', 'x', 'x', ...spoken(r.lines, ['amount', 'tax', 'net']), 'x']] }] }
}

const contract: Build = (r, d) => {
  const v = r.values, own = functionalUnit(d)
  const party = (key: string, x: string): FormLine[] => [say('Họ và tên', who(v, key), `Họ và tên: ${DOTS} Chức vụ: ${DOTS}`), say(`Đại diện bên ${x} khoán`, v[`${key}Of`], `Đại diện ${DOTS} bên ${x} khoán ${DOTS}`)]
  const part = (title: string, text: string | null | undefined): FormLine[] => { const ls = (text ?? '').split(/\r?\n/).map(x => x.trim()).filter(Boolean); return [title, ...(ls.length ? ls.map(x => (/^[-+•]/.test(x) ? x : `- ${x}`)) : [`- ${DOTS}`, `- ${DOTS}`])] }
  return { ...head(r), no: '05-LĐTL', title: 'HỢP ĐỒNG GIAO KHOÁN', tables: [], signers: [s('Đại diện bên nhận khoán'), s('Đại diện bên giao khoán')],
    lines: [...party('giver', 'giao'), ...party('taker', 'nhận'), 'CÙNG KÝ KẾT HỢP ĐỒNG GIAO KHOÁN NHƯ SAU:', 'I- Điều khoản chung:', ...paragraphs('- Phương thức giao khoán', v.method), ...paragraphs('- Điều kiện thực hiện hợp đồng', v.conditions), ...paragraphs('- Thời gian thực hiện hợp đồng', v.duration), ...paragraphs('- Các điều kiện khác', v.others),
      'II- Điều khoản cụ thể:', ...part('1. Nội dung công việc khoán:', v.work), ...extra('- Số tiền khoán', v.value && spelt(v.value, own)), ...part('2. Trách nhiệm, quyền lợi và nghĩa vụ của người nhận khoán:', v.takerDuties), ...part('3. Trách nhiệm, quyền lợi và nghĩa vụ của bên giao khoán:', v.giverDuties)] }
}

const settlement: Build = (r, d) => {
  const v = r.values, own = functionalUnit(d), over = !!v.remaining?.startsWith('-'), [from, to] = over ? ['nhận', 'giao'] : ['giao', 'nhận']
  const party = (key: string, x: string) => say(`Bên ${x} khoán`, v[`${key}Name`] && `${who(v, key)}${v[`${key}Of`] ? `. Đại diện: ${v[`${key}Of`]}` : ''}`, `Họ và tên: ${DOTS} Chức vụ: ……………… Đại diện: ……………… Bên ${x} khoán: ${DOTS}`)
  const fine = (x: string, value: string | null | undefined, ...text: string[]): FormLine[] => (value ? [{ label: `Số tiền bị phạt do bên ${x} khoán vi phạm hợp đồng`, value: spelt(value, own), amount: value }] : text.length ? [say('Số tiền bị phạt do vi phạm hợp đồng', null, ...text)] : [])
  return { ...head(r), no: '06-LĐTL', title: 'BIÊN BẢN THANH LÝ (NGHIỆM THU) HỢP ĐỒNG GIAO KHOÁN', tables: [], signers: [s('Đại diện bên nhận khoán'), s('Đại diện bên giao khoán', STAMP)],
    lines: [party('giver', 'giao'), party('taker', 'nhận'), say('Cùng thanh lý Hợp đồng số', `${v.contractNo} ngày ${formatDate(v.contractDate)}`, `Cùng thanh lý Hợp đồng số ${DOTS} ngày …… tháng …… năm ………`), ...paragraphs('Nội dung công việc (ghi trong hợp đồng) đã được thực hiện', v.done), say('Giá trị hợp đồng đã thực hiện', v.value && spelt(v.value, own)),
      say('Bên giao khoán đã thanh toán cho bên nhận khoán số tiền là', v.paid && spelt(v.paid, own), `Bên …………… đã thanh toán cho bên …………… số tiền là ${DOTS} đồng (viết bằng chữ): ${DOTS}`),
      ...fine('nhận', v.takerFine), ...fine('giao', v.giverFine, ...(v.takerFine ? [] : [`Số tiền bị phạt do bên …………… vi phạm hợp đồng: ${DOTS} đồng (viết bằng chữ): ${DOTS}`])),
      say(`Số tiền bên ${from} khoán còn phải thanh toán cho bên ${to} khoán là`, v.remaining && spelt(v.remaining.replace('-', ''), own), `Số tiền bên …………… còn phải thanh toán cho bên …………… là ${DOTS} đồng (viết bằng chữ): ${DOTS}`), ...paragraphs('Kết luận', v.conclusion)] }
}

const leftover: Build = r => ({ ...head(r), no: '04-VT', title: 'BẢNG KÊ CHI TIẾT VẬT TƯ CÒN LẠI CUỐI KỲ', lines: [say('Bộ phận sử dụng', r.row.department)], signers: [s('Phụ trách bộ phận sử dụng')],
  tables: [{ name: 'Vật tư còn lại', columns: [col('A', 'Số TT', NO), col('B', 'Tên, nhãn hiệu, quy cách, phẩm chất vật tư', NAME), col('C', 'Mã số', CODE), col('D', 'Đơn vị tính', UNIT), num('1', 'Số lượng', 'Tổng'), num('2', 'Số lượng', 'Để lại sử dụng'), num('3', 'Số lượng', 'Nhập lại kho')],
    rows: r.lines.map((l, i) => { const x = l.item ? r.refs[l.item] : undefined; return [`${i + 1}`, [x?.name, l.spec].filter(Boolean).join(', '), x?.code, x?.unit, l.total, l.keep, l.back] }) }] })

const purchases: Build = (r, d) => ({ ...head(r), no: '06-VT', title: 'BẢNG KÊ MUA HÀNG', refs: [...book(r), ...posted(r)], unit: functionalUnit(d), lines: [say('- Họ và tên người mua', r.values.buyer), say('- Bộ phận (phòng, ban)', r.row.department)],
  after: [words(totalOf(r.lines, 'amount'), functionalUnit(d)), say('* Ghi chú', r.values.note)], signers: [s('Người mua'), s('Kế toán trưởng'), s('Người duyệt mua')],
  tables: [{ name: 'Mua hàng', columns: [col('A', 'STT', NO), col('B', 'Tên, quy cách, phẩm chất hàng hóa (vật tư, công cụ...)', NAME), col('C', 'Địa chỉ mua hàng'), col('D', 'Đơn vị tính', UNIT), n('1', 'Số lượng'), n('2', 'Đơn giá'), n('3', 'Thành tiền')],
    rows: r.lines.map((l, i) => [`${i + 1}`, l.name, l.address, l.unit, l.quantity, l.price, l.amount]), totals: [[null, 'Cộng', 'x', 'x', 'x', 'x', totalOf(r.lines, 'amount')]] }] })

const agency: Build = (r, d) => {
  const v = r.values, own = functionalUnit(d), mine = d.facts.company.name, other = r.row.partnerName, sides = v.side === 'agent' ? { owner: other, agent: mine } : { owner: mine, agent: other }
  const person = (key: string, unit: string | null, tail: string, ...text: string[]): FormLine[] => (key.endsWith('1') || v[`${key}Name`] ? [say('- Ông/Bà', `${who(v, key) ?? DOTS}. Đại diện: ${v[`${key}Of`] || unit || DOTS}, bên ${tail}`, ...text)] : [])
  const role = (tail: string) => `- Ông/Bà ${DOTS} chức vụ ……………… Đại diện ${tail}`, sum = (label: string, value: string | null | undefined) => money(label, value, own)
  return { ...head(r), no: '01-BH', title: 'BẢNG THANH TOÁN HÀNG ĐẠI LÝ, KÝ GỬI', refs: [...book(r), ...posted(r)], unit: own,
    lines: [say('Căn cứ Hợp đồng số', `${v.contractNo || BLANK} ngày ${v.contractDate ? formatDate(v.contractDate) : BLANK} về việc bán hàng đại lý (ký gửi)`, `Căn cứ Hợp đồng số ${BLANK} ngày …… tháng …… năm ……… về việc bán hàng đại lý (ký gửi),`), 'Chúng tôi gồm:',
      ...person('owner1', sides.owner, 'có hàng đại lý (ký gửi)', role(`${DOTS} có hàng đại lý (ký gửi)`), role(DOTS)), ...person('owner2', sides.owner, 'có hàng đại lý (ký gửi)'),
      ...person('agent1', sides.agent, 'nhận bán hàng đại lý (ký gửi)', role(`${DOTS} nhận bán hàng đại lý (ký gửi)`), role(`đơn vị ${DOTS}`)), ...person('agent2', sides.agent, 'nhận bán hàng đại lý (ký gửi)'),
      say('I- Thanh quyết toán số hàng đại lý', `${between(r)} như sau`, `I- Thanh quyết toán số hàng đại lý ${TRIP} như sau:`)],
    tables: [{ name: 'Hàng đại lý', columns: [col('A', 'Số TT', NO), col('B', 'Tên, quy cách, phẩm chất sản phẩm (hàng hóa)', NAME), col('C', 'Đơn vị tính', UNIT), n('1', 'Số lượng tồn đầu kỳ'), n('2', 'Số lượng nhận trong kỳ'), n('3 = 1+2', 'Tổng số'), num('4', 'Số hàng đã bán trong kỳ', 'Số lượng'), num('5', 'Số hàng đã bán trong kỳ', 'Đơn giá'),
      num('6', 'Số hàng đã bán trong kỳ', 'Thành tiền'), n('7 = 3-4', 'Số lượng tồn cuối kỳ')],
      rows: r.lines.map((l, i) => [`${i + 1}`, l.name, l.unit, l.opening, l.received, l.total, l.sold, l.price, l.amount, l.closing]), totals: [[null, 'Cộng', 'x', 'x', 'x', 'x', 'x', 'x', totalOf(r.lines, 'amount'), 'x']] }],
    after: [sum('II- Số tiền còn nợ của các kỳ trước', v.prior), sum('III- Số tiền phải thanh toán đến kỳ này (III = II + Cột 6)', v.due), sum('IV- Số tiền được nhận lại', v.back),
      say('+ Hoa hồng', v.commission && `${formatMoney(v.commission)} ${own}${v.commissionRate ? ` (${formatMoney(v.commissionRate)}%)` : ''}`), sum('+ Thuế nộp hộ', v.taxPaid), sum('+ Chi phí (nếu có)', v.costs), money(`+ ${v.otherBackName || 'Khoản khác'}`, v.otherBack, own, `+ ${DOTS}`),
      money('V- Số tiền thanh toán kỳ này', v.paid, own, 'V- Số tiền thanh toán kỳ này:'), sum('+ Tiền mặt', v.cash), sum('+ Séc', v.cheque), ...extra('+ Chuyển khoản', v.transfer && `${formatMoney(v.transfer)} ${own}`), sum('VI- Số tiền nợ lại (VI = III - IV - V)', v.remaining), ...paragraphs('* Ghi chú', v.note)],
    signers: [s('Giám đốc đơn vị gửi hàng đại lý (ký gửi)', STAMP), s('Kế toán trưởng đơn vị gửi hàng đại lý (ký gửi)'), s('Người lập bảng thanh toán'), s('Kế toán trưởng đơn vị nhận bán hàng đại lý'), s('Giám đốc đơn vị nhận bán hàng đại lý', STAMP)] }
}

const counter: Build = (r, d) => {
  const v = r.values
  return { ...head(r), no: '02-BH', title: 'THẺ QUẦY HÀNG', date: `Ngày lập thẻ: ${formatDate(r.row.recordDate)} Tờ số: ${v.sheetNo || BLANK}`, refs: [{ label: 'Số', value: r.row.number, strong: true, blank: [] }], unit: functionalUnit(d), signers: [s('Người lập', 'Ký, họ và tên')],
    lines: [say('- Tên hàng', `${v.name}. Quy cách: ${v.spec || DOTS}`, `- Tên hàng: ${HAND} Quy cách: ${DOTS}`), say('- Đơn vị tính', `${v.unit || DOTS}. Đơn giá: ${v.price ? formatMoney(v.price) : DOTS}`, `- Đơn vị tính: ${HAND} Đơn giá: ${DOTS}`), ...extra('- Quầy hàng', v.counter)],
    tables: [{ name: 'Quầy hàng', columns: [col('A', 'Ngày tháng'), col('B', 'Tên người bán hàng'), n('1', 'Số lượng tồn đầu ngày (ca)'), n('2', 'Số lượng nhập từ kho trong ngày (ca)'), n('3', 'Số lượng nhập khác trong ngày (ca)'), n('4 = 1+2+3', 'Cộng tồn đầu ngày (ca) và nhập trong ngày (ca)'),
      num('5', 'Xuất bán', 'Lượng'), num('6', 'Xuất bán', 'Tiền'), num('7', 'Xuất khác', 'Lượng'), num('8', 'Xuất khác', 'Tiền'), n('9 = 4-5-7', 'Số lượng tồn cuối ngày (ca)')],
      rows: r.lines.map(l => [formatDate(l.date), l.seller, l.opening, l.fromStock, l.fromOther, l.total, l.sold, l.soldAmount, l.used, l.usedAmount, l.closing]),
      totals: [['Cộng', null, null, ...spoken(r.lines, ['fromStock', 'fromOther']), null, ...spoken(r.lines, ['sold', 'soldAmount', 'used', 'usedAmount']), null]] }] }
}

const gold: Build = (r, d) => ({ ...head(r), no: '07-TT', title: 'BẢNG KÊ VÀNG TIỀN TỆ', date: r.voucher ? `(Đính kèm phiếu ${r.voucher.number} ngày ${formatDate(r.voucher.date)})` : `(Đính kèm phiếu ${DOTS} ngày …… tháng …… năm ………)`, refs: book(r), unit: functionalUnit(d), lines: [], signDate: true,
  signers: [s('Kế toán trưởng'), s('Người nộp (nhận)'), s('Thủ quỹ'), s('Người kiểm nghiệm')],
  tables: [{ name: 'Vàng tiền tệ', columns: [col('A', 'STT', NO), col('B', 'Tên, loại, qui cách phẩm chất', NAME), col('C', 'Đơn vị tính', UNIT), n('1', 'Số lượng'), n('2', 'Đơn giá'), n('3', 'Thành tiền'), col('D', 'Ghi chú')],
    rows: r.lines.map((l, i) => [`${i + 1}`, l.name, l.unit, l.quantity, l.price, l.amount, l.note]), totals: [[null, 'Cộng', 'x', 'x', 'x', totalOf(r.lines, 'amount'), 'x']] }] })

const foreignCash: Build = r => {
  const v = r.values, foreign = (q: string | null | undefined) => (v.currency && q ? ` (${formatMoney(q)} ${v.currency})` : ''), rate = v.currency ? v.rate : null
  return { ...head(r), no: '08b-TT', title: 'BẢNG KIỂM KÊ QUỸ', date: '(Dùng cho ngoại tệ, vàng tiền tệ)', signers: [s('Thủ quỹ'), s('Kế toán trưởng'), s('Người chịu trách nhiệm kiểm kê quỹ')],
    lines: [say('Hôm nay', `${v.time ? `vào ${v.time}, ` : ''}${longDate(r.row.recordDate).toLowerCase()}`, `Hôm nay, vào …… giờ …… ${HAND_DATE.toLowerCase()}`), 'Chúng tôi gồm:', say('- Đại diện kế toán', v.accountant, `- Ông/Bà ${DOTS} đại diện kế toán`), say('- Đại diện thủ quỹ', v.treasurer, `- Ông/Bà ${DOTS} đại diện thủ quỹ`),
      say(`- Đại diện ${v.otherOf || BLANK}`, v.other, `- Ông/Bà ${DOTS} đại diện ${DOTS}`), 'Cùng tiến hành kiểm kê quỹ ngoại tệ, vàng bạc... kết quả như sau:', ...extra('Tài khoản quỹ', nameOf(r, v.account)), ...extra('Loại ngoại tệ', v.currency)],
    after: [say('- Lý do: + Thừa', v.surplusReason), say('+ Thiếu', v.shortageReason), ...paragraphs('- Kết luận sau khi kiểm kê quỹ', v.conclusion)],
    tables: [{ name: 'Kiểm kê quỹ', columns: [col('A', 'STT', NO), col('B', 'Diễn giải', NAME), col('C', 'Đơn vị tính', UNIT), n('1', 'Số lượng'), n('2', 'Đơn giá'), num('3', 'Tính ra VNĐ', 'Tỷ giá'), num('4', 'Tính ra VNĐ', 'VNĐ'), col('D', 'Ghi chú')],
      rows: [['I', `Số dư theo sổ quỹ${foreign(v.bookQty)}`, 'x', 'x', null, null, v.bookAmount, null], ['II', `Số kiểm kê thực tế (*)${foreign(v.countedQty)}`, 'x', 'x', null, rate, v.countedAmount, null], ...r.lines.map((l, i) => [`${i + 1}`, `- ${l.name}`, l.unit, l.quantity, l.price, rate, l.amount, l.note]),
        ['III', `Chênh lệch (III = I - II)${foreign(v.diffQty)}`, 'x', 'x', null, null, v.diffAmount, null]] }] }
}
/** Các dòng chữ có sẵn của mẫu 08b-TT khi in trống. */
export const FOREIGN_CASH_ROWS: Cell[][] = [['I', 'Số dư theo sổ quỹ', 'x', 'x'], ['II', 'Số kiểm kê thực tế (*)', 'x', 'x'], ['1', '- Loại'], ['2', '- Loại'], ['3', '- …'], ['III', 'Chênh lệch (III = I - II)', 'x', 'x']]

const revaluation: Build = (r, d) => {
  const v = r.values, keys = REVALUE.flatMap(([k]) => [`${k}Cost`, `${k}Wear`, `${k}Left`]), [chair, first, second] = board('Chủ tịch Hội đồng', 'Ủy viên', 'Ủy viên')
  const member = (key: string, role: string, always: boolean, text: string): FormLine[] => (always || v[`${key}Name`] ? [say(`- ${role}`, v[`${key}Name`] && `${who(v, key)}${v[`${key}Of`] ? `. Đại diện: ${v[`${key}Of`]}` : ''}`, text)] : [])
  return { ...head(r), no: '04-TSCĐ', title: 'BIÊN BẢN ĐÁNH GIÁ LẠI TSCĐ', refs: [kv('Số', r.row.number, true), ...posted(r)], unit: functionalUnit(d), signDate: true, signers: [s('Ủy viên/người lập'), s('Kế toán trưởng'), s('Chủ tịch Hội đồng')],
    lines: [say('- Căn cứ Quyết định số', `${v.decisionNo} ngày ${formatDate(v.decisionDate)} của ${v.decisionOf || DOTS} về việc đánh giá lại TSCĐ`, `- ${DECISION} về việc đánh giá lại TSCĐ`), ...member('chair', 'Chủ tịch Hội đồng', true, chair), ...member('member1', 'Ủy viên', true, first), ...member('member2', 'Ủy viên', true, second), 'Đã thực hiện đánh giá lại giá trị các TSCĐ sau đây:'],
    after: paragraphs('Kết luận', v.conclusion, `Kết luận: ${DOTS}`, DOTS),
    tables: [{ name: 'Đánh giá lại', columns: [col('A', 'STT', NO), col('B', 'Tên, ký mã hiệu, qui cách (cấp hạng) TSCĐ', { width: 32 }), col('C', 'Số hiệu TSCĐ'), col('D', 'Số thẻ TSCĐ'), ...REVALUE.flatMap(([, x], i) => ['Nguyên giá', 'Hao mòn', 'Giá trị còn lại'].map((l, k) => num(`${i * 3 + k + 1}`, x, l)))],
      rows: r.lines.map((l, i) => { const x = l.asset ? r.refs[l.asset] : undefined; return [`${i + 1}`, [x?.name, x?.unit].filter(Boolean).join(', '), x?.code, null, ...keys.map(k => l[k])] }), totals: [[null, 'Cộng', 'x', 'x', ...keys.map(k => allOf(r.lines, k))]] }] }
}

export const RECORD_FORMS: Record<string, Build> = { '02-LĐTL': bonus, '03-LĐTL': overtime, '04-LĐTL': hired, '05-LĐTL': contract, '06-LĐTL': settlement, '04-VT': leftover, '06-VT': purchases, '01-BH': agency, '02-BH': counter, '07-TT': gold, '08b-TT': foreignCash, '04-TSCĐ': revaluation }

/** Chứng từ rỗng để dựng mẫu trống; mọi giá trị ở đây bị bỏ trước khi in. */
export const EMPTY_RECORD: RecordView = { row: { id: '', form: '', number: '', recordDate: '', periodFrom: null, periodTo: null, department: null, partnerName: null, total: null, status: 'Confirmed', voidReason: null, payrollSheetId: null, rowVersion: 0 },
  partnerId: null, values: {}, lines: [], refs: {}, voucher: null, createdBy: '', confirmedBy: null }
