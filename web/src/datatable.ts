import type { Cell, Column } from './cells.ts'
import { matchesQuery, toNumber } from './filter.ts'
import type { FilterState } from './filterstate.ts'
import { addMoney, formatDate, subMoney } from './money.ts'

/** Bảng dữ liệu báo cáo: lọc, sắp xếp, cộng trên các dòng máy chủ đã tính. Không có quy tắc kế toán ở đây. */
export type Row = Record<string, string | null>
export interface DataColumn { key: string; header: string; kind?: 'money' | 'quantity' | 'date'; width?: number
  /** Cộng ở chân bảng. Số lượng khác đơn vị tính thì không khai. */ total?: boolean }
export interface DataChip { key: string; label: string; test: (r: Row) => boolean }
export type Sort = { key: string; dir: 'asc' | 'desc' } | null

/** Khóa của ô "Cộng theo" nằm chung với các ô chọn để bộ lọc đã lưu nhớ được. */
export const GROUP_KEY = 'by'
const isNumber = (c: DataColumn) => c.kind === 'money' || c.kind === 'quantity'

export function viewRows(rows: Row[], columns: DataColumn[], chips: DataChip[], f: FilterState): Row[] {
  const texts = columns.filter(c => !isNumber(c)), amounts = columns.filter(c => c.kind === 'money'), chip = chips.find(c => c.key === f.chip), picked = Object.entries(f.sel).filter(([k, v]) => v && k !== GROUP_KEY)
  return rows.filter(r => {
    if (!picked.every(([k, v]) => r[k] === v) || (chip && !chip.test(r))) return false
    if (!f.q.trim()) return true
    const hay = texts.map(c => (c.kind === 'date' ? formatDate(r[c.key]) : r[c.key] ?? '')).join(' ')
    return amounts.length === 0 ? matchesQuery(hay, null, f.q) : amounts.some(c => matchesQuery(hay, toNumber(r[c.key]), f.q))
  })
}

const vi = new Intl.Collator('vi', { numeric: true })
/** Số thực chỉ dùng để xếp thứ tự; hai số quá lớn để phân biệt thì so bằng phép trừ thập phân. */
function compareNumbers(a: string, b: string) { const d = Number(a) - Number(b); if (d !== 0) return d; const s = subMoney(a, b); return s === '0' ? 0 : s.startsWith('-') ? -1 : 1 }

export function sortRows(rows: Row[], column: DataColumn, dir: 'asc' | 'desc'): Row[] {
  const sign = dir === 'asc' ? 1 : -1, compare = isNumber(column) ? compareNumbers : (a: string, b: string) => vi.compare(a, b)
  return [...rows].sort((x, y) => { const a = x[column.key], b = y[column.key]
    return a === b ? 0 : a === null ? 1 : b === null ? -1 : sign * compare(a, b) })
}

const sum = (rows: Row[], key: string) => addMoney(rows.map(r => r[key] ?? '0'))
export const totalsOf = (rows: Row[], columns: DataColumn[]): Cell[] => columns.map((c, i) => (c.total ? sum(rows, c.key) : i === 0 ? `Cộng ${rows.length} dòng` : null))

export function groupRows(rows: Row[], columns: DataColumn[], key: string): { columns: Column[]; rows: Cell[][] } {
  const groups = new Map<string | null, Row[]>(), sums = columns.filter(c => c.total), by = columns.find(c => c.key === key)
  for (const r of rows) { const g = groups.get(r[key] || null); if (g) g.push(r); else groups.set(r[key] || null, [r]) }
  return { columns: [{ header: by?.header ?? key, width: 40 }, { header: 'Số dòng', width: 10 }, ...sums.map(c => ({ header: c.header, numeric: true }))],
    rows: [...groups].sort(([a], [b]) => (a === null ? 1 : b === null ? -1 : vi.compare(a, b))).map(([name, list]) => [name ?? '(trống)', `${list.length}`, ...sums.map(c => sum(list, c.key))]) }
}

/** Các giá trị có trong số liệu đã tải. Mục đang chọn mà kỳ này không có vẫn được giữ trong danh sách, để người dùng thấy mình đang lọc theo gì. */
export function options(rows: Row[], key: string, nameKey?: string, current?: string): { value: string; label: string }[] {
  const seen = new Map<string, string>()
  for (const r of rows) { const v = r[key]; if (v && !seen.has(v)) seen.set(v, nameKey && r[nameKey] ? `${v} – ${r[nameKey]}` : v) }
  if (current && !seen.has(current)) seen.set(current, current)
  return [...seen].map(([value, label]) => ({ value, label })).sort((a, b) => vi.compare(a.value, b.value))
}

export interface PeriodSpan { fiscalYearId: string; startDate: string; endDate: string }
export interface DateRange { from: string; to: string }

/** Bỏ trống một đầu thì lấy đến hết các kỳ đã khai. Ngày đang gõ dở hoặc ngược thì trả null: chưa tải. */
export function wholeRange(periods: PeriodSpan[], from: string, to: string): DateRange | null {
  const r = { from: from || periods.map(p => p.startDate).sort()[0], to: to || periods.map(p => p.endDate).sort().at(-1) }
  return r.from && r.to && r.from >= '1900' && r.from <= r.to ? { from: r.from, to: r.to } : null
}

/** Nhật ký chung mở theo từng năm tài chính, nên khoảng qua nhiều năm được chia ra. */
export function fiscalParts(periods: PeriodSpan[], from: string, to: string): DateRange[] {
  const years = [...new Set(periods.map(p => p.fiscalYearId))].map(id => { const mine = periods.filter(p => p.fiscalYearId === id); return { from: mine.map(p => p.startDate).sort()[0], to: mine.map(p => p.endDate).sort().at(-1)! } })
  return years.sort((a, b) => a.from.localeCompare(b.from)).map(y => ({ from: from > y.from ? from : y.from, to: to < y.to ? to : y.to })).filter(y => y.from <= y.to)
}
