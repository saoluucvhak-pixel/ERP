import { useCallback, useEffect, useState } from 'react'
import { monthStart, today } from './money'

export interface FilterState { q: string; sel: Record<string, string>; chip: string | null; from: string; to: string }

/** Khoảng ngày mặc định: ngày đầu tháng hiện hành đến ngày hiện hành (tính lại mỗi lần mở màn, không lưu). */
const fresh = (): FilterState => ({ q: '', sel: {}, chip: null, from: monthStart(), to: today() })

/** Trạng thái bộ lọc, nhớ theo từng màn hình trên máy này (localStorage; không có thì vẫn chạy bình thường). */
export function useFilterState(id: string, init?: Partial<FilterState>): [FilterState, (patch: Partial<FilterState>) => void, () => void] {
  const key = `hak.filter.${id}`
  // Bộ lọc do màn khác chỉ định chỉ dùng cho lần mở này: không trộn và không ghi đè bộ lọc đã nhớ cho tới khi người dùng tự đổi.
  const [own, setOwn] = useState(!init)
  const [state, setState] = useState<FilterState>(() => {
    if (init) return { ...fresh(), ...init }
    try { const raw = localStorage.getItem(key); if (raw) { const { q, sel, chip } = JSON.parse(raw); return { ...fresh(), q: q ?? '', sel: sel ?? {}, chip: chip ?? null } } } catch { /* bỏ qua */ }
    return fresh()
  })
  useEffect(() => { if (own) try { localStorage.setItem(key, JSON.stringify({ q: state.q, sel: state.sel, chip: state.chip })) } catch { /* bỏ qua */ } }, [key, own, state.q, state.sel, state.chip])
  const patch = useCallback((p: Partial<FilterState>) => { setOwn(true); setState(s => ({ ...s, ...p })) }, [])
  const clear = useCallback(() => { setOwn(true); setState(fresh()) }, [])
  return [state, patch, clear]
}

export const isFiltering = (s: FilterState, withDates = false) => !!s.q.trim() || !!s.chip || Object.values(s.sel).some(Boolean) || (withDates && (s.from !== monthStart() || s.to !== today()))
