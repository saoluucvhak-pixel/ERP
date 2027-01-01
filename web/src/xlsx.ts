// Trình ghi .xlsx không dùng thư viện ngoài: nhiều trang tính, chữ ghi thẳng trong ô, số có kiểu.
// Money stays a decimal string up to the file: numeric cells carry the exact decimal text in <v>, which Excel reads with a
// dot decimal separator whatever the Windows locale (a CSV would be misread under Vietnamese settings).

import { dateColumn, ISO_DATE, exportText, type Cell, type Column, type Section } from './cells.ts'
import { headRows } from './tablehead.ts'

const enc = new TextEncoder()

const CRC_TABLE = (() => {
  const t = new Uint32Array(256)
  for (let n = 0; n < 256; n++) {
    let c = n
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1
    t[n] = c >>> 0
  }
  return t
})()

export function crc32(data: Uint8Array): number {
  let c = 0xffffffff
  for (const b of data) c = CRC_TABLE[(c ^ b) & 0xff] ^ (c >>> 8)
  return (c ^ 0xffffffff) >>> 0
}

const esc = (s: string) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;')
  // XML 1.0 forbids most control characters.
  // oxlint-disable-next-line no-control-regex -- cố ý loại ký tự điều khiển XML 1.0 cấm
  .replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F]/g, '')

function colName(i: number): string {
  let s = ''
  for (i++; i > 0; i = Math.floor((i - 1) / 26)) s = String.fromCharCode(65 + ((i - 1) % 26)) + s
  return s
}

const NUM = /^-?\d+(\.\d+)?$/

/** Số ngày của Excel (hệ 1900) cho yyyy-MM-dd hoặc dd/MM/yyyy có thật; null nếu không phải một ngày. Tính theo UTC nên không lệch vì múi giờ. */
function dateSerial(v: string): number | null {
  const m = ISO_DATE.exec(v), n = m ? null : /^(\d{2})\/(\d{2})\/(\d{4})$/.exec(v)
  if (!m && !n) return null
  const [y, mo, d] = m ? [+m[1], +m[2], +m[3]] : [+n![3], +n![2], +n![1]]
  const t = new Date(Date.UTC(y, mo - 1, d))
  if (t.getUTCFullYear() !== y || t.getUTCMonth() !== mo - 1 || t.getUTCDate() !== d) return null
  const serial = Math.round(t.getTime() / 86400000) + 25569
  return serial > 60 ? serial : null   // trước 01/03/1900 Excel đếm sai một ngày: giữ chữ
}

/** "1000.0000" → "1000"; "-7.50" → "-7.5". Không đổi giá trị. */
const canonical = (v: string) => (v.includes('.') ? v.replace(/\.?0+$/, '') : v).replace(/^-(?=0(\.0*)?$)/, '')
/** Excel chỉ giữ 15 chữ số có nghĩa. */
const exact = (v: string) => v.replace(/[-.]/g, '').replace(/^0+/, '').replace(v.includes('.') ? /$/ : /0+$/, '').length <= 15

interface Look { fmt?: string; bold?: boolean; size?: number; border?: boolean; fill?: boolean; wrap?: boolean; align?: 'center' | 'right'; color?: string }

/** Gom các kiểu ô đã dùng thành styles.xml. */
class Styles {
  private readonly fmts = new Map<string, number>()
  private readonly fonts = new Map<string, number>([['<font><sz val="11"/><name val="Calibri"/></font>', 0]])
  private readonly xfs = new Map<string, number>([['<xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>', 0]])
  private static id(map: Map<string, number>, key: string, base = 0) { if (!map.has(key)) map.set(key, map.size + base); return map.get(key)! }
  of(l: Look): number {
    const font = Styles.id(this.fonts, `<font>${l.bold ? '<b/>' : ''}<sz val="${l.size ?? 11}"/>${l.color ? `<color rgb="${l.color}"/>` : ''}<name val="Calibri"/></font>`)
    const fmt = l.fmt ? Styles.id(this.fmts, l.fmt, 164) : 0
    const align = l.wrap || l.align ? `<alignment${l.align ? ` horizontal="${l.align}"` : ''} vertical="top"${l.wrap ? ' wrapText="1"' : ''}/>` : ''
    return Styles.id(this.xfs, `<xf numFmtId="${fmt}" fontId="${font}" fillId="${l.fill ? 2 : 0}" borderId="${l.border ? 1 : 0}" xfId="0"${fmt ? ' applyNumberFormat="1"' : ''}${font ? ' applyFont="1"' : ''}${l.fill ? ' applyFill="1"' : ''}${l.border ? ' applyBorder="1"' : ''}${align ? ` applyAlignment="1">${align}</xf>` : '/>'}`)
  }
  xml(): string {
    const side = (n: string) => `<${n} style="thin"><color rgb="FF8A8A8A"/></${n}>`
    return `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">` +
      (this.fmts.size ? `<numFmts count="${this.fmts.size}">${[...this.fmts].map(([f, id]) => `<numFmt numFmtId="${id}" formatCode="${f}"/>`).join('')}</numFmts>` : '') +
      `<fonts count="${this.fonts.size}">${[...this.fonts.keys()].join('')}</fonts>` +
      `<fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFE8EDF1"/><bgColor indexed="64"/></patternFill></fill></fills>` +
      `<borders count="2"><border><left/><right/><top/><bottom/><diagonal/></border><border>${side('left')}${side('right')}${side('top')}${side('bottom')}<diagonal/></border></borders>` +
      `<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>` +
      `<cellXfs count="${this.xfs.size}">${[...this.xfs.keys()].join('')}</cellXfs></styleSheet>`
  }
}

const textCell = (ref: string, v: string, s: number) => `<c r="${ref}"${s ? ` s="${s}"` : ''} t="inlineStr"><is><t xml:space="preserve">${esc(v)}</t></is></c>`

/** Một ô dữ liệu: số có đúng số lẻ của nó, ngày là ô ngày, còn lại là chữ (kể cả chữ bắt đầu bằng dấu bằng). */
function dataCell(st: Styles, ref: string, v: Cell, numeric: boolean, look: Look, dates: boolean): string {
  if (v == null || v === '') return look.border ? `<c r="${ref}" s="${st.of(look)}"/>` : ''
  if (numeric && NUM.test(v)) {
    const n = canonical(v), frac = n.split('.')[1]?.length ?? 0
    if (!exact(n)) return textCell(ref, n, st.of({ ...look, align: 'right' }))
    return `<c r="${ref}" s="${st.of({ ...look, fmt: '#,##0' + (frac ? '.' + '0'.repeat(frac) : '') })}"><v>${n}</v></c>`
  }
  const day = dates && !numeric ? dateSerial(v) : null
  if (day !== null) return `<c r="${ref}" s="${st.of({ ...look, fmt: 'dd/mm/yyyy' })}"><v>${day}</v></c>`
  return textCell(ref, dates ? exportText(v) : v, look.border || look.bold || look.wrap ? st.of(look) : 0)
}

const HEAD = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
const MAIN = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'
/** Độ rộng cột: không hẹp hơn số dài nhất, vì ô số hẹp quá Excel hiện toàn dấu thăng. */
const widths = (columns: Column[], rows: Cell[][]) => columns.map((c, i) => {
  const base = c.width ?? (c.numeric ? 18 : 24)
  if (!c.numeric) return base
  let long = 0
  for (const r of rows) { const n = r[i]?.length ?? 0; if (n > long) long = n }
  return Math.max(base, Math.min(48, Math.ceil(long * 1.34) + 2))
})
const colsXml = (w: number[]) => `<cols>${w.map((x, i) => `<col min="${i + 1}" max="${i + 1}" width="${x}" customWidth="1"/>`).join('')}</cols>`

/** Trang dữ liệu: một hàng tiêu đề, mỗi dòng một bản ghi, không ô ghép, có bộ lọc, cố định hàng đầu và cột nhận dạng. */
function dataSheet(st: Styles, columns: Column[], rows: Cell[][], w: number[], dates = true, filter = true): string {
  const head = st.of({ bold: true, fill: filter })
  const body = rows.map((row, ri) => `<row r="${ri + 2}">${columns.map((c, ci) => dataCell(st, `${colName(ci)}${ri + 2}`, !dates && dateColumn(c) ? exportText(row[ci] ?? "") : row[ci], !!c.numeric, {}, dates && dateColumn(c))).join('')}</row>`).join('')
  const pane = filter && columns.length > 1 ? '<pane xSplit="1" ySplit="1" topLeftCell="B2" activePane="bottomRight" state="frozen"/>' : '<pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/>'
  return `${HEAD}<worksheet xmlns="${MAIN}"><sheetViews><sheetView workbookViewId="0">${pane}</sheetView></sheetViews>${colsXml(w)}` +
    `<sheetData><row r="1">${columns.map((c, i) => textCell(`${colName(i)}1`, c.header, head)).join('')}</row>${body}</sheetData>` +
    (filter ? `<autoFilter ref="A1:${colName(columns.length - 1)}${rows.length + 1}"/>` : '') + '</worksheet>'
}

export interface ReportInfo {
  dataRows?: Cell[][]
  company: string; taxCode?: string | null; title: string; subtitle?: string
  /** Những điều người đọc phải biết trước khi dùng số: chưa đủ số, chưa khóa, chỉ là phần đã lọc… */
  warnings?: string[]
  /** Dòng cộng: chỉ có ở trang trình bày, không lẫn vào trang dữ liệu. */
  totals?: Cell[][]
  signers?: string[]
  /** Ký hiệu mẫu sổ và văn bản ban hành. */
  form?: string[]
  /** Dòng "Bộ phận" của mẫu chứng từ. */
  department?: string
  at?: string
  sections?: Section[]
  /** Các dòng chữ ở cuối mẫu, trước chỗ ký. */
  after?: string[]
  /** Các dòng chữ dưới chỗ ký. */
  tail?: string[]
}

/** Khổ A4 dọc hay ngang và số trang ngang: cỡ chữ in không nhỏ hơn khoảng 9 pt (thu tối đa còn 82%). */
function paper(w: number[]): { landscape: boolean; across: number } {
  const total = w.reduce((a, b) => a + b, 0), fits = (mm: number) => mm / 1.95 / 0.82   // một đơn vị độ rộng cột ≈ 1,95 mm ở cỡ 11
  if (total <= fits(190)) return { landscape: false, across: 1 }
  if (total <= fits(277)) return { landscape: true, across: 1 }
  return { landscape: true, across: Math.ceil((total - w[0]) / (fits(277) - w[0])) }
}

/** Trang trình bày để đọc, in, ký: thông tin đơn vị, tên, kỳ, cảnh báo, bảng có dòng cộng, chỗ ký. */
function shownSheet(st: Styles, columns: Column[], rows: Cell[][], w: number[], info: ReportInfo, notes: string[]): { xml: string; headFrom: number; headRow: number; last: number } {
  const out: string[] = []
  let r = 0
  const line = (v: string, look: Look) => { r++; if (v) out.push(`<row r="${r}">${textCell(`A${r}`, v, st.of(look))}</row>`) }
  line(info.company, { bold: true })
  if (info.taxCode) line(`Mã số thuế: ${info.taxCode}`, {})
  if (info.department) line(info.department, {})
  for (const x of info.form ?? []) line(x, {})
  line(info.title, { bold: true, size: 16, color: 'FF16324A' })
  for (const x of info.subtitle?.split('\n') ?? []) line(x, {})
  for (const x of info.warnings ?? []) line(`Lưu ý: ${x}`, { bold: true, color: 'FFB42318' })
  for (const x of notes) line(x, {})
  line('', {})
  const headFrom = r + 1, head = headRows(columns), merges: string[] = []
  const row = (cells: string[]) => out.push(`<row r="${r}">${cells.join('')}</row>`)
  const headCells = (texts: string[]) => { r++; row(texts.map((t, i) => textCell(`${colName(i)}${r}`, t, st.of({ bold: true, fill: true, border: true, wrap: true, align: 'center' })))) }
  for (const [k, cells] of head.rows.entries()) {
    const texts = Array<string>(columns.length).fill('')
    for (const c of cells) {
      texts[c.at] = c.text
      if (c.span > 1 || c.down > 1) merges.push(`${colName(c.at)}${headFrom + k}:${colName(c.at + c.span - 1)}${headFrom + k + c.down - 1}`)
    }
    headCells(texts)
  }
  if (head.letters.length) headCells(head.letters)
  const headRow = r
  const put = (cells: Cell[], bold: boolean) => { r++; row(columns.map((c, i) => dataCell(st, `${colName(i)}${r}`, cells[i], !!c.numeric, { border: true, bold, wrap: !c.numeric }, dateColumn(c)))) }
  for (const x of rows) put(x, false)
  for (const x of info.totals ?? []) put(x, true)
  for (const x of info.after ?? []) line(x, {})
  const signers = info.signers ?? []
  if (signers.length) {
    r += 2
    const step = Math.max(1, Math.floor(columns.length / signers.length))
    const at = (i: number) => colName(i * step)
    if (columns.length >= signers.length) {
      row(signers.map((s, i) => textCell(`${at(i)}${r}`, s, st.of({ bold: true }))))
      r++; row(signers.map((_, i) => textCell(`${at(i)}${r}`, '(Ký, họ tên)', 0)))
    } else for (const s of signers) { row([textCell(`A${r}`, `${s} (ký, họ tên): ………………………`, st.of({ bold: true }))]); r += 2 }
    r += 3
  }
  for (const x of info.tail ?? []) line(x, {})
  const p = paper(w)
  const xml = `${HEAD}<worksheet xmlns="${MAIN}"><sheetPr><pageSetUpPr fitToPage="1"/></sheetPr><sheetViews><sheetView showGridLines="0" tabSelected="1" workbookViewId="0">` +
    `<pane ySplit="${headRow}" topLeftCell="A${headRow + 1}" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>${colsXml(w)}<sheetData>${out.join('')}</sheetData>` +
    (merges.length ? `<mergeCells count="${merges.length}">${merges.map(m => `<mergeCell ref="${m}"/>`).join('')}</mergeCells>` : '') +
    `<pageMargins left="0.4" right="0.4" top="0.55" bottom="0.6" header="0.3" footer="0.3"/><pageSetup paperSize="9" orientation="${p.landscape ? 'landscape' : 'portrait'}" fitToWidth="${p.across}" fitToHeight="0"/>` +
    `<headerFooter><oddFooter>&amp;L${esc(info.title.slice(0, 120).replace(/[\uD800-\uDBFF]$/, '').replace(/&/g, '&&'))}&amp;RTrang &amp;P/&amp;N</oddFooter></headerFooter></worksheet>`
  return { xml, headFrom, headRow, last: r }
}

/** Tên trang tính hợp lệ, không trùng nhau (không phân biệt hoa thường) sau khi cắt còn 31 ký tự. */
export function sheetNames(names: string[]): string[] {
  const used = new Set<string>()
  return names.map(raw => {
    const base = raw.replace(/[\\/?*[\]:]/g, ' ').replace(/^'+|'+$/g, '').trim().slice(0, 31).trim() || 'Sheet1'
    let name = base
    for (let n = 2; used.has(name.toLowerCase()); n++) { const tail = ` (${n})`; name = base.slice(0, 31 - tail.length) + tail }
    used.add(name.toLowerCase())
    return name
  })
}

function workbook(sheets: { name: string; xml: string }[], st: Styles, defined = ''): Uint8Array {
  const rel = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships', ct = 'application/vnd.openxmlformats-officedocument.spreadsheetml'
  const files: [string, string][] = [
    ['[Content_Types].xml', `${HEAD}<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">` +
      `<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>` +
      `<Override PartName="/xl/workbook.xml" ContentType="${ct}.sheet.main+xml"/>` +
      sheets.map((_, i) => `<Override PartName="/xl/worksheets/sheet${i + 1}.xml" ContentType="${ct}.worksheet+xml"/>`).join('') +
      `<Override PartName="/xl/styles.xml" ContentType="${ct}.styles+xml"/></Types>`],
    ['_rels/.rels', `${HEAD}<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="${rel}/officeDocument" Target="xl/workbook.xml"/></Relationships>`],
    ['xl/workbook.xml', `${HEAD}<workbook xmlns="${MAIN}" xmlns:r="${rel}"><sheets>${sheets.map((s, i) => `<sheet name="${esc(s.name)}" sheetId="${i + 1}" r:id="rId${i + 1}"/>`).join('')}</sheets>${defined && `<definedNames>${defined}</definedNames>`}</workbook>`],
    ['xl/_rels/workbook.xml.rels', `${HEAD}<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">` +
      sheets.map((_, i) => `<Relationship Id="rId${i + 1}" Type="${rel}/worksheet" Target="worksheets/sheet${i + 1}.xml"/>`).join('') +
      `<Relationship Id="rId${sheets.length + 1}" Type="${rel}/styles" Target="styles.xml"/></Relationships>`],
    ['xl/styles.xml', st.xml()],
    ...sheets.map((s, i): [string, string] => [`xl/worksheets/sheet${i + 1}.xml`, s.xml]),
  ]
  return zipStore(files.map(([n, s]) => [n, enc.encode(s)]))
}

/** Tệp một trang tính đơn giản (tệp mẫu để nhập dữ liệu): ngày là chữ dd/MM/yyyy như người dùng gõ. */
export function buildXlsx(sheetName: string, columns: Column[], rows: Cell[][]): Uint8Array {
  const st = new Styles()
  return workbook([{ name: sheetNames([sheetName])[0], xml: dataSheet(st, columns, rows, widths(columns, rows), false, false) }], st)
}

/** Số hàng tối đa của một trang tính Excel. */
const MAX_ROWS = 1_048_576

/** Tệp xuất báo cáo: một trang trình bày và một (hoặc nhiều) trang dữ liệu để lọc, tính, đối chiếu; cả hai lấy cùng một tập dòng. */
export function buildReport(sheetName: string, columns: Column[], rows: Cell[][], info: ReportInfo, maxRows = MAX_ROWS): Uint8Array {
  const st = new Styles(), w = widths(columns, [...rows, ...(info.totals ?? [])])
  if (maxRows < 2 || !Number.isInteger(maxRows)) throw new Error("Giới hạn trang Excel không hợp lệ.")
  const chunk = maxRows - 1, pieces: Cell[][][] = []
  const raw = info.dataRows ?? rows
  for (let i = 0; i === 0 || i < raw.length; i += chunk) pieces.push(raw.slice(i, i + chunk))
  const extra = (info.sections ?? []).flatMap(s => {
    const sheets: Section[] = []
    for (let i = 0; i === 0 || i < s.rows.length; i += chunk) sheets.push({ ...s, rows: s.rows.slice(i, i + chunk) })
    return sheets
  })
  const [shown, ...rest] = sheetNames([sheetName, ...pieces.map(() => 'Dữ liệu'), ...extra.map(s => s.name)]), names = rest.slice(0, pieces.length), extraNames = rest.slice(pieces.length)
  const countText = (cols: Column[], values: Cell[][]) => values.reduce((n, r) => n + cols.filter((c, i) => { const v = r[i]; return c.numeric && v != null && NUM.test(v) && !exact(canonical(v)) }).length, 0)
  const rounded = countText(columns, rows) + countText(columns, info.totals ?? []) +
    extra.reduce((sum, s) => sum + countText(s.columns, s.rows), 0)
  // Không đủ chỗ cho phần đầu và dòng cộng trên một trang thì trang trình bày chỉ liệt kê phạm vi, số liệu ở các trang dữ liệu.
  const split = pieces.length > 1 || rows.length + 40 > MAX_ROWS
  const secondary = extra.reduce((sum, s) => sum + s.rows.length, 0)
  const notes = [
    ...(info.sections ?? []).flatMap(s => (s.totals ?? []).map(row => s.name + ' — ' + row.map((v, i) => v == null || v === '' ? '' : s.columns[i]?.numeric ? s.columns[i].header + ' ' + v : v).filter(Boolean).join(' · '))),
    `Số dòng: ${rows.length + secondary}${secondary ? ` (${rows.length} chính, ${secondary} phụ)` : ''}${info.at ? `. Tạo lúc ${info.at}` : ''}`,
    ...(rounded ? [`${rounded} ô có hơn 15 chữ số có nghĩa được ghi nguyên văn dạng chữ, vì Excel chỉ giữ 15 chữ số; các ô này không vào phép cộng của Excel.`] : []),
    ...(split ? pieces.map((p, i) => `${names[i]}: dòng ${i * chunk + 1} đến ${i * chunk + p.length}`) : []),
    ...(extra.length ? [`Bảng phụ ở các trang: ${extra.map((s, i) => `${extraNames[i]} (${s.rows.length} dòng)`).join(', ')}`] : [])]
  const front = shownSheet(st, columns, split ? [] : rows, w, info, notes)
  const q = (n: string) => `'${esc(n.replace(/'/g, "''"))}'!`, end = colName(columns.length - 1)
  const across = paper(w).across > 1 ? `${q(shown)}$A:$A,` : ''
  const defined = names.map((n, i) => `<definedName name="_xlnm._FilterDatabase" localSheetId="${i + 1}" hidden="1">${q(n)}$A$1:$${end}$${pieces[i].length + 1}</definedName>`).join('') +
    extra.map((s, i) => `<definedName name="_xlnm._FilterDatabase" localSheetId="${i + 1 + names.length}" hidden="1">${q(extraNames[i])}$A$1:$${colName(s.columns.length - 1)}$${s.rows.length + 1}</definedName>`).join('') +
    `<definedName name="_xlnm.Print_Area" localSheetId="0">${q(shown)}$A$1:$${end}$${front.last}</definedName>` +
    `<definedName name="_xlnm.Print_Titles" localSheetId="0">${across}${q(shown)}$${front.headFrom}:$${front.headRow}</definedName>`
  return workbook([{ name: shown, xml: front.xml }, ...pieces.map((p, i) => ({ name: names[i], xml: dataSheet(st, columns, p, w) })),
    ...extra.map((s, i) => ({ name: extraNames[i], xml: dataSheet(st, s.columns, s.rows, widths(s.columns, s.rows)) }))], st, defined)
}

/** Zip archive with STORE entries (no compression), UTF-8 names. */
export function zipStore(entries: [string, Uint8Array][]): Uint8Array {
  const parts: Uint8Array[] = []
  const central: Uint8Array[] = []
  let offset = 0
  for (const [name, data] of entries) {
    const nameBytes = enc.encode(name)
    const crc = crc32(data)
    const local = new DataView(new ArrayBuffer(30))
    local.setUint32(0, 0x04034b50, true); local.setUint16(4, 20, true); local.setUint16(6, 0x0800, true); local.setUint16(8, 0, true)
    local.setUint32(14, crc, true); local.setUint32(18, data.length, true); local.setUint32(22, data.length, true); local.setUint16(26, nameBytes.length, true)
    parts.push(new Uint8Array(local.buffer), nameBytes, data)
    const cen = new DataView(new ArrayBuffer(46))
    cen.setUint32(0, 0x02014b50, true); cen.setUint16(4, 20, true); cen.setUint16(6, 20, true); cen.setUint16(8, 0x0800, true)
    cen.setUint32(16, crc, true); cen.setUint32(20, data.length, true); cen.setUint32(24, data.length, true); cen.setUint16(28, nameBytes.length, true)
    cen.setUint32(42, offset, true)
    central.push(new Uint8Array(cen.buffer), nameBytes)
    offset += 30 + nameBytes.length + data.length
  }
  const centralSize = central.reduce((n, p) => n + p.length, 0)
  const end = new DataView(new ArrayBuffer(22))
  end.setUint32(0, 0x06054b50, true); end.setUint16(8, entries.length, true); end.setUint16(10, entries.length, true)
  end.setUint32(12, centralSize, true); end.setUint32(16, offset, true)
  const all = [...parts, ...central, new Uint8Array(end.buffer)]
  const out = new Uint8Array(all.reduce((n, p) => n + p.length, 0))
  let pos = 0
  for (const p of all) { out.set(p, pos); pos += p.length }
  return out
}

/** Offers workbook bytes as a download. */
function save(fileName: string, bytes: Uint8Array) {
  const blob = new Blob([bytes as Uint8Array<ArrayBuffer>], { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = fileName.endsWith('.xlsx') ? fileName : `${fileName}.xlsx`
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}
/** Tệp mẫu để nhập dữ liệu. Xuất số liệu thì dùng ExportButton (xin phép máy chủ trước). */
export const downloadXlsx = (fileName: string, sheetName: string, columns: Column[], rows: Cell[][]) => save(fileName, buildXlsx(sheetName, columns, rows))
export const downloadReport = (fileName: string, sheetName: string, columns: Column[], rows: Cell[][], info: ReportInfo) => save(fileName, buildReport(sheetName, columns, rows, info))
