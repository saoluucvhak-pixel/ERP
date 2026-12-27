import { useEffect, useState } from 'react'
import { get, type Period } from './api'
import type { Cell, Column } from './cells'
import { ErrorBox, ExportButton } from './common'
import { DATASETS } from './datasets'
import { GROUP_KEY, groupRows, options, sortRows, totalsOf, viewRows, wholeRange, type DateRange, type Row, type Sort } from './datatable'
import { periodText } from './bookform'
import { useFilterState } from './filterstate'
import { useFresh } from './fresh'
import { useAction } from './hooks'
import { formatDate, formatMoney } from './money'
import { navStore } from './nav'
import { SmartFilter } from './SmartFilter'

const PAGE = 200

/** Màn bảng dữ liệu báo cáo: lọc, tìm, sắp xếp, cộng theo nhóm, xuất Excel và in đúng các dòng đang hiện. */
export function DataTableView({ name }: { name: string }) {
  const set = DATASETS[name]
  const [f, patch, clear] = useFilterState(name)
  const [periods, setPeriods] = useState<Period[] | null>(null)
  const [sort, setSort] = useState<Sort>(null)
  const [limit, setLimit] = useState(PAGE)
  const { busy, error, run } = useAction()
  useEffect(() => { void run(async () => setPeriods(await get<Period[]>('/periods'))) }, [run])
  const span = periods && wholeRange(periods, f.from, f.to), key = span ? `${span.from}|${span.to}` : ''
  const { value: data, ready, load } = useFresh<{ rows: Row[]; range: DateRange }>(key)
  useEffect(() => { if (!periods || !key) return
    const [from, to] = key.split('|'), range = { from, to }
    void run(() => load(async () => ({ rows: await set.load(range, periods), range }))) }, [run, load, periods, key, set])

  const rows = data?.rows ?? [], shown = viewRows(rows, set.columns, set.chips, f), sorted = sort ? sortRows(shown, set.columns.find(c => c.key === sort.key)!, sort.dir) : shown
  const by = set.groups.includes(f.sel[GROUP_KEY]) ? f.sel[GROUP_KEY] : '', summary = by ? groupRows(shown, set.columns, by) : null, hasTotal = set.columns.some(c => c.total)
  const columns: Column[] = summary?.columns ?? set.columns.map(c => ({ header: c.header, numeric: c.kind === 'money' || c.kind === 'quantity', width: c.width }))
  const cells: Cell[][] = summary?.rows ?? sorted.map(r => set.columns.map(c => r[c.key]))
  const totals: Cell[][] = !hasTotal ? [] : summary ? [['Cộng', `${shown.length}`, ...totalsOf(shown, set.columns).filter((_, i) => set.columns[i].total)]] : [totalsOf(shown, set.columns)]
  const selects = [...set.selects.map(s => ({ key: s.key, label: s.label, options: options(rows, s.key, s.nameKey, f.sel[s.key]) })),
    ...(set.groups.length ? [{ key: GROUP_KEY, label: 'Cộng theo', none: 'Không cộng nhóm', options: set.groups.map(k => ({ value: k, label: set.columns.find(c => c.key === k)!.header })) }] : [])]
  const conditions = [...(f.q.trim() ? [`tìm "${f.q.trim()}"`] : []), ...set.selects.filter(s => f.sel[s.key]).map(s => `${s.label.toLowerCase()} ${f.sel[s.key]}`), ...(f.chip ? [set.chips.find(c => c.key === f.chip)?.label.toLowerCase() ?? ''] : [])].filter(Boolean)
  const when = data ? (set.atDate ? `Đến ngày ${formatDate(data.range.to)}` : periodText(data.range.from, data.range.to)) : ''
  const print = (v: Cell, c: Column) => (v === null || v === undefined ? '' : c.numeric ? (v === '0' ? '' : formatMoney(v)) : /^\d{4}-\d{2}-\d{2}$/.test(v) ? formatDate(v) : v)
  const turn = (k: string) => { setLimit(PAGE); setSort(s => (s?.key !== k ? { key: k, dir: 'asc' } : s.dir === 'asc' ? { key: k, dir: 'desc' } : null)) }
  const change = (p: Parameters<typeof patch>[0]) => { setLimit(PAGE); patch(p) }
  const open = (r: Row) => { const to = data && set.open?.(r, data.range); if (to) navStore.go?.(to.screen, undefined, to.intent) }
  return <>
    <div className="toolbar"><h2>{set.title}</h2>
      <button disabled={busy || !periods || !key} onClick={() => run(() => load(async () => ({ rows: await set.load(span!, periods!), range: span! })))}>Tải lại</button>
      <ExportButton fileName={`${set.title.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'D').replace(/[^A-Za-z0-9]+/g, '_')}_${data?.range.from ?? ''}_${data?.range.to ?? ''}`} sheet={set.title} title={set.title} subtitle={when} columns={columns} rows={cells} totals={totals}
        warnings={conditions.length ? [`Chỉ gồm ${shown.length} trên ${rows.length} dòng, lọc theo: ${conditions.join('; ')}.`] : []} disabled={!ready || cells.length === 0} /></div>
    <p className="muted">{set.about}{set.open && ' Bấm một dòng để mở nguồn.'}</p>
    <ErrorBox error={error} />
    <SmartFilter label={set.title} state={f} patch={change} clear={() => { setLimit(PAGE); clear() }} dateLabel={set.dateLabel} shown={shown.length} total={rows.length} selects={selects}
      chips={set.chips.map(c => ({ key: c.key, label: c.label, count: rows.filter(c.test).length }))} />
    {periods && !key && <p className="muted">Chọn khoảng ngày hợp lệ để xem số liệu.</p>}
    {!data && busy && <p className="muted">Đang tải số liệu…</p>}
    {data && <div className="scroll"><table className="grid">
      <thead><tr>{columns.map((c, i) => { const k = summary ? null : set.columns[i].key, on = k !== null && sort?.key === k
        return <th key={c.header} className={c.numeric ? 'num' : undefined} aria-sort={on ? (sort!.dir === 'asc' ? 'ascending' : 'descending') : undefined}>
          {k === null ? c.header : <button type="button" className="link th-sort" title="Bấm để sắp xếp" onClick={() => turn(k)}>{c.header}{on ? (sort!.dir === 'asc' ? ' ▲' : ' ▼') : ''}</button>}</th> })}</tr></thead>
      <tbody>{cells.slice(0, limit).map((r, j) => <tr key={j} className={!summary && set.open ? 'clickable' : undefined} onClick={!summary && set.open ? () => open(sorted[j]) : undefined}>{columns.map((c, i) => <td key={i} className={c.numeric ? 'num' : undefined}>{print(r[i], c)}</td>)}</tr>)}
        {cells.length === 0 && <tr><td colSpan={columns.length} className="muted">{rows.length === 0 ? 'Không có số liệu trong khoảng ngày này.' : 'Không có dòng nào khớp bộ lọc.'}</td></tr>}</tbody>
      {totals.length > 0 && cells.length > 0 && <tfoot>{totals.map((r, j) => <tr key={j}>{columns.map((c, i) => <td key={i} className={c.numeric ? 'num' : undefined}>{c.numeric ? formatMoney(r[i] ?? '') : r[i]}</td>)}</tr>)}</tfoot>}
    </table></div>}
    {cells.length > limit && <p><button onClick={() => setLimit(n => n + PAGE)}>Hiện thêm {Math.min(PAGE, cells.length - limit)} dòng</button> <span className="muted">Đang hiện {limit} trên {cells.length} dòng. Số cộng, Excel và bản in gồm đủ mọi dòng đã lọc.</span></p>}
  </>
}
