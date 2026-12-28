import { type FilterState, isFiltering } from './filterstate'
import { useEffect, useState } from 'react'
import { get, session, type Period } from './api'
import { askText } from './ask'
import { datePresets, parseQuery, sameRangeLastYear } from './filter'
import { applySaved, describeFilter, putSaved, readSaved, savedKey, writeSaved, type SavedFilter } from './savedfilters'
import { dateRangeProblem } from './listpages.ts'
import { today } from './money'
import { hasPermission } from './perms'

export interface FilterSelect { key: string; label: string; /** Chữ của lựa chọn trống, mặc định "Tất cả". */ none?: string; options: { value: string; label: string }[] }
export interface FilterChip { key: string; label: string; count?: number }

/** Niên độ chứa ngày hôm nay và người dùng hiện tại, tải một lần cho mỗi phiên và công ty. Người không xem được kỳ kế toán (thủ kho) thì không hỏi, chỉ thiếu nút lọc theo năm tài chính. */
const contexts = new Map<string, Promise<{ user: string; fiscal: { from: string; to: string } | null }>>()
function filterContext() {
  const key = `${session.ownerId}|${session.companyId}`
  let c = contexts.get(key)
  if (!c) {
    c = Promise.all([get<{ id: string }>('/me'), hasPermission('voucher.view') ? get<Period[]>('/periods').catch(() => []) : []]).then(([me, periods]) => {
      const now = today(), year = periods.find(p => p.startDate <= now && now <= p.endDate)?.fiscalYearId, mine = periods.filter(p => p.fiscalYearId === year)
      return { user: me.id, fiscal: mine.length ? { from: mine.map(p => p.startDate).sort()[0], to: mine.map(p => p.endDate).sort().at(-1)! } : null }
    })
    c.catch(() => contexts.delete(key))
    contexts.set(key, c)
  }
  return c
}

/** Bộ lọc cá nhân đã đặt tên của màn đang mở. */
function SavedFilters({ label, state, patch, selects, chips, keys, presets, user }: { label: string; state: FilterState; patch: (p: Partial<FilterState>) => void; selects: FilterSelect[]; chips: FilterChip[]; keys: string[]; presets: ReturnType<typeof datePresets>; user: string }) {
  const key = savedKey(user, session.companyId ?? '', label)
  const [list, setList] = useState<SavedFilter[]>(() => readSaved(localStorage, key))
  const [name, setName] = useState('')
  const [problem, setProblem] = useState('')
  const store = (next: SavedFilter[]) => { try { writeSaved(localStorage, key, next) } catch { /* máy không cho lưu: chỉ giữ tới khi đóng màn */ } setList(next) }
  const pick = (n: string) => {
    setName(n); setProblem('')
    const f = list.find(x => x.name === n)
    if (!f) return
    const r = applySaved(f, presets, selects, chips, keys)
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
export function SmartFilter({ label, state, patch, clear, selects = [], chips = [], keys = [], shown, total, note, placeholder, hint, dateLabel, allDates, noSearch }: {
  dateLabel?: string; allDates?: boolean; noSearch?: boolean; label: string; state: FilterState; patch: (p: Partial<FilterState>) => void; clear: () => void
  selects?: FilterSelect[]; chips?: FilterChip[]; shown: number; total: number; placeholder?: string; hint?: string
  /** Khóa điều kiện hợp lệ của màn không nằm trong `selects` (chọn bằng ô riêng), để bộ lọc đã lưu có khóa này vẫn áp được. */
  keys?: string[]
  /** Ghi chú về danh sách (ví dụ đã chạm trần số dòng), hiện dưới bộ lọc. */
  note?: string | null
}) {
  const [ctx, setCtx] = useState<{ user: string; fiscal: { from: string; to: string } | null } | null>(null)
  useEffect(() => { let live = true; filterContext().then(c => { if (live) setCtx(c) }).catch(() => { /* không có mốc niên độ và bộ lọc đã lưu; lọc vẫn dùng được */ }); return () => { live = false } }, [])
  const presets = datePresets(undefined, ctx?.fiscal)
  const range = dateLabel ? dateRangeProblem(state.from, state.to) : null
  const problems = [...(noSearch ? [] : parseQuery(state.q).errors), ...(range ? [range] : [])]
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
            <option value="">{s.none ?? 'Tất cả'}</option>{s.options.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
          </select></label>)}
        <span className="sf-count muted" aria-live="polite">{shown}/{total}</span>
        {isFiltering(state, !!dateLabel, allDates) && <button type="button" className="sf-clear" onClick={clear}>Xóa lọc</button>}
        {problems.length > 0 && <span className="msg error" role="alert">{problems.join(' ')}</span>}
        {ctx && <SavedFilters key={`${ctx.user}|${session.companyId}`} label={label} state={state} patch={patch} selects={selects} chips={chips} keys={keys} presets={presets} user={ctx.user} />}
      </div>
      {dateLabel && <div className="sf-dates" role="group" aria-label={`Khoảng ngày: ${dateLabel}`}>
        <label className="sf-date">Từ ngày<input type="date" aria-label="Từ ngày" value={state.from} max={state.to || undefined} onChange={e => patch({ from: e.target.value })} /></label>
        <label className="sf-date">Đến ngày<input type="date" aria-label="Đến ngày" value={state.to} min={state.from || undefined} onChange={e => patch({ to: e.target.value })} /></label>
        <span className="sf-presets">{(() => { const all = presets; const hit = all.find(x => x.from === state.from && x.to === state.to)?.key; return all.map(p => <button type="button" key={p.key} className={`sf-chip sf-preset${hit === p.key ? ' on' : ''}`} onClick={() => patch({ from: p.from, to: p.to })}>{p.label}</button>) })()}</span>
        <button type="button" className="sf-chip sf-preset" disabled={!state.from && !state.to} title="Lùi cả hai ngày đang chọn đúng một năm" onClick={() => patch(sameRangeLastYear(state))}>Cùng kỳ năm trước</button>
        <span className="muted sf-hint">Theo {dateLabel}</span>
      </div>}
      {note && <div className="muted sf-note" role="status">{note}</div>}
      {chips.length > 0 && <div className="sf-chips" role="group" aria-label="Lọc nhanh">
        {chips.map(c => <button type="button" key={c.key} className={`sf-chip${state.chip === c.key ? ' on' : ''}`} aria-pressed={state.chip === c.key}
          onClick={() => patch({ chip: state.chip === c.key ? null : c.key })}>{c.label}{c.count != null ? <span className="sf-n">{c.count}</span> : null}</button>)}
      </div>}
    </div>
  )
}
