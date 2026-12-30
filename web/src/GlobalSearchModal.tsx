import { Fragment, useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { get } from './api'
import { Modal } from './common'
import { marks } from './highlight'
import { today } from './money'
import { navStore } from './nav'
import { hasPermission, usePermissions } from './perms'
import { QUICK_KINDS, quickGroups, quickSub, type QuickResult, type QuickTarget } from './quicksearch'
import type { FormRef } from './reportpick'
import { GROUPS, allowed, didYouMean, frequentIds, keepRecent, moduleLabel, recentIds, search, withForms, type SearchGroup, type SearchItem } from './searchcatalog'
import { canOpenScreen } from './screenaccess'

/** Một dòng chọn được: chức năng của chỉ mục, dòng dữ liệu máy chủ tìm thấy, hoặc "Xem tất cả" của một nhóm dữ liệu. */
interface Row { key: string; label: string; sub?: string | null; module: string; badge: string; go: () => unknown; item?: SearchItem }
interface Section { title: string; rows: Row[] }

const Lit = ({ text, q }: { text: string; q: string }) => <>{marks(text, q).map((m, i) => (m.hit ? <mark key={i}>{m.text}</mark> : <Fragment key={i}>{m.text}</Fragment>))}</>

/**
 * Hộp tìm nhanh Ctrl+K. Ô trống: mục mở gần đây, mục hay dùng, rồi toàn bộ chức năng theo nhóm. Có chữ: chức năng xếp theo mức khớp, rồi dữ liệu
 * (chứng từ, hóa đơn, đối tượng, vật tư, tài khoản) máy chủ tìm theo quyền xem; gõ sai chữ mà không ra chức năng nào thì gợi ý chữ gần đúng. Chữ khớp được tô đậm.
 */
export function GlobalSearchModal({ companyId, systemAdmin, onClose }: { companyId: string; systemAdmin: boolean; onClose: () => void }) {
  usePermissions()
  const [query, setQuery] = useState('')
  const [active, setActive] = useState('')   // khóa dòng đang chọn; không còn trong danh sách thì về dòng đầu
  const [forms, setForms] = useState<FormRef[]>([])
  const [recent] = useState(() => recentIds(localStorage, companyId))
  const [frequent] = useState(() => frequentIds(localStorage, companyId))
  const [data, setData] = useState<QuickResult | null>(null)
  const list = useRef<HTMLDivElement>(null), id = useId()
  const [once] = useState(() => ({ done: false }))   // chọn hai lần (Enter giữ, bấm đúp) chỉ mở một lần
  useEffect(() => {
    if (!canOpenScreen('reports', hasPermission)) return
    let live = true
    get<FormRef[]>('/report-definitions').then(d => { if (live) setForms(d) }).catch(() => { /* còn mục B01, B02, B03, B09 chung */ })
    return () => { live = false }
  }, [])
  // Dữ liệu tìm ở máy chủ sau khi ngừng gõ 250 ms; kết quả của chữ cũ bị bỏ. Lỗi mạng thì chỉ thiếu phần dữ liệu, chức năng vẫn tìm được.
  const typed = query.trim()
  useEffect(() => {
    if (typed.length < 2) return
    let live = true
    const t = setTimeout(() => { get<QuickResult>(`/quick-search?q=${encodeURIComponent(typed)}`).then(r => { if (live) setData(r) }).catch(() => { if (live) setData({ query: typed, error: 'Không tìm được dữ liệu lúc này; vẫn tìm được chức năng.' }) }) }, 250)
    return () => { live = false; clearTimeout(t) }
  }, [typed])
  const fresh = data && data.query === typed ? data : null

  // oxlint-disable-next-line react/immutability -- cờ một lần, chỉ đổi trong lúc bấm chọn, không cần vẽ lại
  const close = () => { if (once.done) return false; once.done = true; onClose(); return true }
  const open = (target: QuickTarget) => { if (close()) void navStore.go?.(target.screen, target.kind, target.intent, { reopen: true }) }
  const fn = (prefix: string) => (item: SearchItem): Row => ({
    key: `${prefix}|${item.id}`, label: item.label, sub: item.note, module: moduleLabel(item), badge: GROUPS[item.group].badge, item,
    go: async () => {
      if (!close()) return
      if (item.dialog) { navStore.dialogs?.[item.dialog]?.(); keepRecent(localStorage, companyId, item.id); return }
      if (await navStore.go?.(item.screen, item.kind, item.intent, { reopen: true })) keepRecent(localStorage, companyId, item.id)
    },
  })

  const items = withForms(forms).filter(i => allowed(i, hasPermission, systemAdmin))
  const lately = recent.flatMap(k => items.find(i => i.id === k) ?? [])
  const often = frequent.filter(k => !recent.includes(k)).flatMap(k => items.find(i => i.id === k) ?? [])
  const found = typed ? search(items, query) : []
  const guess = typed && !found.length ? didYouMean(items, query) : null
  const now = today()
  const dataSections: Section[] = typed.length >= 2 ? quickGroups(fresh, s => canOpenScreen(s, hasPermission)).map(g => {
    const k = QUICK_KINDS[g.kind], all = k.all
    const rows: Row[] = g.items.map(h => ({ key: `${g.kind}|${h.id}`, label: `${h.code} – ${h.name}`, sub: quickSub(g.kind, h), module: k.title, badge: 'Dữ liệu', go: () => open(k.open(h, now)) }))
    if (all && g.total > g.items.length) rows.push({ key: `${g.kind}|all`, label: `Xem tất cả ${g.total} ${k.title.toLowerCase()} khớp “${typed}”`, module: k.title, badge: 'Danh sách', go: () => open(all(typed)) })
    return { title: k.title, rows }
  }) : []
  const sections: Section[] = (typed ? [
    { title: found.length ? 'Chức năng' : '', rows: found.map(fn('fn')) },
    ...(guess ? [{ title: `Có phải bạn tìm “${guess.query}”?`, rows: guess.items.map(fn('guess')) }] : []),
    ...dataSections,
  ] : [
    { title: 'Mở gần đây', rows: lately.map(fn('recent')) },
    { title: 'Hay dùng', rows: often.map(fn('often')) },
    ...(Object.keys(GROUPS) as SearchGroup[]).map(g => ({ title: GROUPS[g].title, rows: items.filter(i => i.group === g).map(fn(g)) })),
  ]).filter(s => s.rows.length > 0)
  const rows = sections.flatMap(s => s.rows)
  const at = Math.max(0, rows.findIndex(r => r.key === active)), current = rows[at]
  const optionId = (key: string) => `${id}-${rows.findIndex(r => r.key === key)}`
  const waiting = typed.length >= 2 && !fresh
  const hl = typed && !guess ? query : guess?.query ?? ''

  const move = (step: number) => {
    if (rows.length === 0) return
    const next = (at + step + rows.length) % rows.length
    setActive(rows[next].key)
    list.current?.querySelectorAll('[role=option]')[next]?.scrollIntoView({ block: 'nearest' })
  }
  const onKey = (e: KeyboardEvent) => {
    if (e.nativeEvent.isComposing) { e.stopPropagation(); return }   // bộ gõ đang ghép chữ: Enter, Esc là của bộ gõ
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); move(e.key === 'ArrowDown' ? 1 : -1) }
    else if (e.key === 'Enter') { e.preventDefault(); if (current && !e.repeat) void current.go() }
  }
  return (
    <Modal quick title="Tìm nhanh" onClose={onClose}>
      <input className="search-input" type="text" role="combobox" aria-label="Tìm chức năng" aria-expanded aria-controls={`${id}-list`} aria-activedescendant={current && optionId(current.key)} aria-autocomplete="list"
        autoComplete="off" spellCheck={false} placeholder="Gõ tên màn, báo cáo, chữ viết tắt (pt, cdps, b01) hoặc số chứng từ, mã khách hàng, vật tư, tài khoản…" value={query}
        onChange={e => { setQuery(e.target.value); setActive(''); list.current?.scrollTo(0, 0) }} onKeyDown={onKey} />
      <div className="search-list" role="listbox" id={`${id}-list`} aria-label="Kết quả" ref={list}>
        {sections.map((s, n) => <Fragment key={`${n}|${s.title}`}>
          {s.title && <div className="search-title" role="presentation">{s.title}</div>}
          {s.rows.map(r => <div key={r.key} id={optionId(r.key)} role="option" aria-selected={r.key === current?.key} data-id={r.item?.id ?? r.key} className="search-row"
            onMouseMove={() => { if (r.key !== current?.key) setActive(r.key) }} onClick={() => void r.go()}>
            <span className="search-label"><Lit text={r.label} q={hl} />{r.sub && <small>{r.sub}</small>}</span>
            <span className="search-module">{r.module}</span><span className="badge">{r.badge}</span>
          </div>)}
        </Fragment>)}
        {typed && rows.length === 0 && !waiting && <p className="muted" role="status">Không có chức năng hay dữ liệu nào khớp “{typed}” trong phần bạn được mở.</p>}
        {waiting && <p className="muted search-wait" role="status">Đang tìm chứng từ, hóa đơn, đối tượng, vật tư…</p>}
        {fresh?.error && <p className="muted" role="status">{fresh.error}</p>}
      </div>
      <p className="muted search-keys" aria-hidden><kbd>↑</kbd> <kbd>↓</kbd> chọn · <kbd>Enter</kbd> mở · <kbd>Esc</kbd> đóng</p>
    </Modal>
  )
}
