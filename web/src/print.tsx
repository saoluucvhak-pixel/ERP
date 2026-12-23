import { createContext, useContext, useEffect, useRef, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { get, session } from './api'
import { waitUntilPrintable } from './printready'

/** Trang in nằm ngoài khung ứng dụng; chỉ hiện trong lúc in. */
export function PrintSheet({ children }: { children: ReactNode }) {
  return createPortal(<div className="print-sheet">{children}</div>, document.body)
}

/** Chỉ in nội dung PrintSheet (window.print chờ tới khi hộp thoại in đóng). */
export function printSheet() {
  document.body.classList.add('print-sheet-mode')
  try { window.print() } finally { document.body.classList.remove('print-sheet-mode') }
}

const Company = createContext('')
/** Tên pháp nhân của công ty đang mở, đã tải xong trước khi in. */
export const PrintCompany = () => <>{useContext(Company)}</>

/**
 * Một lần in. Chờ tên công ty, dữ liệu bắt buộc (`ready`), phông và hình rồi gọi in đúng một lần; không dùng thời gian chờ cố định.
 * Quá hạn hoặc tải lỗi thì báo và cho thử lại, không in bản thiếu tên pháp nhân. Đóng màn, đổi chứng từ hay đổi công ty thì bỏ yêu cầu in.
 */
export function PrintJob({ children, onDone, ready = true, timeoutMs = 15000 }: { children: ReactNode; onDone: () => void; ready?: boolean; timeoutMs?: number }) {
  const [companyId] = useState(() => session.companyId)
  const [name, setName] = useState('')
  const [error, setError] = useState('')
  const [attempt, setAttempt] = useState(0)
  const done = useRef(onDone), printed = useRef(false)
  useEffect(() => { done.current = onDone })
  useEffect(() => {
    let live = true
    get<{ id: string; name: string }[]>('/me/companies').then(cs => {
      if (!live) return
      const own = cs.find(c => c.id === companyId)?.name?.trim()
      if (own) setName(own); else setError('không đọc được tên công ty')
    }).catch(() => { if (live) setError('không tải được tên công ty') })
    return () => { live = false }
  }, [companyId, attempt])
  useEffect(() => {
    if (error || printed.current) return
    const late = setTimeout(() => setError('dữ liệu tải quá lâu'), timeoutMs)
    let live = true
    if (name && ready) void waitUntilPrintable(document).then(() => {
      if (!live || printed.current) return
      clearTimeout(late)
      if (session.companyId !== companyId) { done.current(); return }
      printed.current = true
      try { printSheet() } finally { done.current() }
    })
    return () => { live = false; clearTimeout(late) }
  }, [name, ready, error, companyId, timeoutMs, attempt])
  return <Company.Provider value={name}>
    {createPortal(<div className="print-wait" role="status">
      {error ? <>Chưa in được: {error}. <button onClick={() => { setError(''); setAttempt(n => n + 1) }}>Thử lại</button></> : 'Đang chuẩn bị bản in…'} <button onClick={onDone}>Bỏ in</button>
    </div>, document.body)}
    <PrintSheet>{children}</PrintSheet>
  </Company.Provider>
}
