import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { filterParams, useFilterState, type FilterState } from './filterstate'
import { useFresh, useResetOnChange } from './fresh'
import { useAction } from './hooks'
import { filterRows, type ListRules } from './listrules'
import { readVersion } from './versionedPages'
import { checkedPage, appendPage, cappedNote, pageState, type ListPage } from './listpages.ts'

export type { ListPage } from './listpages.ts'

/**
 * Danh sách lọc, tìm và phân trang ở máy chủ, dùng chung cho đơn hàng, hóa đơn, phiếu kho, lệnh thanh toán. Đổi điều kiện thì bỏ ngay kết quả cũ (useFresh);
 * ô tìm chờ 350 ms sau phím cuối mới gọi. `fetchPage` nhận bộ điều kiện (chỉ gồm ô có giá trị), `extra` là điều kiện cố định của màn.
 * Dòng ghim (`openId` khi mở thẳng từ màn khác, `pin` cho dòng vừa lưu) luôn ở đầu bảng dù nằm ngoài bộ lọc, cho tới khi người dùng đổi điều kiện.
 * Tải thêm gửi `after` = `next` của trang trước (vị trí dòng cuối), nên dòng mới hay dòng rời bộ lọc giữa hai lần tải không làm sót, lặp dòng; máy chủ chưa trả `next` thì gửi `skip`.
 */
export function useServerList<T extends { id: string }>({ id, init, allDates, extra, fetchPage, fetchOne, openId, guardTotals = false, size = 100 }: {
  id: string; init?: Partial<FilterState>; allDates?: boolean; extra?: Record<string, string>; size?: number; guardTotals?: boolean
  fetchPage: (where: Record<string, string>, skip: number, take: number, after?: string) => Promise<ListPage<T>>; fetchOne?: (id: string) => Promise<T | null>; openId?: string
}) {
  const [f, patch, clear] = useFilterState(id, init, { allDates })
  const [search, setSearch] = useState(f.q.trim())
  useEffect(() => { const t = setTimeout(() => setSearch(f.q.trim()), 350); return () => clearTimeout(t) }, [f.q])
  const key = JSON.stringify({ ...filterParams(f), ...(search ? { search } : {}), ...extra })
  const where = useMemo(() => JSON.parse(key) as Record<string, string>, [key])
  const { value, ready, load } = useFresh<ListPage<T>>(key)
  const { busy, error, run } = useAction()
  const [pinned, setPinned] = useState<T | null>(null)
  const pinId = useRef(openId ?? null)
  const [first] = useState(key)
  useResetOnChange(key, () => setPinned(null))
  useEffect(() => { if (key !== first) pinId.current = null }, [key, first])
  const pin = useCallback((row: T | null) => { pinId.current = row?.id ?? null; setPinned(row) }, [])
  const readPage = useCallback((skip: number, after?: string, version?: string) => {
    const fetch = () => fetchPage(where, skip, size, after)
    return guardTotals ? checkedPage(readVersion, fetch, version) : fetch()
  }, [fetchPage, where, size, guardTotals])
  const reload = useCallback(() => run(async () => {
    const page = await load(() => readPage(0))
    const id = pinId.current
    if (id && fetchOne) { const row = await fetchOne(id).catch(() => null); if (pinId.current === id) setPinned(row) }   // dòng ghim cũng phải theo trạng thái mới; không còn quyền xem thì thôi
    return page
  }), [run, load, readPage, fetchOne])
  useEffect(() => { reload() }, [reload])
  const list = value?.items ?? [], total = value?.total ?? 0
  const more = () => run(() => load(async () => {
    // Trang sau bắt đầu sau dòng cuối đã tải; vẫn gộp theo ID phòng máy chủ chỉ hiểu số thứ tự.
    const prev = value ?? { items: [], total: 0 }
    return appendPage(prev, await readPage(list.length, prev.next ?? undefined, prev.version))
  }))
  const rows = pinned && !list.some(x => x.id === pinned.id) ? [pinned, ...list] : list
  const { hasMore, changed } = pageState(value)
  return { f, patch, clear, where, list, rows, pinned, pin, total, sums: value?.sums ?? null, loaded: value !== null, ready: ready && search === f.q.trim(), reload, more, busy, error, hasMore, changed, bar: { state: f, patch, clear, shown: list.length, total } }
}

/** Số dòng của từng nhóm đếm ở máy chủ, cho dải quy trình và nút lọc nhanh. Chỉ để tham khảo: đếm lỗi thì để trống, không báo đỏ. `count` phải ổn định (useCallback). */
export function useCounts(keys: string, count: (key: string) => Promise<number>): [Record<string, number>, () => Promise<void>] {
  const [counts, setCounts] = useState<Record<string, number>>({})
  const seq = useRef(0)
  const load = useCallback(async () => {
    const mine = ++seq.current
    const got = await Promise.all(keys.split(',').map(async k => [k, await count(k)] as const)).catch(() => [])
    if (mine === seq.current) setCounts(Object.fromEntries(got))
  }, [keys, count])
  // oxlint-disable-next-line react/set-state-in-effect -- đếm lại khi điều kiện đổi
  useEffect(() => { load() }, [load])
  return [counts, load]
}

/** Bộ lọc cho danh sách máy chủ trả đủ một lần: nhớ điều kiện theo màn, lọc ngay trên máy. `keep` là dòng luôn hiện (dòng vừa lập, dòng được mở thẳng). */
export function useListFilter<T>(id: string, rows: T[], rules: ListRules<T>, { allDates = true, keep, init }: { allDates?: boolean; keep?: (row: T) => boolean; init?: Partial<FilterState> } = {}) {
  const [f, patch, clear] = useFilterState(id, init, { allDates })
  const matched = new Set(filterRows(rows, f, rules))
  const shown = rows.filter(x => matched.has(x) || keep?.(x))
  return { f, shown, bar: { state: f, patch, clear, shown: shown.length, total: rows.length, note: cappedNote(rows.length) }, empty: rows.length === 0 ? null : 'Không có dòng khớp bộ lọc. Bấm Xóa lọc để xem tất cả.' }
}
