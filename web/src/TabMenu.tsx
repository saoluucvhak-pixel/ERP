import { useId, useRef } from 'react'

export interface TabMenuItem { key: string; label: string; count: number; open: () => void }

/**
 * Nút nhóm trên hàng tab: bấm mở bảng chọn các màn ít dùng hơn, kèm tổng số việc chờ. Đang ở một màn trong nhóm thì nút mang tên màn đó.
 * Bảng chọn dùng popover của trình duyệt: nằm trên mọi khung cuộn, bấm ra ngoài hoặc Esc tự đóng.
 */
export function TabMenu({ label, items, current }: { label: string; items: TabMenuItem[]; current: string }) {
  const id = useId(), button = useRef<HTMLButtonElement>(null), pop = useRef<HTMLDivElement>(null)
  const active = items.find(i => i.key === current), total = items.reduce((n, i) => n + i.count, 0)
  const place = () => {
    const at = button.current!.getBoundingClientRect(), box = pop.current!
    box.style.top = `${at.bottom}px`
    box.style.left = `${Math.max(8, Math.min(at.left, document.documentElement.clientWidth - box.offsetWidth - 8))}px`
  }
  return <>
    <button ref={button} role="tab" aria-haspopup="menu" aria-selected={!!active} className={active ? 'active' : ''} popoverTarget={id} title={active ? label : undefined}>
      {active?.label ?? label}{total > 0 && <span className="nav-count" aria-label={`${total} việc đang chờ`}>{total}</span>}<span aria-hidden>▾</span></button>
    <div ref={pop} id={id} popover="auto" role="menu" aria-label={label} className="tab-menu" onToggle={e => { if (e.newState === 'open') place() }}>
      {items.map(i => <button key={i.key} role="menuitem" className={i === active ? 'active' : ''} onClick={() => { pop.current?.hidePopover(); i.open() }}>
        {i.label}{i.count > 0 && <span className="nav-count">{i.count}</span>}</button>)}
    </div>
  </>
}
