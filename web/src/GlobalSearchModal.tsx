import { Fragment, useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { get } from './api'
import { Modal } from './common'
import { navStore } from './nav'
import { hasPermission, usePermissions } from './perms'
import type { FormRef } from './reportpick'
import { GROUPS, allowed, keepRecent, moduleLabel, recentIds, search, withForms, type SearchGroup, type SearchItem } from './searchcatalog'
import { canOpenScreen } from './screenaccess'

interface Section { title: string; items: SearchItem[] }

/** Hộp tìm chức năng. Ô trống: các mục mở gần đây rồi toàn bộ mục theo nhóm; có chữ: danh sách xếp theo mức khớp. */
export function GlobalSearchModal({ companyId, systemAdmin, onClose }: { companyId: string; systemAdmin: boolean; onClose: () => void }) {
  usePermissions()
  const [query, setQuery] = useState('')
  const [active, setActive] = useState('')   // khóa dòng đang chọn; không còn trong danh sách thì về dòng đầu
  const [forms, setForms] = useState<FormRef[]>([])
  const [recent] = useState(() => recentIds(localStorage, companyId))
  const list = useRef<HTMLDivElement>(null), done = useRef(false), id = useId()
  useEffect(() => {
    if (!canOpenScreen('reports', hasPermission)) return
    let live = true
    get<FormRef[]>('/report-definitions').then(d => { if (live) setForms(d) }).catch(() => { /* còn mục B01, B02, B03, B09 chung */ })
    return () => { live = false }
  }, [])

  const items = withForms(forms).filter(i => allowed(i, hasPermission, systemAdmin))
  const lately = recent.flatMap(k => items.find(i => i.id === k) ?? [])
  const sections: Section[] = query.trim() ? [{ title: '', items: search(items, query) }]
    : [{ title: 'Mở gần đây', items: lately }, ...(Object.keys(GROUPS) as SearchGroup[]).map(g => ({ title: GROUPS[g].title, items: items.filter(i => i.group === g) }))].filter(s => s.items.length > 0)
  // Mục gần đây có mặt hai lần (ở đầu và trong nhóm) nên khóa dòng kèm tên phần.
  const rows = sections.flatMap(s => s.items.map(item => ({ key: `${s.title}|${item.id}`, item })))
  const at = Math.max(0, rows.findIndex(r => r.key === active)), current = rows[at]
  const optionId = (key: string) => `${id}-${rows.findIndex(r => r.key === key)}`

  const choose = async (item: SearchItem) => {
    if (done.current) return
    done.current = true
    onClose()
    if (item.dialog) { navStore.dialogs?.[item.dialog]?.(); keepRecent(localStorage, companyId, item.id); return }
    if (await navStore.go?.(item.screen, item.kind, item.intent, { reopen: true })) keepRecent(localStorage, companyId, item.id)
  }
  const move = (step: number) => {
    if (rows.length === 0) return
    const next = (at + step + rows.length) % rows.length
    setActive(rows[next].key)
    list.current?.querySelectorAll('[role=option]')[next]?.scrollIntoView({ block: 'nearest' })
  }
  const onKey = (e: KeyboardEvent) => {
    if (e.nativeEvent.isComposing) { e.stopPropagation(); return }   // bộ gõ đang ghép chữ: Enter, Esc là của bộ gõ
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); move(e.key === 'ArrowDown' ? 1 : -1) }
    else if (e.key === 'Enter') { e.preventDefault(); if (current && !e.repeat) void choose(current.item) }
  }
  return (
    <Modal quick title="Tìm chức năng" onClose={onClose}>
      <input className="search-input" type="text" role="combobox" aria-label="Tìm chức năng" aria-expanded aria-controls={`${id}-list`} aria-activedescendant={current && optionId(current.key)} aria-autocomplete="list"
        autoComplete="off" spellCheck={false} placeholder="Gõ tên màn, báo cáo hoặc chữ viết tắt: pt, cdps, b01, so cai…" value={query}
        onChange={e => { setQuery(e.target.value); setActive(''); list.current?.scrollTo(0, 0) }} onKeyDown={onKey} />
      <div className="search-list" role="listbox" id={`${id}-list`} aria-label="Kết quả" ref={list}>
        {sections.map(s => <Fragment key={s.title}>
          {s.title && <div className="search-title" role="presentation">{s.title}</div>}
          {s.items.map(item => { const key = `${s.title}|${item.id}`
            return <div key={key} id={optionId(key)} role="option" aria-selected={key === current?.key} data-id={item.id} className="search-row"
              onMouseMove={() => { if (key !== current?.key) setActive(key) }} onClick={() => void choose(item)}>
              <span className="search-label">{item.label}{item.note && <small>{item.note}</small>}</span>
              <span className="search-module">{moduleLabel(item)}</span><span className="badge">{GROUPS[item.group].badge}</span>
            </div> })}
        </Fragment>)}
        {rows.length === 0 && <p className="muted" role="status">Không có chức năng nào khớp “{query.trim()}” trong phần bạn được mở.</p>}
      </div>
      <p className="muted search-keys" aria-hidden><kbd>↑</kbd> <kbd>↓</kbd> chọn · <kbd>Enter</kbd> mở · <kbd>Esc</kbd> đóng</p>
    </Modal>
  )
}
