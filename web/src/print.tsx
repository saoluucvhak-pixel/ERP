import { printSheet } from './printready'
import { createContext, useContext, useEffect, useRef, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { ApiError, get, session } from './api'
import { cssText } from './printlayout'
import { waitUntilPrintable } from './printready'

/** Trang in nằm ngoài khung ứng dụng; chỉ hiện trong lúc in. */
export function PrintSheet({ children }: { children: ReactNode }) {
  return createPortal(<div className="print-sheet">{children}</div>, document.body)
}

const Company = createContext('')
/** Tên pháp nhân của công ty đang mở, đã tải xong trước khi in. */
export const PrintCompany = () => <>{useContext(Company)}</>

/**
 * Một lần in. Chờ tên công ty, dữ liệu bắt buộc (`ready`, `load`), phông và hình rồi gọi in đúng một lần; không dùng thời gian chờ cố định.
 * Quá hạn hoặc tải lỗi thì báo và cho thử lại, không in bản thiếu tên pháp nhân. Đóng màn, đổi chứng từ hay đổi công ty thì bỏ yêu cầu in.
 * `load` đọc dữ liệu in ngay lúc bấm In, `children` nhận kết quả. `label` được nhắc ở lề dưới mọi trang để không lẫn trang của hai chứng từ.
 */
export function PrintJob<T = undefined>({ children, onDone, ready = true, load, label, timeoutMs = 15000 }: { children: ReactNode | ((data: T) => ReactNode); onDone: () => void; ready?: boolean; load?: () => Promise<T>; label?: string; timeoutMs?: number }) {
  const [companyId] = useState(() => session.companyId)
  const [loaded, setLoaded] = useState<{ name: string; data: T } | null>(null)
  const [error, setError] = useState('')
  const [attempt, setAttempt] = useState(0)
  const done = useRef(onDone), printed = useRef(false), loader = useRef(load)
  useEffect(() => { done.current = onDone })
  useEffect(() => {
    let live = true
    const name = get<{ id: string; name: string }[]>('/me/companies').then(cs => cs.find(c => c.id === companyId)?.name?.trim(), () => { throw new Error('không tải được tên công ty') })
    Promise.all([name, loader.current?.()]).then(([own, data]) => {
      if (!live) return
      if (own) setLoaded({ name: own, data: data as T }); else setError('không đọc được tên công ty')
    }).catch(e => { if (live) setError(e instanceof ApiError ? `không tải được dữ liệu in (${e.message})` : e instanceof Error ? e.message : 'không tải được dữ liệu in') })
    return () => { live = false }
  }, [companyId, attempt])
  useEffect(() => {
    if (error || printed.current) return
    const late = setTimeout(() => setError('dữ liệu tải quá lâu'), timeoutMs)
    let live = true
    if (loaded && ready) void waitUntilPrintable(document).then(() => {
      if (!live || printed.current) return
      clearTimeout(late)
      if (session.companyId !== companyId) { done.current(); return }
      printed.current = true
      try { printSheet() } finally { done.current() }
    })
    return () => { live = false; clearTimeout(late) }
  }, [loaded, ready, error, companyId, timeoutMs, attempt])
  return <Company.Provider value={loaded?.name ?? ''}>
    {createPortal(<div className="print-wait" role="status">
      {error ? <>Chưa in được: {error}. <button onClick={() => { setError(''); setAttempt(n => n + 1) }}>Thử lại</button></> : 'Đang chuẩn bị bản in…'} <button onClick={onDone}>Bỏ in</button>
    </div>, document.body)}
    {label && <style>{`@page { @bottom-left { content: ${cssText(label)}; font: 8.5pt "Times New Roman", serif; color: #444; } }`}</style>}
    {loaded && <PrintSheet>{typeof children === 'function' ? children(loaded.data) : children}</PrintSheet>}
  </Company.Provider>
}
