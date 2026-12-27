import { exportText, type Cell, type Column } from './cells.ts'
import { formatMoney } from './money.ts'

/** Một ô tiêu đề: `at` là vị trí cột đầu, `span` số cột gộp ngang, `down` số hàng gộp dọc. */
export interface HeadCell { text: string; at: number; span: number; down: number }
/** Tiêu đề nhiều tầng của một bảng (hoặc của một phần cột khi tách trang): ô nhóm gộp ngang, cột ít tầng hơn gộp dọc, hàng cuối là ký hiệu cột A, B, 1, 2 của mẫu. */
export interface TableHead { rows: HeadCell[][]; letters: string[] }

export const columnLabel = (c: Column) => c.label ?? c.header

/** Chữ in của một ô. Mẫu sổ, mẫu chứng từ đánh dấu x ở ô không ghi số. */
export const printText = (v: Cell, c: Column) => (v == null ? '' : c.numeric && v !== 'x' ? formatMoney(v) : exportText(v))

export function headRows(columns: Column[], part = columns.map((_, i) => i)): TableHead {
  const shown = part.map(i => columns[i]), groups = shown.map(c => (c.group === undefined ? [] : [c.group].flat())), depth = Math.max(0, ...groups.map(g => g.length)) + 1
  const rows = Array.from({ length: depth }, (_, level) => {
    const cells: HeadCell[] = []
    shown.forEach((c, at) => {
      const own = groups[at], before = groups[at - 1]
      if (level > own.length) return   // cột đã ghi tên ở tầng trên và gộp dọc
      if (level === own.length) cells.push({ text: columnLabel(c), at, span: 1, down: depth - level })
      else if (before && before.length > level && own.slice(0, level + 1).every((g, k) => g === before[k])) cells[cells.length - 1].span++
      else cells.push({ text: own[level], at, span: 1, down: 1 })
    })
    return cells
  })
  return { rows, letters: shown.some(c => c.letter) ? shown.map(c => c.letter ?? '') : [] }
}
