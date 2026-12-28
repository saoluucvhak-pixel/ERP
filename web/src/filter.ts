/** Bộ lọc thông minh: tìm không phân biệt hoa thường và dấu tiếng Việt, nhiều từ (và), cụm trong ngoặc kép, so sánh số tiền (>500tr, <= 2 tỷ, =100000, !=0, 10tr..50tr, <-5tr). Chỉ dùng để lọc hiển thị, không dùng để tính sổ. */

export function fold(s: string): string {
  return s.normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'd').toLowerCase()
}

/** Điều kiện số tiền; `value` là chuỗi thập phân chính xác ("1001000", "0.5"), không qua số thực. */
export interface AmountCond { op: '>' | '<' | '>=' | '<=' | '=' | '!='; value: string }
/** `errors`: điều kiện viết giống số tiền mà không đọc được; không âm thầm coi là từ khóa. */
export interface ParsedQuery { words: string[]; amounts: AmountCond[]; errors: string[] }

/**
 * Quy tắc chung với ListSearch.cs ở máy chủ; hai bên chạy cùng bộ ca tests/search-cases.json.
 * Đơn vị: số mũ của 10 (1.001tr = 1.001 × 10^6). Số tiền tối đa 4 chữ số lẻ như chỗ lưu, và nhỏ hơn 10^15 (một triệu tỷ).
 */
const UNITS: Record<string, number> = { '': 0, k: 3, nghin: 3, ngan: 3, tr: 6, m: 6, trieu: 6, ty: 9, ti: 9, b: 9 }
export const AMOUNT_DECIMALS = 4
const LIMIT_DIGITS = 15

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

/** Chữ thường không dấu, mọi ký tự không phải chữ hay số thành một khoảng trắng: như VnText.Plain ở máy chủ ("Gỗ-Keo" → "go keo"). */
export function plainText(s: string): string {
  return fold(s).replace(/[^\p{L}\p{Nd}]+/gu, ' ').trim()
}

/** Phần số của điều kiện, đọc như ô tiền: dấu chấm nhóm ba (không bắt đầu bằng 0) là ngăn nghìn, dấu phẩy là phần lẻ. Không giới hạn số lẻ ở đây. */
function canonical(t: string): string | null {
  if (t.includes(',')) {
    const m = /^(\d{1,3}(?:\.\d{3})+|\d+),(\d+)$/.exec(t)
    return m ? `${m[1].replace(/\./g, '')}.${m[2]}` : null
  }
  if (/^[1-9]\d{0,2}(?:\.\d{3})+$/.test(t)) return t.replace(/\./g, '')
  return /^\d+(?:\.\d+)?$/.test(t) ? t : null
}

const exponent = (unit: string): number | null => { const u = plainText(unit); return Object.hasOwn(UNITS, u) ? UNITS[u] : null }
const isZero = (number: string) => /^[-0.,]+$/.test(number)

/** Đọc phần số và đơn vị của một điều kiện ra chuỗi thập phân. */
function readValue(token: string, signed: string, unit: string): { value: string } | { error: string } {
  const exp = exponent(unit), digits = signed.replace(/^-/, '')
  if (exp === null) return { error: `Điều kiện "${token}": đơn vị "${unit}" không rõ, dùng k, nghìn, ngàn, tr, triệu hoặc tỷ.` }
  // Có đơn vị thì "1.125tr" là số lẻ; không có đơn vị thì dấu chấm nhóm ba là ngăn nghìn như ô tiền.
  const text = exp > 0 && /^\d+\.\d+$/.test(digits) ? digits : canonical(digits)
  const dec = text === null ? null : readDec(text)
  if (!dec) return { error: `Điều kiện "${token}": số không đúng định dạng (ví dụ =1.500.000 hoặc >1,5tr).` }
  const shift = Math.min(exp, dec.d), value = writeDec({ n: dec.n * 10n ** BigInt(exp - shift), d: dec.d - shift })
  const [int, frac = ''] = value.split('.')
  if (frac.length > AMOUNT_DECIMALS) return { error: `Điều kiện "${token}": số tiền chỉ có tối đa ${AMOUNT_DECIMALS} chữ số lẻ.` }
  if (int.length > LIMIT_DIGITS) return { error: `Điều kiện "${token}": số quá lớn, tối đa dưới một triệu tỷ.` }
  return { value: signed.startsWith('-') && value !== '0' ? `-${value}` : value }
}

/** Đọc một từ: không giống điều kiện số → null; giống mà sai → { error }. Khoảng "10tr..50tr" thành hai điều kiện. */
export function readAmount(token: string): AmountCond[] | { error: string } | null {
  const r = /^(-?\d[\d.,]*?)(\p{L}*)\.\.(-?\d[\d.,]*)(\p{L}*)$/u.exec(token)
  if (r) {
    // "10..50tr" có thể là 10 đồng hoặc 10 triệu: không đoán. Số 0 thì đơn vị nào cũng như nhau.
    if (!r[2] !== !r[4] && !isZero(r[1]) && !isZero(r[3])) return { error: `Điều kiện "${token}": ghi đơn vị ở cả hai đầu (ví dụ 10tr..50tr).` }
    const low = readValue(token, r[1], r[2]), high = readValue(token, r[3], r[4])
    if ('error' in low) return low
    if ('error' in high) return high
    if (compareDecimal(low.value, high.value) === 1) return { error: `Điều kiện "${token}": số đầu lớn hơn số cuối.` }
    return [{ op: '>=', value: low.value }, { op: '<=', value: high.value }]
  }
  const m = /^(>=|<=|!=|>|<|=)(-?\d[\d.,]*)(\p{L}*)$/u.exec(token)
  if (!m) return /^(?:[<>=]|!=)[<>=!]*[-+.,]*\d/.test(token) ? { error: `Điều kiện "${token}": không đọc được (ví dụ >=1.500.000, >1,5tr hoặc 10tr..50tr).` } : null
  const v = readValue(token, m[2], m[3])
  return 'error' in v ? v : [{ op: m[1] as AmountCond['op'], value: v.value }]
}

/** ">500tr" → {op:'>', value:'500000000'}; trả null nếu không phải một điều kiện số hoặc sai. */
export function parseAmount(token: string): AmountCond | null {
  const r = readAmount(token)
  return Array.isArray(r) && r.length === 1 ? r[0] : null
}

const OPERATOR_ONLY = /^(?:[<>=]|!=)[<>=!]*-?$/

/** Tách từ và cụm, nối lại điều kiện số viết có khoảng trắng: "> 500 tr" là ">500tr", "> = 5tr" là ">=5tr". Cùng quy tắc với ListSearch.Terms. */
function terms(q: string): { raw: string; phrase: boolean }[] {
  const parts = [...q.normalize('NFC').matchAll(/"([^"]+)"|(\S+)/g)].map(m => (m[1] ? { raw: m[1], phrase: true }
    : { raw: m[2].replaceAll('≥', '>=').replaceAll('≤', '<=').replaceAll('≠', '!=').replaceAll('<>', '!='), phrase: false }))
  const out: typeof parts = []
  for (let i = 0; i < parts.length; i++) {
    let { raw } = parts[i]
    if (!parts[i].phrase) {
      const next = () => (i + 1 < parts.length && !parts[i + 1].phrase ? parts[i + 1].raw : '')
      while (OPERATOR_ONLY.test(raw) && (/^[<>=]*[-+.,]*\d/.test(next()) || OPERATOR_ONLY.test(next()))) raw += parts[++i].raw
      if (/^(?:[<>=!]+-?\d[\d.,]*|-?\d[\d.,]*\p{L}*\.\.-?\d[\d.,]*)$/u.test(raw) && /^\p{L}+$/u.test(next()) && (exponent(next()) ?? 0) > 0) raw += parts[++i].raw
    }
    out.push({ raw, phrase: parts[i].phrase })
  }
  return out
}

export function parseQuery(q: string): ParsedQuery {
  const words: string[] = [], amounts: AmountCond[] = [], errors: string[] = []
  for (const { raw, phrase } of terms(q)) {
    const r = phrase ? null : readAmount(raw)
    if (Array.isArray(r)) amounts.push(...r)
    else if (r) errors.push(r.error)
    else words.push(plainText(raw))
  }
  return { words: words.filter(Boolean), amounts, errors }
}

function holds(c: AmountCond, v: string | number): boolean {
  const k = compareDecimal(v, c.value)
  if (k === null) return false
  switch (c.op) { case '>': return k > 0; case '<': return k < 0; case '>=': return k >= 0; case '<=': return k <= 0; case '!=': return k !== 0; default: return k === 0 }
}

/**
 * Khớp khi mọi từ đều có trong haystack và mọi điều kiện số đều đúng (điều kiện số cần có `amount`). Truy vấn có điều kiện sai thì không khớp dòng nào
 * (màn hiện lý do qua `parseQuery(q).errors`), không bỏ điều kiện đó mà mở rộng kết quả.
 * Dòng có nhiều số tiền thì đưa cả danh sách: một số thỏa mọi điều kiện là khớp, riêng "khác" (!=) phải đúng với mọi số.
 * `amount` nên là chuỗi thập phân máy chủ trả về; số (number) vẫn nhận để tương thích nhưng có thể đã lệch từ trước.
 */
export function matchesQuery(haystack: string, amount: string | number | null | (string | null)[], q: string): boolean {
  const p = parseQuery(q)
  if (p.errors.length) return false
  if (p.words.length === 0 && p.amounts.length === 0) return true
  const h = plainText(haystack)
  if (!p.words.every(w => h.includes(w))) return false
  if (!p.amounts.length) return true
  const values = (Array.isArray(amount) ? amount : [amount]).filter((v): v is string | number => v !== null && v !== '')
  const not = p.amounts.filter(c => c.op === '!='), rest = p.amounts.filter(c => c.op !== '!=')
  return values.some(v => rest.every(c => holds(c, v))) && values.every(v => not.every(c => holds(c, v)))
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
