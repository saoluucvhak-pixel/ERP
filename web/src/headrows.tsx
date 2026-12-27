import type { Column } from './cells'
import { headRows } from './tablehead'

/** Tiêu đề bảng in nhiều tầng kèm hàng ký hiệu cột. */
export function HeadRows({ columns, part }: { columns: Column[]; part?: number[] }) {
  const h = headRows(columns, part)
  return <thead>
    {h.rows.map((row, k) => <tr key={k}>{row.map(c => <th key={c.at} colSpan={c.span} rowSpan={c.down} className={k + c.down < h.rows.length ? 'group' : undefined}>{c.text}</th>)}</tr>)}
    {h.letters.length > 0 && <tr>{h.letters.map((s, i) => <th key={i} className="no">{s}</th>)}</tr>}
  </thead>
}
