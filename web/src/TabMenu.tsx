import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { createPortal } from 'react-dom'

interface Entry { key: string; label: string; count: number }

/** Nút gom các tab ít dùng ở cuối hàng tab. Số trên nút là tổng việc chờ của các mục bên trong. Màn gọi tự hỏi trước khi rời màn đang nhập dở. */
export function TabMenu({ label, items, current, onPick }: { label: string; items: Entry[]; current: string; onPick: (key: string) => void }) {
  const [place, setPlace] = useState<{ left: number; top: number } | null>(null)   // null: đang đóng
  const list = useRef<HTMLDivElement>(null), button = useRef<HTMLButtonElement>(null)
  const open = !!place, active = items.find(i => i.key === current), total = items.reduce((n, i) => n + i.count, 0)
  // Bảng chọn nằm ngoài hàng tab: hàng tab cuộn ngang trên điện thoại và có lớp mờ ở kiểu kính, đặt bên trong sẽ bị cắt hoặc lệch.
  const show = () => { const r = button.current!.getBoundingClientRect(); setPlace({ left: Math.max(4, Math.min(r.left, window.innerWidth - 264)), top: r.bottom }) }
  useEffect(() => {
    if (!open) return
    ;(list.current?.querySelector<HTMLElement>('[aria-checked=true]') ?? list.current?.querySelector<HTMLElement>('button'))?.focus()
    const outside = (e: Event) => { if (!list.current?.contains(e.target as Node) && !button.current?.contains(e.target as Node)) setPlace(null) }
    const shut = () => setPlace(null)
    document.addEventListener('mousedown', outside); window.addEventListener('scroll', outside, true); window.addEventListener('resize', shut)
    return () => { document.removeEventListener('mousedown', outside); window.removeEventListener('scroll', outside, true); window.removeEventListener('resize', shut) }
  }, [open])
  const onKeyDown = (e: KeyboardEvent) => {
    if (!open) { if (e.key === 'ArrowDown') { e.preventDefault(); show() } return }
    if (e.key === 'Tab') { setPlace(null); return }
    const all = [...list.current!.querySelectorAll<HTMLElement>('[role=menuitemradio]')], at = all.indexOf(document.activeElement as HTMLElement)
    const to = e.key === 'ArrowDown' ? (at + 1) % all.length : e.key === 'ArrowUp' ? (at - 1 + all.length) % all.length : e.key === 'Home' ? 0 : e.key === 'End' ? all.length - 1 : null
    // Esc chỉ đóng bảng chọn: không để form đang mở bên dưới nhận phím này.
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); setPlace(null); button.current?.focus() }
    else if (to !== null) { e.preventDefault(); all[to]?.focus() }
  }
  return <div className="tab-menu" onKeyDown={onKeyDown}>
    <button ref={button} type="button" aria-haspopup="menu" aria-expanded={open} className={active ? 'active' : ''} onClick={() => (open ? setPlace(null) : show())}>
      {label}{active && `: ${active.label}`}{total > 0 && <span className="nav-count" aria-label={`${total} việc đang chờ`}>{total}</span>}<span aria-hidden>▾</span></button>
    {place && createPortal(<div ref={list} className="tab-menu-pop" role="menu" aria-label={label} style={place}>
      {items.map(i => <button key={i.key} type="button" role="menuitemradio" aria-checked={i.key === current} className={i.key === current ? 'active' : ''} onClick={() => { setPlace(null); onPick(i.key) }}>
        {i.label}{i.count > 0 && <span className="nav-count" aria-label={`${i.count} việc đang chờ`}>{i.count}</span>}</button>)}
    </div>, document.body)}
  </div>
}
