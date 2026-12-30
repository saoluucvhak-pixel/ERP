import type { Voucher } from './api.ts'
import type { AssetCard } from './bookform.ts'
import type { Cell, Column, Section } from './cells.ts'
import { STATUS_VI, TYPE_VI } from './labels.ts'
import { addMoney, amountInWords, formatDate, formatMoney, formatMonth, localDay, mulMoney, shareOf, subMoney } from './money.ts'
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
  signers: PrintSigner[]; /** Dòng "Ngày … tháng … năm …" ghi tay phía trên chỗ ký, khi mẫu có dòng này. */ signDate?: boolean
  /** Bộ phận ghi dưới tên đơn vị; trống thì để chấm. */ department?: string | null
  /** Các dòng dưới chỗ ký, và phần ký thứ hai của mẫu. */ tail?: FormLine[]; tailSigners?: PrintSigner[]
  /** Mẫu trống để ghi tay (`blankforms.ts`): chỗ trống ở cuối dòng kéo hết dòng, dòng của bảng cao hơn. */ blank?: boolean
}
/** Một dòng chữ, hoặc nhãn và nội dung (in đậm khi `strong`). `amount` là số để tệp Excel có ô số. */
export type FormLine = string | { label: string; value: string; strong?: boolean; amount?: string; /** Chữ in ở mẫu trống khi khác "nhãn: ……"; mảng rỗng là không có dòng này trong mẫu gốc. */ blank?: string[] }

const CIRCULAR = '(Kèm theo Thông tư số 99/2025/TT-BTC ngày 27 tháng 10 năm 2025 của Bộ trưởng Bộ Tài chính)'
/** Hai dòng ở góc phải của mẫu; chứng từ của năm không theo Thông tư 99 thì không ghi ký hiệu. */
export const voucherHead = (no: string | null, regime: string | null | undefined) => (no && regime === 'TT99' ? [`Mẫu số ${no}`, CIRCULAR] : null)

/** Các mẫu của Phụ lục I ghi địa chỉ ở đầu trang thay cho bộ phận. */
const BY_ADDRESS = ['01-TT', '02-TT', '05-TT', '06-TT', '01-BH', '02-BH']
/** Các mẫu in ngang ở bản gốc; người dùng chọn hẳn khổ dọc trong Mẫu in thì theo người dùng. */
export const WIDE_FORMS = ['01-LĐTL', '02-LĐTL', '03-LĐTL', '04-LĐTL', '07-LĐTL', '08-LĐTL', '05-VT', '04-TSCĐ', '05-TSCĐ', '06-TSCĐ']
/** Dòng "Bộ phận" dưới tên đơn vị, để chấm cho người lập ghi tay; mẫu nội bộ không có dòng này. */
export const departmentLine = (no: string | null, department?: string | null) => (no && !BY_ADDRESS.includes(no) ? `Bộ phận: ${department || '…………………………'}` : undefined)

export const SIGN = 'Ký, họ tên', STAMP = 'Ký, họ tên, đóng dấu', DOTS = '…………………………', BLANK = '………'
export const s = (title: string, note = SIGN): PrintSigner => ({ title, note })
export const kv = (label: string, value: string | null | undefined, strong = false): FormLine => ({ label, value: value?.trim() || DOTS, strong })
export const col = (letter: string, header: string, more: Partial<Column> = {}): Column => ({ letter, header, ...more })
export const num = (letter: string, group: string | string[], label: string): Column => ({ letter, header: `${[group].flat().join(', ')}: ${label.toLowerCase()}`, group, label, numeric: true })
export const NO = { width: 7 }, NAME = { width: 40 }, CODE = { width: 16 }, UNIT = { width: 10 }
const list = (codes: string[]) => [...new Set(codes.filter(Boolean))].join(', ')
export const accounts = (debit: string[], credit: string[]): FormLine[] => [kv('Nợ', list(debit) || BLANK), kv('Có', list(credit) || BLANK)]
const notPosted = (status: string, label: string | undefined) => (status === 'Posted' ? undefined : status === 'Reversed' ? 'ĐÃ BỊ ĐẢO' : `${(label ?? status).toUpperCase()}, CHƯA GHI SỔ`)
const codeOf = (d: PrintData) => (id: string) => d.facts.accounts[id]?.code ?? ''
const shown = (v: string) => (v === '0' ? null : v)
const sum = (values: string[]) => addMoney(values)
/** Cộng các ô có số; không ô nào có số thì để trống. */
const sumOf = (cells: Cell[]) => { const have = cells.filter((v): v is string => v != null); return have.length ? addMoney(have) : null }
/** Dòng cộng chỉ cộng cột mà mọi dòng đều có số. */
const sumAll = (cells: Cell[]) => (cells.length > 0 && cells.every(v => v != null) ? sumOf(cells) : null)
const blank = (line: FormLine, ...text: string[]): FormLine => (typeof line === 'string' ? line : { ...line, blank: text })
export const HAND_DATE = 'Ngày …… tháng …… năm …………'
export const DECISION = `Căn cứ Quyết định số ${BLANK} ngày …… tháng …… năm ……… của ${DOTS}`
/** Các dòng người tham gia: họ tên, chức vụ, đại diện. */
export const board = (...roles: string[]) => roles.map(r => `- Ông/Bà ${DOTS} Chức vụ ……………… Đại diện ……………… ${r}`)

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
      kv(`Lý do ${form.receipt ? 'nộp' : 'chi'}`, v.description), { label: 'Số tiền', value: text, strong: true, amount: money.foreignAmount ?? money.amount }, kv('Viết bằng chữ', words), blank(kv('Kèm theo', `${d.attachedCount ?? BLANK} chứng từ gốc`), `Kèm theo: ${BLANK} chứng từ gốc`),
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

/** Tiền của phiếu phải đi đúng chiều của mẫu; bút toán đảo thì không có biên lai hay bảng kê. */
function moneyOf(v: Voucher, d: PrintData, inward: boolean) {
  if (!d.money || d.money.inward !== inward) throw new Error(`Chứng từ ${v.number} không có tiền ${inward ? 'vào' : 'ra'} nên không dùng được mẫu này.`)
  const id = v.partnerId ?? v.lines.find(l => l.partnerId)?.partnerId, p = id ? d.facts.partners[id] : undefined
  return { money: d.money, who: v.counterpartyName || p?.name, address: v.counterpartyUnit || p?.address, stamp: notPosted(v.status, STATUS_VI[v.status]) }
}

/** Biên lai thu tiền 06-TT của một phiếu thu. */
export function receiptForm(v: Voucher, d: PrintData): VoucherForm {
  const m = moneyOf(v, d, true), { text, words } = cash(d, m.money)
  return { no: '06-TT', title: 'BIÊN LAI THU TIỀN', stamp: m.stamp, date: longDate(v.voucherDate), refs: [kv('Quyển số', BLANK), kv('Số', v.number, true)], tables: [], after: [],
    lines: [kv('- Họ và tên người nộp', m.who, true), kv('- Địa chỉ', m.address), kv('- Nội dung thu', v.description), { label: '- Số tiền thu', value: text, strong: true, amount: m.money.foreignAmount ?? m.money.amount }, kv('Viết bằng chữ', words)],
    signers: [s('Người nộp tiền'), s('Người thu tiền')] }
}

/** Bảng kê chi tiền 09-TT của một phiếu chi. Dòng ghi Có không phải tiền (chiết khấu, thuế giữ lại) là số trừ, nên tổng đúng bằng tiền thật chi ra. */
export function expenseListForm(v: Voucher, d: PrintData): VoucherForm {
  const m = moneyOf(v, d, false), isCash = (id: string) => (v.mainAccountId ? id === v.mainAccountId : !!d.facts.accounts[id]?.cash), own = functionalUnit(d)
  const rows = v.lines.filter(l => !isCash(l.accountId)).map((l, i): Cell[] => [`${i + 1}`, null, null, l.description ?? v.description, l.side === 'D' ? l.amount : `-${l.amount}`]), total = sumOf(rows.map(r => r[4]))
  return { no: '09-TT', title: 'BẢNG KÊ CHI TIỀN', stamp: m.stamp, date: longDate(v.voucherDate), refs: [], unit: own, lines: [kv('Họ và tên người chi', DOTS), kv('Bộ phận (hoặc địa chỉ)', DOTS), kv('Chi cho công việc', `${v.description} (phiếu chi ${v.number})`)],
    tables: [{ name: 'Chi tiền', columns: [col('A', 'STT', NO), col('B', 'Chứng từ: số hiệu', { group: 'Chứng từ', label: 'Số hiệu', width: 16 }), col('C', 'Chứng từ: ngày, tháng', { group: 'Chứng từ', label: 'Ngày, tháng', width: 14 }), col('D', 'Nội dung chi', NAME), col('1', 'Số tiền', { numeric: true })],
      rows, totals: [[null, 'Cộng', null, null, total]] }],
    after: [kv('Số tiền bằng chữ', total === null ? null : amountInWords(total, own)), blank(kv('Kèm theo', `${d.attachedCount ?? BLANK} chứng từ gốc`), `(Kèm theo ${BLANK} chứng từ gốc)`)],
    signers: [s('Người lập bảng kê'), s('Kế toán trưởng'), s('Người duyệt')] }
}

export interface PaymentRequestPrint { number: string; requestedDate: string; amount: string; currency?: string | null; description: string; beneficiaryName: string | null }
/** Giấy đề nghị thanh toán 05-TT của một lệnh chi. Phần mềm không lưu người đề nghị nên để chấm. */
export function paymentRequestForm(o: PaymentRequestPrint, partner: string | null, d: PrintData): VoucherForm {
  const to = o.beneficiaryName ?? partner, unit = o.currency ? moneyUnit(o.currency, d.money?.currencyName) : functionalUnit(d)
  return { no: '05-TT', title: 'GIẤY ĐỀ NGHỊ THANH TOÁN', date: longDate(o.requestedDate), refs: [], tables: [], after: [],
    lines: [kv('Kính gửi', DOTS), kv('Họ và tên người đề nghị thanh toán', DOTS), kv('Bộ phận (Hoặc địa chỉ)', DOTS), kv('Nội dung thanh toán', `${o.description} (lệnh thanh toán ${o.number}${to ? `, trả cho ${to}` : ''})`),
      { label: 'Số tiền', value: `${formatMoney(o.amount)} ${o.currency ?? unit}`, strong: true, amount: o.amount }, kv('Viết bằng chữ', amountInWords(o.amount, unit)), `(Kèm theo ${BLANK} chứng từ gốc)`],
    signers: [s('Người đề nghị thanh toán'), s('Phụ trách bộ phận'), s('Kế toán trưởng'), s('Người duyệt')] }
}

export interface AdvanceRoundPrint { roundNo: number; date: string; spent: string; refund: string; payroll: string; extra: string; handling: string; isFinal: boolean; live: boolean
  voucherNumber: string | null; cashVoucherNumber: string | null; paymentOrderNumber: string | null; carriedIn: string; advancedNow: string }
export interface AdvancePaymentPrint { number: string; voucherType: string; date: string; amount: string }
export interface AdvancePrint { row: { number: string; employeeCode: string; employeeName: string; purpose: string; amount: string; requestDate: string; dueDate: string; status: string; paymentVoucherNumber: string | null; settlementVoucherNumber: string | null; spentAmount: string | null; department?: string | null }
  lines: { lineNo: number; expenseAccountCode: string; description: string | null; documentNo: string | null; documentDate: string | null; amount: string; round?: number | null; vatAmount?: string | null; invoiceSeries?: string | null; sellerName?: string | null }[]
  rounds?: AdvanceRoundPrint[]; payments?: AdvancePaymentPrint[] }

/** Giấy đề nghị tạm ứng 03-TT. */
export function advanceRequestForm({ row: r }: AdvancePrint, d: PrintData, stamp?: string): VoucherForm {
  return { no: '03-TT', title: 'GIẤY ĐỀ NGHỊ TẠM ỨNG', stamp, date: longDate(r.requestDate), refs: [kv('Số', r.number, true)], tables: [], after: [],
    lines: [kv('Kính gửi', DOTS), kv('Tên tôi là', `${r.employeeName} (${r.employeeCode})`, true), kv('Địa chỉ', r.department || DOTS), { label: 'Đề nghị cho tạm ứng số tiền', value: `${formatMoney(r.amount)} ${functionalUnit(d)}`, strong: true, amount: r.amount },
      kv('Viết bằng chữ', amountInWords(r.amount, functionalUnit(d))), kv('Lý do tạm ứng', r.purpose), kv('Thời hạn thanh toán', formatDate(r.dueDate))],
    signers: [s('Giám đốc'), s('Kế toán trưởng'), s('Phụ trách bộ phận'), s('Người đề nghị tạm ứng')] }
}

/** Đợt quyết toán mà 04-TT in: đợt được chọn, nếu không thì đợt còn hiệu lực sau cùng. */
export function advanceRound(a: AdvancePrint, roundNo?: number): AdvanceRoundPrint | null {
  const rounds = a.rounds ?? []
  return (roundNo == null ? [...rounds].reverse().find(x => x.live) : rounds.find(x => x.roundNo === roundNo)) ?? null
}

const PAY_VI: Record<string, string> = { CP: 'Phiếu chi', BP: 'Giấy báo nợ', PO: 'Ủy nhiệm chi' }

/**
 * Giấy thanh toán tiền tạm ứng 04-TT của một đợt quyết toán. Mục I.1 là số tạm ứng các đợt trước còn chưa chi hết, I.2 là số chi tạm ứng
 * kể từ đợt trước đến ngày của đợt này (từng phiếu chi, báo nợ). Ngày in là ngày quyết toán của đợt. Đợt chỉ nộp lại tiền thừa không có dòng chi: mục II bằng 0.
 */
export function advanceSettleForm(a: AdvancePrint, d: PrintData, stamp?: string, roundNo?: number): VoucherForm {
  const { row: r } = a, round = advanceRound(a, roundNo)
  const lines = round ? a.lines.filter(l => (l.round ?? 1) === round.roundNo) : a.lines
  const carried = round?.carriedIn ?? '0', now = round?.advancedNow ?? r.amount, total = sum([carried, now])
  const spent = round?.spent ?? r.spentAmount ?? sum(lines.map(l => l.amount)), left = subMoney(total, spent), over = left.startsWith('-')
  const before = (p: AdvancePaymentPrint) => !round || p.date <= round.date
  const prior = round ? (a.rounds ?? []).filter(x => x.live && x.roundNo < round.roundNo).map(x => x.date).sort().at(-1) : undefined
  const pays = (a.payments ?? []).filter(p => before(p) && (!prior || p.date > prior))
  const paper = (l: AdvancePrint['lines'][number]) => [l.description, l.documentNo && `${l.invoiceSeries ? `hóa đơn ${l.invoiceSeries} ` : 'chứng từ '}số ${l.documentNo}${l.documentDate ? ` ngày ${formatDate(l.documentDate)}` : ''}`,
    l.vatAmount && l.vatAmount !== '0' ? `trong đó thuế GTGT ${formatMoney(l.vatAmount)}` : null].filter(Boolean).join(', ') || `Chi vào tài khoản ${l.expenseAccountCode}`
  const nowRows: Cell[][] = pays.length ? pays.map(p => [`- ${PAY_VI[p.voucherType] ?? 'Chứng từ chi'} số ${p.number} ngày ${formatDate(p.date)}`, p.amount])
    : !round && r.paymentVoucherNumber ? [[`- Chứng từ chi số ${r.paymentVoucherNumber}`, r.amount]] : []
  const outcome: Cell[][] = !round ? [] : [
    ...(round.refund !== '0' ? [[`  Nộp lại${round.cashVoucherNumber ? ` (chứng từ thu số ${round.cashVoucherNumber})` : ''}`, round.refund] as Cell[]] : []),
    ...(round.payroll !== '0' ? [['  Trừ vào lương', round.payroll] as Cell[]] : []),
    ...(round.extra !== '0' ? [[`  Chi bổ sung cho người tạm ứng${round.cashVoucherNumber ? ` (chứng từ chi số ${round.cashVoucherNumber})` : round.paymentOrderNumber ? ` (ủy nhiệm chi số ${round.paymentOrderNumber})` : ''}`, round.extra] as Cell[]] : [])]
  const voucher = round?.voucherNumber ?? (round ? null : r.settlementVoucherNumber)
  return { no: '04-TT', title: 'GIẤY THANH TOÁN TIỀN TẠM ỨNG', stamp, date: round ? longDate(round.date) : 'Ngày …… tháng …… năm …………',
    refs: [kv('Số', round && (a.rounds?.length ?? 0) > 1 ? `${r.number}/${round.roundNo}` : r.number, true), ...(voucher ? [kv('Chứng từ quyết toán', voucher)] : []), ...accounts(lines.map(l => l.expenseAccountCode), [])],
    lines: [kv('Họ và tên người thanh toán', `${r.employeeName} (${r.employeeCode})`, true), kv('Bộ phận (hoặc địa chỉ)', r.department || DOTS), 'Số tiền tạm ứng được thanh toán theo bảng dưới đây:'], unit: functionalUnit(d),
    tables: [{ name: 'Thanh toán tạm ứng', columns: [col('A', 'Diễn giải', { width: 60 }), col('1', 'Số tiền', { numeric: true })], totals: [],
      rows: [['I. Số tiền tạm ứng', total], ['1. Số tạm ứng các kỳ trước chưa chi hết', shown(carried)], ['2. Số tạm ứng kỳ này', shown(now)], ...nowRows,
        ['II. Số tiền đã chi', spent], ...lines.map((l, i): Cell[] => [`${i + 1}. ${paper(l)}`, l.amount]),
        ['III. Chênh lệch', left], ['1. Số tạm ứng chi không hết (I – II)', over ? null : shown(left)], ['2. Chi quá số tạm ứng (II – I)', over ? left.slice(1) : null], ...outcome] }],
    after: [], signers: [s('Giám đốc'), s('Kế toán trưởng'), s('Kế toán thanh toán'), s('Người đề nghị thanh toán')] }
}

export interface CashCountPrint { row: { number: string; cashAccountCode: string; countDate: string; status: string; countedTotal: string; bookBalance: string | null; difference: string | null; note: string | null; currency?: string | null; bookValue?: string | null }; participants: string | null
  lines: { denomination: string; quantity: number; amount: string }[] }

/** Quỹ ngoại tệ in theo mẫu 08b-TT: số lượng theo nguyên tệ, cột VNĐ chỉ có giá trị ghi sổ; tỷ giá quy đổi số kiểm kê để kế toán ghi. */
function foreignCount({ row: r, participants, lines }: CashCountPrint, code: string, stamp?: string): VoucherForm {
  const gap = r.difference, short = gap?.startsWith('-'), qty = (v: string | null) => (v === null ? '' : ` (${formatMoney(v)} ${code})`)
  return { no: '08b-TT', title: 'BẢNG KIỂM KÊ QUỸ', stamp, date: `(Dùng cho ngoại tệ, vàng tiền tệ). ${longDate(r.countDate)}`, refs: [kv('Số', r.number, true)],
    lines: [kv('Quỹ', `tài khoản ${r.cashAccountCode}, loại tiền ${code}`), kv('Chúng tôi gồm', participants), 'Cùng tiến hành kiểm kê quỹ ngoại tệ, kết quả như sau:'],
    tables: [{ name: 'Kiểm kê quỹ', columns: [col('A', 'STT', NO), col('B', 'Diễn giải', NAME), col('C', 'Đơn vị tính', UNIT), col('1', 'Số lượng', { numeric: true }), col('2', 'Đơn giá', { numeric: true }), num('3', 'Tính ra VNĐ', 'Tỷ giá'), num('4', 'Tính ra VNĐ', 'VNĐ'), col('D', 'Ghi chú')],
      rows: [['I', `Số dư theo sổ quỹ${qty(r.bookBalance)}`, 'x', 'x', null, null, r.bookValue ?? null, null], ['II', `Số kiểm kê thực tế${qty(r.countedTotal)}`, 'x', 'x', null, null, null, null], ...lines.map((l, i): Cell[] => [`${i + 1}`, `- Loại ${formatMoney(l.denomination)} ${code}`, 'tờ', `${l.quantity}`, l.denomination, null, null, null]),
        ['III', `Chênh lệch (III = I - II)${qty(gap === null ? null : short ? gap.slice(1) : gap === '0' ? '0' : `-${gap}`)}`, 'x', 'x', null, null, null, null]], totals: [] }],
    after: [kv('- Lý do: + Thừa', !gap || gap === '0' || short ? BLANK : `${formatMoney(gap)} ${code}`), kv('+ Thiếu', short ? `${formatMoney(gap!.slice(1))} ${code}` : BLANK), kv('- Kết luận sau khi kiểm kê quỹ', r.note)],
    signers: [s('Thủ quỹ'), s('Kế toán trưởng'), s('Người chịu trách nhiệm kiểm kê quỹ')] }
}

/** Bảng kiểm kê quỹ 08a-TT (dùng cho tiền Việt Nam). */
export function cashCountForm({ row: r, participants, lines }: CashCountPrint, d: PrintData, stamp?: string): VoucherForm {
  const gap = r.difference, short = gap?.startsWith('-'), abs = gap?.replace('-', '') ?? null
  if (r.currency) return foreignCount({ row: r, participants, lines }, r.currency, stamp)
  const unit = functionalUnit(d)
  return { no: '08a-TT', title: 'BẢNG KIỂM KÊ QUỸ', stamp, date: `(Dùng cho VNĐ). ${longDate(r.countDate)}`, refs: [kv('Số', r.number, true)], unit,
    lines: [blank(kv('Quỹ', `tài khoản ${r.cashAccountCode}`)), blank(kv('Hôm nay, vào', '…… giờ …… ' + longDate(r.countDate).toLowerCase()), `Hôm nay, vào …… giờ …… ${HAND_DATE.toLowerCase()}`), blank(kv('Chúng tôi gồm', participants), 'Chúng tôi gồm:', ...['kế toán', 'thủ quỹ', DOTS].map(x => `- Ông/Bà ${DOTS} đại diện ${x}`)), 'Cùng tiến hành kiểm kê quỹ tiền mặt kết quả như sau:'],
    tables: [{ name: 'Kiểm kê quỹ', columns: [col('A', 'STT', NO), col('B', 'Diễn giải', NAME), col('1', 'Số lượng (tờ)', { numeric: true }), col('2', 'Số tiền', { numeric: true })],
      rows: [['I', 'Số dư theo sổ quỹ', 'x', r.bookBalance], ['II', 'Số kiểm kê thực tế', 'x', r.countedTotal], ...lines.map((l, i): Cell[] => [`${i + 1}`, `${i ? '' : 'Trong đó: '}- Loại ${formatMoney(l.denomination)}`, `${l.quantity}`, l.amount]),
        ['III', 'Chênh lệch (III = I – II)', 'x', gap === null ? null : short ? abs : gap === '0' ? '0' : `-${gap}`]], totals: [] }],
    after: [blank(kv('Số kiểm kê thực tế bằng chữ', amountInWords(r.countedTotal, unit))), kv('Lý do: + Thừa', !gap || gap === '0' || short ? BLANK : `${formatMoney(gap)} ${unit}`), kv('+ Thiếu', short ? `${formatMoney(abs)} ${unit}` : BLANK), kv('Kết luận sau khi kiểm kê quỹ', r.note)],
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
    lines: [...(moved ? [] : [kv(inward ? 'Họ và tên người giao' : 'Họ và tên người nhận hàng', DOTS), inward ? blank(kv('Đơn vị giao', unit), `Theo ${DOTS} số ${BLANK} ngày …… tháng …… năm ……… của ${DOTS}`) : kv('Địa chỉ (bộ phận)', unit)]), ...(orders ? [kv('Theo đơn hàng', orders)] : []),
      inward ? blank(kv('Nội dung nhập', k.description)) : kv('Lý do xuất kho', k.description), ...(moved ? [kv('Xuất tại kho', wh(k.warehouseId)), kv('Nhập tại kho', wh(k.toWarehouseId))] : [kv(inward ? 'Nhập tại kho' : 'Xuất tại kho', wh(k.warehouseId)), kv('Địa điểm', DOTS)]),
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
    lines: ['Vật tư, công cụ, sản phẩm, hàng hóa', blank(kv('Căn cứ', `phiếu nhập kho số ${b.stockNumber}, hàng của ${b.partnerName}`), `Căn cứ ${DOTS} số ${BLANK} ngày …… tháng …… năm ……… của ${DOTS}`), blank(kv('Ban kiểm nghiệm gồm', b.inspector), 'Ban kiểm nghiệm gồm:', ...board('Trưởng ban', 'Ủy viên', 'Ủy viên'))],
    tables: [{ name: 'Kiểm nghiệm', columns: [col('A', 'STT', NO), col('B', 'Tên, nhãn hiệu, quy cách vật tư, công cụ, sản phẩm, hàng hóa', NAME), col('C', 'Mã số', CODE), col('D', 'Phương thức kiểm nghiệm', { width: 16 }), col('E', 'Đơn vị tính', UNIT), col('1', 'Số lượng theo chứng từ', { numeric: true }),
      num('2', group, 'Số lượng đúng quy cách, phẩm chất'), num('3', group, 'Số lượng không đúng quy cách, phẩm chất'), col('F', 'Ghi chú', { width: 20 })],
      rows: b.lines.map(l => [`${l.stockLineNo}`, l.itemName, l.itemCode, null, l.unit, l.receivedQty, l.acceptedQty, shown(l.rejectedQty), l.note]), totals: [] }],
    signers: [s('Đại diện bộ phận có nhu cầu kiểm nghiệm'), s('Đại diện bộ phận cung cấp dịch vụ kiểm nghiệm')] }
}

export interface StockCountPrint { warehouse: string; date: string; number?: string; stamp?: string; members?: { name: string; title: string | null; role: string | null }[]; /** `bookValue` null: chưa tính giá hoặc người in không có quyền xem giá trị. */ rows: { code: string; name: string; unit: string; bookQty: string; bookValue: string | null; /** null: chưa kiểm. */ actual: string | null; /** Giá trị hàng thừa đã nhập trên màn kiểm kê. */ surplusValue?: string | null; /** Phần kém phẩm chất trong số đếm. */ damaged?: string }[] }

/** Biên bản tổng hợp kiểm kê vật tư, công cụ, sản phẩm, hàng hóa 05-VT. Giá trị hàng thừa, thiếu tính theo đơn giá bình quân trên sổ; hàng thừa đã nhập giá trị trên màn kiểm kê thì lấy giá trị đó. Dòng chưa kiểm, hoặc còn phiếu chờ tính giá, thì để trống. */
export function stockCountForm(c: StockCountPrint, d: PrintData): VoucherForm {
  const pair = (from: number, group: string | string[]) => [num(`${from}`, group, 'Số lượng'), num(`${from + 1}`, group, 'Thành tiền')], quality = 'Phẩm chất'
  const valued = c.rows.some(r => r.bookValue !== null), full = c.rows.every(r => r.bookValue !== null)
  const rows = c.rows.map((r, i): Cell[] => {
    const diff = r.actual === null ? null : subMoney(r.actual, r.bookQty), short = !!diff?.startsWith('-'), over = !!diff && diff !== '0' && !short
    const worth = r.actual === null || r.bookValue === null ? null : diff === '0' ? r.bookValue : over && r.surplusValue ? addMoney([r.bookValue, r.surplusValue]) : shareOf(r.bookValue, r.actual, r.bookQty)
    const change = worth === null ? null : subMoney(worth, r.bookValue!).replace('-', '')
    return [`${i + 1}`, r.name, r.code, r.unit, r.bookValue === null ? null : shareOf(r.bookValue, '1', r.bookQty, 2), r.bookQty, r.bookValue, r.actual, worth, over ? diff : null, over ? change : null, short ? diff!.slice(1) : null, short ? change : null, r.actual === null || r.damaged === undefined ? null : subMoney(r.actual, r.damaged), !r.damaged || r.damaged === '0' ? null : r.damaged, null]
  })
  // Cột thừa, thiếu chỉ có số ở dòng lệch: cộng khi mọi vật tư đã kiểm và dòng lệch nào cũng có giá trị.
  const gap = (qty: number) => (rows.every(r => r[7] != null && (r[qty] == null || r[qty + 1] != null)) ? sumOf(rows.map(r => r[qty + 1])) : null)
  return { no: '05-VT', title: 'BIÊN BẢN TỔNG HỢP KIỂM KÊ VẬT TƯ, CÔNG CỤ, SẢN PHẨM, HÀNG HÓA', date: `Thời điểm kiểm kê: ${longDate(c.date).toLowerCase()}`, refs: [kv('Số', c.number ?? BLANK)], stamp: c.stamp, unit: functionalUnit(d),
    lines: [blank(kv('Kho', c.warehouse, true)), ...(c.members?.length ? ['Ban kiểm kê/Hội đồng kiểm kê gồm:', ...c.members.map(m => `- Ông/Bà ${m.name}${m.title ? `. Chức vụ: ${m.title}` : ''}${m.role ? `. ${m.role}` : ''}`)] : [blank(kv('Ban kiểm kê/Hội đồng kiểm kê gồm', DOTS), 'Ban kiểm kê/Hội đồng kiểm kê gồm:', ...board('Trưởng ban/Chủ tịch Hội đồng', 'Ủy viên', 'Ủy viên'))]), 'Đã kiểm kê kho có những mặt hàng dưới đây:'],
    tables: [{ name: 'Kiểm kê', columns: [col('A', 'STT', NO), col('B', 'Tên, nhãn hiệu, quy cách vật tư, dụng cụ,...', NAME), col('C', 'Mã số', CODE), col('D', 'Đơn vị tính', UNIT), col('1', 'Đơn giá', { numeric: true }), ...pair(2, 'Theo sổ kế toán'), ...pair(4, 'Theo kiểm kê'),
      ...pair(6, ['Chênh lệch', 'Thừa']), ...pair(8, ['Chênh lệch', 'Thiếu']), num('10', quality, 'Còn tốt 100%'), num('11', quality, 'Kém phẩm chất'), num('12', quality, 'Mất phẩm chất')],
      rows, totals: [[null, valued && !full ? 'Cộng (còn vật tư chưa có giá trị)' : 'Cộng', 'x', 'x', 'x', 'x', sumAll(rows.map(r => r[6])), 'x', sumAll(rows.map(r => r[8])), 'x', gap(9), 'x', gap(11), 'x', 'x', 'x']] }],
    after: [], signers: [s('Giám đốc', 'Ý kiến giải quyết số chênh lệch. Ký, họ tên'), s('Kế toán trưởng'), s('Thủ kho'), s('Trưởng ban/Chủ tịch Hội đồng kiểm kê')] }
}

export interface MaterialPrint { from: string; to: string; columns: { key: string; code: string; prepaid: boolean }[]; rows: { code: string; name: string; amounts: Record<string, string> }[]; /** Số dòng xuất kho trong tháng chưa tính được giá. */ pending: number }

/** Bảng phân bổ nguyên liệu, vật liệu, công cụ, dụng cụ 07-VT theo tháng. Phần mềm ghi sổ theo giá thực tế nên cột giá hạch toán để trống. */
export function materialForm(m: MaterialPrint, d: PrintData): VoucherForm {
  let letter = 0
  const cells = (get: (key: string) => Cell): Cell[] => m.columns.flatMap(c => (c.prepaid ? [get(c.key)] : [null, get(c.key)]))
  const rows = m.rows.map((r, i): Cell[] => [`${i + 1}`, `TK ${r.code} - ${r.name}`, ...cells(k => (r.amounts[k] == null ? null : shown(r.amounts[k])))])
  return { no: '07-VT', title: 'BẢNG PHÂN BỔ NGUYÊN LIỆU, VẬT LIỆU, CÔNG CỤ, DỤNG CỤ', stamp: m.pending > 0 ? 'CHƯA ĐỦ SỐ LIỆU' : undefined, date: `Tháng ${formatMonth(m.from)}`, refs: [kv('Số', BLANK)], lines: [], unit: functionalUnit(d),
    tables: [{ name: 'Phân bổ', columns: [col('A', 'STT', NO), col('B', 'Đối tượng sử dụng (Ghi Nợ các TK)', NAME),
      ...m.columns.flatMap(c => (c.prepaid ? [col(`${++letter}`, `Ghi Có các TK: Tài khoản ${c.code}`, { group: 'Ghi Có các TK', label: `Tài khoản ${c.code}`, numeric: true })] : ['Giá hạch toán', 'Giá thực tế'].map(l => num(`${++letter}`, ['Ghi Có các TK', `Tài khoản ${c.code}`], l))))],
      rows, totals: [[null, 'Cộng', ...cells(k => sumOf(m.rows.map(r => r.amounts[k])))]] }],
    after: m.pending > 0 ? [`Còn ${m.pending} dòng xuất kho trong tháng chưa tính được giá nên chưa có trong bảng.`] : [], signDate: true, signers: [s('Người lập biểu'), s('Kế toán trưởng')] }
}

// ------------------------------------------------------------------ Lao động tiền lương

export interface PayrollPrint { sheet: { sourceId: string; sourceVersion: string; periodFrom: string; periodTo: string; postingDate: string; voucherNumber: string; voucherStatus: string }
  lines: { employeeId: string; employeeCode: string; employeeName: string; gross: string; socialInsurance: string; healthInsurance: string; unemploymentInsurance: string; personalIncomeTax: string; otherDeduction: string; net: string }[] }
/** Phần chi tiết đã chốt của bảng lương: hệ số, công, sản phẩm, phụ cấp, tạm ứng kỳ I. */
export interface PayrollDetail { values: Record<string, string | null | undefined>; lines: Record<string, string | null | undefined>[] }

/** Bảng thanh toán tiền lương 01-LĐTL. Chưa ghi phần chi tiết thì các cột lương sản phẩm, thời gian, phụ cấp, tạm ứng để trống, không tự suy ra. Cột 14 của mẫu để mở ("…") nên tách thành BHYT, BHTN và khoản khác. */
export function payrollForm({ sheet: p, lines }: PayrollPrint, d: PrintData, detail?: PayrollDetail | null): VoucherForm {
  const cut = 'Các khoản phải khấu trừ vào lương', pay = 'Kỳ II được lĩnh', oneMonth = p.periodFrom.slice(0, 7) === p.periodTo.slice(0, 7)
  const more = new Map(detail?.lines.map(l => [l.employee, l])), leave = `Nghỉ việc ngừng việc hưởng ${detail?.values.leavePercent ? formatMoney(detail.values.leavePercent) : '…'}% lương`
  /** Tạm ứng kỳ I đã nằm trong khoản khấu trừ khác thì tách ra cột 12, không trừ hai lần; chưa trừ thì trừ tiếp vào kỳ II. */
  const inside = detail?.values.advanceMode === 'other', early = (l: PayrollPrint['lines'][number]) => more.get(l.employeeId)?.advance ?? null
  const cuts = (l: PayrollPrint['lines'][number]) => [l.socialInsurance, l.healthInsurance, l.unemploymentInsurance, inside ? subMoney(l.otherDeduction, early(l) ?? '0') : l.otherDeduction, l.personalIncomeTax]
  const second = (l: PayrollPrint['lines'][number]) => (inside ? l.net : subMoney(l.net, early(l) ?? '0'))
  const money = (l: PayrollPrint['lines'][number]) => [l.gross, early(l), ...cuts(l), sum(cuts(l)), second(l)], net = sum(lines.map(second)), columns = lines.map(money)
  const DETAIL = ['grade', 'coefficient', 'pieceQty', 'pieceAmount', 'timeDays', 'timeAmount', 'leaveDays', 'leaveAmount', 'allowance', 'otherAllowance'], details = lines.map(l => DETAIL.map((k): Cell => more.get(l.employeeId)?.[k] ?? null))
  return { no: '01-LĐTL', title: 'BẢNG THANH TOÁN TIỀN LƯƠNG', stamp: notPosted(p.voucherStatus, STATUS_VI[p.voucherStatus]), date: oneMonth ? `Tháng ${formatMonth(p.periodFrom)}` : `Từ ngày ${formatDate(p.periodFrom)} đến ngày ${formatDate(p.periodTo)}`,
    refs: [kv('Số', `${p.sourceId}, phiên bản ${p.sourceVersion}`, true), blank(kv('Chứng từ ghi sổ', p.voucherNumber))], lines: [], unit: functionalUnit(d),
    tables: [{ name: 'Tiền lương', breakAt: 12, columns: [col('A', 'STT', NO), col('B', 'Họ và tên', { width: 30 }), col('1', 'Ngạch bậc lương hoặc cấp bậc chức vụ', { width: 12 }), col('2', 'Hệ số', { numeric: true, width: 8 }), num('3', 'Lương sản phẩm', 'Số SP'), num('4', 'Lương sản phẩm', 'Số tiền'), num('5', 'Lương thời gian', 'Số công'), num('6', 'Lương thời gian', 'Số tiền'),
      num('7', leave, 'Số công'), num('8', leave, 'Số tiền'), col('9', 'Phụ cấp thuộc quỹ lương', { numeric: true, width: 12 }), col('10', 'Phụ cấp khác', { numeric: true, width: 12 }), col('11', 'Tổng số', { numeric: true }), col('12', 'Tạm ứng kỳ I', { numeric: true, width: 12 }),
      num('13', cut, 'BHXH'), num('14a', cut, 'BHYT'), num('14b', cut, 'BHTN'), num('14c', cut, 'Khoản khác'), num('15', cut, 'Thuế TNCN phải nộp'), num('16', cut, 'Cộng khấu trừ'), num('17', pay, 'Số tiền'), col('C', 'Kỳ II được lĩnh: ký nhận', { group: pay, label: 'Ký nhận', width: 14 })].map(c => (c.numeric && !c.width ? { ...c, width: 14 } : c)),
      rows: lines.map((l, i) => [`${i + 1}`, `${l.employeeName} (${l.employeeCode})`, ...details[i], ...money(l).map(v => (v === '0' ? null : v)), null]),
      totals: [[null, 'Cộng', 'x', 'x', 'x', ...[3, 4, 5, 6, 7, 8, 9].map(i => (i === 4 || i === 6 ? 'x' : sumOf(details.map(r => r[i])))), ...(columns[0] ?? []).map((_, i) => sumOf(columns.map(c => c[i]))), 'x']] }],
    after: [kv('Tổng số tiền (viết bằng chữ)', amountInWords(net, functionalUnit(d)))],
    signers: [s('Người lập bảng'), s('Kế toán trưởng'), s('Giám đốc')] }
}

interface PayrollGroup { accountCode: string | null; name: string; gross: string; unionFee: string; socialInsurance: string; healthInsurance: string; unemploymentInsurance: string }
/** Số tổng của một bảng lương, không có tên người. */
export interface PayrollTotalsPrint { number: string; periodFrom: string; periodTo: string; voucherStatus: string; groups: PayrollGroup[]; /** Bảo hiểm trừ vào lương: Nợ phải trả người lao động. */ withheld: PayrollGroup; employeeInsurance: string; employerInsurance: string; unionFee: string }
const payrollHead = (p: PayrollTotalsPrint) => ({ stamp: notPosted(p.voucherStatus, STATUS_VI[p.voucherStatus]), refs: [kv('Số', p.number, true)], signDate: true, lines: [], after: [],
  date: p.periodFrom.slice(0, 7) === p.periodTo.slice(0, 7) ? `Tháng ${formatMonth(p.periodFrom)}` : `Từ ngày ${formatDate(p.periodFrom)} đến ngày ${formatDate(p.periodTo)}` })

/** Bảng kê trích nộp các khoản theo lương 07-LĐTL. Bảng lương nhận về không có mức lương đóng bảo hiểm và phần kinh phí công đoàn được giữ lại nên ba cột đó để trống. */
export function contributionForm(p: PayrollTotalsPrint, d: PrintData): VoucherForm {
  const ins = 'BHXH, BHYT, BHTN', part = [ins, 'Trong đó'], cells: Cell[] = [null, ...[addMoney([p.employeeInsurance, p.employerInsurance]), p.employerInsurance, p.employeeInsurance, p.unionFee].map(shown), null, null]
  return { ...payrollHead(p), no: '07-LĐTL', title: 'BẢNG KÊ TRÍCH NỘP CÁC KHOẢN THEO LƯƠNG', unit: functionalUnit(d),
    tables: [{ name: 'Trích nộp', columns: [col('A', 'STT', NO), col('B', 'Số tháng trích BHXH, BHYT, BHTN, KPCĐ', { width: 20 }), col('1', 'Tổng quỹ lương trích BHXH, BHYT, BHTN, KPCĐ', { numeric: true }), num('2', ins, 'Tổng số'), num('3', part, 'Trích vào chi phí'), num('4', part, 'Trừ vào lương'),
      num('5', 'KPCĐ', 'Tổng số'), num('6', 'KPCĐ', 'Số phải nộp công đoàn cấp trên'), num('7', 'KPCĐ', 'Số được để lại chi tại đơn vị')], rows: [['1', `Tháng ${formatMonth(p.periodTo)}`, ...cells]], totals: [[null, 'Cộng', ...cells]] }],
    signers: [s('Người lập bảng'), s('Kế toán trưởng'), s('Giám đốc')] }
}

/** Bảng phân bổ tiền lương và các khoản trích theo lương 08-LĐTL: Nợ chi phí theo bộ phận, Nợ phải trả người lao động (bảo hiểm trừ lương), Có 334 và 338. */
export function payrollAllocationForm(p: PayrollTotalsPrint, d: PrintData): VoucherForm {
  const top = 'Ghi Có Tài khoản', wage = [top, 'TK 334 - Phải trả người lao động'], other = [top, 'TK 338 - Phải trả, phải nộp khác']
  const line = (g: PayrollGroup): Cell[] => { const paid = addMoney([g.unionFee, g.socialInsurance, g.healthInsurance, g.unemploymentInsurance])
    return [`${g.accountCode ? `TK ${g.accountCode} - ` : ''}${g.name}`, shown(g.gross), null, shown(g.gross), ...[g.unionFee, g.socialInsurance, g.healthInsurance, g.unemploymentInsurance, paid].map(shown), null, shown(addMoney([g.gross, paid]))] }
  const rows = [...p.groups, ...(p.employeeInsurance === '0' ? [] : [p.withheld])].map((g, i): Cell[] => [`${i + 1}`, ...line(g)])
  return { ...payrollHead(p), no: '08-LĐTL', title: 'BẢNG PHÂN BỔ TIỀN LƯƠNG VÀ CÁC KHOẢN TRÍCH THEO LƯƠNG', unit: functionalUnit(d),
    tables: [{ name: 'Phân bổ lương', columns: [col('A', 'Số TT', NO), col('B', 'Đối tượng sử dụng (Ghi Nợ các Tài khoản)', { width: 36 }), num('1', wage, 'Lương'), num('2', wage, 'Các khoản khác'), num('3', wage, 'Cộng Có TK 334'),
      num('4', other, 'Kinh phí công đoàn'), num('5', other, 'Bảo hiểm xã hội'), num('6', other, 'Bảo hiểm y tế'), num('7', other, 'Bảo hiểm thất nghiệp'), num('8', other, 'Cộng Có TK 338 (3382, 3383, 3384, 3386)'), num('9', top, 'TK 335 Chi phí phải trả'), col('10', 'Tổng cộng', { numeric: true })],
      rows, totals: [[null, 'Cộng', ...Array.from({ length: 10 }, (_, i) => sumOf(rows.map(r => r[i + 2])))]] }],
    signers: [s('Người lập bảng'), s('Kế toán trưởng')] }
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
    lines: [blank(kv('Ban kiểm kê gồm', DOTS), 'Ban kiểm kê gồm:', ...board('Trưởng ban', 'Ủy viên', 'Ủy viên')), 'Đã kiểm kê TSCĐ, kết quả như sau:'],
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
    lines: [blank(kv('Căn cứ Quyết định số', `${BLANK} ngày …… tháng …… năm ……… của ${DOTS} về việc bàn giao TSCĐ`), `${DECISION} về việc bàn giao TSCĐ`), 'Ban giao nhận TSCĐ gồm:', blank(kv('- Đại diện bên giao', h.giver), `- Ông/Bà ${DOTS} chức vụ ……………… Đại diện bên giao`), blank(kv('- Đại diện bên nhận', h.receiver, true), `- Ông/Bà ${DOTS} chức vụ ……………… Đại diện bên nhận`), kv('Địa điểm giao nhận TSCĐ', DOTS), 'Xác nhận việc giao nhận TSCĐ như sau:'],
    tables: [{ name: 'Tài sản giao nhận', columns: [col('A', 'STT', NO), col('B', 'Tên, ký hiệu, quy cách (cấp hạng) TSCĐ', { width: 36 }), col('C', 'Số hiệu/Mã TSCĐ', { width: 14 }), col('D', 'Nước sản xuất (XD)', { width: 14 }), col('1', 'Năm sản xuất', { width: 10 }), col('2', 'Năm đưa vào sử dụng', { width: 10 }), col('3', 'Công suất (diện tích thiết kế)', { width: 16 }),
      num('4', price, 'Giá mua'), num('5', price, 'Chi phí vận chuyển'), num('6', price, 'Chi phí chạy thử'), num('7', price, '…'), num('8', price, 'Nguyên giá TSCĐ'), col('E', 'Tài liệu kỹ thuật kèm theo', { group: price, label: 'Tài liệu kỹ thuật kèm theo', width: 16 })],
      rows: [['1', p.specs ? `${h.card.name}, ${p.specs}` : h.card.name, h.card.code, p.origin, p.madeYear === null ? null : `${p.madeYear}`, h.card.inServiceDate.slice(0, 4), p.capacity, null, null, null, null, h.originalCost, null]],
      totals: [[null, 'Cộng', 'x', 'x', 'x', 'x', 'x', null, null, null, null, h.originalCost, 'x']] },
    { name: 'Dụng cụ, phụ tùng kèm theo', columns: [col('A', 'STT', NO), col('B', 'Tên, quy cách dụng cụ, phụ tùng', NAME), col('C', 'Đơn vị tính', UNIT), col('1', 'Số lượng', { numeric: true }), col('2', 'Giá trị', { numeric: true })],
      rows: parts.length ? parts.map((x, i) => [`${i + 1}`, x.name, x.unit, x.quantity, x.value]) : [[null, null, null, null, null]] }],
    after: h.note ? [kv('Ghi chú khi bàn giao', h.note)] : [],
    signers: [s('Giám đốc bên nhận', STAMP), s('Kế toán trưởng bên nhận'), s('Người nhận'), s('Người giao')] }
}

const costOf = (c: AssetCard) => (c.costs.length ? sum(c.costs.map(x => x.amount)) : null)
const nameOf = (c: AssetCard) => [c.name, c.profile.specs].filter(Boolean).join(', ')

/** Biên bản thanh lý TSCĐ 02-TSCĐ của thẻ đã ghi giảm. Chi phí thanh lý và giá trị thu hồi không gắn với thẻ nên để chấm. */
export function disposalForm(c: AssetCard, d: PrintData): VoucherForm {
  const own = functionalUnit(d), cost = costOf(c), wear = c.wear.at(-1)?.cumulative ?? '0', money = (v: string | null) => (v === null ? null : `${formatMoney(v)} ${own}`)
  const words = (label: string): FormLine => `${label}: ${DOTS} (viết bằng chữ): ${DOTS}`
  return { no: '02-TSCĐ', title: 'BIÊN BẢN THANH LÝ TSCĐ', date: c.disposalDate ? longDate(c.disposalDate) : HAND_DATE, refs: [kv('Số', c.disposalNumber || BLANK, true), ...accounts([], [])], tables: [], after: [], signDate: true,
    lines: [`${DECISION} về việc thanh lý tài sản cố định.`, 'I. Ban thanh lý TSCĐ gồm:', ...board('Trưởng ban', 'Ủy viên', 'Ủy viên'), 'II. Tiến hành thanh lý TSCĐ:', kv('- Tên, ký mã hiệu, qui cách (cấp hạng) TSCĐ', nameOf(c), true), kv('- Số hiệu TSCĐ/Mã TSCĐ', c.code),
      kv('- Năm sản xuất', c.profile.madeYear === null ? null : `${c.profile.madeYear}`), blank(kv('- Năm đưa vào sử dụng', `${c.inServiceDate.slice(0, 4)}. Số thẻ TSCĐ: ${c.code}`), `- Năm đưa vào sử dụng: ${DOTS} Số thẻ TSCĐ: ${DOTS}`),
      { label: '- Nguyên giá TSCĐ', value: money(cost) ?? DOTS, amount: cost ?? undefined }, { label: '- Giá trị hao mòn đã trích đến thời điểm thanh lý', value: money(wear)!, amount: wear }, { label: '- Giá trị còn lại của TSCĐ', value: money(cost === null ? null : subMoney(cost, wear)) ?? DOTS, amount: cost === null ? undefined : subMoney(cost, wear) },
      blank(kv('III. Kết luận của Ban thanh lý TSCĐ', c.disposalReason), 'III. Kết luận của Ban thanh lý TSCĐ:', DOTS, DOTS)],
    signers: [s('Trưởng Ban thanh lý')],
    tail: ['IV. Kết quả thanh lý TSCĐ:', words('- Chi phí thanh lý TSCĐ'), words('- Giá trị thu hồi'), blank(kv('- Đã ghi giảm sổ TSCĐ', c.disposalDate ? longDate(c.disposalDate).toLowerCase() : null), `- Đã ghi giảm sổ TSCĐ ${HAND_DATE.toLowerCase()}`)], tailSigners: [s('Giám đốc', STAMP), s('Kế toán trưởng')] }
}

export interface RepairPrint { number: string; description: string; solutionPlan: string | null; vendor: string | null; assignedTech: string | null; estimatedTotal: string; actualTotal: string; /** Thời điểm theo giờ UTC. */ startTime: string | null; endTime: string | null; note: string | null }
/** Biên bản bàn giao TSCĐ sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo hoàn thành 03-TSCĐ của một phiếu thi công. */
export function repairForm(r: RepairPrint, c: AssetCard, d: PrintData): VoucherForm {
  const from = localDay(r.startTime), to = localDay(r.endTime), what = 'sửa chữa, bảo dưỡng hoặc nâng cấp, cải tạo', hand = (iso: string | null) => (iso ? longDate(iso) : HAND_DATE).toLowerCase(), amounts = [shown(r.estimatedTotal), shown(r.actualTotal)]
  return { no: '03-TSCĐ', title: 'BIÊN BẢN BÀN GIAO TSCĐ SỬA CHỮA, BẢO DƯỠNG HOẶC NÂNG CẤP, CẢI TẠO HOÀN THÀNH', date: to ? longDate(to) : HAND_DATE, refs: [kv('Số', r.number, true), ...accounts([], [])], unit: functionalUnit(d),
    lines: [DECISION, 'Chúng tôi gồm:', blank(kv(`- Đơn vị ${what}`, [r.assignedTech, r.vendor].filter(Boolean).join(', ')), `- Ông/Bà ${DOTS} Chức vụ ……………… Đại diện ……………… đơn vị ${what}`), `- Ông/Bà ${DOTS} Chức vụ ……………… Đại diện ……………… đơn vị có TSCĐ`,
      `Đã kiểm nhận việc ${what} TSCĐ như sau:`, kv('- Tên, ký mã hiệu, quy cách (cấp hạng) TSCĐ', nameOf(c), true), blank(kv('- Số hiệu TSCĐ', `${c.code}. Số thẻ TSCĐ: ${c.code}`), `- Số hiệu TSCĐ: ${DOTS} Số thẻ TSCĐ: ${DOTS}`), kv('- Bộ phận quản lý, sử dụng', c.department),
      blank(kv(`- Thời gian ${what}`, `từ ${hand(from)} đến ${hand(to)}`), `- Thời gian ${what} từ ${hand(null)} đến ${hand(null)}`), `Các bộ phận ${what} gồm có:`],
    tables: [{ name: 'Bộ phận sửa chữa', columns: [col('A', `Tên bộ phận cần ${what}`, { width: 26 }), col('B', `Nội dung (mức độ) công việc ${what}`, { width: 36 }), col('1', 'Giá dự toán', { numeric: true }), col('2', 'Chi phí thực tế', { numeric: true }), col('3', `Kết quả kiểm tra sau ${what}`, { width: 24 })],
      rows: [[c.name, r.solutionPlan ?? r.description, ...amounts, null]], totals: [['Cộng', null, ...amounts, null]] }],
    after: [kv('Kết luận', r.note)], signers: [s('Đại diện đơn vị nhận'), s('Đại diện đơn vị giao')] }
}

interface DepreciationLine { cost: string; amount: string; parts: Record<string, string> }
export interface DepreciationPrint { from: string; to: string; /** false: tháng chưa chạy khấu hao. */ hasRun: boolean; columns: { key: string; code: string; name: string }[]; previous: DepreciationLine; increase: DepreciationLine; decrease: DepreciationLine; current: DepreciationLine }
export const DEPRECIATION_ROWS = ['I. Số khấu hao trích tháng trước', 'II. Số KH TSCĐ tăng trong tháng', 'III. Số KH TSCĐ giảm trong tháng', 'IV. Số KH trích tháng này (I + II - III)']

/** Bảng tính và phân bổ khấu hao TSCĐ 06-TSCĐ theo tháng: mỗi nơi chịu chi phí một cột. Tỷ lệ khấu hao khác nhau theo từng thẻ nên cột 1 để trống. */
export function depreciationForm(p: DepreciationPrint, d: PrintData): VoucherForm {
  const all = ['Nơi sử dụng', 'Toàn DN'], many = (code: string) => p.columns.filter(c => c.code === code).length > 1
  const cells = (r: DepreciationLine): Cell[] => [shown(r.cost), shown(r.amount), ...p.columns.map(c => (r.parts[c.key] == null ? null : shown(r.parts[c.key])))]
  return { no: '06-TSCĐ', title: 'BẢNG TÍNH VÀ PHÂN BỔ KHẤU HAO TSCĐ', stamp: p.hasRun ? undefined : 'THÁNG NÀY CHƯA CHẠY KHẤU HAO', date: `Tháng ${formatMonth(p.from)}`, refs: [kv('Số', BLANK)], lines: [], unit: functionalUnit(d),
    tables: [{ name: 'Khấu hao', columns: [col('A', 'STT', NO), col('B', 'Chỉ tiêu', { width: 34 }), col('1', 'Tỷ lệ khấu hao (%) hoặc thời gian sử dụng', { width: 14 }), num('2', all, 'Nguyên giá TSCĐ'), num('3', all, 'Số khấu hao'),
      ...p.columns.map((c, i) => (many(c.code) ? num(`${i + 4}`, `TK ${c.code}`, c.name) : col(`${i + 4}`, `TK ${c.code} ${c.name}`, { numeric: true })))],
      rows: [p.previous, p.increase, p.decrease, p.current].map((r, i) => [`${i + 1}`, DEPRECIATION_ROWS[i], null, ...cells(r)]), totals: [[null, 'Cộng', 'x', ...cells(p.current)]] }],
    after: [], signDate: true, signers: [s('Người lập bảng'), s('Kế toán trưởng')] }
}

// ------------------------------------------------------------------ Excel

const lineText = (l: FormLine) => (typeof l === 'string' ? l : `${l.label}: ${l.value}`)
/** Cùng một biểu mẫu, sắp cho trình ghi Excel. Phiếu không có bảng (thu, chi, tạm ứng) thì mỗi mục là một dòng, số tiền ở cột số. */
export function excelForm(f: VoucherForm, regime: string | null): { sheet: string; columns: Column[]; rows: Cell[][]; info: { title: string; subtitle: string; warnings: string[]; totals?: Cell[][]; sections: Section[]; after: string[]; tail: string[]; form?: string[]; department?: string } } {
  const [main, ...sections] = f.tables, refs = f.refs.map(lineText).join('. '), head = voucherHead(f.no, regime) ?? undefined
  const info = { title: f.title, warnings: f.stamp ? [f.stamp] : [], sections, after: [...f.after.map(lineText), ...(f.signDate ? [HAND_DATE] : [])], tail: [...(f.tail ?? []).map(lineText), ...(f.tailSigners ? [HAND_DATE, f.tailSigners.map(x => `${x.title} (${x.note.toLowerCase()})`).join('        ')] : [])], form: head, department: departmentLine(f.no, f.department) }, sheet = f.no ?? f.title
  if (main) return { sheet, columns: main.columns, rows: main.rows, info: { ...info, totals: main.totals, subtitle: [f.date, refs, ...f.lines.map(lineText), f.unit && `Đơn vị tính tiền: ${f.unit}`].filter(Boolean).join('\n') } }
  return { sheet, columns: [{ header: 'Nội dung', width: 32 }, { header: 'Ghi trên phiếu', width: 60 }, { header: 'Số tiền', numeric: true }], rows: f.lines.map(l => (typeof l === 'string' ? [l, null, null] : [l.label, l.value, l.amount])), info: { ...info, subtitle: [f.date, refs].filter(Boolean).join('\n') } }
}

export interface PurchaseRequestPrint { number: string; requestDate: string; neededDate: string; department: string | null; reason: string; status: string; createdByName: string | null; approvedByName: string | null
  lines: { lineNo: number; itemCode: string; itemName: string; unit: string; quantity: string; estimatedPrice: string | null; suggestedPartnerName: string | null; note: string | null }[] }
const REQUEST_STAMP: Record<string, string> = { Draft: 'NHÁP, CHƯA GỬI DUYỆT', Submitted: 'CHỜ DUYỆT', Cancelled: 'ĐÃ HỦY' }

/** Phiếu đề nghị mua vật tư, hàng hóa (DNMH): mẫu nội bộ, không có trong Phụ lục I. Thành tiền dự kiến = số lượng × đơn giá dự kiến, làm tròn theo số lẻ của đồng tiền hạch toán (VND: đồng); dòng không có giá thì để trống. */
export function purchaseRequestForm(r: PurchaseRequestPrint, d: PrintData): VoucherForm {
  const rows = r.lines.map((l): Cell[] => [`${l.lineNo}`, l.itemName, l.itemCode, l.unit, l.quantity, l.estimatedPrice, l.estimatedPrice === null ? null : mulMoney([l.quantity, l.estimatedPrice], d.functionalCurrencyDecimals), l.suggestedPartnerName, l.note])
  return { no: null, title: 'PHIẾU ĐỀ NGHỊ MUA VẬT TƯ, HÀNG HÓA', stamp: REQUEST_STAMP[r.status], date: longDate(r.requestDate), refs: [kv('Số', r.number, true)], unit: functionalUnit(d),
    lines: [kv('Bộ phận đề nghị', r.department), kv('Người đề nghị', r.createdByName), kv('Lý do đề nghị', r.reason), kv('Cần trước ngày', formatDate(r.neededDate))],
    tables: [{ name: 'Đề nghị mua', columns: [col('A', 'STT', NO), col('B', 'Tên vật tư, hàng hóa', NAME), col('C', 'Mã số', CODE), col('D', 'Đơn vị tính', UNIT), col('1', 'Số lượng', { numeric: true }),
      col('2', 'Đơn giá dự kiến', { numeric: true }), col('3', 'Thành tiền dự kiến', { numeric: true }), col('E', 'Nhà cung cấp gợi ý', { width: 24 }), col('F', 'Ghi chú', { width: 20 })],
      rows, totals: [[null, 'Cộng', 'x', 'x', 'x', 'x', sumOf(rows.map(x => x[6])), null, null]] }],
    after: [], signers: [s('Người đề nghị'), s('Trưởng bộ phận'), s('Người duyệt')] }
}
