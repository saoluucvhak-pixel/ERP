/** Đọc bảng dán từ Excel thành dòng chứng từ, xem trước từng ô trước khi đưa vào biểu mẫu. Không tự lưu, không tự ghi sổ. */
import { formatMoney, optionalRate, parseMoney } from './money.ts'
import { headerKey, parseCsv } from './sheetread.ts'

export interface PasteColumn {
  key: string; label: string; aliases?: string[]; optional?: boolean
  /** code: đối chiếu mã trong danh mục, giữ nguyên số 0 đầu; money: số; rate: phần trăm, trống = không chịu thuế; text: chữ. */
  kind: 'code' | 'money' | 'rate' | 'text'
  codes?: { id: string; code: string; name?: string; isActive?: boolean }[]
}
export interface PasteCell { text: string; /** Giá trị đưa vào biểu mẫu: ID danh mục, chuỗi số đã định dạng, hoặc chữ. */ value: string; error?: string }
export interface PasteRow { no: number; cells: Record<string, PasteCell>; error: boolean }

export function readCell(c: PasteColumn, raw: string): PasteCell {
  const text = raw.trim()
  if (/^[=@]/.test(text)) return { text, value: '', error: 'là công thức, hãy dán giá trị' }
  if (!text) return c.optional || c.kind === 'rate' ? { text, value: '' } : { text, value: '', error: 'đang trống' }
  if (c.kind === 'code') {
    const hit = c.codes?.find(x => x.code.toLowerCase() === text.toLowerCase())
    return !hit ? { text, value: '', error: 'không có trong danh mục' } : hit.isActive === false ? { text, value: '', error: 'đã ngừng dùng' } : { text, value: hit.id }
  }
  if (c.kind === 'money') { const v = parseMoney(text); return v === null ? { text, value: '', error: text.startsWith('-') ? 'là số âm' : 'không phải số hợp lệ' } : { text, value: formatMoney(v) } }
  if (c.kind === 'rate') {
    if (/^kct$/i.test(text)) return { text, value: '' }
    try { return { text, value: (optionalRate(text.replace(/\s*%$/, '')) ?? '').replace('.', ',') } } catch { return { text, value: '', error: 'không phải thuế suất hợp lệ' } }
  }
  return { text, value: text }
}

/** Dòng đầu là tiêu đề khi có ít nhất hai ô trùng tên cột; khi đó theo tên cột, không thì theo thứ tự cột. */
export function readPaste(text: string, columns: PasteColumn[]): { rows: PasteRow[]; mapped: boolean; missing: string[] } {
  const grid = (text.includes('\t') ? parseTabs(text) : parseCsv(text)).filter(r => r.some(c => c.trim()))
  if (grid.length === 0) return { rows: [], mapped: false, missing: [] }
  const names = columns.map(c => [c.label, ...(c.aliases ?? [])].map(headerKey))
  const at = names.map(ns => grid[0].findIndex(h => ns.includes(headerKey(h))))
  const mapped = at.filter(i => i >= 0).length >= Math.min(2, columns.length)
  const pos = mapped ? at : columns.map((_, i) => i)
  const missing = mapped ? columns.filter((c, i) => at[i] < 0 && !c.optional && c.kind !== 'rate').map(c => c.label) : []
  const rows = (mapped ? grid.slice(1) : grid).map((r, n) => {
    const cells = Object.fromEntries(columns.map((c, i) => [c.key, readCell(c, pos[i] < 0 ? '' : r[pos[i]] ?? '')]))
    return { no: n + 1, cells, error: Object.values(cells).some(x => x.error) }
  })
  return { rows, mapped, missing }
}
/** Excel luôn dán bằng ký tự tab: không đoán dấu phân cách, để "1.234,5" không bị cắt ở dấu phẩy. */
const parseTabs = (text: string) => parseCsv('\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\n' + text).slice(1)
