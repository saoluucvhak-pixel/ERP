import { useCallback, useEffect, useState } from 'react'
import { get, session, type Period } from './api'
import { askText } from './ask'
import { datePresets, sameRangeLastYear } from './filter'
import { applySaved, describeFilter, putSaved, readSaved, savedKey, writeSaved, type SavedFilter } from './savedfilters'
import { monthStart, today } from './money'
export { datePresets, inRange, overlaps } from './filter'

export interface FilterState { q: string; sel: Record<string, string>; chip: string | null; from: string; to: string }
export interface FilterSelect { key: string; label: string; options: { value: string; label: string }[] }
export interface FilterChip { key: string; label: string; count?: number }

/** Khoảng ngày mặc định: ngày đầu tháng hiện hành đến ngày hiện hành (tính lại mỗi lần mở màn, không lưu). */
const fresh = (): FilterState => ({ q: '', sel: {}, chip: null, from: monthStart(), to: today() })

/** Trạng thái bộ lọc, nhớ theo từng màn hình trên máy này (localStorage; không có thì vẫn chạy bình thường). */
export function useFilterState(id: string, init?: Partial<FilterState>): [FilterState, (patch: Partial<FilterState>) => void, () => void] {
  const key = `hak.filter.${id}`
  // Bộ lọc do màn khác chỉ định chỉ dùng cho lần mở này: không trộn và không ghi đè bộ lọc đã nhớ cho tới khi người dùng tự đổi.
  const [own, setOwn] = useState(!init)
  const [state, setState] = useState<FilterState>(() => {
    if (init) return { ...fresh(), ...init }
    try { const raw = localStorage.getItem(key); if (raw) { const { q, sel, chip } = JSON.parse(raw); return { ...fresh(), q: q ?? '', sel: sel ?? {}, chip: chip ?? null } } } catch { /* bỏ qua */ }
    return fresh()
  })
  useEffect(() => { if (own) try { localStorage.setItem(key, JSON.stringify({ q: state.q, sel: state.sel, chip: state.chip })) } catch { /* bỏ qua */ } }, [key, own, state.q, state.sel, state.chip])
  const patch = useCallback((p: Partial<FilterState>) => { setOwn(true); setState(s => ({ ...s, ...p })) }, [])
  const clear = useCallback(() => { setOwn(true); setState(fresh()) }, [])
  return [state, patch, clear]
}

export const isFiltering = (s: FilterState, withDates = false) => !!s.q.trim() || !!s.chip || Object.values(s.sel).some(Boolean) || (withDates && (s.from !== monthStart() || s.to !== today()))

/** Niên độ chứa ngày hôm nay và người dùng hiện tại, tải một lần cho mỗi phiên và công ty. */
const contexts = new Map<string, Promise<{ user: string; fiscal: { from: string; to: string } | null }>>()
function filterContext() {
  const key = `${session.ownerId}|${session.companyId}`
  let c = contexts.get(key)
  if (!c) {
    c = Promise.all([get<{ id: string }>('/me'), get<Period[]>('/periods').catch(() => [])]).then(([me, periods]) => {
      const now = today(), year = periods.find(p => p.startDate <= now && now <= p.endDate)?.fiscalYearId, mine = periods.filter(p => p.fiscalYearId === year)
      return { user: me.id, fiscal: mine.length ? { from: mine.map(p => p.startDate).sort()[0], to: mine.map(p => p.endDate).sort().at(-1)! } : null }
    })
    c.catch(() => contexts.delete(key))
    contexts.set(key, c)
  }
  return c
}

/** Bộ lọc cá nhân đã đặt tên của màn đang mở. */
function SavedFilters({ label, state, patch, selects, chips, presets, user }: { label: string; state: FilterState; patch: (p: Partial<FilterState>) => void; selects: FilterSelect[]; chips: FilterChip[]; presets: ReturnType<typeof datePresets>; user: string }) {
  const key = savedKey(user, session.companyId ?? '', label)
  const [list, setList] = useState<SavedFilter[]>(() => readSaved(localStorage, key))
  const [name, setName] = useState('')
  const [problem, setProblem] = useState('')
  const store = (next: SavedFilter[]) => { try { writeSaved(localStorage, key, next) } catch { /* máy không cho lưu: chỉ giữ tới khi đóng màn */ } setList(next) }
  const pick = (n: string) => {
    setName(n); setProblem('')
    const f = list.find(x => x.name === n)
    if (!f) return
    const r = applySaved(f, presets, selects, chips)
    if ('problem' in r) setProblem(r.problem); else patch(r.state)
  }
  return <>
    {list.length > 0 && <label className="sf-select">Bộ lọc đã lưu<select aria-label="Bộ lọc đã lưu" value={name} onChange={e => pick(e.target.value)}><option value="">— chọn —</option>{list.map(f => <option key={f.name} value={f.name}>{f.name}</option>)}</select></label>}
    <button type="button" className="sf-clear" title="Lưu điều kiện đang chọn thành bộ lọc cá nhân trên máy này" onClick={async () => {
      const n = (await askText('Tên bộ lọc', name, { note: 'Lưu điều kiện đang chọn. Khoảng ngày chọn bằng nút nhanh (tháng này, quý này…) sẽ tự đi theo ngày mở. Trùng tên thì thay bộ lọc cũ.' }))?.trim()
      if (n) { store(putSaved(list, describeFilter(n, state, presets))); setName(n); setProblem('') }
    }}>Lưu bộ lọc</button>
    {name && <button type="button" className="sf-clear" onClick={() => { store(list.filter(x => x.name !== name)); setName(''); setProblem('') }}>Bỏ bộ lọc đã lưu</button>}
    {problem && <span className="msg error" role="alert">{problem}</span>}
  </>
}

/**
 * Thanh lọc dùng chung: ô tìm thông minh (không dấu, nhiều từ, "cụm", so sánh tiền như >500tr), danh sách chọn, nút lọc nhanh có số đếm,
 * nút Xóa lọc và bộ đếm kết quả. Việc lọc dữ liệu do màn hình gọi (matchesQuery trong filter.ts).
 */
export function SmartFilter({ label, state, patch, clear, selects = [], chips = [], shown, total, placeholder, hint, dateLabel, noSearch }: {
  dateLabel?: string; noSearch?: boolean; label: string; state: FilterState; patch: (p: Partial<FilterState>) => void; clear: () => void
  selects?: FilterSelect[]; chips?: FilterChip[]; shown: number; total: number; placeholder?: string; hint?: string
}) {
  const [ctx, setCtx] = useState<{ user: string; fiscal: { from: string; to: string } | null } | null>(null)
  useEffect(() => { let live = true; filterContext().then(c => { if (live) setCtx(c) }).catch(() => { /* không có mốc niên độ và bộ lọc đã lưu; lọc vẫn dùng được */ }); return () => { live = false } }, [])
  const presets = datePresets(new Date(), ctx?.fiscal)
  return (
    <div className="smart-filter" role="search" aria-label={label}>
      <div className="sf-row">
        {!noSearch && <label className="sf-search">
          <span className="sf-icon" aria-hidden>🔎</span>
          <input type="search" aria-label={`Tìm trong ${label.toLowerCase()}`} value={state.q} placeholder={placeholder ?? 'Tìm: nhiều từ, không cần dấu, ví dụ >500tr'}
            title={hint ?? 'Gõ nhiều từ để lọc (không cần dấu); "cụm từ" để khớp nguyên cụm; >500tr, <=2ty, =100k để lọc theo số tiền.'}
            onChange={e => patch({ q: e.target.value })} />
        </label>}
        {selects.map(s => <label key={s.key} className="sf-select">{s.label}
          <select aria-label={`Lọc theo ${s.label.toLowerCase()}`} value={state.sel[s.key] ?? ''} onChange={e => patch({ sel: { ...state.sel, [s.key]: e.target.value } })}>
            <option value="">Tất cả</option>{s.options.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
          </select></label>)}
        <span className="sf-count muted" aria-live="polite">{shown}/{total}</span>
        {isFiltering(state, !!dateLabel) && <button type="button" className="sf-clear" onClick={clear}>Xóa lọc</button>}
        {ctx && <SavedFilters key={`${ctx.user}|${session.companyId}`} label={label} state={state} patch={patch} selects={selects} chips={chips} presets={presets} user={ctx.user} />}
      </div>
      {dateLabel && <div className="sf-dates" role="group" aria-label={`Khoảng ngày: ${dateLabel}`}>
        <label className="sf-date">Từ ngày<input type="date" aria-label="Từ ngày" value={state.from} max={state.to || undefined} onChange={e => patch({ from: e.target.value })} /></label>
        <label className="sf-date">Đến ngày<input type="date" aria-label="Đến ngày" value={state.to} min={state.from || undefined} onChange={e => patch({ to: e.target.value })} /></label>
        <span className="sf-presets">{(() => { const all = presets; const hit = all.find(x => x.from === state.from && x.to === state.to)?.key; return all.map(p => <button type="button" key={p.key} className={`sf-chip sf-preset${hit === p.key ? ' on' : ''}`} onClick={() => patch({ from: p.from, to: p.to })}>{p.label}</button>) })()}</span>
        <button type="button" className="sf-chip sf-preset" disabled={!state.from && !state.to} title="Lùi cả hai ngày đang chọn đúng một năm" onClick={() => patch(sameRangeLastYear(state))}>Cùng kỳ năm trước</button>
        <span className="muted sf-hint">Theo {dateLabel}</span>
      </div>}
      {chips.length > 0 && <div className="sf-chips" role="group" aria-label="Lọc nhanh">
        {chips.map(c => <button type="button" key={c.key} className={`sf-chip${state.chip === c.key ? ' on' : ''}`} aria-pressed={state.chip === c.key}
          onClick={() => patch({ chip: state.chip === c.key ? null : c.key })}>{c.label}{c.count != null ? <span className="sf-n">{c.count}</span> : null}</button>)}
      </div>}
    </div>
  )
}
