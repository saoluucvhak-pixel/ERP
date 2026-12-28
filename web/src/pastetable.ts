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
export interface PasteRow { no: number; cells: Record<string, PasteCell>; error: boolean; /** Dòng có ô thừa ngoài các cột. */ extra?: string }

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

const NONE = -1, CONFLICT = -2, SHARED = -3
/** Một trường có nhiều cột tiêu đề khớp tên, giá trị khác nhau: người dùng phải chọn cột trước khi dán tiếp. */
export interface PasteConflict { key: string; label: string; columns: { index: number; header: string }[] }
export interface PasteResult { rows: PasteRow[]; mapped: boolean; missing: string[]; conflicts: PasteConflict[]; /** Số dòng có chữ trong khung dán (cả dòng tiêu đề) và số dòng trống bỏ qua. */ total: number; blank: number }

/** Dòng đầu là tiêu đề khi có ít nhất hai ô trùng tên cột; khi đó theo tên cột, không thì theo thứ tự cột.
 * Tên đúng nhãn được nhận trước tên gọi khác; mỗi cột dán chỉ cho một trường. Hai cột cùng trường mà khác giá trị thì phải chọn (`picks`: trường → số thứ tự cột).
 * Ô thừa ngoài các cột là lỗi của dòng đó, không bỏ ngầm. */
export function readPaste(text: string, columns: PasteColumn[], dots?: DotMeaning, picks: Record<string, number> = {}): PasteResult {
  const all = (text.includes('\t') ? parseTabs(text) : parseCsv(text))
  const grid = all.filter(r => r.some(c => c.trim()))
  const blank = all.length - grid.length
  if (grid.length === 0) return { rows: [], mapped: false, missing: [], conflicts: [], total: 0, blank: 0 }
  const head = grid[0].map(headerKey)
  const names = columns.map(c => [headerKey(c.label), ...(c.aliases ?? []).map(headerKey)])
  // Ứng viên theo tên đúng nhãn trước, rồi thêm tên gọi khác còn trống; cột đã nhận cho trường trước thì không nhận lại.
  const taken = new Map<number, string>()
  const candidates = columns.map(() => [] as number[])
  for (const exact of [true, false]) names.forEach((ns, i) => {
    const hits = head.flatMap((h, c) => (h && (exact ? h === ns[0] : ns.includes(h)) ? [c] : []))
    const free = hits.filter(c => !taken.has(c))
    for (const c of free) taken.set(c, columns[i].label)
    if (free.length) candidates[i] = [...candidates[i].filter(c => c >= 0), ...free]
    // Cột đã thuộc trường khác: trường bắt buộc báo lỗi, trường có thể trống coi như không có cột.
    else if (!exact && hits.length && !candidates[i].length && !columns[i].optional) candidates[i] = [SHARED - hits[0]]
  })
  const mapped = candidates.filter(c => c.length && c[0] >= 0).length >= Math.min(2, columns.length)
  const body = mapped ? grid.slice(1) : grid
  const conflicts: PasteConflict[] = []
  const pos = columns.map((c, i) => {
    if (!mapped) return i
    const cand = candidates[i]
    if (!cand.length || cand[0] < 0) return cand.length ? cand[0] : NONE
    if (cand.length === 1) return cand[0]
    if (picks[c.key] !== undefined && cand.includes(picks[c.key])) return picks[c.key]
    if (body.every(r => cand.every(x => (r[x] ?? '').trim() === (r[cand[0]] ?? '').trim()))) return cand[0]
    conflicts.push({ key: c.key, label: c.label, columns: cand.map(x => ({ index: x, header: grid[0][x] })) })
    return CONFLICT
  })
  const missing = mapped ? columns.filter((c, i) => candidates[i].length === 0 && !c.optional && c.kind !== 'rate').map(c => c.label) : []
  const width = mapped ? grid[0].length : columns.length
  const rows = body.map((r, n) => {
    const cells = Object.fromEntries(columns.map((c, i) => {
      const at = pos[i]
      if (at === CONFLICT) return [c.key, { text: '', value: '', error: 'có nhiều cột cùng tên, khác số liệu: chọn cột' }]
      if (at <= SHARED) return [c.key, { text: '', value: '', error: `cột "${grid[0][SHARED - at]}" đã dùng cho trường ${taken.get(SHARED - at)}` }]
      return [c.key, readCell(c, at === NONE ? '' : r[at] ?? '', dots)]
    }))
    const extra = r.slice(width).filter(x => x.trim()).length
    const row: PasteRow = { no: n + 1, cells, error: Object.values(cells).some(x => x.error) || extra > 0 }
    if (extra) row.extra = `thừa ${extra} ô ngoài ${mapped ? 'các cột tiêu đề' : `${columns.length} cột`}`
    return row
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
  return { rows, mapped, missing, conflicts, total: grid.length, blank }
}
/** Excel luôn dán bằng ký tự tab: không đoán dấu phân cách, để "1.234,5" không bị cắt ở dấu phẩy. */
const parseTabs = (text: string) => parseCsv('\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\n' + text).slice(1)
