import { useSyncExternalStore } from 'react'

/** Trạng thái quyền của người dùng ở công ty đang chọn. Đang tải hoặc tải lỗi thì coi như CHƯA có quyền nào; máy chủ vẫn là nơi quyết định cuối cùng. */
export type PermissionState = 'loading' | 'error' | 'ready'
let state: PermissionState = 'loading'
let granted: ReadonlySet<string> = new Set()
const listeners = new Set<() => void>()
const subscribe = (cb: () => void) => { listeners.add(cb); return () => { listeners.delete(cb) } }

export function setPermissions(p: readonly string[] | 'loading' | 'error') {
  // Danh sách không đổi thì giữ nguyên tập cũ: màn đang nhập dở không phải dựng lại.
  if (typeof p !== 'string' && state === 'ready' && p.length === granted.size && p.every(x => granted.has(x))) return
  state = typeof p === 'string' ? p : 'ready'
  granted = new Set(typeof p === 'string' ? [] : p)
  listeners.forEach(l => l())
}
export const getPermissionState = () => state
export const hasPermission = (p: string) => granted.has(p)

/** Hook: có quyền `p` hay không. */
export function usePermission(p: string): boolean { return useSyncExternalStore(subscribe, () => hasPermission(p)) }
/** Hook: trạng thái tải và tập quyền hiện tại (tập đổi tham chiếu khi quyền đổi). */
export function usePermissions(): { state: PermissionState; granted: ReadonlySet<string> } {
  const g = useSyncExternalStore(subscribe, () => granted), s = useSyncExternalStore(subscribe, () => state)
  return { state: s, granted: g }
}
