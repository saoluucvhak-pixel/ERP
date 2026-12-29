// Money stays a decimal string end-to-end (master prompt §28). These helpers never convert to Number.

const DEC = /^-?\d+(\.\d+)?$/

/** "1234567.5" → "1.234.567,5" (Vietnamese grouping). Non-decimal input is returned unchanged. */
export function formatMoney(value: string | null | undefined): string {
  if (value == null || value === '') return ''
  if (!DEC.test(value)) return value
  const neg = value.startsWith('-')
  const [int, frac] = (neg ? value.slice(1) : value).split('.')
  const grouped = int.replace(/\B(?=(\d{3})+(?!\d))/g, '.')
  const trimmed = frac?.replace(/0+$/, '')
  return (neg ? '-' : '') + grouped + (trimmed ? ',' + trimmed : '')
}

/**
 * Ký tự lạ hay lẫn vào khi chép từ Excel hoặc trang web: dấu trừ kiểu chữ in (−) thành "-", các loại khoảng trắng không ngắt thành khoảng trắng thường,
 * bỏ ký tự không nhìn thấy (độ rộng bằng 0, đánh dấu chiều chữ, BOM). Nhìn bằng mắt không phân biệt được nên phải đổi trước khi đọc số hoặc đối chiếu mã.
 */
export const cleanTyped = (s: string) => s.replace(/\u2212/g, '-').replace(/[\u00a0\u2007\u202f]/g, ' ').replace(/[\u200b-\u200f\u2060\ufeff]/g, '')

/**
 * Strict Vietnamese/canonical decimal parser. Accepted shapes only:
 *  - "1.234.567,5" (dot = thousands in groups of exactly 3, comma = decimal)
 *  - "1234567,5" / "1234567.5" (plain digits with one decimal separator)
 *  - "1.234.567" (dot groups of 3 = thousands) and "12 000" (space groups of 3)
 * Anything ambiguous or malformed ("1.2.3,45", "12.34,56", "1,234.56", "1,2,3") returns null.
 */
function parseDecimal(input: string, maxFrac: number): string | null {
  const t = cleanTyped(input).trim()
  if (t === '') return null
  let int: string
  let frac = ''
  let m: RegExpMatchArray | null
  if (/\s/.test(t)) {
    m = t.match(/^(\d{1,3}(?:\s\d{3})+)(?:[.,](\d+))?$/)
    if (!m) return null
    int = m[1].replace(/\s/g, '')
    frac = m[2] ?? ''
  } else if (t.includes(',')) {
    m = t.match(/^(\d{1,3}(?:\.\d{3})+|\d+),(\d+)$/)
    if (!m) return null
    int = m[1].replace(/\./g, '')
    frac = m[2]
  } else if (/^[1-9]\d{0,2}(?:\.\d{3})+$/.test(t)) {   // nhóm nghìn không bắt đầu bằng 0: "0.500" là 0,5
    int = t.replace(/\./g, '')
  } else {
    m = t.match(/^(\d+)(?:\.(\d+))?$/)
    if (!m) return null
    int = m[1]
    frac = m[2] ?? ''
  }
  if (frac.length > maxFrac) return null
  return int.replace(/^0+(?=\d)/, '') + (frac ? '.' + frac : '')
}

/** Money amount (up to 4 decimals); returns the canonical "1234567.5" or null if invalid. */
export function parseMoney(input: string): string | null {
  return parseDecimal(input, 4)
}

/** Số điều chỉnh được phép âm (phụ lục hợp đồng tăng / giảm). Chỉ một dấu âm đứng đầu; "-0" là 0. Các ô khác vẫn dùng parseMoney, không nhận số âm. */
export function parseSignedMoney(input: string): string | null {
  const t = cleanTyped(input).trim(), neg = t.startsWith('-'), v = parseDecimal(neg ? t.slice(1) : t, 4)
  return v === null || !neg || /^[0.]+$/.test(v) ? v : '-' + v
}

/** Dấu gắn sau chuỗi đang chờ người dùng chọn cách hiểu; mọi hàm đọc số từ chối chuỗi có dấu này. */
export const AMBIGUOUS_MARK = '?'
/**
 * Hai cách hiểu của chuỗi GÕ TAY hoặc dán ở ô cho phép từ ba chữ số thập phân: "1.500" là 1,5 hay 1 500. null khi chuỗi chỉ có một cách hiểu.
 * Nhận cả số có dấu âm đứng đầu (ô tăng / giảm). Không dùng cho ô tiền (ở đó dấu chấm nhóm ba luôn là ngăn nghìn), cũng không dùng cho số phần mềm tự điền.
 */
export function ambiguousChoices(typed: string): { value: string; label: string }[] | null {
  const m = /^\s*(-?)\s*(\d{1,3})\.(\d{3})\s*$/.exec(cleanTyped(typed))
  if (!m) return null
  const sign = m[1] && '-', int = m[2].replace(/^0+(?=\d)/, ''), frac = m[3].replace(/0+$/, '')
  if (int === '0') return null   // 0.500: không ai viết không nghìn năm trăm
  const small = sign + (frac ? `${int}.${frac}` : int), big = sign + int + m[3]
  return [{ value: small, label: `${formatMoney(small)} (${wordsOf(small)})` }, { value: big, label: `${sign}${int} ${m[3]} (${wordsOf(big)})` }]
}
const wordsOf = (v: string) => { const w = amountInWords(v, '').trim(); return w.charAt(0).toLowerCase() + w.slice(1) }

/** Exchange rate (functional units per foreign unit, up to 6 decimals), same grammar as parseMoney; null if invalid. */
export function parseRate(input: string): string | null {
  return parseDecimal(input, 6)
}

/** Số nguyên không âm thuần chữ số ("30abc", "1e3", "-5", "3.5" → null; trống → null). parseInt sẽ lặng lẽ đọc "30abc" thành 30. */
export function parseWholeNumber(input: string): number | null {
  const t = cleanTyped(input).trim()
  return /^\d{1,9}$/.test(t) ? Number(t) : null
}

/** Số chứng từ gốc kèm theo: để trống là chưa ghi (khác với 0); sai định dạng thì báo lỗi, không lặng lẽ bỏ. */
export function attachedCount(input: string): number | null {
  if (input.trim() === '') return null
  const n = parseWholeNumber(input)
  if (n === null || n > 9999) throw new Error('Số chứng từ gốc kèm theo phải là số nguyên từ 0 đến 9999, hoặc để trống.')
  return n
}

/** Exact decimal addition on strings (up to 4 fraction digits) using BigInt. */
export function addMoney(values: string[]): string {
  const SCALE = 10000n
  let total = 0n
  for (const v of values) {
    if (!v || !DEC.test(v)) continue
    const neg = v.startsWith('-')
    const [i, f = ''] = (neg ? v.slice(1) : v).split('.')
    const scaled = BigInt(i) * SCALE + BigInt((f + '0000').slice(0, 4))
    total += neg ? -scaled : scaled
  }
  const neg = total < 0n
  const abs = neg ? -total : total
  const frac = (abs % SCALE).toString().padStart(4, '0').replace(/0+$/, '')
  return (neg ? '-' : '') + (abs / SCALE).toString() + (frac ? '.' + frac : '')
}

/** a − b trên chuỗi thập phân, không qua số thực. */
export const subMoney = (a: string, b: string): string => addMoney([a, b.startsWith('-') ? b.slice(1) : '-' + b])

/** Chuỗi hiện lại khi rời ô tiền: số đọc được thì tách nhóm nghìn, còn lại giữ nguyên chữ đang gõ để người dùng thấy mà sửa. */
export function moneyOnBlur(text: string, signed = false): string {
  const v = signed ? parseSignedMoney(text) : parseMoney(text)
  return v === null ? text : formatMoney(v)
}

/** Như trên cho ô số lượng, tỷ lệ, tỷ giá: nhận tới sáu số lẻ và dấu âm. Chuỗi đang chờ chọn cách hiểu được giữ nguyên. */
export function qtyOnBlur(text: string): string {
  const t = cleanTyped(text).trim(), neg = t.startsWith('-'), v = parseDecimal(neg ? t.slice(1) : t, 6)
  return v === null ? text : formatMoney((neg && !/^[0.]+$/.test(v) ? '-' : '') + v)
}

/**
 * Sửa tiếp một số đã tách nhóm nghìn: thêm hay xóa một chữ số làm lệch nhóm ("1.5007") hoặc trông như số có hai cách hiểu, nên bỏ các dấu chấm cũ; rời ô thì tách lại.
 * Dán cả cụm hoặc tự gõ dấu chấm là ý của người dùng nên giữ nguyên.
 */
export function editGrouped(before: string, after: string, inputType: string | undefined, data: string | null | undefined): string {
  const typing = inputType?.startsWith('delete') || ((inputType === 'insertText' || inputType === 'insertCompositionText') && !data?.includes('.'))
  return typing && /^-?[1-9]\d{0,2}(\.\d{3})+(,\d*)?$/.test(before) ? after.replace(/\./g, '') : after
}

/** Chữ mới trong ô sau một lần gõ; bỏ dấu chấm cũ thì giữ con trỏ ở đúng chỗ đang sửa. */
export function typedText(before: string, input: HTMLInputElement, event: Event): string {
  const { inputType, data } = event as InputEvent, text = input.value, next = editGrouped(before, text, inputType, data)
  if (next !== text) {
    const at = input.selectionStart ?? text.length, caret = at - (text.slice(0, at).split('.').length - 1)
    input.value = next; input.setSelectionRange(caret, caret)
  }
  return next
}

/** Số ngày ở ô tùy chọn: trống là không có; gõ sai thì báo lỗi có tên ô, không lặng lẽ bỏ. */
export function optionalDays(input: string, label: string): number | null {
  if (!input.trim()) return null
  const n = parseWholeNumber(input)
  if (n === null) throw new Error(`${label} "${input.trim()}" không hợp lệ: chỉ nhập số nguyên từ 0 trở lên, hoặc để trống.`)
  return n
}

/** Local calendar date (yyyy-mm-dd). Not toISOString(): that is UTC and gives yesterday before 07:00 in Vietnam. */
export const today = () => {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

/** Ngày (yyyy-mm-dd) theo giờ của máy. Máy chủ trả thời điểm theo giờ UTC, cắt chuỗi thì việc làm trước 7 giờ sáng bị ghi lùi một ngày. */
export function localDay(at: string | null | undefined): string | null {
  if (!at || at.length === 10) return at || null
  const d = new Date(at)
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

/** Ngày hiển thị kiểu Việt: 2026-10-19 → 19/10/2026 (cả thời điểm ISO có giờ, đổi sang giờ địa phương). Chuỗi không phải ngày giữ nguyên. */
export function formatDate(value: string | null | undefined): string {
  if (!value) return ''
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value)
  if (m) return `${m[3]}/${m[2]}/${m[1]}`
  if (/^\d{4}-\d{2}-\d{2}T/.test(value)) {
    const d = new Date(value)
    if (!Number.isNaN(d.getTime())) return `${String(d.getDate()).padStart(2, '0')}/${String(d.getMonth() + 1).padStart(2, '0')}/${d.getFullYear()}`
  }
  return value
}

/** Thời điểm hiển thị kiểu Việt: ISO (UTC) → 19/10/2026 14:30 theo giờ địa phương. */
export function formatDateTime(value: string | null | undefined): string {
  if (!value) return ''
  const d = new Date(value)
  if (!/^\d{4}-\d{2}-\d{2}T/.test(value) || Number.isNaN(d.getTime())) return formatDate(value)
  const p = (n: number) => String(n).padStart(2, '0')
  return `${p(d.getDate())}/${p(d.getMonth() + 1)}/${d.getFullYear()} ${p(d.getHours())}:${p(d.getMinutes())}`
}

/** Tháng hiển thị kiểu Việt: 2026-10-19 hoặc 2026-10 → 10/2026. */
export function formatMonth(value: string | null | undefined): string {
  const m = value ? /^(\d{4})-(\d{2})/.exec(value) : null
  return m ? `${m[2]}/${m[1]}` : (value ?? '')
}

/** Ngày đầu tháng hiện hành (yyyy-mm-dd, giờ địa phương) — mặc định "từ ngày" của mọi bộ lọc theo khoảng ngày. */
export const monthStart = () => today().slice(0, 8) + '01'

const DIGITS = ['không', 'một', 'hai', 'ba', 'bốn', 'năm', 'sáu', 'bảy', 'tám', 'chín']
const SCALES = ['', 'nghìn', 'triệu', 'tỷ', 'nghìn tỷ', 'triệu tỷ', 'tỷ tỷ']

function readGroup(n: number, leading: boolean): string {
  const h = Math.floor(n / 100), t = Math.floor(n / 10) % 10, u = n % 10
  const words: string[] = []
  if (!leading || h > 0) words.push(DIGITS[h], 'trăm')
  if (t === 0) { if (u > 0 && words.length > 0) words.push('linh') }
  else if (t === 1) words.push('mười')
  else words.push(DIGITS[t], 'mươi')
  if (u === 1 && t > 1) words.push('mốt')
  else if (u === 5 && t > 0) words.push('lăm')
  else if (u > 0) words.push(DIGITS[u])
  return words.join(' ')
}

/**
 * Amount in Vietnamese words for printed documents ("Bằng chữ"): "1250000" → "Một triệu hai trăm năm mươi nghìn đồng".
 * Works on the decimal string (no Number), integer part only; a fractional part is read digit by digit after "phẩy".
 */
export function amountInWords(value: string, unit = 'đồng'): string {
  if (!DEC.test(value)) return ''
  const neg = value.startsWith('-')
  const [intRaw, fracRaw] = (neg ? value.slice(1) : value).split('.')
  const int = intRaw.replace(/^0+(?=\d)/, '')
  const frac = (fracRaw ?? '').replace(/0+$/, '')
  if (int.length > 21) return ''
  const groups: number[] = []
  for (let end = int.length; end > 0; end -= 3) groups.unshift(Number(int.slice(Math.max(0, end - 3), end)))
  const parts: string[] = []
  groups.forEach((g, i) => {
    if (g === 0) return
    const scale = SCALES[groups.length - 1 - i]
    parts.push(readGroup(g, parts.length === 0) + (scale ? ' ' + scale : ''))
  })
  let text = parts.length ? parts.join(' ') : 'không'
  if (frac) text += ' phẩy ' + [...frac].map(d => DIGITS[Number(d)]).join(' ')
  text = (neg ? 'âm ' : '') + text + (unit ? ' ' + unit : '')
  return text.charAt(0).toUpperCase() + text.slice(1)
}
/**
 * Ô số tùy chọn (thuế suất, dung sai): để trống là "không có" (null); đã nhập mà sai định dạng thì báo lỗi
 * thay vì lặng lẽ coi như để trống — nếu không, "10%" sẽ lưu hóa đơn với thuế 0.
 */
export function optionalRate(input: string, label = 'Thuế suất'): string | null {
  if (input.trim() === '') return null
  if (input.endsWith(AMBIGUOUS_MARK)) throw new Error(`${label} "${input.slice(0, -AMBIGUOUS_MARK.length).trim()}" có hai cách hiểu: chọn số đúng ngay tại ô trước khi lưu.`)
  const parsed = parseMoney(input)
  if (parsed == null) throw new Error(`${label} "${input.trim()}" không hợp lệ: chỉ nhập số (ví dụ 10 hoặc 8,5), không kèm ký hiệu %.`)
  return parsed
}

/**
 * Ô số tiền, số lượng tùy chọn: để trống là null; đã nhập mà sai định dạng ("100.000đ") hay còn hai cách hiểu ("1.200?")
 * thì báo lỗi kèm tên ô, không lặng lẽ coi như để trống hay bằng 0.
 */
export function optionalAmount(input: string, label = 'Số tiền'): string | null {
  if (input.trim() === '') return null
  if (input.endsWith(AMBIGUOUS_MARK)) throw new Error(`${label} "${input.slice(0, -AMBIGUOUS_MARK.length).trim()}" có hai cách hiểu: chọn số đúng ngay tại ô trước khi lưu.`)
  const parsed = parseMoney(input)
  if (parsed == null) throw new Error(`${label} "${input.trim()}" không hợp lệ: chỉ nhập số (ví dụ 1.200 hoặc 12,5).`)
  return parsed
}

/** Số lượng của một dòng được phép bỏ (lệnh bán, phiếu giao): để trống hoặc 0 là không lấy dòng (null); gõ sai thì báo lỗi như `optionalAmount`, không lặng lẽ bỏ dòng. */
export function optionalQuantity(input: string, label = 'Số lượng'): string | null {
  const parsed = optionalAmount(input, label)
  return parsed != null && /^0(\.0+)?$/.test(parsed) ? null : parsed
}

/** Ngày yyyy-MM-dd lùi `days` ngày, hoặc null nếu chuỗi vào không phải ngày hợp lệ (ô ngày bị xóa trống). */
export function daysBefore(iso: string, days: number): string | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso)
  if (!m) return null
  const t = Date.UTC(Number(m[1]), Number(m[2]) - 1, Number(m[3]))
  if (Number.isNaN(t)) return null
  return new Date(t - days * 86_400_000).toISOString().slice(0, 10)
}

/** Ô CSV: bọc ngoặc kép và vô hiệu hóa công thức (ô bắt đầu bằng = + - @ hoặc ký tự điều khiển sẽ chạy như công thức trong Excel). */
export function csvCell(text: string): string {
  const safe = /^[=+\-@\t\r]/.test(text) ? `'${text}` : text
  return `"${safe.replace(/"/g, '""')}"`
}

/** Tích các số thập phân dạng chuỗi, làm tròn nửa lên tới `scale` chữ số lẻ; tính bằng BigInt. null nếu có thừa số không hợp lệ hoặc âm. */
export function mulMoney(factors: string[], scale: number): string | null {
  let n = 1n, frac = 0
  for (const f of factors) {
    if (!/^\d+(\.\d+)?$/.test(f)) return null
    const [i, d = ''] = f.split('.')
    n *= BigInt(i + d); frac += d.length
  }
  if (frac > scale) { const div = 10n ** BigInt(frac - scale); n = (n * 2n + div) / (div * 2n) } else n *= 10n ** BigInt(scale - frac)
  const s = n.toString().padStart(scale + 1, '0')
  const out = scale === 0 ? s : `${s.slice(0, -scale)}.${s.slice(-scale)}`.replace(/\.?0+$/, '')
  return out
}

/** part / whole của `total`, làm tròn nửa lên ở `scale` chữ số lẻ, tính bằng BigInt; null khi `whole` bằng 0. */
export function shareOf(total: string, part: string, whole: string, scale = 0): string | null {
  const read = (v: string) => { const [i, f = ''] = v.replace('-', '').split('.'); return { n: BigInt(i + f) * (v.startsWith('-') ? -1n : 1n), d: f.length } }
  const [t, p, w] = [read(total), read(part), read(whole)]
  if (w.n === 0n) return null
  let top = t.n * p.n * 10n ** BigInt(w.d + scale), low = w.n * 10n ** BigInt(t.d + p.d)
  if (low < 0n) { top = -top; low = -low }
  const neg = top < 0n, q = ((neg ? -top : top) * 2n + low) / (low * 2n), s = q.toString().padStart(scale + 1, '0')
  const text = scale ? `${s.slice(0, -scale)}.${s.slice(-scale)}`.replace(/\.?0+$/, '') : s
  return neg && q !== 0n ? `-${text}` : text
}
