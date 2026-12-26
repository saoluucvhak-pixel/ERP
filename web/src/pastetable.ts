/** Đọc bảng dán từ Excel thành dòng chứng từ, xem trước từng ô trước khi đưa vào biểu mẫu. Không tự lưu, không tự ghi sổ. */
import { ambiguousChoices, cleanTyped, formatMoney, optionalRate, parseMoney } from './money.ts'
import { headerKey, parseCsv } from './sheetread.ts'

export interface PasteColumn {
  key: string; label: string; aliases?: string[]; optional?: boolean
  /** code: đối chiếu mã trong danh mục, giữ nguyên số 0 đầu; money: số tiền, dấu chấm nhóm ba là ngăn nghìn; quantity: số lượng hoặc đơn giá ngoại tệ, "1.500" phải hỏi; rate: phần trăm, trống = không chịu thuế; text: chữ. */
  kind: 'code' | 'money' | 'quantity' | 'rate' | 'text'
  codes?: { id: string; code: string; name?: string; isActive?: boolean }[]
  /** Mỗi giá trị chỉ được một dòng (kiểm kê: một vật tư một số đếm); dòng lặp báo lỗi, không tự cộng. */ unique?: boolean
}
export interface PasteCell { text: string; /** Giá trị đưa vào biểu mẫu: ID danh mục, chuỗi số đã định dạng, hoặc chữ. */ value: string; error?: string; /** "1.500": có hai cách hiểu, cần người dùng chọn cho cả bảng. */ dotted?: boolean }
/** Cách hiểu dấu chấm trong các ô dạng "1.500" của lần dán: ngăn nghìn hay thập phân. */
export type DotMeaning = 'thousand' | 'decimal'
export interface PasteRow { no: number; cells: Record<string, PasteCell>; error: boolean }

export function readCell(c: PasteColumn, raw: string, dots?: DotMeaning): PasteCell {
  // Cột chữ chỉ bỏ khoảng trắng lạ, giữ nguyên dấu trừ của nội dung; cột số và mã đổi cả dấu trừ.
  const text = (c.kind === 'text' ? raw.replace(/[\u00a0\u2007\u202f]/g, ' ') : cleanTyped(raw)).trim()
  if (/^[=@]/.test(text)) return { text, value: '', error: 'là công thức, hãy dán giá trị' }
  if (!text) return c.optional || c.kind === 'rate' ? { text, value: '' } : { text, value: '', error: 'đang trống' }
  if (c.kind === 'code') {
    const hit = c.codes?.find(x => x.code.toLowerCase() === text.toLowerCase())
    return !hit ? { text, value: '', error: 'không có trong danh mục' } : hit.isActive === false ? { text, value: '', error: 'đã ngừng dùng' } : { text, value: hit.id }
  }
  const twoWays = c.kind === 'quantity' || c.kind === 'rate' ? ambiguousChoices(text.replace(/\s*%$/, '')) : null
  if (twoWays) return dots ? { text, value: formatMoney(twoWays[dots === 'decimal' ? 0 : 1].value), dotted: true } : { text, value: '', error: 'có hai cách hiểu', dotted: true }
  if (c.kind === 'money' || c.kind === 'quantity') { const v = parseMoney(text); return v === null ? { text, value: '', error: text.startsWith('-') ? 'là số âm' : 'không phải số hợp lệ' } : { text, value: formatMoney(v) } }
  if (c.kind === 'rate') {
    if (/^kct$/i.test(text)) return { text, value: '' }
    try { return { text, value: (optionalRate(text.replace(/\s*%$/, '')) ?? '').replace('.', ',') } } catch { return { text, value: '', error: 'không phải thuế suất hợp lệ' } }
  }
  return { text, value: text }
}

/** Dòng đầu là tiêu đề khi có ít nhất hai ô trùng tên cột; khi đó theo tên cột, không thì theo thứ tự cột. */
export function readPaste(text: string, columns: PasteColumn[], dots?: DotMeaning): { rows: PasteRow[]; mapped: boolean; missing: string[] } {
  const grid = (text.includes('\t') ? parseTabs(text) : parseCsv(text)).filter(r => r.some(c => c.trim()))
  if (grid.length === 0) return { rows: [], mapped: false, missing: [] }
  const names = columns.map(c => [c.label, ...(c.aliases ?? [])].map(headerKey))
  const at = names.map(ns => grid[0].findIndex(h => ns.includes(headerKey(h))))
  const mapped = at.filter(i => i >= 0).length >= Math.min(2, columns.length)
  const pos = mapped ? at : columns.map((_, i) => i)
  const missing = mapped ? columns.filter((c, i) => at[i] < 0 && !c.optional && c.kind !== 'rate').map(c => c.label) : []
  const rows = (mapped ? grid.slice(1) : grid).map((r, n) => {
    const cells = Object.fromEntries(columns.map((c, i) => [c.key, readCell(c, pos[i] < 0 ? '' : r[pos[i]] ?? '', dots)]))
    return { no: n + 1, cells, error: Object.values(cells).some(x => x.error) }
  })
  for (const c of columns.filter(c => c.unique)) {
    const first = new Map<string, number>()
    for (const r of rows) {
      const cell = r.cells[c.key], seen = first.get(cell.value)
      if (cell.error || !cell.value) continue
      if (seen === undefined) first.set(cell.value, r.no)
      else { r.cells[c.key] = { ...cell, error: `lặp lại dòng ${seen}` }; r.error = true }
    }
  }
  return { rows, mapped, missing }
}
/** Excel luôn dán bằng ký tự tab: không đoán dấu phân cách, để "1.234,5" không bị cắt ở dấu phẩy. */
const parseTabs = (text: string) => parseCsv('\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\n' + text).slice(1)
