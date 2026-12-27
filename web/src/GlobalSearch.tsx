import { Suspense, lazy, useEffect, useEffectEvent, useState } from 'react'
import { Modal } from './common'
import { loadPart } from './loadpart'
import { searchKey } from './shortcuts'

interface BoxProps { companyId: string; systemAdmin: boolean; onClose: () => void }
const part = () => loadPart(import('./GlobalSearchModal'))
/** Hộp tìm kiếm và bảng chỉ mục là gói riêng. Tải hỏng thì báo ngay trong hộp, màn đang nhập dở phía sau không bị ảnh hưởng. */
const GlobalSearchModal = lazy(() => part().then(m => ({ default: m.GlobalSearchModal }),
  (e: Error) => ({ default: ({ onClose }: BoxProps) => <Modal quick title="Tìm chức năng" onClose={onClose}><div className="msg error" role="alert">{e.message}</div></Modal> })))

const MAC = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform)

/** Ô tìm chức năng ở đầu thanh bên: Ctrl+K hoặc "/" mở hộp, gõ tên màn, báo cáo, mẫu sổ để đi thẳng tới đó. */
export function GlobalSearch({ companyId, systemAdmin }: { companyId: string; systemAdmin: boolean }) {
  const [open, setOpen] = useState(false)
  const press = useEffectEvent((e: KeyboardEvent) => {
    const at = e.target instanceof HTMLElement ? e.target : null
    const { take, act } = searchKey(e, !!at && (at.isContentEditable || ['INPUT', 'SELECT', 'TEXTAREA'].includes(at.tagName)), !open && !!document.querySelector('[role=dialog]'))
    if (take) e.preventDefault()
    if (act) setOpen(o => !o)
  })
  useEffect(() => {
    const listen = (e: KeyboardEvent) => press(e)
    window.addEventListener('keydown', listen)
    // Tải sẵn khi màn đầu đã xong: hộp mở ngay nên chữ gõ liền sau Ctrl+K không rơi vào ô của form phía sau.
    const early = setTimeout(() => { part().catch(() => { /* mở hộp sẽ tải lại và báo lỗi */ }) }, 1500)
    return () => { window.removeEventListener('keydown', listen); clearTimeout(early) }
  }, [])
  return (
    <div className="quick-add">
      <button className="search-btn" aria-haspopup="dialog" aria-keyshortcuts="Control+K Meta+K" title="Tìm màn hình, báo cáo, chứng từ, thiết lập" onClick={() => setOpen(true)}>
        <span><span aria-hidden>🔍</span> Tìm chức năng</span> <kbd aria-hidden>{MAC ? '⌘K' : 'Ctrl K'}</kbd></button>
      {open && <Suspense fallback={null}><GlobalSearchModal companyId={companyId} systemAdmin={systemAdmin} onClose={() => setOpen(false)} /></Suspense>}
    </div>
  )
}
