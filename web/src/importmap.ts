/** Ánh xạ dòng tiêu đề của tệp nhập danh mục, số dư, chứng từ sang trường; kiểm ngày, cột trùng, dòng thừa ô trước khi gửi máy chủ. */
import { headerKey, readImportDate } from './sheetread.ts'

export interface ImportField { key: string; label: string; aliases: string[]; required?: boolean; date?: boolean; numeric?: boolean }
export interface ImportProblem { line: number; field: string; message: string }
/** Trường có nhiều cột khớp tên mà số liệu khác nhau: chọn cột (`picks`) rồi mới đọc tiếp. */
export interface ImportConflict { key: string; label: string; columns: { index: number; header: string }[] }
export type ImportRow = Record<string, string | number | null>
export interface MappedSheet {
  map: Record<string, number>; rows: ImportRow[]; missing: string[]; unknown: string[]; conflicts: ImportConflict[]; problems: ImportProblem[]
  /** Ô gốc của các cột ngày khi khác giá trị đã giải, theo thứ tự `rows`. */ source: Record<string, string>[]
  /** Dòng tiêu đề (đánh số như trong tệp), số dòng sau tiêu đề, số dòng trống bỏ qua. */ headerLine: number; total: number; blank: number
}

/** Dòng tiêu đề là dòng đầu (trong 10 dòng) nhận ra ít nhất hai trường. Tên đúng nhãn nhận trước tên gọi khác; mỗi cột chỉ cho một trường.
 * `serial`: ô số được coi là số ngày Excel (chỉ khi tệp là .xlsx), theo hệ `date1904` của tệp. */
export function mapSheet(grid: string[][], fields: ImportField[], { picks = {}, serial = false, date1904 = false }: { picks?: Record<string, number>; serial?: boolean; date1904?: boolean } = {}): MappedSheet | null {
  for (let h = 0; h < Math.min(10, grid.length); h++) {
    const keys = grid[h].map(headerKey)
    const taken = new Map<number, string>(), cand: Record<string, number[]> = {}, shared: ImportProblem[] = []
    // Lượt đầu nhận cột đúng nhãn, lượt sau thêm cột theo tên gọi khác còn trống (cả cho trường đã có cột đúng nhãn, để phát hiện hai cột cùng nghĩa).
    for (const exact of [true, false]) for (const f of fields) {
      const names = [headerKey(f.label), ...f.aliases]
      const hits = keys.flatMap((k, i) => (k && (exact ? k === names[0] : names.includes(k)) ? [i] : []))
      const free = hits.filter(i => !taken.has(i))
      if (free.length) { cand[f.key] = [...(cand[f.key] ?? []), ...free]; for (const i of free) taken.set(i, f.label) }
      else if (!exact && hits.length && !cand[f.key] && f.required && !shared.some(s => s.field === f.label)) shared.push({ line: h + 1, field: f.label, message: `Cột "${grid[h][hits[0]]}" đã nhận cho trường ${taken.get(hits[0])}; thêm cột riêng cho ${f.label}.` })
    }
    if (Object.keys(cand).length < 2) continue
    const body = grid.slice(h + 1).map((r, i) => ({ r, line: h + 2 + i }))
    const used = body.filter(x => x.r.some(c => c.trim() !== ''))
    const map: Record<string, number> = {}, conflicts: ImportConflict[] = []
    for (const f of fields) {
      const c = cand[f.key]
      if (!c) continue
      if (c.length === 1 || used.every(x => c.every(i => (x.r[i] ?? '').trim() === (x.r[c[0]] ?? '').trim()))) map[f.key] = c[0]
      else if (picks[f.key] !== undefined && c.includes(picks[f.key])) map[f.key] = picks[f.key]
      else conflicts.push({ key: f.key, label: f.label, columns: c.map(i => ({ index: i, header: grid[h][i] })) })
    }
    const problems: ImportProblem[] = [...shared, ...conflicts.map(c => ({ line: h + 1, field: c.label, message: `Có ${c.columns.length} cột "${c.label}" khác số liệu; chọn cột dùng để nhập.` }))]
    const width = grid[h].length, source: Record<string, string>[] = []
    const rows = used.map(({ r, line }) => {
      const o: ImportRow = { line }, src: Record<string, string> = {}
      for (const f of fields) {
        const v = map[f.key] === undefined ? '' : (r[map[f.key]] ?? '').trim()
        if (v === '' || !f.date) { o[f.key] = v === '' ? null : v; continue }
        const d = readImportDate(v, { serial, date1904 })
        if ('error' in d) { o[f.key] = v; problems.push({ line, field: f.label, message: `Ngày ${d.error}.` }) }
        else { o[f.key] = d.value; if (d.value !== v) src[f.key] = v }
      }
      const extra = r.slice(width).filter(c => c.trim()).length
      if (extra) problems.push({ line, field: '', message: `Dòng có ${extra} ô ngoài các cột tiêu đề; kiểm tra lệch cột.` })
      source.push(src)
      return o
    })
    const all = new Set([...Object.values(map), ...conflicts.flatMap(c => c.columns.map(x => x.index))])
    return {
      map, rows, source, conflicts, problems, headerLine: h + 1, total: body.length, blank: body.length - used.length,
      missing: fields.filter(f => f.required && map[f.key] === undefined && !conflicts.some(c => c.key === f.key)).map(f => f.label),
      unknown: grid[h].filter((c, i) => c.trim() && !all.has(i)),
    }
  }
  return null
}
