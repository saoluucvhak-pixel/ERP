import { get } from './api.ts'

/** Phiếu kho lọc ở máy chủ. Dùng thay cho việc tải danh sách chung (chỉ giữ 1.000 phiếu mới nhất) rồi lọc trên trình duyệt: quá 1.000 phiếu thì phiếu cũ biến mất. */
export interface StockDocFilter { type?: 'Receipt' | 'Issue' | 'Transfer'; status?: 'Draft' | 'Posted' | 'Reversed' | 'Cancelled'; partnerId?: string }
interface Page<T> { items: T[]; total: number; hasMore: boolean }
type Fetch = <T>(path: string) => Promise<T>

const PAGE = 500
const query = (f: StockDocFilter, skip: number, take: number) => `/stock-documents/page?${new URLSearchParams({ ...f, skip: String(skip), take: String(take) })}`

/** Mọi phiếu khớp bộ lọc, cũ nhất trước, không giới hạn số lượng. */
export async function allStockDocs<T extends { id: string }>(f: StockDocFilter, fetch: Fetch = get): Promise<T[]> {
  const seen = new Map<string, T>()   // phiếu mới chen vào giữa hai trang làm trang sau lặp lại phiếu cũ
  for (let skip = 0; ;) {
    const page = await fetch<Page<T>>(query(f, skip, PAGE))
    for (const d of page.items) seen.set(d.id, d)
    skip += page.items.length
    if (!page.hasMore || page.items.length === 0) return [...seen.values()].reverse()
  }
}

export const countStockDocs = async (f: StockDocFilter, fetch: Fetch = get) => (await fetch<Page<unknown>>(query(f, 0, 1))).total
