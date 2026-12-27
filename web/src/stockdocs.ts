import { get } from './api.ts'
import { afterParams, everyPage, type ListPage } from './listpages.ts'

/** Phiếu kho lọc ở máy chủ. Dùng thay cho việc tải danh sách chung (chỉ giữ 1.000 phiếu mới nhất) rồi lọc trên trình duyệt: quá 1.000 phiếu thì phiếu cũ biến mất. */
export interface StockDocFilter { type?: 'Receipt' | 'Issue' | 'Transfer'; status?: 'Draft' | 'Posted' | 'Reversed' | 'Cancelled'; partnerId?: string }
interface Page<T> extends ListPage<T> { hasMore: boolean }
type Fetch = <T>(path: string) => Promise<T>

const PAGE = 500
const query = (f: StockDocFilter, more: Record<string, string>, take: number) => `/stock-documents/page?${new URLSearchParams({ ...f, ...more, take: String(take) })}`

/** Mọi phiếu khớp bộ lọc, cũ nhất trước, không giới hạn số lượng. Trang sau bắt đầu sau phiếu cuối đã đọc, nên phiếu mới hay phiếu đổi trạng thái giữa hai trang không làm sót, lặp. */
export async function allStockDocs<T extends { id: string }>(f: StockDocFilter, fetch: Fetch = get): Promise<T[]> {
  return (await everyPage((after, skip) => fetch<Page<T>>(query(f, afterParams(after, skip), PAGE)))).reverse()
}

export const countStockDocs = async (f: StockDocFilter, fetch: Fetch = get) => (await fetch<Page<unknown>>(query(f, { skip: '0' }, 1))).total
