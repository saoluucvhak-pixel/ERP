import { isNumber, type FormDefinition, type FormField, type Row, runForm } from './formcalc.ts'
import { formatMoney, parseMoney } from './money.ts'
import { readCell, type DotMeaning, type PasteCell, type PasteColumn } from './pastetable.ts'
import { excelDate, headerKey } from './sheetread.ts'

/** Ô nhập trên màn: số giữ đúng chữ người dùng gõ ("1.234,5"), danh mục giữ ID. */
export type Typed = Record<string, string>
export interface Choice { id: string; code: string; name: string; unit?: string | null; isActive?: boolean }
/** Khai báo và danh mục máy chủ trả về cho một nhóm mẫu. */
export interface FormSetup { forms: FormDefinition[]; decimals: number; functionalCurrency: string; currencies: string[]; partners: Choice[]; employees: Choice[]; items: Choice[]; assets: Choice[]; cashAccounts: Choice[] }

export const isEditable = (f: FormField) => !f.computed && !f.server
export const choicesOf = (setup: FormSetup, f: FormField): Choice[] | null => (f.type === 'employee' ? setup.employees : f.type === 'item' ? setup.items : f.type === 'asset' ? setup.assets : f.type === 'cashAccount' ? setup.cashAccounts : null)

export const toTyped = (fields: FormField[], row: Row): Typed => Object.fromEntries(fields.filter(isEditable).map(f => { const v = row[f.key] ?? ''; return [f.key, v && isNumber(f) ? formatMoney(v) : v] }))
export const blankTyped = (fields: FormField[]): Typed => Object.fromEntries(fields.filter(isEditable).map(f => [f.key, f.initial ?? '']))
export const isBlankLine = (fields: FormField[], line: Typed) => fields.filter(isEditable).every(f => !line[f.key]?.trim())

/** Đưa chữ đang gõ về dạng gửi máy chủ. `bad`: tên các ô chưa đọc được; ô đó để trống trong lúc tính thử. */
export function fromTyped(fields: FormField[], typed: Typed): { row: Row; bad: string[] } {
  const row: Row = {}, bad: string[] = []
  for (const f of fields.filter(isEditable)) {
    const text = typed[f.key]?.trim() ?? ''
    if (!text) continue
    const v = isNumber(f) ? parseMoney(text) : text
    if (v === null) bad.push(f.label); else row[f.key] = v
  }
  return { row, bad }
}

// ------------------------------------------------------------------ Tệp Excel

export interface FileRow { line: number; cells: Record<string, PasteCell>; error: boolean }
export interface FileLines { fields: FormField[]; rows: FileRow[]; missing: string[]; unknown: string[] }
/** Ô kiểu số trong tệp .xlsx ghi lại bằng dấu phẩy thập phân, nên 35.125 không bị đọc thành ba mươi lăm nghìn. */
export const excelNumber = (v: string) => v.replace('.', ',')
/** Tên cột để người dùng tìm mã trong tệp. */
const CODE_NAMES: Record<string, string[]> = { employee: ['ma nhan vien', 'ma nv', 'ma so nhan vien', 'ma'], item: ['ma vat tu', 'ma hang', 'ma so', 'ma'], asset: ['ma tai san', 'so hieu tscd', 'so the tscd', 'ma so', 'ma'] }
const kindOf = (f: FormField, foreign: boolean): PasteColumn['kind'] => (f.type in CODE_NAMES ? 'code' : f.type === 'money' ? 'money' : f.type === 'price' ? (foreign ? 'quantity' : 'money') : isNumber(f) ? 'quantity' : 'text')
/** Các cột của tệp mẫu: ô nhập trước, cột phần mềm tính để sau, chỉ để so. */
export const fileFields = (def: FormDefinition) => [...def.lines.filter(isEditable), ...def.lines.filter(f => f.computed)]

function readDate(raw: string): PasteCell {
  const text = raw.trim(), iso = excelDate(text.replace(',', '.')), m = /^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})$/.exec(text)
  const value = m ? `${m[3]}-${m[2].padStart(2, '0')}-${m[1].padStart(2, '0')}` : iso
  if (!text) return { text, value: '' }
  const day = new Date(`${value}T00:00:00Z`)
  return /^\d{4}-\d{2}-\d{2}$/.test(value) && !Number.isNaN(day.getTime()) && day.toISOString().startsWith(value) ? { text, value } : { text, value: '', error: 'không phải ngày hợp lệ (dd/mm/yyyy)' }
}

/** Đọc bảng trong tệp: tìm dòng tiêu đề trong 20 dòng đầu, dừng ở dòng "Cộng". null khi không thấy tiêu đề. */
export function readFileLines(grid: string[][], def: FormDefinition, setup: FormSetup, { foreign = false, dots }: { foreign?: boolean; dots?: DotMeaning } = {}): FileLines | null {
  const fields = fileFields(def), names = fields.map(f => [headerKey(f.label), ...(f.aliases ?? []), ...(CODE_NAMES[f.type] ?? [])])
  for (let h = 0; h < Math.min(20, grid.length); h++) {
    const keys = grid[h].map(headerKey), at = fields.map(() => -1)
    // Tên đúng như tệp mẫu được nhận trước, tên gọi khác nhận sau, mỗi cột của tệp chỉ dùng một lần.
    for (const exact of [true, false]) names.forEach((ns, i) => { if (at[i] < 0) at[i] = keys.findIndex((k, c) => !!k && !at.includes(c) && (exact ? k === ns[0] : ns.includes(k))) })
    if (at.filter(i => i >= 0).length < 2) continue
    const body = grid.slice(h + 1), end = body.findIndex(r => r.some(c => /^(tong )?cong$/.test(headerKey(c))))
    const rows = (end < 0 ? body : body.slice(0, end)).map((r, i) => ({ r, line: h + 2 + i })).filter(({ r }) => at.some(c => c >= 0 && r[c]?.trim())).map(({ r, line }): FileRow => {
      const cells = Object.fromEntries(fields.map((f, i) => {
        const raw = at[i] < 0 ? '' : r[at[i]] ?? ''
        const cell = f.type === 'date' ? readDate(raw) : readCell({ key: f.key, label: f.label, kind: kindOf(f, foreign), codes: choicesOf(setup, f) ?? undefined, optional: true }, raw, dots)
        const digits = f.type === 'money' ? setup.decimals : 4, tooFine = isNumber(f) && !cell.error && (parseMoney(cell.value)?.split('.')[1]?.length ?? 0) > digits
        return [f.key, tooFine && !f.computed ? { ...cell, error: `tối đa ${digits} chữ số lẻ` } : f.computed ? { ...cell, error: undefined } : cell]
      }))
      return { line, cells, error: Object.values(cells).some(c => c.error) }
    })
    for (const f of fields.filter(f => f.unique)) {
      const first = new Map<string, number>()
      for (const row of rows) {
        const c = row.cells[f.key]
        if (!c.value || c.error) continue
        const seen = first.get(c.value)
        if (seen === undefined) first.set(c.value, row.line); else { row.cells[f.key] = { ...c, error: `trùng dòng ${seen}` }; row.error = true }
      }
    }
    return { fields: fields.filter((_, i) => at[i] >= 0), rows, missing: fields.filter((f, i) => f.required && isEditable(f) && at[i] < 0).map(f => f.label), unknown: grid[h].filter((c, i) => c.trim() && !at.includes(i)) }
  }
  return null
}

export const fileTyped = (def: FormDefinition, r: FileRow): Typed => Object.fromEntries(def.lines.filter(isEditable).map(f => [f.key, r.cells[f.key]?.value ?? '']))

/** Cột tệp có số khác số phần mềm tính ra: báo cho người nhập biết, không tự lấy số của tệp. */
export function fileDifferences(def: FormDefinition, file: FileLines, header: Row, decimals: number): string[] {
  const marked = new Set<string>(), { lines } = runForm(def, header, file.rows.map(r => fromTyped(def.lines, fileTyped(def, r)).row), decimals, (set, i) => marked.add(`${i}|${set}`))
  return file.rows.flatMap((r, i) => file.fields.filter(f => isNumber(f) && (f.computed || marked.has(`${i}|${f.key}`))).flatMap(f => {
    const theirs = parseMoney(r.cells[f.key].value), ours = lines[i][f.key] ?? null
    return theirs === null || theirs === ours ? [] : [`Dòng ${r.line}, ${f.label}: tệp ghi ${formatMoney(theirs)}, phần mềm ${ours === null ? 'không tính được' : `tính ${formatMoney(ours)}`}`]
  }))
}
