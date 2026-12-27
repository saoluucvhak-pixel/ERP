import type { Voucher } from './api.ts'
import type { AssetCard } from './bookform.ts'
import type { Cell, Column, Section } from './cells.ts'
import type { PrintData } from './printdata.ts'
import { EMPTY_RECORD, FOREIGN_CASH_ROWS, RECORD_FORMS } from './recordforms.ts'
import { advanceRequestForm, advanceSettleForm, assetCountForm, BLANK, cashCountForm, contributionForm, depreciationForm, DEPRECIATION_ROWS, disposalForm, DOTS, expenseListForm, HAND_DATE, handoverForm, inspectionForm, materialForm, payrollAllocationForm, payrollForm, paymentRequestForm, receiptForm,
  repairForm, stockCountForm, stockForm, voucherForm, type FormLine, type VoucherForm } from './voucherform.ts'

/**
 * Mẫu trống của Phụ lục I Thông tư 99/2025/TT-BTC để in ra ghi tay.
 * Mỗi mẫu lấy chính hàm dựng mẫu có số liệu rồi bỏ số, nên cột, dòng cộng và chỗ ký không khai lại.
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

/** Mẫu lấy số từ chứng từ ghi nhận số liệu: dựng từ một chứng từ rỗng. */
const record = (no: string, rest: Rest = {}): Blank => d => emptied(RECORD_FORMS[no](EMPTY_RECORD, d), rest)

/** Đủ 33 mẫu của Phụ lục I, theo thứ tự của văn bản. */
export const BLANK_FORMS: Record<string, Blank> = {
  '01-LĐTL': d => emptied(payrollForm({ sheet: { sourceId: '', sourceVersion: '', periodFrom: DAY, periodTo: DAY, postingDate: DAY, voucherNumber: '', voucherStatus: 'Posted' }, lines: [] }, d), { rows: 6, date: MONTH, signDate: true, columns: payrollColumns }),
  '02-LĐTL': record('02-LĐTL', { rows: 8, date: 'Quý …… năm …………' }), '03-LĐTL': record('03-LĐTL', { rows: 6, date: MONTH }), '04-LĐTL': record('04-LĐTL', { date: '(Dùng cho thuê nhân công, thuê khoán việc)' }), '05-LĐTL': record('05-LĐTL'), '06-LĐTL': record('06-LĐTL'),
  '07-LĐTL': d => emptied(contributionForm(wages, d), { rows: 6, date: MONTH }),
  '08-LĐTL': d => emptied(payrollAllocationForm(wages, d), { rows: expenseRows(EXPENSES), date: MONTH }),
  '01-VT': d => emptied(stockForm(stock('Receipt'), { ...d, valuesHidden: false }), { rows: 8, signDate: true }),
  '02-VT': d => emptied(stockForm(stock('Issue'), { ...d, valuesHidden: false }), { rows: 8, signDate: true }),
  '03-VT': () => emptied(inspectionForm({ number: '', inspectionDate: DAY, inspector: '', conclusion: null, stockNumber: '', partnerName: '', lines: [] }), { rows: 6 }),
  '04-VT': record('04-VT', { rows: 10 }),
  '05-VT': d => emptied(stockCountForm({ warehouse: '', date: DAY, rows: [] }, d), { rows: 5, date: `Thời điểm kiểm kê: …… giờ ${HAND_DATE.toLowerCase()}`, signDate: true }),
  '06-VT': record('06-VT', { rows: 8 }),
  '07-VT': d => emptied(materialForm({ from: DAY, to: DAY, pending: 0, rows: [], columns: ['152', '153', '242'].map(code => ({ key: code, code, prepaid: code === '242' })) }, d), { rows: expenseRows([['621', 'Chi phí nguyên liệu, vật liệu trực tiếp'], ...EXPENSES.slice(1, 6)]), date: MONTH }),
  '01-BH': record('01-BH', { rows: 4 }), '02-BH': record('02-BH', { rows: 14, date: `Ngày lập thẻ: ${DOTS} Tờ số: ${BLANK}` }),
  '01-TT': d => emptied(voucherForm(voucher('CR'), paid(d, true)), { signDate: true }),
  '02-TT': d => emptied(voucherForm(voucher('CP'), paid(d, false)), { signDate: true }),
  '03-TT': d => emptied(advanceRequestForm(advance, d), {}),
  '04-TT': d => emptied(advanceSettleForm(advance, d), { rows: ADVANCE_ROWS }),
  '05-TT': d => emptied(paymentRequestForm({ number: '', requestedDate: DAY, amount: '0', description: '', beneficiaryName: null }, null, d), {}),
  '06-TT': d => emptied(receiptForm(voucher('CR'), paid(d, true)), {}),
  '07-TT': record('07-TT', { rows: 8, date: `(Đính kèm phiếu ${DOTS} ngày …… tháng …… năm ………)` }),
  '08a-TT': d => emptied(cashCountForm({ row: { number: '', cashAccountCode: '', countDate: DAY, status: '', countedTotal: '0', bookBalance: null, difference: null, note: null }, participants: null, lines: [] }, d), { rows: cashRows(5, ['x']), date: '(Dùng cho VNĐ)' }),
  '08b-TT': record('08b-TT', { rows: FOREIGN_CASH_ROWS, date: '(Dùng cho ngoại tệ, vàng tiền tệ)' }),
  '09-TT': d => emptied(expenseListForm(voucher('CP'), paid(d, false)), { rows: 10 }),
  '01-TSCĐ': d => emptied(handoverForm({ start: DAY, giver: null, receiver: '', note: null, originalCost: null, card }, d), { rows: 3 }),
  '02-TSCĐ': d => emptied(disposalForm(card, d), {}),
  '03-TSCĐ': d => emptied(repairForm({ number: '', description: '', solutionPlan: null, vendor: null, assignedTech: null, estimatedTotal: '0', actualTotal: '0', startTime: null, endTime: null, note: null }, card, d), { rows: 4 }),
  '04-TSCĐ': record('04-TSCĐ'),
  '05-TSCĐ': d => emptied(assetCountForm({ number: '', countDate: DAY, note: null, status: 'Completed', lines: [] }, d), { rows: 6, date: `Thời điểm kiểm kê: …… giờ ${HAND_DATE.toLowerCase()}`, signDate: true }),
  '06-TSCĐ': d => emptied(depreciationForm({ from: DAY, to: DAY, hasRun: true, columns: PLACES, previous: none, increase: none, decrease: none, current: none }, d), { rows: DEPRECIATION_ROWS.map((r, i) => [`${i + 1}`, r]), date: MONTH }),
}
/** Loại mẫu in của máy chủ: phiếu thu, chi dùng loại cash, phiếu kho dùng loại stock, các mẫu còn lại theo số hiệu. */
export const templateKind = (no: string) => (no === '01-TT' || no === '02-TT' ? 'cash' : no === '01-VT' || no === '02-VT' ? 'stock' : no)
/** Các mẫu in trống được của một dòng ở Danh mục bản in. */
export const blanksOf = (kind: string) => Object.keys(BLANK_FORMS).filter(no => templateKind(no) === kind)
