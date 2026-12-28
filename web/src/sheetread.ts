// Reads the sheets of an .xlsx file, or a .csv / .txt file, into rows of text cells — no external library.
// Numbers stay text: a numeric xlsx cell gives its stored decimal text (Excel's 15-significant-digit precision), never a JS
// float in between. The server parses and validates every value; this only turns a file into a grid.

const dec = new TextDecoder('utf-8')

async function inflateRaw(data: Uint8Array): Promise<Uint8Array> {
  const stream = new Blob([data as Uint8Array<ArrayBuffer>]).stream().pipeThrough(new DecompressionStream('deflate-raw'))
  return new Uint8Array(await new Response(stream).arrayBuffer())
}

/** Entries of a zip archive (STORE or DEFLATE), read from the central directory. */
export async function readZip(bytes: Uint8Array): Promise<Map<string, Uint8Array>> {
  const v = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength)
  let end = -1
  for (let i = bytes.length - 22; i >= Math.max(0, bytes.length - 22 - 65535); i--)
    if (v.getUint32(i, true) === 0x06054b50) { end = i; break }
  if (end < 0) throw new Error('Tệp không phải .xlsx hợp lệ (không đọc được cấu trúc zip).')
  const count = v.getUint16(end + 10, true)
  let p = v.getUint32(end + 16, true)
  const out = new Map<string, Uint8Array>()
  for (let n = 0; n < count; n++) {
    if (v.getUint32(p, true) !== 0x02014b50) throw new Error('Tệp .xlsx bị hỏng.')
    const method = v.getUint16(p + 10, true)
    const size = v.getUint32(p + 20, true)
    const nameLen = v.getUint16(p + 28, true), extraLen = v.getUint16(p + 30, true), commentLen = v.getUint16(p + 32, true)
    const local = v.getUint32(p + 42, true)
    const name = dec.decode(bytes.subarray(p + 46, p + 46 + nameLen))
    const start = local + 30 + v.getUint16(local + 26, true) + v.getUint16(local + 28, true)
    const raw = bytes.subarray(start, start + size)
    if (method === 0) out.set(name, raw)
    else if (method === 8) out.set(name, await inflateRaw(raw))
    p += 46 + nameLen + extraLen + commentLen
  }
  return out
}

const unescapeXml = (s: string) => s.replace(/&(lt|gt|amp|quot|apos|#\d+|#x[0-9a-fA-F]+);/g, (_, e: string) =>
  e === 'lt' ? '<' : e === 'gt' ? '>' : e === 'amp' ? '&' : e === 'quot' ? '"' : e === 'apos' ? "'"
    : String.fromCodePoint(e[1] === 'x' ? parseInt(e.slice(2), 16) : parseInt(e.slice(1), 10)))

/** Concatenated text of the <t> runs of a shared / inline string, skipping phonetic hints (<rPh>). */
const textOf = (xml: string) => [...xml.replace(/<rPh\b[\s\S]*?<\/rPh>/g, '').matchAll(/<t\b[^>]*>([\s\S]*?)<\/t>/g)].map(m => unescapeXml(m[1])).join('')

function colName(i: number): string { let s = ''; for (let n = i + 1; n > 0; n = Math.floor((n - 1) / 26)) s = String.fromCharCode(65 + ((n - 1) % 26)) + s; return s }
const sizeOf = (rows: string[][]) => { let r = 0, c = 0; for (const x of rows) if (x.some(v => v !== '')) { r++; c = Math.max(c, x.length) } return { rows: r, cols: c } }

function colIndex(ref: string): number {
  let n = 0
  for (const ch of ref.replace(/\d+$/, '')) n = n * 26 + (ch.charCodeAt(0) - 64)
  return n - 1
}

/** Numeric cell text as a plain decimal string, limited to Excel's 15 significant digits ("1234.5599999999999" → "1234.56"). */
export function numberText(v: string): string {
  if (!/[eE]/.test(v) && v.replace(/[-.]/g, '').replace(/^0+/, '').length <= 15) return v
  const n = Number(v)
  if (!Number.isFinite(n)) return v
  let s = n.toPrecision(15)
  if (/e/.test(s)) s = n.toLocaleString('en-US', { useGrouping: false, maximumFractionDigits: 20 })
  return s.includes('.') ? s.replace(/0+$/, '').replace(/\.$/, '') : s
}

const xmlOf = (files: Map<string, Uint8Array>, name: string) => { const f = files.get(name); return f ? dec.decode(f) : undefined }

// ------------------------------------------------------------------ XML theo namespace (chỉ thẻ mở và thuộc tính, đủ cho workbook, quan hệ, kiểu ô)

const NS_XML = 'http://www.w3.org/XML/1998/namespace'
/** Quan hệ của tài liệu: bản Transitional (Excel thường ghi) và bản Strict. */
const NS_REL = ['http://schemas.openxmlformats.org/officeDocument/2006/relationships', 'http://purl.oclc.org/ooxml/officeDocument/relationships']
const NS_PKG_REL = 'http://schemas.openxmlformats.org/package/2006/relationships'

export interface XmlTag { ns: string; name: string; attrs: { ns: string; name: string; value: string }[]; depth: number }

/** Các thẻ mở theo thứ tự, tên và thuộc tính đã giải namespace; thứ tự thuộc tính, tiền tố, nháy đơn hay kép đều không ảnh hưởng. */
export function xmlTags(xml: string): XmlTag[] {
  const out: XmlTag[] = []
  const scopes: Record<string, string>[] = [{ xml: NS_XML }]
  const lookup = (prefix: string) => { for (let i = scopes.length - 1; i >= 0; i--) if (prefix in scopes[i]) return scopes[i][prefix]; return prefix === '' ? '' : undefined }
  const clean = xml.replace(/<!--[\s\S]*?-->/g, '').replace(/<!\[CDATA\[[\s\S]*?\]\]>/g, '').replace(/<\?[\s\S]*?\?>/g, '').replace(/<!DOCTYPE[^>]*>/gi, '')
  for (const m of clean.matchAll(/<(\/?)([A-Za-z_][\w.\-]*(?::[A-Za-z_][\w.\-]*)?)((?:\s+[^\s=/>]+\s*=\s*(?:"[^"]*"|'[^']*'))*)\s*(\/?)>/g)) {
    if (m[1]) { if (scopes.length > 1) scopes.pop(); continue }
    const raw = [...m[3].matchAll(/([^\s=/>]+)\s*=\s*(?:"([^"]*)"|'([^']*)')/g)].map(a => ({ qname: a[1], value: unescapeXml(a[2] ?? a[3] ?? '') }))
    const scope: Record<string, string> = {}
    for (const a of raw) { if (a.qname === 'xmlns') scope[''] = a.value; else if (a.qname.startsWith('xmlns:')) scope[a.qname.slice(6)] = a.value }
    scopes.push(scope)
    const split = (q: string, element: boolean) => { const i = q.indexOf(':'); const prefix = i < 0 ? '' : q.slice(0, i); return { ns: i < 0 && !element ? '' : lookup(prefix) ?? `?${prefix}`, name: i < 0 ? q : q.slice(i + 1) } }
    const el = split(m[2], true)
    out.push({ ...el, depth: scopes.length - 2, attrs: raw.filter(a => a.qname !== 'xmlns' && !a.qname.startsWith('xmlns:')).map(a => ({ ...split(a.qname, false), value: a.value })) })
    if (m[4]) scopes.pop()
  }
  return out
}
const attr = (t: XmlTag, name: string, ns: string | string[] = '') => t.attrs.find(a => a.name === name && (Array.isArray(ns) ? ns.includes(a.ns) : a.ns === ns))?.value
const isTrue = (v: string | undefined) => v === '1' || v === 'true'

/** Đường dẫn tuyệt đối trong gói zip của Target trong tệp quan hệ của phần `part`. */
function resolveTarget(part: string, target: string) {
  if (target.startsWith('/')) return target.slice(1)
  const stack = part.split('/').slice(0, -1)
  for (const seg of target.split('/')) { if (seg === '..') stack.pop(); else if (seg && seg !== '.') stack.push(seg) }
  return stack.join('/')
}
function relationships(files: Map<string, Uint8Array>, part: string): Map<string, string> {
  const dir = part.split('/').slice(0, -1).join('/'), file = part.split('/').pop()
  const xml = xmlOf(files, `${dir ? dir + '/' : ''}_rels/${file}.rels`)
  const out = new Map<string, string>()
  for (const t of xml ? xmlTags(xml) : []) if (t.name === 'Relationship' && (t.ns === NS_PKG_REL || t.ns === '')) {
    const id = attr(t, 'Id'), target = attr(t, 'Target')
    if (id && target && attr(t, 'TargetMode') !== 'External') out.set(id, resolveTarget(part, target))
  }
  return out
}

// ------------------------------------------------------------------ Kiểu ô ngày

/** Mã định dạng số dựng sẵn của Excel là ngày (không gồm định dạng chỉ có giờ). */
const BUILTIN_DATE = new Set([14, 15, 16, 17, 22, 27, 28, 29, 30, 31, 34, 35, 36, 50, 51, 52, 53, 54, 57, 58])
/** Định dạng tự đặt là ngày khi có ngày hoặc năm, hoặc có tháng mà không có giờ, giây (bỏ phần trong nháy, trong [..], ký tự thoát). */
export function isDateFormat(code: string): boolean {
  if (/\[(h+|m+|s+)\]/i.test(code)) return false
  const s = code.replace(/"[^"]*"/g, '').replace(/\[[^\]]*\]/g, '').replace(/\\./g, '').replace(/_.|\*./g, '').toLowerCase()
  if (/^general$/.test(s.trim())) return false
  return /[dy]/.test(s) || (/m/.test(s) && !/[hs]/.test(s))
}
function dateStyles(files: Map<string, Uint8Array>, part: string | undefined): boolean[] {
  const xml = part ? xmlOf(files, part) : undefined
  if (!xml) return []
  const tags = xmlTags(xml), custom = new Map<number, string>()
  for (const t of tags) if (t.name === 'numFmt') custom.set(Number(attr(t, 'numFmtId')), attr(t, 'formatCode') ?? '')
  const out: boolean[] = []
  let inXfs = -1
  for (const t of tags) {
    if (t.name === 'cellXfs') { inXfs = t.depth; continue }
    if (inXfs >= 0 && t.depth <= inXfs) inXfs = -1
    if (inXfs >= 0 && t.name === 'xf' && t.depth === inXfs + 1) {
      const id = Number(attr(t, 'numFmtId') ?? 0)
      out.push(custom.has(id) ? isDateFormat(custom.get(id)!) : BUILTIN_DATE.has(id))
    }
  }
  return out
}

/** Số ngày (serial) của Excel → yyyy-MM-dd theo hệ ngày 1900 hoặc 1904 của tệp; ngoài 1900–2200 thì null. */
export function serialDate(serial: number, date1904 = false): string | null {
  if (!Number.isFinite(serial) || serial < 1) return null
  const base = date1904 ? Date.UTC(1904, 0, 1) : Date.UTC(1899, 11, 30)
  const iso = new Date(base + Math.floor(serial) * 86400000).toISOString().slice(0, 10)
  return iso >= '1900-01-01' && iso <= '2200-12-31' ? iso : null
}

// ------------------------------------------------------------------ Đọc workbook

/** Ô không lấy được giá trị đúng: công thức chưa có kết quả lưu trong tệp. */
export interface CellProblem { ref: string; row: number; message: string }
export interface SheetData { name: string; hidden: boolean; rows: string[][]; problems: CellProblem[]; /** Số dòng, số cột có dữ liệu. */ size: { rows: number; cols: number } }
export interface WorkbookData { sheets: SheetData[]; /** Trang đang mở khi lưu tệp (nếu đang hiện), không thì trang hiện đầu tiên. */ active: number; date1904: boolean }

function readSheetXml(sheet: string, shared: string[], dates: boolean[], date1904: boolean, number: (v: string) => string) {
  const rows: string[][] = [], problems: CellProblem[] = []
  for (const r of sheet.matchAll(/<row\b([^>]*?)(?:\/>|>([\s\S]*?)<\/row>)/g)) {
    const rowNo = Number(/\br\s*=\s*["'](\d+)["']/.exec(r[1])?.[1] ?? rows.length + 1)
    const cells: string[] = []
    let next = 0
    for (const c of (r[2] ?? '').matchAll(/<c\b([^>]*?)(?:\/>|>([\s\S]*?)<\/c>)/g)) {
      const attrs = c[1], body = c[2] ?? ''
      const ref = /\br\s*=\s*["']([A-Z]+\d+)["']/.exec(attrs)?.[1]
      const col = ref ? colIndex(ref) : next
      next = col + 1
      const t = /\bt\s*=\s*["']([^"']+)["']/.exec(attrs)?.[1]
      const style = Number(/\bs\s*=\s*["'](\d+)["']/.exec(attrs)?.[1] ?? 0)
      const vv = /<v\b[^>]*>([\s\S]*?)<\/v>/.exec(body)?.[1]
      let text = ''
      if (/<f\b/.test(body) && (vv == null || vv === '') && t !== 'inlineStr')
        problems.push({ ref: ref ?? `${colName(col)}${rowNo}`, row: rowNo, message: 'là công thức chưa có kết quả lưu trong tệp' })
      else if (t === 's') text = shared[Number(vv)] ?? ''
      else if (t === 'inlineStr') text = textOf(body)
      else if (t === 'str' || t === 'e') text = unescapeXml(vv ?? '')
      else if (t === 'b') text = vv === '1' ? '1' : '0'
      else if (t === 'd') text = (vv ?? '').slice(0, 10)
      else if (vv != null) {
        const iso = dates[style] ? serialDate(Number(vv), date1904) : null
        text = iso ?? number(numberText(vv))
      }
      cells[col] = text
    }
    while (rows.length < rowNo - 1) rows.push([])
    rows.push(Array.from(cells, x => x ?? ''))
  }
  return { rows, problems, size: sizeOf(rows) }
}

/** Mọi trang tính theo thứ tự trong workbook, đọc quan hệ theo namespace. Không giải được trang nào thì báo lỗi, không tự lấy sheet1. */
export async function readWorkbook(bytes: Uint8Array, number: (v: string) => string = v => v): Promise<WorkbookData> {
  const files = await readZip(bytes)
  const office = xmlTags(xmlOf(files, '_rels/.rels') ?? '').find(t => t.name === 'Relationship' && /\/officeDocument$/.test(attr(t, 'Type') ?? ''))
  const book = office ? resolveTarget('', attr(office, 'Target') ?? '') : 'xl/workbook.xml'
  const workbook = book ? xmlOf(files, book) : undefined
  if (!book || !workbook) throw new Error('Tệp .xlsx không có phần workbook; lưu lại bằng Excel rồi chọn lại.')
  const rels = relationships(files, book)
  const tags = xmlTags(workbook)
  const date1904 = tags.some(t => t.name === 'workbookPr' && isTrue(attr(t, 'date1904')))
  const activeTab = Number(tags.find(t => t.name === 'workbookView')?.attrs.find(a => a.name === 'activeTab')?.value ?? 0)
  const declared = tags.filter(t => t.name === 'sheet').map(t => ({ name: attr(t, 'name') ?? '', state: attr(t, 'state') ?? 'visible', rid: attr(t, 'id', NS_REL) }))
  if (declared.length === 0) throw new Error('Tệp .xlsx không có trang tính nào.')
  // Phần kiểu ô: theo quan hệ có Type kết thúc bằng /styles.
  const relXml = xmlOf(files, `${book.split('/').slice(0, -1).join('/')}/_rels/${book.split('/').pop()}.rels`) ?? ''
  const styleRel = xmlTags(relXml).find(t => t.name === 'Relationship' && /\/styles$/.test(attr(t, 'Type') ?? ''))
  const dates = dateStyles(files, styleRel ? resolveTarget(book, attr(styleRel, 'Target') ?? '') : 'xl/styles.xml')
  const sharedRel = xmlTags(relXml).find(t => t.name === 'Relationship' && /\/sharedStrings$/.test(attr(t, 'Type') ?? ''))
  const sharedXml = xmlOf(files, sharedRel ? resolveTarget(book, attr(sharedRel, 'Target') ?? '') : 'xl/sharedStrings.xml') ?? ''
  const shared = [...sharedXml.matchAll(/<si\b[^>]*>([\s\S]*?)<\/si>/g)].map(m => textOf(m[1]))
  const sheets = declared.map(d => {
    const path = d.rid ? rels.get(d.rid) : undefined
    const xml = path ? xmlOf(files, path) : undefined
    if (!xml) throw new Error(`Không tìm thấy nội dung trang "${d.name}" theo quan hệ của workbook; lưu lại bằng Excel rồi chọn lại.`)
    return { name: d.name, hidden: d.state !== 'visible', ...readSheetXml(xml, shared, dates, date1904, number) }
  })
  const visible = sheets.findIndex(s => !s.hidden)
  if (visible < 0) throw new Error('Mọi trang tính trong tệp đều đang ẩn.')
  return { sheets, active: sheets[activeTab] && !sheets[activeTab].hidden ? activeTab : visible, date1904 }
}

/** Các ô sai của trang thành một câu báo lỗi; trống khi không có. */
export const problemText = (s: SheetData) => !s.problems.length ? '' :
  `Trang "${s.name}" có ${s.problems.length} ô là công thức chưa có kết quả (${s.problems.slice(0, 5).map(p => p.ref).join(', ')}${s.problems.length > 5 ? '…' : ''}). Mở tệp bằng Excel, để Excel tính xong rồi lưu lại, hoặc dán giá trị thay công thức.`

/** `number`: cách ghi ô kiểu số (mặc định giữ dấu chấm thập phân), để nơi nhận phân biệt được với chữ người dùng gõ. Đọc trang đang mở (hoặc trang hiện đầu tiên), hoặc trang `sheet`. Ô ngày trả yyyy-MM-dd. */
export async function readXlsx(bytes: Uint8Array, number: (v: string) => string = v => v, sheet?: number): Promise<string[][]> {
  const book = await readWorkbook(bytes, number)
  const s = book.sheets[sheet ?? book.active]
  if (!s) throw new Error('Không có trang tính đã chọn trong tệp.')
  return s.rows
}

/** CSV / tab-separated text: delimiter guessed from the first line (; , or tab), quotes per RFC 4180, BOM removed.
 * Dấu nháy mở mà không đóng, hoặc chữ đứng ngay sau dấu nháy đóng, là tệp sai cấu trúc: báo lỗi kèm số dòng, không đoán. */
export function parseCsv(text: string): string[][] {
  if (text.charCodeAt(0) === 0xfeff) text = text.slice(1)
  const firstLine = text.split(/\r?\n/, 1)[0] ?? ''
  const counts = [';', ',', '\t'].map(d => [d, firstLine.split(d).length] as const)
  const delim = counts.sort((a, b) => b[1] - a[1])[0][0]
  const rows: string[][] = []
  let row: string[] = [], cell = '', quoted = false, closed = false, line = 1, openedAt = 0
  for (let i = 0; i < text.length; i++) {
    const ch = text[i]
    if (quoted) {
      if (ch === '"' && text[i + 1] === '"') { cell += '"'; i++ }
      else if (ch === '"') { quoted = false; closed = true }
      else { if (ch === '\n') line++; cell += ch }
    } else if (ch === '"' && cell === '' && !closed) { quoted = true; openedAt = line }
    else if (ch === delim) { row.push(cell); cell = ''; closed = false }
    else if (ch === '\n' || ch === '\r') {
      if (ch === '\r' && text[i + 1] === '\n') i++
      row.push(cell); rows.push(row); row = []; cell = ''; closed = false; line++
    } else if (closed) throw new Error(`Dòng ${line} của tệp: có chữ ngay sau dấu nháy đóng của một ô; kiểm tra dấu nháy trong tệp.`)
    else cell += ch
  }
  if (quoted) throw new Error(`Dòng ${openedAt} của tệp: dấu nháy mở chưa được đóng, các dòng sau có thể bị gộp vào một ô. Sửa tệp rồi chọn lại.`)
  if (cell !== '' || row.length || closed) { row.push(cell); rows.push(row) }
  return rows
}

/** Tệp người dùng chọn: .xlsx (theo chữ ký nội dung) gồm mọi trang, hoặc CSV UTF-8 một trang. */
export type SheetFile = { kind: 'xlsx'; book: WorkbookData } | { kind: 'csv'; book: WorkbookData }
export async function readSheetBook(file: File, number?: (v: string) => string): Promise<SheetFile> {
  const bytes = new Uint8Array(await file.arrayBuffer())
  if (bytes[0] === 0x50 && bytes[1] === 0x4b) return { kind: 'xlsx', book: await readWorkbook(bytes, number) }
  if (/\.xls$/i.test(file.name)) throw new Error('Tệp .xls (Excel 97–2003) chưa hỗ trợ; lưu lại dưới dạng .xlsx hoặc CSV UTF-8.')
  const rows = parseCsv(dec.decode(bytes))
  return { kind: 'csv', book: { sheets: [{ name: file.name, hidden: false, rows, problems: [], size: sizeOf(rows) }], active: 0, date1904: false } }
}

/** Reads a user-chosen file: trang đang mở của .xlsx, hoặc CSV. Trang có công thức chưa có kết quả thì báo lỗi, không coi là ô trống. */
export async function readSheetFile(file: File, number?: (v: string) => string): Promise<string[][]> {
  const { book } = await readSheetBook(file, number)
  const s = book.sheets[book.active]
  const problem = problemText(s)
  if (problem) throw new Error(problem)
  return s.rows
}

/** Lower-case, no Vietnamese diacritics, single spaces — for matching column headers. */
export const headerKey = (s: string) => s.normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/gi, 'd').toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim()

/** Excel date serial → yyyy-MM-dd theo hệ ngày của tệp (mặc định 1900); chữ khác giữ nguyên. */
export function excelDate(v: string, date1904 = false): string {
  if (!/^\d{4,5}(\.\d+)?$/.test(v)) return v
  return serialDate(Number(v), date1904) ?? v
}

/** Ngày trong ô nhập từ tệp: yyyy-MM-dd hoặc dd/MM/yyyy (cũng nhận dấu . -) là chữ; số serial chỉ nhận khi `serial` (ô số của .xlsx).
 * Trả yyyy-MM-dd, hoặc lỗi khi không phải ngày có thật. */
export function readImportDate(raw: string, { serial = false, date1904 = false }: { serial?: boolean; date1904?: boolean } = {}): { value: string } | { error: string } {
  const text = raw.trim()
  let iso: string | null = null
  const dmy = /^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})$/.exec(text), ymd = /^(\d{4})-(\d{1,2})-(\d{1,2})$/.exec(text)
  if (ymd) iso = `${ymd[1]}-${ymd[2].padStart(2, '0')}-${ymd[3].padStart(2, '0')}`
  else if (dmy) iso = `${dmy[3]}-${dmy[2].padStart(2, '0')}-${dmy[1].padStart(2, '0')}`
  else if (/^\d+(\.\d+)?$/.test(text)) {
    if (!serial) return { error: `'${text}' là số, không phải ngày; ghi ngày dạng dd/mm/yyyy` }
    iso = serialDate(Number(text), date1904)
    if (!iso) return { error: `số ${text} không đổi được thành ngày` }
  }
  if (!iso) return { error: `'${text}' không phải ngày (dd/mm/yyyy hoặc yyyy-mm-dd)` }
  const d = new Date(`${iso}T00:00:00Z`)
  if (Number.isNaN(d.getTime()) || !d.toISOString().startsWith(iso) || iso < '1900-01-01' || iso > '2200-12-31') return { error: `'${text}' không phải ngày có thật` }
  return { value: iso }
}
