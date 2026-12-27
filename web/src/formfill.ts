import type { Voucher } from './api.ts'
import type { AssetCard } from './bookform.ts'
import type { Cell } from './cells.ts'
import { addMoney, amountInWords, formatDate, formatMoney, subMoney } from './money.ts'
import { DEPRECIATION_ROWS, depreciationColumns, materialColumns, totalRow, voucherForm, type FormFill, type FormTable } from './voucherforms.ts'

/**
 * Đưa số liệu đã có vào mẫu chứng từ Phụ lục I. Chỉ sắp xếp, không tính số kế toán mới.
 * Ô phần mềm không có số liệu thì để trống cho người dùng ghi tay, không điền 0.
 */
export interface Filled extends FormFill { /** Đóng dấu khi chứng từ chưa xong. */ stamp?: string; /** Câu báo in trước chỗ ký. */ warn?: string }
const tableOf = (no: string, key: string) => voucherForm(no).parts.find((p): p is FormTable => typeof p !== 'string' && p.key === key)!
const money = (v: string | null | undefined, unit = 'đồng') => (v == null ? null : `${formatMoney(v)} ${unit}`)
const words = (v: string | null | undefined, unit = 'đồng') => (v == null || v.startsWith('-') ? null : amountInWords(v, unit))
const abs = (v: string) => (v.startsWith('-') ? v.slice(1) : v)
const sum = (list: (string | null | undefined)[]) => { const have = list.filter((v): v is string => v != null && v !== ''); return have.length ? addMoney(have) : null }

/** part / whole của `total`, làm tròn nửa lên ở `scale` chữ số; null khi mẫu số bằng 0. */
export function shareOf(total: string, part: string, whole: string, scale = 0): string | null {
  const read = (v: string) => { const [i, f = ''] = abs(v).split('.'); return { n: BigInt(i + f) * (v.startsWith('-') ? -1n : 1n), d: f.length } }
  const [t, p, w] = [read(total), read(part), read(whole)]
  if (w.n === 0n) return null
  let top = t.n * p.n * 10n ** BigInt(w.d + scale), low = w.n * 10n ** BigInt(t.d + p.d)
  if (low < 0n) { top = -top; low = -low }
  const neg = top < 0n, q = ((neg ? -top : top) * 2n + low) / (low * 2n), s = q.toString().padStart(scale + 1, '0')
  const text = scale ? `${s.slice(0, -scale)}.${s.slice(-scale)}`.replace(/\.?0+$/, '') : s
  return neg && q !== 0n ? `-${text}` : text
}

// ---------------------------------------------------------------- tiền

export interface CashFacts { amount: string; unit: string; foreign: { amount: string; unit: string; currency: string; rate: string | null } | null; mainCodes: string[]; otherCodes: string[]; who: string | null; address: string | null; attached: number | null }
/** 01-TT, 02-TT, 06-TT: tiền thật vào ra. Ngoại tệ thì ghi nguyên tệ, tỷ giá và số quy đổi ở cuối phiếu. */
export function cashFill(v: Pick<Voucher, 'number' | 'voucherDate' | 'postingDate' | 'description'>, f: CashFacts, receipt: boolean): Filled {
  const [amount, unit, shown] = f.foreign ? [f.foreign.amount, f.foreign.unit, f.foreign.currency] : [f.amount, f.unit, f.unit]
  const main = f.mainCodes.join(', '), other = f.otherCodes.join(', ')
  return { date: v.voucherDate, head: { so: v.number, no: receipt ? main : other, co: receipt ? other : main },
    values: { nguoi: f.who, diachi: f.address, lydo: v.description, sotien: money(amount, shown), bangchu: words(amount, unit), kemtheo: f.attached == null ? null : `${f.attached}`, tygia: f.foreign?.rate ? formatMoney(f.foreign.rate) : null, quydoi: f.foreign ? money(f.amount, f.unit) : null },
    warn: v.postingDate !== v.voucherDate ? `Ghi sổ ngày ${formatDate(v.postingDate)}.` : undefined }
}

export interface ExpenseLine { side: 'D' | 'C'; amount: string; cash: boolean; description: string | null }
/** 09-TT: các khoản của phiếu chi. Dòng ghi Có không phải tiền (chiết khấu, thuế giữ lại) là số trừ, nên cộng lại đúng bằng tiền chi. */
export function expenseFill(v: Pick<Voucher, 'number' | 'voucherDate' | 'description'>, lines: ExpenseLine[], who: string | null, unit: string, attached: number | null): Filled {
  const rows = lines.filter(l => !l.cash).map((l, i): Cell[] => [`${i + 1}`, null, null, l.description ?? v.description, l.side === 'D' ? l.amount : `-${l.amount}`]), total = sum(rows.map(r => r[4]))
  return { date: v.voucherDate, values: { nguoi: who, viec: `${v.description} (phiếu chi ${v.number})`, bangchu: words(total, unit), kemtheo: attached == null ? null : `${attached}` }, tables: { chi: { rows, total: [null, 'Cộng', null, null, total] } } }
}

export interface AdvanceFacts { number: string; employeeName: string; employeeCode: string; purpose: string; amount: string; requestDate: string; dueDate: string; spentAmount: string | null; paymentVoucherNumber: string | null; settlementVoucherNumber: string | null }
export const advanceFill = (r: AdvanceFacts): Filled => ({ date: r.requestDate, head: { so: r.number },
  values: { nguoi: `${r.employeeName} (${r.employeeCode})`, sotien: money(r.amount), bangchu: words(r.amount), lydo: r.purpose, han: formatDate(r.dueDate) } })
/** 04-TT: tạm ứng, đã chi theo từng chứng từ, chênh lệch. Mỗi đề nghị quyết toán riêng nên không có số kỳ trước chuyển sang. */
export function advanceSettleFill(r: AdvanceFacts, lines: { amount: string; description: string | null; documentNo: string | null; documentDate: string | null }[]): Filled {
  const spent = r.spentAmount ?? addMoney(lines.map(l => l.amount)), left = subMoney(r.amount, spent)
  const doc = (l: (typeof lines)[number]) => [l.documentNo && `Chứng từ số ${l.documentNo}`, l.documentDate && `ngày ${formatDate(l.documentDate)}`].filter(Boolean).join(' ')
  return { head: { so: r.settlementVoucherNumber ?? r.number }, values: { nguoi: `${r.employeeName} (${r.employeeCode})` }, tables: { tamung: { rows: [
    ['I. Số tiền tạm ứng', r.amount], ['1. Số tạm ứng các kỳ trước chưa chi hết', null], ['2. Số tạm ứng kỳ này:', r.amount], [`- ${r.paymentVoucherNumber ? `Phiếu chi số ${r.paymentVoucherNumber}` : 'Phiếu chi số …………'}, đề nghị ${r.number}: ${r.purpose}`, r.amount],
    ['II. Số tiền đã chi', spent], ...lines.map((l, i): Cell[] => [`${i + 1}. ${[doc(l), l.description].filter(Boolean).join(': ') || 'Khoản chi'}`, l.amount]),
    ['III. Chênh lệch', abs(left)], ['1. Số tạm ứng chi không hết (I - II)', left.startsWith('-') ? null : left], ['2. Chi quá số tạm ứng (II - I)', left.startsWith('-') ? abs(left) : null]] } } }
}

export const paymentRequestFill = (o: { number: string; requestedDate: string; amount: string; description: string; beneficiaryName: string | null }, partner: string | null, unit: string): Filled => ({ date: o.requestedDate,
  values: { noidung: `${o.description} (lệnh thanh toán ${o.number}${o.beneficiaryName ?? partner ? `, trả cho ${o.beneficiaryName ?? partner}` : ''})`, sotien: money(o.amount, unit), bangchu: words(o.amount, unit) } })

export interface CashCountFacts { number: string; countDate: string; cashAccountCode: string; countedTotal: string; bookBalance: string | null; difference: string | null; note: string | null }
/** 08a-TT: chênh lệch của mẫu là số sổ trừ số kiểm kê, ngược dấu với chênh lệch phần mềm lưu. */
export function cashCountFill(r: CashCountFacts, participants: string | null, lines: { denomination: string; quantity: string | number; amount: string }[]): Filled {
  const diff = r.bookBalance == null ? null : subMoney(r.bookBalance, r.countedTotal), over = diff?.startsWith('-')
  return { head: { so: r.number }, values: { ngaykk: r.countDate, khac: participants, thua: diff && diff !== '0' && over ? `${money(abs(diff))}${r.note ? `, ${r.note}` : ''}` : null, thieu: diff && diff !== '0' && !over ? `${money(diff)}${r.note ? `, ${r.note}` : ''}` : null, ketluan: diff === '0' ? r.note || 'Khớp với sổ quỹ.' : null },
    tables: { quy: { rows: [['I', `Số dư theo sổ quỹ (TK ${r.cashAccountCode}):`, 'x', r.bookBalance], ['II', 'Số kiểm kê thực tế:', 'x', r.countedTotal],
      ...lines.map((l, i): Cell[] => [`${i + 1}`, `${i === 0 ? 'Trong đó: ' : ''}- Loại ${formatMoney(l.denomination)}`, `${l.quantity}`, l.amount]), ['III', 'Chênh lệch (III = I - II):', 'x', diff]] } } }
}

// ---------------------------------------------------------------- vật tư

export interface StockFacts { number: string; date: string; postingDate: string; receipt: boolean; warehouse: string; partner: string | null; address: string | null; reason: string; orders: string; hidden: boolean; unit: string; debit: string[] | null; credit: string[] | null
  lines: { lineNo: number; name: string; code: string; unit: string; quantity: string; unitPrice: string | null; value: string | null; description: string | null }[] }
/** 01-VT, 02-VT. Còn dòng chưa tính giá thì không in tổng: tổng của một phần dễ bị hiểu là giá trị cả phiếu. */
export function stockFill(f: StockFacts): Filled {
  const rows = f.lines.map((l): Cell[] => [`${l.lineNo}`, `${l.name}${l.description ? ` – ${l.description}` : ''}`, l.code, l.unit, null, l.quantity, f.hidden ? null : l.unitPrice, f.hidden ? null : l.value])
  const t = totalRow(tableOf(f.receipt ? '01-VT' : '02-VT', 'hang'), tableOf('01-VT', 'hang').columns, rows)!, waiting = !f.hidden && f.lines.some(l => l.value === null)
  return { date: f.date, head: { so: f.number, no: f.debit?.join(', '), co: f.credit?.join(', ') },
    values: { nguoi: null, kho: f.warehouse, diachi: f.partner ? [f.partner, f.address].filter(Boolean).join(', ') : null, lydo: f.reason, theo: f.orders ? 'đơn hàng' : null, so: f.orders, cua: f.partner, bangchu: words(t[7], f.unit) },
    tables: { hang: { rows, total: t } },
    warn: [f.receipt && f.reason ? `Nội dung: ${f.reason}.` : '', f.date !== f.postingDate ? `Ghi sổ ngày ${formatDate(f.postingDate)}.` : '', f.hidden ? 'Bản in không có đơn giá, giá trị vì người in không có quyền xem.' : '', waiting ? 'Còn dòng chưa tính giá nên chưa có tổng số tiền.' : ''].filter(Boolean).join(' ') || undefined }
}

export interface InspectionFacts { number: string; inspectionDate: string; inspector: string; conclusion: string | null; lines: { stockLineNo: number; itemCode: string; itemName: string; unit: string; receivedQty: string; acceptedQty: string; rejectedQty: string; note: string | null }[] }
export const inspectionFill = (b: InspectionFacts, stockNumber: string, documentDate: string, partner: string): Filled => ({ date: b.inspectionDate, head: { so: b.number },
  values: { cancu: 'phiếu nhập kho', so: stockNumber, ngaygoc: documentDate, cua: partner, nguoi1: b.inspector, ykien: b.conclusion },
  tables: { hang: { rows: b.lines.map(l => [`${l.stockLineNo}`, l.itemName, l.itemCode, null, l.unit, l.receivedQty, l.acceptedQty, l.rejectedQty, l.note]) } } })

export interface CountedItem { name: string; code: string; unit: string; bookQty: string; /** null: không có quyền xem, hoặc còn hàng chờ tính giá. */ bookValue: string | null; /** null: chưa kiểm. */ actualQty: string | null; /** Giá trị hàng thừa người dùng đã nhập. */ surplusValue?: string | null }
/** 05-VT. Thành tiền theo kiểm kê tính theo đơn giá bình quân của sổ; hàng thừa đã nhập giá trị thì lấy giá trị đó. */
export function stockCountFill(date: string, place: string, items: CountedItem[], stamp?: string): Filled {
  const rows = items.map((r, i): Cell[] => {
    const price = r.bookValue == null ? null : shareOf(r.bookValue, '1', r.bookQty, 2), diff = r.actualQty == null ? null : subMoney(r.actualQty, r.bookQty), over = !!diff && diff !== '0' && !diff.startsWith('-'), under = !!diff?.startsWith('-')
    const actual = r.actualQty == null || r.bookValue == null ? null : diff === '0' ? r.bookValue : over && r.surplusValue ? addMoney([r.bookValue, r.surplusValue]) : shareOf(r.bookValue, r.actualQty, r.bookQty), gap = actual == null ? null : abs(subMoney(actual, r.bookValue!))
    return [`${i + 1}`, r.name, r.code, r.unit, price, r.bookQty, r.bookValue, r.actualQty, actual, over ? abs(diff!) : null, over ? gap : null, under ? abs(diff!) : null, under ? gap : null, null, null, null]
  })
  // Cột thừa, thiếu chỉ có số ở dòng lệch nên cộng các dòng có số; cột theo sổ, theo kiểm kê phải đủ mọi dòng.
  const t = totalRow(tableOf('05-VT', 'hang'), tableOf('05-VT', 'hang').columns, rows)!
  for (const [qty, value] of [[9, 10], [11, 12]]) t[value] = rows.some(r => r[qty] != null && r[value] == null) ? null : sum(rows.map(r => r[value]))
  return { values: { ngaykk: date }, head: { bophan: place }, tables: { hang: { rows, total: t } }, stamp }
}

export interface MaterialAllocation { from: string; to: string; columns: { key: string; code: string; name: string; prepaid: boolean }[]; rows: { code: string; name: string; amounts: Record<string, string> }[]; pending: number }
/** 07-VT. Phần mềm ghi sổ theo giá thực tế nên cột giá hạch toán để trống. */
export function materialFill(m: MaterialAllocation): Filled {
  const line = (get: (key: string) => string | null | undefined): Cell[] => m.columns.flatMap(c => (c.prepaid ? [get(c.key)] : [null, get(c.key)]))
  return { date: m.to, tables: { phanbo: { columns: materialColumns(m.columns), rows: m.rows.map((r, i) => [`${i + 1}`, `TK ${r.code} - ${r.name}`, ...line(k => r.amounts[k])]), total: [null, 'Cộng', ...line(k => sum(m.rows.map(r => r.amounts[k])))] } },
    warn: m.pending > 0 ? `Còn ${m.pending} dòng xuất kho trong tháng chưa tính được giá nên chưa có trong bảng.` : undefined, stamp: m.pending > 0 ? 'CHƯA ĐỦ SỐ LIỆU' : undefined }
}

// ---------------------------------------------------------------- tài sản

const costOf = (c: AssetCard) => sum(c.costs.map(x => x.amount))
const wearOf = (c: AssetCard) => c.wear.at(-1)?.cumulative ?? '0'
const nameOf = (c: AssetCard) => [c.name, c.profile.specs].filter(Boolean).join(', ')
const year = (iso: string | null | undefined) => iso?.slice(0, 4)
export interface Handover { department: string; custodian: string | null; location: string | null; startDate: string; note: string | null; documentNo?: string | null }
export const handoverFill = (c: AssetCard, now: Handover, before: Handover | undefined): Filled => ({ date: now.startDate, head: { so: now.documentNo ?? c.profile.handoverNo },
  values: { giao: before?.custodian, nhan: now.custodian, diadiem: [now.location, now.department].filter(Boolean).join(', ') },
  tables: { taisan: { rows: [['1', nameOf(c), c.code, c.profile.origin, c.profile.madeYear ? `${c.profile.madeYear}` : null, year(c.inServiceDate), c.profile.capacity, null, null, null, null, costOf(c), null]] },
    phutung: { rows: (c.profile.accessories ?? []).length ? c.profile.accessories!.map((a, i) => [`${i + 1}`, a.name, a.unit, a.quantity, a.value]) : [[], []] } },
  warn: [before ? `Chuyển từ ${before.department} sang ${now.department}.` : `Giao cho ${now.department}.`, now.note ? `Tình trạng khi bàn giao: ${now.note}.` : ''].filter(Boolean).join(' ') })
export function disposalFill(c: AssetCard): Filled {
  const cost = costOf(c), wear = wearOf(c)
  return { date: c.disposalDate, head: { so: c.disposalNumber }, values: { ten: nameOf(c), ma: c.code, namsx: c.profile.madeYear ? `${c.profile.madeYear}` : null, namsd: year(c.inServiceDate), the: c.code, nguyengia: money(cost), haomon: money(wear), conlai: cost == null ? null : money(subMoney(cost, wear)), ketluan: c.disposalReason, ngaygiam: c.disposalDate } }
}
/** Ngày theo giờ của máy: máy chủ trả giờ UTC, cắt chuỗi thì việc làm trước 7 giờ sáng bị ghi lùi một ngày. */
export function localDay(at: string | null | undefined) {
  if (!at || at.length === 10) return at ?? undefined
  const d = new Date(at), two = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${two(d.getMonth() + 1)}-${two(d.getDate())}`
}
export interface RepairFacts { number: string; description: string; solutionPlan: string | null; vendor: string | null; assignedTech: string | null; estimatedTotal: string; actualTotal: string; startTime: string | null; endTime: string | null; note: string | null }
export const repairFill = (r: RepairFacts, c: AssetCard): Filled => ({ date: localDay(r.endTime), head: { so: r.number }, values: { sua: r.assignedTech, ddsua: r.vendor, ten: nameOf(c), ma: c.code, the: c.code, bophan: c.department, tu: localDay(r.startTime), den: localDay(r.endTime), ketluan: r.note },
  tables: { sua: { rows: [[c.name, r.solutionPlan ?? r.description, r.estimatedTotal, r.actualTotal, null]] } } })

export interface CountedAsset { code: string; name: string; department: string | null; result: 'NotCounted' | 'Found' | 'Missing' | 'Damaged'; actualDepartment: string | null; note: string | null; cost: string | null; netBookValue: string }
/** 05-TSCĐ: chênh lệch là số kiểm kê trừ số sổ, tài sản không thấy ra số âm. */
export function assetCountFill(number: string, date: string, lines: CountedAsset[], conclusion: string | null, stamp?: string): Filled {
  const rows = lines.map((l, i): Cell[] => {
    const seen = l.result === 'NotCounted' ? null : l.result !== 'Missing', neg = (v: string | null) => (v == null || v === '0' ? v : `-${v}`), note = [l.result === 'Damaged' ? 'Hỏng' : l.result === 'Missing' ? 'Không thấy' : l.result === 'NotCounted' ? 'Chưa kiểm' : '', l.actualDepartment && l.actualDepartment !== l.department ? `thực tế ở ${l.actualDepartment}` : '', l.note ?? '']
    return [`${i + 1}`, l.name, null, l.code, l.department, '1', l.cost, l.netBookValue, ...(seen == null ? [null, null, null, null, null, null] : seen ? ['1', l.cost, l.netBookValue, null, null, null] : ['0', '0', '0', '-1', neg(l.cost), neg(l.netBookValue)]), note.filter(Boolean).join(', ')]
  })
  const t = totalRow(tableOf('05-TSCĐ', 'taisan'), tableOf('05-TSCĐ', 'taisan').columns, rows)!, done = lines.every(l => l.result !== 'NotCounted'), gone = lines.filter(l => l.result === 'Missing')
  t[12] = done && gone.every(l => l.cost != null) ? sum(rows.map(r => r[12])) : null; t[13] = done ? sum(rows.map(r => r[13])) : null
  return { head: { so: number }, values: { ngaykk: date }, tables: { taisan: { rows, total: t } }, warn: conclusion ? `Ghi chú: ${conclusion}` : undefined, stamp }
}

interface DepreciationRow { cost: string; amount: string; parts: Record<string, string> }
export interface DepreciationForm { from: string; to: string; hasRun: boolean; columns: { key: string; code: string; name: string }[]; previous: DepreciationRow; increase: DepreciationRow; decrease: DepreciationRow; current: DepreciationRow }
export function depreciationFill(d: DepreciationForm): Filled {
  const cells = (r: DepreciationRow): Cell[] => [null, r.cost, r.amount, ...d.columns.map(c => r.parts[c.key])]
  return { date: d.to, tables: { khauhao: { columns: depreciationColumns(d.columns), rows: [d.previous, d.increase, d.decrease, d.current].map((r, i) => [`${i + 1}`, DEPRECIATION_ROWS[i], ...cells(r)]), total: [null, 'Cộng', 'x', ...cells(d.current).slice(1)] } },
    stamp: d.hasRun ? undefined : 'THÁNG NÀY CHƯA CHẠY KHẤU HAO' }
}

// ---------------------------------------------------------------- lương

interface PayrollGroup { accountCode: string | null; name: string; gross: string; unionFee: string; socialInsurance: string; healthInsurance: string; unemploymentInsurance: string }
export interface PayrollForm { number: string; periodFrom: string; periodTo: string; postingDate: string; voucherStatus: string; employees: { code: string; name: string; gross: string; insurance: string; personalIncomeTax: string; otherDeduction: string; deductions: string; net: string }[] | null
  groups: PayrollGroup[]; withheld: PayrollGroup; employeeInsurance: string; employerInsurance: string; unionFee: string }
const payrollStamp = (p: PayrollForm) => (p.voucherStatus === 'Posted' ? undefined : p.voucherStatus === 'Reversed' ? 'CHỨNG TỪ LƯƠNG ĐÃ ĐẢO' : p.voucherStatus === 'Cancelled' ? 'CHỨNG TỪ LƯƠNG ĐÃ HỦY' : 'CHỨNG TỪ LƯƠNG CHƯA GHI SỔ')
/** 01-LĐTL. Bảng lương nhận về chỉ có tổng thu nhập và các khoản trừ, nên cột hệ số, công, phụ cấp để trống. */
export function payrollFill(p: PayrollForm): Filled {
  if (!p.employees) throw new Error('Cần quyền xem dữ liệu nhạy cảm để in bảng lương từng người.')
  const label: Record<string, string> = { 13: 'BHXH, BHYT, BHTN', 14: 'Khoản khác' }, form = tableOf('01-LĐTL', 'luong'), columns = form.columns.map(c => (c.letter && label[c.letter] ? { ...c, label: label[c.letter] } : c))
  const rows = p.employees.map((e, i): Cell[] => [`${i + 1}`, `${e.name} (${e.code})`, null, null, null, null, null, null, null, null, null, null, e.gross, null, e.insurance, e.otherDeduction, e.personalIncomeTax, e.deductions, e.net, null])
  const total = totalRow(form, columns, rows)!
  return { date: p.periodTo, head: { so: p.number }, values: { bangchu: words(total[18]) }, tables: { luong: { columns, rows, total } }, stamp: payrollStamp(p) }
}
/** 07-LĐTL. Bảng lương nhận về không có mức lương đóng bảo hiểm và phần kinh phí công đoàn được giữ lại. */
export const contributionFill = (p: PayrollForm): Filled => {
  const cells: Cell[] = [null, addMoney([p.employeeInsurance, p.employerInsurance]), p.employerInsurance, p.employeeInsurance, p.unionFee, null, null]
  return { date: p.periodTo, head: { so: p.number, dvt: 'đồng' }, tables: { trich: { rows: [['1', `Tháng ${p.periodTo.slice(5, 7)}/${p.periodTo.slice(0, 4)}`, ...cells]], total: [null, 'Cộng', ...cells] } }, stamp: payrollStamp(p) }
}
/** 08-LĐTL: Nợ chi phí theo bộ phận, Nợ phải trả người lao động (phần bảo hiểm trừ lương), Có 334 và 338. */
export function payrollAllocationFill(p: PayrollForm): Filled {
  const line = (g: PayrollGroup, wage: boolean): Cell[] => { const insured = addMoney([g.unionFee, g.socialInsurance, g.healthInsurance, g.unemploymentInsurance]); return [`${g.accountCode ? `TK ${g.accountCode} - ` : ''}${g.name}`, wage ? g.gross : null, null, wage ? g.gross : null, wage ? g.unionFee : null, g.socialInsurance, g.healthInsurance, g.unemploymentInsurance, insured, null, wage ? addMoney([g.gross, insured]) : insured] }
  const rows = [...p.groups.map(g => line(g, true)), ...(p.employeeInsurance === '0' ? [] : [line(p.withheld, false)])].map((r, i): Cell[] => [`${i + 1}`, ...r])
  return { date: p.periodTo, head: { so: p.number }, tables: { phanbo: { rows, total: [null, 'Cộng:', ...Array.from({ length: 10 }, (_, i) => sum(rows.map(r => r[i + 2])))] } }, stamp: payrollStamp(p) }
}
