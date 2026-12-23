import { useSyncExternalStore } from 'react'

/**
 * Cách gọi người duyệt trong nhãn màn hình theo quy trình duyệt của công ty đang chọn (Thiết lập → Quy trình duyệt).
 * Chưa tải được thì dùng cách gọi chặt hơn (hai người khác nhau), đúng với mặc định của máy chủ.
 */
let distinct = true
const listeners = new Set<() => void>()
export const setDistinctApprover = (v: boolean) => { distinct = v; listeners.forEach(l => l()) }
export const who = () => (distinct ? 'người khác' : 'người có quyền')
export const Who = () => (distinct ? 'Người khác' : 'Người có quyền')
export const notPreparer = () => (distinct ? 'người khác người lập' : 'người có quyền, có thể là người lập')
/** App dùng để vẽ lại nhãn khi đổi công ty hoặc đổi quy trình duyệt. */
export const useDistinctApprover = () => useSyncExternalStore(cb => { listeners.add(cb); return () => { listeners.delete(cb) } }, () => distinct)
