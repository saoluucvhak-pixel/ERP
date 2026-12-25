import { formatMoney } from './money.ts'

export interface AppendixColumn { code: string; label: string; kind: string; total: string | null; note: string | null }
export type AppendixValue = string | number | boolean | null | undefined
export interface AppendixSection { title: string; blank: string | null; columns: AppendixColumn[]; rows: Record<string, AppendixValue>[]; totals: Record<string, string | null>
  lines: { code: string; label: string; amount: string | null; note: string | null }[] }

/** Ô để xem: chưa có số thì để trống, không hiện 0; ô đánh dấu hiện "x". */
export const appendixCell = (c: AppendixColumn, v: AppendixValue) => v === null || v === undefined ? '' : typeof v === 'boolean' ? (v ? 'x' : '') : c.kind === 'money' || c.kind === 'rate' ? formatMoney(String(v)) : String(v)

/** Dòng để xuất Excel, in: số giữ nguyên dạng máy, dòng tổng ở cuối; ô chưa có số là null. */
export function appendixRows(s: AppendixSection): (string | null)[][] {
  if (s.lines.length > 0) return s.lines.map(l => [`[${l.code}]`, l.label, l.amount, l.note])
  if (s.rows.length === 0) return []
  const rows = s.rows.map(r => s.columns.map(c => { const v = r[c.code]; return v === null || v === undefined ? null : typeof v === 'boolean' ? (v ? 'x' : null) : String(v) }))
  return s.columns.some(c => c.total) ? [...rows, s.columns.map((c, i) => i === 1 ? 'Tổng' : c.total ? s.totals[c.total] ?? null : null)] : rows
}
