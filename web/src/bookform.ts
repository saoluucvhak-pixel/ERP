import type { Cell, Column } from './cells.ts'
import { addMoney, formatDate } from './money.ts'

/**
 * Mẫu sổ kế toán theo Phụ lục III Thông tư 99/2025/TT-BTC, chép theo hình mẫu ở Công báo số 1575+1576 (trang 41 đến 58) và phần giải thích ở số 1577+1578.
 * Chỉ sắp số máy chủ trả về vào đúng cột; cộng ở đây chỉ là gộp dòng, không có quy tắc kế toán.
 */
export interface LedgerRow { postingDate: string; documentDate: string; discountUntil: string | null; voucherType: string; voucherNumber: string; description: string | null; counterAccounts: string; debit: string; credit: string; runningBalance: string }
export interface Ledger { accountCode: string; accountName: string; openingBalance: string; rows: LedgerRow[]; totalDebit: string; totalCredit: string; closingBalance: string }
export interface PartnerRow { partnerId: string | null; partnerCode: string | null; partnerName: string | null; openingDebit: string; openingCredit: string; periodDebit: string; periodCredit: string; closingDebit: string; closingCredit: string }
export interface PartnerBalances { accountCode: string; accountName: string; rows: PartnerRow[] }
export interface StockRow { date: string; documentDate: string; documentNumber: string; description: string | null; counterAccount: string | null; unitCost: string | null; inQty: string; outQty: string; inValue: string | null; outValue: string | null
  value: string | null; balanceQty: string; balanceValue: string | null; documentId: string | null; lineNo: number }
export interface StockBook { warehouseCode: string; warehouseName: string; itemCode: string; itemName: string; unit: string; accountCode: string | null; accountName: string | null; openingQty: string; openingValue: string | null; rows: StockRow[]
  inQty: string; inValue: string; outQty: string; outValue: string; closingQty: string; closingValue: string | null; pendingRows: number }
export interface ItemRow { accountCode: string | null; accountName: string | null; itemCode: string; itemName: string; openingValue: string; inValue: string; outValue: string; closingValue: string; pendingOutQty: string }
/** Chế độ của năm chứa ngày cuối kỳ và nơi mở tài khoản tiền gửi. */
export interface BookHead { regime: string | null; bankPlace: string | null; bankAccountNo: string | null }

/** Một sổ đã sắp theo mẫu: màn hình, bản in và Excel cùng dùng. `source` là vị trí dòng gốc của từng dòng; null ở dòng số dư đầu kỳ. */
export interface Book { no: string | null; title: string; lines: string[]; columns: Column[]; rows: Cell[][]; totals: Cell[][]; warnings: string[]; source: (number | null)[] }

export type LedgerForm = 'S07-DN' | 'S07a-DN' | 'S08-DN' | 'S31-DN' | 'S38-DN'
export const ledgerForms: Record<LedgerForm, string> = {
  'S07-DN': 'Sổ quỹ tiền mặt', 'S07a-DN': 'Sổ kế toán chi tiết quỹ tiền mặt', 'S08-DN': 'Sổ tiền gửi không kỳ hạn',
  'S31-DN': 'Sổ chi tiết thanh toán với người mua (người bán)', 'S38-DN': 'Sổ chi tiết các tài khoản',
}
export type StockForm = 'S10-DN' | 'S12-DN'
export const stockForms: Record<StockForm, string> = { 'S10-DN': 'Sổ chi tiết vật liệu, dụng cụ (sản phẩm, hàng hóa)', 'S12-DN': 'Thẻ kho (Sổ kho)' }

export const BOOK_SIGNERS = [{ title: 'Người ghi sổ', note: 'Ký, họ tên' }, { title: 'Kế toán trưởng', note: 'Ký, họ tên' }, { title: 'Người đại diện theo pháp luật', note: 'Ký, họ tên, đóng dấu' }]
/** Hai dòng ở góc phải của mẫu; sổ của năm không theo Thông tư 99 thì không ghi ký hiệu mẫu. */
export const formLines = (no: string | null, regime: string | null | undefined) => (no && regime === 'TT99' ? [`Mẫu số ${no}`, '(Kèm theo Thông tư số 99/2025/TT-BTC ngày 27 tháng 10 năm 2025 của Bộ trưởng Bộ Tài chính)'] : null)

/** S06 và S11 là bảng lập cuối kỳ: hình mẫu không có dòng số trang, ngày mở sổ. S12 chỉ ghi số lượng nên không có đơn vị tiền. */
export const formParts = (form: string[]) => ({ pages: !/S(06|11)-DN$/.test(form[0]), money: !/S12-DN$/.test(form[0]) })

/** Cột của Bảng cân đối số phát sinh (S06-DN). */
export const trialBalanceColumns: Column[] = [{ header: 'Số hiệu tài khoản', letter: 'A', width: 14 }, { header: 'Tên tài khoản kế toán', letter: 'B', width: 40 },
  ...['Số dư đầu kỳ', 'Số phát sinh trong kỳ', 'Số dư cuối kỳ'].flatMap((g, i) => ['Nợ', 'Có'].map((l, k): Column => ({ header: `${g}: ${l.toLowerCase()}`, group: g, label: l, letter: `${i * 2 + k + 1}`, numeric: true })))]

export function suggestForm(a: { code: string; cashKind?: string | null } | undefined): LedgerForm {
  if (!a) return 'S38-DN'
  if (a.cashKind === 'Cash' || a.code.startsWith('111')) return 'S07a-DN'
  if (a.cashKind === 'Bank' || a.code.startsWith('112')) return 'S08-DN'
  return /^(131|331)/.test(a.code) ? 'S31-DN' : 'S38-DN'
}

const col = (letter: string, header: string, more: Partial<Column> = {}): Column => ({ letter, header, ...more })
const num = (letter: string, group: string, label: string, header = `${group}: ${label.toLowerCase()}`): Column => ({ letter, header, group, label, numeric: true })
const DATE = { width: 13 }, TEXT = { width: 40 }
const doc = (no: string, day: string) => [col(no, 'Số hiệu chứng từ', { group: 'Chứng từ', label: 'Số hiệu', width: 18 }), col(day, 'Ngày, tháng chứng từ', { group: 'Chứng từ', label: 'Ngày, tháng', ...DATE })]
const some = (v: string | null) => (v === '0' ? null : v)
/** Số dư có dấu (dương là dư Nợ) thành hai cột Nợ, Có. */
const sides = (v: string): [Cell, Cell] => (v.startsWith('-') ? [null, v.slice(1)] : [v, null])

export function ledgerBook(form: LedgerForm, d: Ledger, at: { partner: string; bankPlace: string | null; bankAccountNo: string | null; period: string }): Book {
  const account = `Tài khoản: ${d.accountCode} – ${d.accountName}`, base = { no: form, title: ledgerForms[form], source: [null, ...d.rows.map((_, i) => i)] }
  if (form === 'S07-DN' || form === 'S07a-DN') {
    const book = form === 'S07a-DN', group = book ? 'Số phát sinh' : 'Số tiền'
    const line = (cells: Cell[], counter: Cell, money: Cell[]) => [...cells, ...(book ? [counter] : []), ...money]
    return { ...base, lines: [account, at.period], warnings: at.partner ? [`Chỉ gồm các dòng của ${at.partner}, không phải toàn bộ quỹ.`] : [],
      columns: [col('A', 'Ngày, tháng ghi sổ', DATE), col('B', 'Ngày, tháng chứng từ', DATE), col('C', 'Số hiệu chứng từ thu', { group: 'Số hiệu chứng từ', label: 'Thu', width: 18 }), col('D', 'Số hiệu chứng từ chi', { group: 'Số hiệu chứng từ', label: 'Chi', width: 18 }),
        col('E', 'Diễn giải', TEXT), ...(book ? [col('F', 'TK đối ứng', { width: 14 })] : []), num('1', group, book ? 'Nợ' : 'Thu'), num('2', group, book ? 'Có' : 'Chi'), ...(book ? [col('3', 'Số tồn', { numeric: true })] : [num('3', group, 'Tồn')]), col('G', 'Ghi chú', { width: 14 })],
      rows: [line([null, null, null, null, 'Số tồn đầu kỳ'], null, [null, null, d.openingBalance, null]),
        ...d.rows.map((r, i) => { const inward = r.debit !== '0', last = book || d.rows[i + 1]?.postingDate !== r.postingDate
          return line([r.postingDate, r.documentDate, inward ? r.voucherNumber : null, inward ? null : r.voucherNumber, r.description], r.counterAccounts, [some(r.debit), some(r.credit), last ? r.runningBalance : null, null]) })],
      totals: [line([null, null, null, null, 'Cộng số phát sinh trong kỳ'], 'x', [d.totalDebit, d.totalCredit, 'x', 'x']), line([null, null, null, null, 'Số tồn cuối kỳ'], 'x', ['x', 'x', d.closingBalance, 'x'])] }
  }
  const lead = [col('A', 'Ngày, tháng ghi sổ', DATE), ...doc('B', 'C'), col('D', 'Diễn giải', TEXT)]
  const cells = (r: LedgerRow): Cell[] => [r.postingDate, r.voucherNumber, r.documentDate, r.description, r.counterAccounts], blank = [null, null, null]
  if (form === 'S08-DN') return { ...base, lines: [`Nơi mở tài khoản giao dịch: ${at.bankPlace ?? '………………'}`, `Số hiệu tài khoản tại nơi gửi: ${at.bankAccountNo ?? '………………'}`, at.period],
    warnings: [...(at.bankAccountNo ? [] : ['Chưa khai số tài khoản ngân hàng cho tài khoản này; khai ở Thiết lập, tab Tài khoản ngân hàng.']), ...(at.partner ? [`Chỉ gồm các dòng của ${at.partner}, không phải toàn bộ tài khoản.`] : [])],
    columns: [...lead, col('E', 'Tài khoản đối ứng', { width: 14 }), num('1', 'Số tiền', 'Thu (gửi vào)'), num('2', 'Số tiền', 'Chi (rút ra)'), num('3', 'Số tiền', 'Còn lại'), col('F', 'Ghi chú', { width: 14 })],
    rows: [[...blank, 'Số dư đầu kỳ', null, null, null, d.openingBalance, null], ...d.rows.map(r => [...cells(r), some(r.debit), some(r.credit), r.runningBalance, null])],
    totals: [[...blank, 'Cộng số phát sinh trong kỳ', 'x', d.totalDebit, d.totalCredit, 'x', 'x'], [...blank, 'Số dư cuối kỳ', 'x', 'x', 'x', d.closingBalance, 'x']] }

  const terms = form === 'S31-DN', n = terms ? 1 : 0, extra = (v: Cell) => (terms ? [v] : [])
  return { ...base, lines: [account, `Đối tượng: ${at.partner || 'tất cả'}`, at.period], warnings: terms && !at.partner ? ['Mẫu sổ này mở theo từng đối tượng. Chọn một đối tượng trước khi in để lưu.'] : [],
    columns: [...lead, col('E', 'TK đối ứng', { width: 14 }), ...(terms ? [col('1', 'Thời hạn được chiết khấu', DATE)] : []), num(`${1 + n}`, 'Số phát sinh', 'Nợ'), num(`${2 + n}`, 'Số phát sinh', 'Có'), num(`${3 + n}`, 'Số dư', 'Nợ'), num(`${4 + n}`, 'Số dư', 'Có')],
    rows: [[...blank, 'Số dư đầu kỳ', null, ...extra(null), null, null, ...sides(d.openingBalance)], ...d.rows.map(r => [...cells(r), ...extra(r.discountUntil), some(r.debit), some(r.credit), ...sides(r.runningBalance)])],
    totals: [[...blank, 'Cộng số phát sinh', 'x', ...extra('x'), d.totalDebit, d.totalCredit, 'x', 'x'], [...blank, 'Số dư cuối kỳ', 'x', ...extra('x'), 'x', 'x', ...sides(d.closingBalance)]] }
}

/** Bảng tổng hợp công nợ theo đối tượng. Phụ lục III không có mẫu cho bảng này nên không ghi ký hiệu. */
export function partnerBook(d: PartnerBalances, period: string): Book {
  const keys = ['openingDebit', 'openingCredit', 'periodDebit', 'periodCredit', 'closingDebit', 'closingCredit'] as const
  return { no: null, title: 'Bảng tổng hợp chi tiết theo đối tượng', lines: [`Tài khoản: ${d.accountCode} – ${d.accountName}`, period], warnings: [], source: d.rows.map((_, i) => i),
    columns: [{ header: 'STT', width: 7 }, { header: 'Mã', width: 16 }, { header: 'Đối tượng', width: 40 }, ...['Số dư đầu kỳ', 'Số phát sinh trong kỳ', 'Số dư cuối kỳ'].flatMap(g => ['Nợ', 'Có'].map(l => ({ header: `${g}: ${l.toLowerCase()}`, group: g, label: l, numeric: true })))],
    rows: d.rows.map((r, i) => [`${i + 1}`, r.partnerCode, r.partnerName ?? 'Không ghi đối tượng', ...keys.map(k => r[k])]),
    totals: [[null, null, 'Cộng', ...keys.map(k => addMoney(d.rows.map(r => r[k])))]] }
}

export function stockBook(form: StockForm, d: StockBook, period: string): Book {
  const item = `${d.itemCode} – ${d.itemName}`, store = `${d.warehouseCode} – ${d.warehouseName}`, base = { no: form, title: stockForms[form] }
  if (form === 'S12-DN') {
    const moves = d.rows.map((r, i) => ({ r, i })).filter(x => x.r.inQty !== '0' || x.r.outQty !== '0')
    return { ...base, warnings: [], source: [null, ...moves.map(x => x.i)], lines: [`Tên, nhãn hiệu, quy cách vật tư: ${d.itemName}`, `Đơn vị tính: ${d.unit}`, `Mã số: ${d.itemCode}`, `Kho: ${store}`, period],
      columns: [col('A', 'Số TT', { width: 7 }), col('B', 'Ngày, tháng', DATE), col('C', 'Số hiệu chứng từ nhập', { group: 'Số hiệu chứng từ', label: 'Nhập', width: 18 }), col('D', 'Số hiệu chứng từ xuất', { group: 'Số hiệu chứng từ', label: 'Xuất', width: 18 }), col('E', 'Diễn giải', TEXT),
        col('F', 'Ngày nhập, xuất', DATE), num('1', 'Số lượng', 'Nhập'), num('2', 'Số lượng', 'Xuất'), num('3', 'Số lượng', 'Tồn'), col('G', 'Ký xác nhận của kế toán', { width: 16 })],
      rows: [[null, null, null, null, 'Tồn đầu kỳ', null, null, null, d.openingQty, null], ...moves.map(({ r }, k) => { const inward = r.inQty !== '0'
        return [`${k + 1}`, r.documentDate, inward ? r.documentNumber : null, inward ? null : r.documentNumber, r.description, r.date, some(r.inQty), some(r.outQty), r.balanceQty, null] })],
      totals: [[null, null, null, null, 'Cộng cuối kỳ', 'x', d.inQty, d.outQty, d.closingQty, 'x']] }
  }
  const waits = (r: StockRow) => r.outQty !== '0' && r.outValue === null
  return { ...base, source: [null, ...d.rows.map((_, i) => i)], lines: [`Tài khoản: ${d.accountCode ? `${d.accountCode} – ${d.accountName}` : 'chưa khai'}. Tên kho: ${store}`, `Tên, quy cách: ${item}. Đơn vị tính: ${d.unit}`, period],
    warnings: d.pendingRows > 0 ? [`${d.pendingRows} dòng xuất chưa tính giá cuối tháng nên chưa có giá trị tồn.`] : [],
    columns: [...doc('A', 'B'), col('C', 'Diễn giải', TEXT), col('D', 'Tài khoản đối ứng', { width: 14 }), col('1', 'Đơn giá', { numeric: true }), num('2', 'Nhập', 'Số lượng'), num('3', 'Nhập', 'Thành tiền'), num('4', 'Xuất', 'Số lượng'), num('5', 'Xuất', 'Thành tiền'), num('6', 'Tồn', 'Số lượng'), num('7', 'Tồn', 'Thành tiền'), col('8', 'Ghi chú', { width: 16 })],
    rows: [[null, null, 'Số dư đầu kỳ', null, null, null, null, null, null, d.openingQty, d.openingValue, null],
      ...d.rows.map(r => [r.documentNumber, r.documentDate, r.description, r.counterAccount, r.unitCost, some(r.inQty), r.inValue, some(r.outQty), r.outValue, r.balanceQty, r.balanceValue, waits(r) ? 'Chờ tính giá' : null])],
    totals: [[null, null, 'Cộng', 'x', 'x', d.inQty, d.inValue, d.outQty, d.outValue, d.closingQty, d.closingValue, null]] }
}

/** S11: giá trị nhập, xuất, tồn từng vật tư của một tài khoản kho, gộp mọi kho. */
export function itemTotalsBook(all: ItemRow[], accountCode: string, period: string): Book {
  const rows = all.filter(r => r.accountCode === accountCode), codes = [...new Set(rows.map(r => r.itemCode))].sort(), keys = ['openingValue', 'inValue', 'outValue', 'closingValue'] as const
  const waiting = new Set(rows.filter(r => r.pendingOutQty !== '0').map(r => r.itemCode)).size
  return { no: 'S11-DN', title: 'Bảng tổng hợp chi tiết vật liệu, dụng cụ, sản phẩm, hàng hóa', source: codes.map((_, i) => i), lines: [`Tài khoản: ${accountCode} – ${rows[0]?.accountName ?? ''}`, period],
    warnings: waiting ? [`${waiting} vật tư còn phiếu xuất chưa tính giá cuối tháng, giá trị xuất chưa đủ.`] : [],
    columns: [col('A', 'STT', { width: 7 }), col('B', 'Tên, quy cách vật liệu, dụng cụ, sản phẩm, hàng hóa', TEXT), num('1', 'Số tiền', 'Tồn đầu kỳ'), num('2', 'Số tiền', 'Nhập trong kỳ'), num('3', 'Số tiền', 'Xuất trong kỳ'), num('4', 'Số tiền', 'Tồn cuối kỳ')],
    rows: codes.map((code, i) => { const own = rows.filter(r => r.itemCode === code); return [`${i + 1}`, `${code} – ${own[0].itemName}`, ...keys.map(k => addMoney(own.map(r => r[k])))] }),
    totals: [[null, 'Cộng', ...keys.map(k => addMoney(rows.map(r => r[k])))]] }
}

export const periodText = (from: string, to: string) => `Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`
