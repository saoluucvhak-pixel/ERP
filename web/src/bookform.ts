import type { Cell, Column, Section } from './cells.ts'
import { addMoney, formatDate, formatMoney, formatMonth, subMoney } from './money.ts'
import type { CostParts } from './handover.ts'

/**
 * Mẫu sổ kế toán theo Phụ lục III Thông tư 99/2025/TT-BTC, chép theo hình mẫu ở Công báo số 1575+1576 (trang 41 đến 58) và phần giải thích ở số 1577+1578.
 * Chỉ sắp số máy chủ trả về vào đúng cột; cộng ở đây chỉ là gộp dòng, không có quy tắc kế toán.
 */
export interface LedgerRow { postingDate: string; documentDate: string; discountUntil: string | null; voucherType: string; voucherNumber: string; description: string | null; counterAccounts: string; debit: string; credit: string; runningBalance: string
  /** Chỉ có khi sổ mở theo một loại ngoại tệ. */ foreignAmount?: string | null; exchangeRate?: string | null; runningForeign?: string | null }
export interface Ledger { accountCode: string; accountName: string; openingBalance: string; rows: LedgerRow[]; totalDebit: string; totalCredit: string; closingBalance: string
  openingForeign?: string | null; totalForeignDebit?: string | null; totalForeignCredit?: string | null; closingForeign?: string | null }
export interface PartnerRow { partnerId: string | null; partnerCode: string | null; partnerName: string | null; openingDebit: string; openingCredit: string; periodDebit: string; periodCredit: string; closingDebit: string; closingCredit: string }
export interface PartnerBalances { accountCode: string; accountName: string; rows: PartnerRow[] }
export interface StockRow { date: string; documentDate: string; documentNumber: string; description: string | null; counterAccount: string | null; unitCost: string | null; inQty: string; outQty: string; inValue: string | null; outValue: string | null
  value: string | null; balanceQty: string; balanceValue: string | null; documentId: string | null; lineNo: number }
export interface StockBook { warehouseCode: string; warehouseName: string; itemCode: string; itemName: string; unit: string; accountCode: string | null; accountName: string | null; openingQty: string; openingValue: string | null; rows: StockRow[]
  inQty: string; inValue: string; outQty: string; outValue: string; closingQty: string; closingValue: string | null; pendingRows: number }
export interface ItemRow { accountCode: string | null; accountName: string | null; itemCode: string; itemName: string; openingValue: string; inValue: string; outValue: string; closingValue: string; pendingOutQty: string }
/** Chế độ của năm chứa ngày cuối kỳ và nơi mở tài khoản tiền gửi. */
export interface BookHead { regime: string | null; bankPlace: string | null; bankAccountNo: string | null; currencies: string[] }
export interface FixedAssetRow { accountId: string; accountCode: string; accountName: string; code: string; name: string; specs: string | null; origin: string | null; inServiceDate: string; documentNumber: string; documentDate: string; cost: string
  yearlyRate: string | null; yearlyAmount: string | null; accumulatedAtDisposal: string | null; disposalNumber: string | null; disposalDate: string | null; disposalReason: string | null }
export interface FixedAssetBook { from: string; to: string; yearEnd: string; rows: FixedAssetRow[] }
export interface LocationRow { department: string; assetId: string; kind: 'FixedAsset' | 'Tool'; code: string; name: string; specs: string | null; unit: string | null; inNumber: string | null; inDate: string; quantity: string | null; unitPrice: string | null; amount: string
  outNumber: string | null; outDate: string | null; outReason: string | null; note: string | null }
export interface LocationBook { from: string; to: string; yearEnd: string; rows: LocationRow[]; unassigned: number }
export interface AssetPart { name: string; unit: string | null; quantity: string | null; value: string | null }
export interface AssetProfile { specs: string | null; origin: string | null; madeYear: number | null; capacity: string | null; handoverNo: string | null; handoverDate: string | null; suspendedOn: string | null; suspendReason: string | null; accessories: AssetPart[] | null
  warrantyUntil?: string | null; warrantyProvider?: string | null; warrantyNote?: string | null; taxOriginalCostCap?: string | null; taxUsefulLifeMonths?: number | null }
export interface AssetCard { code: string; name: string; inServiceDate: string; department: string | null; profile: AssetProfile; costs: { number: string; date: string; description: string | null; amount: string }[]; wear: { year: string; amount: string; cumulative: string }[]
  disposalNumber: string | null; disposalDate: string | null; disposalReason: string | null }
export interface LoanBook { code: string; description: string; accountCode: string; accountName: string; lenderCode: string; lenderName: string; currency: string | null; startDate: string; annualRatePercent: string | null; openingBalance: string; totalDebit: string; totalCredit: string; closingBalance: string
  rows: { postingDate: string; documentDate: string; voucherNumber: string; voucherId: string; description: string | null; counterAccounts: string; dueDate: string | null; debit: string; credit: string }[] }

/** Một sổ đã sắp theo mẫu: màn hình, bản in và Excel cùng dùng. `source` là vị trí dòng gốc của từng dòng; null ở dòng số dư đầu kỳ. */
export interface Book { no: string | null; title: string; lines: string[]; columns: Column[]; rows: Cell[][]; totals: Cell[][]; warnings: string[]; source: (number | null)[]
  /** Bảng phụ và các dòng chữ sau bảng, trước chỗ ký (thẻ tài sản cố định). */ sections?: Section[]; after?: string[] }

export type LedgerForm = 'S07-DN' | 'S07a-DN' | 'S08-DN' | 'S31-DN' | 'S38-DN'
export const ledgerForms: Record<LedgerForm, string> = {
  'S07-DN': 'Sổ quỹ tiền mặt', 'S07a-DN': 'Sổ kế toán chi tiết quỹ tiền mặt', 'S08-DN': 'Sổ tiền gửi không kỳ hạn',
  'S31-DN': 'Sổ chi tiết thanh toán với người mua (người bán)', 'S38-DN': 'Sổ chi tiết các tài khoản',
}
export type ForeignForm = 'S32-DN' | 'S33-DN'
export const foreignForms: Record<ForeignForm, string> = { 'S32-DN': 'Sổ chi tiết thanh toán với người mua (người bán) bằng ngoại tệ', 'S33-DN': 'Sổ theo dõi thanh toán bằng ngoại tệ' }
export type StockForm = 'S10-DN' | 'S12-DN'
export const stockForms: Record<StockForm, string> = { 'S10-DN': 'Sổ chi tiết vật liệu, dụng cụ (sản phẩm, hàng hóa)', 'S12-DN': 'Thẻ kho (Sổ kho)' }

export const BOOK_SIGNERS = [{ title: 'Người ghi sổ', note: 'Ký, họ tên' }, { title: 'Kế toán trưởng', note: 'Ký, họ tên' }, { title: 'Người đại diện theo pháp luật', note: 'Ký, họ tên, đóng dấu' }]
/** Hai dòng ở góc phải của mẫu; sổ của năm không theo Thông tư 99 thì không ghi ký hiệu mẫu. */
export const formLines = (no: string | null, regime: string | null | undefined) => (no && regime === 'TT99' ? [`Mẫu số ${no}`, '(Kèm theo Thông tư số 99/2025/TT-BTC ngày 27 tháng 10 năm 2025 của Bộ trưởng Bộ Tài chính)'] : null)

/** S06 và S11 là bảng lập cuối kỳ, S23 và S37 là thẻ: hình mẫu không có dòng số trang, ngày mở sổ. S12 chỉ ghi số lượng nên không có đơn vị tiền. */
export const formParts = (form: string[]) => ({ pages: !/S(06|11|23|37)-DN$/.test(form[0]), money: !/S12-DN$/.test(form[0]) })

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
const num = (letter: string, group: string | string[], label: string, header = `${[group].flat().join(', ')}: ${label.toLowerCase()}`): Column => ({ letter, header, group, label, numeric: true })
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

const some0 = (v: string | null | undefined, amount: string): Cell => (amount === '0' ? null : v ?? null)
/** Sổ công nợ bằng ngoại tệ (S32 cho người mua, người bán; S33 cho các tài khoản thanh toán khác). Dòng đánh giá lại chỉ có số quy đổi. */
export function foreignBook(form: ForeignForm, d: Ledger, at: { partner: string; currency: string; period: string }): Book {
  const terms = form === 'S32-DN', extra = (v: Cell) => (terms ? [v] : []), n = terms ? 1 : 0, trade = /^(131|331)/.test(d.accountCode)
  const pair = (g: string, side: string, from: number) => ['Ngoại tệ', 'Quy ra VNĐ'].map((l, i) => num(`${from + i + n}`, [g, side], l))
  const balance = (foreign: string | null | undefined, home: string): Cell[] => { const f = sides(foreign ?? '0'), h = sides(home); return [f[0], h[0], f[1], h[1]] }
  const blank = [null, null, null], none = [null, null, null, null], cross = ['x', 'x', 'x', 'x']
  return { no: form, title: foreignForms[form], source: [null, ...d.rows.map((_, i) => i)],
    lines: [`(Dùng cho ${terms ? 'TK: 131, 331' : 'các TK: 136, 138, 141, 244, 334, 336, 338, 344'})`, `Tài khoản: ${d.accountCode} – ${d.accountName}`, `Đối tượng: ${at.partner || 'tất cả'}`, `Loại ngoại tệ: ${at.currency}`, at.period],
    warnings: [...(at.partner ? [] : ['Mẫu sổ này mở theo từng đối tượng. Chọn một đối tượng trước khi in để lưu.']), ...(terms === trade || !/^\d/.test(d.accountCode) ? [] : [`Tài khoản ${d.accountCode} dùng mẫu ${trade ? 'S32-DN' : 'S33-DN'}.`])],
    columns: [col('A', 'Ngày, tháng ghi sổ', DATE), ...doc('B', 'C'), col('D', 'Diễn giải', TEXT), col('E', 'TK đối ứng', { width: 14 }), col('1', 'Tỷ giá hối đoái', { numeric: true }), ...(terms ? [col('2', 'Thời hạn được chiết khấu', DATE)] : []),
      ...pair('Số phát sinh', 'Nợ', 2), ...pair('Số phát sinh', 'Có', 4), ...pair('Số dư', 'Nợ', 6), ...pair('Số dư', 'Có', 8)],
    rows: [[...blank, 'Số dư đầu kỳ', null, null, ...extra(null), ...none, ...balance(d.openingForeign, d.openingBalance)],
      ...d.rows.map(r => [r.postingDate, r.voucherNumber, r.documentDate, r.description, r.counterAccounts, r.exchangeRate ?? null, ...extra(r.discountUntil), some0(r.foreignAmount, r.debit), some(r.debit), some0(r.foreignAmount, r.credit), some(r.credit), ...balance(r.runningForeign, r.runningBalance)])],
    totals: [[...blank, 'Cộng số phát sinh', 'x', 'x', ...extra('x'), d.totalForeignDebit, d.totalDebit, d.totalForeignCredit, d.totalCredit, ...cross], [...blank, 'Số dư cuối kỳ', 'x', 'x', ...extra('x'), ...cross, ...balance(d.closingForeign, d.closingBalance)]] }
}

/** S34: sổ của một khế ước vay. */
export function loanBook(d: LoanBook, period: string): Book {
  const blank = [null, null, null]
  return { no: 'S34-DN', title: 'Sổ chi tiết tiền vay', source: [null, ...d.rows.map((_, i) => i)], warnings: d.currency ? [`Khế ước bằng ${d.currency}: số tiền là số quy đổi khi ghi sổ, chưa gồm chênh lệch đánh giá lại cuối kỳ.`] : [],
    lines: ['(Dùng cho TK 341)', `Tài khoản: ${d.accountCode} – ${d.accountName}`, `Đối tượng cho vay: ${d.lenderCode} – ${d.lenderName}`, `Khế ước vay: ${d.description}. Số ${d.code} ngày ${formatDate(d.startDate)}`, `(Tỷ lệ lãi vay: ${d.annualRatePercent ? `${formatMoney(d.annualRatePercent)}%/năm` : DOTS})`, period],
    columns: [col('A', 'Ngày, tháng ghi sổ', DATE), ...doc('B', 'C'), col('D', 'Diễn giải', TEXT), col('E', 'TK đối ứng', { width: 14 }), col('G', 'Ngày đến hạn thanh toán', DATE), num('1', 'Số tiền', 'Nợ'), num('2', 'Số tiền', 'Có')],
    rows: [[...blank, 'Số dư đầu kỳ', null, null, ...sides(d.openingBalance)], ...d.rows.map(r => [r.postingDate, r.voucherNumber, r.documentDate, r.description, r.counterAccounts, r.dueDate, some(r.debit), some(r.credit)])],
    totals: [[...blank, 'Cộng số phát sinh', 'x', 'x', d.totalDebit, d.totalCredit], [...blank, 'Số dư cuối kỳ', 'x', 'x', ...sides(d.closingBalance)]] }
}

const DOTS = '………………'
const known = (v: string | number | null | undefined) => (v == null || v === '' ? DOTS : `${v}`)
const day = (v: string | null) => (v ? formatDate(v) : DOTS)
const named = (r: { name: string; specs: string | null }) => (r.specs ? `${r.name}, ${r.specs}` : r.name)
const total = (values: (string | null)[]) => addMoney(values.filter(v => v !== null))
/** Dòng "Năm" của sổ tài sản: năm dương lịch thì ghi số năm, năm tài chính khác thì ghi hai đầu; chưa hết năm thì nói rõ đến ngày nào. */
const yearText = (d: { from: string; to: string; yearEnd: string }) => `Năm: ${d.from.endsWith('-01-01') ? d.from.slice(0, 4) : `từ ngày ${formatDate(d.from)} đến ngày ${formatDate(d.yearEnd)}`}${d.to === d.yearEnd ? '' : ` (đến ngày ${formatDate(d.to)})`}`

/** S21: các tài sản cố định của một tài khoản nguyên giá (một loại tài sản). */
export function fixedAssetBook(d: FixedAssetBook, accountId: string): Book {
  const rows = d.rows.filter(r => r.accountId === accountId), varies = rows.filter(r => r.yearlyRate === null).length, UP = 'Ghi tăng TSCĐ', WEAR = 'Khấu hao TSCĐ', DOWN = 'Ghi giảm TSCĐ'
  return { no: 'S21-DN', title: 'Sổ tài sản cố định', source: rows.map((_, i) => i), lines: [yearText(d), `Loại tài sản: ${rows[0] ? `${rows[0].accountCode} – ${rows[0].accountName}` : DOTS}`],
    warnings: varies ? [`${varies} tài sản có mức khấu hao thay đổi theo từng năm: cột 3 ghi số đã khấu hao trong năm, cột 2 để trống.`] : [],
    columns: [col('A', 'Số TT', { width: 7 }), col('B', 'Số hiệu chứng từ tăng', { group: [UP, 'Chứng từ'], label: 'Số hiệu', width: 16 }), col('C', 'Ngày, tháng chứng từ tăng', { group: [UP, 'Chứng từ'], label: 'Ngày, tháng', ...DATE }), col('D', 'Tên, đặc điểm, ký hiệu TSCĐ', { group: UP, width: 34 }),
      col('E', 'Nước sản xuất', { group: UP, width: 14 }), col('G', 'Tháng năm đưa vào sử dụng', { group: UP, width: 12 }), col('H', 'Số hiệu TSCĐ', { group: UP, width: 14 }), col('1', 'Nguyên giá TSCĐ', { group: UP, numeric: true }),
      num('2', [WEAR, 'Khấu hao'], 'Tỷ lệ (%) khấu hao', 'Tỷ lệ (%) khấu hao năm'), num('3', [WEAR, 'Khấu hao'], 'Mức khấu hao', 'Mức khấu hao năm'), num('4', WEAR, 'Khấu hao đã tính đến khi ghi giảm TSCĐ', 'Khấu hao đã tính đến khi ghi giảm TSCĐ'),
      col('I', 'Số hiệu chứng từ giảm', { group: [DOWN, 'Chứng từ'], label: 'Số hiệu', width: 16 }), col('K', 'Ngày, tháng, năm chứng từ giảm', { group: [DOWN, 'Chứng từ'], label: 'Ngày, tháng, năm', ...DATE }), col('L', 'Lý do giảm TSCĐ', { group: DOWN, width: 20 })],
    rows: rows.map((r, i) => [`${i + 1}`, r.documentNumber, r.documentDate, named(r), r.origin, formatMonth(r.inServiceDate), r.code, r.cost, r.yearlyRate, r.yearlyAmount, r.accumulatedAtDisposal, r.disposalNumber, r.disposalDate, r.disposalReason]),
    totals: [[null, null, null, 'Cộng', 'x', 'x', 'x', total(rows.map(r => r.cost)), null, total(rows.map(r => r.yearlyAmount)), total(rows.map(r => r.accumulatedAtDisposal)), 'x', 'x', 'x']] }
}

/** S22: tài sản cố định, công cụ dụng cụ tại một nơi sử dụng. */
export function locationBook(d: LocationBook, department: string): Book {
  const rows = d.rows.filter(r => r.department === department), UP = 'Ghi tăng tài sản cố định và công cụ, dụng cụ', DOWN = 'Ghi giảm tài sản cố định và công cụ, dụng cụ'
  const noPaper = rows.filter(r => !r.inNumber || (r.outDate && !r.outNumber)).length, noQuantity = rows.filter(r => r.quantity === null).length
  return { no: 'S22-DN', title: 'Sổ theo dõi tài sản cố định và công cụ, dụng cụ tại nơi sử dụng', source: rows.map((_, i) => i), lines: [yearText(d), `Tên đơn vị (phòng, ban hoặc người sử dụng): ${department}`],
    warnings: [...(noPaper ? [`${noPaper} dòng chưa có số biên bản bàn giao, ghi tay khi in hoặc khai số ở lần bàn giao sau.`] : []), ...(noQuantity ? [`${noQuantity} dòng chưa có số lượng; khai ở nút Loại, thông tin của thẻ.`] : []),
      ...(d.unassigned ? [`${d.unassigned} tài sản, dụng cụ đang dùng chưa bàn giao cho nơi nào nên không có ở sổ nào.`] : [])],
    columns: [col('A', 'Số hiệu chứng từ tăng', { group: [UP, 'Chứng từ'], label: 'Số hiệu', width: 14 }), col('B', 'Ngày, tháng chứng từ tăng', { group: [UP, 'Chứng từ'], label: 'Ngày, tháng', ...DATE }), col('C', 'Tên, nhãn hiệu, quy cách tài sản cố định và công cụ, dụng cụ', { group: UP, width: 36 }), col('D', 'Đơn vị tính', { group: UP, width: 9 }),
      num('1', UP, 'Số lượng', 'Số lượng tăng'), num('2', UP, 'Đơn giá', 'Đơn giá'), num('3=1x2', UP, 'Số tiền', 'Số tiền tăng'),
      col('E', 'Số hiệu chứng từ giảm', { group: [DOWN, 'Chứng từ'], label: 'Số hiệu', width: 14 }), col('G', 'Ngày, tháng chứng từ giảm', { group: [DOWN, 'Chứng từ'], label: 'Ngày, tháng', ...DATE }), col('H', 'Lý do', { group: DOWN, width: 24 }), num('4', DOWN, 'Số lượng', 'Số lượng giảm'), num('5', DOWN, 'Số tiền', 'Số tiền giảm'), col('I', 'Ghi chú', { width: 16 })],
    rows: rows.map(r => [r.inNumber, r.inDate, `${r.code} – ${named(r)}`, r.unit, r.quantity, r.unitPrice, r.amount, r.outNumber, r.outDate, r.outReason, r.outDate ? r.quantity : null, r.outDate ? r.amount : null, r.note]), totals: [] }
}

/** S23: thẻ của một tài sản cố định. Ô chưa khai để dấu chấm cho người lập ghi tay. */
export function assetCardBook(d: AssetCard): Book {
  const p = d.profile, COST = 'Nguyên giá tài sản cố định', WEAR = 'Giá trị hao mòn tài sản cố định', parts = p.accessories ?? []
  return { no: 'S23-DN', title: 'Thẻ tài sản cố định', source: [], warnings: [], totals: [],
    lines: [`Số: ${DOTS}`, `Ngày …… tháng …… năm ………… lập thẻ`, `Căn cứ vào Biên bản giao nhận TSCĐ số ${known(p.handoverNo)} ngày ${day(p.handoverDate)}`, `Tên, ký mã hiệu, quy cách (cấp hạng) TSCĐ: ${named({ name: d.name, specs: p.specs })}. Số hiệu TSCĐ: ${d.code}`,
      `Nước sản xuất (xây dựng): ${known(p.origin)}. Năm sản xuất: ${known(p.madeYear)}`, `Bộ phận quản lý, sử dụng: ${known(d.department)}. Năm đưa vào sử dụng: ${d.inServiceDate.slice(0, 4)}`, `Công suất (diện tích thiết kế): ${known(p.capacity)}`,
      `Đình chỉ sử dụng TSCĐ ngày ${day(p.suspendedOn)}. Lý do đình chỉ: ${known(p.suspendReason)}`],
    columns: [col('A', 'Số hiệu chứng từ', { width: 16 }), col('B', 'Ngày, tháng, năm', { group: COST, ...DATE }), col('C', 'Diễn giải', { group: COST, width: 30 }), num('1', COST, 'Nguyên giá', 'Nguyên giá'), col('2', 'Năm', { group: WEAR, width: 14 }), num('3', WEAR, 'Giá trị hao mòn', 'Giá trị hao mòn'), num('4', WEAR, 'Cộng dồn', 'Cộng dồn')],
    rows: Array.from({ length: Math.max(d.costs.length, d.wear.length) }, (_, i) => { const c = d.costs[i], w = d.wear[i]; return [c?.number ?? null, c?.date ?? null, c?.description ?? null, c?.amount ?? null, w?.year ?? null, w?.amount ?? null, w?.cumulative ?? null] }),
    sections: [{ name: 'Dụng cụ phụ tùng kèm theo', columns: [col('A', 'Số TT', { width: 7 }), col('B', 'Tên, quy cách dụng cụ, phụ tùng', { width: 40 }), col('C', 'Đơn vị tính', { width: 12 }), col('1', 'Số lượng', { numeric: true }), col('2', 'Giá trị', { numeric: true })],
      rows: parts.length ? parts.map((x, i) => [`${i + 1}`, x.name, x.unit, x.quantity, x.value]) : [[null, null, null, null, null]] }],
    after: [`Ghi giảm TSCĐ chứng từ số: ${known(d.disposalNumber)} ngày ${day(d.disposalDate)}`, `Lý do giảm: ${known(d.disposalReason)}`] }
}

export interface JournalBook { from: string; to: string; yearStart: string; carriedDebit: string; carriedCredit: string; totalDebit: string; totalCredit: string
  rows: { rowNo: number; postingDate: string; documentDate: string; voucherType: string; voucherNumber: string; voucherId: string; lineNo: number; accountCode: string; partnerCode: string | null; debit: string; credit: string; description: string | null }[] }
export interface MainLedger { accountCode: string; accountName: string; from: string; to: string; yearStart: string; openingDebit: string; openingCredit: string; totalDebit: string; totalCredit: string; closingDebit: string; closingCredit: string
  quarterStart: string; quarterDebit: string; quarterCredit: string
  rows: { rowNo: number; postingDate: string; documentDate: string; voucherNumber: string; voucherId: string; description: string | null; counterAccounts: string; debit: string; credit: string }[] }

/** Sổ Nhật ký chung. Cột "Đã ghi Sổ Cái" đánh dấu mọi dòng, vì phần mềm ghi Nhật ký và Sổ Cái trong cùng một lần ghi sổ. */
export function journalBook(d: JournalBook): Book {
  const line = (text: string, mark: Cell, debit: Cell, credit: Cell): Cell[] => [null, null, null, text, mark, mark, mark, debit, credit]
  return { no: 'S03a-DN', title: 'Sổ Nhật ký chung', lines: [periodText(d.from, d.to)], warnings: [], source: [null, ...d.rows.map((_, i) => i)],
    columns: [col('A', 'Ngày, tháng ghi sổ', DATE), ...doc('B', 'C'), col('D', 'Diễn giải', TEXT), col('E', 'Đã ghi Sổ Cái', { width: 9 }), col('G', 'STT dòng', { width: 9 }), col('H', 'Số hiệu TK đối ứng', { width: 14 }), num('1', 'Số phát sinh', 'Nợ'), num('2', 'Số phát sinh', 'Có')],
    rows: [line('Số trang trước chuyển sang', null, d.carriedDebit, d.carriedCredit), ...d.rows.map(r => [r.postingDate, r.voucherNumber, r.documentDate, r.description, '✓', `${r.rowNo}`, r.accountCode, some(r.debit), some(r.credit)])],
    totals: [line('Cộng phát sinh trong kỳ', 'x', d.totalDebit, d.totalCredit), line('Cộng chuyển sang trang sau', 'x', addMoney([d.carriedDebit, d.totalDebit]), addMoney([d.carriedCredit, d.totalCredit]))] }
}

/** Sổ Cái, hình thức Nhật ký chung. Xem nhiều tháng thì thêm dòng cộng sau mỗi tháng; số trang Nhật ký chung để trống vì bản in chưa đánh số khi lập sổ. */
export function mainLedgerBook(d: MainLedger): Book {
  const oneMonth = d.from.slice(0, 7) === d.to.slice(0, 7), word = oneMonth ? 'tháng' : 'kỳ'
  const line = (text: string, debit: Cell, credit: Cell): Cell[] => [null, null, null, text, null, null, null, debit, credit]
  const rows: Cell[][] = [line(d.from === d.yearStart ? 'Số dư đầu năm' : `Số dư đầu ${word}`, some(d.openingDebit), some(d.openingCredit)), line(`Số phát sinh trong ${word}`, null, null)], source: Book['source'] = [null, null]
  let month: MainLedger['rows'] = []
  d.rows.forEach((r, i) => {
    rows.push([r.postingDate, r.voucherNumber, r.documentDate, r.description, null, `${r.rowNo}`, r.counterAccounts, some(r.debit), some(r.credit)]); source.push(i); month.push(r)
    if (oneMonth || d.rows[i + 1]?.postingDate.slice(0, 7) === r.postingDate.slice(0, 7)) return
    rows.push(line(`Cộng số phát sinh tháng ${formatMonth(r.postingDate)}`, addMoney(month.map(x => x.debit)), addMoney(month.map(x => x.credit)))); source.push(null); month = []
  })
  return { no: 'S03b-DN', title: 'Sổ Cái', lines: ['(Dùng cho hình thức kế toán Nhật ký chung)', periodText(d.from, d.to), `Tên tài khoản: ${d.accountName}`, `Số hiệu: ${d.accountCode}`], warnings: [], source, rows,
    columns: [col('A', 'Ngày, tháng ghi sổ', DATE), ...doc('B', 'C'), col('D', 'Diễn giải', TEXT), col('E', 'Nhật ký chung: trang số', { group: 'Nhật ký chung', label: 'Trang số', width: 9 }), col('G', 'Nhật ký chung: STT dòng', { group: 'Nhật ký chung', label: 'STT dòng', width: 9 }),
      col('H', 'Số hiệu TK đối ứng', { width: 14 }), num('1', 'Số tiền', 'Nợ'), num('2', 'Số tiền', 'Có')],
    totals: [line(`Cộng số phát sinh ${word}`, d.totalDebit, d.totalCredit), line(`Số dư cuối ${word}`, some(d.closingDebit), some(d.closingCredit)), line('Cộng lũy kế từ đầu quý', d.quarterDebit, d.quarterCredit)] }
}

export type SpecialKey = 'CashReceipts' | 'CashPayments' | 'Purchases' | 'Sales'
export interface SpecialAccount { accountId: string; code: string; name: string }
interface SpecialSum { main: string; amounts: string[]; other: string }
export interface SpecialForm { journal: SpecialKey; from: string; to: string; yearStart: string; account: SpecialAccount | null; columns: SpecialAccount[]; hasOther: boolean; choices: SpecialAccount[]; carried: SpecialSum; total: SpecialSum; leftOutCount: number; leftOutAmount: string; notMoney: string
  rows: { postingDate: string; documentDate: string; voucherNumber: string; voucherId: string; description: string; continued: boolean; main: string | null; amounts: (string | null)[]; other: string | null; otherAccount: string | null }[] }
/** `slots`: số cột tài khoản mở riêng của mẫu; `reverse`: bên ngược chiều với các cột đối ứng. */
export const SPECIAL: Record<SpecialKey, { no: string; title: string; slots: number; reverse: string }> = {
  CashReceipts: { no: 'S03a1-DN', title: 'Sổ Nhật ký thu tiền', slots: 4, reverse: 'Nợ' }, CashPayments: { no: 'S03a2-DN', title: 'Sổ Nhật ký chi tiền', slots: 4, reverse: 'Có' },
  Purchases: { no: 'S03a3-DN', title: 'Sổ Nhật ký mua hàng', slots: 2, reverse: 'Có' }, Sales: { no: 'S03a4-DN', title: 'Sổ Nhật ký bán hàng', slots: 3, reverse: 'Nợ' },
}

/** Sổ nhật ký đặc biệt. Máy chủ đã xếp bút toán vào sổ và chia cột; ở đây chỉ đặt vào đúng thứ tự cột của từng mẫu. */
export function specialBook(d: SpecialForm): Book {
  const { no, title, slots, reverse } = SPECIAL[d.journal], sales = d.journal === 'Sales', buying = d.journal === 'Purchases', own = slots - (sales && d.hasOther ? 1 : 0)
  // Cột tài khoản mở riêng: mẫu có sẵn số cột, cột chưa dùng để trống. Hai mẫu mua, bán in kèm tên tài khoản như mẫu.
  const opened = (group: string, first: number) => Array.from({ length: own }, (_, i) => { const a = d.columns[i], label = a ? (sales || buying ? `${a.code} ${a.name}` : a.code) : '…'; return num(`${first + i}`, group, label, a ? `${group}: ${label}` : `${group}: cột ${first + i} để trống`) })
  const amounts = (list: (string | null)[]): Cell[] => Array.from({ length: own }, (_, i) => some(list[i] ?? null))
  const put = (head: Cell[], main: Cell, list: (string | null)[], other: string | null, account: Cell): Cell[] =>
    buying ? [...head, ...amounts(list), account, some(other), main] : sales ? [...head, main, ...amounts(list), ...(d.hasOther ? [some(other)] : [])] : [...head, main, ...amounts(list), some(other), account]
  const line = (text: string, s: SpecialSum) => put([null, null, null, text], s.main, s.amounts, s.other, null), start = [col('A', 'Ngày, tháng ghi sổ', DATE), ...doc('B', 'C'), col('D', 'Diễn giải', TEXT)]
  const money = (side: string, counter: string) => { const group = `Ghi ${counter} các TK`, rest = [group, 'Tài khoản khác'], header = `Ghi ${side} TK ${d.account?.code ?? 'tiền'}`
    return [col('1', header, { numeric: true }), ...opened(group, 2), num('6', rest, 'Số tiền'), col('E', `${rest.join(', ')}: số hiệu`, { group: rest, label: 'Số hiệu', width: 14 })] }
  const debit = 'Tài khoản ghi Nợ', revenue = 'Ghi Có tài khoản doanh thu'
  const columns = [...start, ...(buying ? [...opened(debit, 1), col('E', `${debit}, tài khoản khác: số hiệu`, { group: [debit, 'Tài khoản khác'], label: 'Số hiệu', width: 14 }), num('3', [debit, 'Tài khoản khác'], 'Số tiền'), col('4', 'Phải trả người bán (ghi Có)', { numeric: true })]
    : sales ? [col('1', 'Phải thu từ người mua (ghi Nợ)', { numeric: true }), ...opened(revenue, 2), ...(d.hasOther ? [num('4', revenue, 'Doanh thu khác')] : [])] : d.journal === 'CashReceipts' ? money('Nợ', 'Có') : money('Có', 'Nợ'))]
  const minus = (v: string | null) => v?.startsWith('-') ?? false
  return { no, title, warnings: [], source: [null, ...d.rows.map((_, i) => i)], columns,
    lines: [periodText(d.from, d.to), ...(d.account ? [`Tài khoản: ${d.account.code} – ${d.account.name}`] : [])],
    rows: [line('Số trang trước chuyển sang', d.carried), ...d.rows.map(r => put(r.continued ? [null, null, null, null] : [r.postingDate, r.voucherNumber, r.documentDate, r.description], r.main, r.amounts, r.other, r.otherAccount && minus(r.other) ? `${r.otherAccount} (${reverse})` : r.otherAccount))],
    totals: [line('Cộng phát sinh trong kỳ', d.total), line('Cộng chuyển sang trang sau', { main: addMoney([d.carried.main, d.total.main]), amounts: d.total.amounts.map((a, i) => addMoney([a, d.carried.amounts[i]])), other: addMoney([d.carried.other, d.total.other]) })],
    after: [...(d.leftOutCount ? [`Không gồm ${d.leftOutCount} bút toán, số tiền ${formatMoney(d.leftOutAmount)}, đã ghi ở sổ nhật ký đặc biệt khác.`] : []), ...(sales ? ['Sổ ghi theo doanh thu, không gồm thuế GTGT và giá vốn của cùng chứng từ.'] : []),
      ...(d.notMoney !== '0' ? [`Phần không phải tiền ${d.journal === 'CashReceipts' ? 'thu' : 'chi'} của các bút toán trên (phí, chiết khấu…), số tiền ${formatMoney(d.notMoney)}, không ghi ở sổ này; xem ở Sổ Nhật ký chung.`] : []),
      ...(buying && d.rows.some(r => minus(r.other) || r.amounts.some(minus)) ? [`Số âm ở các cột đối ứng là số ghi bên ${reverse} của tài khoản đó.`] : [])] }
}

// ---------------------------------------------------------------- S35, S36, S37, S51, S52, S61, S62, S63

export interface SalesBook { itemCode: string; itemName: string; unit: string; from: string; to: string; totalQuantity: string; totalAmount: string; totalDeduction: string; netRevenue: string; cost: string | null; grossProfit: string | null; whyNoCost: string | null; bdmtRows: number; noItemRevenue: string; costAdjustment?: string
  rows: { postingDate: string; documentDate: string; documentNumber: string; voucherId: string; description: string; counterAccounts: string; quantity: string | null; unitPrice: string | null; amount: string | null; deduction: string | null }[] }
interface CostSum { total: string; amounts: string[] | null; other: string | null }
export interface CostBook { account: SpecialAccount; from: string; to: string; split: 'Child' | 'Counter'; columns: SpecialAccount[]; hasOther: boolean; opening: CostSum; totalDebit: CostSum; totalCredit: CostSum; closing: CostSum; choices: SpecialAccount[]; products: string[]
  rows: { postingDate: string; documentDate: string; voucherNumber: string; voucherId: string; description: string | null; counterAccounts: string; total: string; amounts: (string | null)[]; other: string | null }[] }
interface CardLine { total: string; amounts: string[] | null }
export interface CostCard { objectCode: string; objectName: string; itemCode: string; itemName: string; unit: string; periodStart: string; periodEnd: string; split: 'None' | 'Material' | 'Ratio'; columns: string[]; opening: CardLine; incurred: CardLine; output: CardLine; closing: CardLine; quantity: string; unitCost: string; notes: string[] }
export interface CapitalBook { from: string; to: string; accounts: SpecialAccount[]; opening: string[]; totalDecrease: string[]; totalIncrease: string[]; closing: string[]
  rows: { postingDate: string; documentDate: string; voucherNumber: string; voucherId: string; description: string | null; counterAccounts: string; decrease: string[]; increase: string[]; balance: string[] }[] }
export interface VatPayableBook { from: string; to: string; accounts: SpecialAccount[]; opening: string; totalPaid: string; totalPayable: string; closing: string
  rows: { postingDate: string; documentDate: string; voucherNumber: string; voucherId: string; description: string | null; paid: string; payable: string }[] }
export interface ConstructionProject { id: string; code: string; name: string; workItem: string | null; startedOn: string | null; completedOn: string | null; budget: string | null; rowVersion: number; spent: string; handedOver: string; remaining: CostParts; handedOverUnsplit: string }
export interface ConstructionBook { project: ConstructionProject; from: string; to: string; openingCost: CostParts; openingHandedOver: string; period: CostParts; periodHandedOver: string; quarterStart: string; quarter: CostParts; year: CostParts; sinceStart: CostParts; sinceStartHandedOver: string; unassigned: number
  rows: { postingDate: string; documentDate: string; voucherNumber: string; voucherId: string; description: string | null; counterAccounts: string; cost: CostParts; handedOver: string }[] }
export interface VatReliefBook { kind: 'Refund' | 'Exemption'; from: string; to: string; opening: string; totalGranted: string; totalSettled: string; closing: string; ledgerRefund: string | null
  rows: { id: string; entryDate: string; documentNo: string; documentDate: string; description: string; granted: string | null; settled: string | null }[] }

export type DetailForm = 'S35-DN' | 'S36-DN' | 'S37-DN' | 'S51-DN' | 'S52-DN' | 'S61-DN' | 'S62-DN' | 'S63-DN'
export const detailForms: Record<DetailForm, string> = {
  'S35-DN': 'Sổ chi tiết bán hàng', 'S36-DN': 'Sổ chi phí sản xuất, kinh doanh', 'S37-DN': 'Thẻ tính giá thành sản phẩm, dịch vụ', 'S51-DN': 'Sổ theo dõi chi tiết vốn đầu tư của chủ sở hữu (TK 411)', 'S52-DN': 'Sổ chi phí đầu tư xây dựng',
  'S61-DN': 'Sổ theo dõi thuế GTGT', 'S62-DN': 'Sổ chi tiết thuế GTGT được hoàn lại', 'S63-DN': 'Sổ chi tiết thuế GTGT được miễn giảm',
}

const upTo = (n: number) => Array.from({ length: n }, (_, i) => i)
const opened = [col('A', 'Ngày, tháng ghi sổ', DATE), ...doc('B', 'C'), col('D', 'Diễn giải', TEXT), col('E', 'Tài khoản đối ứng', { width: 14 })]
const detail = (form: DetailForm, more: Omit<Book, 'no' | 'title' | 'warnings'>): Book => ({ no: form, title: detailForms[form], warnings: [], ...more })

/** S35. Cột Thuế để trống vì doanh thu ghi trên hóa đơn đã không gồm thuế GTGT. */
export function salesDetailBook(d: SalesBook): Book {
  const line = (text: string, ...amounts: Cell[]): Cell[] => [null, null, null, text, null, ...amounts], one = (text: string, v: string | null) => line(text, null, null, v, null, null)
  return detail('S35-DN', { lines: [`Tên sản phẩm (hàng hóa, dịch vụ, bất động sản đầu tư): ${d.itemCode} – ${d.itemName}`, periodText(d.from, d.to)], source: d.rows.map((_, i) => i),
    columns: [...opened, num('1', 'Doanh thu', 'Số lượng'), num('2', 'Doanh thu', 'Đơn giá'), num('3', 'Doanh thu', 'Thành tiền'), num('4', 'Các khoản tính trừ', 'Thuế'), num('5', 'Các khoản tính trừ', 'Các khoản chiết khấu thương mại, giảm giá hàng bán, hàng bán bị trả lại')],
    rows: d.rows.map(r => [r.postingDate, r.documentNumber, r.documentDate, r.description, r.counterAccounts, r.quantity, r.unitPrice, r.amount, null, r.deduction]),
    totals: [line('Cộng số phát sinh', some(d.totalQuantity), null, d.totalAmount, null, some(d.totalDeduction)), one('- Doanh thu thuần', d.netRevenue), one('- Giá vốn hàng bán', d.cost), one('- Lãi gộp', d.grossProfit)],
    after: [`Doanh thu không gồm thuế GTGT.${d.bdmtRows ? ` Số lượng tính theo BDMT ở ${d.bdmtRows} dòng.` : ` Đơn vị tính: ${d.unit}.`}`,
      ...(d.costAdjustment && d.costAdjustment !== '0' ? [`Giá vốn hàng bán gồm ${formatMoney(d.costAdjustment)} điều chỉnh sau khi bán (chi phí mua phân bổ, chênh lệch giá mua của hàng đã xuất), tính theo ngày chứng từ điều chỉnh.`] : [])] })
}

/** S36. Bảy cột "Chia ra" là tài khoản con hoặc tài khoản đối ứng; nhiều hơn thì cột cuối gộp phần còn lại. */
export function costDetailBook(d: CostBook): Book {
  const debit = `Ghi Nợ Tài khoản ${d.account.code}`, group = [debit, 'Chia ra'], own = d.hasOther ? 6 : 7
  const parts = (list: (string | null)[] | null, other: string | null): Cell[] => [...upTo(own).map(i => some(list?.[i] ?? null)), ...(d.hasOther ? [some(other)] : [])]
  const line = (text: string, s: CostSum): Cell[] => [null, null, null, text, null, s.total, ...parts(s.amounts, s.other)]
  return detail('S36-DN', { lines: ['(Dùng cho các TK 621, 622, 623, 627, 154, 641, 642, 242, 335, 632)', `- Tài khoản: ${d.account.code} – ${d.account.name}`, `- Tên phân xưởng: ${DOTS}`, `- Tên sản phẩm, dịch vụ: ${d.products.join('; ') || DOTS}`, periodText(d.from, d.to)],
    columns: [...opened, num('1', debit, 'Tổng số tiền'), ...upTo(own).map(i => { const a = d.columns[i], label = a ? `${a.code} ${a.name}` : '…'; return num(`${i + 2}`, group, label, a ? `Chia ra: ${label}` : `Chia ra: cột ${i + 2} để trống`) }), ...(d.hasOther ? [num('8', group, 'Khác', 'Chia ra: khác')] : [])],
    source: [null, null, ...d.rows.map((_, i) => i)],
    rows: [line('- Số dư đầu kỳ', d.opening), [null, null, null, '- Số phát sinh trong kỳ', null, null, ...parts(null, null)], ...d.rows.map((r): Cell[] => [r.postingDate, r.voucherNumber, r.documentDate, r.description, r.counterAccounts, r.total, ...parts(r.amounts, r.other)])],
    totals: [line('- Cộng số phát sinh trong kỳ', d.totalDebit), line(`- Ghi Có TK ${d.account.code}`, d.totalCredit), line('- Số dư cuối kỳ', d.closing)],
    after: d.split === 'Counter' ? ['Các cột chia theo tài khoản đối ứng; số dư và phần ghi Có chỉ có tổng.'] : [] })
}

/** S37. Mẫu là thẻ: không có số trang, ngày mở sổ. */
export function costCardBook(d: CostCard): Book {
  const month = d.periodStart.slice(0, 7) === d.periodEnd.slice(0, 7)
  const line = (text: string, s: CardLine): Cell[] => [text, s.total, ...upTo(8).map(i => some(s.amounts?.[i] ?? null))]
  return detail('S37-DN', { lines: [month ? `Tháng ${formatMonth(d.periodStart)}` : periodText(d.periodStart, d.periodEnd), `Tên sản phẩm, dịch vụ: ${d.itemCode} – ${d.itemName} (${d.objectCode})`],
    columns: [col('A', 'Chỉ tiêu', TEXT), num('1', [], 'Tổng số tiền', 'Tổng số tiền'), ...upTo(8).map(i => num(`${i + 2}`, 'Chia ra theo khoản mục', d.columns[i] ?? '…', d.columns[i] ?? `Chia ra theo khoản mục: cột ${i + 2} để trống`))],
    rows: [line('1. Chi phí SXKD dở dang đầu kỳ', d.opening), line('2. Chi phí SXKD phát sinh trong kỳ', d.incurred), line('3. Giá thành sản phẩm, dịch vụ trong kỳ', d.output), line('4. Chi phí SXKD dở dang cuối kỳ', d.closing)], source: [null, null, null, null], totals: [],
    after: [`Số lượng hoàn thành: ${formatMoney(d.quantity)} ${d.unit}. Giá thành đơn vị: ${formatMoney(d.unitCost)}.`, ...(d.split === 'Material' ? ['Dở dang tính theo chi phí nguyên liệu, vật liệu.'] : d.split === 'Ratio' ? ['Dở dang chia theo tỷ lệ chi phí từng khoản mục.'] : [])] })
}

const CAPITAL = ['Vốn góp', 'Thặng dư vốn', 'Quyền chọn chuyển đổi trái phiếu', 'Vốn khác'], NO_AMOUNT: Cell[] = [null, null, null, null]
export function capitalBook(d: CapitalBook): Book {
  const four = (first: number, group: string | string[]) => CAPITAL.map((c, i) => num(`${first + i}`, group, c)), line = (text: string, e: Cell, amounts: Cell[]): Cell[] => [null, null, null, text, e, ...amounts]
  return detail('S51-DN', { lines: [periodText(d.from, d.to)], columns: [...opened, ...four(1, ['Số phát sinh', 'Nợ (giảm)']), ...four(5, ['Số phát sinh', 'Có (tăng)']), ...four(9, 'Số dư')], source: [null, null, ...d.rows.map((_, i) => i)],
    rows: [line('- Số dư đầu kỳ', null, [...NO_AMOUNT, ...NO_AMOUNT, ...d.opening]), line('- Số phát sinh trong kỳ', null, [...NO_AMOUNT, ...NO_AMOUNT, ...NO_AMOUNT]),
      ...d.rows.map((r): Cell[] => [r.postingDate, r.voucherNumber, r.documentDate, r.description, r.counterAccounts, ...r.decrease.map(some), ...r.increase.map(some), ...r.balance])],
    totals: [line('- Cộng số phát sinh', 'x', [...d.totalDecrease, ...d.totalIncrease, ...NO_AMOUNT]), line('- Số dư cuối kỳ', null, [...NO_AMOUNT, ...NO_AMOUNT, ...d.closing])] })
}

/** S52. Giảm chi phí là số âm; bàn giao, quyết toán không phải chi phí phát sinh nên ghi ở cột ghi chú và chỉ trừ vào số dư, vì sổ cái không cho biết nó giảm nội dung chi phí nào. */
export function constructionBook(d: ConstructionBook): Book {
  const p = d.project, cost = 'Nội dung chi phí', gear = [cost, 'Thiết bị']
  const parts = (c: CostParts): Cell[] => [some(c.building), some(addMoney([c.toInstall, c.ready, c.tools])), some(c.toInstall), some(c.ready), some(c.tools), some(c.other)]
  const line = (text: string, c: CostParts): Cell[] => [null, null, null, text, null, c.total, ...parts(c), null]
  const balance = (text: string, c: CostParts, handed: string): Cell[] => (handed === '0' ? line(text, c) : [null, null, null, text, null, subMoney(c.total, handed), null, null, null, null, null, null, `Đã trừ bàn giao, quyết toán ${formatMoney(handed)}`])
  const day = (v: string | null) => (v ? formatDate(v) : DOTS)
  return detail('S52-DN', { lines: ['Tài khoản 241 - Xây dựng cơ bản dở dang', periodText(d.from, d.to), `Dự án: ${p.code} – ${p.name}`, `Công trình (HMCT): ${p.workItem ?? DOTS}`, `Khởi công: ${day(p.startedOn)}`, `Hoàn thành: ${day(p.completedOn)}`, `Tổng dự toán: ${p.budget ? formatMoney(p.budget) : DOTS}`],
    columns: [...opened, col('1', 'Tổng số phát sinh', { numeric: true }), num('2', cost, 'Xây lắp'), num('3', gear, 'Tổng số'), num('4', gear, 'TB cần lắp'), num('5', gear, 'TB không cần lắp'), num('6', gear, 'Công cụ, dụng cụ'), num('7', cost, 'Khác'), col('F', 'Ghi chú', { width: 24 })], source: [null, null, ...d.rows.map((_, i) => i)],
    rows: [balance('1 - Số dư đầu kỳ', d.openingCost, d.openingHandedOver), [null, null, null, '2 - Số phát sinh trong kỳ', null, null, null, null, null, null, null, null, null],
      ...d.rows.map((r): Cell[] => [r.postingDate, r.voucherNumber, r.documentDate, r.description, r.counterAccounts, some(r.cost.total), ...parts(r.cost), r.handedOver === '0' ? null : `Bàn giao, quyết toán ${formatMoney(r.handedOver)}`])],
    totals: [line('Cộng số phát sinh', d.period), balance('3 - Số dư cuối kỳ', d.sinceStart, d.sinceStartHandedOver), line('4 - Cộng lũy kế phát sinh quý', d.quarter), line('5 - Cộng lũy kế phát sinh từ đầu năm', d.year), line('6 - Cộng lũy kế phát sinh từ khởi công', d.sinceStart)] })
}

/** S61, S62, S63: chứng từ, diễn giải và hai cột tiền thuế. `at` là cột ghi số dư. */
function taxBook(form: DetailForm, heads: [string, string], at: 0 | 1, period: [string, string], opening: string, rows: Cell[][], total: [string, string], closing: string, lines: string[], after: string[]): Book {
  const line = (text: string, ...two: Cell[]): Cell[] => [null, null, text, ...two], balance = (text: string, v: string) => line(text, ...(at === 0 ? [v, null] : [null, v]))
  return detail(form, { lines: [periodText(...period), ...lines], source: [null, null, ...rows.map((_, i) => i)], after, columns: [...doc('A', 'B'), col('C', 'Diễn giải', TEXT), ...heads.map((h, i) => col(`${i + 1}`, h, { numeric: true }))],
    rows: [balance('Số dư đầu kỳ', opening), line('Số phát sinh trong kỳ', null, null), ...rows], totals: [line('Cộng số phát sinh', ...total), balance('Số dư cuối kỳ', closing)] })
}
export const vatPayableBook = (d: VatPayableBook) => taxBook('S61-DN', ['Số tiền thuế GTGT đã nộp', 'Số tiền thuế GTGT phải nộp'], 1, [d.from, d.to], d.opening, d.rows.map(r => [r.voucherNumber, r.documentDate, r.description, some(r.paid), some(r.payable)]), [d.totalPaid, d.totalPayable], d.closing,
  [`Tài khoản: ${d.accounts.map(a => a.code).join(', ')}`], ['Ghi chú: Sổ này áp dụng cho các doanh nghiệp tính thuế GTGT phải nộp theo phương pháp trực tiếp.'])
export const vatReliefBook = (d: VatReliefBook) => { const word = d.kind === 'Refund' ? 'hoàn lại' : 'miễn giảm'
  return taxBook(d.kind === 'Refund' ? 'S62-DN' : 'S63-DN', [`Số thuế GTGT được ${word}`, `Số thuế GTGT đã ${word}`], 0, [d.from, d.to], d.opening, d.rows.map(r => [r.documentNo, r.documentDate, r.description, r.granted, r.settled]), [d.totalGranted, d.totalSettled], d.closing, [], []) }
