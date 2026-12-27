import type { Voucher } from './api.ts'
import type { AssetCard } from './bookform.ts'
import type { Cell, Column, Section } from './cells.ts'
import { STATUS_VI, TYPE_VI } from './labels.ts'
import { addMoney, amountInWords, formatDate, formatMoney, formatMonth, subMoney } from './money.ts'
import { functionalUnit, longDate, type PrintData } from './printdata.ts'
import { moneyUnit, type PrintSigner } from './printlayout.ts'

/**
 * Mẫu chứng từ kế toán theo Phụ lục I Thông tư 99/2025/TT-BTC. Bản in và tệp Excel cùng dựng từ một `VoucherForm`, nên hai nơi luôn cùng số, cùng cột.
 * Chỉ sắp số máy chủ trả về vào đúng chỗ. Mục nào phần mềm không có số liệu thì để chấm hoặc để trống cho người ký ghi tay.
 */
export interface VoucherForm {
  /** Ký hiệu mẫu; null: không có mẫu trong Phụ lục I. */ no: string | null
  title: string; stamp?: string
  /** Dòng ngày dưới tiêu đề. */ date: string
  /** Số, quyển số, tài khoản Nợ, Có ở góc phải. */ refs: FormLine[]
  lines: FormLine[]; unit?: string; tables: Section[]; after: FormLine[]
  signers: PrintSigner[]
  /** Các dòng dưới chỗ ký. */ tail?: FormLine[]
}
/** Một dòng chữ, hoặc nhãn và nội dung (in đậm khi `strong`). `amount` là số để tệp Excel có ô số. */
export type FormLine = string | { label: string; value: string; strong?: boolean; amount?: string }

const CIRCULAR = '(Kèm theo Thông tư số 99/2025/TT-BTC ngày 27 tháng 10 năm 2025 của Bộ trưởng Bộ Tài chính)'
/** Hai dòng ở góc phải của mẫu; chứng từ của năm không theo Thông tư 99 thì không ghi ký hiệu. */
export const voucherHead = (no: string | null, regime: string | null | undefined) => (no && regime === 'TT99' ? [`Mẫu số ${no}`, CIRCULAR] : null)

/** Dòng "Bộ phận" dưới tên đơn vị, để chấm cho người lập ghi tay. Phiếu thu, chi của Phụ lục I ghi địa chỉ thay cho bộ phận; mẫu nội bộ không có dòng này. */
export const departmentLine = (no: string | null) => (no && no !== '01-TT' && no !== '02-TT' ? 'Bộ phận: …………………………' : undefined)

const SIGN = 'Ký, họ tên', STAMP = 'Ký, họ tên, đóng dấu', DOTS = '…………………………', BLANK = '………'
const s = (title: string, note = SIGN): PrintSigner => ({ title, note })
const kv = (label: string, value: string | null | undefined, strong = false): FormLine => ({ label, value: value?.trim() || DOTS, strong })
const col = (letter: string, header: string, more: Partial<Column> = {}): Column => ({ letter, header, ...more })
const num = (letter: string, group: string | string[], label: string): Column => ({ letter, header: `${[group].flat().join(', ')}: ${label.toLowerCase()}`, group, label, numeric: true })
const NO = { width: 7 }, NAME = { width: 40 }, CODE = { width: 16 }, UNIT = { width: 10 }
const list = (codes: string[]) => [...new Set(codes.filter(Boolean))].join(', ')
const accounts = (debit: string[], credit: string[]): FormLine[] => [kv('Nợ', list(debit) || BLANK), kv('Có', list(credit) || BLANK)]
const notPosted = (status: string, label: string | undefined) => (status === 'Posted' ? undefined : status === 'Reversed' ? 'ĐÃ BỊ ĐẢO' : `${(label ?? status).toUpperCase()}, CHƯA GHI SỔ`)
const codeOf = (d: PrintData) => (id: string) => d.facts.accounts[id]?.code ?? ''
const shown = (v: string) => (v === '0' ? null : v)
const sum = (values: string[]) => addMoney(values)

// ------------------------------------------------------------------ Tiền tệ

const CASH: Record<string, { no: string | null; title: string; receipt: boolean; cashier: boolean }> = {
  CR: { no: '01-TT', title: 'PHIẾU THU', receipt: true, cashier: true }, CP: { no: '02-TT', title: 'PHIẾU CHI', receipt: false, cashier: true },
  BR: { no: null, title: 'PHIẾU THU (BÁO CÓ NGÂN HÀNG)', receipt: true, cashier: false }, BP: { no: null, title: 'PHIẾU CHI (BÁO NỢ NGÂN HÀNG)', receipt: false, cashier: false },
}
type Money = NonNullable<PrintData['money']>
/** "1.000 USD" và cách đọc của nó. */
const cash = (d: PrintData, m: Money) => (m.currency && m.foreignAmount ? { text: `${formatMoney(m.foreignAmount)} ${m.currency}`, words: amountInWords(m.foreignAmount, moneyUnit(m.currency, m.currencyName)) }
  : { text: `${formatMoney(m.amount)} ${functionalUnit(d)}`, words: amountInWords(m.amount, functionalUnit(d)) })

/** Phiếu thu 01-TT, phiếu chi 02-TT, báo Có, báo Nợ, hoặc phiếu kế toán. Số tiền trên phiếu thu, chi là tiền thật vào ra, không phải tổng Nợ. */
export function voucherForm(v: Voucher, d: PrintData): VoucherForm {
  const form = CASH[v.voucherType]
  // Tiền đi ngược chiều của loại phiếu (bút toán đảo) thì in dạng phiếu kế toán, không gọi là phiếu thu hay chi.
  return form && d.money && d.money.inward === form.receipt ? cashForm(v, d, form, d.money) : journalForm(v, d)
}

function cashForm(v: Voucher, d: PrintData, form: (typeof CASH)[string], money: Money): VoucherForm {
  const code = codeOf(d), isCash = (id: string) => (v.mainAccountId ? id === v.mainAccountId : !!d.facts.accounts[id]?.cash)
  const codes = (own: boolean) => v.lines.filter(l => isCash(l.accountId) === own).map(l => code(l.accountId))
  const partnerId = v.partnerId ?? v.lines.find(l => l.partnerId)?.partnerId, p = partnerId ? d.facts.partners[partnerId] : undefined
  const who = form.receipt ? 'nộp' : 'nhận', { text, words } = cash(d, money), foreign = !!(money.currency && money.foreignAmount)
  const payer = s(`Người ${who} tiền`), maker = s('Người lập phiếu'), cashier = form.cashier ? [s('Thủ quỹ')] : []
  return { no: form.no, title: form.title, stamp: notPosted(v.status, STATUS_VI[v.status]), date: longDate(v.voucherDate),
    refs: [...(form.cashier ? [kv('Quyển số', BLANK)] : []), kv('Số', v.number, true), ...(form.receipt ? accounts(codes(true), codes(false)) : accounts(codes(false), codes(true)))],
    lines: [kv(`Họ và tên người ${who} tiền`, v.counterpartyName || p?.name, true), { label: 'Địa chỉ', value: `${v.counterpartyUnit || p?.address || DOTS}${p?.taxCode ? `. Mã số thuế: ${p.taxCode}` : ''}` },
      kv(`Lý do ${form.receipt ? 'nộp' : 'chi'}`, v.description), { label: 'Số tiền', value: text, strong: true, amount: money.foreignAmount ?? money.amount }, kv('Viết bằng chữ', words), kv('Kèm theo', `${d.attachedCount ?? BLANK} chứng từ gốc`),
      ...(v.postingDate !== v.voucherDate ? [kv('Ngày ghi sổ', formatDate(v.postingDate))] : [])],
    tables: [], after: [],
    signers: [s('Giám đốc', STAMP), s('Kế toán trưởng'), ...(form.receipt ? [payer, maker, ...cashier] : [...cashier, maker, payer])],
    tail: [...(form.cashier ? ['Đã nhận đủ số tiền (viết bằng chữ): ……………………………………………………………………'] : []),
      ...(form.cashier || foreign ? [kv('+ Tỷ giá ngoại tệ (vàng bạc, đá quý)', foreign && money.rate ? formatMoney(money.rate) : BLANK), foreign ? { label: '+ Số tiền quy đổi', value: `${formatMoney(money.amount)} ${functionalUnit(d)}`, amount: money.amount } : kv('+ Số tiền quy đổi', BLANK)] : []),
      ...(form.cashier ? ['(Liên gửi ra ngoài phải đóng dấu)'] : [])] }
}

/** Phụ lục I không có mẫu phiếu kế toán: đây là mẫu nội bộ, không ghi ký hiệu. */
function journalForm(v: Voucher, d: PrintData): VoucherForm {
  const code = codeOf(d), foreign = v.lines.some(l => l.foreignCurrency), partners = v.lines.some(l => l.partnerId), own = functionalUnit(d), gap = [...(partners ? [null] : []), ...(foreign ? [null] : [])]
  const m = d.money && (d.money.currency || d.money.amount !== v.totalDebit) ? d.money : null, c = m && cash(d, m)
  return { no: null, title: (TYPE_VI[v.voucherType] ?? 'Chứng từ kế toán').toUpperCase(), stamp: notPosted(v.status, STATUS_VI[v.status]), date: longDate(v.voucherDate), refs: [kv('Số', v.number, true), kv('Ngày ghi sổ', formatDate(v.postingDate))],
    lines: [kv('Nội dung', v.description)], unit: own,
    tables: [{ name: 'Định khoản', columns: [col('', 'STT', NO), col('', 'Diễn giải', NAME), col('', 'TK Nợ', { width: 12 }), col('', 'TK Có', { width: 12 }), ...(partners ? [col('', 'Đối tượng', { width: 30 })] : []), ...(foreign ? [col('', 'Nguyên tệ', { width: 18 })] : []), col('', 'Số tiền', { numeric: true })],
      rows: v.lines.map(l => { const p = l.partnerId ? d.facts.partners[l.partnerId] : undefined
        return [`${l.lineNo}`, l.description ?? v.description, l.side === 'D' ? code(l.accountId) : null, l.side === 'C' ? code(l.accountId) : null, ...(partners ? [p ? `${p.code} – ${p.name}` : null] : []), ...(foreign ? [l.foreignCurrency ? `${formatMoney(l.foreignAmount)} ${l.foreignCurrency}` : null] : []), l.amount] }),
      totals: [[null, 'Cộng (Nợ = Có)', null, null, ...gap, v.totalDebit]] }],
    after: [kv('Tổng số tiền bằng chữ', amountInWords(v.totalDebit, own)),
      ...(m && c ? [kv(m.inward ? 'Tiền thực thu' : 'Tiền thực chi', `${c.text} (${c.words})${m.currency && m.foreignAmount ? `, quy đổi ${formatMoney(m.amount)} ${own}${m.rate ? `, tỷ giá ${formatMoney(m.rate)}` : ''}` : ''}`)] : []), kv('Kèm theo', `${d.attachedCount ?? BLANK} chứng từ gốc`)],
    signers: [s('Người lập'), s('Kế toán trưởng'), s('Giám đốc', STAMP)] }
}

export interface AdvancePrint { row: { number: string; employeeCode: string; employeeName: string; purpose: string; amount: string; requestDate: string; dueDate: string; status: string; paymentVoucherNumber: string | null; settlementVoucherNumber: string | null; spentAmount: string | null }
  lines: { lineNo: number; expenseAccountCode: string; description: string | null; documentNo: string | null; documentDate: string | null; amount: string }[] }

/** Giấy đề nghị tạm ứng 03-TT. */
export function advanceRequestForm({ row: r }: AdvancePrint, d: PrintData, stamp?: string): VoucherForm {
  return { no: '03-TT', title: 'GIẤY ĐỀ NGHỊ TẠM ỨNG', stamp, date: longDate(r.requestDate), refs: [kv('Số', r.number, true)], tables: [], after: [],
    lines: [kv('Kính gửi', DOTS), kv('Tên tôi là', `${r.employeeName} (${r.employeeCode})`, true), kv('Địa chỉ', DOTS), { label: 'Đề nghị cho tạm ứng số tiền', value: `${formatMoney(r.amount)} ${functionalUnit(d)}`, strong: true, amount: r.amount },
      kv('Viết bằng chữ', amountInWords(r.amount, functionalUnit(d))), kv('Lý do tạm ứng', r.purpose), kv('Thời hạn thanh toán', formatDate(r.dueDate))],
    signers: [s('Giám đốc'), s('Kế toán trưởng'), s('Phụ trách bộ phận'), s('Người đề nghị tạm ứng')] }
}

/** Giấy thanh toán tiền tạm ứng 04-TT. Phần mềm quyết toán từng khoản tạm ứng nên mục I chỉ có số của chính khoản đó. */
export function advanceSettleForm({ row: r, lines }: AdvancePrint, d: PrintData, stamp?: string): VoucherForm {
  const spent = r.spentAmount ?? sum(lines.map(l => l.amount)), left = subMoney(r.amount, spent), over = left.startsWith('-')
  const paper = (l: AdvancePrint['lines'][number]) => [l.description, l.documentNo && `chứng từ số ${l.documentNo}${l.documentDate ? ` ngày ${formatDate(l.documentDate)}` : ''}`].filter(Boolean).join(', ') || `Chi vào tài khoản ${l.expenseAccountCode}`
  return { no: '04-TT', title: 'GIẤY THANH TOÁN TIỀN TẠM ỨNG', stamp, date: 'Ngày …… tháng …… năm …………', refs: [kv('Số', r.number, true), ...(r.settlementVoucherNumber ? [kv('Chứng từ quyết toán', r.settlementVoucherNumber)] : []), ...accounts(lines.map(l => l.expenseAccountCode), [])],
    lines: [kv('Họ và tên người thanh toán', `${r.employeeName} (${r.employeeCode})`, true), kv('Bộ phận (hoặc địa chỉ)', DOTS), 'Số tiền tạm ứng được thanh toán theo bảng dưới đây:'], unit: functionalUnit(d),
    tables: [{ name: 'Thanh toán tạm ứng', columns: [col('A', 'Diễn giải', { width: 60 }), col('1', 'Số tiền', { numeric: true })], totals: [],
      rows: [['I. Số tiền tạm ứng', r.amount], ['1. Số tạm ứng các kỳ trước chưa chi hết', null], [`2. Số tạm ứng kỳ này${r.paymentVoucherNumber ? `: chứng từ chi số ${r.paymentVoucherNumber}` : ''}`, r.amount],
        ['II. Số tiền đã chi', spent], ...lines.map((l, i): Cell[] => [`${i + 1}. ${paper(l)}`, l.amount]),
        ['III. Chênh lệch', left], ['1. Số tạm ứng chi không hết (I – II)', over ? null : shown(left)], ['2. Chi quá số tạm ứng (II – I)', over ? left.slice(1) : null]] }],
    after: [], signers: [s('Giám đốc'), s('Kế toán trưởng'), s('Kế toán thanh toán'), s('Người đề nghị thanh toán')] }
}

export interface CashCountPrint { row: { number: string; cashAccountCode: string; countDate: string; status: string; countedTotal: string; bookBalance: string | null; difference: string | null; note: string | null }; participants: string | null
  lines: { denomination: string; quantity: number; amount: string }[] }

/** Bảng kiểm kê quỹ 08a-TT (dùng cho tiền Việt Nam). */
export function cashCountForm({ row: r, participants, lines }: CashCountPrint, d: PrintData, stamp?: string): VoucherForm {
  const gap = r.difference, short = gap?.startsWith('-'), abs = gap?.replace('-', '') ?? null
  return { no: '08a-TT', title: 'BẢNG KIỂM KÊ QUỸ', stamp, date: `(Dùng cho VNĐ). ${longDate(r.countDate)}`, refs: [kv('Số', r.number, true)], unit: functionalUnit(d),
    lines: [kv('Quỹ', `tài khoản ${r.cashAccountCode}`), kv('Hôm nay, vào', '…… giờ …… ' + longDate(r.countDate).toLowerCase()), kv('Chúng tôi gồm', participants), 'Cùng tiến hành kiểm kê quỹ tiền mặt kết quả như sau:'],
    tables: [{ name: 'Kiểm kê quỹ', columns: [col('A', 'STT', NO), col('B', 'Diễn giải', NAME), col('1', 'Số lượng (tờ)', { numeric: true }), col('2', 'Số tiền', { numeric: true })],
      rows: [['I', 'Số dư theo sổ quỹ', 'x', r.bookBalance], ['II', 'Số kiểm kê thực tế', 'x', r.countedTotal], ...lines.map((l, i): Cell[] => [`${i + 1}`, `${i ? '' : 'Trong đó: '}- Loại ${formatMoney(l.denomination)}`, `${l.quantity}`, l.amount]),
        ['III', 'Chênh lệch (III = I – II)', 'x', gap === null ? null : short ? abs : gap === '0' ? '0' : `-${gap}`]], totals: [] }],
    after: [kv('Số kiểm kê thực tế bằng chữ', amountInWords(r.countedTotal, functionalUnit(d))), kv('Lý do: + Thừa', !gap || gap === '0' || short ? BLANK : `${formatMoney(gap)} ${functionalUnit(d)}`), kv('+ Thiếu', short ? `${formatMoney(abs)} ${functionalUnit(d)}` : BLANK), kv('Kết luận sau khi kiểm kê quỹ', r.note)],
    signers: [s('Kế toán trưởng'), s('Thủ quỹ'), s('Người chịu trách nhiệm kiểm kê quỹ')] }
}

// ------------------------------------------------------------------ Hàng tồn kho

export interface PrintedStockDoc { id: string; number: string; type: string; status: string; documentDate?: string; postingDate: string; description: string; partnerId?: string | null; warehouseId: string; toWarehouseId: string | null }
export const STOCK_TITLE: Record<string, string> = { Receipt: 'PHIẾU NHẬP KHO', Issue: 'PHIẾU XUẤT KHO', Transfer: 'PHIẾU ĐIỀU CHUYỂN KHO' }

/** Phiếu nhập kho 01-VT, phiếu xuất kho 02-VT; phiếu điều chuyển là mẫu nội bộ. Cột 1 (theo chứng từ, yêu cầu) để trống vì phiếu chỉ ghi số thực nhập, thực xuất. */
export function stockForm(k: PrintedStockDoc, d: PrintData, statusLabel?: string): VoucherForm {
  const lines = d.stockLines ?? [], wh = (id: string | null) => { const w = id ? d.facts.warehouses[id] : undefined; return w ? `${w.code} – ${w.name}` : null }
  const p = k.partnerId ? d.facts.partners[k.partnerId] : undefined, unit = p ? `${p.code} – ${p.name}` : null, inward = k.type === 'Receipt', moved = k.type === 'Transfer', date = k.documentDate ?? k.postingDate
  // Còn dòng chưa tính giá thì không in tổng: tổng của một phần dễ bị hiểu là giá trị cả phiếu.
  const priced = lines.every(l => l.value !== null), money = !d.valuesHidden, total = priced && money ? sum(lines.map(l => l.value!)) : null
  const orders = list(lines.map(l => l.orderNumber ?? '')), group = 'Số lượng', chief = s('Kế toán trưởng', 'Hoặc bộ phận có nhu cầu nhập. Ký, họ tên')
  return { no: moved ? null : inward ? '01-VT' : '02-VT', title: STOCK_TITLE[k.type] ?? 'PHIẾU KHO', stamp: notPosted(k.status, statusLabel), date: longDate(date), refs: [kv('Số', k.number, true), ...accounts(d.debitAccounts, d.creditAccounts)],
    lines: [...(moved ? [] : [kv(inward ? 'Họ và tên người giao' : 'Họ và tên người nhận hàng', DOTS), kv(inward ? 'Đơn vị giao' : 'Địa chỉ (bộ phận)', unit)]), ...(orders ? [kv('Theo đơn hàng', orders)] : []),
      kv(inward ? 'Nội dung nhập' : 'Lý do xuất kho', k.description), ...(moved ? [kv('Xuất tại kho', wh(k.warehouseId)), kv('Nhập tại kho', wh(k.toWarehouseId))] : [kv(inward ? 'Nhập tại kho' : 'Xuất tại kho', wh(k.warehouseId)), kv('Địa điểm', DOTS)]),
      ...(date !== k.postingDate ? [kv('Ngày ghi sổ', formatDate(k.postingDate))] : [])], unit: money ? functionalUnit(d) : undefined,
    tables: [{ name: 'Hàng hóa', columns: [col('A', 'STT', NO), col('B', 'Tên, nhãn hiệu, quy cách, phẩm chất vật tư, dụng cụ, sản phẩm, hàng hóa', NAME), col('C', 'Mã số', CODE), col('D', 'Đơn vị tính', UNIT),
      num('1', group, inward ? 'Theo chứng từ' : 'Yêu cầu'), num('2', group, inward ? 'Thực nhập' : 'Thực xuất'), ...(money ? [col('3', 'Đơn giá', { numeric: true }), col('4', 'Thành tiền', { numeric: true })] : [])],
      rows: lines.map(l => { const it = d.facts.items[l.itemId]; return [`${l.lineNo}`, `${it?.name ?? ''}${l.description ? `, ${l.description}` : ''}`, it?.code, it?.unit, null, l.quantity, ...(money ? [l.unitPrice, l.value] : [])] }),
      totals: [[null, money && !priced ? 'Cộng (còn dòng chưa tính giá)' : 'Cộng', 'x', 'x', 'x', 'x', ...(money ? ['x', total] : [])]] }],
    after: [...(total !== null ? [kv('Tổng số tiền (viết bằng chữ)', amountInWords(total, functionalUnit(d)))] : []), ...(money ? [] : ['Bản in không có đơn giá, giá trị vì người in không có quyền xem.']), kv('Số chứng từ gốc kèm theo', BLANK)],
    signers: [s('Người lập phiếu'), s(inward ? 'Người giao hàng' : 'Người nhận hàng'), s('Thủ kho'), chief, ...(inward ? [] : [s('Giám đốc')])] }
}

export interface InspectionPrint { number: string; inspectionDate: string; inspector: string; conclusion: string | null; stockNumber: string; partnerName: string
  lines: { stockLineNo: number; itemCode: string; itemName: string; unit: string; receivedQty: string; acceptedQty: string; rejectedQty: string; note: string | null }[] }

/** Biên bản kiểm nghiệm vật tư, công cụ, sản phẩm, hàng hóa 03-VT. */
export function inspectionForm(b: InspectionPrint): VoucherForm {
  const group = 'Kết quả kiểm nghiệm'
  return { no: '03-VT', title: 'BIÊN BẢN KIỂM NGHIỆM', date: longDate(b.inspectionDate), refs: [kv('Số', b.number, true)], after: [kv('Ý kiến của Ban kiểm nghiệm', b.conclusion)],
    lines: ['Vật tư, công cụ, sản phẩm, hàng hóa', kv('Căn cứ', `phiếu nhập kho số ${b.stockNumber}, hàng của ${b.partnerName}`), kv('Ban kiểm nghiệm gồm', b.inspector)],
    tables: [{ name: 'Kiểm nghiệm', columns: [col('A', 'STT', NO), col('B', 'Tên, nhãn hiệu, quy cách vật tư, công cụ, sản phẩm, hàng hóa', NAME), col('C', 'Mã số', CODE), col('D', 'Phương thức kiểm nghiệm', { width: 16 }), col('E', 'Đơn vị tính', UNIT), col('1', 'Số lượng theo chứng từ', { numeric: true }),
      num('2', group, 'Số lượng đúng quy cách, phẩm chất'), num('3', group, 'Số lượng không đúng quy cách, phẩm chất'), col('F', 'Ghi chú', { width: 20 })],
      rows: b.lines.map(l => [`${l.stockLineNo}`, l.itemName, l.itemCode, null, l.unit, l.receivedQty, l.acceptedQty, shown(l.rejectedQty), l.note]), totals: [] }],
    signers: [s('Đại diện bộ phận có nhu cầu kiểm nghiệm'), s('Đại diện bộ phận cung cấp dịch vụ kiểm nghiệm')] }
}

export interface StockCountPrint { warehouse: string; date: string; /** `bookValue` null: chưa tính giá hoặc người in không có quyền xem giá trị. */ rows: { code: string; name: string; unit: string; bookQty: string; bookValue: string | null; actual: string | null }[] }

/** Biên bản tổng hợp kiểm kê vật tư, công cụ, sản phẩm, hàng hóa 05-VT. Thành tiền theo kiểm kê tính bằng đơn giá sổ sách, chỉ khi số lượng khớp; chênh lệch để trống giá trị vì chưa có quyết định xử lý. */
export function stockCountForm(c: StockCountPrint, d: PrintData): VoucherForm {
  const pair = (from: number, group: string | string[]) => [num(`${from}`, group, 'Số lượng'), num(`${from + 1}`, group, 'Thành tiền')], quality = 'Phẩm chất'
  const valued = c.rows.some(r => r.bookValue !== null), full = c.rows.every(r => r.bookValue !== null)
  return { no: '05-VT', title: 'BIÊN BẢN TỔNG HỢP KIỂM KÊ VẬT TƯ, CÔNG CỤ, SẢN PHẨM, HÀNG HÓA', date: `Thời điểm kiểm kê: ${longDate(c.date).toLowerCase()}`, refs: [kv('Số', BLANK)], unit: functionalUnit(d),
    lines: [kv('Kho', c.warehouse, true), kv('Ban kiểm kê/Hội đồng kiểm kê gồm', DOTS), 'Đã kiểm kê kho có những mặt hàng dưới đây:'],
    tables: [{ name: 'Kiểm kê', columns: [col('A', 'STT', NO), col('B', 'Tên, nhãn hiệu, quy cách vật tư, dụng cụ,...', NAME), col('C', 'Mã số', CODE), col('D', 'Đơn vị tính', UNIT), col('1', 'Đơn giá', { numeric: true }), ...pair(2, 'Theo sổ kế toán'), ...pair(4, 'Theo kiểm kê'),
      ...pair(6, ['Chênh lệch', 'Thừa']), ...pair(8, ['Chênh lệch', 'Thiếu']), num('10', quality, 'Còn tốt 100%'), num('11', quality, 'Kém phẩm chất'), num('12', quality, 'Mất phẩm chất')],
      rows: c.rows.map((r, i) => { const gap = r.actual === null ? null : subMoney(r.actual, r.bookQty), short = !!gap?.startsWith('-')
        return [`${i + 1}`, r.name, r.code, r.unit, null, r.bookQty, r.bookValue, r.actual, gap === '0' ? r.bookValue : null, gap && gap !== '0' && !short ? gap : null, null, short ? gap!.slice(1) : null, null, null, null, null] }),
      totals: [[null, valued && !full ? 'Cộng (còn vật tư chưa có giá trị)' : 'Cộng', 'x', 'x', 'x', 'x', valued && full ? sum(c.rows.map(r => r.bookValue!)) : null, 'x', null, 'x', null, 'x', null, 'x', 'x', 'x']] }],
    after: [], signers: [s('Giám đốc', 'Ý kiến giải quyết số chênh lệch. Ký, họ tên'), s('Kế toán trưởng'), s('Thủ kho'), s('Trưởng ban/Chủ tịch Hội đồng kiểm kê')] }
}

// ------------------------------------------------------------------ Lao động tiền lương

export interface PayrollPrint { sheet: { sourceId: string; sourceVersion: string; periodFrom: string; periodTo: string; postingDate: string; voucherNumber: string; voucherStatus: string }
  lines: { employeeId: string; employeeCode: string; employeeName: string; gross: string; socialInsurance: string; healthInsurance: string; unemploymentInsurance: string; personalIncomeTax: string; otherDeduction: string; net: string }[] }

/** Bảng thanh toán tiền lương 01-LĐTL. Tệp lương chỉ có tổng thu nhập từng người nên các cột chi tiết lương sản phẩm, thời gian, phụ cấp để trống, không tự suy ra. Cột 14 của mẫu để mở ("…") nên tách thành BHYT, BHTN và khoản khác. */
export function payrollForm({ sheet: p, lines }: PayrollPrint, d: PrintData): VoucherForm {
  const cut = 'Các khoản phải khấu trừ vào lương', pay = 'Kỳ II được lĩnh', oneMonth = p.periodFrom.slice(0, 7) === p.periodTo.slice(0, 7)
  const cuts = (l: PayrollPrint['lines'][number]) => [l.socialInsurance, l.healthInsurance, l.unemploymentInsurance, l.otherDeduction, l.personalIncomeTax]
  const money = (l: PayrollPrint['lines'][number]) => [l.gross, null, ...cuts(l), sum(cuts(l)), l.net], none = Array<Cell>(10).fill(null), net = sum(lines.map(l => l.net)), columns = lines.map(money)
  return { no: '01-LĐTL', title: 'BẢNG THANH TOÁN TIỀN LƯƠNG', stamp: notPosted(p.voucherStatus, STATUS_VI[p.voucherStatus]), date: oneMonth ? `Tháng ${formatMonth(p.periodFrom)}` : `Từ ngày ${formatDate(p.periodFrom)} đến ngày ${formatDate(p.periodTo)}`,
    refs: [kv('Số', `${p.sourceId}, phiên bản ${p.sourceVersion}`, true), kv('Chứng từ ghi sổ', p.voucherNumber)], lines: [], unit: functionalUnit(d),
    tables: [{ name: 'Tiền lương', breakAt: 12, columns: [col('A', 'STT', NO), col('B', 'Họ và tên', { width: 30 }), col('1', 'Ngạch bậc lương hoặc cấp bậc chức vụ', { width: 12 }), col('2', 'Hệ số', { numeric: true, width: 8 }), num('3', 'Lương sản phẩm', 'Số SP'), num('4', 'Lương sản phẩm', 'Số tiền'), num('5', 'Lương thời gian', 'Số công'), num('6', 'Lương thời gian', 'Số tiền'),
      num('7', 'Nghỉ việc ngừng việc hưởng …% lương', 'Số công'), num('8', 'Nghỉ việc ngừng việc hưởng …% lương', 'Số tiền'), col('9', 'Phụ cấp thuộc quỹ lương', { numeric: true, width: 12 }), col('10', 'Phụ cấp khác', { numeric: true, width: 12 }), col('11', 'Tổng số', { numeric: true }), col('12', 'Tạm ứng kỳ I', { numeric: true, width: 12 }),
      num('13', cut, 'BHXH'), num('14a', cut, 'BHYT'), num('14b', cut, 'BHTN'), num('14c', cut, 'Khoản khác'), num('15', cut, 'Thuế TNCN phải nộp'), num('16', cut, 'Cộng khấu trừ'), num('17', pay, 'Số tiền'), col('C', 'Kỳ II được lĩnh: ký nhận', { group: pay, label: 'Ký nhận', width: 14 })].map(c => (c.numeric && !c.width ? { ...c, width: 14 } : c)),
      rows: lines.map((l, i) => [`${i + 1}`, `${l.employeeName} (${l.employeeCode})`, ...none, ...money(l).map(v => (v === '0' ? null : v)), null]),
      totals: [[null, 'Cộng', 'x', 'x', 'x', null, 'x', null, 'x', null, null, null, ...columns[0]?.map((v, i) => (v === null && i === 1 ? null : sum(columns.map(c => c[i] ?? '0')))) ?? [], 'x']] }],
    after: [kv('Tổng số tiền (viết bằng chữ)', amountInWords(net, functionalUnit(d)))],
    signers: [s('Người lập bảng'), s('Kế toán trưởng'), s('Giám đốc')] }
}

// ------------------------------------------------------------------ Tài sản cố định

export interface AssetCountPrint { number: string; countDate: string; note: string | null; status: 'Draft' | 'Completed' | 'Cancelled'
  lines: { code: string; name: string; bookDepartment: string | null; result: 'NotCounted' | 'Found' | 'Missing' | 'Damaged'; actualDepartment: string | null; note: string | null; netBookValue: string; originalCost: string }[] }

/** Biên bản tổng hợp kiểm kê TSCĐ 05-TSCĐ. Tài sản không thấy là chênh lệch một thẻ; hỏng hoặc khác bộ phận ghi ở cột Ghi chú. */
export function assetCountForm(c: AssetCountPrint, d: PrintData): VoucherForm {
  const three = (from: number, group: string) => ['Số lượng', 'Nguyên giá', 'Giá trị còn lại'].map((l, i) => num(`${from + i}`, group, l)), book = c.lines, seen = c.lines.filter(l => l.result === 'Found' || l.result === 'Damaged'), lost = c.lines.filter(l => l.result === 'Missing')
  const of = (l: AssetCountPrint['lines'][number]): Cell[] => ['1', l.originalCost, l.netBookValue], none: Cell[] = [null, null, null], total = (ls: AssetCountPrint['lines']): Cell[] => (ls.length ? ['x', sum(ls.map(l => l.originalCost)), sum(ls.map(l => l.netBookValue))] : ['x', null, null])
  const say = (l: AssetCountPrint['lines'][number]) => [l.result === 'NotCounted' && 'Chưa kiểm', l.result === 'Missing' && 'Không thấy', l.result === 'Damaged' && 'Hỏng', l.result === 'Found' && l.actualDepartment && l.actualDepartment !== l.bookDepartment && `Đang ở ${l.actualDepartment}`, l.note].filter(Boolean).join('. ') || null
  return { no: '05-TSCĐ', title: 'BIÊN BẢN TỔNG HỢP KIỂM KÊ TÀI SẢN CỐ ĐỊNH', stamp: c.status === 'Completed' ? undefined : c.status === 'Draft' ? 'CHƯA CHỐT' : 'ĐÃ HỦY', date: `Thời điểm kiểm kê: ${longDate(c.countDate).toLowerCase()}`, refs: [kv('Số', c.number, true)], unit: functionalUnit(d),
    lines: [kv('Ban kiểm kê gồm', DOTS), 'Đã kiểm kê TSCĐ, kết quả như sau:'],
    tables: [{ name: 'Kiểm kê tài sản', columns: [col('A', 'STT', NO), col('B', 'Tên TSCĐ', { width: 32 }), col('C', 'Đơn vị tính', UNIT), col('D', 'Mã số', { width: 14 }), col('E', 'Nơi sử dụng', { width: 18 }), ...three(1, 'Theo sổ kế toán'), ...three(4, 'Theo kiểm kê'), ...three(7, 'Chênh lệch'), col('F', 'Ghi chú', { width: 20 })],
      rows: c.lines.map((l, i) => [`${i + 1}`, l.name, null, l.code, l.bookDepartment, ...of(l), ...(seen.includes(l) ? of(l) : none), ...(l.result === 'Missing' ? ['-1', `-${l.originalCost}`, l.netBookValue === '0' ? '0' : `-${l.netBookValue}`] : none), say(l)]),
      totals: [[null, 'Cộng', null, 'x', 'x', ...total(book), ...total(seen), ...total(lost).map(v => (v && v !== '0' && v !== 'x' ? `-${v}` : v)), 'x']] }],
    after: c.note ? [kv('Ghi chú khi kiểm kê', c.note)] : [],
    signers: [s('Giám đốc', 'Ghi ý kiến giải quyết số chênh lệch. Ký, họ tên, đóng dấu'), s('Kế toán trưởng'), s('Trưởng ban kiểm kê')] }
}

export interface HandoverPrint { start: string; giver: string | null; receiver: string; note: string | null; originalCost: string | null; card: AssetCard }

/** Biên bản giao nhận TSCĐ 01-TSCĐ. */
export function handoverForm(h: HandoverPrint, d: PrintData): VoucherForm {
  const p = h.card.profile, price = 'Tính nguyên giá tài sản cố định', parts = p.accessories ?? []
  return { no: '01-TSCĐ', title: 'BIÊN BẢN GIAO NHẬN TSCĐ', date: longDate(h.start), refs: [kv('Số', p.handoverNo || BLANK), ...accounts([], [])], unit: functionalUnit(d),
    lines: [kv('Căn cứ Quyết định số', `${BLANK} ngày …… tháng …… năm ……… của ${DOTS} về việc bàn giao TSCĐ`), 'Ban giao nhận TSCĐ gồm:', kv('- Đại diện bên giao', h.giver), kv('- Đại diện bên nhận', h.receiver, true), kv('Địa điểm giao nhận TSCĐ', DOTS), 'Xác nhận việc giao nhận TSCĐ như sau:'],
    tables: [{ name: 'Tài sản giao nhận', columns: [col('A', 'STT', NO), col('B', 'Tên, ký hiệu, quy cách (cấp hạng) TSCĐ', { width: 36 }), col('C', 'Số hiệu/Mã TSCĐ', { width: 14 }), col('D', 'Nước sản xuất (XD)', { width: 14 }), col('1', 'Năm sản xuất', { width: 10 }), col('2', 'Năm đưa vào sử dụng', { width: 10 }), col('3', 'Công suất (diện tích thiết kế)', { width: 16 }),
      num('4', price, 'Giá mua'), num('5', price, 'Chi phí vận chuyển'), num('6', price, 'Chi phí chạy thử'), num('7', price, '…'), num('8', price, 'Nguyên giá TSCĐ'), col('E', 'Tài liệu kỹ thuật kèm theo', { group: price, label: 'Tài liệu kỹ thuật kèm theo', width: 16 })],
      rows: [['1', p.specs ? `${h.card.name}, ${p.specs}` : h.card.name, h.card.code, p.origin, p.madeYear === null ? null : `${p.madeYear}`, h.card.inServiceDate.slice(0, 4), p.capacity, null, null, null, null, h.originalCost, null]],
      totals: [[null, 'Cộng', 'x', 'x', 'x', 'x', 'x', null, null, null, null, h.originalCost, 'x']] },
    { name: 'Dụng cụ, phụ tùng kèm theo', columns: [col('A', 'STT', NO), col('B', 'Tên, quy cách dụng cụ, phụ tùng', NAME), col('C', 'Đơn vị tính', UNIT), col('1', 'Số lượng', { numeric: true }), col('2', 'Giá trị', { numeric: true })],
      rows: parts.length ? parts.map((x, i) => [`${i + 1}`, x.name, x.unit, x.quantity, x.value]) : [[null, null, null, null, null]] }],
    after: h.note ? [kv('Ghi chú khi bàn giao', h.note)] : [],
    signers: [s('Giám đốc bên nhận', STAMP), s('Kế toán trưởng bên nhận'), s('Người nhận'), s('Người giao')] }
}

// ------------------------------------------------------------------ Excel

const lineText = (l: FormLine) => (typeof l === 'string' ? l : `${l.label}: ${l.value}`)
/** Cùng một biểu mẫu, sắp cho trình ghi Excel. Phiếu không có bảng (thu, chi, tạm ứng) thì mỗi mục là một dòng, số tiền ở cột số. */
export function excelForm(f: VoucherForm, regime: string | null): { sheet: string; columns: Column[]; rows: Cell[][]; info: { title: string; subtitle: string; warnings: string[]; totals?: Cell[][]; sections: Section[]; after: string[]; tail: string[]; form?: string[]; department?: string } } {
  const [main, ...sections] = f.tables, refs = f.refs.map(lineText).join('. '), head = voucherHead(f.no, regime) ?? undefined
  const info = { title: f.title, warnings: f.stamp ? [f.stamp] : [], sections, after: f.after.map(lineText), tail: (f.tail ?? []).map(lineText), form: head, department: departmentLine(f.no) }, sheet = f.no ?? f.title
  if (main) return { sheet, columns: main.columns, rows: main.rows, info: { ...info, totals: main.totals, subtitle: [f.date, refs, ...f.lines.map(lineText), f.unit && `Đơn vị tính tiền: ${f.unit}`].filter(Boolean).join('\n') } }
  return { sheet, columns: [{ header: 'Nội dung', width: 32 }, { header: 'Ghi trên phiếu', width: 60 }, { header: 'Số tiền', numeric: true }], rows: f.lines.map(l => (typeof l === 'string' ? [l, null, null] : [l.label, l.value, l.amount])), info: { ...info, subtitle: [f.date, refs].filter(Boolean).join('\n') } }
}
