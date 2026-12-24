import { useCallback, useState, type SetStateAction } from 'react'
import { session } from './api'

const kept = new Map<string, unknown>()
const scoped = (name: string) => `${session.ownerId ?? ''}|${session.companyId ?? ''}|${name}`

/**
 * Nhớ điều kiện xem của một màn (kỳ, góc nhìn, mẫu, chỉ tiêu đang mở) để mở chi tiết rồi quay lại không phải chọn lại.
 * Chỉ giữ trong bộ nhớ của tab, theo đúng lần đăng nhập và công ty; không giữ số liệu — màn luôn tải lại từ máy chủ.
 * `override`: điều kiện do màn khác chỉ định khi mở (thắng điều kiện đã nhớ).
 */
export function useRemembered<T>(name: string, initial: () => T, override?: T): [T, (next: SetStateAction<T>) => void] {
  const [key] = useState(() => scoped(name))
  const [value, setValue] = useState<T>(() => {
    const first = override ?? (kept.has(key) ? (kept.get(key) as T) : initial())
    kept.set(key, first)
    return first
  })
  const set = useCallback((next: SetStateAction<T>) => setValue(old => {
    const v = typeof next === 'function' ? (next as (o: T) => T)(old) : next
    kept.set(key, v)
    return v
  }), [key])
  return [value, set]
}
export const forgetAll = () => kept.clear()
