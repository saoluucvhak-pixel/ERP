/** Bộ lọc thông minh: tìm không phân biệt hoa thường và dấu tiếng Việt, nhiều từ (và), cụm trong ngoặc kép, so sánh số tiền (>500tr, <=2ty, =100000). Chỉ dùng để lọc hiển thị, không dùng để tính sổ. */

import { parseMoney } from './money.ts'

export function fold(s: string): string {
  return s.normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'd').toLowerCase()
}

/** Điều kiện số tiền; `value` là chuỗi thập phân chính xác ("1001000", "0.5"), không qua số thực. */
export interface AmountCond { op: '>' | '<' | '>=' | '<=' | '='; value: string }
export interface ParsedQuery { words: string[]; amounts: AmountCond[] }

/** Số mũ của đơn vị: 1.001tr = 1.001 × 10^6. */
const UNITS: Record<string, number> = { k: 3, nghin: 3, tr: 6, m: 6, trieu: 6, ty: 9, b: 9 }

/** Chuỗi thập phân ↔ số nguyên lớn kèm số chữ số lẻ: so sánh và nhân đơn vị không mất độ chính xác như Number (1.001 × 10^6 = 1000999,9999999999). */
interface Dec { n: bigint; d: number }
function readDec(v: string | number | null | undefined): Dec | null {
  if (v == null || v === '') return null
  let s: string
  if (typeof v === 'number') {
    if (!Number.isFinite(v)) return null
    s = String(v)
    if (/e/i.test(s)) s = v.toFixed(20)
  } else s = v.trim()
  const m = /^(-?)(\d+)(?:\.(\d+))?$/.exec(s)
  if (!m) return null
  const frac = m[3] ?? ''
  return { n: BigInt(m[2] + frac) * (m[1] ? -1n : 1n), d: frac.length }
}
const writeDec = ({ n, d }: Dec): string => {
  const neg = n < 0n, t = (neg ? -n : n).toString().padStart(d + 1, '0')
  const text = d ? `${t.slice(0, -d)}.${t.slice(-d)}`.replace(/\.?0+$/, '') : t
  return neg && /[1-9]/.test(text) ? `-${text}` : text
}
/** a so với b: âm, 0, dương. */
export function compareDecimal(a: string | number, b: string | number): number | null {
  const x = readDec(a), y = readDec(b)
  if (!x || !y) return null
  const d = Math.max(x.d, y.d), l = x.n * 10n ** BigInt(d - x.d), r = y.n * 10n ** BigInt(d - y.d)
  return l < r ? -1 : l > r ? 1 : 0
}

/** ">500tr" → {op:'>', value:'500000000'}; trả null nếu không phải điều kiện số. */
export function parseAmount(token: string): AmountCond | null {
  const m = /^(>=|<=|>|<|=)(\d[\d.,]*)(k|nghin|tr|m|trieu|ty|b)?$/.exec(fold(token))
  if (!m) return null
  // Có đơn vị (tr, tỷ) thì "1.125tr" là số lẻ; không có đơn vị thì dấu chấm nhóm ba là ngăn nghìn như ô tiền.
  const v = m[3] && /^\d+\.\d+$/.test(m[2]) ? m[2] : parseMoney(m[2])
  const dec = v === null ? null : readDec(v)
  if (!dec) return null
  const exp = m[3] ? UNITS[m[3]] : 0, shift = Math.min(exp, dec.d)
  return { op: m[1] as AmountCond['op'], value: writeDec({ n: dec.n * 10n ** BigInt(exp - shift), d: dec.d - shift }) }
}

export function parseQuery(q: string): ParsedQuery {
  const words: string[] = []; const amounts: AmountCond[] = []
  const re = /"([^"]+)"|(\S+)/g
  let m: RegExpExecArray | null
  while ((m = re.exec(q))) {
    if (m[1]) { words.push(fold(m[1].trim())); continue }
    const cond = parseAmount(m[2])
    if (cond) amounts.push(cond); else words.push(fold(m[2]))
  }
  return { words: words.filter(Boolean), amounts }
}

function holds(c: AmountCond, v: string | number): boolean {
  const k = compareDecimal(v, c.value)
  if (k === null) return false
  switch (c.op) { case '>': return k > 0; case '<': return k < 0; case '>=': return k >= 0; case '<=': return k <= 0; default: return k === 0 }
}

/**
 * Khớp khi mọi từ đều có trong haystack và mọi điều kiện số đều đúng (điều kiện số cần có `amount`).
 * `amount` nên là chuỗi thập phân máy chủ trả về; số (number) vẫn nhận để tương thích nhưng có thể đã lệch từ trước.
 */
export function matchesQuery(haystack: string, amount: string | number | null, q: string): boolean {
  const p = parseQuery(q)
  if (p.words.length === 0 && p.amounts.length === 0) return true
  const h = fold(haystack)
  if (!p.words.every(w => h.includes(w))) return false
  if (p.amounts.length && (amount == null || amount === '')) return false
  return p.amounts.every(c => holds(c, amount as string | number))
}

export function toNumber(s: string | null | undefined): number | null {
  if (s == null || s === '') return null
  const n = Number(s)
  return Number.isFinite(n) ? n : null
}

/** Ngày yyyy-mm-dd nằm trong khoảng đã chọn (bỏ trống một đầu = không giới hạn đầu đó). */
export const inRange = (s: { from: string; to: string }, date: string | null | undefined) => {
  if (!date) return false
  // Thời điểm có giờ (ISO, UTC) đổi sang ngày theo giờ địa phương; ngày thuần giữ nguyên.
  const d = date.length > 10 ? localDay(date) : date
  return (!s.from || d >= s.from) && (!s.to || d <= s.to)
}

/** Hai khoảng giao nhau (hợp đồng có hiệu lực trong khoảng đã chọn). */
export const overlaps = (s: { from: string; to: string }, start: string, end: string) => (!s.to || start <= s.to) && (!s.from || end >= s.from)

function localDay(iso: string): string { const d = new Date(iso); return Number.isNaN(d.getTime()) ? iso.slice(0, 10) : ymd(d) }
const ymd = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
/** Các mốc chọn nhanh theo lịch địa phương. */
export function datePresets(now = new Date(), fiscal?: { from: string; to: string } | null): { key: string; label: string; from: string; to: string }[] {
  const y = now.getFullYear(), m = now.getMonth(), d = now.getDate(), dow = (now.getDay() + 6) % 7
  const q = Math.floor(m / 3) * 3
  return [
    { key: 'today', label: 'Hôm nay', from: ymd(now), to: ymd(now) },
    { key: 'week', label: 'Tuần này', from: ymd(new Date(y, m, d - dow)), to: ymd(now) },
    { key: 'month', label: 'Tháng này', from: ymd(new Date(y, m, 1)), to: ymd(now) },
    { key: 'lastmonth', label: 'Tháng trước', from: ymd(new Date(y, m - 1, 1)), to: ymd(new Date(y, m, 0)) },
    { key: 'quarter', label: 'Quý này', from: ymd(new Date(y, q, 1)), to: ymd(now) },
    { key: 'lastquarter', label: 'Quý trước', from: ymd(new Date(y, q - 3, 1)), to: ymd(new Date(y, q, 0)) },
    { key: 'year', label: 'Năm nay', from: ymd(new Date(y, 0, 1)), to: ymd(now) },
    { key: 'lastyear', label: 'Năm trước', from: ymd(new Date(y - 1, 0, 1)), to: ymd(new Date(y - 1, 11, 31)) },
    // Niên độ lệch năm dương lịch mới cần nút riêng.
    ...(fiscal && fiscal.from !== ymd(new Date(y, 0, 1)) ? [{ key: 'fiscal', label: 'Niên độ này', from: fiscal.from, to: ymd(now) < fiscal.to ? ymd(now) : fiscal.to }] : []),
    { key: 'all', label: 'Tất cả ngày', from: '', to: '' },
  ]
}

/** Đúng khoảng ngày đang chọn của năm trước; ngày 29/02 lùi về 28/02. */
export const sameRangeLastYear = (s: { from: string; to: string }) => ({ from: yearBack(s.from), to: yearBack(s.to) })
function yearBack(iso: string): string {
  if (!iso) return ''
  const [y, m, d] = iso.split('-').map(Number), last = new Date(y - 1, m, 0).getDate()
  return `${y - 1}-${iso.slice(5, 7)}-${String(Math.min(d, last)).padStart(2, '0')}`
}
