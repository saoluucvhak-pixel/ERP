/** Bộ lọc thông minh: tìm không phân biệt hoa thường và dấu tiếng Việt, nhiều từ (và), OR, NOT hoặc -từ, ngoặc, cụm trong ngoặc kép, trường kh:, tk:, vt:, so:, so sánh số tiền (>500tr, <= 2 tỷ, =100000, !=0, 10tr..50tr, <-5tr). Chỉ dùng để lọc hiển thị, không dùng để tính sổ. */

export function fold(s: string): string {
  return s.normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'd').toLowerCase()
}

/** Điều kiện số tiền; `value` là chuỗi thập phân chính xác ("1001000", "0.5"), không qua số thực. */
export interface AmountCond { op: '>' | '<' | '>=' | '<=' | '=' | '!='; value: string }
/** `errors`: điều kiện viết giống số tiền mà không đọc được; không âm thầm coi là từ khóa. */
export interface ParsedQuery { words: string[]; amounts: AmountCond[]; errors: string[]; /** Cây điều kiện; null là không có điều kiện. */ node?: SearchNode | null; /** Trường đã dùng (kh, tk…), để máy chủ biết cần đọc dòng chi tiết. */ fields?: SearchField[] }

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

/** Trường lọc trong ô tìm (kh:, tk:, vt:, so:). Cùng bảng với ListSearch.FieldNames ở máy chủ. */
export type SearchField = 'kh' | 'tk' | 'vt' | 'so'
const FIELD_NAMES: Record<string, SearchField> = { kh: 'kh', dt: 'kh', ncc: 'kh', tk: 'tk', vt: 'vt', so: 'so' }
export const FIELD_LABELS: Record<SearchField, string> = { kh: 'đối tượng', tk: 'tài khoản', vt: 'vật tư', so: 'số chứng từ' }

/** Cây điều kiện của ô tìm. Thứ tự ưu tiên: NOT (hoặc dấu -) trước, rồi OR, cuối cùng là các điều kiện đứng cạnh nhau (và). */
export type SearchNode =
  | { k: 'word'; w: string }
  | { k: 'amount'; c: AmountCond }
  | { k: 'field'; f: SearchField; v: string }
  | { k: 'not'; x: SearchNode }
  | { k: 'or'; xs: SearchNode[] }
  | { k: 'and'; xs: SearchNode[] }

/** Một từ đã tách: chữ thường, cụm trong ngoặc kép, ngoặc, hoặc từ có dấu - phía trước (không khớp). */
interface Tok { t: 'word' | 'phrase' | 'lp' | 'rp'; raw: string; neg: boolean; field: string }

const TOKEN = /(-?)(\p{L}+:)?"([^"]*)"|(-?\()|(\))|([^\s()"]+)/gu

/**
 * Tách từ và cụm, nối lại điều kiện số viết có khoảng trắng: "> 500 tr" là ">500tr", "> = 5tr" là ">=5tr". Cùng quy tắc với ListSearch.Terms.
 * "-từ", "-(…)" và -"cụm" là không khớp; kh:"cụm" là trường với giá trị có khoảng trắng.
 */
function tokens(q: string): Tok[] {
  const parts: Tok[] = []
  for (const m of q.normalize('NFC').matchAll(TOKEN)) {
    if (m[3] !== undefined) parts.push({ t: 'phrase', raw: m[3], neg: !!m[1], field: m[2] ?? '' })
    else if (m[4]) parts.push({ t: 'lp', raw: '(', neg: m[4].length > 1, field: '' })
    else if (m[5]) parts.push({ t: 'rp', raw: ')', neg: false, field: '' })
    else parts.push({ t: 'word', raw: m[6].replaceAll('≥', '>=').replaceAll('≤', '<=').replaceAll('≠', '!=').replaceAll('<>', '!='), neg: false, field: '' })
  }
  const out: Tok[] = []
  for (let i = 0; i < parts.length; i++) {
    const tok = parts[i]
    if (tok.t === 'word') {
      let raw = tok.raw
      const next = () => (i + 1 < parts.length && parts[i + 1].t === 'word' ? parts[i + 1].raw : '')
      while (OPERATOR_ONLY.test(raw) && (/^[<>=]*[-+.,]*\d/.test(next()) || OPERATOR_ONLY.test(next()))) raw += parts[++i].raw
      if (/^(?:[<>=!]+-?\d[\d.,]*|-?\d[\d.,]*\p{L}*\.\.-?\d[\d.,]*)$/u.test(raw) && /^\p{L}+$/u.test(next()) && (exponent(next()) ?? 0) > 0) raw += parts[++i].raw
      out.push({ ...tok, raw })
    } else out.push(tok)
  }
  return out
}

/** Đọc ô tìm thành cây điều kiện. `fields`: các trường danh sách này lọc được; trường khác báo lỗi. */
class Reader {
  errors: string[] = []
  words: string[] = []
  amounts: AmountCond[] = []
  used = new Set<SearchField>()
  private i = 0
  private items: ({ k: 'lp' | 'rp' | 'or' | 'not' } | { k: 'leaf'; node: SearchNode | null })[] = []
  private allow: readonly SearchField[]
  constructor(q: string, allow: readonly SearchField[]) {
    this.allow = allow
    const toks = tokens(q)
    for (let j = 0; j < toks.length; j++) {
      const tok = toks[j]
      if (tok.t === 'lp') { if (tok.neg) this.items.push({ k: 'not' }); this.items.push({ k: 'lp' }); continue }
      if (tok.t === 'rp') { this.items.push({ k: 'rp' }); continue }
      if (tok.t === 'word' && !tok.neg) {
        if (tok.raw === 'OR' || tok.raw === '|') { this.items.push({ k: 'or' }); continue }
        if (tok.raw === 'NOT') { this.items.push({ k: 'not' }); continue }
        if (tok.raw === 'AND') continue
      }
      let { raw, neg, field } = tok
      const phrase = tok.t === 'phrase'
      if (!phrase && /^-\p{L}/u.test(raw)) { neg = true; raw = raw.slice(1) }
      if (!phrase) { const f = /^(\p{L}+):(.*)$/u.exec(raw); if (f && FIELD_NAMES[plainText(f[1])]) { field = `${f[1]}:`; raw = f[2] } }
      let node: SearchNode | null
      if (field && FIELD_NAMES[plainText(field.slice(0, -1))]) {
        let value = raw
        if (!value && !phrase && j + 1 < toks.length && (toks[j + 1].t === 'phrase' || toks[j + 1].t === 'word') && !toks[j + 1].field && !['OR', '|', 'NOT', 'AND'].includes(toks[j + 1].raw)) value = toks[++j].raw

        node = this.field(field.slice(0, -1), value)
      } else if (phrase) {
        const w = plainText(field + raw)
        node = w ? this.word(w) : null
      } else node = this.plain(raw)
      if (node && neg) node = { k: 'not', x: node }
      this.items.push({ k: 'leaf', node })
    }
  }
  private word(w: string): SearchNode { this.words.push(w); return { k: 'word', w } }
  private plain(raw: string): SearchNode | null {
    const r = readAmount(raw)
    if (Array.isArray(r)) { this.amounts.push(...r); return r.length === 1 ? { k: 'amount', c: r[0] } : { k: 'and', xs: r.map(c => ({ k: 'amount' as const, c })) } }
    if (r) { this.errors.push(r.error); return null }
    const w = plainText(raw)
    return w ? this.word(w) : null
  }
  private field(name: string, raw: string): SearchNode | null {
    const f = FIELD_NAMES[plainText(name)], v = plainText(raw)
    if (!v) { this.errors.push(`Điều kiện "${name}:" chưa có giá trị (ví dụ ${name}:"Đại Hiệp").`); return null }
    if (!this.allow.includes(f)) { this.errors.push(`Danh sách này không lọc theo ${FIELD_LABELS[f]} (${name}:).`); return null }
    this.used.add(f)
    return { k: 'field', f, v }
  }
  private peek() { return this.items[this.i]?.k }
  /** Cả truy vấn: các điều kiện đứng cạnh nhau là "và". */
  read(): SearchNode | null {
    const node = this.and()
    while (this.i < this.items.length) {   // ")" thừa
      this.errors.push('Thừa dấu đóng ngoặc ")".'); this.i++
      const more = this.and()
      if (more) return null
    }
    return node
  }
  private and(): SearchNode | null {
    const xs: SearchNode[] = []
    while (this.i < this.items.length && this.peek() !== 'rp') {
      if (this.peek() === 'or') { this.errors.push('Từ OR cần điều kiện ở cả hai bên (ví dụ keo OR dăm).'); this.i++; continue }
      const x = this.or()
      if (x) xs.push(x)
    }
    return xs.length === 0 ? null : xs.length === 1 ? xs[0] : { k: 'and', xs }
  }
  private or(): SearchNode | null {
    const first = this.unary(), xs = first ? [first] : []
    while (this.peek() === 'or') {
      this.i++
      if (this.i >= this.items.length || this.peek() === 'rp' || this.peek() === 'or') { this.errors.push('Từ OR cần điều kiện ở cả hai bên (ví dụ keo OR dăm).'); break }
      const x = this.unary()
      if (x) xs.push(x)
    }
    return xs.length === 0 ? null : xs.length === 1 ? xs[0] : { k: 'or', xs }
  }
  private unary(): SearchNode | null {
    const it = this.items[this.i]
    if (!it) return null
    if (it.k === 'not') {
      this.i++
      if (this.i >= this.items.length || this.peek() === 'rp' || this.peek() === 'or') { this.errors.push('NOT hoặc dấu - cần một điều kiện phía sau (ví dụ -hủy).'); return null }
      const x = this.unary()
      return x ? { k: 'not', x } : null
    }
    if (it.k === 'lp') {
      this.i++
      const inner = this.and()
      if (this.peek() === 'rp') this.i++
      else this.errors.push('Thiếu dấu đóng ngoặc ")".')
      if (!inner) this.errors.push('Cặp ngoặc () chưa có điều kiện.')
      return inner
    }
    this.i++
    return it.k === 'leaf' ? it.node : null
  }
}

/** `fields`: các trường (kh:, tk:…) danh sách này lọc được; mặc định không trường nào. */
export function parseQuery(q: string, fields: readonly SearchField[] = []): ParsedQuery {
  const r = new Reader(q, fields), node = r.read()
  return { words: r.words, amounts: r.amounts, errors: r.errors, node, fields: [...r.used] }
}

function holds(c: AmountCond, v: string | number): boolean {
  const k = compareDecimal(v, c.value)
  if (k === null) return false
  switch (c.op) { case '>': return k > 0; case '<': return k < 0; case '>=': return k >= 0; case '<=': return k <= 0; case '!=': return k !== 0; default: return k === 0 }
}

/** Giá trị của các trường trên một dòng (đối tượng, tài khoản, vật tư): mỗi trường là danh sách chữ "mã tên". */
export type SearchFields = Partial<Record<SearchField, (string | null | undefined)[]>>
/** Một dòng của danh sách để so với ô tìm. `fields` là của cả chứng từ, `lines` là từng dòng chi tiết (thừa hưởng `fields`). */
export interface SearchRow { text: string; number?: string; amounts: (string | number | null)[]; fields?: SearchFields; lines?: SearchFields[] }

/** Nhánh chỉ gồm điều kiện số tiền (trừ "khác"): xét trên cùng một số tiền. */
const pureAmount = (n: SearchNode): boolean => n.k === 'amount' ? n.c.op !== '!=' : (n.k === 'and' || n.k === 'or') && n.xs.every(pureAmount)
/** Nhánh chỉ gồm trường của dòng chi tiết (kh, tk, vt): xét trên cùng một dòng. */
const pureLine = (n: SearchNode): boolean => n.k === 'field' ? n.f !== 'so' : (n.k === 'and' || n.k === 'or') && n.xs.every(pureLine)
const onValue = (n: SearchNode, v: string | number): boolean => n.k === 'amount' ? holds(n.c, v) : n.k === 'and' ? n.xs.every(x => onValue(x, v)) : n.k === 'or' ? n.xs.some(x => onValue(x, v)) : false
/** Tài khoản gõ toàn chữ số so theo đầu mã (tk:131 gồm 1311, 1312); còn lại so chữ có chứa. */
function fieldHit(f: SearchField, v: string, values: (string | null | undefined)[]): boolean {
  return values.some(x => { if (!x) return false; const p = plainText(x); return f === 'tk' && /^\d+$/.test(v) ? p.split(' ')[0].startsWith(v) : p.includes(v) })
}
const onLine = (n: SearchNode, line: SearchFields, head: SearchFields): boolean =>
  n.k === 'field' ? fieldHit(n.f, n.v, [...(line[n.f] ?? []), ...(head[n.f] ?? [])]) : n.k === 'and' ? n.xs.every(x => onLine(x, line, head)) : n.k === 'or' ? n.xs.some(x => onLine(x, line, head)) : false
const flat = (xs: SearchNode[]): SearchNode[] => xs.flatMap(x => (x.k === 'and' ? flat(x.xs) : [x]))

interface Doc { text: string; number: string; values: (string | number)[]; head: SearchFields; lines: SearchFields[] }
function evaluate(n: SearchNode, d: Doc): boolean {
  switch (n.k) {
    case 'word': return d.text.includes(n.w) || (n.w.length > 2 && d.number.includes(n.w))
    case 'amount': return n.c.op === '!=' ? d.values.length > 0 && d.values.every(v => holds(n.c, v)) : d.values.some(v => holds(n.c, v))
    case 'field': return n.f === 'so' ? fieldHit('so', n.v, [d.number]) : d.lines.some(l => onLine(n, l, d.head))
    case 'not': return !evaluate(n.x, d)
    case 'or': return n.xs.some(x => evaluate(x, d))
    case 'and': {
      // Điều kiện số tiền đứng cạnh nhau phải đúng trên cùng một số; trường kh, tk, vt đứng cạnh nhau phải đúng trên cùng một dòng chứng từ.
      const xs = flat(n.xs), money = xs.filter(pureAmount), line = xs.filter(x => !pureAmount(x) && pureLine(x)), rest = xs.filter(x => !pureAmount(x) && !pureLine(x))
      return (money.length === 0 || d.values.some(v => money.every(x => onValue(x, v))))
        && (line.length === 0 || d.lines.some(l => line.every(x => onLine(x, l, d.head))))
        && rest.every(x => evaluate(x, d))
    }
  }
}

/** Dòng có khớp truy vấn đã đọc không. Truy vấn có lỗi thì không khớp dòng nào. */
export function matchesParsed(p: ParsedQuery, row: SearchRow): boolean {
  if (p.errors.length) return false
  if (!p.node) return true
  const values = row.amounts.filter((v): v is string | number => v !== null && v !== '')
  const head = row.fields ?? {}
  return evaluate(p.node, { text: plainText(row.text), number: plainText(row.number ?? ''), values, head, lines: row.lines?.length ? row.lines : [{}] })
}

/**
 * Khớp khi mọi điều kiện đều đúng. Truy vấn có điều kiện sai thì không khớp dòng nào (màn hiện lý do qua `parseQuery(q).errors`), không bỏ điều kiện đó mà mở rộng kết quả.
 * Nhiều điều kiện cạnh nhau là "và"; OR (hoặc |) là "hoặc"; NOT hoặc dấu - phía trước là "không"; ngoặc để nhóm.
 * Dòng có nhiều số tiền thì đưa cả danh sách: một số thỏa mọi điều kiện là khớp, riêng "khác" (!=) phải đúng với mọi số.
 * `amount` nên là chuỗi thập phân máy chủ trả về; số (number) vẫn nhận để tương thích nhưng có thể đã lệch từ trước.
 * `row`: trường của dòng (kh:, tk:…) với danh sách lọc theo trường trên máy; `fields` là các trường danh sách nhận.
 */
export function matchesQuery(haystack: string, amount: string | number | null | (string | null)[], q: string, row?: { fields?: SearchFields; lines?: SearchFields[]; allow?: readonly SearchField[] }): boolean {
  const p = parseQuery(q, row?.allow ?? [])
  return matchesParsed(p, { text: haystack, amounts: Array.isArray(amount) ? amount : [amount], fields: row?.fields, lines: row?.lines })
}

/** Số tiền đọc cho người xem: 5000000 → 5.000.000; -1234,5. */
function showAmount(v: string): string {
  const [int, frac] = v.replace('-', '').split('.')
  return `${v.startsWith('-') ? '-' : ''}${int.replace(/\B(?=(\d{3})+(?!\d))/g, '.')}${frac ? `,${frac}` : ''}`
}
const OP_WORDS: Record<AmountCond['op'], string> = { '>': '>', '<': '<', '>=': '≥', '<=': '≤', '=': '=', '!=': '≠' }

/**
 * Diễn giải cây điều kiện bằng lời để người dùng thấy ô tìm hiểu thế nào ("a b OR c" là a và (b hoặc c)).
 * Ghi rõ nhóm điều kiện xét trên cùng một dòng chứng từ hoặc cùng một số tiền.
 */
export function describeQuery(n: SearchNode | null | undefined, inner = false): string {
  if (!n) return ''
  switch (n.k) {
    case 'word': return `có "${n.w}"`
    case 'amount': return `số tiền ${OP_WORDS[n.c.op]} ${showAmount(n.c.value)}`
    case 'field': return n.f === 'tk' && /^\d+$/.test(n.v) ? `tài khoản ${n.v}…` : `${FIELD_LABELS[n.f]} có "${n.v}"`
    case 'not': return `không ${n.x.k === 'and' || n.x.k === 'or' ? `(${describeQuery(n.x)})` : describeQuery(n.x)}`
    case 'or': { const t = n.xs.map(x => describeQuery(x, true)).join(' hoặc '); return inner ? `(${t})` : t }
    case 'and': {
      const xs = flat(n.xs), t = xs.map(x => describeQuery(x, true)).join(' và ')
      const notes = [...(xs.filter(x => !pureAmount(x) && pureLine(x)).length > 1 ? ['trên cùng một dòng'] : []), ...(xs.filter(pureAmount).length > 1 ? ['cùng một số tiền'] : [])]
      const body = notes.length ? `${t} (${notes.join(', ')})` : t
      return inner ? `(${body})` : body
    }
  }
}

/** Truy vấn có gì ngoài các từ thường (OR, NOT, trường, số tiền) thì đáng diễn giải lại cho người dùng. */
export const needsExplaining = (n: SearchNode | null | undefined): boolean => !!n && !(n.k === 'word' || (n.k === 'and' && n.xs.every(x => x.k === 'word')))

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
/**
 * Các mốc chọn nhanh theo lịch địa phương. "Tháng này" là đầu tháng đến hôm nay (chị chốt 20/10/2026); "Cả tháng này" là trọn tháng.
 * Tuần bắt đầu thứ Hai; "7 ngày qua", "30 ngày qua" gồm cả hôm nay.
 */
export function datePresets(now = new Date(), fiscal?: { from: string; to: string } | null): { key: string; label: string; from: string; to: string }[] {
  const y = now.getFullYear(), m = now.getMonth(), d = now.getDate(), dow = (now.getDay() + 6) % 7
  const q = Math.floor(m / 3) * 3
  return [
    { key: 'today', label: 'Hôm nay', from: ymd(now), to: ymd(now) },
    { key: 'yesterday', label: 'Hôm qua', from: ymd(new Date(y, m, d - 1)), to: ymd(new Date(y, m, d - 1)) },
    { key: 'week', label: 'Tuần này', from: ymd(new Date(y, m, d - dow)), to: ymd(now) },
    { key: 'lastweek', label: 'Tuần trước', from: ymd(new Date(y, m, d - dow - 7)), to: ymd(new Date(y, m, d - dow - 1)) },
    { key: 'last7', label: '7 ngày qua', from: ymd(new Date(y, m, d - 6)), to: ymd(now) },
    { key: 'last30', label: '30 ngày qua', from: ymd(new Date(y, m, d - 29)), to: ymd(now) },
    { key: 'month', label: 'Tháng này', from: ymd(new Date(y, m, 1)), to: ymd(now) },
    { key: 'fullmonth', label: 'Cả tháng này', from: ymd(new Date(y, m, 1)), to: ymd(new Date(y, m + 1, 0)) },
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
