import { askConfirm } from './ask.ts'
import { useCallback, useEffect, useRef, useState } from 'react'

/** Các biểu mẫu đang có nội dung nhập dở chưa lưu. Rời màn (đổi tab, phân hệ, công ty, đăng xuất) hoặc đóng / tải lại trang thì phải hỏi trước. */
const dirtySources = new Set<object>()

const beforeUnload = (e: BeforeUnloadEvent) => { e.preventDefault(); e.returnValue = '' }

export const hasUnsavedWork = () => dirtySources.size > 0

/** Hỏi người dùng trước khi rời màn nếu còn nội dung chưa lưu; trả về true nếu được phép đi tiếp. */
export async function confirmLeave(): Promise<boolean> {
  if (!hasUnsavedWork()) return true
  return askConfirm('Rời màn hình?', 'Còn nội dung đang nhập chưa lưu. Rời khỏi màn hình này sẽ mất nội dung đó.', 'Rời màn', true)
}

/** Đóng một biểu mẫu đang nhập dở (nút Đóng, Esc, bấm ra ngoài): cùng một câu hỏi ở mọi nơi. */
export const confirmDiscard = async (dirty: boolean) => !dirty || askConfirm('Bỏ nội dung đang nhập?', 'Biểu mẫu đang có nội dung chưa lưu. Đóng sẽ mất nội dung đó.', 'Bỏ nội dung', true)

/** Đánh dấu biểu mẫu là "đang nhập dở" khi dirty = true (tự gỡ khi dirty = false hoặc khi biểu mẫu bị đóng). */
export function useUnsavedGuard(dirty: boolean) {
  const id = useRef({})
  useEffect(() => {
    const me = id.current
    if (dirty) dirtySources.add(me); else dirtySources.delete(me)
    if (typeof window !== 'undefined') {
      if (dirtySources.size > 0) window.addEventListener('beforeunload', beforeUnload); else window.removeEventListener('beforeunload', beforeUnload)
    }
    return () => {
      dirtySources.delete(me)
      if (typeof window !== 'undefined' && dirtySources.size === 0) window.removeEventListener('beforeunload', beforeUnload)
    }
  }, [dirty])
}

/** Biểu mẫu "dở dang" = giá trị hiện tại khác giá trị lúc mở biểu mẫu. Lưu xong mà biểu mẫu về trạng thái ban đầu thì hết dở dang. */
export function useUnsavedWhenChanged(snapshot: unknown, disabled = false) {
  const [first] = useState(() => JSON.stringify(snapshot))
  const dirty = !disabled && JSON.stringify(snapshot) !== first
  useUnsavedGuard(dirty)
  return dirty
}

/** Biểu mẫu mở lại được nhiều lần (lập mới, sửa nháp, nhân bản): "dở dang" = khác bản mốc gần nhất. `mark(next)` đặt mốc mới khi nạp một bản nháp hoặc vừa lưu xong. */
export function useDraftGuard(snapshot: unknown): [boolean, (next: unknown) => void] {
  const [base, setBase] = useState(() => JSON.stringify(snapshot))
  const dirty = JSON.stringify(snapshot) !== base
  useUnsavedGuard(dirty)
  return [dirty, useCallback((next: unknown) => setBase(JSON.stringify(next)), [])]
}

/**
 * Biểu mẫu mở và đóng bằng một biến trạng thái. `key`: null khi đang đóng, đổi khi mở bản khác; nội dung ngay lúc mở là mốc so sánh.
 * `snapshot` chỉ gồm phần người dùng nhập, không gồm danh sách tải về sau khi mở.
 */
export function useOpenGuard(snapshot: unknown, key: string | null): boolean {
  const text = JSON.stringify(snapshot) ?? ''
  const [base, setBase] = useState({ key, text })
  if (base.key !== key) setBase({ key, text })
  const dirty = key !== null && base.key === key && base.text !== text
  useUnsavedGuard(dirty)
  return dirty
}
