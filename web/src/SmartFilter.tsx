import { type FilterState, isFiltering } from './filterstate'
import { useEffect, useRef, useState } from 'react'
import { get, session, type Period } from './api'
import { askText } from './ask'
import { datePresets, describeQuery, FIELD_LABELS, needsExplaining, parseQuery, sameRangeLastYear, type SearchField, type SearchNode } from './filter'
import { applySaved, defaultSaved, describeFilter, duplicateSaved, putSaved, readSaved, renameSaved, savedKey, setDefaultSaved, togglePinned, writeSaved, type SavedFilter } from './savedfilters'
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

/** Bộ lọc cá nhân đã đặt tên của màn đang mở: lưu, đổi tên, nhân bản, ghim, đặt mặc định, xóa. Lưu trên máy này (chị chốt 28/12/2026, không lưu trên máy chủ). */
function SavedFilters({ label, state, patch, selects, chips, keys, presets, user, filtering }: { label: string; state: FilterState; patch: (p: Partial<FilterState>) => void; selects: FilterSelect[]; chips: FilterChip[]; keys: string[]; presets: ReturnType<typeof datePresets>; user: string; filtering: boolean }) {
  const key = savedKey(user, session.companyId ?? '', label)
  const [list, setList] = useState<SavedFilter[]>(() => readSaved(localStorage, key))
  const [name, setName] = useState('')
  const [problem, setProblem] = useState('')
  const store = (next: SavedFilter[]) => { try { writeSaved(localStorage, key, next) } catch { /* máy không cho lưu: chỉ giữ tới khi đóng màn */ } setList(next) }
  const pick = (n: string, from = list) => {
    setName(n); setProblem('')
    const f = from.find(x => x.name === n)
    if (!f) return
    const r = applySaved(f, presets, selects, chips, keys)
    if ('problem' in r) setProblem(r.problem); else patch(r.state)
  }
  // Bộ lọc mặc định chỉ áp một lần khi mở màn mà chưa lọc gì (mở từ màn khác với điều kiện riêng thì không đè).
  const opened = useRef(false)
  useEffect(() => {
    if (opened.current) return
    opened.current = true
    const d = defaultSaved(list)
    // oxlint-disable-next-line react/set-state-in-effect -- áp bộ lọc mặc định một lần lúc mở màn (cần biết người dùng từ máy chủ trước)
    if (d && !filtering) pick(d.name)
  })
  const chosen = list.find(x => x.name === name)
  const pinned = list.filter(x => x.pinned)
  const tag = (f: SavedFilter) => [f.isDefault ? 'mặc định' : '', f.pinned ? 'ghim' : ''].filter(Boolean).join(', ')
  return <>
    {list.length > 0 && <label className="sf-select">Bộ lọc đã lưu<select aria-label="Bộ lọc đã lưu" value={name} onChange={e => pick(e.target.value)}><option value="">— chọn —</option>{list.map(f => <option key={f.name} value={f.name}>{f.name}{tag(f) ? ` (${tag(f)})` : ''}</option>)}</select></label>}
    {pinned.length > 0 && <span className="sf-pins" role="group" aria-label="Bộ lọc đã ghim">{pinned.map(f => <button type="button" key={f.name} className={`sf-chip sf-pin${name === f.name ? ' on' : ''}`} aria-pressed={name === f.name} title="Bộ lọc đã ghim" onClick={() => pick(f.name)}>{f.name}</button>)}</span>}
    <button type="button" className="sf-clear" title="Lưu điều kiện đang chọn thành bộ lọc cá nhân trên máy này" onClick={async () => {
      const n = (await askText('Tên bộ lọc', name, { note: 'Lưu điều kiện đang chọn. Khoảng ngày chọn bằng nút nhanh (tháng này, 7 ngày qua…) sẽ tự đi theo ngày mở. Trùng tên thì thay điều kiện của bộ lọc cũ, giữ ghim và mặc định.' }))?.trim()
      if (n) { store(putSaved(list, describeFilter(n, state, presets))); setName(n); setProblem('') }
    }}>Lưu bộ lọc</button>
    {chosen && <details className="sf-manage">
      <summary>Sửa bộ lọc "{chosen.name}"</summary>
      <span className="sf-manage-actions">
        <button type="button" onClick={async () => {
          const n = (await askText('Tên mới của bộ lọc', chosen.name))?.trim()
          if (!n || n === chosen.name) return
          const r = renameSaved(list, chosen.name, n)
          if ('problem' in r) setProblem(r.problem); else { store(r); setName(n); setProblem('') }
        }}>Đổi tên</button>
        <button type="button" onClick={() => { const r = duplicateSaved(list, chosen.name); store(r.list); setName(r.name); setProblem('') }}>Nhân bản</button>
        <button type="button" aria-pressed={!!chosen.pinned} onClick={() => store(togglePinned(list, chosen.name))}>{chosen.pinned ? 'Bỏ ghim' : 'Ghim lên thanh lọc'}</button>
        <button type="button" aria-pressed={!!chosen.isDefault} title="Tự áp khi mở màn này mà chưa lọc gì" onClick={() => store(setDefaultSaved(list, chosen.isDefault ? null : chosen.name))}>{chosen.isDefault ? 'Bỏ mặc định' : 'Đặt làm mặc định'}</button>
        <button type="button" onClick={() => { store(list.filter(x => x.name !== chosen.name)); setName(''); setProblem('') }}>Xóa bộ lọc</button>
      </span>
    </details>}
    {problem && <span className="msg error" role="alert">{problem}</span>}
  </>
}

/** Từng điều kiện đang dùng, mỗi điều kiện bỏ được riêng; ô tìm có OR, NOT, trường, số tiền thì diễn giải lại bằng lời. */
function ActiveConditions({ state, patch, selects, chips, node }: { state: FilterState; patch: (p: Partial<FilterState>) => void; selects: FilterSelect[]; chips: FilterChip[]; node: SearchNode | null | undefined }) {
  const items: { key: string; text: string; drop: () => void }[] = []
  if (state.q.trim() && node) items.push({ key: 'q', text: `Tìm: ${needsExplaining(node) ? describeQuery(node) : state.q.trim()}`, drop: () => patch({ q: '' }) })
  for (const s of selects) {
    const v = state.sel[s.key]
    if (v) items.push({ key: `sel:${s.key}`, text: `${s.label}: ${s.options.find(o => o.value === v)?.label ?? v}`, drop: () => patch({ sel: { ...state.sel, [s.key]: '' } }) })
  }
  const chip = state.chip && chips.find(c => c.key === state.chip)
  if (chip) items.push({ key: 'chip', text: chip.label, drop: () => patch({ chip: null }) })
  if (items.length === 0) return null
  return <div className="sf-active" role="group" aria-label="Điều kiện đang lọc">
    <span className="muted">Đang lọc:</span>
    {items.map(x => <span key={x.key} className="sf-cond">{x.text}<button type="button" className="sf-cond-x" aria-label={`Bỏ điều kiện ${x.text}`} title="Bỏ điều kiện này" onClick={x.drop}>×</button></span>)}
  </div>
}

/**
 * Thanh lọc dùng chung: ô tìm thông minh (không dấu, nhiều từ, "cụm", OR, -từ, ngoặc, trường kh:, tk:…, so sánh tiền như >500tr), danh sách chọn, nút lọc nhanh có số đếm,
 * nút Xóa lọc, bộ đếm kết quả, các điều kiện đang dùng và bộ lọc đã lưu. Việc lọc dữ liệu do màn hình gọi (matchesQuery trong filter.ts) hoặc máy chủ (ListSearch).
 */
export function SmartFilter({ label, state, patch, clear, selects = [], chips = [], keys = [], fields = [], shown, total, note, placeholder, hint, dateLabel, allDates, noSearch }: {
  dateLabel?: string; allDates?: boolean; noSearch?: boolean; label: string; state: FilterState; patch: (p: Partial<FilterState>) => void; clear: () => void
  selects?: FilterSelect[]; chips?: FilterChip[]; shown: number; total: number; placeholder?: string; hint?: string
  /** Khóa điều kiện hợp lệ của màn không nằm trong `selects` (chọn bằng ô riêng), để bộ lọc đã lưu có khóa này vẫn áp được. */
  keys?: string[]
  /** Ghi chú về danh sách (ví dụ đã chạm trần số dòng), hiện dưới bộ lọc. */
  note?: string | null
  /** Trường ô tìm danh sách này nhận (kh:, tk:, vt:, so:), phải khớp với trường máy chủ khai cho danh sách. */
  fields?: SearchField[]
}) {
  const [ctx, setCtx] = useState<{ user: string; fiscal: { from: string; to: string } | null } | null>(null)
  useEffect(() => { let live = true; filterContext().then(c => { if (live) setCtx(c) }).catch(() => { /* không có mốc niên độ và bộ lọc đã lưu; lọc vẫn dùng được */ }); return () => { live = false } }, [])
  const presets = datePresets(undefined, ctx?.fiscal)
  const range = dateLabel ? dateRangeProblem(state.from, state.to) : null
  const parsed = noSearch ? null : parseQuery(state.q, fields)
  const problems = [...(parsed?.errors ?? []), ...(range ? [range] : [])]
  const filtering = isFiltering(state, !!dateLabel, allDates)
  const fieldHint = fields.length ? ` Lọc theo trường: ${fields.map(f => `${f}: ${FIELD_LABELS[f]}`).join(', ')}${fields.includes('tk') || fields.includes('kh') ? ' (các trường đứng cạnh nhau xét trên cùng một dòng chứng từ)' : ''}.` : ''
  const presetHit = (state.preset && presets.find(x => x.key === state.preset && x.from === state.from && x.to === state.to)?.key) || presets.find(x => x.from === state.from && x.to === state.to)?.key
  return (
    <div className="smart-filter" role="search" aria-label={label}>
      <div className="sf-row">
        {!noSearch && <label className="sf-search">
          <span className="sf-icon" aria-hidden>🔎</span>
          <input type="search" aria-label={`Tìm trong ${label.toLowerCase()}`} value={state.q} placeholder={placeholder ?? 'Tìm: nhiều từ, không cần dấu, ví dụ >500tr'}
            title={(hint ?? 'Gõ nhiều từ để lọc (không cần dấu); "cụm từ" để khớp nguyên cụm; >500tr, <=2ty, =100k, 10tr..50tr để lọc theo số tiền.') + ' OR (hoặc |) là "hoặc", -từ hoặc NOT là "không", ngoặc để nhóm.' + fieldHint}
            onChange={e => patch({ q: e.target.value })} />
        </label>}
        {selects.map(s => <label key={s.key} className="sf-select">{s.label}
          <select aria-label={`Lọc theo ${s.label.toLowerCase()}`} value={state.sel[s.key] ?? ''} onChange={e => patch({ sel: { ...state.sel, [s.key]: e.target.value } })}>
            <option value="">{s.none ?? 'Tất cả'}</option>{s.options.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
          </select></label>)}
        <span className="sf-count muted" aria-live="polite">{shown}/{total}</span>
        {filtering && <button type="button" className="sf-clear" onClick={clear}>Xóa lọc</button>}
        {problems.length > 0 && <span className="msg error" role="alert">{problems.join(' ')}</span>}
        {ctx && <SavedFilters key={`${ctx.user}|${session.companyId}`} label={label} state={state} patch={patch} selects={selects} chips={chips} keys={keys} presets={presets} user={ctx.user} filtering={filtering} />}
      </div>
      {dateLabel && <div className="sf-dates" role="group" aria-label={`Khoảng ngày: ${dateLabel}`}>
        <label className="sf-date">Từ ngày<input type="date" aria-label="Từ ngày" value={state.from} max={state.to || undefined} onChange={e => patch({ from: e.target.value, preset: null })} /></label>
        <label className="sf-date">Đến ngày<input type="date" aria-label="Đến ngày" value={state.to} min={state.from || undefined} onChange={e => patch({ to: e.target.value, preset: null })} /></label>
        <span className="sf-presets">{presets.map(p => <button type="button" key={p.key} className={`sf-chip sf-preset${presetHit === p.key ? ' on' : ''}`} aria-pressed={presetHit === p.key} onClick={() => patch({ from: p.from, to: p.to, preset: p.key })}>{p.label}</button>)}</span>
        <button type="button" className="sf-chip sf-preset" disabled={!state.from && !state.to} title="Lùi cả hai ngày đang chọn đúng một năm" onClick={() => patch({ ...sameRangeLastYear(state), preset: null })}>Cùng kỳ năm trước</button>
        <span className="muted sf-hint">Theo {dateLabel}</span>
      </div>}
      {!problems.length && <ActiveConditions state={state} patch={patch} selects={selects} chips={chips} node={parsed?.node} />}
      {note && <div className="muted sf-note" role="status">{note}</div>}
      {chips.length > 0 && <div className="sf-chips" role="group" aria-label="Lọc nhanh">
        {chips.map(c => <button type="button" key={c.key} className={`sf-chip${state.chip === c.key ? ' on' : ''}`} aria-pressed={state.chip === c.key}
          onClick={() => patch({ chip: state.chip === c.key ? null : c.key })}>{c.label}{c.count != null ? <span className="sf-n">{c.count}</span> : null}</button>)}
      </div>}
    </div>
  )
}
