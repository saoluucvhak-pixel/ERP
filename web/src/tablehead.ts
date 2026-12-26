import type { Column } from './cells.ts'

/** Tiêu đề hai tầng của một bảng (hoặc của một phần cột khi tách trang): ô nhóm gộp ngang, cột không có nhóm gộp dọc, hàng cuối là ký hiệu cột A, B, 1, 2 của mẫu. */
export interface TableHead { top: { text: string; span: number; tall: boolean }[]; sub: string[]; letters: string[] }

export const columnLabel = (c: Column) => c.label ?? c.header

export function headRows(columns: Column[], part = columns.map((_, i) => i)): TableHead {
  const shown = part.map(i => columns[i]), grouped = shown.some(c => c.group), top: TableHead['top'] = []
  shown.forEach((c, i) => {
    if (c.group && i > 0 && shown[i - 1].group === c.group) top[top.length - 1].span++
    else top.push({ text: c.group ?? columnLabel(c), span: 1, tall: grouped && !c.group })
  })
  return { top, sub: shown.filter(c => c.group).map(columnLabel), letters: shown.some(c => c.letter) ? shown.map(c => c.letter ?? '') : [] }
}
