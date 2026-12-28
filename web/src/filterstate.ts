import { useCallback, useEffect, useState } from 'react'
import { session } from './api'
import { filterKey } from './savedfilters'
import { monthStart, today } from './money'

export interface FilterState {
  q: string; sel: Record<string, string>; chip: string | null; from: string; to: string
  /** Mốc ngày nhanh vừa bấm ("month", "last7"…); gõ ngày tay thì bỏ. Để lưu bộ lọc đúng mốc khi hai mốc trùng khoảng. */
  preset?: string | null
}

/** Khoảng ngày mặc định: ngày đầu tháng hiện hành đến ngày hiện hành (tính lại mỗi lần mở màn, không lưu). */
const fresh = (allDates?: boolean): FilterState => ({ q: '', sel: {}, chip: null, from: allDates ? '' : monthStart(), to: allDates ? '' : today() })

/** Điều kiện gửi lên máy chủ: chỉ các ô có giá trị (ô tìm gửi riêng sau khi ngừng gõ). */
export const filterParams = (f: FilterState): Record<string, string> => Object.fromEntries([...Object.entries(f.sel), ['chip', f.chip ?? ''], ['from', f.from], ['to', f.to]].filter(([, v]) => v))


/**
 * Trạng thái bộ lọc, nhớ theo người dùng, công ty và từng màn hình trên máy này (localStorage; không có thì vẫn chạy bình thường).
 * `allDates`: danh sách việc còn dở (lệnh thanh toán, phiếu giữ hàng…) mở ra với mọi ngày, để việc của tháng trước không bị ẩn.
 */
export function useFilterState(id: string, init?: Partial<FilterState>, { allDates }: { allDates?: boolean } = {}): [FilterState, (patch: Partial<FilterState>) => void, () => void] {
  const key = filterKey(session.userId, session.companyId, id)
  // Bộ lọc do màn khác chỉ định chỉ dùng cho lần mở này: không trộn và không ghi đè bộ lọc đã nhớ cho tới khi người dùng tự đổi.
  const [own, setOwn] = useState(!init)
  const [state, setState] = useState<FilterState>(() => {
    if (init) return { ...fresh(allDates), ...init }
    try { const raw = key && localStorage.getItem(key); if (raw) { const { q, sel, chip } = JSON.parse(raw); return { ...fresh(allDates), q: q ?? '', sel: sel ?? {}, chip: chip ?? null } } } catch { /* bỏ qua */ }
    return fresh(allDates)
  })
  useEffect(() => { if (own && key) try { localStorage.setItem(key, JSON.stringify({ q: state.q, sel: state.sel, chip: state.chip })) } catch { /* bỏ qua */ } }, [key, own, state.q, state.sel, state.chip])
  const patch = useCallback((p: Partial<FilterState>) => { setOwn(true); setState(s => ({ ...s, ...p })) }, [])
  const clear = useCallback(() => { setOwn(true); setState(fresh(allDates)) }, [allDates])
  return [state, patch, clear]
}

export const isFiltering = (s: FilterState, withDates = false, allDates = false) => !!s.q.trim() || !!s.chip || Object.values(s.sel).some(Boolean) || (withDates && (allDates ? !!(s.from || s.to) : s.from !== monthStart() || s.to !== today()))
