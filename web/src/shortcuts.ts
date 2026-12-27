import { useEffect, useEffectEvent } from 'react'

export type Shortcut = 'save' | 'add' | 'close'
/** Phím tắt chung của form nhập: Ctrl+S lưu, Insert thêm dòng, Esc đóng. `dialog`: đang có hộp thoại nằm trên, phím thuộc về hộp đó. */
export function shortcutOf(e: { key: string; ctrlKey?: boolean; altKey?: boolean; metaKey?: boolean; shiftKey?: boolean; defaultPrevented?: boolean; repeat?: boolean; isComposing?: boolean }, tag: string, dialog: boolean): Shortcut | null {
  if (dialog || e.isComposing) return null
  if (isSaveKey(e)) return e.defaultPrevented || e.repeat ? null : 'save'
  if (e.ctrlKey || e.altKey || e.metaKey || e.shiftKey || e.defaultPrevented) return null
  if (e.key === 'Insert') return 'add'
  // Esc ở ô nhập hoặc danh sách thả xuống dùng để đóng danh sách, không để bỏ dữ liệu.
  return e.key === 'Escape' && !['INPUT', 'SELECT', 'TEXTAREA'].includes(tag) ? 'close' : null
}
export const isSaveKey = (e: { key: string; ctrlKey?: boolean; altKey?: boolean; metaKey?: boolean }) => !!e.ctrlKey && !e.altKey && !e.metaKey && e.key.toLowerCase() === 's'

/**
 * Phím của ô tìm kiếm chức năng: Ctrl+K (Cmd+K) mở hoặc đóng, "/" mở khi không đứng trong ô nhập. `dialog`: đang có hộp thoại khác nằm trên.
 * `take`: phím thuộc về ứng dụng, phải chặn trình duyệt (Ctrl+K nhảy lên thanh địa chỉ) kể cả khi không mở được hộp.
 */
export function searchKey(e: { key: string; ctrlKey?: boolean; altKey?: boolean; metaKey?: boolean; shiftKey?: boolean; defaultPrevented?: boolean; repeat?: boolean; isComposing?: boolean }, typing: boolean, dialog: boolean): { take: boolean; act: boolean } {
  if ((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey && e.key.toLowerCase() === 'k') return { take: true, act: !dialog && !e.isComposing && !e.repeat }
  const slash = e.key === '/' && !e.ctrlKey && !e.altKey && !e.metaKey && !e.defaultPrevented && !e.repeat && !e.isComposing && !typing && !dialog
  return { take: slash, act: slash }
}

/**
 * Gắn phím tắt cho form đang hiện. Luôn đọc nội dung mới nhất của form, còn việc nghe phím chỉ gắn một lần khi mở và gỡ khi đóng.
 * `busy`: đang lưu hoặc đang tải thì Ctrl+S và Esc không làm gì. `close` tự hỏi `confirmDiscard` khi form đang nhập dở. `off`: form chưa mở.
 */
export function useFormShortcuts({ save, addLine, close, busy, off }: { save: () => unknown; addLine?: () => void; close?: () => unknown; busy?: boolean; off?: boolean }) {
  const run = useEffectEvent((s: Shortcut) => {
    if (off) return
    if (s === 'add') addLine?.()
    else if (busy) return
    else if (s === 'save') void save()
    else void close?.()
  })
  useEffect(() => {
    const listen = (e: KeyboardEvent) => {
      const s = shortcutOf(e, e.target instanceof HTMLElement ? e.target.tagName : '', !!document.querySelector('[role=dialog]'))
      if (s === 'add' || isSaveKey(e)) e.preventDefault()   // không để trình duyệt mở hộp lưu trang, kể cả khi form chưa lưu được
      // Thêm dòng thì làm ngay. Lưu và đóng phải đợi, vì ô đang gõ có thể vừa chốt giá trị trong chính lần bấm phím này.
      if (s === 'add') run(s)
      else if (s) setTimeout(() => run(s))
    }
    window.addEventListener('keydown', listen)
    return () => window.removeEventListener('keydown', listen)
  }, [])
}
